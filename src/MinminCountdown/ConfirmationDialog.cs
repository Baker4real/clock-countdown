using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

internal sealed class ConfirmationDialog : Wpf.Ui.Controls.MessageBox
{
    private static ResourceDictionary? _sharedWpfUiResources;
    private Style? _dayCancelStyle;
    private Style? _dayConfirmStyle;
    private bool _systemContrastApplied;
    private readonly bool _dangerConfirmation;
    private SilentDecorativeBorder? _semanticIcon;

    internal void ApplyTheme()
    {
        if (_semanticIcon is not null)
        {
            _semanticIcon.Visibility = ApplicationTheme.HighContrastEnabled
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        // 局部别名复制的是画刷实例；由共享字典随 PaletteChanged 统一重取，此处补齐按钮系统对比度样式。
        if (_sharedWpfUiResources is not null)
        {
            ApplyThemeAliases(_sharedWpfUiResources);
        }
        if (CancelButton is null || ConfirmButton is null)
        {
            return;
        }

        if (_systemContrastApplied != ApplicationTheme.HighContrastEnabled)
        {
            if (ApplicationTheme.HighContrastEnabled)
            {
                _dayCancelStyle = CancelButton.Style;
                _dayConfirmStyle = ConfirmButton.Style;
                CancelButton.Style = (Style)Application.Current.FindResource("SecondaryButton");
                ConfirmButton.Style = (Style)Application.Current.FindResource("PrimaryButton");
            }
            else
            {
                CancelButton.Style = _dayCancelStyle;
                ConfirmButton.Style = _dayConfirmStyle;
            }
            _systemContrastApplied = ApplicationTheme.HighContrastEnabled;
        }

        ApplyDayButtonPresentation();
    }

    private void ApplyDayButtonPresentation()
    {
        if (CancelButton is null || ConfirmButton is null)
        {
            return;
        }

        if (ApplicationTheme.HighContrastEnabled)
        {
            CancelButton.ClearValue(Control.ForegroundProperty);
            ConfirmButton.ClearValue(Control.ForegroundProperty);
            CancelButton.ClearValue(Control.BorderBrushProperty);
            ConfirmButton.ClearValue(Control.BorderBrushProperty);
            CancelButton.ClearValue(FrameworkElement.FocusVisualStyleProperty);
            ConfirmButton.ClearValue(FrameworkElement.FocusVisualStyleProperty);
            return;
        }

        var focusVisual = CreateDayButtonFocusVisualStyle();
        CancelButton.SetResourceReference(Control.ForegroundProperty, "InkBrush");
        CancelButton.SetResourceReference(Control.BorderBrushProperty, "ControlBorderBrush");
        CancelButton.FocusVisualStyle = focusVisual;

        ConfirmButton.SetResourceReference(Control.ForegroundProperty, "MainActionTextBrush");
        ConfirmButton.SetResourceReference(
            Control.BorderBrushProperty,
            _dangerConfirmation ? "DangerBrush" : "MainActionBrush");
        ConfirmButton.FocusVisualStyle = focusVisual;
    }

    private static Style CreateDayButtonFocusVisualStyle()
    {
        var template = new ControlTemplate();
        var ring = new FrameworkElementFactory(typeof(Border));
        ring.SetValue(FrameworkElement.MarginProperty, new Thickness(-3));
        ring.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetResourceReference(Border.BorderBrushProperty, "MainActionFocusBrush");
        ring.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        ring.SetValue(UIElement.IsHitTestVisibleProperty, false);
        template.VisualTree = ring;
        var style = new Style();
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    internal Button CancelButton { get; private set; } = null!;
    internal Button ConfirmButton { get; private set; } = null!;
    internal TextBlock BodyText { get; private set; } = null!;
    internal ScrollViewer BodyScroller { get; private set; } = null!;

    public ConfirmationDialog(
        Window owner,
        string title,
        string message,
        string confirmText = "确认删除",
        string confirmStyleKey = "DangerButton")
        : this(owner, title, message, confirmText, confirmStyleKey, dwmChromeHost: null)
    {
    }

    internal ConfirmationDialog(
        Window owner,
        string title,
        string message,
        string confirmText,
        string confirmStyleKey,
        IDwmWindowChromeHost? dwmChromeHost)
    {
        _dangerConfirmation = string.Equals(confirmStyleKey, "DangerButton", StringComparison.Ordinal);
        // #205/#314：WPF-UI 资源字典进程内只构建一次并在确认框实例间共享；始终留在
        // 确认框窗口级 Resources，不触碰 Application.Current.Resources。
        Resources = GetSharedWpfUiResources();
        // Implicit styles are keyed by the exact control type; this subclass
        // therefore applies WPF-UI's MessageBox style explicitly while keeping
        // the style and all merged dictionaries local to this window.
        Style = (Style)FindResource(typeof(Wpf.Ui.Controls.MessageBox));
        Owner = owner;
        Title = title;
        Width = 390;
        var availableHeight = MonitorWorkAreaResolver.ResolveForWindow(owner).WorkAreaDip.Height - 48;
        var maxDialogHeight = Math.Min(420, Math.Max(260, availableHeight));
        MinHeight = 230;
        MaxWidth = 390;
        MaxHeight = maxDialogHeight;
        Height = double.NaN;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowWorkAreaGeometry.TrackChanges(this, () => WindowWorkAreaGeometry.Fit(this,
            MonitorWorkAreaResolver.ResolveForWindow(this).WorkAreaDip, 18));
        WindowStyle = WindowStyle.None;
        DwmWindowChrome.ConfigureOpaqueBorderlessChrome(this);
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = false;
        SetResourceReference(BackgroundProperty, "BackgroundBrush");
        SetResourceReference(ForegroundProperty, "InkBrush");

        // WPF-UI MessageBox 的 Primary 按钮默认响应 Enter；把它承载为「取消」后，
        // Enter 与 Esc 都落到安全路径，Secondary 才是唯一的确认路径。
        PrimaryButtonText = "取消";
        PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
        IsPrimaryButtonEnabled = true;
        SecondaryButtonText = confirmText;
        SecondaryButtonAppearance = _dangerConfirmation
            ? Wpf.Ui.Controls.ControlAppearance.Danger
            : Wpf.Ui.Controls.ControlAppearance.Primary;
        IsSecondaryButtonEnabled = true;
        CloseButtonText = string.Empty;
        IsCloseButtonEnabled = false;

        var layout = new Grid { Margin = new Thickness(24, 20, 24, 16) };
        layout.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        AutomationProperties.SetAutomationId(layout, "ConfirmationContentRoot");
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        ColorEmojiText.SetText(heading, title);
        AutomationProperties.SetAutomationId(heading, "ConfirmationHeading");
        _semanticIcon = CreateSemanticIcon(_dangerConfirmation);
        var headingRow = new Grid();
        headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headingRow.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(heading, 1);
        headingRow.Children.Add(_semanticIcon);
        headingRow.Children.Add(heading);
        var body = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0),
            Padding = new Thickness(0, 0, 0, 2),
            LineHeight = 24,
            VerticalAlignment = VerticalAlignment.Top
        };
        ColorEmojiText.SetText(body, message);
        body.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        BodyText = body;
        AutomationProperties.SetAutomationId(body, "ConfirmationBody");
        var bodyScroller = new ScrollViewer
        {
            Content = body,
            Margin = new Thickness(0, 14, 0, 12),
            MaxHeight = Math.Max(144, maxDialogHeight - 216),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        if (Application.Current?.TryFindResource(typeof(ScrollBar)) is Style sharedScrollBarStyle)
        {
            bodyScroller.Resources[typeof(ScrollBar)] = sharedScrollBarStyle;
        }
        BodyScroller = bodyScroller;
        AutomationProperties.SetAutomationId(bodyScroller, "ConfirmationBodyScroller");
        Grid.SetRow(bodyScroller, 1);
        layout.Children.Add(headingRow);
        layout.Children.Add(bodyScroller);
        var surface = new Border { Child = layout };
        surface.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
        // #368：DWM 成功时由系统承担圆角/阴影/暖边；失败时只保留这一层圆角内容暖边，消除框套框。
        DwmWindowChrome.AttachSecondaryWindow(
            this,
            surface,
            "PeachLineColor",
            "PeachLineBrush",
            DwmWindowChrome.ConfirmationDialogEvents,
            host: dwmChromeHost,
            fallbackCornerRadius: 8);
        Content = surface;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        Closed += (_, _) => ApplicationTheme.PaletteChanged -= OnPaletteChanged;
    }

    private SilentDecorativeBorder CreateSemanticIcon(bool danger)
    {
        var icon = new SilentDecorativeBorder
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 10, 0),
            CornerRadius = new CornerRadius(11),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Focusable = false,
            Visibility = ApplicationTheme.HighContrastEnabled ? Visibility.Collapsed : Visibility.Visible
        };
        icon.SetResourceReference(Border.BackgroundProperty, danger ? "DangerBrush" : "MainActionBrush");
        AutomationProperties.SetAutomationId(icon, "ConfirmationSemanticIcon");
        if (!danger)
        {
            var check = new WpfPath
            {
                Width = 11,
                Height = 11,
                Data = IconGeometries.Resolve(this, IconGeometries.Checkmark),
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            check.SetResourceReference(WpfPath.StrokeProperty, "MainActionTextBrush");
            icon.Child = check;
            return icon;
        }

        var warning = new Grid { IsHitTestVisible = false };
        var stem = new System.Windows.Shapes.Rectangle
        {
            Width = 2,
            Height = 7,
            RadiusX = 1,
            RadiusY = 1,
            Margin = new Thickness(0, 5, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        stem.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MainActionTextBrush");
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 2,
            Height = 2,
            Margin = new Thickness(0, 0, 0, 4),
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MainActionTextBrush");
        warning.Children.Add(stem);
        warning.Children.Add(dot);
        icon.Child = warning;
        return icon;
    }

    private void OnPaletteChanged(object? sender, EventArgs args) => ApplyTheme();

    // WPF-UI MessageBox intentionally hides Window.Show/ShowDialog/Close and asks
    // consumers to use ShowDialogAsync. The existing product seam is synchronous,
    // so keep that seam while delegating the actual modal loop to WPF-UI.
    public new void Show() => ((Window)this).Show();

    public new bool? ShowDialog()
    {
        var result = ShowDialogAsync().GetAwaiter().GetResult();
        return result switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Secondary => true,
            Wpf.Ui.Controls.MessageBoxResult.Primary => false,
            _ => null
        };
    }

    public new void Close() => ((Window)this).Close();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        // #314：正文已保留标题（ConfirmationHeading），标题栏不再重复显示同一文字；
        // Window.Title 与窗口自动化名称保持不变。
        if (GetTemplateChild("Title") is UIElement templateTitle)
        {
            templateTitle.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnLoaded()
    {
        base.OnLoaded();
        FitToOwnerWorkArea();

        // MessageBox's Loaded handler runs before all TemplateBinding values are
        // observable on the generated button elements. Defer one dispatcher
        // turn, then select by the template's command parameter rather than by
        // translated button text or visual-tree position.
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            new Action(ConfigureTemplateButtons));
    }

    private void FitToOwnerWorkArea()
    {
        if (Owner is null)
        {
            return;
        }

        var workArea = MonitorWorkAreaResolver.ResolveForWindow(Owner).WorkAreaDip;
        WindowWorkAreaGeometry.Fit(this, workArea, 18, centerOnOwner: true);
        MaxWidth = Math.Min(390, Math.Max(MinWidth, workArea.Width - 36));
        MaxHeight = Math.Min(420, Math.Max(MinHeight, workArea.Height - 36));
    }

    private void ConfigureTemplateButtons()
    {
        ApplyTemplate();
        UpdateLayout();

        var buttons = Descendants<Button>(this).ToArray();
        CancelButton = buttons.SingleOrDefault(button =>
            button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton command &&
            command == Wpf.Ui.Controls.MessageBoxButton.Primary)
            ?? throw new InvalidOperationException("WPF-UI 确认框缺少 Primary 取消按钮。");
        ConfirmButton = buttons.SingleOrDefault(button =>
            button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton command &&
            command == Wpf.Ui.Controls.MessageBoxButton.Secondary)
            ?? throw new InvalidOperationException("WPF-UI 确认框缺少 Secondary 确认按钮。");

        // WPF-UI keeps its zero-width Close button registered as an Esc target.
        // Multiple IsCancel buttons make WPF cycle focus instead of clicking,
        // so only the safe Primary action may own the Enter and Esc access keys.
        foreach (var button in buttons.Where(button =>
                     button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton))
        {
            button.IsDefault = ReferenceEquals(button, CancelButton);
            button.IsCancel = ReferenceEquals(button, CancelButton);
        }
        UiAccessibility.Name(CancelButton, "取消");
        UiAccessibility.Name(ConfirmButton, SecondaryButtonText);
        AutomationProperties.SetAutomationId(CancelButton, "ConfirmationCancelButton");
        AutomationProperties.SetAutomationId(ConfirmButton, "ConfirmationConfirmButton");
        ApplyTheme();
        UpdateLayout();
        FitToOwnerWorkArea();
        FocusManager.SetFocusedElement(this, CancelButton);
        if (IsActive)
        {
            Keyboard.Focus(CancelButton);
        }
        else
        {
            CancelButton.Focus();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static ResourceDictionary GetSharedWpfUiResources()
    {
        if (_sharedWpfUiResources is null)
        {
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
            });
            resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            ApplyThemeAliases(resources);
            _sharedWpfUiResources = resources;
            ApplicationTheme.PaletteChanged += OnSharedPaletteChanged;
        }

        return _sharedWpfUiResources;
    }

    private static void OnSharedPaletteChanged(object? sender, EventArgs args)
    {
        if (_sharedWpfUiResources is not null)
        {
            ApplyThemeAliases(_sharedWpfUiResources);
        }
    }

    // WPF-UI resource keys are local aliases of Dusk Blue & Gold semantic
    // tokens. These aliases are intentionally scoped to this dialog Window.
    private static readonly (string WpfUiKey, string ThemeKey)[] ThemeAliases =
    [
        ("MessageBoxBackground", "BackgroundBrush"),
        ("MessageBoxForeground", "InkBrush"),
        ("MessageBoxTopOverlay", "BackgroundBrush"),
        ("MessageBoxSeparatorBorderBrush", "PeachLineBrush"),
        ("ButtonBackground", "CardBrush"),
        ("ButtonBackgroundPointerOver", "CardAltBrush"),
        ("ButtonBackgroundPressed", "OverlayHoverBrush"),
        ("ButtonBorderBrush", "ControlBorderBrush"),
        ("ButtonBorderBrushPointerOver", "BodyBrush"),
        ("ButtonBorderBrushPressed", "ActiveBrush"),
        ("ButtonForeground", "InkBrush"),
        ("ButtonForegroundPointerOver", "InkBrush"),
        ("ButtonForegroundPressed", "InkBrush"),
        ("AccentButtonBackground", "MainActionBrush"),
        ("AccentButtonBackgroundPointerOver", "MainActionHoverBrush"),
        ("AccentButtonBackgroundPressed", "MainEnamelFootBrush"),
        ("AccentButtonForeground", "MainActionTextBrush"),
        ("AccentButtonForegroundPointerOver", "MainActionTextBrush"),
        ("AccentButtonForegroundPressed", "MainActionTextBrush"),
        ("TextOnAccentFillColorPrimaryBrush", "MainActionTextBrush"),
        ("TextOnAccentFillColorSecondaryBrush", "MainActionTextBrush"),
        ("ControlCornerRadius", "RadiusControl"),
        ("PaletteRedColor", "DangerColor")
    ];

    private static void ApplyThemeAliases(ResourceDictionary resources)
    {
        var updates = new List<(string Key, object Value)>(ThemeAliases.Length);
        foreach (var (wpfUiKey, themeKey) in ThemeAliases)
        {
            var value = ApplicationResource(themeKey);
            if (!Equals(resources[wpfUiKey], value))
            {
                updates.Add((wpfUiKey, value));
            }
        }
        if (updates.Count == 0)
        {
            return;
        }

        resources.BeginInit();
        try
        {
            foreach (var (wpfUiKey, value) in updates)
            {
                resources[wpfUiKey] = value;
            }
        }
        finally
        {
            resources.EndInit();
        }
    }

    private static object ApplicationResource(string key) =>
        Application.Current?.TryFindResource(key)
        ?? throw new InvalidOperationException($"缺少确认框主题资源：{key}");
}
