using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MinminCountdown;

// #361：复选对勾只反馈真实指针勾选；键盘、自动化、Binding 与初始化均直接到位。
internal static class CheckBoxTickMotion
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(CheckBoxTickMotion),
        new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(CheckBoxTickController), typeof(CheckBoxTickMotion), new PropertyMetadata(null));

    private static CheckBoxTickController? ControllerFor(CheckBox check) =>
        (check.Template?.FindName("Tick", check) as FrameworkElement)?.ReadLocalValue(ControllerProperty)
            as CheckBoxTickController;

    internal static bool TakePointerCheck(CheckBox check) => ControllerFor(check)?.TakePointerCheck() == true;

    internal static IDisposable? PlayExitTick(CheckBox check)
    {
        check.ApplyTemplate();
        var controller = ControllerFor(check);
        controller?.Start(animate: true);
        return controller;
    }

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement tick)
        {
            return;
        }

        if (args.NewValue is true && tick.ReadLocalValue(ControllerProperty) is not CheckBoxTickController)
        {
            tick.SetValue(ControllerProperty, new CheckBoxTickController(tick));
        }
        else if (args.NewValue is false && tick.ReadLocalValue(ControllerProperty) is CheckBoxTickController controller)
        {
            controller.Dispose();
            tick.ClearValue(ControllerProperty);
        }
    }

    private sealed class CheckBoxTickController : IDisposable
    {
        private readonly FrameworkElement _tick;
        private readonly ScaleTransform _scale;
        private CheckBox? _checkBox;
        private DoubleAnimation? _scaleAnimation;
        private EventHandler? _completed;
        private bool _pointerInitiated;
        private long _version;

        internal CheckBoxTickController(FrameworkElement tick)
        {
            _tick = tick;
            _tick.RenderTransformOrigin = new Point(0.5, 0.5);
            _scale = EnsureScale(tick);
            _tick.Loaded += OnLoaded;
            _tick.Unloaded += OnUnloaded;
            Attach();
        }

        private void Attach()
        {
            if (_checkBox is not null)
            {
                return;
            }

            _checkBox = _tick.TemplatedParent as CheckBox;
            if (_checkBox is null)
            {
                return;
            }

            _checkBox.PreviewMouseLeftButtonDown += OnPointerDown;
            _checkBox.PreviewMouseLeftButtonUp += OnPointerUp;
            _checkBox.PreviewKeyDown += OnKeyDown;
            _checkBox.LostKeyboardFocus += OnLostKeyboardFocus;
            _checkBox.Checked += OnChecked;
            _checkBox.Unchecked += OnUnchecked;
        }

        private void OnPointerDown(object sender, MouseButtonEventArgs args) => _pointerInitiated = true;
        private void OnKeyDown(object sender, KeyEventArgs args) => _pointerInitiated = false;
        private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args) => _pointerInitiated = false;

        private void OnPointerUp(object sender, MouseButtonEventArgs args)
        {
            // Click/Checked 在 release 路径先消费标志；未形成点击时在后台清空，避免污染后续 Binding。
            _tick.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _pointerInitiated = false));
        }

        private void OnChecked(object sender, RoutedEventArgs args)
        {
            var animate = _pointerInitiated;
            _pointerInitiated = false;
            Start(animate && _checkBox is { IsLoaded: true, IsVisible: true });
        }

        // #354：完成处理与模板可能以任一顺序收到 Checked，只移交一次尚未消费或刚启动的指针反馈。
        internal bool TakePointerCheck()
        {
            if (!_pointerInitiated && _scaleAnimation is null) return false;
            _pointerInitiated = false;
            Complete();
            return true;
        }

        private void OnUnchecked(object sender, RoutedEventArgs args)
        {
            _pointerInitiated = false;
            Complete();
        }

        internal void Start(bool animate)
        {
            var current = _scaleAnimation is not null ? _scale.ScaleX : animate ? 0.65 : 1;
            _version++;
            DetachActiveAnimation();
            ClearClocks();
            var duration = animate ? ResolveDuration() : TimeSpan.Zero;
            if (duration <= TimeSpan.Zero || Math.Abs(current - 1) <= 0.0001)
            {
                Complete();
                return;
            }

            var version = _version;
            _scale.ScaleX = current;
            _scale.ScaleY = current;
            var easing = _tick.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut();
            _scaleAnimation = new DoubleAnimation
            {
                From = current,
                To = 1,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            var scaleYAnimation = new DoubleAnimation
            {
                From = current,
                To = 1,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            _completed = (_, _) =>
            {
                if (version == _version)
                {
                    Complete();
                }
            };
            _scaleAnimation.Completed += _completed;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, _scaleAnimation, HandoffBehavior.SnapshotAndReplace);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnimation, HandoffBehavior.SnapshotAndReplace);
        }

        private TimeSpan ResolveDuration()
        {
            var configured = _tick.TryFindResource("MotionCheckTickDuration") is Duration { HasTimeSpan: true } duration
                ? duration.TimeSpan
                : MotionTokens.CheckTickDuration;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private static ScaleTransform EnsureScale(FrameworkElement tick)
        {
            if (tick.RenderTransform is ScaleTransform { IsFrozen: false } direct)
            {
                return direct;
            }

            if (tick.RenderTransform is TransformGroup group &&
                group.Children.OfType<ScaleTransform>().LastOrDefault() is { IsFrozen: false } existing)
            {
                return existing;
            }

            var scale = new ScaleTransform();
            if (tick.RenderTransform is null || tick.RenderTransform == Transform.Identity)
            {
                tick.RenderTransform = scale;
            }
            else
            {
                var next = tick.RenderTransform is TransformGroup { IsFrozen: false } existingGroup
                    ? existingGroup
                    : tick.RenderTransform is TransformGroup frozenGroup
                        ? frozenGroup.Clone()
                        : new TransformGroup { Children = { tick.RenderTransform.Clone() } };
                next.Children.Add(scale);
                tick.RenderTransform = next;
            }

            return scale;
        }

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            if (!ApplicationTheme.ClientAreaAnimationEnabled && _scaleAnimation is not null)
            {
                Complete();
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs args) => Attach();

        private void OnUnloaded(object sender, RoutedEventArgs args)
        {
            Complete();
            DetachCheckBox();
        }

        private void Complete()
        {
            _version++;
            DetachActiveAnimation();
            ClearClocks();
            _scale.ScaleX = 1;
            _scale.ScaleY = 1;
        }

        private void DetachActiveAnimation()
        {
            if (_scaleAnimation is not null && _completed is not null)
            {
                _scaleAnimation.Completed -= _completed;
            }

            _scaleAnimation = null;
            _completed = null;
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        }

        private void ClearClocks()
        {
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }

        private void DetachCheckBox()
        {
            if (_checkBox is null)
            {
                return;
            }

            _checkBox.PreviewMouseLeftButtonDown -= OnPointerDown;
            _checkBox.PreviewMouseLeftButtonUp -= OnPointerUp;
            _checkBox.PreviewKeyDown -= OnKeyDown;
            _checkBox.LostKeyboardFocus -= OnLostKeyboardFocus;
            _checkBox.Checked -= OnChecked;
            _checkBox.Unchecked -= OnUnchecked;
            _checkBox = null;
            _pointerInitiated = false;
        }

        public void Dispose()
        {
            DetachCheckBox();
            Complete();
            _tick.Loaded -= OnLoaded;
            _tick.Unloaded -= OnUnloaded;
        }
    }
}
