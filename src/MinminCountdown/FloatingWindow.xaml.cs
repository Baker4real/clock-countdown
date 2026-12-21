using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace MinminCountdown;

public sealed partial class FloatingWindow : Window
{
    private const double CountdownScrollBarSafeOffset = 76;
    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly HolidayCalendar _calendar;
    private readonly IManagerWorkspaceHost _manager;
    private WorkspaceKind _workspace = WorkspaceKind.Countdowns;
    private WorkspaceKind _renderedWorkspace = WorkspaceKind.Countdowns;
    private readonly Dictionary<WorkspaceKind, double> _workspaceScrollOffsets = new();
    private (string NoteId, string? Role)? _lastFocusedNoteControl;
    private bool _recoveryAnnounced;
    private readonly Dictionary<string, string> _noteCardErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderedRemainingBlocks> _countdownRemainingBlocks = new(StringComparer.Ordinal);
    // #240：倒计时行根（卡片 Border 里承载行名的 Grid），按行键登记，逐拍随剩余时间改名。
    private readonly Dictionary<string, FrameworkElement> _countdownRowRoots = new(StringComparer.Ordinal);
    private int _floatingRowsRenderVersion;
    private string? _floatingRenderSignature;
    private bool _hasBeenVisible;
    private bool _nativeWindowHidden;
    private bool _settingDefaultDate;
    private bool _dateDirty;
    private bool _searchExpanded;
    private bool _syncingSearch;
    private int _searchFocusRequestVersion;
    private bool _quickAddExpanded;
    private bool _submittingQuickAdd;
    private bool _earningsHidden;
    private bool _bottomIncomeHovered;
    private long _lastRenderedClockSecond = long.MinValue;
    private DesktopWorkspaceSnapshot? _lastRenderedSnapshot;
    private string? _lastRenderedCalendarState;
    private bool _lastRenderedEarningsHidden;
    private bool _lastRenderedRecoveryVisible;
    private double _lastRenderedDpiScale;
    private IReadOnlyList<ReminderRule> _floatingReminderRules = Array.Empty<ReminderRule>();
    private FloatingThemePalette? _activeTheme;
    private bool _isApplyingBottomAnchor;
    private bool _trackManualWindowPlacement;
    private bool _hasManualWindowPlacement;
    private Point? _bottomAnchorPosition;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;
    private readonly string _assetRoot;
    private readonly DiagnosticLogger? _diagnostics;
    private bool _assetsLoaded;
    private string _floatingTagCreateError = string.Empty;
    private NoteCompletionExit? _noteCompletionExit;
    private bool _committingFloatingUndo;
    private bool _committingNoteDelete;
    private bool _committingNoteCompletion;
    private WeakReference<FrameworkElement>? _lastFocusedControl;
    private WeakReference<FrameworkElement>? _focusBeforeHide;

