using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MinminCountdown.WindowVerification;

internal static partial class ValidationReport
{
    // 半透明云座和下沿花丛占用不同深度。只核实际 alpha 边缘与交界处的合成像素。
    private static bool CoastAnchorsMatch(PlushSceneCapture scene, Rect card, Rect header)
    {
        if (scene.Bounds is not [{ } cloud, { } left, { } right]) return false;
        static bool Anchored(Rect actual, Rect expected) =>
            Math.Abs(actual.Left - expected.Left) <= 1 && Math.Abs(actual.Right - expected.Right) <= 1 &&
            Math.Abs(actual.Top - expected.Top) <= 1 && Math.Abs(actual.Bottom - expected.Bottom) <= 1;
        return Anchored(cloud, new Rect(202, 3, 116, 63)) && Anchored(left, new Rect(11, 217, 113, 74)) &&
            Anchored(right, new Rect(405, 205, 102, 93)) && Anchored(card, new Rect(29, 62, 457, 304)) &&
            Anchored(header, new Rect(35, 63, 450, 42)) &&
            Rect.Intersect(cloud, header).Height >= 2 && Rect.Intersect(cloud, card).Height >= 3 &&
            !AlphaAvoids(scene, [new Rect(cloud.Left, header.Top, cloud.Width, 2)], 32) &&
            !AlphaAvoids(scene, [new Rect(card.Left - 1, left.Top, 2, left.Height)], 32) &&
            !AlphaAvoids(scene, [new Rect(card.Right - 1, right.Top, 2, right.Height)], 32);
    }

    internal static bool CoastFocusGapPasses(FloatingWindow window, Border ring)
    {
        var root = window.TaskWrap;
        var capsule = window.CoastIndicator;
        var outline = BoundsIn(ring, root);
        var fill = BoundsIn(capsule, root);
        if (ring.BorderBrush is not SolidColorBrush ink || ring.BorderThickness != new Thickness(2) ||
            ring.CornerRadius != new CornerRadius(18) || capsule.CornerRadius != new CornerRadius(16) ||
            fill.Left - outline.Left < 3 || fill.Top - outline.Top < 3 ||
            outline.Right - fill.Right < 3 || outline.Bottom - fill.Bottom < 3) return false;

        var frame = Pixels(root);
        bool MeetsContrastAt(double x, double y)
        {
            if (x < 0 || x >= 520 || y < 0 || y >= 390) return false;
            var i = 4 * (520 * (int)y + (int)x);
            return frame[i + 3] == 255 && ApplicationTheme.MeetsContrast(ink.Color,
                Color.FromRgb(frame[i + 2], frame[i + 1], frame[i]), 3);
        }

        var center = fill.Top + fill.Height / 2;
        foreach (var x in new[] { fill.Left + 16, fill.Right - 16 })
        {
            if (!MeetsContrastAt(x, fill.Top - 1) || !MeetsContrastAt(x, fill.Bottom)) return false;
            // 圆角外沿按两侧各两条对角线采样，避开抗锯齿本身。
            var dx = x < outline.Left + outline.Width / 2 ? -15 : 15;
            if (!MeetsContrastAt(x + dx, center - 15) || !MeetsContrastAt(x + dx, center + 15)) return false;
        }
        return MeetsContrastAt(fill.Left - 1, center) && MeetsContrastAt(fill.Right, center);
    }
}
