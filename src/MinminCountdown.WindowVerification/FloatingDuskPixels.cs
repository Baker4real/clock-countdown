using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown.WindowVerification;

internal static partial class ValidationReport
{
    internal sealed record Sample(string Text, Color Ink, Color Background, double Ratio, int Count);

    // 用同一布局的黑字和白字求字形遮罩，图案和实际前景同色的笔画也必须入样。
    internal static IReadOnlyList<Sample> MeasureClockContrast(FrameworkElement root, IEnumerable<TextBlock> labels)
    {
        root.UpdateLayout();
        var targets = labels.ToDictionary(t => t, t => (SolidColorBrush)t.Foreground);
        if (targets.Count == 0 || targets.Keys.Any(t => !t.IsVisible || t.Opacity != 1 || string.IsNullOrWhiteSpace(t.Text)))
            throw new InvalidOperationException("读数未完全显示");
        var visible = Pixels(root);
        byte[] black, white, background;
        try
        {
            foreach (var text in targets.Keys) text.SetCurrentValue(TextBlock.ForegroundProperty, Brushes.White);
            white = Pixels(root);
            foreach (var text in targets.Keys) text.SetCurrentValue(TextBlock.ForegroundProperty, Brushes.Black);
            black = Pixels(root);
            foreach (var text in targets.Keys) text.SetCurrentValue(UIElement.OpacityProperty, 0d);
            background = Pixels(root);
        }
        finally
        {
            foreach (var (text, brush) in targets)
            {
                text.SetCurrentValue(TextBlock.ForegroundProperty, brush);
                text.SetCurrentValue(UIElement.OpacityProperty, 1d);
            }
            root.UpdateLayout();
        }
        var result = new List<Sample>();
        foreach (var (text, brush) in targets)
        {
            // 按未裁剪的实际字形外接框逐层检查视口和 Clip，避免只量到可见子串。
            var glyphs = VisualTreeHelper.GetDrawing(text)?.Bounds ?? Rect.Empty;
            if (glyphs.IsEmpty || text.TextTrimming != TextTrimming.None &&
                FormatText(text, VisualTreeHelper.GetDpi(text)).Width > text.ActualWidth + .5)
                throw new InvalidOperationException($"文字 {text.Text} 缺字或裁切");
            for (Visual node = text; node != root; node = (Visual)VisualTreeHelper.GetParent(node))
            {
                if (VisualTreeHelper.GetClip(node) is not { } clip) continue;
                var inkBounds = node == text ? glyphs : text.TransformToAncestor(node).TransformBounds(glyphs);
                if (clip.FillContainsWithDetail(new RectangleGeometry(inkBounds)) != IntersectionDetail.FullyContains)
                    throw new InvalidOperationException($"文字 {text.Text} 被 {node.GetType().Name} 裁切");
            }
            var rect = text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize));
            if (!new Rect(root.RenderSize).Contains(rect)) throw new InvalidOperationException($"文字 {text.Text} 被窗口裁切");
            var ink = brush.Color;
            var minimum = double.PositiveInfinity;
            Color worst = default;
            var count = 0;
            for (var y = (int)Math.Floor(rect.Y); y < Math.Ceiling(rect.Bottom); y++)
            for (var x = (int)Math.Floor(rect.X); x < Math.Ceiling(rect.Right); x++)
            {
                var i = 4 * (520 * y + x);
                var coverage = white[i] - black[i];
                if (coverage <= 0) continue;
                if (background[i + 3] != 255 || ink.A != 255 || brush.Opacity != 1)
                    throw new InvalidOperationException($"{text.Text} 文字或底色不透明度不足");
                var color = Color.FromRgb(background[i + 2], background[i + 1], background[i]);
                var ratio = ContrastRatio(ink, color);
                if (ratio < minimum) (minimum, worst) = (ratio, color);
                if (coverage >= 64 && ratio >= 4.5 && Math.Abs(visible[i] - background[i]) +
                    Math.Abs(visible[i + 1] - background[i + 1]) + Math.Abs(visible[i + 2] - background[i + 2]) < 12)
                    throw new InvalidOperationException($"文字 {text.Text} 在 {x},{y} 被遮挡或裁切");
                count++;
            }
            if (count < 3 || minimum < 4.5)
                throw new InvalidOperationException($"文字 {text.Text} 像素 {count}，前景 {ink}、最差底色 {worst}，对比 {minimum:F3}");
            result.Add(new Sample(text.Text, ink, worst, minimum, count));
        }
        return result;
    }

    private static byte[] Pixels(FrameworkElement root)
    {
        root.UpdateLayout();
        var frame = new RenderTargetBitmap(520, 390, 96, 96, PixelFormats.Pbgra32);
        frame.Render(root);
        var pixels = new byte[520 * 390 * 4];
        frame.CopyPixels(pixels, 520 * 4, 0);
        return pixels;
    }
}
