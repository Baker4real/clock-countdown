using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static Color Pixel(BitmapSource frame, double x, double y)
    {
        var pixel = new byte[4];
        frame.CopyPixels(new Int32Rect((int)x, (int)y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    private static void VerifyFocusGap(FloatingWindow window, BitmapSource frame, Color track)
    {
        var tab = window.FloatingCountdownsButton;
        var ring = (Border)tab.Template.FindName("FocusRing", tab);
        var bounds = Bounds(ring, window.TaskWrap);
        var selected = Bounds(window.CoastIndicator, window.TaskWrap);
        var x = bounds.Left + bounds.Width / 2;
        Require(Keyboard.FocusedElement == tab && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(tab) &&
            ring.BorderThickness == new Thickness(2) && ValidationReport.RenderedOuterContrast(window.TaskWrap, ring) >= 3 &&
            selected.Top - bounds.Top >= 3 && bounds.Bottom - selected.Bottom >= 3 &&
            selected.Left - bounds.Left >= 3 && bounds.Right - selected.Right >= 3 &&
            Pixel(frame, x, selected.Top - 1) == track && Pixel(frame, x, selected.Bottom) == track &&
            ApplicationTheme.MeetsContrast(Pixel(frame, x, bounds.Top + 1), track, 3),
            $"焦点与选中底未分隔，环 {bounds} 胶囊 {selected} 间隙 {Pixel(frame, x, selected.Top - 1)} / {Pixel(frame, x, selected.Bottom)}");
    }

    private static void VerifyCustomContrast(FloatingWindow window, string folder)
    {
        var palette = new ApplicationTheme.SystemContrastPalette(Colors.Ivory, Colors.MidnightBlue,
            Colors.Black, Colors.Lime, Colors.DarkBlue, Colors.Yellow, Colors.Gray);
        var root = window.TaskWrap;
        var tab = window.FloatingCountdownsButton;
        var position = new Point(window.Left, window.Top);
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(palette);
            window.UpdateLayout();
            var frame = Capture(root, folder, "34-custom");
            VerifyFocusGap(window, frame, palette.Window);
            Require(new Point(window.Left, window.Top) == position && !window.FloatingPlushScene.IsVisible &&
                !window.FloatingDayRasterScene.IsVisible && window.FloatingRows.Children.Count == 2 &&
                window.FloatingBodyScroller.ScrollableHeight == 0 && window.FloatingCountdownsButton.IsChecked == true &&
                VisualDescendants<TextBlock>(window.FloatingRows).All(t => t.IsVisible && t.Foreground is SolidColorBrush ink && ink.Color == palette.WindowText) &&
                Pixel(frame, 260, 220) == palette.Window, "窗口与控件不同底色时读数、列表或位置错误");
            foreach (var command in new Control[] { tab, window.FloatingNotesButton, window.OpenManagerButton })
            {
                var host = (FrameworkElement)command.Template.FindName("InteractionSurface", command);
                var surface = (Border)command.Template.FindName("Surface", command);
                var bounds = Bounds(command, root);
                var expectedInk = command == tab ? palette.HighlightText : palette.WindowText;
                var expectedFace = command == tab ? palette.Highlight : palette.Window;
                try
                {
                    foreach (var pressed in new[] { false, true })
                    {
                        MotionBehavior.SetInputForValidation(host, true, pressed);
                        WindowValidationInput.Pump(window.Dispatcher);
                        var state = pressed ? "pressed" : "hover";
                        var image = Capture(root, folder, $"34-{command.Name}-{state}");
                        var face = Pixel(image, bounds.Left + 9, bounds.Top + bounds.Height / 2);
                        Require(face == expectedFace && command.Foreground is SolidColorBrush ink && ink.Color == expectedInk &&
                            ApplicationTheme.MeetsContrast(ink.Color, face, 4.5) && Bounds(command, root) == bounds &&
                            Math.Abs(surface.RenderTransform.Value.M11 - (pressed ? .97 : 1)) < .001,
                            $"{command.Name} {state} 可见底色/前景不成对 {face}/{command.Foreground}");
                    }
                }
                finally { MotionBehavior.ClearInputForValidation(host); }
            }
        }
        window.UpdateLayout();
        VerifyFocusGap(window, Capture(root, folder, "34-custom-restored"), Color.FromRgb(255, 254, 253));
        Require(new Point(window.Left, window.Top) == position && window.DuskBay.IsVisible &&
            window.CoastIndicator.Background is LinearGradientBrush && window.FloatingTitle.Foreground.ToString() == "#FF313456",
            "自定义对比度关闭后场景、位置或前景未恢复");
    }
}
