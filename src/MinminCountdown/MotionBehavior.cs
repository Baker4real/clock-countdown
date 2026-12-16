using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MinminCountdown;

// #361：通用高度裁剪揭示。控制器只拥有呈现状态，业务展开/折叠仍由调用方决定；
// 下游搜索、分组与批量横幅用同一入口，不再各自拼接 Height/Opacity 时钟。
internal static class HeightRevealMotion
{
    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(HeightRevealController), typeof(HeightRevealMotion), new PropertyMetadata(null));

    internal static void SetExpanded(FrameworkElement host, bool expanded, bool immediate = false)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.ReadLocalValue(ControllerProperty) is not HeightRevealController controller)
        {
            controller = new HeightRevealController(host);
            host.SetValue(ControllerProperty, controller);
        }

        controller.SetExpanded(expanded, immediate);
    }

    private sealed class HeightRevealController
    {
        private readonly FrameworkElement _host;
        private DoubleAnimation? _heightAnimation;
        private EventHandler? _completed;
        private bool _targetExpanded;
        private long _version;

        internal HeightRevealController(FrameworkElement host)
        {
            _host = host;
            _host.ClipToBounds = true;
            _host.Unloaded += OnUnloaded;
            _host.IsVisibleChanged += OnVisibleChanged;
        }

        internal void SetExpanded(bool expanded, bool immediate)
        {
            var wasVisible = _host.Visibility == Visibility.Visible;
            var currentHeight = wasVisible ? _host.ActualHeight : 0;
            var currentOpacity = wasVisible ? _host.Opacity : 0;
            _targetExpanded = expanded;
            var version = ++_version;
            DetachActiveAnimation();
            ClearClocks();

            if (expanded)
            {
                _host.Visibility = Visibility.Visible;
                _host.Height = double.NaN;
                _host.Opacity = currentOpacity;
                var targetHeight = MeasureTargetHeight();
                var duration = immediate || !_host.IsLoaded
                    ? TimeSpan.Zero
                    : ResolveDuration("MotionRevealExpandDuration", MotionTokens.RevealExpandDuration);
                if (duration <= TimeSpan.Zero ||
                    (Math.Abs(currentHeight - targetHeight) <= 0.0001 && Math.Abs(currentOpacity - 1) <= 0.0001))
                {
                    Complete(expanded: true);
                    return;
                }

                // 与 Popup 相同：时钟启动前的同步读仍返回当前呈现值；完成回调再写 Auto/1。
                _host.Height = currentHeight;
                _host.Opacity = currentOpacity;
                Start(version, currentHeight, targetHeight, currentOpacity, 1, duration, expanded: true);
            }
            else
            {
                var duration = immediate || !_host.IsLoaded || !wasVisible
                    ? TimeSpan.Zero
                    : ResolveDuration("MotionRevealCollapseDuration", MotionTokens.RevealCollapseDuration);
                if (duration <= TimeSpan.Zero ||
                    (currentHeight <= 0.0001 && currentOpacity <= 0.0001))
                {
                    Complete(expanded: false);
                    return;
                }

                // 收起期间仍可见；只有 130ms 完成回调才把 Visibility 改为 Collapsed。
                _host.Visibility = Visibility.Visible;
                _host.Height = currentHeight;
                _host.Opacity = currentOpacity;
                Start(version, currentHeight, 0, currentOpacity, 0, duration, expanded: false);
            }
        }

        private double MeasureTargetHeight()
        {
            var width = _host.ActualWidth > 0
                ? _host.ActualWidth
                : !double.IsNaN(_host.Width) && !double.IsInfinity(_host.Width) && _host.Width > 0
                    ? _host.Width
                    : double.PositiveInfinity;
            _host.Measure(new Size(width, double.PositiveInfinity));
            return Math.Max(0, _host.DesiredSize.Height);
        }

        private void Start(long version, double fromHeight, double toHeight,
            double fromOpacity, double toOpacity, TimeSpan duration, bool expanded)
        {
            var easing = _host.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut();
            _heightAnimation = new DoubleAnimation
            {
                From = fromHeight,
                To = toHeight,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            var opacityAnimation = new DoubleAnimation
            {
                From = fromOpacity,
                To = toOpacity,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            _completed = (_, _) =>
            {
                if (version == _version)
                {
                    Complete(expanded);
                }
            };
            _heightAnimation.Completed += _completed;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            _host.BeginAnimation(FrameworkElement.HeightProperty, _heightAnimation, HandoffBehavior.SnapshotAndReplace);
            _host.BeginAnimation(UIElement.OpacityProperty, opacityAnimation, HandoffBehavior.SnapshotAndReplace);
        }

        private TimeSpan ResolveDuration(string key, TimeSpan fallback)
        {
            var configured = _host.TryFindResource(key) is Duration { HasTimeSpan: true } duration
                ? duration.TimeSpan
                : fallback;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            if (!ApplicationTheme.ClientAreaAnimationEnabled && _heightAnimation is not null)
            {
                Complete(_targetExpanded);
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs args)
        {
            if (_heightAnimation is not null)
            {
                Complete(_targetExpanded);
            }
        }

        private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (args.NewValue is false && _heightAnimation is not null)
            {
                Complete(_targetExpanded);
            }
        }

        private void Complete(bool expanded)
        {
            _version++;
            DetachActiveAnimation();
            ClearClocks();
            _host.ClipToBounds = true;
            if (expanded)
            {
                _host.Visibility = Visibility.Visible;
                _host.Height = double.NaN;
                _host.Opacity = 1;
            }
            else
            {
                _host.Height = 0;
                _host.Opacity = 0;
                _host.Visibility = Visibility.Collapsed;
            }
        }

        private void DetachActiveAnimation()
        {
            if (_heightAnimation is not null && _completed is not null)
            {
                _heightAnimation.Completed -= _completed;
            }

            _heightAnimation = null;
            _completed = null;
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        }

        private void ClearClocks()
        {
            _host.BeginAnimation(FrameworkElement.HeightProperty, null);
            _host.BeginAnimation(UIElement.OpacityProperty, null);
        }
    }
}

internal enum WorkspaceEntryDirection
{
    Forward,
    Backward
}

// #361：双工作区共用的轻柔进入原语。方向是显式导航方向，绝不读取“最近输入设备”。
internal static class WorkspaceEntryMotion
{
    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(WorkspaceEntryController), typeof(WorkspaceEntryMotion), new PropertyMetadata(null));

    internal static void BindPointer(ButtonBase trigger, Action<bool> activate)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(activate);
        var pointerInitiated = false;
        trigger.PreviewMouseLeftButtonDown += (_, _) => pointerInitiated = true;
        trigger.PreviewKeyDown += (_, _) => pointerInitiated = false;
        trigger.LostKeyboardFocus += (_, _) => pointerInitiated = false;
        trigger.Unloaded += (_, _) => pointerInitiated = false;
        trigger.Click += (_, _) =>
        {
            var animate = pointerInitiated;
            pointerInitiated = false;
            activate(animate);
        };
    }

    internal static void Enter(FrameworkElement entering, WorkspaceEntryDirection direction, bool immediate = false)
    {
        ArgumentNullException.ThrowIfNull(entering);
        if (entering.ReadLocalValue(ControllerProperty) is not WorkspaceEntryController controller)
        {
            controller = new WorkspaceEntryController(entering);
            entering.SetValue(ControllerProperty, controller);
        }

        controller.Enter(direction, immediate);
    }

    private sealed class WorkspaceEntryController
    {
        private readonly FrameworkElement _entering;
        private TranslateTransform? _translation;
        private DoubleAnimation? _opacityAnimation;
        private EventHandler? _completed;
        private long _version;

        internal WorkspaceEntryController(FrameworkElement entering)
        {
            _entering = entering;
            _entering.Unloaded += OnUnloaded;
            _entering.IsVisibleChanged += OnVisibleChanged;
        }

        internal void Enter(WorkspaceEntryDirection direction, bool immediate)
        {
            var translation = EnsureTranslation(_entering);
            var wasActive = _opacityAnimation is not null;
            var fromOpacity = wasActive ? _entering.Opacity : 0.35;
            var fromX = wasActive ? translation.X : direction == WorkspaceEntryDirection.Forward ? 4 : -4;
            _version++;
            DetachActiveAnimation();
            ClearClocks();
            var duration = immediate || !_entering.IsLoaded || !_entering.IsVisible
                ? TimeSpan.Zero
                : ResolveDuration();
            if (duration <= TimeSpan.Zero ||
                (Math.Abs(fromOpacity - 1) <= 0.0001 && Math.Abs(fromX) <= 0.0001))
            {
                Complete();
                return;
            }

            var version = _version;
            var easing = _entering.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut();
            _entering.Opacity = fromOpacity;
            translation.X = fromX;
            _opacityAnimation = new DoubleAnimation
            {
                From = fromOpacity,
                To = 1,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            var translationAnimation = new DoubleAnimation
            {
                From = fromX,
                To = 0,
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
            _opacityAnimation.Completed += _completed;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            _entering.BeginAnimation(UIElement.OpacityProperty, _opacityAnimation, HandoffBehavior.SnapshotAndReplace);
            translation.BeginAnimation(TranslateTransform.XProperty, translationAnimation, HandoffBehavior.SnapshotAndReplace);
        }

        private TimeSpan ResolveDuration()
        {
            var configured = _entering.TryFindResource("MotionWorkspaceEnterDuration") is Duration { HasTimeSpan: true } duration
                ? duration.TimeSpan
                : MotionTokens.WorkspaceEnterDuration;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private TranslateTransform EnsureTranslation(FrameworkElement entering)
        {
            if (_translation is not null && ReferenceEquals(_translation, FindTranslation(entering)))
            {
                return _translation;
            }

            if (FindTranslation(entering) is { IsFrozen: false } existing)
            {
                _translation = existing;
                return existing;
            }

            var translation = new TranslateTransform();
            if (entering.RenderTransform is null || entering.RenderTransform == Transform.Identity)
            {
                entering.RenderTransform = translation;
            }
            else
            {
                var group = entering.RenderTransform is TransformGroup { IsFrozen: false } existingGroup
                    ? existingGroup
                    : entering.RenderTransform is TransformGroup frozenGroup
                        ? frozenGroup.Clone()
                        : new TransformGroup { Children = { entering.RenderTransform.Clone() } };
                group.Children.Add(translation);
                entering.RenderTransform = group;
            }

            _translation = translation;
            return translation;
        }

        private static TranslateTransform? FindTranslation(FrameworkElement entering) =>
            entering.RenderTransform is TranslateTransform direct
                ? direct
                : entering.RenderTransform is TransformGroup group
                    ? group.Children.OfType<TranslateTransform>().LastOrDefault()
                    : null;

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            if (!ApplicationTheme.ClientAreaAnimationEnabled && _opacityAnimation is not null)
            {
                Complete();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs args)
        {
            if (_opacityAnimation is not null)
            {
                Complete();
            }
        }

        private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (args.NewValue is false && _opacityAnimation is not null)
            {
                Complete();
            }
        }

        private void Complete()
        {
            _version++;
            DetachActiveAnimation();
            ClearClocks();
            _entering.Opacity = 1;
            if (_translation is not null)
            {
                _translation.X = 0;
            }
        }

        private void DetachActiveAnimation()
        {
            if (_opacityAnimation is not null && _completed is not null)
            {
                _opacityAnimation.Completed -= _completed;
            }

            _opacityAnimation = null;
            _completed = null;
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        }

        private void ClearClocks()
        {
            _entering.BeginAnimation(UIElement.OpacityProperty, null);
            _translation?.BeginAnimation(TranslateTransform.XProperty, null);
        }
    }
}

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

// #253：展开箭头只表达低频指针操作的状态反馈。输入接线和角度过渡放在一起；键盘与程序移交不进入动效。
// 两个现有展开入口共用短按压时长、缓出和可中断 RenderTransform，不给面板高度或业务布局挂动画。
internal static class DisclosureMotion
{
    private static readonly DependencyProperty OnlyArrowMotionProperty = DependencyProperty.RegisterAttached(
        "OnlyArrowMotion", typeof(bool), typeof(DisclosureMotion), new PropertyMetadata(false));
    private static readonly DependencyProperty ActiveRotationProperty = DependencyProperty.RegisterAttached(
        "ActiveRotation", typeof(ActiveRotation), typeof(DisclosureMotion), new PropertyMetadata(null));

    internal static void Bind(Button button, Action<bool> activate)
    {
        button.SetValue(OnlyArrowMotionProperty, true);
        var pointerInitiated = false;
        button.PreviewMouseLeftButtonDown += (_, _) => pointerInitiated = true;
        button.PreviewKeyDown += (_, _) => pointerInitiated = false;
        button.LostKeyboardFocus += (_, _) => pointerInitiated = false;
        button.Unloaded += (_, _) => pointerInitiated = false;
        button.Click += (_, _) =>
        {
            var animate = pointerInitiated;
            pointerInitiated = false;
            activate(animate);
        };
    }

    internal static bool GetOnlyArrowMotion(DependencyObject element) =>
        (bool)element.GetValue(OnlyArrowMotionProperty);

    internal static void MoveTo(FrameworkElement owner, RotateTransform rotation, double target, bool animate)
    {
        // 先读当前呈现角度，再取消旧时钟与订阅并写入基础终值；快速反向不会跳回上一端点。
        var current = rotation.Angle;
        if (owner.ReadLocalValue(ActiveRotationProperty) is ActiveRotation active) active.Dispose();
        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        rotation.Angle = target;
        var configured = owner.TryFindResource("MotionPressDuration") is Duration duration && duration.HasTimeSpan
            ? duration.TimeSpan
            : MotionTokens.PressDuration;
        var effective = animate && owner.IsLoaded && owner.IsVisible
            ? ApplicationTheme.GetEffectiveMotionDuration(configured)
            : TimeSpan.Zero;
        if (effective <= TimeSpan.Zero || Math.Abs(current - target) <= 0.0001)
        {
            return;
        }

        var animation = new DoubleAnimation
        {
            From = current,
            To = target,
            Duration = new Duration(effective),
            EasingFunction = owner.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut(),
            FillBehavior = FillBehavior.Stop
        };
        var next = new ActiveRotation(owner, rotation, animation);
        owner.SetValue(ActiveRotationProperty, next);
        next.Start();
    }

    // 只有进行中的旋转订阅静态主题通知；完成、即时切换、反向与卸载共用同一清理路径。
    private sealed class ActiveRotation(
        FrameworkElement owner, RotateTransform rotation, DoubleAnimation animation) : IDisposable
    {
        private bool _disposed;

        internal void Start()
        {
            owner.Unloaded += OnUnloaded;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            animation.Completed += OnCompleted;
            rotation.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
        }

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            if (!ApplicationTheme.ClientAreaAnimationEnabled) Dispose();
        }

        private void OnUnloaded(object sender, RoutedEventArgs args) => Dispose();
        private void OnCompleted(object? sender, EventArgs args) => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner.Unloaded -= OnUnloaded;
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            animation.Completed -= OnCompleted;
            // MoveTo 已经写好目标基础值，移除时钟即落到该值，不重启动画。
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            owner.ClearValue(ActiveRotationProperty);
        }
    }
}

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

