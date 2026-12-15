using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MinminCountdown;

public sealed partial class FloatingWindow
{
    // 保留原行树、焦点与滚动条。紧凑倒计时页固定主项与底栏，仅让完整落在中间可视区的次项显示。
    private void UpdateCompactViewport()
    {
        if (!_compact || _clock?.Parent is not Border primary)
        {
            if (FloatingStatusLine.RenderTransform != Transform.Identity)
                FloatingStatusLine.RenderTransform = Transform.Identity;
            return;
        }

        var offset = FloatingBodyScroller.VerticalOffset;
        if (FloatingBodyScroller.ViewportHeight <= 0 || primary.ActualHeight <= 0) return;
        var top = VisualTreeHelper.GetOffset(FloatingRows).Y;
        var pinned = Math.Max(0, offset - top);
        if (primary.RenderTransform is not TranslateTransform shift || shift.IsFrozen)
            primary.RenderTransform = shift = new TranslateTransform();
        shift.Y = pinned;

        var statusPinned = Math.Min(0, offset - FloatingBodyScroller.ScrollableHeight);
        if (FloatingStatusLine.RenderTransform is not TranslateTransform statusShift || statusShift.IsFrozen)
            FloatingStatusLine.RenderTransform = statusShift = new TranslateTransform();
        statusShift.Y = statusPinned;

        var first = primary.ActualHeight + pinned;
        var statusTop = VisualTreeHelper.GetOffset(FloatingStatusLine).Y + statusPinned;
        var viewportBottom = offset + FloatingBodyScroller.ViewportHeight;
        var end = Math.Min(viewportBottom, statusTop) - top;
        for (var i = 1; i < FloatingRows.Children.Count; i++)
        {
            var row = (FrameworkElement)FloatingRows.Children[i];
            var y = VisualTreeHelper.GetOffset(row).Y;
            row.Clip = y < first - .5 || y + row.ActualHeight > end + .5 ? Geometry.Empty : null;
        }
    }
}

internal sealed record PersonalClockLayout(double[] Widths, double Inset, double FontSize, bool Fits)
{
    // 在创建分格时按最宽数字留位，同时满足等宽 TextBlock 测量与 FormattedText 字形外伸 + 2 DIP 余量。
    // 同形刷新只换文本，列宽和单位位置不随秒数跳动。
    internal static PersonalClockLayout Fit(
        IReadOnlyList<(TextBlock Value, TextBlock Unit)> parts, double availableWidth, double initialFontSize)
    {
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        var sample = parts[0].Value;
        var dpi = VisualTreeHelper.GetDpi(sample);
        var digit = new TextBlock { FontFamily = sample.FontFamily, FontWeight = sample.FontWeight };
        VisualTreeHelper.SetRootDpi(digit, dpi);
        digit.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
        var typeface = new Typeface(sample.FontFamily, sample.FontStyle, sample.FontWeight, sample.FontStretch);
        var remaining = availableWidth;
        foreach (var (_, unit) in parts)
        {
            unit.Measure(unbounded);
            remaining -= unit.DesiredSize.Width; // 包括数值与单位之间的间距。
        }

        var widths = new double[parts.Count];
        var formattedCache = new Dictionary<int, double>();
        var size = parts.Count == 4 ? Math.Min(initialFontSize, 46) : initialFontSize;
        const double minimum = 13;
        const double glyphReserve = 2;
        while (true)
        {
            digit.FontSize = size;
            var widest = 0d;
            foreach (var number in "0123456789")
            {
                digit.Text = number.ToString();
                digit.Measure(unbounded);
                widest = Math.Max(widest, digit.DesiredSize.Width);
            }
            formattedCache.Clear();
            for (var index = 0; index < parts.Count; index++)
            {
                var count = Math.Max(2, parts[index].Value.Text.Length);
                if (!formattedCache.TryGetValue(count, out var glyphExtent))
                {
                    foreach (var number in "0123456789")
                    {
                        var formatted = new FormattedText(
                            new string(number, count),
                            CultureInfo.CurrentCulture,
                            sample.FlowDirection,
                            typeface,
                            size,
                            Brushes.Black,
                            dpi.PixelsPerDip);
                        glyphExtent = Math.Max(
                            glyphExtent,
                            formatted.WidthIncludingTrailingWhitespace + Math.Max(0, formatted.OverhangTrailing));
                    }
                    formattedCache[count] = glyphExtent;
                }
                widths[index] = Math.Max(
                    Math.Ceiling(widest * count) + 4,
                    Math.Ceiling(glyphExtent + glyphReserve));
            }
            // 常规三单位沿用工作日的 76 DIP 列，四单位用 60 DIP。长天数先借用短列留白。
            var preferred = parts.Count == 4 ? 60 : 76;
            if (widths.Sum(width => Math.Max(width, preferred)) <= remaining)
            {
                for (var index = 0; index < widths.Length; index++)
                    widths[index] = Math.Max(widths[index], preferred);
            }
            var required = widths.Sum();
            var inset = Math.Clamp((remaining - required) / (2 * parts.Count), 0, 8);
            if (required <= remaining || size <= minimum)
                return new PersonalClockLayout(widths, inset, size, required <= remaining);

            // 两侧内距已收尽。按可分给数字的宽度缩小，再用实际字形复测。
            var scaled = Math.Floor(size * remaining / required * 4) / 4;
            size = Math.Max(minimum, Math.Min(size - 0.25, scaled));
        }
    }
}
