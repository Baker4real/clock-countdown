using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MinminCountdown;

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
