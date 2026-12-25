using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MinminCountdown;

// #365：共享滚动上下文提示。所有方向判断都来自 ScrollViewer 的实际 offset/viewport/extent；
// 非虚拟列表可另供业务内容 span 以排除首尾固定留白，悬浮窗还可提供 sticky 不透明区。
internal sealed class ScrollContextHint : IDisposable
{
    private static readonly TimeSpan RevealDelay = TimeSpan.FromSeconds(1.2);
    private const double SharedFadeLength = 18;
    private const double SharedAboveOpacity = 0.18;
    private const double SharedBelowOpacity = 0.10;
    private const double StickyFadeLength = 18;
    private const double StickyEdgeOpacity = 0.4;

    private readonly ScrollViewer _scroller;
    private readonly Func<Visual, (double Top, double Bottom)?>? _contentSpan;
    private readonly Func<Visual, Rect?>? _stickyRect;
    private readonly DispatcherTimer _revealTimer;
    private ScrollContentPresenter? _presenter;
    private MaskKey? _applied;
    private bool _pendingReveal;
    private bool _disposed;

    public ScrollContextHint(
        ScrollViewer scroller,
        Func<Visual, (double Top, double Bottom)?>? contentSpan = null,
        Func<Visual, Rect?>? stickyRect = null)
    {
        _scroller = scroller;
        _contentSpan = contentSpan;
        _stickyRect = stickyRect;
        _revealTimer = new DispatcherTimer(DispatcherPriority.Background, scroller.Dispatcher)
        {
            Interval = RevealDelay
        };
        _revealTimer.Tick += OnReveal;
        _scroller.ScrollChanged += OnScrollChanged;
        _scroller.LayoutUpdated += OnLayoutUpdated;
        _scroller.SizeChanged += OnLayoutUpdated;
        _scroller.IsVisibleChanged += OnIsVisibleChanged;
        _scroller.Unloaded += OnUnloaded;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        BeginReveal();
    }

    // 非虚拟列表直接取首尾行的布局边界，不计外边距，也不跟随完成补位的渲染位移。
    internal static (double Top, double Bottom)? RowSpan(Visual presenter, Panel rows) =>
        rows.Children.Count == 0 ? null : LayoutSpan(presenter,
            (FrameworkElement)rows.Children[0], (FrameworkElement)rows.Children[^1]);

    internal static (double Top, double Bottom)? LayoutSpan(
        Visual presenter, FrameworkElement? first, FrameworkElement? last)
    {
        if (first is not { IsVisible: true, ActualHeight: > 0 } ||
            last is not { IsVisible: true, ActualHeight: > 0 })
        {
            return null;
        }

        static double LayoutTop(FrameworkElement element, Visual presenter) =>
            VisualTreeHelper.GetParent(element) is Visual parent
                ? parent.TransformToVisual(presenter).Transform((Point)VisualTreeHelper.GetOffset(element)).Y
                : 0;

        var top = LayoutTop(first, presenter);
        var lastTop = ReferenceEquals(first, last) ? top : LayoutTop(last, presenter);
        return (top, lastTop + last.ActualHeight);
    }

    internal void Refresh()
    {
        if (!_pendingReveal)
        {
            ApplyCurrent();
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        // 每次真实滚动先撤掉旧方向；到顶/到底因此不会把旧渐隐多留 1.2 秒。
        _revealTimer.Stop();
        _pendingReveal = false;
        SetMask(null);
        BeginReveal();
    }

    private void OnLayoutUpdated(object? sender, EventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (!_scroller.IsVisible && _applied is null && !_pendingReveal && !_revealTimer.IsEnabled)
        {
            return;
        }

        if (_pendingReveal)
        {
            if (!ReadTarget().Active)
            {
                CancelAndClear();
            }
            return;
        }

        // 内容、布局、视口与工作区变化直接按最新真实几何重算，不沿用旧画刷。
        ApplyCurrent();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true)
        {
            BeginReveal();
        }
        else
        {
            CancelAndClear();
        }
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        if (ApplicationTheme.HighContrastEnabled)
        {
            CancelAndClear();
            return;
        }

        _revealTimer.Stop();
        _pendingReveal = false;
        ApplyCurrent();
    }

    private void OnReveal(object? sender, EventArgs args)
    {
        _revealTimer.Stop();
        _pendingReveal = false;
        ApplyCurrent();
    }

    private void BeginReveal()
    {
        if (_disposed || !ReadTarget().Active)
        {
            CancelAndClear();
            return;
        }

        _pendingReveal = true;
        SetMask(null);
        _revealTimer.Start();
    }

    private void CancelAndClear()
    {
        _revealTimer.Stop();
        _pendingReveal = false;
        SetMask(null);
    }

    private void ApplyCurrent()
    {
        if (_disposed)
        {
            return;
        }

        var target = ReadTarget();
        if (!target.Active || target.Presenter is null)
        {
            CancelAndClear();
            return;
        }

        if (ReferenceEquals(_presenter, target.Presenter) && _applied == target.Key)
        {
            return;
        }

        SetMask(target.Key, target.Presenter);
    }

