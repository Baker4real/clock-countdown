using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #390：倒计时从底部快速录入到列表原位编辑、字段就近纠错与真实输入防重入/微交互验收。
internal static class MainCountdownAddEditErrorScenario
{
    private const double GeometryTolerance = 0.5;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmMouseLeave = 0x02A3;
    private static readonly IntPtr MkLButton = new(0x0001);

    // 2026-07-17 16:31:24 +08:00（北京时间），与稿 09 / 11 / 13 保持同一基准时刻
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"countdown-add-edit-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-countdown-add-edit-error"));
        MainWindow? main = null;
        FloatingWindow? floating = null;
        try
        {
            var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(path);
            var store = new SettingsStore(clock: clock, fileOperations: files);
            var workspace = DesktopWorkspace.Load(path, store);
            Apply(workspace, new CreateTagChange("生活", "#FEF5DC"), Application.Current.Dispatcher);
            Apply(workspace, new CreateTagChange("旅行", "#F9DFDB"), Application.Current.Dispatcher);

            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            var failures = new List<string>();
            void Check(bool condition, string message)
            {
                if (!condition)
                {
                    failures.Add(message);
                }
            }

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main = CreateMainWindow(workspace, calendar, path + ".jsonl", effectiveAssetRoot);
                floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
                using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
                main.Show();
                floating.Show();
                floating.UpdateTime(clock.UtcNow);
                main.Activate();
                SettleLayout(main);
                WindowValidationInput.Pump(floating.Dispatcher);
                floating.UpdateLayout();

                T Get<T>(string name) where T : FrameworkElement =>
                    main.FindName(name) as T
                    ?? throw new InvalidOperationException($"管理窗口缺少控件 {name}（{typeof(T).Name}）。");

                var root = (FrameworkElement)main.Content;
                void Capture(string id)
                {
                    if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
                    var shot = new RenderTargetBitmap(
                        Math.Max(1, (int)Math.Round(root.ActualWidth)),
                        Math.Max(1, (int)Math.Round(root.ActualHeight)),
                        96,
                        96,
                        PixelFormats.Pbgra32);
                    shot.Render(root);
                    using var file = File.Create(Path.Combine(output.FullName, id + ".png"));
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(shot));
                    encoder.Save(file);
                }

                VerifyInlineEditAndBottomQuickAdd(main, workspace, root, Get<FrameworkElement>, Check, Capture);
                VerifyValidationErrorsAndConsistency(
                    main,
                    floating,
                    workspace,
                    path,
                    clock,
                    files,
                    root,
                    Get<FrameworkElement>,
                    Check,
                    Capture);
                VerifyPointerGeometryDisabledFocusAndReentrancy(
                    main,
                    workspace,
                    files,
                    root,
                    Get<FrameworkElement>,
                    Check,
                    Capture);

                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
                floating = null;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
                main = null;
            }

            // 开启真实动效后单独验证按压中途反向续接与复原（不嵌套动效验证作用域）
            VerifyAnimatedPressReversal(theme, workspace, calendar, files, path + ".jsonl", effectiveAssetRoot, Check);

            File.WriteAllLines(
                Path.Combine(output.FullName, "summary.txt"),
                failures.Count == 0 ? ["PASS"] : failures);
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
            DeleteSettingsFiles(path);
            if (File.Exists(path + ".jsonl"))
            {
                File.Delete(path + ".jsonl");
            }
        }
    }

    private static void VerifyInlineEditAndBottomQuickAdd(
        MainWindow main,
        DesktopWorkspace workspace,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var nameBox = Get<TextBox>("CountdownName");
        var datePicker = Get<DatePicker>("CountdownDate");
        var timeBox = Get<TextBox>("CountdownTime");
        var tags = Get<TagSelector>("CountdownTags");
        var expand = Get<Button>("CountdownEditorExpandButton");
        var save = Get<Button>("SaveCountdownButton");
        var cancel = Get<Button>("CancelCountdownEdit");
        var editorSurface = Get<Border>("CountdownEditorSurface");
        var list = Get<ScrollViewer>("CountdownListRegion");
        var rows = Get<StackPanel>("CountdownRows");
        var emptyGuide = Get<Button>("AddEmptyCountdownButton");
        var nameLabel = Get<TextBlock>("CountdownNameLabel");
        var dateLabel = Get<TextBlock>("CountdownDateLabel");
        var timeLabel = Get<TextBlock>("CountdownTimeLabel");
        var tagsLabel = Get<TextBlock>("CountdownTagsLabel");
        var noRadio = Get<RadioButton>("CountdownReminderNoRadio");
        var timeRadio = Get<RadioButton>("CountdownReminderTimeRadio");
        var customRadio = Get<RadioButton>("CountdownReminderCustomRadio");

        // 1. 空列表引导点击聚焦到底部快速录入名称框
        check(emptyGuide.IsVisible, "AC1: 空列表应显示「填写倒计时名称」引导按钮");
        capture("01-empty-state");
        emptyGuide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(nameBox.IsKeyboardFocused, "AC1: 点击空态引导按钮后焦点应落到底部名称输入框");
        check(nameLabel.IsVisible && dateLabel.IsVisible, "AC1: 底部快速录入应保留名称与截止日期可见标签");
        check(!IsDescendant(editorSurface, rows) && Bounds(list, root).Bottom <= Bounds(editorSurface, root).Top + GeometryTolerance,
            "AC1: 新增态编辑器应固定在列表下方");

        // 2. 展开底部快速录入，检查到秒输入分段步进、标签和三种提醒模式，并以 Ctrl+S 新增三条记录
        expand.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(timeLabel.IsVisible && timeBox.IsVisible && tagsLabel.IsVisible && tags.IsVisible &&
              noRadio.IsVisible && timeRadio.IsVisible && customRadio.IsVisible,
            "AC1: 展开底部新增应显示截止时刻、标签与三种提醒单选");

        var lifeTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "生活").Id;

        nameBox.Text = "周末去看海";
        datePicker.SelectedDate = new DateTime(2026, 7, 19);
        timeBox.Text = "08:59:59";
        Keyboard.Focus(timeBox);
        SettleLayout(main);
        timeBox.CaretIndex = 7;
        var steppedSec = WindowValidationInput.RaisePreviewKey(timeBox, Key.Up);
        SettleLayout(main);
        check(steppedSec && timeBox.Text == "08:59:00", $"AC1: 截止时刻秒段上步进异常（actual={timeBox.Text}）");
        timeBox.Text = "09:00:00";
        tags.SetSelection([lifeTagId]);
        timeRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        Keyboard.Focus(nameBox);
        var ctrlSHandled = WindowValidationInput.RaisePreviewKey(nameBox, Key.S, ModifierKeys.Control);
        SettleLayout(main);
        check(ctrlSHandled && workspace.Snapshot.Settings.Countdowns.Count == 1, "AC1: Ctrl+S 应提交新增倒计时");

        SaveCountdown(workspace, "插画展闭幕", 9, main.Dispatcher);
        SaveCountdown(workspace, "小屋摄影展", 15, main.Dispatcher);
        SettleLayout(main);
        capture("02-list-three-items");

        // 3. 点击首条「周末去看海」的编辑按钮：编辑卡在列表内紧随首项正下方原位展开，且取消与保存同排
        var firstRow = (Border)rows.Children[0];
        var secondRow = (Border)rows.Children[1];
        var firstEdit = VisualDescendants<Button>(firstRow).Single(b => Equals(b.Content, "编辑"));
        firstEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        check(ReferenceEquals(main.FindName("CountdownEditorSurface"), editorSurface) &&
              ReferenceEquals(main.FindName("SaveCountdownButton"), save) &&
              ReferenceEquals(main.FindName("CancelCountdownEdit"), cancel),
            "AC1: 原位编辑必须保持 MainWindow NameScope 中的命名控件实例不变");
        check(IsDescendant(editorSurface, rows), "AC1: 编辑已有倒计时应在 CountdownRows 列表内原位展开");
        var firstRowIdx = rows.Children.IndexOf(firstRow);
        var editorIdx = rows.Children.IndexOf(editorSurface);
        var secondRowIdx = rows.Children.IndexOf(secondRow);
        check(firstRowIdx >= 0 && editorIdx == firstRowIdx + 1 && secondRowIdx == editorIdx + 1,
            $"AC1: 编辑卡应紧随被编辑项正下方、在下一项之前（first={firstRowIdx}, editor={editorIdx}, second={secondRowIdx}）");

        var firstRowRect = Bounds(firstRow, root);
        var editorRect = Bounds(editorSurface, root);
        var secondRowRect = Bounds(secondRow, root);
        check(editorRect.Top >= firstRowRect.Bottom - GeometryTolerance &&
              editorRect.Bottom <= secondRowRect.Top + GeometryTolerance,
            $"AC1: 原位编辑卡几何应夹在首项与次项之间（row1={firstRowRect}, editor={editorRect}, row2={secondRowRect}）");

        check(nameLabel.IsVisible && dateLabel.IsVisible && timeLabel.IsVisible && tagsLabel.IsVisible &&
              nameBox.IsVisible && datePicker.IsVisible && timeBox.IsVisible && tags.IsVisible &&
              noRadio.IsVisible && timeRadio.IsVisible && customRadio.IsVisible,
            "AC1: 原位编辑卡应保留全部可见字段名、日期、时刻、标签与三种提醒模式");
        check(nameBox.IsKeyboardFocused, "AC1: 进入原位编辑后应自动聚焦名称输入框");
        check(cancel.IsVisible && save.IsVisible, "AC1: 原位编辑卡应同时显示取消与保存按钮");

        var cancelRect = Bounds(cancel, root);
        var saveRect = Bounds(save, root);
        check(Math.Abs(cancelRect.Top - saveRect.Top) <= GeometryTolerance &&
              Math.Abs(cancelRect.Bottom - saveRect.Bottom) <= GeometryTolerance &&
              cancelRect.Right < saveRect.Left,
            $"AC1: 编辑态取消与保存必须在同一动作行（cancel={cancelRect}, save={saveRect}）");
        capture("03-inline-edit-864");

        // 在最小宽度 720x560 下核验原位编辑卡无水平裁切、取消/保存仍同排可达
        main.Width = 720;
        main.Height = 560;
        SettleLayout(main);
        var editorRect720 = Bounds(editorSurface, root);
        var cancelRect720 = Bounds(cancel, root);
        var saveRect720 = Bounds(save, root);
        var timeRect720 = Bounds(timeBox, root);
        check(timeRect720.Right <= editorRect720.Right + GeometryTolerance &&
              saveRect720.Right <= editorRect720.Right + GeometryTolerance &&
              Math.Abs(cancelRect720.Top - saveRect720.Top) <= GeometryTolerance,
            $"AC1: 720x560 下原位编辑卡控件不应溢出或错行（editor={editorRect720}, time={timeRect720}, cancel={cancelRect720}, save={saveRect720}）");
        capture("04-inline-edit-720");

        main.Width = 864;
        main.Height = 1000;
        SettleLayout(main);

        // 4. 切换编辑到第二项「插画展闭幕」：原位编辑卡应随之迁移到第二项正下方
        var secondEdit = VisualDescendants<Button>(secondRow).Single(b => Equals(b.Content, "编辑"));
        secondEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(rows.Children.IndexOf(editorSurface) == rows.Children.IndexOf(secondRow) + 1 &&
              nameBox.Text == "插画展闭幕",
            "AC1: 切换编辑项时原位编辑卡应移至新目标正下方并回填目标名称");

        // 修改草稿后点击取消：退出编辑回到列表底部折叠新增，原记录不变，焦点返回合法控件
        nameBox.Text = "将被取消的修改";
        cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(!IsDescendant(editorSurface, rows) && !timeBox.IsVisible &&
              Bounds(list, root).Bottom <= Bounds(editorSurface, root).Top + GeometryTolerance &&
              main.EditingCountdownId is null,
            "AC1: 取消原位编辑后编辑器应归位底部并折叠");
        check(workspace.Snapshot.Settings.Countdowns.Any(c => c.Name == "插画展闭幕") &&
              workspace.Snapshot.Settings.Countdowns.All(c => c.Name != "将被取消的修改"),
            "AC1: 取消原位编辑不得改写已保存记录");
        check(Keyboard.FocusedElement is Control { IsVisible: true, IsEnabled: true } focusedAfterCancel &&
              KeyboardFocusPolicy.KeyboardFocusDrawnOnce(focusedAfterCancel),
            $"AC1: 取消编辑后焦点应落回合法可见控件且仅一层焦点框（focused={Keyboard.FocusedElement}）");
    }

    private static void VerifyValidationErrorsAndConsistency(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var nameBox = Get<TextBox>("CountdownName");
        var datePicker = Get<DatePicker>("CountdownDate");
        var timeBox = Get<TextBox>("CountdownTime");
        var save = Get<Button>("SaveCountdownButton");
        var cancel = Get<Button>("CancelCountdownEdit");
        var nameError = Get<TextBlock>("CountdownNameError");
        var dateError = Get<TextBlock>("CountdownDateError");
        var timeError = Get<TextBlock>("CountdownTimeError");
        var message = Get<TextBlock>("CountdownMessage");
        var rows = Get<StackPanel>("CountdownRows");
        var editorSurface = Get<Border>("CountdownEditorSurface");
        var customRadio = Get<RadioButton>("CountdownReminderCustomRadio");

        // 准备一条带相对提醒（提前 120 分钟）的未来倒计时（目标 = now + 3 小时，触发 = now + 1 小时）
        var relativeTargetUtc = clock.UtcNow.AddHours(3);
        var relativeRule = new CountdownRelativeReminderRule("rel-rule-390", 120);
        Apply(workspace, new SaveCountdownChange(
            null,
            "Alpha-相对提醒",
            relativeTargetUtc,
            Array.Empty<string>(),
            new ReminderRule[] { relativeRule }), main.Dispatcher);
        SettleLayout(main);
        var relativeRecord = workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == "Alpha-相对提醒");

        // 1. 底部折叠态提交今日过去时刻 -> 必须拒绝、自动展开并聚焦 CountdownTime，且零落盘
        var commitsBefore = files.CommitCount;
        var beijingNow = ChinaStandardTime.ToBeijingTime(clock.UtcNow);
        nameBox.Text = "今日已过时刻";
        datePicker.SelectedDate = beijingNow.Date;
        timeBox.Text = beijingNow.AddMinutes(-5).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        SettleLayout(main);
        check(!timeBox.IsVisible, "AC2: 前置条件——底部新增应处于折叠态");
        Click(main, save);
        check(timeBox.IsVisible && timeError.IsVisible && InputErrorState.GetHasError(timeBox) &&
              timeBox.IsKeyboardFocused && files.CommitCount == commitsBefore &&
              nameBox.Text == "今日已过时刻",
            $"AC2: 今日过去时刻提交未自动展开并聚焦截止时刻错误（timeVis={timeBox.IsVisible}, errVis={timeError.IsVisible}, focused={timeBox.IsKeyboardFocused}, commits={files.CommitCount - commitsBefore}）");
        check(Bounds(timeError, editorSurface).Top >= Bounds(timeBox, editorSurface).Bottom - GeometryTolerance,
            "AC2: 过去时刻错误提示必须靠近截止时刻字段下方");
        capture("05-error-past-time");

        // 2. 提交过去日期 -> 归因到 CountdownDateError 并聚焦 CountdownDate
        datePicker.SelectedDate = beijingNow.Date.AddDays(-1);
        timeBox.Text = "23:59:59";
        SettleLayout(main);
        Click(main, save);
        check(dateError.IsVisible && InputErrorState.GetHasError(datePicker) &&
              datePicker.IsKeyboardFocusWithin && files.CommitCount == commitsBefore &&
              nameBox.Text == "今日已过时刻",
            $"AC2: 过去日期提交未在日期字段旁报错并聚焦（dateErr={dateError.IsVisible}, focused={datePicker.IsKeyboardFocusWithin}）");

        // 3. 大小写无关重名（新建与编辑态均检查）-> 归因到 CountdownNameError 并聚焦 CountdownName
        nameBox.Text = "alpha-相对提醒";
        datePicker.SelectedDate = beijingNow.Date.AddDays(5);
        timeBox.Text = "12:00:00";
        SettleLayout(main);
        Click(main, save);
        check(nameError.IsVisible && InputErrorState.GetHasError(nameBox) &&
              nameBox.IsKeyboardFocused && files.CommitCount == commitsBefore &&
              nameBox.Text == "alpha-相对提醒",
            $"AC2: 重名提交必须在名称字段旁报错并聚焦 CountdownName（nameErr={nameError.IsVisible}, hasError={InputErrorState.GetHasError(nameBox)}, focused={nameBox.IsKeyboardFocused}）");
        capture("06-error-duplicate-name");

        // 清空并进入「Alpha-相对提醒」的原位编辑
        cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var relEditBtn = VisualDescendants<Button>(rows).Single(b =>
            Equals(b.Tag, relativeRecord.Id) && Equals(b.Content, "编辑"));
        relEditBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 4. 编辑态空名称 -> CountdownNameError + 聚焦，原记录与规则不变
        nameBox.Text = "   ";
        SettleLayout(main);
        Click(main, save);
        check(nameError.IsVisible && InputErrorState.GetHasError(nameBox) &&
              nameBox.IsKeyboardFocused && files.CommitCount == commitsBefore &&
              workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id).Name == "Alpha-相对提醒",
            "AC2: 编辑态空名称应在名称旁报错、聚焦且原记录不变");

        // 5. 编辑态改名撞上已有记录「周末去看海」 -> CountdownNameError + 聚焦，原记录不变
        nameBox.Text = "周末去看海";
        SettleLayout(main);
        Click(main, save);
        check(nameError.IsVisible && InputErrorState.GetHasError(nameBox) &&
              nameBox.IsKeyboardFocused && files.CommitCount == commitsBefore,
            "AC2: 编辑态重名应在名称旁报错并聚焦");

        // 恢复原名（允许与自身同名），把目标前移到 now + 30min（本身仍在未来，但提前 120min 的相对提醒落到过去！）
        nameBox.Text = "Alpha-相对提醒";
        var movedTooCloseBeijing = ChinaStandardTime.ToBeijingTime(clock.UtcNow.AddMinutes(30));
        datePicker.SelectedDate = movedTooCloseBeijing.Date;
        timeBox.Text = movedTooCloseBeijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        SettleLayout(main);
        var unexpectedRelativeModalOpened = false;
        main.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            foreach (var modal in main.OwnedWindows.OfType<ReminderRulesEditorWindow>().ToArray())
            {
                unexpectedRelativeModalOpened = true;
                modal.Close();
            }
        }));
        Click(main, save);

        var persistedAfterRelErr = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id);
        var hasInlineRelError = (timeError.IsVisible && InputErrorState.GetHasError(timeBox) && timeBox.IsKeyboardFocused) ||
                                (dateError.IsVisible && InputErrorState.GetHasError(datePicker) && datePicker.IsKeyboardFocusWithin);
        check(!unexpectedRelativeModalOpened && hasInlineRelError && !string.IsNullOrWhiteSpace(message.Text) &&
              main.EditingCountdownId == relativeRecord.Id &&
              timeBox.Text == movedTooCloseBeijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture) &&
              customRadio.IsVisible && customRadio.IsEnabled &&
              files.CommitCount == commitsBefore &&
              persistedAfterRelErr.TargetUtc == relativeTargetUtc &&
              persistedAfterRelErr.ReminderRules.Count == 1 &&
              persistedAfterRelErr.ReminderRules[0] is CountdownRelativeReminderRule { Id: "rel-rule-390", OffsetMinutesBefore: 120 },
            $"AC2: 变更目标使相对提醒落到过去时必须保留原目标与规则、保留草稿并就近聚焦报错且不卡模态窗（modal={unexpectedRelativeModalOpened}, inline={hasInlineRelError}, msg=「{message.Text}」, target={persistedAfterRelErr.TargetUtc:O}）");
        capture("07-error-relative-reminder");

        // 6. 修正为合法未来目标（now + 4 小时，相对提醒 now + 2 小时合法），但先注入落盘写入失败
        var validUpdatedUtc = clock.UtcNow.AddHours(4);
        var validUpdatedBeijing = ChinaStandardTime.ToBeijingTime(validUpdatedUtc);
        nameBox.Text = "Alpha-已修正";
        datePicker.SelectedDate = validUpdatedBeijing.Date;
        timeBox.Text = validUpdatedBeijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        SettleLayout(main);

        var commitsBeforeWriteFail = files.CommitCount;
        files.FailNextWrite = true;
        Click(main, save);
        files.FailNextWrite = false;

        var persistedAfterWriteErr = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id);
        check(message.IsVisible && message.Text.Contains("保存失败", StringComparison.Ordinal) &&
              main.EditingCountdownId == relativeRecord.Id &&
              nameBox.Text == "Alpha-已修正" &&
              timeBox.Text == validUpdatedBeijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture) &&
              files.CommitCount == commitsBeforeWriteFail &&
              workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id).TargetUtc == relativeTargetUtc &&
              persistedAfterWriteErr.TargetUtc == relativeTargetUtc &&
              persistedAfterWriteErr.Name == "Alpha-相对提醒" &&
              persistedAfterWriteErr.ReminderRules.Count == 1,
            $"AC2: 写入失败必须保持内存与磁盘原记录及规则不变，并保留编辑草稿与报错（msg=「{message.Text}」, memTarget={workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id).TargetUtc:O}）");
        capture("08-error-write-failure");

        // 7. 解除写入故障并重试提交：恰好保存一次，主窗、悬浮窗与重新加载三方顺序和剩余时间一致
        var commitsBeforeRetry = files.CommitCount;
        Click(main, save);
        floating.UpdateTime(clock.UtcNow);
        main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
        SettleLayout(main);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        check(files.CommitCount == commitsBeforeRetry + 1,
            $"AC2: 解除写入故障重试应恰好提交一次（delta={files.CommitCount - commitsBeforeRetry}）");
        check(main.EditingCountdownId is null && !IsDescendant(editorSurface, rows),
            "AC2: 重试保存成功后应退出原位编辑并返回底部快速录入");

        var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var expectedOrdered = reloaded.Snapshot.VisibleCountdowns
            .Where(c => c.TargetUtc > clock.UtcNow)
            .ToArray();
        var mainRowTitles = rows.Children.OfType<Border>()
            .Select(card => VisualDescendants<TextBlock>(card)
                .First(t => string.Equals(t.Uid, "CountdownRowTitleText", StringComparison.Ordinal)).Text)
            .ToArray();
        var expectedNames = expectedOrdered.Select(c => c.Name).ToArray();
        var expectedRemaining = expectedOrdered
            .Select(c => CountdownFormatting.FormatRemaining(
                c.TargetUtc,
                clock.UtcNow,
                reloaded.Snapshot.Settings.Preferences.DisplayPrecision))
            .ToArray();
        var mainRemaining = rows.Children.OfType<Border>()
            .Select(card => VisualDescendants<TextBlock>(card)
                .FirstOrDefault(t => t.Tag is MainCountdownBlocksHost)?.Text ?? string.Empty)
            .ToArray();

        check(mainRowTitles.SequenceEqual(expectedNames, StringComparer.Ordinal),
            $"AC2: 主窗与重开顺序不一致（main=[{string.Join(',', mainRowTitles)}], reloaded=[{string.Join(',', expectedNames)}]）");
        check(mainRemaining.SequenceEqual(expectedRemaining, StringComparer.Ordinal),
            $"AC2: 主窗与重开剩余时间不一致（main=[{string.Join(',', mainRemaining)}], reloaded=[{string.Join(',', expectedRemaining)}]）");
        check(floating.FloatingCountdownTexts.SequenceEqual(expectedRemaining, StringComparer.Ordinal),
            $"AC2: 悬浮窗与主窗/重开剩余时间不一致（floating=[{string.Join(',', floating.FloatingCountdownTexts)}], expected=[{string.Join(',', expectedRemaining)}]）");
        var updatedReloaded = reloaded.Snapshot.Settings.Countdowns.Single(c => c.Id == relativeRecord.Id);
        check(updatedReloaded.Name == "Alpha-已修正" &&
              updatedReloaded.TargetUtc == validUpdatedUtc &&
              updatedReloaded.ReminderRules.Single() is CountdownRelativeReminderRule { Id: "rel-rule-390", OffsetMinutesBefore: 120 },
            "AC2: 重开后修正记录名称、目标时刻与相对规则必须完整保留");
        capture("09-after-recovery-success");
    }

    private static void VerifyPointerGeometryDisabledFocusAndReentrancy(
        MainWindow main,
        DesktopWorkspace workspace,
        RecordingFaultFileOperations files,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var nameBox = Get<TextBox>("CountdownName");
        var datePicker = Get<DatePicker>("CountdownDate");
        var timeBox = Get<TextBox>("CountdownTime");
        var save = Get<Button>("SaveCountdownButton");
        var cancel = Get<Button>("CancelCountdownEdit");
        var rows = Get<StackPanel>("CountdownRows");

        // 1. 进入首条的原位编辑态，实测悬停、按下（居中 0.97 缩放 + 底脚 2->1 DIP + 外框与邻行 0 DIP 偏移）、拖出按钮外释放取消
        var firstRow = (Border)rows.Children[0];
        var nextRow = (Border)rows.Children[1];
        var firstEdit = VisualDescendants<Button>(firstRow).Single(b => Equals(b.Content, "编辑"));
        firstEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        save.ApplyTemplate();
        var face = (Border)save.Template.FindName("EnamelFace", save);
        var foot = (Border)save.Template.FindName("EnamelSupport", save);
        var glint = (Border)save.Template.FindName("InnerHighlight", save);
        var contentHost = (Border)save.Template.FindName("SurfaceContentHost", save);
        var ring = (Border)save.Template.FindName("FocusRing", save);

        var saveRectBefore = Bounds(save, root);
        var cancelRectBefore = Bounds(cancel, root);
        var nextRowRectBefore = Bounds(nextRow, root);
        var commitsBeforeDragOut = files.CommitCount;
        nameBox.Text = "拖出取消草稿";
        SettleLayout(main);

        var source = PresentationSource.FromVisual(save) as HwndSource
            ?? throw new InvalidOperationException("SaveCountdownButton 缺少 HWND。");
        var saveCenter = ToClientPoint(source, save, root, save.RenderSize.Width / 2, save.RenderSize.Height / 2);
        var outsidePoint = ToClientPoint(source, cancel, root, -20, -20);

        main.Activate();
        var savedKeys = new byte[256];
        var hasSavedKeys = GetKeyboardState(savedKeys);
        var keys = hasSavedKeys ? (byte[])savedKeys.Clone() : new byte[256];
        SetCapture(source.Handle);
        try
        {
            // 悬停
            SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, PackPoint(saveCenter));
            SettleLayout(main);
            check(save.IsMouseOver && RectClose(Bounds(save, root), saveRectBefore) &&
                  RectClose(Bounds(cancel, root), cancelRectBefore) &&
                  RectClose(Bounds(nextRow, root), nextRowRectBefore),
                "AC3: 真实悬停保存按钮不应引起命中框或相邻行偏移");

            // 按下（在按钮内，同步线程 VK_LBUTTON 状态走 WPF 真实输入管线）
            keys[1] = 0x80;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonDown, MkLButton, PackPoint(saveCenter));
            SettleLayout(main);
            var footPressedDelta = Bounds(foot, root).Bottom - Bounds(face, root).Bottom;
            check(save.IsPressed &&
                  RectClose(Bounds(save, root), saveRectBefore) &&
                  RectClose(Bounds(cancel, root), cancelRectBefore) &&
                  RectClose(Bounds(nextRow, root), nextRowRectBefore) &&
                  Math.Abs(footPressedDelta - 1.0) <= GeometryTolerance &&
                  Math.Abs(contentHost.RenderTransform.Value.M11 - 0.97) < 0.001 &&
                  Math.Abs(contentHost.RenderTransform.Value.M22 - 0.97) < 0.001 &&
                  contentHost.RenderTransformOrigin == new Point(0.5, 0.5) &&
                  face.RenderTransform.Value.IsIdentity,
                $"AC3: 按下态必须居中缩放 0.97、底脚 2->1 DIP 且外框与邻行零偏移（pressed={save.IsPressed}, footDelta={footPressedDelta:F2}, scale={contentHost.RenderTransform.Value.M11:F3}）");
            capture("10-inline-save-pressed");

            // 按住移出按钮外并释放 -> 取消提交且状态复原
            SendMessage(source.Handle, WmMouseMove, MkLButton, PackPoint(outsidePoint));
            SettleLayout(main);
            keys[1] = 0;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonUp, IntPtr.Zero, PackPoint(outsidePoint));
            SettleLayout(main);
        }
        finally
        {
            if (hasSavedKeys)
            {
                SetKeyboardState(savedKeys);
            }

            if (GetCapture() == source.Handle)
            {
                ReleaseCapture();
            }

            SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
            SettleLayout(main);
        }

        var footRestoredDelta = Bounds(foot, root).Bottom - Bounds(face, root).Bottom;
        check(!save.IsPressed &&
              Math.Abs(contentHost.RenderTransform.Value.M11 - 1.0) < 0.001 &&
              Math.Abs(footRestoredDelta - 2.0) <= GeometryTolerance &&
              files.CommitCount == commitsBeforeDragOut &&
              nameBox.Text == "拖出取消草稿" &&
              RectClose(Bounds(save, root), saveRectBefore) &&
              RectClose(Bounds(nextRow, root), nextRowRectBefore),
            $"AC3: 移出按钮释放必须取消提交、复原 1.0 缩放与 2 DIP 底脚且保留草稿（commits={files.CommitCount - commitsBeforeDragOut}, scale={contentHost.RenderTransform.Value.M11:F3}, foot={footRestoredDelta:F2}）");

        // 2. 禁用态不抬升、外框不漂移
        save.IsEnabled = false;
        SettleLayout(main);
        check(!foot.IsVisible && !glint.IsVisible && RectClose(Bounds(save, root), saveRectBefore),
            "AC3: 禁用主按钮必须平面无底脚与高光抬升且外框不变");
        capture("11-inline-save-disabled");
        save.ClearValue(UIElement.IsEnabledProperty);
        SettleLayout(main);

        // 3. 单层 2 DIP 键盘焦点环（无双圈），且取消/保存按键焦点均符合单层策略
        Keyboard.Focus(save);
        FocusVisualState.SetIsKeyboardFocusVisible(save, true);
        SettleLayout(main);
        check(save.IsKeyboardFocused &&
              save.FocusVisualStyle is null &&
              ring.BorderThickness == new Thickness(2) &&
              ring.BorderBrush is SolidColorBrush { Color.A: 255 } &&
              KeyboardFocusPolicy.KeyboardFocusDrawnOnce(save),
            "AC3: 编辑态保存按钮键盘焦点必须为单层 2 DIP 环且无双圈");
        Keyboard.Focus(cancel);
        FocusVisualState.SetIsKeyboardFocusVisible(cancel, true);
        SettleLayout(main);
        check(cancel.IsKeyboardFocused &&
              cancel.FocusVisualStyle is null &&
              KeyboardFocusPolicy.KeyboardFocusDrawnOnce(cancel),
            "AC3: 编辑态取消按钮键盘焦点必须为单层焦点环");

        // 正向对照：真实按下并在按钮内释放 -> 恰好提交一次，焦点落回合法控件且 Tab 可继续移动并只画单层环
        var commitsBeforeInsideClick = files.CommitCount;
        var insideCenter = ToClientPoint(source, save, root, save.RenderSize.Width / 2, save.RenderSize.Height / 2);
        var clickKeys = hasSavedKeys ? (byte[])savedKeys.Clone() : new byte[256];
        SetCapture(source.Handle);
        try
        {
            SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, PackPoint(insideCenter));
            clickKeys[1] = 0x80;
            SetKeyboardState(clickKeys);
            SendMessage(source.Handle, WmLButtonDown, MkLButton, PackPoint(insideCenter));
            SettleLayout(main);
            clickKeys[1] = 0;
            SetKeyboardState(clickKeys);
            SendMessage(source.Handle, WmLButtonUp, IntPtr.Zero, PackPoint(insideCenter));
            SettleLayout(main);
        }
        finally
        {
            if (hasSavedKeys)
            {
                SetKeyboardState(savedKeys);
            }

            if (GetCapture() == source.Handle)
            {
                ReleaseCapture();
            }

            SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
            SettleLayout(main);
        }

        var focusedAfterSave = Keyboard.FocusedElement as Control;
        var movedTab = focusedAfterSave?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) == true;
        SettleLayout(main);
        var tabTargetAfterSave = Keyboard.FocusedElement as Control;
        check(files.CommitCount == commitsBeforeInsideClick + 1 &&
              workspace.Snapshot.Settings.Countdowns.Any(c => c.Name == "拖出取消草稿") &&
              focusedAfterSave is { IsVisible: true, IsEnabled: true } &&
              movedTab &&
              tabTargetAfterSave is { IsVisible: true, IsEnabled: true } &&
              KeyboardFocusPolicy.KeyboardFocusDrawnOnce(tabTargetAfterSave),
            $"AC3: 真实按内释放应恰好提交一次并将焦点落回合法控件且 Tab 仅一层焦点环（commits={files.CommitCount - commitsBeforeInsideClick}, focused={focusedAfterSave}, tabNext={tabTargetAfterSave}）");

        // 4. 重复按键（IsRepeat=true 的 Enter 与 Ctrl+S）与快速连点只提交一次
        var beijingFuture = ChinaStandardTime.ToBeijingTime(BaseUtc).AddDays(20);
        nameBox.Text = "重复回车单次提交";
        datePicker.SelectedDate = beijingFuture.Date;
        timeBox.Text = "10:00:00";
        Keyboard.Focus(nameBox);
        SettleLayout(main);
        var commitsBeforeEnterBurst = files.CommitCount;
        RaisePreviewKeyWithRepeat(nameBox, Key.Enter, ModifierKeys.None, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeEnterBurst &&
              workspace.Snapshot.Settings.Countdowns.All(c => c.Name != "重复回车单次提交"),
            "AC3: 按住 Enter 产生的 IsRepeat 按键不得触发提交");
        RaisePreviewKeyWithRepeat(nameBox, Key.Enter, ModifierKeys.None, isRepeat: false);
        RaisePreviewKeyWithRepeat(nameBox, Key.Enter, ModifierKeys.None, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeEnterBurst + 1 &&
              workspace.Snapshot.Settings.Countdowns.Count(c => c.Name == "重复回车单次提交") == 1 &&
              !Get<TextBlock>("CountdownNameError").IsVisible,
            $"AC3: Enter 后紧跟重复 Enter 应只提交一次且不闪出空名错误（commits={files.CommitCount - commitsBeforeEnterBurst}）");

        nameBox.Text = "重复CtrlS单次提交";
        datePicker.SelectedDate = beijingFuture.Date.AddDays(1);
        timeBox.Text = "11:00:00";
        Keyboard.Focus(nameBox);
        SettleLayout(main);
        var commitsBeforeCtrlSBurst = files.CommitCount;
        RaisePreviewKeyWithRepeat(nameBox, Key.S, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlSBurst, "AC3: 按住 Ctrl+S 的 IsRepeat 不得触发提交");
        RaisePreviewKeyWithRepeat(nameBox, Key.S, ModifierKeys.Control, isRepeat: false);
        RaisePreviewKeyWithRepeat(nameBox, Key.S, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlSBurst + 1 &&
              workspace.Snapshot.Settings.Countdowns.Count(c => c.Name == "重复CtrlS单次提交") == 1 &&
              !Get<TextBlock>("CountdownNameError").IsVisible,
            $"AC3: Ctrl+S 连续激活应只提交一次（commits={files.CommitCount - commitsBeforeCtrlSBurst}）");

        // 快速连点两次 SaveCountdownButton：只提交一次，且不误报空名错误
        nameBox.Text = "快速连点单次提交";
        datePicker.SelectedDate = beijingFuture.Date.AddDays(2);
        timeBox.Text = "12:00:00";
        SettleLayout(main);
        var commitsBeforeDoubleClick = files.CommitCount;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeDoubleClick + 1 &&
              workspace.Snapshot.Settings.Countdowns.Count(c => c.Name == "快速连点单次提交") == 1 &&
              !Get<TextBlock>("CountdownNameError").IsVisible,
            $"AC3: 快速连点保存按钮应只提交一次且不触发虚假空名报错（commits={files.CommitCount - commitsBeforeDoubleClick}, nameErr={Get<TextBlock>("CountdownNameError").IsVisible}）");
    }

    private static void VerifyAnimatedPressReversal(
        ApplicationTheme theme,
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        RecordingFaultFileOperations files,
        string diagnosticPath,
        string assetRoot,
        Action<bool, string> check)
    {
        MainWindow? main = null;
        try
        {
            using var enabledAnim = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
            theme.Apply();
            main = CreateMainWindow(workspace, calendar, diagnosticPath, assetRoot);
            main.Show();
            main.Activate();
            SettleLayout(main);

            var save = (Button)main.FindName("SaveCountdownButton");
            var root = (FrameworkElement)main.Content;
            save.ApplyTemplate();
            var contentHost = (Border)save.Template.FindName("SurfaceContentHost", save);
            var boxBefore = Bounds(save, root);
            var commitsBefore = files.CommitCount;

            var source = PresentationSource.FromVisual(save) as HwndSource
                ?? throw new InvalidOperationException("动效反向探针缺少 HWND。");
            var inside = ToClientPoint(source, save, root, save.RenderSize.Width / 2, save.RenderSize.Height / 2);
            var outside = ToClientPoint(source, save, root, -30, -30);

            var savedAnimKeys = new byte[256];
            var hasSavedAnimKeys = GetKeyboardState(savedAnimKeys);
            var animKeys = hasSavedAnimKeys ? (byte[])savedAnimKeys.Clone() : new byte[256];
            SetCapture(source.Handle);
            try
            {
                SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, PackPoint(inside));
                animKeys[1] = 0x80;
                SetKeyboardState(animKeys);
                SendMessage(source.Handle, WmLButtonDown, MkLButton, PackPoint(inside));
                // 在 100ms 按压动效中途立即移出并释放，验证从当前帧平滑反向复原且不提交
                _ = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 60, () =>
                    contentHost.RenderTransform.Value.M11 < 0.999);
                SendMessage(source.Handle, WmMouseMove, MkLButton, PackPoint(outside));
                animKeys[1] = 0;
                SetKeyboardState(animKeys);
                SendMessage(source.Handle, WmLButtonUp, IntPtr.Zero, PackPoint(outside));
            }
            finally
            {
                if (hasSavedAnimKeys)
                {
                    SetKeyboardState(savedAnimKeys);
                }

                if (GetCapture() == source.Handle)
                {
                    ReleaseCapture();
                }

                SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
            }

            var restored = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                !save.IsPressed &&
                Math.Abs(contentHost.RenderTransform.Value.M11 - 1.0) < 0.001 &&
                Math.Abs(contentHost.RenderTransform.Value.M22 - 1.0) < 0.001, 600);
            check(restored && files.CommitCount == commitsBefore && RectClose(Bounds(save, root), boxBefore),
                $"AC3: 按压快速反向移出释放未干净复原到 1.0 或误提交（restored={restored}, commits={files.CommitCount - commitsBefore}）");
        }
        finally
        {
            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
        }
    }

    private static void Click(MainWindow main, Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static bool RaisePreviewKeyWithRepeat(UIElement target, Key key, ModifierKeys modifiers, bool isRepeat)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        if (isRepeat)
        {
            var setRepeat = typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
            if (setRepeat is not null)
            {
                setRepeat.Invoke(args, [true]);
            }
            else
            {
                var field = typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs.IsRepeat 以测试重复按键。");
                field.SetValue(args, true);
            }
        }

        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string diagnosticPath,
        string assetRoot) =>
        new(workspace, new DiagnosticLogger(diagnosticPath), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };

    private static FloatingWindow CreateFloatingWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string assetRoot) =>
        new(workspace, calendar, new NoopManagerHost(), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };

    private static Point ToClientPoint(HwndSource source, FrameworkElement target, Visual root, double localX, double localY)
    {
        var logical = target.TransformToAncestor(root).Transform(new Point(localX, localY));
        return source.CompositionTarget.TransformToDevice.Transform(logical);
    }

    private static IntPtr PackPoint(Point devicePoint)
    {
        var x = unchecked((ushort)(short)(int)Math.Round(devicePoint.X));
        var y = unchecked((ushort)(short)(int)Math.Round(devicePoint.Y));
        return new IntPtr((y << 16) | x);
    }

    private static bool RectClose(Rect a, Rect b) =>
        Math.Abs(a.Left - b.Left) <= GeometryTolerance &&
        Math.Abs(a.Top - b.Top) <= GeometryTolerance &&
        Math.Abs(a.Width - b.Width) <= GeometryTolerance &&
        Math.Abs(a.Height - b.Height) <= GeometryTolerance;

    private static bool IsDescendant(DependencyObject candidate, DependencyObject ancestor)
    {
        for (var current = candidate; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] lpKeyState);

    private sealed class NoopManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace) { }
        public void RevealPreferences(WorkspaceKind workspace) { }
        public bool RevealNoteEditor(string noteId) => false;
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFaultFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsFullPath = Path.GetFullPath(settingsPath);

        public bool FailNextWrite { get; set; }
        public int CommitCount { get; private set; }

        private bool IsPrimarySettingsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _settingsFullPath, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
                    ? SettingsPathState.Occupied
                    : SettingsPathState.RegularFile;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return SettingsPathState.Absent;
            }
        }

        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);
        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public void WriteUtf8NoBomText(string path, string content)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Move(sourcePath, destinationPath, overwrite);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void DeleteFile(string path) => File.Delete(path);
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);

        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
    }
}
