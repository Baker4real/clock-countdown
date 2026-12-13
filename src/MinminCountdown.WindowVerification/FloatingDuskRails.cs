using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifyLegacyRails(string folder)
    {
        var saturday = Now.AddDays(3);
        DualWindowValidationFixture.Run("floating-legacy-rails", fixture =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            Apply(fixture.Workspace, new SaveCountdownChange(null, "海边散步", saturday.AddDays(1), []), dispatcher);
            Apply(fixture.Workspace, new SaveNoteChange(null, "带上相机", saturday.Date, false, [], []), dispatcher);
            fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var refresh = fixture.Calendar.RefreshAsync(saturday, CancellationToken.None);
            Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000), "休息日日历未加载");
            fixture.ShowWindows();
            var window = fixture.Floating;
            window.UpdateTime(saturday);
            var root = window.TaskWrap;
            var pill = window.CoastIndicator;
            var errors = new List<string>();
            using var contrast = ApplicationTheme.OverrideHighContrastForValidation(true);
            contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White, Colors.Black,
                Colors.White, Colors.Cyan, Colors.Black, Colors.Silver));
            foreach (var (tab, label, name) in new[] { (window.FloatingCountdownsButton, "海边散步", "legacy-target"),
                         (window.FloatingNotesButton, "带上相机", "legacy-notes") })
            {
                window.UpdateLayout();
                Click(window, tab);
                window.UpdateLayout();
                var frame = Capture(root, folder, name);
                var bounds = Bounds(pill, root);
                var track = Bounds(window.FloatingHeaderSegmentTrack, root);
                var railPixels = 0;
                var overwritten = new List<Point>();
                var opacity = pill.Opacity;
                try
                {
                    pill.SetCurrentValue(UIElement.OpacityProperty, 0d);
                    var bare = Capture(root, folder, name + "-track");
                    // 黑底白轨。只取最靠近外侧的半圆，避开标签，比较加上胶囊前后轨道上每个亮像素。
                    var left = tab == window.FloatingCountdownsButton ? track.Left : track.Right - track.Height / 2;
                    for (var y = (int)track.Top; y < track.Bottom; y++)
                    for (var x = (int)left; x < left + track.Height / 2; x++)
                    {
                        var rail = Pixel(bare, x, y);
                        if (rail.R < 64 || rail.R != rail.G || rail.G != rail.B) continue;
                        railPixels++;
                        if (rail != Pixel(frame, x, y)) overwritten.Add(new Point(x, y));
                    }
                }
                finally { pill.SetCurrentValue(UIElement.OpacityProperty, opacity); }
                var detail = $"{name} radius={pill.CornerRadius} bounds={bounds} rail={railPixels} railOverlap={overwritten.Count} {string.Join(" ", overwritten.Take(12))}";
                File.AppendAllText(Path.Combine(folder, "legacy-rails.txt"), detail + Environment.NewLine);
                if (window.FloatingCountdownsButton.IsChecked != (tab == window.FloatingCountdownsButton) ||
                    window.FloatingNotesButton.IsChecked != (tab == window.FloatingNotesButton) ||
                    !window.FloatingHeaderSegmentTrack.IsVisible || railPixels == 0 ||
                    !VisualDescendants<TextBlock>(window.FloatingRows).Any(t => t.IsVisible && t.Text == label) ||
                    Pixel(frame, bounds.Left + 9, bounds.Top + bounds.Height / 2) != Colors.Cyan ||
                    bounds.Height != 32 || pill.CornerRadius != new CornerRadius(bounds.Height / 2) || overwritten.Count != 0)
                    errors.Add(detail);
            }
            Require(errors.Count == 0, "旧页签高对比度轨道或胶囊错误 " + string.Join(" / ", errors));
            return true;
        }, store: new SettingsStore(clock: new FixedClock(saturday)));
    }
}
