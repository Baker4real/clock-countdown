using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MinminCountdown;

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
