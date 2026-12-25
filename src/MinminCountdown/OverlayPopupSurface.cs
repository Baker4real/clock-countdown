using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MinminCountdown;

// #360：Popup.Child / ContextMenu 模板根仍是动效与命中宿主；Margin 是它外围的透明安全槽。
// 后续定位与动效通过这里的公开内部 seam 区分可视 Surface 和包含安全槽的外槽，不把两者混为一边界。
internal static class OverlaySurfaceMaterial
{
    internal const string SafetySlotResourceKey = "OverlaySafetySlotThickness";

    internal static void Apply(Border surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        surface.Style = (Style)Application.Current.FindResource("OverlaySurfaceStyle");
        surface.SetResourceReference(Border.BackgroundProperty, "OverlaySurfaceBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "OverlayBorderBrush");
        surface.SetResourceReference(Border.CornerRadiusProperty, "RadiusOverlay");
        ApplySafetySlot(surface);
        surface.BorderThickness = new Thickness(1);
    }

    internal static void Apply(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        var surface = popup.Child as Border ?? throw new InvalidOperationException("弹层必须先设置可视 Border Surface。");
        Apply(surface);
        popup.HorizontalOffset = TransparentSlotPlacementOffset(surface);
    }

    internal static double TransparentSlotPlacementOffset(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        var safetySlot = (Thickness)Application.Current.FindResource(SafetySlotResourceKey);
        return popupContent.Margin == safetySlot ? -safetySlot.Left : 0;
    }

    internal static FrameworkElement ResolveVisibleSurface(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        if (popup.Child is Calendar calendar)
        {
            calendar.ApplyTemplate();
            return calendar.Template?.FindName("Surface", calendar) as Border ?? (FrameworkElement)calendar;
        }

        return popup.Child as FrameworkElement
            ?? throw new InvalidOperationException("弹层缺少可视 Surface。");
    }

    internal static void ApplySafetySlot(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        popupContent.SetResourceReference(FrameworkElement.MarginProperty, SafetySlotResourceKey);
    }

    internal static Size MeasureOuterSlot(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        var slot = popupContent.Margin;
        return new Size(
            popupContent.ActualWidth + slot.Left + slot.Right,
            popupContent.ActualHeight + slot.Top + slot.Bottom);
    }
}

internal static class PopupFocusLifecycle
{
    // Dynamic note rows replace their menus on refresh. Keep lifecycle state on
    // the popup so registration cannot root discarded menus or their host tree.
    private static readonly DependencyProperty IsAttachedProperty = DependencyProperty.RegisterAttached(
        "IsAttached", typeof(bool), typeof(PopupFocusLifecycle), new PropertyMetadata(false));
    private static readonly DependencyProperty ClipTargetProperty = DependencyProperty.RegisterAttached(
        "ClipTarget", typeof(FrameworkElement), typeof(PopupFocusLifecycle), new PropertyMetadata(null));
    private static readonly DependencyProperty RightAxisTargetProperty = DependencyProperty.RegisterAttached(
        "RightAxisTarget", typeof(FrameworkElement), typeof(PopupFocusLifecycle), new PropertyMetadata(null));

    public static void Attach(
        Popup popup,
        UIElement trigger,
        Func<IInputElement?> initialFocus,
        Action? onEscapeBeforeClose = null)
    {
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(initialFocus);

        if (IsAttached(popup))
        {
            return;
        }

        if (popup.Child is not UIElement surface)
        {
            throw new InvalidOperationException("弹层必须先设置可聚焦的内容容器。");
        }

        popup.SetValue(IsAttachedProperty, true);

        // #153：弹层焦点生命周期补齐层内 Tab 循环——从最后一个可聚焦项继续 Tab 回到首项，
        // 焦点不得逃到被挡住的宿主窗口而弹层仍开着（父票键盘裁决：打开聚焦首项、Esc 关并归还、层内 Tab 循环）。
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);

