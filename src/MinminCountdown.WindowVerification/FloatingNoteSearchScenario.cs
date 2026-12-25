using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using WpfPath = System.Windows.Shapes.Path;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #315：从真实入口观察展开后的焦点与连续触发；重入探针只排在 Dispatcher 输入队列，不读取产品实现。
internal static class FloatingNoteSearchScenario
{
    internal const string FactName = "FloatingNoteSearchExpandsAndFocusesWithoutReentry";
    internal const string FactMeaning =
        "悬浮窗从 Ctrl+F、搜索按钮和提示条词钮展开搜索都在布局后聚焦输入框，连续触发不在入口返回前重入；" +
        "#366 补齐 14x14 放大镜、32 DIP 文本/占位、非空 28x28 清除与清空保焦、28 DIP 底栏蜜桃激活槽、" +
        "140 字无断行词末尾可达且不被清除钮遮碰、101 字提示 310 DIP 省略及可中断高度揭示，共享搜索词与 Esc 语义不变";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 2500)
    ];

    private const string SearchTerm = "布局";
    private const string SharedFilterTerm = "管理窗共享词";
    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);

    internal static void Run(ApplicationTheme theme)
    {
        var settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-note-search-{Guid.NewGuid():N}.settings.json");
        FloatingWindow? floating = null;
        try
        {
            var workspace = DesktopWorkspace.Load(
                settingsPath,
                new SettingsStore(clock: new FixedClock(FixtureUtc)));
            using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
            floating = new FloatingWindow(
                workspace,
                calendar,
                new SearchManagerHost(),
                AppContext.BaseDirectory);
            Show(floating);
            SaveNote(workspace, "布局后的搜索便签", floating.Dispatcher);

            var search = FindByAutomationId<TextBox>(floating, "FloatingNoteSearch", matchElementName: true);
            var searchSlot = FindByAutomationId<Grid>(floating, "FloatingNoteSearchSlot", matchElementName: true);
            var inputRow = FindByAutomationId<Grid>(floating, "FloatingNoteSearchInputRow", matchElementName: true);
            var hint = FindByAutomationId<Grid>(floating, "FloatingNoteSearchHint", matchElementName: true);
            var searchButton = FindByAutomationId<Button>(floating, "FloatingSearchNotes", matchElementName: true);
            var hintTerm = FindByAutomationId<Button>(floating, "FloatingNoteSearchHintTerm", matchElementName: true);
            var hintClear = FindByAutomationId<Button>(floating, "FloatingNoteSearchHintClear", matchElementName: true);
            var searchIcon = FindByAutomationId<WpfPath>(floating, "FloatingNoteSearchIcon", matchElementName: true);
            var searchClear = FindByAutomationId<Button>(floating, "FloatingNoteSearchClear", matchElementName: true);
            var placeholder = FindByAutomationId<TextBlock>(floating, "FloatingNoteSearchPlaceholder", matchElementName: true);
            var notesButton = FindByAutomationId<ToggleButton>(floating, "FloatingNotesButton", matchElementName: true);
            var countdownsButton = FindByAutomationId<ToggleButton>(floating, "FloatingCountdownsButton", matchElementName: true);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            Settle(floating);
            var activeSlot = FindByAutomationId<Border>(floating, "FloatingSearchNotesActiveSlot", matchElementName: true);
            var failures = new List<string>();

            Check(failures, "底栏搜索 28 DIP 自动化槽有稳定 AutomationId",
                activeSlot.Width == 28 && activeSlot.Height == 28 &&
                string.Equals(AutomationProperties.GetAutomationId(activeSlot), "FloatingSearchNotesActiveSlot", StringComparison.Ordinal));
            Check(failures, "无词收起时底栏搜索激活槽透明", IsTransparent(activeSlot.Background));
            Check(failures, "无词收起时不显示搜索槽", searchSlot.Visibility == Visibility.Collapsed);
            Check(failures, "无词收起时不显示输入行", inputRow.Visibility == Visibility.Collapsed);
            Check(failures, "无词收起时不显示提示条", hint.Visibility == Visibility.Collapsed);
            Check(failures, "无词收起时搜索框不在 Tab 顺序内", !search.IsTabStop);

            ObserveEntry(
                floating,
                search,
                inputRow,
                notesButton,
                "Ctrl+F",
                () => WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control),
                failures);

            Check(failures, $"展开搜索显示 14x14 共享描边放大镜与占位提示（actual={searchIcon.ActualWidth:R}x{searchIcon.ActualHeight:R}, visible={searchIcon.IsVisible}, data={ReferenceEquals(searchIcon.Data, floating.FindResource("IconSearchGeometry"))}, stroke={searchIcon.Stroke is not null}, hit={searchIcon.IsHitTestVisible}, focusable={searchIcon.Focusable}, placeholder={placeholder.IsVisible}/{placeholder.Text}）",
                searchIcon.IsVisible && Math.Abs(searchIcon.ActualWidth - 14) <= 0.01 && Math.Abs(searchIcon.ActualHeight - 14) <= 0.01 &&
                ReferenceEquals(searchIcon.Data, floating.FindResource("IconSearchGeometry")) &&
                searchIcon.Stroke is not null && !searchIcon.IsHitTestVisible && !searchIcon.Focusable &&
                placeholder.IsVisible && placeholder.Text == "搜索便签");
            Check(failures, "展开空搜索隐藏 28x28 清除钮且底栏显示暮蓝激活圆底",
                searchClear.Visibility == Visibility.Collapsed &&
                BrushMatches(activeSlot.Background, floating.FindResource("MainCoastTintBrush") as Brush));

            search.Text = SearchTerm;
            Settle(floating);
            Check(
                failures,
                "搜索词写入共享工作区筛选",
                string.Equals(workspace.Snapshot.Filter.NoteSearch, SearchTerm, StringComparison.Ordinal));
            Check(failures, "非空搜索显示 28x28 清除钮及准确自动化名称",
                searchClear.IsVisible && searchClear.ActualWidth == 28 && searchClear.ActualHeight == 28 &&
                !searchClear.Focusable && !searchClear.IsTabStop &&
                string.Equals(AutomationProperties.GetName(searchClear), "清空当前搜索词", StringComparison.Ordinal));
            Keyboard.Focus(search);
            PointerClick(searchClear);
            Settle(floating);
            Check(failures, "真实指针清空非空搜索后保持输入行展开、焦点与底栏激活态",
                search.Text.Length == 0 && string.IsNullOrEmpty(workspace.Snapshot.Filter.NoteSearch) &&
                inputRow.Visibility == Visibility.Visible && ReferenceEquals(Keyboard.FocusedElement, search) &&
                searchClear.Visibility == Visibility.Collapsed &&
                BrushMatches(activeSlot.Background, floating.FindResource("MainCoastTintBrush") as Brush));

            var longInlineTerm = new string('长', 140);
            search.Text = longInlineTerm;
            search.CaretIndex = search.Text.Length;
            search.ApplyTemplate();
            var contentHost = search.Template.FindName("PART_ContentHost", search) as ScrollViewer;
            contentHost?.ScrollToRightEnd();
            Settle(floating);
            var contentBounds = contentHost is null ? Rect.Empty : Bounds(contentHost, search);
            var clearBounds = Bounds(searchClear, search);
            Check(failures, $"140 字无断行搜索词保留全文、可滚到尾字且不被 28x28 清除钮裁切遮碰（text={search.Text.Length}, filter={workspace.Snapshot.Filter.NoteSearch.Length}, extent={contentHost?.ExtentWidth:0.##}, viewport={contentHost?.ViewportWidth:0.##}, offset={contentHost?.HorizontalOffset:0.##}/{contentHost?.ScrollableWidth:0.##}, content={contentBounds}, clear={clearBounds}, padding={search.Padding}, focus={ReferenceEquals(Keyboard.FocusedElement, search)}）",
                search.Text.Length == 140 &&
                string.Equals(workspace.Snapshot.Filter.NoteSearch, longInlineTerm, StringComparison.Ordinal) &&
                contentHost is not null && contentHost.ExtentWidth > contentHost.ViewportWidth &&
                Math.Abs(contentHost.HorizontalOffset - contentHost.ScrollableWidth) <= 0.5 &&
                search.Padding.Right >= 44 && clearBounds.Left - contentBounds.Right >= 7.5 &&
                ReferenceEquals(Keyboard.FocusedElement, search));
            search.Text = SearchTerm;
            Settle(floating);
            Check(
                failures,
                "Esc 入口被处理",
                WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);

            ObserveEntry(
                floating,
                search,
                inputRow,
                notesButton,
                "搜索按钮",
                () => RaiseClick(searchButton),
                failures);

            search.Text = SearchTerm;
            Settle(floating);
            Check(
                failures,
                "按钮入口仍写入共享筛选",
                string.Equals(workspace.Snapshot.Filter.NoteSearch, SearchTerm, StringComparison.Ordinal));
            Check(failures, "非空清除钮提供 Automation Invoke", WindowValidationInput.InvokeButton(searchClear));
            Settle(floating);
            Check(failures, "Automation 清空搜索仍保持焦点且不收起",
                search.Text.Length == 0 && ReferenceEquals(Keyboard.FocusedElement, search) &&
                inputRow.Visibility == Visibility.Visible);
            search.Text = SearchTerm;
            Settle(floating);
            Check(failures, "再次点击搜索按钮的收起入口可用", RaiseClick(searchButton));
            Settle(floating);
            CheckCollapsedWithTerm(failures, workspace, search, searchSlot, inputRow, hint, hintTerm, SearchTerm);

            ObserveEntry(
                floating,
                search,
                inputRow,
                notesButton,
                "提示条词钮",
                () => RaiseClick(hintTerm),
                failures);
            Check(failures, "提示条词钮重新展开时保留搜索词", string.Equals(search.Text, SearchTerm, StringComparison.Ordinal));
            Check(failures, "展开态隐藏提示条", hint.Visibility == Visibility.Collapsed);

            // 自动化 Invoke 路径同样支持收起与提示条重展开并聚焦。
            Check(failures, "搜索按钮 Invoke 收起入口可用", WindowValidationInput.InvokeButton(searchButton));
            Settle(floating);
            CheckCollapsedWithTerm(failures, workspace, search, searchSlot, inputRow, hint, hintTerm, SearchTerm);
            Check(failures, "提示条词钮 Invoke 展开入口可用", WindowValidationInput.InvokeButton(hintTerm));
            Settle(floating);
            Check(
                failures,
                "提示条词钮 Invoke 展开后聚焦搜索输入框",
                inputRow.Visibility == Visibility.Visible &&
                search.IsVisible &&
                ReferenceEquals(Keyboard.FocusedElement, search));

            // 提示条清除钮收起并清空共享搜索词。
            Check(failures, "再次收起以检查提示条清除钮", RaiseClick(searchButton));
            Settle(floating);
            Check(failures, "提示条清除钮可点击", RaiseClick(hintClear));
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);

            // 模拟管理窗口写入共享筛选词，悬浮窗收起态同步显示提示条，Esc 清空并收起。
            workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = SharedFilterTerm });
            Settle(floating);
            CheckCollapsedWithTerm(failures, workspace, search, searchSlot, inputRow, hint, hintTerm, SharedFilterTerm);
            Check(failures, "收起且存在非空词时底栏搜索保持暮蓝激活",
                BrushMatches(activeSlot.Background, floating.FindResource("MainCoastTintBrush") as Brush));

            RaiseClick(searchButton);
            Settle(floating);
            var longTerm = new string('长', 101);
            search.Text = longTerm;
            Settle(floating);
            RaiseClick(searchButton);
            Settle(floating);
            var hintText = VisualDescendants<TextBlock>(hintTerm).FirstOrDefault();
            Check(failures, "101 字非空提示按 310 DIP 上限省略且保留完整领域值与可访问名",
                hintTerm.MaxWidth == 310 && hintTerm.ActualWidth <= 310.5 &&
                hintText is not null && hintText.TextTrimming == TextTrimming.CharacterEllipsis &&
                string.Equals(workspace.Snapshot.Filter.NoteSearch, longTerm, StringComparison.Ordinal) &&
                string.Equals(AutomationProperties.GetName(hintTerm), $"展开搜索：{longTerm}", StringComparison.Ordinal));
            Check(
                failures,
                "提示条状态按 Esc 清空并收起",
                WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);

            // 连续冲突触发（布局完成前）：展开后立即 Esc，不得残余焦点或展开态。
            Check(failures, "连续触发 Ctrl+F 被处理", WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control));
            Check(failures, "连续触发立即 Esc 被处理", WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);
            Check(failures, "展开后立即 Esc 不把焦点留在收起的搜索框", !ReferenceEquals(Keyboard.FocusedElement, search));

            // 连续点击搜索按钮（展开 -> 收起），最终保持收起且不聚焦搜索框。
            RaiseClick(searchButton);
            RaiseClick(searchButton);
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);
            Check(failures, "展开后立即收起不把焦点留在搜索框", !ReferenceEquals(Keyboard.FocusedElement, search));

            // 连续三次点击搜索按钮（展开 -> 收起 -> 展开），最终展开并聚焦搜索框。
            RaiseClick(searchButton);
            RaiseClick(searchButton);
            RaiseClick(searchButton);
            Settle(floating);
            Check(
                failures,
                "搜索按钮连续三次触发最终展开并聚焦",
                inputRow.Visibility == Visibility.Visible &&
                search.IsVisible &&
                search.IsTabStop &&
                ReferenceEquals(Keyboard.FocusedElement, search));

            // 展开后在布局前切回倒计时工作区，搜索槽收起且焦点不落回搜索框。
            Check(failures, "复位后再次触发 Ctrl+F", WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            Check(failures, "切工作区前展开搜索", WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control));
            RaiseClick(countdownsButton);
            Settle(floating);
            Check(
                failures,
                "展开后立即切回倒计时工作区不出现状态错乱",
                countdownsButton.IsChecked == true &&
                searchSlot.Visibility == Visibility.Collapsed &&
                inputRow.Visibility == Visibility.Collapsed &&
                !search.IsTabStop &&
                !ReferenceEquals(Keyboard.FocusedElement, search));

            // 从倒计时工作区连续按两次 Ctrl+F，切到便签并聚焦搜索框。
            Check(failures, "倒计时页首按 Ctrl+F 被处理", WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control));
            Check(failures, "倒计时页连按第二次 Ctrl+F 被处理", WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control));
            Settle(floating);
            Check(
                failures,
                "倒计时页连按两次 Ctrl+F 切到便签并聚焦搜索框",
                notesButton.IsChecked == true &&
                inputRow.Visibility == Visibility.Visible &&
                search.IsVisible &&
                search.IsTabStop &&
                ReferenceEquals(Keyboard.FocusedElement, search));

            Check(
                failures,
                "最后一次 Esc 入口被处理",
                WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            CheckCleared(failures, workspace, search, searchSlot, inputRow, hint);
            Check(failures, "最终清空收起后底栏搜索取消激活", IsTransparent(activeSlot.Background));

            VerifyHeightRevealMotion(floating, theme, searchSlot, searchButton, failures);
            VerifyIssue388SearchHighlightEmptyAndJourney(theme, failures);
            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join("；", failures));
            }
        }
        finally
        {
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }
            DeleteSettingsFiles(settingsPath);
        }
    }

    private static void VerifyHeightRevealMotion(
        FloatingWindow floating,
        ApplicationTheme theme,
        Grid searchSlot,
        Button searchButton,
        ICollection<string> failures)
    {
        double target;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            RaiseClick(searchButton);
            Settle(floating);
            target = searchSlot.ActualHeight;
            Check(failures, "reduced 搜索展开应立即 Auto/1 且无时钟",
                target > 0 && double.IsNaN(searchSlot.Height) && searchSlot.Opacity == 1 && !searchSlot.HasAnimatedProperties);
            RaiseClick(searchButton);
            Settle(floating);
            Check(failures, "reduced 搜索收起应立即 Collapsed 且无时钟",
                searchSlot.Visibility == Visibility.Collapsed && !searchSlot.HasAnimatedProperties);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerClick(searchButton);
            var expanding = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300,
                () => IsRevealMidframe(searchSlot, target));
            Check(failures, "搜索指针展开缺少真实 Height+Opacity 中间帧", expanding.Completed);
            PointerClick(searchButton);
            var collapsing = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300,
                () => IsRevealMidframe(searchSlot, target) && searchSlot.Visibility == Visibility.Visible);
            Check(failures, "搜索中途收起未从当前高度与透明度反向", collapsing.Completed);
            PointerClick(searchButton);
            Check(failures, "搜索展开→收起→展开应服从最后输入并到 Auto/1",
                WindowValidationInput.WaitUntil(floating.Dispatcher, () => IsExpandedFinal(searchSlot), 1000));
            PointerClick(searchButton);
            Check(failures, "搜索收起完成才 Collapsed 且清除时钟",
                WindowValidationInput.WaitUntil(floating.Dispatcher,
                    () => searchSlot.Visibility == Visibility.Collapsed && !searchSlot.HasAnimatedProperties, 1000));

            floating.Activate();
            WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control);
            var immediate = false;
            _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
            {
                immediate = IsExpandedFinal(searchSlot);
                return true;
            });
            Check(failures, "Ctrl+F 展开搜索必须首个真实帧即时且无时钟", immediate);
            WindowValidationInput.RaisePreviewKey(floating, Key.Escape);
            Settle(floating);
        }

        theme.Apply();
    }

    private static void VerifyIssue388SearchHighlightEmptyAndJourney(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var duskNow = new DateTimeOffset(2030, 7, 17, 8, 31, 24, TimeSpan.Zero);
        var full140 = string.Concat(Enumerable.Repeat("海风轻拂海岸线记录旅途", 12)) + "港口终点收尾时刻";
        if (full140.Length != 140)
        {
            throw new InvalidOperationException($"#388 测试夹具 140 字样本长度错误：{full140.Length}");
        }

        var lifeTag = new TagRecord("tag-life", "生活", null);
        var tripTag = new TagRecord("tag-trip", "旅行", null);
        var seedNotes = new List<NoteRecord>
        {
            new(
                "note-sea",
                "去看海，记得带上胶片相机。",
                "2030-07-19",
                false,
                [lifeTag.Id],
                [new AbsoluteOnceReminderRule("sea-rem", new DateTimeOffset(2030, 7, 18, 12, 0, 0, TimeSpan.Zero))]),
            new(
                "note-case",
                "GoToSea 英文大小写混排测试，再去GoToSea核对。",
                "2030-07-18",
                false,
                [tripTag.Id],
                []),
            new(
                "note-140",
                full140,
                "2030-07-17",
                false,
                [lifeTag.Id],
                [])
        };
        for (var i = 4; i <= 14; i++)
        {
            seedNotes.Add(new NoteRecord(
                $"note-extra-{i}",
                $"海岸日常准备清单第 {i} 项",
                i == 14 ? null : $"2030-07-{20 - i:00}",
                false,
                [],
                []));
        }
        seedNotes.Add(new NoteRecord(
            "note-done-sea",
            "去看海已完成的旧记录",
            "2030-07-20",
            true,
            [lifeTag.Id],
            []));

        var seed = new CountdownSettings(
            [],
            seedNotes,
            [lifeTag, tripTag],
            new CountdownPreferences("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)));
        var store = new SettingsStore(clock: new FixedClock(duskNow));
        var captureFolder = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue388")).FullName;

        DualWindowValidationFixture.Run("floating-search-388", fixture =>
        {
            fixture.WriteTemporaryFile(
                "holiday-cache/2030.json",
                FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var load = fixture.Calendar.RefreshAsync(duskNow, CancellationToken.None);
            if (!WindowValidationInput.WaitUntil(Application.Current.Dispatcher, () => load.IsCompletedSuccessfully, 5000) ||
                fixture.Calendar.State != "Ready")
            {
                failures.Add("#388 隔离日历未就绪");
                return false;
            }

            fixture.ShowWindows();
            var floating = fixture.Floating;
            var main = fixture.Main;
            var workspace = fixture.Workspace;
            floating.Activate();
            floating.UpdateTime(duskNow);
            floating.SettleScrollContextForValidation();

            // 遮罩今日已赚以对齐稿 05 / 稿 07 呈现。
            WindowValidationInput.RaiseKey(floating.FloatingIncome, Key.Space);
            floating.SettleScrollContextForValidation();

            var root = floating.TaskWrap;
            var scroller = floating.FloatingBodyScroller;
            var rows = floating.FloatingRows;
            var searchSlot = floating.FloatingNoteSearchSlot;
            var inputRow = floating.FloatingNoteSearchInputRow;
            var search = floating.FloatingNoteSearch;
            var searchClear = floating.FloatingNoteSearchClear;
            var hint = floating.FloatingNoteSearchHint;
            var hintTerm = floating.FloatingNoteSearchHintTerm;
            var hintClear = floating.FloatingNoteSearchHintClear;
            var searchButton = floating.FloatingSearchNotes;
            var addToggle = floating.FloatingAddNoteToggle;
            var openSettings = floating.FloatingOpenSettings;
            var placeholder = floating.FloatingNoteSearchPlaceholder;

            // 先进入便签记录基准窗口位置、纸面边界和固定底栏位置。
            floating.ShowWorkspace(WorkspaceKind.Notes);
            Settle(floating);
            var initialWindowPos = new Point(floating.Left, floating.Top);
            var initialAddBounds = Bounds(addToggle, root);
            var initialSearchBtnBounds = Bounds(searchButton, root);
            var initialSettingsBounds = Bounds(openSettings, root);
            var initialCardBounds = Bounds(rows.Children.OfType<Border>().First(), root);
            Check(failures, "#388 加载 14 条未完成长列表可滚动且不含已完成项",
                rows.Children.OfType<Border>().Count() == 14 && scroller.ScrollableHeight > 0);

            bool WindowAndFooterStable() =>
                Math.Abs(floating.Left - initialWindowPos.X) <= 0.5 &&
                Math.Abs(floating.Top - initialWindowPos.Y) <= 0.5 &&
                RectNear(Bounds(addToggle, root), initialAddBounds) &&
                RectNear(Bounds(searchButton, root), initialSearchBtnBounds) &&
                RectNear(Bounds(openSettings, root), initialSettingsBounds);

            // 1. 从倒计时页按 Ctrl+F 切到便签、展开居中 272 DIP 暮蓝/珠光搜索槽并聚焦输入框。
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            Settle(floating);
            Check(failures, "#388 倒计时页 Ctrl+F 被处理",
                WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control));
            Settle(floating);
            var slotBounds = Bounds(searchSlot, root);
            search.ApplyTemplate();
            var searchSurface = search.Template?.FindName("Surface", search) as Border;
            var expectedPearl = ((SolidColorBrush)Application.Current.FindResource("PearlBrush")).Color;
            var expectedFocus = ((SolidColorBrush)floating.FindResource("MainActionFocusBrush")).Color;
            var expectedFieldBorder = ((SolidColorBrush)Application.Current.FindResource("MainCoastFieldBrush")).Color;
            var expectedDuskInk = ((SolidColorBrush)Application.Current.FindResource("DuskInkBrush")).Color;
            var expectedMuted = ((SolidColorBrush)Application.Current.FindResource("MainCoastMutedBrush")).Color;
            var expectedGold = ((SolidColorBrush)Application.Current.FindResource("SunsetGoldBrush")).Color;
            var expectedRule = ((SolidColorBrush)Application.Current.FindResource("FloatingCoastRuleBrush")).Color;

            Check(failures, $"#388 搜索槽与 272 DIP 居中纸面对齐且不越界（slot={slotBounds}, card={initialCardBounds}）",
                floating.FloatingNotesButton.IsChecked == true &&
                inputRow.Visibility == Visibility.Visible &&
                ReferenceEquals(Keyboard.FocusedElement, search) &&
                Math.Abs(slotBounds.Width - 272) <= 0.5 &&
                Math.Abs(slotBounds.Left - initialCardBounds.Left) <= 0.5 &&
                Math.Abs(slotBounds.Right - initialCardBounds.Right) <= 0.5 &&
                slotBounds.Right <= 396.5 &&
                WindowAndFooterStable());
            Check(failures, "#388 展开态搜索框与占位使用珠光底、暮蓝常态边/暮蓝墨与 2 DIP 焦点边",
                BrushColorEquals(search.Background, expectedPearl) &&
                BrushColorEquals(search.BorderBrush, expectedFieldBorder) &&
                BrushColorEquals(search.Foreground, expectedDuskInk) &&
                BrushColorEquals(placeholder.Foreground, expectedMuted) &&
                searchSurface is not null &&
                BrushColorEquals(searchSurface.BorderBrush, expectedFocus) &&
                Math.Abs(searchSurface.BorderThickness.Left - 2) <= 0.01 &&
                ApplicationTheme.MeetsContrast(search.Background, search.Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(search.Background, placeholder.Foreground, 4.5));
            CaptureSearch144Dpi(floating, search, captureFolder, "05-slot-expanded");

            // 2. 稿 05：输入“去看海”，仅匹配未完成便签，正文中淡金标出命中且绝不给整条卡片加选中样式。
            search.Text = "去看海";
            Settle(floating);
            var hitCards = rows.Children.OfType<Border>().ToArray();
            Check(failures, "#388 搜索“去看海”仅匹配未完成便签（排除已完成记录）",
                hitCards.Length == 1 &&
                VisualDescendants<CheckBox>(hitCards[0]).Any(cb => Equals(cb.Tag, "note-sea")) &&
                WindowAndFooterStable());
            if (hitCards.Length == 1)
            {
                var hitCard = hitCards[0];
                var bodyPanel = ((Grid)hitCard.Child).Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 1);
                var bodyText = bodyPanel.Children.OfType<TextBlock>().First();
                var runs = bodyText.Inlines.OfType<Run>().ToArray();
                var fullRenderedText = string.Concat(runs.Select(r => r.Text));
                var highlighted = runs.Where(r => r.Background is not null).ToArray();
                var plainRuns = runs.Where(r => r.Background is null).ToArray();
                Check(failures, $"#388 正文仅命中片段“去看海”为淡金背景+暮蓝墨（≥4.5:1），整条便签无选中样式（runs={runs.Length}, text='{fullRenderedText}', a11y='{AutomationProperties.GetName(bodyText)}', hi={highlighted.Length}, plain={plainRuns.Length}, cardBg={hitCard.Background}, cardBorder={hitCard.BorderBrush}）",
                    string.Equals(fullRenderedText, "去看海，记得带上胶片相机。", StringComparison.Ordinal) &&
                    string.Equals(AutomationProperties.GetName(bodyText), "去看海，记得带上胶片相机。", StringComparison.Ordinal) &&
                    highlighted.Length == 1 &&
                    string.Equals(highlighted[0].Text, "去看海", StringComparison.Ordinal) &&
                    BrushColorEquals(highlighted[0].Background, expectedGold) &&
                    BrushColorEquals(highlighted[0].Foreground, expectedDuskInk) &&
                    ApplicationTheme.MeetsContrast(highlighted[0].Background!, highlighted[0].Foreground, 4.5) &&
                    plainRuns.Length == 1 &&
                    string.Equals(plainRuns[0].Text, "，记得带上胶片相机。", StringComparison.Ordinal) &&
                    BrushColorEquals(hitCard.Background, expectedPearl) &&
                    BrushColorEquals(hitCard.BorderBrush, expectedRule) &&
                    hitCard.BorderThickness == new Thickness(1));

                var hitBitmap = CaptureSearch144Dpi(floating, search, captureFolder, "05-search-hit");
                var bodyBounds = Bounds(bodyText, root);
                var goldPixels = CountColorPixels(hitBitmap, bodyBounds, expectedGold, tolerance: 24);
                var pearlPixels = CountColorPixels(hitBitmap, Bounds(hitCard, root), expectedPearl, tolerance: 8);
                Check(failures, $"#388 稿 05 原生 144 DPI 实拍包含淡金命中像素且纸面维持珍珠白（gold={goldPixels}, pearl={pearlPixels}）",
                    goldPixels >= 80 && pearlPixels >= 5000);
            }

            // 3. 收起有词显示暮蓝/珠光词钮，重开保留原词；清除钮清空返焦。
            RaiseClick(searchButton);
            Settle(floating);
            Check(failures, "#388 收起有词显示暮蓝/珠光词钮且隐藏输入行退出 Tab 序",
                hint.Visibility == Visibility.Visible &&
                inputRow.Visibility == Visibility.Collapsed &&
                string.Equals(hintTerm.Content as string, "搜索:去看海", StringComparison.Ordinal) &&
                string.Equals(AutomationProperties.GetName(hintTerm), "展开搜索：去看海", StringComparison.Ordinal) &&
                BrushColorEquals(hintTerm.Background, expectedPearl) &&
                BrushColorEquals(hintTerm.Foreground, expectedDuskInk) &&
                !search.IsTabStop &&
                hintTerm.IsTabStop &&
                hintClear.IsTabStop &&
                !search.IsKeyboardFocusWithin &&
                WindowAndFooterStable());
            CaptureSearch144Dpi(floating, search, captureFolder, "05-slot-collapsed-hint");

            RaiseClick(hintTerm);
            Settle(floating);
            Check(failures, "#388 点击词钮重开保留原词并聚焦输入框",
                inputRow.Visibility == Visibility.Visible &&
                string.Equals(search.Text, "去看海", StringComparison.Ordinal) &&
                ReferenceEquals(Keyboard.FocusedElement, search));

            // 4. 忽略大小写多处命中 + 系统高对比度高亮往返。
            search.Text = "gotosea";
            Settle(floating);
            var caseCards = rows.Children.OfType<Border>().ToArray();
            Check(failures, "#388 忽略大小写匹配 GoToSea 并标出两处命中", caseCards.Length == 1);
            if (caseCards.Length == 1)
            {
                var bodyPanel = ((Grid)caseCards[0].Child).Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 1);
                var bodyText = bodyPanel.Children.OfType<TextBlock>().First();
                var hits = bodyText.Inlines.OfType<Run>().Where(r => r.Background is not null).ToArray();
                Check(failures, "#388 忽略大小写保留原文大小写并标出全部两处命中",
                    hits.Length == 2 &&
                    hits.All(r => string.Equals(r.Text, "GoToSea", StringComparison.Ordinal) &&
                                  BrushColorEquals(r.Background, expectedGold) &&
                                  BrushColorEquals(r.Foreground, expectedDuskInk)));

                using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    hc.ChangeColors(new ApplicationTheme.SystemContrastPalette(
                        Colors.Black, Colors.White, Colors.Black, Colors.White, Colors.Yellow, Colors.Black, Colors.Silver));
                    Settle(floating);
                    Check(failures, "#388 高对比度下命中高亮切换系统 Highlight/HighlightText 且对比度达标",
                        hits.All(r => BrushColorEquals(r.Background, Colors.Yellow) &&
                                      BrushColorEquals(r.Foreground, Colors.Black) &&
                                      ApplicationTheme.MeetsContrast(r.Background!, r.Foreground, 4.5)));
                }
                theme.Apply();
                Settle(floating);
                Check(failures, "#388 退出高对比度后命中高亮恢复淡金与暮蓝墨",
                    hits.All(r => BrushColorEquals(r.Background, expectedGold) &&
                                  BrushColorEquals(r.Foreground, expectedDuskInk)));
            }

            // 5. AC 2：保留日期/状态/标签筛选、共享搜索词不落盘、区分空待办与搜索无结果（稿 07）。
            workspace.ApplyFilter(workspace.Snapshot.Filter with
            {
                SelectedTagIds = Array.AsReadOnly([lifeTag.Id]),
                NoteDate = "2030-07-19",
                NoteStatus = NoteStatusFilter.Active,
                NoteSearch = string.Empty
            });
            Settle(floating);
            Check(failures, "#388 预设标签/日期/状态筛选命中目标便签", rows.Children.OfType<Border>().Count() == 1);

            search.Text = "灯塔";
            Settle(floating);
            var emptyMessage = VisualDescendants<TextBlock>(rows).SingleOrDefault(t => t.IsVisible && t.Text == "没有匹配的便签。");
            var emptyClearButton = VisualDescendants<Button>(rows).SingleOrDefault(b => b.IsVisible && Equals(b.Content, "清除搜索"));
            var hasFilterClearButton = VisualDescendants<Button>(rows).Any(b => b.IsVisible && Equals(b.Content, "清除筛选"));
            Check(failures, "#388 稿 07 无结果态显示“没有匹配的便签。”与暮蓝/珠光“清除搜索”，无重叠且不混出“清除筛选”",
                rows.Children.OfType<Border>().Count() == 0 &&
                emptyMessage is not null &&
                emptyClearButton is not null &&
                !hasFilterClearButton &&
                !Bounds(emptyMessage, root).IntersectsWith(Bounds(emptyClearButton, root)) &&
                Bounds(emptyMessage, root).Top >= slotBounds.Bottom - 0.5 &&
                Bounds(emptyClearButton, root).Bottom <= initialAddBounds.Top + 0.5 &&
                BrushColorEquals(emptyClearButton.Background, expectedPearl) &&
                BrushColorEquals(emptyClearButton.Foreground, expectedDuskInk) &&
                ApplicationTheme.MeetsContrast(emptyClearButton.Background, emptyClearButton.Foreground, 4.5) &&
                WindowAndFooterStable());
            if (emptyMessage is not null)
            {
                try
                {
                    ValidationReport.MeasureClockContrast(root, [emptyMessage]);
                }
                catch (InvalidOperationException ex)
                {
                    failures.Add($"#388 无结果文案合成对比度不达标：{ex.Message}");
                }
            }

            // 双窗共享搜索词且不写入设置磁盘。
            WindowValidationInput.Pump(main.Dispatcher);
            var diskJson = File.ReadAllText(fixture.SettingsPath);
            var reloadedWorkspace = DesktopWorkspace.Load(fixture.SettingsPath, new SettingsStore(clock: new FixedClock(duskNow)));
            Check(failures, "#388 共享搜索词在双窗同步且绝不落盘",
                string.Equals(main.NoteSearch.Text, "灯塔", StringComparison.Ordinal) &&
                string.Equals(workspace.Snapshot.Filter.NoteSearch, "灯塔", StringComparison.Ordinal) &&
                !diskJson.Contains("灯塔", StringComparison.Ordinal) &&
                !diskJson.Contains("NoteSearch", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(reloadedWorkspace.Snapshot.Filter.NoteSearch));
            CaptureSearch144Dpi(floating, search, captureFolder, "07-search-empty");

            // 聚焦并点击原地“清除搜索”：只去搜索词、保留日期/状态/标签筛选、焦点返回底栏搜索钮。
            if (emptyClearButton is not null)
            {
                Keyboard.Focus(emptyClearButton);
                Settle(floating);
                RaiseClick(emptyClearButton);
                Settle(floating);
            }
            var afterEmptyClear = workspace.Snapshot.Filter;
            Check(failures, "#388 原地清除搜索只去词，保留日期/状态/标签筛选并恢复列表与合理焦点",
                string.IsNullOrEmpty(afterEmptyClear.NoteSearch) &&
                afterEmptyClear.SelectedTagIds.SequenceEqual([lifeTag.Id], StringComparer.Ordinal) &&
                string.Equals(afterEmptyClear.NoteDate, "2030-07-19", StringComparison.Ordinal) &&
                afterEmptyClear.NoteStatus == NoteStatusFilter.Active &&
                rows.Children.OfType<Border>().Count() == 1 &&
                searchSlot.Visibility == Visibility.Collapsed &&
                ReferenceEquals(Keyboard.FocusedElement, searchButton) &&
                WindowAndFooterStable());

            // 复位筛选条件，测试完整 140 字连续键入压力 → 无结果 → Esc 恢复。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            Settle(floating);
            WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control);
            Settle(floating);
            for (var length = 1; length <= full140.Length; length++)
            {
                search.Text = full140[..length];
            }
            Settle(floating);
            var stressCards = rows.Children.OfType<Border>().ToArray();
            Check(failures, "#388 连续键入至 140 字命中目标长便签、保持聚焦与布局/窗口零偏移",
                search.Text.Length == 140 &&
                string.Equals(workspace.Snapshot.Filter.NoteSearch, full140, StringComparison.Ordinal) &&
                ReferenceEquals(Keyboard.FocusedElement, search) &&
                stressCards.Length == 1 &&
                WindowAndFooterStable());
            if (stressCards.Length == 1)
            {
                var stressBodyPanel = ((Grid)stressCards[0].Child).Children.OfType<StackPanel>().Single(p => Grid.GetColumn(p) == 1);
                var stressBodyText = stressBodyPanel.Children.OfType<TextBlock>().First();
                var stressHits = stressBodyText.Inlines.OfType<Run>().Where(r => r.Background is not null).ToArray();
                var stressBitmap = CaptureSearch144Dpi(floating, search, captureFolder, "05-search-hit-140");
                var stressGoldPixels = CountColorPixels(stressBitmap, Bounds(stressBodyText, root), expectedGold, tolerance: 24);
                Check(failures, $"#388 140 字全文命中整段淡金高亮且多行像素真实呈现（runs={stressHits.Length}, gold={stressGoldPixels}）",
                    stressHits.Length == 1 &&
                    stressHits[0].Text.Length == 140 &&
                    BrushColorEquals(stressHits[0].Background, expectedGold) &&
                    stressBodyText.ActualHeight >= 54 &&
                    stressGoldPixels >= 400);
            }

            // 140 字收起词钮优雅省略且不挤占 36×36 清除钮。
            RaiseClick(searchButton);
            Settle(floating);
            var hintTermBounds140 = Bounds(hintTerm, root);
            var hintClearBounds140 = Bounds(hintClear, root);
            Check(failures, "#388 140 字词钮在 272 DIP 槽内优雅省略不挤占 36×36 清除钮",
                hint.Visibility == Visibility.Visible &&
                hintTermBounds140.Right <= hintClearBounds140.Left - 7.5 &&
                hintClearBounds140.Width >= 35.5 &&
                hintClearBounds140.Height >= 35.5 &&
                hintClearBounds140.Right <= 396.5 &&
                string.Equals(AutomationProperties.GetName(hintTerm), $"展开搜索：{full140}", StringComparison.Ordinal));

            // 焦点停在词钮清除键时按 Tab / 点击清除均保持合理焦点且不残留。
            Keyboard.Focus(hintTerm);
            Settle(floating);
            Check(failures, "#388 提示态 Tab 序从词钮→清除钮→首卡复选框，跳过隐藏输入行",
                hintTerm.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                ReferenceEquals(Keyboard.FocusedElement, hintClear) &&
                hintClear.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                Keyboard.FocusedElement is CheckBox &&
                !search.IsTabStop);

            // 从提示态重开 → 无结果 → Esc 清空并收起恢复全部 14 条。
            RaiseClick(hintTerm);
            Settle(floating);
            search.Text = "灯塔无结果压测";
            Settle(floating);
            Check(failures, "#388 140 字路径转入无结果态正确显示空态",
                rows.Children.OfType<Border>().Count() == 0 &&
                VisualDescendants<TextBlock>(rows).Any(t => t.IsVisible && t.Text == "没有匹配的便签。"));
            Check(failures, "#388 Esc 从无结果态清空并收起",
                WindowValidationInput.RaisePreviewKey(floating, Key.Escape));
            Settle(floating);
            Check(failures, "#388 Esc 恢复全部 14 条便签、清除高亮并返焦底栏搜索钮",
                rows.Children.OfType<Border>().Count() == 14 &&
                searchSlot.Visibility == Visibility.Collapsed &&
                !search.IsTabStop &&
                !hintTerm.IsTabStop &&
                !hintClear.IsTabStop &&
                ReferenceEquals(Keyboard.FocusedElement, searchButton) &&
                rows.Children.OfType<Border>().All(card =>
                    !VisualDescendants<TextBlock>(card).SelectMany(tb => tb.Inlines.OfType<Run>()).Any(r => r.Background is not null)) &&
                WindowAndFooterStable());

            // 6. Tab 序验证：收起态与展开非空态均跳过所有隐藏/折叠按钮。
            Keyboard.Focus(floating.FloatingNotesButton);
            Settle(floating);
            var collapsedTabStops = CollectTabCycle(floating.FloatingNotesButton, 40);
            Check(failures, "#388 收起态 Tab 序跳过所有隐藏搜索与快捷表单按钮",
                !collapsedTabStops.Contains(search) &&
                !collapsedTabStops.Contains(searchClear) &&
                !collapsedTabStops.Contains(hintTerm) &&
                !collapsedTabStops.Contains(hintClear) &&
                !collapsedTabStops.Contains(floating.FloatingDeleteUndoButton) &&
                !collapsedTabStops.Contains(floating.FloatingNoteText) &&
                collapsedTabStops.Contains(addToggle) &&
                collapsedTabStops.Contains(searchButton));

            WindowValidationInput.RaisePreviewKey(floating, Key.F, ModifierKeys.Control);
            Settle(floating);
            search.Text = "去看海";
            Settle(floating);
            Check(failures, "#388 展开非空态 Tab 从输入框直达首卡勾选，跳过框内清除钮与隐藏词钮",
                searchClear.IsVisible &&
                ReferenceEquals(Keyboard.FocusedElement, search) &&
                search.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                Keyboard.FocusedElement is CheckBox { Tag: "note-sea" } &&
                !hintTerm.IsTabStop &&
                !hintClear.IsTabStop);
            WindowValidationInput.RaisePreviewKey(floating, Key.Escape);
            Settle(floating);

            // 7. 减弱动画（ClientAreaAnimationEnabled = false）首帧即终态，无滞留时钟。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                RaiseClick(searchButton);
                var expandFirstFrameFinal = false;
                _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
                {
                    expandFirstFrameFinal = IsExpandedFinal(searchSlot);
                    return true;
                });
                Check(failures, "#388 关闭系统动画时搜索槽展开首帧即终态且无活动时钟", expandFirstFrameFinal);

                RaiseClick(searchButton);
                var collapseFirstFrameFinal = false;
                _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
                {
                    collapseFirstFrameFinal = searchSlot.Visibility == Visibility.Collapsed && !searchSlot.HasAnimatedProperties;
                    return true;
                });
                Check(failures, "#388 关闭系统动画时搜索槽收起首帧即终态且无活动时钟", collapseFirstFrameFinal);
            }
            theme.Apply();
            Settle(floating);

            // 8. 区分“没有待办便签”与“搜索无匹配”，且切页不移窗、不挤走新增入口。
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            Settle(floating);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            Settle(floating);
            Check(failures, "#388 切页往返窗口位置与底栏新增入口零漂移", WindowAndFooterStable());

            Apply(workspace, new SetNotesCompletionChange(
                workspace.Snapshot.VisibleActiveNotes.Select(n => n.Id).ToArray(), true), floating.Dispatcher);
            Settle(floating);
            var noPendingMessage = VisualDescendants<TextBlock>(rows).SingleOrDefault(t => t.IsVisible && t.Text == "还没有待办便签。");
            Check(failures, "#388 无待办空态显示“还没有待办便签。”且不出现清除搜索/清除筛选按钮",
                noPendingMessage is not null &&
                !VisualDescendants<Button>(rows).Any(b => b.IsVisible) &&
                WindowAndFooterStable());

            File.WriteAllText(
                Path.Combine(captureFolder, "issue388-captures.txt"),
                $"dpi={VisualTreeHelper.GetDpi(root).PixelsPerInchX}x{VisualTreeHelper.GetDpi(root).PixelsPerInchY}{Environment.NewLine}" +
                $"05-slot-expanded.png{Environment.NewLine}" +
                $"05-slot-collapsed-hint.png{Environment.NewLine}" +
                $"05-search-hit.png{Environment.NewLine}" +
                $"05-search-hit-140.png{Environment.NewLine}" +
                $"07-search-empty.png{Environment.NewLine}");

            return true;
        }, store, seed);
    }

    private static List<IInputElement> CollectTabCycle(FrameworkElement start, int maxSteps)
    {
        var visited = new List<IInputElement>();
        var current = start as IInputElement;
        for (var step = 0; step < maxSteps && current is FrameworkElement element; step++)
        {
            if (!element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)))
            {
                break;
            }
            WindowValidationInput.Pump(start.Dispatcher);
            current = Keyboard.FocusedElement;
            if (current is null || visited.Contains(current))
            {
                break;
            }
            visited.Add(current);
        }
        return visited;
    }

    private static RenderTargetBitmap CaptureSearch144Dpi(
        FloatingWindow floating,
        TextBox search,
        string folder,
        string name)
    {
        var originalCaret = search.CaretBrush;
        try
        {
            search.CaretBrush = Brushes.Transparent;
            floating.UpdateLayout();
            WindowValidationInput.Pump(floating.Dispatcher);
            var root = floating.TaskWrap;
            var bitmap = new RenderTargetBitmap(780, 585, 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(root);
            bitmap.Freeze();
            Directory.CreateDirectory(folder);
            if (ValidationReport.ShouldCaptureAuxiliaryEvidence())
            {
                using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.Create, FileAccess.Write);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(file);
            }
            return bitmap;
        }
        finally
        {
            search.CaretBrush = originalCaret;
        }
    }

    private static int CountColorPixels(BitmapSource bitmap, Rect boundsDip, Color target, int tolerance)
    {
        var scaleX = bitmap.PixelWidth / 520.0;
        var scaleY = bitmap.PixelHeight / 390.0;
        var x0 = Math.Clamp((int)Math.Floor(boundsDip.Left * scaleX), 0, bitmap.PixelWidth);
        var y0 = Math.Clamp((int)Math.Floor(boundsDip.Top * scaleY), 0, bitmap.PixelHeight);
        var x1 = Math.Clamp((int)Math.Ceiling(boundsDip.Right * scaleX), 0, bitmap.PixelWidth);
        var y1 = Math.Clamp((int)Math.Ceiling(boundsDip.Bottom * scaleY), 0, bitmap.PixelHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return 0;
        }

        var converted = bitmap.Format == PixelFormats.Bgra32
            ? bitmap
            : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        var count = 0;
        for (var y = y0; y < y1; y++)
        {
            var rowOffset = y * stride;
            for (var x = x0; x < x1; x++)
            {
                var i = rowOffset + x * 4;
                if (pixels[i + 3] >= 200 &&
                    Math.Abs(pixels[i + 2] - target.R) <= tolerance &&
                    Math.Abs(pixels[i + 1] - target.G) <= tolerance &&
                    Math.Abs(pixels[i] - target.B) <= tolerance)
                {
                    count++;
                }
            }
        }
        return count;
    }

    private static bool BrushColorEquals(Brush? actual, Color expected) =>
        actual is SolidColorBrush solid && solid.Color == expected;

    private static bool RectNear(Rect a, Rect b) =>
        Math.Abs(a.X - b.X) <= 0.5 &&
        Math.Abs(a.Y - b.Y) <= 0.5 &&
        Math.Abs(a.Width - b.Width) <= 0.5 &&
        Math.Abs(a.Height - b.Height) <= 0.5;

    private static bool IsRevealMidframe(FrameworkElement host, double target) =>
        host.Visibility == Visibility.Visible && host.HasAnimatedProperties &&
        host.ActualHeight > 0 && host.ActualHeight < target && host.Opacity > 0 && host.Opacity < 1;

    private static bool IsExpandedFinal(FrameworkElement host) =>
        host.Visibility == Visibility.Visible && double.IsNaN(host.Height) && host.ActualHeight > 0 &&
        host.Opacity == 1 && !host.HasAnimatedProperties;

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static Rect Bounds(FrameworkElement element, FrameworkElement relativeTo) =>
        element.TransformToVisual(relativeTo).TransformBounds(
            new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static bool BrushMatches(System.Windows.Media.Brush? actual, System.Windows.Media.Brush? expected) =>
        actual is System.Windows.Media.SolidColorBrush left &&
        expected is System.Windows.Media.SolidColorBrush right && left.Color == right.Color;

    private static bool IsTransparent(System.Windows.Media.Brush? brush) =>
        brush is System.Windows.Media.SolidColorBrush { Color.A: 0 };

    private static void ObserveEntry(
        FloatingWindow floating,
        TextBox search,
        Grid inputRow,
        ToggleButton notesButton,
        string entryName,
        Func<bool> trigger,
        ICollection<string> failures)
    {
        var triggerReturned = false;
        var queuedTriggerRan = false;
        var queuedTriggerAccepted = false;
        var reentered = false;
        floating.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            queuedTriggerRan = true;
            reentered = !triggerReturned;
            queuedTriggerAccepted = WindowValidationInput.RaisePreviewKey(
                floating,
                Key.F,
                ModifierKeys.Control);
        }));

        var triggerAccepted = trigger();
        triggerReturned = true;
        Settle(floating);

        Check(failures, $"{entryName} 入口被处理", triggerAccepted);
        Check(failures, $"{entryName} 的连续触发已执行", queuedTriggerRan && queuedTriggerAccepted);
        Check(failures, $"{entryName} 返回前没有重入", !reentered);
        Check(failures, $"{entryName} 切到便签工作区", notesButton.IsChecked == true);
        Check(failures, $"{entryName} 展开输入行", inputRow.Visibility == Visibility.Visible && search.IsVisible && search.IsTabStop);
        Check(failures, $"{entryName} 展开后聚焦搜索输入框", ReferenceEquals(Keyboard.FocusedElement, search));
    }

    private static bool RaiseClick(ButtonBase button)
    {
        if (!button.IsVisible || !button.IsEnabled)
        {
            return false;
        }

        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return true;
    }

    private static void CheckCollapsedWithTerm(
        ICollection<string> failures,
        DesktopWorkspace workspace,
        TextBox search,
        Grid searchSlot,
        Grid inputRow,
        Grid hint,
        Button hintTerm,
        string expectedTerm)
    {
        Check(failures, "有词收起时显示搜索槽", searchSlot.Visibility == Visibility.Visible);
        Check(failures, "有词收起时显示提示条", hint.Visibility == Visibility.Visible);
        Check(failures, "有词收起时隐藏输入行", inputRow.Visibility == Visibility.Collapsed);
        Check(failures, "有词收起时搜索框移出 Tab 顺序且释放焦点", !search.IsTabStop && !search.IsKeyboardFocusWithin);
        Check(
            failures,
            "提示条保留搜索词和可访问名",
            string.Equals(hintTerm.Content as string, $"搜索:{expectedTerm}", StringComparison.Ordinal) &&
            string.Equals(AutomationProperties.GetName(hintTerm), $"展开搜索：{expectedTerm}", StringComparison.Ordinal) &&
            string.Equals(workspace.Snapshot.Filter.NoteSearch, expectedTerm, StringComparison.Ordinal));
    }

    private static void CheckCleared(
        ICollection<string> failures,
        DesktopWorkspace workspace,
        TextBox search,
        Grid searchSlot,
        Grid inputRow,
        Grid hint)
    {
        Check(failures, "清空搜索输入框", search.Text.Length == 0);
        Check(failures, "清空共享筛选", string.IsNullOrWhiteSpace(workspace.Snapshot.Filter.NoteSearch));
        Check(failures, "收起搜索槽", searchSlot.Visibility == Visibility.Collapsed);
        Check(failures, "收起输入行", inputRow.Visibility == Visibility.Collapsed);
        Check(failures, "收起提示条", hint.Visibility == Visibility.Collapsed);
        Check(failures, "收起后搜索框不在 Tab 顺序内", !search.IsTabStop);
    }

    private static void Settle(FloatingWindow floating)
    {
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();
        WindowValidationInput.Pump(floating.Dispatcher);
        if (floating.FindName("FloatingNoteSearchSlot") is FrameworkElement slot)
        {
            _ = WindowValidationInput.WaitUntil(
                floating.Dispatcher,
                () => !slot.HasAnimatedProperties,
                1000);
            floating.UpdateLayout();
        }
    }

    private static void Check(ICollection<string> failures, string description, bool passed)
    {
        if (!passed)
        {
            failures.Add(description);
        }
    }

    private static void Show(FloatingWindow floating)
    {
        floating.ShowInTaskbar = false;
        floating.ShowActivated = false;
        floating.WindowStartupLocation = WindowStartupLocation.Manual;
        floating.Left = -20_000;
        floating.Top = -20_000;
        floating.Opacity = 0;
        floating.Topmost = false;
        var contentRendered = false;
        EventHandler rendered = (_, _) => contentRendered = true;
        floating.ContentRendered += rendered;
        try
        {
            floating.Show();
            var firstFrame = WindowValidationInput.PumpRenderedFrames(
                floating.Dispatcher,
                2000,
                () => contentRendered);
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
            floating.Activate();
            WindowValidationInput.Pump(floating.Dispatcher);
            if (!contentRendered || !firstFrame.Completed)
            {
                throw new InvalidOperationException("悬浮搜索场景未完成真实首帧。");
            }
        }
        finally
        {
            floating.ContentRendered -= rendered;
        }
    }

    private static string ReadElementId(FrameworkElement element)
    {
        var explicitId = AutomationProperties.GetAutomationId(element);
        if (!string.IsNullOrEmpty(explicitId))
        {
            return explicitId;
        }

        var peerId = UIElementAutomationPeer.CreatePeerForElement(element)?.GetAutomationId();
        return !string.IsNullOrEmpty(peerId)
            ? peerId
            : element.Name;
    }

    private sealed class SearchManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace)
        {
        }

        public void RevealPreferences(WorkspaceKind workspace)
        {
        }
        public bool RevealNoteEditor(string noteId) => false;
    }
}
