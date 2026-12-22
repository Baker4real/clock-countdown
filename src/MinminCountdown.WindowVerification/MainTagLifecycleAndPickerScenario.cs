using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using WpfPath = System.Windows.Shapes.Path;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #394：标签从选色、关联到改名和解除关联（稿 24、26 · 故事 12、18、22、33）。
// 覆盖：四色轮换与指针/键盘新建及行内改色、五处颜色一致、历史色不迁移、系统高对比不回写与悬停/选中区分、
// 倒计时/便签四处编辑入口共享多选面板、0/1/2/3+/5长名摘要不挤占动作、Esc 返焦不取消编辑、
// 空名/重名/写失败保留输入与关联、改名同步与删除只解除关联、长名称+5标签+两窗重开+纯键盘路径与 144 DPI 实拍。
internal static class MainTagLifecycleAndPickerScenario
{
    private const double GeometryTolerance = 0.5;
    private const uint WmMouseMove = 0x0200;
    private const uint WmMouseLeave = 0x02A3;

    // 2026-07-17 16:31:24 +08:00（北京时间），对齐 PRD #377 基准时刻
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    private static readonly string[] PaletteNames = ["暖白色", "蜜桃色", "便签黄色", "珊瑚色"];
    private static readonly string[] PaletteHexes = ["#FFF7E8", "#FBAE90", "#FEF5DC", "#F9DFDB"];
    private const string HistoricalColorHex = "#A8C7E8";
    private const string LongTagName30 = "超长标签名称用于验证多选摘要与五标签芯片换行绝不挤占操作按钮";

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Window: Color.FromRgb(8, 12, 20),
        WindowText: Colors.White,
        Control: Color.FromRgb(22, 32, 48),
        ControlText: Colors.White,
        Highlight: Colors.Yellow,
        HighlightText: Colors.Black,
        GrayText: Colors.Silver);

    private static readonly ApplicationTheme.SystemContrastPalette LightHighContrast = new(
        Window: Colors.White,
        WindowText: Colors.Black,
        Control: Color.FromRgb(235, 238, 244),
        ControlText: Colors.Black,
        Highlight: Color.FromRgb(0x37, 0x00, 0x6E),
        HighlightText: Colors.White,
        GrayText: Color.FromRgb(0x60, 0x00, 0x00));

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"tag-lifecycle-394-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-tag-lifecycle-394"));
        var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
        var failures = new List<string>();
        var measurements = new List<string>();
        var capturedPaths = new List<string>();

        void Check(bool condition, string message)
        {
            if (!condition)
            {
                failures.Add(message);
            }
        }

        MainWindow? main = null;
        FloatingWindow? floating = null;
        try
        {
            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(settingsPath);
            var store = new SettingsStore(clock: clock, fileOperations: files);
            var workspace = DesktopWorkspace.Load(settingsPath, store);

            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main = CreateMainWindow(workspace, calendar, settingsPath + ".jsonl", effectiveAssetRoot);
                floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
                using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
                main.Width = 864;
                main.Height = 1000;
                main.Show();
                main.Activate();
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                SettleLayout(main);

                floating.Show();
                floating.UpdateTime(clock.UtcNow);
                SettleFloating(floating);

                var root = (FrameworkElement)main.Content;
                string Capture(string id, Popup? openPopup = null, double dpi = 144.0)
                {
                    var file = CaptureFrame(root, openPopup, output.FullName, id, dpi, Check);
                    capturedPaths.Add(file);
                    return file;
                }

                // AC1：四色轮换、指针/键盘新建与行内改色、颜色一致性、历史色不迁移、高对比悬停 vs 选中与不回写
                var fixture = VerifyAc1PaletteRecolorConsistencyAndHighContrast(
                    main,
                    floating,
                    workspace,
                    settingsPath,
                    files,
                    Check,
                    measurements,
                    Capture);

                // AC2：倒计时与便签四处入口共享多选面板、0/1/2/3+/5长名摘要规则、不挤占动作、Esc 返焦不取消编辑
                VerifyAc2SharedPickerSummaryGeometryAndEscape(
                    main,
                    workspace,
                    fixture,
                    root,
                    Check,
                    measurements,
                    Capture);

                // AC3：空名/重名/写失败兜底、纯键盘改名同步、删除只解除关联、5 标签芯片与两窗重开一致性
                VerifyAc3ErrorsRenameSyncUnlinkAndReopen(
                    main,
                    floating,
                    workspace,
                    settingsPath,
                    clock,
                    files,
                    calendar,
                    effectiveAssetRoot,
                    fixture,
                    root,
                    Check,
                    measurements,
                    Capture);

                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
                floating = null;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
                main = null;
            }

            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            File.WriteAllLines(
                Path.Combine(output.FullName, "summary.txt"),
                failures.Count == 0 ? ["PASS"] : failures);
            Console.Error.WriteLine($"MAIN_TAG_LIFECYCLE_394_DIR={output.FullName}");
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        catch (Exception ex)
        {
            var detail = $"标签生命周期场景异常：{ex.GetType().Name}: {ex.Message} | {ex.StackTrace}";
            failures.Add(detail);
            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            File.WriteAllLines(Path.Combine(output.FullName, "summary.txt"), failures);
            Console.Error.WriteLine($"MAIN_TAG_LIFECYCLE_394_DIR={output.FullName}");
            Console.Error.WriteLine(detail);
            return (false, string.Join(" | ", failures));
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
            DeleteSettingsFiles(settingsPath);
            if (File.Exists(settingsPath + ".jsonl"))
            {
                File.Delete(settingsPath + ".jsonl");
            }
        }
    }

    private static TagFixtureIds VerifyAc1PaletteRecolorConsistencyAndHighContrast(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        RecordingFaultFileOperations files,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var popup = Required<Popup>(main, "TagManagerPopup");
        var trigger = Required<Button>(main, "TagManagerButton");
        var newTagInput = Required<TextBox>(main, "NewTagInput");
        var createButton = Required<Button>(main, "CreateTagButton");
        var managerRows = Required<Panel>(main, "TagManagerRows");

        OpenTagManager(main, popup, trigger, newTagInput, check, "AC1");
        var radios = GetCreationColorRadios(popup);
        check(radios.Length == 4, $"AC1: 新建色板应为 4 个单选圆点（actual={radios.Length}）");
        for (var i = 0; i < Math.Min(4, radios.Length); i++)
        {
            var radio = radios[i];
            radio.ApplyTemplate();
            var name = AutomationProperties.GetName(radio);
            var peerName = UIElementAutomationPeer.CreatePeerForElement(radio)?.GetName();
            var mark = radio.Template?.FindName("SelectedMark", radio) as WpfPath;
            check(name == PaletteNames[i] && peerName == PaletteNames[i],
                $"AC1: 第 {i + 1} 枚色点应具备可读中文名 {PaletteNames[i]}（actual={name}/{peerName}）");
            check(mark is not null, $"AC1: 色点 {PaletteNames[i]} 应具备非颜色选中标记 SelectedMark");
        }

        // 1) 四色轮换：0->暖白，1->蜜桃，2->便签黄，3->珊瑚，4->回绕暖白
        check(radios[0].IsChecked == true && IsSelectedMarkVisible(radios[0]) && !IsSelectedMarkVisible(radios[1]),
            "AC1: 0 个标签时默认选中暖白色且显示选中标记");

        // 创建第 1 个标签（生活 -> 暖白，默认轮换）
        CreateTagViaManager(main, newTagInput, createButton, "生活", viaEnter: true);
        var lifeTag = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "生活");
        check(ColorsEqual(lifeTag.Color, PaletteHexes[0]), $"AC1: 第 1 个标签应保存暖白（actual={lifeTag.Color}）");
        check(radios[1].IsChecked == true && IsSelectedMarkVisible(radios[1]),
            "AC1: 创建 1 个标签后应轮换到蜜桃色");

        // 创建第 2 个标签（Work -> 指针改选珊瑚 #F9DFDB）
        check(WindowValidationInput.ClickForFocusValidation(radios[3]) && radios[3].IsChecked == true,
            "AC1: 指针点击应选中珊瑚色");
        CreateTagViaManager(main, newTagInput, createButton, "Work", viaEnter: false);
        var workTag = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "Work");
        check(ColorsEqual(workTag.Color, PaletteHexes[3]), $"AC1: 指针改色后应保存珊瑚色（actual={workTag.Color}）");
        check(radios[2].IsChecked == true, "AC1: 创建 2 个标签后默认应轮换到便签黄色");

        // 创建第 3 个标签（30 字长名称 -> 纯键盘方向键+Enter 改选蜜桃 #FBAE90）
        Keyboard.Focus(radios[2]);
        SettleLayout(main);
        WindowValidationInput.RaiseKey(radios[2], Key.Left);
        SettleLayout(main);
        check(radios[1].IsChecked == true && radios[1].IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(radios[1]),
            "AC1: 键盘 Left 应从便签黄切换到蜜桃并显示单层焦点环");
        // 再用 Right -> Enter 测试 Enter 选中
        WindowValidationInput.RaiseKey(radios[1], Key.Right);
        SettleLayout(main);
        check(radios[2].IsChecked == true, "AC1: 键盘 Right 应切回便签黄色");
        Keyboard.Focus(radios[1]);
        SettleLayout(main);
        WindowValidationInput.RaiseKey(radios[1], Key.Enter);
        SettleLayout(main);
        check(radios[1].IsChecked == true, "AC1: 聚焦色点按 Enter 应选中蜜桃色");
        CreateTagViaManager(main, newTagInput, createButton, LongTagName30, viaEnter: true);
        var longTag = workspace.Snapshot.Settings.Tags.Single(t => t.Name == LongTagName30);
        check(ColorsEqual(longTag.Color, PaletteHexes[1]), $"AC1: 键盘改色后 30 字长标签应保存蜜桃色（actual={longTag.Color}）");
        check(radios[3].IsChecked == true, "AC1: 创建 3 个标签后默认应轮换到珊瑚色");

        // 创建第 4 个标签（旅行 -> 键盘 Space 改选便签黄 #FEF5DC）
        Keyboard.Focus(radios[2]);
        SettleLayout(main);
        WindowValidationInput.RaiseKey(radios[2], Key.Space);
        SettleLayout(main);
        check(radios[2].IsChecked == true, "AC1: 聚焦色点按 Space 应选中便签黄色");
        CreateTagViaManager(main, newTagInput, createButton, "旅行", viaEnter: false);
        var travelTag = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "旅行");
        check(ColorsEqual(travelTag.Color, PaletteHexes[2]), $"AC1: 旅行标签应保存便签黄色（actual={travelTag.Color}）");
        check(radios[0].IsChecked == true, "AC1: 4 个标签后默认色应回绕到暖白色");

        // 预置第 5 个历史颜色标签（#A8C7E8），验证绝不自动迁移
        Apply(workspace, new CreateTagChange("历史蓝标", HistoricalColorHex), main.Dispatcher);
        SettleLayout(main);
        var historicalTag = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "历史蓝标");
        check(ColorsEqual(historicalTag.Color, HistoricalColorHex), "AC1: 历史标签颜色不得被默认色板自动迁移");

        // 预置倒计时与便签记录，关联这 5 个标签，用于检查跨界面颜色一致
        var fiveTagIds = new[] { longTag.Id, lifeTag.Id, workTag.Id, travelTag.Id, historicalTag.Id };
        Apply(workspace, new SaveCountdownChange(
            null,
            "周末去看海",
            CountdownFormatting.ToUtc(new DateTime(2026, 7, 19), 9, 0, 0),
            fiveTagIds,
            Array.Empty<ReminderRule>()), main.Dispatcher);
        Apply(workspace, new SaveNoteChange(
            null,
            "回家路上取冲洗好的照片，记得核对五标签颜色同步。",
            new DateTime(2026, 7, 17),
            false,
            fiveTagIds,
            Array.Empty<ReminderRule>()), main.Dispatcher);
        SettleLayout(main);
        var countdownId = workspace.Snapshot.Settings.Countdowns.Single().Id;
        var noteId = workspace.Snapshot.Settings.Notes.Single().Id;

        // 2) 编辑已有标签改色（指针 + 纯键盘）：先测历史标签展开不选中任何默认色点且不改写原色
        var histRow = FindTagRowByTagId(managerRows, historicalTag.Id);
        var histColorBtn = RowColorButton(histRow);
        check(histColorBtn is not null && AutomationProperties.GetName(histColorBtn).Contains("历史蓝标", StringComparison.Ordinal),
            "AC1: 已有标签行应提供带标签名称与当前颜色的改色按钮");
        if (histColorBtn is not null)
        {
            histColorBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            var histChoices = RowColorChoiceToggles(histRow);
            check(histChoices.Length == 4 && histChoices.All(choice => choice.IsVisible && choice.IsChecked != true),
                "AC1: 历史色标签展开行内色板时 4 枚默认色点均不应被误标为选中，避免迁移历史色");
            // 再次点击收起，不改变历史色
            histColorBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            check(ColorsEqual(ReadPersistedTag(settingsPath, historicalTag.Id).Color, HistoricalColorHex),
                "AC1: 仅展开/收起历史标签色板不得修改历史颜色");
        }

        // 用指针点击把 Work 从珊瑚(#F9DFDB)改为蜜桃(#FBAE90)
        var workRow = FindTagRowByTagId(managerRows, workTag.Id);
        var workColorBtn = RowColorButton(workRow);
        check(workColorBtn is not null, "AC1: Work 标签行应提供改色按钮");
        if (workColorBtn is not null)
        {
            workColorBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            // 实拍 01：稿 24 标签管理弹层（含 4 色点选中带勾 + 5 行 + 展开某行改色面板）
            capture("01-tag-manager-draft24-144dpi", popup, 144.0);
            var workChoices = RowColorChoiceToggles(workRow);
            check(workChoices.Length == 4 && workChoices[3].IsChecked == true,
                "AC1: Work 展开行内色板时当前珊瑚色点应标为选中");
            workChoices[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            check(ColorsEqual(ReadPersistedTag(settingsPath, workTag.Id).Color, PaletteHexes[1]),
                $"AC1: 指针编辑已有标签色后应落盘保存蜜桃色（actual={ReadPersistedTag(settingsPath, workTag.Id).Color}）");
        }

        // 用纯键盘把 旅行 从便签黄(#FEF5DC)改为珊瑚(#F9DFDB)
        var travelRow = FindTagRowByTagId(managerRows, travelTag.Id);
        var travelColorBtn = RowColorButton(travelRow);
        if (travelColorBtn is not null)
        {
            Keyboard.Focus(travelColorBtn);
            SettleLayout(main);
            travelColorBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            var travelChoices = RowColorChoiceToggles(travelRow);
            check(travelChoices.Length == 4 && travelChoices[2].IsKeyboardFocused,
                "AC1: 展开旅行行内色板后焦点应落在当前颜色便签黄色点");
            // 方向键向右 1 步：便签黄(2) -> 珊瑚(3)，再按 Enter 提交
            WindowValidationInput.RaiseKey(travelChoices[2], Key.Right);
            SettleLayout(main);
            check(travelChoices[3].IsKeyboardFocused, "AC1: 行内色板方向键应移动焦点至珊瑚色点");
            WindowValidationInput.RaiseKey(travelChoices[3], Key.Enter);
            SettleLayout(main);
            check(ColorsEqual(ReadPersistedTag(settingsPath, travelTag.Id).Color, PaletteHexes[3]),
                $"AC1: 键盘编辑已有标签色后应落盘保存珊瑚色（actual={ReadPersistedTag(settingsPath, travelTag.Id).Color}）");
        }

        // 行内改色遇模拟磁盘写入失败：就近行内报错且不改色
        var travelRowBeforeFail = FindTagRowByTagId(managerRows, travelTag.Id);
        var travelColorBtnBeforeFail = RowColorButton(travelRowBeforeFail);
        if (travelColorBtnBeforeFail is not null)
        {
            travelColorBtnBeforeFail.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            var choices = RowColorChoiceToggles(travelRowBeforeFail);
            files.FailNextWrite = true;
            try
            {
                choices[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                SettleLayout(main);
            }
            finally
            {
                files.FailNextWrite = false;
            }

            var rowError = RowError(travelRowBeforeFail);
            check(rowError.IsVisible && !string.IsNullOrWhiteSpace(rowError.Text) &&
                  ColorsEqual(ReadPersistedTag(settingsPath, travelTag.Id).Color, PaletteHexes[3]),
                $"AC3: 行内改色写盘失败应贴行报错并保留原色（error='{rowError.Text}'）");
            // 关层再重开，确认错误自动清除且高对比截屏无残留历史报错
            PopupMotionBehavior.Close(popup, immediate: true);
            SettleLayout(main);
            OpenTagManager(main, popup, trigger, newTagInput, check, "AC1-高对比前重开");
            radios = GetCreationColorRadios(popup);
        }

        // 3) 高对比度下「悬停 vs 选中」红线实测（标签管理色点 + 行内色点 + 标签多选器列表项 + 筛选芯片），且不回写磁盘/内存颜色
        var colorsBeforeHc = workspace.Snapshot.Settings.Tags.ToDictionary(t => t.Id, t => t.Color, StringComparer.OrdinalIgnoreCase);
        var diskColorsBeforeHc = DesktopWorkspace.Load(settingsPath).Snapshot.Settings.Tags
            .ToDictionary(t => t.Id, t => t.Color, StringComparer.OrdinalIgnoreCase);

        using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            hc.ChangeColors(DarkHighContrast);
            SettleLayout(main);
            SettleFloating(floating);

            // 3a) 标签管理 4 色点：选中(radios[1]或当前选中) vs 悬停未选
            var checkedRadio = radios.Single(r => r.IsChecked == true);
            var uncheckedRadio = radios.First(r => r.IsChecked != true);
            Keyboard.Focus(newTagInput);
            SettleLayout(main);

            var checkedVisual = InspectColorDotState(checkedRadio, DarkHighContrast);
            var uncheckedRestVisual = InspectColorDotState(uncheckedRadio, DarkHighContrast);
            check(checkedVisual.HasSelectionHighlight && checkedVisual.SelectedMarkVisible && !checkedVisual.HasHoverRing,
                $"AC1(HC): 已选色点常态应有 Highlight 选中环与可见对勾（{checkedVisual}）");
            check(!uncheckedRestVisual.HasSelectionHighlight && !uncheckedRestVisual.SelectedMarkVisible && !uncheckedRestVisual.HasHoverRing,
                $"AC1(HC): 未选色点常态不应有 Highlight 环或对勾（{uncheckedRestVisual}）");

            WithPopupPointerHover(main, uncheckedRadio, () =>
            {
                var hoveredVisual = InspectColorDotState(uncheckedRadio, DarkHighContrast);
                measurements.Add($"HC_ColorDot: selected={checkedVisual}; hoveredUnselected={hoveredVisual}");
                check(uncheckedRadio.IsMouseOver, "AC1(HC): 未选色点应进入真实指针悬停态");
                check(!hoveredVisual.HasSelectionHighlight && !hoveredVisual.SelectedMarkVisible &&
                      hoveredVisual.HasHoverWindowTextRing && hoveredVisual.DotBorderThickness >= 2.0,
                    $"AC1(HC): 高对比悬停未选色点必须与选中态截然区分（不可复用 Highlight 选中环或对勾：{hoveredVisual}）");
                capture("05-tag-high-contrast-hover-vs-selected-144dpi", popup, 144.0);
            });

            // 悬停已选色点时，不得擦除选中环与对勾
            WithPopupPointerHover(main, checkedRadio, () =>
            {
                var hoveredCheckedVisual = InspectColorDotState(checkedRadio, DarkHighContrast);
                check(hoveredCheckedVisual.HasSelectionHighlight && hoveredCheckedVisual.SelectedMarkVisible && hoveredCheckedVisual.HasHoverWindowTextRing,
                    $"AC1(HC): 悬停已选色点应保留 Highlight 选中环与对勾并叠加悬停环（{hoveredCheckedVisual}）");
            });

            // 关闭标签管理，切到浅色高对比再测 TagSelector 多选列表项「悬停 vs 选中」
            PopupMotionBehavior.Close(popup, immediate: true);
            SettleLayout(main);

            var countdownTags = Required<TagSelector>(main, "CountdownTags");
            main.SetCountdownEditorExpanded(true);
            countdownTags.SetSelection([lifeTag.Id]);
            SettleLayout(main);
            countdownTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.WaitUntil(main.Dispatcher, () => countdownTags.IsPopupOpen, 1000);
            SettleLayout(main);

            var pickerChecks = VisualDescendants<CheckBox>(countdownTags.Popup.Child).ToArray();
            var selectedCheck = pickerChecks.Single(c => string.Equals(c.Uid, lifeTag.Id, StringComparison.OrdinalIgnoreCase));
            var unselectedCheck = pickerChecks.Single(c => string.Equals(c.Uid, workTag.Id, StringComparison.OrdinalIgnoreCase));
            Keyboard.Focus(countdownTags.PopupInitialFocus);
            SettleLayout(main);

            var selItemVisual = InspectPickerCheckBoxState(selectedCheck, DarkHighContrast);
            var unselRestVisual = InspectPickerCheckBoxState(unselectedCheck, DarkHighContrast);
            check(selItemVisual.BoxIsHighlight && selItemVisual.TickVisible && selItemVisual.RowBorderIsHighlight,
                $"AC1(HC): 标签多选器已选项应具备 Highlight 勾选框、HighlightText 勾号与 Highlight 行边框（{selItemVisual}）");
            check(!unselRestVisual.BoxIsHighlight && !unselRestVisual.TickVisible && !unselRestVisual.RowBorderIsHighlight,
                $"AC1(HC): 标签多选器未选项常态不应使用 Highlight（{unselRestVisual}）");

            WithPopupPointerHover(main, unselectedCheck, () =>
            {
                var hoverItemVisual = InspectPickerCheckBoxState(unselectedCheck, DarkHighContrast);
                measurements.Add($"HC_PickerItem: selected={selItemVisual}; hoveredUnselected={hoverItemVisual}");
                check(unselectedCheck.IsMouseOver, "AC1(HC): 多选面板未选项应进入真实指针悬停态");
                check(!hoverItemVisual.BoxIsHighlight && !hoverItemVisual.TickVisible && !hoverItemVisual.RowBorderIsHighlight &&
                      hoverItemVisual.RowBackgroundIsControl && hoverItemVisual.RowBorderIsWindowText,
                    $"AC1(HC): 高对比悬停多选未选项应使用 Control 底+WindowText 边且无 Highlight/无勾号，与选中截然区分（{hoverItemVisual}）");
                capture("06-tag-picker-high-contrast-hover-vs-selected-144dpi", countdownTags.Popup, 144.0);
            });

            // 切浅色高对比再复验一次（确保动态换色同步）
            hc.ChangeColors(LightHighContrast);
            SettleLayout(main);
            var lightSelVisual = InspectPickerCheckBoxState(selectedCheck, LightHighContrast);
            check(lightSelVisual.BoxIsHighlight && lightSelVisual.TickVisible && lightSelVisual.RowBorderIsHighlight,
                $"AC1(HC-Light): 浅色高对比下选中项应立即切换为浅色系统 Highlight 角色（{lightSelVisual}）");

            PopupMotionBehavior.Close(countdownTags.Popup, immediate: true);
            SettleLayout(main);

            // 筛选芯片高对比检查：已选有 SelectedTick，未选悬停无 SelectedTick
            var filterPopup = Required<Popup>(main, "FilterPopup");
            var filterBtn = Required<Button>(main, "FilterButton");
            filterBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.WaitUntil(main.Dispatcher, () => filterPopup.IsOpen, 1000);
            SettleLayout(main);
            var filterOptions = Required<Panel>(main, "FilterTagOptions").Children.OfType<ToggleButton>()
                .Where(t => !string.IsNullOrEmpty(t.Uid)).ToArray();
            var filterLife = filterOptions.Single(t => string.Equals(t.Uid, lifeTag.Id, StringComparison.OrdinalIgnoreCase));
            var filterWork = filterOptions.Single(t => string.Equals(t.Uid, workTag.Id, StringComparison.OrdinalIgnoreCase));
            var filterLifePeer = UIElementAutomationPeer.CreatePeerForElement(filterLife)
                ?? throw new InvalidOperationException("筛选芯片缺少 AutomationPeer。");
            var toggleProvider = filterLifePeer.GetPattern(PatternInterface.Toggle) as IToggleProvider
                ?? throw new InvalidOperationException("筛选芯片缺少 IToggleProvider。");
            toggleProvider.Toggle();
            SettleLayout(main);
            filterLife.ApplyTemplate();
            filterWork.ApplyTemplate();
            var lifeTick = filterLife.Template?.FindName("SelectedTick", filterLife) as UIElement;
            var workTick = filterWork.Template?.FindName("SelectedTick", filterWork) as UIElement;
            check(filterLife.IsChecked == true && lifeTick?.Visibility == Visibility.Visible && workTick?.Visibility != Visibility.Visible,
                $"AC1(HC): 筛选芯片已选项必须显示 SelectedTick，未选项不显示（lifeChecked={filterLife.IsChecked}, lifeTick={lifeTick?.Visibility}, workTick={workTick?.Visibility}）");
            WithPopupPointerHover(main, filterWork, () =>
            {
                check(filterWork.IsMouseOver && workTick?.Visibility != Visibility.Visible,
                    "AC1(HC): 悬停未选筛选芯片不得出现 SelectedTick");
            });
            // 清除筛选
            Required<Button>(main, "ClearFilterButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            PopupMotionBehavior.Close(filterPopup, immediate: true);
            SettleLayout(main);
        }

        // 退出高对比度后验证：磁盘与内存标签色零回写，全部 5 处界面颜色完全一致！
        SettleLayout(main);
        SettleFloating(floating);
        var colorsAfterHc = workspace.Snapshot.Settings.Tags.ToDictionary(t => t.Id, t => t.Color, StringComparer.OrdinalIgnoreCase);
        var diskColorsAfterHc = DesktopWorkspace.Load(settingsPath).Snapshot.Settings.Tags
            .ToDictionary(t => t.Id, t => t.Color, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in colorsBeforeHc)
        {
            check(string.Equals(colorsAfterHc[pair.Key], pair.Value, StringComparison.OrdinalIgnoreCase) &&
                  string.Equals(diskColorsAfterHc[pair.Key], diskColorsBeforeHc[pair.Key], StringComparison.OrdinalIgnoreCase),
                $"AC1: 高对比往返绝不得回写标签颜色（tag={pair.Key}, before={pair.Value}, memAfter={colorsAfterHc[pair.Key]}, diskAfter={diskColorsAfterHc[pair.Key]}）");
        }

        VerifyAllFiveSurfacesColorConsistent(main, floating, workspace, check, "AC1高对比退出后");

        return new TagFixtureIds(
            LifeId: lifeTag.Id,
            WorkId: workTag.Id,
            TravelId: travelTag.Id,
            LongTagId: longTag.Id,
            HistoricalId: historicalTag.Id,
            CountdownId: countdownId,
            NoteId: noteId);
    }

    private static void VerifyAc2SharedPickerSummaryGeometryAndEscape(
        MainWindow main,
        DesktopWorkspace workspace,
        TagFixtureIds ids,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        // 1) 倒计时底部快速新增入口：逐项勾选 0 -> 1 -> 2 -> 3 -> 5（含 30 字长首名）再取消
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        main.SetCountdownEditorExpanded(true);
        SettleLayout(main);
        var countdownTags = Required<TagSelector>(main, "CountdownTags");
        var countdownTime = Required<FrameworkElement>(main, "CountdownTime");
        var timeBefore = Bounds(countdownTime, root);
        var pickerBefore = Bounds(countdownTags, root);

        VerifyPickerProgressiveSelectionAndSummary(
            main,
            countdownTags,
            ids,
            "倒计时底部新增",
            check,
            measurements,
            onFiveSelectedOpen: () =>
            {
                VerifyPopupInsideWindow(root, countdownTags.Popup, "AC2-倒计时底部多选面板", check, measurements);
                capture("02-tag-picker-draft26-countdown-144dpi", countdownTags.Popup, 144.0);
            });

        check(RectsClose(Bounds(countdownTags, root), pickerBefore) &&
              RectsClose(Bounds(countdownTime, root), timeBefore),
            "AC2: 倒计时底部新增勾选 5 个含 30 字长标签后选择器尺寸与同行截止时刻控件不得位移");

        // 2) 倒计时列表行内编辑入口：打开同一 CountdownTags 面板、逐项勾选/取消、验证不挤占取消/保存、Esc 返焦不取消编辑
        var countdownRows = Required<Panel>(main, "CountdownRows");
        var firstEdit = VisualDescendants<Button>(countdownRows).First(b => Equals(b.Content, "编辑"));
        firstEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var nameInput = Required<TextBox>(main, "CountdownName");
        var cancelEdit = Required<Button>(main, "CancelCountdownEdit");
        var saveEdit = Required<Button>(main, "SaveCountdownButton");
        nameInput.Text = "周末去看海-行内草稿未保存";
        SettleLayout(main);

        var cancelBefore = Bounds(cancelEdit, root);
        var saveBefore = Bounds(saveEdit, root);
        var inlinePickerBefore = Bounds(countdownTags, root);
        // 此时倒计时本身已关联 5 个标签（按库序首项「生活」-> 「生活 +4」）
        check(countdownTags.SummaryText == "生活 +4",
            $"AC2: 倒计时行内编辑 5 标签摘要应为「生活 +4」（actual='{countdownTags.SummaryText}'）");
        VerifyTriggerTextNotClipped(countdownTags, "倒计时行内编辑 5 标签", check);
        check(!Overlaps(inlinePickerBefore, cancelBefore) && !Overlaps(inlinePickerBefore, saveBefore),
            "AC2: 倒计时行内编辑 5 标签长名称不得挤占取消/保存按钮");

        // 实测行内编辑态下勾选 3 项（30 字长标签为首项）：必须保留首名省略与 " +2" 且不挤占取消/保存
        countdownTags.SetSelection([ids.LongTagId, ids.TravelId, ids.HistoricalId]);
        SettleLayout(main);
        check(countdownTags.SummaryText.Length <= 18 &&
              countdownTags.SummaryText.EndsWith(" +2", StringComparison.Ordinal) &&
              countdownTags.SummaryText.Contains("…", StringComparison.Ordinal),
            $"AC2: 倒计时行内编辑 30 字长首标签 + 其余 2 项必须保留省略号与「 +2」（actual='{countdownTags.SummaryText}'）");
        VerifyTriggerTextNotClipped(countdownTags, "倒计时行内编辑 30字首名+2", check);
        check(RectsClose(Bounds(countdownTags, root), inlinePickerBefore) &&
              RectsClose(Bounds(cancelEdit, root), cancelBefore) &&
              RectsClose(Bounds(saveEdit, root), saveBefore),
            "AC2: 倒计时行内编辑切为 30 字长首标签后选择器与取消/保存按钮零位移");
        countdownTags.SetSelection([ids.LifeId, ids.WorkId, ids.LongTagId, ids.TravelId, ids.HistoricalId]);
        SettleLayout(main);

        // 打开多选面板 -> 取消一项再勾回 -> Esc 关闭，核对焦点回到 CountdownTags.PopupTrigger，不关闭主窗、不退出编辑、草稿保留
        countdownTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => countdownTags.IsPopupOpen && countdownTags.PopupInitialFocus.IsKeyboardFocusWithin, 1000);
        SettleLayout(main);
        var escHandled = WindowValidationInput.RaisePreviewKey(countdownTags.PopupInitialFocus, Key.Escape);
        var escClosed = WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => !countdownTags.IsPopupOpen &&
                  (countdownTags.PopupTrigger.IsKeyboardFocusWithin ||
                   ReferenceEquals(FocusManager.GetFocusedElement(main), countdownTags.PopupTrigger)),
            1000);
        SettleLayout(main);
        check(escHandled && escClosed && main.IsVisible && cancelEdit.IsVisible && nameInput.Text == "周末去看海-行内草稿未保存",
            $"AC2: 倒计时编辑态按 Esc 关闭标签多选面板应返焦触发按钮并保留编辑态与草稿（handled={escHandled}, closed={escClosed}, focused={DescribeElement(Keyboard.FocusedElement)}）");

        // 编辑态打开标签管理弹层再按 Esc：返焦 TagManagerButton 且不取消倒计时编辑
        var tagMgrPopup = Required<Popup>(main, "TagManagerPopup");
        var tagMgrBtn = Required<Button>(main, "TagManagerButton");
        var newTagInput = Required<TextBox>(main, "NewTagInput");
        OpenTagManager(main, tagMgrPopup, tagMgrBtn, newTagInput, check, "AC2-编辑态");
        var mgrEscHandled = WindowValidationInput.RaisePreviewKey(newTagInput, Key.Escape);
        var mgrEscClosed = WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => !tagMgrPopup.IsOpen &&
                  (tagMgrBtn.IsKeyboardFocusWithin || ReferenceEquals(FocusManager.GetFocusedElement(main), tagMgrBtn)),
            1000);
        SettleLayout(main);
        check(mgrEscHandled && mgrEscClosed && main.IsVisible && cancelEdit.IsVisible && nameInput.Text == "周末去看海-行内草稿未保存",
            "AC2: 倒计时编辑态按 Esc 关闭标签管理弹层应返焦 TagManagerButton 且不取消正在编辑的倒计时");

        // 720x560 窄窗下核对倒计时行内编辑 5 标签也不挤占取消/保存
        main.Width = 720;
        main.Height = 560;
        SettleLayout(main);
        check(!Overlaps(Bounds(countdownTags, root), Bounds(cancelEdit, root)) &&
              !Overlaps(Bounds(countdownTags, root), Bounds(saveEdit, root)),
            "AC2: 720x560 窄窗下倒计时行内编辑标签选择器不得挤占取消/保存按钮");
        main.Width = 864;
        main.Height = 1000;
        SettleLayout(main);
        cancelEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 3) 便签底部快速新增入口：摘要 0 -> 1 -> 2 -> 3 -> 5（含 30 字长首名）+ 不挤占提醒规则按钮与摘要
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var noteTags = Required<TagSelector>(main, "NoteTags");
        var manageRulesBtn = Required<Button>(main, "ManageNoteReminderRulesButton");
        var rulesSummary = Required<TextBlock>(main, "NoteReminderRulesSummary");
        var rulesBtnBefore = Bounds(manageRulesBtn, root);
        var rulesSummaryBefore = Bounds(rulesSummary, root);
        var noteTagsBefore = Bounds(noteTags, root);

        VerifyPickerProgressiveSelectionAndSummary(
            main,
            noteTags,
            ids,
            "便签底部新增",
            check,
            measurements,
            onFiveSelectedOpen: null);

        var rulesBtnAfter = Bounds(manageRulesBtn, root);
        var rulesSummaryAfter = Bounds(rulesSummary, root);
        var noteTagsAfter = Bounds(noteTags, root);
        check(RectsClose(noteTagsAfter, noteTagsBefore) &&
              RectsClose(rulesBtnAfter, rulesBtnBefore) &&
              RectsClose(rulesSummaryAfter, rulesSummaryBefore) &&
              !Overlaps(noteTagsAfter, rulesBtnAfter) &&
              !Overlaps(noteTagsAfter, rulesSummaryAfter),
            $"AC2: 便签底部新增 5 个含 30 字长标签不得挤占提醒规则按钮或摘要（tags={noteTagsAfter}, rulesBtn={rulesBtnAfter}, summary={rulesSummaryAfter}）");

        // 4) 便签行内编辑入口：打开同一 NoteTags 面板、实拍稿 26、Esc 返焦并保留便签行内编辑草稿
        var noteRows = Required<Panel>(main, "ActiveNoteRows");
        var noteEditBtn = VisualDescendants<Button>(noteRows).First(b => Equals(b.Content, "编辑"));
        noteEditBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var noteText = Required<TextBox>(main, "NoteText");
        var cancelNoteEdit = Required<Button>(main, "CancelNoteEdit");
        noteText.Text = "便签行内编辑草稿未保存";
        SettleLayout(main);

        check(noteTags.SummaryText == "生活 +4",
            $"AC2: 便签行内编辑 5 标签摘要应为「生活 +4」（actual='{noteTags.SummaryText}'）");
        VerifyTriggerTextNotClipped(noteTags, "便签行内编辑 5 标签", check);
        check(!Overlaps(Bounds(noteTags, root), Bounds(manageRulesBtn, root)) &&
              !Overlaps(Bounds(noteTags, root), Bounds(rulesSummary, root)),
            "AC2: 便签行内编辑 5 标签不得挤占提醒按钮或规则摘要");

        // 切到 30 字长首标签 + 其余 2 项，确认便签较窄选择器同样保留 " +2" 且不裁切、不挤占相邻控件
        noteTags.SetSelection([ids.LongTagId, ids.TravelId, ids.HistoricalId]);
        SettleLayout(main);
        check(noteTags.SummaryText.Length <= 18 &&
              noteTags.SummaryText.EndsWith(" +2", StringComparison.Ordinal) &&
              noteTags.SummaryText.Contains("…", StringComparison.Ordinal),
            $"AC2: 便签行内编辑 30 字长首标签 + 其余 2 项必须保留省略号与「 +2」（actual='{noteTags.SummaryText}'）");
        VerifyTriggerTextNotClipped(noteTags, "便签行内编辑 30字首名+2", check);
        check(!Overlaps(Bounds(noteTags, root), Bounds(manageRulesBtn, root)) &&
              !Overlaps(Bounds(noteTags, root), Bounds(rulesSummary, root)),
            "AC2: 便签行内编辑 30 字长首标签不得挤占提醒按钮或规则摘要");
        noteTags.SetSelection([ids.LifeId, ids.WorkId, ids.LongTagId, ids.TravelId, ids.HistoricalId]);
        SettleLayout(main);

        noteTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => noteTags.IsPopupOpen && noteTags.PopupInitialFocus.IsKeyboardFocusWithin, 1000);
        SettleLayout(main);
        VerifyPopupInsideWindow(root, noteTags.Popup, "AC2-便签行内多选面板", check, measurements);
        capture("03-tag-picker-draft26-note-inline-144dpi", noteTags.Popup, 144.0);

        var noteEscHandled = WindowValidationInput.RaisePreviewKey(noteTags.PopupInitialFocus, Key.Escape);
        var noteEscClosed = WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => !noteTags.IsPopupOpen &&
                  (noteTags.PopupTrigger.IsKeyboardFocusWithin ||
                   ReferenceEquals(FocusManager.GetFocusedElement(main), noteTags.PopupTrigger)),
            1000);
        SettleLayout(main);
        check(noteEscHandled && noteEscClosed && main.IsVisible && cancelNoteEdit.IsVisible && noteText.Text == "便签行内编辑草稿未保存",
            $"AC2: 便签行内编辑按 Esc 关闭标签多选面板应返焦 NoteTags.PopupTrigger 并保留行内编辑草稿（handled={noteEscHandled}, closed={noteEscClosed}, focused={DescribeElement(Keyboard.FocusedElement)}）");

        // 720x560 窄窗下核对便签行内编辑 5 标签也不挤占提醒按钮或摘要
        main.Width = 720;
        main.Height = 560;
        SettleLayout(main);
        check(!Overlaps(Bounds(noteTags, root), Bounds(manageRulesBtn, root)) &&
              !Overlaps(Bounds(noteTags, root), Bounds(rulesSummary, root)),
            "AC2: 720x560 窄窗下便签行内编辑标签选择器不得挤占提醒规则按钮或摘要");
        main.Width = 864;
        main.Height = 1000;
        SettleLayout(main);
        cancelNoteEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 5 标签芯片实拍（便签卡 & 倒计时卡）
        capture("08-five-tags-chips-note-144dpi", null, 144.0);
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        capture("07-five-tags-chips-countdown-144dpi", null, 144.0);
    }

    private static void VerifyAc3ErrorsRenameSyncUnlinkAndReopen(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        HolidayCalendar calendar,
        string assetRoot,
        TagFixtureIds ids,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var popup = Required<Popup>(main, "TagManagerPopup");
        var trigger = Required<Button>(main, "TagManagerButton");
        var newTagInput = Required<TextBox>(main, "NewTagInput");
        var createBtn = Required<Button>(main, "CreateTagButton");
        var tagMsg = Required<TextBlock>(main, "TagManagerMessage");
        var managerRows = Required<Panel>(main, "TagManagerRows");

        OpenTagManager(main, popup, trigger, newTagInput, check, "AC3");
        var commitBeforeErrors = files.CommitCount;
        var tagsCountBefore = workspace.Snapshot.Settings.Tags.Count;

        // 1a) 新建空名 / 纯空白 -> 报错并保留输入、零脏写入
        newTagInput.Text = "   ";
        createBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(InputErrorState.GetHasError(newTagInput) &&
              tagMsg.Text.Contains("请输入", StringComparison.Ordinal) &&
              newTagInput.Text == "   " &&
              newTagInput.IsKeyboardFocusWithin &&
              files.CommitCount == commitBeforeErrors,
            "AC3: 新建纯空白标签应就近报错、保留输入且不写盘");

        // 1b) 新建重名（忽略首尾空格与大小写："  work  " 撞 "Work"）-> 报错、保留输入、不新增
        newTagInput.Text = "  work  ";
        WindowValidationInput.RaisePreviewKey(newTagInput, Key.Enter);
        SettleLayout(main);
        check(InputErrorState.GetHasError(newTagInput) &&
              tagMsg.Text.Contains("重复", StringComparison.Ordinal) &&
              newTagInput.Text == "  work  " &&
              newTagInput.IsKeyboardFocusWithin &&
              workspace.Snapshot.Settings.Tags.Count == tagsCountBefore &&
              files.CommitCount == commitBeforeErrors,
            $"AC3: 新建忽略大小写与空格重名应报错并保留输入（msg='{tagMsg.Text}', input='{newTagInput.Text}'）");

        // 1c) 新建遇模拟磁盘写入失败 -> 就近报错、保留输入、不污染内存/磁盘
        newTagInput.Text = "写盘受阻标签";
        files.FailNextWrite = true;
        try
        {
            createBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
        }
        finally
        {
            files.FailNextWrite = false;
        }
        check(InputErrorState.GetHasError(newTagInput) &&
              !string.IsNullOrWhiteSpace(tagMsg.Text) &&
              newTagInput.Text == "写盘受阻标签" &&
              workspace.Snapshot.Settings.Tags.Count == tagsCountBefore &&
              files.CommitCount == commitBeforeErrors,
            $"AC3: 新建写盘失败应就近报错并保留输入（msg='{tagMsg.Text}', input='{newTagInput.Text}'）");
        newTagInput.Clear();
        SettleLayout(main);

        // 2a) 行内改名遇空名、重名（忽略大小写与空格）与模拟磁盘写入失败 -> 错误贴在行下、保留输入与原关联
        var lifeRow = FindTagRowByTagId(managerRows, ids.LifeId);
        var lifeInput = RowInput(lifeRow);
        var lifeError = RowError(lifeRow);

        Keyboard.Focus(lifeInput);
        SettleLayout(main);
        lifeInput.Text = "   ";
        WindowValidationInput.RaisePreviewKey(lifeInput, Key.Enter);
        SettleLayout(main);
        check(lifeError.IsVisible && lifeError.Text.Contains("不能为空", StringComparison.Ordinal) &&
              InputErrorState.GetHasError(lifeInput) && lifeInput.Text == "   " &&
              ReadPersistedTag(settingsPath, ids.LifeId).Name == "生活",
            "AC3: 改名纯空白应行内报错、保留输入且原名称不变");

        lifeInput.Text = "  work  ";
        WindowValidationInput.RaisePreviewKey(lifeInput, Key.Enter);
        SettleLayout(main);
        check(lifeError.IsVisible && lifeError.Text.Contains("重复", StringComparison.Ordinal) &&
              InputErrorState.GetHasError(lifeInput) && lifeInput.Text == "  work  " &&
              ReadPersistedTag(settingsPath, ids.LifeId).Name == "生活",
            "AC3: 改名重名（忽略大小写与首尾空格）应行内报错、保留输入且原名称不变");

        // 模拟改名磁盘写入失败并拍摄错误态 144 DPI 实拍
        lifeInput.Text = "日常生活写失败草稿";
        files.FailNextWrite = true;
        try
        {
            WindowValidationInput.RaisePreviewKey(lifeInput, Key.Enter);
            SettleLayout(main);
        }
        finally
        {
            files.FailNextWrite = false;
        }
        check(lifeError.IsVisible && !string.IsNullOrWhiteSpace(lifeError.Text) &&
              InputErrorState.GetHasError(lifeInput) &&
              lifeInput.Text == "日常生活写失败草稿" &&
              lifeInput.IsKeyboardFocusWithin &&
              ReadPersistedTag(settingsPath, ids.LifeId).Name == "生活" &&
              workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == ids.CountdownId).TagIds.Contains(ids.LifeId) &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == ids.NoteId).TagIds.Contains(ids.LifeId),
            $"AC3: 改名写盘失败应行内报错、保留输入及全部记录关联（error='{lifeError.Text}'）");
        capture("04-tag-manager-error-state-144dpi", popup, 144.0);

        // 2b) TagSelector 内搜索新建遇模拟写失败：报错在 TagSelectorCreateError，保留搜索文本与已选关联
        PopupMotionBehavior.Close(popup, immediate: true);
        SettleLayout(main);
        var countdownTags = Required<TagSelector>(main, "CountdownTags");
        countdownTags.SetSelection([ids.LifeId, ids.WorkId]);
        countdownTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => countdownTags.IsPopupOpen, 1000);
        SettleLayout(main);
        countdownTags.PopupInitialFocus.Text = "选择器写失败标签";
        SettleLayout(main);
        var selectorCreateBtn = LogicalDescendants<Button>(countdownTags.Popup.Child).Single();
        var selectorError = VisualDescendants<TextBlock>(countdownTags.Popup.Child)
            .Single(t => AutomationProperties.GetAutomationId(t) == "TagSelectorCreateError");
        files.FailNextWrite = true;
        try
        {
            selectorCreateBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
        }
        finally
        {
            files.FailNextWrite = false;
        }
        check(selectorError.IsVisible && !string.IsNullOrWhiteSpace(selectorError.Text) &&
              countdownTags.PopupInitialFocus.Text == "选择器写失败标签" &&
              countdownTags.SelectedTagIds.SetEquals([ids.LifeId, ids.WorkId]),
            "AC3: 多选面板新建标签写失败应就近报错、保留输入与已选标签关联");
        PopupMotionBehavior.Close(countdownTags.Popup, immediate: true);
        SettleLayout(main);

        // 3) 纯键盘成功改名（将「生活」改为「海边日常」，同步改名历史色标签保留其历史色 #A8C7E8）
        var ctrlTOpened = WindowValidationInput.RaisePreviewKey(Required<UIElement>(main, "CountdownTab"), Key.T, ModifierKeys.Control);
        WindowValidationInput.WaitUntil(main.Dispatcher, () => popup.IsOpen, 1000);
        SettleLayout(main);
        check(ctrlTOpened && popup.IsOpen, "AC3: 纯键盘 Ctrl+T 应立即打开标签管理弹层");

        var lifeRow2 = FindTagRowByTagId(managerRows, ids.LifeId);
        var lifeInput2 = RowInput(lifeRow2);
        Keyboard.Focus(lifeInput2);
        SettleLayout(main);
        lifeInput2.Text = "海边日常";
        check(WindowValidationInput.RaisePreviewKey(lifeInput2, Key.Enter), "AC3: 纯键盘 Enter 应提交标签改名");
        SettleLayout(main);

        var histRow = FindTagRowByTagId(managerRows, ids.HistoricalId);
        var histInput = RowInput(histRow);
        Keyboard.Focus(histInput);
        SettleLayout(main);
        histInput.Text = "历史归档";
        check(WindowValidationInput.RaisePreviewKey(histInput, Key.Enter), "AC3: 历史色标签改名应成功提交");
        SettleLayout(main);
        check(ColorsEqual(ReadPersistedTag(settingsPath, ids.HistoricalId).Color, HistoricalColorHex),
            "AC3: 历史色标签改名后仍必须原样保留历史颜色 #A8C7E8");

        PopupMotionBehavior.Close(popup, immediate: true);
        SettleLayout(main);

        // 核对改名同步到倒计时行、便签卡、筛选芯片、倒计时/便签/浮窗选择器与浮窗便签卡
        var cdChip = FindChipText(Required<Panel>(main, "CountdownRows"), ids.LifeId);
        var filterChip = Required<Panel>(main, "FilterTagOptions").Children.OfType<ToggleButton>()
            .Single(b => string.Equals(b.Uid, ids.LifeId, StringComparison.OrdinalIgnoreCase));
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var noteChip = FindChipText(Required<Panel>(main, "ActiveNoteRows"), ids.LifeId);
        var noteTags = Required<TagSelector>(main, "NoteTags");
        // 记录浮窗原停留在便签页时的改名刷新表现，并核对浮窗标签选择器即时同步与切页/重开后芯片一致（FloatingWindow.* 属 #388 并行边界）
        var floatingChipBeforeSwitch = FindChipText(Required<Panel>(floating, "FloatingRows"), ids.LifeId);
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        SettleFloating(floating);
        floating.ShowWorkspace(WorkspaceKind.Notes);
        SettleFloating(floating);
        var floatingChip = FindChipText(Required<Panel>(floating, "FloatingRows"), ids.LifeId);
        var floatingPickerItem = LogicalDescendants<CheckBox>(floating.FloatingTags.Popup.Child)
            .Single(c => string.Equals(c.Uid, ids.LifeId, StringComparison.OrdinalIgnoreCase));
        var floatingPickerText = (floatingPickerItem.Content as StackPanel)?.Children.OfType<TextBlock>().Single().Text ?? string.Empty;
        measurements.Add($"RenameSyncFloatingNoteChip: sameTabLive='{floatingChipBeforeSwitch}', afterWorkspaceSwitch='{floatingChip}', picker='{floatingPickerText}'");

        check(cdChip == "# 海边日常" && noteChip == "# 海边日常" && floatingChip == "# 海边日常" &&
              Equals(filterChip.Content, "海边日常") &&
              countdownTags.SummaryText.Contains("海边日常", StringComparison.Ordinal) &&
              floatingPickerText == "海边日常",
            $"AC3: 改名后倒计时/便签/浮窗/筛选/选择器必须同步显示新名称（cd='{cdChip}', note='{noteChip}', float='{floatingChip}', filter='{filterChip.Content}', picker='{countdownTags.SummaryText}/{floatingPickerText}'）");

        // 核对 5 标签芯片在倒计时和便签卡片上均不挤占行内编辑/删除按钮
        VerifyFiveTagChipsDoNotCrowdRowActions(main, root, check);

        // 4) 删除标签：先测删除写盘失败保留关联，再确认删除只解除关联、绝不删除倒计时或便签记录
        OpenTagManager(main, popup, trigger, newTagInput, check, "AC3-删除");
        var workRow = FindTagRowByTagId(managerRows, ids.WorkId);
        var workDelete = RowDeleteButton(workRow);
        files.FailNextWrite = true;
        try
        {
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            workDelete.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
        }
        finally
        {
            files.FailNextWrite = false;
        }
        check(!string.IsNullOrWhiteSpace(tagMsg.Text) &&
              workspace.Snapshot.Settings.Tags.Any(t => t.Id == ids.WorkId) &&
              workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == ids.CountdownId).TagIds.Contains(ids.WorkId) &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == ids.NoteId).TagIds.Contains(ids.WorkId),
            "AC3: 删除标签写盘失败应报错并保留标签与记录关联");

        // 正常确认删除 Work 标签
        workRow = FindTagRowByTagId(managerRows, ids.WorkId);
        workDelete = RowDeleteButton(workRow);
        var deleteDialogSafeDefault = false;
        ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true, inspect: dialog =>
        {
            deleteDialogSafeDefault = dialog.CancelButton.IsDefault && dialog.CancelButton.IsCancel && !dialog.ConfirmButton.IsDefault;
        });
        workDelete.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        PopupMotionBehavior.Close(popup, immediate: true);
        SettleLayout(main);
        SettleFloating(floating);

        var afterDelete = workspace.Snapshot.Settings;
        check(deleteDialogSafeDefault &&
              afterDelete.Tags.Count == 4 &&
              afterDelete.Tags.All(t => t.Id != ids.WorkId) &&
              afterDelete.Countdowns.Count == 1 &&
              afterDelete.Countdowns[0].Id == ids.CountdownId &&
              afterDelete.Countdowns[0].TagIds.Count == 4 &&
              !afterDelete.Countdowns[0].TagIds.Contains(ids.WorkId) &&
              afterDelete.Notes.Count == 1 &&
              afterDelete.Notes[0].Id == ids.NoteId &&
              afterDelete.Notes[0].TagIds.Count == 4 &&
              !afterDelete.Notes[0].TagIds.Contains(ids.WorkId),
            "AC3: 删除标签必须只解除倒计时与便签关联，绝不删除任何倒计时或便签记录");

        // 5) 重开两窗（从磁盘完全重载新 DesktopWorkspace + MainWindow + FloatingWindow）核对持久化一致性
        var reopenedWorkspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        MainWindow? reopenedMain = null;
        FloatingWindow? reopenedFloating = null;
        try
        {
            reopenedMain = CreateMainWindow(reopenedWorkspace, calendar, settingsPath + ".reopen.jsonl", assetRoot);
            reopenedFloating = CreateFloatingWindow(reopenedWorkspace, calendar, assetRoot);
            reopenedMain.Width = 864;
            reopenedMain.Height = 1000;
            reopenedMain.Show();
            reopenedMain.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(reopenedMain);

            reopenedFloating.Show();
            reopenedFloating.ShowWorkspace(WorkspaceKind.Notes);
            reopenedFloating.UpdateTime(clock.UtcNow);
            SettleFloating(reopenedFloating);

            var diskTags = reopenedWorkspace.Snapshot.Settings.Tags;
            check(diskTags.Count == 4 &&
                  diskTags.Any(t => t.Id == ids.LifeId && t.Name == "海边日常" && ColorsEqual(t.Color, PaletteHexes[0])) &&
                  diskTags.Any(t => t.Id == ids.TravelId && t.Name == "旅行" && ColorsEqual(t.Color, PaletteHexes[3])) &&
                  diskTags.Any(t => t.Id == ids.LongTagId && t.Name == LongTagName30 && ColorsEqual(t.Color, PaletteHexes[1])) &&
                  diskTags.Any(t => t.Id == ids.HistoricalId && t.Name == "历史归档" && ColorsEqual(t.Color, HistoricalColorHex)),
                "AC3: 重开后磁盘标签名称、改色结果与未迁移历史色必须完全一致");

            var reopenedCdChip = FindChipText(Required<Panel>(reopenedMain, "CountdownRows"), ids.LifeId);
            reopenedMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(reopenedMain);
            var reopenedNoteChip = FindChipText(Required<Panel>(reopenedMain, "ActiveNoteRows"), ids.LifeId);
            var reopenedFloatChip = FindChipText(Required<Panel>(reopenedFloating, "FloatingRows"), ids.LifeId);
            var reopenedFloatHasDeleted = VisualDescendants<Border>(Required<Panel>(reopenedFloating, "FloatingRows"))
                .Any(b => string.Equals(b.Uid, ids.WorkId, StringComparison.OrdinalIgnoreCase));
            check(reopenedCdChip == "# 海边日常" && reopenedNoteChip == "# 海边日常" &&
                  reopenedFloatChip == "# 海边日常" && !reopenedFloatHasDeleted,
                $"AC3: 两窗重开后倒计时/便签/浮窗芯片必须与磁盘完全一致且不含已删标签（cd='{reopenedCdChip}', note='{reopenedNoteChip}', float='{reopenedFloatChip}'）");

            VerifyAllFiveSurfacesColorConsistent(reopenedMain, reopenedFloating, reopenedWorkspace, check, "AC3重开后");
            measurements.Add($"ReopenVerified: tags={diskTags.Count}, cdTags={reopenedWorkspace.Snapshot.Settings.Countdowns[0].TagIds.Count}, noteTags={reopenedWorkspace.Snapshot.Settings.Notes[0].TagIds.Count}");
        }
        finally
        {
            if (reopenedFloating is not null)
            {
                reopenedFloating.Close();
                WindowValidationInput.Pump(reopenedFloating.Dispatcher);
            }

            if (reopenedMain is not null)
            {
                reopenedMain.Close();
                WindowValidationInput.Pump(reopenedMain.Dispatcher);
            }

            if (File.Exists(settingsPath + ".reopen.jsonl"))
            {
                File.Delete(settingsPath + ".reopen.jsonl");
            }
        }
    }

    private static void VerifyPickerProgressiveSelectionAndSummary(
        MainWindow main,
        TagSelector selector,
        TagFixtureIds ids,
        string label,
        Action<bool, string> check,
        List<string> measurements,
        Action? onFiveSelectedOpen)
    {
        selector.SetSelection(Array.Empty<string>());
        SettleLayout(main);
        check(selector.SummaryText == "选择标签", $"{label}: 0 项摘要应为「选择标签」（actual='{selector.SummaryText}'）");

        selector.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => selector.IsPopupOpen, 1000);
        SettleLayout(main);

        CheckBox Item(string id) => VisualDescendants<CheckBox>(selector.Popup.Child)
            .Single(c => string.Equals(c.Uid, id, StringComparison.OrdinalIgnoreCase));

        // 勾选 1 项（生活）
        Item(ids.LifeId).IsChecked = true;
        SettleLayout(main);
        check(selector.SummaryText == "生活", $"{label}: 1 项摘要应为「生活」（actual='{selector.SummaryText}'）");

        // 勾选第 2 项（Work）-> 中文顿号并排
        Item(ids.WorkId).IsChecked = true;
        SettleLayout(main);
        check(selector.SummaryText == "生活、Work", $"{label}: 2 项摘要应用顿号并排「生活、Work」（actual='{selector.SummaryText}'）");

        // 勾选第 3 项（旅行）-> 首名 + 剩余数
        Item(ids.TravelId).IsChecked = true;
        SettleLayout(main);
        check(selector.SummaryText == "生活 +2", $"{label}: 3 项摘要应为「生活 +2」（actual='{selector.SummaryText}'）");

        // 再勾选第 4 项（30 字长名称）与第 5 项（历史蓝标）-> 共 5 项，验证长首名场景
        // 先取消前 3 项再按长首名先排（_tags 中 longTag 在第 4 位；改测只有 longTag + historicalTag + 另 3 个：
        // 由于 _tags 顺序中 lifeTag 在首位，我们额外专门检验 1 个 30 字长标签、2 个含长标签、以及 3/5 项含长标签首名！）
        Item(ids.LongTagId).IsChecked = true;
        Item(ids.HistoricalId).IsChecked = true;
        SettleLayout(main);
        check(selector.SummaryText == "生活 +4", $"{label}: 5 项（首名「生活」）摘要应为「生活 +4」（actual='{selector.SummaryText}'）");
        onFiveSelectedOpen?.Invoke();

        // 取消勾选前 2 项只剩 [30字长名, 旅行, 历史蓝标]（3 项长首名 -> 保留 +2），再只剩 2 项、1 项、0 项
        Item(ids.LifeId).IsChecked = false;
        Item(ids.WorkId).IsChecked = false;
        SettleLayout(main);
        check(selector.SummaryText.Length <= 18 &&
              selector.SummaryText.EndsWith(" +2", StringComparison.Ordinal) &&
              selector.SummaryText.Contains("…", StringComparison.Ordinal),
            $"{label}: 3 项且首项为 30 字长名应保留省略号与「 +2」（actual='{selector.SummaryText}'）");
        VerifyTriggerTextNotClipped(selector, $"{label} 3项长首名", check);

        Item(ids.TravelId).IsChecked = false;
        SettleLayout(main);
        check(selector.SummaryText.Length <= 18 && selector.SummaryText.Contains("、", StringComparison.Ordinal),
            $"{label}: 2 项含 30 字长名应保持顿号且不超过 18 字（actual='{selector.SummaryText}'）");
        VerifyTriggerTextNotClipped(selector, $"{label} 2项长名", check);

        Item(ids.HistoricalId).IsChecked = false;
        SettleLayout(main);
        check(selector.SummaryText.Length <= 18 && selector.SummaryText.EndsWith("…", StringComparison.Ordinal),
            $"{label}: 1 项 30 字长名应省略收尾（actual='{selector.SummaryText}'）");
        VerifyTriggerTextNotClipped(selector, $"{label} 1项长名", check);

        // 取消最后 1 项回到 0 项 -> 恢复「选择标签」
        Item(ids.LongTagId).IsChecked = false;
        SettleLayout(main);
        check(selector.SummaryText == "选择标签", $"{label}: 全部取消勾选后应恢复「选择标签」（actual='{selector.SummaryText}'）");

        PopupMotionBehavior.Close(selector.Popup, immediate: true);
        SettleLayout(main);

        // 另单独用 30 字长标签位于首位的 5 标签集合验证摘要必须保留 " +4" 且像素不裁切
        var longFirstSummary = MainWindow.FormatTagSelectorSummary(
            [LongTagName30, "生活", "Work", "旅行", "历史蓝标"],
            availableTextWidthDip: 140);
        measurements.Add($"{label}: longFirst5Summary='{longFirstSummary}'");
        check(longFirstSummary.Length <= 18 &&
              longFirstSummary.EndsWith(" +4", StringComparison.Ordinal) &&
              longFirstSummary.Contains("…", StringComparison.Ordinal),
            $"{label}: 30 字首标签+其余 4 项摘要必须保留省略号与「 +4」（actual='{longFirstSummary}'）");
    }

    private static void VerifyTriggerTextNotClipped(TagSelector selector, string label, Action<bool, string> check)
    {
        selector.UpdateLayout();
        var trigger = selector.PopupTrigger;
        var textBlock = ((StackPanel)trigger.Content).Children.OfType<TextBlock>().Single();
        var dpi = VisualTreeHelper.GetDpi(textBlock).PixelsPerDip;
        var formatted = new FormattedText(
            textBlock.Text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch),
            textBlock.FontSize,
            Brushes.Black,
            dpi > 0 ? dpi : 1.0);
        var available = trigger.ActualWidth - trigger.Padding.Left - trigger.Padding.Right - 2 - 20 - textBlock.Margin.Left;
        check(formatted.Width <= available + 1.5,
            $"{label}: 摘要文字「{textBlock.Text}」不应超出按钮可用宽而被硬裁切（textW={formatted.Width:0.##}, avail={available:0.##}, triggerW={trigger.ActualWidth:0.##}）");
    }

    private static void VerifyAllFiveSurfacesColorConsistent(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        Action<bool, string> check,
        string phase)
    {
        var tags = workspace.Snapshot.Settings.Tags;
        var managerPopup = Required<Popup>(main, "TagManagerPopup");
        var managerBtn = Required<Button>(main, "TagManagerButton");
        var filterPopup = Required<Popup>(main, "FilterPopup");
        var filterBtn = Required<Button>(main, "FilterButton");
        var countdownTags = Required<TagSelector>(main, "CountdownTags");
        var noteTags = Required<TagSelector>(main, "NoteTags");

        // 1) 管理窗口倒计时芯片与便签芯片
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        var cdChips = VisualDescendants<Border>(Required<Panel>(main, "CountdownRows"))
            .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);

        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var noteChips = VisualDescendants<Border>(Required<Panel>(main, "ActiveNoteRows"))
            .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);

        floating.ShowWorkspace(WorkspaceKind.Notes);
        SettleFloating(floating);
        var floatChips = VisualDescendants<Border>(Required<Panel>(floating, "FloatingRows"))
            .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);

        // 2) 标签管理行色块
        managerBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => managerPopup.IsOpen, 1000);
        SettleLayout(main);
        var mgrSwatches = VisualDescendants<Border>(Required<Panel>(main, "TagManagerRows"))
            .Where(b => AutomationProperties.GetAutomationId(b) == "TagManagerColorSwatch")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);
        PopupMotionBehavior.Close(managerPopup, immediate: true);
        SettleLayout(main);

        // 3) 筛选芯片色块
        filterBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => filterPopup.IsOpen, 1000);
        SettleLayout(main);
        var filterSwatches = VisualDescendants<Border>(Required<Panel>(main, "FilterTagOptions"))
            .Where(b => AutomationProperties.GetAutomationId(b) == "FilterTagColorSwatch")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);
        PopupMotionBehavior.Close(filterPopup, immediate: true);
        SettleLayout(main);

        // 4) 多选器色块（NoteTags & CountdownTags）
        noteTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => noteTags.IsPopupOpen, 1000);
        SettleLayout(main);
        var notePickerSwatches = VisualDescendants<Border>(noteTags.Popup.Child)
            .Where(b => AutomationProperties.GetAutomationId(b) == "TagSelectorColorSwatch")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);
        PopupMotionBehavior.Close(noteTags.Popup, immediate: true);
        SettleLayout(main);

        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        main.SetCountdownEditorExpanded(true);
        SettleLayout(main);
        countdownTags.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.WaitUntil(main.Dispatcher, () => countdownTags.IsPopupOpen, 1000);
        SettleLayout(main);
        var cdPickerSwatches = VisualDescendants<Border>(countdownTags.Popup.Child)
            .Where(b => AutomationProperties.GetAutomationId(b) == "TagSelectorColorSwatch")
            .ToDictionary(b => b.Uid, b => b.Background, StringComparer.OrdinalIgnoreCase);
        PopupMotionBehavior.Close(countdownTags.Popup, immediate: true);
        SettleLayout(main);

        foreach (var tag in tags)
        {
            var expected = tag.Color ?? PaletteHexes[0];
            check(mgrSwatches.TryGetValue(tag.Id, out var ms) && BrushMatchesHex(ms, expected) &&
                  filterSwatches.TryGetValue(tag.Id, out var fs) && BrushMatchesHex(fs, expected) &&
                  cdPickerSwatches.TryGetValue(tag.Id, out var cps) && BrushMatchesHex(cps, expected) &&
                  notePickerSwatches.TryGetValue(tag.Id, out var nps) && BrushMatchesHex(nps, expected) &&
                  cdChips.TryGetValue(tag.Id, out var cc) && BrushMatchesHex(cc, expected) &&
                  noteChips.TryGetValue(tag.Id, out var nc) && BrushMatchesHex(nc, expected) &&
                  floatChips.TryGetValue(tag.Id, out var fc) && BrushMatchesHex(fc, expected),
                $"{phase}: 标签「{tag.Name}」在管理/筛选/双多选器/倒计时芯片/便签芯片/浮窗芯片必须颜色完全一致（expected={expected}）");
        }
    }

    private static void VerifyFiveTagChipsDoNotCrowdRowActions(
        MainWindow main,
        FrameworkElement root,
        Action<bool, string> check)
    {
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var noteRows = Required<Panel>(main, "ActiveNoteRows");
        var noteChips = VisualDescendants<Border>(noteRows)
            .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
            .ToArray();
        var noteActionBtns = VisualDescendants<Button>(noteRows)
            .Where(b => Equals(b.Content, "编辑") || Equals(b.Content, "删除"))
            .ToArray();
        check(noteChips.Length == 5 &&
              noteChips.All(chip => chip.ActualWidth <= MainWindow.TagChipMaxWidth + GeometryTolerance) &&
              noteChips.All(chip => noteActionBtns.All(btn => !Overlaps(Bounds(chip, root), Bounds(btn, root)))),
            "AC3: 便签卡 5 枚标签芯片（含 30 字长名）不得越出最大宽或挤占编辑/删除按钮");

        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        var cdRows = Required<Panel>(main, "CountdownRows");
        var cdChips = VisualDescendants<Border>(cdRows)
            .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
            .ToArray();
        var cdActionBtns = VisualDescendants<Button>(cdRows)
            .Where(b => Equals(b.Content, "编辑") || Equals(b.Content, "删除"))
            .ToArray();
        check(cdChips.Length == 5 &&
              cdChips.All(chip => chip.ActualWidth <= MainWindow.TagChipMaxWidth + GeometryTolerance) &&
              cdChips.All(chip => cdActionBtns.All(btn => !Overlaps(Bounds(chip, root), Bounds(btn, root)))),
            "AC3: 倒计时卡 5 枚标签芯片（含 30 字长名）不得越出最大宽或挤占编辑/删除按钮");
    }

    private static ColorDotVisualState InspectColorDotState(ToggleButton control, ApplicationTheme.SystemContrastPalette hc)
    {
        control.ApplyTemplate();
        control.UpdateLayout();
        var selectionRing = control.Template?.FindName("SelectionRing", control) as Border;
        var hoverRing = control.Template?.FindName("HoverRing", control) as Border;
        var colorDot = control.Template?.FindName("ColorDot", control) as Border;
        var selectedMark = control.Template?.FindName("SelectedMark", control) as WpfPath;
        return new ColorDotVisualState(
            HasSelectionHighlight: selectionRing is not null && BrushIs(selectionRing.BorderBrush, hc.Highlight),
            HasHoverRing: hoverRing is not null && hoverRing.BorderBrush is SolidColorBrush { Color.A: > 0 },
            HasHoverWindowTextRing: hoverRing is not null && BrushIs(hoverRing.BorderBrush, hc.WindowText),
            SelectedMarkVisible: selectedMark is { Visibility: Visibility.Visible },
            DotBorderThickness: colorDot?.BorderThickness.Left ?? 0);
    }

    private static PickerCheckBoxVisualState InspectPickerCheckBoxState(CheckBox checkBox, ApplicationTheme.SystemContrastPalette hc)
    {
        checkBox.ApplyTemplate();
        checkBox.UpdateLayout();
        var itemSurface = checkBox.Template?.FindName("ItemSurface", checkBox) as Border;
        var box = checkBox.Template?.FindName("Box", checkBox) as Border;
        var tick = checkBox.Template?.FindName("Tick", checkBox) as WpfPath;
        return new PickerCheckBoxVisualState(
            RowBackgroundIsControl: itemSurface is not null && BrushIs(itemSurface.Background, hc.Control),
            RowBorderIsWindowText: itemSurface is not null && BrushIs(itemSurface.BorderBrush, hc.WindowText),
            RowBorderIsHighlight: itemSurface is not null && BrushIs(itemSurface.BorderBrush, hc.Highlight),
            BoxIsHighlight: box is not null && BrushIs(box.Background, hc.Highlight),
            TickVisible: tick is { Visibility: Visibility.Visible } && BrushIs(tick.Stroke, hc.HighlightText));
    }

    private static void WithPopupPointerHover(MainWindow owner, Control target, Action verify)
    {
        SettleLayout(owner);
        if (PresentationSource.FromVisual(target) is not HwndSource source ||
            source.RootVisual is not Visual root)
        {
            throw new InvalidOperationException("弹层悬停探针缺少 HWND。");
        }

        IntPtr ComputeTargetCoordinates()
        {
            if (root is UIElement rootElement)
            {
                rootElement.UpdateLayout();
            }

            target.UpdateLayout();
            var point = target.TransformToAncestor(root).Transform(
                new Point(target.RenderSize.Width / 2, target.RenderSize.Height / 2));
            point = source.CompositionTarget.TransformToDevice.Transform(point);
            return new IntPtr(((int)point.Y << 16) | ((int)point.X & 0xffff));
        }

        var previousCapture = GetCapture();
        var acquiredCapture = false;
        if (previousCapture != source.Handle)
        {
            SetCapture(source.Handle);
            acquiredCapture = true;
        }

        try
        {
            WindowValidationInput.WaitUntil(owner.Dispatcher, () =>
            {
                if (GetCapture() != source.Handle)
                {
                    SetCapture(source.Handle);
                    acquiredCapture = true;
                }

                SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, ComputeTargetCoordinates());
                return target.IsMouseOver;
            }, 500);
            SettleLayout(owner);
            if (!target.IsMouseOver)
            {
                SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, ComputeTargetCoordinates());
                SettleLayout(owner);
            }

            verify();
        }
        finally
        {
            SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, new IntPtr((1 << 16) | 1));
            if (acquiredCapture && GetCapture() == source.Handle)
            {
                if (previousCapture != IntPtr.Zero)
                {
                    SetCapture(previousCapture);
                }
                else
                {
                    ReleaseCapture();
                }
            }

            SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
            SettleLayout(owner);
        }
    }

    private static void OpenTagManager(
        MainWindow main,
        Popup popup,
        Button trigger,
        TextBox newTagInput,
        Action<bool, string> check,
        string phase)
    {
        if (!popup.IsOpen)
        {
            trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        var opened = WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => popup.IsOpen && newTagInput.IsKeyboardFocusWithin,
            1000);
        SettleLayout(main);
        check(opened, $"{phase}: 打开标签管理弹层并聚焦新标签输入框");
    }

    private static void CreateTagViaManager(MainWindow main, TextBox input, Button createButton, string name, bool viaEnter)
    {
        input.Text = name;
        Keyboard.Focus(input);
        SettleLayout(main);
        if (viaEnter)
        {
            WindowValidationInput.RaisePreviewKey(input, Key.Enter);
        }
        else
        {
            createButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        SettleLayout(main);
    }

    private static RadioButton[] GetCreationColorRadios(Popup popup) =>
        LogicalDescendants<RadioButton>(popup.Child)
            .Where(r => PaletteNames.Contains(AutomationProperties.GetName(r), StringComparer.Ordinal))
            .OrderBy(r => Array.IndexOf(PaletteNames, AutomationProperties.GetName(r)))
            .ToArray();

    private static bool IsSelectedMarkVisible(ToggleButton radio)
    {
        radio.ApplyTemplate();
        return radio.Template?.FindName("SelectedMark", radio) is WpfPath { Visibility: Visibility.Visible };
    }

    private static Grid FindTagRowByTagId(Panel rows, string tagId) =>
        rows.Children.OfType<Grid>()
            .Single(row => row.Children.OfType<Button>()
                .Any(button => string.Equals(button.Tag as string, tagId, StringComparison.OrdinalIgnoreCase)));

    private static TextBox RowInput(Grid row) => row.Children.OfType<TextBox>().Single();

    private static TextBlock RowError(Grid row) => row.Children.OfType<TextBlock>().Single();

    private static Button RowDeleteButton(Grid row) =>
        row.Children.OfType<Button>().Single(button => Equals(button.Content, "删除"));

    private static Button? RowColorButton(Grid row) =>
        row.Children.OfType<Button>().SingleOrDefault(button => !Equals(button.Content, "删除"));

    private static ToggleButton[] RowColorChoiceToggles(Grid row) =>
        LogicalDescendants<ToggleButton>(row).ToArray();

    private static TagRecord ReadPersistedTag(string settingsPath, string tagId) =>
        DesktopWorkspace.Load(settingsPath).Snapshot.Settings.Tags
            .Single(t => string.Equals(t.Id, tagId, StringComparison.OrdinalIgnoreCase));

    private static string FindChipText(Panel container, string tagId) =>
        (VisualDescendants<Border>(container)
            .Single(b => string.Equals(b.Uid, tagId, StringComparison.OrdinalIgnoreCase))
            .Child as TextBlock)?.Text ?? string.Empty;

    private static void VerifyPopupInsideWindow(
        FrameworkElement root,
        Popup popup,
        string label,
        Action<bool, string> check,
        List<string> measurements)
    {
        var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
        surface.UpdateLayout();
        var topLeft = root.PointFromScreen(surface.PointToScreen(new Point(0, 0)));
        var bottomRight = root.PointFromScreen(surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight)));
        var surfaceRect = new Rect(topLeft, bottomRight);
        var windowRect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var inside = surfaceRect.Left >= -1.0 &&
                     surfaceRect.Top >= -1.0 &&
                     surfaceRect.Right <= windowRect.Right + 1.0 &&
                     surfaceRect.Bottom <= windowRect.Bottom + 1.0;
        measurements.Add($"{label}: popupSurface={surfaceRect.Left:0.#},{surfaceRect.Top:0.#},{surfaceRect.Width:0.#}x{surfaceRect.Height:0.#}, window={windowRect.Width:0.#}x{windowRect.Height:0.#}, placement={popup.Placement}, inside={inside}");
        check(inside, $"{label}: 标签多选面板越出窗口边界（surface={surfaceRect}, window={windowRect}, placement={popup.Placement}）");
    }

    private static string CaptureFrame(
        FrameworkElement root,
        Popup? openPopup,
        string directory,
        string id,
        double dpi,
        Action<bool, string> check)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        var scale = dpi / 96.0;
        var widthDip = root.ActualWidth;
        var heightDip = root.ActualHeight;
        var pixelWidth = Math.Max(1, (int)Math.Round(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Round(heightDip * scale));

        var baseShot = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        baseShot.Render(root);

        BitmapSource finalShot = baseShot;
        if (openPopup is { IsOpen: true, Child: FrameworkElement popupChild })
        {
            popupChild.UpdateLayout();
            var slot = popupChild.Margin;
            var outerSlot = OverlaySurfaceMaterial.MeasureOuterSlot(popupChild);
            var outerDipW = Math.Max(1.0, outerSlot.Width);
            var outerDipH = Math.Max(1.0, outerSlot.Height);
            var outerPxW = Math.Max(1, (int)Math.Ceiling(outerDipW * scale));
            var outerPxH = Math.Max(1, (int)Math.Ceiling(outerDipH * scale));
            var popupShot = new RenderTargetBitmap(outerPxW, outerPxH, dpi, dpi, PixelFormats.Pbgra32);
            popupShot.Render(popupChild);

            var childTopLeftDip = root.PointFromScreen(popupChild.PointToScreen(new Point(0, 0)));
            var outerTopLeftDip = new Point(childTopLeftDip.X - slot.Left, childTopLeftDip.Y - slot.Top);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(baseShot, new Rect(0, 0, widthDip, heightDip));
                dc.DrawImage(popupShot, new Rect(outerTopLeftDip.X, outerTopLeftDip.Y, outerDipW, outerDipH));
            }

            var composited = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
            composited.Render(visual);
            finalShot = composited;
        }

        var fullPath = Path.Combine(directory, id + ".png");
        using (var file = File.Create(fullPath))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(finalShot));
            encoder.Save(file);
        }

        check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"实拍写入失败：{fullPath}");
        return fullPath;
    }

    private static bool ColorsEqual(string? actualHex, string expectedHex)
    {
        if (string.IsNullOrWhiteSpace(actualHex))
        {
            return false;
        }

        var actual = (Color)ColorConverter.ConvertFromString(actualHex);
        var expected = (Color)ColorConverter.ConvertFromString(expectedHex);
        return actual == expected;
    }

    private static bool BrushMatchesHex(Brush? brush, string expectedHex) =>
        brush is SolidColorBrush solid && solid.Color == (Color)ColorConverter.ConvertFromString(expectedHex);

    private static bool BrushIs(Brush? brush, Color color) =>
        brush is SolidColorBrush solid && solid.Color == color;

    private static bool RectsClose(Rect a, Rect b) =>
        Math.Abs(a.Left - b.Left) <= GeometryTolerance &&
        Math.Abs(a.Top - b.Top) <= GeometryTolerance &&
        Math.Abs(a.Width - b.Width) <= GeometryTolerance &&
        Math.Abs(a.Height - b.Height) <= GeometryTolerance;

    private static bool Overlaps(Rect a, Rect b)
    {
        var shared = Rect.Intersect(a, b);
        return !shared.IsEmpty && shared.Width > GeometryTolerance && shared.Height > GeometryTolerance;
    }

    private static void SettleFloating(FloatingWindow floating)
    {
        for (var i = 0; i < 2; i++)
        {
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
        }
    }

    private static T Required<T>(FrameworkElement window, string name) where T : class =>
        window.FindName(name) as T
        ?? throw new InvalidOperationException($"窗口缺少控件 {name}（{typeof(T).Name}）。");

    private static string DescribeElement(IInputElement? element) =>
        element switch
        {
            null => "null",
            FrameworkElement fe => $"{fe.GetType().Name}(Name={fe.Name}, AutomationName={AutomationProperties.GetName(fe)})",
            _ => element.GetType().Name
        };

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null)
        {
            yield break;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match)
            {
                yield return match;
            }

            if (child is DependencyObject dep)
            {
                foreach (var descendant in LogicalDescendants<T>(dep))
                {
                    yield return descendant;
                }
            }
        }
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string diagnosticPath,
        string assetRoot) =>
        new(workspace, calendar, new DiagnosticLogger(diagnosticPath), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 24,
            Top = 16,
            Opacity = 1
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

    private sealed record TagFixtureIds(
        string LifeId,
        string WorkId,
        string TravelId,
        string LongTagId,
        string HistoricalId,
        string CountdownId,
        string NoteId);

    private sealed record ColorDotVisualState(
        bool HasSelectionHighlight,
        bool HasHoverRing,
        bool HasHoverWindowTextRing,
        bool SelectedMarkVisible,
        double DotBorderThickness);

    private sealed record PickerCheckBoxVisualState(
        bool RowBackgroundIsControl,
        bool RowBorderIsWindowText,
        bool RowBorderIsHighlight,
        bool BoxIsHighlight,
        bool TickVisible);

    private sealed class NoopManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace) { }
        public void RevealPreferences(WorkspaceKind workspace) { }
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
