using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #393：管理窗便签多选、可见范围边界、整批完成/删除单次写盘、故障防线与发起窗整批撤销（稿 12、15 · 故事 13、14、16、20）。
internal static class MainNotesBatchMultiSelectAndUndoScenario
{
    private const double GeometryTolerance = 0.5;
    private const double CaptureDpi = 144.0;
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero); // 2026-07-17 16:30:00 +08:00

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"notes-batch-393-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-notes-batch"));
        var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
        MainWindow? main = null;
        MainWindow? reopenedMain = null;
        FloatingWindow? floating = null;
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(path);
            var store = new SettingsStore(fileOperations: files, clock: clock);
            var workspace = DesktopWorkspace.Load(path, store);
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

            // 创建标签与混合日期便签夹具（未来 / 今天×3 / 过去 / 无日期×2 / 已完成×2），含周期、日历与未来一次性提醒规则。
            var tagWork = CreateTag(workspace, "工作", "#E0DAF1");
            var tagLife = CreateTag(workspace, "生活", "#FEF5DC");
            var tagTrip = CreateTag(workspace, "旅行", "#F9DFDB");

            var repeatRule = new FixedIntervalReminderRule("b393-repeat", BaseUtc.AddMinutes(5), new ReminderInterval(15));
            var calendarRule = new CalendarReminderRule(
                "b393-calendar",
                CalendarFrequency.Daily,
                1,
                new DateOnly(2026, 7, 17),
                new TimeOnly(16, 40),
                new DailyCalendarSelector());
            var futureOnceRule = new AbsoluteOnceReminderRule("b393-once", BaseUtc.AddHours(3));
            var deleteSnoozeRule = new FixedIntervalReminderRule("b393-del-snooze", BaseUtc.AddMinutes(5), new ReminderInterval(20));

            var seedSpecs = new (string Text, DateTime? Date, bool Completed, string[] Tags, ReminderRule[] Rules)[]
            {
                ("海湾渡轮时刻复核：带好胶片与备用电池", new DateTime(2026, 7, 19), false, [tagTrip.Id], [deleteSnoozeRule]),
                ("今天甲：整理布展工具箱与标签纸", new DateTime(2026, 7, 17), false, [tagWork.Id], [repeatRule]),
                ("今天乙：给摄影展导览册核对页码与二维码", new DateTime(2026, 7, 17), false, [tagWork.Id, tagLife.Id], [calendarRule, futureOnceRule]),
                ("今天丙：确认志愿者的下午茶与饮用水数量", new DateTime(2026, 7, 17), false, [tagLife.Id], Array.Empty<ReminderRule>()),
                ("过去日期记录：整理上周海边写生素材", new DateTime(2026, 7, 10), false, [tagLife.Id], Array.Empty<ReminderRule>()),
                ("无日期甲：把海风录音剪成片头曲", null, false, [tagTrip.Id], Array.Empty<ReminderRule>()),
                ("无日期乙：整理轻装出行的常用清单", null, false, [tagWork.Id], Array.Empty<ReminderRule>()),
                ("已完成甲：预订返程列车车票", new DateTime(2026, 7, 17), true, [tagTrip.Id], Array.Empty<ReminderRule>()),
                ("已完成乙：寄出摄影展邀请函", null, true, [tagLife.Id], Array.Empty<ReminderRule>())
            };

            foreach (var item in seedSpecs)
            {
                var seeded = workspace.Apply(new SaveNoteChange(null, item.Text, item.Date, item.Completed, item.Tags, item.Rules));
                Check(seeded.Succeeded, $"初始化便签失败：{item.Text}/{seeded.Error}");
            }

            string NoteId(string prefix) =>
                workspace.Snapshot.Settings.Notes.Single(n => n.Text.StartsWith(prefix, StringComparison.Ordinal)).Id;

            var idFuture = NoteId("海湾渡轮时刻复核");
            var idTodayA = NoteId("今天甲");
            var idTodayB = NoteId("今天乙");
            var idTodayC = NoteId("今天丙");
            var idPast = NoteId("过去日期记录");
            var idUndatedA = NoteId("无日期甲");
            var idUndatedB = NoteId("无日期乙");
            var idDoneA = NoteId("已完成甲");

            // 推进到 16:35 并真实派发提醒中心条目，为 deleteSnoozeRule 设置稍后状态用于验证删除撤销还原规则状态。
            var logger = new DiagnosticLogger(path + ".jsonl");
            coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () => new ReminderCenterWindow(logger: logger),
                logError: logger.Error);
            clock.UtcNow = BaseUtc.AddMinutes(5); // 16:35:00 +08:00
            coordinator.Tick(clock.UtcNow);
            main = CreateMainWindow(workspace, calendar, logger, effectiveAssetRoot);
            floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            floating.Show();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            floating.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(main);
            SettleWindow(floating);

            Check(coordinator.ActiveEntryCount == 2,
                $"初始应真实送达 2 条提醒（今天甲与海湾渡轮），actual={coordinator.ActiveEntryCount}");
            var snoozed = workspace.SnoozeReminder(
                ReminderSourceKind.Note,
                idFuture,
                deleteSnoozeRule.Id,
                deleteSnoozeRule.FirstDueUtc,
                ReminderSnoozeOption.TenMinutes,
                null);
            Check(snoozed.Succeeded, $"为删除撤销夹具设置稍后失败：{snoozed.Error}");
            SettleLayout(main);
            SettleWindow(floating);

            var root = (FrameworkElement)main.Content;
            T Get<T>(string name) where T : FrameworkElement => (T)main.FindName(name);
            var toolbar = Get<Grid>("NotesListToolbar");
            var activeSegment = Get<ToggleButton>("ActiveNotesSegment");
            var completedSegment = Get<ToggleButton>("CompletedNotesSegment");
            var activeCountText = Get<TextBlock>("ActiveNotesCount");
            var completedCountText = Get<TextBlock>("CompletedNotesCount");
            var recordCountText = Get<TextBlock>("RecordCountText");
            var searchBox = Get<TextBox>("NoteSearch");
            var clearSearchButton = Get<Button>("ClearNoteSearchButton");
            var batchBanner = Get<Border>("NoteBatchActionsBanner");
            var selectedCountText = Get<TextBlock>("SelectedNotesCount");
            var completeSelectedButton = Get<Button>("CompleteSelectedNotesButton");
            var deleteSelectedButton = Get<Button>("DeleteSelectedNotesButton");
            var clearSelectedButton = Get<Button>("ClearSelectedNotesButton");
            var activeRows = Get<StackPanel>("ActiveNoteRows");
            var completedRows = Get<StackPanel>("CompletedNoteRows");
            var statusText = Get<TextBlock>("StatusText");
            var undoButton = Get<Button>("MainStatusUndoButton");
            var listRegion = Get<ScrollViewer>("NotesListRegion");

            using var report = File.CreateText(Path.Combine(output.FullName, "measurements.txt"));

            // =========================================================================
            // AC1：点行多选与复选框完成彻底分离、浅紫多选态 0 DIP 漂移、悬停/已完成区分、
            //      横幅不遮住分段与搜索、可见子集边界、选择不持久化
            // =========================================================================
            var writesBeforeSelection = files.CommitCount;
            var cardFuture = FindNoteRow(activeRows, idFuture);
            var cardTodayA = FindNoteRow(activeRows, idTodayA);
            var cardTodayB = FindNoteRow(activeRows, idTodayB);
            var cardUndatedA = FindNoteRow(activeRows, idUndatedA);
            var beforeSelectInner = SnapshotInnerBounds(cardTodayA, (Grid)cardTodayA.Child);

            // 1. 悬停行内按钮不得使卡片呈现浅紫选中底或 2 DIP 轮廓
            var hoverEdit = VisualDescendants<Button>(cardTodayA).Single(b => Equals(b.Content, "编辑"));
            MainWindowAlignmentAndPolishScenario.WithPointerHover(main, hoverEdit, () =>
            {
                Check(BrushColor(cardTodayA.Background) == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
                      BrushColor(cardTodayA.BorderBrush) == Color.FromRgb(0xD2, 0xCC, 0xE2) &&
                      cardTodayA.BorderThickness == new Thickness(1) &&
                      !cardTodayA.IsSelected,
                    "AC1: 悬停行内按钮时未选中便签卡不得复用选中底色或 2 DIP 选中轮廓");
            });

            // 2. 点击卡片正文切换选中，绝不勾选完成，且 0 次写盘
            var todayABody = VisualDescendants<TextBlock>(cardTodayA).Single(t => t.Uid == "NoteRowBodyText");
            RaiseMouseDown(todayABody);
            SettleLayout(main);
            var todayACheck = VisualDescendants<CheckBox>(cardTodayA).Single();
            Check(cardTodayA.IsSelected && todayACheck.IsChecked == false &&
                  selectedCountText.Text == "已选择 1 条" && batchBanner.IsVisible &&
                  files.CommitCount == writesBeforeSelection,
                $"AC1: 点击便签行应仅切换选中而不勾选完成且不写盘（selected={cardTodayA.IsSelected}, checked={todayACheck.IsChecked}, writes={files.CommitCount - writesBeforeSelection}）");

            // 再以键盘 Ctrl+Space 选中 今天乙 与 无日期甲（混合日期 + 无日期多选态）
            main.Activate();
            Keyboard.Focus(cardTodayB);
            WindowValidationInput.RaisePreviewKey(cardTodayB, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardUndatedA);
            WindowValidationInput.RaisePreviewKey(cardUndatedA, Key.Space, ModifierKeys.Control);
            SettleLayout(main);

            var afterSelectInner = SnapshotInnerBounds(cardTodayA, (Grid)cardTodayA.Child);
            var selBg = BrushColor(cardTodayA.Background);
            var selBorder = BrushColor(cardTodayA.BorderBrush);
            var delBtnFg = BrushColor(deleteSelectedButton.Foreground);
            var bannerBg = BrushColor(batchBanner.Background);
            var selOutlineCr = ContrastRatio(selBorder, selBg);
            var delBtnCr = ContrastRatio(delBtnFg, bannerBg);
            var toolbarBounds = Bounds(toolbar, root);
            var bannerBounds = Bounds(batchBanner, root);
            var activeSegBounds = Bounds(activeSegment, root);
            var completedSegBounds = Bounds(completedSegment, root);
            var searchBounds = Bounds(searchBox, root);

            report.WriteLine($"AC1 864x1000: selBg={selBg} selBorder={selBorder} outlineCR={selOutlineCr:F2} delFg={delBtnFg} bannerBg={bannerBg} delCR={delBtnCr:F2} toolbar={toolbarBounds} banner={bannerBounds}");
            Check(selBg == Color.FromRgb(0xE5, 0xDF, 0xFD) &&
                  selBorder == Color.FromRgb(0x63, 0x54, 0x95) &&
                  cardTodayA.BorderThickness == new Thickness(2) &&
                  Math.Abs(cardTodayA.Padding.Left - 13.0) <= 0.01 &&
                  selOutlineCr >= 3.0 &&
                  beforeSelectInner == afterSelectInner,
                $"AC1: 选中态须为浅紫底 #E5DFFD + 2 DIP 冷紫轮廓 #635495 且 0 DIP 漂移（bg={selBg}, border={selBorder}, cr={selOutlineCr:F2}）");
            Check(delBtnFg == Color.FromRgb(0x99, 0x2E, 0x3D) && delBtnCr >= 4.5,
                $"AC1: 多选横幅「删除所选」须为暮色危险深红 #992E3D 且对比度 >= 4.5:1（actual={delBtnFg}, cr={delBtnCr:F2}）");
            Check(selectedCountText.Text == "已选择 3 条" &&
                  bannerBounds.Top >= toolbarBounds.Bottom - GeometryTolerance &&
                  !bannerBounds.IntersectsWith(activeSegBounds) &&
                  !bannerBounds.IntersectsWith(completedSegBounds) &&
                  !bannerBounds.IntersectsWith(searchBounds),
                $"AC1: 多选横幅不得遮住状态分段或搜索框（toolbar={toolbarBounds}, banner={bannerBounds}）");
            Check(VisualDescendants<CheckBox>(cardTodayA).Single().IsChecked == false &&
                  VisualDescendants<CheckBox>(cardTodayB).Single().IsChecked == false &&
                  VisualDescendants<CheckBox>(cardUndatedA).Single().IsChecked == false &&
                  files.CommitCount == writesBeforeSelection,
                "AC1: 多选 3 条期间所有复选框保持未勾选且 0 次落盘");

            // 拍摄稿 12 清晰 144 DPI 实拍图（864x1000）
            listRegion.ScrollToTop();
            Keyboard.ClearFocus();
            SettleLayout(main);
            CaptureAtDpi(root, output.FullName, "01-multiselect-banner-144dpi", CaptureDpi);

            // 在 720x560 紧凑尺寸下再次核验多选横幅不遮住分段与搜索且三按钮全可达
            main.Width = 720;
            main.Height = 560;
            SettleLayout(main);
            var toolbar720 = Bounds(toolbar, root);
            var banner720 = Bounds(batchBanner, root);
            Check(banner720.Top >= toolbar720.Bottom - GeometryTolerance &&
                  !banner720.IntersectsWith(Bounds(activeSegment, root)) &&
                  !banner720.IntersectsWith(Bounds(searchBox, root)) &&
                  IsHitReachable(root, completeSelectedButton) &&
                  IsHitReachable(root, deleteSelectedButton) &&
                  IsHitReachable(root, clearSelectedButton),
                $"AC1: 720x560 紧凑窗口下多选横幅不得遮住状态/搜索且三项操作完整可达（banner720={banner720}）");
            CaptureAtDpi(root, output.FullName, "05-multiselect-720-compact-144dpi", CaptureDpi);
            main.Width = 864;
            main.Height = 1000;
            SettleLayout(main);

            // 3. 验证选择状态绝不持久化：磁盘无选区字段，重开新管理窗口选区为空
            var persistedJson = File.ReadAllText(path);
            Check(!persistedJson.Contains("selectedNote", StringComparison.OrdinalIgnoreCase) &&
                  files.CommitCount == writesBeforeSelection,
                "AC1: 选择状态绝不得写入设置文件");
            reopenedMain = CreateMainWindow(workspace, calendar, logger, effectiveAssetRoot);
            reopenedMain.Width = 864;
            reopenedMain.Height = 1000;
            reopenedMain.Show();
            reopenedMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(reopenedMain);
            var reopenedBanner = (Border)reopenedMain.FindName("NoteBatchActionsBanner");
            var reopenedSelectedCards = VisualDescendants<NoteSelectionCard>((StackPanel)reopenedMain.FindName("ActiveNoteRows"))
                .Count(c => c.IsSelected);
            Check(!reopenedBanner.IsVisible && reopenedSelectedCards == 0,
                $"AC1: 重开管理窗口时多选状态必须清空（banner={reopenedBanner.IsVisible}, selected={reopenedSelectedCards}）");
            reopenedMain.Close();
            reopenedMain = null;

            // 4. 左侧复选框仅勾选完成，与行多选彻底解耦（未选中的 过去日期记录 点复选框，不改变当前选区且只完成该条）
            var cardPast = FindNoteRow(activeRows, idPast);
            var pastCheck = VisualDescendants<CheckBox>(cardPast).Single();
            var writesBeforeSingleCheck = files.CommitCount;
            pastCheck.IsChecked = true;
            SettleLayout(main);
            SettleWindow(floating);
            Check(files.CommitCount == writesBeforeSingleCheck + 1 &&
                  workspace.Snapshot.Settings.Notes.Single(n => n.Id == idPast).IsCompleted &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA).IsCompleted &&
                  selectedCountText.Text == "已选择 3 条",
                "AC1: 勾选单条复选框仅完成该条便签，不连带多选状态也不清空其他已选行");
            // 立即撤销该单条完成以恢复 7 条未完成夹具
            Click(main, undoButton);
            SettleWindow(floating);
            Check(!workspace.Snapshot.Settings.Notes.Single(n => n.Id == idPast).IsCompleted,
                "单条复选框撤销应恢复夹具未完成状态");

            // 5. 可见范围边界：折叠日期分组、应用搜索筛选、切换未完成↔已完成分段时隐藏项移出选区，绝不被误批量操作
            var todaySection = GetDateSections(activeRows).Single(s => s.DateKey == "2026-07-17");
            Click(main, todaySection.Toggle); // 折叠今天组 -> 隐藏 今天甲、今天乙，仅剩 无日期甲
            Check(selectedCountText.Text == "已选择 1 条" && batchBanner.IsVisible,
                $"AC1: 折叠日期组后选区必须仅保留仍可见的无日期便签（actual='{selectedCountText.Text}'）");
            Click(main, todaySection.Toggle); // 重新展开今天组，先前移出的不复活
            Check(selectedCountText.Text == "已选择 1 条",
                "AC1: 重新展开日期组后已移出选区的隐藏项不得静默复活");

            // 选中 无日期甲 + 今天丙，再用搜索仅命中 无日期甲，批量完成只能作用于可见的 无日期甲
            main.Activate();
            var cardTodayC = FindNoteRow(activeRows, idTodayC);
            Keyboard.Focus(cardTodayC);
            WindowValidationInput.RaisePreviewKey(cardTodayC, Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Check(selectedCountText.Text == "已选择 2 条", "搜索筛选前置选区应为 2 条");
            searchBox.Text = "片头曲";
            WindowValidationInput.RaisePreviewKey(searchBox, Key.Enter);
            SettleLayout(main);
            Check(selectedCountText.Text == "已选择 1 条",
                $"AC1: 搜索过滤后仅可见所选项保留在选区（actual='{selectedCountText.Text}'）");
            var writesBeforeFilteredComplete = files.CommitCount;
            Click(main, completeSelectedButton);
            SettleWindow(floating);
            Check(files.CommitCount == writesBeforeFilteredComplete + 1 &&
                  workspace.Snapshot.Settings.Notes.Single(n => n.Id == idUndatedA).IsCompleted &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted &&
                  !FloatingHasNote(floating, idUndatedA),
                "AC1: 筛选下批量完成只能作用于当前可见所选项，被筛选隐藏的项绝不得被误完成");
            // 先清搜索验证被隐藏项在两窗仍保持未完成且可见，再撤销本次可见子集完成
            Click(main, clearSearchButton);
            SettleWindow(floating);
            Check(!FloatingHasNote(floating, idUndatedA) && FloatingHasNote(floating, idTodayC),
                "AC1: 清除搜索后悬浮窗必须仍显示未被误完成的原隐藏便签，且不包含已完成的可见项");
            Click(main, undoButton);
            SettleWindow(floating);

            // 切换到已完成分段：原未完成选区清空；选中已完成便签时保持对勾与细删除线且禁用「完成所选」
            cardTodayA = FindNoteRow(activeRows, idTodayA);
            Keyboard.Focus(cardTodayA);
            WindowValidationInput.RaisePreviewKey(cardTodayA, Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Check(selectedCountText.Text == "已选择 1 条", "切换分段前选中 1 条未完成便签");
            Click(main, completedSegment);
            Check(!batchBanner.IsVisible && selectedCountText.Text == "已选择 0 条",
                "AC1: 切换到已完成分段时未完成选区必须清空并收起横幅");
            var cardDoneA = FindNoteRow(completedRows, idDoneA);
            var doneBody = VisualDescendants<TextBlock>(cardDoneA).Single(t => t.Uid == "NoteRowBodyText");
            Check(VisualDescendants<CheckBox>(cardDoneA).Single().IsChecked == true &&
                  doneBody.TextDecorations is { Count: 1 } &&
                  BrushColor(cardDoneA.Background) == Color.FromRgb(0xFF, 0xFE, 0xFD),
                "AC1: 已完成便签未选中时保持珠光白底、已勾选状态与删除线");
            Keyboard.Focus(cardDoneA);
            WindowValidationInput.RaisePreviewKey(cardDoneA, Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Check(cardDoneA.IsSelected &&
                  BrushColor(cardDoneA.Background) == Color.FromRgb(0xE5, 0xDF, 0xFD) &&
                  VisualDescendants<CheckBox>(cardDoneA).Single().IsChecked == true &&
                  doneBody.TextDecorations is { Count: 1 } &&
                  !completeSelectedButton.IsEnabled &&
                  deleteSelectedButton.IsEnabled &&
                  clearSelectedButton.IsEnabled,
                "AC1: 已完成分段选中时区分浅紫选中态与已完成对勾/删除线，并禁用「完成所选」");
            // 键盘在批量横幅内按 Esc 取消选择并安全归还焦点
            Keyboard.Focus(clearSelectedButton);
            WindowValidationInput.RaisePreviewKey(clearSelectedButton, Key.Escape);
            SettleLayout(main);
            Check(!batchBanner.IsVisible && Keyboard.FocusedElement is UIElement { IsVisible: true },
                "AC2: 批量横幅内按 Esc 必须取消选择并将焦点安全归还列表");
            Click(main, activeSegment);

            // =========================================================================
            // AC2：纯键盘多选/取消/确认删除/完成、单次原子写盘、双窗与提醒同步、全套故障/竞态防线
            // =========================================================================
            // 用键盘选 3 条：今天甲、今天乙（Shift+Down）、无日期甲（Ctrl+Space）
            cardTodayA = FindNoteRow(activeRows, idTodayA);
            cardTodayB = FindNoteRow(activeRows, idTodayB);
            cardUndatedA = FindNoteRow(activeRows, idUndatedA);
            main.Activate();
            Keyboard.Focus(cardTodayA);
            WindowValidationInput.RaisePreviewKey(cardTodayA, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardTodayB);
            WindowValidationInput.RaisePreviewKey(cardTodayB, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardUndatedA);
            WindowValidationInput.RaisePreviewKey(cardUndatedA, Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Check(selectedCountText.Text == "已选择 3 条", "AC2 键盘多选前置应为 3 条");

            // 1. 批量删除确认框：默认安全聚焦「取消」、显示精确数量与 10 秒可撤销提示、144 DPI 实拍（稿 15）
            string? confirmTitle = null;
            string? confirmBody = null;
            bool cancelIsSafeDefault = false;
            var writesBeforeCancelDel = files.CommitCount;
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: false, inspect: dialog =>
            {
                SettleWindow(dialog);
                confirmTitle = dialog.Title;
                confirmBody = dialog.BodyText.Text;
                cancelIsSafeDefault = dialog.CancelButton.IsDefault && dialog.CancelButton.IsCancel;
                CaptureWindowAtDpi(dialog, output.FullName, "02-batch-delete-confirm-144dpi", CaptureDpi);
            });
            Keyboard.Focus(cardUndatedA);
            WindowValidationInput.RaisePreviewKey(cardUndatedA, Key.Delete);
            SettleLayout(main);
            Check(confirmTitle == "删除所选便签" &&
                  confirmBody is not null &&
                  confirmBody.Contains("确定删除所选 3 条便签吗", StringComparison.Ordinal) &&
                  confirmBody.Contains("删除后 10 秒内可撤销", StringComparison.Ordinal) &&
                  cancelIsSafeDefault &&
                  files.CommitCount == writesBeforeCancelDel &&
                  selectedCountText.Text == "已选择 3 条" &&
                  workspace.Snapshot.Settings.Notes.Count == 9 &&
                  !undoButton.IsVisible,
                $"AC2: 批量删除确认框须显示数量与 10 秒可撤销、默认安全取消且保留原选区（title='{confirmTitle}', body='{confirmBody}', safeDefault={cancelIsSafeDefault}）");

            // 2. 键盘重复激活防线（IsRepeat=true 在行 Delete、完成所选 Enter/Space、删除所选 Enter/Space 上均不提交）
            var writesBeforeRepeat = files.CommitCount;
            var repeatDelHandled = RaisePreviewKeyWithRepeat(cardUndatedA, Key.Delete, ModifierKeys.None, isRepeat: true);
            Keyboard.Focus(completeSelectedButton);
            var repeatCompleteHandled = RaisePreviewKeyWithRepeat(completeSelectedButton, Key.Enter, ModifierKeys.None, isRepeat: true);
            Keyboard.Focus(deleteSelectedButton);
            var repeatDelBtnHandled = RaisePreviewKeyWithRepeat(deleteSelectedButton, Key.Space, ModifierKeys.None, isRepeat: true);
            SettleLayout(main);
            Check(repeatDelHandled && repeatCompleteHandled && repeatDelBtnHandled &&
                  files.CommitCount == writesBeforeRepeat &&
                  selectedCountText.Text == "已选择 3 条" &&
                  !undoButton.IsVisible,
                "AC2: IsRepeat 重复按键不得触发批量完成、批量删除或弹出重复确认框");

            // 3. 故障防线 A：批量完成模拟磁盘写盘失败（0 写入、0 半批、不假成功、保留选区、就近报错）
            var writesBeforeFault = files.CommitCount;
            files.FailNextWrite = true;
            Click(main, completeSelectedButton);
            files.FailNextWrite = false;
            Check(files.CommitCount == writesBeforeFault &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA).IsCompleted &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayB).IsCompleted &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idUndatedA).IsCompleted &&
                  selectedCountText.Text == "已选择 3 条" &&
                  !undoButton.IsVisible &&
                  statusText.Text.StartsWith("完成失败：", StringComparison.Ordinal),
                $"AC2: 批量完成写盘失败必须整批不变、不报假成功并保留选区（writes={files.CommitCount - writesBeforeFault}, status='{statusText.Text}'）");

            // 4. 故障防线 B：批量删除模拟磁盘写盘失败（0 写入、0 半批、保留选区、就近报错）
            files.FailNextWrite = true;
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            Click(main, deleteSelectedButton);
            files.FailNextWrite = false;
            Check(files.CommitCount == writesBeforeFault &&
                  workspace.Snapshot.Settings.Notes.Count == 9 &&
                  selectedCountText.Text == "已选择 3 条" &&
                  !undoButton.IsVisible &&
                  statusText.Text.StartsWith("删除失败：", StringComparison.Ordinal),
                $"AC2: 批量删除写盘失败必须整批不变、不报假成功并保留选区（writes={files.CommitCount - writesBeforeFault}, status='{statusText.Text}'）");

            // 5. 故障防线 C：提交前目标缺失（删除确认框打开期间外部删掉其中 1 条，确认后整批拒绝、0 半批删除）
            var savedUndatedA = workspace.Snapshot.Settings.Notes.Single(n => n.Id == idUndatedA);
            var writesBeforeExternalDelete = files.CommitCount;
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true, inspect: _ =>
            {
                var extDel = workspace.Apply(new DeleteNoteChange(idUndatedA));
                Check(extDel.Succeeded, "模拟确认框打开期间外部删除目标失败");
            });
            Click(main, deleteSelectedButton);
            SettleLayout(main);
            // 外部删除写了 1 次；整批删除本身必须写了 0 次且今天甲/今天乙均保留！
            Check(files.CommitCount == writesBeforeExternalDelete + 1 &&
                  workspace.Snapshot.Settings.Notes.Any(n => n.Id == idTodayA) &&
                  workspace.Snapshot.Settings.Notes.Any(n => n.Id == idTodayB) &&
                  !undoButton.IsVisible &&
                  statusText.Text.Contains("未找到所选便签", StringComparison.Ordinal) &&
                  selectedCountText.Text == "已选择 2 条",
                $"AC2: 确认框打开期间任一目标缺失必须拒绝整批删除且保留剩余选区（writesDelta={files.CommitCount - writesBeforeExternalDelete}, status='{statusText.Text}', sel='{selectedCountText.Text}'）");
            // 恢复被外部删掉的 无日期甲，重新选中 3 条
            Check(workspace.Apply(new RestoreDeletedNoteChange(savedUndatedA, new Dictionary<string, ReminderRuleState>())).Succeeded,
                "恢复外部删除测试夹具失败");
            SettleLayout(main);

            // 6. 故障防线 D：提交前目标状态已变更（1 条未完成 + 1 条已完成直接提交整批完成 -> 0 写入、0 半批、无假成功）
            var writesBeforeStaleState = files.CommitCount;
            var staleStateCommit = workspace.ApplyWithUndo(
                new SetNotesCompletionChange([idTodayA, idDoneA], true),
                WorkspaceUndoSurface.Main);
            Check(!staleStateCommit.Succeeded &&
                  files.CommitCount == writesBeforeStaleState &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA).IsCompleted &&
                  workspace.UndoOffer is null,
                "AC2: 任一目标状态已变更时整批完成必须整批拒绝且 0 写入");

            // 7. 正常纯键盘触发批量完成 + 连点防重入：精确 1 次写盘、计数/提醒/双窗同步、仅发起窗出现撤销
            Click(main, clearSelectedButton);
            main.Activate();
            cardTodayA = FindNoteRow(activeRows, idTodayA);
            cardTodayB = FindNoteRow(activeRows, idTodayB);
            cardUndatedA = FindNoteRow(activeRows, idUndatedA);
            Keyboard.Focus(cardTodayA);
            WindowValidationInput.RaisePreviewKey(cardTodayA, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardTodayB);
            WindowValidationInput.RaisePreviewKey(cardTodayB, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardUndatedA);
            WindowValidationInput.RaisePreviewKey(cardUndatedA, Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Check(selectedCountText.Text == "已选择 3 条", $"批量完成前置应选中 3 条，actual='{selectedCountText.Text}'");

            var writesBeforeBatchComplete = files.CommitCount;
            Keyboard.Focus(completeSelectedButton);
            WindowValidationInput.RaiseKey(completeSelectedButton, Key.Enter);
            // 紧接二次激活（模拟连点/重激活）不得产生第二次写入或覆盖撤销
            completeSelectedButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            SettleWindow(floating);

            Check(files.CommitCount == writesBeforeBatchComplete + 1,
                $"AC2: 整批完成 3 条必须严格只写磁盘 1 次（actual writes={files.CommitCount - writesBeforeBatchComplete}）");
            Check(activeCountText.Text == "4" && completedCountText.Text == "5" &&
                  recordCountText.Text == "4 个待办" &&
                  !batchBanner.IsVisible &&
                  !FloatingHasNote(floating, idTodayA) &&
                  !FloatingHasNote(floating, idTodayB) &&
                  !FloatingHasNote(floating, idUndatedA) &&
                  FloatingHasNote(floating, idTodayC),
                $"AC2: 批量完成后两窗列表与分段计数必须实时同步（active={activeCountText.Text}, completed={completedCountText.Text}）");
            Check(coordinator.ActiveEntryCount == 1 &&
                  workspace.Snapshot.Settings.ReminderStates[repeatRule.Id].LastDispositionOccurrenceKey ==
                  workspace.Snapshot.Settings.ReminderStates[repeatRule.Id].LastDeliveredOccurrenceKey,
                $"AC2: 批量完成必须同步处置已送达提醒并移除提醒中心条目（activeEntries={coordinator.ActiveEntryCount}）");
            Check(undoButton.IsVisible &&
                  statusText.Text == "已完成 3 条便签 ·" &&
                  AutomationProperties.GetName(undoButton) == "撤销完成 3 条便签" &&
                  !floating.FloatingDeleteUndoButton.IsVisible,
                $"AC3: 撤销入口必须仅出现在发起的管理窗口（mainUndo={undoButton.IsVisible}, floatingUndo={floating.FloatingDeleteUndoButton.IsVisible}, status='{statusText.Text}'）");

            CaptureAtDpi(root, output.FullName, "03-batch-complete-undo-banner-144dpi", CaptureDpi);

            // =========================================================================
            // AC3-1：完成整批撤销——推进周期与日历游标至当前时刻，绝不补发过去错过的周期！
            // =========================================================================
            // 聚焦撤销按钮暂停 10 秒倒计时，并推进时钟跨越：
            // - b393-calendar 的 16:40 周期
            // - b393-repeat 的 16:50、17:05 两次周期
            main.Activate();
            undoButton.Focus();
            SettleLayout(main);
            clock.UtcNow = BaseUtc.AddMinutes(37); // 17:07:00 +08:00
            workspace.ExpireUndoIfDue();
            Check(undoButton.IsVisible && workspace.UndoOffer is not null,
                "AC3: 焦点停在管理窗撤销按钮上时 10 秒倒计时必须暂停");

            var writesBeforeUndoComplete = files.CommitCount;
            Click(main, undoButton);
            SettleWindow(floating);
            var dueAfterReopen = workspace.GetDueReminderOccurrences(clock.UtcNow)
                .Where(o => o.Rule.Id is "b393-repeat" or "b393-calendar" or "b393-once")
                .ToArray();
            var repeatStateAfterUndo = workspace.Snapshot.Settings.ReminderStates[repeatRule.Id];
            var calStateAfterUndo = workspace.Snapshot.Settings.ReminderStates[calendarRule.Id];

            report.WriteLine($"AC3 complete-undo: writes={files.CommitCount - writesBeforeUndoComplete} dueNow={dueAfterReopen.Length} repeatCursor={repeatStateAfterUndo.HandledThroughUtc:O} calCursor={calStateAfterUndo.HandledThroughUtc:O}");
            Check(files.CommitCount == writesBeforeUndoComplete + 1 &&
                  !undoButton.IsVisible &&
                  statusText.Text == "已撤销完成 3 条便签。" &&
                  activeCountText.Text == "7" && completedCountText.Text == "2" &&
                  FloatingHasNote(floating, idTodayA) &&
                  FloatingHasNote(floating, idTodayB) &&
                  FloatingHasNote(floating, idUndatedA),
                $"AC3: 完成整批撤销必须单次写盘并重开全部 3 条且同步双窗（writes={files.CommitCount - writesBeforeUndoComplete}, active={activeCountText.Text}）");
            Check(dueAfterReopen.Length == 0 &&
                  repeatStateAfterUndo.HandledThroughUtc == BaseUtc.AddMinutes(35) &&
                  calStateAfterUndo.HandledThroughUtc == BaseUtc.AddMinutes(10),
                $"AC3: 完成撤销必须将周期/日历游标推进至当前时刻且绝不补发过去周期（due={dueAfterReopen.Length}, repeatCursor={repeatStateAfterUndo.HandledThroughUtc}, calCursor={calStateAfterUndo.HandledThroughUtc}）");
            // 严格未来的周期与未来一次性规则仍正常触发
            Check(workspace.GetDueReminderOccurrences(BaseUtc.AddMinutes(50)).Any(o => o.Rule.Id == repeatRule.Id) &&
                  workspace.GetDueReminderOccurrences(futureOnceRule.ScheduledUtc).Any(o => o.Rule.Id == futureOnceRule.Id),
                "AC3: 完成撤销后严格未来的周期提醒与未到期一次性提醒必须仍可正常触发");

            // =========================================================================
            // AC3-2：删除整批撤销——单次原子写盘、ID 冲突整批拒绝、原顺序与规则状态完整恢复
            // =========================================================================
            // 选择跨分组 3 条：海湾渡轮（含稍后状态）、今天乙（同日中间位置 + 双规则）、无日期乙
            var orderBeforeDelete = workspace.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
            var statesBeforeDelete = workspace.Snapshot.Settings.ReminderStates
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
            var snapshotFuture = workspace.Snapshot.Settings.Notes.Single(n => n.Id == idFuture);
            var todayVisualBefore = VisualDescendants<NoteSelectionCard>(activeRows)
                .Where(c => c.IsVisible)
                .Select(c => (string)c.Tag)
                .ToArray();

            cardFuture = FindNoteRow(activeRows, idFuture);
            cardTodayB = FindNoteRow(activeRows, idTodayB);
            var cardUndatedB = FindNoteRow(activeRows, idUndatedB);
            Keyboard.Focus(cardFuture);
            WindowValidationInput.RaisePreviewKey(cardFuture, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardTodayB);
            WindowValidationInput.RaisePreviewKey(cardTodayB, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(cardUndatedB);
            WindowValidationInput.RaisePreviewKey(cardUndatedB, Key.Space, ModifierKeys.Control);
            SettleLayout(main);

            var writesBeforeBatchDelete = files.CommitCount;
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            Keyboard.Focus(deleteSelectedButton);
            WindowValidationInput.RaiseKey(deleteSelectedButton, Key.Enter);
            SettleLayout(main);
            SettleWindow(floating);

            Check(files.CommitCount == writesBeforeBatchDelete + 1 &&
                  workspace.Snapshot.Settings.Notes.Count == 6 &&
                  !workspace.Snapshot.Settings.ReminderStates.ContainsKey(deleteSnoozeRule.Id) &&
                  !workspace.Snapshot.Settings.ReminderStates.ContainsKey(calendarRule.Id) &&
                  !FloatingHasNote(floating, idFuture) &&
                  !FloatingHasNote(floating, idTodayB) &&
                  !FloatingHasNote(floating, idUndatedB) &&
                  undoButton.IsVisible &&
                  statusText.Text == "已删除 3 条便签。" &&
                  !floating.FloatingDeleteUndoButton.IsVisible,
                $"AC2/AC3: 批量删除必须单次写盘、清理规则状态、同步双窗并仅在管理窗提供撤销（writes={files.CommitCount - writesBeforeBatchDelete}, count={workspace.Snapshot.Settings.Notes.Count}）");

            // 1. 撤销写盘失败：0 写入、0 恢复、保留撤销按钮供重试
            var writesBeforeUndoFault = files.CommitCount;
            files.FailNextWrite = true;
            Click(main, undoButton);
            files.FailNextWrite = false;
            Check(files.CommitCount == writesBeforeUndoFault &&
                  workspace.Snapshot.Settings.Notes.Count == 6 &&
                  undoButton.IsVisible &&
                  statusText.Text.StartsWith("撤销失败：", StringComparison.Ordinal),
                $"AC3: 撤销写盘失败必须整批不恢复并保留撤销入口（status='{statusText.Text}'）");

            // 2. 注入标识（ID）冲突：重新插入同 ID 的 海湾渡轮 占位记录，点击撤销必须整批拒绝（0 写入、0 半批恢复、不覆盖现有记录）
            Check(workspace.Apply(new RestoreDeletedNoteChange(
                snapshotFuture with { Text = "同ID新占位便签（不得被撤销覆盖）" },
                new Dictionary<string, ReminderRuleState>())).Succeeded,
                "注入同 ID 冲突夹具失败");
            SettleLayout(main);
            var writesBeforeConflict = files.CommitCount;
            Click(main, undoButton);
            SettleLayout(main);
            Check(files.CommitCount == writesBeforeConflict &&
                  workspace.Snapshot.Settings.Notes.Count == 7 &&
                  workspace.Snapshot.Settings.Notes.Single(n => n.Id == idFuture).Text == "同ID新占位便签（不得被撤销覆盖）" &&
                  workspace.Snapshot.Settings.Notes.All(n => n.Id != idTodayB && n.Id != idUndatedB) &&
                  undoButton.IsVisible &&
                  statusText.Text.Contains("无法撤销删除", StringComparison.Ordinal),
                $"AC3: 标识冲突必须整批拒绝撤销、0 写入、不覆盖现有记录并清晰报错（writes={files.CommitCount - writesBeforeConflict}, status='{statusText.Text}'）");
            CaptureAtDpi(root, output.FullName, "04-undo-id-conflict-error-144dpi", CaptureDpi);

            // 3. 解除 ID 冲突并在删除后新增一条便签，使用 Ctrl+Z 单次原子恢复整批：原相对顺序与规则状态完整还原
            Check(workspace.Apply(new DeleteNoteChange(idFuture)).Succeeded, "移除冲突占位便签失败");
            Check(workspace.Apply(new SaveNoteChange(null, "删除后新加便签", new DateTime(2026, 7, 10), false, Array.Empty<string>(), Array.Empty<ReminderRule>())).Succeeded,
                "删除后新增便签夹具失败");
            var addedAfterId = NoteId("删除后新加便签");
            SettleLayout(main);

            var writesBeforeCtrlZ = files.CommitCount;
            main.Activate();
            Keyboard.Focus(listRegion);
            var ctrlZHandled = WindowValidationInput.RaisePreviewKey(main, Key.Z, ModifierKeys.Control);
            // 再次 Ctrl+Z（已无撤销）不得再写盘
            _ = WindowValidationInput.RaisePreviewKey(main, Key.Z, ModifierKeys.Control);
            SettleLayout(main);
            SettleWindow(floating);

            var restoredOrder = workspace.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
            var diskAfterUndo = store.Load(path).Settings;
            var todayVisualAfter = VisualDescendants<NoteSelectionCard>(activeRows)
                .Where(c => c.IsVisible && (string)c.Tag != addedAfterId)
                .Select(c => (string)c.Tag)
                .ToArray();

            report.WriteLine($"AC3 delete-undo: ctrlZ={ctrlZHandled} writes={files.CommitCount - writesBeforeCtrlZ} orderExact={restoredOrder.SequenceEqual(orderBeforeDelete.Append(addedAfterId))} visualOrderExact={todayVisualAfter.SequenceEqual(todayVisualBefore)}");
            Check(ctrlZHandled &&
                  files.CommitCount == writesBeforeCtrlZ + 1 &&
                  !undoButton.IsVisible &&
                  statusText.Text == "已撤销删除 3 条便签。" &&
                  restoredOrder.SequenceEqual(orderBeforeDelete.Append(addedAfterId)) &&
                  diskAfterUndo.Notes.Select(n => n.Id).SequenceEqual(orderBeforeDelete.Append(addedAfterId)) &&
                  todayVisualAfter.SequenceEqual(todayVisualBefore) &&
                  diskAfterUndo.ReminderStates[deleteSnoozeRule.Id] == statesBeforeDelete[deleteSnoozeRule.Id] &&
                  diskAfterUndo.ReminderStates[calendarRule.Id] == statesBeforeDelete[calendarRule.Id] &&
                  FloatingHasNote(floating, idFuture) &&
                  FloatingHasNote(floating, idTodayB) &&
                  FloatingHasNote(floating, idUndatedB),
                $"AC3: Ctrl+Z 删除整批撤销必须单次写盘完整恢复原顺序、稍后/游标规则状态并同步双窗（writes={files.CommitCount - writesBeforeCtrlZ}）");

            report.WriteLine(failures.Count == 0 ? "PASS" : string.Join(Environment.NewLine, failures));
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        catch (Exception error)
        {
            return (false, $"#393 场景异常：{error.GetType().Name}: {error.Message}");
        }
        finally
        {
            reopenedMain?.Close();
            floating?.Close();
            main?.Close();
            coordinator?.Dispose();
            theme.Apply();
            DeleteSettingsFiles(path);
            if (File.Exists(path + ".jsonl")) File.Delete(path + ".jsonl");
        }
    }

    private sealed record DateSectionHandle(string DateKey, Button Toggle, StackPanel Rows);

    private static DateSectionHandle[] GetDateSections(StackPanel container) =>
        container.Children.OfType<Grid>()
            .Where(g => g.Uid == "NoteDateTimelineSection")
            .Select(section =>
            {
                var toggle = VisualDescendants<Button>(section).Single(b => b.Uid == "NoteDateDisclosure");
                var host = VisualDescendants<Border>(section).Single(b => b.Uid == "NoteDateRowsReveal");
                var rows = VisualDescendants<StackPanel>(host).Single(p => p.Uid == "NoteDateRows");
                return new DateSectionHandle((string)toggle.Tag, toggle, rows);
            })
            .ToArray();

    private static NoteSelectionCard FindNoteRow(DependencyObject root, string noteId) =>
        VisualDescendants<NoteSelectionCard>(root)
            .Single(card => string.Equals(card.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));

    private static bool FloatingHasNote(FloatingWindow floating, string noteId) =>
        VisualDescendants<CheckBox>(floating.FloatingRows)
            .Any(box => string.Equals(box.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));

    private static void RaiseMouseDown(UIElement target)
    {
        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent,
            Source = target
        };
        target.RaiseEvent(args);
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
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs.IsRepeat。");
                field.SetValue(args, true);
            }
        }

        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
    }

    private static void SettleWindow(Window window)
    {
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
    }

    private static void Click(MainWindow main, ButtonBase button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static string SnapshotInnerBounds(NoteSelectionCard card, Grid layout)
    {
        var box = VisualDescendants<CheckBox>(card).Single();
        var body = VisualDescendants<TextBlock>(card).Single(t => t.Uid == "NoteRowBodyText");
        var edit = VisualDescendants<Button>(card).Single(b => Equals(b.Content, "编辑"));
        var delete = VisualDescendants<Button>(card).Single(b => Equals(b.Content, "删除"));
        static string Fmt(Rect r) => FormattableString.Invariant($"{r.Left:0.#},{r.Top:0.#},{r.Width:0.#},{r.Height:0.#}");
        return $"box={Fmt(Bounds(box, card))};body={Fmt(Bounds(body, card))};edit={Fmt(Bounds(edit, card))};del={Fmt(Bounds(delete, card))};layout={Fmt(Bounds(layout, card))}";
    }

    private static bool IsHitReachable(FrameworkElement root, FrameworkElement target)
    {
        var box = Bounds(target, root);
        if (box.Width <= 0 || box.Height <= 0)
        {
            return false;
        }

        var hit = root.InputHitTest(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2)) as DependencyObject;
        return hit is not null && (ReferenceEquals(hit, target) || target.IsAncestorOf(hit));
    }

    private static void CaptureAtDpi(FrameworkElement root, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var scale = dpi / 96.0;
        var pixelWidth = Math.Max(1, (int)Math.Round(root.ActualWidth * scale));
        var pixelHeight = Math.Max(1, (int)Math.Round(root.ActualHeight * scale));
        var shot = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        shot.Render(root);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static void CaptureWindowAtDpi(Window window, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var visualRoot = VisualTreeHelper.GetChildrenCount(window) > 0
            ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement ?? window
            : window;
        var width = Math.Max(1, visualRoot.ActualWidth > 0 ? visualRoot.ActualWidth : window.ActualWidth);
        var height = Math.Max(1, visualRoot.ActualHeight > 0 ? visualRoot.ActualHeight : window.ActualHeight);
        var scale = dpi / 96.0;
        var shot = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)),
            dpi,
            dpi,
            PixelFormats.Pbgra32);
        shot.Render(visualRoot);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static Color BrushColor(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color : Colors.Transparent;

    private static double LinearChannel(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double RelativeLuminance(Color color) =>
        0.2126 * LinearChannel(color.R) +
        0.7152 * LinearChannel(color.G) +
        0.0722 * LinearChannel(color.B);

    private static double ContrastRatio(Color first, Color second)
    {
        var l1 = RelativeLuminance(first);
        var l2 = RelativeLuminance(second);
        var hi = Math.Max(l1, l2);
        var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static TagRecord CreateTag(DesktopWorkspace workspace, string name, string color)
    {
        var result = workspace.Apply(new CreateTagChange(name, color));
        if (!result.Succeeded || result.CreatedTag is null)
        {
            throw new InvalidOperationException($"创建测试标签 {name} 失败：{result.Error}");
        }

        return result.CreatedTag;
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        DiagnosticLogger logger,
        string assetRoot) =>
        new(workspace, logger, assetRoot)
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
        private static readonly UTF8Encoding Utf8NoBom = new(false);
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
