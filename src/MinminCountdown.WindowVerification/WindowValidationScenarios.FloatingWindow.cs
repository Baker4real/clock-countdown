using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal sealed partial class FloatingWindowValidationScenariosRunner
{
  private const double CalendarIndexNoteCardWidth = 272;
  private readonly FloatingWindow window;
  private readonly DesktopWorkspace? desktopWorkspace;
  private readonly IManagerWorkspaceHost? _manager;
  private readonly HolidayCalendar? calendar;
  private WorkspaceKind _workspace = WorkspaceKind.Countdowns;
  private DesktopWorkspace Workspace => desktopWorkspace ?? throw new InvalidOperationException("此验证场景需要显式 DesktopWorkspace。");
  private HolidayCalendar Calendar => calendar ?? throw new InvalidOperationException("此验证场景需要真实 HolidayCalendar。");
  private TextBlock ActiveBottomStatusElement => window.FloatingEncouragement.Visibility == Visibility.Visible
      ? window.FloatingEncouragement
      : window.FloatingIncome;

  internal FloatingWindowValidationScenariosRunner(FloatingWindow window, DesktopWorkspace? desktopWorkspace = null, IManagerWorkspaceHost? manager = null, HolidayCalendar? calendar = null)
  {
      this.window = window;
      this.desktopWorkspace = desktopWorkspace;
      _manager = manager;
      this.calendar = calendar;
      _workspace = window.FloatingNotesButton.IsChecked == true
          ? WorkspaceKind.Notes
          : WorkspaceKind.Countdowns;
  }

  private void ShowWorkspace(WorkspaceKind workspace)
  {
      _workspace = workspace;
      window.ShowWorkspace(workspace);
  }
    // #253：为完整验收里的底部锚定失败保留有界的真实几何诊断；只读，不推进布局或改变定位标志。
    internal void TraceAnchoringForValidation(string phase)
    {
        var area = MonitorWorkAreaResolver.ResolveForWindow(window).WorkAreaDip;
        var dpi = VisualTreeHelper.GetDpi(window);
        Console.Error.WriteLine(FormattableString.Invariant(
            $"FLOATING_ANCHOR_TRACE: phase={phase}; left={window.Left:0.###}; top={window.Top:0.###}; width={window.ActualWidth:0.###}; height={window.ActualHeight:0.###}; dpi={dpi.PixelsPerInchX:0.###}x{dpi.PixelsPerInchY:0.###}; work={area}; bottomMargin={area.Bottom - window.Top - window.ActualHeight:0.###}; visible={window.IsVisible}; state={window.WindowState}; restore={window.RestoreBounds}; workspace={_workspace}"));
    }

    internal IDisposable ObserveAnchoringForValidation() => new AnchoringObservation(this);

    private sealed class AnchoringObservation : IDisposable
    {
        private readonly FloatingWindow _window;
        private readonly FloatingWindowValidationScenariosRunner _owner;
        private int _reported;

        internal AnchoringObservation(FloatingWindowValidationScenariosRunner owner)
        {
            _owner = owner;
            _window = owner.window;
            _window.LocationChanged += OnLocationChanged;
        }

        private void OnLocationChanged(object? sender, EventArgs args)
        {
            if (_reported++ < 32)
            {
                _owner.TraceAnchoringForValidation("location-changed");
            }
        }

        public void Dispose() => _window.LocationChanged -= OnLocationChanged;
    }

    // #250/#359：主倒计时行底色仍为 Card；次倒计时与便签统一矢量卡独立取样，「…」菜单弹层为 Section。
    // 悬浮外壳、快速新增、滚动条、强调轨、徽章与数字色块按各自章节派生，不在取样范围。
    internal IReadOnlyList<SurfaceRadiusSample> SharedSurfaceRadiiForValidation()
    {
        var originalWorkspace = _workspace;
        var samples = new List<SurfaceRadiusSample>();
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            foreach (var root in window.FloatingRows.Children.OfType<Border>().Select(row => row.Child).OfType<Grid>())
            {
                if (root.Children.OfType<Border>().FirstOrDefault() is { } tint)
                {
                    var isVectorCard = BrushMatchesResource(
                        tint.Background,
                        window.TryFindResource("FloatingVectorCardBrush"));
                    samples.Add(new SurfaceRadiusSample(
                        isVectorCard ? "FloatingVectorCard" : "Card",
                        isVectorCard ? "FloatingCountdownVectorCard" : "FloatingCountdownRowTint",
                        tint.CornerRadius));
                }
            }

            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            foreach (var card in window.FloatingRows.Children.OfType<Border>())
            {
                samples.Add(new SurfaceRadiusSample("FloatingVectorCard", "FloatingNoteCard", card.CornerRadius));
            }

            if (NoteOverflowTriggersForValidation().FirstOrDefault() is { } trigger)
            {
                try
                {
                    trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    WindowValidationInput.Pump(window.Dispatcher);
                    if (window.FindActiveNoteOverflowMenu() is { IsOpen: true } menu)
                    {
                        menu.ApplyTemplate();
                        menu.UpdateLayout();
                        var menuBorder = VisualDescendants<Border>(menu).FirstOrDefault();
                        samples.Add(new SurfaceRadiusSample(
                            "Section",
                            "FloatingNoteOverflowMenu",
                            menuBorder?.CornerRadius));
                    }
                }
                finally
                {
                    window.CloseNoteOverflowMenu(immediate: true);
                    WindowValidationInput.Pump(window.Dispatcher);
                }
            }
        }
        finally
        {
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }

        return samples;
    }

    private IEnumerable<Button> NoteOverflowTriggersForValidation() =>
        VisualDescendants<Button>(window.FloatingRows)
            .Where(button => Equals(button.GetValue(FloatingWindow.NoteControlRoleProperty), FloatingWindow.NoteControlRoleOverflow));

    // #250：共享表面实拍的悬浮窗状态——真实快速新增字段错误、首条便签「…」菜单与快速新增入口焦点。
    internal Button QuickAddToggleForValidation => window.FloatingAddNoteToggle;

    internal void ShowQuickAddTextErrorForValidation()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        window.SetQuickAddExpanded(true);
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
        window.FloatingNoteText.Text = string.Empty;
        window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
    }

    internal void CollapseQuickAddForValidation()
    {
        window.SetQuickAddExpanded(false);
        WindowValidationInput.Pump(window.Dispatcher);
    }

    internal ContextMenu? ActiveNoteOverflowMenuForValidation => window.FindActiveNoteOverflowMenu();

    internal ContextMenu? OpenFirstNoteOverflowMenuForValidation() =>
        window.OpenFirstNoteOverflowMenuForValidation();

    internal FloatingThemeExerciseResult RunThemeMigrationFixture() => RunDayThemeExercise();

    internal bool RunFloatingCrossDayReminderFixture() => RunCrossDayReminderAddExercise();

    internal ReminderModeClickResult RunFloatingReminderModeFixture() => RunReminderModeClickExercises();

    internal FloatingWindowValidationScenarios RunValidationScenarios(bool exerciseNoteAdd)
    {
        var originalWorkspace = _workspace;
        var initialStateMatches = FloatingWorkspacePresentationMatches(
            WorkspaceKind.Countdowns,
            Workspace.Snapshot);
        try
        {
            var crossDayReminderAdded =
                exerciseNoteAdd && RunCrossDayReminderAddExercise();
            var reminderModes = exerciseNoteAdd
                ? RunReminderModeClickExercises()
                : ReminderModeClickResult.NotRun;
            var dragInteraction = RunDragInteractionExercise();
            TraceAnchoringForValidation("after-drag-probe");
            var themeExercise = RunDayThemeExercise();
            TraceAnchoringForValidation("after-theme-probe");
            var manualPlacement = RunManualPlacementExercise();
            TraceAnchoringForValidation("after-manual-placement-probe");
            var uiPolish = ProbeUiPolishScenarios();
            TraceAnchoringForValidation("after-polish-probe");
            var workspace = ProbeWorkspaceScenarios(initialStateMatches);
            TraceAnchoringForValidation("after-workspace-probe");
            var noteSearch = ProbeNoteSearchScenarios();
            TraceAnchoringForValidation("after-note-search-probe");
            // #212：渲染签名稳定刷新探针（焦点/实例保留、隐藏与最小化门控）。
            var stableRefresh = ProbeStableRefreshScenarios();
            TraceAnchoringForValidation("after-stable-refresh-probe");
            var keyboardFocus = ProbeKeyboardFocusScenarios();
            TraceAnchoringForValidation("after-keyboard-focus-probe");
            // 放在最后：设置按钮与“…”编辑会揭示管理窗口，避免扰动前面的聚焦类探针。
            var bottomCommand = ProbeBottomCommandScenarios();
            bottomCommand = bottomCommand with
            {
                QuickAddReopensAtTop = bottomCommand.QuickAddReopensAtTop &&
                    ProbeQuickAddExceptionCleanupReopensAtTop()
            };
            TraceAnchoringForValidation("after-bottom-command-probe");
            var structure = ProbeStructureScenarios();

            return new FloatingWindowValidationScenarios(
                crossDayReminderAdded,
                reminderModes,
                dragInteraction,
                themeExercise,
                manualPlacement,
                uiPolish,
                workspace,
                noteSearch,
                stableRefresh,
                bottomCommand,
                structure,
                keyboardFocus);
        }
        finally
        {
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            if (_manager is Window managerWindow)
            {
                managerWindow.Activate();
                WindowValidationInput.Pump(window.Dispatcher);
            }
        }
    }

    // 静态结构事实：控件名、类型与已退役控件的缺席都在窗口内判定，报告只读结论。
    private FloatingStructureScenarios ProbeStructureScenarios() =>
        new(
            window.TaskCard.Effect is null && window.FloatingThemeBackdrop.Effect is null,
            Typography.GetNumeralAlignment(window.FloatingIncome) == FontNumeralAlignment.Tabular,
            window.FindName("FloatingManageReminderRules") is Button &&
                window.FindName("FloatingReminderRulesSummary") is TextBlock,
            window.FloatingManageReminderRules.Visibility == Visibility.Visible &&
                window.FloatingReminderRulesSummary.Visibility == Visibility.Collapsed,
            window.FloatingManageReminderRules.Width <= 116,
            window.FindName("FloatingReminder") is null &&
                window.FindName("FloatingReminderSchedule") is null &&
                window.FindName("FloatingReminderIntervalPanel") is null,
            window.FindName("OpenManagerButton") is Button,
            window.FindName("FloatingNotesButton") is ToggleButton,
            window.FindName("FloatingNoteText") is TextBox &&
                window.FindName("FloatingAddNote") is Button,
            window.FindName("FloatingNoteDate") is DatePicker);

    private FloatingWorkspaceValidationScenarios ProbeWorkspaceScenarios(
        bool initialStateMatches)
    {
        var snapshot = Workspace.Snapshot;

        window.FloatingNotesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var notesStateMatches = FloatingWorkspacePresentationMatches(
            WorkspaceKind.Notes,
            snapshot);
        var renderedNoteIds = GetFloatingRenderedNoteIds();
        var expectedNoteIds = snapshot.VisibleActiveNotes
            .Select(note => note.Id)
            .ToArray();
        var notesKeepExistingSortOrder = expectedNoteIds.SequenceEqual(
            renderedNoteIds,
            StringComparer.Ordinal);
        var countdownButtonTextFit = MeasureValidationButtonText(window.FloatingCountdownsButton);
        var notesButtonTextFit = MeasureValidationButtonText(window.FloatingNotesButton);
        var titleTextFit = MeasureValidationTitleText(window.FloatingTitle, window.FloatingDragHandle);
        var titleTextHeightFit = MeasureValidationTitleTextHeight(window.FloatingTitle);

        window.FloatingNotesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var notesReselectionStateMatches = FloatingWorkspacePresentationMatches(
            WorkspaceKind.Notes,
            snapshot);

        window.FloatingCountdownsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var countdownStateMatches = FloatingWorkspacePresentationMatches(
            WorkspaceKind.Countdowns,
            snapshot);

        window.FloatingCountdownsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var countdownReselectionStateMatches = FloatingWorkspacePresentationMatches(
            WorkspaceKind.Countdowns,
            snapshot);
        var countdownSelectionSurvivesRefresh =
            InitialCountdownSelectionSurvivesRefresh();

        var incomePreferences = Workspace.Snapshot.Settings.Preferences;
        var originalIncomeText = window.IncomeText;
        var originalIncomeVisibility = ActiveBottomStatusElement.Visibility;
        var incomeHiddenWithoutSalary = false;
        var incomeRestoredWithSalary = false;
        try
        {
            var zeroSalaryApplied = Workspace.Apply(new SavePreferencesChange(
                incomePreferences.DisplayPrecision,
                0m,
                incomePreferences.WorkStart,
                incomePreferences.WorkEnd)).Succeeded;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            // 月薪未输入：不渲染金额；渲染结果必须等于底部状态解析对当前日历状态的决定——
            // 就绪路径是当前工作区的手写体鼓励文案，未就绪路径是 #218 的统一说明文案，
            // 加载中路径保持日历状态文本。
            var expectedEncouragement = _workspace == WorkspaceKind.Notes
                ? FloatingBottomStatus.NotesEncouragementText
                : FloatingBottomStatus.CountdownEncouragementText;
            var expectedBottomStatusText = FloatingBottomStatus.Resolve(
                null,
                0m,
                Calendar.State,
                Calendar.StatusText,
                expectedEncouragement).Text;
            incomeHiddenWithoutSalary =
                zeroSalaryApplied &&
                !(window.IncomeText ?? string.Empty).StartsWith("今日已赚", StringComparison.Ordinal) &&
                ActiveBottomStatusElement.Visibility == Visibility.Visible &&
                string.Equals(window.IncomeText, expectedBottomStatusText, StringComparison.Ordinal);
        }
        finally
        {
            var currentPreferences = Workspace.Snapshot.Settings.Preferences;
            if (currentPreferences.MonthlySalary != incomePreferences.MonthlySalary)
            {
                Workspace.Apply(new SavePreferencesChange(
                    incomePreferences.DisplayPrecision,
                    incomePreferences.MonthlySalary,
                    incomePreferences.WorkStart,
                    incomePreferences.WorkEnd));
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
            }

            incomeRestoredWithSalary =
                Workspace.Snapshot.Settings.Preferences.MonthlySalary ==
                    incomePreferences.MonthlySalary &&
                ActiveBottomStatusElement.Visibility == originalIncomeVisibility &&
                string.Equals(window.IncomeText, originalIncomeText, StringComparison.Ordinal);
        }

        return new FloatingWorkspaceValidationScenarios(
            initialStateMatches,
            notesStateMatches &&
            notesReselectionStateMatches &&
            countdownStateMatches &&
            countdownReselectionStateMatches,
            countdownSelectionSurvivesRefresh,
            notesKeepExistingSortOrder,
            countdownButtonTextFit,
            notesButtonTextFit,
            titleTextFit,
            titleTextHeightFit,
            window.FloatingCountdownCount,
            window.FloatingCountdownTexts,
            window.IncomeText,
            renderedNoteIds,
            incomeHiddenWithoutSalary,
            incomeRestoredWithSalary);
    }

    private bool FloatingWorkspacePresentationMatches(
        WorkspaceKind workspace,
        DesktopWorkspaceSnapshot snapshot)
    {
        var selectedButtonCount = new[]
        {
            window.FloatingCountdownsButton.IsChecked == true,
            window.FloatingNotesButton.IsChecked == true
        }.Count(selected => selected);
        var chromeMatches =
            selectedButtonCount == 1 &&
            window.FloatingCountdownsButton.IsChecked == (workspace == WorkspaceKind.Countdowns) &&
            window.FloatingNotesButton.IsChecked == (workspace == WorkspaceKind.Notes) &&
            string.Equals(
                window.FloatingTitle.Text,
                DateDisplay.MonthDay(snapshot.UtcNow),
                StringComparison.Ordinal) &&
            window.FloatingHeaderSegmentTrack is { IsVisible: true, IsHitTestVisible: false } &&
            window.FloatingNotesCommandArea.Visibility == (workspace == WorkspaceKind.Notes
                ? Visibility.Visible
                : Visibility.Collapsed) &&
            window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
            window.FloatingRows.Children.Count > 0;
        if (!chromeMatches)
        {
            return false;
        }

        if (workspace == WorkspaceKind.Countdowns)
        {
            var expectedCountdownCount = snapshot.VisibleCountdowns.Count(record =>
                record.TargetUtc > snapshot.UtcNow);
            var emptyMessages = window.FloatingRows.Children
                .OfType<TextBlock>()
                .Select(text => text.Text)
                .ToArray();
            return
                window.FloatingCountdownCount == expectedCountdownCount &&
                !VisualDescendants<CheckBox>(window.FloatingRows).Any() &&
                emptyMessages.All(message => string.Equals(
                    message,
                    "没有未到期的倒计时。",
                    StringComparison.Ordinal));
        }

        var expectedNoteIds = snapshot.VisibleActiveNotes
            .Select(note => note.Id)
            .ToArray();
        var noteIdsMatch = GetFloatingRenderedNoteIds().SequenceEqual(
            expectedNoteIds,
            StringComparer.Ordinal);
        var emptyNoteMessages = window.FloatingRows.Children
            .OfType<TextBlock>()
            .Select(text => text.Text)
            .ToArray();
        return
            noteIdsMatch &&
            (expectedNoteIds.Length > 0
                ? emptyNoteMessages.Length == 0
                : emptyNoteMessages.Length == 1 && string.Equals(
                    emptyNoteMessages[0],
                    "还没有待办便签。",
                    StringComparison.Ordinal));
    }

    private FloatingNoteSearchValidationScenarios ProbeNoteSearchScenarios()
    {
        var originalWorkspace = _workspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var originalExpanded = window.FloatingNoteSearch.IsVisible;
        var originalNoteText = window.FloatingNoteText.Text;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var hiddenInCountdowns =
                window.FloatingSearchNotes.Visibility == Visibility.Collapsed &&
                window.FloatingNoteSearchSlot.Visibility == Visibility.Collapsed;

            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var visibleInNotes =
                window.FloatingSearchNotes.Visibility == Visibility.Visible &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingSearchNotes),
                    "搜索便签",
                    StringComparison.Ordinal) &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingNoteSearch),
                    "搜索便签",
                    StringComparison.Ordinal);
            var searchButtonShowsClosedMagnifier = ProbeSearchButtonShowsClosedMagnifier();

            Keyboard.Focus(window.FloatingAddNoteToggle);
            WindowValidationInput.Pump(window.Dispatcher);
            window.FloatingAddNoteToggle.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            WindowValidationInput.Pump(window.Dispatcher);
            var addThenSearchTab =
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingSearchNotes);

            window.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var expandsAndFocuses =
                window.FloatingNoteSearchInputRow.Visibility == Visibility.Visible &&
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingNoteSearch);

            var sampleNote = Workspace.Snapshot.VisibleActiveNotes.FirstOrDefault();
            var matchTerm = sampleNote is null
                ? "不会命中"
                : sampleNote.Text.Length <= 2
                    ? sampleNote.Text
                    : sampleNote.Text[..Math.Min(4, sampleNote.Text.Length)];
            var placementLeft = window.Left;
            var placementTop = window.Top;
            var placementWidth = window.ActualWidth;
            var placementHeight = window.ActualHeight;
            window.FloatingNoteSearch.Text = matchTerm;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            var searchSizeUnchanged =
                Math.Abs(window.ActualWidth - placementWidth) <= 0.5 &&
                Math.Abs(window.ActualHeight - placementHeight) <= 0.5;
            var searchRefreshLeavesPlacementUnchanged =
                !searchSizeUnchanged ||
                (Math.Abs(window.Left - placementLeft) <= 0.5 &&
                 Math.Abs(window.Top - placementTop) <= 0.5);
            var expectedMatchIds = Workspace.Snapshot.VisibleActiveNotes
                .Select(note => note.Id)
                .ToArray();
            var filtersRenderedIds = GetFloatingRenderedNoteIds().SequenceEqual(
                expectedMatchIds,
                StringComparer.Ordinal);

            window.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var hintText = window.FloatingNoteSearchHintTerm.Content as string;
            var collapseKeepsTerm =
                window.FloatingNoteSearchHint.Visibility == Visibility.Visible &&
                string.Equals(hintText, $"搜索:{matchTerm}", StringComparison.Ordinal) &&
                GetFloatingRenderedNoteIds().SequenceEqual(expectedMatchIds, StringComparer.Ordinal);
            var hintNamesDescribeAction =
                string.Equals(
                    AutomationProperties.GetName(window.FloatingNoteSearchHintTerm),
                    $"展开搜索：{matchTerm}",
                    StringComparison.Ordinal) &&
                string.Equals(hintText, $"搜索:{matchTerm}", StringComparison.Ordinal) &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingNoteSearchHintClear),
                    "清除搜索",
                    StringComparison.Ordinal);

            window.FloatingNoteSearchHintTerm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var hintReexpands =
                window.FloatingNoteSearchInputRow.Visibility == Visibility.Visible &&
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingNoteSearch);

            WindowValidationInput.RaisePreviewKey(window, Key.Escape);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var escapeClears =
                window.FloatingNoteSearchSlot.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.FloatingNoteSearch.Text) &&
                string.IsNullOrWhiteSpace(Workspace.Snapshot.Filter.NoteSearch);

            window.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var longTerm = new string('长', 140);
            window.FloatingNoteSearch.Text = longTerm;
            WindowValidationInput.Pump(window.Dispatcher);
            window.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var hintTermTextBlock = VisualDescendants<TextBlock>(window.FloatingNoteSearchHintTerm)
                .FirstOrDefault();
            var longHintBounds = ValidationBounds(window.FloatingNoteSearchHintTerm);
            var longHintSlotBounds = ValidationBounds(window.FloatingNoteSearchHint);
            var longHintClearBounds = ValidationBounds(window.FloatingNoteSearchHintClear);
            var longHintTermTrimsWithinSlot =
                window.FloatingNoteSearchHint.Visibility == Visibility.Visible &&
                hintTermTextBlock is not null &&
                hintTermTextBlock.TextTrimming == TextTrimming.CharacterEllipsis &&
                longHintBounds.Right <= longHintSlotBounds.Right + 0.5 &&
                !longHintBounds.IntersectsWith(longHintClearBounds) &&
                string.Equals(
                    window.FloatingNoteSearchHintTerm.Content as string,
                    $"搜索:{longTerm}",
                    StringComparison.Ordinal) &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingNoteSearchHintTerm),
                    $"展开搜索：{longTerm}",
                    StringComparison.Ordinal);
            WindowValidationInput.RaisePreviewKey(window, Key.Escape);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            Keyboard.Focus(window.FloatingAddNoteToggle);
            WindowValidationInput.Pump(window.Dispatcher);
            window.FloatingAddNoteToggle.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            WindowValidationInput.Pump(window.Dispatcher);
            var collapsedOmitsSearchInput =
                !window.FloatingNoteSearch.IsTabStop &&
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingSearchNotes);

            window.FloatingSearchNotes.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var missTerm = $"__floating_search_miss_{Guid.NewGuid():N}";
            window.FloatingNoteSearch.Text = missTerm;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            TextBlock? FindEmptyMessage() =>
                VisualDescendants<TextBlock>(window.FloatingRows).FirstOrDefault(text =>
                    string.Equals(text.Text, "没有匹配的便签。", StringComparison.Ordinal));
            Button? FindEmptyClear() =>
                VisualDescendants<Button>(window.FloatingRows).FirstOrDefault(button =>
                    string.Equals(button.Content as string, "清除搜索", StringComparison.Ordinal));
            var emptyMessage = FindEmptyMessage();
            var emptyClear = FindEmptyClear();
            var emptyDoesNotOverlap =
                emptyClear is not null &&
                emptyMessage is not null &&
                !ValidationBounds(emptyMessage).IntersectsWith(ValidationBounds(emptyClear));
            // #149：搜索无匹配空态只提供「清除搜索」，不与「清除筛选」同现（门禁反例方向）。
            var searchEmptyHasNoFilterClear = !VisualDescendants<Button>(window.FloatingRows).Any(button =>
                string.Equals(button.Content as string, "清除筛选", StringComparison.Ordinal));

            window.ApplyTheme();
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var themedMessage = FindEmptyMessage();
            var themedClear = FindEmptyClear();
            var emptyStateThemed =
                themedMessage is not null &&
                themedClear is not null &&
                themedMessage.ActualWidth > 0 &&
                themedMessage.ActualHeight > 0 &&
                themedClear.ActualWidth > 0 &&
                themedClear.ActualHeight > 0 &&
                !ValidationBounds(themedMessage).IntersectsWith(ValidationBounds(themedClear));

            window.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            emptyMessage = FindEmptyMessage();
            emptyClear = FindEmptyClear();
            var emptyState =
                GetFloatingRenderedNoteIds().Count == 0 &&
                emptyMessage is not null &&
                emptyClear is not null &&
                window.FloatingNoteEntry.IsVisible &&
                window.FloatingAddNote.IsEnabled;

            var addText = $"空态可新增-{Guid.NewGuid():N}";
            window.FloatingNoteText.Text = addText;
            window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var addedNote = Workspace.Snapshot.Settings.Notes.FirstOrDefault(note =>
                string.Equals(note.Text, addText, StringComparison.Ordinal));
            // #117 起：快速新增提交成功后表单自动收起，以收起态与新增成功共同证明空态可新增。
            var emptyStateAddWorks =
                window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.FloatingNoteTextError.Text) &&
                string.IsNullOrEmpty(window.FloatingNoteDateError.Text) &&
                (addedNote is not null ||
                 (window.FloatingNoteMessage.Text ?? string.Empty).StartsWith("保存失败：", StringComparison.Ordinal));
            if (addedNote is not null)
            {
                Workspace.Apply(new DeleteNoteChange(addedNote.Id));
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
            }

            window.FloatingNoteText.Text = originalNoteText;
            window.SetQuickAddExpanded(false);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            emptyClear = FindEmptyClear();
            emptyClear?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var clearRestores =
                string.IsNullOrEmpty(window.FloatingNoteSearch.Text) &&
                window.FloatingNoteSearchSlot.Visibility == Visibility.Collapsed &&
                GetFloatingRenderedNoteIds().SequenceEqual(
                    Workspace.Snapshot.VisibleActiveNotes.Select(note => note.Id),
                    StringComparer.Ordinal);

            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.RaisePreviewKey(window, Key.F, ModifierKeys.Control);
            WindowValidationInput.Pump(window.Dispatcher);
            var ctrlFFromCountdowns =
                WindowScenarioAccess.CurrentWorkspace(window) == WorkspaceKind.Notes &&
                window.FloatingNoteSearchInputRow.Visibility == Visibility.Visible &&
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingNoteSearch);

            WindowValidationInput.RaisePreviewKey(window, Key.F, ModifierKeys.Control);
            WindowValidationInput.Pump(window.Dispatcher);
            var ctrlFKeepsFocusWhenExpanded =
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingNoteSearch) &&
                window.FloatingNoteSearchInputRow.Visibility == Visibility.Visible;

            window.ClearNoteSearch();
            WindowValidationInput.Pump(window.Dispatcher);
            Keyboard.Focus(window.FloatingNotesButton);
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.RaisePreviewKey(window, Key.F, ModifierKeys.Control);
            WindowValidationInput.Pump(window.Dispatcher);
            var ctrlFFromNotes =
                WindowScenarioAccess.CurrentWorkspace(window) == WorkspaceKind.Notes &&
                window.FloatingNoteSearchInputRow.Visibility == Visibility.Visible &&
                ReferenceEquals(Keyboard.FocusedElement, window.FloatingNoteSearch);

            Keyboard.Focus(window.FloatingNoteSearch);
            WindowValidationInput.Pump(window.Dispatcher);
            window.FloatingNoteSearch.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            WindowValidationInput.Pump(window.Dispatcher);
            var firstCheckbox = VisualDescendants<CheckBox>(window.FloatingRows).FirstOrDefault();
            var searchBeforeFirstCard =
                firstCheckbox is null ||
                ReferenceEquals(Keyboard.FocusedElement, firstCheckbox);

            window.ClearNoteSearch();
            WindowValidationInput.Pump(window.Dispatcher);
            Workspace.ApplyFilter(originalFilter with
            {
                SelectedTagIds = Array.AsReadOnly(new[] { "__floating_filter_miss_tag__" })
            });
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var noteFilterEmptyMessages = window.FloatingRows.Children
                .OfType<TextBlock>()
                .Select(text => text.Text)
                .ToArray();
            // #149：筛选约束空态提供「清除筛选」且不出现「清除搜索」。
            var filterEmptyClear = VisualDescendants<Button>(window.FloatingRows).FirstOrDefault(button =>
                string.Equals(button.Content as string, "清除筛选", StringComparison.Ordinal));
            var filterEmptyHasNoSearchClear = !VisualDescendants<Button>(window.FloatingRows).Any(button =>
                string.Equals(button.Content as string, "清除搜索", StringComparison.Ordinal));
            var noteFilterEmptyStateDistinguished =
                noteFilterEmptyMessages.SequenceEqual(new[] { "没有匹配的便签。" }) &&
                filterEmptyClear is not null &&
                filterEmptyHasNoSearchClear &&
                window.FloatingNoteSearchSlot.Visibility == Visibility.Collapsed;

            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownFilterEmptyMessages = window.FloatingRows.Children
                .OfType<TextBlock>()
                .Select(text => text.Text)
                .ToArray();
            var countdownFilterEmptyStateDistinguished =
                countdownFilterEmptyMessages.SequenceEqual(new[] { "没有匹配的倒计时。" });

            // #149：点击「清除筛选」还原到无约束便签列表（对已脱树按钮触发 Click 走同一处理）。
            filterEmptyClear?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var constrainedEmptyClearRestoresList =
                filterEmptyClear is not null &&
                GetFloatingRenderedNoteIds().SequenceEqual(
                    Workspace.Snapshot.VisibleActiveNotes.Select(note => note.Id),
                    StringComparer.Ordinal) &&
                Workspace.Snapshot.Filter.NoteStatus == NoteStatusFilter.All &&
                !Workspace.Snapshot.Filter.UntaggedOnly &&
                Workspace.Snapshot.Filter.NoteDate is null;
            var constrainedEmptyProvidesAction =
                searchEmptyHasNoFilterClear &&
                noteFilterEmptyStateDistinguished &&
                constrainedEmptyClearRestoresList;
            Workspace.ApplyFilter(originalFilter);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            window.ApplyTheme();
            WindowValidationInput.Pump(window.Dispatcher);
            var usesQuickAddTheme = TextBoxUsesQuickAddTheme(window.FloatingNoteSearch);

            var scenarios = new FloatingNoteSearchValidationScenarios(
                hiddenInCountdowns,
                visibleInNotes,
                expandsAndFocuses,
                filtersRenderedIds,
                collapseKeepsTerm,
                hintReexpands,
                escapeClears,
                emptyState && emptyStateThemed && emptyStateAddWorks,
                emptyDoesNotOverlap,
                clearRestores,
                addThenSearchTab && collapsedOmitsSearchInput,
                searchBeforeFirstCard,
                ctrlFFromCountdowns && ctrlFFromNotes && ctrlFKeepsFocusWhenExpanded,
                usesQuickAddTheme,
                hintNamesDescribeAction,
                longHintTermTrimsWithinSlot,
                noteFilterEmptyStateDistinguished,
                countdownFilterEmptyStateDistinguished,
                searchButtonShowsClosedMagnifier,
                searchRefreshLeavesPlacementUnchanged,
                constrainedEmptyProvidesAction);
            Console.Error.WriteLine("FLOATING_NOTE_SEARCH_SCENARIOS " +
                System.Text.Json.JsonSerializer.Serialize(scenarios));
            return scenarios;
        }
        finally
        {
            if (originalExpanded)
            {
                window.ExpandNoteSearch(false);
            }
            else if (window.FloatingNoteSearch.IsVisible)
            {
                window.ClearNoteSearch();
            }
            window.FloatingNoteText.Text = originalNoteText;
            Workspace.ApplyFilter(originalFilter);
            window.ApplyTheme();
            ShowWorkspace(originalWorkspace);
            if (window.FloatingNoteSearch.IsKeyboardFocusWithin)
            {
                Keyboard.Focus(window.FloatingNotesButton);
            }

            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private bool ProbeSearchButtonShowsClosedMagnifier()
    {
        if (window.FloatingSearchNotes.Visibility != Visibility.Visible)
        {
            return false;
        }

        window.FloatingSearchNotes.ApplyTemplate();
        window.FloatingSearchNotes.UpdateLayout();

        Ellipse? lens = null;
        Line? handle = null;
        if (window.FloatingSearchNotes.Content is Grid icon)
        {
            lens = icon.Children.OfType<Ellipse>().FirstOrDefault();
            handle = icon.Children.OfType<Line>().FirstOrDefault();
        }

        lens ??= VisualDescendants<Ellipse>(window.FloatingSearchNotes).FirstOrDefault();
        handle ??= VisualDescendants<Line>(window.FloatingSearchNotes).FirstOrDefault();
        if (lens is null || handle is null)
        {
            return false;
        }

        var contentWidth = window.FloatingSearchNotes.ActualWidth -
            window.FloatingSearchNotes.Padding.Left -
            window.FloatingSearchNotes.Padding.Right -
            window.FloatingSearchNotes.BorderThickness.Left -
            window.FloatingSearchNotes.BorderThickness.Right;
        var contentHeight = window.FloatingSearchNotes.ActualHeight -
            window.FloatingSearchNotes.Padding.Top -
            window.FloatingSearchNotes.Padding.Bottom -
            window.FloatingSearchNotes.BorderThickness.Top -
            window.FloatingSearchNotes.BorderThickness.Bottom;
        if (contentWidth + 0.5 < 16 || contentHeight + 0.5 < 16)
        {
            return false;
        }

        var lensWidth = lens.ActualWidth > 0 ? lens.ActualWidth : lens.Width;
        var lensHeight = lens.ActualHeight > 0 ? lens.ActualHeight : lens.Height;
        return lensWidth >= 8 &&
            lensHeight >= 8 &&
            Math.Abs(lensWidth - lensHeight) <= 1 &&
            handle.X2 > handle.X1 &&
            handle.Y2 > handle.Y1;
    }

    /// <summary>
    ///     #212：渲染签名稳定刷新探针——tick 签名不变时行/卡实例保留、剩余时间就地更新、
    ///     焦点不因 tick 迁移；数据变化重建后焦点按「记录 ID + 控件角色」恢复并还原滚动；
    ///     隐藏与最小化跳过渲染，恢复可见/正常态立即渲染一次。
    /// </summary>
    private FloatingStableRefreshScenarios ProbeStableRefreshScenarios()
    {
        var originalWorkspace = _workspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var originalPreferences = Workspace.Snapshot.Settings.Preferences;
        var temporaryCountdownIds = new List<string>();
        var temporaryNoteIds = new List<string>();
        using var animationPreference = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            var nowUtc = Workspace.Snapshot.UtcNow;
            var precisionSaved = Workspace.Apply(new SavePreferencesChange(
                "Second",
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd)).Succeeded;
            for (var index = 0; index < 2; index++)
            {
                var name = $"验证悬浮稳定刷新-{index}";
                var result = Workspace.Apply(new SaveCountdownChange(
                    null,
                    name,
                    nowUtc.AddHours(2 + index),
                    Array.Empty<string>()));
                var added = Workspace.Snapshot.Settings.Countdowns
                    .LastOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
                if (!result.Succeeded || added is null)
                {
                    return FloatingStableRefreshScenarios.Failed;
                }

                temporaryCountdownIds.Add(added.Id);
            }

            window.UpdateTime(nowUtc);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownRowsBefore = window.FloatingRows.Children.Cast<FrameworkElement>().ToArray();
            var countdownTextsBefore = window.FloatingCountdownTexts.ToArray();
            var clusterNamesBefore = FloatingCountdownClusterNames();
            var rebuildBeforeTick = window.FloatingRowsRebuildGenerationForValidation;
            window.UpdateTime(nowUtc.AddSeconds(1));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownRowsPreservedAndTextUpdatesInPlace =
                precisionSaved &&
                countdownRowsBefore.Length > 0 &&
                countdownRowsBefore.SequenceEqual(window.FloatingRows.Children.Cast<FrameworkElement>()) &&
                window.FloatingRowsRebuildGenerationForValidation == rebuildBeforeTick &&
                window.FloatingLastRenderWasInPlaceForValidation &&
                !countdownTextsBefore.SequenceEqual(window.FloatingCountdownTexts) &&
                !clusterNamesBefore.SequenceEqual(FloatingCountdownClusterNames());
            var secondsValues = WindowValidationInput.RemainingSecondsValues(window.FloatingRows);
            var countdownSecondsSwitchWithoutAnimation =
                countdownRowsPreservedAndTextUpdatesInPlace &&
                secondsValues.Length >= 2 &&
                secondsValues.All(value => value.Opacity == 1 &&
                    !DependencyPropertyHelper.GetValueSource(value, UIElement.OpacityProperty).IsAnimated);

            ShowWorkspace(WorkspaceKind.Notes);
            var today = Workspace.Snapshot.BeijingNow.Date;
            string? noteB = null;
            foreach (var (suffix, date) in new[]
                     {
                         ("A", today.AddDays(1)),
                         ("B", today.AddDays(2)),
                         ("C", today.AddDays(3))
                     })
            {
                var text = $"验证悬浮稳定刷新便签-{suffix}-{Guid.NewGuid():N}"[..30];
                var result = Workspace.Apply(new SaveNoteChange(
                    null,
                    text,
                    date,
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()));
                var added = Workspace.Snapshot.Settings.Notes
                    .LastOrDefault(item => string.Equals(item.Text, text, StringComparison.Ordinal));
                if (!result.Succeeded || added is null)
                {
                    return FloatingStableRefreshScenarios.Failed;
                }

                temporaryNoteIds.Add(added.Id);
                if (suffix == "B")
                {
                    noteB = added.Id;
                }
            }

            window.UpdateTime(nowUtc);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var noteCardsBefore = window.FloatingRows.Children.Cast<FrameworkElement>().ToArray();
            var completionB = VisualDescendants<CheckBox>(window.FloatingRows).FirstOrDefault(checkBox =>
                string.Equals(checkBox.Tag as string, noteB, StringComparison.Ordinal));
            var triggerB = VisualDescendants<Button>(window.FloatingRows).FirstOrDefault(button =>
                string.Equals(button.Tag as string, noteB, StringComparison.Ordinal));
            if (completionB is null || triggerB is null)
            {
                return FloatingStableRefreshScenarios.Failed;
            }

            Keyboard.Focus(triggerB);
            WindowValidationInput.Pump(window.Dispatcher);
            var focusLandedOnTrigger = ReferenceEquals(Keyboard.FocusedElement, triggerB);
            window.FloatingBodyScroller.ScrollToVerticalOffset(window.FloatingBodyScroller.ScrollableHeight);
            WindowValidationInput.Pump(window.Dispatcher);
            var offsetBeforeTicks = window.FloatingBodyScroller.VerticalOffset;
            for (var tick = 1; tick <= 3; tick++)
            {
                window.UpdateTime(nowUtc.AddMilliseconds(250 * tick));
                WindowValidationInput.Pump(window.Dispatcher);
            }

            window.UpdateLayout();
            var noteBUncompleted = Workspace.Snapshot.Settings.Notes
                .FirstOrDefault(note => string.Equals(note.Id, noteB, StringComparison.Ordinal))
                is { IsCompleted: false };
            var focusStaysOnOverflowTriggerAcrossTicks =
                focusLandedOnTrigger &&
                ReferenceEquals(Keyboard.FocusedElement, triggerB) &&
                noteBUncompleted &&
                Math.Abs(window.FloatingBodyScroller.VerticalOffset - offsetBeforeTicks) <= 0.1;
            var noteCardInstancesPreservedAcrossTicks =
                noteCardsBefore.Length > 0 &&
                noteCardsBefore.SequenceEqual(window.FloatingRows.Children.Cast<FrameworkElement>()) &&
                VisualDescendants<CheckBox>(window.FloatingRows).Any(checkBox =>
                    ReferenceEquals(checkBox, completionB));

            var offsetBeforeRebuild = window.FloatingBodyScroller.VerticalOffset;
            var rebuildGenerationBeforeAdd = window.FloatingRowsRebuildGenerationForValidation;
            var earlierText = $"验证悬浮稳定刷新便签-Z-{Guid.NewGuid():N}"[..30];
            var earlierResult = Workspace.Apply(new SaveNoteChange(
                null,
                earlierText,
                today,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            var earlierNote = Workspace.Snapshot.Settings.Notes
                .LastOrDefault(item => string.Equals(item.Text, earlierText, StringComparison.Ordinal));
            if (earlierNote is not null)
            {
                temporaryNoteIds.Add(earlierNote.Id);
            }

            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var focusedAfterRebuild = Keyboard.FocusedElement;
            var rebuildRestoresFocusAndScrollByRole =
                earlierResult.Succeeded &&
                earlierNote is not null &&
                window.FloatingRowsRebuildGenerationForValidation > rebuildGenerationBeforeAdd &&
                focusedAfterRebuild is Button focusedButton &&
                string.Equals(focusedButton.Tag as string, noteB, StringComparison.Ordinal) &&
                string.Equals(
                    focusedButton.GetValue(FloatingWindow.NoteControlRoleProperty) as string,
                    FloatingWindow.NoteControlRoleOverflow,
                    StringComparison.Ordinal) &&
                !ReferenceEquals(focusedAfterRebuild, completionB) &&
                (offsetBeforeRebuild <= 0 ||
                 Math.Abs(window.FloatingBodyScroller.VerticalOffset - offsetBeforeRebuild) <= 1);

            var passBeforeHide = window.FloatingRowsRenderPassCountForValidation;
            var skippedBeforeHide = window.FloatingRowsSkippedRenderCountForValidation;
            var rebuildBeforeHide = window.FloatingRowsRebuildGenerationForValidation;
            TraceAnchoringForValidation("stable-refresh-before-hide");
            window.Hide();
            WindowValidationInput.Pump(window.Dispatcher);
            TraceAnchoringForValidation("stable-refresh-after-hide");
            window.UpdateTime(nowUtc.AddSeconds(3));
            window.UpdateTime(nowUtc.AddSeconds(4));
            WindowValidationInput.Pump(window.Dispatcher);
            var hiddenText = $"验证悬浮稳定刷新便签-H-{Guid.NewGuid():N}"[..30];
            var hiddenResult = Workspace.Apply(new SaveNoteChange(
                null,
                hiddenText,
                today,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            var hiddenNote = Workspace.Snapshot.Settings.Notes
                .LastOrDefault(item => string.Equals(item.Text, hiddenText, StringComparison.Ordinal));
            if (hiddenNote is not null)
            {
                temporaryNoteIds.Add(hiddenNote.Id);
            }

            WindowValidationInput.Pump(window.Dispatcher);
            var hiddenSkipsRender =
                window.FloatingRowsSkippedRenderCountForValidation > skippedBeforeHide &&
                window.FloatingRowsRenderPassCountForValidation == passBeforeHide &&
                window.FloatingRowsRebuildGenerationForValidation == rebuildBeforeHide &&
                hiddenNote is not null &&
                !GetFloatingRenderedNoteIds().Contains(hiddenNote.Id, StringComparer.Ordinal);
            window.Show();
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            TraceAnchoringForValidation("stable-refresh-after-show");
            var hiddenSkipsRenderUntilVisible =
                hiddenResult.Succeeded &&
                hiddenSkipsRender &&
                window.FloatingRowsRenderPassCountForValidation > passBeforeHide &&
                window.FloatingRowsRebuildGenerationForValidation > rebuildBeforeHide &&
                hiddenNote is not null &&
                GetFloatingRenderedNoteIds().Contains(hiddenNote.Id, StringComparer.Ordinal);

            var passBeforeMinimize = window.FloatingRowsRenderPassCountForValidation;
            var skippedBeforeMinimize = window.FloatingRowsSkippedRenderCountForValidation;
            TraceAnchoringForValidation("stable-refresh-before-minimize");
            window.WindowState = System.Windows.WindowState.Minimized;
            WindowValidationInput.Pump(window.Dispatcher);
            TraceAnchoringForValidation("stable-refresh-after-minimize");
            window.UpdateTime(nowUtc.AddSeconds(5));
            window.UpdateTime(nowUtc.AddSeconds(6));
            WindowValidationInput.Pump(window.Dispatcher);
            var minimizedSkipsRender =
                window.FloatingRowsSkippedRenderCountForValidation > skippedBeforeMinimize &&
                window.FloatingRowsRenderPassCountForValidation == passBeforeMinimize;
            window.WindowState = System.Windows.WindowState.Normal;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            TraceAnchoringForValidation("stable-refresh-after-restore");
            var minimizedSkipsRenderUntilRestored =
                minimizedSkipsRender &&
                window.FloatingRowsRenderPassCountForValidation > passBeforeMinimize;

            return new FloatingStableRefreshScenarios(
                focusStaysOnOverflowTriggerAcrossTicks,
                countdownRowsPreservedAndTextUpdatesInPlace,
                countdownSecondsSwitchWithoutAnimation,
                noteCardInstancesPreservedAcrossTicks,
                rebuildRestoresFocusAndScrollByRole,
                hiddenSkipsRenderUntilVisible,
                minimizedSkipsRenderUntilRestored);
        }
        finally
        {
            if (window.WindowState != System.Windows.WindowState.Normal)
            {
                window.WindowState = System.Windows.WindowState.Normal;
            }

            if (!window.IsVisible)
            {
                window.Show();
            }

            Workspace.ApplyFilter(originalFilter);
            Workspace.Apply(new SavePreferencesChange(
                originalPreferences.DisplayPrecision,
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd));
            foreach (var id in temporaryCountdownIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteCountdownChange(id));
            }

            foreach (var id in temporaryNoteIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteNoteChange(id));
            }

            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private string[] FloatingCountdownClusterNames() =>
        VisualDescendants<Grid>(window.FloatingRows)
            .Where(grid => grid.Tag is string tag &&
                string.Equals(tag, FloatingWindow.RemainingBlocksTag, StringComparison.Ordinal))
            .Select(grid => AutomationProperties.GetName(grid) ?? string.Empty)
            .ToArray();

    /// <summary>
    ///     #117/#359 悬浮窗便签底部命令区与卡片视觉探针：默认收起的“＋ 添加便签”、“设置”打开主窗口、
    ///     “…”菜单编辑/删除、日期印记 pastel 轮换、统一暖白矢量卡底与手写体装饰。
    /// </summary>
    private FloatingBottomCommandScenarios ProbeBottomCommandScenarios(
        Action? afterQuickAddScrolledForValidation = null)
    {
        var originalWorkspace = _workspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var createdNoteIds = new List<string>();
        var createdTagIds = new List<string>();
        var managerWindow = _manager as Window;
        var managerWasVisible = managerWindow is { IsVisible: true };
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownsHideCommandArea =
                window.FloatingNotesCommandArea.Visibility == Visibility.Collapsed &&
                !window.FloatingAddNoteToggle.IsVisible &&
                !window.FloatingSearchNotes.IsVisible &&
                !window.FloatingOpenSettings.IsVisible &&
                !window.FloatingNotesDecoText.IsVisible;

            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var defaultCollapsedInNotes =
                window.FloatingNotesCommandArea.Visibility == Visibility.Visible &&
                window.FloatingAddNoteToggle.IsVisible &&
                window.FloatingOpenSettings.IsVisible &&
                window.FloatingSearchNotes.IsVisible &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingSearchNotes),
                    "搜索便签",
                    StringComparison.Ordinal) &&
                window.FloatingNoteEntry.Visibility == Visibility.Collapsed;
            var settingsGearConcentric = SettingsGearIsConcentric();

            var deco = window.FloatingNotesDecoText;
            var decoLeft = window.FloatingNotesDecoTextLeft;
            // #149/#387：520 暮蓝海岸便签以花瓣饰层替代旧手写尾注，旧手写节点保持隐藏且不可命中/聚焦。
            var handwrittenDecorationLands =
                !deco.IsVisible &&
                !decoLeft.IsVisible &&
                window.DuskPetals.IsVisible &&
                !window.DuskPetals.IsHitTestVisible &&
                !deco.IsHitTestVisible &&
                !decoLeft.IsHitTestVisible &&
                !deco.Focusable &&
                !decoLeft.Focusable &&
                ReferenceEquals(deco.FontFamily, window.FindResource("HandwrittenDecoFontFamily")) &&
                ReferenceEquals(deco.Foreground, window.FindResource("DecoTextSoftBrush")) &&
                ReferenceEquals(decoLeft.FontFamily, window.FindResource("HandwrittenDecoFontFamily")) &&
                ReferenceEquals(decoLeft.Foreground, window.FindResource("DecoTextSoftBrush")) &&
                Math.Abs(deco.FontSize - 13) <= 0.01 &&
                Math.Abs(decoLeft.FontSize - 13) <= 0.01;

            EnsureProbeNotes(createdNoteIds, 3);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var cards = window.FloatingRows.Children.OfType<Border>()
                .Where(card => Math.Abs(card.Width - CalendarIndexNoteCardWidth) <= 0.5)
                .ToList();
            var stampPaletteKeys = new[] { "StampPinkBrush", "StampBlueBrush", "StampGreenBrush" };
            var pastelStampsRotate =
                cards.Count >= 3 &&
                cards.Select((card, index) => (card, index)).All(pair =>
                    BrushMatchesResource(
                        FindNoteCardDateStamp(pair.card)?.Background,
                        window.TryFindResource(stampPaletteKeys[pair.index % stampPaletteKeys.Length])));
            var cardSurfacesUseUnifiedVector =
                cards.Count >= 3 &&
                cards.All(card => card.Opacity == 1 && BrushMatchesResource(
                    card.Background,
                    window.TryFindResource("PearlBrush")));

            var tagResult = Workspace.Apply(new CreateTagChange(
                $"悬浮探针-{Guid.NewGuid():N}"[..17],
                "#F4B6A6"));
            var toggleExpandsWithFilterTags = false;
            var toggleCollapses = false;
            if (tagResult.Succeeded && tagResult.CreatedTag is { } createdTag)
            {
                createdTagIds.Add(createdTag.Id);
                Workspace.ApplyFilter(originalFilter with
                {
                    SelectedTagIds = Array.AsReadOnly(new[] { createdTag.Id })
                });
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
                window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                WindowValidationInput.WaitUntil(window.Dispatcher,
                    () => window.FloatingNoteEntry.IsVisible &&
                          double.IsNaN(window.FloatingNoteEntry.Height) &&
                          !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
                window.UpdateLayout();
                toggleExpandsWithFilterTags =
                    window.FloatingNoteEntry.IsVisible &&
                    window.FloatingNotesCommandBar.Visibility == Visibility.Visible &&
                    window.FloatingSearchNotes.IsVisible &&
                    window.FloatingSearchNotes.IsTabStop &&
                    window.FloatingOpenSettings.IsVisible &&
                    window.FloatingOpenSettings.IsTabStop &&
                    ValidationBounds(window.FloatingNotesCommandScroller).Bottom <= window.ActualHeight + 0.5 &&
                    Math.Abs(
                        ValidationBounds(window.FloatingNotesCommandScroller).Top -
                        ValidationBounds(window.FloatingNoteEntry).Top - 25) <= 0.5 &&
                    window.FloatingTags.SelectedTagIds.SequenceEqual(
                        new[] { createdTag.Id },
                        StringComparer.Ordinal) &&
                    window.FloatingNoteText.IsEnabled &&
                    window.FloatingNoteDate.IsEnabled;
                window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                WindowValidationInput.WaitUntil(window.Dispatcher,
                    () => window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                          !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
                window.UpdateLayout();
                toggleCollapses =
                    window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                    window.FloatingNotesCommandBar.Visibility == Visibility.Visible;
            }

            // #149：快速新增正文占位文与管理窗口一致；空白时可见、输入后隐藏。
            var quickAddPlaceholder = window.FindName("FloatingNoteTextPlaceholder") as TextBlock;
            var quickAddPlaceholderMirrorsManager =
                quickAddPlaceholder is not null &&
                string.Equals(
                    quickAddPlaceholder.Text,
                    "写下要记住的事情吧…",
                    StringComparison.Ordinal) &&
                quickAddPlaceholder.Visibility == Visibility.Visible;
            window.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            window.FloatingNoteText.Text = "占位隐藏探针";
            WindowValidationInput.Pump(window.Dispatcher);
            quickAddPlaceholderMirrorsManager =
                quickAddPlaceholderMirrorsManager &&
                quickAddPlaceholder is not null &&
                quickAddPlaceholder.Visibility == Visibility.Collapsed;
            window.FloatingNoteText.Text = string.Empty;
            WindowValidationInput.Pump(window.Dispatcher);
            // #149：展开态底部切换钮为次级「收起」，表单「添加」是唯一实心粉钮。
            var quickAddToggleSecondaryWhenExpanded =
                window.FloatingNoteEntry.IsVisible &&
                ReferenceEquals(window.FloatingAddNoteToggle.Style, window.FindResource("SecondaryButton")) &&
                string.Equals(window.FloatingAddNoteToggle.Content as string, "收起", StringComparison.Ordinal) &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingAddNoteToggle),
                    "收起快速新增便签表单",
                    StringComparison.Ordinal) &&
                ReferenceEquals(window.FloatingAddNote.Style, window.FindResource("PrimaryButton"));
            window.SetQuickAddExpanded(false);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            quickAddToggleSecondaryWhenExpanded =
                quickAddToggleSecondaryWhenExpanded &&
                ReferenceEquals(window.FloatingAddNoteToggle.Style, window.FindResource("FloatingAccentButton")) &&
                window.FloatingAddNoteToggle.Content is StackPanel &&
                string.Equals(
                    AutomationProperties.GetName(window.FloatingAddNoteToggle),
                    "添加便签",
                    StringComparison.Ordinal);

            window.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            var addText = $"悬浮底部命令探针便签-{Guid.NewGuid():N}";
            window.FloatingNoteText.Text = addText;
            window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var addedNote = Workspace.Snapshot.Settings.Notes.FirstOrDefault(note =>
                string.Equals(note.Text, addText, StringComparison.Ordinal));
            if (addedNote is not null)
            {
                createdNoteIds.Add(addedNote.Id);
            }

            var submitCollapsesAfterSuccess =
                addedNote is not null &&
                window.FloatingNoteEntry.Visibility == Visibility.Collapsed;

            var noteMenuProvidesEdit = false;
            var noteMenuDeleteConfirms = false;
            var noteMenuKeyboardLifecycle = false;
            if (addedNote is not null)
            {
                var trigger = VisualDescendants<Button>(window.FloatingRows).FirstOrDefault(button =>
                    string.Equals(button.Tag as string, addedNote.Id, StringComparison.Ordinal));
                if (trigger is not null)
                {
                    // #149/#319：先走键盘路径——打开聚焦「编辑」，方向键进入「删除」，Esc 关闭并回到触发器。
                    noteMenuKeyboardLifecycle = ProbeNoteOverflowMenuKeyboard(trigger);

                    trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    WindowValidationInput.Pump(window.Dispatcher);
                    var menu = window.FindActiveNoteOverflowMenu();
                    var menuEdit = menu?.Items.OfType<MenuItem>().FirstOrDefault(item =>
                        string.Equals(item.Header as string, "编辑", StringComparison.Ordinal));
                    if (menu is { IsOpen: true } && menuEdit is not null)
                    {
                        menuEdit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        WindowValidationInput.Pump(window.Dispatcher);
                        window.UpdateLayout();
                        if (_manager is MainWindow revealedMain)
                        {
                            var editorText = (TextBox)revealedMain.FindName("NoteText");
                            var cancelEdit = (Button)revealedMain.FindName("CancelNoteEdit");
                            noteMenuProvidesEdit =
                                revealedMain.IsVisible &&
                                string.Equals(
                                    editorText.Text,
                                    addedNote.Text,
                                    StringComparison.Ordinal) &&
                                cancelEdit.Visibility == Visibility.Visible;
                            cancelEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                            WindowValidationInput.Pump(window.Dispatcher);
                        }

                        noteMenuProvidesEdit = noteMenuProvidesEdit && !menu.IsOpen;
                    }

                    noteMenuDeleteConfirms = ProbeNoteOverflowMenuDelete(
                        trigger,
                        addedNote.Id);
                }
            }

            var settingsOpensManagerPreservingWorkspace = false;
            if (managerWindow is not null)
            {
                if (managerWasVisible)
                {
                    managerWindow.Hide();
                    WindowValidationInput.Pump(window.Dispatcher);
                }

                window.FloatingOpenSettings.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                settingsOpensManagerPreservingWorkspace =
                    managerWindow.IsVisible &&
                    managerWindow.WindowState == System.Windows.WindowState.Normal &&
                    _workspace == WorkspaceKind.Notes;
                managerWindow.Hide();
                WindowValidationInput.Pump(window.Dispatcher);
            }

            var collapsedCommandBarBounds = ValidationBounds(window.FloatingNotesCommandBar);
            var collapsedListOffset = window.FloatingBodyScroller.VerticalOffset;
            var expandedQuickAddScrollable = false;
            window.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.FloatingNoteText.Text = new string('敏', 60);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var expandedScrollerBounds = ValidationBounds(window.FloatingNotesCommandScroller);
            if (expandedScrollerBounds.Bottom <= window.ActualHeight + 0.5 &&
                window.FloatingNotesCommandScroller.ScrollableHeight > 0.5)
            {
                window.FloatingNotesCommandScroller.ScrollToBottom();
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
                afterQuickAddScrolledForValidation?.Invoke();
                var commandAreaBottom = ValidationBounds(window.FloatingNotesCommandArea).Bottom;
                var scrolledBarBounds = ValidationBounds(window.FloatingNotesCommandBar);
                var commandBarReachableAtBottom =
                    window.FloatingNotesCommandScroller.VerticalOffset >=
                        window.FloatingNotesCommandScroller.ScrollableHeight - 0.5 &&
                    commandAreaBottom <= window.ActualHeight + 0.5 &&
                    scrolledBarBounds.Bottom <= commandAreaBottom + 0.5 &&
                    scrolledBarBounds.Bottom >= commandAreaBottom - 8 &&
                    ValidationBounds(window.FloatingAddNote).Bottom <= commandAreaBottom + 0.5;

                window.FloatingNotesCommandScroller.ScrollToHome();
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
                var noteTextTop = ValidationBounds(window.FloatingNoteText).Top;
                var fieldsTopAfterHome = ValidationBounds(
                    (FrameworkElement)window.FindName("FloatingNoteFields")).Top;
                var entryTopAfterHome = ValidationBounds(window.FloatingNoteEntry).Top;
                var entryRestoredToTop =
                    window.FloatingNotesCommandScroller.VerticalOffset <= 0.5 &&
                    Math.Abs(expandedScrollerBounds.Top - entryTopAfterHome - 25) <= 0.5 &&
                    Math.Abs(fieldsTopAfterHome - expandedScrollerBounds.Top) <= 0.5 &&
                    noteTextTop >= fieldsTopAfterHome - 0.5 &&
                    noteTextTop <= fieldsTopAfterHome + 6;

                window.SetQuickAddExpanded(false);
                window.FloatingNoteText.Text = string.Empty;
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
                var restoredBarBounds = ValidationBounds(window.FloatingNotesCommandBar);
                expandedQuickAddScrollable =
                    commandBarReachableAtBottom &&
                    entryRestoredToTop &&
                    Math.Abs(restoredBarBounds.X - collapsedCommandBarBounds.X) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Y - collapsedCommandBarBounds.Y) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Width - collapsedCommandBarBounds.Width) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Height - collapsedCommandBarBounds.Height) <= 0.5 &&
                    Math.Abs(window.FloatingBodyScroller.VerticalOffset - collapsedListOffset) <= 0.5 &&
                    window.FloatingNotesCommandScroller.VerticalOffset <= 0.5;
            }
            else
            {
                window.SetQuickAddExpanded(false);
                window.FloatingNoteText.Text = string.Empty;
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateLayout();
            }

            var quickAddReopensAtTop = ProbeQuickAddReopensAtTop(createdNoteIds);

            return new FloatingBottomCommandScenarios(
                defaultCollapsedInNotes,
                countdownsHideCommandArea,
                toggleExpandsWithFilterTags,
                toggleCollapses,
                submitCollapsesAfterSuccess,
                expandedQuickAddScrollable,
                settingsOpensManagerPreservingWorkspace,
                noteMenuProvidesEdit,
                noteMenuDeleteConfirms,
                pastelStampsRotate,
                cardSurfacesUseUnifiedVector,
                handwrittenDecorationLands,
                quickAddPlaceholderMirrorsManager,
                quickAddToggleSecondaryWhenExpanded,
                noteMenuKeyboardLifecycle,
                settingsGearConcentric,
                quickAddReopensAtTop);
        }
        finally
        {
            // 任何异常路径都先复位命令区请求偏移，再收起并清理后续状态；否则 _quickAddExpanded
            // 仍为 true 时，下一次展开不会触发产品 opening 回顶，旧偏移会直接复现。
            window.FloatingNotesCommandScroller.ScrollToHome();
            window.SetQuickAddExpanded(false);
            window.FloatingNoteText.Text = string.Empty;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            foreach (var id in createdNoteIds)
            {
                Workspace.Apply(new DeleteNoteChange(id));
            }

            Workspace.ApplyFilter(originalFilter);
            foreach (var id in createdTagIds)
            {
                Workspace.Apply(new DeleteTagChange(id));
            }

            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            if (managerWindow is not null && managerWasVisible)
            {
                managerWindow.Show();
                managerWindow.Activate();
                WindowValidationInput.Pump(window.Dispatcher);
            }
        }
    }

    // CODING_STANDARDS「验证探针收尾复原它改过的窗口状态」：不仅走正常收起路径，还在真实共享探针
    // 滚到底后注入异常。外层 finally 必须先回顶再收起；随后再次展开长正文仍须从表单顶部开始。
    private bool ProbeQuickAddExceptionCleanupReopensAtTop()
    {
        var originalWorkspace = _workspace;
        var expected = new InvalidOperationException("快速新增共享探针异常收尾回归");
        var observedExpectedException = false;
        try
        {
            try
            {
                _ = ProbeBottomCommandScenarios(afterQuickAddScrolledForValidation: () => throw expected);
            }
            catch (InvalidOperationException exception) when (ReferenceEquals(exception, expected))
            {
                observedExpectedException = true;
            }

            var collapsedAfterException =
                window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                window.FloatingNotesCommandScroller.VerticalOffset <= 0.5;

            ShowWorkspace(WorkspaceKind.Notes);
            window.SetQuickAddExpanded(true);
            window.FloatingNoteText.Text = new string('敏', 60);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var reopensAtTop =
                observedExpectedException &&
                window.FloatingNoteEntry.IsVisible &&
                window.FloatingNotesCommandScroller.ScrollableHeight > 0.5 &&
                window.FloatingNotesCommandScroller.VerticalOffset <= 0.5 &&
                Math.Abs(
                    ValidationBounds(window.FloatingNotesCommandScroller).Top -
                    ValidationBounds(window.FloatingNoteEntry).Top - 25) <= 0.5;
            return collapsedAfterException && reopensAtTop;
        }
        finally
        {
            window.FloatingNotesCommandScroller.ScrollToHome();
            window.SetQuickAddExpanded(false);
            window.FloatingNoteText.Text = string.Empty;
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    // 用户在展开的快速新增表单里滚动后收起（点「收起」或提交成功），再点「＋ 添加便签」，表单顶部要贴着命令区顶部。
    // 命令区 FloatingNotesCommandScroller 收起后显示的偏移归零，请求偏移却还记着，不复位就回到旧位置。两条收起路径
    // 各走一遍；再展开后填入长正文，内容一定超出限高，偏移没复位时看得出来。
    private bool ProbeQuickAddReopensAtTop(List<string> createdNoteIds)
    {
        var longText = new string('敏', 60);
        try
        {
            var reopensAfterToggle = QuickAddReopensAtTopAfter(
                longText,
                longText,
                () => window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            var submitText = $"快速新增复位探针-{Guid.NewGuid():N}{longText}";
            var reopensAfterSubmit = QuickAddReopensAtTopAfter(
                submitText,
                longText,
                () => window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            var submitted = Workspace.Snapshot.Settings.Notes.FirstOrDefault(note =>
                string.Equals(note.Text, submitText, StringComparison.Ordinal));
            if (submitted is not null)
            {
                createdNoteIds.Add(submitted.Id);
            }

            return reopensAfterToggle && reopensAfterSubmit && submitted is not null;
        }
        finally
        {
            window.FloatingNotesCommandScroller.ScrollToHome();
            window.SetQuickAddExpanded(false);
            window.FloatingNoteText.Text = string.Empty;
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    // 从收起态点开表单、填入正文并把命令区滚到底，执行收起动作，再点开并填入长正文，最后点「收起」回到收起态。
    private bool QuickAddReopensAtTopAfter(string textBeforeCollapse, string textAfterReopen, Action collapse)
    {
        window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        WindowValidationInput.WaitUntil(window.Dispatcher,
            () => window.FloatingNoteEntry.IsVisible &&
                  double.IsNaN(window.FloatingNoteEntry.Height) &&
                  !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
        window.FloatingNoteText.Text = textBeforeCollapse;
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        window.FloatingNotesCommandScroller.ScrollToBottom();
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var scrolledDown =
            window.FloatingNoteEntry.IsVisible &&
            window.FloatingNotesCommandScroller.VerticalOffset > 0.5;

        collapse();
        WindowValidationInput.Pump(window.Dispatcher);
        WindowValidationInput.WaitUntil(window.Dispatcher,
            () => window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                  !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
        window.UpdateLayout();
        var collapsed = window.FloatingNoteEntry.Visibility == Visibility.Collapsed;

        window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        WindowValidationInput.WaitUntil(window.Dispatcher,
            () => window.FloatingNoteEntry.IsVisible &&
                  double.IsNaN(window.FloatingNoteEntry.Height) &&
                  !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
        window.FloatingNoteText.Text = textAfterReopen;
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var reopenedAtTop =
            window.FloatingNoteEntry.IsVisible &&
            window.FloatingNotesCommandScroller.ScrollableHeight > 0.5 &&
            window.FloatingNotesCommandScroller.VerticalOffset <= 0.5 &&
            Math.Abs(
                ValidationBounds(window.FloatingNotesCommandScroller).Top -
                ValidationBounds(window.FloatingNoteEntry).Top - 25) <= 0.5;

        window.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.FloatingNoteText.Text = string.Empty;
        WindowValidationInput.Pump(window.Dispatcher);
        WindowValidationInput.WaitUntil(window.Dispatcher,
            () => window.FloatingNoteEntry.Visibility == Visibility.Collapsed &&
                  !window.FloatingNoteEntry.HasAnimatedProperties, 1000);
        window.UpdateLayout();
        return scrolledDown && collapsed && reopenedAtTop;
    }

    // 「设置」按钮图标：15x15 框内齿轮外轮廓的几何中心、孔的中心与框中心三者重合。容差 0.5 DIP：
    // 容得下设备像素取整，抓得住外轮廓曾比孔高 1.5 DIP 的偏移。
    private bool SettingsGearIsConcentric()
    {
        if (window.FloatingOpenSettings.Content is not StackPanel { Children.Count: > 0 } content ||
            content.Children[0] is not Grid { ActualWidth: > 0 } icon ||
            icon.Children.OfType<System.Windows.Shapes.Path>().FirstOrDefault() is not { Data: { } outline } outlinePath ||
            icon.Children.OfType<Ellipse>().FirstOrDefault() is not { } hole)
        {
            return false;
        }

        var bounds = outline.Bounds;
        var outlineCenter = outlinePath.TranslatePoint(
            new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), icon);
        var holeCenter = hole.TranslatePoint(new Point(hole.ActualWidth / 2, hole.ActualHeight / 2), icon);
        var boxCenter = new Point(icon.ActualWidth / 2, icon.ActualHeight / 2);
        return (outlineCenter - holeCenter).Length <= 0.5 && (outlineCenter - boxCenter).Length <= 0.5;
    }

    // 键盘焦点只画一套（DESIGN.md §4 常驻焦点环）：倒计时工作区沿 Tab 走完悬浮窗一圈；便签工作区展开快速新增后
    // 再走一圈，然后从键盘打开一条便签的「…」菜单和快速新增的标签选择器，各在弹层里走一圈。代码新建的行内控件
    // 与弹层按钮都在内。
    private FloatingKeyboardFocusScenarios ProbeKeyboardFocusScenarios()
    {
        var originalWorkspace = _workspace;
        var createdNoteIds = new List<string>();
        string? createdTagId = null;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var countdownsFailures = WindowValidationInput.KeyboardFocusFailuresInWindow(window);

            ShowWorkspace(WorkspaceKind.Notes);
            EnsureProbeNotes(createdNoteIds, 1);
            // 标签选择器弹层要有标签才有勾选框。
            if (Workspace.Snapshot.Settings.Tags.Count == 0 &&
                Workspace.Apply(new CreateTagChange($"焦点探针-{Guid.NewGuid():N}"[..17], "#F4B6A6")) is
                    { Succeeded: true, CreatedTag: { } createdTag })
            {
                createdTagId = createdTag.Id;
            }

            window.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var notesFailures = WindowValidationInput.KeyboardFocusFailuresInWindow(window);

            IReadOnlyList<string> overflowMenuFailures = ["没有便签「…」触发按钮"];
            var trigger = VisualDescendants<Button>(window.FloatingRows).FirstOrDefault(button =>
                Equals(button.GetValue(FloatingWindow.NoteControlRoleProperty), FloatingWindow.NoteControlRoleOverflow));
            if (trigger is not null)
            {
                overflowMenuFailures = ProbeOverflowContextMenuKeyboardFocus(trigger);
            }

            var tagSelectorFailures = OpenFromKeyboardAndTraverse(
                window.FloatingTags.PopupTrigger,
                window.FloatingTags.Popup,
                "标签选择器");
            return new FloatingKeyboardFocusScenarios(
                countdownsFailures, notesFailures, overflowMenuFailures, tagSelectorFailures);
        }
        finally
        {
            // Tab 走过展开的表单会把命令区滚下去；ScrollViewer 收起后仍记着这个请求偏移，下次展开回到原处、
            // 表单顶部卷出视口，所以先滚回顶部再收起，不把滚动状态留给后面的探针。
            window.FloatingNotesCommandScroller.ScrollToHome();
            window.SetQuickAddExpanded(false);
            foreach (var id in createdNoteIds)
            {
                Workspace.Apply(new DeleteNoteChange(id));
            }

            if (createdTagId is not null)
            {
                Workspace.Apply(new DeleteTagChange(createdTagId));
            }

            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }

        IReadOnlyList<string> ProbeOverflowContextMenuKeyboardFocus(Button opener)
        {
            var failures = new List<string>();
            IDisposable? menuInput = null;
            try
            {
                window.CloseNoteOverflowMenu(immediate: true);
                window.Activate();
                Keyboard.Focus(opener);
                WindowValidationInput.Pump(window.Dispatcher);
                WindowValidationInput.RaiseKey(opener, Key.Enter);
                WindowValidationInput.Pump(window.Dispatcher);
                if (window.FindActiveNoteOverflowMenu() is not { IsOpen: true } menu)
                {
                    return ["「…」菜单没有从键盘打开"];
                }

                var items = menu.Items.OfType<MenuItem>().ToArray();
                if (items.Length != 2)
                {
                    return ["「…」菜单项数量不是 2"];
                }

                menuInput = WindowValidationInput.AcquireContextMenuInputForValidation(menu);
                if (!items[0].IsKeyboardFocused)
                {
                    Keyboard.Focus(menu);
                    WindowValidationInput.Pump(window.Dispatcher);
                    WindowValidationInput.RaiseKey(menu, Key.Down);
                    WindowValidationInput.Pump(window.Dispatcher);
                }

                var expectedText = (Application.Current.FindResource("MainActionTextBrush") as SolidColorBrush)?.Color;
                for (var index = 0; index < items.Length; index++)
                {
                    var item = items[index];
                    if (index > 0)
                    {
                        WindowValidationInput.RaiseKey(items[index - 1], Key.Down);
                        WindowValidationInput.Pump(window.Dispatcher);
                    }

                    if (!item.IsKeyboardFocused || !item.IsHighlighted)
                    {
                        failures.Add($"「{item.Header}」未获得原生菜单键盘高亮");
                    }

                    if (item.FocusVisualStyle is not null)
                    {
                        failures.Add($"「{item.Header}」挂了默认系统 FocusVisualStyle");
                    }

                    var system = ApplicationTheme.HighContrastEnabled;
                    var danger = index == items.Length - 1;
                    var expectedItemHighlight = (Application.Current.FindResource(system ? "MainActionBrush" :
                        danger ? "DuskDangerBrush" : "LavenderMistBrush") as SolidColorBrush)?.Color;
                    var text = system || danger ? expectedText : ((SolidColorBrush)Application.Current.FindResource("DuskInkBrush")).Color;
                    if ((item.Background as SolidColorBrush)?.Color != expectedItemHighlight ||
                        (item.Foreground as SolidColorBrush)?.Color != text ||
                        (!system && !ApplicationTheme.MeetsContrast(item.Background, item.Foreground, 4.5)))
                    {
                        failures.Add($"「{item.Header}」键盘高亮未匹配便签菜单前景、底色或文字对比度");
                    }
                }

                WindowValidationInput.RaiseKey(items[^1], Key.Escape);
                WindowValidationInput.Pump(window.Dispatcher);
                if (menu.IsOpen || !KeyboardFocusPolicy.KeyboardFocusDrawnOnce(opener))
                {
                    failures.Add("Esc 关闭「…」菜单后未恢复触发器单层焦点环");
                }

                return failures;
            }
            finally
            {
                window.CloseNoteOverflowMenu(immediate: true);
                menuInput?.Dispose();
                WindowValidationInput.Pump(window.Dispatcher);
            }
        }

        IReadOnlyList<string> OpenFromKeyboardAndTraverse(Button opener, Popup popup, string name)
        {
            try
            {
                Keyboard.Focus(opener);
                WindowValidationInput.Pump(window.Dispatcher);
                opener.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var focusEntered = WindowValidationInput.WaitUntil(window.Dispatcher, () =>
                    popup is { IsOpen: true, Child: { } root } &&
                    Keyboard.FocusedElement is Visual focused &&
                    root.IsAncestorOf(focused));
                return focusEntered && Keyboard.FocusedElement is UIElement first
                    ? WindowValidationInput.KeyboardFocusFailuresAlongTabCycle(first)
                    : [$"{name}没有从键盘打开并接住焦点"];
            }
            finally
            {
                WindowValidationInput.ClosePopupForCleanup(popup);
            }
        }
    }

    /// <summary>“…”菜单删除：确认弹层取消则保留便签，确认则删除；弹层经 Dispatcher 队列驱动。</summary>
    private bool ProbeNoteOverflowMenuDelete(Button trigger, string noteId)
    {
        bool OpenMenuAndDriveDialog(Func<ConfirmationDialog?, bool> drive)
        {
            if (window.FindActiveNoteOverflowMenu() is not { IsOpen: true })
            {
                trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
            }

            if (window.FindActiveNoteOverflowMenu() is not { IsOpen: true } menu)
            {
                return false;
            }

            ConfirmationDialog? dialog = null;
            ValidationExercises.QueueConfirmationDialogAction(window, visibleDialog =>
            {
                dialog = visibleDialog;
                return drive(dialog);
            });
            var menuDelete = menu.Items.OfType<MenuItem>().FirstOrDefault(item =>
                string.Equals(item.Header as string, "删除", StringComparison.Ordinal));
            menuDelete?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            return dialog is not null;
        }

        var cancelled = OpenMenuAndDriveDialog(dialog =>
        {
            return WindowValidationInput.InvokeButton(dialog!.CancelButton);
        });
        var noteStillExistsAfterCancel = Workspace.Snapshot.Settings.Notes.Any(note =>
            string.Equals(note.Id, noteId, StringComparison.Ordinal));
        var confirmed = OpenMenuAndDriveDialog(dialog =>
        {
            return WindowValidationInput.InvokeButton(dialog!.ConfirmButton);
        });
        var deleted = cancelled &&
            noteStillExistsAfterCancel &&
            confirmed &&
            !Workspace.Snapshot.Settings.Notes.Any(note =>
                string.Equals(note.Id, noteId, StringComparison.Ordinal));
        // #214：就地撤销是瞬时状态，布局探针继续测量收起后的命令区。
        window.DismissDeleteUndoForValidation();
        return deleted;
    }

    /// <summary>
    ///     #149/#319：悬浮便签 `…` 原生菜单键盘生命周期——打开聚焦首项「编辑」，方向键进入「删除」，
    ///     Esc 立即关闭并把焦点还给触发按钮。
    /// </summary>
    private bool ProbeNoteOverflowMenuKeyboard(Button trigger)
    {
        IDisposable? menuInput = null;
        try
        {
            window.CloseNoteOverflowMenu(immediate: true);
            Window.GetWindow(trigger)?.Activate();
            Keyboard.Focus(trigger);
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.RaiseKey(trigger, Key.Enter);
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.Pump(window.Dispatcher);
            if (window.FindActiveNoteOverflowMenu() is not { IsOpen: true } menu)
            {
                return false;
            }

            var items = menu.Items.OfType<MenuItem>().ToArray();
            if (items.Length != 2)
            {
                return false;
            }

            var menuEdit = items[0];
            var menuDelete = items[1];
            menuInput = WindowValidationInput.AcquireContextMenuInputForValidation(menu);
            if (!menuEdit.IsKeyboardFocused)
            {
                Keyboard.Focus(menu);
                WindowValidationInput.Pump(window.Dispatcher);
                WindowValidationInput.RaiseKey(menu, Key.Down);
                WindowValidationInput.Pump(window.Dispatcher);
            }

            var openedWithFocusOnEdit =
                menu.IsOpen &&
                ReferenceEquals(Keyboard.FocusedElement, menuEdit);
            WindowValidationInput.RaiseKey(menuEdit, Key.Down);
            WindowValidationInput.Pump(window.Dispatcher);
            var arrowReachesDelete = ReferenceEquals(Keyboard.FocusedElement, menuDelete);
            WindowValidationInput.RaiseKey(menuDelete, Key.Escape);
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.Pump(window.Dispatcher);
            var closedBackToTrigger =
                !menu.IsOpen &&
                (trigger.IsKeyboardFocusWithin ||
                 ReferenceEquals(FocusManager.GetFocusedElement(window), trigger));
            return openedWithFocusOnEdit && arrowReachesDelete && closedBackToTrigger;
        }
        finally
        {
            window.CloseNoteOverflowMenu(immediate: true);
            menuInput?.Dispose();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private void EnsureProbeNotes(List<string> createdIds, int minimumVisible)
    {
        while (Workspace.Snapshot.VisibleActiveNotes.Count < minimumVisible)
        {
            var result = Workspace.Apply(new SaveNoteChange(
                null,
                $"悬浮底部命令探针-{Guid.NewGuid():N}",
                Workspace.Snapshot.BeijingNow.Date,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            if (!result.Succeeded)
            {
                return;
            }

            var note = Workspace.Snapshot.Settings.Notes.LastOrDefault(candidate =>
                candidate.Text.StartsWith("悬浮底部命令探针-", StringComparison.Ordinal));
            if (note is null)
            {
                return;
            }

            createdIds.Add(note.Id);
        }
    }

    internal static Border? FindNoteCardDateStamp(Border card) =>
        VisualDescendants<Border>(card).FirstOrDefault(FloatingWindow.IsNoteCardDateStamp);

    private static bool BrushMatchesResource(Brush? actual, object? expected) =>
        ReferenceEquals(actual, expected) ||
        (actual is SolidColorBrush actualBrush &&
         expected is SolidColorBrush expectedBrush &&
         actualBrush.Color == expectedBrush.Color);

    private Rect ValidationBounds(FrameworkElement element) =>
        element.TransformToAncestor(window).TransformBounds(
            new Rect(new Point(0, 0), element.RenderSize));

    private IReadOnlyList<string> GetFloatingRenderedNoteIds() =>
        VisualDescendants<CheckBox>(window.FloatingRows)
            .Where(checkBox => checkBox.Tag is string)
            .Select(checkBox => (string)checkBox.Tag)
            .ToArray();

    private static WindowValidationTextFit MeasureValidationButtonText(ContentControl button)
    {
        var text = button.Content?.ToString() ?? string.Empty;
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch),
            button.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(button).PixelsPerDip);
        var available = Math.Max(
            0,
            button.ActualWidth -
            button.Padding.Left -
            button.Padding.Right -
            button.BorderThickness.Left -
            button.BorderThickness.Right);
        return new WindowValidationTextFit(available >= formatted.Width, available, formatted.Width);
    }

    private static WindowValidationTextFit MeasureValidationTitleText(
        TextBlock textBlock,
        FrameworkElement visibleAncestor)
    {
        var dpi = VisualTreeHelper.GetDpi(textBlock);
        var formatted = FormatValidationText(textBlock, dpi);
        var origin = textBlock.TranslatePoint(new Point(0, 0), visibleAncestor);
        var visibleBounds = Rect.Intersect(
            new Rect(origin, textBlock.RenderSize),
            new Rect(new Point(0, 0), visibleAncestor.RenderSize));
        var available = visibleBounds.IsEmpty ? 0 : visibleBounds.Width;
        var required =
            formatted.WidthIncludingTrailingWhitespace +
            Math.Max(0, formatted.OverhangTrailing) +
            (2 / dpi.DpiScaleX);
        return new WindowValidationTextFit(available >= required, available, required);
    }

    private static WindowValidationTextFit MeasureValidationTitleTextHeight(TextBlock textBlock)
    {
        var dpi = VisualTreeHelper.GetDpi(textBlock);
        var formatted = FormatValidationText(textBlock, dpi);
        var available = Math.Max(0, textBlock.ActualHeight);
        var required =
            formatted.Height +
            Math.Max(0, formatted.OverhangAfter) +
            (4 / dpi.DpiScaleY);
        return new WindowValidationTextFit(available >= required, available, required);
    }

    private static FormattedText FormatValidationText(TextBlock textBlock, DpiScale dpi) =>
        new(
            textBlock.Text,
            CultureInfo.CurrentCulture,
            textBlock.FlowDirection,
            new Typeface(
                textBlock.FontFamily,
                textBlock.FontStyle,
                textBlock.FontWeight,
                textBlock.FontStretch),
            textBlock.FontSize,
            Brushes.Black,
            dpi.PixelsPerDip);

    private FloatingUiPolishScenarios ProbeUiPolishScenarios()
    {
        var originalWorkspace = _workspace;
        var originalText = window.FloatingNoteText.Text;
        var originalDate = window.FloatingNoteDate.SelectedDate;
        double originalNotesScrollOffset;
        if (originalWorkspace == WorkspaceKind.Notes)
        {
            originalNotesScrollOffset = window.FloatingBodyScroller.VerticalOffset;
        }
        else
        {
            ShowWorkspace(WorkspaceKind.Notes);
            originalNotesScrollOffset = window.FloatingBodyScroller.VerticalOffset;
            ShowWorkspace(originalWorkspace);
        }
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            // 字段错误需在真实可见表单中聚焦来源控件，展开快速新增表单后验证。
            window.SetQuickAddExpanded(true);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            var datePickerKeyboardLifecycleWorks =
                WindowValidationInput.ExerciseDatePicker(window.FloatingNoteDate);

            window.FloatingNoteText.Text = string.Empty;
            window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var textErrorAtSource =
                window.FloatingNoteTextError.Visibility == Visibility.Visible &&
                window.FloatingNoteText.IsKeyboardFocusWithin &&
                string.Equals(
                    window.FloatingNoteMessage.Text,
                    window.FloatingNoteTextError.Text,
                    StringComparison.Ordinal) &&
                ValidationErrorIsAccessible(window.FloatingNoteTextError, window.FloatingNoteText);
            window.FloatingNoteText.Text = "验证字段错误恢复";
            WindowValidationInput.Pump(window.Dispatcher);
            var textErrorCleared =
                window.FloatingNoteTextError.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.FloatingNoteMessage.Text) &&
                ValidationErrorIsCleared(window.FloatingNoteTextError, window.FloatingNoteText);

            window.FloatingNoteDate.SelectedDate = null;
            window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var dateErrorAtSource =
                window.FloatingNoteDateError.Visibility == Visibility.Visible &&
                window.FloatingNoteDate.IsKeyboardFocusWithin &&
                string.Equals(
                    window.FloatingNoteMessage.Text,
                    window.FloatingNoteDateError.Text,
                    StringComparison.Ordinal) &&
                ValidationErrorIsAccessible(window.FloatingNoteDateError, window.FloatingNoteDate);
            window.FloatingNoteDate.SelectedDate = Workspace.Snapshot.BeijingNow.Date;
            WindowValidationInput.Pump(window.Dispatcher);
            var dateErrorCleared =
                window.FloatingNoteDateError.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.FloatingNoteMessage.Text) &&
                ValidationErrorIsCleared(window.FloatingNoteDateError, window.FloatingNoteDate);

            return new FloatingUiPolishScenarios(
                datePickerKeyboardLifecycleWorks,
                textErrorAtSource && dateErrorAtSource,
                textErrorCleared && dateErrorCleared);
        }
        finally
        {
            window.SetQuickAddExpanded(false);
            window.FloatingNoteText.Text = originalText;
            window.FloatingBodyScroller.ScrollToVerticalOffset(originalNotesScrollOffset);
            WindowValidationInput.Pump(window.Dispatcher);
            ShowWorkspace(originalWorkspace);
            window.FloatingNoteDate.SelectedDate = originalDate;
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private static bool ValidationErrorIsAccessible(TextBlock field, Control source) =>
        !string.IsNullOrWhiteSpace(field.Text) &&
        string.Equals(AutomationProperties.GetName(field), field.Text, StringComparison.Ordinal) &&
        string.Equals(AutomationProperties.GetHelpText(field), field.Text, StringComparison.Ordinal) &&
        string.Equals(AutomationProperties.GetHelpText(source), field.Text, StringComparison.Ordinal) &&
        AutomationProperties.GetLiveSetting(field) == AutomationLiveSetting.Polite;

    private static bool ValidationErrorIsCleared(TextBlock field, Control source) =>
        string.IsNullOrEmpty(AutomationProperties.GetName(field)) &&
        string.IsNullOrEmpty(AutomationProperties.GetHelpText(field)) &&
        string.IsNullOrEmpty(AutomationProperties.GetHelpText(source));
    private static readonly string[] QuickAddThemeCheckNames =
    [
        "TextBox",
        "DatePicker",
        "DatePickerPopup",
        "ComboBox",
        "ComboBoxPopup",
        "TagSelector",
        "TagSelectorPopup",
        "CheckBox",
        "ScrollViewer",
        "ScrollBar"
    ];

    internal static IReadOnlyList<string> RequiredQuickAddThemeChecks => QuickAddThemeCheckNames;

    internal FloatingQuickAddPaletteBindingValidation ProbeQuickAddPaletteBindings() =>
        window.ProbeQuickAddPaletteBindings();

    private FloatingDragInteractionExerciseResult RunDragInteractionExercise()
    {
        var originalWorkspace = _workspace;
        var originalLeft = window.Left;
        var originalTop = window.Top;
        var originalDragState = window.DragProbe.Capture();
        var nativeDragRequestsBefore = originalDragState.NativeWindowDragRequestCount;
        var nativeDragCompletionsBefore = originalDragState.NativeWindowDragCompletionCount;
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            window.UpdateLayout();

            var workArea = MonitorWorkAreaResolver.ResolveForWindow(window).WorkAreaDip;
            var minimumLeft = workArea.Left + 12;
            var maximumLeft = Math.Max(minimumLeft, workArea.Right - window.ActualWidth - 12);
            var minimumTop = workArea.Top + 12;
            var maximumTop = Math.Max(minimumTop, workArea.Bottom - window.ActualHeight - 12);
            window.DragProbe.MarkManualPlacement();
            window.Left = workArea.Right + 24;
            window.Top = workArea.Bottom + 24;

            var backgroundGesture = WindowScenarioAccess.CreateMouseLeftButtonDownGesture();
            window.TaskWrap.RaiseEvent(backgroundGesture);
            var backgroundRequestsNativeWindowDrag =
                window.DragProbe.Capture().NativeWindowDragRequestCount == nativeDragRequestsBefore + 1;
            var pointerGesture = WindowScenarioAccess.CreateMouseLeftButtonDownGesture();
            window.FloatingDragHandle.RaiseEvent(pointerGesture);
            var titleRequestsNativeWindowDrag =
                window.DragProbe.Capture().NativeWindowDragRequestCount == nativeDragRequestsBefore + 2;
            var syntheticGestureDoesNotClaimPhysicalCompletion =
                window.DragProbe.Capture().NativeWindowDragCompletionCount == nativeDragCompletionsBefore;
            var dragAttemptClampsToWorkArea =
                window.Left >= minimumLeft - 0.5 &&
                window.Left <= maximumLeft + 0.5 &&
                window.Top >= minimumTop - 0.5 &&
                window.Top <= maximumTop + 0.5;

            var interactiveControls = new UIElement[]
            {
                window.FloatingCountdownsButton,
                window.FloatingNotesButton,
                window.MinimizeToTrayButton,
                window.OpenManagerButton,
                window.CloseFloatingButton,
                window.FloatingBodyScroller,
                window.FloatingAddNoteToggle,
                window.FloatingSearchNotes,
                window.FloatingOpenSettings,
                window.FloatingNoteText,
                window.FloatingNoteDate,
                window.FloatingManageReminderRules,
                window.FloatingTags,
                window.FloatingAddNote
            };
            foreach (var control in interactiveControls)
            {
                control.RaiseEvent(WindowScenarioAccess.CreateMouseLeftButtonDownGesture());
            }

            return new FloatingDragInteractionExerciseResult(
                window.TaskWrap.Background is not null &&
                ReferenceEquals(window.TaskWrap.InputHitTest(new Point(260, 20)), window.TaskWrap) &&
                backgroundGesture.Handled &&
                backgroundRequestsNativeWindowDrag,
                window.FloatingDragHandle.IsHitTestVisible &&
                window.FloatingDragHandle.Background is not null &&
                window.FloatingDragHandle.Cursor == Cursors.SizeAll &&
                pointerGesture.Handled,
                titleRequestsNativeWindowDrag,
                syntheticGestureDoesNotClaimPhysicalCompletion,
                dragAttemptClampsToWorkArea,
                window.DragProbe.Capture().NativeWindowDragRequestCount == nativeDragRequestsBefore + 2,
                interactiveControls.All(control => !IsVisualDescendantOf(control, window.FloatingDragHandle)));
        }
        finally
        {
            window.DragProbe.Restore(originalDragState, originalLeft, originalTop);

            ShowWorkspace(originalWorkspace);
        }
    }

    private FloatingManualPlacementExerciseResult RunManualPlacementExercise()
    {
        var originalDragState = window.DragProbe.Capture();
        var originalLeft = window.Left;
        var originalTop = window.Top;
        var workArea = MonitorWorkAreaResolver.ResolveForWindow(window).WorkAreaDip;
        var minimumLeft = workArea.Left + 12;
        var maximumLeft = Math.Max(minimumLeft, workArea.Right - window.ActualWidth - 12);
        var minimumTop = workArea.Top + 12;
        var maximumTop = Math.Max(minimumTop, workArea.Bottom - window.ActualHeight - 12);
        var manualLeft = maximumLeft > minimumLeft
            ? minimumLeft + Math.Min(24, maximumLeft - minimumLeft)
            : minimumLeft;
        var manualTop = maximumTop > minimumTop
            ? minimumTop + Math.Min(24, maximumTop - minimumTop)
            : minimumTop;

        try
        {
            window.Left = manualLeft;
            window.Top = manualTop;
            window.UpdateTime(Workspace.Snapshot.UtcNow);

            var manualPositionPersists =
                window.DragProbe.Capture().HasManualPlacement &&
                Math.Abs(window.Left - manualLeft) <= 0.5 &&
                Math.Abs(window.Top - manualTop) <= 0.5;

            window.Left = workArea.Right + 24;
            window.Top = workArea.Bottom + 24;
            var displacedLeft = window.Left;
            var displacedTop = window.Top;
            window.UpdateTime(Workspace.Snapshot.UtcNow);
            var refreshLeavesManualDisplacement =
                Math.Abs(window.Left - displacedLeft) <= 0.5 &&
                Math.Abs(window.Top - displacedTop) <= 0.5;

            window.Reanchor();

            var remainsWithinWorkArea =
                window.Left >= minimumLeft - 0.5 &&
                window.Left <= maximumLeft + 0.5 &&
                window.Top >= minimumTop - 0.5 &&
                window.Top <= maximumTop + 0.5;

            return new FloatingManualPlacementExerciseResult(
                manualPositionPersists && refreshLeavesManualDisplacement && remainsWithinWorkArea);
        }
        finally
        {
            window.DragProbe.Restore(originalDragState, originalLeft, originalTop);
        }
    }

    private bool RunCrossDayReminderAddExercise()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        window.SetQuickAddExpanded(true);
        var initial = Workspace.Snapshot;
        var countBefore = initial.Settings.Notes.Count;
        var noteDate = initial.BeijingNow.AddDays(2).Date;
        var firstDueDay = initial.BeijingNow.AddDays(3);
        var firstDue = new DateTimeOffset(
            firstDueDay.Year,
            firstDueDay.Month,
            firstDueDay.Day,
            10,
            15,
            0,
            firstDueDay.Offset);
        window.FloatingNoteText.Text = "验证快速跨天提醒";
        window.FloatingNoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetFloatingReminderRules(window, new ReminderRule[]
        {
            new FixedIntervalReminderRule(
                Guid.NewGuid().ToString("N"),
                firstDue.ToUniversalTime(),
                new ReminderInterval(30))
        });
        window.SetQuickAddExpanded(true);
        window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var afterAdd = Workspace.Snapshot.Settings;
        var added = afterAdd.Notes.LastOrDefault(note => note.Text == "验证快速跨天提醒");
        return
            added is not null &&
            afterAdd.Notes.Count == countBefore + 1 &&
            added.Date == noteDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) &&
            added.ReminderRules.SingleOrDefault() is FixedIntervalReminderRule addedRepeating &&
            addedRepeating.Interval.Minutes == 30 &&
            addedRepeating.FirstDueUtc == firstDue.ToUniversalTime();
    }

    private ReminderModeClickResult RunReminderModeClickExercises()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        window.SetQuickAddExpanded(true);
        var initial = Workspace.Snapshot;
        var noteDate = initial.BeijingNow.AddDays(2).Date;
        var onceDue = initial.BeijingNow.AddDays(3);
        onceDue = new DateTimeOffset(
            onceDue.Year,
            onceDue.Month,
            onceDue.Day,
            10,
            10,
            0,
            onceDue.Offset);
        var repeatDue = onceDue.AddDays(1).AddMinutes(20);

        window.FloatingNoteText.Text = "验证悬浮窗不提醒";
        window.FloatingNoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetFloatingReminderRules(window, Array.Empty<ReminderRule>());
        window.SetQuickAddExpanded(true);
        window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var noReminderWorks = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证悬浮窗不提醒")?.ReminderRules.Count == 0;

        window.FloatingNoteText.Text = "验证悬浮窗仅一次";
        window.FloatingNoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetFloatingReminderRules(window, new ReminderRule[]
        {
            new AbsoluteOnceReminderRule(
                Guid.NewGuid().ToString("N"),
                onceDue.ToUniversalTime())
        });
        window.SetQuickAddExpanded(true);
        window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var onceNote = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证悬浮窗仅一次");
        var onceWorks = onceNote?.ReminderRules.SingleOrDefault() is AbsoluteOnceReminderRule once &&
            once.ScheduledUtc == onceDue.ToUniversalTime() &&
            !Workspace.Snapshot.Settings.ReminderStates.ContainsKey(once.Id);

        window.FloatingNoteText.Text = "验证悬浮窗重复提醒";
        window.FloatingNoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetFloatingReminderRules(window, new ReminderRule[]
        {
            new FixedIntervalReminderRule(
                Guid.NewGuid().ToString("N"),
                repeatDue.ToUniversalTime(),
                new ReminderInterval(30))
        });
        window.SetQuickAddExpanded(true);
        window.FloatingAddNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var repeatWorks = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证悬浮窗重复提醒")?.ReminderRules.SingleOrDefault() is FixedIntervalReminderRule repeating &&
            repeating.FirstDueUtc == repeatDue.ToUniversalTime() &&
            repeating.Interval.Minutes == 30;

        return new ReminderModeClickResult(noReminderWorks, onceWorks, repeatWorks);
    }

    internal bool InitialCountdownSelectionSurvivesRefresh()
    {
        window.ApplyTheme();
        window.UpdateLayout();
        var survives = window.FloatingCountdownsButton.IsChecked == true &&
            window.FloatingNotesButton.IsChecked == false &&
            window.HeaderControlHasAccessibleContrast(window.FloatingCountdownsButton) &&
            window.HeaderControlHasAccessibleContrast(window.FloatingNotesButton);
        if (!survives)
        {
            var before = new[] { ReadHeaderState(window.FloatingCountdownsButton), ReadHeaderState(window.FloatingNotesButton) };
            var reachedSelectedColor = WindowValidationInput.WaitUntil(window.Dispatcher, () =>
                window.FloatingCountdownsButton.Template?.FindName("Surface", window.FloatingCountdownsButton) is Border surface &&
                surface.Background is SolidColorBrush background &&
                window.FindResource("PinkAccentStrongBrush") is SolidColorBrush target &&
                background.Color == target.Color);
            var after = new[] { ReadHeaderState(window.FloatingCountdownsButton), ReadHeaderState(window.FloatingNotesButton) };
            Console.Error.WriteLine("FLOATING_SELECTION_DIAGNOSTIC " +
                System.Text.Json.JsonSerializer.Serialize(new { before, reachedSelectedColor, after }));
        }

        return survives;

        object ReadHeaderState(ToggleButton button)
        {
            var surface = button.Template?.FindName("Surface", button) as Border;
            return new
            {
                button.Name,
                button.IsChecked,
                Background = surface?.Background?.ToString(),
                Foreground = button.Foreground?.ToString(),
                ContrastPasses = window.HeaderControlHasAccessibleContrast(button)
            };
        }
    }


    private FloatingThemeExerciseResult RunDayThemeExercise()
    {
        var snapshot = Workspace.Snapshot;
        window.ApplyTheme();
        window.UpdateTime(snapshot.UtcNow);
        window.UpdateLayout();
        var activeTheme = FloatingThemePalette.Daylight;
        var panelColor = window.ThemeColor(activeTheme.PanelBrushKey).ToString();
        var plushGlowColor = window.PlushGlowColor();
        var mascotPresentationMode = window.MascotPresentationMode();
        var textContrast = window.HasAccessibleThemeTextContrast;
        var surfacesFollowActiveTheme = window.SurfacesFollowActiveTheme();
        var plushSceneFollowsActiveTheme = window.PlushSceneFollowsActiveTheme();
        return new FloatingThemeExerciseResult(
            new[] { "Day" },
            new[] { panelColor },
            new[] { plushGlowColor },
            new[] { mascotPresentationMode },
            string.Equals(mascotPresentationMode, "DayRaster", StringComparison.Ordinal),
            textContrast,
            surfacesFollowActiveTheme,
            plushSceneFollowsActiveTheme);
    }

}
