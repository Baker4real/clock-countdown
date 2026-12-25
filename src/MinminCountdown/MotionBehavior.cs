using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MinminCountdown;

/// <summary>
/// Applies the first motion slice to template surfaces without changing layout.
/// The control templates keep their semantic state resources; this behavior only
/// interpolates the resulting brush colors and the surface scale.
/// </summary>
internal static class MotionBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(MotionBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty HoverBackgroundResourceKeyProperty =
        DependencyProperty.RegisterAttached(
            "HoverBackgroundResourceKey",
            typeof(string),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty HoverBorderBrushResourceKeyProperty =
        DependencyProperty.RegisterAttached(
            "HoverBorderBrushResourceKey",
            typeof(string),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty PressedBackgroundResourceKeyProperty =
        DependencyProperty.RegisterAttached(
            "PressedBackgroundResourceKey",
            typeof(string),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CheckedBackgroundResourceKeyProperty =
        DependencyProperty.RegisterAttached(
            "CheckedBackgroundResourceKey",
            typeof(string),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CheckedBorderBrushResourceKeyProperty =
        DependencyProperty.RegisterAttached(
            "CheckedBorderBrushResourceKey",
            typeof(string),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty ControllerProperty =
        DependencyProperty.RegisterAttached(
            "Controller",
            typeof(MotionController),
            typeof(MotionBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty IsCommandActiveProperty = DependencyProperty.RegisterAttached(
        "IsCommandActive", typeof(bool), typeof(MotionBehavior), new PropertyMetadata(false));

    internal static void SetCommandActive(Button button, bool active)
    {
        if ((bool)button.GetValue(IsCommandActiveProperty) == active) return;
        button.SetValue(IsCommandActiveProperty, active);
        // 控制器在 Surface 上写入本地画刷；命令状态变化不能等下一次鼠标移入才刷新。
        if (button.IsLoaded && button.Template?.FindName("InteractionSurface", button) is FrameworkElement host &&
            host.ReadLocalValue(ControllerProperty) is MotionController controller)
        {
            controller.RefreshSelection();
        }
    }

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetHoverBackgroundResourceKey(DependencyObject element, string? value) =>
        element.SetValue(HoverBackgroundResourceKeyProperty, value);

    public static string? GetHoverBackgroundResourceKey(DependencyObject element) =>
        (string?)element.GetValue(HoverBackgroundResourceKeyProperty);

    public static void SetHoverBorderBrushResourceKey(DependencyObject element, string? value) =>
        element.SetValue(HoverBorderBrushResourceKeyProperty, value);

    public static string? GetHoverBorderBrushResourceKey(DependencyObject element) =>
        (string?)element.GetValue(HoverBorderBrushResourceKeyProperty);

    public static void SetPressedBackgroundResourceKey(DependencyObject element, string? value) =>
        element.SetValue(PressedBackgroundResourceKeyProperty, value);

    public static string? GetPressedBackgroundResourceKey(DependencyObject element) =>
        (string?)element.GetValue(PressedBackgroundResourceKeyProperty);

    public static void SetCheckedBackgroundResourceKey(DependencyObject element, string? value) =>
        element.SetValue(CheckedBackgroundResourceKeyProperty, value);

    public static string? GetCheckedBackgroundResourceKey(DependencyObject element) =>
        (string?)element.GetValue(CheckedBackgroundResourceKeyProperty);

    public static void SetCheckedBorderBrushResourceKey(DependencyObject element, string? value) =>
        element.SetValue(CheckedBorderBrushResourceKeyProperty, value);

    public static string? GetCheckedBorderBrushResourceKey(DependencyObject element) =>
        (string?)element.GetValue(CheckedBorderBrushResourceKeyProperty);

    internal static void SetInputForValidation(FrameworkElement templateHost, bool isMouseOver, bool isPressed)
    {
        ApplicationTheme.EnsureMotionValidationContext();
        if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation ||
            templateHost.ReadLocalValue(ControllerProperty) is not MotionController controller)
        {
            throw new InvalidOperationException("动效输入验证需要偏好作用域和已附加的生产模板控制器。");
        }

        controller.SetInputForValidation(isMouseOver, isPressed);
    }

    internal static void ClearInputForValidation(FrameworkElement templateHost)
    {
        ApplicationTheme.EnsureMotionValidationContext();
        if (templateHost.ReadLocalValue(ControllerProperty) is MotionController controller)
        {
            controller.ClearInputForValidation();
        }
    }

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement element)
        {
            return;
        }

        if (args.NewValue is true)
        {
            var controller = new MotionController(element);
            element.SetValue(ControllerProperty, controller);
            controller.Attach();
        }
        else if (element.ReadLocalValue(ControllerProperty) is MotionController controller)
        {
            controller.Detach();
            element.ClearValue(ControllerProperty);
        }
    }

    private sealed class MotionController
    {
        private readonly FrameworkElement _host;
        private Control? _control;
        private Border? _surface;
        private DependencyPropertyDescriptor? _pressedDescriptor;
        private DependencyPropertyDescriptor? _checkedDescriptor;
        private long _stateVersion;
        private bool _attached;
        private (bool IsMouseOver, bool IsPressed)? _validationInput;

        public MotionController(FrameworkElement host)
        {
            _host = host;
        }

        public void SetInputForValidation(bool isMouseOver, bool isPressed)
        {
            if (!_attached || _control is null || _surface is null)
            {
                throw new InvalidOperationException("动效验证模板尚未加载。");
            }

            _validationInput = (isMouseOver, isPressed);
            OnStateChanged(_host, EventArgs.Empty);
        }

        public void ClearInputForValidation()
        {
            _validationInput = null;
            OnStateChanged(_host, EventArgs.Empty);
        }

        private bool IsMouseOver => _validationInput?.IsMouseOver ?? _control?.IsMouseOver == true;

        private bool IsPressed => _validationInput?.IsPressed ?? _control is ButtonBase { IsPressed: true };

        public void Attach()
        {
            _host.Loaded += OnLoaded;
            _host.Unloaded += OnUnloaded;
            _host.IsVisibleChanged += OnVisibleChanged;
            if (_host.IsLoaded)
            {
                ResolveAndApply();
            }
        }

        public void Detach()
        {
            _host.Loaded -= OnLoaded;
            _host.Unloaded -= OnUnloaded;
            _host.IsVisibleChanged -= OnVisibleChanged;
            DetachFromControl();
        }

        private void OnLoaded(object sender, RoutedEventArgs args) => ResolveAndApply();

        private void OnUnloaded(object sender, RoutedEventArgs args) => DetachFromControl();

        private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (args.NewValue is false && _surface is not null)
            {
                _stateVersion++;
                ApplyState(
                    CurrentBrush(_surface.Background),
                    CurrentBrush(_surface.BorderBrush),
                    CurrentScale(_surface),
                    animateColors: false,
                    animateScale: false);
            }
        }

        private void ResolveAndApply()
        {
            if (_attached)
            {
                return;
            }

            if (_host.TemplatedParent is not Control control ||
                control.Template is not { } template)
            {
                return;
            }

            var surface = template.FindName("Surface", control) as Border;
            if (surface is null)
            {
                surface = template.FindName("Box", control) as Border;
            }

            if (surface is null)
            {
                return;
            }

            _control = control;
            _surface = surface;
            _pressedDescriptor = DependencyPropertyDescriptor.FromProperty(
                ButtonBase.IsPressedProperty,
                typeof(ButtonBase));
            _checkedDescriptor = DependencyPropertyDescriptor.FromProperty(
                ToggleButton.IsCheckedProperty,
                typeof(ToggleButton));
            control.MouseEnter += OnMouseEnter;
            control.MouseLeave += OnMouseLeave;
            control.IsEnabledChanged += OnEnabledChanged;
            if (control is ButtonBase)
            {
                _pressedDescriptor?.AddValueChanged(control, OnStateChanged);
            }

            if (control is ToggleButton)
            {
                _checkedDescriptor?.AddValueChanged(control, OnCheckedChanged);
            }

            _attached = true;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            ApplyState(
                CurrentBrush(surface.Background),
                CurrentBrush(surface.BorderBrush),
                CurrentScale(surface),
                animateColors: false);
        }

        private void DetachFromControl()
        {
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _stateVersion++;
            if (_control is not null)
            {
                _control.MouseEnter -= OnMouseEnter;
                _control.MouseLeave -= OnMouseLeave;
                _control.IsEnabledChanged -= OnEnabledChanged;
                _pressedDescriptor?.RemoveValueChanged(_control, OnStateChanged);
                _checkedDescriptor?.RemoveValueChanged(_control, OnCheckedChanged);
            }

            _pressedDescriptor = null;
            _checkedDescriptor = null;
            _control = null;
            _surface = null;
            _attached = false;
        }

        private void OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs args) =>
            OnStateChanged(sender, EventArgs.Empty);

        private void OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs args) =>
            OnStateChanged(sender, EventArgs.Empty);

        private void OnCheckedChanged(object? sender, EventArgs args) => RefreshSelection();

        public void RefreshSelection()
        {
            if (_control is null || _surface is null)
            {
                return;
            }

            // Selection changes the template's foreground immediately. Match
            // its surface in the same turn so white selected text never sits
            // on a fading pale fill, or dark unselected text on the old pink.
            _stateVersion++;
            ApplyState(
                CurrentBrush(_surface.Background),
                CurrentBrush(_surface.BorderBrush),
                CurrentScale(_surface),
                animateColors: false);
        }

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            _stateVersion++;
            if (_surface is not null)
                ApplyState(CurrentBrush(_surface.Background), CurrentBrush(_surface.BorderBrush),
                    CurrentScale(_surface), animateColors: false);
        }

        private void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (!ApplicationTheme.HighContrastEnabled) return;
            // IsEnabledChanged is raised before template triggers finish updating
            // the control brushes. Read them at Render priority, then replace the
            // surface's local animation values without interpolating old colors.
            var version = ++_stateVersion;
            _host.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                if (version == _stateVersion) OnPaletteChanged(sender, EventArgs.Empty);
            }));
        }

        private void OnStateChanged(object? sender, EventArgs args)
        {
            if (_control is null || _surface is null)
            {
                return;
            }

            var version = ++_stateVersion;
            var currentBackground = CurrentBrush(_surface.Background);
            var currentBorder = CurrentBrush(_surface.BorderBrush);
            var currentScale = CurrentScale(_surface);
            _host.Dispatcher.BeginInvoke(
                DispatcherPriority.Render,
                new Action(() =>
                {
                    if (version == _stateVersion && _control is not null && _surface is not null)
                    {
                        ApplyState(currentBackground, currentBorder, currentScale);
                    }
                }));
        }

        private void ApplyState(
            Brush? currentBackground,
            Brush? currentBorder,
            double currentScale,
            bool animateColors = true,
            bool animateScale = true)
        {
            if (_control is null || _surface is null)
            {
                return;
            }

            var commandActive = (bool)_control.GetValue(IsCommandActiveProperty);
            var targetBackground = ResolveTargetBrush(
                commandActive ? null : GetHoverBackgroundResourceKey(_host) ?? "CardAltBrush",
                GetPressedBackgroundResourceKey(_host),
                GetCheckedBackgroundResourceKey(_host),
                _control.Background);
            var targetBorder = ResolveTargetBrush(
                commandActive ? "ActiveHoverBrush" : GetHoverBorderBrushResourceKey(_host) ?? "ActiveHoverBrush",
                null,
                GetCheckedBorderBrushResourceKey(_host),
                _control.BorderBrush);
            var onlyArrowMotion = DisclosureMotion.GetOnlyArrowMotion(_control);
            if (onlyArrowMotion)
            {
                targetBackground = _control.Background ?? Brushes.Transparent;
                targetBorder = _control.BorderBrush ?? Brushes.Transparent;
            }
            var isPressed = IsPressed;
            var colorDuration = animateColors && !onlyArrowMotion
                ? ResolveMotionDuration(
                    isPressed ? "MotionPressDuration" : "MotionHoverDuration",
                    isPressed ? MotionTokens.PressDuration : MotionTokens.HoverDuration)
                : TimeSpan.Zero;
            var version = _stateVersion;
            var easing = ResolveMotionEasing();
            AnimateBrush(
                _surface,
                Border.BackgroundProperty,
                currentBackground,
                targetBackground,
                colorDuration,
                easing,
                version);
            if (!FocusVisualState.GetHostDrawsFocus(_control))
            {
                AnimateBrush(
                    _surface,
                    Border.BorderBrushProperty,
                    currentBorder,
                    targetBorder,
                    colorDuration,
                    easing,
                    version);
            }

            var scale = EnsureScaleTransform(_surface);
            var targetScale = isPressed && !onlyArrowMotion ? 0.97 : 1;
            AnimateScale(
                scale,
                currentScale,
                targetScale,
                animateScale ? ResolveMotionDuration("MotionPressDuration", MotionTokens.PressDuration) : TimeSpan.Zero,
                easing,
                version);
        }

        private TimeSpan ResolveMotionDuration(string key, TimeSpan fallback)
        {
            var configured = _control?.TryFindResource(key) is Duration duration && duration.HasTimeSpan
                ? duration.TimeSpan
                : fallback;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private IEasingFunction ResolveMotionEasing() =>
            _control?.TryFindResource("MotionEaseOut") as IEasingFunction ??
            MotionTokens.CreateEaseOut();

        private Brush ResolveTargetBrush(
            string? hoverKey,
            string? pressedKey,
            string? checkedKey,
            Brush? normal)
        {
            var control = _control;
            if (control is null || (ApplicationTheme.HighContrastEnabled && !control.IsEnabled))
            {
                return normal ?? Brushes.Transparent;
            }

            var key = IsPressed &&
                      !string.IsNullOrWhiteSpace(pressedKey)
                ? pressedKey
                : control is ToggleButton { IsChecked: true } &&
                  !string.IsNullOrWhiteSpace(checkedKey)
                    ? checkedKey
                    : IsMouseOver && !string.IsNullOrWhiteSpace(hoverKey)
                        ? hoverKey
                        : null;
            return (key is not null ? control.TryFindResource(key) as Brush : normal) ??
                Brushes.Transparent;
        }

        private void AnimateBrush(
            Border surface,
            DependencyProperty property,
            Brush? current,
            Brush target,
            TimeSpan duration,
            IEasingFunction easing,
            long version)
        {
            surface.BeginAnimation(property, null);
            surface.SetValue(property, target);
            if (duration <= TimeSpan.Zero || current is not { } from || BrushesEqual(from, target))
            {
                return;
            }

            var animation = new BrushColorAnimation
            {
                From = from,
                To = target,
                Duration = new Duration(duration),
                EasingFunction = easing,
                FillBehavior = FillBehavior.Stop
            };
            animation.Completed += (_, _) =>
            {
                if (_stateVersion == version && ReferenceEquals(_surface, surface))
                {
                    surface.BeginAnimation(property, null);
                }
            };
            surface.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        }

        private static bool BrushesEqual(Brush first, Brush second) =>
            ReferenceEquals(first, second) ||
            (first is SolidColorBrush a && second is SolidColorBrush b && a.Color == b.Color) ||
            (first is LinearGradientBrush gradient && second is LinearGradientBrush target &&
             gradient.StartPoint == target.StartPoint && gradient.EndPoint == target.EndPoint &&
             gradient.GradientStops.Select(stop => (stop.Offset, stop.Color)).SequenceEqual(
                 target.GradientStops.Select(stop => (stop.Offset, stop.Color))));

        private void AnimateScale(
            ScaleTransform scale,
            double current,
            double target,
            TimeSpan duration,
            IEasingFunction easing,
            long version)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = target;
            scale.ScaleY = target;
            if (duration <= TimeSpan.Zero || Math.Abs(current - target) < 0.0001)
            {
                return;
            }

            var animX = new DoubleAnimation
            {
                From = current,
                To = target,
                Duration = new Duration(duration),
                EasingFunction = easing,
                FillBehavior = FillBehavior.Stop
            };
            var animY = new DoubleAnimation
            {
                From = current,
                To = target,
                Duration = new Duration(duration),
                EasingFunction = easing,
                FillBehavior = FillBehavior.Stop
            };
            animX.Completed += (_, _) =>
            {
                if (_stateVersion == version)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                }
            };
            animY.Completed += (_, _) =>
            {
                if (_stateVersion == version)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animX, HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animY, HandoffBehavior.SnapshotAndReplace);
        }

        private static ScaleTransform EnsureScaleTransform(Border surface)
        {
            if (surface.RenderTransform is ScaleTransform scale && !scale.IsFrozen)
            {
                return scale;
            }

            var clone = surface.RenderTransform is ScaleTransform existing
                ? existing.Clone()
                : new ScaleTransform(1, 1);
            surface.RenderTransform = clone;
            return clone;
        }

        private static Brush? CurrentBrush(Brush? brush) => brush;

        private static double CurrentScale(Border surface) =>
            surface.RenderTransform is ScaleTransform scale ? scale.ScaleX : 1;
    }

    private sealed class BrushColorAnimation : AnimationTimeline
    {
        public static readonly DependencyProperty FromProperty =
            DependencyProperty.Register(
                nameof(From),
                typeof(Brush),
                typeof(BrushColorAnimation),
                new PropertyMetadata(Brushes.Transparent));

        public static readonly DependencyProperty ToProperty =
            DependencyProperty.Register(
                nameof(To),
                typeof(Brush),
                typeof(BrushColorAnimation),
                new PropertyMetadata(Brushes.Transparent));

        public static readonly DependencyProperty EasingFunctionProperty =
            DependencyProperty.Register(
                nameof(EasingFunction),
                typeof(IEasingFunction),
                typeof(BrushColorAnimation),
                new PropertyMetadata(null));

        public Brush From
        {
            get => (Brush)GetValue(FromProperty);
            set => SetValue(FromProperty, value);
        }

        public Brush To
        {
            get => (Brush)GetValue(ToProperty);
            set => SetValue(ToProperty, value);
        }

        public IEasingFunction? EasingFunction
        {
            get => (IEasingFunction?)GetValue(EasingFunctionProperty);
            set => SetValue(EasingFunctionProperty, value);
        }

        public override Type TargetPropertyType => typeof(Brush);

        protected override Freezable CreateInstanceCore() => new BrushColorAnimation();

        public override object GetCurrentValue(
            object defaultOriginValue,
            object defaultDestinationValue,
            AnimationClock animationClock)
        {
            var progress = animationClock.CurrentProgress ?? 1;
            if (progress <= 0) return From;
            if (progress >= 1) return To;
            var easedProgress = EasingFunction?.Ease(progress) ?? progress;
            if (From is SolidColorBrush fromSolid && To is SolidColorBrush toSolid)
            {
                return new SolidColorBrush(LerpColor(fromSolid.Color, toSolid.Color, easedProgress));
            }

            if (From is not LinearGradientBrush && To is not LinearGradientBrush)
            {
                return To;
            }

            var geometry = To as LinearGradientBrush ?? (LinearGradientBrush)From;
            var result = new LinearGradientBrush
            {
                StartPoint = geometry.StartPoint,
                EndPoint = geometry.EndPoint,
                MappingMode = geometry.MappingMode,
                SpreadMethod = geometry.SpreadMethod,
                ColorInterpolationMode = geometry.ColorInterpolationMode,
                Opacity = From.Opacity + ((To.Opacity - From.Opacity) * easedProgress)
            };
            for (var index = 0; index < geometry.GradientStops.Count; index++)
            {
                var offset = geometry.GradientStops[index].Offset;
                result.GradientStops.Add(new GradientStop(
                    LerpColor(ColorAt(From, index, offset, geometry.GradientStops.Count),
                        ColorAt(To, index, offset, geometry.GradientStops.Count), easedProgress),
                    offset));
            }
            return result;
        }

        private static Color ColorAt(Brush brush, int index, double offset, int targetStopCount)
        {
            if (brush is SolidColorBrush solid) return solid.Color;
            var gradient = (LinearGradientBrush)brush;
            if (gradient.GradientStops.Count == targetStopCount)
            {
                return gradient.GradientStops[index].Color;
            }

            var ordered = gradient.GradientStops.OrderBy(stop => stop.Offset).ToArray();
            if (ordered.Length == 0) return Colors.Transparent;
            if (offset <= ordered[0].Offset) return ordered[0].Color;
            if (offset >= ordered[^1].Offset) return ordered[^1].Color;
            for (var stop = 1; stop < ordered.Length; stop++)
            {
                if (offset > ordered[stop].Offset) continue;
                var span = ordered[stop].Offset - ordered[stop - 1].Offset;
                var progress = span <= 0 ? 1 : (offset - ordered[stop - 1].Offset) / span;
                return LerpColor(ordered[stop - 1].Color, ordered[stop].Color, progress);
            }
            return ordered[^1].Color;
        }

        private static Color LerpColor(Color from, Color to, double progress)
        {
            static byte Lerp(byte from, byte to, double progress) =>
                (byte)Math.Round(from + ((to - from) * progress));
            return Color.FromArgb(
                Lerp(from.A, to.A, progress),
                Lerp(from.R, to.R, progress),
                Lerp(from.G, to.G, progress),
                Lerp(from.B, to.B, progress));
        }
    }
}
