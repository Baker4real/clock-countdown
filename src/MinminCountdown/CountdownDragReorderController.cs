using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MinminCountdown;

// #413：管理窗口倒计时整卡指针拖拽控制器。
// 封装起拖命中（排除行内按钮与已到期卡片）、系统阈值判定、视口浮起预览与插入指示线、
// 边缘自动滚动、取消/失焦清理以及系统对比度与减弱动画适配。
internal sealed class CountdownDragReorderController : IDisposable
{
    private const double SourceCardDragOpacity = 0.35;
    private const double DayPreviewOpacity = 0.88;
    private const double HighContrastPreviewOpacity = 1.0;
    private const double PreviewPickupStartOpacity = 0.40;
    private const double PreviewPickupStartScale = 0.985;
    private const double AutoScrollEdgeZoneDip = 44.0;
    private const double MinAutoScrollStepDip = 8.0;
    private const double MaxAutoScrollStepDip = 24.0;
    private const double IndicatorHeightDip = 7.0;
    private const double IndicatorBarThicknessDip = 3.0;
    private const double IndicatorDotDiameterDip = 7.0;
    private const double PreviewVerticalOverflowMarginDip = 12.0;

    private static readonly TimeSpan AutoScrollInterval = TimeSpan.FromMilliseconds(16);

    private static readonly DependencyProperty CardMetadataProperty = DependencyProperty.RegisterAttached(
        "CardMetadata",
        typeof(CardMetadata),
        typeof(CountdownDragReorderController),
        new PropertyMetadata(null));

    private readonly Window _ownerWindow;
    private readonly ScrollViewer _scrollViewer;
    private readonly Panel _rowsPanel;
    private readonly Func<bool> _canStartDrag;
    private readonly Func<string, IReadOnlyList<string>, bool> _commitReorder;
    private readonly Action _onDragEnded;
    private readonly DispatcherTimer _autoScrollTimer;

    private PendingPress? _pending;
    private ActiveDrag? _active;
    private DropSettleAnimation? _settleAnimation;
    private bool _suppressLostCaptureCancel;
    private bool _subscribedPaletteChanged;
    private bool _disposed;

