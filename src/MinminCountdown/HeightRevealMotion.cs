using System.Windows;
using System.Windows.Media.Animation;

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
