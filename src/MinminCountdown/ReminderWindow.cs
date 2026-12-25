using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Data;
using System.Runtime.InteropServices;
using MinminCountdown.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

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
    private static readonly DependencyProperty RowVisualsProperty = DependencyProperty.RegisterAttached(
        "RowVisuals",
        typeof(ReminderRowVisuals),
        typeof(ReminderCenterWindow),
        new PropertyMetadata(null));

    private readonly StackPanel _itemsHost;
    private readonly ScrollViewer _scroller;
    private readonly ScrollContextHint _scrollContextHint;
    private readonly TextBlock _countText;
    private readonly Button _acknowledgeAll;
    private readonly Button _minimizeToTaskbar;
    private readonly ReminderCenterViewModel _viewModel;
    private readonly ReminderCoast _coast;
    private readonly SilentDecorativeImage _coastHeaderImage;
    private readonly Border _dragHeader;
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
        _viewModel.AcknowledgeRequested += (_, args) =>
            AcknowledgeRequested?.Invoke(this, args);
        _viewModel.SnoozeRequested += (_, args) =>
            SnoozeRequested?.Invoke(this, args);
        _viewModel.CompleteRequested += (_, args) =>
            CompleteRequested?.Invoke(this, args);
        _viewModel.OpenSourceRequested += (_, args) =>
            OpenSourceRequested?.Invoke(this, args);
        _viewModel.RetryRequested += (_, args) =>
            RetryRequested?.Invoke(this, args);
        var resolvedAssetRoot = string.IsNullOrWhiteSpace(assetRoot)
            ? AppContext.BaseDirectory
            : assetRoot;
        _coast = new ReminderCoast(
            resolvedAssetRoot,
            logger ?? (Application.Current as App)?.DiagnosticLogger);
        Title = _viewModel.WindowTitle;
        Width = 460;
        Height = 520;
        MinWidth = 400;
        MinHeight = 360;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        // #215：出现时不激活、不抢焦点、不置顶；显示在任务栏且标题带条目数。
        ShowInTaskbar = true;
        ShowActivated = false;
        Topmost = false;
        // #400/#425：通过 ApplicationTheme 声明式作用域挂载局部色板（高对比自动卸载且恒先于 DWM 边框同步）。
        _ = ReminderCoast.AttachPalette(this);
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        // #324：改为不透明无边框窗口，向 DWM 请求系统圆角、投影与 1 DIP 边框。
        SetResourceReference(BackgroundProperty, "ReminderPageBrush");
        SetResourceReference(Window.FontFamilyProperty, "UiFontFamily");
        SetResourceReference(ApplicationTheme.IsSystemContrastProperty, "SystemContrastEnabled");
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
                Content = CreateIconTextContent(
                    IconGeometries.CreateFilledIcon(IconGeometries.BellFilled, 14, 14, "InkBrush"),
                    "全部知道了"),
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
                Content = CreateIconTextContent(
                    IconGeometries.CreateStrokedIcon(IconGeometries.Minimize, 13, 13, 2, "InkBrush"),
                    "收起"),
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
        _scroller.Resources[typeof(ScrollBar)] = (Style)FindResource("ReminderScrollBar");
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
            foreach (var (visuals, viewModel) in EnumerateEntryPairs())
            {
                ScheduleRenderedProbe(visuals, viewModel);
            }
        };
        Closing += (_, args) =>
        {
            if (_viewModel.EntryCount > 0 && !_coordinatorCloseRequested)
            {
                args.Cancel = true;
            }
        };
        // #150：有条目时 Esc 不关闭提醒中心，只把焦点移到首条目的「知道了」；
        // 「知道了」被失败态禁用时落到始终可用的「打开来源」。
        KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || _viewModel.EntryCount == 0)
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
            foreach (var visuals in EnumerateRowVisuals())
            {
                visuals.RefreshTitleOverflow();
            }
        };
        Closed += (_, _) =>
        {
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _scroller.LayoutUpdated -= OnScrollerLayoutUpdated;
            _scroller.ScrollChanged -= OnScrollerViewportOrVisibilityChanged;
            _scroller.SizeChanged -= OnScrollerViewportOrVisibilityChanged;
            _scrollContextHint.Dispose();
            foreach (var visuals in EnumerateRowVisuals())
            {
                if (visuals.SnoozeMenu.IsOpen)
                {
                    PopupMotionBehavior.CloseContextMenu(visuals.SnoozeMenu, immediate: true);
                }
            }
        };
    }

    private void OnPaletteChanged(object? sender, EventArgs args) => RefreshCoastHeader();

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

    internal bool PersistenceFailureVisible => _viewModel.PersistenceFailureVisible;

    internal int EntryCount => _viewModel.EntryCount;

    internal int RenderedEntryCount => _viewModel.RenderedEntryCount;

    internal IReadOnlyList<ActiveReminderOccurrenceKey> OrderedKeys => _viewModel.OrderedKeys;

    internal bool IsFailureVisible(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsFailureVisible(key);

    internal bool IsAcknowledgeEnabled(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsAcknowledgeEnabled(key);

    internal bool IsSnoozeEnabled(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsSnoozeEnabled(key);

    internal bool IsCompleteEnabled(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsCompleteEnabled(key);

    internal bool IsOpenSourceEnabled(ActiveReminderOccurrenceKey key) =>
        FindRowVisuals(key) is { OpenSource.IsEnabled: true };

    internal bool IsRetryEnabled(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsRetryEnabled(key);

    internal bool IsCustomSnoozeErrorVisible(ActiveReminderOccurrenceKey key) =>
        _viewModel.IsCustomSnoozeErrorVisible(key);

    internal bool IsAcknowledgeAllEnabled => _viewModel.CanAcknowledgeAll;

    public void AddEntry(ReminderCenterItem item)
    {
        if (!_viewModel.TryAdd(item, out var viewModel, out var insertionIndex))
        {
            return;
        }

        var isCountdown = item.Source.Kind == ReminderSourceKind.Countdown;
        var sourceLabel = isCountdown ? "倒计时" : "便签";
        var sourceIcon = new Border
        {
            Width = 40,
            Height = 40,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = isCountdown
                ? IconGeometries.CreateStrokedIcon(IconGeometries.Clock, 17, 17, 1.6, "PinkAccentStrongBrush")
                : IconGeometries.CreateStrokedIcon(
                    IconGeometries.ReminderNoteDocument,
                    18,
                    18,
                    1.5,
                    "InkBrush",
                    horizontalAlignment: HorizontalAlignment.Center,
                    verticalAlignment: VerticalAlignment.Center)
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
        var relativeTimeContent = CreateIconTextContent(
            IconGeometries.CreateStrokedIcon(IconGeometries.Clock, 13, 13, 1.6, "WarningAccentBrush"),
            string.Empty,
            5);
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
                Content = CreateIconTextContent(IconGeometries.CreateCheckCircleIcon("MainActionTextBrush"), "知道了"),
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
                Content = CreateMenuButtonContent(
                    IconGeometries.CreateFilledIcon(IconGeometries.BellFilled, 14, 14, "InkBrush"),
                    "稍后提醒"),
                MinWidth = 108,
                MinHeight = 34,
                Padding = new Thickness(10, 0, 10, 0),
                Style = (Style)FindResource("ReminderSnoozeButton")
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
                Content = CreateIconTextContent(IconGeometries.CreateCheckCircleIcon(strokeKey: null, size: 14), "完成便签"),
                MinWidth = 0,
                MinHeight = 30,
                Padding = new Thickness(8, 0, 8, 0),
                Style = (Style)FindResource("ReminderGhostButton")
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
                Content = CreateIconTextContent(
                    IconGeometries.CreateStrokedIcon(IconGeometries.ExternalLink, 14, 14, 1.6),
                    "打开来源"),
                MinWidth = 0,
                MinHeight = 30,
                Padding = new Thickness(8, 0, 8, 0),
                Style = (Style)FindResource("ReminderGhostButton")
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

        ReminderRowVisuals? visuals = null;
        var snoozeMenu = CreateSnoozeContextMenu(item, viewModel, snooze, () => visuals);
        snooze.ContextMenu = snoozeMenu;

        PropertyChangedEventHandler customSnoozePropertyChanged = (_, args) =>
        {
            if (visuals is null)
            {
                return;
            }

            if (args.PropertyName == nameof(ReminderCenterEntryViewModel.IsCustomSnoozeVisible))
            {
                ApplyCustomSnoozePresentation(visuals, viewModel);
            }
            else if (args.PropertyName == nameof(ReminderCenterEntryViewModel.IsSnoozeEnabled) &&
                     !viewModel.IsSnoozeEnabled &&
                     visuals.SnoozeMenu.IsOpen)
            {
                PopupMotionBehavior.CloseContextMenu(visuals.SnoozeMenu, immediate: true);
            }
        };
        EventHandler customSnoozeErrorFocusRequested = (_, _) =>
        {
            if (visuals is not null)
            {
                FocusFirstInvalidCustomSnoozeField(visuals, viewModel);
            }
        };
        EventHandler customSnoozeCancelled = (_, _) =>
        {
            if (visuals is not null)
            {
                RestoreFocusToSnoozeButton(visuals);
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

        void DetachVisualHandlers()
        {
            viewModel.PropertyChanged -= titlePropertyChanged;
            viewModel.PropertyChanged -= failurePropertyChanged;
            viewModel.PropertyChanged -= customSnoozePropertyChanged;
            viewModel.CustomSnoozeValidationErrorFocusRequested -= customSnoozeErrorFocusRequested;
            viewModel.CustomSnoozeCancelled -= customSnoozeCancelled;
        }

        visuals = new ReminderRowVisuals(
            row,
            acknowledge,
            snooze,
            snoozeMenu,
            complete,
            customSnoozeSlot,
            openSource,
            () => RefreshTitleOverflow(force: true),
            DetachVisualHandlers);
        row.SetValue(RowVisualsProperty, visuals);
        BindEntry(
            openSource,
            Button.CommandProperty,
            nameof(ReminderCenterEntryViewModel.OpenSourceCommand),
            viewModel);
        row.Loaded += (_, _) => ScheduleRenderedProbe(visuals, viewModel);

        _itemsHost.Children.Insert(insertionIndex, row);
        UpdateTitle();
        if (_contentRendered)
        {
            ScheduleRenderedProbe(visuals, viewModel);
        }
    }

    public void RemoveEntry(ActiveReminderOccurrenceKey key)
    {
        var removedIndex = _viewModel.IndexOf(key);
        if (removedIndex < 0)
        {
            return;
        }

        var row = (Border)_itemsHost.Children[removedIndex];
        var visuals = GetRowVisuals(row)!;
        var logicalFocused = FocusManager.GetFocusedElement(this) as DependencyObject;
        var shouldTransferFocus =
            IsVisible &&
            (row.IsKeyboardFocusWithin ||
             IsActive ||
             (IsKeyboardFocusWithin && logicalFocused is not null && row.IsAncestorOf(logicalFocused)));

        if (visuals.SnoozeMenu.IsOpen)
        {
            PopupMotionBehavior.CloseContextMenu(visuals.SnoozeMenu, immediate: true);
        }
        visuals.DetachVisualHandlers();
        _viewModel.Remove(key);
        _itemsHost.Children.RemoveAt(removedIndex);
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
            if (IsVisible && _viewModel.Contains(key))
            {
                RestoreFocusToCompleteButton(key);
            }

            return;
        }

        var preferredFocusIndex = Math.Max(0, _viewModel.IndexOf(key));
        if (commitCompletion() &&
            _viewModel.EntryCount > 0 &&
            IsVisible &&
            (hadFocusInCenter || IsActive || IsKeyboardFocusWithin))
        {
            FocusRemainingEntry(preferredFocusIndex, forceKeyboardFocus: hadFocusInCenter);
        }
    }

    private void RestoreFocusToCompleteButton(ActiveReminderOccurrenceKey key)
    {
        var visuals = FindRowVisuals(key);
        if (!IsVisible ||
            visuals is null ||
            !visuals.Complete.IsVisible ||
            !visuals.Complete.IsEnabled)
        {
            return;
        }

        visuals.Row.BringIntoView();
        FocusManager.SetFocusedElement(this, visuals.Complete);
        visuals.Complete.Focus();
        Keyboard.Focus(visuals.Complete);
    }

    private void FocusRemainingEntry(int preferredIndex = 0, bool forceKeyboardFocus = false)
    {
        if (!IsVisible || _itemsHost.Children.Count == 0 || _viewModel.EntryCount == 0)
        {
            return;
        }

        var clampedIndex = Math.Clamp(preferredIndex, 0, Math.Min(_itemsHost.Children.Count, _viewModel.EntryCount) - 1);
        var nextVisuals = GetRowVisuals(_itemsHost.Children[clampedIndex]);
        var nextViewModel = _viewModel.Entries[clampedIndex];
        if (nextVisuals is null)
        {
            return;
        }

        var target = nextViewModel.IsAcknowledgeEnabled && nextVisuals.Acknowledge.IsEnabled
            ? nextVisuals.Acknowledge
            : nextVisuals.OpenSource;
        if (!target.IsVisible || !target.IsEnabled)
        {
            return;
        }

        nextVisuals.Row.BringIntoView();
        FocusManager.SetFocusedElement(this, target);
        target.Focus();
        if (forceKeyboardFocus || IsActive || IsKeyboardFocusWithin)
        {
            Keyboard.Focus(target);
        }
    }

    public void UpdateTime(DateTimeOffset nowUtc) => _viewModel.UpdateTime(nowUtc);

    private void UpdateTitle() => Title = _viewModel.WindowTitle;

    public void SetDeliveryReady(ActiveReminderOccurrenceKey key)
    {
        if (!_viewModel.SetDeliveryReady(key))
        {
            return;
        }

        EnsureInitialFocus();
    }

    public void ShowPersistenceFailure(
        ActiveReminderOccurrenceKey key,
        ReminderPersistenceFailureKind kind,
        TimeSpan? retryDelay = null) =>
        _viewModel.ShowPersistenceFailure(key, kind, retryDelay);

    internal void ShowDeliveryFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null) =>
        _viewModel.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Delivery, retryDelay);

    internal void ShowAcknowledgementFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null) =>
        _viewModel.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Acknowledgement, retryDelay);

    internal void ShowSnoozeFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null) =>
        _viewModel.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Snooze, retryDelay);

    internal void ShowCompletionFailure(ActiveReminderOccurrenceKey key, TimeSpan? retryDelay = null) =>
        _viewModel.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Completion, retryDelay);

    public void ShowCustomSnoozeError(ActiveReminderOccurrenceKey key, string message) =>
        _viewModel.ShowCustomSnoozeError(key, message, focusFirstInvalid: true);

    internal bool RequestFirstAcknowledgement() => _viewModel.RequestFirstAcknowledgement();

    internal bool RequestAcknowledgeAll() => _viewModel.RequestAcknowledgeAll();

    internal bool RequestAcknowledgement(ActiveReminderOccurrenceKey key) =>
        _viewModel.RequestAcknowledgement(key);

    internal bool RequestSnooze(
        ActiveReminderOccurrenceKey key,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing = null) =>
        _viewModel.RequestSnooze(key, option, customBeijing);

    internal bool RequestComplete(ActiveReminderOccurrenceKey key) =>
        _viewModel.RequestComplete(key);

    internal bool RequestOpenSource(ActiveReminderOccurrenceKey key) =>
        _viewModel.RequestOpenSource(key);

    internal bool RequestRetry(ActiveReminderOccurrenceKey key) =>
        _viewModel.RequestRetry(key);

    public void CloseWhenEmpty()
    {
        if (_viewModel.EntryCount != 0)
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

    private void ScheduleRenderedProbe(ReminderRowVisuals visuals, ReminderCenterEntryViewModel viewModel)
    {
        if (!_contentRendered || viewModel.IsRendered || visuals.RenderProbeScheduled)
        {
            return;
        }

        visuals.RenderProbeScheduled = true;
        Dispatcher.BeginInvoke(
            DispatcherPriority.Render,
            new Action(() =>
            {
                visuals.RenderProbeScheduled = false;
                if (viewModel.IsRendered ||
                    !_viewModel.Contains(viewModel.Item.Key) ||
                    PresentationSource.FromVisual(visuals.Row) is null)
                {
                    return;
                }

                visuals.Row.UpdateLayout();
                if (visuals.Row.ActualWidth <= 0 || visuals.Row.ActualHeight <= 0)
                {
                    ScheduleRenderedProbe(visuals, viewModel);
                    return;
                }

                if (!viewModel.MarkRendered())
                {
                    return;
                }

                EntryRendered?.Invoke(
                    this,
                    new ReminderCenterEntryEventArgs(viewModel.Item.Key));
                EnsureInitialFocus();
            }));
    }

    private void EnsureInitialFocus()
    {
        // #215：不激活、不抢焦点——只有窗口已被用户激活时才落初始焦点。
        if (_initialFocusAssigned || !IsVisible || !IsActive || _viewModel.EntryCount == 0 || _itemsHost.Children.Count == 0)
        {
            return;
        }

        var firstVisuals = GetRowVisuals(_itemsHost.Children[0]);
        var firstViewModel = _viewModel.Entries[0];
        var target = firstViewModel.IsAcknowledgeEnabled
            ? firstVisuals?.Acknowledge
            : firstVisuals?.OpenSource;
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
        if (_viewModel.EntryCount == 0 || _itemsHost.Children.Count == 0)
        {
            return;
        }

        var firstVisuals = GetRowVisuals(_itemsHost.Children[0]);
        if (firstVisuals is null)
        {
            return;
        }

        Keyboard.Focus(_viewModel.Entries[0].IsAcknowledgeEnabled ? firstVisuals.Acknowledge : firstVisuals.OpenSource);
    }

    private static ReminderRowVisuals? GetRowVisuals(DependencyObject element) =>
        element.GetValue(RowVisualsProperty) as ReminderRowVisuals;

    private ReminderRowVisuals? FindRowVisuals(ActiveReminderOccurrenceKey key)
    {
        var index = _viewModel.IndexOf(key);
        return index >= 0 && index < _itemsHost.Children.Count
            ? GetRowVisuals(_itemsHost.Children[index])
            : null;
    }

    private IEnumerable<ReminderRowVisuals> EnumerateRowVisuals()
    {
        foreach (UIElement child in _itemsHost.Children)
        {
            if (GetRowVisuals(child) is { } visuals)
            {
                yield return visuals;
            }
        }
    }

    private IEnumerable<(ReminderRowVisuals Visuals, ReminderCenterEntryViewModel ViewModel)> EnumerateEntryPairs()
    {
        var count = Math.Min(_itemsHost.Children.Count, _viewModel.EntryCount);
        for (var index = 0; index < count; index++)
        {
            if (GetRowVisuals(_itemsHost.Children[index]) is { } visuals)
            {
                yield return (visuals, _viewModel.Entries[index]);
            }
        }
    }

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
        Func<ReminderRowVisuals?> getVisuals)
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
                    if (IsActive && getVisuals()?.CustomDate is { IsVisible: true, IsEnabled: true } customDate)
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

    private void FocusFirstInvalidCustomSnoozeField(ReminderRowVisuals visuals, ReminderCenterEntryViewModel viewModel)
    {
        if (!viewModel.IsCustomSnoozeVisible)
        {
            return;
        }

        EnsureCustomSnoozeControls(visuals, viewModel);
        Control? target = viewModel.IsCustomDateErrorVisible
            ? visuals.CustomDate
            : viewModel.IsCustomTimeErrorVisible
                ? visuals.CustomTime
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

    private void RestoreFocusToSnoozeButton(ReminderRowVisuals visuals)
    {
        var snooze = visuals.Snooze;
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

    private void ApplyCustomSnoozePresentation(ReminderRowVisuals visuals, ReminderCenterEntryViewModel viewModel)
    {
        if (viewModel.IsCustomSnoozeVisible)
        {
            EnsureCustomSnoozeControls(visuals, viewModel);
            visuals.CustomPanel!.Visibility = Visibility.Visible;
        }
        else if (visuals.CustomPanel is not null)
        {
            visuals.CustomPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void EnsureCustomSnoozeControls(ReminderRowVisuals visuals, ReminderCenterEntryViewModel viewModel)
    {
        if (visuals.CustomPanel is not null)
        {
            return;
        }

        var item = viewModel.Item;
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
                Style = (Style)FindResource("ReminderGhostButton")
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
        visuals.AttachCustomControls(customPanel, customDate, customTime);
        visuals.CustomSnoozeSlot.Child = customPanel;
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
        panel.Children.Add(IconGeometries.CreateStrokedIcon(
            IconGeometries.ChevronDown,
            width: 9,
            height: 6,
            strokeThickness: 1.6,
            strokeKey: "InkBrush",
            margin: new Thickness(6, 1, 0, 0),
            verticalAlignment: VerticalAlignment.Center,
            isHitTestVisible: false));
        return panel;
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

    // 仅持有每条提醒卡片的 WPF 视觉引用与视图回调卸载动作；所有业务与呈现状态唯一归口 ReminderCenterViewModel。
    private sealed class ReminderRowVisuals(
        Border row,
        Button acknowledge,
        Button snooze,
        ContextMenu snoozeMenu,
        Button complete,
        Border customSnoozeSlot,
        Button openSource,
        Action refreshTitleOverflow,
        Action detachVisualHandlers)
    {
        public Border Row { get; } = row;

        public Button Acknowledge { get; } = acknowledge;

        public Button Snooze { get; } = snooze;

        public ContextMenu SnoozeMenu { get; } = snoozeMenu;

        public Button Complete { get; } = complete;

        public Border CustomSnoozeSlot { get; } = customSnoozeSlot;

        public StackPanel? CustomPanel { get; private set; }

        public DatePicker? CustomDate { get; private set; }

        public TextBox? CustomTime { get; private set; }

        public Button OpenSource { get; } = openSource;

        public Action RefreshTitleOverflow { get; } = refreshTitleOverflow;

        public Action DetachVisualHandlers { get; } = detachVisualHandlers;

        public bool RenderProbeScheduled { get; set; }

        public void AttachCustomControls(
            StackPanel customPanel,
            DatePicker customDate,
            TextBox customTime)
        {
            CustomPanel = customPanel;
            CustomDate = customDate;
            CustomTime = customTime;
        }
    }
}