        var suppressClickToggle = false;
        trigger.AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((_, _) =>
            {
                suppressClickToggle = popup.IsOpen;
            }),
            true);
        trigger.AddHandler(
            ButtonBase.ClickEvent,
            new RoutedEventHandler((_, eventArgs) =>
            {
                if (!suppressClickToggle)
                {
                    return;
                }

                suppressClickToggle = false;
                PopupMotionBehavior.Close(popup);
                eventArgs.Handled = true;
            }),
            true);
        trigger.AddHandler(
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_, eventArgs) =>
            {
                if (eventArgs.Key != Key.Escape)
                {
                    return;
                }

                if (popup.IsOpen)
                {
                    onEscapeBeforeClose?.Invoke();
                }

                // #242：Esc 是应用处理的键盘路径，立即关闭、不保留退出阶段。
                PopupMotionBehavior.Close(popup, immediate: true);
                eventArgs.Handled = true;
                RestoreTriggerFocus(trigger);
                trigger.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input,
                    new Action(() =>
                    {
                        RestoreTriggerFocus(trigger);
                    }));
            }),
            true);

        popup.Opened += (_, _) =>
        {
            ClampPopupToCanvas(popup);
            popup.Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() =>
                {
                    if (popup.IsOpen &&
                        !PopupMotionBehavior.IsClosing(popup) &&
                        initialFocus() is { } target)
                    {
                        Keyboard.Focus(target);
                    }
                }));
        };
        surface.AddHandler(
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_, eventArgs) =>
            {
                if (eventArgs.Key != Key.Escape || !popup.IsOpen)
                {
                    return;
                }

                if (HasOpenNestedDropDown(surface))
                {
                    return;
                }

                onEscapeBeforeClose?.Invoke();
                PopupMotionBehavior.Close(popup, immediate: true);
                eventArgs.Handled = true;
                trigger.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input,
                    new Action(() =>
                    {
                        RestoreTriggerFocus(trigger);
                    }));
            }),
            true);
    }

    private static void RestoreTriggerFocus(UIElement trigger)
    {
        if (!trigger.IsEnabled)
        {
            return;
        }

        if (Window.GetWindow(trigger) is { } window)
        {
            window.Activate();
            FocusManager.SetFocusedElement(window, trigger);
        }

        trigger.Focusable = true;
        trigger.Focus();
        Keyboard.Focus(trigger);
    }

    public static void ClipToCanvas(Popup popup, FrameworkElement canvas, FrameworkElement? rightAxisTarget = null)
    {
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(canvas);
        popup.SetValue(ClipTargetProperty, canvas);
        popup.SetValue(RightAxisTargetProperty, rightAxisTarget);
        if (popup.Child is FrameworkElement content)
        {
            // #362：标签等内容可在 Opened 后继续完成测量；可视尺寸变化时重算同一右轴。
            content.SizeChanged += (_, _) =>
            {
                if (popup.IsOpen)
                {
                    ClampPopupToCanvas(popup);
                }
            };
        }
    }

    private static void ClampPopupToCanvas(Popup popup)
    {
        if (popup.GetValue(ClipTargetProperty) is not FrameworkElement canvas ||
            popup.Child is not FrameworkElement child)
        {
            return;
        }

        var rightAxisTarget = popup.GetValue(RightAxisTargetProperty) as FrameworkElement;
        void Apply()
        {
            if (!popup.IsOpen || popup.PlacementTarget is not FrameworkElement target)
            {
                return;
            }

            var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
            canvas.UpdateLayout();
            child.UpdateLayout();
            surface.UpdateLayout();
            target.UpdateLayout();
            rightAxisTarget?.UpdateLayout();
            if (canvas.ActualWidth <= 0 || surface.ActualWidth <= 0 ||
                rightAxisTarget is { ActualWidth: <= 0 })
            {
                return;
            }

            var dip = VisualTreeHelper.GetDpi(surface).PixelsPerDip;
            if (dip <= 0)
            {
                dip = 1;
            }

            var baseHorizontalOffset = OverlaySurfaceMaterial.TransparentSlotPlacementOffset(child);
            popup.HorizontalOffset = baseHorizontalOffset;
            Point desired;
            Point targetLeft;
            try
            {
                // #362：主窗筛选/标签弹层显式跟随当前工作区命令栏右轴；其他共享 Popup 保留原 Canvas 夹取。
                var rightAxisOnCanvas = rightAxisTarget is null
                    ? canvas.ActualWidth - 8
                    : rightAxisTarget.TranslatePoint(new Point(rightAxisTarget.ActualWidth, 0), canvas).X;
                // 窄窗横滚时命令栏右端可能尚未进入视口；滚到右侧后仍对齐原工作区轴。
                if (rightAxisTarget is not null && canvas is ScrollViewer { ViewportWidth: > 0 } host)
                {
                    rightAxisOnCanvas = Math.Min(rightAxisOnCanvas, host.ViewportWidth);
                    // 先让长标签按可见宽度换行，再用重新测量的表面宽度贴齐右轴。
                    var availableWidth = Math.Max(surface.MinWidth, rightAxisOnCanvas);
                    if (surface.MaxWidth != availableWidth)
                    {
                        surface.MaxWidth = availableWidth;
                        surface.UpdateLayout();
                    }
                }
                desired = canvas.PointToScreen(new Point(rightAxisOnCanvas, 0));
                targetLeft = target.PointToScreen(new Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            // 目标边和宽度都属于可视 Surface；透明外槽可越出右轴，不参与可视边框对齐。
            var surfaceRight = targetLeft.X + ((baseHorizontalOffset + surface.ActualWidth) * dip);
            var overflow = surfaceRight - desired.X;
            popup.HorizontalOffset = baseHorizontalOffset - (overflow / dip);
        }

        Apply();
        popup.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Apply);
        popup.Dispatcher.BeginInvoke(DispatcherPriority.Render, Apply);
    }

    internal static bool IsAttached(Popup popup) => (bool)popup.GetValue(IsAttachedProperty);

    private static bool HasOpenNestedDropDown(DependencyObject root)
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (current is DatePicker { IsDropDownOpen: true } ||
                current is ComboBox { IsDropDownOpen: true })
            {
                return true;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var index = 0; index < childCount; index++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(current, index));
            }
        }

        return false;
    }
}