/// <summary>
/// Animates popup surfaces without changing their placement or hit-test bounds.
/// A close request keeps the host open until the exit clock has completed, which
/// lets a rapid reopen reverse the same opacity/translation values in place.
/// </summary>
internal sealed class MotionPopup : Popup
{
    private static readonly CoerceValueCallback? BaseCoerceIsOpen =
        IsOpenProperty.GetMetadata(typeof(Popup)).CoerceValueCallback;

    static MotionPopup()
    {
        IsOpenProperty.OverrideMetadata(typeof(MotionPopup),
            new FrameworkPropertyMetadata(false, null, CoerceIsOpen));
    }

    private static object CoerceIsOpen(DependencyObject owner, object value)
    {
        // Preserve WPF's open-on-load gate before retaining an existing surface
        // for its exit. Hiding and reopening a DatePicker popup would itself
        // turn the owner's IsDropDownOpen request back on via Popup.Opened.
        var requestedOpen = (bool)(BaseCoerceIsOpen?.Invoke(owner, value) ?? value);
        return PopupMotionBehavior.CoerceIsOpen((Popup)owner, requestedOpen);
    }
}

/// <summary>
/// #319：原生 ContextMenu 的动效宿主；在退出过渡期间保持 IsOpen，避免过早销毁弹出层 HWND，
/// 并在键盘打开、Esc 或减弱动画时由 PopupMotionBehavior 即时到位/关闭。
/// </summary>
internal sealed class MotionContextMenu : ContextMenu
{
    private static readonly CoerceValueCallback? BaseCoerceIsOpen =
        IsOpenProperty.GetMetadata(typeof(ContextMenu)).CoerceValueCallback;

