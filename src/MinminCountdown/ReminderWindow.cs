using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Data;
using System.Runtime.InteropServices;
using MinminCountdown.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Path = System.Windows.Shapes.Path;

namespace MinminCountdown;

internal sealed class ReminderCenterWindow : Window, IReminderCenterSurface
{
    private const double CollapsedTitleLineHeight = 28;
    private const int CollapsedTitleMaxLines = 2;
    private const double CollapsedTitleMaxHeight = CollapsedTitleLineHeight * CollapsedTitleMaxLines;
    // #373：计划时间右侧预留相对时间徽章列呼吸空间，确保 13 DIP 双原子文本段在 460 DIP 自然同行、400 DIP 将（北京时间）整段换入次行左对齐。
    private const double ScheduleFlowTrailingReserve = 44;
    // #375：纵向滚动视口向右外扩 12 DIP 进入右侧安全带，按滚动条可见性在 12 / 2 DIP 间同步条目宿主右边距。
    private const double OutsetScrollRailMargin = 12;
    private const double OverflowItemsHostRightMargin = 2;
    private readonly StackPanel _itemsHost;
    private readonly ScrollViewer _scroller;
    private readonly ScrollContextHint _scrollContextHint;
    private readonly TextBlock _countText;
    private readonly Button _acknowledgeAll;
    private readonly Button _minimizeToTaskbar;
    private readonly Dictionary<ActiveReminderOccurrenceKey, ReminderCenterEntry> _entries = new();
    private readonly ReminderCenterViewModel _viewModel;
    private readonly ReminderCoast _coast;
    private readonly SilentDecorativeImage _coastHeaderImage;
    private readonly Border _dragHeader;
    private readonly Style _secondaryActionButtonStyle;
    private readonly Style _snoozeButtonStyle;
    private readonly Style _scrollBarStyle;
    private readonly BooleanToVisibilityConverter _visibilityConverter = new();
    private bool _contentRendered;
    private bool _coordinatorCloseRequested;
    private bool _initialFocusAssigned;
    private bool _hasManualWindowPlacement;
    private readonly Window? _placementSource;
    private bool _placementInitialized;
    private int _nativeWindowDragRequestCount;
    private int _nativeWindowDragCompletionCount;
    private int _taskbarFlashRequestCount;

    public ReminderCenterWindow(
        Window? placementSource = null,
        DiagnosticLogger? logger = null,
        IDwmWindowChromeHost? dwmChromeHost = null,
        string? assetRoot = null)
    {
        _placementSource = placementSource;
        _viewModel = new ReminderCenterViewModel();
        _viewModel.AcknowledgeAllRequested += (_, args) =>
            AcknowledgeAllRequested?.Invoke(this, args);
        var resolvedAssetRoot = string.IsNullOrWhiteSpace(assetRoot)
            ? AppContext.BaseDirectory
            : assetRoot;
        _coast = new ReminderCoast(
            resolvedAssetRoot,
            logger ?? (Application.Current as App)?.DiagnosticLogger);
        Title = "提醒中心";
        Width = 460;
        Height = 520;
        MinWidth = 400;
        MinHeight = 360;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        // #215：出现时不激活、不抢焦点、不置顶；显示在任务栏且标题带条目数。
        ShowInTaskbar = true;
        ShowActivated = false;
        Topmost = false;
        // #400：先写入暮色海岸局部色板并早于 DWM 边框监听订阅 PaletteChanged，确保高对比切换时先清/恢复局部键再同步原生边。
        ReminderCoast.ApplyPalette(this);
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        // #324：改为不透明无边框窗口，向 DWM 请求系统圆角、投影与 1 DIP 边框。
        SetResourceReference(BackgroundProperty, "ReminderPageBrush");
        SetResourceReference(Window.FontFamilyProperty, "UiFontFamily");
        SetResourceReference(ApplicationTheme.IsSystemContrastProperty, "SystemContrastEnabled");
        _secondaryActionButtonStyle = CreateGhostButtonStyle(
            "InlineActionEditBrush",
            "OverlayHoverBrush",
            "SecondaryCapsuleHoverBorderBrush",
            "SecondaryCapsulePressedBrush",
            contrastHoverBackgroundKey: "SecondaryCapsuleHoverBrush");
        _snoozeButtonStyle = CreateSnoozeButtonStyle((Style)FindResource("SecondaryButton"));
        _scrollBarStyle = CreateReminderScrollBarStyle((Style)FindResource(typeof(ScrollBar)));
        DwmWindowChrome.ConfigureOpaqueBorderlessChrome(this);
        DataContext = _viewModel;
        AutomationProperties.SetName(this, "提醒中心");

        _coastHeaderImage = new SilentDecorativeImage
        {
            Width = ReminderCoast.SceneWidth,
            Height = ReminderCoast.SceneHeight,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            Focusable = false
        };
        AutomationProperties.SetAutomationId(_coastHeaderImage, "ReminderCenterCoastHeader");
        RefreshCoastHeader();

        var heading = new TextBlock
        {
            Text = "提醒中心",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        heading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        _countText = new TextBlock
        {
            Margin = new Thickness(0),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(_countText, FontNumeralAlignment.Tabular);
        _countText.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        _countText.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        _countText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ReminderCenterViewModel.CountText)));
        _countText.SetBinding(
            AutomationProperties.NameProperty,
            new Binding(nameof(ReminderCenterViewModel.AccessibleCountText)));
        var countBadge = new Border
        {
            Margin = new Thickness(10, 0, 0, 0),
            Padding = new Thickness(9, 2, 9, 2),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _countText
        };
        countBadge.SetResourceReference(Border.BackgroundProperty, "SecondaryCapsuleBrush");
        countBadge.SetResourceReference(Border.BorderBrushProperty, "PeachLineBrush");
        AutomationProperties.SetAutomationId(countBadge, "ReminderCenterCountBadge");
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleRow.Children.Add(heading);
        titleRow.Children.Add(countBadge);
        _acknowledgeAll = UiAccessibility.Name(
            new Button
            {
                Content = CreateIconTextContent(CreateBellIcon("InkBrush"), "全部知道了"),
                MinHeight = 34,
                Padding = new Thickness(11, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Style = (Style)FindResource("SecondaryButton")
            },
            "全部知道了：当前全部提醒");
        AutomationProperties.SetAutomationId(_acknowledgeAll, "ReminderCenterAcknowledgeAll");
        _acknowledgeAll.SetBinding(
            Button.IsEnabledProperty,
            new Binding(nameof(ReminderCenterViewModel.CanAcknowledgeAll)));
        _acknowledgeAll.SetBinding(
            Button.CommandProperty,
            new Binding(nameof(ReminderCenterViewModel.AcknowledgeAllCommand)));
        GuardButtonRepeatActivation(_acknowledgeAll);
        // #215/#400：头部右端「收起」在暮色海岸页头上使用不透明珍珠白次级胶囊以保证清晰对比度，点击将窗口最小化到任务栏；关闭守卫不变。
        var unitSpacing = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        _minimizeToTaskbar = UiAccessibility.Name(
            new Button
            {
                Content = CreateIconTextContent(CreateMinimizeIcon("InkBrush"), "收起"),
                MinWidth = 0,
                MinHeight = 34,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(unitSpacing, 0, 0, 0),
                Style = (Style)FindResource("SecondaryButton")
            },
            "收起提醒中心到任务栏");
        AutomationProperties.SetAutomationId(_minimizeToTaskbar, "ReminderCenterMinimizeToTaskbar");
        _minimizeToTaskbar.Click += (_, _) => WindowState = WindowState.Minimized;
        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerActions.Children.Add(_acknowledgeAll);
        headerActions.Children.Add(_minimizeToTaskbar);
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition());
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(headerActions, 1);
        headerGrid.Children.Add(titleRow);
        headerGrid.Children.Add(headerActions);
        _dragHeader = new Border
        {
            Child = headerGrid,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            Margin = new Thickness(0, 0, 0, 14),
            Padding = new Thickness(0, 4, 0, 4)
        };
        AutomationProperties.SetAutomationId(_dragHeader, "ReminderCenterDragHeader");
        _dragHeader.MouseLeftButtonDown += OnHeaderMouseLeftButtonDown;

        _itemsHost = new StackPanel
        {
            Margin = new Thickness(0, 0, OutsetScrollRailMargin, 0)
        };
        _itemsHost.Resources[typeof(ScrollBar)] = (Style)FindResource(typeof(ScrollBar));
        _scroller = new ScrollViewer
        {
            Content = _itemsHost,
            Margin = new Thickness(0, 0, -OutsetScrollRailMargin, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CanContentScroll = false
        };
        _scroller.Resources[typeof(ScrollBar)] = _scrollBarStyle;
        AutomationProperties.SetName(_scroller, "提醒条目列表");
        _scroller.SetResourceReference(FocusVisualStyleProperty, "MainKeyboardFocusVisual");
        _scroller.ScrollChanged += OnScrollerViewportOrVisibilityChanged;
        _scroller.SizeChanged += OnScrollerViewportOrVisibilityChanged;
        _scroller.LayoutUpdated += OnScrollerLayoutUpdated;
        _scrollContextHint = new ScrollContextHint(_scroller, presenter => ScrollContextHint.RowSpan(presenter, _itemsHost));

        var layout = new Grid { Margin = new Thickness(14) };
        layout.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        AutomationProperties.SetAutomationId(layout, "ReminderCenterContentRoot");
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_scroller, 1);
        layout.Children.Add(_dragHeader);
        layout.Children.Add(_scroller);

        var shellHost = new Grid();
        shellHost.Children.Add(_coastHeaderImage);
        shellHost.Children.Add(layout);

        var surface = new Border
        {
            Child = shellHost
        };
        surface.SetResourceReference(Border.BackgroundProperty, "ReminderPageBrush");
        // #324：由 DWM 承担系统圆角/投影与 1 DIP 边框；不支持时自动回退为直角并由内容边界承担 1 DIP 边框。
        DwmWindowChrome.AttachSecondaryWindow(
            this,
            surface,
            "PeachLineColor",
            "PeachLineBrush",
            DwmWindowChrome.ReminderCenterEvents,
            logger,
            dwmChromeHost);
        Content = surface;

