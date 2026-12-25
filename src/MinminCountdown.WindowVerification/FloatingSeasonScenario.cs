using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifySeasons(string folder, ApplicationTheme theme, Func<FloatingWindow, bool> arrivalIdle)
    {
        FloatingSeasonCalendar.Verify();
        folder = Directory.CreateDirectory(Path.Combine(folder, "seasons")).FullName;
        try
        {
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                WithSeasonWindow(Now, (fixture, clock) => VerifySeasonFrames(fixture, clock, folder));
                var dpiContext = MonitorGeometryValidation.EnterPerMonitorV2ThreadDpiContextForValidation();
                Require(dpiContext != IntPtr.Zero, "四季 DPI 验证未进入 PerMonitorV2");
                try
                {
                    WithSeasonWindow(Now, (fixture, clock) => VerifyMissingSeason(fixture, clock, folder), privateAssets: true);
                }
                finally { MonitorGeometryValidation.RestoreThreadDpiContextForValidation(dpiContext); }
            }
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                WithSeasonWindow(new DateTimeOffset(2030, 2, 28, 9, 59, 59, 770, TimeSpan.Zero),
                    (fixture, clock) => VerifySeasonTransitions(fixture, clock, folder, arrivalIdle));
            }
        }
        finally { theme.Apply(); }
    }

    private static void WithSeasonWindow(DateTimeOffset time, Action<DualWindowValidationFixture, JourneyClock> exercise,
        bool privateAssets = false)
    {
        var clock = new JourneyClock { UtcNow = time };
        DualWindowValidationFixture.Run("floating-seasons", fixture =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            Apply(fixture.Workspace, new SaveCountdownChange(null, "周末去看海", new DateTimeOffset(2031, 1, 15, 0, 0, 0, TimeSpan.Zero), []), dispatcher);
            fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var load = fixture.Calendar.RefreshAsync(time, CancellationToken.None);
            Require(WindowValidationInput.WaitUntil(dispatcher, () => load.IsCompletedSuccessfully, 5000) &&
                fixture.Calendar.State == "Ready", "四季离线日历未加载");
            if (privateAssets)
            {
                foreach (var part in Parts.Append("spring")) fixture.CopyTemporaryAsset($"assets/floating-plush/dusk-{part}.png");
                fixture.WriteTemporaryFile("assets/floating-plush/dusk-winter.png", "invalid PNG");
            }
            fixture.ShowWindows(assetRoot: privateAssets ? fixture.RootPath : null);
            exercise(fixture, clock);
            return true;
        }, store: new SettingsStore(clock: clock));
    }

    private static void VerifySeasonFrames(DualWindowValidationFixture fixture, JourneyClock clock, string folder)
    {
        var window = fixture.Floating;
        var root = window.TaskWrap;
        var id = fixture.Workspace.Snapshot.Settings.Countdowns.Single().Id;
        var position = new Point(window.Left, window.Top);
        byte[]? summer = null;
        Rect[]? layout = null;
        WindowValidationInput.RaiseKey(window.FloatingIncome, Key.Space);
        window.Activate();
        window.FloatingIncome.Focus();
        KeyboardFocusPolicy.ShowForKeyboardInput(window.FloatingIncome);
        foreach (var (season, month) in new[] { ("summer", 7), ("spring", 4), ("autumn", 10), ("winter", 12), ("summer", 7) })
        {
            var name = season == "summer" && summer != null ? "summer-restored" : season;
            // 沿用一个记录 ID，四个工作日皆为 16:31:24，下一目标剩余 1 天 16 时 28 分 36 秒。
            var now = clock.UtcNow = Now.AddMonths(month - 7);
            Apply(fixture.Workspace, new SaveCountdownChange(id, "周末去看海", now.AddDays(1).AddHours(16).AddMinutes(28).AddSeconds(36), []), window.Dispatcher);
            window.UpdateTime(now);
            var frame = VerifyTram(window, folder, name, 206.25);
            VerifySelection(window, frame, false);
            var seasonSource = VerifySeasonArtwork(window, season);
            Require(Pixel(frame, 333, 209) is { R: > 248, G: > 243, B: > 180 } &&
                Pixel(frame, 155, 245) is { R: < 130, B: > 140 } && Pixel(frame, 1, 1).A == 0,
                $"{name} 暮色落日、海面或透明外缘丢失");
            var labels = VisualDescendants<TextBlock>(window.FloatingRows).Where(t => t.IsVisible)
                .Append(window.FloatingTitle).Append(window.FloatingIncome).Append(window.CoastSignature).ToArray();
            var numbers = labels.Where(t => t.FontSize == 62).ToArray();
            Require(numbers.Select(t => t.Text).SequenceEqual(new[] { "01", "28", "36" }) &&
                labels.Any(t => t.Text == "周末去看海") && window.IncomeText == "今日已赚 ¥••••" &&
                window.FloatingTitle.Text == $"{month} 月 17 日", $"{name} 工作日、日期或遮罩不符");
            var bounds = MeasureSeasonLayout(window).Concat(numbers.Select(t => Bounds(t, root))).ToArray();
            layout ??= bounds;
            Require(bounds.SequenceEqual(layout) && new Point(window.Left, window.Top) == position &&
                Keyboard.FocusedElement == window.FloatingIncome, $"{name} 几何或焦点漂移");
            var worst = ValidationReport.MeasureClockContrast(root, labels).MinBy(s => s.Ratio)!;
            var background = CaptureSeasonBackground(window, labels, folder, name);
            summer ??= background;
            var counts = FloatingSeasonPixels.Compare(season, summer, background);
            File.AppendAllText(Path.Combine(folder, "frames.txt"), $"{name} {now:O} {counts} min={worst.Ratio:F4} " +
                $"ink={worst.Ink} background={worst.Background} position={position} bounds={string.Join('|', bounds)}{Environment.NewLine}");
            if (season == "spring")
                ExpectFailure(folder, "missing-spring", "未合成", () => FloatingSeasonPixels.Compare(season, summer, summer));
            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Ivory, Colors.MidnightBlue,
                    Colors.Black, Colors.Lime, Colors.DarkBlue, Colors.Yellow, Colors.Gray));
                window.UpdateLayout();
                var high = Capture(root, folder, name + "-contrast");
                Require(!window.FloatingDayRasterScene.IsVisible && !window.FloatingPlushScene.IsVisible &&
                    !VisualDescendants<Image>(root).Any(i => i.IsVisible) && Pixel(high, 260, 220) == Colors.Ivory &&
                    Keyboard.FocusedElement == window.FloatingIncome, $"{name} 系统对比度仍有装饰或焦点丢失");
            }
            window.UpdateLayout();
            var restoredSource = VerifySeasonArtwork(window, season);
            Require(ReferenceEquals(seasonSource, restoredSource) && Keyboard.FocusedElement == window.FloatingIncome &&
                new Point(window.Left, window.Top) == position &&
                layout.SequenceEqual(MeasureSeasonLayout(window).Concat(numbers.Select(t => Bounds(t, root)))), $"{name} 关闭对比度未还原或重复解码季节图");
        }
    }

    private static byte[] CaptureSeasonBackground(FloatingWindow window, TextBlock[] labels, string folder, string name)
    {
        // 隐去文字但保留布局，使实际笔画下的底色和随月份变化的日期区域都能逐像素对照。
        try
        {
            foreach (var text in labels) text.SetCurrentValue(UIElement.OpacityProperty, 0d);
            var frame = Capture(window.TaskWrap, folder, name + "-background");
            var pixels = new byte[frame.PixelWidth * frame.PixelHeight * 4];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            return pixels;
        }
        finally
        {
            foreach (var text in labels) text.SetCurrentValue(UIElement.OpacityProperty, 1d);
            window.UpdateLayout();
        }
    }

    private static IEnumerable<Rect> MeasureSeasonLayout(FloatingWindow window)
    {
        var root = window.TaskWrap;
        foreach (var command in new FrameworkElement[] { window.FloatingDragHandle, window.FloatingCountdownsButton,
            window.FloatingNotesButton, window.MinimizeToTrayButton, window.OpenManagerButton, window.CloseFloatingButton, window.FloatingIncome })
        {
            var rect = Bounds(command, root);
            var center = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
            Require(command.IsEnabled && command.IsVisible && root.InputHitTest(center) is DependencyObject hit &&
                WindowScenarioAccess.IsVisualDescendantOf(hit, command), $"季节切换后未命中 {command.Name} {rect}");
            yield return rect;
        }
        foreach (var element in new FrameworkElement[] { window.DuskCloud, window.DuskFlowers, window.DuskStation,
            window.DuskPetals, window.DuskTram, window.FloatingBodyScroller, window.FloatingStatusLine })
            yield return Bounds(element, root);
    }

    private static BitmapImage? VerifySeasonArtwork(FloatingWindow window, string season)
    {
        var source = VerifySeasonOverlay(window, season, expectTram: true);
        ValidationReport.VerifyCoastComposition(window);
        return source;
    }

    private static BitmapImage? VerifySeasonOverlay(FloatingWindow window, string season, bool expectTram)
    {
        var root = window.TaskWrap;
        var extras = window.FloatingDayRasterScene.Children.OfType<SilentDecorativeImage>()
            .Where(layer => layer != window.DuskBay && layer != window.DuskTram && layer.IsVisible).ToArray();
        Require(root.RenderSize == new Size(520, 390) && window.DuskBay.IsVisible && window.DuskTram.IsVisible == expectTram &&
            extras.Length == (season == "summer" ? 0 : 1), $"{season} 美术验收失败，海湾、列车或季节图层不全");
        if (extras.Length == 0) return null;
        var image = extras[0];
        var scale = VisualTreeHelper.GetDpi(root).DpiScaleX;
        var children = window.FloatingDayRasterScene.Children;
        var source = image.Source as BitmapImage;
        Require(children.IndexOf(image) > children.IndexOf(window.PinkLight) &&
            children.IndexOf(image) < children.IndexOf(window.DuskTram) &&
            source is { IsFrozen: true } && source.PixelWidth == Math.Ceiling(480 * scale) &&
            Path.GetFileName(source.UriSource.LocalPath) == $"dusk-{season}.png" && Bounds(image, root) == new Rect(20, 188, 480, 112) &&
            !image.IsHitTestVisible && !image.Focusable && UIElementAutomationPeer.CreatePeerForElement(image) == null,
            $"{season} 美术验收失败，季节图错位、层级错误、错季或遮挡");
        return source!;
    }
}