    internal FloatingWindow(
        DesktopWorkspace desktopWorkspace,
        HolidayCalendar calendar,
        IManagerWorkspaceHost manager,
        string assetRoot,
        bool deferAssets = false,
        DiagnosticLogger? diagnostics = null)
    {
        _desktopWorkspace = desktopWorkspace;
        _calendar = calendar;
        _manager = manager;
        _assetRoot = assetRoot;
        _diagnostics = diagnostics ?? (Application.Current as App)?.DiagnosticLogger;
        InitializeComponent();
        Resources["FloatingIndicatorOverlay"] = Brushes.Transparent;
        _coastIndicator = new SegmentIndicator(FloatingHeaderGrid, CoastIndicatorLayer, CoastIndicator);
        FloatingHeaderGrid.SizeChanged += (_, _) => _coastIndicator.SynchronizeWithCurrentTarget();
        CoastIndicator.RenderTransform.Changed += UpdateMovingLabels;
        if (!deferAssets)
        {
            LoadAssets(assetRoot);
        }

        ConfigureControls();
        WireEvents();
        WindowWorkAreaGeometry.TrackChanges(this, Reanchor);
        DpiChanged += (_, args) => ApplyCoastScene(ApplicationTheme.HighContrastEnabled, args.NewDpi.DpiScaleX);
        Loaded += (_, _) =>
        {
            ArrangeClockScene();
            _coastIndicator.SynchronizeWithCurrentTarget();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        ApplyTheme();
        _desktopWorkspace.StateChanged += OnDisplayStateChanged;
        _calendar.StateChanged += OnDisplayStateChanged;
        SourceInitialized += TrackArrivalInterruptions;
        ShowWorkspace(WorkspaceKind.Countdowns);
    }

    internal void LoadDeferredAssets()
    {
        if (_assetsLoaded)
        {
            return;
        }

        LoadAssets(_assetRoot);
        ApplyTheme();
        Refresh();
    }

    internal bool UsesDedicatedThemePalette =>
        _activeTheme is not null &&
        SurfacesFollowActiveTheme &&
        ReferenceEquals(FloatingTitle.Foreground, FindResource(_coast ? "FloatingClockInkBrush" : _activeTheme.HeaderTextBrushKey)) &&
        ReferenceEquals(FloatingReminderRulesSummary.Foreground, FindResource(_activeTheme.NoteInputTextBrushKey)) &&
        ReferenceEquals(FloatingNoteTextError.Foreground, FindResource(_activeTheme.ErrorBrushKey)) &&
        ReferenceEquals(FloatingNoteDateError.Foreground, FindResource(_activeTheme.ErrorBrushKey)) &&
        ReferenceEquals(FloatingReminderMessage.Foreground, FindResource(_activeTheme.ErrorBrushKey)) &&
        ReferenceEquals(FloatingNoteMessage.Foreground, FindResource(_activeTheme.ErrorBrushKey)) &&
        ReferenceEquals(FloatingCountdownsButton.Style, FindResource(_coast ? "DuskHeaderSegmentButton" : "FloatingHeaderSegmentButton")) &&
        ReferenceEquals(FloatingNotesButton.Style, FindResource(_coast ? "DuskHeaderSegmentButton" : "FloatingHeaderSegmentButton")) &&
        ReferenceEquals(MinimizeToTrayButton.Style, FindResource("FloatingHeaderIconButton")) &&
        ReferenceEquals(OpenManagerButton.Style, FindResource("FloatingHeaderIconButton")) &&
        ReferenceEquals(CloseFloatingButton.Style, FindResource("FloatingHeaderIconButton")) &&
        PlushSceneFollowsActiveTheme;

    private bool SurfacesFollowActiveTheme =>
        _activeTheme is not null &&
        FloatingDayRasterScene.Visibility == Visibility.Visible &&
        IsTransparent(TaskCard.Background) &&
        IsTransparent(TaskCard.BorderBrush) &&
        IsTransparent(FloatingHeaderSurface.Background) &&
        IsTransparent(FloatingHeaderSurface.BorderBrush) &&
        (_coast && (!_coastReady || _recovery) ? ReferenceEquals(FloatingThemeBackdrop.Background, FindResource("FloatingDuskSurfaceBrush")) :
            IsTransparent(FloatingThemeBackdrop.Background)) &&
        IsTransparent(FloatingThemeBackdrop.BorderBrush) &&
        FloatingRows.Margin.Equals(_coast ? new Thickness(11, 0, 11, 0) : new Thickness(9, 13, 10, 0));

    internal IReadOnlyList<string> DayRasterComponentAssetNames =>
    [
        AssetName(DuskBay.Source),
        AssetName(DuskTram.Source),
        AssetName(DuskCloud.Source),
        AssetName(DuskFlowers.Source),
        AssetName(DuskStation.Source),
        AssetName(DuskPetals.Source)
    ];

    internal bool DayRasterShellAndHeaderLoaded =>
        _coastLoaded &&
        DuskBay.Source is not null &&
        DuskCloud.Source is not null;

    internal bool DayRasterDecorationsAreNonInteractive =>
        !FloatingDayRasterScene.IsHitTestVisible &&
        !DayOuterShellImage.IsHitTestVisible &&
        !DayHeaderImage.IsHitTestVisible &&
        !DayMascotsImage.IsHitTestVisible;

    internal bool DynamicHeaderControlsRemainWpf =>
        VisualTreeHelper.GetParent(FloatingTitle) is Border dragHandle &&
        ReferenceEquals(dragHandle, FloatingDragHandle) &&
        VisualTreeHelper.GetParent(FloatingDragHandle) is Grid &&
        FloatingDragHandle.IsHitTestVisible &&
        VisualTreeHelper.GetParent(FloatingCountdownsButton) is Grid &&
        VisualTreeHelper.GetParent(FloatingNotesButton) is Grid &&
        VisualTreeHelper.GetParent(MinimizeToTrayButton) is Grid &&
        VisualTreeHelper.GetParent(OpenManagerButton) is Grid &&
        VisualTreeHelper.GetParent(CloseFloatingButton) is Grid &&
        FloatingCountdownsButton.IsHitTestVisible &&
        FloatingNotesButton.IsHitTestVisible &&
        MinimizeToTrayButton.IsHitTestVisible &&
        OpenManagerButton.IsHitTestVisible &&
        CloseFloatingButton.IsHitTestVisible;

    private bool PlushSceneFollowsActiveTheme
    {
        get
        {
            if (_activeTheme is null)
            {
                return false;
            }

            if (!_coast) return DayMascotsImage.Visibility == Visibility.Visible && DayMascotsImage.Source is not null;
            var seasonOk = _coastSeason is null
                ? _seasonLayer.Visibility == Visibility.Collapsed
                : _seasonLayer.Source is not null && _seasonLayer.Visibility == (!_recovery ? Visibility.Visible : Visibility.Collapsed);
            return DayMascotsImage.Visibility == Visibility.Collapsed && _coastReady && seasonOk &&
                DuskCloud.Visibility == Visibility.Visible && DuskCloud.Source is not null &&
                DuskTram.Source is not null && DuskTram.Visibility == (_panorama && !_recovery ? Visibility.Visible : Visibility.Collapsed) &&
                new[] { DuskBay, DuskFlowers, DuskStation, DuskPetals }.All(layer =>
                    layer.Source is not null && layer.Visibility == (!_recovery ? Visibility.Visible : Visibility.Collapsed));
        }
    }

    internal bool HasAccessibleThemeTextContrast
    {
        get
        {
            if (_activeTheme is null)
            {
                return false;
            }

            var header = ThemeBrush(_activeTheme.HeaderBrushKey);
            var headerText = ThemeBrush(_activeTheme.HeaderTextBrushKey);
            var headerDanger = ThemeBrush(_activeTheme.HeaderDangerBrushKey);
            var headerHover = ThemeBrush(_activeTheme.HeaderHoverBrushKey);
            var headerSelected = ThemeBrush(_activeTheme.HeaderSelectedBrushKey);
            var headerSelectedText = ThemeBrush(_activeTheme.HeaderSelectedTextBrushKey);
            return
                ApplicationTheme.MeetsContrast(header, headerText, 4.5) &&
                ApplicationTheme.MeetsContrast(headerHover, headerText, 4.5) &&
                ApplicationTheme.MeetsContrast(headerSelected, headerSelectedText, 4.5) &&
                ApplicationTheme.MeetsContrast(header, headerDanger, 4.5) &&
                ApplicationTheme.MeetsContrast(headerHover, headerDanger, 4.5) &&
                ApplicationTheme.MeetsContrast(
                    ThemeBrush(_activeTheme.NoteInputBrushKey),
                    ThemeBrush(_activeTheme.NoteInputTextBrushKey),
                    4.5) &&
                ApplicationTheme.MeetsContrast(
                    ThemeBrush(_activeTheme.NoteInputBrushKey),
                    ThemeBrush(_activeTheme.ErrorBrushKey),
                    4.5) &&
                HeaderControlsHaveAccessibleStates();
        }
    }

    internal bool IsBottomAnchored
    {
        get
        {
            var workArea = MonitorWorkAreaResolver.ResolveForWindow(this).WorkAreaDip;
            return Math.Abs((Top + ActualHeight) - (workArea.Bottom - 12)) <= 2.5;
        }
    }

    internal IReadOnlyList<string> FloatingCountdownTexts { get; private set; } = Array.Empty<string>();

    internal int FloatingCountdownCount { get; private set; }

    // #212：渲染签名稳定刷新的验证可观察计数——渲染趟数（就地+重建）、重建代数、隐藏/最小化跳过次数。
    internal long FloatingRowsRenderPassCountForValidation { get; private set; }

    internal long FloatingRowsRebuildGenerationForValidation { get; private set; }

    internal long FloatingRowsSkippedRenderCountForValidation { get; private set; }

    internal bool FloatingLastRenderWasInPlaceForValidation { get; private set; }

    // #240：剩余时间分格按现有排版与适配算法（重新）构建的累计次数，以及便签「下次提醒」的实际计算次数；
    // 跳过、就地更新与缓存命中都不计入。
    internal long FloatingRemainingBlocksBuildCountForValidation { get; private set; }

    internal long FloatingNextReminderComputationCountForValidation { get; private set; }

    // #212：便签卡内可聚焦控件的角色标记；焦点恢复按「记录 ID + 角色」精确匹配。
    internal static readonly DependencyProperty NoteControlRoleProperty =
        DependencyProperty.RegisterAttached(
            "NoteControlRole",
            typeof(string),
            typeof(FloatingWindow));

    internal const string NoteControlRoleCompletion = "completion";
    internal const string NoteControlRoleOverflow = "overflow";

    private TextBlock ActiveBottomStatusElement =>
        FloatingEncouragement.Visibility == Visibility.Visible
            ? FloatingEncouragement
            : FloatingIncome;

    internal string IncomeText => ActiveBottomStatusElement.Text;

    internal event EventHandler? ExitRequested;

    internal event EventHandler? MinimizeToTrayRequested;

    // #155：退出确认的脏状态描述——快速新增正文非空即视为未保存草稿（保存成功后正文被清空）。
    internal string? DescribeUnsavedExitWork() =>
        string.IsNullOrEmpty(FloatingNoteText.Text)
            ? null
            : "悬浮窗便签草稿未保存。";

    internal void ShowWorkspace(WorkspaceKind workspace) => ShowWorkspaceCore(workspace, pointerInitiated: false);

    internal void ShowWorkspaceFromPointer(WorkspaceKind workspace) => ShowWorkspaceCore(workspace, pointerInitiated: true);

    private void ShowWorkspaceCore(WorkspaceKind workspace, bool pointerInitiated)
    {
        var workspaceChanged = _workspace != workspace;
        if (workspaceChanged) FloatingIncome.CancelInteraction();
        _workspace = workspace;
        FloatingCountdownsButton.IsChecked = workspace == WorkspaceKind.Countdowns;
        FloatingNotesButton.IsChecked = workspace == WorkspaceKind.Notes;
        UpdateHeaderDateTitle(_desktopWorkspace.Snapshot.UtcNow);
        UpdateFloatingBodyScrollBarPlacement();
        FloatingNotesCommandArea.Visibility =
            workspace == WorkspaceKind.Notes ? Visibility.Visible : Visibility.Collapsed;
        SetQuickAddExpanded(false);
        UpdateSearchPresentation();
        if (workspace == WorkspaceKind.Notes)
        {
            var snapshot = _desktopWorkspace.Snapshot;
            FloatingTags.SetSelection(snapshot.Filter.SelectedTagIds);
            if (!_dateDirty)
            {
                _settingDefaultDate = true;
                FloatingNoteDate.SelectedDate = snapshot.BeijingNow.Date;
                _settingDefaultDate = false;
            }
        }

        Refresh();
        _coastIndicator.MoveTo(workspace == WorkspaceKind.Countdowns ? FloatingCountdownsButton : FloatingNotesButton,
            immediate: !pointerInitiated || !workspaceChanged);
        WorkspaceEntryMotion.Enter(
            FloatingBodyScroller,
            workspace == WorkspaceKind.Notes ? WorkspaceEntryDirection.Forward : WorkspaceEntryDirection.Backward,
            immediate: !pointerInitiated || !workspaceChanged);
    }

    /// <summary>
    ///     底部“＋ 添加便签”主按钮的展开/收起：默认收起；展开时按当前筛选标签初始化并保持日期默认值，
    ///     列表滚动偏移不受影响（表单位于外层滚动容器之外）。每次从收起展开都从表单顶部开始：命令区
    ///     ScrollViewer 收起后仍记着上次的请求偏移，不复位就回到旧位置，表单顶部卷出视口。
    /// </summary>
    internal void SetQuickAddExpanded(bool expanded, bool immediate = true)
    {
        var opening = expanded && !_quickAddExpanded;
        var closing = !expanded && _quickAddExpanded;
        var wasVisible = FloatingNoteEntry.IsVisible;
        var hadEntryFocus = !expanded && FloatingNoteEntry.IsKeyboardFocusWithin;
        _quickAddExpanded = expanded;
        if (!expanded)
        {
            FloatingTags.IsPopupOpen = false;
            FloatingNoteDate.IsDropDownOpen = false;
        }

        // #366：只动画固定外壳；顶标、滚动字段和固定底栏不再分别显隐造成断口。
        HeightRevealMotion.SetExpanded(FloatingNoteEntry, expanded, immediate);
        // 收起动画期间仍与表单共用底栏，外壳真正折叠后再恢复居中命令。
        if (expanded || !wasVisible)
        {
            ApplyQuickAddTogglePresentation(expanded);
        }
        if (!expanded)
        {
            if (closing)
            {
                ResetQuickAddForm();
            }

            if (hadEntryFocus && FloatingAddNoteToggle.IsVisible && FloatingAddNoteToggle.IsEnabled)
            {
                Keyboard.Focus(FloatingAddNoteToggle);
            }

            return;
        }

        if (opening)
        {
            FloatingNotesCommandScroller.ScrollToHome();
            var snapshot = _desktopWorkspace.Snapshot;
            FloatingTags.SetTags(snapshot.Settings.Tags);
            FloatingTags.SetSelection(snapshot.Filter.SelectedTagIds);
            if (!_dateDirty)
            {
                _settingDefaultDate = true;
                FloatingNoteDate.SelectedDate = snapshot.BeijingNow.Date;
                _settingDefaultDate = false;
            }
        }

        UpdateQuickAddScrollContextHint();
    }

    private void ResetQuickAddForm()
    {
        FloatingNoteText.Clear();
        _dateDirty = false;
        _settingDefaultDate = true;
        FloatingNoteDate.SelectedDate = _desktopWorkspace.Snapshot.BeijingNow.Date;
        _settingDefaultDate = false;
        _floatingReminderRules = Array.Empty<ReminderRule>();
        UpdateFloatingReminderRulesSummary();
        ClearNoteFieldErrors();
        SetNoteMessage(string.Empty);
        FloatingNotesCommandScroller.ScrollToHome();
    }

    /// <summary>
    ///     #149：底部切换钮双态呈现——收起态为实心粉胶囊「＋ 添加便签」（FloatingAccentButton），
    ///     展开态换次级样式并显示「收起」；可访问名随动作与对象同步。
    /// </summary>
    private void ApplyQuickAddTogglePresentation(bool expanded)
    {
        // 同一组命令留在表单之后，Tab 顺序与焦点不变。展开时与动作行共用右、下内距。
        ArrangeNotesCommandAreaLayout();
        // 展开底栏只有 38 DIP 宽的设置槽；图文纵排，保留选择标签和各按钮的原有命中区。
        FloatingSettingsContent.Orientation = expanded ? Orientation.Vertical : Orientation.Horizontal;
        FloatingSettingsLabel.Margin = expanded ? new Thickness(0, 1, 0, 0) : new Thickness(6, 0, 0, 0);
        FloatingOpenSettings.ToolTip = expanded ? "设置" : "打开管理窗口";
        FloatingOpenSettings.Padding = expanded ? new Thickness(0) : new Thickness(12, 0, 12, 0);
        FloatingAddNoteToggle.Padding = expanded ? new Thickness(0) : new Thickness(14, 0, 14, 0);
        if (expanded)
        {
            FloatingAddNoteToggle.Style = (Style)FindResource("SecondaryButton");
            FloatingAddNoteToggle.Content = "收起";
            UiAccessibility.Name(FloatingAddNoteToggle, "收起快速新增便签表单");
            return;
        }

        FloatingAddNoteToggle.Style = (Style)FindResource("FloatingAccentButton");
        FloatingAddNoteToggle.Content = CreateAddNoteToggleContent();
        UiAccessibility.Name(FloatingAddNoteToggle, "添加便签");
    }

    private StackPanel CreateAddNoteToggleContent()
    {
        var circle = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16 };
        circle.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MainActionTextBrush");
        var plus = new System.Windows.Shapes.Path
        {
            Data = IconGeometries.Resolve(this, IconGeometries.Plus),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        plus.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "PinkAccentStrongBrush");
        var icon = new Grid
        {
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.Children.Add(circle);
        icon.Children.Add(plus);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                icon,
                new TextBlock
                {
                    Text = "添加便签",
                    FontSize = (double)FindResource("TypeCaptionFontSize"),
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
    }

    internal void UpdateTime(DateTimeOffset nowUtc)
    {
        if (IsRenderingSuppressedByVisibility())
        {
            FloatingRowsSkippedRenderCountForValidation++;
            return;
        }

        SyncDefaultNoteDate(nowUtc);
        RenderRows(nowUtc, clockTick: true);
    }

    private void SyncDefaultNoteDate(DateTimeOffset nowUtc)
    {
        if (_dateDirty)
        {
            return;
        }

        var today = ChinaStandardTime.ToBeijingTime(nowUtc).Date;
        if (FloatingNoteDate.SelectedDate != today)
        {
            _settingDefaultDate = true;
            FloatingNoteDate.SelectedDate = today;
            _settingDefaultDate = false;
        }
    }

    private bool IsRenderingSuppressedByVisibility() =>
        WindowState == WindowState.Minimized ||
        (_hasBeenVisible && (!IsVisible || (_nativeWindowHidden && IsNativeWindowHidden())));

    private bool IsNativeWindowHidden() =>
        PresentationSource.FromVisual(this) is HwndSource { Handle: var handle } &&
        handle != IntPtr.Zero &&
        !PInvoke.IsWindowVisible(new HWND(handle));

    internal void Reanchor()
    {
        var workArea = MonitorWorkAreaResolver.ResolveForWindow(this).WorkAreaDip;
        var minimumLeft = workArea.Left + 12;
        var maximumLeft = Math.Max(minimumLeft, workArea.Right - ActualWidth - 12);
        var minimumTop = workArea.Top + 12;
        var maximumTop = Math.Max(minimumTop, workArea.Bottom - ActualHeight - 12);

        _isApplyingBottomAnchor = true;
        try
        {
            MaxHeight = Math.Max(280, workArea.Height - 24);
            if (_hasManualWindowPlacement)
            {
                Left = Math.Clamp(Left, minimumLeft, maximumLeft);
                Top = Math.Clamp(Top, minimumTop, maximumTop);
                return;
            }

            var left = maximumLeft;
            var top = maximumTop;
            _bottomAnchorPosition = new Point(left, top);
            Left = left;
            Top = top;
        }
        finally
        {
            _isApplyingBottomAnchor = false;
        }
    }

    // #156：非拖动的复位/贴边入口——托盘菜单「复位窗口位置」与悬浮窗 Ctrl+R 共用：
    // 隐藏或最小化时先恢复为可见正常态，再把窗口夹回工作区（Reanchor 只在越界时移动，
    // 未越界的手动位置保持不变；完成任务的窗口收纳不依赖拖无边框窗）。
    internal void ResetPositionIntoWorkArea()
    {
        if (!IsVisible)
        {
            Show();
        }

        WindowState = System.Windows.WindowState.Normal;
        UpdateLayout();
        Reanchor();
    }

    internal void ParkOffscreenForValidation()
    {
        _isApplyingBottomAnchor = true;
        try
        {
            Left = -20_000;
            Top = -20_000;
        }
        finally
        {
            _isApplyingBottomAnchor = false;
        }
    }

    internal void ApplyTheme()
    {
        _lastRenderedClockSecond = long.MinValue;
        var nextTheme = FloatingThemePalette.Daylight;
        _activeTheme = nextTheme;
        ApplyQuickAddThemeResources(nextTheme);
        SetActiveThemeBrush("FloatingHeaderTextBrush", nextTheme.HeaderTextBrushKey);
        SetActiveThemeBrush("FloatingHeaderDangerBrush", nextTheme.HeaderDangerBrushKey);
        SetActiveThemeBrush("FloatingHeaderHoverBrush", nextTheme.HeaderHoverBrushKey);
        SetActiveThemeBrush("FloatingHeaderSelectedBrush", nextTheme.HeaderSelectedBrushKey);
        SetActiveThemeBrush("FloatingHeaderSelectedTextBrush", nextTheme.HeaderSelectedTextBrushKey);
        SetActiveThemeBrush("FloatingNoteInputTextBrush", nextTheme.NoteInputTextBrushKey);
        SetActiveThemeBrush("FloatingErrorBrush", nextTheme.ErrorBrushKey);
        SetActiveThemeBrush("FloatingMutedBrush", nextTheme.MutedBrushKey);
        var contrast = ApplicationTheme.HighContrastEnabled;
        var decorationVisibility = contrast ? Visibility.Collapsed : Visibility.Visible;
        FloatingDayRasterScene.Visibility = decorationVisibility;
        FloatingPlushScene.Visibility = decorationVisibility;
        FloatingNotesDecoTextLeft.Visibility = decorationVisibility;
        FloatingNotesDecoText.Visibility = decorationVisibility;
        TaskCard.Background = contrast ? ThemeBrush("CanvasBrush") : Brushes.Transparent;
        TaskCard.BorderBrush = contrast ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
        TaskCard.Effect = null;
        FloatingThemeBackdrop.Background = contrast ? ThemeBrush("CanvasBrush") : Brushes.Transparent;
        FloatingThemeBackdrop.BorderBrush = contrast ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
        FloatingHeaderSurface.Background = contrast ? ThemeBrush("CanvasBrush") : Brushes.Transparent;
        FloatingHeaderSurface.BorderBrush = contrast ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
        FloatingRows.Margin = new Thickness(9, 13, 10, 0);
        SetRasterTranslation(FloatingTitle, -1, -1);
        SetRasterTranslation(FloatingHeaderSegmentTrack, 0, 1);
        SetRasterTranslation(FloatingCountdownsButton, 0, 1);
        SetRasterTranslation(FloatingNotesButton, 0, 1);
        SetRasterTranslation(OpenManagerButton, -1, -1);
        SetRasterTranslation(CloseFloatingButton, 0, 0);
        SetRasterTranslation(FloatingIncome, 2, 3);
        SetRasterTranslation(FloatingEncouragement, 2, 3);
        FloatingNoteEntry.Background = ThemeBrush("PanelBrush");
        FloatingNoteEntry.BorderBrush = ThemeBrush(nextTheme.BorderBrushKey);
        FloatingNoteActionRow.Background = ThemeBrush("PanelBrush");
        FloatingNoteActionRow.BorderBrush = ThemeBrush(nextTheme.BorderBrushKey);
        FloatingNoteEntry.Effect = contrast
            ? null
            : new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 1,
                Color = ((SolidColorBrush)ApplicationThemeBrush("OverlayShadowBrush")).Color,
                RenderingBias = RenderingBias.Performance
            };
        SettingsRecoveryCompletedStatus.Foreground = ApplicationThemeBrush("DuskInkBrush");
        ApplyPlushSceneTheme(nextTheme);
        ArrangeClockScene();
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        if (!ApplicationTheme.ClientAreaAnimationEnabled || ApplicationTheme.HighContrastEnabled) InterruptArrival();
        ApplyTheme();
        _coastIndicator.MoveTo(_workspace == WorkspaceKind.Countdowns ? FloatingCountdownsButton : FloatingNotesButton, immediate: true);
    }

    private FloatingThemePalette ActiveTheme =>
        _activeTheme ?? throw new InvalidOperationException("悬浮窗主题尚未初始化。");

    private Brush ThemeBrush(string resourceKey) =>
        TryFindResource(resourceKey) as Brush ??
        throw new InvalidOperationException($"找不到悬浮窗主题资源：{resourceKey}");

    // 本窗局部字典遮蔽同名应用资源；复制来源必须取应用资源，才能拿到配色替换后的新画刷。
    private static Brush ApplicationThemeBrush(string resourceKey) =>
        Application.Current.TryFindResource(resourceKey) as Brush ??
        throw new InvalidOperationException($"找不到悬浮窗主题资源：{resourceKey}");

    private void ApplyQuickAddThemeResources(FloatingThemePalette theme)
    {
        foreach (var scope in QuickAddThemeResourceScopes())
        {
            ApplyQuickAddThemeResources(scope, theme);
        }
    }

    private void ApplyQuickAddThemeResources(
        ResourceDictionary scope,
        FloatingThemePalette theme)
    {
        var bindings = new (string LocalKey, string ThemeKey)[]
        {
            ("CanvasBrush", theme.SurfaceBrushKey),
            ("CardBrush", theme.NoteCardBrushKey),
            ("CardAltBrush", "CardAltBrush"),
            ("NoteBrush", theme.NoteCardBrushKey),
            ("InkBrush", theme.TextBrushKey),
            ("BodyBrush", theme.MutedBrushKey),
            ("MutedBrush", theme.MutedBrushKey),
            ("PeachLineBrush", theme.BorderBrushKey),
            ("ControlBorderBrush", "ControlBorderBrush"),
            ("OverlaySurfaceBrush", "OverlaySurfaceBrush"),
            ("OverlayBorderBrush", "OverlayBorderBrush"),
            ("OverlayHoverBrush", "OverlayHoverBrush"),
            ("InputSlotBrush", "InputSlotBrush"),
            ("InputSlotBorderBrush", "InputSlotBorderBrush"),
            ("InputSlotHoverBorderBrush", "InputSlotHoverBorderBrush"),
            ("InputSlotInsetBrush", "InputSlotInsetBrush"),
            ("SecondaryCapsuleBrush", "SecondaryCapsuleBrush"),
            ("SecondaryCapsuleBorderBrush", "SecondaryCapsuleBorderBrush"),
            ("SecondaryCapsuleHoverBrush", "SecondaryCapsuleHoverBrush"),
            ("SecondaryCapsuleHoverBorderBrush", "SecondaryCapsuleHoverBorderBrush"),
            ("SecondaryCapsulePressedBrush", "SecondaryCapsulePressedBrush"),
            ("ActiveBrush", "ActiveBrush"),
            ("ActiveHoverBrush", "ActiveHoverBrush"),
            ("DangerBrush", theme.HeaderDangerBrushKey),
            ("SegmentSelectedBrush", theme.HeaderSelectedBrushKey),
            ("SegmentSelectedForegroundBrush", theme.HeaderSelectedTextBrushKey)
        };

        foreach (var binding in bindings)
        {
            scope[binding.LocalKey] = ApplicationThemeBrush(binding.ThemeKey);
        }
    }

    private void ApplyQuickAddThemeToDatePickerPopup(DatePicker picker)
    {
        if (_activeTheme is not { } theme ||
            PickerTemplateParts.GetCalendar(picker) is not { } calendar)
        {
            return;
        }

        ApplyQuickAddThemeResources(calendar.Resources, theme);
        if (_notes && !ApplicationTheme.HighContrastEnabled)
        {
            ApplyNotesDuskScopeBrushes(calendar.Resources);
            calendar.Resources["MainActionBrush"] = ThemeBrush("EnamelBaseBrush");
        }
        else
        {
            calendar.Resources.Remove("MainActionBrush");
        }
    }

    private IEnumerable<ResourceDictionary> QuickAddThemeResourceScopes()
    {
        yield return Resources;
        yield return FloatingBodyScroller.Resources;
        yield return FloatingNoteSearchSlot.Resources;
        yield return FloatingNoteEntry.Resources;
        yield return FloatingNoteActionRow.Resources;
        yield return FloatingNoteDate.Resources;
        yield return FloatingTags.Resources;
        if (PickerTemplateParts.GetCalendar(FloatingNoteDate) is { } calendar)
            yield return calendar.Resources;
    }

    private static void SetRasterTranslation(
        UIElement element,
        double offsetX,
        double offsetY) =>
        element.RenderTransform = new TranslateTransform(offsetX, offsetY);

    private Color ThemeColor(string resourceKey) =>
        ThemeBrush(resourceKey) is SolidColorBrush brush
            ? brush.Color
            : throw new InvalidOperationException($"悬浮窗主题资源不是纯色画刷：{resourceKey}");

    private void ApplyPlushSceneTheme(FloatingThemePalette theme)
    {
        DayMascotsImage.Visibility = ApplicationTheme.HighContrastEnabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private string PlushGlowColor() =>
        ThemeBrush(FloatingThemePalette.Daylight.PlushGlowBrushKey).ToString() ?? string.Empty;

    private void SetActiveThemeBrush(string activeResourceKey, string sourceResourceKey) =>
        Resources[activeResourceKey] = ApplicationThemeBrush(sourceResourceKey);

    private bool HeaderControlsHaveAccessibleStates()
    {
        var originalCountdownsChecked = FloatingCountdownsButton.IsChecked;
        var originalNotesChecked = FloatingNotesButton.IsChecked;
        try
        {
            // Avoid Refresh here: it reapplies the live clock theme and would hide a boundary regression.
            FloatingCountdownsButton.IsChecked = true;
            FloatingNotesButton.IsChecked = false;
            var countdownState = HeaderControlHasAccessibleContrast(FloatingCountdownsButton);
            var noteState = HeaderControlHasAccessibleContrast(FloatingNotesButton);
            var openManagerState = HeaderControlHasAccessibleContrast(OpenManagerButton);
            var closeState = HeaderControlHasAccessibleContrast(CloseFloatingButton);

            FloatingCountdownsButton.IsChecked = false;
            FloatingNotesButton.IsChecked = true;
            return
                countdownState &&
                noteState &&
                openManagerState &&
                closeState &&
                HeaderControlHasAccessibleContrast(FloatingCountdownsButton) &&
                HeaderControlHasAccessibleContrast(FloatingNotesButton);
        }
        finally
        {
            FloatingCountdownsButton.IsChecked = originalCountdownsChecked;
            FloatingNotesButton.IsChecked = originalNotesChecked;
        }
    }

    private bool HeaderControlHasAccessibleContrast(Control control)
    {
        control.ApplyTemplate();
        var surface = control.Template?.FindName("Surface", control) as Border;
        var background = control is ToggleButton { IsChecked: true } && CoastIndicator.IsVisible
            ? CoastIndicator.Background
            : surface?.Background is SolidColorBrush solidColorBrush && solidColorBrush.Color.A > 0
            ? solidColorBrush
            : (ReferenceEquals(control, FloatingCountdownsButton) || ReferenceEquals(control, FloatingNotesButton)) &&
              FloatingHeaderSegmentTrack.Background is SolidColorBrush trackBrush && trackBrush.Color.A > 0
                ? trackBrush
                : FloatingHeaderSurface.Background;
        return ApplicationTheme.MeetsContrast(background, control.Foreground, 4.5);
    }

    private static string BrushColor(Brush brush) =>
        brush is SolidColorBrush solidColorBrush
            ? solidColorBrush.Color.ToString()
            : string.Empty;

    private static bool IsTransparent(Brush brush) =>
        brush is SolidColorBrush solidColorBrush && solidColorBrush.Color.A == 0;

    private void ConfigureControls()
    {
        FloatingTags.SetTags(_desktopWorkspace.Snapshot.Settings.Tags);
        AutomationProperties.SetName(FloatingCountdownsButton, "显示悬浮倒计时");
        AutomationProperties.SetName(FloatingNotesButton, "显示悬浮便签");
        AutomationProperties.SetName(MinimizeToTrayButton, "缩小到系统托盘");
        AutomationProperties.SetName(OpenManagerButton, "打开管理窗口");
        AutomationProperties.SetName(CloseFloatingButton, "退出应用");
        AutomationProperties.SetName(FloatingNoteText, "快速便签内容");
        AutomationProperties.SetName(FloatingNoteDate, "快速便签日期");
        AutomationProperties.SetName(FloatingManageReminderRules, "管理快速便签提醒规则");
        AutomationProperties.SetName(FloatingAddNote, "添加快速便签");
        FloatingAddNote.ToolTip = "添加便签（正文 Ctrl+Enter）";
        FloatingSearchNotes.ToolTip = "搜索便签（Ctrl+F）";
        UiAccessibility.Name(FloatingSearchNotes, "搜索便签");
        UiAccessibility.Name(FloatingAddNoteToggle, "添加便签");
        UiAccessibility.Name(FloatingOpenSettings, "设置");
        UiAccessibility.Name(FloatingNoteSearch, "搜索便签");
        UiAccessibility.Name(FloatingNoteSearchClear, "清空当前搜索词");
        UiAccessibility.Name(FloatingNoteSearchHintClear, "清除搜索");
        FloatingNoteSearch.IsTabStop = false;
        FloatingNoteSearchHintTerm.IsTabStop = false;
        FloatingNoteSearchHintClear.IsTabStop = false;
        UiAccessibility.MarkLive(FloatingNoteTextError);
        AutomationProperties.SetAutomationId(FloatingNoteTextError, "FloatingNoteTextError");
        UiAccessibility.MarkLive(FloatingNoteDateError);
        AutomationProperties.SetAutomationId(FloatingNoteDateError, "FloatingNoteDateError");
        UiAccessibility.MarkLive(FloatingReminderMessage);
        UiAccessibility.MarkLive(FloatingNoteMessage);
    }

    private void WireEvents()
    {
        FloatingIncome.Invoked += OnEarningsToggleInvoked;
        FloatingIncome.MouseEnter += (_, _) =>
        {
            _bottomIncomeHovered = true;
            ApplyEarningsHover(FloatingIncome);
        };
        FloatingIncome.MouseLeave += (_, _) =>
        {
            _bottomIncomeHovered = false;
            ApplyEarningsHover(FloatingIncome);
        };
        FloatingFilterSummaryClearButton.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Space or Key.Enter)
            {
                args.Handled = true;
            }
        };
        FloatingFilterSummaryClearButton.Click += (_, _) =>
        {
            var returnFocus = FloatingFilterSummaryClearButton.IsKeyboardFocusWithin;
            if (_workspace == WorkspaceKind.Notes)
            {
                ClearNoteFilterConstraints(returnFocus);
            }
            else
            {
                ClearCountdownFilterConstraints(returnFocus);
            }
        };
        WorkspaceEntryMotion.BindPointer(FloatingCountdownsButton, pointerInitiated =>
        {
            if (pointerInitiated) ShowWorkspaceFromPointer(WorkspaceKind.Countdowns);
            else ShowWorkspace(WorkspaceKind.Countdowns);
        });
        WorkspaceEntryMotion.BindPointer(FloatingNotesButton, pointerInitiated =>
        {
            if (pointerInitiated) ShowWorkspaceFromPointer(WorkspaceKind.Notes);
            else ShowWorkspace(WorkspaceKind.Notes);
        });
        MinimizeToTrayButton.Click += (_, _) => MinimizeToTrayRequested?.Invoke(this, EventArgs.Empty);
        OpenManagerButton.Click += (_, _) => _manager.Reveal(_workspace);
        CloseFloatingButton.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        FloatingNoteDate.SelectedDateChanged += (_, _) =>
        {
            if (!_settingDefaultDate)
            {
                _dateDirty = true;
            }

            ClearNoteFieldError(FloatingNoteDateError);
            ClearGenericQuickAddSaveFailureMessage();
        };
        FloatingNoteDate.CalendarOpened += (_, _) =>
            ApplyQuickAddThemeToDatePickerPopup(FloatingNoteDate);
        FloatingNoteText.TextChanged += (_, _) =>
        {
            ClearNoteFieldError(FloatingNoteTextError);
            ClearGenericQuickAddSaveFailureMessage();
        };
        FloatingTags.SelectionChanged += (_, _) => ClearGenericQuickAddSaveFailureMessage();
        FloatingManageReminderRules.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Space or Key.Enter)
            {
                args.Handled = true;
            }
        };
        FloatingManageReminderRules.Click += (_, _) => OpenFloatingReminderRulesEditor();
        FloatingAddNote.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Space or Key.Enter)
            {
                args.Handled = true;
            }
        };
        FloatingAddNote.Click += (_, _) => AddNote();
        FloatingNoteEntry.IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is false && !_quickAddExpanded)
            {
                ApplyQuickAddTogglePresentation(false);
            }
        };
        FloatingAddNoteToggle.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Space or Key.Enter) || MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None)
            {
                return;
            }

            if (args.IsRepeat)
            {
                args.Handled = true;
                return;
            }

            SetQuickAddExpanded(!_quickAddExpanded, immediate: true);
            args.Handled = true;
        };
        FloatingAddNoteToggle.Click += (_, _) =>
        {
            SetQuickAddExpanded(!_quickAddExpanded, immediate: false);
        };
        FloatingOpenSettings.Click += (_, _) => _manager.RevealPreferences(_workspace);
        var searchKeyboardInitiated = false;
        FloatingSearchNotes.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is Key.Space or Key.Enter && MainShortcutInput.ResolveModifiers(args) == ModifierKeys.None)
            {
                searchKeyboardInitiated = true;
            }
        };
        FloatingSearchNotes.PreviewMouseLeftButtonDown += (_, _) => searchKeyboardInitiated = false;
        FloatingSearchNotes.LostKeyboardFocus += (_, _) => searchKeyboardInitiated = false;
        FloatingSearchNotes.Unloaded += (_, _) => searchKeyboardInitiated = false;
        FloatingSearchNotes.Click += (_, _) =>
        {
            var immediate = searchKeyboardInitiated;
            searchKeyboardInitiated = false;
            ToggleNoteSearch(immediate);
        };
        FloatingDeleteUndoButton.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Space or Key.Enter)
            {
                args.Handled = true;
            }
        };
        FloatingDeleteUndoButton.Click += (_, _) => CommitFloatingUndo();
        FloatingDeleteUndoButton.MouseEnter += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true);
        FloatingDeleteUndoButton.MouseLeave += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
        FloatingDeleteUndoButton.GotKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Floating, true);
        FloatingDeleteUndoButton.LostKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
        FloatingDeleteUndoButton.IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is false)
            {
                _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
                _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
            }
        };
        _desktopWorkspace.UndoChanged += OnFloatingUndoChanged;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        Closed += (_, _) =>
        {
            InterruptArrival();
            _desktopWorkspace.StateChanged -= OnDisplayStateChanged;
            _calendar.StateChanged -= OnDisplayStateChanged;
            _scrollContextHintController?.Dispose();
            _scrollContextHintController = null;
            _quickAddScrollContextHintController?.Dispose();
            _quickAddScrollContextHintController = null;
            CloseNoteOverflowMenu(immediate: true);
            CancelPendingSearchFocus();
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _desktopWorkspace.UndoChanged -= OnFloatingUndoChanged;
            _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
            _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
            _lastFocusedControl = null;
            _lastFocusedNoteControl = null;
            _focusBeforeHide = null;
        };
        GotKeyboardFocus += (_, args) =>
        {
            if (args.NewFocus is FrameworkElement focused && !ReferenceEquals(focused, this))
            {
                _lastFocusedControl = new WeakReference<FrameworkElement>(focused);
                _focusBeforeHide = null;
                if (_workspace == WorkspaceKind.Notes)
                {
                    if (FocusedFloatingNoteTag() is { } noteTag)
                    {
                        _lastFocusedNoteControl = noteTag;
                    }
                    else if (!ReferenceEquals(focused, FloatingCountdownsButton) &&
                             !ReferenceEquals(focused, FloatingNotesButton))
                    {
                        _lastFocusedNoteControl = null;
                    }
                }
            }
        };
        Activated += (_, _) => RestoreHiddenFocus(onlyWhenUnfocused: false);
        // #149：滚动时把被裁切长卡的日期印记粘在卡片可见区域内（三行始终可见）。
        FloatingBodyScroller.ScrollChanged += (_, _) => UpdateNoteDateStampStickyOffsets();
        FloatingBodyScroller.ScrollChanged += (_, _) => UpdateCompactViewport();
        // #251：偏移、视口或内容高度变化后同步边缘渐隐提示（FloatingWindow.ScrollContext）。
        FloatingBodyScroller.ScrollChanged += (_, _) => UpdateScrollContextHint();
        FloatingNotesCommandScroller.ScrollChanged += (_, _) => UpdateQuickAddScrollContextHint();
        FloatingNoteSearch.TextChanged += (_, _) => OnNoteSearchTextChanged();
        FloatingNoteSearchClear.Click += (_, _) => ClearExpandedNoteSearch();
        FloatingNoteSearchHintTerm.Click += (_, _) => ExpandNoteSearch(focus: true, immediate: false);
        FloatingNoteSearchHintClear.Click += (_, _) => ClearNoteSearch(immediate: false);
        FloatingTags.CreateErrorCleared += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_floatingTagCreateError) &&
                string.Equals(FloatingNoteMessage.Text, _floatingTagCreateError, StringComparison.Ordinal))
            {
                SetNoteMessage(string.Empty);
            }

            _floatingTagCreateError = string.Empty;
        };
        FloatingTags.CreateRequested += (_, name) =>
        {
            var normalized = name.Trim();
            if (normalized.Length == 0)
            {
                _floatingTagCreateError = "请输入标签名称。";
                FloatingTags.ShowCreateError(_floatingTagCreateError);
                SetNoteMessage(_floatingTagCreateError);
                return;
            }

            var result = _desktopWorkspace.Apply(new CreateTagChange(normalized, "#F4B6A6"));
            if (result is { Succeeded: true, CreatedTag: { } tag })
            {
                _floatingTagCreateError = string.Empty;
                FloatingTags.ClearCreateError();
                FloatingTags.SelectedTagIds.Add(tag.Id);
                FloatingTags.SetSelection(FloatingTags.SelectedTagIds);
                SetNoteMessage(string.Empty);
            }
            else
            {
                _floatingTagCreateError = result.Error;
                FloatingTags.ShowCreateError(result.Error);
                SetNoteMessage(result.Error);
            }
        };
        SizeChanged += (_, _) => Reanchor();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                InterruptArrival();
                _focusBeforeHide = FocusManager.GetFocusedElement(this) is FrameworkElement logical &&
                    !ReferenceEquals(logical, this)
                    ? new WeakReference<FrameworkElement>(logical)
                    : _lastFocusedControl;
                return;
            }
            // #212：恢复可见时立即渲染一次（隐藏/托盘期间 tick 跳过渲染）。
            _nativeWindowHidden = false;
            _hasBeenVisible = true;
            Reanchor();
            Refresh();
            if (_focusBeforeHide is not null)
            {
                RestoreHiddenFocus(onlyWhenUnfocused: true, focusKeyboard: IsActive);
                if (_focusBeforeHide is not null)
                    Dispatcher.BeginInvoke(
                        new Action(() => RestoreHiddenFocus(onlyWhenUnfocused: true, focusKeyboard: true)),
                        DispatcherPriority.Input);
            }
        };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized)
            {
                InterruptArrival();
                FloatingIncome.CancelInteraction();
                _workdayCompletionIncome?.CancelInteraction();
            }
            // #212：从最小化还原到正常态且窗口可见时立即渲染一次。
            if (WindowState == WindowState.Normal && IsVisible)
            {
                Refresh();
            }
        };
        // 首次排版就要为恢复提示留位，等窗口加载后再播报。
        var recoveryMessage = _desktopWorkspace.Recovery switch
        {
            SettingsRecoveryOutcome.RestoredWithOriginalPreserved => "已恢复备份；原文件已另存。",
            SettingsRecoveryOutcome.RestoredWithoutOriginal => "已恢复备份；原文件无法读取，未能另存。",
            _ => null
        };
        if (recoveryMessage is not null)
        {
            SettingsRecoveryCompletedStatus.Visibility = Visibility.Visible;
            UiAccessibility.MarkLive(SettingsRecoveryCompletedStatus);
            Loaded += (_, _) =>
            {
                if (_recoveryAnnounced) return;
                _recoveryAnnounced = true;
                UiAccessibility.Announce(SettingsRecoveryCompletedStatus, recoveryMessage);
            };
        }
        Loaded += (_, _) =>
        {
            UpdateFloatingBodyScrollBarPlacement();
            Reanchor();
            _trackManualWindowPlacement = true;
        };
        LocationChanged += (_, _) =>
        {
            if (!_trackManualWindowPlacement || _isApplyingBottomAnchor ||
                _bottomAnchorPosition is not { } bottomAnchor)
            {
                return;
            }

            if (Math.Abs(Left - bottomAnchor.X) > 0.5 || Math.Abs(Top - bottomAnchor.Y) > 0.5)
            {
                _hasManualWindowPlacement = true;
            }
        };
    }

    private void RestoreHiddenFocus(bool onlyWhenUnfocused, bool focusKeyboard = true)
    {
        if (!IsVisible || _focusBeforeHide is null || !_focusBeforeHide.TryGetTarget(out var target)) return;
        if (!target.IsEnabled || !target.Focusable || !IsVisualDescendantOf(target, this))
        {
            _focusBeforeHide = null;
            return;
        }
        FocusManager.SetFocusedElement(this, target);
        if (!focusKeyboard || !target.IsVisible) return;
        _focusBeforeHide = null;
        var current = Keyboard.FocusedElement as DependencyObject;
        if (onlyWhenUnfocused)
        {
            if (current is null || ReferenceEquals(current, this))
                Keyboard.Focus(target);
            return;
        }
        if (current is null || ReferenceEquals(current, this) || !IsVisualDescendantOf(current, this))
            Keyboard.Focus(target);
    }

    private void UpdateFloatingBodyScrollBarPlacement()
    {
        FloatingBodyScroller.ApplyTemplate();
        if (FloatingBodyScroller.Template.FindName(
                "PART_VerticalScrollBar",
                FloatingBodyScroller) is not ScrollBar verticalScrollBar)
        {
            return;
        }

        verticalScrollBar.RenderTransform = _workspace == WorkspaceKind.Countdowns && !_workday && !_personal
            ? new TranslateTransform(-CountdownScrollBarSafeOffset, 0)
            : Transform.Identity;
    }

    private void OnFloatingDragSurfaceMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        if (eventArgs.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (eventArgs.OriginalSource is DependencyObject source && IsInteractiveDragSource(source))
        {
            return;
        }

        eventArgs.Handled = true;
        var leftBeforeDrag = Left;
        var topBeforeDrag = Top;
        try
        {
            _nativeWindowDragRequestCount++;
            DragMove();
            _nativeWindowDragCompletionCount++;
        }
        catch (InvalidOperationException)
        {
            // Synthetic or canceled gestures cannot establish a completed physical drag.
        }
        finally
        {
            if (Math.Abs(Left - leftBeforeDrag) > 0.5 || Math.Abs(Top - topBeforeDrag) > 0.5)
            {
                _hasManualWindowPlacement = true;
            }

            Reanchor();
        }
    }

    private void OnDisplayStateChanged(object? sender, EventArgs args) => Dispatcher.Invoke(RefreshAfterStateChange);

    private void Refresh()
    {
        var snapshot = _desktopWorkspace.Snapshot;
        SyncDefaultNoteDate(snapshot.UtcNow);
        FloatingTags.SetTags(snapshot.Settings.Tags);
        SyncNoteSearchFromFilter();
        RenderRows(snapshot.UtcNow);
        UpdateSearchPresentation();
    }

    private void RenderRows(DateTimeOffset nowUtc, bool clockTick = false)
    {
        // #212：隐藏（托盘/外部 SW_HIDE）或最小化时 tick 跳过渲染；恢复可见/正常态时立即渲染一次。
        // 首次显示前允许渲染，保证构造期初始内容与未 Show 的验证路径不变。
        if (IsRenderingSuppressedByVisibility())
        {
            FloatingRowsSkippedRenderCountForValidation++;
            return;
        }

        var workspace = _workspace;
        var snapshot = _desktopWorkspace.Snapshot;
        var nowSecond = nowUtc.UtcTicks / TimeSpan.TicksPerSecond;
        var dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (clockTick &&
            _floatingRenderSignature is not null &&
            _lastRenderedClockSecond == nowSecond &&
            workspace == _renderedWorkspace &&
            ReferenceEquals(_lastRenderedSnapshot, snapshot) &&
            string.Equals(_lastRenderedCalendarState, _calendar.State, StringComparison.Ordinal) &&
            _lastRenderedEarningsHidden == _earningsHidden &&
            _lastRenderedRecoveryVisible == _recovery &&
            Math.Abs(_lastRenderedDpiScale - dpiScale) <= 0.0001)
        {
            FloatingRowsRenderPassCountForValidation++;
            FloatingLastRenderWasInPlaceForValidation = true;
            RefreshArrivalApproachTick(nowUtc);
            if (snapshot.Settings.Preferences.MonthlySalary > 0 && _workday && _workdayCompletionIncome is null)
            {
                ApplyFloatingBottomStatus(snapshot, workspace, nowUtc);
            }
            return;
        }

        FloatingRowsRenderPassCountForValidation++;
        UpdateHeaderDateTitle(nowUtc);
        var previouslyRenderedWorkspace = _renderedWorkspace;
        _workspaceScrollOffsets[previouslyRenderedWorkspace] = FloatingBodyScroller.VerticalOffset;
        var countdownView = workspace == WorkspaceKind.Countdowns
            ? ProjectFloatingCountdowns(snapshot, nowUtc)
            : null;
        var signature = ComputeRenderSignature(snapshot, workspace, countdownView, nowUtc);
        if (string.Equals(signature, _floatingRenderSignature, StringComparison.Ordinal) &&
            workspace == _renderedWorkspace)
        {
            // #212：签名不变只就地更新剩余时间数字与底部状态（今日已赚）；
            // 行与便签卡实例、滚动位置与键盘焦点原样保留（DESIGN §10 渲染签名稳定刷新）。
            // 不 bump _floatingRowsRenderVersion：上一次重建排队的视口恢复回调仍然有效，
            // 避免同周期内的就地 tick 把尚未执行的滚动/焦点恢复取消掉。
            FloatingLastRenderWasInPlaceForValidation = true;
            UpdateCoastTime(nowUtc, snapshot.Settings.Preferences, countdownView);
            if (countdownView is not null)
            {
                UpdateCountdownRowsInPlace(countdownView);
            }

            UpdateFloatingFilterSummary(snapshot, workspace, countdownView);
            ApplyFloatingBottomStatus(snapshot, workspace, nowUtc);
            UpdateArrival(nowUtc, snapshot.Settings.Preferences, countdownView, clockTick);
            _lastRenderedClockSecond = nowSecond;
            _lastRenderedSnapshot = snapshot;
            _lastRenderedCalendarState = _calendar.State;
            _lastRenderedEarningsHidden = _earningsHidden;
            _lastRenderedRecoveryVisible = _recovery;
            _lastRenderedDpiScale = dpiScale;
            return;
        }

        FloatingLastRenderWasInPlaceForValidation = false;
        var targetScrollOffset = _workspaceScrollOffsets.TryGetValue(workspace, out var savedScrollOffset)
            ? savedScrollOffset
            : 0;
        var focusedNoteTag = previouslyRenderedWorkspace == workspace
            ? FocusedFloatingNoteTag()
            : workspace == WorkspaceKind.Notes
                ? _lastFocusedNoteControl
                : null;
        var renderVersion = ++_floatingRowsRenderVersion;

        CloseNoteOverflowMenu(immediate: true);
        _noteCompletionExit?.Dispose();
        _noteCompletionExit = null;
        FloatingRows.Children.Clear();
        _countdownRemainingBlocks.Clear();
        _countdownRowRoots.Clear();
        if (_workdayCompletionIncome is not null)
        {
            ApplyWorkdayCompletionIncome(_workdayCompletionIncome, new(FloatingBottomStatusKind.Status, string.Empty));
            _workdayCompletionIncome.Invoked -= OnEarningsToggleInvoked;
            _workdayCompletionIncome.MouseEnter -= OnWorkdayIncomeMouseEnter;
            _workdayCompletionIncome.MouseLeave -= OnWorkdayIncomeMouseLeave;
            _workdayCompletionIncome = null;
        }
        _workdayIncomeHovered = false;
        ClearNoteDateStampStickyEntries();
        SetClockLayout(countdownView, nowUtc);
        UpdateCoastTime(nowUtc, snapshot.Settings.Preferences, countdownView);
        if (countdownView is not null)
        {
            FloatingCountdownTexts = countdownView.UserRemainingTexts;
            FloatingCountdownCount = FloatingCountdownTexts.Count;
            if (countdownView.ShowsWorkdayCompletion)
                FloatingRows.Children.Add(BuildWorkdayCompletionRow(snapshot.Settings.Preferences.WorkEnd));
            foreach (var row in countdownView.Rows)
            {
                FloatingRows.Children.Add(row.IsPrimary ? BuildClock(row) : BuildWarmPaperCountdownRow(row));
            }

            if (countdownView.EmptyStateText is { } emptyStateText)
            {
                FloatingRows.Children.Add(EmptyText(emptyStateText));
                if (countdownView.OffersClearFilter)
                {
                    FloatingRows.Children.Add(BuildCountdownConstrainedEmptyStateAction());
                }
            }
        }
        else
        {
            var notes = snapshot.VisibleActiveNotes;
            PruneNoteCardErrors(notes);
            for (var index = 0; index < notes.Count; index++)
            {
                FloatingRows.Children.Add(BuildCalendarIndexNoteCard(notes[index], nowUtc, index, snapshot.Filter.NoteSearch));
            }

            if (notes.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(snapshot.Filter.NoteSearch))
                {
                    FloatingRows.Children.Add(BuildNoteSearchEmptyState());
                }
                else if (NoteConstraintsActive(snapshot.Filter))
                {
                    // #149：筛选约束空态提供可执行下一步「清除筛选」；搜索无匹配仍走「清除搜索」。
                    // 消息与按钮都是 FloatingRows 直接子级，保持空态消息直读语义。
                    FloatingRows.Children.Add(EmptyText(NoteEmptyStateText(snapshot.Filter)));
                    FloatingRows.Children.Add(BuildNoteConstrainedEmptyStateAction());
                }
                else
                {
                    FloatingRows.Children.Add(EmptyText(NoteEmptyStateText(snapshot.Filter)));
                }
            }
            else
            {
                // #149/#311：列表视口底部稳定内边距消费 SpacingBlockGap（12 DIP，§5 区块节奏），末卡不视觉顶住底部命令区（DESIGN §10）。
                // 用普通 FrameworkElement 而非 Border：基线管线以 rows 内 Border 数计卡。
                FloatingRows.Children.Add(new FrameworkElement
                {
                    Height = SpacingTokens.Resolve(this, SpacingTokens.BlockGap),
                    IsHitTestVisible = false,
                    Focusable = false
                });
            }
        }

        UpdateFloatingFilterSummary(snapshot, workspace, countdownView, forceArrangeFooter: true);
        ApplyFloatingBottomStatus(snapshot, workspace, nowUtc);
        _renderedWorkspace = workspace;
        RestoreFloatingViewportAfterRender(
            workspace,
            targetScrollOffset,
            focusedNoteTag,
            previouslyRenderedWorkspace == workspace,
            renderVersion);
        _floatingRenderSignature = signature;
        _lastRenderedClockSecond = nowSecond;
        _lastRenderedSnapshot = snapshot;
        _lastRenderedCalendarState = _calendar.State;
        _lastRenderedEarningsHidden = _earningsHidden;
        _lastRenderedRecoveryVisible = _recovery;
        _lastRenderedDpiScale = dpiScale;
        FloatingRowsRebuildGenerationForValidation++;
        UpdateArrival(nowUtc, snapshot.Settings.Preferences, countdownView, clockTick);
    }

    // #148/#212/#236：倒计时页的行、唯一主项、用户计数、空态与签名条目都由 Core 投影一次算出；
    // 窗口只接入工作日历给出的下班时刻与收尾判断。
    private FloatingCountdownView ProjectFloatingCountdowns(DesktopWorkspaceSnapshot snapshot, DateTimeOffset nowUtc) =>
        FloatingCountdownProjection.Project(
            snapshot,
            nowUtc,
            _calendar.GetWorkdayEndUtc(nowUtc, snapshot.Settings.Preferences),
            _calendar.IsWorkdayComplete(nowUtc, snapshot.Settings.Preferences));

    // #212/#239/#240：签名不变时保留行实例，逐行按「跳过 / 就地 / 重建」更新剩余时间分格：
    // 剩余文本与 DPI 都不变整行跳过；形状键与 DPI 不变只改数值文字并同步分格与行根的可访问名称（秒位直接切换）；
    // 其余按现有排版与适配算法重建该行分格并同步行根名称。底部状态由调用方统一 Apply。
    private void UpdateCountdownRowsInPlace(FloatingCountdownView view)
    {
        FloatingCountdownTexts = view.UserRemainingTexts;
        FloatingCountdownCount = FloatingCountdownTexts.Count;
        var dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var row in view.Rows)
        {
            if (!_countdownRemainingBlocks.TryGetValue(row.Key, out var blocks) ||
                !_countdownRowRoots.TryGetValue(row.Key, out var rowRoot) ||
                blocks.Element.Parent is not Panel host)
            {
                // 签名一致时行必然在册；防御性跳过，下一次签名变化会走整表重建。
                continue;
            }

            if (blocks.DpiScale == dpiScale)
            {
                if (string.Equals(blocks.Text, row.Remaining, StringComparison.Ordinal))
                {
                    continue;
                }

                var pairs = ParseRemainingPairs(row.Remaining);
                if (pairs is { Count: > 0 } &&
                    pairs.Count == blocks.Values.Count &&
                    string.Equals(
                        RemainingPair.ShapeKey(pairs, row.Remaining),
                        blocks.ShapeKey,
                        StringComparison.Ordinal))
                {
                    for (var index = 0; index < pairs.Count; index++)
                    {
                        blocks.Values[index].Text = pairs[index].Value;
                    }

                    AutomationProperties.SetName(blocks.Element, row.Remaining);
                    blocks.Text = row.Remaining;
                    UiAccessibility.Name(rowRoot, CountdownRowAccessibleName(row));
                    continue;
                }
            }

            var fresh = row.IsPrimary
                ? BuildClockReading(row.Remaining, _personal)
                : BuildRemainingBlocks(row.Remaining, isPrimary: false, coast: _workday || _personal);
            var childIndex = host.Children.IndexOf(blocks.Element);
            host.Children.RemoveAt(childIndex);
            Grid.SetColumn(fresh.Element, Grid.GetColumn(blocks.Element));
            host.Children.Insert(childIndex, fresh.Element);
            _countdownRemainingBlocks[row.Key] = fresh;
            UiAccessibility.Name(rowRoot, CountdownRowAccessibleName(row));
        }
    }

    // #212：渲染签名只比较语义输入；剩余时间的数值变化（同一结构、同一精度下的下一秒）
    // 不改变签名，由就地路径更新数字。倒计时页的条目由投影给出。
    private string ComputeRenderSignature(
        DesktopWorkspaceSnapshot snapshot,
        WorkspaceKind workspace,
        FloatingCountdownView? countdownView,
        DateTimeOffset nowUtc)
    {
        var filter = snapshot.Filter;
        var filterFingerprint = string.Join("\u001e", new[]
        {
            string.Join(",", filter.SelectedTagIds),
            filter.MatchMode.ToString(),
            filter.UntaggedOnly.ToString(),
            filter.CountdownStatus.ToString(),
            filter.NoteStatus.ToString(),
            filter.NoteSearch,
            filter.NoteDate ?? string.Empty,
            filter.UndatedNotesOnly.ToString()
        });
        var entries = new List<string>();
        if (countdownView is not null)
        {
            entries.AddRange(countdownView.SignatureEntries);
            if (countdownView.ShowsWorkdayCompletion)
                entries.Add(CountdownFormatting.FormatWorkTime(snapshot.Settings.Preferences.WorkEnd));
        }
        else
        {
            var tagsById = new Dictionary<string, TagRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in snapshot.Settings.Tags)
            {
                tagsById[tag.Id] = tag;
            }

            foreach (var note in snapshot.VisibleActiveNotes)
            {
                var reminderSummary = NoteReminderSummary(snapshot.Settings, note, nowUtc);
                var tagSignature = string.Join(",", note.TagIds.Select(id =>
                    tagsById.TryGetValue(id, out var tag)
                        ? $"{id}\u001d{tag.Name}\u001d{tag.Color ?? string.Empty}"
                        : id));
                entries.Add(string.Join("\u001e", new[]
                {
                    note.Id,
                    note.Text,
                    note.Date ?? string.Empty,
                    note.IsCompleted.ToString(),
                    tagSignature,
                    reminderSummary,
                    _noteCardErrors.TryGetValue(note.Id, out var error) ? error : string.Empty
                }));
            }
        }

        return BuildFloatingRenderSignature(
            workspace,
            snapshot.Settings.Preferences.DisplayPrecision,
            filterFingerprint,
            entries);
    }

    internal static string BuildFloatingRenderSignature(
        WorkspaceKind workspace,
        string displayPrecision,
        string filterFingerprint,
        IEnumerable<string> entryFingerprints) =>
        string.Concat(
            workspace.ToString(),
            "\u001f",
            displayPrecision,
            "\u001f",
            filterFingerprint,
            "\u001f",
            string.Join("\u001f", entryFingerprints));

    private void OnEarningsToggleInvoked(object? sender, EventArgs args)
    {
        _earningsHidden = !_earningsHidden;
        Refresh();
    }

    private void ApplyFloatingBottomStatus(
        DesktopWorkspaceSnapshot snapshot,
        WorkspaceKind workspace,
        DateTimeOffset nowUtc)
    {
        var preferences = snapshot.Settings.Preferences;
        var encouragementText = workspace == WorkspaceKind.Notes
            ? FloatingBottomStatus.NotesEncouragementText
            : _workdayCompletionIncome is not null ? FloatingBottomStatus.ArrivalEncouragementText
            : FloatingBottomStatus.CountdownEncouragementText;
        var earnings = _calendar.GetEarnings(nowUtc, preferences);
        var state = _calendar.StateFor(nowUtc);
        var presentation = FloatingBottomStatus.Resolve(
            earnings,
            preferences.MonthlySalary,
            state,
            _calendar.StatusText,
            encouragementText,
            _earningsHidden);
        if (_workdayCompletionIncome is { } completionIncome)
        {
            ApplyWorkdayCompletionIncome(completionIncome, presentation);
            ApplyEarningsHover(completionIncome);
        }

        var bottomPresentation = _workdayCompletionIncome is not null
            ? FloatingBottomStatus.Resolve(
                earnings,
                preferences.MonthlySalary,
                state,
                _calendar.StatusText,
                encouragementText,
                _earningsHidden,
                suppressEarnings: true)
            : presentation;
        var wasIncome = FloatingIncome.IsInvokable;
        var wasUnavailable = FloatingIncome.Text == FloatingBottomStatus.CalendarUnavailableText;
        var bottomBrushKey = ResolveEarningsBrushKey(
            FloatingIncome,
            bottomPresentation.Text,
            bottomPresentation.Kind == FloatingBottomStatusKind.Earnings);
        FloatingBottomStatus.Apply(
            FloatingIncome,
            FloatingEncouragement,
            bottomPresentation,
            bottomBrushKey,
            _coast ? "PlatformIndigoBrush" : "DecoTextSoftBrush",
            (FontFamily)FindResource(_coast ? "UiFontFamily" : "HandwrittenDecoFontFamily"));
        if (FloatingIncome.IsInvokable != wasIncome || wasUnavailable != (bottomPresentation.Text == FloatingBottomStatus.CalendarUnavailableText) ||
            _workdayCompletionIncome is not null && FloatingEncouragement.FontWeight != FontWeights.Normal)
            ArrangeCoastFooter();
        if (FloatingIncome.Visibility == Visibility.Visible)
        {
            ApplyEarningsHover(FloatingIncome);
        }
    }

    private void OnWorkdayIncomeMouseEnter(object? sender, MouseEventArgs args)
    {
        _workdayIncomeHovered = true;
        if (_workdayCompletionIncome is not null) ApplyEarningsHover(_workdayCompletionIncome);
    }

    private void OnWorkdayIncomeMouseLeave(object? sender, MouseEventArgs args)
    {
        _workdayIncomeHovered = false;
        if (_workdayCompletionIncome is not null) ApplyEarningsHover(_workdayCompletionIncome);
    }

    private void ApplyEarningsHover(InteractiveStatusTextBlock target)
    {
        var key = ResolveEarningsBrushKey(target, target.Text, target.IsInvokable);
        FloatingBottomStatus.SetForegroundResourceReferenceIfChanged(target, key);
    }

    private string ResolveEarningsBrushKey(InteractiveStatusTextBlock target, string text, bool invokable)
    {
        var hovered = ReferenceEquals(target, FloatingIncome) ? _bottomIncomeHovered : _workdayIncomeHovered;
        return text == FloatingBottomStatus.CalendarUnavailableText ? "DuskDangerBrush"
            : _coast ? hovered && invokable ? "FloatingClockInkBrush" : "PlatformIndigoBrush"
            : hovered && invokable ? ActiveTheme.TextBrushKey : ActiveTheme.MutedBrushKey;
    }

    private void UpdateHeaderDateTitle(DateTimeOffset nowUtc)
    {
        var nextTitle = DateDisplay.MonthDay(nowUtc);
        if (!string.Equals(FloatingTitle.Text, nextTitle, StringComparison.Ordinal))
        {
            FloatingTitle.Text = nextTitle;
        }
    }

    private static void ApplyWorkdayCompletionIncome(
        InteractiveStatusTextBlock target,
        FloatingBottomStatusPresentation presentation)
    {
        var previousInvokable = target.IsInvokable;
        var previousText = target.Text;
        var previousName = AutomationProperties.GetName(target);
        var showsEarnings = presentation.Kind == FloatingBottomStatusKind.Earnings;
        var nextText = showsEarnings ? presentation.Text : string.Empty;

        if (target.IsInvokable != showsEarnings) target.IsInvokable = showsEarnings;
        if (!string.Equals(previousText, nextText, StringComparison.Ordinal)) target.Text = nextText;
        if (showsEarnings)
        {
            target.UpdatePrivacyHint();
            FloatingBottomStatus.ApplyStableEarningsWidth(target, presentation.StableWidthText ?? nextText);
        }
        else if (target.MinWidth != 0)
        {
            target.MinWidth = 0;
        }
        if (!string.Equals(previousName, nextText, StringComparison.Ordinal))
        {
            AutomationProperties.SetName(target, nextText);
        }
        if (target.IsHitTestVisible != showsEarnings) target.IsHitTestVisible = showsEarnings;
        if (target.Parent is FrameworkElement host)
        {
            var nextHostVisibility = showsEarnings ? Visibility.Visible : Visibility.Collapsed;
            if (host.Visibility != nextHostVisibility)
            {
                host.Visibility = nextHostVisibility;
            }
        }

        if (target.IsInvokable != previousInvokable ||
            !string.Equals(target.Text, previousText, StringComparison.Ordinal) ||
            !string.Equals(AutomationProperties.GetName(target), previousName, StringComparison.Ordinal))
        {
            UIElementAutomationPeer.FromElement(target)?.InvalidatePeer();
        }
    }

    private TextBlock EmptyText(string text)
    {
        var empty = new TextBlock
        {
            Text = text,
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            Margin = _notes ? new Thickness(0, 12, 0, 8) : new Thickness(2, 8, 2, 8),
            HorizontalAlignment = _notes ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Width = _notes ? CalendarIndexNoteCardWidth : double.NaN
        };
        empty.SetResourceReference(TextBlock.ForegroundProperty, _coast ? "FloatingClockInkBrush" : ActiveTheme.MutedBrushKey);
        return empty;
    }

    internal static bool NoteConstraintsActive(DesktopWorkspaceFilter filter) =>
        FloatingCountdownProjection.NoteConstraintsActive(filter);

    internal static string NoteEmptyStateText(DesktopWorkspaceFilter filter) =>
        NoteConstraintsActive(filter) ? "没有匹配的便签。" : "还没有待办便签。";

    private void UpdateFloatingFilterSummary(
        DesktopWorkspaceSnapshot snapshot,
        WorkspaceKind workspace,
        FloatingCountdownView? countdownView,
        bool forceArrangeFooter = false)
    {
        var summary = workspace == WorkspaceKind.Countdowns
            ? countdownView is { Rows.Count: > 0 } && !countdownView.ShowsWorkdayCompletion
                ? FloatingCountdownProjection.FormatCountdownFilterSummary(snapshot.Filter, snapshot.Settings.Tags)
                : null
            : snapshot.VisibleActiveNotes.Count > 0
                ? FloatingCountdownProjection.FormatNoteFilterSummary(snapshot.Filter, snapshot.Settings.Tags)
                : null;
        var wasVisible = FloatingFilterSummaryClearButton.Visibility == Visibility.Visible;
        var shouldShow = !string.IsNullOrEmpty(summary);
        var nextText = shouldShow ? summary! : string.Empty;
        if (wasVisible == shouldShow &&
            string.Equals(ColorEmojiText.GetSourceText(FloatingFilterSummaryText), nextText, StringComparison.Ordinal))
        {
            if (forceArrangeFooter)
            {
                ArrangeCoastFooter();
            }

            return;
        }

        if (shouldShow)
        {
            ColorEmojiText.SetText(FloatingFilterSummaryText, summary!);
            FloatingFilterSummaryClearButton.ToolTip = $"当前筛选：{summary}（点击清除当前页筛选）";
            AutomationProperties.SetName(
                FloatingFilterSummaryClearButton,
                workspace == WorkspaceKind.Countdowns
                    ? $"清除倒计时筛选：{summary}"
                    : $"清除便签筛选：{summary}");
            FloatingFilterSummaryClearButton.Visibility = Visibility.Visible;
            FloatingFilterSummaryClearButton.IsTabStop = true;
        }
        else
        {
            ColorEmojiText.SetText(FloatingFilterSummaryText, string.Empty);
            FloatingFilterSummaryClearButton.ToolTip = null;
            AutomationProperties.SetName(FloatingFilterSummaryClearButton, string.Empty);
            FloatingFilterSummaryClearButton.Visibility = Visibility.Collapsed;
            FloatingFilterSummaryClearButton.IsTabStop = false;
        }

        if (wasVisible != shouldShow || forceArrangeFooter)
        {
            ArrangeCoastFooter();
        }
    }

    private FrameworkElement BuildNoteSearchEmptyState()
    {
        var panel = new StackPanel
        {
            Margin = _notes ? new Thickness(0, 12, 0, 8) : new Thickness(2, 8, 2, 8),
            HorizontalAlignment = _notes ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
            Width = _notes ? CalendarIndexNoteCardWidth : double.NaN
        };
        var message = new TextBlock
        {
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            FontWeight = _notes ? FontWeights.SemiBold : FontWeights.Normal,
            Text = "没有匹配的便签。",
            Margin = new Thickness(0, 0, 0, SpacingTokens.Resolve(this, SpacingTokens.Unit)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        message.SetResourceReference(TextBlock.ForegroundProperty, _coast ? "FloatingClockInkBrush" : ActiveTheme.MutedBrushKey);
        panel.Children.Add(message);
        var clear = UiAccessibility.Name(
            new Button
            {
                Content = "清除搜索",
                HorizontalAlignment = HorizontalAlignment.Center,
                Style = TryFindResource("SecondaryButton") as Style
            },
            "清除搜索");
        clear.Click += (_, _) => ClearNoteSearch(returnFocusToTrigger: true);
        panel.Children.Add(clear);
        return panel;
    }

    /// <summary>
    ///     #149：筛选约束（标签 / 无标签 / 状态 / 日期）导致的空态提供可执行下一步「清除筛选」，
    ///     一键还原到无约束视图；搜索词不受影响，语义与「清除搜索」互斥出现。
    /// </summary>
    private FrameworkElement BuildNoteConstrainedEmptyStateAction()
    {
        var clear = UiAccessibility.Name(
            new Button
            {
                Content = "清除筛选",
                HorizontalAlignment = HorizontalAlignment.Center,
                Style = TryFindResource("SecondaryButton") as Style
            },
            "清除便签筛选");
        clear.Click += (_, _) => ClearNoteFilterConstraints(returnFocus: clear.IsKeyboardFocusWithin);
        if (!_notes)
        {
            return clear;
        }

        var host = new Grid
        {
            Width = CalendarIndexNoteCardWidth,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        host.Children.Add(clear);
        return host;
    }

    private FrameworkElement BuildCountdownConstrainedEmptyStateAction()
    {
        var clear = UiAccessibility.Name(
            new Button
            {
                Content = "清除筛选",
                HorizontalAlignment = HorizontalAlignment.Center,
                Style = TryFindResource("SecondaryButton") as Style
            },
            "清除倒计时筛选");
        clear.Click += (_, _) => ClearCountdownFilterConstraints(returnFocus: clear.IsKeyboardFocusWithin);
        return clear;
    }

    private void ClearCountdownFilterConstraints(bool returnFocus = false)
    {
        var filter = _desktopWorkspace.Snapshot.Filter;
        _desktopWorkspace.ApplyFilter(filter with
        {
            SelectedTagIds = Array.Empty<string>(),
            UntaggedOnly = false,
            CountdownStatus = CountdownStatusFilter.All
        });
        if (returnFocus)
        {
            RestoreFloatingFocusAfterFilterClear(WorkspaceKind.Countdowns);
        }
    }

    private void ClearNoteFilterConstraints(bool returnFocus = false)
    {
        var filter = _desktopWorkspace.Snapshot.Filter;
        _desktopWorkspace.ApplyFilter(filter with
        {
            SelectedTagIds = Array.Empty<string>(),
            UntaggedOnly = false,
            NoteStatus = NoteStatusFilter.All,
            NoteDate = null,
            UndatedNotesOnly = false
        });
        if (returnFocus)
        {
            RestoreFloatingFocusAfterFilterClear(WorkspaceKind.Notes);
        }
    }

    private void RestoreFloatingFocusAfterFilterClear(WorkspaceKind workspace)
    {
        var target = workspace == WorkspaceKind.Notes
            ? (FrameworkElement)FloatingNotesButton
            : FloatingCountdownsButton;
        if (!target.IsVisible || !target.IsEnabled || !target.Focusable)
        {
            return;
        }

        FocusManager.SetFocusedElement(this, target);
        target.Focus();
        Keyboard.Focus(target);
    }

    // #214：悬浮窗发起的删除与完成就地呈现。本窗载荷被撤销或到期时保留结果文字、只收起按钮；
    // 被另一窗口替换或收起时整行收起。计时与载荷都在 DesktopWorkspace。
    private void OnFloatingUndoChanged(object? sender, WorkspaceUndoChangedEventArgs change)
    {
        if (change.Current is { Surface: WorkspaceUndoSurface.Floating } offer)
        {
            ColorEmojiText.SetText(FloatingDeleteUndoText, offer.Payload.OfferedMessage);
            FloatingDeleteUndoText.ToolTip = offer.Payload.OfferedMessage;
            AutomationProperties.SetName(
                FloatingDeleteUndoButton,
                offer.Payload.AccessibleName);
            FloatingDeleteUndoButton.Visibility = Visibility.Visible;
            FloatingDeleteUndoLine.Visibility = Visibility.Visible;
            ArrangeNotesCommandAreaLayout();
            return;
        }

        FloatingDeleteUndoButton.Visibility = Visibility.Collapsed;
        if (change.Ended is { Surface: WorkspaceUndoSurface.Floating } &&
            change.EndReason is WorkspaceUndoEnd.Restored or WorkspaceUndoEnd.Expired)
        {
            ArrangeNotesCommandAreaLayout();
            return;
        }

        FloatingDeleteUndoLine.Visibility = Visibility.Collapsed;
        ColorEmojiText.SetText(FloatingDeleteUndoText, string.Empty);
        FloatingDeleteUndoText.ToolTip = null;
        ArrangeNotesCommandAreaLayout();
    }

    private void CommitFloatingUndo()
    {
        if (_committingFloatingUndo)
        {
            return;
        }

        if (_desktopWorkspace.UndoOffer is not { Surface: WorkspaceUndoSurface.Floating } offer)
        {
            return;
        }

        _committingFloatingUndo = true;
        try
        {
            var result = _desktopWorkspace.Undo(WorkspaceUndoSurface.Floating);
            if (!result.Succeeded)
            {
                var errorMessage = $"撤销失败：{result.Error}";
                ColorEmojiText.SetText(FloatingDeleteUndoText, errorMessage);
                FloatingDeleteUndoText.ToolTip = errorMessage;
                FloatingDeleteUndoLine.Visibility = Visibility.Visible;
                ArrangeNotesCommandAreaLayout();
                return;
            }

            ColorEmojiText.SetText(FloatingDeleteUndoText, offer.Payload.RestoredMessage);
            FloatingDeleteUndoText.ToolTip = offer.Payload.RestoredMessage;
            ArrangeNotesCommandAreaLayout();
        }
        finally
        {
            _committingFloatingUndo = false;
        }
    }

    internal DeletedRecordUndo? DeleteUndoForValidation =>
        _desktopWorkspace.UndoOffer is { Surface: WorkspaceUndoSurface.Floating } offer
            ? offer.Payload as DeletedRecordUndo
            : null;

    internal void DismissDeleteUndoForValidation()
    {
        _desktopWorkspace.DismissUndo(WorkspaceUndoSurface.Floating);
        FloatingDeleteUndoButton.Visibility = Visibility.Collapsed;
        FloatingDeleteUndoLine.Visibility = Visibility.Collapsed;
        ColorEmojiText.SetText(FloatingDeleteUndoText, string.Empty);
        FloatingDeleteUndoText.ToolTip = null;
        ArrangeNotesCommandAreaLayout();
    }

    private static bool IsFloatingTextEntryFocus(IInputElement? focused)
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

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        var modifiers = MainShortcutInput.ResolveModifiers(args);
        if (IsEnabled && _quickAddExpanded && !FloatingTags.IsPopupOpen && !FloatingNoteDate.IsDropDownOpen && !IsNoteOverflowMenuOpen &&
            modifiers == ModifierKeys.Control && args.Key == Key.Enter && FloatingNoteText.IsKeyboardFocusWithin)
        {
            args.Handled = true;
            if (!args.IsRepeat)
            {
                AddNote();
            }

            return;
        }
        if (modifiers == ModifierKeys.Control &&
            args.Key == Key.Z &&
            IsEnabled && !FloatingTags.IsPopupOpen && !FloatingNoteDate.IsDropDownOpen && !IsNoteOverflowMenuOpen &&
            !IsFloatingTextEntryFocus(Keyboard.FocusedElement) &&
            _desktopWorkspace.UndoOffer?.Surface == WorkspaceUndoSurface.Floating)
        {
            args.Handled = true;
            if (!args.IsRepeat)
            {
                CommitFloatingUndo();
            }

            return;
        }

        if (modifiers == ModifierKeys.Control && args.Key == Key.R)
        {
            // #156：Ctrl+R 是非拖动的窗口复位入口（与托盘「复位窗口位置」共用实现）；
            // 弹层或日期下拉打开时不抢动作。
            if (FloatingTags.IsPopupOpen || FloatingNoteDate.IsDropDownOpen || IsNoteOverflowMenuOpen)
            {
                return;
            }

            ResetPositionIntoWorkArea();
            args.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Control && args.Key == Key.F)
        {
            if (FloatingTags.IsPopupOpen || FloatingNoteDate.IsDropDownOpen || IsNoteOverflowMenuOpen)
            {
                return;
            }

            ExpandNoteSearchFromShortcut();
            args.Handled = true;
            return;
        }

        if (args.Key != Key.Escape ||
            modifiers != ModifierKeys.None ||
            FloatingTags.IsPopupOpen ||
            FloatingNoteDate.IsDropDownOpen ||
            IsNoteOverflowMenuOpen)
        {
            return;
        }

        if (_quickAddExpanded && !FloatingNoteSearchSlot.IsKeyboardFocusWithin)
        {
            SetQuickAddExpanded(false, immediate: true);
            args.Handled = true;
            return;
        }

        if (!_searchExpanded && string.IsNullOrWhiteSpace(_desktopWorkspace.Snapshot.Filter.NoteSearch))
        {
            return;
        }

        ClearNoteSearch();
        args.Handled = true;
    }

    private void ToggleNoteSearch(bool immediate = false)
    {
        if (_searchExpanded)
        {
            _searchExpanded = false;
            UpdateSearchPresentation(immediate: immediate);
            return;
        }

        ExpandNoteSearch(focus: true, immediate: immediate);
    }

    private void ExpandNoteSearchFromShortcut()
    {
        if (_workspace != WorkspaceKind.Notes)
        {
            ShowWorkspace(WorkspaceKind.Notes);
        }

        ExpandNoteSearch(focus: true, immediate: true);
    }

    private void ExpandNoteSearch(bool focus, bool immediate = true)
    {
        _searchExpanded = true;
        UpdateSearchPresentation(immediate);
        if (!focus)
        {
            CancelPendingSearchFocus();
            return;
        }

        ScheduleNoteSearchFocus();
    }

    private void ScheduleNoteSearchFocus()
    {
        var requestVersion = ++_searchFocusRequestVersion;
        // #315：不在展开入口里起嵌套消息循环，改为在当前布局完成后再把焦点交给搜索框；
        // 连续触发或提前收起/切页时按版本号与当前状态自动作废旧请求。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (requestVersion != _searchFocusRequestVersion ||
                _workspace != WorkspaceKind.Notes ||
                !_searchExpanded ||
                !FloatingNoteSearch.IsVisible ||
                !FloatingNoteSearch.IsEnabled)
            {
                return;
            }

            Keyboard.Focus(FloatingNoteSearch);
        }), DispatcherPriority.Loaded);
    }

    private void CancelPendingSearchFocus()
    {
        _searchFocusRequestVersion++;
    }

    private void ClearExpandedNoteSearch()
    {
        _searchExpanded = true;
        if (FloatingNoteSearch.Text.Length > 0)
        {
            FloatingNoteSearch.Clear();
        }
        else
        {
            ApplyNoteSearchTerm(string.Empty);
        }

        UpdateSearchPresentation(immediate: true);
        FloatingNoteSearch.Focus();
        Keyboard.Focus(FloatingNoteSearch);
    }

    private void ClearNoteSearch(bool immediate = true, bool returnFocusToTrigger = false)
    {
        var shouldRestoreFocus = returnFocusToTrigger ||
            FloatingNoteSearchSlot.IsKeyboardFocusWithin ||
            (FocusedFloatingNoteTag() is null &&
             Keyboard.FocusedElement is DependencyObject focused &&
             IsVisualDescendantOf(focused, FloatingRows));
        _searchExpanded = false;
        if (FloatingNoteSearch.Text.Length > 0)
        {
            FloatingNoteSearch.Clear();
        }
        else
        {
            ApplyNoteSearchTerm(string.Empty);
        }

        UpdateSearchPresentation(immediate);
        if (shouldRestoreFocus)
        {
            ReleaseCollapsedSearchFocus(hadSearchFocus: true);
        }
    }

    private void OnNoteSearchTextChanged()
    {
        ApplyNoteSearchTerm(FloatingNoteSearch.Text);
        UpdateSearchPresentation();
    }

    private void ApplyNoteSearchTerm(string term)
    {
        if (_syncingSearch)
        {
            return;
        }

        var current = _desktopWorkspace.Snapshot.Filter;
        if (string.Equals(current.NoteSearch, term, StringComparison.Ordinal))
        {
            return;
        }

        _desktopWorkspace.ApplyFilter(current with { NoteSearch = term });
    }

    private void SyncNoteSearchFromFilter()
    {
        var term = _desktopWorkspace.Snapshot.Filter.NoteSearch ?? string.Empty;
        if (string.Equals(FloatingNoteSearch.Text, term, StringComparison.Ordinal))
        {
            return;
        }

        _syncingSearch = true;
        try
        {
            FloatingNoteSearch.Text = term;
        }
        finally
        {
            _syncingSearch = false;
        }

        if (string.IsNullOrWhiteSpace(term) && !_searchExpanded)
        {
            _searchExpanded = false;
        }
    }

    private void UpdateSearchPresentation(bool immediate = true)
    {
        var searchSlotWasVisible = FloatingNoteSearchSlot.Visibility == Visibility.Visible;
        var keepBottomAnchored = _workspace == WorkspaceKind.Notes &&
            (FloatingBodyScroller.ScrollableHeight <= 0.5 ||
             FloatingBodyScroller.VerticalOffset >= FloatingBodyScroller.ScrollableHeight - 0.5);
        UpdateSearchPresentationCore(immediate);
        var searchSlotVisibilityChanged =
            (FloatingNoteSearchSlot.Visibility == Visibility.Visible) != searchSlotWasVisible;
        if (!searchSlotVisibilityChanged || !keepBottomAnchored)
        {
            return;
        }

        // 搜索槽展开/收起会改变列表视口高度；原本吸底时保持吸底，底部“今日已赚/鼓励”状态行不被裁切。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_workspace != WorkspaceKind.Notes)
            {
                return;
            }

            FloatingBodyScroller.UpdateLayout();
            FloatingBodyScroller.ScrollToBottom();
        }), DispatcherPriority.Loaded);
    }

    private void UpdateSearchActiveSlotBrush()
    {
        var term = FloatingNoteSearch.Text;
        if (_searchExpanded || !string.IsNullOrWhiteSpace(term))
        {
            var activeKey = _notes && !ApplicationTheme.HighContrastEnabled
                ? "MainCoastTintBrush"
                : "PeachTintBrush";
            FloatingSearchNotesActiveSlot.SetResourceReference(Border.BackgroundProperty, activeKey);
        }
        else
        {
            FloatingSearchNotesActiveSlot.Background = System.Windows.Media.Brushes.Transparent;
        }
    }

    private void UpdateSearchPresentationCore(bool immediate)
    {
        // #388：在折叠任何搜索子容器前先捕获焦点归属，避免 WPF 同步清除折叠元素焦点后返焦失效。
        var hadInputFocus = FloatingNoteSearchInputRow.IsKeyboardFocusWithin;
        var hadSlotFocus = FloatingNoteSearchSlot.IsKeyboardFocusWithin;
        var notesWorkspace = _workspace == WorkspaceKind.Notes;
        FloatingSearchNotes.Visibility = notesWorkspace ? Visibility.Visible : Visibility.Collapsed;
        FloatingSearchNotes.IsTabStop = notesWorkspace;
        var term = FloatingNoteSearch.Text;
        UpdateSearchActiveSlotBrush();

        FloatingNoteSearchClear.Visibility = notesWorkspace && _searchExpanded && term.Length > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (!notesWorkspace)
        {
            FloatingNoteSearchInputRow.Visibility = Visibility.Collapsed;
            FloatingNoteSearchHint.Visibility = Visibility.Collapsed;
            FloatingNoteSearchPlaceholder.Visibility = Visibility.Collapsed;
            FloatingNoteSearch.IsTabStop = false;
            FloatingNoteSearchHintTerm.IsTabStop = false;
            FloatingNoteSearchHintClear.IsTabStop = false;
            HeightRevealMotion.SetExpanded(FloatingNoteSearchSlot, false, immediate);
            ReleaseCollapsedSearchFocus(hadSlotFocus);
            return;
        }

        if (_searchExpanded)
        {
            FloatingNoteSearchInputRow.Visibility = Visibility.Visible;
            FloatingNoteSearchHint.Visibility = Visibility.Collapsed;
            FloatingNoteSearchPlaceholder.Visibility =
                string.IsNullOrEmpty(term) ? Visibility.Visible : Visibility.Collapsed;
            FloatingNoteSearch.IsTabStop = true;
            FloatingNoteSearchHintTerm.IsTabStop = false;
            FloatingNoteSearchHintClear.IsTabStop = false;
            HeightRevealMotion.SetExpanded(FloatingNoteSearchSlot, true, immediate);
            return;
        }

        if (!string.IsNullOrWhiteSpace(term))
        {
            FloatingNoteSearchInputRow.Visibility = Visibility.Collapsed;
            FloatingNoteSearchHint.Visibility = Visibility.Visible;
            FloatingNoteSearchPlaceholder.Visibility = Visibility.Collapsed;
            FloatingNoteSearchHintTerm.Content = $"搜索:{term}";
            UiAccessibility.Name(FloatingNoteSearchHintTerm, $"展开搜索：{term}");
            FloatingNoteSearch.IsTabStop = false;
            FloatingNoteSearchHintTerm.IsTabStop = true;
            FloatingNoteSearchHintClear.IsTabStop = true;
            HeightRevealMotion.SetExpanded(FloatingNoteSearchSlot, true, immediate);
            ReleaseCollapsedSearchFocus(hadInputFocus);
            return;
        }

        FloatingNoteSearchInputRow.Visibility = Visibility.Collapsed;
        FloatingNoteSearchHint.Visibility = Visibility.Collapsed;
        FloatingNoteSearchPlaceholder.Visibility = Visibility.Collapsed;
        FloatingNoteSearch.IsTabStop = false;
        FloatingNoteSearchHintTerm.IsTabStop = false;
        FloatingNoteSearchHintClear.IsTabStop = false;
        HeightRevealMotion.SetExpanded(FloatingNoteSearchSlot, false, immediate);
        ReleaseCollapsedSearchFocus(hadSlotFocus);
    }

    private void ReleaseCollapsedSearchFocus(bool hadSearchFocus)
    {
        CancelPendingSearchFocus();
        if (!hadSearchFocus && !FloatingNoteSearchSlot.IsKeyboardFocusWithin)
        {
            return;
        }

        var fallback = FloatingSearchNotes.IsVisible
            ? (IInputElement)FloatingSearchNotes
            : FloatingNotesButton;
        Keyboard.Focus(fallback);
    }

    private void AddNote()
    {
        if (_submittingQuickAdd || !_quickAddExpanded)
        {
            return;
        }

        _submittingQuickAdd = true;
        try
        {
            ClearNoteFieldErrors();
            var validations = new List<(TextBlock Error, string Message, Control Source)>();
            if (string.IsNullOrWhiteSpace(FloatingNoteText.Text))
            {
                validations.Add((FloatingNoteTextError, "请先写下便签内容。", FloatingNoteText));
            }

            if (FloatingNoteDate.SelectedDate is null)
            {
                validations.Add((FloatingNoteDateError, "请选择便签日期。", FloatingNoteDate));
            }

            if (validations.Count > 0)
            {
                foreach (var (error, message, source) in validations)
                {
                    ShowNoteValidationError(error, message, source);
                }

                SetNoteMessage(validations[0].Message);
                FloatingNotesCommandScroller.UpdateLayout();
                validations[0].Source.Focus();
                BringQuickAddFieldAndErrorIntoView(validations[0].Source, validations[0].Error);
                return;
            }

            var result = _desktopWorkspace.Apply(new SaveNoteChange(
                null,
                FloatingNoteText.Text,
                FloatingNoteDate.SelectedDate,
                false,
                FloatingTags.SelectedTagIds.ToArray(),
                _floatingReminderRules));
            if (!result.Succeeded)
            {
                SetNoteMessage($"保存失败：{result.Error}");
                if (result.ReminderRuleErrorTarget != ReminderRuleEditingErrorTarget.None)
                {
                    ShowNoteValidationError(FloatingReminderMessage, result.Error, FloatingManageReminderRules);
                    FloatingNotesCommandScroller.UpdateLayout();
                    FloatingManageReminderRules.Focus();
                    BringQuickAddFieldAndErrorIntoView(FloatingManageReminderRules, FloatingReminderMessage);
                    OpenFloatingReminderRulesEditor(
                        result.ReminderRuleErrorTarget,
                        result.Error);
                }
                else
                {
                    FloatingNotesCommandScroller.UpdateLayout();
                    FocusQuickAddWithoutAutoScroll(FloatingNoteText);
                    BringQuickAddElementIntoView(FloatingNoteMessage);
                }
                return;
            }

            SetQuickAddExpanded(false, immediate: true);
        }
        finally
        {
            _submittingQuickAdd = false;
        }
    }

    private void ClearGenericQuickAddSaveFailureMessage()
    {
        if (FloatingNoteMessage.Text.StartsWith("保存失败：", StringComparison.Ordinal))
        {
            SetNoteMessage(string.Empty);
        }
    }

    private void FocusQuickAddWithoutAutoScroll(FrameworkElement target)
    {
        RequestBringIntoViewEventHandler suppressScroll = (_, args) => args.Handled = true;
        target.AddHandler(FrameworkElement.RequestBringIntoViewEvent, suppressScroll);
        try
        {
            target.Focus();
            Keyboard.Focus(target);
        }
        finally
        {
            target.RemoveHandler(FrameworkElement.RequestBringIntoViewEvent, suppressScroll);
        }
    }

    private void BringQuickAddElementIntoView(FrameworkElement element)
    {
        if (!FloatingNoteEntry.IsVisible || !element.IsVisible)
        {
            return;
        }

        FloatingNotesCommandScroller.UpdateLayout();
        var rect = element
            .TransformToAncestor(FloatingNoteFields)
            .TransformBounds(new Rect(new Point(0, 0), element.RenderSize));
        var offset = FloatingNotesCommandScroller.VerticalOffset;
        if (rect.Top < offset)
        {
            offset = rect.Top;
        }
        if (rect.Bottom > offset + FloatingNotesCommandScroller.ViewportHeight)
        {
            offset = rect.Bottom - FloatingNotesCommandScroller.ViewportHeight;
        }

        FloatingNotesCommandScroller.ScrollToVerticalOffset(offset);
    }

    private void OpenFloatingReminderRulesEditor(
        ReminderRuleEditingErrorTarget initialErrorTarget = ReminderRuleEditingErrorTarget.None,
        string initialError = "")
    {
        var editor = new ReminderRulesEditorWindow(
            _floatingReminderRules,
            _desktopWorkspace.Clock,
            initialErrorTarget: initialErrorTarget,
            initialError: initialError,
            assetRoot: _assetRoot)
        {
            Owner = this
        };
        if (editor.ShowDialog() == true)
        {
            _floatingReminderRules = Array.AsReadOnly(editor.ResultRules.ToArray());
            UpdateFloatingReminderRulesSummary();
            ClearNoteFieldError(FloatingReminderMessage);
            ClearGenericQuickAddSaveFailureMessage();
        }

        if (_quickAddExpanded && FloatingManageReminderRules.IsVisible && FloatingManageReminderRules.IsEnabled)
        {
            FloatingManageReminderRules.Focus();
            Keyboard.Focus(FloatingManageReminderRules);
            if (FloatingReminderMessage.IsVisible)
            {
                BringQuickAddFieldAndErrorIntoView(FloatingManageReminderRules, FloatingReminderMessage);
            }
        }
    }

    private void UpdateFloatingReminderRulesSummary()
    {
        var count = _floatingReminderRules.Count;
        FloatingManageReminderRulesText.Text = count == 0 ? "提醒规则" : $"提醒规则 {count}";
        AutomationProperties.SetName(
            FloatingManageReminderRules,
            count == 0 ? "管理快速便签提醒规则" : $"管理快速便签提醒规则，已配置 {count} 条");
        FloatingReminderRulesSummary.Text = count == 0
            ? string.Empty
            : $"已配置 {count} 条提醒规则";
        FloatingReminderRulesSummary.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(
            FloatingReminderRulesSummary,
            $"快速便签提醒规则摘要：{FloatingReminderRulesSummary.Text}");
    }

    private void SetNoteMessage(string text) =>
        UiAccessibility.Announce(FloatingNoteMessage, text, block =>
            block.Visibility = string.IsNullOrWhiteSpace(text)
                ? Visibility.Collapsed
                : Visibility.Visible);

    private void ClearNoteFieldErrors()
    {
        ClearNoteFieldError(FloatingNoteTextError);
        ClearNoteFieldError(FloatingNoteDateError);
        ClearNoteFieldError(FloatingReminderMessage);
    }

    private void ClearNoteFieldError(TextBlock field)
    {
        var previousMessage = field.Text;
        SetNoteFieldError(field, string.Empty);
        foreach (var source in NoteValidationControls(field))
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
            string.Equals(FloatingNoteMessage.Text, previousMessage, StringComparison.Ordinal))
        {
            SetNoteMessage(string.Empty);
        }
    }

    private void ShowNoteValidationError(TextBlock field, string message, Control source)
    {
        SetNoteFieldError(field, message);
        AutomationProperties.SetHelpText(source, message);
        InputErrorState.SetHasError(source, !string.IsNullOrWhiteSpace(message));
    }

    private void BringQuickAddFieldAndErrorIntoView(FrameworkElement focusTarget, FrameworkElement errorField)
    {
        if (!FloatingNoteEntry.IsVisible || !errorField.IsVisible)
        {
            return;
        }

        FloatingNotesCommandScroller.UpdateLayout();
        var targetRect = focusTarget
            .TransformToAncestor(FloatingNoteFields)
            .TransformBounds(new Rect(new Point(0, 0), focusTarget.RenderSize));
        var errorRect = errorField
            .TransformToAncestor(FloatingNoteFields)
            .TransformBounds(new Rect(new Point(0, 0), errorField.RenderSize));
        var union = Rect.Union(targetRect, errorRect);
        var offset = FloatingNotesCommandScroller.VerticalOffset;
        if (union.Top < offset)
        {
            offset = union.Top;
        }
        if (union.Bottom > offset + FloatingNotesCommandScroller.ViewportHeight)
        {
            offset = union.Bottom - FloatingNotesCommandScroller.ViewportHeight;
        }

        FloatingNotesCommandScroller.ScrollToVerticalOffset(offset);
    }

    private static void SetNoteFieldError(TextBlock field, string message)
    {
        UiAccessibility.Announce(field, message, block =>
        {
            AutomationProperties.SetHelpText(block, message);
            block.Visibility = string.IsNullOrWhiteSpace(message)
                ? Visibility.Collapsed
                : Visibility.Visible;
        });
    }

    private IEnumerable<Control> NoteValidationControls(TextBlock field)
    {
        if (ReferenceEquals(field, FloatingNoteTextError))
        {
            yield return FloatingNoteText;
            yield break;
        }

        if (ReferenceEquals(field, FloatingNoteDateError))
        {
            yield return FloatingNoteDate;
            yield break;
        }

        if (ReferenceEquals(field, FloatingReminderMessage))
        {
            yield return FloatingManageReminderRules;
        }
    }

    private (string NoteId, string? Role)? FocusedFloatingNoteTag()
    {
        if (Keyboard.FocusedElement is not FrameworkElement focused ||
            focused.Tag is not string noteId ||
            string.IsNullOrWhiteSpace(noteId) ||
            !IsVisualDescendantOf(focused, FloatingRows))
        {
            return null;
        }

        return (noteId, focused.GetValue(NoteControlRoleProperty) as string);
    }

    private void RestoreFloatingViewportAfterRender(
        WorkspaceKind workspace,
        double targetScrollOffset,
        (string NoteId, string? Role)? focusedNoteTag,
        bool sameWorkspaceRebuild,
        int renderVersion)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (renderVersion != _floatingRowsRenderVersion ||
                workspace != _workspace ||
                workspace != _renderedWorkspace)
            {
                return;
            }

            FloatingBodyScroller.UpdateLayout();
            var restoredOffset = ClampScrollOffset(targetScrollOffset);
            FloatingBodyScroller.ScrollToVerticalOffset(restoredOffset);
            // #149：滚动位置恢复后同步日期印记粘性位移（ScrollToVerticalOffset 幅度相同时不触发 ScrollChanged）。
            UpdateNoteDateStampStickyOffsets();
            if (focusedNoteTag is { } focusTag &&
                FindFocusableFloatingNoteControl(focusTag.NoteId, focusTag.Role) is { } focusTarget)
            {
                var currentFocus = Keyboard.FocusedElement;
                var canRestoreFocus = sameWorkspaceRebuild ||
                    currentFocus is null ||
                    ReferenceEquals(currentFocus, this) ||
                    ReferenceEquals(currentFocus, FloatingBodyScroller) ||
                    ReferenceEquals(currentFocus, FloatingNotesButton) ||
                    ReferenceEquals(currentFocus, FloatingCountdownsButton) ||
                    (currentFocus is DependencyObject dep && IsVisualDescendantOf(dep, FloatingRows));
                if (canRestoreFocus)
                {
                    RequestBringIntoViewEventHandler suppressScroll = (_, args) => args.Handled = true;
                    focusTarget.AddHandler(FrameworkElement.RequestBringIntoViewEvent, suppressScroll);
                    try
                    {
                        focusTarget.Focus();
                    }
                    finally
                    {
                        focusTarget.RemoveHandler(FrameworkElement.RequestBringIntoViewEvent, suppressScroll);
                    }

                    FloatingBodyScroller.ScrollToVerticalOffset(restoredOffset);
                    UpdateNoteDateStampStickyOffsets();
                }
            }
            // #251：同理，重建后内容高度不变时没有 ScrollChanged，滚动提示在这里按新内容重算。
            UpdateScrollContextHint();
            UpdateCompactViewport();
            _workspaceScrollOffsets[workspace] = FloatingBodyScroller.VerticalOffset;
        }), DispatcherPriority.Loaded);
    }

    private double ClampScrollOffset(double offset)
    {
        if (double.IsNaN(offset) || double.IsInfinity(offset) || offset <= 0 ||
            double.IsNaN(FloatingBodyScroller.ScrollableHeight) ||
            double.IsInfinity(FloatingBodyScroller.ScrollableHeight) ||
            FloatingBodyScroller.ScrollableHeight <= 0)
        {
            return 0;
        }

        return Math.Min(offset, FloatingBodyScroller.ScrollableHeight);
    }

    // #212：重建后焦点按「记录 ID + 控件角色」恢复；角色控件缺失时回退到同 ID 首个可聚焦控件。
    private FrameworkElement? FindFocusableFloatingNoteControl(string noteId, string? role)
    {
        foreach (UIElement row in FloatingRows.Children)
        {
            if (FindFocusableFloatingNoteControl(row, noteId, role) is { } control)
            {
                return control;
            }
        }

        if (role is null)
        {
            return null;
        }

        foreach (UIElement row in FloatingRows.Children)
        {
            if (FindFocusableFloatingNoteControl(row, noteId, null) is { } fallback)
            {
                return fallback;
            }
        }

        return null;
    }

    private static FrameworkElement? FindFocusableFloatingNoteControl(
        DependencyObject element,
        string noteId,
        string? role)
    {
        if (element is FrameworkElement candidate &&
            candidate.Tag is string candidateTag &&
            string.Equals(candidateTag, noteId, StringComparison.Ordinal) &&
            candidate.Focusable &&
            candidate.IsEnabled &&
            candidate.IsVisible &&
            (role is null ||
             string.Equals(
                 candidate.GetValue(NoteControlRoleProperty) as string,
                 role,
                 StringComparison.Ordinal)))
        {
            return candidate;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            if (FindFocusableFloatingNoteControl(
                    VisualTreeHelper.GetChild(element, index),
                    noteId,
                    role) is { } child)
            {
                return child;
            }
        }

        return null;
    }

    private void PruneNoteCardErrors(IEnumerable<NoteRecord> notes)
    {
        if (_noteCardErrors.Count == 0)
        {
            return;
        }

        var noteIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var note in notes)
        {
            noteIds.Add(note.Id);
        }

        foreach (var noteId in _noteCardErrors.Keys.ToArray())
        {
            if (!noteIds.Contains(noteId))
            {
                var removedError = _noteCardErrors[noteId];
                _noteCardErrors.Remove(noteId);
                if (string.Equals(FloatingNoteMessage.Text, removedError, StringComparison.Ordinal))
                {
                    SetNoteMessage(string.Empty);
                }
            }
        }
    }

    private void LoadAssets(string assetRoot)
    {
        // #407（3B）：旧暖粉四件套 component-day-*.png 已退役且不再随包分发；
        // 暮蓝海湾图层由 ApplyCoastScene -> LoadCoast 按当前 DPI 按需加载。
        _assetsLoaded = true;
    }

    private static string AssetName(ImageSource? source) =>
        source is BitmapImage { UriSource: { } uri }
            ? Path.GetFileName(uri.LocalPath)
            : string.Empty;

    private static bool IsVisualDescendantOf(DependencyObject control, DependencyObject ancestor)
    {
        for (DependencyObject? current = control; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInteractiveDragSource(DependencyObject source)
    {
        for (DependencyObject? current = source;
             current is not null && !ReferenceEquals(current, TaskWrap);
             current = InputParent(current))
        {
            if (current is Control || current is TagSelector)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? InputParent(DependencyObject current) => current switch
    {
        Visual => VisualTreeHelper.GetParent(current),
        FrameworkContentElement content => content.Parent,
        _ => LogicalTreeHelper.GetParent(current)
    };

    private static MouseButtonEventArgs CreateMouseLeftButtonDownGesture() =>
        new MouseButtonEventArgs(
            Mouse.PrimaryDevice,
            Environment.TickCount,
            MouseButton.Left)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent
        };

    // Narrow internal seam for the native drag fixture: input still arrives through
    // real WPF routed events; the probe only observes counters and restores placement.
    internal FloatingDragProbe DragProbe => new(this);

    internal sealed class FloatingDragProbe
    {
        private readonly FloatingWindow _window;

        internal FloatingDragProbe(FloatingWindow window) => _window = window;

        internal FloatingDragProbeSnapshot Capture() => new(
            _window._hasManualWindowPlacement,
            _window._bottomAnchorPosition,
            _window._nativeWindowDragRequestCount,
            _window._nativeWindowDragCompletionCount);

        internal void MarkManualPlacement() => _window._hasManualWindowPlacement = true;

        internal void Restore(FloatingDragProbeSnapshot snapshot, double left, double top)
        {
            _window._isApplyingBottomAnchor = true;
            try
            {
                _window._hasManualWindowPlacement = snapshot.HasManualPlacement;
                _window._bottomAnchorPosition = snapshot.BottomAnchorPosition;
                _window.Left = left;
                _window.Top = top;
            }
            finally
            {
                _window._isApplyingBottomAnchor = false;
            }
        }
    }

    internal sealed record FloatingDragProbeSnapshot(
        bool HasManualPlacement,
        Point? BottomAnchorPosition,
        int NativeWindowDragRequestCount,
        int NativeWindowDragCompletionCount);
}

internal enum FloatingScrollBarThumbState
{
    Normal,
    Hover,
    Drag
}

internal sealed class FloatingScrollBarThumb : Thumb
{
    private static readonly DependencyPropertyKey VisualWidthPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(VisualWidth),
            typeof(double),
            typeof(FloatingScrollBarThumb),
            new FrameworkPropertyMetadata(4d));

    private static readonly DependencyPropertyKey ThumbOpacityPropertyKey =
        DependencyProperty.RegisterReadOnly(
            nameof(ThumbOpacity),
            typeof(double),
            typeof(FloatingScrollBarThumb),
            new FrameworkPropertyMetadata(0.52d));

    public static readonly DependencyProperty VisualWidthProperty =
        VisualWidthPropertyKey.DependencyProperty;

    public static readonly DependencyProperty ThumbOpacityProperty =
        ThumbOpacityPropertyKey.DependencyProperty;

    public double VisualWidth => (double)GetValue(VisualWidthProperty);

    public double ThumbOpacity => (double)GetValue(ThumbOpacityProperty);

    protected override void OnMouseEnter(MouseEventArgs eventArgs)
    {
        base.OnMouseEnter(eventArgs);
        if (!IsDragging)
        {
            ApplyVisualState(FloatingScrollBarThumbState.Hover);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs eventArgs)
    {
        base.OnMouseLeave(eventArgs);
        if (!IsDragging)
        {
            ApplyVisualState(FloatingScrollBarThumbState.Normal);
        }
    }

    protected override void OnDraggingChanged(DependencyPropertyChangedEventArgs eventArgs)
    {
        base.OnDraggingChanged(eventArgs);
        ApplyVisualState(IsDragging
            ? FloatingScrollBarThumbState.Drag
            : IsMouseOver
                ? FloatingScrollBarThumbState.Hover
                : FloatingScrollBarThumbState.Normal);
    }

    internal void ApplyVisualStateForValidation(FloatingScrollBarThumbState state) =>
        ApplyVisualState(state);

    private void ApplyVisualState(FloatingScrollBarThumbState state)
    {
        var (width, opacity) = state switch
        {
            FloatingScrollBarThumbState.Normal => (4d, 0.52d),
            FloatingScrollBarThumbState.Hover => (4d, 0.78d),
            FloatingScrollBarThumbState.Drag => (4d, 0.96d),
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
        SetValue(VisualWidthPropertyKey, width);
        SetValue(ThumbOpacityPropertyKey, opacity);
    }
}

internal sealed record FloatingThemePalette(
    string PanelBrushKey,
    string BackdropBrushKey,
    string BorderBrushKey,
    string HeaderBrushKey,
    string HeaderTextBrushKey,
    string HeaderDangerBrushKey,
    string HeaderHoverBrushKey,
    string HeaderSelectedBrushKey,
    string HeaderSelectedTextBrushKey,
    string SurfaceBrushKey,
    string NoteCardBrushKey,
    string NoteInputBrushKey,
    string NoteInputTextBrushKey,
    string ErrorBrushKey,
    string TextBrushKey,
    string MutedBrushKey,
    string PrimaryCountdownAccentBrushKey,
    string PlushGlowBrushKey,
    double PlushGlowBlurRadius,
    double PlushGlowOpacity,
    double PlushGlowDepth)
{
    internal static FloatingThemePalette Daylight { get; } = new(
        "FloatingDayPanelBrush",
        "FloatingDayBackdropBrush",
        "FloatingDayBorderBrush",
        "FloatingDayHeaderBrush",
        "FloatingDayHeaderTextBrush",
        "FloatingDayHeaderDangerBrush",
        "FloatingDayHeaderHoverBrush",
        "FloatingDayHeaderSelectedBrush",
        "FloatingDayHeaderSelectedTextBrush",
        "FloatingDaySurfaceBrush",
        "FloatingDayNoteCardBrush",
        "FloatingDayNoteInputBrush",
        "FloatingDayNoteInputTextBrush",
        "FloatingDayErrorBrush",
        "FloatingDayTextBrush",
        "FloatingDayMutedBrush",
        "FloatingDayPrimaryCountdownAccentBrush",
        "FloatingDayPlushGlowBrush",
        8,
        0.08,
        0);

}