    static MotionContextMenu()
    {
        IsOpenProperty.OverrideMetadata(typeof(MotionContextMenu),
            new FrameworkPropertyMetadata(false, null, CoerceIsOpen));
    }

    private static object CoerceIsOpen(DependencyObject owner, object value)
    {
        var requestedOpen = (bool)(BaseCoerceIsOpen?.Invoke(owner, value) ?? value);
        return PopupMotionBehavior.CoerceContextMenuIsOpen((ContextMenu)owner, requestedOpen);
    }
}

internal static class PopupMotionBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(PopupMotionBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty IsToolTipEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsToolTipEnabled",
            typeof(bool),
            typeof(PopupMotionBehavior),
            new PropertyMetadata(false, OnIsToolTipEnabledChanged));

    public static readonly DependencyProperty IsContextMenuEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsContextMenuEnabled",
            typeof(bool),
            typeof(PopupMotionBehavior),
            new PropertyMetadata(false, OnIsContextMenuEnabledChanged));

    private static readonly DependencyProperty ControllerProperty =
        DependencyProperty.RegisterAttached(
            "Controller",
            typeof(PopupMotionController),
            typeof(PopupMotionBehavior),
            new PropertyMetadata(null));

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsToolTipEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsToolTipEnabledProperty, value);

    public static bool GetIsToolTipEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsToolTipEnabledProperty);

    public static void SetIsContextMenuEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsContextMenuEnabledProperty, value);

    public static bool GetIsContextMenuEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsContextMenuEnabledProperty);

    internal static void Attach(Popup popup) => SetIsEnabled(popup, true);

    internal static void AttachContextMenu(ContextMenu menu) => SetIsContextMenuEnabled(menu, true);

    internal static bool IsAttached(Popup? popup) =>
        popup is not null && popup.ReadLocalValue(ControllerProperty) is PopupMotionController;

    internal static bool CoerceIsOpen(Popup popup, bool requestedOpen) =>
        popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller
            ? controller.CoerceIsOpen(requestedOpen)
            : requestedOpen;

    internal static bool CoerceContextMenuIsOpen(ContextMenu menu, bool requestedOpen) =>
        menu.ReadLocalValue(ControllerProperty) is PopupMotionController controller
            ? controller.CoerceIsOpen(requestedOpen)
            : requestedOpen;

    internal static void OpenContextMenu(ContextMenu menu, bool immediate = false)
    {
        if (menu.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestOpen(immediate);
        }
        else if (!menu.IsOpen)
        {
            menu.SetCurrentValue(ContextMenu.IsOpenProperty, true);
        }
    }

    internal static void CloseContextMenu(ContextMenu menu, bool immediate = false)
    {
        if (menu.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestClose(immediate);
        }
        else if (menu.IsOpen)
        {
            menu.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        }
    }

    internal static bool IsContextMenuClosing(ContextMenu? menu) =>
        menu?.ReadLocalValue(ControllerProperty) is PopupMotionController controller &&
        controller.IsClosing;

    internal static void Open(Popup popup) => Open(popup, immediate: false);

    // #242：应用自己处理的键盘路径传 immediate: true。即时打开结束进行中的进入或退出，
    // 直接写入完全不透明、位移 0 的终态；鼠标与原生控件仍走 Open(popup) 的进入过渡。
    internal static void Open(Popup popup, bool immediate)
    {
        if (popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestOpen(immediate);
        }
        else
        {
            SetPopupOpen(popup, true);
        }
    }

    internal static void Close(Popup popup) => Close(popup, immediate: false);

    // #242：即时关闭在调用返回前关闭弹层，不保留退出阶段；进行中的退出也立即结束。
    internal static void Close(Popup popup, bool immediate)
    {
        if (popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestClose(immediate);
        }
        else
        {
            SetPopupOpen(popup, false);
        }
    }

    internal static void Open(ToolTip toolTip)
    {
        if (toolTip.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestOpen();
        }
        else
        {
            toolTip.SetCurrentValue(ToolTip.IsOpenProperty, true);
        }
    }

    internal static void Close(ToolTip toolTip)
    {
        if (toolTip.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestClose();
        }
        else
        {
            toolTip.SetCurrentValue(ToolTip.IsOpenProperty, false);
        }
    }

    internal static void Toggle(Popup popup) => ToggleWithMode(popup, immediate: false);

    internal static void ToggleWithMode(Popup popup, bool immediate)
    {
        if (popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.RequestToggle(immediate);
            return;
        }

        SetPopupOpen(popup, !popup.IsOpen);
    }

    internal static bool IsClosing(Popup? popup) =>
        popup?.ReadLocalValue(ControllerProperty) is PopupMotionController controller &&
        controller.IsClosing;

    internal static string DescribeTransitionForValidation(Popup popup) =>
        popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller
            ? controller.DescribeTransition()
            : "unattached";

    private static void OnIsEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not Popup popup)
        {
            return;
        }

        if (args.NewValue is true)
        {
            if (popup.ReadLocalValue(ControllerProperty) is PopupMotionController)
            {
                return;
            }

            var controller = new PopupMotionController(popup);
            popup.SetValue(ControllerProperty, controller);
            controller.Attach();
        }
        else if (popup.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.Detach();
            popup.ClearValue(ControllerProperty);
        }
    }

    private static void OnIsToolTipEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not ToolTip toolTip)
        {
            return;
        }

        if (args.NewValue is true)
        {
            if (toolTip.ReadLocalValue(ControllerProperty) is PopupMotionController)
            {
                return;
            }

            var controller = new PopupMotionController(toolTip);
            toolTip.SetValue(ControllerProperty, controller);
            controller.Attach();
        }
        else if (toolTip.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.Detach();
            toolTip.ClearValue(ControllerProperty);
        }
    }

    private static void OnIsContextMenuEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not ContextMenu contextMenu)
        {
            return;
        }

        if (args.NewValue is true)
        {
            if (contextMenu.ReadLocalValue(ControllerProperty) is PopupMotionController)
            {
                return;
            }

            var controller = new PopupMotionController(contextMenu);
            contextMenu.SetValue(ControllerProperty, controller);
            controller.Attach();
        }
        else if (contextMenu.ReadLocalValue(ControllerProperty) is PopupMotionController controller)
        {
            controller.Detach();
            contextMenu.ClearValue(ControllerProperty);
        }
    }

    private static void SetPopupOpen(Popup popup, bool value)
    {
        if (popup.IsOpen != value)
        {
            popup.SetCurrentValue(Popup.IsOpenProperty, value);
        }
    }

    private sealed class PopupMotionController : DependencyObject
    {
        private enum TransitionKind
        {
            None,
            Opening,
            Closing
        }

        // #244：弹层表面相对触发点的一侧；定位未完成或两者中心重合时为 Unknown。
        private enum PlacementSide
        {
            Unknown,
            Above,
            Below
        }

        private readonly DependencyObject _owner;
        private readonly bool _isToolTip;
        private readonly bool _isContextMenu;
        // Dependency-property bindings use weak invalidation listeners. A
        // PropertyDescriptor subscription instead roots transient popup owners.
        private static readonly DependencyProperty ObservedIsOpenProperty =
            DependencyProperty.Register("ObservedIsOpen", typeof(bool), typeof(PopupMotionController),
                new PropertyMetadata(false, (owner, _) =>
                    ((PopupMotionController)owner).OnIsOpenChanged(null, EventArgs.Empty)));
        private static readonly DependencyProperty ObservedPlacementTargetProperty =
            DependencyProperty.Register("ObservedPlacementTarget", typeof(UIElement), typeof(PopupMotionController),
                new PropertyMetadata(null, (owner, _) =>
                    ((PopupMotionController)owner).AttachPlacementTarget()));
        private static readonly DependencyProperty ObservedTargetIsOpenProperty =
            DependencyProperty.Register("ObservedTargetIsOpen", typeof(bool), typeof(PopupMotionController),
                new PropertyMetadata(false, (owner, _) =>
                    ((PopupMotionController)owner).OnPlacementTargetOpenChanged(null, EventArgs.Empty)));
        private DependencyObject? _placementTarget;
        private FrameworkElement? _visual;
        private TranslateTransform? _translation;
        private ScaleTransform? _scale;
        private TransitionKind _transition;
        private long _transitionVersion;
        internal string DescribeTransition() =>
            $"version={_transitionVersion},kind={_transition},requested={_requestedOpen},opacity={_visual?.Opacity:R}";
        private bool _suppress;
        private bool _requestedOpen;
        // 最近一次打开或关闭请求是否要求即时；Opened 回调与延后重试沿用它。
        private bool _immediateRequest;
        private bool _hasPresented;
        private bool _attached;
        private bool _restoreDismissOnOutsideClick;
        private bool _restoreContextMenuHitTest;
        // #244：进入从触发点一侧移入、退出朝同一侧收回的位移。弹层在触发点下方为 -4，在上方
        // （含 WPF 翻转）为 +4；定位完成后才判定，无法判定时按下方处理。
        private const double PopupOffset = 4;
        private double _offset = -PopupOffset;

        public PopupMotionController(DependencyObject owner)
        {
            _owner = owner;
            _isToolTip = owner is ToolTip;
            _isContextMenu = owner is ContextMenu;
        }

        public bool IsClosing => _transition == TransitionKind.Closing;

        public void Attach()
        {
            if (_attached)
            {
                return;
            }

            _attached = true;
            _requestedOpen = IsOpen;
            BindingOperations.SetBinding(this, ObservedIsOpenProperty,
                new Binding("IsOpen") { Source = _owner, Mode = BindingMode.OneWay });
            BindingOperations.SetBinding(this, ObservedPlacementTargetProperty,
                new Binding("PlacementTarget") { Source = _owner, Mode = BindingMode.OneWay });
            if (_owner is Popup popup)
            {
                popup.Opened += OnPopupOpened;
                popup.Closed += OnPopupClosed;
            }
            else if (_owner is ToolTip toolTip)
            {
                toolTip.Opened += OnToolTipOpened;
            }
            else if (_owner is ContextMenu contextMenu)
            {
                contextMenu.Opened += OnContextMenuOpened;
                contextMenu.Closed += OnContextMenuClosed;
            }

            AttachPlacementTarget();
            if (_requestedOpen)
            {
                RequestOpen();
            }
        }

        public void Detach()
        {
            if (!_attached)
            {
                return;
            }

            _attached = false;
            _transitionVersion++;
            if (_transition == TransitionKind.Closing && !_requestedOpen)
            {
                // Detaching cancels the queued callback, not the user's close
                // request. Settle it before releasing the visual/capture state.
                CompleteClose();
            }

            BindingOperations.ClearBinding(this, ObservedIsOpenProperty);
            BindingOperations.ClearBinding(this, ObservedPlacementTargetProperty);
            if (_owner is Popup popup)
            {
                popup.Opened -= OnPopupOpened;
                popup.Closed -= OnPopupClosed;
            }
            else if (_owner is ToolTip toolTip)
            {
                toolTip.Opened -= OnToolTipOpened;
            }
            else if (_owner is ContextMenu contextMenu)
            {
                contextMenu.Opened -= OnContextMenuOpened;
                contextMenu.Closed -= OnContextMenuClosed;
            }

            ToolTipChain.Release(this);
            DetachPlacementTarget();
            ClearAnimations();
            _visual = null;
            _translation = null;
            _scale = null;
            if (_owner is MotionPopup popupWithRetainedExit)
            {
                popupWithRetainedExit.CoerceValue(Popup.IsOpenProperty);
            }
            else if (_owner is MotionContextMenu menuWithRetainedExit)
            {
                menuWithRetainedExit.CoerceValue(ContextMenu.IsOpenProperty);
            }

            RestoreCapturePolicy();
        }

        public bool CoerceIsOpen(bool requestedOpen)
        {
            if (_suppress || !_attached)
            {
                return requestedOpen;
            }

            if (requestedOpen)
            {
                if (IsOpen && _transition == TransitionKind.Closing)
                {
                    RequestOpen();
                }

                return true;
            }

            if (!IsOpen)
            {
                return false;
            }

            if (_transition == TransitionKind.Closing)
            {
                return true;
            }

            if (_requestedOpen &&
                ResolveDuration("MotionPopupExitDuration", MotionTokens.PopupExitDuration) > TimeSpan.Zero)
            {
                RequestClose();
                return true;
            }

            return false;
        }

        public void RequestOpen(bool immediate = false)
        {
            // 同一个 ToolTip 在自己退出期间重开仍走从当前值反向续接，不问连开。
            if (_isToolTip && !immediate && _transition == TransitionKind.None)
            {
                immediate = ToolTipChain.OpensImmediately(this);
            }

            _immediateRequest = immediate;
            _requestedOpen = true;
            if (_isContextMenu && IsOpen && _transition == TransitionKind.Closing)
            {
                // ContextMenu 在外部点击后退出 MenuMode；中途重开时保留当前呈现值并重新建立原生 MenuMode。
                var resumeOpacity = _visual?.Opacity ?? 0;
                var resumeY = _translation?.Y ?? _offset;
                var resumeScale = _scale?.ScaleX ?? 0.96;
                RestoreCapturePolicy();
                SetIsOpen(false);
                SetIsOpen(true);
                ResolveVisual();
                if (_visual is not null)
                {
                    SetVisualValues(resumeOpacity, resumeY, resumeScale);
                    _hasPresented = true;
                }
            }
            else if (!IsOpen)
            {
                SetIsOpen(true);
            }

            StartTransition(TransitionKind.Opening);
            RestoreCapturePolicy();
        }

        public void RequestClose(bool immediate = false)
        {
            // Only a live/open request can own an exit transition. A binding
            // may already have closed that host; a never-opened or completed
            // host must stay closed when its trigger receives Escape.
            if (!IsOpen && !_requestedOpen)
            {
                return;
            }

            // A repeated ordinary close keeps the running exit. An immediate
            // close finishes it now.
            if (!immediate && !_requestedOpen && _transition == TransitionKind.Closing)
            {
                return;
            }

            _immediateRequest = immediate;
            _requestedOpen = false;
            var duration = immediate
                ? TimeSpan.Zero
                : ResolveDuration("MotionPopupExitDuration", MotionTokens.PopupExitDuration);
            if (duration <= TimeSpan.Zero)
            {
                CompleteClose();
                SynchronizeTargetCloseRequest();
                return;
            }

            if (!IsOpen)
            {
                // The binding may already have pushed IsOpen=false. Reopen it for
                // this frame so the exit clock owns the visible surface.
                SetIsOpen(true);
            }

            StartTransition(TransitionKind.Closing);
            ReleaseCaptureForExit();
            // The exit already owns the visible surface before the native
            // picker callback can write Popup.IsOpen=false again. An outside
            // close must also make the next trigger click an open request.
            SynchronizeTargetCloseRequest();
        }

        private void ReleaseCaptureForExit()
        {
            if (_owner is Popup { StaysOpen: false } popup)
            {
                // Retaining IsOpen also retains WPF's PopupRoot capture.
                // Let WPF release it while the visible exit surface remains;
                // the next host click must be able to interrupt this exit.
                _restoreDismissOnOutsideClick = true;
                popup.SetCurrentValue(Popup.StaysOpenProperty, true);
            }
            else if (_owner is ContextMenu contextMenu)
            {
                if (ReferenceEquals(System.Windows.Input.Mouse.Captured, contextMenu))
                {
                    System.Windows.Input.Mouse.Capture(null);
                }

                if (contextMenu.IsHitTestVisible)
                {
                    _restoreContextMenuHitTest = true;
                    contextMenu.SetCurrentValue(UIElement.IsHitTestVisibleProperty, false);
                }
            }
        }

        private void RestoreCapturePolicy()
        {
            if (_restoreDismissOnOutsideClick && _owner is Popup popup)
            {
                _restoreDismissOnOutsideClick = false;
                popup.SetCurrentValue(Popup.StaysOpenProperty, false);
            }

            if (_restoreContextMenuHitTest && _owner is ContextMenu contextMenu)
            {
                _restoreContextMenuHitTest = false;
                contextMenu.SetCurrentValue(UIElement.IsHitTestVisibleProperty, true);
            }
        }

        private void SynchronizeTargetCloseRequest()
        {
            if (_placementTarget is DatePicker { IsDropDownOpen: true } datePicker)
            {
                datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, false);
            }
            else if (_placementTarget is ComboBox { IsDropDownOpen: true } comboBox)
            {
                comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            }
        }

        public void RequestToggle(bool immediate = false)
        {
            if (_requestedOpen)
            {
                RequestClose(immediate);
            }
            else
            {
                RequestOpen(immediate);
            }
        }

        private bool IsOpen => _isToolTip
            ? ((ToolTip)_owner).IsOpen
            : _isContextMenu
                ? ((ContextMenu)_owner).IsOpen
                : ((Popup)_owner).IsOpen;

        private void SetIsOpen(bool value)
        {
            if (IsOpen == value)
            {
                return;
            }

            _suppress = true;
            try
            {
                if (_isToolTip)
                {
                    _owner.SetCurrentValue(ToolTip.IsOpenProperty, value);
                }
                else if (_isContextMenu)
                {
                    _owner.SetCurrentValue(ContextMenu.IsOpenProperty, value);
                }
                else
                {
                    _owner.SetCurrentValue(Popup.IsOpenProperty, value);
                }
            }
            finally
            {
                _suppress = false;
            }
        }

        private void OnIsOpenChanged(object? sender, EventArgs args)
        {
            if (_suppress || !_attached)
            {
                return;
            }

            if (IsOpen)
            {
                AttachPlacementTarget();
                RequestOpen();
            }
            else
            {
                RequestClose();
            }
        }

        private void OnPopupOpened(object? sender, EventArgs args) => OnSurfaceOpened();

        // ToolTip 的弹层可能在请求之后才打开（绑定通知顺序或异步建窗）；打开后重新按定位判定方向。
        private void OnToolTipOpened(object sender, RoutedEventArgs args) => OnSurfaceOpened();

        private void OnContextMenuOpened(object sender, RoutedEventArgs args) => OnSurfaceOpened();

        private void OnContextMenuClosed(object sender, RoutedEventArgs args)
        {
            if (!_suppress && _transition != TransitionKind.Closing)
            {
                _requestedOpen = false;
                _hasPresented = false;
                DetachPlacementTarget();
                RestoreCapturePolicy();
            }
        }

        private void OnSurfaceOpened()
        {
            ResolveVisual();
            AttachPlacementTarget();
            if (_requestedOpen && _transition != TransitionKind.Closing)
            {
                StartTransition(TransitionKind.Opening);
            }
        }

        private void OnPopupClosed(object? sender, EventArgs args)
        {
            // Closing is driven from IsOpen above. This callback is deliberately
            // observational so an already-rendered child is never animated only
            // after Popup.Closed has torn down its native surface.
        }

        private void AttachPlacementTarget()
        {
            if (!_attached)
            {
                return;
            }
            DependencyObject? target = _isToolTip
                ? ((ToolTip)_owner).PlacementTarget
                : _isContextMenu
                    ? ((ContextMenu)_owner).PlacementTarget
                    : ((Popup)_owner).PlacementTarget;
            // Template popups can position relative to their template parent
            // without setting PlacementTarget. Observe that owner's request
            // so reopening can interrupt an exit while IsOpen is still true.
            target ??= (_owner as FrameworkElement)?.TemplatedParent;
            if (ReferenceEquals(target, _placementTarget))
            {
                return;
            }

            DetachPlacementTarget();
            _placementTarget = target;
            if (target is ComboBox or DatePicker)
            {
                BindingOperations.SetBinding(this, ObservedTargetIsOpenProperty,
                    new Binding("IsDropDownOpen") { Source = target, Mode = BindingMode.OneWay });
            }
        }

        private void DetachPlacementTarget()
        {
            _placementTarget = null;
            BindingOperations.ClearBinding(this, ObservedTargetIsOpenProperty);
        }

        private void OnPlacementTargetOpenChanged(object? sender, EventArgs args)
        {
            if (_suppress || !_attached)
            {
                return;
            }

            if (_placementTarget is ComboBox comboBox)
            {
                if (comboBox.IsDropDownOpen)
                {
                    RequestOpen();
                }
                else if (!_suppress && _requestedOpen)
                {
                    RequestClose();
                }
            }
            else if (_placementTarget is DatePicker datePicker)
            {
                if (datePicker.IsDropDownOpen)
                {
                    RequestOpen();
                }
                else if (!_suppress && _requestedOpen)
                {
                    RequestClose();
                }
            }
        }

        private void StartTransition(TransitionKind kind)
        {
            ResolveVisual();
            if (_visual is null)
            {
                // Template popups can materialize their child after Opened.
                // The event above retries; a short dispatcher retry covers a
                // binding-created child without changing popup placement.
                var pendingVersion = ++_transitionVersion;
                _transition = kind;
                _owner.Dispatcher.BeginInvoke(
                    DispatcherPriority.Loaded,
                    new Action(() =>
                    {
                        if (pendingVersion == _transitionVersion)
                        {
                            StartTransition(kind);
                        }
                    }));
                return;
            }

            var version = ++_transitionVersion;
            var previous = _transition;
            _transition = kind;
            var translation = EnsureTranslation(_visual);
            var scale = EnsureScale(_visual);
            translation = _translation ?? translation;
            var fromOpacity = _visual.Opacity;
            var fromY = translation.Y;
            var fromScale = scale.ScaleX;
            ClearAnimations();
            UpdateOffsetFromPlacement(kind, settleLayout: kind == TransitionKind.Opening &&
                previous != TransitionKind.Closing);

            if (kind == TransitionKind.Opening &&
                previous != TransitionKind.Closing &&
                (fromOpacity <= 0.001 ||
                    (!_hasPresented && fromOpacity >= 0.999 && Math.Abs(fromY) < 0.001)))
            {
                // 从静止出发：完全透明，停在触发点一侧，并从 0.96 轻微展开。
                fromOpacity = 0;
                fromY = _offset;
                fromScale = 0.96;
            }
            else if (fromY * _offset < 0)
            {
                // 续接途中重新定位换了一侧：只镜像当前位移，不透明度和缩放照常从当前值续接。
                fromY = -fromY;
            }

            if (_isToolTip)
            {
                if (kind == TransitionKind.Closing)
                {
                    ToolTipChain.ExitStarted(this);
                }
                else
                {
                    ToolTipChain.Release(this);
                }
            }

            var targetOpacity = kind == TransitionKind.Opening ? 1 : 0;
            var targetY = kind == TransitionKind.Opening ? 0 : _offset;
            var targetScale = kind == TransitionKind.Opening ? 1 : 0.96;
            var duration = _immediateRequest
                ? TimeSpan.Zero
                : ResolveDuration(
                    kind == TransitionKind.Opening
                        ? "MotionPopupEnterDuration"
                        : "MotionPopupExitDuration",
                    kind == TransitionKind.Opening
                        ? MotionTokens.PopupEnterDuration
                        : MotionTokens.PopupExitDuration);
            var easing = ResolveEasing();
            SetVisualValues(fromOpacity, fromY, fromScale);
            if (duration <= TimeSpan.Zero)
            {
                CompleteTransition(version, kind, targetOpacity, targetY, targetScale);
                return;
            }

            var opacityAnimation = new DoubleAnimation
            {
                From = fromOpacity,
                To = targetOpacity,
                Duration = new Duration(duration),
                EasingFunction = easing
            };
            opacityAnimation.Completed += (_, _) =>
            {
                if (version == _transitionVersion)
                {
                    CompleteTransition(version, kind, targetOpacity, targetY, targetScale, deferClose: true);
                }
            };
            _visual.BeginAnimation(
                UIElement.OpacityProperty,
                opacityAnimation,
                HandoffBehavior.SnapshotAndReplace);
            translation.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation
                {
                    From = fromY,
                    To = targetY,
                    Duration = new Duration(duration),
                    EasingFunction = easing
                },
                HandoffBehavior.SnapshotAndReplace);
            foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            {
                scale.BeginAnimation(
                    property,
                    new DoubleAnimation
                    {
                        From = fromScale,
                        To = targetScale,
                        Duration = new Duration(duration),
                        EasingFunction = easing
                    },
                    HandoffBehavior.SnapshotAndReplace);
            }
        }

        private void CompleteTransition(
            long version,
            TransitionKind kind,
            double targetOpacity,
            double targetY,
            double targetScale,
            bool deferClose = false)
        {
            if (version != _transitionVersion || _visual is null)
            {
                return;
            }

            SetVisualValues(targetOpacity, targetY, targetScale);
            if (kind == TransitionKind.Opening)
            {
                _transition = TransitionKind.None;
                _hasPresented = true;
                return;
            }

            if (!deferClose)
            {
                CompleteClose();
                return;
            }

            // Popup's native hide synchronizes with the compositor. Let the
            // current animation/render tick submit its work before hiding the
            // HWND. Keep Closing until then so a new open request can cancel it.
            _owner.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (_attached && version == _transitionVersion &&
                    !_requestedOpen && _transition == TransitionKind.Closing)
                {
                    CompleteClose();
                }
            }));
        }

        public void CompleteClose()
        {
            // #244：连开按关闭方所有者的 BetweenShowDelay 计时。在关掉弹层之前读：关掉之后放置
            // 目标可能随 ToolTip 服务的清理一起变化。
            var ownerBetweenShowDelay = _isToolTip
                ? ToolTipService.GetBetweenShowDelay(_placementTarget ?? _owner)
                : 0;
            _transitionVersion++;
            _transition = TransitionKind.None;
            _hasPresented = false;
            if (_visual is not null)
            {
                SetVisualValues(0, _offset, 0.96);
            }

            if (IsOpen)
            {
                SetIsOpen(false);
            }

            if (_isToolTip)
            {
                // 退出结束即这个 ToolTip 关闭的时刻。
                ToolTipChain.Closed(this, ownerBetweenShowDelay);
            }

            RestoreCapturePolicy();
        }

        // #244：方向只在定位完成后判定。比较弹层表面与放置目标（没有显式目标时用模板父级）的
        // 纵向中心；两者分属不同 HWND，只比较屏幕坐标。进入前先让排版落定，复用的弹层窗口按新
        // 尺寸重新定位后再判定；无法判定时进入按下方处理，退出沿用进入时的方向。
        private void UpdateOffsetFromPlacement(TransitionKind kind, bool settleLayout)
        {
            var side = ResolvePlacementSide(settleLayout);
            if (side != PlacementSide.Unknown)
            {
                _offset = side == PlacementSide.Above ? PopupOffset : -PopupOffset;
            }
            else if (kind == TransitionKind.Opening)
            {
                _offset = -PopupOffset;
                side = PlacementSide.Below;
            }

            if (kind == TransitionKind.Opening && _visual is not null)
            {
                // #361：缩放在定位完成后锚定可视 Surface；上方（含翻转）从右上角展开。
                _visual.RenderTransformOrigin = side == PlacementSide.Above
                    ? new Point(1, 0)
                    : new Point(0.5, 0);
            }
        }

        private PlacementSide ResolvePlacementSide(bool settleLayout)
        {
            if (_visual is null || _placementTarget is not UIElement target ||
                PresentationSource.FromVisual(_visual) is null ||
                PresentationSource.FromVisual(target) is null)
            {
                return PlacementSide.Unknown;
            }

            if (settleLayout)
            {
                _visual.UpdateLayout();
            }

            var surface = VerticalCenterOnScreen(_visual);
            var anchor = VerticalCenterOnScreen(target);
            if (surface is null || anchor is null || Math.Abs(surface.Value - anchor.Value) < 0.5)
            {
                return PlacementSide.Unknown;
            }

            return surface.Value < anchor.Value ? PlacementSide.Above : PlacementSide.Below;
        }

        private static double? VerticalCenterOnScreen(UIElement element)
        {
            if (PresentationSource.FromVisual(element) is null)
            {
                return null;
            }

            var top = element.PointToScreen(new Point(0, 0)).Y;
            var bottom = element.PointToScreen(new Point(0, element.RenderSize.Height)).Y;
            return (top + bottom) / 2;
        }

        private void ResolveVisual()
        {
            if (_isToolTip)
            {
                _visual = (ToolTip)_owner;
                _translation = null;
                _scale = null;
                return;
            }

            if (_isContextMenu)
            {
                var menu = (ContextMenu)_owner;
                menu.ApplyTemplate();
                _visual = menu.Template?.FindName("Surface", menu) as FrameworkElement ?? menu;
                _translation = null;
                _scale = null;
                return;
            }

            _visual = OverlaySurfaceMaterial.ResolveVisibleSurface((Popup)_owner);
            _translation = null;
            _scale = null;
        }

        private TranslateTransform EnsureTranslation(FrameworkElement visual)
        {
            if (_translation is not null &&
                ReferenceEquals(_translation, FindTranslation(visual)))
            {
                return _translation;
            }

            var existing = FindTranslation(visual);
            if (existing is not null && !existing.IsFrozen)
            {
                _translation = existing;
                return existing;
            }

            var translation = new TranslateTransform();
            if (visual.RenderTransform is null || visual.RenderTransform == Transform.Identity)
            {
                visual.RenderTransform = translation;
            }
            else
            {
                var group = visual.RenderTransform is TransformGroup existingGroup
                    ? existingGroup.Clone()
                    : new TransformGroup
                    {
                        Children = { visual.RenderTransform.Clone() }
                    };
                group.Children.Add(translation);
                visual.RenderTransform = group;
            }

            _translation = translation;
            return translation;
        }

        private static TranslateTransform? FindTranslation(FrameworkElement visual)
        {
            if (visual.RenderTransform is TranslateTransform translation)
            {
                return translation;
            }

            if (visual.RenderTransform is TransformGroup group)
            {
                return group.Children.OfType<TranslateTransform>().LastOrDefault();
            }

            return null;
        }

        private ScaleTransform EnsureScale(FrameworkElement visual)
        {
            if (_scale is not null && ReferenceEquals(_scale, FindScale(visual)))
            {
                return _scale;
            }

            var existing = FindScale(visual);
            if (existing is not null && !existing.IsFrozen)
            {
                _scale = existing;
                _translation = FindTranslation(visual);
                return existing;
            }

            var scale = new ScaleTransform();
            if (visual.RenderTransform is null || visual.RenderTransform == Transform.Identity)
            {
                visual.RenderTransform = scale;
            }
            else
            {
                var group = visual.RenderTransform is TransformGroup { IsFrozen: false } existingGroup
                    ? existingGroup
                    : visual.RenderTransform is TransformGroup frozenGroup
                        ? frozenGroup.Clone()
                        : new TransformGroup { Children = { visual.RenderTransform.Clone() } };
                group.Children.Add(scale);
                visual.RenderTransform = group;
            }

            // EnsureTranslation 可能为组装 TransformGroup 克隆过旧变换；始终重取实际树上的引用。
            _translation = FindTranslation(visual);
            _scale = scale;
            return scale;
        }

        private static ScaleTransform? FindScale(FrameworkElement visual)
        {
            if (visual.RenderTransform is ScaleTransform scale)
            {
                return scale;
            }

            if (visual.RenderTransform is TransformGroup group)
            {
                return group.Children.OfType<ScaleTransform>().LastOrDefault();
            }

            return null;
        }

        private void SetVisualValues(double opacity, double y, double scale)
        {
            if (_visual is null)
            {
                return;
            }

            var translation = EnsureTranslation(_visual);
            var scaleTransform = EnsureScale(_visual);
            translation = _translation ?? translation;
            ClearAnimations();
            _visual.Opacity = opacity;
            translation.Y = y;
            scaleTransform.ScaleX = scale;
            scaleTransform.ScaleY = scale;
        }

        private void ClearAnimations()
        {
            _visual?.BeginAnimation(UIElement.OpacityProperty, null);
            _translation?.BeginAnimation(TranslateTransform.YProperty, null);
            _scale?.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale?.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }

        private TimeSpan ResolveDuration(string key, TimeSpan fallback)
        {
            var source = _visual ?? (FrameworkElement)_owner;
            var configured = source.TryFindResource(key) is Duration duration &&
                duration.HasTimeSpan
                ? duration.TimeSpan
                : fallback;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private IEasingFunction ResolveEasing()
        {
            var source = _visual ?? (FrameworkElement)_owner;
            return source.TryFindResource("MotionEaseOut") as IEasingFunction ??
                MotionTokens.CreateEaseOut();
        }
    }

    // #244：ToolTip 连开的应用级状态与判定。WPF 的 ToolTip 服务按 UI 线程各一份，这里同样按线程
    // 记三件事：最近一次 ToolTip 关闭（退出结束）的时刻、关闭方所有者的 BetweenShowDelay，以及正在
    // 退出的那个 ToolTip（只弱引用，不延长它的生命周期）。各 ToolTip 的控制器在退出开始、退出结束、
    // 重新进入和卸下时通知这里，打开前问这里是否即时出现。
    private static class ToolTipChain
    {
        [ThreadStatic]
        private static long _lastClosedAt;
        [ThreadStatic]
        private static int _lastClosedOwnerBetweenShowDelay;
        [ThreadStatic]
        private static WeakReference<PopupMotionController>? _exiting;

        // 另一个 ToolTip 仍在退出时打开，或上一个 ToolTip 关闭后不到其所有者的 BetweenShowDelay
        // 就打开：即时出现，正在退出的那个立即结束。与 WPF 自己的快速显示一样，看关闭方所有者。
        public static bool OpensImmediately(PopupMotionController opening)
        {
            if (Exiting is { IsClosing: true } exiting && !ReferenceEquals(exiting, opening))
            {
                exiting.CompleteClose();
                return true;
            }

            return _lastClosedAt != 0 &&
                _lastClosedOwnerBetweenShowDelay > 0 &&
                Stopwatch.GetElapsedTime(_lastClosedAt).TotalMilliseconds < _lastClosedOwnerBetweenShowDelay;
        }

        public static void ExitStarted(PopupMotionController toolTip) =>
            _exiting = new WeakReference<PopupMotionController>(toolTip);

        public static void Closed(PopupMotionController toolTip, int ownerBetweenShowDelay)
        {
            _lastClosedAt = Stopwatch.GetTimestamp();
            _lastClosedOwnerBetweenShowDelay = ownerBetweenShowDelay;
            Release(toolTip);
        }

        // 重新进入、关闭或卸下的 ToolTip 不再是正在退出的那个。
        public static void Release(PopupMotionController toolTip)
        {
            if (ReferenceEquals(Exiting, toolTip))
            {
                _exiting = null;
            }
        }

        private static PopupMotionController? Exiting =>
            _exiting is not null && _exiting.TryGetTarget(out var exiting) ? exiting : null;
    }
}

