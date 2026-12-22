using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #395：两窗筛选、搜索与结果计数一致恢复（故事 5、11、19、21、22 · 稿 03、05、07、10、23）。
// 覆盖：稿 03 悬浮窗有匹配结果时的「生活 · 清除筛选」摘要与原地清除返焦、
// 工作区标签（全部/无标签/任一/全部）与倒计时/便签状态/精确日期/未设日期/正文搜索、
// 重开管理窗同步当前筛选且搜索词绝不写盘、条件数逐项计算且匹配方式不单计、
// 结果数随到期/筛选/清空实时同步与底栏反馈优先级恢复、Ctrl+F 跨页快捷键、
// 仅便签条件退出悬浮窗系统下班、悬浮窗仅列未完成便签与进行中个人目标、
// 720x560 窄窗筛选弹层边界、多条件无结果与初次空态区分、跨窗清除保草稿与保窗口位置及四态 144 DPI 实拍。
internal static class MainAndFloatingFilterSyncScenario
{
    private const double CaptureDpi = 144.0;
    private const double GeometryTolerance = 0.5;

    // 2026-07-17 16:31:24 +08:00（2026 年 7 月有效工作日，18:00 下班）
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"main-floating-filter-395-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-floating-filter-395"));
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
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();
            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: files, clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store);

            Check(workspace.Apply(new SavePreferencesChange(
                "Second",
                4600.00m,
                new TimeSpan(9, 0, 0),
                new TimeSpan(18, 0, 0))).Succeeded, "初始化偏好失败");

            var lifeTag = workspace.Apply(new CreateTagChange("生活", null)).CreatedTag
                ?? throw new InvalidOperationException("无法创建生活标签");
            var workTag = workspace.Apply(new CreateTagChange("工作", null)).CreatedTag
                ?? throw new InvalidOperationException("无法创建工作标签");
            var focusTag = workspace.Apply(new CreateTagChange("重要", null)).CreatedTag
                ?? throw new InvalidOperationException("无法创建重要标签");

            // 预置倒计时（含进行中、已到期、双标签、无标签；即将到期项在到期计数阶段补入，以便稿 03 复现 2 条全景）
            Check(workspace.Apply(new SaveCountdownChange("cd-beach", "周末去看海", BaseUtc.AddDays(1).AddHours(16).AddMinutes(28).AddSeconds(36), [lifeTag.Id])).Succeeded, "seed cd-beach");
            Check(workspace.Apply(new SaveCountdownChange("cd-art", "插画展闭幕", BaseUtc.AddDays(9).AddHours(1).AddMinutes(28).AddSeconds(36), [lifeTag.Id, workTag.Id])).Succeeded, "seed cd-art");
            Check(workspace.Apply(new SaveCountdownChange("cd-work", "项目截止", BaseUtc.AddDays(2), [workTag.Id])).Succeeded, "seed cd-work");
            Check(workspace.Apply(new SaveCountdownChange("cd-untagged", "随手记", BaseUtc.AddDays(3), [])).Succeeded, "seed cd-untagged");
            Check(workspace.Apply(new SaveCountdownChange("cd-expired", "旧演出", BaseUtc.AddHours(-2), [lifeTag.Id])).Succeeded, "seed cd-expired");

            // 预置便签（含精确日期、未设日期、已完成、双标签、无标签）
            Check(workspace.Apply(new SaveNoteChange(null, "周末带相机看海", new DateTime(2026, 7, 19), false, [lifeTag.Id], Array.Empty<ReminderRule>())).Succeeded, "seed n-beach");
            Check(workspace.Apply(new SaveNoteChange(null, "整理海岸行程", null, false, [lifeTag.Id, workTag.Id], Array.Empty<ReminderRule>())).Succeeded, "seed n-undated");
            Check(workspace.Apply(new SaveNoteChange(null, "提交周报", new DateTime(2026, 7, 17), false, [workTag.Id], Array.Empty<ReminderRule>())).Succeeded, "seed n-work");
            Check(workspace.Apply(new SaveNoteChange(null, "无标签无日期便签", null, false, [], Array.Empty<ReminderRule>())).Succeeded, "seed n-untagged");
            Check(workspace.Apply(new SaveNoteChange(null, "已完成海岸整理", new DateTime(2026, 7, 19), true, [lifeTag.Id], Array.Empty<ReminderRule>())).Succeeded, "seed n-done");

            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            main = CreateMainWindow(workspace, calendar, settingsPath + ".jsonl", effectiveAssetRoot);
            floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));

            main.Width = 864;
            main.Height = 1000;
            main.Show();
            main.Activate();
            floating.Show();

            var calendarLoad = calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => calendarLoad.IsCompletedSuccessfully && calendar.State == "Ready", 5000),
                $"2026 随包节假日日历应就绪（state={calendar.State}）");

            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            floating.UpdateTime(clock.UtcNow);
            SettleBoth(main, floating);

            var mainRoot = (FrameworkElement)main.Content;
            var mainInitialPos = new Point(main.Left, main.Top);
            var floatingInitialPos = new Point(floating.Left, floating.Top);

            string CaptureMain(string id, Popup? openPopup = null)
            {
                var file = CaptureFrame(mainRoot, openPopup, output.FullName, id, CaptureDpi, Check);
                capturedPaths.Add(file);
                return file;
            }

            string CaptureFloating(string id)
            {
                var file = CaptureFrame(floating.TaskWrap, null, output.FullName, id, CaptureDpi, Check);
                capturedPaths.Add(file);
                return file;
            }

            bool WindowPositionsPreserved() =>
                Math.Abs(main.Left - mainInitialPos.X) <= GeometryTolerance &&
                Math.Abs(main.Top - mainInitialPos.Y) <= GeometryTolerance &&
                Math.Abs(floating.Left - floatingInitialPos.X) <= GeometryTolerance &&
                Math.Abs(floating.Top - floatingInitialPos.Y) <= GeometryTolerance;

            var filterButton = Required<Button>(main, "FilterButton");
            var filterButtonText = Required<TextBlock>(main, "FilterButtonText");
            var filterPopup = Required<Popup>(main, "FilterPopup");
            var filterTagOptions = Required<WrapPanel>(main, "FilterTagOptions");
            var untaggedOnly = Required<ToggleButton>(main, "UntaggedOnly");
            var tagMatchModeGroup = Required<StackPanel>(main, "TagMatchModeGroup");
            var anyTagMode = Required<ToggleButton>(main, "AnyTagMode");
            var allTagMode = Required<ToggleButton>(main, "AllTagMode");
            var countdownAll = Required<ToggleButton>(main, "CountdownAllFilter");
            var countdownActive = Required<ToggleButton>(main, "CountdownActiveFilter");
            var countdownExpired = Required<ToggleButton>(main, "CountdownExpiredFilter");
            var noteAll = Required<ToggleButton>(main, "NoteAllFilter");
            var noteActive = Required<ToggleButton>(main, "NoteActiveFilter");
            var noteCompleted = Required<ToggleButton>(main, "NoteCompletedFilter");
            var noteUndated = Required<ToggleButton>(main, "NoteUndatedFilter");
            var noteDateFilter = Required<DatePicker>(main, "NoteDateFilter");
            var clearNoteDate = Required<Button>(main, "ClearNoteDateFilter");
            var clearFilterBtn = Required<Button>(main, "ClearFilterButton");
            var resetCountdownEmpty = Required<Button>(main, "ResetEmptyCountdownFiltersButton");
            var resetNotesEmpty = Required<Button>(main, "ResetEmptyNotesFiltersButton");
            var recordCountText = Required<TextBlock>(main, "RecordCountText");
            var statusText = Required<TextBlock>(main, "StatusText");
            var noteSearch = Required<TextBox>(main, "NoteSearch");
            var countdownName = Required<TextBox>(main, "CountdownName");
            var noteText = Required<TextBox>(main, "NoteText");
            var mainStatusUndo = Required<Button>(main, "MainStatusUndoButton");

            ToggleButton TagChip(string tagId) => filterTagOptions.Children
                .OfType<ToggleButton>()
                .Single(b => string.Equals(b.Uid, tagId, StringComparison.OrdinalIgnoreCase));

            var diskBytesBeforeFiltering = File.ReadAllBytes(settingsPath);
            var diskCommitsBeforeFiltering = files.CommitCount;

            // =========================================================================
            // 1. 稿 03：悬浮窗有匹配结果时的「生活 · 清除筛选」入口、对比度、无遮挡、改名同步与原地清除返焦
            // =========================================================================
            Check(HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  !HasVisibleText(floating.TaskWrap, "旧演出") &&
                  floating.CoastSignature.IsVisible &&
                  !floating.FloatingFilterSummaryClearButton.IsVisible &&
                  string.IsNullOrEmpty(statusText.Text),
                "初始无筛选工作日态应显示距离下班与签名、隐藏清除筛选入口、主窗底栏右侧留空且不含已到期项");

            // 筛选标签「生活」（2 条全景匹配「周末去看海」「插画展闭幕」，排除已到期「旧演出」与系统「距离下班」，精确对齐稿 03）
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [lifeTag.Id] });
            SettleBoth(main, floating);

            var summaryBtn = floating.FloatingFilterSummaryClearButton;
            var summaryText = floating.FloatingFilterSummaryText;
            var suffixText = floating.FloatingFilterClearSuffix;
            var summaryBounds = Bounds(summaryBtn, floating.TaskWrap);
            var incomeBounds = Bounds(floating.FloatingIncome, floating.TaskWrap);
            var flowersBounds = Bounds(floating.DuskFlowers, floating.TaskWrap);
            var stationBounds = Bounds(floating.DuskStation, floating.TaskWrap);
            var petalsBounds = Bounds(floating.DuskPetals, floating.TaskWrap);

            Check(summaryBtn.IsVisible &&
                  summaryBtn.IsTabStop &&
                  summaryText.Text == "生活" &&
                  suffixText.Text == " · 清除筛选" &&
                  !floating.CoastSignature.IsVisible &&
                  !HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  !HasVisibleText(floating.TaskWrap, "旧演出") &&
                  floating.FloatingCountdownCount == 2 &&
                  !summaryBounds.IntersectsWith(incomeBounds) &&
                  summaryBounds.Top >= flowersBounds.Bottom - GeometryTolerance &&
                  summaryBounds.Top >= stationBounds.Bottom - GeometryTolerance &&
                  summaryBounds.Top >= petalsBounds.Bottom - GeometryTolerance &&
                  summaryBounds.Right <= floating.TaskWrap.ActualWidth + GeometryTolerance,
                $"稿 03 悬浮窗筛选摘要入口位置/文案/互斥不符：visible={summaryBtn.IsVisible}, text='{summaryText.Text}{suffixText.Text}', count={floating.FloatingCountdownCount}, summary={summaryBounds}, income={incomeBounds}, station={stationBounds}");
            try
            {
                ValidationReport.MeasureClockContrast(floating.TaskWrap, [summaryText, suffixText]);
            }
            catch (InvalidOperationException ex)
            {
                failures.Add($"稿 03 悬浮窗筛选摘要入口合成对比度不达标：{ex.Message}");
            }

            CaptureFloating("01-draft03-floating-filtered-life-144dpi");
            measurements.Add($"draft03-summary: text='{summaryText.Text}{suffixText.Text}' summary={summaryBounds} income={incomeBounds} count={floating.FloatingCountdownCount}");

            // 标签改名时就地路径也立即同步浮窗筛选摘要，再改回「生活」
            Check(workspace.Apply(new RenameTagChange(lifeTag.Id, "海风", null)).Succeeded, "改名生活->海风失败");
            SettleBoth(main, floating);
            Check(summaryText.Text == "海风", $"标签改名后悬浮窗筛选摘要应立即更新为「海风」，actual='{summaryText.Text}'");
            Check(workspace.Apply(new RenameTagChange(lifeTag.Id, "生活", null)).Succeeded, "改回海风->生活失败");
            SettleBoth(main, floating);
            Check(summaryText.Text == "生活", $"改回标签名后悬浮窗筛选摘要应恢复「生活」，actual='{summaryText.Text}'");

            // 更新磁盘基线（上面改名会写盘；以下筛选/搜索/清除操作必须零写盘）
            diskBytesBeforeFiltering = File.ReadAllBytes(settingsPath);
            diskCommitsBeforeFiltering = files.CommitCount;

            // 在管理窗写下未保存的便签草稿与倒计时草稿，同时叠加便签侧筛选与搜索词
            noteText.Text = "未保存便签草稿-395";
            countdownName.Text = "未保存倒计时草稿-395";
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [lifeTag.Id],
                CountdownStatus = CountdownStatusFilter.Active,
                NoteStatus = NoteStatusFilter.Active,
                NoteSearch = "海岸",
                UndatedNotesOnly = true
            });
            SettleBoth(main, floating);
            Check(summaryBtn.IsVisible && summaryText.Text == "生活 · 未到期",
                $"组合倒计时筛选摘要应为「生活 · 未到期」，actual='{summaryText.Text}'");

            // 聚焦浮窗筛选摘要清除入口并激活：必须单次 StateChanged、零写盘、返焦至倒计时页签、
            // 且完整保留便签搜索、便签未设日期/状态条件与编辑草稿，并同步主窗控件！
            floating.Activate();
            Keyboard.Focus(summaryBtn);
            SettleFloating(floating);
            var stateEventsOnClear = 0;
            void CountStateEvent(object? s, EventArgs e) => stateEventsOnClear++;
            workspace.StateChanged += CountStateEvent;
            try
            {
                ClickButton(summaryBtn, floating.Dispatcher);
                SettleBoth(main, floating);
            }
            finally
            {
                workspace.StateChanged -= CountStateEvent;
            }

            var afterFloatingCountdownClear = workspace.Snapshot.Filter;
            Check(stateEventsOnClear == 1 &&
                  files.CommitCount == diskCommitsBeforeFiltering &&
                  afterFloatingCountdownClear.SelectedTagIds.Count == 0 &&
                  !afterFloatingCountdownClear.UntaggedOnly &&
                  afterFloatingCountdownClear.CountdownStatus == CountdownStatusFilter.All &&
                  afterFloatingCountdownClear.NoteStatus == NoteStatusFilter.Active &&
                  afterFloatingCountdownClear.NoteSearch == "海岸" &&
                  afterFloatingCountdownClear.UndatedNotesOnly &&
                  noteText.Text == "未保存便签草稿-395" &&
                  countdownName.Text == "未保存倒计时草稿-395" &&
                  ReferenceEquals(Keyboard.FocusedElement, floating.FloatingCountdownsButton) &&
                  !summaryBtn.IsVisible &&
                  countdownAll.IsChecked == true &&
                  countdownActive.IsChecked == false &&
                  noteActive.IsChecked == true &&
                  noteUndated.IsChecked == true &&
                  noteSearch.Text == "海岸" &&
                  WindowPositionsPreserved(),
                $"浮窗清除倒计时筛选未满足单次更新/返焦/保便签条件与草稿/同步主窗：events={stateEventsOnClear}, commits={files.CommitCount - diskCommitsBeforeFiltering}, filter={afterFloatingCountdownClear}, focus={DescribeElement(Keyboard.FocusedElement)}, mainCountdownAll={countdownAll.IsChecked}, mainNoteUndated={noteUndated.IsChecked}");

            // 验证浮窗便签页在「未设日期」筛选有匹配时也展示摘要清除入口，且点击只清便签筛选、保留搜索词与倒计时状态并返焦
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                CountdownStatus = CountdownStatusFilter.Active,
                NoteSearch = "海岸",
                UndatedNotesOnly = true
            });
            floating.ShowWorkspace(WorkspaceKind.Notes);
            SettleBoth(main, floating);
            Check(summaryBtn.IsVisible &&
                  summaryText.Text == "未设日期" &&
                  !Bounds(summaryBtn, floating.TaskWrap).IntersectsWith(Bounds(floating.FloatingIncome, floating.TaskWrap)) &&
                  !HasVisibleText(floating.TaskWrap, "已完成海岸整理"),
                $"浮窗便签页有匹配筛选时应显示「未设日期 · 清除筛选」且不列已完成便签：visible={summaryBtn.IsVisible}, text='{summaryText.Text}'");
            floating.Activate();
            Keyboard.Focus(summaryBtn);
            SettleFloating(floating);
            ClickButton(summaryBtn, floating.Dispatcher);
            SettleBoth(main, floating);
            Check(!workspace.Snapshot.Filter.UndatedNotesOnly &&
                  workspace.Snapshot.Filter.NoteSearch == "海岸" &&
                  workspace.Snapshot.Filter.CountdownStatus == CountdownStatusFilter.Active &&
                  ReferenceEquals(Keyboard.FocusedElement, floating.FloatingNotesButton) &&
                  noteUndated.IsChecked == false &&
                  countdownActive.IsChecked == true,
                $"浮窗清除便签筛选应保留搜索词与倒计时状态并返焦到便签页签：filter={workspace.Snapshot.Filter}, focus={DescribeElement(Keyboard.FocusedElement)}");

            // 复位筛选进入 AC 1/AC 2 检查
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            SettleBoth(main, floating);

            // =========================================================================
            // 2. AC 1 & AC 2：Ctrl+F 跨页快捷键、标签全部/无标签/任一/全部匹配、未设日期、
            //    重开管理窗读取现有筛选、搜索词绝不写盘、条件数（匹配方式不单计）、到期结果计数与底栏反馈恢复
            // =========================================================================
            main.Activate();
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);
            Check(main.TryExecuteShortcut(ModifierKeys.Control, Key.F), "倒计时页 Ctrl+F 应被处理");
            SettleLayout(main);
            Check(filterPopup.IsOpen &&
                  Keyboard.FocusedElement is DependencyObject focusedInFilter &&
                  filterPopup.Child is DependencyObject popupChild &&
                  IsDescendantOrSelf(focusedInFilter, popupChild),
                $"倒计时页 Ctrl+F 应打开筛选弹层并聚焦弹层内控件：open={filterPopup.IsOpen}, focus={DescribeElement(Keyboard.FocusedElement)}");
            WindowValidationInput.ClosePopupForCleanup(filterPopup);
            SettleLayout(main);

            // 倒计时工作区多条件组合（2 标签 + 全部匹配 + 进行中 = 3 项，匹配方式不单计）
            ClickButton(filterButton, main.Dispatcher);
            SettleLayout(main);
            ClickToggle(TagChip(lifeTag.Id), main.Dispatcher);
            ClickToggle(TagChip(workTag.Id), main.Dispatcher);
            Check(workspace.Snapshot.AppliedFilterCount == 2 &&
                  filterButtonText.Text == "筛选 · 2" &&
                  tagMatchModeGroup.Visibility == Visibility.Visible &&
                  anyTagMode.IsChecked == true,
                $"选 2 标签默认任一匹配应计 2 项：count={workspace.Snapshot.AppliedFilterCount}, text='{filterButtonText.Text}'");
            ClickToggle(allTagMode, main.Dispatcher);
            Check(workspace.Snapshot.AppliedFilterCount == 2 &&
                  filterButtonText.Text == "筛选 · 2" &&
                  allTagMode.IsChecked == true &&
                  recordCountText.Text == "1 个倒计时" &&
                  statusText.Text == "已筛选：1 个倒计时",
                $"切换全部匹配不得增加条件数，应仍计 2 项并匹配 1 条双标签倒计时：count={workspace.Snapshot.AppliedFilterCount}, record='{recordCountText.Text}', status='{statusText.Text}'");
            ClickToggle(countdownActive, main.Dispatcher);
            Check(workspace.Snapshot.AppliedFilterCount == 3 && filterButtonText.Text == "筛选 · 3",
                $"叠加未到期应计 3 项：count={workspace.Snapshot.AppliedFilterCount}, text='{filterButtonText.Text}'");

            // 无标签互斥
            ClickToggle(untaggedOnly, main.Dispatcher);
            Check(workspace.Snapshot.Filter.UntaggedOnly &&
                  workspace.Snapshot.Filter.SelectedTagIds.Count == 0 &&
                  tagMatchModeGroup.Visibility == Visibility.Collapsed &&
                  workspace.Snapshot.AppliedFilterCount == 2 &&
                  recordCountText.Text == "1 个倒计时",
                $"切换无标签应清空具体标签并收起匹配方式、计 2 项：filter={workspace.Snapshot.Filter}, record='{recordCountText.Text}'");

            // 管理窗「重置筛选」在倒计时页只清倒计时条件，保留便签搜索与便签条件
            workspace.ApplyFilter(workspace.Snapshot.Filter with
            {
                NoteStatus = NoteStatusFilter.Active,
                NoteSearch = "保留词",
                UndatedNotesOnly = true
            });
            SettleLayout(main);
            stateEventsOnClear = 0;
            workspace.StateChanged += CountStateEvent;
            try
            {
                ClickButton(clearFilterBtn, main.Dispatcher);
                SettleLayout(main);
            }
            finally
            {
                workspace.StateChanged -= CountStateEvent;
            }
            Check(stateEventsOnClear == 1 &&
                  !workspace.Snapshot.Filter.UntaggedOnly &&
                  workspace.Snapshot.Filter.CountdownStatus == CountdownStatusFilter.All &&
                  workspace.Snapshot.Filter.NoteStatus == NoteStatusFilter.Active &&
                  workspace.Snapshot.Filter.NoteSearch == "保留词" &&
                  workspace.Snapshot.Filter.UndatedNotesOnly &&
                  noteText.Text == "未保存便签草稿-395",
                $"管理窗倒计时页重置筛选应单次更新且保留便签条件与草稿：events={stateEventsOnClear}, filter={workspace.Snapshot.Filter}");
            WindowValidationInput.ClosePopupForCleanup(filterPopup);

            // 切到便签页：Ctrl+F 聚焦搜索框；叠加多标签 + 全部匹配 + 未完成 + 未设日期 + 正文搜索 = 5 项（匹配方式不单计）
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleBoth(main, floating);
            Check(main.TryExecuteShortcut(ModifierKeys.Control, Key.F), "便签页 Ctrl+F 应被处理");
            SettleLayout(main);
            Check(!filterPopup.IsOpen && ReferenceEquals(Keyboard.FocusedElement, noteSearch),
                $"便签页 Ctrl+F 应聚焦搜索框且不打开筛选弹层：open={filterPopup.IsOpen}, focus={DescribeElement(Keyboard.FocusedElement)}");

            noteSearch.Text = "海岸";
            WindowValidationInput.RaisePreviewKey(noteSearch, Key.Enter);
            SettleBoth(main, floating);
            Check(floating.FloatingNoteSearch.Text == "海岸",
                $"搜索词应在管理窗与悬浮窗内存实时同步：floating='{floating.FloatingNoteSearch.Text}'");

            ClickButton(filterButton, main.Dispatcher);
            SettleLayout(main);
            ClickToggle(TagChip(lifeTag.Id), main.Dispatcher);
            ClickToggle(TagChip(workTag.Id), main.Dispatcher);
            ClickToggle(allTagMode, main.Dispatcher);
            ClickToggle(noteActive, main.Dispatcher);
            ClickToggle(noteUndated, main.Dispatcher);
            SettleBoth(main, floating);

            Check(workspace.Snapshot.AppliedFilterCount == 5 &&
                  filterButtonText.Text == "筛选 · 5" &&
                  workspace.Snapshot.Filter.UndatedNotesOnly &&
                  workspace.Snapshot.Filter.NoteDate is null &&
                  noteDateFilter.SelectedDate is null &&
                  workspace.Snapshot.VisibleNotes.Count == 1 &&
                  workspace.Snapshot.VisibleNotes[0].Text == "整理海岸行程" &&
                  recordCountText.Text == "1 个待办" &&
                  statusText.Text == "已筛选：1 个待办",
                $"便签多条件+未设日期+正文搜索计数与结果错误：count={workspace.Snapshot.AppliedFilterCount}, visible={workspace.Snapshot.VisibleNotes.Count}, record='{recordCountText.Text}', status='{statusText.Text}'");

            // 稿 23：864x1000 管理窗筛选弹层（含未设日期与多标签匹配方式）144 DPI 实拍
            CaptureMain("02-draft23-main-filter-popup-undated-multi-144dpi", filterPopup);

            // 验证搜索词与筛选绝不写入 settings.json（额外用未出现在已存记录中的探针词做原文字节核验）
            workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = "绝不落盘探针词395" });
            SettleBoth(main, floating);
            Check(files.CommitCount == diskCommitsBeforeFiltering &&
                  File.ReadAllBytes(settingsPath).SequenceEqual(diskBytesBeforeFiltering) &&
                  !File.ReadAllText(settingsPath).Contains("绝不落盘探针词395", StringComparison.Ordinal) &&
                  !File.ReadAllText(settingsPath).Contains("NoteSearch", StringComparison.OrdinalIgnoreCase),
                $"筛选与搜索词绝不可写盘：commitsDelta={files.CommitCount - diskCommitsBeforeFiltering}");
            var freshLoad = DesktopWorkspace.Load(settingsPath, new SettingsStore(fileOperations: files, clock: clock));
            Check(string.IsNullOrEmpty(freshLoad.Snapshot.Filter.NoteSearch) && freshLoad.Snapshot.AppliedFilterCount == 0,
                "新载入工作区不应残留搜索词");
            workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = "海岸" });
            SettleBoth(main, floating);

            MainWindow? reopened = null;
            try
            {
                reopened = CreateMainWindow(workspace, calendar, settingsPath + ".reopened.jsonl", effectiveAssetRoot);
                reopened.Width = 864;
                reopened.Height = 1000;
                reopened.Show();
                reopened.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                SettleLayout(reopened);
                Check(Required<TextBlock>(reopened, "FilterButtonText").Text == "筛选 · 5" &&
                      Required<TextBox>(reopened, "NoteSearch").Text == "海岸" &&
                      Required<ToggleButton>(reopened, "NoteActiveFilter").IsChecked == true &&
                      Required<ToggleButton>(reopened, "NoteUndatedFilter").IsChecked == true &&
                      Required<ToggleButton>(reopened, "AllTagMode").IsChecked == true &&
                      Required<DatePicker>(reopened, "NoteDateFilter").SelectedDate is null,
                    "重开管理窗口必须完整同步当前筛选与搜索状态");
            }
            finally
            {
                reopened?.Close();
                if (File.Exists(settingsPath + ".reopened.jsonl")) File.Delete(settingsPath + ".reopened.jsonl");
            }

            // 选精确日期自动取消「未设日期」，条件数保持 5；点击清除日期后再清回 4
            noteDateFilter.SelectedDate = new DateTime(2026, 7, 19);
            SettleLayout(main);
            Check(!workspace.Snapshot.Filter.UndatedNotesOnly &&
                  workspace.Snapshot.Filter.NoteDate == "2026-07-19" &&
                  noteUndated.IsChecked == false &&
                  workspace.Snapshot.AppliedFilterCount == 5,
                $"选精确日期应自动取消未设日期且维持条件数 5：undated={workspace.Snapshot.Filter.UndatedNotesOnly}, date={workspace.Snapshot.Filter.NoteDate}, count={workspace.Snapshot.AppliedFilterCount}");
            ClickButton(clearNoteDate, main.Dispatcher);
            SettleLayout(main);
            Check(workspace.Snapshot.Filter.NoteDate is null &&
                  !workspace.Snapshot.Filter.UndatedNotesOnly &&
                  workspace.Snapshot.AppliedFilterCount == 4,
                $"清除便签日期后条件数应降为 4：count={workspace.Snapshot.AppliedFilterCount}");
            WindowValidationInput.ClosePopupForCleanup(filterPopup);

            // 验证结果数随记录到期同步，以及底栏操作反馈优先、结束后自动恢复准确摘要、无筛选无反馈时留空
            Check(workspace.Apply(new SaveCountdownChange("cd-soon", "即将到期", BaseUtc.AddSeconds(30), [lifeTag.Id])).Succeeded, "seed cd-soon for expiry check");
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [lifeTag.Id],
                CountdownStatus = CountdownStatusFilter.Active
            });
            SettleBoth(main, floating);
            Check(recordCountText.Text == "3 个倒计时" &&
                  statusText.Text == "已筛选：3 个倒计时" &&
                  floating.FloatingCountdownCount == 3,
                $"到期前应为 3 个倒计时：main='{recordCountText.Text}', status='{statusText.Text}', floating={floating.FloatingCountdownCount}");

            clock.UtcNow = BaseUtc.AddSeconds(45);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            floating.UpdateTime(clock.UtcNow);
            SettleBoth(main, floating);
            Check(recordCountText.Text == "2 个倒计时" &&
                  statusText.Text == "已筛选：2 个倒计时" &&
                  floating.FloatingCountdownCount == 2,
                $"即将到期越过时刻后两窗结果数与底栏筛选摘要应实时降为 2：main='{recordCountText.Text}', status='{statusText.Text}', floating={floating.FloatingCountdownCount}");

            // 底栏操作反馈优先（删除撤销条显示期间覆盖筛选摘要），撤销/收起后自动恢复准确摘要
            Check(workspace.ApplyWithUndo(new DeleteCountdownChange("cd-art"), WorkspaceUndoSurface.Main).Succeeded, "模拟主窗删除触发底栏反馈失败");
            SettleBoth(main, floating);
            Check(mainStatusUndo.IsVisible &&
                  statusText.Text.Contains("已删除", StringComparison.Ordinal) &&
                  recordCountText.Text == "1 个倒计时",
                $"删除后底栏应优先显示操作反馈并更新结果数为 1：undoVisible={mainStatusUndo.IsVisible}, status='{statusText.Text}', record='{recordCountText.Text}'");
            ClickButton(mainStatusUndo, main.Dispatcher);
            SettleBoth(main, floating);
            Check(!mainStatusUndo.IsVisible &&
                  recordCountText.Text == "2 个倒计时" &&
                  statusText.Text.Contains("已撤销", StringComparison.Ordinal),
                $"撤销后应显示恢复反馈且结果数恢复 2：status='{statusText.Text}', record='{recordCountText.Text}'");
            // 移开焦点后等待真实 3 秒成功反馈自然结束，自动恢复准确筛选摘要
            Keyboard.Focus(filterButton);
            SettleLayout(main);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => statusText.Text == "已筛选：2 个倒计时", 4500),
                $"底栏反馈结束后应自动恢复准确的筛选摘要：actual='{statusText.Text}'");

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            SettleBoth(main, floating);
            Check(string.IsNullOrEmpty(statusText.Text),
                $"无筛选条件且无反馈时底栏右侧应留空：actual='{statusText.Text}'");

            // =========================================================================
            // 3. AC 3：仅便签条件时，悬浮窗系统下班倒计时也退出，清除后立即恢复
            // =========================================================================
            Check(HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  floating.CoastSignature.IsVisible,
                "无筛选工作日态应显示距离下班");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { UndatedNotesOnly = true });
            SettleBoth(main, floating);
            Check(!HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  !floating.CoastSignature.IsVisible &&
                  !floating.FloatingFilterSummaryClearButton.IsVisible &&
                  floating.FloatingCountdownCount == 4,
                "仅设置便签「未设日期」条件时，悬浮窗距离下班必须退出且不误出倒计时清除摘要");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            SettleBoth(main, floating);
            Check(HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  floating.CoastSignature.IsVisible,
                "清除仅便签条件后悬浮窗距离下班必须恢复");

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { NoteSearch = "海岸" });
            SettleBoth(main, floating);
            Check(!HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName),
                "仅设置便签搜索词时悬浮窗距离下班也必须退出");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            SettleBoth(main, floating);
            Check(HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName),
                "清除仅便签搜索词后悬浮窗距离下班必须恢复");

            // =========================================================================
            // 4. AC 4：720x560 窄窗筛选弹层边界与 144 DPI 实拍
            // =========================================================================
            main.Width = 720;
            main.Height = 560;
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [lifeTag.Id, workTag.Id],
                MatchMode = TagMatchMode.All,
                UndatedNotesOnly = true
            });
            SettleLayout(main);
            ClickButton(filterButton, main.Dispatcher);
            SettleLayout(main);
            if (filterPopup.IsOpen && filterPopup.Child is FrameworkElement narrowPopupChild)
            {
                var popupRect = SurfaceRectInRoot(mainRoot, narrowPopupChild);
                var commandBarRect = Bounds(Required<Grid>(main, "MainCommandBarZone"), mainRoot);
                var filterBtnRect = Bounds(filterButton, mainRoot);
                var clearBtnRect = SurfaceRectInRoot(mainRoot, clearFilterBtn);
                Check(popupRect.Left >= -1.0 &&
                      popupRect.Top >= -1.0 &&
                      popupRect.Right <= mainRoot.ActualWidth + 1.0 &&
                      popupRect.Bottom <= mainRoot.ActualHeight + 1.0 &&
                      Math.Abs(popupRect.Right - commandBarRect.Right) <= 2.0 &&
                      clearBtnRect.Bottom <= mainRoot.ActualHeight + 1.0,
                    $"720x560 窄窗筛选弹层越界或右轴错位：popup={popupRect}, commandBar={commandBarRect}, button={filterBtnRect}, clear={clearBtnRect}, root={mainRoot.ActualWidth}x{mainRoot.ActualHeight}");
                measurements.Add($"narrow-720x560-popup: popup={popupRect} commandBar={commandBarRect} button={filterBtnRect} clear={clearBtnRect}");
                CaptureMain("03-narrow-720x560-filter-popup-144dpi", filterPopup);
            }
            else
            {
                failures.Add("720x560 窄窗未能打开筛选弹层。");
            }
            WindowValidationInput.ClosePopupForCleanup(filterPopup);
            main.Width = 864;
            main.Height = 1000;
            SettleLayout(main);

            // =========================================================================
            // 5. AC 4：多条件筛选无结果态（区分于初次空态）、跨窗清除恢复与保草稿/保位置 144 DPI 实拍
            // =========================================================================
            countdownName.Text = "保草稿倒计时-395";
            noteText.Text = "保草稿便签-395";
            diskCommitsBeforeFiltering = files.CommitCount;

            // 5a. 便签页多条件无结果态 + 键盘清除返焦到 FilterButton
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [focusTag.Id],
                CountdownStatus = CountdownStatusFilter.Active,
                NoteStatus = NoteStatusFilter.Active,
                UndatedNotesOnly = true
            });
            SettleBoth(main, floating);
            Check(Required<TextBlock>(main, "EmptyNotesMessage").Text == "没有符合当前筛选条件的便签。" &&
                  resetNotesEmpty.IsVisible &&
                  !Required<FrameworkElement>(main, "NotesEmptyMascot").IsVisible &&
                  !Required<Button>(main, "AddEmptyNoteButton").IsVisible,
                "便签筛选无结果态必须可区分于初次空态（无初次吉祥物与引导按钮，仅给重置筛选）");
            main.Activate();
            Keyboard.Focus(resetNotesEmpty);
            SettleLayout(main);
            stateEventsOnClear = 0;
            workspace.StateChanged += CountStateEvent;
            try
            {
                ClickButton(resetNotesEmpty, main.Dispatcher);
                SettleBoth(main, floating);
            }
            finally
            {
                workspace.StateChanged -= CountStateEvent;
            }
            Check(stateEventsOnClear == 1 &&
                  workspace.Snapshot.Filter.CountdownStatus == CountdownStatusFilter.Active &&
                  !workspace.Snapshot.Filter.UndatedNotesOnly &&
                  workspace.Snapshot.VisibleNotes.Count == 5 &&
                  ReferenceEquals(Keyboard.FocusedElement, filterButton) &&
                  countdownName.Text == "保草稿倒计时-395" &&
                  noteText.Text == "保草稿便签-395",
                $"重置便签空态筛选应单次更新、返焦筛选钮并保留倒计时状态与草稿：events={stateEventsOnClear}, focus={DescribeElement(Keyboard.FocusedElement)}");

            // 5b. 倒计时多条件无结果态（两窗 144 DPI 实拍）+ 从浮窗跨窗清除恢复
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [lifeTag.Id, focusTag.Id],
                MatchMode = TagMatchMode.All,
                CountdownStatus = CountdownStatusFilter.Active,
                NoteSearch = "海岸",
                UndatedNotesOnly = true
            });
            SettleBoth(main, floating);

            var floatingEmptyClear = VisualDescendants<Button>(floating)
                .SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "清除倒计时筛选");
            Check(Required<TextBlock>(main, "EmptyCountdownMessage").Text == "没有符合当前筛选条件的倒计时。" &&
                  resetCountdownEmpty.IsVisible &&
                  !Required<FrameworkElement>(main, "CountdownEmptyMascot").IsVisible &&
                  !Required<Button>(main, "AddEmptyCountdownButton").IsVisible &&
                  floatingEmptyClear is not null &&
                  !floating.FloatingFilterSummaryClearButton.IsVisible &&
                  floating.FloatingCountdownCount == 0 &&
                  recordCountText.Text == "0 个倒计时" &&
                  statusText.Text == "已筛选：0 个倒计时",
                $"多条件无结果态两窗文案/空态区分/去重清除钮错误：emptyBtn={floatingEmptyClear is not null}, summaryVisible={floating.FloatingFilterSummaryClearButton.IsVisible}, record='{recordCountText.Text}', status='{statusText.Text}'");

            CaptureMain("04a-main-multi-filter-no-results-144dpi");
            CaptureFloating("04b-floating-multi-filter-no-results-144dpi");

            // 从悬浮窗键盘激活空态清除 -> 跨窗恢复倒计时列表、保留便签条件与草稿、返焦并零漂移
            if (floatingEmptyClear is not null)
            {
                floating.Activate();
                Keyboard.Focus(floatingEmptyClear);
                SettleFloating(floating);
                stateEventsOnClear = 0;
                workspace.StateChanged += CountStateEvent;
                try
                {
                    ClickButton(floatingEmptyClear, floating.Dispatcher);
                    SettleBoth(main, floating);
                }
                finally
                {
                    workspace.StateChanged -= CountStateEvent;
                }
                Check(stateEventsOnClear == 1 &&
                      files.CommitCount == diskCommitsBeforeFiltering &&
                      workspace.Snapshot.VisibleCountdowns.Count == 6 &&
                      floating.FloatingCountdownCount == 4 &&
                      recordCountText.Text == "6 个倒计时" &&
                      workspace.Snapshot.Filter.NoteSearch == "海岸" &&
                      workspace.Snapshot.Filter.UndatedNotesOnly &&
                      ReferenceEquals(Keyboard.FocusedElement, floating.FloatingCountdownsButton) &&
                      countdownAll.IsChecked == true &&
                      countdownName.Text == "保草稿倒计时-395" &&
                      noteText.Text == "保草稿便签-395" &&
                      WindowPositionsPreserved(),
                    $"跨窗清除倒计时空态筛选未满足单次更新/计数同步/保便签与草稿/保位置：events={stateEventsOnClear}, commits={files.CommitCount - diskCommitsBeforeFiltering}, mainCount={workspace.Snapshot.VisibleCountdowns.Count}, floatCount={floating.FloatingCountdownCount}, focus={DescribeElement(Keyboard.FocusedElement)}");
            }

            // 清除剩余便签条件 -> 两窗完整恢复（距离下班回到浮窗，主窗底栏右侧留空），拍摄恢复后双窗 144 DPI 实拍
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            SettleBoth(main, floating);
            Check(workspace.Snapshot.AppliedFilterCount == 0 &&
                  filterButtonText.Text == "筛选" &&
                  recordCountText.Text == "6 个倒计时" &&
                  string.IsNullOrEmpty(statusText.Text) &&
                  HasVisibleText(floating.TaskWrap, FloatingCountdownProjection.WorkdayEndName) &&
                  floating.CoastSignature.IsVisible &&
                  !floating.FloatingFilterSummaryClearButton.IsVisible &&
                  countdownName.Text == "保草稿倒计时-395" &&
                  noteText.Text == "保草稿便签-395" &&
                  WindowPositionsPreserved(),
                $"完全清除后两窗恢复状态、底栏留空、保草稿或窗口位置异常：status='{statusText.Text}', posOk={WindowPositionsPreserved()}");

            CaptureFloating("05a-cross-window-after-clear-floating-144dpi");
            CaptureMain("05b-cross-window-after-clear-main-144dpi");

            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            if (failures.Count > 0)
            {
                File.WriteAllLines(Path.Combine(output.FullName, "failures.txt"), failures);
            }

            return (failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            floating?.Close();
            main?.Close();
            theme.Apply();
            DeleteSettingsFiles(settingsPath);
            if (File.Exists(settingsPath + ".jsonl"))
            {
                File.Delete(settingsPath + ".jsonl");
            }
        }
    }

    private static bool HasVisibleText(DependencyObject root, string expected) =>
        VisualDescendants<TextBlock>(root).Any(t => t.IsVisible && string.Equals(t.Text, expected, StringComparison.Ordinal));

    private static bool IsDescendantOrSelf(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? current = node; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static void ClickButton(ButtonBase button, System.Windows.Threading.Dispatcher dispatcher)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(dispatcher);
    }

    private static void ClickToggle(ToggleButton toggle, System.Windows.Threading.Dispatcher dispatcher)
    {
        toggle.IsChecked = toggle.IsChecked != true;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(dispatcher);
    }

    private static void SettleFloating(FloatingWindow floating)
    {
        for (var i = 0; i < 2; i++)
        {
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
        }
    }

    private static void SettleBoth(MainWindow main, FloatingWindow floating)
    {
        SettleLayout(main);
        SettleFloating(floating);
        SettleLayout(main);
    }

    private static T Required<T>(FrameworkElement window, string name) where T : class =>
        window.FindName(name) as T
        ?? throw new InvalidOperationException($"窗口缺少控件 {name}（{typeof(T).Name}）。");

    private static Rect SurfaceRectInRoot(FrameworkElement root, FrameworkElement element)
    {
        element.UpdateLayout();
        var topLeft = root.PointFromScreen(element.PointToScreen(new Point(0, 0)));
        var bottomRight = root.PointFromScreen(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        return new Rect(topLeft, bottomRight);
    }

    private static string DescribeElement(IInputElement? element) =>
        element switch
        {
            null => "null",
            FrameworkElement fe => $"{fe.GetType().Name}(Name={fe.Name}, AutomationName={AutomationProperties.GetName(fe)})",
            _ => element.GetType().Name
        };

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
            Left = 920,
            Top = 120,
            Opacity = 1
        };

    private sealed class NoopManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace) { }
        public void RevealPreferences(WorkspaceKind workspace) { }
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);
        private readonly string _target = Path.GetFullPath(settingsPath);

        public int CommitCount { get; private set; }

        private bool IsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _target, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                return (attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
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
        public void WriteUtf8NoBomText(string path, string content) => File.WriteAllText(path, content, Utf8NoBom);
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            File.Move(sourcePath, destinationPath, overwrite);
            if (IsTarget(destinationPath)) CommitCount++;
        }

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsTarget(destinationPath)) CommitCount++;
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