        ContentRendered += (_, _) =>
        {
            _contentRendered = true;
            foreach (var entry in _entries.Values)
            {
                ScheduleRenderedProbe(entry);
            }
        };
        Closing += (_, args) =>
        {
            if (_entries.Count > 0 && !_coordinatorCloseRequested)
            {
                args.Cancel = true;
            }
        };
        // #150：有条目时 Esc 不关闭提醒中心，只把焦点移到首条目的「知道了」；
        // 「知道了」被失败态禁用时落到始终可用的「打开来源」。
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || _entries.Count == 0)
            {
                return;
            }

            args.Handled = true;
            FocusEscapeTarget();
        };
        Loaded += (_, _) =>
        {
            RefreshCoastHeader();
            ApplyAutomaticPlacementIfNeeded();
        };
        WindowWorkAreaGeometry.TrackChanges(this, ApplyAutomaticPlacementIfNeeded,
            () => _hasManualWindowPlacement = true);
        // #215：初始焦点只在用户真正激活窗口后落下，出现时不得抢焦点。
        Activated += (_, _) => EnsureInitialFocus();
        DpiChanged += (_, _) =>
        {
            RefreshCoastHeader();
            foreach (var entry in _entries.Values)
            {
                entry.RefreshTitleOverflow();
            }
        };
        Closed += (_, _) =>
        {
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _scroller.LayoutUpdated -= OnScrollerLayoutUpdated;
            _scroller.ScrollChanged -= OnScrollerViewportOrVisibilityChanged;
            _scroller.SizeChanged -= OnScrollerViewportOrVisibilityChanged;
            _scrollContextHint.Dispose();
            foreach (var entry in _entries.Values)
            {
                if (entry.SnoozeMenu.IsOpen)
                {
                    PopupMotionBehavior.CloseContextMenu(entry.SnoozeMenu, immediate: true);
                }
            }
        };
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        ReminderCoast.ApplyPalette(this);
        RefreshCoastHeader();
    }

    private void RefreshCoastHeader()
    {
        if (ApplicationTheme.HighContrastEnabled)
        {
            _coastHeaderImage.Visibility = Visibility.Collapsed;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scene = _coast.ForDpi(scale);
        _coastHeaderImage.Source = scene;
        _coastHeaderImage.Visibility = scene is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnScrollerViewportOrVisibilityChanged(object sender, RoutedEventArgs args) =>
        SyncItemsHostMargin();

    private void OnScrollerLayoutUpdated(object? sender, EventArgs args) =>
        SyncItemsHostMargin();

    private void SyncItemsHostMargin()
    {
        var targetRight = _scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible
            ? OverflowItemsHostRightMargin
            : OutsetScrollRailMargin;
        var current = _itemsHost.Margin;
        if (Math.Abs(current.Right - targetRight) > 0.01 ||
            Math.Abs(current.Left) > 0.01 ||
            Math.Abs(current.Top) > 0.01 ||
            Math.Abs(current.Bottom) > 0.01)
        {
            _itemsHost.Margin = new Thickness(0, 0, targetRight, 0);
        }
    }

    internal bool HasManualWindowPlacement => _hasManualWindowPlacement;

    internal int NativeWindowDragRequestCount => _nativeWindowDragRequestCount;

    internal int NativeWindowDragCompletionCount => _nativeWindowDragCompletionCount;

    internal Border DragHeader => _dragHeader;

    internal SilentDecorativeImage CoastHeaderImage => _coastHeaderImage;

    internal void ReapplyPlacement() => ApplyAutomaticPlacementIfNeeded();

    private void ApplyAutomaticPlacementIfNeeded()
    {
        var monitor = MonitorWorkAreaResolver.ResolveForWindow(
            !_placementInitialized && _placementSource is { } source ? source : this);
        // 首次物理迁移可能同步改变 HWND DPI；用更新后的窗口 DPI 再对齐一次。
        for (var pass = 0; pass < 2; pass++)
        {
            var workArea = MonitorWorkAreaResolver.ConvertWorkAreaToWindowDpi(monitor, this);
            if (!_hasManualWindowPlacement)
            {
                Left = workArea.Right - ActualWidth - 18;
                Top = workArea.Top + 18;
            }
            WindowWorkAreaGeometry.Fit(this, workArea, 18);
        }
        _placementInitialized = MonitorWorkAreaResolver.ResolveForWindow(this) == monitor;
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        SecondaryWindowChrome.DragFromHeader(
            this,
            eventArgs,
            _dragHeader,
            () => _hasManualWindowPlacement = true,
            ref _nativeWindowDragRequestCount,
            ref _nativeWindowDragCompletionCount);
    }

    public event EventHandler<ReminderCenterEntryEventArgs>? EntryRendered;

    public event EventHandler<ReminderCenterEntryEventArgs>? AcknowledgeRequested;

    public event EventHandler<EventArgs>? AcknowledgeAllRequested;

    public event EventHandler<ReminderCenterSnoozeEventArgs>? SnoozeRequested;

    public event EventHandler<ReminderCenterEntryEventArgs>? CompleteRequested;

    public event EventHandler<ReminderCenterEntryEventArgs>? OpenSourceRequested;

    public event EventHandler<ReminderCenterEntryEventArgs>? RetryRequested;

    internal bool PersistenceFailureVisible =>
        _entries.Values.Any(entry => entry.ViewModel.IsFailureVisible);

    internal int EntryCount => _entries.Count;

    internal int RenderedEntryCount => _entries.Values.Count(entry => entry.RenderedRaised);

    internal IReadOnlyList<ActiveReminderOccurrenceKey> OrderedKeys =>
        _itemsHost.Children
            .OfType<FrameworkElement>()
            .Select(element => (ActiveReminderOccurrenceKey)element.Tag)
            .ToArray();

    internal bool IsFailureVisible(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) &&
        entry.ViewModel.IsFailureVisible;

    internal bool IsAcknowledgeEnabled(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) && entry.ViewModel.IsAcknowledgeEnabled;

    internal bool IsSnoozeEnabled(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) && entry.ViewModel.IsSnoozeEnabled;

    internal bool IsCompleteEnabled(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) && entry.ViewModel.IsCompleteEnabled;

    internal bool IsOpenSourceEnabled(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) && entry.OpenSource.IsEnabled;

    internal bool IsRetryEnabled(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) && entry.ViewModel.IsFailureVisible;

    internal bool IsCustomSnoozeErrorVisible(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry) &&
        entry.ViewModel.IsCustomErrorVisible;

    internal bool IsAcknowledgeAllEnabled => _viewModel.CanAcknowledgeAll;

    public void AddEntry(ReminderCenterItem item)
    {
        if (_entries.ContainsKey(item.Key))
        {
            return;
        }

        var viewModel = new ReminderCenterEntryViewModel(item);
        viewModel.AcknowledgeRequested += OnViewModelAcknowledgeRequested;
        viewModel.SnoozeRequested += OnViewModelSnoozeRequested;
        viewModel.CompleteRequested += OnViewModelCompleteRequested;
        viewModel.OpenSourceRequested += OnViewModelOpenSourceRequested;
        viewModel.RetryRequested += OnViewModelRetryRequested;

        var isCountdown = item.Source.Kind == ReminderSourceKind.Countdown;
        var sourceLabel = isCountdown ? "倒计时" : "便签";
        var sourceIcon = new Border
        {
            Width = 40,
            Height = 40,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = isCountdown
                ? CreateClockIcon("PinkAccentStrongBrush", 17)
                : CreateNoteIcon("InkBrush")
        };
        sourceIcon.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
        if (isCountdown)
        {
            sourceIcon.BorderThickness = new Thickness(1);
            sourceIcon.SetResourceReference(Border.BackgroundProperty, "PinkTintSoftBrush");
            sourceIcon.SetResourceReference(Border.BorderBrushProperty, "PinkAccentStrongBrush");
        }
        else
        {
            sourceIcon.BorderThickness = new Thickness(1);
            sourceIcon.SetResourceReference(Border.BackgroundProperty, "SourceNoteIconBrush");
            sourceIcon.SetResourceReference(Border.BorderBrushProperty, "NoteLineBrush");
        }
        AutomationProperties.SetAutomationId(sourceIcon, "ReminderEntrySourceIcon");
        // #150：来源图标是纯装饰，不携带可访问名（不作为独立控件朗读）；
        // 来源名称由整行可访问名与行内「便签 / 倒计时」标签承担。
        var source = new TextBlock
        {
            Text = sourceLabel,
            FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };
        source.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        source.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        var relativeTimeContent = CreateIconTextContent(CreateClockIcon("WarningAccentBrush", 13), string.Empty, 5);
        ((TextBlock)relativeTimeContent.Children[1]).SetBinding(
            TextBlock.TextProperty, new Binding(nameof(ReminderCenterEntryViewModel.RelativeTimeText)));
        var pendingBadge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2, 8, 2),
            Child = relativeTimeContent
        };
        pendingBadge.SetResourceReference(Border.BackgroundProperty, "WarningTintBrush");
        pendingBadge.SetResourceReference(TextElement.ForegroundProperty, "WarningAccentBrush");
        pendingBadge.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowMinorFontSize");
        AutomationProperties.SetAutomationId(pendingBadge, "ReminderEntryPendingBadge");
        pendingBadge.SetBinding(AutomationProperties.NameProperty,
            new Binding(nameof(ReminderCenterEntryViewModel.RelativeTimeText)));
        var sourceRow = new Grid();
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition());
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(pendingBadge, 1);
        sourceRow.Children.Add(source);
        sourceRow.Children.Add(pendingBadge);
        var body = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 5, 0, 0),
            LineHeight = CollapsedTitleLineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = CollapsedTitleMaxHeight,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        body.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowSectionFontSize");
        body.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        ColorEmojiText.SetText(body, item.Source.DisplayText);
        // #321：超过两行的标题以两行省略号收起，并仅在真实溢出时挂载可键盘到达的展开/收起按钮。
        var titleDisclosure = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
            MinWidth = 0,
            MinHeight = 30,
            Padding = new Thickness(10, 0, 10, 0),
            Style = (Style)FindResource("SecondaryButton")
        };
        titleDisclosure.SetResourceReference(Control.FontSizeProperty, "SecondaryWindowMinorFontSize");
        AutomationProperties.SetAutomationId(titleDisclosure, "ReminderEntryTitleDisclosure");
        BindEntry(
            titleDisclosure,
            ContentControl.ContentProperty,
            nameof(ReminderCenterEntryViewModel.TitleDisclosureText),
            viewModel);
        BindEntry(
            titleDisclosure,
            AutomationProperties.NameProperty,
            nameof(ReminderCenterEntryViewModel.TitleDisclosureAccessibleName),
            viewModel);
        BindEntry(
            titleDisclosure,
            AutomationProperties.HelpTextProperty,
            nameof(ReminderCenterEntryViewModel.TitleDisclosureStateText),
            viewModel);
        BindEntry(
            titleDisclosure,
            ButtonBase.CommandProperty,
            nameof(ReminderCenterEntryViewModel.ToggleTitleExpandedCommand),
            viewModel);
        var titleDisclosureSlot = new Border();
        void ApplyTitlePresentation()
        {
            var clamped = viewModel.IsTitleOverflowing && !viewModel.IsTitleExpanded;
            body.MaxHeight = clamped ? CollapsedTitleMaxHeight : double.PositiveInfinity;
            body.TextTrimming = clamped ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            if (viewModel.IsTitleOverflowing)
            {
                if (!ReferenceEquals(titleDisclosureSlot.Child, titleDisclosure))
                {
                    titleDisclosureSlot.Child = titleDisclosure;
                }
            }
            else if (titleDisclosureSlot.Child is not null)
            {
                titleDisclosureSlot.Child = null;
            }
        }

        var lastMeasuredTitleWidth = -1d;
        void RefreshTitleOverflow(bool force)
        {
            var width = body.ActualWidth;
            if (width <= 0)
            {
                return;
            }

            if (!force && Math.Abs(width - lastMeasuredTitleWidth) <= 0.5)
            {
                return;
            }

            lastMeasuredTitleWidth = width;
            var overflows = MeasureUnwrappedTitleHeight(body, width) > CollapsedTitleMaxHeight + 0.5;
            viewModel.SetTitleOverflowing(overflows);
            ApplyTitlePresentation();
        }

        PropertyChangedEventHandler titlePropertyChanged = (_, args) =>
        {
            if (args.PropertyName is nameof(ReminderCenterEntryViewModel.IsTitleExpanded) or
                nameof(ReminderCenterEntryViewModel.IsTitleOverflowing))
            {
                ApplyTitlePresentation();
            }
        };
        viewModel.PropertyChanged += titlePropertyChanged;
        body.Loaded += (_, _) => RefreshTitleOverflow(force: true);
        body.SizeChanged += (_, args) =>
        {
            if (args.WidthChanged || lastMeasuredTitleWidth <= 0)
            {
                RefreshTitleOverflow(force: false);
            }
        };
        // #367/#373：移除前导重复时钟图标，原计划时刻与（北京时间）直接挂载于内容左轴，统一消费 13 DIP 与 MutedBrush。
        var scheduledMoment = new TextBlock
        {
            Text = $"计划：{DateDisplay.FullMoment(item.Key.ScheduledUtc)}",
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        Typography.SetNumeralAlignment(scheduledMoment, FontNumeralAlignment.Tabular);
        scheduledMoment.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        scheduledMoment.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        AutomationProperties.SetAutomationId(scheduledMoment, "ReminderEntryScheduledMoment");
        var scheduledTimeZone = new TextBlock
        {
            Text = "（北京时间）",
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        scheduledTimeZone.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        scheduledTimeZone.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        AutomationProperties.SetAutomationId(scheduledTimeZone, "ReminderEntryScheduledTimeZone");
        var scheduleFlow = new WrapPanel
        {
            Margin = new Thickness(0, 5, ScheduleFlowTrailingReserve, 0)
        };
        AutomationProperties.SetAutomationId(scheduleFlow, "ReminderEntryScheduleFlow");
        scheduleFlow.Children.Add(scheduledMoment);
        scheduleFlow.Children.Add(scheduledTimeZone);
        var unitSpacing = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        var blockGap = SpacingTokens.Resolve(this, SpacingTokens.BlockGap);
        var cardPadding = SpacingTokens.Resolve(this, SpacingTokens.CardPadding);
        var error = new TextBlock
        {
            Margin = new Thickness(0, unitSpacing, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold
        };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        AutomationProperties.SetAutomationId(error, "ReminderEntryDeliveryError");
        UiAccessibility.BindAnnouncedText(
            error,
            viewModel,
            nameof(ReminderCenterEntryViewModel.ErrorMessage),
            () => viewModel.ErrorMessage);
        BindEntry(
            error,
            TextBlock.VisibilityProperty,
            nameof(ReminderCenterEntryViewModel.IsFailureVisible),
            viewModel,
            _visibilityConverter);
        var retryButton = UiAccessibility.Name(
            new Button
            {
                Content = "立即重试",
                MinWidth = 0,
                MinHeight = 30,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource("SecondaryButton")
            },
            $"重试：{item.Source.DisplayText}");
        retryButton.SetResourceReference(Control.FontSizeProperty, "SecondaryWindowMinorFontSize");
        AutomationProperties.SetAutomationId(retryButton, "ReminderEntryRetryButton");
        BindEntry(
            retryButton,
            ButtonBase.CommandProperty,
            nameof(ReminderCenterEntryViewModel.RetryCommand),
            viewModel);
        GuardButtonRepeatActivation(retryButton);
        var retryHint = new TextBlock
        {
            Margin = new Thickness(unitSpacing, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        retryHint.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        retryHint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        AutomationProperties.SetAutomationId(retryHint, "ReminderEntryRetryScheduleHint");
        BindEntry(
            retryHint,
            TextBlock.TextProperty,
            nameof(ReminderCenterEntryViewModel.RetryHintText),
            viewModel);
        BindEntry(
            retryHint,
            UIElement.VisibilityProperty,
            nameof(ReminderCenterEntryViewModel.HasRetryHint),
            viewModel,
            _visibilityConverter);
        var failureActionRow = new WrapPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(failureActionRow, "ReminderEntryFailureActions");
        failureActionRow.Children.Add(retryButton);
        failureActionRow.Children.Add(retryHint);
        var retrySlot = new Border();
        var divider = new Border
        {
            Height = 1,
            Margin = new Thickness(0, blockGap, 0, 0)
        };
        divider.SetResourceReference(Border.BackgroundProperty, "WhisperBorderBrush");

        var acknowledge = UiAccessibility.Name(
            new Button
            {
                Content = CreateIconTextContent(CreateCheckCircleIcon("MainActionTextBrush"), "知道了"),
                MinWidth = 84,
                MinHeight = 34,
                Margin = new Thickness(0, 0, unitSpacing, 0),
                Padding = new Thickness(10, 0, 10, 0),
                Style = (Style)FindResource("PrimaryButton")
            },
            $"知道了：{item.Source.DisplayText}");
        BindEntry(
            acknowledge,
            Button.IsEnabledProperty,
            nameof(ReminderCenterEntryViewModel.IsAcknowledgeEnabled),
            viewModel);
        BindEntry(
            acknowledge,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.AcknowledgeCommand),
            viewModel);
        GuardButtonRepeatActivation(acknowledge);
        // #320/#372/#374：时长选择与「稍后提醒」合并为 34 DIP 紧凑单一菜单按钮，常态绑定 CardAltBrush 清透浅暖瓷与柔和陶土边，
        // 悬停与按压继续复用共享次级胶囊平滑过渡；预设档位一次选择即稍后，自定义输入在首次选择「自定义」时才懒创建。
        var snooze = UiAccessibility.Name(
            new Button
            {
                Content = CreateMenuButtonContent(CreateBellIcon("InkBrush"), "稍后提醒"),
                MinWidth = 108,
                MinHeight = 34,
                Padding = new Thickness(10, 0, 10, 0),
                Style = _snoozeButtonStyle
            },
            $"稍后提醒：{item.Source.DisplayText}");
        AutomationProperties.SetAutomationId(snooze, "ReminderEntrySnoozeButton");
        BindEntry(
            snooze,
            Button.IsEnabledProperty,
            nameof(ReminderCenterEntryViewModel.IsSnoozeEnabled),
            viewModel);
        var customSnoozeSlot = new Border();
        // #374：第二行延伸动作层统一降噪为 30 DIP 轻量幽灵图标文字按钮（常态透明零外框、InlineActionEditBrush 图文）。
        var complete = UiAccessibility.Name(
            new Button
            {
                Content = CreateIconTextContent(CreateCheckCircleIcon(strokeKey: null, size: 14), "完成便签"),
                MinWidth = 0,
                MinHeight = 30,
                Padding = new Thickness(8, 0, 8, 0),
                Style = _secondaryActionButtonStyle
            },
            $"完成便签：{item.Source.DisplayText}");
        BindEntry(
            complete,
            Button.IsEnabledProperty,
            nameof(ReminderCenterEntryViewModel.IsCompleteEnabled),
            viewModel);
        BindEntry(
            complete,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.CompleteCommand),
            viewModel);
        GuardButtonRepeatActivation(complete);
        var openSource = UiAccessibility.Name(
            new Button
            {
                Content = CreateIconTextContent(CreateExternalLinkIcon(), "打开来源"),
                MinWidth = 0,
                MinHeight = 30,
                Padding = new Thickness(8, 0, 8, 0),
                Style = _secondaryActionButtonStyle
            },
            $"打开{(isCountdown ? "倒计时" : "便签")}来源：{item.Source.DisplayText}");
        var primaryActions = new WrapPanel
        {
            Margin = new Thickness(0, 8, 0, 0)
        };
        AutomationProperties.SetAutomationId(primaryActions, "ReminderEntryActionsPrimaryRow");
        primaryActions.Children.Add(acknowledge);
        primaryActions.Children.Add(snooze);
        var secondaryActions = new WrapPanel
        {
            Margin = new Thickness(0, unitSpacing, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(secondaryActions, "ReminderEntryActionsSecondaryRow");
        if (item.CanComplete)
        {
            complete.Margin = new Thickness(0, 0, unitSpacing, 0);
            secondaryActions.Children.Add(complete);
        }
        secondaryActions.Children.Add(openSource);

        var content = new StackPanel();
        Grid.SetColumn(content, 1);
        content.Children.Add(sourceRow);
        content.Children.Add(body);
        content.Children.Add(titleDisclosureSlot);
        content.Children.Add(scheduleFlow);
        content.Children.Add(error);
        content.Children.Add(retrySlot);
        content.Children.Add(divider);
        content.Children.Add(primaryActions);
        content.Children.Add(secondaryActions);
        content.Children.Add(customSnoozeSlot);
        var cardGrid = new Grid();
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition());
        cardGrid.Children.Add(sourceIcon);
        cardGrid.Children.Add(content);
        var row = new Border
        {
            Tag = item.Key,
            Child = cardGrid,
            Padding = new Thickness(cardPadding),
            Margin = new Thickness(0, 0, 0, unitSpacing),
            BorderThickness = new Thickness(1),
            DataContext = viewModel
        };
        row.SetResourceReference(Border.CornerRadiusProperty, "RadiusOverlay");
        row.SetResourceReference(Border.BackgroundProperty, "ReminderCardBrush");
        row.SetResourceReference(Border.BorderBrushProperty, "WhisperBorderBrush");
        UiAccessibility.Name(
            row,
            $"{(item.Source.Kind == ReminderSourceKind.Countdown ? "倒计时" : "便签")}提醒：{item.Source.DisplayText}；计划 {DateDisplay.FullMoment(item.Key.ScheduledUtc)} 北京时间");

        ReminderCenterEntry? entry = null;
        var snoozeMenu = CreateSnoozeContextMenu(item, viewModel, snooze, () => entry);
        snooze.ContextMenu = snoozeMenu;

        PropertyChangedEventHandler customSnoozePropertyChanged = (_, args) =>
        {
            if (entry is null)
            {
                return;
            }

            if (args.PropertyName == nameof(ReminderCenterEntryViewModel.IsCustomSnoozeVisible))
            {
                ApplyCustomSnoozePresentation(entry);
            }
            else if (args.PropertyName == nameof(ReminderCenterEntryViewModel.IsSnoozeEnabled) &&
                     !viewModel.IsSnoozeEnabled &&
                     entry.SnoozeMenu.IsOpen)
            {
                PopupMotionBehavior.CloseContextMenu(entry.SnoozeMenu, immediate: true);
            }
        };
        EventHandler customSnoozeErrorFocusRequested = (_, _) =>
        {
            if (entry is not null)
            {
                FocusFirstInvalidCustomSnoozeField(entry);
            }
        };
        EventHandler customSnoozeCancelled = (_, _) =>
        {
            if (entry is not null)
            {
                RestoreFocusToSnoozeButton(entry);
            }
        };
        void ApplyFailurePresentation()
        {
            if (viewModel.IsFailureVisible)
            {
                if (!ReferenceEquals(retrySlot.Child, failureActionRow))
                {
                    retrySlot.Child = failureActionRow;
                }
            }
            else if (retrySlot.Child is not null)
            {
                var restoreFocusToAcknowledge =
                    retryButton.IsKeyboardFocusWithin &&
                    viewModel.IsAcknowledgeEnabled &&
                    acknowledge.IsVisible &&
                    IsVisible;
                retrySlot.Child = null;
                if (restoreFocusToAcknowledge)
                {
                    acknowledge.Focus();
                    if (IsActive || IsKeyboardFocusWithin)
                    {
                        Keyboard.Focus(acknowledge);
                    }
                }
            }
        }

        PropertyChangedEventHandler failurePropertyChanged = (_, args) =>
        {
            if (args.PropertyName == nameof(ReminderCenterEntryViewModel.IsFailureVisible))
            {
                ApplyFailurePresentation();
            }
        };
        viewModel.PropertyChanged += failurePropertyChanged;
        viewModel.PropertyChanged += customSnoozePropertyChanged;
        viewModel.CustomSnoozeValidationErrorFocusRequested += customSnoozeErrorFocusRequested;
        viewModel.CustomSnoozeCancelled += customSnoozeCancelled;

        entry = new ReminderCenterEntry(
            item,
            viewModel,
            row,
            acknowledge,
            snooze,
            snoozeMenu,
            complete,
            customSnoozeSlot,
            openSource,
            error,
            titlePropertyChanged,
            failurePropertyChanged,
            customSnoozePropertyChanged,
            customSnoozeErrorFocusRequested,
            customSnoozeCancelled,
            () => RefreshTitleOverflow(force: true));
        BindEntry(
            openSource,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.OpenSourceCommand),
            viewModel);
        row.Loaded += (_, _) => ScheduleRenderedProbe(entry);
        _entries.Add(item.Key, entry);
        _viewModel.Add(viewModel);

        var insertionIndex = _itemsHost.Children
            .OfType<Border>()
            .Select((candidate, index) => (candidate, index))
            .FirstOrDefault(pair =>
                CompareItems(item, _entries[(ActiveReminderOccurrenceKey)pair.candidate.Tag].Item) < 0)
            .index;
        if (insertionIndex == 0 && _itemsHost.Children.Count > 0 &&
            CompareItems(
                item,
                _entries[(ActiveReminderOccurrenceKey)((Border)_itemsHost.Children[0]).Tag].Item) >= 0)
        {
            insertionIndex = _itemsHost.Children.Count;
        }

        _itemsHost.Children.Insert(insertionIndex, row);
        UpdateTitle();
        if (_contentRendered)
        {
            ScheduleRenderedProbe(entry);
        }
    }

    public void RemoveEntry(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.Remove(key, out var entry))
        {
            return;
        }

        var removedIndex = _itemsHost.Children.IndexOf(entry.Row);
        var logicalFocused = FocusManager.GetFocusedElement(this) as DependencyObject;
        var shouldTransferFocus =
            IsVisible &&
            (entry.Row.IsKeyboardFocusWithin ||
             IsActive ||
             (IsKeyboardFocusWithin && logicalFocused is not null && entry.Row.IsAncestorOf(logicalFocused)));

        if (entry.SnoozeMenu.IsOpen)
        {
            PopupMotionBehavior.CloseContextMenu(entry.SnoozeMenu, immediate: true);
        }
        entry.ViewModel.AcknowledgeRequested -= OnViewModelAcknowledgeRequested;
        entry.ViewModel.SnoozeRequested -= OnViewModelSnoozeRequested;
        entry.ViewModel.CompleteRequested -= OnViewModelCompleteRequested;
        entry.ViewModel.OpenSourceRequested -= OnViewModelOpenSourceRequested;
        entry.ViewModel.RetryRequested -= OnViewModelRetryRequested;
        entry.ViewModel.PropertyChanged -= entry.TitlePropertyChanged;
        entry.ViewModel.PropertyChanged -= entry.FailurePropertyChanged;
        entry.ViewModel.PropertyChanged -= entry.CustomSnoozePropertyChanged;
        entry.ViewModel.CustomSnoozeValidationErrorFocusRequested -= entry.CustomSnoozeErrorFocusRequested;
        entry.ViewModel.CustomSnoozeCancelled -= entry.CustomSnoozeCancelled;
        entry.ViewModel.MarkRemoved();
        _viewModel.Remove(key);
        _itemsHost.Children.Remove(entry.Row);
        UpdateTitle();
        if (shouldTransferFocus && _itemsHost.Children.Count > 0)
        {
            FocusRemainingEntry(Math.Max(0, removedIndex));
        }
    }

    public void ConfirmCompleteNote(
        ActiveReminderOccurrenceKey key,
        string noteText,
        Func<bool> commitCompletion)
    {
        ArgumentNullException.ThrowIfNull(commitCompletion);

        var hadFocusInCenter = IsActive || IsKeyboardFocusWithin;
        // #155/#403：「完成便签」先确认再提交——用户主动点击时以取消为安全默认；
        // 取消后焦点安全回落至发起项；确认后由协调器复核来源有效性防止模态期竞态；
        // 写盘失败后的自动/手动重试路径直接走 CompleteNote，不重复弹窗。
        // 「全部知道了」继续是批量「知道了」，不经过本入口。
        if (new ConfirmationDialog(
                this,
                "完成便签",
                ConfirmationCopy.Complete(noteText),
                confirmText: "确认完成",
                confirmStyleKey: "SecondaryButton").ShowDialog() != true)
        {
            if (IsVisible && _entries.ContainsKey(key))
            {
                RestoreFocusToCompleteButton(key);
            }

            return;
        }

        var preferredFocusIndex = GetEntryIndex(key);
        if (commitCompletion() &&
            _entries.Count > 0 &&
            IsVisible &&
            (hadFocusInCenter || IsActive || IsKeyboardFocusWithin))
        {
            FocusRemainingEntry(preferredFocusIndex, forceKeyboardFocus: hadFocusInCenter);
        }
    }

    private int GetEntryIndex(ActiveReminderOccurrenceKey key) =>
        _entries.TryGetValue(key, out var entry)
            ? Math.Max(0, _itemsHost.Children.IndexOf(entry.Row))
            : 0;

    private void RestoreFocusToCompleteButton(ActiveReminderOccurrenceKey key)
    {
        if (!IsVisible ||
            !_entries.TryGetValue(key, out var entry) ||
            !entry.Complete.IsVisible ||
            !entry.Complete.IsEnabled)
        {
            return;
        }

        entry.Row.BringIntoView();
        FocusManager.SetFocusedElement(this, entry.Complete);
        entry.Complete.Focus();
        Keyboard.Focus(entry.Complete);
    }

    private void FocusRemainingEntry(int preferredIndex = 0, bool forceKeyboardFocus = false)
    {
        if (!IsVisible || _itemsHost.Children.Count == 0)
        {
            return;
        }

        var clampedIndex = Math.Clamp(preferredIndex, 0, _itemsHost.Children.Count - 1);
        if (_itemsHost.Children[clampedIndex] is not Border nextRow ||
            nextRow.Tag is not ActiveReminderOccurrenceKey nextKey ||
            !_entries.TryGetValue(nextKey, out var nextEntry))
        {
            return;
        }

        var target = nextEntry.ViewModel.IsAcknowledgeEnabled && nextEntry.Acknowledge.IsEnabled
            ? nextEntry.Acknowledge
            : nextEntry.OpenSource;
        if (!target.IsVisible || !target.IsEnabled)
        {
            return;
        }

        nextRow.BringIntoView();
        FocusManager.SetFocusedElement(this, target);
        target.Focus();
        if (forceKeyboardFocus || IsActive || IsKeyboardFocusWithin)
        {
            Keyboard.Focus(target);
        }
    }

    public void UpdateTime(DateTimeOffset nowUtc) => _viewModel.UpdateTime(nowUtc);

    private void UpdateTitle()
    {
        Title = _entries.Count == 0
            ? "提醒中心"
            : $"提醒中心（{_entries.Count} 条）";
    }

    public void SetDeliveryReady(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return;
        }

        entry.ViewModel.SetDeliveryReady();
        EnsureInitialFocus();
    }

    public void ShowPersistenceFailure(
        ActiveReminderOccurrenceKey key,
        ReminderPersistenceFailureKind kind,
        TimeSpan? retryDelay = null)
    {
        switch (kind)
        {
            case ReminderPersistenceFailureKind.Delivery:
                ShowDeliveryFailure(key, retryDelay);
                break;
            case ReminderPersistenceFailureKind.Acknowledgement:
                ShowAcknowledgementFailure(key, retryDelay);
                break;
            case ReminderPersistenceFailureKind.Snooze:
                ShowSnoozeFailure(key, retryDelay);
                break;
            case ReminderPersistenceFailureKind.Completion:
                ShowCompletionFailure(key, retryDelay);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的提醒持久化失败类型。");
        }
    }

    internal void ShowDeliveryFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            entry.ViewModel.ShowFailure("送达状态保存失败，正在自动重试。打开来源仍然可用。", retryDelay);
        }
    }

    internal void ShowAcknowledgementFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            entry.ViewModel.ShowFailure("“知道了”状态保存失败，正在自动重试。条目仍保留在提醒中心。", retryDelay);
        }
    }

    internal void ShowSnoozeFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            entry.ViewModel.ShowFailure("稍后提醒状态保存失败，正在自动重试。条目仍保留在提醒中心。", retryDelay);
        }
    }

    internal void ShowCompletionFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            entry.ViewModel.ShowFailure("完成便签状态保存失败，正在自动重试。便签与提醒条目均保持不变。", retryDelay);
        }
    }

    public void ShowCustomSnoozeError(ActiveReminderOccurrenceKey key, string message)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            entry.ViewModel.ShowCustomSnoozeError(message, focusFirstInvalid: true);
        }
    }

    internal bool RequestFirstAcknowledgement()
    {
        var entry = _itemsHost.Children
            .OfType<Border>()
            .Select(row => _entries[(ActiveReminderOccurrenceKey)row.Tag])
            .FirstOrDefault(candidate => candidate.ViewModel.IsAcknowledgeEnabled);
        if (entry is null)
        {
            return false;
        }

        entry.ViewModel.AcknowledgeCommand.Execute(null);
        return true;
    }

    internal bool RequestAcknowledgeAll()
    {
        if (!_viewModel.CanAcknowledgeAll)
        {
            return false;
        }

        _viewModel.AcknowledgeAllCommand.Execute(null);
        return true;
    }

    internal bool RequestAcknowledgement(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.TryGetValue(key, out var entry) || !entry.ViewModel.IsAcknowledgeEnabled)
        {
            return false;
        }

        entry.ViewModel.AcknowledgeCommand.Execute(null);
        return true;
    }

    internal bool RequestSnooze(
        ActiveReminderOccurrenceKey key,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing = null)
    {
        if (!_entries.TryGetValue(key, out var entry) || !entry.ViewModel.IsSnoozeEnabled)
        {
            return false;
        }

        if (option == ReminderSnoozeOption.Custom)
        {
            entry.ViewModel.BeginCustomSnooze();
            if (customBeijing is { } custom)
            {
                var beijing = ChinaStandardTime.ToBeijingTime(custom);
                entry.ViewModel.CustomDate = beijing.Date;
                entry.ViewModel.CustomTime = new TimeSpan(beijing.Hour, beijing.Minute, 0);
                entry.ViewModel.HasInvalidCustomTimeInput = false;
            }

            entry.ViewModel.ConfirmCustomSnoozeCommand.Execute(null);
            return true;
        }

        entry.ViewModel.SelectSnoozePresetCommand.Execute(option);
        return true;
    }

    internal bool RequestComplete(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.TryGetValue(key, out var entry) || !entry.ViewModel.IsCompleteEnabled)
        {
            return false;
        }

        entry.ViewModel.CompleteCommand.Execute(null);
        return true;
    }

    internal bool RequestOpenSource(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return false;
        }

        entry.ViewModel.OpenSourceCommand.Execute(null);
        return true;
    }

    internal bool RequestRetry(ActiveReminderOccurrenceKey key)
    {
        if (!_entries.TryGetValue(key, out var entry) || !entry.ViewModel.RetryCommand.CanExecute(null))
        {
            return false;
        }

        entry.ViewModel.RetryCommand.Execute(null);
        return true;
    }

    public void CloseWhenEmpty()
    {
        if (_entries.Count != 0)
        {
            throw new InvalidOperationException("提醒中心仍有条目时不能自动关闭。");
        }

        ForceClose();
    }

    public void ForceClose()
    {
        _coordinatorCloseRequested = true;
        try
        {
            Close();
        }
        finally
        {
            _coordinatorCloseRequested = false;
        }
    }

    private void ScheduleRenderedProbe(ReminderCenterEntry entry)
    {
        if (!_contentRendered || entry.RenderedRaised || entry.RenderProbeScheduled)
        {
            return;
        }

        entry.RenderProbeScheduled = true;
        Dispatcher.BeginInvoke(
            DispatcherPriority.Render,
            new Action(() =>
            {
                entry.RenderProbeScheduled = false;
                if (entry.RenderedRaised ||
                    !_entries.ContainsKey(entry.Item.Key) ||
                    PresentationSource.FromVisual(entry.Row) is null)
                {
                    return;
                }

                entry.Row.UpdateLayout();
                if (entry.Row.ActualWidth <= 0 || entry.Row.ActualHeight <= 0)
                {
                    ScheduleRenderedProbe(entry);
                    return;
                }

                entry.RenderedRaised = true;
                entry.ViewModel.MarkRendered();
                EntryRendered?.Invoke(
                    this,
                    new ReminderCenterEntryEventArgs(entry.Item.Key));
                EnsureInitialFocus();
            }));
    }

    private void EnsureInitialFocus()
    {
        // #215：不激活、不抢焦点——只有窗口已被用户激活时才落初始焦点。
        if (_initialFocusAssigned || !IsVisible || !IsActive)
        {
            return;
        }

        var first = _itemsHost.Children
            .OfType<Border>()
            .Select(row => _entries[(ActiveReminderOccurrenceKey)row.Tag])
            .FirstOrDefault();
        var target = first?.ViewModel.IsAcknowledgeEnabled == true
            ? first.Acknowledge
            : first?.OpenSource;
        if (target is null)
        {
            return;
        }

        Keyboard.Focus(target);
        _initialFocusAssigned = true;
    }

    internal int TaskbarFlashRequestCount => _taskbarFlashRequestCount;

    // #215：窗口可见但未激活时新提醒到达，闪烁任务栏按钮直到用户切到前台。
    public void NotifyReminderArrived()
    {
        if (!IsVisible || IsActive)
        {
            return;
        }

        _taskbarFlashRequestCount++;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = new HWND(handle),
            dwFlags = FLASHWINFO_FLAGS.FLASHW_TRAY | FLASHWINFO_FLAGS.FLASHW_TIMERNOFG,
            uCount = 0,
            dwTimeout = 0
        };
        PInvoke.FlashWindowEx(in info);
    }

    private void FocusEscapeTarget()
    {
        var entry = _itemsHost.Children
            .OfType<Border>()
            .Select(row => _entries[(ActiveReminderOccurrenceKey)row.Tag])
            .FirstOrDefault();
        if (entry is null)
        {
            return;
        }

        Keyboard.Focus(entry.ViewModel.IsAcknowledgeEnabled ? entry.Acknowledge : entry.OpenSource);
    }

    private void OnViewModelAcknowledgeRequested(
        object? sender,
        ReminderCenterEntryEventArgs args) =>
        AcknowledgeRequested?.Invoke(this, args);

    private void OnViewModelSnoozeRequested(
        object? sender,
        ReminderCenterSnoozeEventArgs args) =>
        SnoozeRequested?.Invoke(this, args);

    private void OnViewModelCompleteRequested(
        object? sender,
        ReminderCenterEntryEventArgs args) =>
        CompleteRequested?.Invoke(this, args);

    private void OnViewModelOpenSourceRequested(
        object? sender,
        ReminderCenterEntryEventArgs args) =>
        OpenSourceRequested?.Invoke(this, args);

    private void OnViewModelRetryRequested(
        object? sender,
        ReminderCenterEntryEventArgs args) =>
        RetryRequested?.Invoke(this, args);

    private static void BindEntry(
        DependencyObject target,
        DependencyProperty property,
        string path,
        ReminderCenterEntryViewModel viewModel,
        IValueConverter? converter = null,
        BindingMode mode = BindingMode.Default) =>
        BindingOperations.SetBinding(
            target,
            property,
            new Binding(path)
            {
                Source = viewModel,
                Mode = mode,
                Converter = converter
            });

    private ContextMenu CreateSnoozeContextMenu(
        ReminderCenterItem item,
        ReminderCenterEntryViewModel viewModel,
        Button snooze,
        Func<ReminderCenterEntry?> getEntry)
    {
        var menu = new MotionContextMenu
        {
            PlacementTarget = snooze,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4
        };
        SharedMenuStyles.Apply(menu, () => ReminderCoast.ApplySnoozeMenuPalette(menu));
        // #367：复用 #360 菜单材质与 #361 附着宿主，由共享控制器执行 140/90ms 锚定微缩放。
        menu.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
        PopupMotionBehavior.AttachContextMenu(menu);
        AutomationProperties.SetAutomationId(menu, "ReminderEntrySnoozeMenu");
        AutomationProperties.SetName(menu, $"稍后提醒选项：{item.Source.DisplayText}");

        var pointerOpeningMenu = false;
        var suppressNextClickReopen = false;
        var escapeClosePending = false;
        var focusRestoredForCurrentOpen = false;

        void OpenMenu()
        {
            if (!IsActive)
            {
                Activate();
            }

            menu.PlacementTarget = snooze;
            menu.Placement = PlacementMode.Bottom;
            menu.VerticalOffset = 4;
            PopupMotionBehavior.OpenContextMenu(menu, immediate: !pointerOpeningMenu);
        }

        void RestoreFocusToSnoozeAfterEscape()
        {
            if (focusRestoredForCurrentOpen)
            {
                return;
            }

            focusRestoredForCurrentOpen = true;
            escapeClosePending = false;
            if (snooze.IsEnabled && snooze.IsVisible && IsVisible)
            {
                Keyboard.Focus(snooze);
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!menu.IsOpen &&
                        IsActive &&
                        snooze.IsEnabled &&
                        snooze.IsVisible &&
                        Keyboard.FocusedElement is null)
                    {
                        Keyboard.Focus(snooze);
                    }
                }));
            }
        }

        foreach (var (text, option, automationId) in new[]
                 {
                     ("10 分钟后", ReminderSnoozeOption.TenMinutes, "ReminderEntrySnoozeTenMinutes"),
                     ("30 分钟后", ReminderSnoozeOption.ThirtyMinutes, "ReminderEntrySnoozeThirtyMinutes"),
                     ("1 小时后", ReminderSnoozeOption.SixtyMinutes, "ReminderEntrySnoozeSixtyMinutes"),
                     ("明天 09:00", ReminderSnoozeOption.TomorrowAtNine, "ReminderEntrySnoozeTomorrowAtNine"),
                     ("自定义", ReminderSnoozeOption.Custom, "ReminderEntrySnoozeCustom")
                 })
        {
            var menuItem = new MenuItem
            {
                Header = text,
                Tag = option
            };
            AutomationProperties.SetAutomationId(menuItem, automationId);
            menuItem.PreviewKeyDown += (_, args) =>
            {
                if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
                {
                    args.Handled = true;
                }
            };
            menuItem.KeyDown += (_, args) =>
            {
                if (args.Handled || args.Key != Key.Space || args.IsRepeat ||
                    MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None)
                {
                    return;
                }

                args.Handled = true;
                menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItem));
            };
            if (option == ReminderSnoozeOption.Custom)
            {
                // #360/#401：预设与自由输入之间使用共享不可聚焦分隔线。
                menu.Items.Add(new Separator());
                menuItem.Click += (_, _) =>
                {
                    if (menu.IsOpen)
                    {
                        PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                    }

                    viewModel.BeginCustomSnooze();
                    if (IsActive && getEntry()?.CustomDate is { IsVisible: true, IsEnabled: true } customDate)
                    {
                        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        {
                            if (IsActive && viewModel.IsCustomSnoozeVisible && customDate.IsVisible && customDate.IsEnabled)
                            {
                                FocusControlOrCalendarTrigger(customDate);
                            }
                        }));
                    }
                };
            }
            else
            {
                var presetOption = option;
                menuItem.Click += (_, _) =>
                {
                    if (menu.IsOpen)
                    {
                        PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                    }

                    viewModel.SelectSnoozePreset(presetOption);
                };
            }

            menu.Items.Add(menuItem);
        }

        snooze.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (menu.IsOpen && !PopupMotionBehavior.IsContextMenuClosing(menu))
            {
                pointerOpeningMenu = false;
                suppressNextClickReopen = true;
            }
            else
            {
                pointerOpeningMenu = true;
                suppressNextClickReopen = false;
            }
        };
        snooze.PreviewKeyDown += (_, args) =>
        {
            pointerOpeningMenu = false;
            suppressNextClickReopen = false;
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space or Key.Down)
            {
                args.Handled = true;
            }
        };
        snooze.LostKeyboardFocus += (_, _) => pointerOpeningMenu = false;
        snooze.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Down && viewModel.IsSnoozeEnabled && !menu.IsOpen)
            {
                pointerOpeningMenu = false;
                suppressNextClickReopen = false;
                args.Handled = true;
                OpenMenu();
            }
        };
        snooze.Click += (_, _) =>
        {
            if (suppressNextClickReopen)
            {
                suppressNextClickReopen = false;
                PopupMotionBehavior.CloseContextMenu(menu);
                return;
            }

            if (!viewModel.IsSnoozeEnabled)
            {
                return;
            }

            if (menu.IsOpen && !PopupMotionBehavior.IsContextMenuClosing(menu))
            {
                PopupMotionBehavior.CloseContextMenu(menu, immediate: !pointerOpeningMenu);
                return;
            }

            OpenMenu();
        };
        menu.Opened += (_, _) =>
        {
            if (menu.Parent is Popup parentPopup)
            {
                parentPopup.PopupAnimation = PopupAnimation.None;
            }

            escapeClosePending = false;
            focusRestoredForCurrentOpen = false;
            var openedByPointer = pointerOpeningMenu;
            pointerOpeningMenu = false;
            if (!openedByPointer && menu.Items.Count > 0 && menu.Items[0] is MenuItem firstItem)
            {
                Keyboard.Focus(firstItem);
            }
            else
            {
                Keyboard.Focus(menu);
            }
        };
        menu.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                escapeClosePending = true;
            }
        };
        menu.AddHandler(
            Keyboard.KeyDownEvent,
            new KeyEventHandler((_, args) =>
            {
                if (args.Key != Key.Escape)
                {
                    return;
                }

                if (menu.IsOpen)
                {
                    escapeClosePending = true;
                    PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                    args.Handled = true;
                }
                else
                {
                    RestoreFocusToSnoozeAfterEscape();
                }
            }),
            handledEventsToo: true);
        menu.Closed += (_, _) =>
        {
            if (escapeClosePending)
            {
                RestoreFocusToSnoozeAfterEscape();
            }
        };
        return menu;
    }

    private void FocusFirstInvalidCustomSnoozeField(ReminderCenterEntry entry)
    {
        if (!entry.ViewModel.IsCustomSnoozeVisible)
        {
            return;
        }

        EnsureCustomSnoozeControls(entry);
        Control? target = entry.ViewModel.IsCustomDateErrorVisible
            ? entry.CustomDate
            : entry.ViewModel.IsCustomTimeErrorVisible
                ? entry.CustomTime
                : null;
        if (target is null || !target.IsVisible || !target.IsEnabled)
        {
            return;
        }

        FocusControlOrCalendarTrigger(target);
    }

    private void FocusControlOrCalendarTrigger(Control target)
    {
        if (target is WpfUiDatePicker picker)
        {
            picker.FocusCalendarTrigger();
            return;
        }

        target.Focus();
        if (IsActive || IsKeyboardFocusWithin)
        {
            Keyboard.Focus(target);
        }
    }

    private void RestoreFocusToSnoozeButton(ReminderCenterEntry entry)
    {
        var snooze = entry.Snooze;
        if (!snooze.IsEnabled || !snooze.IsVisible || !IsVisible)
        {
            return;
        }

        snooze.Focus();
        if (IsActive || IsKeyboardFocusWithin)
        {
            Keyboard.Focus(snooze);
        }
    }

    private static void GuardButtonRepeatActivation(Button button)
    {
        button.PreviewKeyDown += (_, args) =>
        {
            if (args.IsRepeat && args.Key is Key.Enter or Key.Space)
            {
                args.Handled = true;
            }
        };
    }

    private void ApplyCustomSnoozePresentation(ReminderCenterEntry entry)
    {
        if (entry.ViewModel.IsCustomSnoozeVisible)
        {
            EnsureCustomSnoozeControls(entry);
            entry.CustomPanel!.Visibility = Visibility.Visible;
        }
        else if (entry.CustomPanel is not null)
        {
            entry.CustomPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void EnsureCustomSnoozeControls(ReminderCenterEntry entry)
    {
        if (entry.CustomPanel is not null)
        {
            return;
        }

        var item = entry.Item;
        var viewModel = entry.ViewModel;
        var unitSpacing = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        var customHeading = new TextBlock
        {
            Text = "自定义提醒时间",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        customHeading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        customHeading.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        var customTimeZone = new TextBlock
        {
            Text = "（北京时间）",
            FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        customTimeZone.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        customTimeZone.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        AutomationProperties.SetAutomationId(customTimeZone, "ReminderEntryCustomSnoozeTimeZone");
        var customHeaderRow = new WrapPanel
        {
            Margin = new Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetAutomationId(customHeaderRow, "ReminderEntryCustomSnoozeHeader");
        customHeaderRow.Children.Add(customHeading);
        customHeaderRow.Children.Add(customTimeZone);
        var customDate = UiAccessibility.Name(
            new WpfUiDatePicker
            {
                Width = 216,
                HorizontalAlignment = HorizontalAlignment.Left
            },
            $"自定义稍后日期：{item.Source.DisplayText}");
        BindEntry(
            customDate,
            DatePicker.SelectedDateProperty,
            nameof(ReminderCenterEntryViewModel.CustomDate),
            viewModel,
            mode: BindingMode.TwoWay);
        BindEntry(
            customDate,
            InputErrorState.HasErrorProperty,
            nameof(ReminderCenterEntryViewModel.IsCustomDateErrorVisible),
            viewModel);
        BindEntry(
            customDate,
            AutomationProperties.HelpTextProperty,
            nameof(ReminderCenterEntryViewModel.CustomDateHelpText),
            viewModel);
        var customTimeLabel = new TextBlock
        {
            Text = "时间",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, unitSpacing, 0)
        };
        customTimeLabel.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowMinorFontSize");
        customTimeLabel.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        var customTime = UiAccessibility.Name(
            new TextBox(),
            $"自定义稍后时间：{item.Source.DisplayText}");
        AutomationProperties.SetAutomationId(customTime, "ReminderEntryCustomSnoozeTime");
        AutomationProperties.SetLabeledBy(customTime, customTimeLabel);
        TimeInputBehavior.SetFormat(customTime, TimeInputFormat.HourMinute);
        TimeInputBehavior.SetIsEnabled(customTime, true);
        BindEntry(
            customTime,
            TimeInputBehavior.ValueProperty,
            nameof(ReminderCenterEntryViewModel.CustomTime),
            viewModel,
            mode: BindingMode.TwoWay);
        BindEntry(
            customTime,
            TimeInputBehavior.HasInvalidTextProperty,
            nameof(ReminderCenterEntryViewModel.HasInvalidCustomTimeInput),
            viewModel,
            mode: BindingMode.TwoWay);
        BindEntry(
            customTime,
            InputErrorState.HasErrorProperty,
            nameof(ReminderCenterEntryViewModel.IsCustomTimeErrorVisible),
            viewModel);
        BindEntry(
            customTime,
            AutomationProperties.HelpTextProperty,
            nameof(ReminderCenterEntryViewModel.CustomTimeHelpText),
            viewModel);
        customTime.LostKeyboardFocus += (_, _) => viewModel.ValidateCustomTimeOnBlur();
        customTime.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (args.IsRepeat)
                {
                    args.Handled = true;
                    return;
                }

                if (viewModel.ConfirmCustomSnoozeCommand.CanExecute(null))
                {
                    viewModel.ConfirmCustomSnoozeCommand.Execute(null);
                    args.Handled = true;
                }
            }
        };
        var customTimePlaceholder = new SilentTextBlock
        {
            Text = "HH:mm",
            Margin = new Thickness(12, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(customTime.Text) ? Visibility.Visible : Visibility.Collapsed
        };
        customTimePlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Typography.SetNumeralAlignment(customTimePlaceholder, FontNumeralAlignment.Tabular);
        customTime.TextChanged += (_, _) =>
            customTimePlaceholder.Visibility = string.IsNullOrEmpty(customTime.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        var customTimeSlot = new Grid
        {
            Width = 90,
            Margin = new Thickness(0, 0, unitSpacing, 0)
        };
        customTimeSlot.Children.Add(customTime);
        customTimeSlot.Children.Add(customTimePlaceholder);
        var customConfirm = UiAccessibility.Name(
            new Button
            {
                Content = "确认稍后",
                MinWidth = 84,
                Margin = new Thickness(0, 0, unitSpacing, 0),
                Padding = new Thickness(10, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            },
            $"确认自定义稍后：{item.Source.DisplayText}");
        AutomationProperties.SetAutomationId(customConfirm, "ReminderEntryCustomSnoozeConfirm");
        BindEntry(
            customConfirm,
            Button.IsEnabledProperty,
            nameof(ReminderCenterEntryViewModel.IsSnoozeEnabled),
            viewModel);
        BindEntry(
            customConfirm,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.ConfirmCustomSnoozeCommand),
            viewModel);
        GuardButtonRepeatActivation(customConfirm);
        var customCancel = UiAccessibility.Name(
            new Button
            {
                Content = "取消",
                MinWidth = 0,
                MinHeight = 34,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Style = _secondaryActionButtonStyle
            },
            $"取消自定义稍后：{item.Source.DisplayText}");
        AutomationProperties.SetAutomationId(customCancel, "ReminderEntryCustomSnoozeCancel");
        BindEntry(
            customCancel,
            Button.IsEnabledProperty,
            nameof(ReminderCenterEntryViewModel.IsSnoozeEnabled),
            viewModel);
        BindEntry(
            customCancel,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.CancelCustomSnoozeCommand),
            viewModel);
        GuardButtonRepeatActivation(customCancel);
        var customTimeRow = new WrapPanel
        {
            Margin = new Thickness(0, unitSpacing, 0, 0)
        };
        AutomationProperties.SetAutomationId(customTimeRow, "ReminderEntryCustomSnoozeTimeRow");
        customTimeRow.Children.Add(customTimeLabel);
        customTimeRow.Children.Add(customTimeSlot);
        customTimeRow.Children.Add(customConfirm);
        customTimeRow.Children.Add(customCancel);
        var customError = new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold
        };
        customError.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        AutomationProperties.SetLiveSetting(customError, AutomationLiveSetting.Assertive);
        AutomationProperties.SetAutomationId(customError, "ReminderEntryCustomError");
        UiAccessibility.BindAnnouncedText(
            customError,
            viewModel,
            nameof(ReminderCenterEntryViewModel.CustomErrorMessage),
            () => viewModel.CustomErrorMessage);
        BindEntry(
            customError,
            TextBlock.VisibilityProperty,
            nameof(ReminderCenterEntryViewModel.IsCustomErrorVisible),
            viewModel,
            _visibilityConverter);
        var customPanel = new StackPanel
        {
            Margin = new Thickness(0, 10, 0, 0)
        };
        AutomationProperties.SetAutomationId(customPanel, "ReminderEntryCustomSnoozePanel");
        customPanel.KeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Escape || args.IsRepeat || customDate.IsDropDownOpen)
            {
                return;
            }

            if (viewModel.CancelCustomSnoozeCommand.CanExecute(null))
            {
                args.Handled = true;
                viewModel.CancelCustomSnoozeCommand.Execute(null);
            }
        };
        customPanel.Children.Add(customHeaderRow);
        customPanel.Children.Add(customDate);
        customPanel.Children.Add(customTimeRow);
        customPanel.Children.Add(customError);
        entry.AttachCustomControls(customPanel, customDate, customTime, customConfirm, customError);
        entry.CustomSnoozeSlot.Child = customPanel;
    }

    private static StackPanel CreateIconTextContent(
        FrameworkElement icon,
        string text,
        double spacing = 8)
    {
        icon.VerticalAlignment = VerticalAlignment.Center;
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock
        {
            Text = text,
            Margin = new Thickness(spacing, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        return panel;
    }

    private static StackPanel CreateMenuButtonContent(FrameworkElement icon, string text)
    {
        var panel = CreateIconTextContent(icon, text);
        panel.Children.Add(CreateDropdownChevronIcon("InkBrush"));
        return panel;
    }

    private static Style CreateSnoozeButtonStyle(Style baseStyle)
    {
        var style = new Style(typeof(Button), baseStyle);
        style.Setters.Add(new Setter(
            Control.BackgroundProperty,
            new DynamicResourceExtension("CardAltBrush")));
        style.Setters.Add(new Setter(
            Control.BorderBrushProperty,
            new DynamicResourceExtension("SecondaryCapsuleBorderBrush")));
        return style;
    }

    private static Style CreateReminderScrollBarStyle(Style baseStyle)
    {
        var style = new Style(typeof(ScrollBar), baseStyle);
        // 覆盖 WPF ScrollBar 默认的系统滚动条最小宽度（如 144 DPI 下 17.33 DIP），使纵向滚动条列精确等于 10 DIP 命中轨宽。
        style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0d));
        style.Setters.Add(new Setter(
            Control.ForegroundProperty,
            new DynamicResourceExtension("SecondaryCapsuleHoverBorderBrush")));

        var contrastTrigger = new Trigger
        {
            Property = ApplicationTheme.IsSystemContrastProperty,
            Value = true
        };
        contrastTrigger.Setters.Add(new Setter(
            Control.ForegroundProperty,
            new DynamicResourceExtension("ControlBorderBrush")));
        style.Triggers.Add(contrastTrigger);

        var expandedTrigger = new Trigger
        {
            Property = ScrollBarMotionBehavior.IsExpandedProperty,
            Value = true
        };
        expandedTrigger.Setters.Add(new Setter(
            Control.ForegroundProperty,
            new DynamicResourceExtension("ActiveBrush")));
        style.Triggers.Add(expandedTrigger);

        style.Seal();
        return style;
    }

    private static Style CreateGhostButtonStyle(
        string foregroundKey,
        string hoverBackgroundKey,
        string hoverBorderKey,
        string pressedBackgroundKey,
        string? contrastHoverBackgroundKey = null)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(
            Control.ForegroundProperty,
            new DynamicResourceExtension(foregroundKey)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(
            Control.TemplateProperty,
            CreateGhostButtonTemplate(
                hoverBackgroundKey,
                hoverBorderKey,
                pressedBackgroundKey,
                contrastHoverBackgroundKey)));

        var contrastTrigger = new Trigger { Property = ApplicationTheme.IsSystemContrastProperty, Value = true };
        contrastTrigger.Setters.Add(new Setter(
            Control.BackgroundProperty,
            new DynamicResourceExtension("SecondaryCapsuleBrush")));
        contrastTrigger.Setters.Add(new Setter(
            Control.BorderBrushProperty,
            new DynamicResourceExtension("SecondaryCapsuleBorderBrush")));
        contrastTrigger.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Triggers.Add(contrastTrigger);
        style.Seal();
        return style;
    }

    private static ControlTemplate CreateGhostButtonTemplate(
        string hoverBackgroundKey,
        string hoverBorderKey,
        string pressedBackgroundKey,
        string? contrastHoverBackgroundKey)
    {
        var root = new FrameworkElementFactory(typeof(Grid)) { Name = "InteractionSurface" };
        root.SetValue(Grid.BackgroundProperty, Brushes.Transparent);
        root.SetValue(MotionBehavior.IsEnabledProperty, true);
        root.SetValue(MotionBehavior.HoverBackgroundResourceKeyProperty, hoverBackgroundKey);
        root.SetValue(MotionBehavior.HoverBorderBrushResourceKeyProperty, hoverBorderKey);
        root.SetValue(MotionBehavior.PressedBackgroundResourceKeyProperty, pressedBackgroundKey);
        root.SetValue(DisabledStateBehavior.IsEnabledProperty, true);

        var focusRing = new FrameworkElementFactory(typeof(Border)) { Name = "FocusRing" };
        focusRing.SetValue(Border.MarginProperty, new Thickness(-3));
        focusRing.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        focusRing.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        focusRing.SetResourceReference(Border.BorderThicknessProperty, "FocusBorderThickness");
        focusRing.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        root.AppendChild(focusRing);

        var surface = new FrameworkElementFactory(typeof(Border)) { Name = "Surface" };
        surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        surface.SetValue(UIElement.RenderTransformOriginProperty, new Point(0.5, 0.5));
        surface.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");

        // MotionBehavior 写 Surface 本地画刷；FocusCapsule 与外边界重合承接键盘聚焦胶囊，避免本地值盖住触发器。
        var focusCapsule = new FrameworkElementFactory(typeof(Border)) { Name = "FocusCapsule" };
        focusCapsule.SetValue(Border.MarginProperty, new Thickness(-1));
        focusCapsule.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        focusCapsule.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        focusCapsule.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        focusCapsule.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        focusCapsule.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        focusCapsule.AppendChild(content);
        surface.AppendChild(focusCapsule);
        root.AppendChild(surface);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
        var keyboard = new MultiTrigger();
        keyboard.Conditions.Add(new System.Windows.Condition(UIElement.IsKeyboardFocusedProperty, true));
        keyboard.Conditions.Add(new System.Windows.Condition(FocusVisualState.IsKeyboardFocusVisibleProperty, true));
        keyboard.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new DynamicResourceExtension("ActiveBrush"),
            "FocusRing"));
        keyboard.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new DynamicResourceExtension(hoverBackgroundKey),
            "FocusCapsule"));
        keyboard.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new DynamicResourceExtension(hoverBorderKey),
            "FocusCapsule"));
        template.Triggers.Add(keyboard);

        if (!string.IsNullOrEmpty(contrastHoverBackgroundKey) &&
            !string.Equals(contrastHoverBackgroundKey, hoverBackgroundKey, StringComparison.Ordinal))
        {
            var contrastHover = new Trigger
            {
                Property = ApplicationTheme.IsSystemContrastProperty,
                Value = true
            };
            contrastHover.Setters.Add(new Setter(
                MotionBehavior.HoverBackgroundResourceKeyProperty,
                contrastHoverBackgroundKey,
                "InteractionSurface"));
            template.Triggers.Add(contrastHover);

            var contrastKeyboard = new MultiTrigger();
            contrastKeyboard.Conditions.Add(new System.Windows.Condition(UIElement.IsKeyboardFocusedProperty, true));
            contrastKeyboard.Conditions.Add(new System.Windows.Condition(FocusVisualState.IsKeyboardFocusVisibleProperty, true));
            contrastKeyboard.Conditions.Add(new System.Windows.Condition(ApplicationTheme.IsSystemContrastProperty, true));
            contrastKeyboard.Setters.Add(new Setter(
                Border.BackgroundProperty,
                new DynamicResourceExtension(contrastHoverBackgroundKey),
                "FocusCapsule"));
            template.Triggers.Add(contrastKeyboard);
        }

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new DynamicResourceExtension("ActiveBrush"),
            "FocusRing"));
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent, "FocusCapsule"));
        template.Triggers.Add(pressed);

        template.Seal();
        return template;
    }

    private static FrameworkElement CreateDropdownChevronIcon(string strokeKey)
    {
        var path = new Path
        {
            Width = 9,
            Height = 6,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(6, 1, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Data = IconGeometries.Resolve(IconGeometries.ChevronDown),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        path.SetResourceReference(Shape.StrokeProperty, strokeKey);
        return path;
    }

    private static FrameworkElement CreateCheckCircleIcon(string? strokeKey, double size = 15)
    {
        var strokeThickness = size <= 14 ? 1.6 : 1.7;
        var circle = new Ellipse
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = strokeThickness
        };
        BindOrSetStroke(circle, strokeKey);
        var tick = new Path
        {
            Width = size <= 14 ? 7.6 : 8.2,
            Height = size <= 14 ? 6.4 : 6.9,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Data = IconGeometries.Resolve(IconGeometries.Checkmark),
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        BindOrSetStroke(tick, strokeKey);
        return new Grid
        {
            Width = size,
            Height = size,
            Children = { circle, tick }
        };
    }

    private static void BindOrSetStroke(Shape shape, string? strokeKey)
    {
        if (strokeKey is not null)
        {
            shape.SetResourceReference(Shape.StrokeProperty, strokeKey);
            return;
        }

        BindingOperations.SetBinding(
            shape,
            Shape.StrokeProperty,
            new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
    }

    private static FrameworkElement CreateBellIcon(string fillKey)
    {
        var path = new Path
        {
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Data = IconGeometries.Resolve(IconGeometries.BellFilled)
        };
        path.SetResourceReference(Shape.FillProperty, fillKey);
        return path;
    }

    private static FrameworkElement CreateMinimizeIcon(string strokeKey)
    {
        var path = new Path
        {
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Data = IconGeometries.Resolve(IconGeometries.Minimize),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        path.SetResourceReference(Shape.StrokeProperty, strokeKey);
        return path;
    }

    private static FrameworkElement CreateClockIcon(string strokeKey, double size)
    {
        var clock = new Path
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Data = IconGeometries.Resolve(IconGeometries.Clock),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        clock.SetResourceReference(Shape.StrokeProperty, strokeKey);
        return clock;
    }

    private static FrameworkElement CreateExternalLinkIcon(string? strokeKey = null)
    {
        var path = new Path
        {
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Data = IconGeometries.Resolve(IconGeometries.ExternalLink),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        BindOrSetStroke(path, strokeKey);
        return path;
    }

    private static FrameworkElement CreateNoteIcon(string strokeKey)
    {
        var path = new Path
        {
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Data = IconGeometries.Resolve(IconGeometries.ReminderNoteDocument),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        path.SetResourceReference(Shape.StrokeProperty, strokeKey);
        return path;
    }

    private static double MeasureUnwrappedTitleHeight(TextBlock body, double width)
    {
        var probe = new TextBlock
        {
            FontFamily = body.FontFamily,
            FontSize = body.FontSize,
            FontWeight = body.FontWeight,
            FontStyle = body.FontStyle,
            FontStretch = body.FontStretch,
            LineHeight = body.LineHeight,
            LineStackingStrategy = body.LineStackingStrategy,
            TextWrapping = body.TextWrapping,
            TextTrimming = TextTrimming.None,
            FlowDirection = body.FlowDirection
        };
        ColorEmojiText.SetText(probe, ColorEmojiText.GetSourceText(body));
        TextOptions.SetTextFormattingMode(probe, TextOptions.GetTextFormattingMode(body));
        TextOptions.SetTextRenderingMode(probe, TextOptions.GetTextRenderingMode(body));
        probe.Measure(new Size(width, double.PositiveInfinity));
        return probe.DesiredSize.Height;
    }

    private static int CompareItems(ReminderCenterItem left, ReminderCenterItem right)
    {
        var result = left.Key.ScheduledUtc.CompareTo(right.Key.ScheduledUtc);
        if (result != 0)
        {
            return result;
        }

        result = left.RecordOrder.CompareTo(right.RecordOrder);
        if (result != 0)
        {
            return result;
        }

        result = left.RuleOrder.CompareTo(right.RuleOrder);
        return result != 0
            ? result
            : string.Compare(left.Key.RuleId, right.Key.RuleId, StringComparison.Ordinal);
    }

    private sealed class ReminderCenterEntry(
        ReminderCenterItem item,
        ReminderCenterEntryViewModel viewModel,
        Border row,
        Button acknowledge,
        Button snooze,
        ContextMenu snoozeMenu,
        Button complete,
        Border customSnoozeSlot,
        Button openSource,
        TextBlock error,
        PropertyChangedEventHandler titlePropertyChanged,
        PropertyChangedEventHandler failurePropertyChanged,
        PropertyChangedEventHandler customSnoozePropertyChanged,
        EventHandler customSnoozeErrorFocusRequested,
        EventHandler customSnoozeCancelled,
        Action refreshTitleOverflow)
    {
        public ReminderCenterItem Item { get; } = item;

        public ReminderCenterEntryViewModel ViewModel { get; } = viewModel;

        public Border Row { get; } = row;

        public Button Acknowledge { get; } = acknowledge;

        public Button Snooze { get; } = snooze;

        public ContextMenu SnoozeMenu { get; } = snoozeMenu;

        public Button Complete { get; } = complete;

        public Border CustomSnoozeSlot { get; } = customSnoozeSlot;

        public StackPanel? CustomPanel { get; private set; }

        public DatePicker? CustomDate { get; private set; }

        public TextBox? CustomTime { get; private set; }

        public Button? CustomConfirm { get; private set; }

        public TextBlock? CustomError { get; private set; }

        public Button OpenSource { get; } = openSource;

        public TextBlock Error { get; } = error;

        public PropertyChangedEventHandler TitlePropertyChanged { get; } = titlePropertyChanged;

        public PropertyChangedEventHandler FailurePropertyChanged { get; } = failurePropertyChanged;

        public PropertyChangedEventHandler CustomSnoozePropertyChanged { get; } = customSnoozePropertyChanged;

        public EventHandler CustomSnoozeErrorFocusRequested { get; } = customSnoozeErrorFocusRequested;

        public EventHandler CustomSnoozeCancelled { get; } = customSnoozeCancelled;

        public Action RefreshTitleOverflow { get; } = refreshTitleOverflow;

        public bool RenderProbeScheduled { get; set; }

        public bool RenderedRaised { get; set; }

        public void AttachCustomControls(
            StackPanel customPanel,
            DatePicker customDate,
            TextBox customTime,
            Button customConfirm,
            TextBlock customError)
        {
            CustomPanel = customPanel;
            CustomDate = customDate;
            CustomTime = customTime;
            CustomConfirm = customConfirm;
            CustomError = customError;
        }
    }
}
