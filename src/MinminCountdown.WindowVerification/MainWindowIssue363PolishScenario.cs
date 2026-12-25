using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using MinminCountdown.WindowVerification;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;
using WpfEllipse = System.Windows.Shapes.Ellipse;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

// #363：在真实管理窗口中验收便签编辑卡、搜索、短轨、批量横幅与分组动效。
internal static class MainWindowIssue363PolishScenario
{
    internal const string FactName = "MainWindowNoteEditorSearchBatchAndGroupMotion";
    internal const string FactMeaning =
        "管理窗口便签编辑卡标签去冗余图标，正文 46 DIP、日期和保存取消 40 DIP、提醒和标签 41 DIP，14x14 铃铛与第四列同行摘要回收列表视口。" +
        "搜索非空显示 24x24 清除且清空保焦；短轨 3x12/左距 11 且对比度≥3:1；蜜桃批量横幅有直播计数、对勾/垃圾桶和透明危险删除；" +
        "横幅、状态及日期分组复用可中断 HeightRevealMotion，键盘/reduced 首帧即时（#363）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            theme => Run(theme, FactMeaning),
            weightMs: 4500,
            profile: FactCostProfile.TimingSensitive)
    ];

    private const double Tolerance = 0.5;

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        try
        {
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            DualWindowValidationFixture.Run<bool>("issue-363-main-polish", fixture =>
            {
                fixture.ShowWindows();
                var main = fixture.Main;
                Apply(fixture.Workspace, new SaveNoteChange(
                    null,
                    "编辑卡几何夹具",
                    fixture.Workspace.Snapshot.BeijingNow.Date,
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()), main.Dispatcher);
                Apply(fixture.Workspace, new SaveNoteChange(
                    null,
                    "批量横幅夹具二",
                    fixture.Workspace.Snapshot.BeijingNow.Date.AddDays(-1),
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()), main.Dispatcher);
                Apply(fixture.Workspace, new SaveNoteChange(
                    null,
                    "状态分组已完成夹具",
                    fixture.Workspace.Snapshot.BeijingNow.Date,
                    true,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()), main.Dispatcher);
                main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                SettleLayout(main);
                Probe("便签编辑卡", () => VerifyEditorCard(main, fixture.Workspace, failures), failures);
                Probe("便签搜索清除", () => VerifySearchClear(main, fixture.Workspace, failures), failures);
                Probe("状态胶囊短轨", () => VerifyStatusRails(main, failures), failures);
                Probe("批量横幅与直播计数", () => VerifyBatchBanner(main, failures), failures);
                Probe("批量/状态/日期高度揭示", () => VerifyHeightRevealMotion(main, theme, failures), failures);
                return true;
            });
        }
        catch (Exception exception)
        {
            failures.Add($"#363 场景异常：{exception.Message}");
        }
        finally
        {
            theme.Apply();
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；{string.Join(" | ", failures)}");
    }

    private static void VerifyEditorCard(
        MainWindow main,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        var text = Required<TextBox>(main, "NoteText");
        var date = Required<DatePicker>(main, "NoteDate");
        var save = Required<Button>(main, "SaveNoteButton");
        var cancel = Required<Button>(main, "CancelNoteEdit");
        var manage = Required<Button>(main, "ManageNoteReminderRulesButton");
        var tags = Required<TagSelector>(main, "NoteTags");
        var summary = Required<TextBlock>(main, "NoteReminderRulesSummary");
        var fields = Required<Grid>(main, "NoteEditorFields");
        var secondaryInputs = Required<Grid>(main, "MainNoteSecondaryInputs");
        var primaryInputs = Required<Grid>(main, "MainNotePrimaryInputs");

        Check(Required<TextBlock>(main, "NoteTextLabel").Parent == primaryInputs &&
              Required<TextBlock>(main, "NoteReminderModeLabel").Parent is Grid &&
              Required<TextBlock>(main, "NoteTagsLabel").Parent is Grid,
            "便签内容/提醒规则/标签字段标签必须直接落在布局 Grid 中，不再包裹冗余图标", failures);
        Check(Math.Abs(text.ActualHeight - 46) <= Tolerance &&
              Math.Abs(text.MinHeight - 46) <= Tolerance && Math.Abs(text.MaxHeight - 46) <= Tolerance,
            $"便签正文最小/最大/实际高度必须为 46 DIP，actual={text.MinHeight}/{text.MaxHeight}/{text.ActualHeight:0.##}", failures);

        main.LoadNoteIntoEditor(workspace.Snapshot.Settings.Notes.Single(note => note.Text == "编辑卡几何夹具"));
        SettleLayout(main);
        var primaryControls = new Control[] { text, date, save, cancel };
        Check(primaryControls.All(control => control.IsVisible),
            "编辑态正文、日期、保存与取消必须全部可见", failures);
        Check(Math.Abs(date.ActualHeight - 40) <= Tolerance &&
              Math.Abs(save.ActualHeight - 40) <= Tolerance && Math.Abs(cancel.ActualHeight - 40) <= Tolerance,
            $"日期/保存/取消必须为 40 DIP，actual={date.ActualHeight:0.##}/{save.ActualHeight:0.##}/{cancel.ActualHeight:0.##}", failures);
        var primaryBounds = primaryControls.Select(control => Bounds(control, primaryInputs)).ToArray();
        Check(primaryBounds.All(bounds => Math.Abs(bounds.Top - primaryBounds[0].Top) <= Tolerance),
            $"日期/保存/取消必须与正文顶对齐，actual={string.Join(',', primaryBounds.Select(bounds => bounds.Top.ToString("0.##")))}", failures);

        Check(Math.Abs(manage.ActualHeight - 41) <= Tolerance &&
              Math.Abs(tags.ActualHeight - 41) <= Tolerance && Math.Abs(tags.PopupTrigger.ActualHeight - 41) <= Tolerance,
            $"管理提醒/标签选择器必须为 41 DIP，actual={manage.ActualHeight:0.##}/{tags.ActualHeight:0.##}/{tags.PopupTrigger.ActualHeight:0.##}", failures);
        manage.ApplyTemplate();
        var bell = VisualDescendants<WpfPath>(manage).SingleOrDefault(path =>
            ReferenceEquals(path.Data, manage.TryFindResource("IconBellOutlineGeometry")));
        Check(bell is not null && Math.Abs(bell.ActualWidth - 14) <= Tolerance &&
              Math.Abs(bell.ActualHeight - 14) <= Tolerance && bell.Stroke is not null && !bell.IsHitTestVisible,
            $"管理提醒规则必须内嵌共享 14x14 铃铛描边图标，actual={bell?.ActualWidth:0.##}x{bell?.ActualHeight:0.##}", failures);
        Check(ReferenceEquals(summary.Parent, secondaryInputs) && Grid.GetColumn(summary) == 3 &&
              Grid.GetRow(summary) == 0 && fields.RowDefinitions.Count == 4 &&
              Grid.GetRow(Required<TextBlock>(main, "NoteMessage")) == 3,
            "提醒摘要必须位于次行第四列，原独占第四行必须删除", failures);

        var list = Required<ScrollViewer>(main, "NotesListRegion");
        var activeRows = Required<Panel>(main, "ActiveNoteRows");
        var rowsTop = Bounds(activeRows, list).Top;
        var viewport = list.ViewportHeight - rowsTop;
        Check(viewport > 345,
            $"首选尺寸便签列表视口必须严格高于 345 DIP，actual={viewport:0.##}", failures);

        var longDraft = string.Concat(Enumerable.Repeat("长便签编辑内容不得撑破或裁切布局。", 8));
        text.Text = longDraft[..Math.Min(text.MaxLength, longDraft.Length)];
        SettleLayout(main);
        var editor = Bounds(Required<Border>(main, "NoteEditorSurface"), main);
        Check(Math.Abs(text.ActualHeight - 46) <= Tolerance && primaryControls.All(control =>
            {
                var bounds = Bounds(control, main);
                return bounds.Left >= editor.Left - Tolerance && bounds.Right <= editor.Right + Tolerance &&
                       bounds.Top >= editor.Top - Tolerance && bounds.Bottom <= editor.Bottom + Tolerance;
            }),
            "140 字长草稿下编辑控件仍须完整落在编辑卡内且正文保持 46 DIP", failures);
        main.ResetNoteEditor();
        SettleLayout(main);
    }

    private static void VerifySearchClear(
        MainWindow main,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        var search = Required<TextBox>(main, "NoteSearch");
        var clear = main.FindName("ClearNoteSearchButton") as Button;
        if (clear is null)
        {
            Check(false, "便签搜索缺少 ClearNoteSearchButton 清除按钮", failures);
            return;
        }

        var originalFocus = Keyboard.FocusedElement;
        var originalFilter = workspace.Snapshot.Filter;
        var list = Required<ScrollViewer>(main, "NotesListRegion");
        var originalOffset = list.VerticalOffset;
        var stateChanges = 0;
        EventHandler onStateChanged = (_, _) => stateChanges++;
        try
        {
            main.Activate();
            Keyboard.Focus(search);
            SettleLayout(main);
            Check(!clear.IsVisible, "空搜索词时清除按钮必须折叠", failures);
            workspace.StateChanged += onStateChanged;
            search.Text = "编辑卡";
            SettleLayout(main);
            var searchHost = search.Parent as Grid
                ?? throw new InvalidOperationException("便签搜索缺少输入与清除按钮的共同 Grid 宿主。");
            var searchBounds = Bounds(search, searchHost);
            var clearBounds = Bounds(clear, searchHost);
            Check(clear.IsVisible && Math.Abs(clear.ActualWidth - 24) <= Tolerance &&
                  Math.Abs(clear.ActualHeight - 24) <= Tolerance &&
                  clearBounds.Left >= searchBounds.Left && clearBounds.Right <= searchBounds.Right + Tolerance &&
                  clearBounds.Top >= searchBounds.Top && clearBounds.Bottom <= searchBounds.Bottom + Tolerance,
                $"非空搜索必须在输入右缘内嵌可见 24x24 清除按钮，actual={clear.ActualWidth:0.##}x{clear.ActualHeight:0.##}, bounds={clearBounds}", failures);
            Check(AutomationProperties.GetName(clear) == "清除便签搜索" &&
                  UIElementAutomationPeer.CreatePeerForElement(clear)?.GetName() == "清除便签搜索" &&
                  clear.Background is SolidColorBrush { Color.A: 0 } && clear.BorderThickness == new Thickness(0),
                "清除按钮必须暴露正确 Automation 名称并保持紧凑无框外观", failures);

            WindowValidationInput.RaisePreviewKey(search, Key.Enter);
            SettleLayout(main);
            Check(workspace.Snapshot.Filter.NoteSearch == "编辑卡",
                "清除前置条件必须已通过 Enter 应用非空共享筛选", failures);
            var movedToClear = search.IsKeyboardFocused &&
                search.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            SettleLayout(main);
            Check(movedToClear && clear.IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(clear),
                $"搜索词非空时 Tab 必须从搜索框到达清除按钮并显示单层焦点环，focus={Keyboard.FocusedElement}", failures);

            stateChanges = 0;
            KeyboardSpace(clear);
            SettleLayout(main);
            Check(string.IsNullOrEmpty(search.Text) &&
                  string.IsNullOrEmpty(workspace.Snapshot.Filter.NoteSearch) &&
                  ReferenceEquals(Keyboard.FocusedElement, search) && !clear.IsVisible && stateChanges == 1,
                $"清除必须一次清空共享搜索并把键盘焦点留在输入框，text='{search.Text}', filter='{workspace.Snapshot.Filter.NoteSearch}', focus={Keyboard.FocusedElement}, changes={stateChanges}", failures);
            _ = WindowValidationInput.WaitUntil(main.Dispatcher, () => false, 240);
            Check(stateChanges == 1 && ReferenceEquals(Keyboard.FocusedElement, search),
                $"清除后不得发生 debounce 双渲染或焦点漂移，changes={stateChanges}", failures);

            var movedToList = search.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            SettleLayout(main);
            Check(movedToList && list.IsKeyboardFocusWithin,
                $"搜索词清空后 Tab 必须跳过清除按钮直接进入便签列表，focus={Keyboard.FocusedElement}", failures);
        }
        finally
        {
            workspace.StateChanged -= onStateChanged;
            workspace.ApplyFilter(originalFilter);
            search.Text = originalFilter.NoteSearch ?? string.Empty;
            SettleLayout(main);
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            list.ScrollToVerticalOffset(originalOffset);
            SettleLayout(main);
        }
    }

    private static void VerifyStatusRails(MainWindow main, ICollection<string> failures)
    {
        var host = Required<Grid>(main, "NotesSegmentHost");
        var indicator = Required<Border>(main, "NotesSegmentIndicator");
        foreach (var showCompleted in new[] { false, true })
        {
            main.SelectNotesSegment(showCompleted);
            SettleLayout(main);
            _ = WindowValidationInput.WaitUntil(main.Dispatcher,
                () => main.VisibleSegmentIndicatorsSettledForCapture, 1000);
            var rail = Required<Border>(main,
                showCompleted ? "CompletedNotesSegmentRail" : "ActiveNotesSegmentRail");
            var label = Required<TextBlock>(main,
                showCompleted ? "CompletedNotesLabel" : "ActiveNotesLabel");
            var pillBounds = Bounds(indicator, host);
            var railBounds = Bounds(rail, host);
            var labelGap = Bounds(label, host).Left - railBounds.Right;
            Check(label.IsVisible && Math.Abs(labelGap - 6) <= Tolerance,
                $"{label.Text}短轨右缘到文字左缘应为 6 DIP，actual={labelGap:0.##}", failures);
            Check(rail.IsVisible && Math.Abs(rail.ActualHeight - 12) <= Tolerance &&
                  Math.Abs(rail.ActualWidth - 3) <= Tolerance && Math.Abs(rail.Margin.Left - 11) <= Tolerance,
                $"选中短轨必须为 3x12、左距 11 DIP，actual={rail.ActualWidth:0.##}x{rail.ActualHeight:0.##}, left={rail.Margin.Left}", failures);
            Check(InsidePill(railBounds, pillBounds),
                $"短轨四角必须完全落入胶囊半圆安全区，rail={railBounds}, pill={pillBounds}", failures);
            Check(ApplicationTheme.MeetsContrast(indicator.Background, rail.Background, 3.0),
                $"短轨对胶囊底的实际画刷对比度必须≥3:1，pill={indicator.Background}, rail={rail.Background}", failures);
        }
        main.SelectNotesSegment(false);
        SettleLayout(main);
    }

    private static bool InsidePill(Rect inner, Rect pill)
    {
        var radius = pill.Height / 2;
        foreach (var x in new[] { inner.Left, inner.Right })
        {
            foreach (var y in new[] { inner.Top, inner.Bottom })
            {
                if (y < pill.Top - Tolerance || y > pill.Bottom + Tolerance) return false;
                if (x < pill.Left + radius)
                {
                    var dx = x - (pill.Left + radius);
                    var dy = y - (pill.Top + radius);
                    if (dx * dx + dy * dy > radius * radius + Tolerance) return false;
                }
                else if (x > pill.Right - radius)
                {
                    var dx = x - (pill.Right - radius);
                    var dy = y - (pill.Top + radius);
                    if (dx * dx + dy * dy > radius * radius + Tolerance) return false;
                }
            }
        }
        return true;
    }

    private static void VerifyBatchBanner(MainWindow main, ICollection<string> failures)
    {
        var banner = main.FindName("NoteBatchActionsBanner") as Border;
        var dot = main.FindName("NoteBatchSelectionDot") as WpfEllipse;
        if (banner is null || dot is null)
        {
            Check(false, "批量操作缺少 NoteBatchActionsBanner 蜜桃横幅或 6x6 蜜桃圆点", failures);
            return;
        }

        var actions = Required<Panel>(main, "NoteBatchActions");
        var count = Required<TextBlock>(main, "SelectedNotesCount");
        var complete = Required<Button>(main, "CompleteSelectedNotesButton");
        var delete = Required<Button>(main, "DeleteSelectedNotesButton");
        var clear = Required<Button>(main, "ClearSelectedNotesButton");
        var announcements = new List<string>();
        void Record(TextBlock block)
        {
            if (ReferenceEquals(block, count)) announcements.Add(AutomationProperties.GetName(block));
        }
        UiAccessibility.Announced += Record;
        try
        {
            var rows = main.VisibleNoteSelectionRows();
            Check(rows.Length >= 2, "批量横幅夹具必须至少有两张可见便签", failures);
            if (rows.Length < 2) return;
            main.SelectNoteRow(rows[0], ModifierKeys.None);
            main.SelectNoteRow(rows[1], ModifierKeys.Control);
            SettleLayout(main);
            Check(banner.IsVisible && actions.IsVisible && count.Text == "已选择 2 条" &&
                  count.FontWeight == FontWeights.SemiBold &&
                  AutomationProperties.GetLiveSetting(count) == AutomationLiveSetting.Polite &&
                  UIElementAutomationPeer.CreatePeerForElement(count)?.GetLiveSetting() == AutomationLiveSetting.Polite &&
                  announcements.Contains("已选择 1 条") && announcements.Contains("已选择 2 条"),
                $"批量横幅必须显示半粗体直播计数，actual='{count.Text}', announcements=[{string.Join(',', announcements)}]", failures);
            Check(Math.Abs(dot.ActualWidth - 6) <= Tolerance && Math.Abs(dot.ActualHeight - 6) <= Tolerance &&
                  SameBrush(dot.Fill, RequiredBrush(dot, "PeachRailBrush")) &&
                  SameBrush(banner.Background, RequiredBrush(banner, "PeachTintBrush")) &&
                  SameBrush(banner.BorderBrush, RequiredBrush(banner, "PeachLineBrush")) &&
                  banner.BorderThickness == new Thickness(1) &&
                  banner.CornerRadius == (CornerRadius)banner.FindResource("RadiusControl"),
                "批量横幅必须为蜜桃浅底、1 DIP 暖粉边与圆角，左侧为 6x6 蜜桃圆点", failures);

            foreach (var button in new[] { complete, delete, clear }) button.ApplyTemplate();
            SettleLayout(main);
            var completeBounds = Bounds(complete, banner);
            var deleteBounds = Bounds(delete, banner);
            var clearBounds = Bounds(clear, banner);
            var countBounds = Bounds(count, banner);
            Check(completeBounds.Left > countBounds.Right && completeBounds.Left < deleteBounds.Left &&
                  deleteBounds.Left < clearBounds.Left && clearBounds.Right <= banner.ActualWidth + Tolerance &&
                  Math.Abs(CenterY(completeBounds) - CenterY(deleteBounds)) <= Tolerance &&
                  Math.Abs(CenterY(deleteBounds) - CenterY(clearBounds)) <= Tolerance,
                $"批量操作必须在右侧按完成/删除/取消水平排列，actual={completeBounds}/{deleteBounds}/{clearBounds}", failures);
            VerifyLeadingIcon(complete, "IconCheckmarkGeometry", "完成所选", failures);
            VerifyLeadingIcon(delete, "IconTrashGeometry", "删除所选", failures);
            var deleteSurface = delete.Template?.FindName("Surface", delete) as Border;
            Check(delete.Background is SolidColorBrush { Color.A: 0 } &&
                  delete.BorderBrush is SolidColorBrush { Color.A: 0 } && delete.BorderThickness == new Thickness(0) &&
                  SameBrush(delete.Foreground, RequiredBrush(delete, "DangerBrush")) &&
                  deleteSurface is not null && deleteSurface.Background is SolidColorBrush { Color.A: 0 } &&
                  deleteSurface.CornerRadius == (CornerRadius)delete.FindResource("RadiusControl"),
                "删除所选必须常态透明零框、危险色图文，并保留控件圆角", failures);

            WindowValidationInput.RaisePreviewKey(rows[1], Key.Escape);
            SettleLayout(main);
            Check(count.Text == "已选择 0 条" && !actions.IsVisible && announcements.Contains("已选择 0 条"),
                "Esc 清除选择后直播计数与横幅必须同步归零收起", failures);
        }
        finally
        {
            UiAccessibility.Announced -= Record;
            if (actions.IsVisible) main.OnClearSelectedNotes(main, new RoutedEventArgs());
            SettleLayout(main);
        }
    }

    private static void VerifyHeightRevealMotion(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        Probe("批量横幅高度动效", () => VerifyBatchReveal(main, theme, failures), failures);
        Probe("状态分组高度动效", () => VerifyStatusReveal(main, theme, failures), failures);
        Probe("日期分组高度动效", () => VerifyDateReveal(main, theme, failures), failures);
    }

    private static void VerifyBatchReveal(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var banner = Required<Border>(main, "NoteBatchActionsBanner");
        var clear = Required<Button>(main, "ClearSelectedNotesButton");
        var row = main.VisibleNoteSelectionRows().First();
        double target;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            PointerPress(row);
            Check(IsExpandedFinal(banner), "reduced 批量横幅出现必须首帧 Auto/1 且无时钟", failures);
            target = banner.ActualHeight;
            PointerClick(clear);
            Check(IsCollapsedFinal(banner), "reduced 批量横幅收起必须立即 Collapsed 且无时钟", failures);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerPress(row);
            var expanding = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300,
                () => IsRevealMidframe(banner, target));
            Check(expanding.Completed, "批量横幅指针出现缺少真实 Height+Opacity 中间帧", failures);
            PointerClick(clear);
            var collapsing = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300,
                () => IsRevealMidframe(banner, target) && banner.Visibility == Visibility.Visible);
            Check(collapsing.Completed, "批量横幅中途收起没有从当前高度/透明度反向", failures);
            PointerPress(row);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => IsExpandedFinal(banner), 1000),
                "批量横幅展开→收起→展开必须按最后输入到达展开终态", failures);
            PointerClick(clear);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => IsCollapsedFinal(banner), 1000),
                "批量横幅收起完成前不得提前 Collapsed，完成后须清钟", failures);

            main.Activate();
            Keyboard.Focus(row);
            WindowValidationInput.RaisePreviewKey(row, Key.Space, ModifierKeys.Control);
            Check(FirstFrame(main, () => IsExpandedFinal(banner)),
                "键盘 Ctrl+Space 选中后批量横幅必须首帧展开且无时钟", failures);
            WindowValidationInput.RaisePreviewKey(row, Key.Escape);
            Check(FirstFrame(main, () => IsCollapsedFinal(banner)),
                "键盘 Esc 清除后批量横幅必须首帧收起且无时钟", failures);
        }
    }

    private static void VerifyStatusReveal(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var active = Required<Border>(main, "ActiveNoteRowsReveal");
        var completed = Required<Border>(main, "CompletedNoteRowsReveal");
        var activeButton = Required<ToggleButton>(main, "ActiveNotesSegment");
        var completedButton = Required<ToggleButton>(main, "CompletedNotesSegment");
        double activeTarget;
        double completedTarget;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            main.SelectNotesSegment(false);
            SettleLayout(main);
            activeTarget = active.ActualHeight;
            PointerClick(completedButton);
            Check(IsCollapsedFinal(active) && IsExpandedFinal(completed),
                "reduced 状态分组切换必须立即收起/展开且无时钟", failures);
            completedTarget = completed.ActualHeight;
            PointerClick(activeButton);
            Check(IsExpandedFinal(active) && IsCollapsedFinal(completed),
                "reduced 状态分组反向切回必须立即到位", failures);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerClick(completedButton);
            var initialActive = DescribeReveal(active);
            var initialCompleted = DescribeReveal(completed);
            var statusFrames = new List<string>();
            var switching = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
            {
                main.UpdateLayout();
                if (statusFrames.Count < 8) statusFrames.Add($"A({DescribeReveal(active)});C({DescribeReveal(completed)})");
                return IsRevealMidframe(active, activeTarget) && IsRevealMidframe(completed, completedTarget);
            });
            Check(switching.Completed, $"状态分段指针切换缺少旧组收起与新组展开的真实中间帧：initialActive={initialActive}, initialCompleted={initialCompleted}, active={DescribeReveal(active)}, completed={DescribeReveal(completed)}, frames=[{string.Join(" | ", statusFrames)}]", failures);
            PointerClick(activeButton);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher,
                    () => IsExpandedFinal(active) && IsCollapsedFinal(completed), 1000),
                "状态分组中途反向必须平滑接续并服从最后一次选择", failures);

            main.Activate();
            Keyboard.Focus(completedButton);
            KeyboardSpace(completedButton);
            Check(FirstFrame(main, () => IsCollapsedFinal(active) && IsExpandedFinal(completed)),
                "键盘 Space 切换状态分组必须首帧即时且无高度时钟", failures);
            Keyboard.Focus(activeButton);
            KeyboardSpace(activeButton);
            Check(FirstFrame(main, () => IsExpandedFinal(active) && IsCollapsedFinal(completed)),
                "键盘 Space 切回状态分组必须首帧即时且无高度时钟", failures);
        }
    }

    private static void VerifyDateReveal(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var activeRows = Required<Panel>(main, "ActiveNoteRows");
        var toggles = VisualDescendants<Button>(activeRows)
            .Where(button => button.Uid == "NoteDateDisclosure" && button.IsVisible).ToArray();
        Check(toggles.Length >= 2, "日期动效夹具必须至少有两个独立日期组", failures);
        if (toggles.Length < 2) return;
        var toggle = toggles[0];
        var rows = VisualDescendants<Border>(toggle.Parent)
            .Single(panel => panel.Uid == "NoteDateRowsReveal");
        var otherRows = VisualDescendants<Border>(toggles[1].Parent)
            .Single(panel => panel.Uid == "NoteDateRowsReveal");
        double target;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            PointerClick(toggle);
            Check(IsCollapsedFinal(rows) && otherRows.Visibility == Visibility.Visible,
                "reduced 日期组必须立即收起，且其他日期组不受影响", failures);
            PointerClick(toggle);
            Check(IsExpandedFinal(rows), "reduced 日期组展开必须立即 Auto/1 且无时钟", failures);
            target = rows.ActualHeight;
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerClick(toggle);
            var initialCollapse = DescribeReveal(rows);
            var collapseFrames = new List<string>();
            var collapsing = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
            {
                main.UpdateLayout();
                if (collapseFrames.Count < 8) collapseFrames.Add(DescribeReveal(rows));
                return IsRevealMidframe(rows, target) && rows.Visibility == Visibility.Visible;
            });
            Check(collapsing.Completed, $"日期组指针收起缺少真实 Height+Opacity 中间帧：initial={initialCollapse}, final={DescribeReveal(rows)}, target={target:0.##}, frames=[{string.Join(" | ", collapseFrames)}]", failures);
            PointerClick(toggle);
            var initialExpand = DescribeReveal(rows);
            var expandFrames = new List<string>();
            var expanding = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
            {
                main.UpdateLayout();
                if (expandFrames.Count < 8) expandFrames.Add(DescribeReveal(rows));
                return IsRevealMidframe(rows, target);
            });
            Check(expanding.Completed, $"日期组中途反向展开没有从当前呈现值继续：initial={initialExpand}, final={DescribeReveal(rows)}, target={target:0.##}, frames=[{string.Join(" | ", expandFrames)}]", failures);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => IsExpandedFinal(rows), 1000),
                "日期组反向展开必须到达 Auto/1 终态", failures);
            PointerClick(toggle);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => IsCollapsedFinal(rows), 1000),
                "日期组收起必须完成后才 Collapsed 并清除时钟", failures);

            main.Activate();
            Keyboard.Focus(toggle);
            KeyboardSpace(toggle);
            Check(FirstFrame(main, () => IsExpandedFinal(rows)),
                "键盘 Space 展开日期组必须首帧即时且无时钟", failures);
            KeyboardSpace(toggle);
            Check(FirstFrame(main, () => IsCollapsedFinal(rows)),
                "键盘 Space 收起日期组必须首帧即时且无时钟", failures);
            KeyboardSpace(toggle);
            Check(FirstFrame(main, () => IsExpandedFinal(rows)), "日期组测试收尾应恢复展开", failures);
        }
    }

    private static void PointerPress(FrameworkElement element) =>
        element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });

    private static void PointerClick(ButtonBase button)
    {
        PointerPress(button);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void KeyboardSpace(ButtonBase button)
    {
        WindowValidationInput.RaisePreviewKey(button, Key.Space);
        WindowValidationInput.RaiseKey(button, Key.Space);
    }

    private static bool FirstFrame(MainWindow main, Func<bool> predicate)
    {
        var passed = false;
        _ = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 300, () =>
        {
            passed = predicate();
            return true;
        });
        return passed;
    }

    private static string DescribeReveal(FrameworkElement host) =>
        $"visibility={host.Visibility}, loaded={host.IsLoaded}, height={host.ActualHeight:0.##}, baseHeight={host.Height:0.##}, opacity={host.Opacity:0.###}, animated={host.HasAnimatedProperties}";

    private static bool IsRevealMidframe(FrameworkElement host, double target) =>
        host.Visibility == Visibility.Visible && host.HasAnimatedProperties &&
        host.ActualHeight > 0 && host.ActualHeight < target && host.Opacity > 0 && host.Opacity < 1;

    private static bool IsExpandedFinal(FrameworkElement host) =>
        host.Visibility == Visibility.Visible && double.IsNaN(host.Height) && host.ActualHeight > 0 &&
        host.Opacity == 1 && !host.HasAnimatedProperties;

    private static bool IsCollapsedFinal(FrameworkElement host) =>
        host.Visibility == Visibility.Collapsed && !host.HasAnimatedProperties;

    private static void VerifyLeadingIcon(
        Button button,
        string geometryKey,
        string label,
        ICollection<string> failures)
    {
        var icon = VisualDescendants<WpfPath>(button).SingleOrDefault(path =>
            ReferenceEquals(path.Data, button.TryFindResource(geometryKey)));
        Check(icon is not null && icon.IsVisible && !icon.IsHitTestVisible && icon.Stroke is not null,
            $"{label} 必须带共享 {geometryKey} 前导描边图标", failures);
    }

    private static double CenterY(Rect rect) => rect.Top + rect.Height / 2;

    private static bool SameBrush(Brush? actual, Brush? expected) =>
        ReferenceEquals(actual, expected) ||
        actual is SolidColorBrush left && expected is SolidColorBrush right && left.Color == right.Color;

    private static Brush RequiredBrush(FrameworkElement element, string key) =>
        element.FindResource(key) as Brush ?? throw new InvalidOperationException($"缺少画刷资源 {key}。");

    private static void Probe(string label, Action probe, ICollection<string> failures)
    {
        try
        {
            probe();
        }
        catch (Exception exception)
        {
            failures.Add($"{label} 异常：{exception.Message}");
        }
    }

    private static void Check(bool condition, string message, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }

    private static T Required<T>(MainWindow main, string name) where T : class =>
        main.FindName(name) as T ?? throw new InvalidOperationException($"管理窗口缺少 {name}（{typeof(T).Name}）。");
}
