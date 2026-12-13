using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

// 只改前景的不透明度，布局与背景保持同一帧。按每个字形的实拍差分取最不利底色。
internal static partial class ValidationReport
{
    internal sealed record Sample(string Text, Color Ink, Color Background, double Ratio, int Count);

    internal static IReadOnlyList<Sample> MeasureClockContrast(FrameworkElement root, IEnumerable<TextBlock> labels)
    {
        var targets = labels.Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text)).ToArray();
        var visible = Pixels(root);
        byte[] background;
        try
        {
            foreach (var text in targets)
            {
                if (text.Opacity != 1) throw new InvalidOperationException("读数存在半透明文字");
                text.SetCurrentValue(UIElement.OpacityProperty, 0d);
            }
            background = Pixels(root);
        }
        finally
        {
            foreach (var text in targets) text.SetCurrentValue(UIElement.OpacityProperty, 1d);
        }
        var result = new List<Sample>();
        foreach (var text in targets)
        {
            var rect = text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize));
            var ink = ((SolidColorBrush)text.Foreground).Color;
            var minimum = double.PositiveInfinity;
            Color worst = default;
            var count = 0;
            for (var y = (int)Math.Floor(rect.Y); y < Math.Ceiling(rect.Bottom); y++)
            for (var x = (int)Math.Floor(rect.X); x < Math.Ceiling(rect.Right); x++)
            {
                var i = 4 * (520 * y + x);
                if (Math.Abs(visible[i] - background[i]) + Math.Abs(visible[i + 1] - background[i + 1]) +
                    Math.Abs(visible[i + 2] - background[i + 2]) < 12) continue;
                if (background[i + 3] != 255 || ink.A != 255) throw new InvalidOperationException($"{text.Text} 文字或底色不透明度不足");
                var color = Color.FromRgb(background[i + 2], background[i + 1], background[i]);
                var ratio = ValidationReport.ContrastRatio(ink, color);
                if (ratio < minimum) (minimum, worst) = (ratio, color);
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
        var frame = new RenderTargetBitmap(520, 390, 96, 96, PixelFormats.Pbgra32);
        frame.Render(root);
        var pixels = new byte[520 * 390 * 4];
        frame.CopyPixels(pixels, 520 * 4, 0);
        return pixels;
    }
}
