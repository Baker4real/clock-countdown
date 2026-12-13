using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifyArrival(string folder, ApplicationTheme theme)
    {
        var end = Start.AddHours(9);
        var clock = new JourneyClock { UtcNow = end.AddDays(-1) };
        try
        {
            DualWindowValidationFixture.Run("coast-arrival", fixture =>
            {
                var workspace = fixture.Workspace;
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
                Apply(workspace, new SaveCountdownChange(null, "周末去看海", end.AddDays(1).AddHours(15), []), dispatcher);
                fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
                var load = fixture.Calendar.RefreshAsync(end, CancellationToken.None);
                Require(WindowValidationInput.WaitUntil(dispatcher, () => load.IsCompletedSuccessfully, 5000), "到站日历未加载");
                using var animation = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
                theme.Apply();
                fixture.ShowWindows();
                var window = fixture.Floating;
                var root = window.TaskWrap;
                var rows = window.FloatingRows;
                var report = Path.Combine(folder, "arrival.txt");
                void Log(string text) => File.AppendAllText(report, text + Environment.NewLine);
                void At(DateTimeOffset instant)
                {
                    window.UpdateTime(clock.UtcNow = instant);
                    window.UpdateLayout();
                }
                bool Arrived() => VisualDescendants<TextBlock>(rows).Any(t => t.IsVisible && t.Text == "下班啦");
                bool Lighting() => VisualDescendants<UIElement>(window.FloatingDayRasterScene).Any(t => t.HasAnimatedProperties);
                void Quiet(string name)
                {
                    Require(!Lighting(), name + " 仍有灯光时钟");
                    Log(name + " idle");
                }

                Require(Arrived(), "下班后启动应直接显示收尾");
                Quiet("launch");
                At(end.AddSeconds(-1));
                WindowValidationInput.RaiseKey(window.FloatingIncome, Key.Space);
                Require(window.IncomeText == "今日已赚 ¥••••", "跨过到站前未遮罩");
                foreach (var offset in new[] { -750, -500, -250 })
                {
                    At(end.AddMilliseconds(offset));
                    Require(!Lighting() && !Arrived(), "到站前不得提前点灯或切换内容");
                }
                Capture(root, folder, "02-before");
                var initialWindows = Application.Current.Windows.Count;
                At(end);
                Require(Arrived() && window.IncomeText == "辛苦啦，今晚好好休息。" &&
                    VisualDescendants<TextBlock>(rows).Any(t => t.IsVisible && t.Text == "今日已赚 ¥••••") &&
                    window.FloatingCountdownCount == 1 && Application.Current.Windows.Count == initialWindows,
                    "到站首帧交接未完成或弹出了窗口");
                var first = Capture(root, folder, "02-content");
                var sample = WindowValidationInput.PumpRenderedFrames(dispatcher, 500, () => Lighting() &&
                    window.FindName("ArrivalLights") is FrameworkElement { Opacity: > .35 and < 1 });
                Require(sample.Completed, "没有取得车灯与窗灯同步升亮的真实中间帧");
                var lights = (FrameworkElement)window.FindName("ArrivalLights");
                var mid = Capture(root, folder, "02-lit");
                Log($"intermediate {sample.ElapsedMilliseconds:F2}ms alpha={lights.Opacity:F3}");
                Require(!lights.IsHitTestVisible && !lights.Focusable && Arrived(), "灯光拦截了输入或抢先于收尾内容");
                var settled = WindowValidationInput.PumpRenderedFrames(dispatcher, 500, () => !Lighting());
                Require(settled.Completed && lights.Opacity == 0, "到站后未清除灯光与时钟");
                var final = Capture(root, folder, "02-rest");
                Log($"settled additional {settled.ElapsedMilliseconds:F2}ms alpha={lights.Opacity:F3}");
                var (headlight, windows, outside) = LightDelta(mid, final);
                Log($"brightened headlight={headlight} windows={windows} outside={outside}");
                Require(headlight >= 8 && windows >= 30 && outside == 0 && LightDelta(first, final) == (0, 0, 0),
                    "到站灯光区域、同步或静止帧错误");
                var card = rows.Children[0];
                At(end.AddSeconds(1));
                Require(Arrived() && rows.Children[0] == card, "到站下一秒不应重建卡片");
                Quiet("next second");
                At(end.AddHours(6));
                Require(!Arrived() && window.IncomeText == "今日已赚 ¥••••" &&
                    VisualDescendants<TextBlock>(rows).Any(t => t.Text == "距离下班"), "午夜未按新日期重算或遮罩泄漏");
                Quiet("midnight");
                return true;
            }, store: new SettingsStore(clock: clock));
        }
        finally { theme.Apply(); }
    }

    private static (int Headlight, int Windows, int Outside) LightDelta(BitmapSource frame, BitmapSource other)
    {
        var pixels = new byte[520 * 390 * 4];
        var baseline = new byte[pixels.Length];
        frame.CopyPixels(pixels, 520 * 4, 0);
        other.CopyPixels(baseline, 520 * 4, 0);
        int headlight = 0, windows = 0, outside = 0;
        for (var y = 0; y < 390; y++)
        for (var x = 0; x < 520; x++)
        {
            var i = (y * 520 + x) * 4;
            var delta = pixels[i + 1] - baseline[i + 1];
            if (x is >= 328 and <= 345 && y is >= 242 and <= 260) { if (delta >= 8) headlight++; }
            else if (x is >= 352 and <= 416 && y is >= 241 and <= 260) { if (delta >= 8) windows++; }
            else if (Math.Abs(delta) > 1 || Math.Abs(pixels[i] - baseline[i]) > 1 || Math.Abs(pixels[i + 2] - baseline[i + 2]) > 1) outside++;
        }
        return (headlight, windows, outside);
    }
}
