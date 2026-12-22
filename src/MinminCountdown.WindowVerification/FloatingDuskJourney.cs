using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static DateTimeOffset Start => new DateTimeOffset(2030, 7, 17, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private static void VerifyTramJourney(DualWindowValidationFixture fixture, string folder)
    {
        var window = fixture.Floating;
        try
        {
            foreach (var (name, time, x) in new[]
            {
                ("before", Start.AddMinutes(-30), 126d), ("start", Start, 126d),
                ("middle", Start.AddMinutes(270), 174d), ("gold", Start.AddMinutes(432), 202.8),
                ("summer", Now, 206.25), ("last-second", Start.AddHours(9).AddSeconds(-1), 222d),
                ("arrival", Start.AddHours(9), 222d), ("after", Start.AddHours(9).AddSeconds(1), 222d)
            })
            {
                window.UpdateTime(time);
                VerifyTram(window, folder, name, x);
                if (name == "last-second") Require(Bounds(window.DuskTram, window.TaskWrap).Left < 222, "截止前一秒已提前停靠");
                if (name == "arrival")
                {
                    var labels = VisualDescendants<TextBlock>(window.FloatingRows.Children[0]).Where(t => t.IsVisible).ToArray();
                    Require(labels.Select(t => t.Text).SequenceEqual(new[] { "18:00 · 小屋站到了", "下班啦", "今日已赚 ¥••••" }) &&
                        window.IncomeText == "辛苦啦，今晚好好休息。" && !window.CoastSignature.IsVisible,
                        "收尾内容与底栏未交接：" + string.Join("/", labels.Select(t => t.Text)) + " / " + window.IncomeText);
                    foreach (var label in labels)
                    {
                        var box = Bounds(label, window.TaskWrap);
                        Require(Math.Abs(box.Left + box.Width / 2 - 260) < 1 && box.Top >= 104 && box.Bottom <= 200,
                            $"到站信息应在站房上方居中：{label.Text} {box}");
                    }
                    var samples = ValidationReport.MeasureClockContrast(window.TaskWrap, labels.Append(window.FloatingEncouragement));
                    File.WriteAllLines(Path.Combine(folder, "arrival-contrast.txt"), samples.Select(s => $"{s.Text} {s.Ink} {s.Background} {s.Ratio:F4} {s.Count}"));
                }
            }

            Apply(fixture.Workspace, new SavePreferencesChange("Second", 0, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), window.Dispatcher);
            window.UpdateTime(Start.AddMinutes(270));
            VerifyTram(window, folder, "zero-pay", 174);
            window.UpdateTime(Now);
            window.UpdateLayout();
            CaptureEvidence(window.TaskWrap, folder, "38-day");
            var message = window.FloatingEncouragement;
            var box38 = Bounds(message, window.TaskWrap);
            Require(message.IsVisible && message.Text == "加油！美好的事情正在靠近 ~" &&
                message.FontWeight == FontWeights.SemiBold && message.FontSize >= 14 && !window.CoastSignature.IsVisible &&
                !window.FloatingIncome.IsInvokable && !window.FloatingIncome.IsVisible &&
                Math.Abs(box38.Left + box38.Width / 2 - 260) <= 1 && box38.Top >= 335 && box38.Bottom <= 365,
                $"零薪底栏未按稿 38 单独居中加粗：{box38} {message.FontSize} {message.Foreground}");
            ValidationReport.MeasureClockContrast(window.TaskWrap, [message]);
            window.UpdateTime(Start.AddHours(9));
            window.UpdateLayout();
            CaptureEvidence(window.TaskWrap, folder, "38-arrival");
            Require(message.Text == "辛苦啦，今晚好好休息。" && !window.FloatingIncome.IsVisible &&
                !VisualDescendants<InteractiveStatusTextBlock>(window).Any(t => t.IsInvokable || t.IsVisible || t.Text.Length > 0) &&
                VisualDescendants<TextBlock>(window).Count(t => t.IsVisible && t.Text == message.Text) == 1,
                "零薪到站不应显示金额或重复鼓励");
            ValidationReport.MeasureClockContrast(window.TaskWrap, [message]);
        }
        finally
        {
            Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), window.Dispatcher);
            window.UpdateTime(Now);
            window.UpdateLayout();
        }
    }

    private static RenderTargetBitmap VerifyTram(FloatingWindow window, string folder, string name, double expectedLeft)
    {
        window.UpdateLayout();
        var root = window.TaskWrap;
        var tram = window.DuskTram;
        var frame = Capture(root, folder, name);
        var box = Bounds(tram, root);
        // 在整窗合成中找车身红腰线，排除透明、被覆盖或移到轨道外的列车。
        var band = new Int32Rect(124, 249, 222, 8);
        var pixels = new byte[band.Width * band.Height * 4];
        frame.CopyPixels(band, pixels, band.Width * 4, 0);
        var stripe = Enumerable.Range(0, band.Width).Where(x => Enumerable.Range(0, band.Height).Count(y =>
        {
            var i = 4 * (band.Width * y + x);
            return pixels[i + 3] == 255 && pixels[i + 2] > 175 && pixels[i + 1] < 100 && pixels[i] < 80;
        }) >= 2).Select(x => x + band.X).ToArray();
        var detail = $"{name} bounds={box} stripe={stripe.Length} x={stripe.FirstOrDefault()}..{stripe.LastOrDefault()}";
        File.AppendAllText(Path.Combine(folder, "journey.txt"), detail + Environment.NewLine);
        Require(tram.IsVisible && Math.Abs(box.Left - expectedLeft) <= .5 && box.Top == 224 &&
            stripe.Length >= 90 && Math.Abs(stripe.First() - expectedLeft) <= 5 &&
            Math.Abs(stripe.Last() - (expectedLeft + 116)) <= 6, $"列车未在轨道预期位置 x={expectedLeft}: {detail}");
        return frame;
    }

    private static void VerifyCoastLight(DualWindowValidationFixture fixture, string folder)
    {
        var window = fixture.Floating;
        var root = window.TaskWrap;
        var report = Path.Combine(folder, "lighting.txt");
        Color Sky(string name, int minute, int second = 0)
        {
            window.UpdateTime(Start.AddMinutes(minute).AddSeconds(second));
            window.UpdateLayout();
            var frame = Capture(root, folder, "sky-" + name);
            var sky = Pixel(frame, 85, 129);
            var labels = VisualDescendants<TextBlock>(window.FloatingRows).Where(t => t.IsVisible)
                .Append(window.FloatingTitle).Append(window.FloatingIncome).Append(window.CoastSignature);
            var worst = ValidationReport.MeasureClockContrast(root, labels).MinBy(s => s.Ratio)!;
            File.AppendAllText(report, $"{name} sky={sky} min={worst.Ratio:F4} ink={worst.Ink} bg={worst.Background}{Environment.NewLine}");
            return sky;
        }

        var blue = Sky("blue", 0);
        var pink = Sky("pink", 270);
        var gold = Sky("gold", 432);
        Require(blue.B > blue.R + 35 && blue.G > blue.R + 15 && pink.R > pink.G + 22 && pink.R > pink.B &&
            gold.B > gold.R + 12 && gold.R > gold.G, $"三段光照不符 {blue}/{pink}/{gold}");
        static bool Between(Color a, Color middle, Color b) =>
            Math.Abs(middle.R - (a.R + b.R) / 2d) < 3 && Math.Abs(middle.G - (a.G + b.G) / 2d) < 3 &&
            Math.Abs(middle.B - (a.B + b.B) / 2d) < 3;
        var half = Sky("quarter", 135);
        Require(Sky("early", -120) == blue && Sky("same-minute", 135, 59) == half && Between(blue, half, pink) &&
            Between(pink, Sky("late", 351), gold) && Sky("summer", 451, 24) == gold, "工时光照未按分钟插值或区间外漂移");
        var summer = Capture(root, folder, "summer-detail");
        Require(Pixel(summer, 333, 209) is { R: > 248, G: > 243, B: > 180 } &&
            Pixel(summer, 155, 245) is { R: < 130, B: > 140 } && Pixel(summer, 1, 1).A == 0,
            "夏季暮色的落日、海面或透明外缘丢失");

        void Save(int hour, int minute) => Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m,
            new TimeSpan(hour, minute, 0), new TimeSpan(hour + 9, minute, 0)), window.Dispatcher);
        try
        {
            Save(12, 1);
            Require(Pixel(VerifyTram(window, folder, "rescheduled", 174), 85, 129) == pink, "保存新工时后未立即切换光照");
            var before = Bounds(window.DuskTram, root);
            var passes = window.FloatingRowsRenderPassCountForValidation;
            var light = (window.DawnLight.Opacity, window.PinkLight.Opacity);
            window.Hide();
            Save(9, 0);
            window.UpdateTime(Start);
            Require(Bounds(window.DuskTram, root) == before && window.FloatingRowsRenderPassCountForValidation == passes &&
                (window.DawnLight.Opacity, window.PinkLight.Opacity) == light,
                "隐藏时仍在更新场景");
            window.Show();
            var restored = VerifyTram(window, folder, "resume", 206.25);
            Require(Pixel(restored, 85, 129) == gold && !window.DuskTram.RenderTransform.HasAnimatedProperties &&
                !window.DuskTram.HasAnimatedProperties && !window.DawnLight.HasAnimatedProperties &&
                !window.PinkLight.HasAnimatedProperties, "恢复时未直达当前光照与车位");
        }
        finally
        {
            Save(9, 0);
            if (!window.IsVisible) window.Show();
        }
    }
}
