using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifySceneSensitivity(FloatingWindow window, string folder)
    {
        var scene = window.FloatingPlushScene;
        var petals = window.DuskPetals;
        var top = Canvas.GetTop(petals);
        var opacity = scene.Opacity;
        ValidationReport.VerifyCoastComposition(window);
        try
        {
            scene.Opacity = 0;
            ExpectFailure(folder, "plush-parent", "未合成", () => ValidationReport.VerifyCoastComposition(window));
            scene.Opacity = opacity;
            Canvas.SetTop(petals, window.OpenManagerButton.TranslatePoint(new Point(), scene).Y);
            window.UpdateLayout();
            ExpectFailure(folder, "petals-over-command", "遮挡", () => ValidationReport.VerifyCoastComposition(window));
        }
        finally
        {
            scene.Opacity = opacity;
            Canvas.SetTop(petals, top);
            window.UpdateLayout();
        }
        ValidationReport.VerifyCoastComposition(window);
    }

    private static void VerifyGlyphSensitivity(FrameworkElement root, TextBlock seconds, string folder)
    {
        var box = (Border)seconds.Parent;
        var background = box.Background;
        var clip = seconds.Clip;
        try
        {
            var sameInk = ((SolidColorBrush)seconds.Foreground).Color;
            var backing = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            backing.GradientStops.Add(new GradientStop(sameInk, .5));
            backing.GradientStops.Add(new GradientStop(Colors.Transparent, .5));
            box.Background = backing;
            ExpectFailure(folder, "glyph-same-ink", "对比", () => ValidationReport.MeasureClockContrast(root, [seconds]));
            box.Background = background;
            seconds.Clip = new RectangleGeometry(new Rect(0, 0, seconds.ActualWidth / 2, seconds.ActualHeight));
            ExpectFailure(folder, "glyph-clip", "裁切", () => ValidationReport.MeasureClockContrast(root, [seconds]));
        }
        finally
        {
            box.Background = background;
            seconds.Clip = clip;
        }
    }

    private static void ExpectFailure(string folder, string name, string reason, Action probe)
    {
        try { probe(); }
        catch (InvalidOperationException error) when (error.Message.Contains(reason, StringComparison.Ordinal))
        {
            File.AppendAllText(Path.Combine(folder, "negatives.txt"), $"{name}: {error.Message}{Environment.NewLine}");
            return;
        }
        throw new InvalidOperationException($"未拦下反例 {name}");
    }
}
