using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifySeasonTransitions(DualWindowValidationFixture fixture, JourneyClock clock, string folder,
        Func<FloatingWindow, bool> arrivalIdle)
    {
        var window = fixture.Floating;
        var dispatcher = window.Dispatcher;
        var tab = window.FloatingCountdownsButton;
        var body = window.FloatingBodyScroller;
        var position = new Point(window.Left, window.Top);
        window.Activate();
        tab.Focus();
        Require(Keyboard.FocusedElement == tab && arrivalIdle(window), "换季前未获得焦点或到站已开始");

        void Tick(DateTimeOffset now)
        {
            window.UpdateTime(clock.UtcNow = now);
            window.UpdateLayout();
        }

        void Check(string name, string season, double x)
        {
            Require(arrivalIdle(window), $"{name} 重播到站");
            WindowValidationInput.Pump(dispatcher);
            VerifyTram(window, folder, name, x);
            VerifySeasonArtwork(window, season);
            Require(new Point(window.Left, window.Top) == position && Keyboard.FocusedElement == tab && arrivalIdle(window),
                $"{name} 换季丢失焦点、改变位置或重播到站 pos={window.Left},{window.Top}/{position} focus={Keyboard.FocusedElement} idle={arrivalIdle(window)}");
            File.AppendAllText(Path.Combine(folder, "transitions.txt"),
                $"{name} {clock.UtcNow:O} {season} idle=true focus={tab.Name} offset={body.VerticalOffset} position={position}{Environment.NewLine}");
        }

        // 相邻两拍跨过真实下班时刻，先证明本次探针确实能看到到站，再查换季时不重播。
        Tick(clock.UtcNow);
        Tick(clock.UtcNow.AddMilliseconds(250));
        Require(!arrivalIdle(window), "正常跨下班未触发到站，无法验证换季不重播");
        Require(WindowValidationInput.WaitUntil(dispatcher, () => arrivalIdle(window), 3000), "到站未停止");
        var march = new DateTimeOffset(2030, 2, 28, 16, 0, 0, TimeSpan.Zero);
        Tick(march.AddMilliseconds(-250));
        Check("february-end", "winter", 222);
        Tick(march);
        Check("march-midnight", "spring", 126);
        var first = window.FloatingRows.Children[0];
        for (var tick = 1; tick <= 8; tick++)
        {
            Tick(march.AddMilliseconds(250 * tick));
            Require(window.FloatingRows.Children[0] == first && arrivalIdle(window) && Keyboard.FocusedElement == tab,
                "换季后连续刷新重建主项、丢失焦点或重播到站");
        }
        Check("march-stable", "spring", 126);

        // 隐藏时跨入已下班的夏季，恢复只能呈现当前终态，不补播。
        Tick(new DateTimeOffset(2030, 5, 31, 9, 59, 59, 770, TimeSpan.Zero));
        var passes = window.FloatingRowsRenderPassCountForValidation;
        window.Hide();
        try
        {
            Tick(new DateTimeOffset(2030, 6, 3, 10, 0, 1, TimeSpan.Zero));
            Require(window.FloatingRowsRenderPassCountForValidation == passes && arrivalIdle(window), "隐藏期间仍渲染或播放到站");
        }
        finally { window.Show(); }
        window.Activate();
        Check("resume-after-work", "summer", 222);

        // 周六到周日无系统项，跨月只能换图，不能靠重建列表顺带完成。
        var september = new DateTimeOffset(2030, 8, 31, 16, 0, 0, TimeSpan.Zero);
        Tick(september.AddMilliseconds(-250));
        Check("august-end", "summer", 206);
        var row = window.FloatingRows.Children[0];
        Tick(september);
        Require(window.FloatingRows.Children[0] == row, "相同记录在换季时被重建");
        Check("september-midnight", "autumn", 206);

        // 紧凑列表保留缩减海岸与当季点缀但不显示列车。实际滚动后再跨季，防止用零偏移掩盖回顶。
        for (var i = 0; i < 9; i++) SaveCountdown(fixture.Workspace, $"海岸路线 {i}", 130 + i, dispatcher);
        var december = new DateTimeOffset(2030, 11, 30, 16, 0, 0, TimeSpan.Zero);
        Tick(december.AddMilliseconds(-250));
        WindowValidationInput.Pump(dispatcher);
        var original = body.VerticalOffset;
        try
        {
            body.ScrollToVerticalOffset(72);
            WindowValidationInput.Pump(dispatcher);
            var offset = body.VerticalOffset;
            Require(offset > 0 && offset < body.ScrollableHeight && Keyboard.FocusedElement == tab, "未建立有焦点的中段滚动样例");
            VerifySeasonOverlay(window, "autumn", expectTram: false);
            Capture(window.TaskWrap, folder, "scroll-before");
            Tick(december);
            Tick(december.AddMilliseconds(250));
            WindowValidationInput.Pump(dispatcher);
            Require(body.VerticalOffset == offset && Keyboard.FocusedElement == tab && arrivalIdle(window) &&
                !window.DuskTram.IsVisible && window.DuskBay.IsVisible && window.DuskCloud.IsVisible &&
                window.DuskFlowers.IsVisible && window.DuskStation.IsVisible && window.DuskPetals.IsVisible,
                $"紧凑列表换季重播、丢焦点、回顶或海岸层级错误 {offset} -> {body.VerticalOffset}");
            VerifySeasonOverlay(window, "winter", expectTram: false);
            Capture(window.TaskWrap, folder, "scroll-after");
            File.AppendAllText(Path.Combine(folder, "transitions.txt"), $"scroll {offset} -> {body.VerticalOffset}{Environment.NewLine}");
        }
        finally
        {
            body.ScrollToVerticalOffset(original);
            WindowValidationInput.Pump(dispatcher);
        }
    }

    private static void VerifyMissingSeason(DualWindowValidationFixture fixture, JourneyClock clock, string folder)
    {
        var window = fixture.Floating;
        var root = window.TaskWrap;
        VerifySeasonArtwork(window, "summer");
        foreach (var (season, month) in new[] { ("autumn", 10), ("winter", 12) })
        {
            var name = "missing-" + season;
            window.UpdateTime(clock.UtcNow = Now.AddMonths(month - 7));
            window.UpdateLayout();
            for (var i = 0; i < 4; i++) window.UpdateTime(clock.UtcNow);
            Capture(root, folder, name);
            var warning = "FloatingCoastAssetMissing-" + season;
            var messages = File.ReadLines(fixture.Logger.Path).Where(line => line.Contains(warning, StringComparison.Ordinal)).ToArray();
            Require(messages.Length == 1, $"{season} 缺图未记录或逐拍重复记录，次数 {messages.Length}");
            File.WriteAllLines(Path.Combine(folder, name + ".txt"), messages);
            Require(window.FloatingThemeBackdrop.Background is SolidColorBrush { Color.A: 255 } &&
                !VisualDescendants<Image>(root).Any(i => i.IsVisible) &&
                VisualDescendants<TextBlock>(window.FloatingRows).Any(t => t.Text == "36" && t.IsVisible && t.FontSize == 62),
                $"{season} 缺图残留风景或缺少不透明底和读数");
            ExpectFailure(folder, name, "美术验收", () => VerifySeasonArtwork(window, season));
            ValidationReport.MeasureClockContrast(root, VisualDescendants<TextBlock>(window.FloatingRows)
                .Where(t => t.IsVisible).Append(window.FloatingIncome).Append(window.FloatingTitle));
        }
        VerifyFallbackCommands(fixture);
        window.UpdateTime(clock.UtcNow = Now.AddMonths(-3));
        window.UpdateLayout();
        var cachedSpring = VerifySeasonArtwork(window, "spring");
        Capture(root, folder, "after-missing");

        // 同 DPI 切夏再回春须命中缓存，DPI 变化须按新缩放重解码并恢复。
        window.UpdateTime(clock.UtcNow = Now);
        window.UpdateLayout();
        VerifySeasonArtwork(window, "summer");
        window.UpdateTime(clock.UtcNow = Now.AddMonths(-3));
        window.UpdateLayout();
        Require(ReferenceEquals(cachedSpring, VerifySeasonArtwork(window, "spring")), "同 DPI 回切春季未复用缓存");
        var raised = MonitorGeometryValidation.InjectDpiChangeForValidation(window, 1.5);
        Require(raised is { Reached: true } && raised.BeforePixelsPerInch != raised.AfterPixelsPerInch, $"春季 DPI 注入失败 {raised}");
        var scaledLayer = window.FloatingDayRasterScene.Children.OfType<CoastLayer>()
            .Single(layer => layer != window.DuskBay && layer != window.DuskTram && layer.IsVisible);
        var scaledSpring = scaledLayer.Source as System.Windows.Media.Imaging.BitmapImage;
        Require(scaledSpring is { IsFrozen: true } && !ReferenceEquals(cachedSpring, scaledSpring) &&
            Path.GetFileName(scaledSpring.UriSource.LocalPath) == "dusk-spring.png" &&
            scaledSpring.PixelWidth == Math.Ceiling(480 * raised!.Target / 96d), "DPI 变化未重解码春季图层");
        var restored = MonitorGeometryValidation.InjectDpiChangeForValidation(window, 1 / 1.5);
        Require(restored is { Reached: true } && restored.BeforePixelsPerInch != restored.AfterPixelsPerInch, $"春季 DPI 还原失败 {restored}");
        VerifySeasonArtwork(window, "spring");
    }
}