// #306：共享滚动条静止可见宽 4 DIP、悬停命中轨或拖动展开到 10 DIP。
// 仅对 ThumbSurface 的 ScaleTransform 消费 MotionHoverDuration 与 MotionEaseOut，
// 不改布局宽度与 10 DIP 命中轨；快速反向从当前呈现值续接，系统关闭动画时直接到位。
internal static class ScrollBarMotionBehavior
{
    private const double RestingScale = 0.4;
    private const double ExpandedScale = 1.0;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ScrollBarMotionBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.RegisterAttached(
            "IsExpanded",
            typeof(bool),
            typeof(ScrollBarMotionBehavior),
            new PropertyMetadata(false));

    private static readonly DependencyProperty ControllerProperty =
        DependencyProperty.RegisterAttached(
            "Controller",
            typeof(ScrollBarMotionController),
            typeof(ScrollBarMotionBehavior),
            new PropertyMetadata(null));

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsExpanded(DependencyObject element, bool value) =>
        element.SetValue(IsExpandedProperty, value);

    public static bool GetIsExpanded(DependencyObject element) =>
        (bool)element.GetValue(IsExpandedProperty);

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement host)
        {
            return;
        }

        if (args.NewValue is true)
        {
            var controller = new ScrollBarMotionController(host);
            host.SetValue(ControllerProperty, controller);
            controller.Attach();
        }
        else if (host.ReadLocalValue(ControllerProperty) is ScrollBarMotionController controller)
        {
            controller.Detach();
            host.ClearValue(ControllerProperty);
        }
    }

    private sealed class ScrollBarMotionController(FrameworkElement host)
    {
        private ScrollBar? _scrollBar;
        private Thumb? _thumb;
        private Border? _thumbSurface;
        private DependencyPropertyDescriptor? _draggingDescriptor;
        private DependencyPropertyDescriptor? _orientationDescriptor;
        private DoubleAnimation? _activeAnimation;
        private EventHandler? _activeCompletedHandler;
        private long _animationVersion;
        private bool _attached;
        private bool _isPointerOver;
        private bool _isDragging;

        public void Attach()
        {
            host.Loaded += OnLoaded;
            host.Unloaded += OnUnloaded;
            if (host.IsLoaded)
            {
                ResolveAndApply();
            }
        }

        public void Detach()
        {
            host.Loaded -= OnLoaded;
            host.Unloaded -= OnUnloaded;
            DetachFromControl();
        }

        private void OnLoaded(object sender, RoutedEventArgs args) => ResolveAndApply();

        private void OnUnloaded(object sender, RoutedEventArgs args) => DetachFromControl();

        private void ResolveAndApply()
        {
            if (_attached)
            {
                return;
            }

            if (host.TemplatedParent is not ScrollBar scrollBar ||
                scrollBar.Template is not { } template ||
                template.FindName("PART_Track", scrollBar) is not Track { Thumb: { } thumb })
            {
                return;
            }

            _scrollBar = scrollBar;
            _thumb = thumb;
            _draggingDescriptor = DependencyPropertyDescriptor.FromProperty(
                Thumb.IsDraggingProperty,
                typeof(Thumb));
            _orientationDescriptor = DependencyPropertyDescriptor.FromProperty(
                ScrollBar.OrientationProperty,
                typeof(ScrollBar));

            host.MouseEnter += OnMouseEnter;
            host.MouseLeave += OnMouseLeave;
            scrollBar.MouseEnter += OnMouseEnter;
            scrollBar.MouseLeave += OnMouseLeave;
            scrollBar.IsVisibleChanged += OnVisibleOrEnabledChanged;
            scrollBar.IsEnabledChanged += OnVisibleOrEnabledChanged;
            thumb.Loaded += OnThumbLoaded;
            thumb.DragStarted += OnDragStarted;
            thumb.DragCompleted += OnDragCompleted;
            _draggingDescriptor?.AddValueChanged(thumb, OnIsDraggingChanged);
            _orientationDescriptor?.AddValueChanged(scrollBar, OnOrientationChanged);

            _isPointerOver = scrollBar.IsMouseOver || host.IsMouseOver;
            _isDragging = thumb.IsDragging;
            _attached = true;
            ApplyState(animate: false);
        }

        private void DetachFromControl()
        {
            if (_thumbSurface?.RenderTransform is ScaleTransform scale)
            {
                StopActiveAnimation(scale);
            }
            else
            {
                ClearActiveAnimationSubscription();
            }

            host.MouseEnter -= OnMouseEnter;
            host.MouseLeave -= OnMouseLeave;
            if (_scrollBar is not null)
            {
                SetIsExpanded(_scrollBar, false);
                _scrollBar.MouseEnter -= OnMouseEnter;
                _scrollBar.MouseLeave -= OnMouseLeave;
                _scrollBar.IsVisibleChanged -= OnVisibleOrEnabledChanged;
                _scrollBar.IsEnabledChanged -= OnVisibleOrEnabledChanged;
                _orientationDescriptor?.RemoveValueChanged(_scrollBar, OnOrientationChanged);
            }

            if (_thumb is not null)
            {
                _thumb.Loaded -= OnThumbLoaded;
                _thumb.DragStarted -= OnDragStarted;
                _thumb.DragCompleted -= OnDragCompleted;
                _draggingDescriptor?.RemoveValueChanged(_thumb, OnIsDraggingChanged);
            }

            _draggingDescriptor = null;
            _orientationDescriptor = null;
            _thumbSurface = null;
            _thumb = null;
            _scrollBar = null;
            _isPointerOver = false;
            _isDragging = false;
            _attached = false;
        }

        private void OnThumbLoaded(object sender, RoutedEventArgs args) => ApplyState(animate: false);

        private void OnOrientationChanged(object? sender, EventArgs args) => ApplyState(animate: false);

        private void OnVisibleOrEnabledChanged(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (_scrollBar is null || !_scrollBar.IsVisible || !_scrollBar.IsEnabled)
            {
                _isPointerOver = false;
                _isDragging = false;
                ApplyState(animate: false);
            }
        }

        private void OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs args)
        {
            if (_isPointerOver)
            {
                return;
            }

            _isPointerOver = true;
            ApplyState(animate: true);
        }

        private void OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs args)
        {
            if (!_isPointerOver)
            {
                return;
            }

            _isPointerOver = false;
            ApplyState(animate: true);
        }

        private void OnDragStarted(object sender, DragStartedEventArgs args)
        {
            if (_isDragging)
            {
                return;
            }

            _isDragging = true;
            ApplyState(animate: true);
        }

        private void OnDragCompleted(object sender, DragCompletedEventArgs args)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;
            ApplyState(animate: true);
        }

        private void OnIsDraggingChanged(object? sender, EventArgs args)
        {
            var dragging = _thumb?.IsDragging == true;
            if (dragging == _isDragging)
            {
                return;
            }

            _isDragging = dragging;
            ApplyState(animate: true);
        }

        private void OnPaletteChanged(object? sender, EventArgs args)
        {
            if (!ApplicationTheme.ClientAreaAnimationEnabled &&
                _thumbSurface?.RenderTransform is ScaleTransform scale)
            {
                StopActiveAnimation(scale);
            }
        }

        private Border? ResolveThumbSurface(bool isHorizontal)
        {
            if (_thumbSurface is not null)
            {
                return _thumbSurface;
            }

            if (_thumb is null)
            {
                return null;
            }

            _thumb.ApplyTemplate();
            var surface = _thumb.Template?.FindName("ThumbSurface", _thumb) as Border;
            if (surface is null)
            {
                return null;
            }

            _thumbSurface = surface;
            surface.RenderTransformOrigin = isHorizontal ? new Point(0.5, 1) : new Point(1, 0.5);
            var scale = EnsureScaleTransform(surface);
            scale.ScaleX = isHorizontal ? ExpandedScale : RestingScale;
            scale.ScaleY = isHorizontal ? RestingScale : ExpandedScale;
            return surface;
        }

        private void ApplyState(bool animate)
        {
            if (_scrollBar is null)
            {
                return;
            }

            var targetExpanded = _scrollBar.IsEnabled && (_isPointerOver || _isDragging);
            SetIsExpanded(_scrollBar, targetExpanded);

            var isHorizontal = _scrollBar.Orientation == Orientation.Horizontal;
            var surface = ResolveThumbSurface(isHorizontal);
            if (surface is null)
            {
                return;
            }

            surface.RenderTransformOrigin = isHorizontal ? new Point(0.5, 1) : new Point(1, 0.5);
            var scale = EnsureScaleTransform(surface);
            var targetCrossScale = targetExpanded ? ExpandedScale : RestingScale;
            var crossProperty = isHorizontal ? ScaleTransform.ScaleYProperty : ScaleTransform.ScaleXProperty;
            var fixedProperty = isHorizontal ? ScaleTransform.ScaleXProperty : ScaleTransform.ScaleYProperty;

            // 先读当前呈现比例，再取消旧时钟并写入基础终值；快速反向不会跳回起点。
            var currentCrossScale = isHorizontal ? scale.ScaleY : scale.ScaleX;
            StopActiveAnimation(scale);
            scale.SetValue(fixedProperty, ExpandedScale);
            scale.SetValue(crossProperty, targetCrossScale);

            var configured = _scrollBar.TryFindResource("MotionHoverDuration") is Duration duration && duration.HasTimeSpan
                ? duration.TimeSpan
                : MotionTokens.HoverDuration;
            var effective = animate && _scrollBar.IsLoaded && _scrollBar.IsVisible
                ? ApplicationTheme.GetEffectiveMotionDuration(configured)
                : TimeSpan.Zero;
            if (effective <= TimeSpan.Zero || Math.Abs(currentCrossScale - targetCrossScale) <= 0.0001)
            {
                return;
            }

            var version = ++_animationVersion;
            var animation = new DoubleAnimation
            {
                From = currentCrossScale,
                To = targetCrossScale,
                Duration = new Duration(effective),
                EasingFunction = _scrollBar.TryFindResource("MotionEaseOut") as IEasingFunction
                    ?? MotionTokens.CreateEaseOut(),
                FillBehavior = FillBehavior.Stop
            };
            EventHandler completedHandler = (_, _) =>
            {
                if (version == _animationVersion)
                {
                    ClearActiveAnimationSubscription();
                }
            };
            _activeAnimation = animation;
            _activeCompletedHandler = completedHandler;
            animation.Completed += completedHandler;
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            scale.BeginAnimation(crossProperty, animation, HandoffBehavior.SnapshotAndReplace);
        }

        private void StopActiveAnimation(ScaleTransform scale)
        {
            ClearActiveAnimationSubscription();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }

        private void ClearActiveAnimationSubscription()
        {
            _animationVersion++;
            if (_activeAnimation is not null)
            {
                if (_activeCompletedHandler is not null)
                {
                    _activeAnimation.Completed -= _activeCompletedHandler;
                    _activeCompletedHandler = null;
                }

                _activeAnimation = null;
            }

            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        }

        private static ScaleTransform EnsureScaleTransform(Border surface)
        {
            if (surface.RenderTransform is ScaleTransform scale && !scale.IsFrozen)
            {
                return scale;
            }

            var clone = surface.RenderTransform is ScaleTransform existing
                ? existing.Clone()
                : new ScaleTransform(RestingScale, ExpandedScale);
            surface.RenderTransform = clone;
            return clone;
        }
    }
}