    internal CountdownDragReorderController(
        Window ownerWindow,
        ScrollViewer scrollViewer,
        Panel rowsPanel,
        Func<bool> canStartDrag,
        Func<string, IReadOnlyList<string>, bool> commitReorder,
        Action onDragEnded)
    {
        _ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));
        _scrollViewer = scrollViewer ?? throw new ArgumentNullException(nameof(scrollViewer));
        _rowsPanel = rowsPanel ?? throw new ArgumentNullException(nameof(rowsPanel));
        _canStartDrag = canStartDrag ?? throw new ArgumentNullException(nameof(canStartDrag));
        _commitReorder = commitReorder ?? throw new ArgumentNullException(nameof(commitReorder));
        _onDragEnded = onDragEnded ?? throw new ArgumentNullException(nameof(onDragEnded));

        _autoScrollTimer = new DispatcherTimer(DispatcherPriority.Render, _ownerWindow.Dispatcher)
        {
            Interval = AutoScrollInterval
        };
        _autoScrollTimer.Tick += OnAutoScrollTick;

        _rowsPanel.PreviewMouseLeftButtonDown += OnRowsPreviewMouseLeftButtonDown;
        _rowsPanel.LostMouseCapture += OnRowsLostMouseCapture;
        _rowsPanel.IsVisibleChanged += OnVisibilityChanged;

        _ownerWindow.PreviewMouseMove += OnWindowPreviewMouseMove;
        _ownerWindow.PreviewMouseLeftButtonUp += OnWindowPreviewMouseLeftButtonUp;
        _ownerWindow.PreviewMouseRightButtonDown += OnWindowPreviewMouseRightButtonDown;
        _ownerWindow.PreviewKeyDown += OnWindowPreviewKeyDown;
        _ownerWindow.Deactivated += OnWindowDeactivated;
        _ownerWindow.IsVisibleChanged += OnVisibilityChanged;
        _ownerWindow.StateChanged += OnWindowStateChanged;
    }

    internal bool IsDragging => _active is not null;

    internal static void SetCardMetadata(Border card, string countdownId, bool isActive)
    {
        ArgumentNullException.ThrowIfNull(card);
        card.SetValue(CardMetadataProperty, new CardMetadata(countdownId, isActive));
    }

    internal void CancelDrag()
    {
        _pending = null;
        if (_active is null)
        {
            return;
        }

        TeardownActiveDrag();
        _onDragEnded();
    }

    internal void ClearDropSettleAnimation()
    {
        if (_settleAnimation is null)
        {
            return;
        }

        _settleAnimation.Dispose();
        _settleAnimation = null;
        UpdatePaletteSubscription();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pending = null;
        if (_active is not null)
        {
            TeardownActiveDrag();
        }

        ClearDropSettleAnimation();
        UnsubscribePaletteChanged();
        _autoScrollTimer.Stop();
        _autoScrollTimer.Tick -= OnAutoScrollTick;

        _rowsPanel.PreviewMouseLeftButtonDown -= OnRowsPreviewMouseLeftButtonDown;
        _rowsPanel.LostMouseCapture -= OnRowsLostMouseCapture;
        _rowsPanel.IsVisibleChanged -= OnVisibilityChanged;

        _ownerWindow.PreviewMouseMove -= OnWindowPreviewMouseMove;
        _ownerWindow.PreviewMouseLeftButtonUp -= OnWindowPreviewMouseLeftButtonUp;
        _ownerWindow.PreviewMouseRightButtonDown -= OnWindowPreviewMouseRightButtonDown;
        _ownerWindow.PreviewKeyDown -= OnWindowPreviewKeyDown;
        _ownerWindow.Deactivated -= OnWindowDeactivated;
        _ownerWindow.IsVisibleChanged -= OnVisibilityChanged;
        _ownerWindow.StateChanged -= OnWindowStateChanged;
    }

    private void OnRowsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (_disposed || _active is not null || !_canStartDrag())
        {
            return;
        }

        var hit = TryResolveActiveCard(args.OriginalSource as DependencyObject);
        if (hit is null)
        {
            return;
        }

        _pending = new PendingPress(
            hit.Value.Card,
            hit.Value.CountdownId,
            args.GetPosition(_scrollViewer),
            args.GetPosition(hit.Value.Card));
    }

    private void OnWindowPreviewMouseMove(object sender, MouseEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (_active is not null)
        {
            if (args.LeftButton != MouseButtonState.Pressed)
            {
                CancelDrag();
                return;
            }

            UpdateActiveDrag(args.GetPosition(_scrollViewer), animateSlotChange: true);
            args.Handled = true;
            return;
        }

        if (_pending is null)
        {
            return;
        }

        if (args.LeftButton != MouseButtonState.Pressed ||
            !_canStartDrag() ||
            !_pending.Card.IsLoaded ||
            !_pending.Card.IsVisible)
        {
            _pending = null;
            return;
        }

        var currentInViewport = args.GetPosition(_scrollViewer);
        var verticalDelta = Math.Abs(currentInViewport.Y - _pending.PressPointInViewport.Y);
        if (verticalDelta <= SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var pending = _pending;
        _pending = null;
        if (BeginActiveDrag(pending, currentInViewport))
        {
            args.Handled = true;
        }
    }

    private void OnWindowPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (_active is null)
        {
            _pending = null;
            return;
        }

        args.Handled = true;
        UpdateActiveDrag(args.GetPosition(_scrollViewer), animateSlotChange: false);
        CompleteDrop();
    }

    private void OnWindowPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (_active is not null)
        {
            args.Handled = true;
            CancelDrag();
            return;
        }

        _pending = null;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (_disposed || args.Key != Key.Escape)
        {
            return;
        }

        if (_active is not null)
        {
            args.Handled = true;
            CancelDrag();
            return;
        }

        _pending = null;
    }

    private void OnRowsLostMouseCapture(object sender, MouseEventArgs args)
    {
        if (!_disposed && _active is not null && !_suppressLostCaptureCancel)
        {
            CancelDrag();
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs args)
    {
        if (!_disposed && (_active is not null || _pending is not null))
        {
            CancelDrag();
        }
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not false)
        {
            return;
        }

        ClearDropSettleAnimation();
        if (_active is not null || _pending is not null)
        {
            CancelDrag();
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs args)
    {
        if (_disposed || _ownerWindow.WindowState != WindowState.Minimized)
        {
            return;
        }

        ClearDropSettleAnimation();
        if (_active is not null || _pending is not null)
        {
            CancelDrag();
        }
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _active?.Adorner.ApplyTheme();
        if (!ApplicationTheme.ClientAreaAnimationEnabled)
        {
            ClearDropSettleAnimation();
        }
    }

    private bool BeginActiveDrag(PendingPress pending, Point currentInViewport)
    {
        ClearDropSettleAnimation();
        var activeCards = CollectActiveCards();
        if (activeCards.Count < 2)
        {
            return false;
        }

        var sourceIndex = -1;
        for (var i = 0; i < activeCards.Count; i++)
        {
            if (string.Equals(activeCards[i].Id, pending.CountdownId, StringComparison.OrdinalIgnoreCase))
            {
                sourceIndex = i;
                break;
            }
        }

        if (sourceIndex < 0)
        {
            return false;
        }

        var card = activeCards[sourceIndex].Card;
        if (card.RenderSize.Width <= 0 || card.RenderSize.Height <= 0)
        {
            return false;
        }

        var layer = AdornerLayer.GetAdornerLayer(_scrollViewer);
        if (layer is null)
        {
            return false;
        }

        var snapshot = CaptureCardSnapshot(card);
        var cardBounds = GetCardBoundsInViewport(card);
        var previousOpacity = card.ReadLocalValue(UIElement.OpacityProperty);
        var captured = false;
        var opacityMutated = false;
        CountdownDragAdorner? adorner = null;

        try
        {
            if (!Mouse.Capture(_rowsPanel))
            {
                return false;
            }

            captured = true;
            card.SetCurrentValue(UIElement.OpacityProperty, SourceCardDragOpacity);
            opacityMutated = true;

            adorner = new CountdownDragAdorner(
                _scrollViewer,
                layer,
                snapshot,
                cardBounds.Left,
                cardBounds.Width,
                cardBounds.Height);
            adorner.Attach();

            _active = new ActiveDrag(
                pending.CountdownId,
                card,
                previousOpacity,
                sourceIndex,
                pending.PointerOffsetInCard,
                activeCards,
                adorner)
            {
                LastPointerInViewport = currentInViewport,
                CurrentSlot = sourceIndex
            };

            UpdatePaletteSubscription();
            UpdateActiveDrag(currentInViewport, animateSlotChange: false);
            _autoScrollTimer.Start();
            return true;
        }
        catch
        {
            _autoScrollTimer.Stop();
            if (_active is not null)
            {
                TeardownActiveDrag();
            }
            else
            {
                adorner?.Detach();
                if (opacityMutated)
                {
                    RestoreSourceOpacity(card, previousOpacity);
                }

                if (captured && ReferenceEquals(Mouse.Captured, _rowsPanel))
                {
                    _suppressLostCaptureCancel = true;
                    try
                    {
                        Mouse.Capture(null);
                    }
                    finally
                    {
                        _suppressLostCaptureCancel = false;
                    }
                }

                UpdatePaletteSubscription();
            }

            throw;
        }
    }

    private void UpdateActiveDrag(Point pointerInViewport, bool animateSlotChange)
    {
        if (_active is null)
        {
            return;
        }

        _active.LastPointerInViewport = pointerInViewport;
        var viewportHeight = EffectiveViewportHeight();
        var rawPreviewTop = pointerInViewport.Y - _active.PointerOffsetInCard.Y;
        var maxPreviewTop = Math.Max(0, viewportHeight - _active.Adorner.PreviewHeight + PreviewVerticalOverflowMarginDip);
        var clampedPreviewTop = Math.Clamp(rawPreviewTop, -PreviewVerticalOverflowMarginDip, maxPreviewTop);
        _active.LastPreviewTopInViewport = clampedPreviewTop;

        UpdateDropSlotAndIndicator(clampedPreviewTop, animateSlotChange);
    }

    private void UpdateDropSlotAndIndicator(double previewTop, bool animateSlotChange)
    {
        if (_active is null)
        {
            return;
        }

        var viewportHeight = EffectiveViewportHeight();
        var slot = ComputeDropSlot(_active.LastPointerInViewport.Y, _active.ActiveCards);
        var slotChanged = slot != _active.CurrentSlot;
        _active.CurrentSlot = slot;

        var rawIndicatorY = ComputeIndicatorY(slot, _active.ActiveCards);
        var indicatorY = Math.Clamp(rawIndicatorY, IndicatorHeightDip / 2.0, Math.Max(IndicatorHeightDip / 2.0, viewportHeight - (IndicatorHeightDip / 2.0)));
        var cardBounds = GetCardBoundsInViewport(_active.ActiveCards[0].Card);
        _active.Adorner.UpdatePosition(
            cardBounds.Left,
            cardBounds.Width,
            previewTop,
            indicatorY,
            animateIndicator: animateSlotChange && slotChanged);
    }

    private void OnAutoScrollTick(object? sender, EventArgs args)
    {
        if (_disposed || _active is null)
        {
            _autoScrollTimer.Stop();
            return;
        }

        if (_scrollViewer.ScrollableHeight <= 0)
        {
            return;
        }

        var viewportHeight = EffectiveViewportHeight();
        if (viewportHeight <= 0)
        {
            return;
        }

        var edgeZone = Math.Min(AutoScrollEdgeZoneDip, viewportHeight * 0.25);
        var pointerY = _active.LastPointerInViewport.Y;
        var currentOffset = _scrollViewer.VerticalOffset;
        double nextOffset;

        if (pointerY < edgeZone && currentOffset > 0)
        {
            var proximity = Math.Clamp((edgeZone - pointerY) / edgeZone, 0.2, 1.0);
            var step = MinAutoScrollStepDip + ((MaxAutoScrollStepDip - MinAutoScrollStepDip) * proximity);
            nextOffset = Math.Max(0, currentOffset - step);
        }
        else if (pointerY > viewportHeight - edgeZone && currentOffset < _scrollViewer.ScrollableHeight)
        {
            var proximity = Math.Clamp((pointerY - (viewportHeight - edgeZone)) / edgeZone, 0.2, 1.0);
            var step = MinAutoScrollStepDip + ((MaxAutoScrollStepDip - MinAutoScrollStepDip) * proximity);
            nextOffset = Math.Min(_scrollViewer.ScrollableHeight, currentOffset + step);
        }
        else
        {
            return;
        }

        if (Math.Abs(nextOffset - currentOffset) < 0.01)
        {
            return;
        }

        _scrollViewer.ScrollToVerticalOffset(nextOffset);
        _scrollViewer.UpdateLayout();
        if (_active is null)
        {
            return;
        }

        UpdateDropSlotAndIndicator(_active.LastPreviewTopInViewport, animateSlotChange: false);
    }

    private void CompleteDrop()
    {
        if (_active is null)
        {
            return;
        }

        var draggedId = _active.CountdownId;
        var sourceIndex = _active.SourceIndex;
        var currentSlot = _active.CurrentSlot;
        var previewTopInViewport = _active.LastPreviewTopInViewport;
        var orderedActiveIds = new List<string>(_active.ActiveCards.Count);
        foreach (var entry in _active.ActiveCards)
        {
            orderedActiveIds.Add(entry.Id);
        }

        TeardownActiveDrag();

        var targetIndex = currentSlot > sourceIndex ? currentSlot - 1 : currentSlot;
        targetIndex = Math.Clamp(targetIndex, 0, orderedActiveIds.Count - 1);
        if (targetIndex == sourceIndex)
        {
            _onDragEnded();
            return;
        }

        orderedActiveIds.RemoveAt(sourceIndex);
        orderedActiveIds.Insert(targetIndex, draggedId);

        var committed = _commitReorder(draggedId, orderedActiveIds);
        if (committed)
        {
            TryStartDropSettleAnimation(draggedId, previewTopInViewport);
        }

        _onDragEnded();
    }

    private void TeardownActiveDrag()
    {
        _autoScrollTimer.Stop();
        var active = _active;
        _active = null;
        if (active is null)
        {
            return;
        }

        active.Adorner.Detach();
        RestoreSourceOpacity(active.SourceCard, active.PreviousOpacityValue);

        if (ReferenceEquals(Mouse.Captured, _rowsPanel))
        {
            _suppressLostCaptureCancel = true;
            try
            {
                Mouse.Capture(null);
            }
            finally
            {
                _suppressLostCaptureCancel = false;
            }
        }

        UpdatePaletteSubscription();
    }

    private void TryStartDropSettleAnimation(string countdownId, double previewTopInViewport)
    {
        if (!ApplicationTheme.ClientAreaAnimationEnabled || !_scrollViewer.IsVisible)
        {
            return;
        }

        _scrollViewer.UpdateLayout();
        Border? movedCard = null;
        foreach (var child in _rowsPanel.Children.OfType<Border>())
        {
            if (child.GetValue(CardMetadataProperty) is CardMetadata metadata &&
                metadata.IsActive &&
                string.Equals(metadata.CountdownId, countdownId, StringComparison.OrdinalIgnoreCase))
            {
                movedCard = child;
                break;
            }
        }

        if (movedCard is null || !movedCard.IsVisible || movedCard.RenderSize.Height <= 0)
        {
            return;
        }

        var duration = ResolveMotionDuration("MotionIndicatorDuration", MotionTokens.IndicatorDuration);
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        var newBounds = GetCardBoundsInViewport(movedCard);
        var deltaY = previewTopInViewport - newBounds.Top;
        if (Math.Abs(deltaY) < 0.5)
        {
            return;
        }

        var easing = _scrollViewer.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut();
        _settleAnimation = DropSettleAnimation.Start(
            movedCard,
            deltaY,
            duration,
            easing,
            () =>
            {
                _settleAnimation = null;
                UpdatePaletteSubscription();
            });
        UpdatePaletteSubscription();
    }

    private List<ActiveCardEntry> CollectActiveCards()
    {
        var entries = new List<ActiveCardEntry>();
        foreach (var child in _rowsPanel.Children.OfType<Border>())
        {
            if (child.Visibility == Visibility.Visible &&
                child.GetValue(CardMetadataProperty) is CardMetadata { IsActive: true } metadata)
            {
                entries.Add(new ActiveCardEntry(metadata.CountdownId, child));
            }
        }

        return entries;
    }

    private (Border Card, string CountdownId)? TryResolveActiveCard(DependencyObject? source)
    {
        for (var current = source;
             current is not null && !ReferenceEquals(current, _rowsPanel);
             current = GetParentObject(current))
        {
            if (current is ButtonBase)
            {
                return null;
            }

            if (current is Border border &&
                border.GetValue(CardMetadataProperty) is CardMetadata metadata)
            {
                return metadata.IsActive ? (border, metadata.CountdownId) : null;
            }
        }

        return null;
    }

    private int ComputeDropSlot(double pointerY, IReadOnlyList<ActiveCardEntry> activeCards)
    {
        // 所有未到期卡片之后的槽位即为未到期分区末尾；指针落入或越过已到期区时自然夹紧于此。
        for (var index = 0; index < activeCards.Count; index++)
        {
            var bounds = GetCardBoundsInViewport(activeCards[index].Card);
            var midY = bounds.Top + (bounds.Height / 2.0);
            if (pointerY < midY)
            {
                return index;
            }
        }

        return activeCards.Count;
    }

    private double ComputeIndicatorY(int slot, IReadOnlyList<ActiveCardEntry> activeCards)
    {
        if (activeCards.Count == 0)
        {
            return 0;
        }

        if (slot <= 0)
        {
            var first = GetCardBoundsInViewport(activeCards[0].Card);
            return first.Top - 2.0;
        }

        if (slot >= activeCards.Count)
        {
            var last = GetCardBoundsInViewport(activeCards[^1].Card);
            return last.Bottom + (activeCards[^1].Card.Margin.Bottom / 2.0);
        }

        var above = GetCardBoundsInViewport(activeCards[slot - 1].Card);
        var below = GetCardBoundsInViewport(activeCards[slot].Card);
        return (above.Bottom + below.Top) / 2.0;
    }

    private Rect GetCardBoundsInViewport(Border card) =>
        card.TransformToAncestor(_scrollViewer).TransformBounds(new Rect(new Point(0, 0), card.RenderSize));

    private double EffectiveViewportHeight() =>
        _scrollViewer.ViewportHeight > 0 ? _scrollViewer.ViewportHeight : _scrollViewer.ActualHeight;

    private static BitmapSource CaptureCardSnapshot(Border card)
    {
        var size = card.RenderSize;
        var dpi = VisualTreeHelper.GetDpi(card);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(card) { Stretch = Stretch.Fill }, null, new Rect(size));
        }

        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        bitmap.Freeze();
        return bitmap;
    }

    private static void RestoreSourceOpacity(Border card, object previousOpacityValue)
    {
        if (ReferenceEquals(previousOpacityValue, DependencyProperty.UnsetValue))
        {
            card.ClearValue(UIElement.OpacityProperty);
        }
        else
        {
            card.SetValue(UIElement.OpacityProperty, previousOpacityValue);
        }
    }

    private TimeSpan ResolveMotionDuration(string resourceKey, TimeSpan fallback)
    {
        var configured = _scrollViewer.TryFindResource(resourceKey) is Duration { HasTimeSpan: true } duration
            ? duration.TimeSpan
            : fallback;
        return ApplicationTheme.GetEffectiveMotionDuration(configured);
    }

    private void UpdatePaletteSubscription()
    {
        var shouldSubscribe = !_disposed && (_active is not null || _settleAnimation is not null);
        if (shouldSubscribe && !_subscribedPaletteChanged)
        {
            ApplicationTheme.PaletteChanged += OnPaletteChanged;
            _subscribedPaletteChanged = true;
        }
        else if (!shouldSubscribe && _subscribedPaletteChanged)
        {
            UnsubscribePaletteChanged();
        }
    }

    private void UnsubscribePaletteChanged()
    {
        if (_subscribedPaletteChanged)
        {
            ApplicationTheme.PaletteChanged -= OnPaletteChanged;
            _subscribedPaletteChanged = false;
        }
    }

    private static DependencyObject? GetParentObject(DependencyObject element)
    {
        if (element is Visual or Visual3D)
        {
            return VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element);
        }

        if (element is FrameworkContentElement contentElement)
        {
            return contentElement.Parent ?? LogicalTreeHelper.GetParent(contentElement);
        }

        return LogicalTreeHelper.GetParent(element);
    }

    private sealed record CardMetadata(string CountdownId, bool IsActive);

    private sealed record ActiveCardEntry(string Id, Border Card);

    private sealed record PendingPress(
        Border Card,
        string CountdownId,
        Point PressPointInViewport,
        Point PointerOffsetInCard);

    private sealed class ActiveDrag(
        string countdownId,
        Border sourceCard,
        object previousOpacityValue,
        int sourceIndex,
        Point pointerOffsetInCard,
        IReadOnlyList<ActiveCardEntry> activeCards,
        CountdownDragAdorner adorner)
    {
        internal string CountdownId { get; } = countdownId;
        internal Border SourceCard { get; } = sourceCard;
        internal object PreviousOpacityValue { get; } = previousOpacityValue;
        internal int SourceIndex { get; } = sourceIndex;
        internal Point PointerOffsetInCard { get; } = pointerOffsetInCard;
        internal IReadOnlyList<ActiveCardEntry> ActiveCards { get; } = activeCards;
        internal CountdownDragAdorner Adorner { get; } = adorner;
        internal Point LastPointerInViewport { get; set; }
        internal double LastPreviewTopInViewport { get; set; }
        internal int CurrentSlot { get; set; }
    }

    private sealed class DropSettleAnimation : IDisposable
    {
        private readonly Border _card;
        private readonly TranslateTransform _transform;
        private readonly object _previousTransform;
        private readonly Action _onFinished;
        private bool _disposed;

        private DropSettleAnimation(
            Border card,
            TranslateTransform transform,
            object previousTransform,
            Action onFinished)
        {
            _card = card;
            _transform = transform;
            _previousTransform = previousTransform;
            _onFinished = onFinished;
        }

        internal static DropSettleAnimation Start(
            Border card,
            double fromY,
            TimeSpan duration,
            IEasingFunction easing,
            Action onFinished)
        {
            var previousTransform = card.ReadLocalValue(UIElement.RenderTransformProperty);
            var transform = new TranslateTransform(0, fromY);
            card.RenderTransform = transform;
            var instance = new DropSettleAnimation(card, transform, previousTransform, onFinished);
            var animation = new DoubleAnimation(fromY, 0, new Duration(duration))
            {
                EasingFunction = easing
            };
            animation.Completed += (_, _) => instance.Complete();
            transform.BeginAnimation(TranslateTransform.YProperty, animation, HandoffBehavior.SnapshotAndReplace);
            return instance;
        }

        private void Complete()
        {
            if (_disposed)
            {
                return;
            }

            Dispose();
            _onFinished();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _transform.BeginAnimation(TranslateTransform.YProperty, null);
            _transform.Y = 0;
            if (!ReferenceEquals(_card.RenderTransform, _transform))
            {
                return;
            }

            if (ReferenceEquals(_previousTransform, DependencyProperty.UnsetValue))
            {
                _card.ClearValue(UIElement.RenderTransformProperty);
            }
            else
            {
                _card.SetValue(UIElement.RenderTransformProperty, _previousTransform);
            }
        }
    }

    private sealed class CountdownDragAdorner : Adorner
    {
        private readonly ScrollViewer _viewport;
        private readonly AdornerLayer _layer;
        private readonly Border _previewBorder;
        private readonly ScaleTransform _previewScale;
        private readonly TranslateTransform _previewTranslate;
        private readonly Grid _indicatorHost;
        private readonly Border _indicatorBar;
        private readonly TranslateTransform _indicatorTranslate;
        private readonly VisualCollection _visuals;

        private double _cardLeft;
        private double _cardWidth;
        private bool _attached;
        private bool _indicatorInitialized;

        internal double PreviewHeight { get; }

        internal CountdownDragAdorner(
            ScrollViewer viewport,
            AdornerLayer layer,
            BitmapSource snapshot,
            double cardLeft,
            double cardWidth,
            double cardHeight)
            : base(viewport)
        {
            _viewport = viewport;
            _layer = layer;
            _cardLeft = cardLeft;
            _cardWidth = cardWidth;
            PreviewHeight = cardHeight;
            _visuals = new VisualCollection(this);

            IsHitTestVisible = false;
            Focusable = false;
            ClipToBounds = true;

            _previewScale = new ScaleTransform(1.0, 1.0);
            _previewTranslate = new TranslateTransform(0, 0);
            var previewTransform = new TransformGroup();
            previewTransform.Children.Add(_previewScale);
            previewTransform.Children.Add(_previewTranslate);

            var previewImage = new Image
            {
                Source = snapshot,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };

            _previewBorder = new Border
            {
                Width = cardWidth,
                Height = cardHeight,
                Child = previewImage,
                BorderThickness = new Thickness(2),
                SnapsToDevicePixels = true,
                IsHitTestVisible = false,
                Focusable = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = previewTransform
            };
            AutomationProperties.SetAutomationId(_previewBorder, "CountdownDragPreview");
            _previewBorder.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            _previewBorder.SetResourceReference(Border.BorderBrushProperty, "ActiveBrush");

            var leftCap = new Ellipse
            {
                Width = IndicatorDotDiameterDip,
                Height = IndicatorDotDiameterDip,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            leftCap.SetResourceReference(Shape.FillProperty, "ActiveBrush");

            var rightCap = new Ellipse
            {
                Width = IndicatorDotDiameterDip,
                Height = IndicatorDotDiameterDip,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            rightCap.SetResourceReference(Shape.FillProperty, "ActiveBrush");

            _indicatorBar = new Border
            {
                Height = IndicatorBarThicknessDip,
                Margin = new Thickness(IndicatorDotDiameterDip / 2.0, 0, IndicatorDotDiameterDip / 2.0, 0),
                CornerRadius = new CornerRadius(IndicatorBarThicknessDip / 2.0),
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            AutomationProperties.SetAutomationId(_indicatorBar, "CountdownDropIndicator");
            _indicatorBar.SetResourceReference(Border.BackgroundProperty, "ActiveBrush");

            _indicatorTranslate = new TranslateTransform(0, 0);
            _indicatorHost = new Grid
            {
                Width = cardWidth,
                Height = IndicatorHeightDip,
                IsHitTestVisible = false,
                Focusable = false,
                RenderTransform = _indicatorTranslate
            };
            _indicatorHost.Children.Add(_indicatorBar);
            _indicatorHost.Children.Add(leftCap);
            _indicatorHost.Children.Add(rightCap);

            _visuals.Add(_previewBorder);
            _visuals.Add(_indicatorHost);

            ApplyTheme();
        }

        internal void Attach()
        {
            if (_attached)
            {
                return;
            }

            _layer.Add(this);
            _attached = true;

            var highContrast = ApplicationTheme.HighContrastEnabled;
            var targetOpacity = TargetPreviewOpacity();
            var duration = ResolvePressDuration();
            if (duration <= TimeSpan.Zero)
            {
                _previewBorder.BeginAnimation(OpacityProperty, null);
                _previewScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _previewScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _previewBorder.Opacity = targetOpacity;
                _previewScale.ScaleX = 1.0;
                _previewScale.ScaleY = 1.0;
                return;
            }

            var easing = ResolveEaseOut();
            if (highContrast)
            {
                // 系统对比度下保持实心满不透明，避免淡入过渡削弱高亮边框与文字对比度。
                _previewBorder.BeginAnimation(OpacityProperty, null);
                _previewBorder.Opacity = targetOpacity;
            }
            else
            {
                _previewBorder.Opacity = PreviewPickupStartOpacity;
                _previewBorder.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation(PreviewPickupStartOpacity, targetOpacity, new Duration(duration))
                    {
                        EasingFunction = easing
                    },
                    HandoffBehavior.SnapshotAndReplace);
            }

            _previewScale.ScaleX = PreviewPickupStartScale;
            _previewScale.ScaleY = PreviewPickupStartScale;
            var scaleAnimation = new DoubleAnimation(PreviewPickupStartScale, 1.0, new Duration(duration))
            {
                EasingFunction = easing
            };
            _previewScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnimation, HandoffBehavior.SnapshotAndReplace);
            _previewScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnimation, HandoffBehavior.SnapshotAndReplace);
        }

        internal void Detach()
        {
            if (!_attached)
            {
                return;
            }

            _attached = false;
            StopAllAnimations();
            _layer.Remove(this);
        }

        internal void ApplyTheme()
        {
            var highContrast = ApplicationTheme.HighContrastEnabled;
            if (highContrast)
            {
                _previewBorder.Effect = null;
                _previewBorder.CornerRadius = new CornerRadius(0);
            }
            else
            {
                _previewBorder.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
                if (_viewport.TryFindResource("OverlayDiffuseShadow") is Effect shadow)
                {
                    _previewBorder.Effect = shadow;
                }
                else
                {
                    _previewBorder.Effect = null;
                }
            }

            if (!ApplicationTheme.ClientAreaAnimationEnabled)
            {
                StopAllAnimations();
                _previewBorder.Opacity = TargetPreviewOpacity();
                _previewScale.ScaleX = 1.0;
                _previewScale.ScaleY = 1.0;
            }
            else if (_attached)
            {
                _previewBorder.BeginAnimation(OpacityProperty, null);
                _previewBorder.Opacity = TargetPreviewOpacity();
            }
        }

        internal void UpdatePosition(
            double cardLeft,
            double cardWidth,
            double previewTop,
            double indicatorCenterY,
            bool animateIndicator)
        {
            var widthChanged = Math.Abs(_cardWidth - cardWidth) > 0.25 || Math.Abs(_cardLeft - cardLeft) > 0.25;
            _cardLeft = cardLeft;
            _cardWidth = cardWidth;
            _previewBorder.Width = cardWidth;
            _indicatorHost.Width = cardWidth;
            _previewTranslate.Y = previewTop;

            var targetIndicatorTop = indicatorCenterY - (IndicatorHeightDip / 2.0);
            var duration = animateIndicator && _indicatorInitialized ? ResolvePressDuration() : TimeSpan.Zero;
            _indicatorInitialized = true;
            if (duration <= TimeSpan.Zero)
            {
                _indicatorTranslate.BeginAnimation(TranslateTransform.YProperty, null);
                _indicatorTranslate.Y = targetIndicatorTop;
            }
            else
            {
                var animation = new DoubleAnimation(targetIndicatorTop, new Duration(duration))
                {
                    EasingFunction = ResolveEaseOut()
                };
                _indicatorTranslate.BeginAnimation(
                    TranslateTransform.YProperty,
                    animation,
                    HandoffBehavior.SnapshotAndReplace);
            }

            if (widthChanged)
            {
                InvalidateArrange();
            }
        }

        protected override int VisualChildrenCount => _visuals?.Count ?? 0;

        protected override Visual GetVisualChild(int index) => _visuals[index];

        protected override AutomationPeer? OnCreateAutomationPeer() => null;

        protected override Size MeasureOverride(Size constraint)
        {
            _previewBorder.Measure(new Size(_cardWidth, PreviewHeight));
            _indicatorHost.Measure(new Size(_cardWidth, IndicatorHeightDip));
            return new Size(
                _viewport.ActualWidth > 0 ? _viewport.ActualWidth : constraint.Width,
                _viewport.ActualHeight > 0 ? _viewport.ActualHeight : constraint.Height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _previewBorder.Arrange(new Rect(_cardLeft, 0, _cardWidth, PreviewHeight));
            _indicatorHost.Arrange(new Rect(_cardLeft, 0, _cardWidth, IndicatorHeightDip));
            return finalSize;
        }

        private double TargetPreviewOpacity() =>
            ApplicationTheme.HighContrastEnabled ? HighContrastPreviewOpacity : DayPreviewOpacity;

        private TimeSpan ResolvePressDuration()
        {
            var configured = _viewport.TryFindResource("MotionPressDuration") is Duration { HasTimeSpan: true } duration
                ? duration.TimeSpan
                : MotionTokens.PressDuration;
            return ApplicationTheme.GetEffectiveMotionDuration(configured);
        }

        private IEasingFunction ResolveEaseOut() =>
            _viewport.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut();

        private void StopAllAnimations()
        {
            var currentIndicatorY = _indicatorTranslate.Y;
            _previewBorder.BeginAnimation(OpacityProperty, null);
            _previewScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _previewScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _indicatorTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            _indicatorTranslate.Y = currentIndicatorY;
        }
    }
}
