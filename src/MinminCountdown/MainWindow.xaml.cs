using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using WpfEllipse = System.Windows.Shapes.Ellipse;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

public sealed partial class MainWindow : Window, IManagerWorkspaceHost
{
    private readonly HashSet<string> _selectedNoteIds = new(StringComparer.OrdinalIgnoreCase);
    private string? _noteSelectionAnchor;
    private bool _clearNoteSelectionPointerInitiated;
    private bool _displayedCompletedNotes;
    private bool _committingNoteBatch;
    private bool _committingMainUndo;
    private bool _committingResetCountdownOrder;
    private bool _committingDelete;
    private bool _committingNoteCompletion;
    private CheckBox? _keyboardCompletionCheckBox;

    private Border[] VisibleNoteSelectionRows() =>
        _noteSourceRows.Values.OfType<Border>().Where(row =>
        {
            if (!row.IsVisible || row.Tag is not string id) return false;
            var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item => item.Id == id);
            if (note is null) return false;
            if (id == _reminderSourceNoteId) return true;
            return note.IsCompleted == _displayedCompletedNotes &&
                !_collapsedNoteDateSections.Contains((note.IsCompleted, note.Date));
        }).ToArray();

    private void UpdateNoteSelection(bool animateBanner = false)
    {
        var visible = VisibleNoteSelectionRows().Select(row => (string)row.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _selectedNoteIds.IntersectWith(visible);
        if (_noteSelectionAnchor is not null && !visible.Contains(_noteSelectionAnchor)) _noteSelectionAnchor = null;
        var cardPadding = (double)FindResource("SpacingCardPadding");
        var highContrast = ApplicationTheme.HighContrastEnabled;
        foreach (var row in _noteSourceRows.Values.OfType<Border>())
        {
            var selected = _selectedNoteIds.Contains((string)row.Tag);
            var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item => item.Id == (string)row.Tag);
            if (note is null) continue;
            var selectionCard = (NoteSelectionCard)row;
            var isReminderSource = string.Equals(note.Id, _reminderSourceNoteId, StringComparison.OrdinalIgnoreCase);
            var emphasized = selected || isReminderSource;
            selectionCard.IsSelected = selected;
            // #391：多选采用 2 DIP 暮紫轮廓并同步内缩 1 DIP Padding，保持卡内几何 0 DIP 漂移；提醒来源保持 ActiveBrush。
            row.BorderThickness = new Thickness(emphasized ? 2 : 1);
            row.Padding = new Thickness(emphasized ? cardPadding - 1 : cardPadding);
            row.SetResourceReference(Border.BorderBrushProperty, isReminderSource
                ? "ActiveBrush" : selected ? "PeachRailBrush" : selectionCard.BoundaryResource);
            row.SetResourceReference(Border.BackgroundProperty, selected ? "PeachTintBrush" : selectionCard.SurfaceResource);
            SetNotePaperSheenVisibility(row, visible: !emphasized && !highContrast);
            UiAccessibility.Name(row, isReminderSource ? $"当前提醒来源便签：{note.Text}；{(selected ? "已选择" : "未选择")}" :
                $"{(selected ? "已选择" : "未选择")}便签：{note.Text}");
        }
        HeightRevealMotion.SetExpanded(
            NoteBatchActionsBanner,
            _selectedNoteIds.Count > 0,
            immediate: !animateBanner);
        CompleteSelectedNotesButton.IsEnabled = _selectedNoteIds.Count > 0 && CompletedNotesSegment.IsChecked != true;
        UiAccessibility.Announce(SelectedNotesCount, $"已选择 {_selectedNoteIds.Count} 条");
    }

    private static void SetNotePaperSheenVisibility(Border row, bool visible)
    {
        if (row.Child is Grid layout)
        {
            foreach (var child in layout.Children)
            {
                if (child is Border border && string.Equals(border.Uid, "NotePaperSheen", StringComparison.Ordinal))
                {
                    border.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                    break;
                }
            }
        }
    }

    private void SyncNotePaperSheens()
    {
        var highContrast = ApplicationTheme.HighContrastEnabled;
        foreach (var row in _noteSourceRows.Values.OfType<Border>())
        {
            var emphasized = row.BorderThickness.Left >= 1.5;
            SetNotePaperSheenVisibility(row, visible: !emphasized && !highContrast);
        }
    }

    private void SelectNoteRow(Border row, ModifierKeys modifiers, bool animateBanner = false)
    {
        if (_reminderSourceNoteId is not null)
        {
            _reminderSourceNoteId = null;
            _reminderSourceNoteWasCompleted = false;
        }

        var id = (string)row.Tag;
        var rows = VisibleNoteSelectionRows();
        if (modifiers.HasFlag(ModifierKeys.Shift) && _noteSelectionAnchor is not null)
        {
            var anchor = Array.FindIndex(rows, item => (string)item.Tag == _noteSelectionAnchor);
            var target = Array.IndexOf(rows, row);
            if (anchor < 0 || target < 0) return;
            if (!modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Clear();
            for (var index = Math.Min(anchor, target); index <= Math.Max(anchor, target); index++)
                _selectedNoteIds.Add((string)rows[index].Tag);
        }
        else
        {
            if (!modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Clear();
            if (!_selectedNoteIds.Add(id) && modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Remove(id);
            _noteSelectionAnchor = id;
        }
        UpdateNoteSelection(animateBanner);
    }

    private void AttachNoteSelection(Border row, NoteRecord note)
    {
        row.Uid = "SelectableNoteRow"; row.Tag = note.Id; row.Focusable = true;
        row.FocusVisualStyle = (Style)FindResource("MainKeyboardFocusVisual");
        row.ToolTip = "单击选择；Ctrl+单击切换选择；Shift+单击连续选择。键盘使用 Ctrl+空格、Shift+方向键。";
        KeyboardNavigation.SetIsTabStop(row, true);
        row.PreviewMouseLeftButtonDown += (_, args) =>
        {
            var source = args.OriginalSource as DependencyObject;
            while (source is not null && source != row)
            {
                if (source is ButtonBase or TextBoxBase) return;
                source = (source is Visual ? VisualTreeHelper.GetParent(source) : null)
                    ?? LogicalTreeHelper.GetParent(source);
            }
            row.Focus(); SelectNoteRow(row, Keyboard.Modifiers, animateBanner: true); args.Handled = true;
        };
        row.GotKeyboardFocus += (_, _) => UpdateNoteSelection();
        row.LostKeyboardFocus += (_, _) => UpdateNoteSelection();
        row.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || !row.IsKeyboardFocused || !MainShortcutScopeIsSafe) return;
            var modifiers = MainShortcutInput.ResolveModifiers(args);
            if (args.Key == Key.Space)
            {
                args.Handled = true;
                if (!args.IsRepeat) SelectNoteRow(row, modifiers);
            }
            else if (args.Key is Key.Down or Key.Up)
            {
                var rows = VisibleNoteSelectionRows();
                if (rows.Length == 0) return;
                var index = Math.Clamp(Array.IndexOf(rows, row) + (args.Key == Key.Down ? 1 : -1), 0, rows.Length - 1);
                if (modifiers.HasFlag(ModifierKeys.Shift) && _noteSelectionAnchor is null) _noteSelectionAnchor = note.Id;
                if (modifiers != ModifierKeys.Control) SelectNoteRow(rows[index], modifiers);
                rows[index].Focus(); rows[index].BringIntoView(); args.Handled = true;
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                if (!args.IsRepeat) OnClearSelectedNotes(this, new RoutedEventArgs());
            }
        };
    }

    private void OnClearSelectedNotes(object sender, RoutedEventArgs args)
    {
        var animateBanner = ReferenceEquals(sender, ClearSelectedNotesButton) && _clearNoteSelectionPointerInitiated;
        _clearNoteSelectionPointerInitiated = false;
        var hadBannerFocus = NoteBatchActionsBanner.IsKeyboardFocusWithin;
        var restoreTargetId = _noteSelectionAnchor;
        _selectedNoteIds.Clear();
        _noteSelectionAnchor = null;
        UpdateNoteSelection(animateBanner);
        if (hadBannerFocus)
        {
            var rows = VisibleNoteSelectionRows();
            var target = rows.FirstOrDefault(row =>
                    restoreTargetId is not null &&
                    string.Equals(row.Tag as string, restoreTargetId, StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault()
                ?? (UIElement)NotesListRegion;
            if (target.IsVisible && target.IsEnabled)
            {
                target.Focus();
                Keyboard.Focus(target);
            }
        }
    }

    private void OnCompleteSelectedNotes(object sender, RoutedEventArgs args)
    {
        if (_committingNoteBatch || _displayedCompletedNotes) return;
        var ids = _selectedNoteIds.ToArray();
        if (ids.Length == 0) return;
        _committingNoteBatch = true;
        try
        {
            var result = _desktopWorkspace.ApplyWithUndo(new SetNotesCompletionChange(ids, true), WorkspaceUndoSurface.Main);
            if (!result.Succeeded) { SetMessage(StatusText, $"完成失败：{result.Error}", true); return; }
            OnClearSelectedNotes(this, args);
            MainStatusUndoButton.Focus();
        }
        finally
        {
            _committingNoteBatch = false;
        }
    }

    private void OnDeleteSelectedNotes(object sender, RoutedEventArgs args)
    {
        if (_committingNoteBatch) return;
        var ids = _selectedNoteIds.ToArray();
        if (ids.Length == 0) return;
        var focus = Keyboard.FocusedElement;
        _committingNoteBatch = true;
        try
        {
            if (new ConfirmationDialog(this, "删除所选便签", $"确定删除所选 {ids.Length} 条便签吗？{DeleteConfirmationCopy.UndoWindowNotice}。").ShowDialog() != true)
            {
                if (focus is UIElement { IsVisible: true, IsEnabled: true } element) Keyboard.Focus(element);
                return;
            }
            var result = _desktopWorkspace.ApplyWithUndo(new DeleteNotesChange(ids), WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(StatusText, $"删除失败：{result.Error}", true);
                if (focus is UIElement { IsVisible: true, IsEnabled: true } element) Keyboard.Focus(element);
                return;
            }
            OnClearSelectedNotes(this, args);
            MainStatusUndoButton.Focus();
        }
        finally
        {
            _committingNoteBatch = false;
        }
    }

    // 列宽让四格次项在 10 DIP 间距下、四格主项在紧凑 4 DIP 间距下都留出余量（DESIGN.md §8）。
    private const double CountdownRemainingColumnWidth = 228;
    private const double CountdownRemainingLeftMargin = 12;
    // #211：首选尺寸（现为 864×1000，办公室 1920×1080@100% 一屏放下）而非钉死尺寸；窗口随所在显示器工作区收缩，
    // 业务内容滚动而不缩放（DESIGN.md §8）。最小尺寸由 XAML MinWidth/MinHeight 钉住。
    internal const double PreferredWidth = 864;
    internal const double PreferredHeight = 1000;
    // #211：工作区安全边距（每边），对齐悬浮窗 12 DIP 边距惯例。
    private const double WorkAreaSafetyMargin = 12;
    // #198: the remaining time is the primary visual anchor.  These are real
    // DIP values now that the main window no longer scales a design canvas.
    private const double CountdownRemainingBaseFontSize = 20;
    private const double CountdownRemainingMinimumFontSize = 13;
    // #197：分格单位字收敛到字号阶梯的 caption 档，不随列宽缩小。
    private const double CountdownRemainingUnitFontSize = 13;
    internal const string NoteCardReminderSummaryAutomationId = "MainNoteCardReminderSummary";
    // #153/#197/#227：便签正文显式取管理窗 caption 13px（#237 由 body 降一档），按悬浮窗 §10「13/18」同一比例取 18 的显式行高，
    // #391：便签正文优先使用 16 DIP 主阅读字号（行高 23），明显大于 13 DIP 提醒摘要（行高 18）与标签，
    // 首行与 34 DIP 行内编辑/删除及 28 DIP 完成勾选槽共用同一中线（17 DIP）。
    private const double NoteCardBodyFontSize = 16;
    private const double NoteCardBodyLineHeight = 23;
    private const double NoteCardDetailLineHeight = 18;
    // #153：标签芯片单行不折字，集合由 WrapPanel 先折行；超长芯片按此上限省略并以 ToolTip 提供全文。
    internal const double TagChipMaxWidth = 148;
    // #247/#389/#391：行内编辑与删除为 64×34（AlignRowCommands）；便签卡首行带按 34 DIP 对齐中线。
    private const double RowActionMinHeight = 34;
    // #152/#208：便签完成勾选的真实 DIP 命中槽，与 MainNoteCompletionCheck 模板 Surface 同为 28×28。
    private const double NoteCompletionHitSlot = 28;
    // #249：便签卡标签在正文与提醒摘要下方 6 DIP 处起排，折行后的芯片行之间留 4 DIP。
    private const double NoteCardTagTopGap = 6;
    private const double NoteCardTagRowGap = 4;
    // #302：便签搜索连续输入合并时长；Enter 可随时立即应用。
    private static readonly TimeSpan NoteSearchDebounceInterval = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan StatusSuccessHoldDuration = TimeSpan.FromSeconds(3);

    private readonly DispatcherTimer _statusSuccessHoldTimer;
    private AnimationClock? _statusSuccessFadeClock;
    private bool _statusSuccessActive;
    private bool _statusErrorActive;
    private bool _statusPointerInside;
    private bool _statusSuccessHoldFinished;

    private static readonly (string BrushKey, string Name)[] DefaultTagColorPalette =
    [
        ("TagBrush", "暖白色"),
        ("TagPalettePeachBrush", "蜜桃色"),
        ("TagPaletteNoteYellowBrush", "便签黄色"),
        ("TagPaletteCoralBrush", "珊瑚色")
    ];

    private static readonly string[] DefaultTagColorBrushKeys =
        DefaultTagColorPalette.Select(static item => item.BrushKey).ToArray();

    internal static IReadOnlyList<string> DefaultTagColors =>
        DefaultTagColorBrushKeys.Select(ApplicationTheme.DayHexFor).ToArray();

    private static string DescribeTagColorName(string? hex)
    {
        var effective = string.IsNullOrWhiteSpace(hex)
            ? ApplicationTheme.DayHexFor("TagBrush")
            : hex.Trim();
        foreach (var (brushKey, name) in DefaultTagColorPalette)
        {
            if (TagColorsEqual(effective, ApplicationTheme.DayHexFor(brushKey)))
            {
                return name;
            }
        }

        return effective;
    }

    private static bool TagColorsEqual(string? leftHex, string? rightHex)
    {
        if (string.IsNullOrWhiteSpace(leftHex) || string.IsNullOrWhiteSpace(rightHex))
        {
            return false;
        }

        try
        {
            var left = (Color)ColorConverter.ConvertFromString(leftHex.Trim());
            var right = (Color)ColorConverter.ConvertFromString(rightHex.Trim());
            return left == right;
        }
        catch (FormatException)
        {
            return string.Equals(leftHex.Trim(), rightHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly HolidayCalendar _calendar;
    private readonly DiagnosticLogger _logger;
    private readonly Dictionary<string, CheckBox> _noteCompletionBoxes =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FrameworkElement> _countdownSourceRows =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBlock> _countdownRemainingTexts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WrapPanel> _countdownTagChips =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _countdownActiveStates =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _countdownSourceFocusTargets =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _countdownSourceDeleteTargets =
        new(StringComparer.OrdinalIgnoreCase);
    private Border? _countdownHeroBadge;
    private readonly Dictionary<string, FrameworkElement> _noteSourceRows =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _noteSourceFocusTargets =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBlock> _noteReminderSummaryTexts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action<DateTimeOffset>> _noteDateRefreshers = new();
    private readonly HashSet<(bool IsCompleted, string? Date)> _collapsedNoteDateSections = new();
    private readonly SegmentIndicator _workspaceTabIndicator;
    private readonly SegmentIndicator _notesSegmentIndicator;
    private readonly DispatcherTimer _noteSearchDebounceTimer;
    private WorkspaceKind _workspace = WorkspaceKind.Countdowns;
    private MainCoast? _coast;
    private string? _editingCountdownId;
    private string? _editingNoteId;
    private bool _completedSegmentSelected;
    private bool _settingDefaultDate;
    private bool _noteDateDirty;
    private bool _settingsDraftDirty;
    private bool _loadingPreferences;
    private bool _syncingNoteSearch;
    private bool _syncingNoteDateFilter;
    private bool _needsRefresh;
    private bool _loadingCountdownEditor;
    private bool _countdownEditorExpanded;
    private bool _savingCountdown;
    private long _lastCountdownCommitTick;
    private string? _editingCountdownOriginalName;
    private bool IsCountdownEditorInline => ReferenceEquals(CountdownEditorSurface.Parent, CountdownRows);
    private const long NoteDoubleCommitWindowMs = 300;
    private bool _loadingNoteEditor;
    private bool _savingNote;
    private long _lastNoteCommitTick;
    private string? _editingNoteOriginalPreview;
    private UIElement? _lastNotesFocus;
    private UIElement? _focusBeforeHide;
    private bool _wasHidden;
    private bool IsNoteEditorInline =>
        NoteEditorCard.Parent is Panel parent && !ReferenceEquals(parent, NotesWorkspaceBody);
    // #211：用户经真实拖动/缩放（WM_EXITSIZEMOVE）调整过的几何在本次运行内保留，不持久化。
    private bool _hasUserWindowPlacement;
    private DwmWindowChromeResult _dwmWindowChromeResult = DwmWindowChromeResult.NotAttempted;
    private readonly IDwmWindowChromeHost? _dwmChromeHost;
    private CountdownReminderMode _countdownReminderMode = CountdownReminderMode.None;
    private IReadOnlyList<ReminderRule> _countdownReminderRules = Array.Empty<ReminderRule>();
    private IReadOnlyList<ReminderRule> _noteReminderRules = Array.Empty<ReminderRule>();
    private long _lastRenderedNoteMinuteUtc = -1;
    private long _lastRenderedNowSecond = long.MinValue;
    private DateTime _lastRenderedCalendarDate = DateTime.MinValue;
    private DesktopWorkspaceSnapshot? _lastRenderedCountdownSnapshot;
    private CountdownSettings? _renderedCountdownStructureSettings;
    private string? _noteTimeRenderSignature;
    private string? _renderedNoteRevealId;
    private string? _reminderSourceCountdownId;
    private string? _reminderSourceNoteId;
    private bool _reminderSourceNoteWasCompleted;
    private bool _openingReminderSource;
    private DesktopWorkspaceFilter _lastRenderedFilter = DesktopWorkspaceFilter.Empty;
    private string? _countdownRenderSignature;
    private string? _countdownTagRenderSignature;
    private string? _tagPickersRenderSignature;
    private string? _filterTagsRenderSignature;
    private string? _tagManagerRenderSignature;
    private readonly List<TagManagerRowState> _tagManagerRowStates = [];
    private readonly List<Action> _tagSelectorSummaryDetachers = [];
    private bool _syncingMainTagSelectorSummary;
    private bool _committingTagRename;
    private bool _restoringTagRenameFocus;
    private bool _suppressTagRenameOnClose;
    private bool _deletingTagInProgress;
    private string? _pendingDeleteTagId;
    private string _newTagErrorMessage = string.Empty;
    private string? _lastSyncedFilterNoteSearch;
    private NoteCompletionExit? _noteCompletionExit;
    private readonly CountdownDragReorderController _countdownDragController;
    private bool _pendingCountdownRebuildAfterDrag;

    internal bool CountdownRowsWereRebuiltForValidation { get; private set; }
    internal long CountdownRowRebuildGenerationForValidation { get; private set; }
    // #240：剩余时间分格按现有排版与适配算法（重新）构建的累计次数；跳过与就地更新都不计入。
    internal long CountdownRemainingBlocksBuildCountForValidation { get; private set; }

    // #248：空态的文案与动作。首次无数据给说明与填写引导（只聚焦表单），筛选无结果只给重置；
    // 每页的添加入口只有表单里的实心主行动。
    internal sealed record EmptyStatePresentation(string Message, string? Hint, bool ShowGuide, bool ShowReset);

    internal static EmptyStatePresentation CountdownEmptyStatePresentation(bool hasSavedCountdowns) =>
        hasSavedCountdowns
            ? new("没有符合当前筛选条件的倒计时。", null, ShowGuide: false, ShowReset: true)
            : new("还没有倒计时", CountdownEmptyStateHint, ShowGuide: true, ShowReset: false);

    internal const string CountdownEmptyStateHint = "把重要的时刻记下来，从一个目标开始吧。";

    // 便签多一种「当前分段无内容」：分段里一条已保存的便签都没有时，筛选重置也找不回来，
    // 所以说明记录在另一分段，不说成筛选无结果、也不给重置。
    internal static EmptyStatePresentation NoteEmptyStatePresentation(
        bool hasSavedNotes,
        bool segmentHasSavedNotes,
        bool completedSegment) =>
        !hasSavedNotes
            ? new("还没有便签", NoteEmptyStateHint, ShowGuide: true, ShowReset: false)
            : segmentHasSavedNotes
                ? new("没有符合当前筛选条件的便签。", null, ShowGuide: false, ShowReset: true)
                : completedSegment
                    ? new("还没有已完成的便签", "完成的便签会出现在这里。", ShowGuide: false, ShowReset: false)
                    : new("没有未完成的便签", "便签都已完成，可以在「已完成」里查看。", ShowGuide: false, ShowReset: false);

    internal const string NoteEmptyStateHint = "先写下一件想记住的事。";

    internal bool CountdownRemainingLayoutMatches
    {
        get
        {
            if (_countdownRemainingTexts.Count == 0)
            {
                return true;
            }

            return _countdownRemainingTexts.All(pair =>
                pair.Value.TextWrapping == TextWrapping.NoWrap &&
                pair.Value.TextTrimming == TextTrimming.None &&
                pair.Value.TextAlignment == TextAlignment.Right &&
                pair.Value.HorizontalAlignment == HorizontalAlignment.Stretch &&
                pair.Value.Typography.NumeralAlignment == FontNumeralAlignment.Tabular &&
                pair.Value.Parent is Grid grid &&
                grid.ColumnDefinitions.Count >= 2 &&
                Math.Abs(grid.ColumnDefinitions[1].Width.Value - 300) <= 0.01);
        }
    }

    internal IReadOnlyDictionary<string, TextBlock> CountdownRemainingTextsForValidation =>
        _countdownRemainingTexts;

    internal bool MainNoteCompletionStyleIsScoped
    {
        get
        {
            var mainBox = _noteCompletionBoxes.Values.FirstOrDefault();
            var global = Application.Current.TryFindResource(typeof(CheckBox)) as Style;
            return mainBox is null ||
                (mainBox.Style is not null &&
                 !ReferenceEquals(mainBox.Style, global) &&
                 Math.Abs(mainBox.ActualWidth - 30) <= 1);
        }
    }

    internal MainWindow(
        DesktopWorkspace desktopWorkspace,
        HolidayCalendar calendar,
        DiagnosticLogger logger,
        string assetRoot,
        IDwmWindowChromeHost? dwmChromeHost = null)
    {
        _desktopWorkspace = desktopWorkspace;
        _calendar = calendar;
        _logger = logger;
        _dwmChromeHost = dwmChromeHost;
        InitializeComponent();
        ApplyCoastPalette();
        OverlaySurfaceMaterial.Apply(FilterPopup);
        OverlaySurfaceMaterial.Apply(TagManagerPopup);
        OverlaySurfaceMaterial.Apply(PreferencesPopup);
        _workspaceTabIndicator = new SegmentIndicator(
            MainWorkspaceTabHost,
            MainWorkspaceTabIndicatorLayer,
            MainWorkspaceTabIndicator);
        _notesSegmentIndicator = new SegmentIndicator(
            NotesSegmentHost,
            NotesSegmentIndicatorLayer,
            NotesSegmentIndicator);
        // 两段都监听：激活段自身 Width 会变化，非激活兄弟变宽也会推动激活段 X。
        ActiveNotesSegment.SizeChanged += (_, _) => _notesSegmentIndicator.SynchronizeWithCurrentTarget();
        CompletedNotesSegment.SizeChanged += (_, _) => _notesSegmentIndicator.SynchronizeWithCurrentTarget();
        _noteSearchDebounceTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = NoteSearchDebounceInterval
        };
        _noteSearchDebounceTimer.Tick += (_, _) => ApplyNoteSearchInput();
        _statusSuccessHoldTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = StatusSuccessHoldDuration
        };
        _statusSuccessHoldTimer.Tick += OnStatusSuccessHoldElapsed;
        PopupFocusLifecycle.Attach(FilterPopup, FilterButton, FilterInitialFocusTarget);
        PopupFocusLifecycle.Attach(TagManagerPopup, TagManagerButton, () => NewTagInput, DiscardPendingTagManagerEdits);
        PopupFocusLifecycle.Attach(PreferencesPopup, PreferencesButton, () => DisplayPrecision);
        PopupFocusLifecycle.ClipToCanvas(FilterPopup, MainWindowScrollHost, MainCommandBarZone);
        PopupFocusLifecycle.ClipToCanvas(TagManagerPopup, MainWindowScrollHost, MainCommandBarZone);
        PopupFocusLifecycle.ClipToCanvas(PreferencesPopup, MainWindowScrollHost, MainCommandBarZone);
        PopupFocusLifecycle.ClipToCanvas(NoteTags.Popup, MainLayoutSurface);
        PopupFocusLifecycle.ClipToCanvas(CountdownTags.Popup, MainLayoutSurface);
        LoadCharacterAssets(assetRoot);
        ConfigureControls();
        _ = new ScrollContextHint(CountdownListRegion, presenter => ScrollContextHint.RowSpan(presenter, CountdownRows));
        _ = new ScrollContextHint(NotesListRegion, NoteListContentSpan);
        _countdownDragController = new CountdownDragReorderController(
            this,
            CountdownListRegion,
            CountdownRows,
            CanStartCountdownDragReorder,
            CommitCountdownDragReorder,
            OnCountdownDragReorderEnded);
        WireEvents();
        SizeChanged += (_, _) => UpdateCountdownListHeight();
        DpiChanged += (_, _) => UpdateCountdownListHeight();
        MainWindowScrollHost.SizeChanged += (_, _) => UpdateScrollAxes();
        CountdownEditorSurface.SizeChanged += (_, _) => UpdateCountdownListHeight();
        NoteEditorCard.SizeChanged += (_, _) => UpdateCountdownListHeight();
        NoteInlineEditingBanner.SizeChanged += (_, _) => UpdateCountdownListHeight();
        PreviewKeyDown += OnPreviewKeyDown;
        _desktopWorkspace.StateChanged += OnWorkspaceStateChanged;
        ResetCountdownEditor();
        ResetNoteEditor();
        LoadPreferences();
        ShowWorkspace(WorkspaceKind.Countdowns);
        RefreshAll();
        WindowWorkAreaGeometry.TrackChanges(this, ApplyWorkAreaGeometry,
            () => _hasUserWindowPlacement = true);
        SourceInitialized += (_, _) =>
        {
            _dwmWindowChromeResult = DwmWindowChrome.ApplyMainWindow(this, _logger, _dwmChromeHost);
        };
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is true)
            {
                RefreshBeforeShow();
                ApplyWorkAreaGeometry();
                // 隐藏期间选定的工作区在揭示首帧直接对齐，不恢复不可见时遗留的过渡。
                UpdateWorkspaceTabIndicator(immediate: true);
                UpdateTime(ChinaStandardTime.ToBeijingTime(_desktopWorkspace.Snapshot.UtcNow));
                if (_wasHidden)
                {
                    _wasHidden = false;
                    RestoreFocusAfterWindowRestore();
                }
            }
            else if (args.NewValue is false)
            {
                _wasHidden = true;
                _focusBeforeHide = Keyboard.FocusedElement is UIElement focused && IsAncestorOf(focused)
                    ? focused
                    : null;
                if (_noteSearchDebounceTimer.IsEnabled)
                {
                    ApplyNoteSearchInput();
                }
            }
        };
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized && IsVisible)
            {
                UpdateTime(ChinaStandardTime.ToBeijingTime(_desktopWorkspace.Snapshot.UtcNow));
            }
        };
        Loaded += (_, _) =>
        {
            CountdownTab.Focus();
            UpdateWorkspaceTabIndicator(immediate: true);
            UpdateNotesSegmentIndicator(_completedSegmentSelected);
        };
    }

    public event EventHandler? CloseRequested;

    public event EventHandler? MinimizeToTrayRequested;

    internal WorkspaceKind CurrentWorkspace => _workspace;

    internal DwmWindowChromeResult DwmWindowChromeResultForValidation =>
        _dwmWindowChromeResult;

    internal string? EditingCountdownId => _editingCountdownId;

    internal string? EditingNoteId => _editingNoteId;

    internal bool CompletedNotesAreCollapsed => !_completedSegmentSelected;

    internal bool SegmentIndicatorGeometryMatchesForValidation =>
        _workspaceTabIndicator.IsAlignedTo(
            _workspace == WorkspaceKind.Countdowns ? CountdownTab : NotesTab) &&
        _notesSegmentIndicator.IsAlignedTo(
            _completedSegmentSelected ? CompletedNotesSegment : ActiveNotesSegment);

    internal bool VisibleSegmentIndicatorsSettledForCapture =>
        _workspaceTabIndicator.IsAlignedTo(
            _workspace == WorkspaceKind.Countdowns ? CountdownTab : NotesTab, tolerance: 0) &&
        (_workspace != WorkspaceKind.Notes || _notesSegmentIndicator.IsAlignedTo(
            _completedSegmentSelected ? CompletedNotesSegment : ActiveNotesSegment, tolerance: 0));

    internal bool SegmentIndicatorRapidSwitchIsStableForValidation
    {
        get
        {
            _workspaceTabIndicator.MoveTo(CountdownTab);
            _workspaceTabIndicator.MoveTo(NotesTab);
            _workspaceTabIndicator.MoveTo(CountdownTab);
            var workspaceStable = WaitForSegmentIndicatorAlignment(
                () => _workspaceTabIndicator.IsAlignedTo(CountdownTab));

            _notesSegmentIndicator.MoveTo(ActiveNotesSegment);
            _notesSegmentIndicator.MoveTo(CompletedNotesSegment);
            _notesSegmentIndicator.MoveTo(ActiveNotesSegment);
            var notesStable = WaitForSegmentIndicatorAlignment(
                () => _notesSegmentIndicator.IsAlignedTo(ActiveNotesSegment));
            return workspaceStable && notesStable;
        }
    }

    private bool WaitForSegmentIndicatorAlignment(Func<bool> isAligned)
    {
        if (isAligned())
        {
            return true;
        }

        var frame = new DispatcherFrame();
        var deadlineUtc = DateTime.UtcNow.AddMilliseconds(300);
        // 在实际渲染优先级观察终态，避免高负载下 Background 定时器饿死而误报不对齐。
        var timer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(10)
        };
        EventHandler tick = (_, _) =>
        {
            if (isAligned() || DateTime.UtcNow >= deadlineUtc)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Tick += tick;
        try
        {
            timer.Start();
            Dispatcher.PushFrame(frame);
            return isAligned();
        }
        finally
        {
            timer.Stop();
            timer.Tick -= tick;
        }
    }

    internal bool SegmentIndicatorReducedMotionIsImmediateForValidation =>
        SegmentIndicator.EffectiveDuration(MotionTokens.IndicatorDuration, false) == TimeSpan.Zero;

    internal bool HasLiveStatusRegions =>
        AutomationProperties.GetLiveSetting(StatusText) == AutomationLiveSetting.Polite &&
        AutomationProperties.GetLiveSetting(CountdownMessage) == AutomationLiveSetting.Polite &&
        AutomationProperties.GetLiveSetting(NoteMessage) == AutomationLiveSetting.Polite;

    internal bool HasAccessibleCoreControls =>
        FindCoreControls().All(control =>
            !string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)) ||
            // #156：可访问名允许经由标签关系（LabeledBy）从可见标签取得——此时输入不再
            // 携带重复显式名，避免同一字段被读两遍。
            AutomationProperties.GetLabeledBy(control) is not null);

    internal bool HasOnDemandPanels =>
        !PreferencesPopup.IsOpen &&
        !FilterPopup.IsOpen &&
        !TagManagerPopup.IsOpen &&
        !CountdownTags.IsPopupOpen &&
        !NoteTags.IsPopupOpen;

    internal bool MainShortcutScopeIsSafe =>
        IsEnabled &&
        !PreferencesPopup.IsOpen &&
        !FilterPopup.IsOpen &&
        !TagManagerPopup.IsOpen &&
        !CountdownTags.IsPopupOpen &&
        !NoteTags.IsPopupOpen &&
        !CountdownDate.IsDropDownOpen && !NoteDate.IsDropDownOpen &&
        !(_countdownDragController?.IsDragging ?? false);

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        var modifiers = MainShortcutInput.ResolveModifiers(args);
        if (args.IsRepeat)
        {
            if (IsCommitShortcut(modifiers, args.Key))
            {
                args.Handled = true;
            }

            return;
        }

        if (TryUndoDeleteFromShortcut(modifiers, args.Key))
        {
            args.Handled = true;
            return;
        }

        if (TryExecuteShortcut(modifiers, args.Key))
        {
            args.Handled = true;
        }
    }

    private bool IsCommitShortcut(ModifierKeys modifiers, Key key) =>
        MainShortcutScopeIsSafe && (
            (modifiers == ModifierKeys.Control && key == Key.S) ||
            (modifiers == ModifierKeys.Control && key == Key.Z && !IsTextEntryFocus(Keyboard.FocusedElement)) ||
            (modifiers == ModifierKeys.Control && key == Key.Enter && _workspace == WorkspaceKind.Notes && NoteText.IsKeyboardFocusWithin) ||
            (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.S));

    private bool TryUndoDeleteFromShortcut(ModifierKeys modifiers, Key key)
    {
        if (modifiers != ModifierKeys.Control || key != Key.Z ||
            !MainShortcutScopeIsSafe || IsTextEntryFocus(Keyboard.FocusedElement))
        {
            return false;
        }

        if (_desktopWorkspace.UndoOffer?.Surface != WorkspaceUndoSurface.Main)
        {
            return false;
        }

        CommitMainUndo();
        return true;
    }

    internal bool TryExecuteShortcut(ModifierKeys modifiers, Key key)
    {
        if (!MainShortcutScopeIsSafe || modifiers == ModifierKeys.None)
        {
            return false;
        }

        switch (modifiers, key)
        {
            case (ModifierKeys.Control, Key.D1):
                ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
                return true;
            case (ModifierKeys.Control, Key.D2):
                ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                return true;
            case (ModifierKeys.Control, Key.F):
                // #156：便签页有正文搜索，Ctrl+F 聚焦便签搜索（与悬浮窗记忆一致）；
                // 倒计时页没有正文搜索，Ctrl+F 仍打开筛选。
                if (_workspace == WorkspaceKind.Notes)
                {
                    NoteSearch.Focus();
                    Keyboard.Focus(NoteSearch);
                }
                else
                {
                    // #242：应用处理的键盘路径即时打开，鼠标点击筛选按钮仍有进入过渡。
                    PopupMotionBehavior.Open(FilterPopup, immediate: true);
                }

                return true;
            case (ModifierKeys.Control, Key.T):
                RenderTagManager();
                PopupMotionBehavior.Open(TagManagerPopup, immediate: true);
                return true;
            case (ModifierKeys.Control, Key.M):
                MinimizeToTray();
                return true;
            case (ModifierKeys.Control, Key.S) when _workspace == WorkspaceKind.Countdowns:
                SaveCountdown();
                return true;
            case (ModifierKeys.Control, Key.S) when _workspace == WorkspaceKind.Notes:
            case (ModifierKeys.Control, Key.Enter) when _workspace == WorkspaceKind.Notes && NoteText.IsKeyboardFocusWithin:
                SaveNote();
                return true;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.S):
                SavePreferences();
                return true;
            default:
                return false;
        }
    }

    internal void PrepareInstanceActivationStateForTest()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        SetNoteFilter(NoteStatusFilter.Completed);
        UpdateFilter(filter => filter with
        {
            SelectedTagIds = new[] { "instance-activation-tag-a", "instance-activation-tag-b" },
            NoteSearch = "instance-activation-search"
        });
        SyncNoteSearchFromFilter();
        NoteDateFilter.SelectedDate = new DateTime(2031, 4, 5);
        CountdownName.Text = "instance-activation-countdown-draft";
        NoteText.Text = "instance-activation-note-draft";
    }

    internal MainWindowActivationState CaptureInstanceActivationState() => new(
        _workspace,
        _desktopWorkspace.Snapshot.Filter,
        CountdownName.Text,
        NoteText.Text,
        NoteSearch.Text,
        NoteDateFilter.SelectedDate,
        _editingCountdownId,
        _editingNoteId);

    internal void ShowWorkspace(WorkspaceKind workspace) => ShowWorkspace(workspace, immediateIndicator: false);

    internal void ShowWorkspace(WorkspaceKind workspace, bool immediateIndicator) =>
        ShowWorkspaceCore(workspace, immediateIndicator, pointerInitiated: false);

    internal void ShowWorkspaceFromPointer(WorkspaceKind workspace) =>
        ShowWorkspaceCore(workspace, immediateIndicator: false, pointerInitiated: true);

    private void ShowWorkspaceCore(
        WorkspaceKind workspace,
        bool immediateIndicator,
        bool pointerInitiated,
        bool preserveReminderSourceReveal = false)
    {
        var workspaceChanged = _workspace != workspace;
        if (workspaceChanged)
        {
            _countdownDragController.CancelDrag();
            _countdownDragController.ClearDropSettleAnimation();
        }
        if (workspaceChanged && !preserveReminderSourceReveal)
        {
            ClearReminderSourceReveal();
        }

        var previousWorkspacePanel = _workspace == WorkspaceKind.Countdowns
            ? CountdownWorkspace
            : NotesWorkspace;
        var hadFocusInPreviousWorkspace = workspaceChanged && previousWorkspacePanel.IsKeyboardFocusWithin;
        var hadFocusInWindow = IsKeyboardFocusWithin;
        if (workspaceChanged && _workspace == WorkspaceKind.Notes &&
            Keyboard.FocusedElement is UIElement currentNotesFocus &&
            NotesWorkspace.IsAncestorOf(currentNotesFocus))
        {
            _lastNotesFocus = currentNotesFocus;
        }

        _workspace = workspace;
        var showCountdowns = workspace == WorkspaceKind.Countdowns;
        MainPageHeading.Text = showCountdowns ? "我的倒计时" : "我的便签";
        CountdownWorkspace.Visibility = showCountdowns ? Visibility.Visible : Visibility.Collapsed;
        NotesWorkspace.Visibility = showCountdowns ? Visibility.Collapsed : Visibility.Visible;
        UpdateCountdownListHeight();
        CountdownTab.IsChecked = showCountdowns;
        NotesTab.IsChecked = !showCountdowns;
        FilterButton.ToolTip = showCountdowns ? "筛选倒计时（Ctrl+F）" : "筛选便签";
        UpdateResetCountdownOrderButtonVisibility();
        UpdateWorkspaceTabIndicator(immediateIndicator);
        CountdownFilterOptions.Visibility = showCountdowns ? Visibility.Visible : Visibility.Collapsed;
        NoteFilterOptions.Visibility = showCountdowns ? Visibility.Collapsed : Visibility.Visible;
        SaveCountdownButton.IsEnabled = showCountdowns;
        UpdateReferenceDecorationVisibility();
        if (_needsRefresh)
        {
            RefreshAll();
        }
        else
        {
            RenderVisibleWorkspace();
        }

        WorkspaceEntryMotion.Enter(
            showCountdowns ? CountdownWorkspace : NotesWorkspace,
            showCountdowns ? WorkspaceEntryDirection.Backward : WorkspaceEntryDirection.Forward,
            immediate: !pointerInitiated || !workspaceChanged);

        if (!preserveReminderSourceReveal &&
            workspaceChanged &&
            IsVisible &&
            (hadFocusInPreviousWorkspace || hadFocusInWindow || IsActive))
        {
            RestoreWorkspaceFocusAfterSwitch(workspace, hadFocusInPreviousWorkspace);
        }
    }

    private bool HasActiveNoteDraftOrEdit() =>
        _editingNoteId is not null ||
        _noteDateDirty ||
        !string.IsNullOrEmpty(NoteText.Text) ||
        _noteReminderRules.Count > 0;

    private void RestoreWorkspaceFocusAfterSwitch(WorkspaceKind workspace, bool hadFocusInPreviousWorkspace)
    {
        if (workspace == WorkspaceKind.Notes)
        {
            if (HasActiveNoteDraftOrEdit())
            {
                UpdateLayout();
                NoteEditorCard.BringIntoView();
                var target = _lastNotesFocus is { IsVisible: true, IsEnabled: true } saved &&
                    NoteEditorCard.IsAncestorOf(saved)
                    ? saved
                    : NoteText;
                target.Focus();
                Keyboard.Focus(target);
                return;
            }

            if (hadFocusInPreviousWorkspace)
            {
                var target = _lastNotesFocus is { IsVisible: true, IsEnabled: true } saved &&
                    NotesWorkspace.IsAncestorOf(saved)
                    ? saved
                    : (UIElement)NotesTab;
                target.Focus();
                Keyboard.Focus(target);
            }

            return;
        }

        if (hadFocusInPreviousWorkspace)
        {
            var target = _editingCountdownId is not null || !string.IsNullOrEmpty(CountdownName.Text)
                ? (UIElement)CountdownName
                : CountdownTab;
            target.Focus();
            Keyboard.Focus(target);
        }
    }

    private void RestoreFocusAfterWindowRestore()
    {
        UpdateLayout();
        UIElement? target = null;
        if (_workspace == WorkspaceKind.Notes && HasActiveNoteDraftOrEdit())
        {
            if (_focusBeforeHide is { IsVisible: true, IsEnabled: true } hiddenTarget &&
                NoteEditorCard.IsAncestorOf(hiddenTarget))
            {
                target = hiddenTarget;
            }
            else if (_lastNotesFocus is { IsVisible: true, IsEnabled: true } savedNotesTarget &&
                     NoteEditorCard.IsAncestorOf(savedNotesTarget))
            {
                target = savedNotesTarget;
            }
            else
            {
                target = NoteText;
            }

            NoteEditorCard.BringIntoView();
        }
        else if (_focusBeforeHide is { IsVisible: true, IsEnabled: true } previous &&
                 IsAncestorOf(previous))
        {
            target = previous;
        }
        else if (Keyboard.FocusedElement is null)
        {
            target = _workspace == WorkspaceKind.Notes ? NotesTab : CountdownTab;
        }

        if (target is not null)
        {
            target.Focus();
            Keyboard.Focus(target);
        }
    }

    void IManagerWorkspaceHost.Reveal(WorkspaceKind workspace) => Reveal(workspace);

    void IManagerWorkspaceHost.RevealPreferences(WorkspaceKind workspace) => RevealPreferences(workspace);

    internal void RevealPreferences(WorkspaceKind workspace)
    {
        Reveal(workspace);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            PreferencesButton.Focus();
            Keyboard.Focus(PreferencesButton);
            PreferencesPopup.IsOpen = true;
        }));
    }

    private void UpdateCountdownListHeight()
    {
        var width = Math.Max(MinWidth, ActualWidth > 0 ? ActualWidth : Width);
        var available = ActualHeight > 0 ? ActualHeight : Height;
        var compact = available < 740 || width < PreferredWidth;
        var contrast = ApplicationTheme.HighContrastEnabled;
        var header = contrast ? 72 : compact ? 104 : 182;
        MainWorkbenchLayout.RowDefinitions[0].Height = new GridLength(header);
        MainTitleZone.Margin = new Thickness(0, contrast ? 7 : compact ? 0 : 25, 0, 0);
        MainTabStrip.Margin = new Thickness(contrast ? 269 : 30, contrast ? 10 : compact ? 54 : 105, 0, 0);
        var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
        chrome.CaptionHeight = header - chrome.ResizeBorderThickness.Top;
        MainScaleViewport.Width = MainLayoutSurface.Width = MainContentProjection.Width = width;
        MainContentSurface.Width = MainWorkbenchLayout.Width = MainReferenceDecorationLayer.Width = width;
        CountdownWorkspace.Width = NotesWorkspace.Width = width;
        CountdownWorkspaceBody.Width = NotesWorkspaceBody.Width = width - 60;
        MainReferenceDecorationLayer.Height = header;
        foreach (var image in new[] { CountdownReferenceDecoration, NotesReferenceDecoration })
        {
            image.Width = compact ? 720 : 864;
            image.Height = header;
            Canvas.SetLeft(image, width - image.Width);
        }
        if (!contrast && _coast is not null)
        {
            var active = _workspace == WorkspaceKind.Notes ? NotesReferenceDecoration : CountdownReferenceDecoration;
            active.Source = _coast.ForSize(compact, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        var decorationBandHeight = contrast ? 0 : MainDecorationBandSpacer.Height;
        var fixedHeight = MainWorkbenchLayout.RowDefinitions[0].Height.Value +
            MainWorkbenchLayout.RowDefinitions[1].Height.Value +
            decorationBandHeight +
            MainWorkbenchLayout.RowDefinitions[4].Height.Value;
        var editor = _workspace == WorkspaceKind.Countdowns
            ? (IsCountdownEditorInline ? CountdownInlineEditingBanner.ActualHeight : CountdownEditorSurface.ActualHeight)
            : (IsNoteEditorInline ? NoteInlineEditingBanner.ActualHeight : NoteEditorCard.ActualHeight);
        var minimumList = _workspace == WorkspaceKind.Countdowns ? CountdownListContent.MinHeight : 170;
        if (NotesEmptyMascot.Parent is Grid mascotHost)
            mascotHost.Visibility = available < 690 || contrast || _desktopWorkspace.Snapshot.Settings.Notes.Count != 0
                ? Visibility.Collapsed : Visibility.Visible;
        var height = Math.Max(available, fixedHeight + editor + CountdownWorkspaceBody.RowDefinitions[2].Height.Value + minimumList + 5);
        MainScaleViewport.Height = height;
        UpdateScrollAxes();
        MainLayoutSurface.Height = height;
        MainContentProjection.Height = height;
        MainContentSurface.Height = MainWorkbenchLayout.Height = height;
        var workspaceHeight = height - fixedHeight;
        MainWorkbenchLayout.RowDefinitions[3].Height = new GridLength(workspaceHeight);
        CountdownWorkspace.Height = workspaceHeight;
        CountdownWorkspaceBody.Height = workspaceHeight;
        NotesWorkspace.Height = workspaceHeight;
        NotesWorkspaceBody.Height = workspaceHeight - NotesWorkspaceBody.Margin.Top - 5;
    }

    private void UpdateScrollAxes()
    {
        // Don't let Auto scrollbars reserve one another's space after a resize.
        // A real overflow (expanded form, error or constrained host) still scrolls.
        var needsScroll = MainScaleViewport.Width > MainWindowScrollHost.ActualWidth + .5 ||
            MainScaleViewport.Height > MainWindowScrollHost.ActualHeight + .5;
        MainWindowScrollHost.HorizontalScrollBarVisibility = MainWindowScrollHost.VerticalScrollBarVisibility =
            needsScroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    private void SetCountdownEditorExpanded(bool expanded, bool animateChevron = false)
    {
        _countdownEditorExpanded = expanded;
        var editing = _editingCountdownId is not null;
        CountdownEditorHeading.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        // #362：只消费 #361 的高度揭示原语；键盘/程序路径仍即时，收起途中 Visibility 不能充当目标状态。
        HeightRevealMotion.SetExpanded(MainCountdownTimeTagRow, expanded && !editing, immediate: !animateChevron || editing);
        HeightRevealMotion.SetExpanded(MainCountdownActionRow, expanded, immediate: !animateChevron || editing);
        DisclosureMotion.MoveTo(CountdownEditorExpandButton, CountdownEditorExpandChevronRotation,
            expanded ? 180 : 0, animateChevron);
        var action = expanded ? "收起" : "展开";
        var mode = editing ? "编辑" : "新增";
        AutomationProperties.SetName(CountdownEditorExpandButton,
            $"{action}{mode}倒计时选项");
        CountdownEditorExpandButton.ToolTip = $"{action}时间、标签和提醒";
    }

    // #211：每次显示以及显示器工作区变化时，把窗口夹回所在显示器工作区（DESIGN.md §8）。
    // 未经用户调整的显示取「首选 864×1000 与工作区−安全边距」的较小值并在工作区内居中；
    // 用户调整过的位置尺寸在本次运行内保留，只夹回工作区。
    private void ApplyWorkAreaGeometry()
    {
        var resolved = MonitorWorkAreaResolver.ResolveForWindow(this);
        var usable = Rect.Inflate(
            resolved.WorkAreaDip,
            -WorkAreaSafetyMargin,
            -WorkAreaSafetyMargin);
        if (usable.IsEmpty || usable.Width < MinWidth || usable.Height < MinHeight)
        {
            // 退化工作区（比最小尺寸还小）：退守完整工作区矩形，宁可溢出也不产出负几何。
            usable = resolved.WorkAreaDip;
            if (usable.IsEmpty || usable.Width <= 0 || usable.Height <= 0)
            {
                return;
            }
        }

        var maximumWidth = Math.Max(MinWidth, usable.Width);
        var maximumHeight = Math.Max(MinHeight, usable.Height);
        if (!_hasUserWindowPlacement)
        {
            Width = Math.Min(PreferredWidth, maximumWidth);
            Height = Math.Min(PreferredHeight, maximumHeight);
            Left = usable.Left + Math.Max(0, (usable.Width - Width) / 2);
            Top = usable.Top + Math.Max(0, (usable.Height - Height) / 2);
            return;
        }

        Width = Math.Min(Math.Max(Width, MinWidth), maximumWidth);
        Height = Math.Min(Math.Max(Height, MinHeight), maximumHeight);
        var maximumLeft = usable.Right - Width;
        var maximumTop = usable.Bottom - Height;
        Left = Math.Min(Math.Max(Left, usable.Left), Math.Max(usable.Left, maximumLeft));
        Top = Math.Min(Math.Max(Top, usable.Top), Math.Max(usable.Top, maximumTop));
    }

    internal void Reveal(WorkspaceKind workspace)
    {
        var wasHidden = !IsVisible;
        ShowWorkspace(workspace);
        if (wasHidden)
        {
            Show();
        }

        WindowState = WindowState.Normal;
        Activate();
        if (wasHidden)
        {
            RestoreFocusAfterWindowRestore();
        }
    }

    internal bool OpenReminderSource(string noteId) =>
        OpenReminderSource(ReminderSourceKind.Note, noteId);

    internal bool OpenReminderSource(ReminderSourceKind sourceKind, string sourceId) =>
        sourceKind == ReminderSourceKind.Countdown
            ? OpenCountdownReminderSource(sourceId)
            : OpenNoteReminderSource(sourceId);

    private void ClearReminderSourceReveal()
    {
        _reminderSourceCountdownId = null;
        _reminderSourceNoteId = null;
        _reminderSourceNoteWasCompleted = false;
    }

    private static bool AreFiltersEqual(DesktopWorkspaceFilter left, DesktopWorkspaceFilter right) =>
        left.MatchMode == right.MatchMode &&
        left.UntaggedOnly == right.UntaggedOnly &&
        left.CountdownStatus == right.CountdownStatus &&
        left.NoteStatus == right.NoteStatus &&
        string.Equals(left.NoteSearch, right.NoteSearch, StringComparison.Ordinal) &&
        string.Equals(left.NoteDate, right.NoteDate, StringComparison.Ordinal) &&
        left.UndatedNotesOnly == right.UndatedNotesOnly &&
        left.SelectedTagIds.SequenceEqual(right.SelectedTagIds, StringComparer.OrdinalIgnoreCase);

    private bool OpenNoteReminderSource(string noteId)
    {
        var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, noteId, StringComparison.OrdinalIgnoreCase));
        if (note is null)
        {
            return false;
        }

        _openingReminderSource = true;
        try
        {
            _reminderSourceCountdownId = null;
            _reminderSourceNoteId = note.Id;
            _reminderSourceNoteWasCompleted = note.IsCompleted;
            ShowWorkspaceCore(
                WorkspaceKind.Notes,
                immediateIndicator: false,
                pointerInitiated: false,
                preserveReminderSourceReveal: true);
            if (!IsVisible)
            {
                Show();
            }
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            if (_noteSourceRows.TryGetValue(note.Id, out var row))
            {
                // #249：ScrollViewer 会把排队中相邻的 MakeVisible 合并成最后一个。来源卡的滚动若和随后编辑按钮
                // 获焦时的滚动排在同一队，就只剩编辑那一次，只把右上动作所在的首行带滚进视口，摘要与标签留在视口外。
                // 先排版（刚重建的卡才有整卡尺寸），按整张卡滚动并让它落定，再交焦点。
                UpdateLayout();
                row.BringIntoView();
                UpdateLayout();
            }

            if (_noteSourceFocusTargets.TryGetValue(note.Id, out var focusTarget))
            {
                FocusManager.SetFocusedElement(this, focusTarget);
                focusTarget.Focus();
                Keyboard.Focus(focusTarget);
            }
            return true;
        }
        finally
        {
            _openingReminderSource = false;
        }
    }

    private bool OpenCountdownReminderSource(string countdownId)
    {
        var countdown = _desktopWorkspace.Snapshot.Settings.Countdowns.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, countdownId, StringComparison.OrdinalIgnoreCase));
        if (countdown is null)
        {
            return false;
        }

        _openingReminderSource = true;
        try
        {
            _countdownDragController.CancelDrag();
            _reminderSourceNoteId = null;
            _reminderSourceNoteWasCompleted = false;
            _reminderSourceCountdownId = countdown.Id;
            ShowWorkspaceCore(
                WorkspaceKind.Countdowns,
                immediateIndicator: false,
                pointerInitiated: false,
                preserveReminderSourceReveal: true);
            if (!IsVisible)
            {
                Show();
            }
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            if (_countdownSourceRows.TryGetValue(countdown.Id, out var row))
            {
                UpdateLayout();
                row.BringIntoView();
                UpdateLayout();
            }

            if (_countdownSourceFocusTargets.TryGetValue(countdown.Id, out var focusTarget))
            {
                FocusManager.SetFocusedElement(this, focusTarget);
                focusTarget.Focus();
                Keyboard.Focus(focusTarget);
            }
            return true;
        }
        finally
        {
            _openingReminderSource = false;
        }
    }

    internal void UpdateTime(DateTimeOffset beijingNow)
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            return;
        }

        var currentSecond = beijingNow.Ticks / TimeSpan.TicksPerSecond;
        var secondChanged = _lastRenderedNowSecond != currentSecond;
        if (secondChanged || string.IsNullOrEmpty(NowText.Text))
        {
            _lastRenderedNowSecond = currentSecond;
            NowText.Text = $"当前北京时间：{DateDisplay.FullMoment(beijingNow, includeSeconds: true)}";
        }

        if (_lastRenderedCalendarDate != beijingNow.Date || string.IsNullOrEmpty(MainCalendarDay.Text))
        {
            _lastRenderedCalendarDate = beijingNow.Date;
            MainCalendarDay.Text = $"{beijingNow:M 月 d 日}  ·  周{"日一二三四五六"[(int)beijingNow.DayOfWeek]}";
        }

        RefreshDefaultNoteDate(beijingNow);
        var nowUtc = beijingNow.ToUniversalTime();
        if (_workspace == WorkspaceKind.Countdowns)
        {
            if (secondChanged ||
                _countdownRenderSignature is null ||
                !ReferenceEquals(_lastRenderedCountdownSnapshot, _desktopWorkspace.Snapshot))
            {
                var previousCount = RecordCountText.Text;
                RenderCountdowns(nowUtc);
                if (!string.Equals(previousCount, RecordCountText.Text, StringComparison.Ordinal))
                {
                    RenderStatusFilterSummary();
                }
            }
            return;
        }

        var currentMinuteUtc = nowUtc.UtcDateTime.Ticks / TimeSpan.TicksPerMinute;
        if (_lastRenderedNoteMinuteUtc != currentMinuteUtc)
        {
            RenderNotes(nowUtc, skipUnchanged: true);
        }
    }

    internal void ApplyTheme()
    {
        CharacterBackgroundLayer.Opacity = 0.075;
        UpdateReferenceDecorationVisibility();
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        ApplyCoastPalette();
        ApplyTheme();
        SyncNotePaperSheens();
        SyncHeroBadgeHighContrastOutline();
        if (!ApplicationTheme.ClientAreaAnimationEnabled && _statusSuccessFadeClock is not null)
        {
            CompleteStatusSuccess();
        }
    }

    internal bool CharacterBackgroundRemainsSubtle =>
        CharacterBackgroundLayer.Visibility == Visibility.Collapsed
            ? MainReferenceDecorationsLoaded
            : CharacterBackgroundLayer.Opacity is > 0 and <= 0.16;

    internal double CharacterBackgroundOpacity => CharacterBackgroundLayer.Opacity;

    internal bool MainReferenceDecorationsLoaded =>
        CountdownReferenceDecoration.Source is not null &&
        NotesReferenceDecoration.Source is not null;

    internal bool MainReferenceDecorationsAreNonInteractive =>
        !MainReferenceDecorationLayer.IsHitTestVisible &&
        !CountdownReferenceDecoration.IsHitTestVisible &&
        !NotesReferenceDecoration.IsHitTestVisible;

    internal bool MainReferenceDecorationsFollowActiveTheme
    {
        get
        {
            var referencesVisible = MainReferenceDecorationsLoaded;
            var countdownVisible = _workspace == WorkspaceKind.Countdowns
                ? Visibility.Visible
                : Visibility.Collapsed;
            var notesVisible = _workspace == WorkspaceKind.Notes
                ? Visibility.Visible
                : Visibility.Collapsed;
            return referencesVisible &&
                CharacterBackgroundLayer.Visibility == Visibility.Collapsed &&
                CharacterPanelLayer.Visibility == Visibility.Collapsed &&
                CountdownReferenceDecoration.Visibility == countdownVisible &&
                NotesReferenceDecoration.Visibility == notesVisible;
        }
    }

    internal bool CharacterPanelDocksFollowActiveTheme
    {
        get
        {
            var showingNotes = _workspace == WorkspaceKind.Notes;
            var panelBrush = showingNotes ? "NoteBrush" : "CharacterPanelBrush";
            var lineBrush = showingNotes ? "NoteLineBrush" : "CharacterLineBrush";
            return
                ReferenceEquals(CharacterPanelSurface.Background, FindResource(panelBrush)) &&
                ReferenceEquals(CharacterPanelSurface.BorderBrush, FindResource(lineBrush)) &&
        MyMelodyCharacterDock.Background is null &&
        CinnamorollCharacterDock.Background is null &&
        KuromiCharacterDock.Background is null &&
                ReferenceEquals(MyMelodyCharacterDock.BorderBrush, FindResource("CharacterLineBrush")) &&
                ReferenceEquals(CinnamorollCharacterDock.BorderBrush, FindResource("CharacterLineBrush")) &&
                ReferenceEquals(KuromiCharacterDock.BorderBrush, FindResource("CharacterLineBrush"));
        }
    }

    internal bool CharacterPanelDecorationsAreNonInteractive =>
        !CharacterPanelLayer.IsHitTestVisible &&
        !MyMelodyCharacterDock.IsHitTestVisible &&
        !CinnamorollCharacterDock.IsHitTestVisible &&
        !KuromiCharacterDock.IsHitTestVisible &&
        !MyMelodyPanelCharacter.IsHitTestVisible &&
        !CinnamorollPanelCharacter.IsHitTestVisible &&
        !KuromiPanelCharacter.IsHitTestVisible;

    internal bool TagChipsHaveAccessibleThemeText
    {
        get
        {
            if (FindResource("TagChipTextBrush") is not SolidColorBrush foreground ||
                FindResource("TagBrush") is not SolidColorBrush defaultBackground ||
                !ApplicationTheme.MeetsContrast(defaultBackground, foreground, 4.5))
            {
                return false;
            }

            return DefaultTagColors.All(color =>
                TagColorSwatch.TryParseBrush(color) is SolidColorBrush background &&
                ApplicationTheme.MeetsContrast(background, foreground, 4.5));
        }
    }

    private FrameworkElement[] KeyboardPathControls =>
    [
        MinimizeButton, CloseButton,
        CountdownTab, NotesTab, PreferencesButton, ResetCountdownOrderButton, FilterButton, TagManagerButton,
        CountdownName, CountdownDate, CountdownTime,
        CountdownTags.PopupTrigger, CountdownReminderHelp,
        CountdownReminderNoRadio, CountdownReminderTimeRadio, CountdownReminderCustomRadio,
        CancelCountdownEdit, CountdownEditorExpandButton, DisplayPrecision, MonthlySalary, AddEmptyCountdownButton,
        WorkStart, WorkEnd, CancelPreferencesButton, SavePreferencesButton, CountdownListRegion,
        NoteText, NoteDate, CancelNoteEdit, AddEmptyNoteButton,
        ManageNoteReminderRulesButton,
        NoteTags.PopupTrigger, NoteSearch, NotesListRegion, StatusText
    ];

    private void ConfigureControls()
    {
        DisplayPrecision.Items.Add("天");
        DisplayPrecision.Items.Add("小时");
        DisplayPrecision.Items.Add("分钟");
        DisplayPrecision.Items.Add("秒");
        AnyTagMode.IsChecked = true;
        CountdownAllFilter.IsChecked = true;
        NoteAllFilter.IsChecked = true;

        // #156：有可见文字的字段改经标签关系（LabeledBy）指向输入——输入不再携带与可见
        // 标签重复的显式自动化名，同一字段只被读一遍；原更丰富的语境（如「悬浮窗显示精度」
        // 「按便签日期筛选」）降级为该输入的帮助文本。映射为自动化名/帮助文本/标签关系，
        // 不把 Web aria 属性原样搬到 WPF。
        WireFieldLabelRelations();
        CountdownTab.ToolTip = "倒计时（Ctrl+1）";
        NotesTab.ToolTip = "便签（Ctrl+2）";
        MinimizeButton.ToolTip = "收起管理窗口（Ctrl+M）";
        TagManagerButton.ToolTip = "标签管理（Ctrl+T）";
        SaveCountdownButton.ToolTip = "保存倒计时（Ctrl+S；名称框 Enter）";
        SaveNoteButton.ToolTip = "添加或保存便签（Ctrl+S；正文 Ctrl+Enter）";
        SavePreferencesButton.ToolTip = "保存设置（字段 Enter；关闭弹层后 Ctrl+Shift+S）";
        CancelPreferencesButton.ToolTip = "还原已保存的显示设置并关闭";
        CreateTagButton.ToolTip = "新建标签（名称框 Enter）";
        NameControl(CountdownReminderHelp, "提醒规则说明");
        NameControl(CountdownReminderNoRadio, "提醒规则：不提醒");
        NameControl(CountdownReminderTimeRadio, "提醒规则：按时间提醒");
        NameControl(CountdownReminderCustomRadio, "提醒规则：自定义提醒");
        NameControl(SaveCountdownButton, "保存倒计时");
        NameControl(SavePreferencesButton, "保存偏好");
        NameControl(CancelPreferencesButton, "取消显示设置更改");
        NameControl(MinimizeButton, "最小化窗口");
        NameControl(CloseButton, "关闭窗口");
        NameControl(ManageNoteReminderRulesButton, "管理便签提醒规则");
        NameControl(SaveNoteButton, "保存便签");
        NameControl(AddEmptyCountdownButton, "填写倒计时名称");
        NameControl(AddEmptyNoteButton, "填写便签内容");
        NameControl(ResetEmptyNotesFiltersButton, "重置便签筛选");
        NameControl(ResetEmptyCountdownFiltersButton, "重置倒计时筛选");
        AutomationProperties.SetName(CountdownEmptyMascot, string.Empty);
        AutomationProperties.SetName(NotesEmptyMascot, string.Empty);
        NameControl(CountdownTab, "倒计时工作区");
        NameControl(NotesTab, "便签工作区");
        ResetCountdownOrderButton.ToolTip = "恢复按截止时间排序";
        NameControl(ResetCountdownOrderButton, "恢复时间排序");
        NameControl(FilterButton, "打开筛选");
        NameControl(TagManagerButton, "管理标签");
        AutomationProperties.SetAutomationId(CountdownTab, "CountdownTab");
        AutomationProperties.SetAutomationId(NotesTab, "NotesTab");
        AutomationProperties.SetAutomationId(ResetCountdownOrderButton, "ResetCountdownOrderButton");
        AutomationProperties.SetAutomationId(FilterButton, "FilterButton");
        AutomationProperties.SetAutomationId(TagManagerButton, "TagManagerButton");
        foreach (var element in KeyboardPathControls)
        {
            KeyboardFocusPolicy.Apply(element);
        }

        ConfigureReminderHelpFocusHelpText();

        SetAutomationIds(
            (PreferencesButton, "PreferencesButton"),
            (CountdownEditorExpandButton, "CountdownEditorExpandButton"),
            (TopmostCheck, "TopmostCheck"),
            (MinimizeButton, "MinimizeButton"),
            (CloseButton, "CloseButton"),
            (CountdownName, "CountdownName"),
            (CountdownDate, "CountdownDate"),
            (CountdownTime, "CountdownTime"),
            (CountdownTags.PopupTrigger, "CountdownTags"),
            (CountdownReminderHelp, "CountdownReminderHelp"),
            (CountdownReminderNoRadio, "CountdownReminderNoRadio"),
            (CountdownReminderTimeRadio, "CountdownReminderTimeRadio"),
            (CountdownReminderCustomRadio, "CountdownReminderCustomRadio"),
            (CancelCountdownEdit, "CancelCountdownEdit"),
            (SaveCountdownButton, "SaveCountdownButton"),
            (DisplayPrecision, "DisplayPrecision"),
            (MonthlySalary, "MonthlySalary"),
            (WorkStart, "WorkStart"),
            (WorkEnd, "WorkEnd"),
            (CancelPreferencesButton, "CancelPreferencesButton"),
            (SavePreferencesButton, "SavePreferencesButton"),
            (CountdownListRegion, "CountdownListRegion"),
            (AddEmptyCountdownButton, "AddEmptyCountdownButton"),
            (NoteText, "NoteText"),
            (NoteDate, "NoteDate"),
            (SaveNoteButton, "SaveNoteButton"),
            (CancelNoteEdit, "CancelNoteEdit"),
            (ManageNoteReminderRulesButton, "ManageNoteReminderRulesButton"),
            (NoteTags.PopupTrigger, "NoteTags"),
            // #251：状态分段移出列表滚动区后是独立 Tab 目标。
            (ActiveNotesSegment, "ActiveNotesSegment"),
            (CompletedNotesSegment, "CompletedNotesSegment"),
            (NoteSearch, "NoteSearch"),
            (NotesListRegion, "NotesListRegion"),
            (AddEmptyNoteButton, "AddEmptyNoteButton"),
            (StatusText, "StatusText"));
        NameControl(CreateTagButton, "新建标签");
        // #156：筛选「清除」的可访问名说明清除的是便签日期筛选，不是只读一个「清除」。
        NameControl(ClearNoteDateFilter, "清除便签日期筛选");
        UiAccessibility.MarkLive(StatusText);
        // #156：数量变化由一处状态区域说出完整句子——命令栏数量文字（N 个待办 / N 个倒计时）
        // 是唯一的数量直播区；分段徽章与分段名只承载视觉与可访问名，不再各自播报。
        UiAccessibility.MarkLive(RecordCountText);
        AutomationProperties.SetAutomationId(RecordCountText, "RecordCountText");
        UiAccessibility.MarkLive(CountdownMessage);
        // #151：字段级错误行同样以礼貌直播区播报，镜像悬浮窗快速新增行为。
        UiAccessibility.MarkLive(CountdownNameError);
        AutomationProperties.SetAutomationId(CountdownNameError, "CountdownNameError");
        UiAccessibility.MarkLive(CountdownDateError);
        UiAccessibility.MarkLive(CountdownTimeError);
        AutomationProperties.SetAutomationId(CountdownTimeError, "CountdownTimeError");
        UiAccessibility.MarkLive(NoteTextError);
        AutomationProperties.SetAutomationId(NoteTextError, "NoteTextError");
        UiAccessibility.MarkLive(NoteDateError);
        AutomationProperties.SetAutomationId(NoteDateError, "NoteDateError");
        UiAccessibility.MarkLive(MonthlySalaryError);
        AutomationProperties.SetAutomationId(MonthlySalaryError, "MonthlySalaryError");
        UiAccessibility.MarkLive(WorkStartError);
        AutomationProperties.SetAutomationId(WorkStartError, "WorkStartError");
        UiAccessibility.MarkLive(WorkEndError);
        AutomationProperties.SetAutomationId(WorkEndError, "WorkEndError");
        UiAccessibility.MarkLive(PreferencesSaveError);
        AutomationProperties.SetAutomationId(PreferencesSaveError, "PreferencesSaveError");
        UiAccessibility.MarkLive(NoteMessage);
        UiAccessibility.MarkLive(TagManagerMessage);
        AutomationProperties.SetAutomationId(TagManagerMessage, "TagManagerMessage");
    }

    private void MinimizeToTray() => MinimizeToTrayRequested?.Invoke(this, EventArgs.Empty);

    private void AttachRowDeleteShortcut(FrameworkElement row, Button delete)
    {
        row.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Delete ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None ||
                !MainShortcutScopeIsSafe || IsTextEntryFocus(Keyboard.FocusedElement)) return;
            args.Handled = true;
            if (args.IsRepeat) return;
            delete.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        };
    }

    private static void SuppressRepeatActivation(Button button)
    {
        button.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
            {
                args.Handled = true;
            }
        };
    }

    private static void AttachSingleLineSubmit(TextBox field, Action submit, Func<bool> scopeIsSafe)
    {
        field.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Enter ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None || !scopeIsSafe()) return;
            args.Handled = true;
            if (args.IsRepeat) return;
            submit();
        };
    }

    private static bool IsTextEntryFocus(IInputElement? focused)
    {
        if (focused is ComboBoxItem or DatePickerTextBox or System.Windows.Controls.Calendar or CalendarDayButton)
        {
            return true;
        }

        for (var node = focused as DependencyObject; node is not null;)
        {
            if (node is TextBoxBase or DatePicker or ComboBox)
            {
                return true;
            }

            var visualParent = node is Visual ? VisualTreeHelper.GetParent(node) : null;
            node = visualParent ?? LogicalTreeHelper.GetParent(node);
        }

        return false;
    }

    private static void SetAutomationIds(params (DependencyObject Control, string Id)[] controls)
    {
        foreach (var (control, id) in controls)
        {
            AutomationProperties.SetAutomationId(control, id);
        }
    }

    internal const string ReminderRuleHelpText =
        "按时间提醒会在倒计时截止时刻提醒一次；自定义提醒可配置多条提醒规则。";

    // #152：提醒规则帮助在键盘聚焦时显示与悬停相同的说明（ToolTip 即时打开/关闭），
    // 并通过 AutomationProperties.HelpText 提供同一份帮助文本。
    private void ConfigureReminderHelpFocusHelpText()
    {
        var helpText = CountdownReminderHelp.ToolTip as string ?? ReminderRuleHelpText;
        var tooltip = new ToolTip
        {
            Content = helpText,
            PlacementTarget = CountdownReminderHelp,
            Placement = PlacementMode.Bottom,
            StaysOpen = false
        };
        CountdownReminderHelp.ToolTip = tooltip;
        AutomationProperties.SetHelpText(CountdownReminderHelp, helpText);
        CountdownReminderHelp.GotKeyboardFocus += (_, _) => PopupMotionBehavior.Open(tooltip);
        CountdownReminderHelp.LostKeyboardFocus += (_, _) => PopupMotionBehavior.Close(tooltip);
    }

    private void WireEvents()
    {
        CloseButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        MinimizeButton.Click += (_, _) => MinimizeToTray();
        static void BindKeyboardAwareClick(ButtonBase button, Action<bool> onClick)
        {
            var keyboardInitiated = false;
            button.PreviewKeyDown += (_, args) =>
            {
                if (args.Key is Key.Space or Key.Enter && MainShortcutInput.ResolveModifiers(args) == ModifierKeys.None)
                {
                    keyboardInitiated = true;
                }
            };
            button.PreviewMouseLeftButtonDown += (_, _) => keyboardInitiated = false;
            button.LostKeyboardFocus += (_, _) => keyboardInitiated = false;
            button.Unloaded += (_, _) => keyboardInitiated = false;
            button.Click += (_, _) =>
            {
                var immediate = keyboardInitiated;
                keyboardInitiated = false;
                onClick(immediate);
            };
        }

        void BindWorkspaceTab(ToggleButton tab, WorkspaceKind target)
        {
            var pointerInitiated = false;
            var keyboardInitiated = false;
            tab.PreviewMouseLeftButtonDown += (_, _) =>
            {
                pointerInitiated = true;
                keyboardInitiated = false;
            };
            tab.PreviewKeyDown += (_, args) =>
            {
                pointerInitiated = false;
                if (args.Key is Key.Space or Key.Enter)
                {
                    keyboardInitiated = true;
                }
            };
            tab.LostKeyboardFocus += (_, _) =>
            {
                pointerInitiated = false;
                keyboardInitiated = false;
            };
            tab.Unloaded += (_, _) =>
            {
                pointerInitiated = false;
                keyboardInitiated = false;
            };
            tab.Click += (_, _) =>
            {
                var fromPointer = pointerInitiated;
                var fromKeyboard = keyboardInitiated;
                pointerInitiated = false;
                keyboardInitiated = false;
                if (fromPointer) ShowWorkspaceFromPointer(target);
                else ShowWorkspace(target, immediateIndicator: fromKeyboard);
            };
        }
        BindWorkspaceTab(CountdownTab, WorkspaceKind.Countdowns);
        BindWorkspaceTab(NotesTab, WorkspaceKind.Notes);
        SuppressRepeatActivation(ResetCountdownOrderButton);
        ResetCountdownOrderButton.Click += (_, _) => ResetCountdownOrder();
        BindKeyboardAwareClick(FilterButton, immediate => PopupMotionBehavior.ToggleWithMode(FilterPopup, immediate));
        BindKeyboardAwareClick(TagManagerButton, immediate =>
        {
            RenderTagManager();
            PopupMotionBehavior.ToggleWithMode(TagManagerPopup, immediate);
        });
        TagManagerPopup.Opened += (_, _) =>
        {
            _suppressTagRenameOnClose = false;
            _pendingDeleteTagId = null;
            SelectDefaultNewTagColor();
        };
        TagManagerPopup.Closed += (_, _) =>
        {
            _suppressTagRenameOnClose = false;
            _pendingDeleteTagId = null;
            ClearNewTagError();
            ResetTagManagerRowsToPersistedState();
        };
        CountdownReminderNoRadio.Click += (_, _) => ApplyCountdownReminderMode(CountdownReminderMode.None);
        CountdownReminderTimeRadio.Click += (_, _) => ApplyCountdownReminderMode(CountdownReminderMode.AtDeadline);
        CountdownReminderCustomRadio.Click += (_, _) => ApplyCountdownReminderMode(CountdownReminderMode.Custom);
        CountdownDate.SelectedDateChanged += (_, _) => OnCountdownTargetFieldsChanged();
        CountdownTime.TextChanged += (_, _) => OnCountdownTimeTextChanged();
        CountdownTime.LostKeyboardFocus += (_, _) => ValidateCountdownTimeOnBlur();
        SaveCountdownButton.Click += (_, _) => SaveCountdown();
        SaveCountdownButton.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
            {
                args.Handled = true;
            }
        };
        AttachSingleLineSubmit(CountdownName, SaveCountdown, () => MainShortcutScopeIsSafe);
        AttachSingleLineSubmit(CountdownTime, SaveCountdown, () => MainShortcutScopeIsSafe);
        BindKeyboardAwareClick(PreferencesButton, immediate => PopupMotionBehavior.ToggleWithMode(PreferencesPopup, immediate));
        Deactivated += (_, _) =>
        {
            // #362：窗口外轻触只关闭，不回滚草稿；显式取消才调用 CancelPreferences。
            if (PreferencesPopup.IsOpen)
            {
                PopupMotionBehavior.Close(PreferencesPopup);
            }
        };
        DisclosureMotion.Bind(CountdownEditorExpandButton, animate =>
            SetCountdownEditorExpanded(!_countdownEditorExpanded, animate));
        CancelCountdownEdit.Click += (_, _) => CancelCountdownEditAndRestoreFocus();
        AddEmptyCountdownButton.Click += (_, _) => FocusCountdownNameFromEmptyState();
        SavePreferencesButton.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
            {
                args.Handled = true;
            }
        };
        SavePreferencesButton.Click += (_, _) => SavePreferences();
        CancelPreferencesButton.Click += (_, _) => CancelPreferences();
        foreach (var field in new[] { MonthlySalary, WorkStart, WorkEnd })
            AttachSingleLineSubmit(field, SavePreferences, () => IsEnabled && PreferencesPopup.IsOpen);
        // #151：字段值修正后立即清除对应字段错误（镜像悬浮窗快速新增）。
        CountdownName.TextChanged += (_, _) =>
        {
            if (!_loadingCountdownEditor)
            {
                _lastCountdownCommitTick = 0;
            }

            ClearCountdownFieldError(CountdownNameError);
        };
        CountdownDate.SelectedDateChanged += (_, _) =>
        {
            if (!_loadingCountdownEditor)
            {
                _lastCountdownCommitTick = 0;
            }

            ClearCountdownFieldError(CountdownDateError);
            if (string.Equals(CountdownTimeError.Text, CountdownPastTimeErrorMessage, StringComparison.Ordinal) ||
                CountdownTimeError.Text.Contains("相对提醒", StringComparison.Ordinal))
            {
                ClearCountdownFieldError(CountdownTimeError);
            }
        };
        DisplayPrecision.SelectionChanged += (_, _) => MarkSettingsDraftDirty();
        ConfigureMonthlySalaryNumericInput();
        MonthlySalary.TextChanged += (_, _) =>
        {
            MarkSettingsDraftDirty();
            ValidateMonthlySalaryImmediate();
        };
        WorkStart.TextChanged += (_, _) => OnWorkStartTextChanged();
        WorkStart.LostKeyboardFocus += (_, _) => ValidateWorkStartOnBlur();
        WorkEnd.TextChanged += (_, _) => OnWorkEndTextChanged();
        WorkEnd.LostKeyboardFocus += (_, _) => ValidateWorkEndOnBlur();
        SaveNoteButton.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
            {
                args.Handled = true;
            }
        };
        SaveNoteButton.Click += (_, _) => SaveNote();
        CancelNoteEdit.Click += (_, _) => CancelNoteEditAndRestoreFocus();
        AddEmptyNoteButton.Click += (_, _) => FocusNoteTextFromEmptyState();
        ManageNoteReminderRulesButton.Click += (_, _) => OpenNoteReminderRulesEditor();
        NoteText.TextChanged += (_, _) =>
        {
            if (!_loadingNoteEditor)
            {
                _lastNoteCommitTick = 0;
            }

            ClearNoteFieldError(NoteTextError);
        };
        NotesWorkspace.GotKeyboardFocus += (_, args) =>
        {
            if (args.NewFocus is UIElement element && NotesWorkspace.IsAncestorOf(element))
            {
                _lastNotesFocus = element;
            }
        };
        MainStatusUndoButton.Click += (_, _) => CommitMainUndo();
        MainStatusUndoButton.MouseEnter += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
        MainStatusUndoButton.MouseLeave += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
        MainStatusUndoButton.GotKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, true);
        MainStatusUndoButton.LostKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
        MainStatusUndoButton.IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is false)
            {
                _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
                _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
            }
        };
        StatusText.MouseEnter += (_, _) => SetStatusPointerInside(true);
        StatusText.MouseLeave += (_, _) => SetStatusPointerInside(false);
        StatusText.GotKeyboardFocus += (_, _) => OnStatusInteractionChanged();
        StatusText.LostKeyboardFocus += (_, _) => OnStatusInteractionChanged();
        _desktopWorkspace.UndoChanged += OnMainUndoChanged;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        Closed += (_, _) =>
        {
            _noteSearchDebounceTimer.Stop();
            CancelStatusSuccess();
            _countdownDragController.Dispose();
            _desktopWorkspace.StateChanged -= OnWorkspaceStateChanged;
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _desktopWorkspace.UndoChanged -= OnMainUndoChanged;
            _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
            _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
            foreach (var detach in _tagSelectorSummaryDetachers)
            {
                detach();
            }
            _tagSelectorSummaryDetachers.Clear();
            _lastNotesFocus = null;
            _focusBeforeHide = null;
        };
        NoteSearch.TextChanged += (_, _) => OnNoteSearchTextChanged();
        ClearNoteSearchButton.Click += (_, _) => ClearNoteSearchFromToolbar();
        AttachSingleLineSubmit(NoteSearch, ApplyNoteSearchInput, () => IsEnabled);
        NoteDate.SelectedDateChanged += (_, _) =>
        {
            if (!_settingDefaultDate)
            {
                _noteDateDirty = true;
            }

            if (!_loadingNoteEditor && !_settingDefaultDate)
            {
                _lastNoteCommitTick = 0;
            }

            ClearNoteFieldError(NoteDateError);
        };
        ClearSelectedNotesButton.PreviewMouseLeftButtonDown += (_, _) => _clearNoteSelectionPointerInitiated = true;
        ClearSelectedNotesButton.PreviewKeyDown += (_, _) => _clearNoteSelectionPointerInitiated = false;
        ClearSelectedNotesButton.LostKeyboardFocus += (_, _) => _clearNoteSelectionPointerInitiated = false;
        ClearSelectedNotesButton.Unloaded += (_, _) => _clearNoteSelectionPointerInitiated = false;
        SuppressRepeatActivation(CompleteSelectedNotesButton);
        SuppressRepeatActivation(DeleteSelectedNotesButton);
        SuppressRepeatActivation(ClearSelectedNotesButton);
        SuppressRepeatActivation(MainStatusUndoButton);
        NoteBatchActionsBanner.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Escape || MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None ||
                !MainShortcutScopeIsSafe || _selectedNoteIds.Count == 0)
            {
                return;
            }

            args.Handled = true;
            if (!args.IsRepeat)
            {
                OnClearSelectedNotes(this, new RoutedEventArgs());
            }
        };
        void BindNotesSegment(ToggleButton segment, bool showCompleted)
        {
            var pointerInitiated = false;
            var keyboardInitiated = false;
            segment.PreviewMouseLeftButtonDown += (_, _) =>
            {
                pointerInitiated = true;
                keyboardInitiated = false;
            };
            segment.PreviewKeyDown += (_, args) =>
            {
                pointerInitiated = false;
                if (args.Key is Key.Space or Key.Enter)
                {
                    keyboardInitiated = true;
                }
            };
            segment.LostKeyboardFocus += (_, _) =>
            {
                pointerInitiated = false;
                keyboardInitiated = false;
            };
            segment.Unloaded += (_, _) =>
            {
                pointerInitiated = false;
                keyboardInitiated = false;
            };
            segment.Click += (_, _) =>
            {
                var animate = pointerInitiated;
                var immediateIndicator = keyboardInitiated;
                pointerInitiated = false;
                keyboardInitiated = false;
                SelectNotesSegment(showCompleted, animate, immediateIndicator);
            };
        }
        BindNotesSegment(ActiveNotesSegment, showCompleted: false);
        BindNotesSegment(CompletedNotesSegment, showCompleted: true);
        CountdownTags.CreateRequested += CreateTagFromSelector;
        NoteTags.CreateRequested += CreateTagFromSelector;
        AttachMainTagSelectorSummaryFormatting(CountdownTags);
        AttachMainTagSelectorSummaryFormatting(NoteTags);
        NewTagInput.TextChanged += (_, _) => ClearNewTagError();
        foreach (var radio in NewTagColorRadios())
        {
            radio.KeyDown += OnNewTagColorKeyDown;
        }
        CreateTagButton.Click += (_, _) => CreateTag(NewTagInput.Text, null);
        AttachSingleLineSubmit(NewTagInput, () =>
        {
            CreateTag(NewTagInput.Text, null);
        }, () => IsEnabled && TagManagerPopup.IsOpen);

        AnyTagMode.Click += (_, _) =>
        {
            AnyTagMode.IsChecked = true;
            AllTagMode.IsChecked = false;
            UpdateFilter(filter => filter with { MatchMode = TagMatchMode.Any });
        };
        AllTagMode.Click += (_, _) =>
        {
            AnyTagMode.IsChecked = false;
            AllTagMode.IsChecked = true;
            UpdateFilter(filter => filter with { MatchMode = TagMatchMode.All });
        };
        UntaggedOnly.Click += (_, _) =>
        {
            var untaggedOnly = UntaggedOnly.IsChecked == true;
            UpdateFilter(filter => filter with
            {
                UntaggedOnly = untaggedOnly,
                SelectedTagIds = untaggedOnly ? Array.Empty<string>() : filter.SelectedTagIds
            });
        };
        CountdownAllFilter.Click += (_, _) => SetCountdownFilter(CountdownStatusFilter.All);
        CountdownActiveFilter.Click += (_, _) => SetCountdownFilter(CountdownStatusFilter.Active);
        CountdownExpiredFilter.Click += (_, _) => SetCountdownFilter(CountdownStatusFilter.Expired);
        NoteAllFilter.Click += (_, _) => SetNoteFilter(NoteStatusFilter.All);
        NoteActiveFilter.Click += (_, _) => SetNoteFilter(NoteStatusFilter.Active);
        NoteCompletedFilter.Click += (_, _) => SetNoteFilter(NoteStatusFilter.Completed);
        NoteUndatedFilter.Click += (_, _) =>
        {
            var undatedOnly = NoteUndatedFilter.IsChecked == true;
            if (undatedOnly)
            {
                SetNoteDateFilterSilently(null);
            }

            UpdateFilter(filter => filter with
            {
                UndatedNotesOnly = undatedOnly,
                NoteDate = undatedOnly ? null : filter.NoteDate
            });
        };
        NoteDateFilter.SelectedDateChanged += (_, _) =>
        {
            if (_syncingNoteDateFilter)
            {
                return;
            }

            var noteDate = NoteDateFilter.SelectedDate?.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture);
            if (noteDate is not null)
            {
                NoteUndatedFilter.IsChecked = false;
            }

            UpdateFilter(filter => filter with
            {
                NoteDate = noteDate,
                UndatedNotesOnly = noteDate is null && filter.UndatedNotesOnly
            });
        };
        ClearNoteDateFilter.Click += (_, _) =>
        {
            SetNoteDateFilterSilently(null);
            NoteUndatedFilter.IsChecked = false;
            UpdateFilter(filter => filter with { NoteDate = null, UndatedNotesOnly = false });
        };
        ClearFilterButton.Click += (_, _) => ClearFilters();
        ResetEmptyNotesFiltersButton.Click += (_, _) =>
        {
            var returnFocus = ResetEmptyNotesFiltersButton.IsKeyboardFocusWithin;
            _noteSearchDebounceTimer.Stop();
            SetNoteSearchTextSilently(string.Empty);
            _lastSyncedFilterNoteSearch = string.Empty;
            UpdateFilter(current => DesktopWorkspaceFilter.Empty with { CountdownStatus = current.CountdownStatus });
            if (returnFocus)
            {
                ReturnFocusToFilterTrigger();
            }
        };
        ResetEmptyCountdownFiltersButton.Click += (_, _) =>
        {
            var returnFocus = ResetEmptyCountdownFiltersButton.IsKeyboardFocusWithin;
            UpdateFilter(current => current with
            {
                SelectedTagIds = Array.Empty<string>(),
                MatchMode = TagMatchMode.Any,
                UntaggedOnly = false,
                CountdownStatus = CountdownStatusFilter.All
            });
            if (returnFocus)
            {
                ReturnFocusToFilterTrigger();
            }
        };
    }

    private void OnNoteSearchTextChanged()
    {
        UpdateNoteSearchClearState();
        if (_syncingNoteSearch)
        {
            return;
        }

        var currentFilter = _desktopWorkspace.Snapshot.Filter.NoteSearch ?? string.Empty;
        if (string.Equals(NoteSearch.Text, currentFilter, StringComparison.Ordinal))
        {
            _noteSearchDebounceTimer.Stop();
            return;
        }

        _noteSearchDebounceTimer.Stop();
        _noteSearchDebounceTimer.Start();
    }

    private void ApplyNoteSearchInput()
    {
        _noteSearchDebounceTimer.Stop();
        var term = NoteSearch.Text;
        var currentFilter = _desktopWorkspace.Snapshot.Filter.NoteSearch ?? string.Empty;
        if (string.Equals(term, currentFilter, StringComparison.Ordinal))
        {
            return;
        }

        UpdateFilter(filter => filter with { NoteSearch = term });
    }

    private void ClearNoteSearchFromToolbar()
    {
        _noteSearchDebounceTimer.Stop();
        SetNoteSearchTextSilently(string.Empty);
        ApplyNoteSearchInput();
        NoteSearch.Focus();
        Keyboard.Focus(NoteSearch);
    }

    private void UpdateNoteSearchClearState() =>
        ClearNoteSearchButton.Visibility = NoteSearch.Text.Length > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void SetNoteSearchTextSilently(string text)
    {
        if (string.Equals(NoteSearch.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _syncingNoteSearch = true;
        try
        {
            NoteSearch.Text = text;
        }
        finally
        {
            _syncingNoteSearch = false;
        }
    }

    private void SetNoteDateFilterSilently(DateTime? date)
    {
        if (NoteDateFilter.SelectedDate == date)
        {
            return;
        }

        _syncingNoteDateFilter = true;
        try
        {
            NoteDateFilter.SelectedDate = date;
        }
        finally
        {
            _syncingNoteDateFilter = false;
        }
    }

    private void OnWorkspaceStateChanged(object? sender, EventArgs eventArgs)
    {
        Dispatcher.Invoke(() =>
        {
            if (!IsVisible)
            {
                _needsRefresh = true;
                return;
            }

            RefreshAll();
        });
    }

    internal void RefreshBeforeShow()
    {
        if (!_needsRefresh)
        {
            return;
        }

        RefreshAll();
    }

    private void RefreshAll()
    {
        _needsRefresh = false;
        var snapshot = _desktopWorkspace.Snapshot;
        if (_countdownDragController?.IsDragging == true &&
            (snapshot.HasFilterConstraints ||
             HasCountdownStructureChanged(_renderedCountdownStructureSettings, snapshot.Settings)))
        {
            _countdownDragController.CancelDrag();
        }
        if (!_openingReminderSource && !AreFiltersEqual(snapshot.Filter, _lastRenderedFilter))
        {
            ClearReminderSourceReveal();
        }
        _lastRenderedFilter = snapshot.Filter;
        var tagSignature = BuildTagRenderSignature(snapshot.Settings.Tags);
        if (!string.Equals(tagSignature, _tagPickersRenderSignature, StringComparison.Ordinal))
        {
            _tagPickersRenderSignature = tagSignature;
            CountdownTags.SetTags(snapshot.Settings.Tags);
            NoteTags.SetTags(snapshot.Settings.Tags);
        }

        SyncNoteSearchFromFilter();
        SyncFilterControlsFromSnapshot(snapshot.Filter);
        RenderFilterTags();
        RenderTagManager();
        RenderVisibleWorkspace();
        LoadPreferences();
    }

    private void SyncNoteSearchFromFilter()
    {
        var term = _desktopWorkspace.Snapshot.Filter.NoteSearch ?? string.Empty;
        var filterChanged = !string.Equals(term, _lastSyncedFilterNoteSearch, StringComparison.Ordinal);
        if (!filterChanged)
        {
            if (_noteSearchDebounceTimer.IsEnabled)
            {
                return;
            }

            SetNoteSearchTextSilently(term);
            return;
        }

        _lastSyncedFilterNoteSearch = term;
        _noteSearchDebounceTimer.Stop();
        SetNoteSearchTextSilently(term);
    }

    private void RenderVisibleWorkspace()
    {
        if (_workspace == WorkspaceKind.Countdowns)
        {
            RenderCountdowns();
        }
        else
        {
            RenderNotes();
        }

        UpdateFilterSummary();
    }

    internal bool CanReorderCountdowns(DesktopWorkspaceSnapshot snapshot, DateTimeOffset effectiveNowUtc)
    {
        if (_workspace != WorkspaceKind.Countdowns ||
            !MainShortcutScopeIsSafe ||
            _savingCountdown ||
            _committingDelete ||
            snapshot.HasFilterConstraints ||
            _reminderSourceCountdownId is not null ||
            _editingCountdownId is not null)
        {
            return false;
        }

        var activeCount = 0;
        foreach (var record in snapshot.VisibleCountdowns)
        {
            if (record.TargetUtc > effectiveNowUtc && ++activeCount >= 2)
            {
                return true;
            }
        }

        return false;
    }

    private bool CanStartCountdownDragReorder()
    {
        var snapshot = _desktopWorkspace.Snapshot;
        return CanReorderCountdowns(snapshot, snapshot.UtcNow);
    }

    private bool CommitCountdownDragReorder(string draggedId, IReadOnlyList<string> proposedOrderedActiveIds)
    {
        var snapshot = _desktopWorkspace.Snapshot;
        var nowUtc = snapshot.UtcNow;
        var draggedRecord = snapshot.Settings.Countdowns.FirstOrDefault(record =>
            string.Equals(record.Id, draggedId, StringComparison.OrdinalIgnoreCase));
        if (draggedRecord is null || draggedRecord.TargetUtc <= nowUtc)
        {
            // 被拖倒计时在松手前已自然到期或移除：中止重排并立即刷新列表将其落回已到期区。
            _pendingCountdownRebuildAfterDrag = false;
            RenderCountdowns(nowUtc);
            RenderStatusFilterSummary();
            return false;
        }

        if (!CanReorderCountdowns(snapshot, nowUtc))
        {
            _pendingCountdownRebuildAfterDrag = false;
            RenderCountdowns(nowUtc);
            RenderStatusFilterSummary();
            return false;
        }

        var currentActiveIds = CountdownOrdering.Sort(
                snapshot.Settings.Countdowns,
                snapshot.Settings.CountdownOrderMode,
                snapshot.Settings.CustomCountdownOrderIds,
                nowUtc)
            .Where(record => record.TargetUtc > nowUtc)
            .Select(static record => record.Id)
            .ToArray();
        if (currentActiveIds.Length < 2)
        {
            _pendingCountdownRebuildAfterDrag = false;
            RenderCountdowns(nowUtc);
            RenderStatusFilterSummary();
            return false;
        }

        var activeSet = new HashSet<string>(currentActiveIds, StringComparer.OrdinalIgnoreCase);
        var resolved = new List<string>(currentActiveIds.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidateId in proposedOrderedActiveIds)
        {
            if (activeSet.Contains(candidateId) && seen.Add(candidateId))
            {
                resolved.Add(candidateId);
            }
        }

        foreach (var remainingId in currentActiveIds)
        {
            if (seen.Add(remainingId))
            {
                resolved.Add(remainingId);
            }
        }

        var activeSetShrank = currentActiveIds.Length != proposedOrderedActiveIds.Count ||
            proposedOrderedActiveIds.Any(id => !activeSet.Contains(id));
        if (resolved.SequenceEqual(currentActiveIds, StringComparer.OrdinalIgnoreCase))
        {
            if (_pendingCountdownRebuildAfterDrag || activeSetShrank)
            {
                _pendingCountdownRebuildAfterDrag = false;
                RenderCountdowns(nowUtc);
                RenderStatusFilterSummary();
            }

            return false;
        }

        var result = _desktopWorkspace.Apply(new ReorderCountdownsChange(resolved));
        if (!result.Succeeded)
        {
            SetMessage(StatusText, $"倒计时排序保存失败：{result.Error}", true);
            if (_pendingCountdownRebuildAfterDrag || activeSetShrank)
            {
                _pendingCountdownRebuildAfterDrag = false;
                RenderCountdowns(nowUtc);
                RenderStatusFilterSummary();
            }

            return false;
        }

        _pendingCountdownRebuildAfterDrag = false;
        return true;
    }

    private void OnCountdownDragReorderEnded()
    {
        var snapshot = _desktopWorkspace.Snapshot;
        if (!_pendingCountdownRebuildAfterDrag && !HasNewlyExpiredRenderedCountdown(snapshot))
        {
            return;
        }

        _pendingCountdownRebuildAfterDrag = false;
        RenderCountdowns(snapshot.UtcNow);
        RenderStatusFilterSummary();
    }

    private bool HasNewlyExpiredRenderedCountdown(DesktopWorkspaceSnapshot snapshot)
    {
        if (_countdownActiveStates.Count == 0)
        {
            return false;
        }

        var nowUtc = snapshot.UtcNow;
        foreach (var record in snapshot.Settings.Countdowns)
        {
            if (record.TargetUtc <= nowUtc &&
                _countdownActiveStates.TryGetValue(record.Id, out var wasActive) &&
                wasActive)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCountdownStructureChanged(CountdownSettings? rendered, CountdownSettings current)
    {
        if (rendered is null || ReferenceEquals(rendered, current))
        {
            return false;
        }

        if (rendered.CountdownOrderMode != current.CountdownOrderMode ||
            rendered.CustomCountdownOrderIds.Count != current.CustomCountdownOrderIds.Count ||
            rendered.Countdowns.Count != current.Countdowns.Count)
        {
            return true;
        }

        for (var i = 0; i < rendered.CustomCountdownOrderIds.Count; i++)
        {
            if (!string.Equals(
                    rendered.CustomCountdownOrderIds[i],
                    current.CustomCountdownOrderIds[i],
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        for (var i = 0; i < rendered.Countdowns.Count; i++)
        {
            var before = rendered.Countdowns[i];
            var after = current.Countdowns[i];
            if (!string.Equals(before.Id, after.Id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(before.Name, after.Name, StringComparison.Ordinal) ||
                before.TargetUtc.UtcTicks != after.TargetUtc.UtcTicks ||
                before.TagIds.Count != after.TagIds.Count)
            {
                return true;
            }

            for (var j = 0; j < before.TagIds.Count; j++)
            {
                if (!string.Equals(before.TagIds[j], after.TagIds[j], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void UpdateResetCountdownOrderButtonVisibility()
    {
        var shouldShow = _workspace == WorkspaceKind.Countdowns &&
            _desktopWorkspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom;
        var nextVisibility = shouldShow ? Visibility.Visible : Visibility.Collapsed;
        if (ResetCountdownOrderButton.Visibility == nextVisibility)
        {
            return;
        }

        var hadFocus = !shouldShow && ResetCountdownOrderButton.IsKeyboardFocused;
        var hadKeyboardFocusVisible = hadFocus &&
            FocusVisualState.GetIsKeyboardFocusVisible(ResetCountdownOrderButton);
        ResetCountdownOrderButton.Visibility = nextVisibility;
        if (hadFocus && FilterButton is { IsVisible: true, IsEnabled: true, Focusable: true })
        {
            if (hadKeyboardFocusVisible)
            {
                ReturnFocusToFilterTrigger();
                if (ReferenceEquals(Keyboard.FocusedElement, FilterButton))
                {
                    KeyboardFocusPolicy.ShowForKeyboardInput(FilterButton);
                }
            }
            else
            {
                KeyboardFocusPolicy.FocusFromPointer(FilterButton);
            }
        }
    }

    private void ResetCountdownOrder()
    {
        if (_committingResetCountdownOrder ||
            _workspace != WorkspaceKind.Countdowns ||
            _desktopWorkspace.Snapshot.Settings.CountdownOrderMode != CountdownOrderMode.Custom)
        {
            return;
        }

        _countdownDragController.CancelDrag();
        _committingResetCountdownOrder = true;
        try
        {
            var result = _desktopWorkspace.ApplyWithUndo(
                new ResetCountdownOrderChange(),
                WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(StatusText, $"恢复时间排序失败：{result.Error}", true);
            }
        }
        finally
        {
            _committingResetCountdownOrder = false;
        }
    }

    private void AttachCountdownRowReorderShortcut(Border row, string countdownId, Button edit, Button delete)
    {
        row.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled)
            {
                return;
            }

            var effectiveKey = args.Key == Key.System ? args.SystemKey : args.Key;
            if (effectiveKey is not (Key.Up or Key.Down or Key.Home) ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.Alt)
            {
                return;
            }

            var focused = Keyboard.FocusedElement;
            if (IsTextEntryFocus(focused))
            {
                return;
            }

            var focusEdit = ReferenceEquals(focused, edit) || edit.IsKeyboardFocusWithin;
            var focusDelete = !focusEdit && (ReferenceEquals(focused, delete) || delete.IsKeyboardFocusWithin);
            if (!focusEdit && !focusDelete)
            {
                return;
            }

            if (!_countdownActiveStates.TryGetValue(countdownId, out var rowWasActive) || !rowWasActive)
            {
                return;
            }

            var snapshot = _desktopWorkspace.Snapshot;
            var nowUtc = snapshot.UtcNow;
            if (_countdownDragController.IsDragging || !CanReorderCountdowns(snapshot, nowUtc))
            {
                return;
            }

            args.Handled = true;
            if (args.IsRepeat)
            {
                return;
            }

            TryKeyboardReorderCountdown(
                countdownId,
                effectiveKey,
                focusDelete ? InlineActionIntent.Delete : InlineActionIntent.Edit);
        };
    }

    private void TryKeyboardReorderCountdown(
        string countdownId,
        Key direction,
        InlineActionIntent focusIntent)
    {
        var snapshot = _desktopWorkspace.Snapshot;
        var nowUtc = snapshot.UtcNow;
        if (_countdownDragController.IsDragging || !CanReorderCountdowns(snapshot, nowUtc))
        {
            return;
        }

        var currentActiveRecords = CountdownOrdering.Sort(
                snapshot.Settings.Countdowns,
                snapshot.Settings.CountdownOrderMode,
                snapshot.Settings.CustomCountdownOrderIds,
                nowUtc)
            .Where(record => record.TargetUtc > nowUtc)
            .ToList();
        var currentIndex = currentActiveRecords.FindIndex(record =>
            string.Equals(record.Id, countdownId, StringComparison.OrdinalIgnoreCase));
        if (currentIndex < 0)
        {
            RenderCountdowns(nowUtc);
            RenderStatusFilterSummary();
            RestoreCountdownRowActionFocus(countdownId, focusIntent);
            return;
        }

        var targetIndex = direction switch
        {
            Key.Up => currentIndex - 1,
            Key.Down => currentIndex + 1,
            Key.Home => 0,
            _ => currentIndex
        };
        if (targetIndex < 0 || targetIndex >= currentActiveRecords.Count || targetIndex == currentIndex)
        {
            return;
        }

        var movedRecord = currentActiveRecords[currentIndex];
        var reorderedIds = currentActiveRecords.Select(static record => record.Id).ToList();
        reorderedIds.RemoveAt(currentIndex);
        reorderedIds.Insert(targetIndex, movedRecord.Id);

        var result = _desktopWorkspace.Apply(new ReorderCountdownsChange(reorderedIds));
        if (!result.Succeeded)
        {
            SetMessage(StatusText, $"倒计时排序保存失败：{result.Error}", true);
            RestoreCountdownRowActionFocus(movedRecord.Id, focusIntent);
            return;
        }

        RestoreCountdownRowActionFocus(movedRecord.Id, focusIntent);
        SetMessage(
            StatusText,
            $"已将「{movedRecord.Name}」移至第 {targetIndex + 1} 位（共 {reorderedIds.Count} 个未到期倒计时）。",
            isError: false);
    }

    private void RestoreCountdownRowActionFocus(string countdownId, InlineActionIntent focusIntent)
    {
        UpdateLayout();
        if (_countdownSourceRows.TryGetValue(countdownId, out var row))
        {
            row.BringIntoView();
            UpdateLayout();
        }

        var target = focusIntent == InlineActionIntent.Delete
            ? (_countdownSourceDeleteTargets.TryGetValue(countdownId, out var deleteButton)
                ? deleteButton
                : _countdownSourceFocusTargets.TryGetValue(countdownId, out var fallbackEdit) ? fallbackEdit : null)
            : (_countdownSourceFocusTargets.TryGetValue(countdownId, out var editButton)
                ? editButton
                : null);
        if (target is { IsVisible: true, IsEnabled: true, Focusable: true })
        {
            FocusManager.SetFocusedElement(this, target);
            target.Focus();
            Keyboard.Focus(target);
            KeyboardFocusPolicy.ShowForKeyboardInput(target);
        }
    }

    private void SyncHeroBadgeHighContrastOutline()
    {
        if (_countdownHeroBadge is null)
        {
            return;
        }

        _countdownHeroBadge.BorderThickness = new Thickness(ApplicationTheme.HighContrastEnabled ? 1 : 0);
        _countdownHeroBadge.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
    }

    private void RenderCountdowns(DateTimeOffset? nowUtc = null)
    {
        var snapshot = _desktopWorkspace.Snapshot;
        _lastRenderedCountdownSnapshot = snapshot;
        UpdateResetCountdownOrderButtonVisibility();
        var effectiveNowUtc = (nowUtc ?? snapshot.UtcNow).ToUniversalTime();
        if (_reminderSourceCountdownId is not null &&
            !snapshot.Settings.Countdowns.Any(countdown =>
                string.Equals(countdown.Id, _reminderSourceCountdownId, StringComparison.OrdinalIgnoreCase)))
        {
            _reminderSourceCountdownId = null;
        }

        var visibleIds = snapshot.VisibleCountdowns
            .Select(static countdown => countdown.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = _reminderSourceCountdownId is null
            ? snapshot.VisibleCountdowns
            : snapshot.AllCountdowns
                .Where(countdown =>
                    visibleIds.Contains(countdown.Id) ||
                    string.Equals(
                        countdown.Id,
                        _reminderSourceCountdownId,
                        StringComparison.OrdinalIgnoreCase))
                .ToArray();
        SetRecordCountText(RecordCountText, $"{snapshot.VisibleCountdowns.Count} 个倒计时");
        var signature = $"{snapshot.Settings.CountdownOrderMode}|{_reminderSourceCountdownId ?? string.Empty}||" + string.Join(
            "|",
            records.Select(record =>
                $"{record.Id}:{record.Name}:{record.TargetUtc.UtcTicks}:{string.Join(',', record.TagIds)}:{record.TargetUtc > effectiveNowUtc}:{snapshot.Settings.Preferences.DisplayPrecision}"));
        var tagSignature = BuildTagRenderSignature(snapshot.Settings.Tags);
        var shouldRebuild = !string.Equals(
            signature,
            _countdownRenderSignature,
            StringComparison.Ordinal);
        if (_countdownDragController.IsDragging)
        {
            if (shouldRebuild)
            {
                _pendingCountdownRebuildAfterDrag = true;
            }

            foreach (var record in records)
            {
                if (_countdownRemainingTexts.TryGetValue(record.Id, out var remaining))
                {
                    SetCountdownRemainingText(remaining, CountdownFormatting.FormatRemaining(
                        record.TargetUtc,
                        effectiveNowUtc,
                        snapshot.Settings.Preferences.DisplayPrecision));
                }
            }

            return;
        }

        _renderedCountdownStructureSettings = snapshot.Settings;

        if (records.Count == 0)
        {
            if (shouldRebuild)
            {
                _countdownDragController.ClearDropSettleAnimation();
                var (hadFocusInEditor, previousFocused) = DetachInlineCountdownEditorBeforeClear();
                CountdownRowsWereRebuiltForValidation = true;
                CountdownRowRebuildGenerationForValidation++;
                _countdownRenderSignature = signature;
                CountdownRows.Children.Clear();
                _countdownSourceRows.Clear();
                _countdownSourceFocusTargets.Clear();
                _countdownSourceDeleteTargets.Clear();
                _countdownHeroBadge = null;
                _countdownRemainingTexts.Clear();
                _countdownTagChips.Clear();
                _countdownActiveStates.Clear();
                ReattachInlineCountdownEditorAfterRebuild(hadFocusInEditor, previousFocused);
            }

            _countdownTagRenderSignature = tagSignature;
            var hasSavedCountdowns = snapshot.Settings.Countdowns.Count > 0;
            var emptyState = CountdownEmptyStatePresentation(hasSavedCountdowns);
            var isFirstUse = !hasSavedCountdowns;
            if (CountdownEmptyStateContent.Visibility != Visibility.Visible)
                CountdownEmptyStateContent.Visibility = Visibility.Visible;
            var nextMascotVisibility = isFirstUse && !ApplicationTheme.HighContrastEnabled
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (CountdownEmptyMascot.Visibility != nextMascotVisibility)
                CountdownEmptyMascot.Visibility = nextMascotVisibility;
            if (AutomationProperties.GetLiveSetting(EmptyCountdownMessage) != AutomationLiveSetting.Polite)
                AutomationProperties.SetLiveSetting(EmptyCountdownMessage, AutomationLiveSetting.Polite);
            UiAccessibility.Announce(EmptyCountdownMessage, emptyState.Message);
            if (EmptyCountdownMessage.Visibility != Visibility.Visible)
                EmptyCountdownMessage.Visibility = Visibility.Visible;
            if (emptyState.Hint is { } countdownHint &&
                !string.Equals(EmptyCountdownHint.Text, countdownHint, StringComparison.Ordinal))
            {
                EmptyCountdownHint.Text = countdownHint;
            }

            var nextHintVisibility = emptyState.Hint is not null
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (EmptyCountdownHint.Visibility != nextHintVisibility)
                EmptyCountdownHint.Visibility = nextHintVisibility;
            var nextGuideVisibility = emptyState.ShowGuide
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (AddEmptyCountdownButton.Visibility != nextGuideVisibility)
                AddEmptyCountdownButton.Visibility = nextGuideVisibility;
            var nextResetVisibility = emptyState.ShowReset
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (ResetEmptyCountdownFiltersButton.Visibility != nextResetVisibility)
                ResetEmptyCountdownFiltersButton.Visibility = nextResetVisibility;
            return;
        }
        if (!shouldRebuild)
        {
            var refreshTags = !string.Equals(
                tagSignature,
                _countdownTagRenderSignature,
                StringComparison.Ordinal);
            if (refreshTags)
            {
                _countdownTagRenderSignature = tagSignature;
            }

            foreach (var record in records)
            {
                if (_countdownRemainingTexts.TryGetValue(record.Id, out var remaining))
                {
                    SetCountdownRemainingText(remaining, CountdownFormatting.FormatRemaining(
                        record.TargetUtc,
                        effectiveNowUtc,
                        snapshot.Settings.Preferences.DisplayPrecision));
                }

                if (refreshTags && _countdownTagChips.TryGetValue(record.Id, out var tagChips))
                {
                    PopulateTagChips(tagChips, record.TagIds);
                }
            }

            CountdownEmptyStateContent.Visibility = Visibility.Collapsed;
            CountdownEmptyMascot.Visibility = Visibility.Collapsed;
            EmptyCountdownMessage.Visibility = Visibility.Collapsed;
            EmptyCountdownHint.Visibility = Visibility.Collapsed;
            AddEmptyCountdownButton.Visibility = Visibility.Collapsed;
            ResetEmptyCountdownFiltersButton.Visibility = Visibility.Collapsed;
            return;
        }

        var focusedRevealedCountdownId =
            _reminderSourceCountdownId is not null &&
            Keyboard.FocusedElement is Button { Tag: string focusedId } &&
            string.Equals(focusedId, _reminderSourceCountdownId, StringComparison.OrdinalIgnoreCase) &&
            _countdownSourceFocusTargets.TryGetValue(focusedId, out var focusedEditButton) &&
            ReferenceEquals(Keyboard.FocusedElement, focusedEditButton)
                ? focusedId
                : null;
        _countdownDragController.ClearDropSettleAnimation();
        var (hadInlineFocus, previousInlineFocused) = DetachInlineCountdownEditorBeforeClear();
        CountdownRowsWereRebuiltForValidation = true;
        CountdownRowRebuildGenerationForValidation++;
        _countdownRenderSignature = signature;
        _countdownTagRenderSignature = tagSignature;
        CountdownRows.Children.Clear();
        _countdownSourceRows.Clear();
        _countdownSourceFocusTargets.Clear();
        _countdownSourceDeleteTargets.Clear();
        _countdownHeroBadge = null;
        _countdownRemainingTexts.Clear();
        _countdownTagChips.Clear();
        _countdownActiveStates.Clear();
        CountdownEmptyStateContent.Visibility = Visibility.Collapsed;
        CountdownEmptyMascot.Visibility = Visibility.Collapsed;
        EmptyCountdownMessage.Visibility = Visibility.Collapsed;
        EmptyCountdownHint.Visibility = Visibility.Collapsed;
        AddEmptyCountdownButton.Visibility = Visibility.Collapsed;
        ResetEmptyCountdownFiltersButton.Visibility = Visibility.Collapsed;

        for (var recordIndex = 0; recordIndex < records.Count; recordIndex++)
        {
            var record = records[recordIndex];
            var active = record.TargetUtc > effectiveNowUtc;
            var isPrimary = recordIndex == 0;
            // #364：主角视觉只给首条未到期；剩余数字仍保留原 recordIndex 主/次语义。
            var isHero = isPrimary && active;
            var edit = InlineActionButton.Create(
                this, InlineActionSurface.MainRow, InlineActionIntent.Edit, record.Id, $"编辑倒计时 {record.Name}");
            edit.Click += OnEditCountdown;
            var delete = InlineActionButton.Create(
                this, InlineActionSurface.MainRow, InlineActionIntent.Delete, record.Id, $"删除倒计时 {record.Name}", "倒计时");
            SuppressRepeatActivation(delete);
            delete.Click += OnDeleteCountdown;
            AlignRowCommands(edit, delete);
            // #247：主阅读轴与辅助带之间按 8px 基准间距分开；辅助带与动作取同一上边距，两者中线保持一致。
            var bandGap = (double)FindResource("SpacingUnit");
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, bandGap, 0, 0)
            };
            actions.Children.Add(edit);
            actions.Children.Add(delete);

            // 月日占左边的固定槽，标题与标签各自在余量和命令之前换行。
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(CountdownRemainingColumnWidth),
                MinWidth = CountdownRemainingColumnWidth,
                MaxWidth = CountdownRemainingColumnWidth
            });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = isHero ? 57 : 36 });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var inset = isHero ? 0 : 88;
            if (!isHero)
            {
                var date = ChinaStandardTime.ToBeijingTime(record.TargetUtc);
                var month = new TextBlock { Text = $"{date.Month} 月", FontSize = 13, TextAlignment = TextAlignment.Center };
                var day = new TextBlock { Text = $"{date.Day:00}", FontSize = 26, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
                month.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                day.SetResourceReference(TextBlock.ForegroundProperty, active ? "BodyBrush" : "MutedBrush");
                day.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
                var stamp = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                    Width = 66, Padding = new Thickness(0, 0, 14, 0), BorderThickness = new Thickness(0, 0, 1, 0),
                    Child = new StackPanel { Children = { month, day } }, IsHitTestVisible = false
                };
                stamp.SetResourceReference(Border.BorderBrushProperty, "MainCoastEdgeBrush");
                Grid.SetRowSpan(stamp, 2);
                layout.Children.Add(stamp);
            }
            var name = new TextBlock
            {
                Uid = "CountdownRowTitleText",
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.None,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = isHero ? 24 : 18,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal
            };
            ColorEmojiText.SetText(name, record.Name);
            name.SetResourceReference(TextBlock.ForegroundProperty, active ? "InkBrush" : "MutedBrush");
            // #148：「超期待！」徽章只挂距离下班主项；管理窗口不渲染距离下班条目。
            // #364：「最近期待」直接跟在标题文本后；横向标题宿主不挤压固定剩余时间列。
            var title = new DockPanel
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(inset, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var remaining = new TextBlock
            {
                Margin = new Thickness(CountdownRemainingLeftMargin, 0, 0, 0),
                TextAlignment = TextAlignment.Right,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None,
                FontSize = CountdownRemainingBaseFontSize,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = CountdownRemainingColumnWidth - CountdownRemainingLeftMargin,
                Opacity = 0,
                IsHitTestVisible = false
            };
            remaining.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
            var remainingValue = CountdownFormatting.FormatRemaining(
                record.TargetUtc,
                effectiveNowUtc,
                snapshot.Settings.Preferences.DisplayPrecision);
            var blocksHost = new MainCountdownBlocksHost
            {
                Surface = new Grid
                {
                    Width = CountdownRemainingColumnWidth,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                },
                IsPrimary = isPrimary
            };
            remaining.Tag = blocksHost;
            SetCountdownRemainingText(remaining, remainingValue);
            remaining.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
            // #148：到期剩余文字不得用删除红/强调轨色当字。
            // 主项到期回落主项数字色，次项到期回落正文色；「已到期」文案继续显示。
            remaining.SetResourceReference(
                TextBlock.ForegroundProperty,
                active ? "BodyBrush" : isPrimary ? "PrimaryCountdownNumberBrush" : "BodyBrush");
            var deadline = new TextBlock
            {
                Uid = "CountdownRowDeadlineText",
                Text = $"{DateDisplay.Deadline(record.TargetUtc)} 截止",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = (double)FindResource("TypeCaptionFontSize")
            };
            deadline.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Typography.SetNumeralAlignment(deadline, FontNumeralAlignment.Tabular);
            // 截止列宽随内容；标签芯片在其余宽度内先折行再省略，与截止共用辅助带中线。
            var tagChips = CreateTagChips(record.TagIds);
            tagChips.VerticalAlignment = VerticalAlignment.Center;
            tagChips.Margin = new Thickness(bandGap, 0, 0, 0);
            var band = new Grid
            {
                Uid = "CountdownRowAuxiliaryBand",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(inset, bandGap, 0, 0)
            };
            band.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            band.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(tagChips, 1);
            if (isHero)
            {
                var badgeText = new TextBlock
                {
                    Text = snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom
                        ? "优先关注"
                        : "最近期待",
                    TextWrapping = TextWrapping.NoWrap,
                    FontSize = (double)FindResource("TypeCaptionFontSize"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                badgeText.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
                var badge = new Border
                {
                    Child = badgeText,
                    Margin = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(3, 2, 3, 2),
                    IsHitTestVisible = false,
                    Focusable = false,
                    VerticalAlignment = VerticalAlignment.Center
                };
                badge.SetResourceReference(Border.BackgroundProperty, "MainCoastTintBrush");
                badge.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
                _countdownHeroBadge = badge;
                SyncHeroBadgeHighContrastOutline();
                DockPanel.SetDock(badge, Dock.Right);
                title.Children.Add(badge);
            }
            title.Children.Add(name);
            band.Children.Add(deadline);
            band.Children.Add(tagChips);
            Grid.SetColumn(remaining, 1);
            Grid.SetColumn(blocksHost.Surface, 1);
            Grid.SetRow(band, 1);
            Grid.SetRow(actions, 1);
            Grid.SetColumn(actions, 1);
            layout.Children.Add(title);
            layout.Children.Add(remaining);
            layout.Children.Add(blocksHost.Surface);
            layout.Children.Add(band);
            layout.Children.Add(actions);
            var card = Card(layout, isHero ? "MainPrimaryCountdownGradientBrush" : active ? "CardBrush" : "MainCoastExpiredBrush");
            card.MinHeight = isHero ? 158 : 100;
            card.Margin = new Thickness(0, 0, 0, isHero ? 16 : 8);
            card.Padding = new Thickness(23, 6, 11, 6);
            layout.VerticalAlignment = VerticalAlignment.Center;
            CountdownDragReorderController.SetCardMetadata(card, record.Id, active);
            AttachRowDeleteShortcut(card, delete);
            AttachCountdownRowReorderShortcut(card, record.Id, edit, delete);
            _countdownSourceRows[record.Id] = card;
            _countdownSourceFocusTargets[record.Id] = edit;
            _countdownSourceDeleteTargets[record.Id] = delete;
            _countdownRemainingTexts[record.Id] = remaining;
            _countdownTagChips[record.Id] = tagChips;
            _countdownActiveStates[record.Id] = active;
            if (string.Equals(
                    record.Id,
                    _reminderSourceCountdownId,
                    StringComparison.OrdinalIgnoreCase))
            {
                card.BorderThickness = new Thickness(2);
                card.Padding = new Thickness(22, 5, 10, 5);
                card.SetResourceReference(Border.BorderBrushProperty, "ActiveBrush");
                UiAccessibility.Name(card, $"当前提醒来源倒计时：{record.Name}");
            }

            CountdownRows.Children.Add(card);
        }

        ReattachInlineCountdownEditorAfterRebuild(hadInlineFocus, previousInlineFocused);
        if (!hadInlineFocus &&
            focusedRevealedCountdownId is not null &&
            _countdownSourceFocusTargets.TryGetValue(focusedRevealedCountdownId, out var restoredEdit))
        {
            FocusManager.SetFocusedElement(this, restoredEdit);
            restoredEdit.Focus();
            Keyboard.Focus(restoredEdit);
        }
    }

    private (bool HadFocusInEditor, IInputElement? PreviousFocused) DetachInlineCountdownEditorBeforeClear()
    {
        var hadFocus = CountdownEditorSurface.IsKeyboardFocusWithin;
        var previousFocused = hadFocus ? Keyboard.FocusedElement : null;
        if (ReferenceEquals(CountdownEditorSurface.Parent, CountdownRows))
        {
            CountdownRows.Children.Remove(CountdownEditorSurface);
        }

        return (hadFocus, previousFocused);
    }

    private void ReattachInlineCountdownEditorAfterRebuild(bool hadFocusInEditor, IInputElement? previousFocused)
    {
        if (_editingCountdownId is null)
        {
            return;
        }

        SyncCountdownEditorHost();
        if (hadFocusInEditor && previousFocused is UIElement { IsVisible: true, IsEnabled: true } element)
        {
            Keyboard.Focus(element);
        }
    }

    private void SetCountdownRemainingText(TextBlock textBlock, string text)
    {
        var blocksHost = textBlock.Tag as MainCountdownBlocksHost;
        var dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // #240：剩余文本与 DPI 都未变时整拍跳过，分格与承载可访问名称的文字都不动。
        if (blocksHost is not null &&
            blocksHost.DpiScale == dpiScale &&
            string.Equals(blocksHost.LastRenderedText, text, StringComparison.Ordinal))
        {
            return;
        }

        textBlock.Text = text;
        if (blocksHost is not null)
        {
            UpdateMainCountdownBlocks(blocksHost, text, dpiScale);
        }
        textBlock.FontSize = CountdownRemainingBaseFontSize;
        var availableWidth = CountdownRemainingColumnWidth - CountdownRemainingLeftMargin;
        var dpi = VisualTreeHelper.GetDpi(textBlock);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            textBlock.FlowDirection,
            new Typeface(
                textBlock.FontFamily,
                textBlock.FontStyle,
                textBlock.FontWeight,
                textBlock.FontStretch),
            CountdownRemainingBaseFontSize,
            Brushes.Black,
            dpi.PixelsPerDip);
        var requiredWidth = formatted.WidthIncludingTrailingWhitespace +
            Math.Max(0, formatted.OverhangTrailing) +
            2 / dpi.DpiScaleX;
        if (requiredWidth <= availableWidth)
        {
            return;
        }

        var fitted = Math.Floor(
            CountdownRemainingBaseFontSize * availableWidth / requiredWidth * 4) / 4;
        textBlock.FontSize = Math.Max(CountdownRemainingMinimumFontSize, fitted);
    }

    // #240：分格形状（分格数、单位与每格位数）与 DPI 不变时保留分格与数值实例，只改数值文字；
    // 否则按现有排版与适配算法重建。
    private void UpdateMainCountdownBlocks(MainCountdownBlocksHost host, string remaining, double dpiScale)
    {
        var pairs = MainCountdownBlockRenderer.ParseMainRemainingPairs(remaining);
        if (host.DpiScale == dpiScale &&
            pairs is { Count: > 0 } &&
            pairs.Count == host.Values.Count &&
            string.Equals(host.ShapeKey, RemainingPair.ShapeKey(pairs, remaining), StringComparison.Ordinal))
        {
            for (var index = 0; index < pairs.Count; index++)
            {
                host.Values[index].Text = pairs[index].Value;
            }

            host.LastRenderedText = remaining;
            return;
        }

        CountdownRemainingBlocksBuildCountForValidation++;
        MainCountdownBlockRenderer.Render(this, host, remaining);
    }

    private void RenderNotes(
        DateTimeOffset? nowUtc = null,
        bool skipUnchanged = false,
        bool animateStatusReveal = false,
        bool immediateSegmentIndicator = false)
    {
        var snapshot = _desktopWorkspace.Snapshot;
        var effectiveNowUtc = (nowUtc ?? snapshot.UtcNow).ToUniversalTime();
        _lastRenderedNoteMinuteUtc = effectiveNowUtc.UtcDateTime.Ticks / TimeSpan.TicksPerMinute;
        if (_reminderSourceNoteId is not null)
        {
            var revealedNote = snapshot.AllNotes.FirstOrDefault(note =>
                string.Equals(note.Id, _reminderSourceNoteId, StringComparison.OrdinalIgnoreCase));
            if (revealedNote is null || (!_reminderSourceNoteWasCompleted && revealedNote.IsCompleted))
            {
                _reminderSourceNoteId = null;
                _reminderSourceNoteWasCompleted = false;
            }
        }

        var visibleIds = snapshot.VisibleNotes
            .Select(static note => note.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var records = _reminderSourceNoteId is null
            ? snapshot.VisibleNotes
            : snapshot.AllNotes
                .Where(note =>
                    visibleIds.Contains(note.Id) ||
                    string.Equals(note.Id, _reminderSourceNoteId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        // 数据/筛选事件照常重绘；分钟 tick 保留行控件，只就地更新日期与提醒摘要。
        var timeSignature = System.Text.Json.JsonSerializer.Serialize(new
        {
            RevealNoteId = _reminderSourceNoteId,
            Entries = records.Select(note => new
            {
                note.Id,
                DateLabel = FormatNoteDateLabel(note.Date, effectiveNowUtc),
                Details = FormatNoteDetails(snapshot.Settings, note, effectiveNowUtc)
            })
        });
        if (skipUnchanged && string.Equals(timeSignature, _noteTimeRenderSignature, StringComparison.Ordinal))
        {
            return;
        }

        _noteTimeRenderSignature = timeSignature;
        if (skipUnchanged && string.Equals(_renderedNoteRevealId, _reminderSourceNoteId, StringComparison.Ordinal))
        {
            foreach (var note in records)
            {
                if (_noteReminderSummaryTexts.TryGetValue(note.Id, out var summary))
                {
                    summary.Text = FormatNoteDetails(snapshot.Settings, note, effectiveNowUtc);
                    AutomationProperties.SetName(summary, $"便签卡提醒摘要：{summary.Text}");
                }
            }
            foreach (var refreshDate in _noteDateRefreshers)
            {
                refreshDate(effectiveNowUtc);
            }
            return;
        }

        _renderedNoteRevealId = _reminderSourceNoteId;
        _noteCompletionExit?.Dispose();
        _noteCompletionExit = null;
        var (hadInlineNoteFocus, previousInlineNoteFocused) = DetachInlineNoteEditorBeforeClear();
        ActiveNoteRows.Children.Clear();
        CompletedNoteRows.Children.Clear();
        _noteCompletionBoxes.Clear();
        _noteSourceRows.Clear();
        _noteSourceFocusTargets.Clear();
        _noteReminderSummaryTexts.Clear();
        _noteDateRefreshers.Clear();
        var visibleActiveCount = snapshot.VisibleNotes.Count(note => !note.IsCompleted);
        var visibleCompletedCount = snapshot.VisibleNotes.Count - visibleActiveCount;
        var active = records.Where(note => !note.IsCompleted).ToArray();
        var completed = records.Where(note => note.IsCompleted).ToArray();
        var revealNoteId = _reminderSourceNoteId;
        var revealCompleted = revealNoteId is not null &&
            completed.Any(note =>
                string.Equals(note.Id, revealNoteId, StringComparison.OrdinalIgnoreCase));
        SetRecordCountText(RecordCountText, $"{visibleActiveCount} 个待办");
        AddNotesGroupedByDay(ActiveNoteRows, active, isCompleted: false, effectiveNowUtc, revealNoteId);
        AddNotesGroupedByDay(CompletedNoteRows, completed, isCompleted: true, effectiveNowUtc, revealNoteId);
        var activeCountText = visibleActiveCount.ToString(CultureInfo.InvariantCulture);
        var completedCountText = visibleCompletedCount.ToString(CultureInfo.InvariantCulture);
        var countsChanged = ActiveNotesCount.Text != activeCountText ||
            CompletedNotesCount.Text != completedCountText;
        ActiveNotesCount.Text = activeCountText;
        CompletedNotesCount.Text = completedCountText;
        var showCompleted = revealNoteId is not null ? revealCompleted : _completedSegmentSelected;
        ApplyNotesSegmentState(
            showCompleted,
            visibleActiveCount,
            visibleCompletedCount,
            hasActiveRows: active.Length > 0,
            hasCompletedRows: completed.Length > 0,
            countsChanged,
            animateStatusReveal,
            immediateSegmentIndicator);

        var showEmpty = (showCompleted ? completed.Length : active.Length) == 0;
        var isFirstUse = snapshot.Settings.Notes.Count == 0;
        var emptyState = NoteEmptyStatePresentation(
            !isFirstUse,
            snapshot.Settings.Notes.Any(note => note.IsCompleted == showCompleted),
            showCompleted);
        NotesEmptyStateContent.Visibility = showEmpty
            ? Visibility.Visible
            : Visibility.Collapsed;
        NotesEmptyMascot.Visibility = isFirstUse && !ApplicationTheme.HighContrastEnabled
            ? Visibility.Visible
            : Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(EmptyNotesMessage, AutomationLiveSetting.Polite);
        UiAccessibility.Announce(EmptyNotesMessage, emptyState.Message);
        EmptyNotesMessage.Visibility = showEmpty
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (emptyState.Hint is { } noteHint)
        {
            EmptyNotesHint.Text = noteHint;
        }

        EmptyNotesHint.Visibility = showEmpty && emptyState.Hint is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
        AddEmptyNoteButton.Visibility = showEmpty && emptyState.ShowGuide
            ? Visibility.Visible
            : Visibility.Collapsed;
        ResetEmptyNotesFiltersButton.Visibility = showEmpty && emptyState.ShowReset
            ? Visibility.Visible
            : Visibility.Collapsed;
        ReattachInlineNoteEditorAfterRebuild(hadInlineNoteFocus, previousInlineNoteFocused);
    }

    private (bool HadFocusInEditor, IInputElement? PreviousFocused) DetachInlineNoteEditorBeforeClear()
    {
        var hadFocus = NoteEditorCard.IsKeyboardFocusWithin;
        var previousFocused = hadFocus ? Keyboard.FocusedElement : null;
        if (NoteEditorCard.Parent is Panel parent && !ReferenceEquals(parent, NotesWorkspaceBody))
        {
            parent.Children.Remove(NoteEditorCard);
        }

        return (hadFocus, previousFocused);
    }

    private void ReattachInlineNoteEditorAfterRebuild(bool hadFocusInEditor, IInputElement? previousFocused)
    {
        SyncNoteEditorHost();
        if (hadFocusInEditor && previousFocused is UIElement { IsVisible: true, IsEnabled: true } element)
        {
            Keyboard.Focus(element);
        }
    }

    private void SelectNotesSegment(bool showCompleted, bool animate = false, bool immediateIndicator = false)
    {
        ClearReminderSourceReveal();
        _completedSegmentSelected = showCompleted;
        RenderNotes(animateStatusReveal: animate, immediateSegmentIndicator: immediateIndicator);
    }

    private void ApplyNotesSegmentState(
        bool showCompleted,
        int activeCount,
        int completedCount,
        bool hasActiveRows,
        bool hasCompletedRows,
        bool countsChanged,
        bool animateReveal,
        bool immediateIndicator)
    {
        _displayedCompletedNotes = showCompleted;
        ActiveNotesSegment.IsChecked = !showCompleted;
        CompletedNotesSegment.IsChecked = showCompleted;
        UpdateNotesSegmentIndicator(showCompleted, immediate: countsChanged || immediateIndicator);
        HeightRevealMotion.SetExpanded(
            ActiveNoteRowsReveal,
            !showCompleted && hasActiveRows,
            immediate: !animateReveal);
        HeightRevealMotion.SetExpanded(
            CompletedNoteRowsReveal,
            showCompleted && hasCompletedRows,
            immediate: !animateReveal);
        SetNoteStatusSegmentState(ActiveNotesSegment, "未完成", activeCount);
        SetNoteStatusSegmentState(CompletedNotesSegment, "已完成", completedCount);
        UpdateNoteSelection();
    }

    private void UpdateWorkspaceTabIndicator(bool immediate)
    {
        _workspaceTabIndicator.MoveTo(
            _workspace == WorkspaceKind.Countdowns ? CountdownTab : NotesTab,
            immediate);
    }

    private void UpdateNotesSegmentIndicator(bool showCompleted, bool immediate = false)
    {
        _notesSegmentIndicator.MoveTo(
            showCompleted ? CompletedNotesSegment : ActiveNotesSegment,
            immediate);
    }

    private static void SetNoteStatusSegmentState(
        ToggleButton segment,
        string status,
        int count)
    {
        AutomationProperties.SetName(segment, $"查看{status}便签，共 {count} 条");
    }

    private (double Top, double Bottom)? NoteListContentSpan(Visual presenter)
    {
        var sections = (_displayedCompletedNotes ? CompletedNoteRows : ActiveNoteRows).Children;
        return sections.Count == 0 ? null : ScrollContextHint.LayoutSpan(presenter,
            (FrameworkElement)sections[0], ((NoteDateSection)sections[^1]).LastContent);
    }

    // 日期轨道延伸到卡片外边距，不能用轨道底端判断最后一条便签是否仍被裁切。
    private sealed class NoteDateSection(Button heading, StackPanel cards) : Grid
    {
        internal FrameworkElement LastContent =>
            cards.IsVisible && cards.Children.Count > 0 ? (FrameworkElement)cards.Children[^1] : heading;
    }

    private void AddNotesGroupedByDay(
        Panel target,
        IReadOnlyList<NoteRecord> notes,
        bool isCompleted,
        DateTimeOffset nowUtc,
        string? revealNoteId = null)
    {
        var visibleIndex = 0;
        foreach (var group in notes.GroupBy(note => note.Date, StringComparer.Ordinal))
        {
            var isFirstSection = target.Children.Count == 0;
            var groupedNotes = group.ToArray();
            var dateLabel = FormatNoteDateLabel(group.Key, nowUtc);
            var sectionKey = (IsCompleted: isCompleted, Date: group.Key);
            var sectionContent = new StackPanel { Uid = "NoteDateRows" };
            var sectionRows = new Border { Uid = "NoteDateRowsReveal", Child = sectionContent };
            foreach (var note in groupedNotes)
            {
                sectionContent.Children.Add(CreateNoteRow(note, nowUtc, visibleIndex++));
            }

            var isExpanded = !_collapsedNoteDateSections.Contains(sectionKey) ||
                (revealNoteId is not null &&
                 groupedNotes.Any(note =>
                     string.Equals(note.Id, revealNoteId, StringComparison.OrdinalIgnoreCase)));
            var chevronRotation = new RotateTransform(isExpanded ? 0 : -90);
            var sectionToggle = new Button
            {
                Uid = "NoteDateDisclosure",
                Tag = group.Key ?? string.Empty,
                Margin = new Thickness(0, 0, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = (Style)MainContentProjection.FindResource("MainNoteDateDisclosureButton"),
                Content = CreateNoteDateDisclosureContent(
                    dateLabel,
                    groupedNotes.Length,
                    isCompleted,
                    chevronRotation)
            };
            SetNoteDateSectionState(
                sectionToggle,
                sectionRows,
                chevronRotation,
                dateLabel,
                groupedNotes.Length,
                isCompleted,
                isExpanded);
            DisclosureMotion.Bind(sectionToggle, animate =>
            {
                if (_reminderSourceNoteId is not null)
                {
                    var wasTemporarilyExpanded =
                        _collapsedNoteDateSections.Contains(sectionKey) &&
                        sectionRows.Visibility == Visibility.Visible;
                    _reminderSourceNoteId = null;
                    _reminderSourceNoteWasCompleted = false;
                    if (!wasTemporarilyExpanded)
                    {
                        var toggledExpand = _collapsedNoteDateSections.Remove(sectionKey);
                        if (!toggledExpand)
                        {
                            _collapsedNoteDateSections.Add(sectionKey);
                        }
                    }

                    RenderNotes();
                    return;
                }

                var expand = _collapsedNoteDateSections.Remove(sectionKey);
                if (!expand)
                {
                    _collapsedNoteDateSections.Add(sectionKey);
                }

                SetNoteDateSectionState(
                    sectionToggle,
                    sectionRows,
                    chevronRotation,
                    dateLabel,
                    groupedNotes.Length,
                    isCompleted,
                    expand,
                    animate);
                if (_editingNoteId is not null)
                {
                    SyncNoteEditorHost();
                }

                UpdateNoteSelection();
            });
            var dateText = ((Grid)sectionToggle.Content).Children.OfType<TextBlock>()
                .Single(text => text.Uid == "NoteDateLabel");
            _noteDateRefreshers.Add(currentUtc =>
            {
                dateLabel = FormatNoteDateLabel(group.Key, currentUtc);
                dateText.Text = dateLabel;
                SetNoteDateSectionState(sectionToggle, sectionRows, chevronRotation, dateLabel,
                    groupedNotes.Length, isCompleted, sectionRows.Visibility == Visibility.Visible);
            });

            var timeline = new Grid
            {
                Uid = "NoteDateTimeline",
                Width = 22
            };
            var timelineLine = new Border
            {
                Uid = "NoteTimelineLine",
                Width = 1,
                Margin = new Thickness(0, isFirstSection ? 16 : 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            timelineLine.SetResourceReference(Border.BackgroundProperty, "NoteTimelineBrush");
            var timelineNode = new WpfEllipse
            {
                Uid = "NoteTimelineNode",
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 12, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                StrokeThickness = 2
            };
            timelineNode.SetResourceReference(
                System.Windows.Shapes.Shape.FillProperty,
                "CanvasBrush");
            timelineNode.SetResourceReference(
                System.Windows.Shapes.Shape.StrokeProperty,
                isCompleted ? "NoteCompletedRailBrush" : "NoteActiveRailBrush");
            timeline.Children.Add(timelineLine);
            timeline.Children.Add(timelineNode);

            var content = new StackPanel();
            content.Children.Add(sectionToggle);
            content.Children.Add(sectionRows);

            var section = new NoteDateSection(sectionToggle, sectionContent)
            {
                Uid = "NoteDateTimelineSection",
                // #153：日期章节间距消费 §13.3 SpacingBlockGap（12，§5 日期章节 12px 节奏）。
                Margin = new Thickness(0, 0, 0, (double)FindResource("SpacingBlockGap"))
            };
            NoteCompletionExit.SetCompletionIdentity(section, NoteCompletionExit.DateIdentity(group.Key));
            section.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            section.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(content, 1);
            section.Children.Add(timeline);
            section.Children.Add(content);
            target.Children.Add(section);
        }
    }

    private Grid CreateNoteDateDisclosureContent(
        string dateLabel,
        int noteCount,
        bool isCompleted,
        RotateTransform chevronRotation)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Uid = "NoteDateLabel",
            Text = dateLabel,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = (double)FindResource("TypeBodyFontSize"),
            FontWeight = FontWeights.SemiBold
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        var count = new TextBlock
        {
            Uid = "NoteDateCount",
            Text = $"{noteCount} 条",
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            Typography =
            {
                NumeralAlignment = FontNumeralAlignment.Tabular
            }
        };
        count.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var chevron = new WpfPath
        {
            Uid = "NoteDateChevron",
            Width = 9,
            Height = 6,
            Margin = new Thickness(10, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Data = IconGeometries.Resolve(this, IconGeometries.ChevronDown),
            RenderTransform = chevronRotation,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Stretch = Stretch.Uniform,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        chevron.SetResourceReference(
            System.Windows.Shapes.Shape.StrokeProperty,
            isCompleted ? "MutedBrush" : "BodyBrush");

        Grid.SetColumn(count, 1);
        Grid.SetColumn(chevron, 2);
        content.Children.Add(label);
        content.Children.Add(count);
        content.Children.Add(chevron);
        return content;
    }

    private static string FormatNoteDateLabel(string? dateValue, DateTimeOffset nowUtc)
    {
        if (dateValue is null)
        {
            return DateDisplay.NoteGroup(null, nowUtc);
        }

        if (!DateTime.TryParseExact(
                dateValue,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return dateValue;
        }

        return DateDisplay.NoteGroup(DateOnly.FromDateTime(date), nowUtc);
    }

    private static void SetNoteDateSectionState(
        Button toggle,
        FrameworkElement rows,
        RotateTransform chevronRotation,
        string dateLabel,
        int noteCount,
        bool isCompleted,
        bool isExpanded,
        bool animateChevron = false)
    {
        var action = isExpanded ? "收起" : "展开";
        var status = isCompleted ? "已完成" : "未完成";
        var expansion = isExpanded ? "当前展开" : "当前收起";
        DisclosureMotion.MoveTo(toggle, chevronRotation, isExpanded ? 0 : -90, animateChevron);
        toggle.ToolTip = $"{action}{dateLabel}的{status}便签";
        AutomationProperties.SetName(
            toggle,
            $"{action}{expansion}的{dateLabel}的{status}便签，共 {noteCount} 条");
        AutomationProperties.SetHelpText(toggle, expansion);
        HeightRevealMotion.SetExpanded(rows, isExpanded, immediate: !animateChevron);
    }

    private FrameworkElement CreateNoteRow(NoteRecord note, DateTimeOffset nowUtc, int visibleIndex)
    {
        // #249：便签卡围绕内容组织为三列——完成勾选、内容列、右上动作槽。内容列自上而下连续排列正文、提醒摘要与标签；
        // 勾选框、正文首行与编辑/删除在 33 DIP 首行带内共用同一中线，动作槽顶对齐，不随正文高度移动。
        var completion = UiAccessibility.Name(
            new CheckBox
            {
                IsChecked = note.IsCompleted,
                Tag = note.Id,
                // 28×28 命中槽以上边距在首行带内居中，可见勾选框中线落在正文首行与动作的中线上；
                // 控件本身仍是 28×28，命中区与槽位合同（MainCheckboxHitCoversSlot）不变。
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, (RowActionMinHeight - NoteCompletionHitSlot) / 2, 7, 0),
                Style = (Style)MainContentProjection.FindResource("MainNoteCompletionCheck")
            },
            note.IsCompleted ? $"恢复便签 {note.Text}" : $"完成便签 {note.Text}");
        completion.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (ReferenceEquals(_keyboardCompletionCheckBox, completion))
            {
                _keyboardCompletionCheckBox = null;
            }
        };
        completion.LostKeyboardFocus += (_, _) =>
        {
            if (ReferenceEquals(_keyboardCompletionCheckBox, completion))
            {
                _keyboardCompletionCheckBox = null;
            }
        };
        completion.Unloaded += (_, _) =>
        {
            if (ReferenceEquals(_keyboardCompletionCheckBox, completion))
            {
                _keyboardCompletionCheckBox = null;
            }
        };
        completion.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key is not (Key.Space or Key.Enter) ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None)
            {
                return;
            }

            if (args.IsRepeat)
            {
                args.Handled = true;
                return;
            }

            _keyboardCompletionCheckBox = completion;
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                completion.IsChecked = !(completion.IsChecked == true);
            }
        };
        completion.Checked += OnNoteCompletionChanged;
        completion.Unchecked += OnNoteCompletionChanged;
        _noteCompletionBoxes[note.Id] = completion;

        var edit = InlineActionButton.Create(
            this, InlineActionSurface.MainRow, InlineActionIntent.Edit, note.Id, $"编辑便签 {note.Text}");
        edit.Uid = "NoteRowEdit";
        edit.Click += OnEditNote;
        var delete = InlineActionButton.Create(
            this, InlineActionSurface.MainRow, InlineActionIntent.Delete, note.Id, $"删除便签 {note.Text}", "便签");
        SuppressRepeatActivation(delete);
        delete.Click += OnDeleteNote;
        AlignRowCommands(edit, delete);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top
        };
        actions.Children.Add(edit);
        actions.Children.Add(delete);

        // 内容列右缘留 SpacingUnit，加上动作自带的 4 DIP 左间距，内容与动作槽相隔 12。
        var content = new StackPanel { Margin = new Thickness(0, 0, (double)FindResource("SpacingUnit"), 0) };
        var noteText = new TextBlock
        {
            Uid = "NoteRowBodyText",
            FontSize = NoteCardBodyFontSize,
            TextWrapping = TextWrapping.Wrap,
            // #391：主阅读正文 16 DIP / 23 行高，与 34 DIP 行内命令共用首行中线。
            LineHeight = NoteCardBodyLineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            // #249/#391：首行在 34 DIP 首行带内居中。
            Margin = new Thickness(0, (RowActionMinHeight - NoteCardBodyLineHeight) / 2, 0, 0),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        ColorEmojiText.SetText(noteText, note.Text);
        if (note.IsCompleted)
        {
            noteText.SetResourceReference(TextBlock.TextDecorationsProperty, "CompletedNoteStrikeDecoration");
        }
        noteText.SetResourceReference(
            TextBlock.ForegroundProperty,
            note.IsCompleted ? "MutedBrush" : "InkBrush");
        content.Children.Add(noteText);
        var details = FormatNoteDetails(_desktopWorkspace.Snapshot.Settings, note, nowUtc);
        if (!string.IsNullOrWhiteSpace(details))
        {
            var detailText = new TextBlock
            {
                Text = details,
                // #249/#391：摘要随内容列宽度换行，保持 13 DIP 紧凑信息行高 18，时钟图标对齐首行。
                TextWrapping = TextWrapping.Wrap,
                LineHeight = NoteCardDetailLineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            };
            // #227：摘要不得大于正文，仍保留真实 DIP 可读下限。
            detailText.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
            detailText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            AutomationProperties.SetAutomationId(detailText, NoteCardReminderSummaryAutomationId);
            UiAccessibility.Name(detailText, $"便签卡提醒摘要：{details}");
            _noteReminderSummaryTexts[note.Id] = detailText;
            var clockGlyph = CreateNoteRowGlyph(
                IconGeometries.Clock,
                "MutedBrush");
            var detailRow = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            detailRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            detailRow.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(detailText, 1);
            detailRow.Children.Add(clockGlyph);
            detailRow.Children.Add(detailText);
            content.Children.Add(detailRow);
        }

        // #249：标签紧跟正文与提醒摘要、与正文左对齐，在内容列内先折行再省略（#153）；
        // 不再占用与正文争宽的独立中列，也不贴近右侧动作。
        var tagChips = CreateTagChips(note.TagIds, rowGap: NoteCardTagRowGap);
        if (tagChips.Children.Count > 0)
        {
            tagChips.Margin = new Thickness(0, NoteCardTagTopGap - NoteCardTagRowGap, 0, 0);
            content.Children.Add(tagChips);
        }

        var cardPadding = (double)FindResource("SpacingCardPadding");
        var sheen = CreateNotePaperSheen(cardPadding);
        Grid.SetColumnSpan(sheen, 3);
        Panel.SetZIndex(sheen, -1);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(content, 1);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(sheen);
        grid.Children.Add(completion);
        grid.Children.Add(content);
        grid.Children.Add(actions);
        var card = NoteCard(grid, note.IsCompleted || visibleIndex % 2 == 1);
        NoteCompletionExit.SetCompletionIdentity(card, NoteCompletionExit.NoteIdentity(note.Id));
        AttachNoteSelection(card, note);
        card.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Delete || MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None ||
                !MainShortcutScopeIsSafe || IsTextEntryFocus(Keyboard.FocusedElement)) return;
            args.Handled = true;
            if (args.IsRepeat) return;
            if (card.IsKeyboardFocused && _selectedNoteIds.Contains(note.Id)) OnDeleteSelectedNotes(this, args);
            else delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        _noteSourceRows[note.Id] = card;
        _noteSourceFocusTargets[note.Id] = edit;
        if (string.Equals(note.Id, _reminderSourceNoteId, StringComparison.OrdinalIgnoreCase))
        {
            // #249：来源强调边界加粗 1 DIP，内边距同步收 1 DIP，内容与动作槽不随强调位移。
            card.BorderThickness = new Thickness(2);
            card.Padding = new Thickness(cardPadding - 1);
            card.SetResourceReference(Border.BorderBrushProperty, "ActiveBrush");
            sheen.Visibility = Visibility.Collapsed;
            UiAccessibility.Name(card, $"当前提醒来源便签：{note.Text}；{(_selectedNoteIds.Contains(note.Id) ? "已选择" : "未选择")}");
        }

        return card;
    }

    private Border CreateNotePaperSheen(double cardPadding)
    {
        var topGlint = new Border
        {
            Height = 1,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.White,
            IsHitTestVisible = false,
            Focusable = false
        };
        var bottomWarmReflect = new Border
        {
            Height = 1,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Focusable = false
        };
        bottomWarmReflect.SetResourceReference(Border.BackgroundProperty, "MainCoastWarmEdgeBrush");
        var trimHost = new Grid
        {
            IsHitTestVisible = false,
            Focusable = false
        };
        trimHost.Children.Add(topGlint);
        trimHost.Children.Add(bottomWarmReflect);
        return new Border
        {
            Uid = "NotePaperSheen",
            Child = trimHost,
            Margin = new Thickness(-cardPadding),
            CornerRadius = new CornerRadius(7),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            IsHitTestVisible = false,
            Focusable = false,
            SnapsToDevicePixels = true,
            Visibility = ApplicationTheme.HighContrastEnabled ? Visibility.Collapsed : Visibility.Visible
        };
    }

    private WpfPath CreateNoteRowGlyph(string geometryKey, string brushKey)
    {
        const double size = 13;
        var glyph = new WpfPath
        {
            Width = size,
            Height = size,
            // #249/#391：摘要可换行，图标顶对齐并居中在摘要首行（行高 NoteCardDetailLineHeight）上。
            Margin = new Thickness(0, (NoteCardDetailLineHeight - size) / 2, 5, 0),
            Data = IconGeometries.Resolve(this, geometryKey),
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Top
        };
        glyph.SetResourceReference(WpfPath.StrokeProperty, brushKey);
        return glyph;
    }

    private static string FormatNoteDetails(NoteRecord note, DateTimeOffset nowUtc)
        => FormatNoteDetails(
            CountdownSettings.Empty with { Notes = new[] { note } },
            note,
            nowUtc);

    private static string FormatNoteDetails(
        CountdownSettings settings,
        NoteRecord note,
        DateTimeOffset nowUtc)
    {
        if (note.ReminderRules.Count == 0)
        {
            return string.Empty;
        }

        if (note.ReminderRules.Count == 1 &&
            note.ReminderRules[0] is AbsoluteOnceReminderRule once)
        {
            if (settings.ReminderStates.TryGetValue(once.Id, out var state) &&
                state.HandledThroughUtc >= once.ScheduledUtc)
            {
                return "已提醒";
            }

            var suffix = note.IsCompleted ? "（已暂停）" : string.Empty;
            return $"一次提醒 {DateDisplay.Deadline(once.ScheduledUtc)}{suffix}";
        }

        if (note.ReminderRules.Count == 1 &&
            note.ReminderRules[0] is FixedIntervalReminderRule repeating)
        {
            var fixedNext = ReminderSchedule.GetNextDueUtc(settings, note, nowUtc);
            if (note.IsCompleted)
            {
                return $"每 {repeating.Interval.Minutes} 分钟（已暂停）";
            }

            return $"下次 {DateDisplay.Deadline(fixedNext!.Value)} · 每 {repeating.Interval.Minutes} 分钟";
        }

        var summary = note.ReminderRules.Count == 1 ? "日历重复" : $"{note.ReminderRules.Count} 条提醒";
        var nextReminder = ReminderSchedule.GetNextDueUtc(
            settings,
            note,
            nowUtc);
        if (note.IsCompleted)
        {
            return $"{summary}（已暂停）";
        }

        return nextReminder is null
            ? summary
            : $"下次 {DateDisplay.Deadline(nextReminder.Value)} · {summary}";
    }

    private const string CountdownTimeFormatErrorMessage = "截止时刻请使用 HH:mm:ss。";
    private const string CountdownDuplicateNameErrorMessage = "已存在同名倒计时，请换一个名称。";
    private const string CountdownPastDateErrorMessage = "截止日期必须晚于当前北京时间。";
    private const string CountdownPastTimeErrorMessage = "截止时刻必须晚于当前北京时间。";
    private const long CountdownDoubleCommitWindowMs = 300;

    private void OnCountdownTimeTextChanged()
    {
        if (!_loadingCountdownEditor)
        {
            _lastCountdownCommitTick = 0;
        }

        OnCountdownTargetFieldsChanged();
        if (TimeInputBehavior.TryParseStrict(CountdownTime.Text, TimeInputFormat.HourMinuteSecond, out _))
        {
            ClearCountdownFieldError(CountdownTimeError);
            if (CountdownDateError.Text.Contains("相对提醒", StringComparison.Ordinal))
            {
                ClearCountdownFieldError(CountdownDateError);
            }
        }
    }

    private void ValidateCountdownTimeOnBlur()
    {
        if (_loadingCountdownEditor || !CountdownTime.IsVisible)
        {
            return;
        }

        if (!TimeInputBehavior.TryParseStrict(CountdownTime.Text, TimeInputFormat.HourMinuteSecond, out _))
        {
            ShowCountdownValidationError(CountdownTimeError, CountdownTimeFormatErrorMessage, CountdownTime);
        }
        else
        {
            ClearCountdownFieldError(CountdownTimeError);
        }
    }

    private void SaveCountdown()
    {
        if (_savingCountdown)
        {
            return;
        }

        if (_editingCountdownId is null &&
            _lastCountdownCommitTick != 0 &&
            Environment.TickCount64 - _lastCountdownCommitTick <= CountdownDoubleCommitWindowMs &&
            string.IsNullOrEmpty(CountdownName.Text))
        {
            return;
        }

        _savingCountdown = true;
        try
        {
            SaveCountdownCore();
        }
        finally
        {
            _savingCountdown = false;
        }
    }

    private void SaveCountdownCore()
    {
        // #151/#328/#390：校验按字段拆开；错误完整出现在对应字段下方并聚焦第一个无效控件；
        // 唯一错误行不再固定高度裁切或省略（XAML 侧已去除 MaxHeight/TextTrimming）。
        ClearCountdownFieldErrors();
        var validations = new List<(TextBlock Error, string Message, Control Source)>();
        var trimmedName = CountdownName.Text.Trim();
        if (trimmedName.Length == 0)
        {
            validations.Add((CountdownNameError, "请先填写倒计时名称。", CountdownName));
        }
        else if (_desktopWorkspace.Snapshot.Settings.Countdowns.Any(item =>
                     !string.Equals(item.Id, _editingCountdownId, StringComparison.OrdinalIgnoreCase) &&
                     StringComparer.OrdinalIgnoreCase.Equals(item.Name, trimmedName)))
        {
            validations.Add((CountdownNameError, CountdownDuplicateNameErrorMessage, CountdownName));
        }

        if (CountdownDate.SelectedDate is null)
        {
            validations.Add((CountdownDateError, "请选择截止日期。", CountdownDate));
        }

        var hasValidTime = TimeInputBehavior.TryParseStrict(
            CountdownTime.Text,
            TimeInputFormat.HourMinuteSecond,
            out var targetTime);
        if (!hasValidTime)
        {
            validations.Add((CountdownTimeError, CountdownTimeFormatErrorMessage, CountdownTime));
        }

        if (validations.Count > 0)
        {
            if (!hasValidTime)
            {
                SetCountdownEditorExpanded(true);
            }

            foreach (var (error, message, source) in validations)
            {
                ShowCountdownValidationError(error, message, source);
            }

            SetMessage(CountdownMessage, validations[0].Message, true);
            FocusCountdownControl(validations[0].Source);
            return;
        }

        var target = CountdownFormatting.ToUtc(
            CountdownDate.SelectedDate!.Value,
            targetTime.Hours,
            targetTime.Minutes,
            targetTime.Seconds);
        var nowUtc = _desktopWorkspace.Clock.UtcNow.ToUniversalTime();
        var existing = _editingCountdownId is null
            ? null
            : _desktopWorkspace.Snapshot.Settings.Countdowns.FirstOrDefault(item =>
                string.Equals(item.Id, _editingCountdownId, StringComparison.OrdinalIgnoreCase));

        if (target <= nowUtc)
        {
            var beijingNow = ChinaStandardTime.ToBeijingTime(nowUtc);
            var targetBeijing = ChinaStandardTime.ToBeijingTime(target);
            var isPastDate = targetBeijing.Date < beijingNow.Date;
            var deadlineErrorBlock = isPastDate ? CountdownDateError : CountdownTimeError;
            var deadlineErrorMessage = isPastDate ? CountdownPastDateErrorMessage : CountdownPastTimeErrorMessage;
            var deadlineControl = (Control)(isPastDate ? CountdownDate : CountdownTime);

            // 兼容 #221：若同时存在新建/修改的过期 FirstDue 提醒，展开提醒并打开规则窗定位 FirstDue，仍绝不提交过期目标。
            var ruleCheck = _countdownReminderRules.Count > 0
                ? ReminderRuleEditing.ValidateCountdownRules(
                    existing?.ReminderRules ?? Array.Empty<ReminderRule>(),
                    _countdownReminderRules,
                    target,
                    nowUtc)
                : null;

            if (!isPastDate || ruleCheck is { Succeeded: false, ErrorTarget: ReminderRuleEditingErrorTarget.FirstDue })
            {
                SetCountdownEditorExpanded(true);
            }

            ShowCountdownValidationError(deadlineErrorBlock, deadlineErrorMessage, deadlineControl);
            SetMessage(CountdownMessage, deadlineErrorMessage, true);
            if (ruleCheck is { Succeeded: false, ErrorTarget: ReminderRuleEditingErrorTarget.FirstDue })
            {
                SetMessage(CountdownMessage, $"保存失败：{ruleCheck.Error}", true);
                OpenCountdownReminderRulesEditor(ruleCheck.ErrorTarget, ruleCheck.Error);
            }

            FocusCountdownControl(deadlineControl);
            return;
        }

        var editingIdBeforeSave = _editingCountdownId;
        var hadFocusInEditor = CountdownEditorSurface.IsKeyboardFocusWithin;
        var result = _desktopWorkspace.Apply(new SaveCountdownChange(
            editingIdBeforeSave,
            CountdownName.Text,
            target,
            CountdownTags.SelectedTagIds.ToArray(),
            _countdownReminderRules));
        if (!result.Succeeded)
        {
            if (result.ReminderRuleErrorTarget == ReminderRuleEditingErrorTarget.RelativeOffset)
            {
                SetCountdownEditorExpanded(true);
                var dateMovedEarlier = existing is not null &&
                    CountdownDate.SelectedDate!.Value.Date < ChinaStandardTime.ToBeijingTime(existing.TargetUtc).Date;
                var errorBlock = dateMovedEarlier ? CountdownDateError : CountdownTimeError;
                var errorControl = (Control)(dateMovedEarlier ? CountdownDate : CountdownTime);
                ShowCountdownValidationError(errorBlock, result.Error, errorControl);
                SetMessage(CountdownMessage, result.Error, true);
                FocusCountdownControl(errorControl);
                return;
            }

            if (result.ReminderRuleErrorTarget != ReminderRuleEditingErrorTarget.None)
            {
                SetMessage(CountdownMessage, $"保存失败：{result.Error}", true);
                SetCountdownEditorExpanded(true);
                OpenCountdownReminderRulesEditor(
                    result.ReminderRuleErrorTarget,
                    result.Error);
                return;
            }

            if (result.Error.Contains("重复的倒计时", StringComparison.Ordinal))
            {
                ShowCountdownValidationError(CountdownNameError, CountdownDuplicateNameErrorMessage, CountdownName);
                SetMessage(CountdownMessage, CountdownDuplicateNameErrorMessage, true);
                FocusCountdownControl(CountdownName);
                return;
            }

            SetMessage(CountdownMessage, $"保存失败：{result.Error}", true);
            return;
        }

        _lastCountdownCommitTick = Environment.TickCount64;
        SetMessage(StatusText, "倒计时已保存。", false);
        ResetCountdownEditor();
        if (_reminderSourceCountdownId is not null)
        {
            _reminderSourceCountdownId = null;
            RenderCountdowns();
        }
        RestoreFocusAfterCountdownExit(editingIdBeforeSave, hadFocusInEditor);
    }

    private void FocusCountdownControl(Control control)
    {
        UpdateLayout();
        control.BringIntoView();
        if (control is WpfUiDatePicker datePicker)
        {
            datePicker.FocusCalendarTrigger();
            return;
        }

        control.Focus();
        Keyboard.Focus(control);
    }

    private void RestoreFocusAfterCountdownExit(string? exitedEditingId, bool hadFocusInEditor)
    {
        if (exitedEditingId is not null)
        {
            UpdateLayout();
            if (_countdownSourceFocusTargets.TryGetValue(exitedEditingId, out var editButton) &&
                editButton.IsVisible && editButton.IsEnabled)
            {
                if (_countdownSourceRows.TryGetValue(exitedEditingId, out var row))
                {
                    row.BringIntoView();
                }

                editButton.Focus();
                Keyboard.Focus(editButton);
                return;
            }
        }

        if (hadFocusInEditor || Keyboard.FocusedElement is null)
        {
            CountdownName.Focus();
            Keyboard.Focus(CountdownName);
        }
    }

    private void SaveNote()
    {
        if (_savingNote)
        {
            return;
        }

        if (_editingNoteId is null &&
            _lastNoteCommitTick != 0 &&
            Environment.TickCount64 - _lastNoteCommitTick <= NoteDoubleCommitWindowMs &&
            string.IsNullOrEmpty(NoteText.Text))
        {
            return;
        }

        _savingNote = true;
        try
        {
            SaveNoteCore();
        }
        finally
        {
            _savingNote = false;
        }
    }

    private void SaveNoteCore()
    {
        var existing = _editingNoteId is null
            ? null
            : _desktopWorkspace.Snapshot.Settings.Notes
                .FirstOrDefault(note => note.Id == _editingNoteId);
        ClearNoteFieldErrors();
        var validations = new List<(TextBlock Error, string Message, Control Source)>();
        if (string.IsNullOrWhiteSpace(NoteText.Text))
        {
            validations.Add((NoteTextError, "请先写下便签内容。", NoteText));
        }

        if (NoteDate.SelectedDate is null)
        {
            if (existing is null)
            {
                validations.Add((NoteDateError, "请选择便签日期，当前草稿已保留。", NoteDate));
            }
            else if (existing.Date is not null)
            {
                validations.Add((NoteDateError, "该便签已设置日期，不能清空日期保存，当前草稿已保留。", NoteDate));
            }
        }

        if (validations.Count > 0)
        {
            foreach (var (error, message, source) in validations)
            {
                ShowNoteValidationError(error, message, source);
            }

            SetMessage(NoteMessage, validations[0].Message, true);
            FocusNoteControl(validations[0].Source);
            return;
        }

        var editingIdBeforeSave = _editingNoteId;
        var hadFocusInEditor = NoteEditorCard.IsKeyboardFocusWithin;
        var result = _desktopWorkspace.Apply(new SaveNoteChange(
            editingIdBeforeSave,
            NoteText.Text,
            NoteDate.SelectedDate,
            existing?.IsCompleted ?? false,
            NoteTags.SelectedTagIds.ToArray(),
            _noteReminderRules));
        if (!result.Succeeded)
        {
            SetMessage(NoteMessage, $"保存失败：{result.Error}", true);
            UpdateLayout();
            NoteMessage.BringIntoView();
            if (result.ReminderRuleErrorTarget != ReminderRuleEditingErrorTarget.None)
            {
                OpenNoteReminderRulesEditor(
                    result.ReminderRuleErrorTarget,
                    result.Error);
            }
            return;
        }

        _lastNoteCommitTick = Environment.TickCount64;
        SetMessage(StatusText, "便签已保存。", false);
        ResetNoteEditor();
        if (_reminderSourceNoteId is not null)
        {
            _reminderSourceNoteId = null;
            _reminderSourceNoteWasCompleted = false;
            RenderNotes();
        }
        RestoreFocusAfterNoteExit(editingIdBeforeSave, hadFocusInEditor);
    }

    private void FocusNoteControl(Control control)
    {
        UpdateLayout();
        control.BringIntoView();
        if (control is WpfUiDatePicker datePicker)
        {
            datePicker.FocusCalendarTrigger();
            return;
        }

        control.Focus();
        Keyboard.Focus(control);
    }

    private void RestoreFocusAfterNoteExit(string? exitedEditingId, bool hadFocusInEditor)
    {
        if (exitedEditingId is not null)
        {
            UpdateLayout();
            if (_noteSourceFocusTargets.TryGetValue(exitedEditingId, out var editButton) &&
                editButton.IsVisible && editButton.IsEnabled)
            {
                if (_noteSourceRows.TryGetValue(exitedEditingId, out var row))
                {
                    row.BringIntoView();
                }

                editButton.Focus();
                Keyboard.Focus(editButton);
                return;
            }
        }

        if (hadFocusInEditor || Keyboard.FocusedElement is null)
        {
            NoteText.Focus();
            Keyboard.Focus(NoteText);
        }
    }

    private const string InvalidMonthlySalaryFormatError = "月薪格式无效。";
    private const string NegativeMonthlySalaryError = "月薪不能小于 0。";
    private const string WorkStartFormatErrorMessage = "上班时间请使用 HH:mm。";
    private const string WorkEndFormatErrorMessage = "下班时间请使用 HH:mm。";
    private const string WorkTimeOrderErrorMessage = "下班时间必须晚于上班时间。";

    private void ConfigureMonthlySalaryNumericInput()
    {
        DecimalNumericInputBehavior.SetMinimum(MonthlySalary, 0m);
        DecimalNumericInputBehavior.SetMaximum(MonthlySalary, decimal.MaxValue);
        DecimalNumericInputBehavior.SetStep(MonthlySalary, 1m);
        DecimalNumericInputBehavior.SetDecimalPlaces(MonthlySalary, 2);
        DecimalNumericInputBehavior.SetFormatString(MonthlySalary, "N2");
        DecimalNumericInputBehavior.SetRequireFocusForMouseWheel(MonthlySalary, true);
        DecimalNumericInputBehavior.SetFormatOnLostFocus(MonthlySalary, true);
        DecimalNumericInputBehavior.SetIsEnabled(MonthlySalary, true);
    }

    private void ValidateMonthlySalaryImmediate()
    {
        if (_loadingPreferences || string.IsNullOrEmpty(MonthlySalary.Text))
        {
            ClearPreferenceFieldError(MonthlySalaryError);
            return;
        }

        if (!DecimalNumericInputBehavior.TryParseDecimal(MonthlySalary.Text, out var salary))
        {
            ShowPreferenceFieldError(MonthlySalaryError, InvalidMonthlySalaryFormatError, MonthlySalary);
            return;
        }

        if (salary < 0m)
        {
            ShowPreferenceFieldError(MonthlySalaryError, NegativeMonthlySalaryError, MonthlySalary);
            return;
        }

        ClearPreferenceFieldError(MonthlySalaryError);
    }

    private void OnWorkStartTextChanged()
    {
        MarkSettingsDraftDirty();
        if (TimeInputBehavior.TryParseStrict(WorkStart.Text, TimeInputFormat.HourMinute, out var start))
        {
            ClearPreferenceFieldError(WorkStartError);
            if (TimeInputBehavior.TryParseStrict(WorkEnd.Text, TimeInputFormat.HourMinute, out var end) &&
                end > start &&
                string.Equals(WorkEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(WorkEndError);
            }
        }
    }

    private void OnWorkEndTextChanged()
    {
        MarkSettingsDraftDirty();
        if (TimeInputBehavior.TryParseStrict(WorkEnd.Text, TimeInputFormat.HourMinute, out var end))
        {
            if (!TimeInputBehavior.TryParseStrict(WorkStart.Text, TimeInputFormat.HourMinute, out var start) ||
                end > start ||
                !string.Equals(WorkEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(WorkEndError);
            }
        }
    }

    private void ValidateWorkStartOnBlur()
    {
        if (_loadingPreferences ||
            !PreferencesPopup.IsOpen ||
            PopupMotionBehavior.IsClosing(PreferencesPopup) ||
            !WorkStart.IsVisible)
        {
            return;
        }

        if (!TimeInputBehavior.TryParseStrict(WorkStart.Text, TimeInputFormat.HourMinute, out var workStart))
        {
            ShowPreferenceFieldError(WorkStartError, WorkStartFormatErrorMessage, WorkStart);
            return;
        }

        ClearPreferenceFieldError(WorkStartError);
        if (TimeInputBehavior.TryParseStrict(WorkEnd.Text, TimeInputFormat.HourMinute, out var workEnd))
        {
            if (workEnd <= workStart)
            {
                ShowPreferenceFieldError(WorkEndError, WorkTimeOrderErrorMessage, WorkEnd);
            }
            else if (string.Equals(WorkEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(WorkEndError);
            }
        }
    }

    private void ValidateWorkEndOnBlur()
    {
        if (_loadingPreferences ||
            !PreferencesPopup.IsOpen ||
            PopupMotionBehavior.IsClosing(PreferencesPopup) ||
            !WorkEnd.IsVisible)
        {
            return;
        }

        if (!TimeInputBehavior.TryParseStrict(WorkEnd.Text, TimeInputFormat.HourMinute, out var workEnd))
        {
            ShowPreferenceFieldError(WorkEndError, WorkEndFormatErrorMessage, WorkEnd);
            return;
        }

        if (TimeInputBehavior.TryParseStrict(WorkStart.Text, TimeInputFormat.HourMinute, out var workStart) &&
            workEnd <= workStart)
        {
            ShowPreferenceFieldError(WorkEndError, WorkTimeOrderErrorMessage, WorkEnd);
            return;
        }

        ClearPreferenceFieldError(WorkEndError);
    }

    private void SavePreferences()
    {
        // #151/#329/#313：偏好格式与上下班顺序错误收集全部出错字段、挂接错误边框、镜像首错到底栏并聚焦首个出错字段。
        ClearPreferenceFieldErrors();
        var validations = new List<(TextBlock Field, string Message, Control Source)>();
        if (!DecimalNumericInputBehavior.TryParseDecimal(MonthlySalary.Text, out var salary))
        {
            validations.Add((MonthlySalaryError, InvalidMonthlySalaryFormatError, MonthlySalary));
        }
        else if (salary < 0m)
        {
            validations.Add((MonthlySalaryError, NegativeMonthlySalaryError, MonthlySalary));
        }

        var workStartValid = TimeInputBehavior.TryParseStrict(
            WorkStart.Text,
            TimeInputFormat.HourMinute,
            out var workStart);
        if (!workStartValid)
        {
            validations.Add((WorkStartError, WorkStartFormatErrorMessage, WorkStart));
        }

        var workEndValid = TimeInputBehavior.TryParseStrict(
            WorkEnd.Text,
            TimeInputFormat.HourMinute,
            out var workEnd);
        if (!workEndValid)
        {
            validations.Add((WorkEndError, WorkEndFormatErrorMessage, WorkEnd));
        }
        else if (workStartValid && workEnd <= workStart)
        {
            validations.Add((WorkEndError, WorkTimeOrderErrorMessage, WorkEnd));
        }

        if (validations.Count > 0)
        {
            foreach (var (field, message, source) in validations)
            {
                ShowPreferenceFieldError(field, message, source);
            }

            SetMessage(StatusText, validations[0].Message, true);
            validations[0].Source.Focus();
            if (PreferencesPopup.IsOpen && (IsActive || IsKeyboardFocusWithin || PreferencesPopup.IsKeyboardFocusWithin))
            {
                Keyboard.Focus(validations[0].Source);
            }

            return;
        }

        var precision = DisplayPrecision.SelectedIndex switch
        {
            0 => "Day",
            1 => "Hour",
            2 => "Minute",
            _ => "Second"
        };
        var result = _desktopWorkspace.Apply(new SavePreferencesChange(
            precision,
            salary,
            workStart,
            workEnd));
        if (!result.Succeeded)
        {
            var saveError = $"设置保存失败：{result.Error}";
            SetFieldError(PreferencesSaveError, saveError);
            SetMessage(StatusText, saveError, true);
            if (PreferencesPopup.IsOpen && !PreferencesPopup.IsKeyboardFocusWithin &&
                (IsActive || IsKeyboardFocusWithin))
            {
                SavePreferencesButton.Focus();
                Keyboard.Focus(SavePreferencesButton);
            }

            return;
        }

        _settingsDraftDirty = false;
        LoadPreferences();
        SetMessage(StatusText, "设置已保存", false);
    }

    private void CancelPreferences()
    {
        // #362：只有显式取消回滚；Esc 与 StaysOpen=False 的层外轻触仍由原生命周期保留草稿。
        _settingsDraftDirty = false;
        LoadPreferences();
        ClearPreferenceFieldErrors();
        if (ColorEmojiText.GetSourceText(StatusText).StartsWith("设置保存失败：", StringComparison.Ordinal))
        {
            SetMessage(StatusText, string.Empty, isError: false);
        }

        PopupMotionBehavior.Close(PreferencesPopup, immediate: true);
        Activate();
        FocusManager.SetFocusedElement(this, PreferencesButton);
        PreferencesButton.Focus();
        Keyboard.Focus(PreferencesButton);
    }

    private void OnEditCountdown(object sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        var record = _desktopWorkspace.Snapshot.Settings.Countdowns.First(item => item.Id == id);
        BeginEditCountdown(record);
    }

    private void BeginEditCountdown(CountdownRecord record)
    {
        _countdownDragController.CancelDrag();
        if (_reminderSourceCountdownId is not null &&
            !string.Equals(_reminderSourceCountdownId, record.Id, StringComparison.OrdinalIgnoreCase))
        {
            _reminderSourceCountdownId = null;
            RenderCountdowns();
        }

        _lastCountdownCommitTick = 0;
        _loadingCountdownEditor = true;
        try
        {
            var beijing = ChinaStandardTime.ToBeijingTime(record.TargetUtc);
            _editingCountdownId = record.Id;
            _editingCountdownOriginalName = record.Name;
            CountdownName.Text = record.Name;
            CountdownDate.SelectedDate = beijing.Date;
            TimeInputBehavior.SetValue(CountdownTime, new TimeSpan(beijing.Hour, beijing.Minute, beijing.Second));
            CountdownTags.SetSelection(record.TagIds);
            _countdownReminderRules = Array.AsReadOnly(record.ReminderRules.ToArray());
            SyncCountdownReminderModeFromRules();
            CountdownEditorTitle.Text = "编辑倒计时";
            SyncCountdownEditorHost();
            SetCountdownEditorExpanded(true);
            ClearCountdownFieldErrors();
            UiAccessibility.Announce(CountdownMessage, string.Empty);
        }
        finally
        {
            _loadingCountdownEditor = false;
        }

        UpdateLayout();
        if (_countdownSourceRows.TryGetValue(record.Id, out var editedRow))
        {
            editedRow.BringIntoView();
        }

        CountdownEditorSurface.BringIntoView();
        CountdownName.Focus();
        Keyboard.Focus(CountdownName);
        CountdownName.CaretIndex = CountdownName.Text.Length;
    }

    private void CancelCountdownEditAndRestoreFocus()
    {
        _lastCountdownCommitTick = 0;
        var cancelledId = _editingCountdownId;
        var hadFocus = CountdownEditorSurface.IsKeyboardFocusWithin;
        ResetCountdownEditor();
        if (_reminderSourceCountdownId is not null)
        {
            _reminderSourceCountdownId = null;
            RenderCountdowns();
        }
        if (cancelledId is not null)
        {
            RestoreFocusAfterCountdownExit(cancelledId, hadFocus);
        }
    }

    private void OnDeleteCountdown(object sender, RoutedEventArgs eventArgs)
    {
        if (_committingDelete || sender is not Button { Tag: string id })
        {
            return;
        }

        var record = _desktopWorkspace.Snapshot.Settings.Countdowns.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (record is null)
        {
            return;
        }

        var focus = Keyboard.FocusedElement as UIElement ?? sender as UIElement;
        _committingDelete = true;
        try
        {
            if (new ConfirmationDialog(
                    this,
                    "删除倒计时",
                    DeleteConfirmationCopy.For(record.Name)).ShowDialog() != true)
            {
                RestoreDeleteFocusIfReachable(focus, isNote: false, id);
                return;
            }

            var result = _desktopWorkspace.ApplyWithUndo(new DeleteCountdownChange(id), WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(StatusText, $"删除失败：{result.Error}", true);
                RestoreDeleteFocusIfReachable(focus, isNote: false, id);
            }
        }
        finally
        {
            _committingDelete = false;
        }
    }

    private void OnEditNote(object sender, RoutedEventArgs eventArgs)
    {
        if (sender is not Button { Tag: string id })
        {
            return;
        }

        var note = _desktopWorkspace.Snapshot.Settings.Notes.First(item => item.Id == id);
        LoadNoteIntoEditor(note);
    }

    internal void LoadNoteIntoEditor(NoteRecord note)
    {
        if (_reminderSourceNoteId is not null &&
            !string.Equals(_reminderSourceNoteId, note.Id, StringComparison.OrdinalIgnoreCase))
        {
            _reminderSourceNoteId = null;
            _reminderSourceNoteWasCompleted = false;
            RenderNotes();
        }

        _lastNoteCommitTick = 0;
        _loadingNoteEditor = true;
        try
        {
            ClearNoteFieldErrors();
            UiAccessibility.Announce(NoteMessage, string.Empty);
            _editingNoteId = note.Id;
            _editingNoteOriginalPreview = note.Text;
            NoteEditorTitle.Visibility = Visibility.Visible;
            NoteText.Text = note.Text;
            _settingDefaultDate = true;
            NoteDate.SelectedDate = note.Date is null
                ? null
                : DateTime.ParseExact(note.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            _settingDefaultDate = false;
            _noteDateDirty = true;
            NoteTags.SetSelection(note.TagIds);
            _noteReminderRules = Array.AsReadOnly(note.ReminderRules.ToArray());
            UpdateNoteReminderRulesSummary();
            SaveNoteButton.Content = "保存";
            SaveNoteButton.Width = 116;
            CancelNoteEdit.Visibility = Visibility.Visible;

            var isTemporarilyRevealed = string.Equals(
                _reminderSourceNoteId,
                note.Id,
                StringComparison.OrdinalIgnoreCase);
            var persisted = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item =>
                string.Equals(item.Id, note.Id, StringComparison.OrdinalIgnoreCase));
            if (persisted is not null && !isTemporarilyRevealed)
            {
                var needRender = false;
                if (_collapsedNoteDateSections.Remove((persisted.IsCompleted, persisted.Date)))
                {
                    needRender = true;
                }

                if (_completedSegmentSelected != persisted.IsCompleted)
                {
                    _completedSegmentSelected = persisted.IsCompleted;
                    needRender = true;
                }

                if (needRender)
                {
                    RenderNotes();
                }
            }

            SyncNoteEditorHost();
        }
        finally
        {
            _loadingNoteEditor = false;
        }

        UpdateLayout();
        if (_noteSourceRows.TryGetValue(note.Id, out var editedRow))
        {
            editedRow.BringIntoView();
        }

        NoteEditorCard.BringIntoView();
        NoteText.Focus();
        Keyboard.Focus(NoteText);
        NoteText.CaretIndex = NoteText.Text.Length;
    }

    private void CancelNoteEditAndRestoreFocus()
    {
        _lastNoteCommitTick = 0;
        var cancelledId = _editingNoteId;
        var hadFocus = NoteEditorCard.IsKeyboardFocusWithin;
        ResetNoteEditor();
        if (_reminderSourceNoteId is not null)
        {
            _reminderSourceNoteId = null;
            _reminderSourceNoteWasCompleted = false;
            RenderNotes();
        }
        if (cancelledId is not null)
        {
            RestoreFocusAfterNoteExit(cancelledId, hadFocus);
        }
    }

    private void OnDeleteNote(object sender, RoutedEventArgs eventArgs)
    {
        if (_committingDelete || sender is not Button { Tag: string id })
        {
            return;
        }

        var note = _desktopWorkspace.Snapshot.Settings.Notes.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (note is null)
        {
            return;
        }

        var focus = Keyboard.FocusedElement as UIElement ?? sender as UIElement;
        _committingDelete = true;
        try
        {
            if (new ConfirmationDialog(
                    this,
                    "删除便签",
                    DeleteConfirmationCopy.For(note.Text)).ShowDialog() != true)
            {
                RestoreDeleteFocusIfReachable(focus, isNote: true, id);
                return;
            }

            var result = _desktopWorkspace.ApplyWithUndo(new DeleteNoteChange(id), WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(StatusText, $"删除失败：{result.Error}", true);
                RestoreDeleteFocusIfReachable(focus, isNote: true, id);
            }
        }
        finally
        {
            _committingDelete = false;
        }
    }

    private void RestoreDeleteFocusIfReachable(UIElement? originalFocus, bool isNote, string recordId)
    {
        var target = originalFocus is FrameworkElement { IsLoaded: true, IsVisible: true, IsEnabled: true, Focusable: true }
            ? originalFocus
            : FindDeleteButtonForRecord(isNote, recordId) ??
              (isNote
                  ? (_noteSourceFocusTargets.TryGetValue(recordId, out var noteEdit) ? noteEdit : null)
                  : (_countdownSourceFocusTargets.TryGetValue(recordId, out var cdEdit) ? cdEdit : null));
        if (target is { IsVisible: true, IsEnabled: true, Focusable: true })
        {
            FocusManager.SetFocusedElement(this, target);
            target.Focus();
            Keyboard.Focus(target);
        }
    }

    private Button? FindDeleteButtonForRecord(bool isNote, string recordId)
    {
        var rows = isNote ? _noteSourceRows : _countdownSourceRows;
        if (!rows.TryGetValue(recordId, out var row))
        {
            return null;
        }

        return FindVisualDeleteButton(row, recordId);

        static Button? FindVisualDeleteButton(DependencyObject root, string id)
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var index = 0; index < count; index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                if (child is Button button &&
                    string.Equals(button.Content?.ToString(), "删除", StringComparison.Ordinal) &&
                    string.Equals(button.Tag as string, id, StringComparison.OrdinalIgnoreCase))
                {
                    return button;
                }

                var nested = FindVisualDeleteButton(child, id);
                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }
    }

    // #155/#214：管理窗口发起的删除与完成经状态条呈现；槽换到悬浮窗或收起时只收起本窗入口，
    // 状态条文字留到下一条消息。计时与载荷都在 DesktopWorkspace。
    private void OnMainUndoChanged(object? sender, WorkspaceUndoChangedEventArgs change)
    {
        if (change.Current is { Surface: WorkspaceUndoSurface.Main } offer)
        {
            AutomationProperties.SetName(
                MainStatusUndoButton,
                offer.Payload.AccessibleName);
            MainStatusUndoButton.Visibility = Visibility.Visible;
            SetMessage(StatusText, offer.Payload.OfferedMessage, false);
            return;
        }

        MainStatusUndoButton.Visibility = Visibility.Collapsed;
        OnStatusInteractionChanged();
    }

    private void CommitMainUndo()
    {
        if (_committingMainUndo)
        {
            return;
        }

        if (_desktopWorkspace.UndoOffer is not { Surface: WorkspaceUndoSurface.Main } offer)
        {
            return;
        }

        var undoButtonHadFocus = MainStatusUndoButton.IsKeyboardFocused;
        var undoButtonHadKeyboardFocusVisible = undoButtonHadFocus &&
            FocusVisualState.GetIsKeyboardFocusVisible(MainStatusUndoButton);
        _committingMainUndo = true;
        try
        {
            var result = _desktopWorkspace.Undo(WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(StatusText, $"撤销失败：{result.Error}", true);
                return;
            }

            SetMessage(StatusText, offer.Payload.RestoredMessage, false);
            if (undoButtonHadFocus)
            {
                FrameworkElement? fallbackFocus = offer.Payload is ResetCountdownOrderUndo &&
                    ResetCountdownOrderButton is { IsVisible: true, IsEnabled: true, Focusable: true }
                        ? ResetCountdownOrderButton
                        : StatusText is { IsVisible: true, Focusable: true }
                            ? StatusText
                            : null;
                if (fallbackFocus is not null)
                {
                    if (undoButtonHadKeyboardFocusVisible)
                    {
                        FocusManager.SetFocusedElement(this, fallbackFocus);
                        fallbackFocus.Focus();
                        Keyboard.Focus(fallbackFocus);
                        KeyboardFocusPolicy.ShowForKeyboardInput(fallbackFocus);
                    }
                    else
                    {
                        KeyboardFocusPolicy.FocusFromPointer(fallbackFocus);
                    }
                }
            }
        }
        finally
        {
            _committingMainUndo = false;
        }
    }

    internal DeletedRecordUndo? DeleteUndoForValidation =>
        _desktopWorkspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } offer
            ? offer.Payload as DeletedRecordUndo
            : null;

    // #155：退出确认的脏状态描述——显示设置脏沿用既有 HasUnsavedSettingsEdits 语义；
    // 编辑器脏指倒计时编辑、便签编辑与便签草稿正文，进程退出会丢弃这些未保存内容。
    internal string? DescribeUnsavedExitWork()
    {
        var parts = new List<string>();
        if (HasUnsavedSettingsEdits(_desktopWorkspace.Snapshot.Settings.Preferences))
        {
            parts.Add("显示设置有未保存的更改。");
        }

        if (_editingCountdownId is not null)
        {
            parts.Add("倒计时编辑器有未保存的更改。");
        }

        if (_editingNoteId is not null || _noteDateDirty || !string.IsNullOrEmpty(NoteText.Text) || _noteReminderRules.Count > 0)
        {
            parts.Add("便签编辑器有未保存的草稿。");
        }

        return parts.Count == 0 ? null : string.Join(string.Empty, parts);
    }

    private void OnNoteCompletionChanged(object sender, RoutedEventArgs eventArgs)
    {
        if (_committingNoteCompletion || sender is not CheckBox { Tag: string id } checkBox)
        {
            return;
        }

        var immediateKeyboard = ReferenceEquals(_keyboardCompletionCheckBox, checkBox);
        if (immediateKeyboard)
        {
            _keyboardCompletionCheckBox = null;
        }

        var desired = checkBox.IsChecked == true;
        var current = _desktopWorkspace.Snapshot.Settings.Notes.FirstOrDefault(note => note.Id == id);
        if (current is null || current.IsCompleted == desired)
        {
            return;
        }

        _committingNoteCompletion = true;
        try
        {
            var exit = desired && !immediateKeyboard && _noteSourceRows.TryGetValue(id, out var card)
                ? NoteCompletionExit.Capture(card, NotesListRegion, checkBox) : null;
            var change = new SetNoteCompletionChange(id, desired);
            var result = desired
                ? _desktopWorkspace.ApplyWithUndo(change, WorkspaceUndoSurface.Main)
                : _desktopWorkspace.Apply(change);
            if (!result.Succeeded)
            {
                exit?.Dispose();
                SetMessage(StatusText, $"便签状态保存失败：{result.Error}", true);
                checkBox.IsChecked = current.IsCompleted;
            }
            else if (desired)
            {
                _noteCompletionExit = exit;
                exit?.Start();
            }
        }
        finally
        {
            _committingNoteCompletion = false;
        }
    }

    private void ResetCountdownEditor()
    {
        _loadingCountdownEditor = true;
        try
        {
            _editingCountdownId = null;
            _editingCountdownOriginalName = null;
            CountdownName.Clear();
            SetCountdownTarget(_desktopWorkspace.Snapshot.BeijingNow.AddDays(1));
            CountdownTags.SetSelection(Array.Empty<string>());
            _countdownReminderRules = Array.Empty<ReminderRule>();
            SyncCountdownReminderModeFromRules();
            CountdownEditorTitle.Text = "新增倒计时";
            SyncCountdownEditorHost();
            SetCountdownEditorExpanded(false);
            ClearCountdownFieldErrors();
            UiAccessibility.Announce(CountdownMessage, string.Empty);
        }
        finally
        {
            _loadingCountdownEditor = false;
        }
    }

    private void SyncCountdownEditorHost()
    {
        var editing = _editingCountdownId is not null;
        if (editing)
        {
            CountdownEditorSurface.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            CountdownEditorCard.Margin = new Thickness(18, 14, 18, 14);
            MainCountdownAddActionsHost.Visibility = Visibility.Collapsed;
            CountdownEditorExpandButton.Visibility = Visibility.Collapsed;
            MainCountdownEditTimeHost.Visibility = Visibility.Visible;
            Grid.SetColumn(MainCountdownTimeFields, 0);
            MoveChild(MainCountdownTimeFields, MainCountdownEditTimeHost);
            CountdownTime.Height = 40;
            MainCountdownEditFooterRow.Visibility = Visibility.Visible;
            Grid.SetColumn(MainCountdownTagsFields, 0);
            MoveChild(MainCountdownTagsFields, MainCountdownEditTagsHost);
            Grid.SetColumn(CancelCountdownEdit, 0);
            MoveChild(CancelCountdownEdit, MainCountdownEditActionsHost, 0);
            CancelCountdownEdit.Width = 84;
            CancelCountdownEdit.Height = 40;
            CancelCountdownEdit.MinHeight = 40;
            CancelCountdownEdit.Padding = new Thickness(13, 0, 13, 0);
            CancelCountdownEdit.Margin = new Thickness(0);
            CancelCountdownEdit.Visibility = Visibility.Visible;
            MoveChild(SaveCountdownButton, MainCountdownEditActionsHost, 1);
            SaveCountdownButton.Content = "保存修改";
            SaveCountdownButton.Width = 116;
            SaveCountdownButton.Height = 40;
            SaveCountdownButton.Margin = new Thickness(12, 0, 0, 0);

            if (_countdownSourceRows.TryGetValue(_editingCountdownId!, out var editedRow) &&
                CountdownRows.Children.Contains(editedRow))
            {
                if (ReferenceEquals(CountdownEditorSurface.Parent, CountdownRows))
                {
                    CountdownRows.Children.Remove(CountdownEditorSurface);
                }

                var insertAt = CountdownRows.Children.IndexOf(editedRow) + 1;
                MoveChild(CountdownEditorSurface, CountdownRows, insertAt);
                CountdownEditorSurface.Margin = new Thickness(0, 0, 0, 12);
                ColorEmojiText.SetText(
                    CountdownInlineEditingBannerText,
                    $"正在编辑「{_editingCountdownOriginalName ?? CountdownName.Text}」");
                CountdownInlineEditingBanner.Visibility = Visibility.Visible;
            }
            else
            {
                Grid.SetRow(CountdownEditorSurface, 3);
                MoveChildBefore(CountdownEditorSurface, CountdownWorkspaceBody, CountdownListRegion);
                CountdownEditorSurface.Margin = new Thickness(0);
                CountdownInlineEditingBanner.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            CountdownEditorSurface.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
            CountdownEditorSurface.Margin = new Thickness(0);
            CountdownEditorCard.Margin = new Thickness(0, 8, 0, 8);
            CountdownInlineEditingBanner.Visibility = Visibility.Collapsed;
            Grid.SetRow(CountdownEditorSurface, 3);
            MoveChildBefore(CountdownEditorSurface, CountdownWorkspaceBody, CountdownListRegion);
            Grid.SetColumn(MainCountdownTimeFields, 0);
            MoveChild(MainCountdownTimeFields, MainCountdownTimeTagRow, 0);
            CountdownTime.ClearValue(HeightProperty);
            Grid.SetColumn(MainCountdownTagsFields, 2);
            MoveChild(MainCountdownTagsFields, MainCountdownTimeTagRow);
            MainCountdownEditTimeHost.Visibility = Visibility.Collapsed;
            MainCountdownEditFooterRow.Visibility = Visibility.Collapsed;
            MoveChild(SaveCountdownButton, MainCountdownAddActionsHost, 0);
            SaveCountdownButton.Content = "添加倒计时";
            SaveCountdownButton.Width = 152;
            SaveCountdownButton.Height = 40;
            SaveCountdownButton.Margin = new Thickness(0);
            CountdownEditorExpandButton.Visibility = Visibility.Visible;
            MainCountdownAddActionsHost.Visibility = Visibility.Visible;
            MoveChild(CancelCountdownEdit, MainCountdownActionRow);
            Grid.SetColumn(CancelCountdownEdit, 3);
            CancelCountdownEdit.Width = 53;
            CancelCountdownEdit.Height = 41;
            CancelCountdownEdit.ClearValue(MinHeightProperty);
            CancelCountdownEdit.Padding = new Thickness(6, 0, 6, 0);
            CancelCountdownEdit.Margin = new Thickness(9, 0, 0, 0);
            CancelCountdownEdit.Visibility = Visibility.Collapsed;
        }

        UpdateCountdownListHeight();
    }

    // 将编辑器锚定到列表控件之前，避免 child 已在 anchor 之前时按移除前的 anchorIndex 触发奇偶次序翻转。
    private static void MoveChildBefore(FrameworkElement child, Panel target, FrameworkElement anchor)
    {
        var anchorIndex = target.Children.IndexOf(anchor);
        if (anchorIndex < 0)
        {
            MoveChild(child, target);
            return;
        }

        if (ReferenceEquals(child.Parent, target) && target.Children.IndexOf(child) < anchorIndex)
        {
            return;
        }

        MoveChild(child, target, anchorIndex);
    }

    private static void MoveChild(FrameworkElement child, Panel target, int? insertIndex = null)
    {
        if (ReferenceEquals(child.Parent, target))
        {
            if (insertIndex is { } desiredIndex)
            {
                var currentIndex = target.Children.IndexOf(child);
                var bounded = Math.Clamp(desiredIndex, 0, Math.Max(0, target.Children.Count - 1));
                if (currentIndex != bounded)
                {
                    target.Children.RemoveAt(currentIndex);
                    target.Children.Insert(Math.Clamp(desiredIndex, 0, target.Children.Count), child);
                }
            }

            return;
        }

        if (child.Parent is Panel previous)
        {
            previous.Children.Remove(child);
        }

        if (insertIndex is { } index)
        {
            target.Children.Insert(Math.Clamp(index, 0, target.Children.Count), child);
        }
        else
        {
            target.Children.Add(child);
        }
    }

    // #248：空态填写引导只把焦点交给表单的名称输入：不重置编辑器、不清草稿、不新增记录。
    private void FocusCountdownNameFromEmptyState() =>
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() => Keyboard.Focus(CountdownName)));

    private void ResetNoteEditor()
    {
        _loadingNoteEditor = true;
        try
        {
            _editingNoteId = null;
            _editingNoteOriginalPreview = null;
            NoteEditorTitle.Visibility = Visibility.Collapsed;
            ClearNoteFieldErrors();
            NoteText.Clear();
            _settingDefaultDate = true;
            var snapshot = _desktopWorkspace.Snapshot;
            NoteDate.SelectedDate = snapshot.BeijingNow.Date;
            _settingDefaultDate = false;
            _noteDateDirty = false;
            NoteTags.SetSelection(snapshot.Filter.SelectedTagIds);
            _noteReminderRules = Array.Empty<ReminderRule>();
            UpdateNoteReminderRulesSummary();
            SaveNoteButton.Content = "添加";
            SaveNoteButton.Width = 126;
            CancelNoteEdit.Visibility = Visibility.Collapsed;
            UiAccessibility.Announce(NoteMessage, string.Empty);
            SyncNoteEditorHost();
        }
        finally
        {
            _loadingNoteEditor = false;
        }
    }

    private bool TryGetInlineNoteHost(string noteId, out StackPanel rowsPanel, out FrameworkElement editedRow)
    {
        rowsPanel = null!;
        editedRow = null!;
        if (!_noteSourceRows.TryGetValue(noteId, out var row) ||
            row.Parent is not StackPanel sectionRows ||
            !sectionRows.Children.Contains(row))
        {
            return false;
        }

        var displayedRoot = _displayedCompletedNotes ? CompletedNoteRows : ActiveNoteRows;
        if (!displayedRoot.IsAncestorOf(sectionRows))
        {
            return false;
        }

        var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item =>
            string.Equals(item.Id, noteId, StringComparison.OrdinalIgnoreCase));
        if (note is not null &&
            !string.Equals(noteId, _reminderSourceNoteId, StringComparison.OrdinalIgnoreCase) &&
            _collapsedNoteDateSections.Contains((note.IsCompleted, note.Date)))
        {
            return false;
        }

        rowsPanel = sectionRows;
        editedRow = row;
        return true;
    }

    private void SyncNoteEditorHost()
    {
        var editing = _editingNoteId is not null;
        if (editing && TryGetInlineNoteHost(_editingNoteId!, out var sectionRows, out var editedRow))
        {
            if (ReferenceEquals(NoteEditorCard.Parent, sectionRows))
            {
                sectionRows.Children.Remove(NoteEditorCard);
            }

            var insertAt = sectionRows.Children.IndexOf(editedRow) + 1;
            MoveChild(NoteEditorCard, sectionRows, insertAt);
            NoteEditorCard.Margin = new Thickness(0, 0, 0, (double)FindResource("SpacingUnit"));
            ColorEmojiText.SetText(
                NoteInlineEditingBannerText,
                FormatInlineNoteBannerText(_editingNoteOriginalPreview ?? NoteText.Text));
            NoteInlineEditingBanner.Visibility = Visibility.Visible;
        }
        else
        {
            Grid.SetRow(NoteEditorCard, 3);
            MoveChildBefore(NoteEditorCard, NotesWorkspaceBody, NotesListCard);
            NoteEditorCard.Margin = new Thickness(0);
            NoteInlineEditingBanner.Visibility = Visibility.Collapsed;
        }

        UpdateCountdownListHeight();
    }

    private static string FormatInlineNoteBannerText(string raw)
    {
        var singleLine = string.Join(
            " ",
            raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (singleLine.Length > 28)
        {
            singleLine = ColorEmojiText.TruncateSafe(singleLine, 29);
        }

        return string.IsNullOrEmpty(singleLine) ? "正在编辑便签" : $"正在编辑「{singleLine}」";
    }

    // #248：同上，只聚焦表单的正文输入。
    private void FocusNoteTextFromEmptyState() =>
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() => Keyboard.Focus(NoteText)));

    private void SetCountdownTarget(DateTimeOffset beijing)
    {
        CountdownDate.SelectedDate = beijing.Date;
        TimeInputBehavior.SetValue(CountdownTime, new TimeSpan(beijing.Hour, beijing.Minute, beijing.Second));
    }

    private void MarkSettingsDraftDirty()
    {
        if (!_loadingPreferences)
        {
            _settingsDraftDirty = true;
            ClearPreferencesSaveError();
        }
    }

    private bool HasUnsavedSettingsEdits(CountdownPreferences preferences)
    {
        if (!_settingsDraftDirty)
        {
            return false;
        }

        return
            DisplayPrecision.SelectedIndex != PrecisionIndex(preferences.DisplayPrecision) ||
            !string.Equals(
                MonthlySalary.Text,
                FormatMonthlySalary(preferences.MonthlySalary),
                StringComparison.Ordinal) ||
            !string.Equals(
                WorkStart.Text,
                CountdownFormatting.FormatWorkTime(preferences.WorkStart),
                StringComparison.Ordinal) ||
            !string.Equals(
                WorkEnd.Text,
                CountdownFormatting.FormatWorkTime(preferences.WorkEnd),
                StringComparison.Ordinal);
    }

    // #148：月薪与「今日已赚」使用同一套本地数字格式（N2，当前区域千位分隔 + 两位小数），
    // 显示可用 NumberStyles.Number 原样解析回写。
    private static string FormatMonthlySalary(decimal salary) =>
        salary.ToString("N2", CultureInfo.CurrentCulture);

    private static int PrecisionIndex(string displayPrecision) => displayPrecision switch
    {
        "Day" => 0,
        "Hour" => 1,
        "Minute" => 2,
        _ => 3
    };

    private void LoadPreferences()
    {
        var preferences = _desktopWorkspace.Snapshot.Settings.Preferences;
        if (HasUnsavedSettingsEdits(preferences))
        {
            return;
        }

        _settingsDraftDirty = false;
        _loadingPreferences = true;
        try
        {
            DisplayPrecision.SelectedIndex = PrecisionIndex(preferences.DisplayPrecision);
            MonthlySalary.Text = FormatMonthlySalary(preferences.MonthlySalary);
            TimeInputBehavior.SetValue(WorkStart, preferences.WorkStart);
            TimeInputBehavior.SetValue(WorkEnd, preferences.WorkEnd);
        }
        finally
        {
            _loadingPreferences = false;
        }
    }

    private void OpenNoteReminderRulesEditor(
        ReminderRuleEditingErrorTarget initialErrorTarget = ReminderRuleEditingErrorTarget.None,
        string initialError = "")
    {
        var editor = new ReminderRulesEditorWindow(
            _noteReminderRules,
            _desktopWorkspace.Clock,
            initialErrorTarget: initialErrorTarget,
            initialError: initialError)
        {
            Owner = this
        };
        if (editor.ShowDialog() != true)
        {
            return;
        }

        _lastNoteCommitTick = 0;
        _noteReminderRules = Array.AsReadOnly(editor.ResultRules.ToArray());
        UpdateNoteReminderRulesSummary();
        UiAccessibility.Announce(NoteMessage, string.Empty);
    }

    private void OpenCountdownReminderRulesEditor(
        ReminderRuleEditingErrorTarget initialErrorTarget = ReminderRuleEditingErrorTarget.None,
        string initialError = "")
    {
        var targetUtc = GetCountdownTargetUtc();
        if (targetUtc is null)
        {
            FocusCountdownDatePrerequisite();
            return;
        }

        var editor = new ReminderRulesEditorWindow(
            _countdownReminderRules,
            _desktopWorkspace.Clock,
            initialErrorTarget: initialErrorTarget,
            initialError: initialError,
            countdownTargetUtc: targetUtc)
        {
            Owner = this
        };
        if (editor.ShowDialog() != true)
        {
            return;
        }

        _countdownReminderRules = Array.AsReadOnly(editor.ResultRules.ToArray());
        SyncCountdownReminderModeFromRules();
        ClearCountdownRelativeReminderErrors();
        UiAccessibility.Announce(CountdownMessage, string.Empty);
    }

    private void ClearCountdownRelativeReminderErrors()
    {
        if (CountdownDateError.Text.Contains("相对提醒", StringComparison.Ordinal))
        {
            ClearCountdownFieldError(CountdownDateError);
        }

        if (CountdownTimeError.Text.Contains("相对提醒", StringComparison.Ordinal))
        {
            ClearCountdownFieldError(CountdownTimeError);
        }
    }

    private void ApplyCountdownReminderMode(CountdownReminderMode mode)
    {
        if (_loadingCountdownEditor)
        {
            return;
        }

        switch (mode)
        {
            case CountdownReminderMode.None:
                _countdownReminderRules = Array.Empty<ReminderRule>();
                _countdownReminderMode = CountdownReminderMode.None;
                ClearCountdownRelativeReminderErrors();
                EnsureCountdownReminderModeRadio(mode);
                break;
            case CountdownReminderMode.AtDeadline:
                var targetUtc = GetCountdownTargetUtc();
                if (targetUtc is null)
                {
                    FocusCountdownDatePrerequisite();
                    EnsureCountdownReminderModeRadio(_countdownReminderMode);
                    return;
                }

                _countdownReminderRules = Array.AsReadOnly(new ReminderRule[]
                {
                    new AbsoluteOnceReminderRule(Guid.NewGuid().ToString("N"), targetUtc.Value)
                });
                _countdownReminderMode = CountdownReminderMode.AtDeadline;
                ClearCountdownRelativeReminderErrors();
                EnsureCountdownReminderModeRadio(mode);
                break;
            case CountdownReminderMode.Custom:
                if (GetCountdownTargetUtc() is null)
                {
                    FocusCountdownDatePrerequisite();
                    EnsureCountdownReminderModeRadio(_countdownReminderMode);
                    return;
                }

                OpenCountdownReminderRulesEditor();
                SyncCountdownReminderModeFromRules();
                return;
        }

        UpdateCountdownReminderRulesSummary();
    }

    internal void ApplyCountdownReminderModeForValidation(CountdownReminderMode mode) =>
        ApplyCountdownReminderMode(mode);

    private void FocusCountdownDatePrerequisite()
    {
        if (CountdownDate.SelectedDate is null)
        {
            const string message = "请先选择完整的倒计时截止时间。";
            ShowCountdownValidationError(CountdownDateError, message, CountdownDate);
            SetMessage(CountdownMessage, message, true);
            Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() => CountdownDate.FocusCalendarTrigger()));
            return;
        }

        SetCountdownEditorExpanded(true);
        ShowCountdownValidationError(CountdownTimeError, CountdownTimeFormatErrorMessage, CountdownTime);
        SetMessage(CountdownMessage, CountdownTimeFormatErrorMessage, true);
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() => Keyboard.Focus(CountdownTime)));
    }

    private void EnsureCountdownReminderModeRadio(CountdownReminderMode mode)
    {
        RadioButton modeRadio = mode switch
        {
            CountdownReminderMode.None => CountdownReminderNoRadio,
            CountdownReminderMode.AtDeadline => CountdownReminderTimeRadio,
            _ => CountdownReminderCustomRadio
        };
        if (modeRadio.IsChecked != true)
        {
            modeRadio.IsChecked = true;
        }
    }

    private void OnCountdownTargetFieldsChanged()
    {
        if (_loadingCountdownEditor || _countdownReminderMode != CountdownReminderMode.AtDeadline)
        {
            return;
        }

        var targetUtc = GetCountdownTargetUtc();
        if (targetUtc is null)
        {
            return;
        }

        _countdownReminderRules = Array.AsReadOnly(new ReminderRule[]
        {
            new AbsoluteOnceReminderRule(Guid.NewGuid().ToString("N"), targetUtc.Value)
        });
        UpdateCountdownReminderRulesSummary();
    }

    private void SyncCountdownReminderModeFromRules()
    {
        _countdownReminderMode = DeriveCountdownReminderMode(_countdownReminderRules, GetCountdownTargetUtc());
        RadioButton modeRadio = _countdownReminderMode switch
        {
            CountdownReminderMode.None => CountdownReminderNoRadio,
            CountdownReminderMode.AtDeadline => CountdownReminderTimeRadio,
            _ => CountdownReminderCustomRadio
        };
        if (modeRadio.IsChecked != true)
        {
            modeRadio.IsChecked = true;
        }

        UpdateCountdownReminderRulesSummary();
    }

    internal static CountdownReminderMode DeriveCountdownReminderMode(
        IReadOnlyList<ReminderRule> rules,
        DateTimeOffset? countdownTargetUtc)
    {
        if (rules.Count == 0)
        {
            return CountdownReminderMode.None;
        }

        return rules is [AbsoluteOnceReminderRule once] &&
            countdownTargetUtc is not null &&
            once.ScheduledUtc == countdownTargetUtc.Value
                ? CountdownReminderMode.AtDeadline
                : CountdownReminderMode.Custom;
    }

    private DateTimeOffset? GetCountdownTargetUtc()
    {
        if (CountdownDate.SelectedDate is null ||
            !TimeInputBehavior.TryParseStrict(
                CountdownTime.Text,
                TimeInputFormat.HourMinuteSecond,
                out var timeOfDay))
        {
            return null;
        }

        return CountdownFormatting.ToUtc(
            CountdownDate.SelectedDate.Value,
            timeOfDay.Hours,
            timeOfDay.Minutes,
            timeOfDay.Seconds);
    }

    private void UpdateCountdownReminderRulesSummary()
    {
        CountdownReminderRulesSummary.Text = _countdownReminderRules.Count == 0
            ? "不提醒"
            : $"已配置 {_countdownReminderRules.Count} 条";
        AutomationProperties.SetName(
            CountdownReminderRulesSummary,
            $"倒计时提醒规则摘要：{CountdownReminderRulesSummary.Text}");
    }

    private void UpdateNoteReminderRulesSummary()
    {
        NoteReminderRulesSummary.Text = _noteReminderRules.Count == 0
            ? "不提醒"
            : $"已配置 {_noteReminderRules.Count} 条提醒规则";
        AutomationProperties.SetName(
            NoteReminderRulesSummary,
            $"便签提醒规则摘要：{NoteReminderRulesSummary.Text}");
    }

    private UIElement FilterInitialFocusTarget() =>
        FilterTagOptions.Children
            .OfType<UIElement>()
            .FirstOrDefault(child => child.Visibility == Visibility.Visible && child.IsEnabled && child.Focusable)
        ?? UntaggedOnly;

    private void SyncTagMatchModeVisibility(DesktopWorkspaceFilter filter)
    {
        var showMatchMode = !filter.UntaggedOnly && filter.SelectedTagIds.Count >= 2;
        TagMatchModeGroup.Visibility = showMatchMode ? Visibility.Visible : Visibility.Collapsed;
        AnyTagMode.IsChecked = filter.MatchMode == TagMatchMode.Any;
        AllTagMode.IsChecked = filter.MatchMode == TagMatchMode.All;
        if (!showMatchMode &&
            FilterPopup.IsOpen &&
            (AnyTagMode.IsKeyboardFocusWithin || AllTagMode.IsKeyboardFocusWithin))
        {
            Keyboard.Focus(FilterInitialFocusTarget());
        }
    }

    private void RenderFilterTags()
    {
        var snapshot = _desktopWorkspace.Snapshot;
        var filter = snapshot.Filter;
        var tags = snapshot.Settings.Tags;
        var chipGap = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        var tagSignature = BuildTagRenderSignature(tags);
        UntaggedOnly.IsChecked = filter.UntaggedOnly;
        UntaggedOnly.Margin = new Thickness(0, 0, chipGap, chipGap);

        if (!FilterTagOptions.Children.Contains(UntaggedOnly))
        {
            FilterTagOptions.Children.Insert(0, UntaggedOnly);
        }
        else if (!ReferenceEquals(FilterTagOptions.Children[0], UntaggedOnly))
        {
            FilterTagOptions.Children.Remove(UntaggedOnly);
            FilterTagOptions.Children.Insert(0, UntaggedOnly);
        }

        // #302/#305：标签集合（ID、名称、颜色、顺序）未变时就地同步勾选态与匹配方式显隐，避免重建芯片导致焦点或悬停状态丢失。
        var existingConcreteToggles = FilterTagOptions.Children
            .OfType<ToggleButton>()
            .Where(toggle => !ReferenceEquals(toggle, UntaggedOnly))
            .ToArray();
        var matchesExisting =
            string.Equals(tagSignature, _filterTagsRenderSignature, StringComparison.Ordinal) &&
            FilterTagOptions.Children.Count == tags.Count + 1 &&
            existingConcreteToggles.Length == tags.Count;

        if (matchesExisting)
        {
            for (var index = 0; index < tags.Count; index++)
            {
                existingConcreteToggles[index].IsChecked =
                    !filter.UntaggedOnly &&
                    filter.SelectedTagIds.Contains(tags[index].Id, StringComparer.OrdinalIgnoreCase);
            }

            SyncTagMatchModeVisibility(filter);
            return;
        }

        var focusedToggle = Keyboard.FocusedElement as ToggleButton;
        var focusedTagId = focusedToggle is not null && !ReferenceEquals(focusedToggle, UntaggedOnly)
            ? focusedToggle.Tag as string
            : null;
        var hadKeyboardFocusVisual = focusedToggle is not null &&
            FocusVisualState.GetIsKeyboardFocusVisible(focusedToggle);

        for (var index = FilterTagOptions.Children.Count - 1; index >= 0; index--)
        {
            if (!ReferenceEquals(FilterTagOptions.Children[index], UntaggedOnly))
            {
                FilterTagOptions.Children.RemoveAt(index);
            }
        }

        ToggleButton? restoreFocus = null;
        var contentTemplate = (DataTemplate)MainContentProjection.FindResource("FilterTagContentTemplate");
        var colorNames = NewTagColorRadios().ToDictionary(
            radio => ApplicationTheme.DayHexFor((string)radio.Tag),
            radio => AutomationProperties.GetName(radio), StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            var option = new ToggleButton
            {
                Content = tag.Name,
                ContentTemplate = contentTemplate,
                Padding = new Thickness(7, 0, 7, 0),
                IsChecked = !filter.UntaggedOnly &&
                    filter.SelectedTagIds.Contains(tag.Id, StringComparer.OrdinalIgnoreCase),
                Tag = tag.Id,
                Uid = tag.Id,
                // #152/#311：筛选标签芯片相邻间距消费 SpacingUnit（8 DIP，与 #143 相邻命令间距一致）。
                Margin = new Thickness(0, 0, chipGap, chipGap),
                Style = (Style)FindResource("TagToggleButton")
            };
            // 共用筛选模板仍负责勾号；每枚芯片的内容模板只在名称前展示自己的色块。
            option.Resources["FilterTagColorSwatch"] = TagColorSwatch.Create(this, tag, "FilterTagColorSwatch");
            NameControl(option, $"筛选标签 {tag.Name}");
            var color = tag.Color ?? ApplicationTheme.DayHexFor("TagBrush");
            AutomationProperties.SetHelpText(option, $"标签颜色：{colorNames.GetValueOrDefault(color, color)}");
            option.Click += (_, _) =>
            {
                if (option.IsChecked == true)
                {
                    UpdateFilter(current => current with
                    {
                        UntaggedOnly = false,
                        SelectedTagIds = current.SelectedTagIds
                            .Append(tag.Id)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToArray()
                    });
                }
                else
                {
                    UpdateFilter(current => current with
                    {
                        SelectedTagIds = current.SelectedTagIds
                            .Where(id => !string.Equals(id, tag.Id, StringComparison.OrdinalIgnoreCase))
                            .ToArray()
                    });
                }
            };
            FilterTagOptions.Children.Add(option);
            if (focusedTagId is not null &&
                string.Equals(focusedTagId, tag.Id, StringComparison.OrdinalIgnoreCase))
            {
                restoreFocus = option;
            }
        }

        _filterTagsRenderSignature = tagSignature;
        SyncTagMatchModeVisibility(filter);

        if (FilterPopup.IsOpen && restoreFocus is not null)
        {
            if (hadKeyboardFocusVisual)
            {
                Keyboard.Focus(restoreFocus);
            }
            else
            {
                KeyboardFocusPolicy.FocusFromPointer(restoreFocus);
            }
        }
    }

    private void RenderTagManager()
    {
        var tags = _desktopWorkspace.Snapshot.Settings.Tags;
        var tagSignature = BuildTagRenderSignature(tags);
        if (string.Equals(tagSignature, _tagManagerRenderSignature, StringComparison.Ordinal))
        {
            return;
        }

        _tagManagerRenderSignature = tagSignature;
        foreach (var previous in _tagManagerRowStates)
        {
            previous.Detached = true;
        }

        _tagManagerRowStates.Clear();
        TagManagerRows.Children.Clear();
        foreach (var tag in tags)
        {
            var tagId = tag.Id;
            var name = UiAccessibility.Name(
                new TextBox { Text = tag.Name, MaxLength = 30 },
                $"标签名称 {tag.Name}");
            var delete = InlineActionButton.Create(
                this, InlineActionSurface.TagManager, InlineActionIntent.Delete, tag.Id, $"删除标签 {tag.Name}");
            var rowError = new TextBlock
            {
                Margin = new Thickness(0, SpacingTokens.Resolve(this, SpacingTokens.Unit), 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            rowError.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
            rowError.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            UiAccessibility.MarkLive(rowError);

            var swatch = TagColorSwatch.Create(this, tag, "TagManagerColorSwatch");
            var currentColorName = DescribeTagColorName(tag.Color);
            var colorButtonStyle = MainContentProjection.TryFindResource("MainTagRowSwatchButton") as Style
                ?? throw new ResourceReferenceKeyNotFoundException("未找到“MainTagRowSwatchButton”资源。", "MainTagRowSwatchButton");
            var colorButton = UiAccessibility.Name(
                new Button
                {
                    Content = swatch,
                    Style = colorButtonStyle,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                },
                $"更改标签 {tag.Name} 颜色");
            AutomationProperties.SetHelpText(colorButton, $"当前颜色：{currentColorName}，按回车或点击展开色板");

            var colorChoiceStyle = MainContentProjection.TryFindResource("MainTagColorChoiceToggle") as Style
                ?? throw new ResourceReferenceKeyNotFoundException("未找到“MainTagColorChoiceToggle”资源。", "MainTagColorChoiceToggle");
            var colorPalettePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(30, 6, 0, 2),
                Visibility = Visibility.Collapsed
            };
            var paletteCaption = new TextBlock
            {
                Text = $"颜色 · {currentColorName}",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            paletteCaption.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
            paletteCaption.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            colorPalettePanel.Children.Add(paletteCaption);

            var colorChoices = new List<ToggleButton>(DefaultTagColorPalette.Length);
            var colorHexes = new List<string>(DefaultTagColorPalette.Length);
            foreach (var (brushKey, colorName) in DefaultTagColorPalette)
            {
                var hex = ApplicationTheme.DayHexFor(brushKey);
                var choice = UiAccessibility.Name(
                    new ToggleButton
                    {
                        Style = colorChoiceStyle,
                        Background = TagColorSwatch.TryParseBrush(hex),
                        IsChecked = !string.IsNullOrWhiteSpace(tag.Color) && TagColorsEqual(tag.Color, hex),
                        Tag = hex
                    },
                    $"将标签 {tag.Name} 设为{colorName}");
                colorChoices.Add(choice);
                colorHexes.Add(hex);
                colorPalettePanel.Children.Add(choice);
            }

            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(colorButton, 0);
            Grid.SetColumn(colorButton, 0);
            Grid.SetRow(name, 0);
            Grid.SetColumn(name, 1);
            Grid.SetRow(delete, 0);
            Grid.SetColumn(delete, 2);
            Grid.SetRow(rowError, 1);
            Grid.SetColumn(rowError, 0);
            Grid.SetColumnSpan(rowError, 3);
            Grid.SetRow(colorPalettePanel, 2);
            Grid.SetColumn(colorPalettePanel, 0);
            Grid.SetColumnSpan(colorPalettePanel, 3);
            row.Children.Add(colorButton);
            row.Children.Add(name);
            row.Children.Add(delete);
            row.Children.Add(rowError);
            row.Children.Add(colorPalettePanel);

            var entry = new TagManagerRowState(
                tagId,
                row,
                colorButton,
                name,
                delete,
                rowError,
                colorPalettePanel,
                colorChoices.ToArray());
            _tagManagerRowStates.Add(entry);
            TagManagerRows.Children.Add(row);

            colorButton.Click += (_, _) =>
            {
                if (entry.Detached)
                {
                    return;
                }

                var willOpen = entry.ColorPalettePanel.Visibility != Visibility.Visible;
                foreach (var other in _tagManagerRowStates)
                {
                    if (!other.Detached)
                    {
                        other.ColorPalettePanel.Visibility = Visibility.Collapsed;
                    }
                }

                entry.ColorPalettePanel.Visibility = willOpen ? Visibility.Visible : Visibility.Collapsed;
                if (willOpen)
                {
                    var targetChoice = entry.ColorChoices.FirstOrDefault(item => item.IsChecked == true)
                        ?? entry.ColorChoices[0];
                    targetChoice.Focus();
                    Keyboard.Focus(targetChoice);
                }
                else
                {
                    entry.ColorButton.Focus();
                    Keyboard.Focus(entry.ColorButton);
                }
            };

            for (var choiceIndex = 0; choiceIndex < colorChoices.Count; choiceIndex++)
            {
                var choice = colorChoices[choiceIndex];
                var chosenHex = colorHexes[choiceIndex];
                var capturedIndex = choiceIndex;
                choice.KeyDown += (_, args) =>
                {
                    if (entry.Detached)
                    {
                        return;
                    }

                    if (args.Key is Key.Left or Key.Up or Key.Right or Key.Down)
                    {
                        var delta = args.Key is Key.Left or Key.Up ? -1 : 1;
                        var next = entry.ColorChoices[(capturedIndex + delta + entry.ColorChoices.Length) % entry.ColorChoices.Length];
                        next.Focus();
                        Keyboard.Focus(next);
                        args.Handled = true;
                    }
                };
                choice.Click += (_, _) =>
                {
                    if (entry.Detached)
                    {
                        return;
                    }

                    var pointerInitiated = choice.IsMouseOver;
                    CommitTagColorChange(entry, chosenHex, pointerInitiated);
                };
            }

            name.TextChanged += (_, _) =>
            {
                if (entry.Detached)
                {
                    return;
                }

                ClearTagRowError(entry);
            };
            AttachSingleLineSubmit(
                name,
                () => CommitTagRename(entry, blurNewFocus: null, fromEnter: true),
                () => !entry.Detached && IsEnabled && TagManagerPopup.IsOpen);
            name.LostKeyboardFocus += (_, args) =>
            {
                if (entry.Detached ||
                    _committingTagRename ||
                    _restoringTagRenameFocus ||
                    _suppressTagRenameOnClose ||
                    _deletingTagInProgress ||
                    _pendingDeleteTagId is not null)
                {
                    return;
                }

                CommitTagRename(entry, blurNewFocus: args.NewFocus, fromEnter: false);
            };

            delete.PreviewMouseLeftButtonDown += (_, _) =>
            {
                if (!entry.Detached)
                {
                    _pendingDeleteTagId = tagId;
                }
            };
            delete.LostMouseCapture += (_, _) =>
            {
                if (string.Equals(_pendingDeleteTagId, tagId, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingDeleteTagId = null;
                }
            };
            delete.Click += (_, _) =>
            {
                _pendingDeleteTagId = null;
                _deletingTagInProgress = true;
                try
                {
                    if (new ConfirmationDialog(this, "删除标签", "标签会从记录中解除，但记录本身不会删除。").ShowDialog() != true)
                    {
                        return;
                    }

                    var result = _desktopWorkspace.Apply(new DeleteTagChange(tagId));
                    if (result.Succeeded)
                    {
                        SelectDefaultNewTagColor();
                    }
                    else
                    {
                        SetMessage(TagManagerMessage, result.Error, true);
                    }
                }
                finally
                {
                    _deletingTagInProgress = false;
                }
            };
        }
    }

    // #308：标签管理行按 Enter 或失焦提交改名；仅在修剪后名称确实变化时才提交，
    // 失败时错误贴在该行、保留输入并归还焦点，Esc 关闭前先放弃未提交改名。
    private void CommitTagRename(TagManagerRowState entry, IInputElement? blurNewFocus, bool fromEnter)
    {
        if (entry.Detached ||
            _committingTagRename ||
            _restoringTagRenameFocus ||
            _suppressTagRenameOnClose ||
            _deletingTagInProgress)
        {
            return;
        }

        var currentTag = _desktopWorkspace.Snapshot.Settings.Tags.FirstOrDefault(
            item => string.Equals(item.Id, entry.TagId, StringComparison.OrdinalIgnoreCase));
        if (currentTag is null)
        {
            return;
        }

        var trimmed = entry.Input.Text.Trim();
        if (string.Equals(trimmed, currentTag.Name, StringComparison.Ordinal))
        {
            if (!string.Equals(entry.Input.Text, currentTag.Name, StringComparison.Ordinal))
            {
                entry.Input.Text = currentTag.Name;
                if (fromEnter)
                {
                    entry.Input.CaretIndex = entry.Input.Text.Length;
                }
            }

            ClearTagRowError(entry);
            return;
        }

        var focusTarget = fromEnter
            ? new TagManagerFocusTarget(entry.TagId, TagManagerRowControlKind.Input, PointerInitiated: false)
            : ResolveTagManagerFocusTarget(blurNewFocus);

        DesktopWorkspaceChangeResult result;
        _committingTagRename = true;
        try
        {
            result = _desktopWorkspace.Apply(new RenameTagChange(currentTag.Id, trimmed, currentTag.Color));
        }
        finally
        {
            _committingTagRename = false;
        }

        if (result.Succeeded)
        {
            UiAccessibility.Announce(TagManagerMessage, string.Empty);
            if (focusTarget is not null &&
                TagManagerPopup.IsOpen &&
                !PopupMotionBehavior.IsClosing(TagManagerPopup) &&
                !_suppressTagRenameOnClose)
            {
                RestoreTagManagerFocusAfterRebuild(focusTarget);
            }

            return;
        }

        ShowTagRowError(entry, result.Error);
        if (TagManagerPopup.IsOpen &&
            !PopupMotionBehavior.IsClosing(TagManagerPopup) &&
            !_suppressTagRenameOnClose)
        {
            RestoreTagRenameInputFocus(entry);
        }
    }

    private TagManagerFocusTarget? ResolveTagManagerFocusTarget(IInputElement? target)
    {
        if (target is null)
        {
            return null;
        }

        var pointerInitiated = target is UIElement uiElement &&
                               uiElement.IsMouseOver &&
                               Mouse.LeftButton == MouseButtonState.Pressed;
        foreach (var candidate in _tagManagerRowStates)
        {
            if (ReferenceEquals(target, candidate.ColorButton))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.ColorButton, pointerInitiated);
            }

            if (ReferenceEquals(target, candidate.Input))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.Input, pointerInitiated);
            }

            if (ReferenceEquals(target, candidate.DeleteButton))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.DeleteButton, pointerInitiated);
            }
        }

        return null;
    }

    private void CommitTagColorChange(TagManagerRowState entry, string chosenHex, bool pointerInitiated)
    {
        if (entry.Detached ||
            _committingTagRename ||
            _restoringTagRenameFocus ||
            _suppressTagRenameOnClose ||
            _deletingTagInProgress)
        {
            return;
        }

        var currentTag = _desktopWorkspace.Snapshot.Settings.Tags.FirstOrDefault(
            item => string.Equals(item.Id, entry.TagId, StringComparison.OrdinalIgnoreCase));
        if (currentTag is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(currentTag.Color) && TagColorsEqual(currentTag.Color, chosenHex))
        {
            SyncRowColorChoiceChecks(entry, currentTag.Color);
            entry.ColorPalettePanel.Visibility = Visibility.Collapsed;
            ClearTagRowError(entry);
            if (pointerInitiated)
            {
                KeyboardFocusPolicy.FocusFromPointer(entry.ColorButton);
            }
            else
            {
                entry.ColorButton.Focus();
                Keyboard.Focus(entry.ColorButton);
            }

            return;
        }

        var focusTarget = new TagManagerFocusTarget(entry.TagId, TagManagerRowControlKind.ColorButton, pointerInitiated);
        DesktopWorkspaceChangeResult result;
        _committingTagRename = true;
        try
        {
            result = _desktopWorkspace.Apply(new RenameTagChange(currentTag.Id, currentTag.Name, chosenHex));
        }
        finally
        {
            _committingTagRename = false;
        }

        if (result.Succeeded)
        {
            UiAccessibility.Announce(TagManagerMessage, string.Empty);
            if (TagManagerPopup.IsOpen &&
                !PopupMotionBehavior.IsClosing(TagManagerPopup) &&
                !_suppressTagRenameOnClose)
            {
                RestoreTagManagerFocusAfterRebuild(focusTarget);
            }

            return;
        }

        SyncRowColorChoiceChecks(entry, currentTag.Color);
        ShowTagRowError(entry, result.Error);
    }

    private static void SyncRowColorChoiceChecks(TagManagerRowState entry, string? persistedColor)
    {
        foreach (var choice in entry.ColorChoices)
        {
            var hex = choice.Tag as string;
            choice.IsChecked = !string.IsNullOrWhiteSpace(persistedColor) && TagColorsEqual(persistedColor, hex);
        }
    }

    private void RestoreTagManagerFocusAfterRebuild(TagManagerFocusTarget focusTarget)
    {
        var rebuilt = _tagManagerRowStates.FirstOrDefault(
            item => string.Equals(item.TagId, focusTarget.TagId, StringComparison.OrdinalIgnoreCase));
        if (rebuilt is null)
        {
            return;
        }

        Control targetControl = focusTarget.Kind switch
        {
            TagManagerRowControlKind.ColorButton => rebuilt.ColorButton,
            TagManagerRowControlKind.Input => rebuilt.Input,
            _ => rebuilt.DeleteButton
        };
        _restoringTagRenameFocus = true;
        try
        {
            if (focusTarget.PointerInitiated)
            {
                KeyboardFocusPolicy.FocusFromPointer(targetControl);
            }
            else
            {
                targetControl.Focus();
                Keyboard.Focus(targetControl);
            }

            if (targetControl is TextBox textBox)
            {
                textBox.CaretIndex = textBox.Text.Length;
            }
        }
        finally
        {
            _restoringTagRenameFocus = false;
        }
    }

    private void RestoreTagRenameInputFocus(TagManagerRowState entry)
    {
        _restoringTagRenameFocus = true;
        try
        {
            entry.Input.Focus();
            Keyboard.Focus(entry.Input);
            entry.Input.CaretIndex = entry.Input.Text.Length;
            entry.Row.BringIntoView();
        }
        finally
        {
            _restoringTagRenameFocus = false;
        }
    }

    private void ShowTagRowError(TagManagerRowState entry, string message)
    {
        ClearNewTagError();
        UiAccessibility.Announce(TagManagerMessage, string.Empty);
        SetFieldError(entry.ErrorText, message);
        AutomationProperties.SetHelpText(entry.Input, message);
        InputErrorState.SetHasError(entry.Input, !string.IsNullOrWhiteSpace(message));
    }

    private static void ClearTagRowError(TagManagerRowState entry)
    {
        var previousMessage = entry.ErrorText.Text;
        if (string.IsNullOrEmpty(previousMessage) &&
            entry.ErrorText.Visibility != Visibility.Visible &&
            !InputErrorState.GetHasError(entry.Input))
        {
            return;
        }

        SetFieldError(entry.ErrorText, string.Empty);
        InputErrorState.SetHasError(entry.Input, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(entry.Input),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(entry.Input, string.Empty);
        }
    }

    private void DiscardPendingTagManagerEdits()
    {
        _suppressTagRenameOnClose = true;
        _pendingDeleteTagId = null;
        ClearNewTagError();
        ResetTagManagerRowsToPersistedState();
    }

    private void ResetTagManagerRowsToPersistedState()
    {
        var tagsById = _desktopWorkspace.Snapshot.Settings.Tags
            .ToDictionary(tag => tag.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _tagManagerRowStates)
        {
            if (entry.Detached)
            {
                continue;
            }

            if (tagsById.TryGetValue(entry.TagId, out var persisted))
            {
                if (!string.Equals(entry.Input.Text, persisted.Name, StringComparison.Ordinal))
                {
                    entry.Input.Text = persisted.Name;
                }

                SyncRowColorChoiceChecks(entry, persisted.Color);
            }

            entry.ColorPalettePanel.Visibility = Visibility.Collapsed;
            ClearTagRowError(entry);
        }
    }

    private enum TagManagerRowControlKind
    {
        ColorButton,
        Input,
        DeleteButton
    }

    private sealed record TagManagerFocusTarget(
        string TagId,
        TagManagerRowControlKind Kind,
        bool PointerInitiated);

    private sealed class TagManagerRowState
    {
        internal TagManagerRowState(
            string tagId,
            Grid row,
            Button colorButton,
            TextBox input,
            Button deleteButton,
            TextBlock errorText,
            StackPanel colorPalettePanel,
            ToggleButton[] colorChoices)
        {
            TagId = tagId;
            Row = row;
            ColorButton = colorButton;
            Input = input;
            DeleteButton = deleteButton;
            ErrorText = errorText;
            ColorPalettePanel = colorPalettePanel;
            ColorChoices = colorChoices;
        }

        internal string TagId { get; }
        internal Grid Row { get; }
        internal Button ColorButton { get; }
        internal TextBox Input { get; }
        internal Button DeleteButton { get; }
        internal TextBlock ErrorText { get; }
        internal StackPanel ColorPalettePanel { get; }
        internal ToggleButton[] ColorChoices { get; }
        internal bool Detached { get; set; }
    }

    internal static string FormatTagSelectorSummary(
        IReadOnlyList<string> selectedNames,
        double availableTextWidthDip,
        Func<string, double>? measureWidth = null)
    {
        ArgumentNullException.ThrowIfNull(selectedNames);
        if (selectedNames.Count == 0)
        {
            return "选择标签";
        }

        const int maxChars = 18;
        bool Fits(string candidate) =>
            candidate.Length <= maxChars &&
            (measureWidth is null || availableTextWidthDip <= 0 || measureWidth(candidate) <= availableTextWidthDip);

        static string TrimTo(string value, int limit)
        {
            if (limit <= 1)
            {
                return "…";
            }

            return value.Length <= limit ? value : ColorEmojiText.TruncateSafe(value, limit);
        }

        string FitSingle(string value)
        {
            if (Fits(value))
            {
                return value;
            }

            var upper = Math.Min(value.Length, maxChars);
            for (var length = upper; length >= 2; length--)
            {
                var candidate = ColorEmojiText.TruncateSafe(value, length);
                if (Fits(candidate))
                {
                    return candidate;
                }
            }

            return value.Length > 0 ? ColorEmojiText.FirstTextElement(value) + "…" : "…";
        }

        if (selectedNames.Count == 1)
        {
            return FitSingle(selectedNames[0]);
        }

        if (selectedNames.Count == 2)
        {
            var first = selectedNames[0];
            var second = selectedNames[1];
            var direct = $"{first}、{second}";
            if (Fits(direct))
            {
                return direct;
            }

            var maxTotalChars = maxChars - 1;
            for (var total = maxTotalChars; total >= 4; total--)
            {
                var firstBudget = Math.Min(first.Length, Math.Max(2, (total + 1) / 2));
                var secondBudget = Math.Min(second.Length, Math.Max(2, total - firstBudget));
                var leftover = total - firstBudget - secondBudget;
                if (leftover > 0)
                {
                    if (first.Length > firstBudget)
                    {
                        var give = Math.Min(leftover, first.Length - firstBudget);
                        firstBudget += give;
                        leftover -= give;
                    }

                    if (leftover > 0 && second.Length > secondBudget)
                    {
                        secondBudget += Math.Min(leftover, second.Length - secondBudget);
                    }
                }

                var candidate = $"{TrimTo(first, firstBudget)}、{TrimTo(second, secondBudget)}";
                if (Fits(candidate))
                {
                    return candidate;
                }
            }

            return FitSingle(direct);
        }

        var suffix = string.Create(CultureInfo.InvariantCulture, $" +{selectedNames.Count - 1}");
        var firstName = selectedNames[0];
        var combined = firstName + suffix;
        if (Fits(combined))
        {
            return combined;
        }

        var maxHeadChars = Math.Max(2, maxChars - suffix.Length);
        var headUpper = Math.Min(firstName.Length, maxHeadChars);
        for (var length = headUpper; length >= 2; length--)
        {
            var head = length < firstName.Length ? ColorEmojiText.TruncateSafe(firstName, length) : firstName;
            var candidate = head + suffix;
            if (Fits(candidate))
            {
                return candidate;
            }
        }

        return (firstName.Length > 0 ? ColorEmojiText.FirstTextElement(firstName) + "…" : "…") + suffix;
    }

    private void AttachMainTagSelectorSummaryFormatting(TagSelector selector)
    {
        if (selector.PopupTrigger.Content is not StackPanel content ||
            content.Children.OfType<TextBlock>().FirstOrDefault() is not { } triggerText)
        {
            return;
        }

        var descriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            TextBlock.TextProperty,
            typeof(TextBlock));
        var sourceDescriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            ColorEmojiText.SourceTextProperty,
            typeof(TextBlock));
        void OnSummarySourceChanged(object? _, EventArgs __) => SyncMainTagSelectorSummary(selector, triggerText);
        void OnSizeChanged(object _, SizeChangedEventArgs __) => SyncMainTagSelectorSummary(selector, triggerText);
        void OnTriggerPreparePlacement(object _, RoutedEventArgs __) => UpdateMainTagSelectorPopupPlacement(selector);
        void OnTriggerKeyPreparePlacement(object _, KeyEventArgs args)
        {
            if (args.Key is Key.Enter or Key.Space)
            {
                UpdateMainTagSelectorPopupPlacement(selector);
            }
        }
        void OnPopupOpenedPlacement(object? _, EventArgs __) => UpdateMainTagSelectorPopupPlacement(selector);

        descriptor?.AddValueChanged(triggerText, OnSummarySourceChanged);
        sourceDescriptor?.AddValueChanged(triggerText, OnSummarySourceChanged);
        selector.SizeChanged += OnSizeChanged;
        selector.PopupTrigger.PreviewMouseLeftButtonDown += OnTriggerPreparePlacement;
        selector.PopupTrigger.PreviewKeyDown += OnTriggerKeyPreparePlacement;
        selector.Popup.Opened += OnPopupOpenedPlacement;
        _tagSelectorSummaryDetachers.Add(() =>
        {
            descriptor?.RemoveValueChanged(triggerText, OnSummarySourceChanged);
            sourceDescriptor?.RemoveValueChanged(triggerText, OnSummarySourceChanged);
            selector.SizeChanged -= OnSizeChanged;
            selector.PopupTrigger.PreviewMouseLeftButtonDown -= OnTriggerPreparePlacement;
            selector.PopupTrigger.PreviewKeyDown -= OnTriggerKeyPreparePlacement;
            selector.Popup.Opened -= OnPopupOpenedPlacement;
        });
        SyncMainTagSelectorSummary(selector, triggerText);
    }

    private void UpdateMainTagSelectorPopupPlacement(TagSelector selector)
    {
        var popup = selector.Popup;
        var trigger = selector.PopupTrigger;
        if (!trigger.IsVisible || MainLayoutSurface.ActualHeight <= 0 || trigger.ActualHeight <= 0)
        {
            return;
        }

        Point triggerTopLeft;
        Point triggerBottomLeft;
        try
        {
            triggerTopLeft = trigger.TranslatePoint(new Point(0, 0), MainLayoutSurface);
            triggerBottomLeft = trigger.TranslatePoint(new Point(0, trigger.ActualHeight), MainLayoutSurface);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
        var estimatedHeight = surface.ActualHeight;
        if (estimatedHeight <= 0)
        {
            surface.Measure(new Size(460, 420));
            estimatedHeight = surface.DesiredSize.Height;
        }

        if (estimatedHeight <= 0)
        {
            estimatedHeight = 260;
        }

        var spaceBelow = MainLayoutSurface.ActualHeight - triggerBottomLeft.Y;
        var spaceAbove = triggerTopLeft.Y;
        if (spaceBelow < estimatedHeight + 16 && spaceAbove > spaceBelow)
        {
            popup.Placement = PlacementMode.Top;
            popup.VerticalOffset = surface.Margin.Bottom - 6;
        }
        else
        {
            popup.Placement = PlacementMode.Bottom;
            popup.VerticalOffset = 2;
        }
    }

    private void SyncMainTagSelectorSummary(TagSelector selector, TextBlock triggerText)
    {
        if (_syncingMainTagSelectorSummary)
        {
            return;
        }

        var trigger = selector.PopupTrigger;
        var buttonWidth = trigger.ActualWidth > 0
            ? trigger.ActualWidth
            : !double.IsNaN(selector.Width) && selector.Width > 0
                ? selector.Width
                : trigger.MinWidth;
        var availableWidth = Math.Max(
            48,
            buttonWidth - trigger.Padding.Left - trigger.Padding.Right - 2 - 20 - triggerText.Margin.Left - 2);
        triggerText.MaxWidth = availableWidth;

        var selectedNames = _desktopWorkspace.Snapshot.Settings.Tags
            .Where(tag => selector.SelectedTagIds.Contains(tag.Id))
            .Select(tag => tag.Name)
            .ToArray();
        if (selector.SelectedTagIds.Count > 0 && selectedNames.Length == 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(triggerText).PixelsPerDip;
        if (dpi <= 0)
        {
            dpi = 1.0;
        }

        var typeface = new Typeface(
            triggerText.FontFamily,
            triggerText.FontStyle,
            triggerText.FontWeight,
            triggerText.FontStretch);
        var fontSize = triggerText.FontSize > 0 ? triggerText.FontSize : 13.0;
        double Measure(string text) => new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            triggerText.FlowDirection,
            typeface,
            fontSize,
            Brushes.Black,
            dpi).WidthIncludingTrailingWhitespace;

        var formatted = FormatTagSelectorSummary(selectedNames, availableWidth, Measure);
        if (string.Equals(ColorEmojiText.GetSourceText(triggerText), formatted, StringComparison.Ordinal))
        {
            return;
        }

        _syncingMainTagSelectorSummary = true;
        try
        {
            ColorEmojiText.SetText(triggerText, formatted);
        }
        finally
        {
            _syncingMainTagSelectorSummary = false;
        }
    }

    private void CreateTagFromSelector(object? sender, string name)
    {
        if (CreateTag(name, sender as TagSelector) is { } tag && sender is TagSelector selector)
        {
            selector.SelectedTagIds.Add(tag.Id);
            selector.SetSelection(selector.SelectedTagIds);
        }
    }

    private RadioButton[] NewTagColorRadios() =>
        [NewTagColorWarmWhite, NewTagColorPeach, NewTagColorNoteYellow, NewTagColorCoral];

    private void OnNewTagColorKeyDown(object? sender, KeyEventArgs args)
    {
        if (sender is not RadioButton { IsEnabled: true } source)
        {
            return;
        }

        if (args.Key is Key.Enter or Key.Space)
        {
            source.IsChecked = true;
            args.Handled = true;
            return;
        }

        if (args.Key is not (Key.Left or Key.Up or Key.Right or Key.Down))
        {
            return;
        }

        var radios = NewTagColorRadios();
        var current = Array.IndexOf(radios, source);
        if (current < 0) return;
        var direction = args.Key is Key.Left or Key.Up ? -1 : 1;
        var target = radios[(current + direction + radios.Length) % radios.Length];
        target.IsChecked = true;
        target.Focus();
        Keyboard.Focus(target);
        args.Handled = true;
    }

    private void SelectDefaultNewTagColor()
    {
        var radios = NewTagColorRadios();
        var selected = _desktopWorkspace.Snapshot.Settings.Tags.Count % radios.Length;
        for (var index = 0; index < radios.Length; index++)
        {
            radios[index].IsChecked = index == selected;
        }
    }

    private string SelectedNewTagColor()
    {
        var selected = NewTagColorRadios().FirstOrDefault(radio => radio.IsChecked == true);
        var colors = DefaultTagColors;
        return selected?.Tag is string brushKey
            ? ApplicationTheme.DayHexFor(brushKey)
            : colors[_desktopWorkspace.Snapshot.Settings.Tags.Count % colors.Count];
    }

    private TagRecord? CreateTag(string name, TagSelector? selector)
    {
        var normalized = name.Trim();
        if (normalized.Length == 0)
        {
            const string emptyMessage = "请输入标签名称。";
            if (selector is not null)
            {
                selector.ShowCreateError(emptyMessage);
            }
            else
            {
                ShowNewTagError(emptyMessage);
            }

            return null;
        }

        var colors = DefaultTagColors;
        var color = selector is null
            ? SelectedNewTagColor()
            : colors[_desktopWorkspace.Snapshot.Settings.Tags.Count % colors.Count];
        var result = _desktopWorkspace.Apply(new CreateTagChange(normalized, color));
        if (!result.Succeeded)
        {
            if (selector is not null)
            {
                selector.ShowCreateError(result.Error);
            }
            else
            {
                ShowNewTagError(result.Error);
            }

            return null;
        }

        if (selector is not null)
        {
            selector.ClearCreateError();
        }
        else
        {
            ClearNewTagError();
            NewTagInput.Clear();
            SelectDefaultNewTagColor();
            SetMessage(TagManagerMessage, "标签已创建。", false);
        }

        return result.CreatedTag;
    }

    private void ShowNewTagError(string message)
    {
        _newTagErrorMessage = message;
        SetMessage(TagManagerMessage, message, true);
        AutomationProperties.SetHelpText(TagManagerMessage, message);
        AutomationProperties.SetHelpText(NewTagInput, message);
        InputErrorState.SetHasError(NewTagInput, !string.IsNullOrWhiteSpace(message));
        if (TagManagerPopup.IsOpen)
        {
            NewTagInput.Focus();
            Keyboard.Focus(NewTagInput);
        }
    }

    private void ClearNewTagError()
    {
        var previousMessage = _newTagErrorMessage;
        var hasError = InputErrorState.GetHasError(NewTagInput);
        if (string.IsNullOrEmpty(previousMessage) && !hasError)
        {
            return;
        }

        _newTagErrorMessage = string.Empty;
        InputErrorState.SetHasError(NewTagInput, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(NewTagInput),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(NewTagInput, string.Empty);
        }

        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(TagManagerMessage.Text, previousMessage, StringComparison.Ordinal))
        {
            UiAccessibility.Announce(TagManagerMessage, string.Empty);
            AutomationProperties.SetHelpText(TagManagerMessage, string.Empty);
        }
    }

    private void UpdateFilter(Func<DesktopWorkspaceFilter, DesktopWorkspaceFilter> update)
    {
        ClearReminderSourceReveal();
        _desktopWorkspace.ApplyFilter(update(_desktopWorkspace.Snapshot.Filter));
    }

    private void SetCountdownFilter(CountdownStatusFilter filter)
    {
        CountdownAllFilter.IsChecked = filter == CountdownStatusFilter.All;
        CountdownActiveFilter.IsChecked = filter == CountdownStatusFilter.Active;
        CountdownExpiredFilter.IsChecked = filter == CountdownStatusFilter.Expired;
        UpdateFilter(current => current with { CountdownStatus = filter });
    }

    private void SetNoteFilter(NoteStatusFilter filter)
    {
        NoteAllFilter.IsChecked = filter == NoteStatusFilter.All;
        NoteActiveFilter.IsChecked = filter == NoteStatusFilter.Active;
        NoteCompletedFilter.IsChecked = filter == NoteStatusFilter.Completed;
        UpdateFilter(current => current with { NoteStatus = filter });
    }

    private void SyncFilterControlsFromSnapshot(DesktopWorkspaceFilter filter)
    {
        CountdownAllFilter.IsChecked = filter.CountdownStatus == CountdownStatusFilter.All;
        CountdownActiveFilter.IsChecked = filter.CountdownStatus == CountdownStatusFilter.Active;
        CountdownExpiredFilter.IsChecked = filter.CountdownStatus == CountdownStatusFilter.Expired;
        NoteAllFilter.IsChecked = filter.NoteStatus == NoteStatusFilter.All;
        NoteActiveFilter.IsChecked = filter.NoteStatus == NoteStatusFilter.Active;
        NoteCompletedFilter.IsChecked = filter.NoteStatus == NoteStatusFilter.Completed;
        NoteUndatedFilter.IsChecked = filter.UndatedNotesOnly;
        DateTime? parsedDate = null;
        if (!filter.UndatedNotesOnly &&
            !string.IsNullOrWhiteSpace(filter.NoteDate) &&
            DateTime.TryParseExact(
                filter.NoteDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var exactDate))
        {
            parsedDate = exactDate;
        }

        SetNoteDateFilterSilently(parsedDate);
    }

    private void ReturnFocusToFilterTrigger()
    {
        if (!FilterButton.IsVisible || !FilterButton.IsEnabled || !FilterButton.Focusable)
        {
            return;
        }

        FocusManager.SetFocusedElement(this, FilterButton);
        FilterButton.Focus();
        Keyboard.Focus(FilterButton);
    }

    private void ClearFilters()
    {
        if (_workspace == WorkspaceKind.Countdowns)
        {
            UpdateFilter(current => current with
            {
                SelectedTagIds = Array.Empty<string>(),
                MatchMode = TagMatchMode.Any,
                UntaggedOnly = false,
                CountdownStatus = CountdownStatusFilter.All
            });
            return;
        }

        _noteSearchDebounceTimer.Stop();
        SetNoteSearchTextSilently(string.Empty);
        _lastSyncedFilterNoteSearch = string.Empty;
        UpdateFilter(current => DesktopWorkspaceFilter.Empty with
        {
            CountdownStatus = current.CountdownStatus
        });
    }

    private void UpdateFilterSummary()
    {
        var count = _desktopWorkspace.Snapshot.AppliedFilterCount;
        // #154：只更新筛选文字，不再整体替换 Button.Content——原实现把 XAML 里的漏斗图标+
        // 文字 StackPanel 换成纯字符串，运行时第一次摘要刷新后漏斗即消失（v22 帧实证只剩「筛选」）。
        FilterButtonText.Text = count == 0 ? "筛选" : $"筛选 · {count}";
        FilterButton.Width = count >= 10 ? double.NaN : 99;
        FilterButton.SetResourceReference(Control.BackgroundProperty, count > 0 ? "PeachTintBrush" : "SecondaryCapsuleBrush");
        FilterButton.SetResourceReference(Control.BorderBrushProperty, count > 0 ? "PeachRailBrush" : "SecondaryCapsuleBorderBrush");
        MotionBehavior.SetCommandActive(FilterButton, count > 0);
        FilterButtonText.FontWeight = count > 0 ? FontWeights.SemiBold : FontWeights.Normal;
        AutomationProperties.SetName(FilterButton, count == 0 ? "打开筛选" : $"打开筛选，已应用 {count} 项");
        RenderStatusFilterSummary();
    }

    private void RefreshDefaultNoteDate(DateTimeOffset beijingNow)
    {
        if (_editingNoteId is not null || _noteDateDirty || NoteDate.SelectedDate == beijingNow.Date)
        {
            return;
        }

        _settingDefaultDate = true;
        NoteDate.SelectedDate = beijingNow.Date;
        _settingDefaultDate = false;
    }

    private static string BuildTagRenderSignature(IReadOnlyList<TagRecord> tags) =>
        string.Create(CultureInfo.InvariantCulture, $"{tags.Count}|") +
        string.Join(
            "|",
            tags.Select(static tag => string.Create(
                CultureInfo.InvariantCulture,
                $"{tag.Id.Length}:{tag.Id}/{tag.Name.Length}:{tag.Name}/{tag.Color?.Length ?? -1}:{tag.Color}")));

    // #364：倒计时与管理/悬浮便签共用同一芯片构造；rowGap 只控制折行后的行距。
    private WrapPanel CreateTagChips(IReadOnlyList<string> tagIds, double rowGap = 0)
    {
        var panel = new WrapPanel();
        PopulateTagChips(panel, tagIds, rowGap);
        return panel;
    }

    private void PopulateTagChips(WrapPanel panel, IReadOnlyList<string> tagIds, double rowGap = 0) =>
        SharedTagChip.Populate(
            this,
            panel,
            _desktopWorkspace.Snapshot.Settings.Tags,
            tagIds,
            rowGap);

    private void AlignRowCommands(Button edit, Button delete)
    {
        edit.Width = delete.Width = 64;
        edit.Height = delete.Height = 34;
        edit.Margin = new Thickness(4, 0, 0, 0);
        delete.Margin = new Thickness((double)FindResource("SpacingUnit"), 0, 0, 0);
    }

    private Border Card(UIElement content, string backgroundResource)
    {
        var card = new Border
        {
            Child = content,
            Margin = new Thickness(0, 0, 0, 9),
            Padding = new Thickness(16),
            BorderThickness = new Thickness(1)
        };
        // #250：倒计时条目卡与便签卡同用 §13.3 RadiusCard（§5 卡片 8px 刻度）。
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
        card.SetResourceReference(Border.BackgroundProperty, backgroundResource);
        card.SetResourceReference(Border.BorderBrushProperty, "PeachLineBrush");
        return card;
    }

    private NoteSelectionCard NoteCard(UIElement content, bool useWhiteSurface)
    {
        var card = new NoteSelectionCard
        {
            Child = content,
            SurfaceResource = useWhiteSurface ? "NoteWhiteBrush" : "NoteBrush",
            BoundaryResource = useWhiteSurface ? "PeachLineBrush" : "NoteLineBrush",
            // #153：卡片内边距与卡间距消费间距 token（§13.3 SpacingCardPadding=14 / SpacingUnit=8），
            // 不再各写字面量。
            Margin = new Thickness(0, 0, 0, (double)FindResource("SpacingUnit")),
            Padding = new Thickness((double)FindResource("SpacingCardPadding")),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
        card.SetResourceReference(
            Border.BackgroundProperty,
            useWhiteSurface ? "NoteWhiteBrush" : "NoteBrush");
        card.SetResourceReference(
            Border.BorderBrushProperty,
            useWhiteSurface ? "PeachLineBrush" : "NoteLineBrush");
        return card;
    }

    // #257：行内动作统一由 InlineActionButton 构造；原 #227/#247 的 53×33、caption、4 DIP、
    // 铅笔/垃圾桶、危险语义与「（Delete）」提示均在共享契约内保留。

    private IEnumerable<FrameworkElement> FindCoreControls()
    {
        yield return CountdownName;
        yield return CountdownDate;
        yield return CountdownTime;
        yield return CountdownReminderHelp;
        yield return CountdownReminderNoRadio;
        yield return CountdownReminderTimeRadio;
        yield return CountdownReminderCustomRadio;
        yield return SaveCountdownButton;
        yield return DisplayPrecision;
        yield return MonthlySalary;
        yield return WorkStart;
        yield return WorkEnd;
        yield return SavePreferencesButton;
        yield return MinimizeButton;
        yield return CloseButton;
        yield return NoteText;
        yield return NoteDate;
        yield return SaveNoteButton;
        yield return NoteSearch;
        yield return ResetCountdownOrderButton;
        yield return FilterButton;
        yield return TagManagerButton;
    }

    private static void NameControl(FrameworkElement control, string name) =>
        UiAccessibility.Name(control, name);

    // #156/#216：数量文字只在句子真正变化时进入播报入口，分钟级刷新不空播。
    private static void SetRecordCountText(TextBlock target, string text) =>
        UiAccessibility.Announce(target, text);

    // #156：可见标签 → 输入的标签关系表（主窗全部带可见文字的字段）。输入一律不携带与
    // 标签重复的显式自动化名；仅在标签文本比原自动化名更短时，把原语境写入帮助文本。
    private void WireFieldLabelRelations()
    {
        LabelFor(CountdownNameLabel, CountdownName);
        LabelFor(CountdownDateLabel, CountdownDate);
        LabelFor(CountdownTimeLabel, CountdownTime);
        LabelFor(DisplayPrecisionLabel, DisplayPrecision, "悬浮窗显示精度");
        LabelFor(MonthlySalaryLabel, MonthlySalary);
        LabelFor(WorkStartLabel, WorkStart);
        LabelFor(WorkEndLabel, WorkEnd);
        LabelFor(NoteTextLabel, NoteText);
        LabelFor(NoteDateLabel, NoteDate);
        LabelFor(NoteSearchLabel, NoteSearch);
        LabelFor(NoteDateFilterLabel, NoteDateFilter, "按便签日期筛选");
        LabelFor(NewTagInputLabel, NewTagInput);
    }

    private static void LabelFor(FrameworkElement label, FrameworkElement input, string? helpText = null)
    {
        AutomationProperties.SetLabeledBy(input, label);
        if (helpText is not null)
        {
            AutomationProperties.SetHelpText(input, helpText);
        }
    }

    private void SetMessage(TextBlock target, string text, bool isError)
    {
        if (!ReferenceEquals(target, StatusText))
        {
            UiAccessibility.Announce(target, text, block => block.SetResourceReference(
                TextBlock.ForegroundProperty,
                isError ? "DangerBrush" : "SuccessBrush"));
            return;
        }

        CancelStatusSuccess();
        _statusErrorActive = isError && !string.IsNullOrWhiteSpace(text);
        if (_statusErrorActive)
        {
            StatusText.ToolTip = text;
            UiAccessibility.Announce(StatusText, text, block =>
                block.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush"));
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            RenderStatusFilterSummary();
            return;
        }

        _statusSuccessActive = true;
        _statusSuccessHoldFinished = false;
        StatusText.ToolTip = text;
        UiAccessibility.Announce(StatusText, text, block =>
            block.SetResourceReference(TextBlock.ForegroundProperty, "StatusSuccessBrush"));
        _statusSuccessHoldTimer.Start();
    }

    private bool StatusInteractionPresent =>
        _statusPointerInside || StatusText.IsMouseOver || StatusText.IsKeyboardFocusWithin ||
        MainStatusUndoButton.IsVisible;

    private void SetStatusPointerInside(bool inside)
    {
        _statusPointerInside = inside;
        OnStatusInteractionChanged();
    }

    private void OnStatusInteractionChanged()
    {
        if (!_statusSuccessActive) return;
        if (_statusSuccessFadeClock is { } clock)
        {
            if (StatusInteractionPresent) clock.Controller.Pause();
            else clock.Controller.Resume();
            return;
        }

        if (_statusSuccessHoldFinished && !StatusInteractionPresent)
        {
            TryBeginStatusSuccessFade();
        }
    }

    private void OnStatusSuccessHoldElapsed(object? sender, EventArgs args)
    {
        _statusSuccessHoldTimer.Stop();
        _statusSuccessHoldFinished = true;
        TryBeginStatusSuccessFade();
    }

    private void TryBeginStatusSuccessFade()
    {
        if (!_statusSuccessActive || StatusInteractionPresent || _statusSuccessFadeClock is not null) return;
        var duration = TryFindResource("MotionStatusSuccessFadeDuration") is Duration { HasTimeSpan: true } configured
            ? configured.TimeSpan
            : MotionTokens.StatusSuccessFadeDuration;
        duration = ApplicationTheme.GetEffectiveMotionDuration(duration);
        if (duration <= TimeSpan.Zero)
        {
            CompleteStatusSuccess();
            return;
        }

        var animation = new DoubleAnimation(1, 0, new Duration(duration))
        {
            EasingFunction = TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut()
        };
        var clock = animation.CreateClock();
        clock.Completed += OnStatusSuccessFadeCompleted;
        _statusSuccessFadeClock = clock;
        StatusText.ApplyAnimationClock(UIElement.OpacityProperty, clock);
    }

    private void OnStatusSuccessFadeCompleted(object? sender, EventArgs args)
    {
        if (_statusSuccessActive) CompleteStatusSuccess();
    }

    private void CompleteStatusSuccess()
    {
        CancelStatusSuccess();
        _statusErrorActive = false;
        RenderStatusFilterSummary();
    }

    private void CancelStatusSuccess()
    {
        _statusSuccessHoldTimer.Stop();
        _statusSuccessHoldFinished = false;
        _statusSuccessActive = false;
        if (_statusSuccessFadeClock is { } clock)
        {
            clock.Completed -= OnStatusSuccessFadeCompleted;
            _statusSuccessFadeClock = null;
        }

        StatusText.BeginAnimation(UIElement.OpacityProperty, null);
        StatusText.Opacity = 1;
    }

    private void RenderStatusFilterSummary()
    {
        if (_statusSuccessActive || _statusErrorActive) return;
        var filtered = _desktopWorkspace.Snapshot.AppliedFilterCount > 0;
        var summary = filtered ? $"已筛选：{RecordCountText.Text}" : string.Empty;
        StatusText.ToolTip = string.IsNullOrWhiteSpace(summary) ? null : summary;
        UiAccessibility.Announce(
            StatusText,
            summary,
            block => block.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush"));
    }

    // #151/#303：字段级错误反馈（镜像悬浮窗快速新增）——错误文本完整出现在字段旁、不裁切；
    // 名称/帮助文本同步到错误行与来源控件，来源输入挂上独立错误边框，修正字段值后立即清除。
    private static void ShowCountdownValidationError(TextBlock field, string message, Control source)
    {
        SetFieldError(field, message);
        AutomationProperties.SetHelpText(source, message);
        InputErrorState.SetHasError(source, !string.IsNullOrWhiteSpace(message));
    }

    private static void ShowPreferenceFieldError(TextBlock field, string message, Control source)
    {
        SetFieldError(field, message);
        AutomationProperties.SetHelpText(source, message);
        InputErrorState.SetHasError(source, !string.IsNullOrWhiteSpace(message));
    }

    private void ClearCountdownFieldErrors()
    {
        ClearCountdownFieldError(CountdownNameError);
        ClearCountdownFieldError(CountdownDateError);
        ClearCountdownFieldError(CountdownTimeError);
    }

    private void ShowNoteValidationError(TextBlock field, string message, Control source)
    {
        SetFieldError(field, message);
        AutomationProperties.SetHelpText(source, message);
        InputErrorState.SetHasError(source, !string.IsNullOrWhiteSpace(message));
    }

    private void ClearNoteFieldErrors()
    {
        ClearNoteFieldError(NoteTextError);
        ClearNoteFieldError(NoteDateError);
    }

    private void ClearNoteFieldError(TextBlock field)
    {
        var previousMessage = field.Text;
        SetFieldError(field, string.Empty);
        var source = NoteValidationControl(field);
        if (source is not null)
        {
            if (string.Equals(
                    AutomationProperties.GetHelpText(source),
                    previousMessage,
                    StringComparison.Ordinal))
            {
                AutomationProperties.SetHelpText(source, string.Empty);
            }

            InputErrorState.SetHasError(source, false);
        }

        if (!string.IsNullOrWhiteSpace(previousMessage) &&
            string.Equals(NoteMessage.Text, previousMessage, StringComparison.Ordinal))
        {
            UiAccessibility.Announce(NoteMessage, string.Empty);
        }
    }

    private void ClearPreferenceFieldErrors()
    {
        ClearPreferenceFieldError(MonthlySalaryError);
        ClearPreferenceFieldError(WorkStartError);
        ClearPreferenceFieldError(WorkEndError);
        ClearPreferencesSaveError();
    }

    private void ClearPreferencesSaveError()
    {
        var previousMessage = PreferencesSaveError.Text;
        SetFieldError(PreferencesSaveError, string.Empty);
        if (!string.IsNullOrWhiteSpace(previousMessage) &&
            string.Equals(ColorEmojiText.GetSourceText(StatusText), previousMessage, StringComparison.Ordinal))
        {
            CancelStatusSuccess();
            _statusErrorActive = false;
            RenderStatusFilterSummary();
        }
    }

    private void ClearCountdownFieldError(TextBlock field)
    {
        var previousMessage = field.Text;
        SetFieldError(field, string.Empty);
        foreach (var control in CountdownValidationControls(field))
        {
            if (string.Equals(
                    AutomationProperties.GetHelpText(control),
                    previousMessage,
                    StringComparison.Ordinal))
            {
                AutomationProperties.SetHelpText(control, string.Empty);
            }

            InputErrorState.SetHasError(control, false);
        }

        if (!string.IsNullOrWhiteSpace(previousMessage) &&
            string.Equals(CountdownMessage.Text, previousMessage, StringComparison.Ordinal))
        {
            UiAccessibility.Announce(CountdownMessage, string.Empty);
        }
    }

    private void ClearPreferenceFieldError(TextBlock field)
    {
        var previousMessage = field.Text;
        SetFieldError(field, string.Empty);
        var source = PreferenceValidationControl(field);
        if (source is not null)
        {
            if (string.Equals(
                    AutomationProperties.GetHelpText(source),
                    previousMessage,
                    StringComparison.Ordinal))
            {
                AutomationProperties.SetHelpText(source, string.Empty);
            }

            InputErrorState.SetHasError(source, false);
        }

        if (!string.IsNullOrWhiteSpace(previousMessage) &&
            string.Equals(ColorEmojiText.GetSourceText(StatusText), previousMessage, StringComparison.Ordinal))
        {
            CancelStatusSuccess();
            _statusErrorActive = false;
            RenderStatusFilterSummary();
        }
    }

    private Control? PreferenceValidationControl(TextBlock field)
    {
        if (ReferenceEquals(field, MonthlySalaryError))
        {
            return MonthlySalary;
        }

        if (ReferenceEquals(field, WorkStartError))
        {
            return WorkStart;
        }

        if (ReferenceEquals(field, WorkEndError))
        {
            return WorkEnd;
        }

        return null;
    }

    private static void SetFieldError(TextBlock field, string message)
    {
        UiAccessibility.Announce(field, message, block =>
        {
            AutomationProperties.SetHelpText(block, message);
            block.Visibility = string.IsNullOrWhiteSpace(message)
                ? Visibility.Collapsed
                : Visibility.Visible;
        });
    }

    private IEnumerable<Control> CountdownValidationControls(TextBlock field)
    {
        if (ReferenceEquals(field, CountdownNameError))
        {
            yield return CountdownName;
            yield break;
        }

        if (ReferenceEquals(field, CountdownTimeError))
        {
            yield return CountdownTime;
            yield break;
        }

        yield return CountdownDate;
    }

    private Control? NoteValidationControl(TextBlock field)
    {
        if (ReferenceEquals(field, NoteTextError))
        {
            return NoteText;
        }

        if (ReferenceEquals(field, NoteDateError))
        {
            return NoteDate;
        }

        return null;
    }

    private void LoadCharacterAssets(string assetRoot)
    {
        _coast = new MainCoast(assetRoot, _logger);
        var characterRoot = Path.Combine(assetRoot, "assets");
        // #231 空态插画只用于两页空列表，保持原 92×64 解码预算。
        BitmapImage? Mascot(string file, int width, int height)
        {
            try
            {
                return LoadImage(Path.Combine(characterRoot, file), width, height) ?? throw new FileNotFoundException(file);
            }
            catch (Exception error) when (MainCoast.IsAssetError(error))
            {
                _logger.Warning("MainMascotUnavailable", error);
                return null;
            }
        }
        CountdownEmptyMascot.Source = Mascot("sanrio-official-cinnamoroll.png", 92, 0);
        NotesEmptyMascot.Source = Mascot("sanrio-official-mymelody.png", 0, 64);
    }

    private void UpdateReferenceDecorationVisibility()
    {
        var contrast = ApplicationTheme.HighContrastEnabled;
        var decorationVisibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        MainReferenceDecorationLayer.Visibility = decorationVisibility;
        MainDecorationBandSpacer.Visibility = decorationVisibility;
        CountdownDecorationSpacer.Visibility = decorationVisibility;
        CountdownDecorationBottomSpacer.Visibility = decorationVisibility;
        NotesDecorationSpacer.Visibility = decorationVisibility;
        CountdownDecoTextTop.Visibility = Visibility.Collapsed;
        CountdownDecoTextBottom.Visibility = Visibility.Collapsed;
        NotesDecoText.Visibility = Visibility.Collapsed;
        UpdateCountdownListHeight();
        CountdownEmptyMascot.Visibility = !contrast && _desktopWorkspace.Snapshot.Settings.Countdowns.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
        NotesEmptyMascot.Visibility = !contrast && _desktopWorkspace.Snapshot.Settings.Notes.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
        // 任意海岸分层失败时保持不透明同色底和全部原生命令，不叠加旧角色面板。
        var useReferenceDecorations = _workspace == WorkspaceKind.Notes
            ? NotesReferenceDecoration.Source is not null
            : CountdownReferenceDecoration.Source is not null;
        CharacterBackgroundLayer.Visibility = CharacterPanelLayer.Visibility = Visibility.Collapsed;
        CountdownReferenceDecoration.Visibility =
            useReferenceDecorations && _workspace == WorkspaceKind.Countdowns
                ? Visibility.Visible
                : Visibility.Collapsed;
        NotesReferenceDecoration.Visibility =
            useReferenceDecorations && _workspace == WorkspaceKind.Notes
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    internal static BitmapImage? LoadImage(string path, int decodePixelWidth = 0, int decodePixelHeight = 0)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0)
        {
            image.DecodePixelWidth = decodePixelWidth;
        }

        if (decodePixelHeight > 0)
        {
            image.DecodePixelHeight = decodePixelHeight;
        }

        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }
}

internal static class MainShortcutInput
{
    private static readonly ConditionalWeakTable<KeyEventArgs, ModifierKeysBox> InjectedModifiers = new();

    public static ModifierKeys ResolveModifiers(KeyEventArgs args) =>
        InjectedModifiers.TryGetValue(args, out var value)
            ? value.Modifiers
            : Keyboard.Modifiers;

    public static IDisposable InjectModifiers(KeyEventArgs args, ModifierKeys modifiers)
    {
        InjectedModifiers.Add(args, new ModifierKeysBox(modifiers));
        return new ModifierInjection(args);
    }

    private sealed record ModifierKeysBox(ModifierKeys Modifiers);

    private sealed class ModifierInjection(KeyEventArgs args) : IDisposable
    {
        public void Dispose() => InjectedModifiers.Remove(args);
    }
}

internal sealed class MainCountdownBlocksHost
{
    public required Grid Surface { get; init; }

    public bool IsPrimary { get; init; }

    // #240：上次渲染的剩余文本、分格形状键、DPI 缩放与按分格顺序的数值文字实例，
    // 供下一拍判定跳过、就地或重建。
    public string? LastRenderedText { get; set; }

    public string? ShapeKey { get; set; }

    public double DpiScale { get; set; }

    public IReadOnlyList<TextBlock> Values { get; set; } = [];
}

internal sealed record MainWindowActivationState(
    WorkspaceKind Workspace,
    DesktopWorkspaceFilter Filter,
    string CountdownDraft,
    string NoteDraft,
    string NoteSearch,
    DateTime? NoteDateFilter,
    string? EditingCountdownId,
    string? EditingNoteId);

internal enum CountdownReminderMode
{
    None,
    AtDeadline,
    Custom
}