    private Target ReadTarget()
    {
        if (_disposed || ApplicationTheme.HighContrastEnabled || !_scroller.IsVisible ||
            _scroller.Template?.FindName("PART_ScrollContentPresenter", _scroller) is not ScrollContentPresenter presenter)
        {
            return default;
        }

        var height = presenter.ActualHeight;
        var width = presenter.ActualWidth;
        if (height <= 0 || width <= 0 || _scroller.ScrollableHeight <= 0.5 ||
            double.IsNaN(_scroller.VerticalOffset) || double.IsNaN(_scroller.ViewportHeight) ||
            double.IsNaN(_scroller.ExtentHeight))
        {
            return default;
        }

        var above = _scroller.VerticalOffset > 0.5;
        var below = _scroller.VerticalOffset + _scroller.ViewportHeight < _scroller.ExtentHeight - 0.5;
        if (_contentSpan is not null)
        {
            if (_contentSpan(presenter) is not { } span)
            {
                return default;
            }
            above = span.Top < -0.5;
            below = span.Bottom > height + 0.5;
            if (!above && !below)
            {
                return default;
            }
        }

        Rect? sticky = above ? _stickyRect?.Invoke(presenter) : null;
        if (sticky is { IsEmpty: true })
        {
            sticky = null;
        }
        return new Target(true, presenter, new MaskKey(width, height, above, below, sticky));
    }

    private void SetMask(MaskKey? key, ScrollContentPresenter? presenter = null)
    {
        var target = presenter ?? _presenter;
        if (target is not null && (key is not null || target.OpacityMask is not null))
        {
            target.OpacityMask = key is null ? null : CreateMask(key);
        }
        _presenter = key is null && presenter is null ? _presenter : target;
        _applied = key;
    }

    private static Brush CreateMask(MaskKey key)
    {
        var height = key.Height;
        var stops = new List<GradientStop>();
        void Add(double opacity, double offset) => stops.Add(new GradientStop(
            Color.FromArgb((byte)Math.Round(byte.MaxValue * opacity), 0, 0, 0),
            Math.Clamp(offset, 0, 1)));

        var both = key.Above && key.Below;
        // #365：普通共享列表只有 18 DIP 渐变，不另加挡板；sticky 的不透明区和 18 DIP 起点单独合成。
        var sharedFade = Math.Min(SharedFadeLength, height / (both ? 2 : 1));
        var stickyCoverBottom = 0d;
        if (key.Above)
        {
            if (key.Sticky is { } sticky)
            {
                // sticky 本身与其上方完全不透明；18 DIP / 40% 渐隐从它下沿重新开始。
                stickyCoverBottom = Math.Clamp(sticky.Bottom, 0, height);
                // 小视口两侧提示不得交叠成额外暗带；sticky 渐隐在下缘渐隐起点前结束。
                var oppositeFadeStart = key.Below ? height - sharedFade : height;
                var fade = Math.Min(StickyFadeLength, Math.Max(0, oppositeFadeStart - stickyCoverBottom));
                Add(StickyEdgeOpacity, 0);
                Add(StickyEdgeOpacity, stickyCoverBottom / height);
                Add(1, (stickyCoverBottom + fade) / height);
            }
            else
            {
                Add(SharedAboveOpacity, 0);
                Add(1, sharedFade / height);
            }
        }
        else
        {
            Add(1, 0);
        }

        if (key.Below)
        {
            Add(1, 1 - sharedFade / height);
            Add(SharedBelowOpacity, 1);
        }
        else
        {
            Add(1, 1);
        }

        var gradient = new LinearGradientBrush(
            new GradientStopCollection(stops.OrderBy(stop => stop.Offset)),
            new Point(0, 0),
            new Point(0, height))
        {
            MappingMode = BrushMappingMode.Absolute
        };
        gradient.Freeze();
        if (key.Sticky is null || stickyCoverBottom <= 0)
        {
            return gradient;
        }

        var bounds = new Rect(0, 0, key.Width, height);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(gradient, null, new RectangleGeometry(bounds)));
        drawing.Children.Add(new GeometryDrawing(
            Brushes.Black,
            null,
            new RectangleGeometry(new Rect(0, 0, key.Width, stickyCoverBottom))));
        var composite = new DrawingBrush(drawing)
        {
            Viewbox = bounds,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = bounds,
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            TileMode = TileMode.None
        };
        composite.Freeze();
        return composite;
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CancelAndClear();
        _disposed = true;
        _revealTimer.Tick -= OnReveal;
        _scroller.ScrollChanged -= OnScrollChanged;
        _scroller.LayoutUpdated -= OnLayoutUpdated;
        _scroller.SizeChanged -= OnLayoutUpdated;
        _scroller.IsVisibleChanged -= OnIsVisibleChanged;
        _scroller.Unloaded -= OnUnloaded;
        ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        _presenter = null;
    }

    private sealed record MaskKey(double Width, double Height, bool Above, bool Below, Rect? Sticky);
    private readonly record struct Target(bool Active, ScrollContentPresenter? Presenter, MaskKey Key);
}
