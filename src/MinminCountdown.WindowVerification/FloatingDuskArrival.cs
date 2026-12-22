using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
                var lights = window.ArrivalLights;
                bool Lighting() => lights.HasAnimatedProperties || lights.Opacity > 0;
                void Quiet(string name)
                {
                    Require(!Lighting() && window.ArrivalClock is null, name + " 仍有灯光时钟");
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
                CaptureEvidence(root, folder, "02-before");
                var initialWindows = Application.Current.Windows.Count;
                At(end);
                Require(Arrived() && window.IncomeText == "辛苦啦，今晚好好休息。" &&
                    VisualDescendants<TextBlock>(rows).Any(t => t.IsVisible && t.Text == "今日已赚 ¥••••") &&
                    window.FloatingCountdownCount == 1 && Application.Current.Windows.Count == initialWindows,
                    "到站首帧交接未完成或弹出了窗口");
                var first = Capture(root, folder, "02-content");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var sample = WindowValidationInput.PumpRenderedFrames(dispatcher, 500, () => Lighting() && lights.Opacity is > .35 and < 1);
                Require(sample.Completed, "没有取得车灯与窗灯同步升亮的真实中间帧");
                var actual = window.ArrivalClock ?? throw new InvalidOperationException("亮灯未绑定动画时钟");
                VerifyArrivalDuration(actual.Timeline);
                var slow = actual.Timeline.Clone();
                slow.Duration = TimeSpan.FromMilliseconds(130);
                ExpectFailure(folder, "slow-arrival", "200 ms", () => VerifyArrivalDuration(slow));
                Log($"clock={actual.CurrentState} half={actual.Timeline.Duration.TimeSpan.TotalMilliseconds}ms elapsed={actual.CurrentTime?.TotalMilliseconds:F3} opacity={lights.Opacity:F4}");
                Require(actual is { CurrentState: ClockState.Active, CurrentProgress: > 0 and < 1 }, "起始灯光未取到实际活动时钟");
                var mid = Capture(root, folder, "02-lit");
                Log($"intermediate {sample.ElapsedMilliseconds:F2}ms alpha={lights.Opacity:F3}");
                Require(!lights.IsHitTestVisible && !lights.Focusable && Arrived(), "灯光拦截了输入或抢先于收尾内容");
                var settled = WindowValidationInput.PumpRenderedFrames(dispatcher, 500, () => !Lighting());
                Require(settled.Completed && lights.Opacity == 0, "到站后未清除灯光与时钟");
                var final = Capture(root, folder, "02-rest");
                Log($"settled wall time after first capture={watch.Elapsed.TotalMilliseconds:F2}ms alpha={lights.Opacity:F3}");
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
                At(end.AddMilliseconds(-230));
                At(end.AddMilliseconds(20));
                Quiet("clock rollback same day");
                void Approach(DateTimeOffset time)
                {
                    At(time.AddMilliseconds(-230));
                    Require(!Arrived(), "下一工作日应先回到读数");
                    Quiet("approach " + time.ToString("O"));
                }
                void Interrupt(int day, string name, Action change)
                {
                    var time = end.AddDays(day);
                    Approach(time);
                    At(time.AddMilliseconds(20));
                    Require(Arrived() && WindowValidationInput.PumpRenderedFrames(dispatcher, 500, () => lights.Opacity is > .1 and < 1).Completed,
                        name + " 未取得跨点 250 ms 非整点节拍的亮灯帧");
                    change();
                    Quiet(name);
                }
                Interrupt(1, "switch during arrival", () => window.ShowWorkspace(WorkspaceKind.Notes));
                window.ShowWorkspace(WorkspaceKind.Countdowns);
                Quiet("return");
                At(end.AddDays(1).AddHours(15).AddMilliseconds(-230));
                Require(window.FloatingCountdownCount == 1, "普通目标到期前丢失");
                At(end.AddDays(1).AddHours(15).AddMilliseconds(20));
                Require(window.FloatingCountdownCount == 0 && !Arrived(), "普通目标到期触发系统收尾");
                Quiet("personal target due");
                Interrupt(2, "hide during arrival", () => window.Hide());
                window.Show();
                Quiet("restore");
                At(end.AddDays(3).AddMilliseconds(-230));
                At(end.AddDays(3).AddMilliseconds(20));
                Require(!Arrived(), "休息日跨点误显示收尾");
                Quiet("day off");
                var handle = new WindowInteropHelper(window).Handle;
                Interrupt(5, "sleep during arrival", () => NativeWindowMessage.Send(handle, 0x0218, 4, 0));
                Approach(end.AddDays(6));
                NativeWindowMessage.Send(handle, 0x0218, 18, 0);
                At(end.AddDays(6));
                Quiet("wake");
                Approach(end.AddDays(7));
                NativeWindowMessage.Send(handle, 0x001E, 0, 0);
                At(end.AddDays(7));
                Quiet("time change");
                Approach(end.AddDays(8));
                At(end.AddDays(8).AddMinutes(1));
                Quiet("same hours discontinuity");
                Approach(end.AddDays(9));
                window.ShowWorkspace(WorkspaceKind.Notes);
                At(end.AddDays(9));
                window.ShowWorkspace(WorkspaceKind.Countdowns);
                Quiet("switch back after crossing");
                Approach(end.AddDays(12));
                workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { NoteSearch = "海" });
                At(end.AddDays(12));
                workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
                Quiet("clear notes filter");
                Approach(end.AddDays(13));
                window.Hide();
                At(end.AddDays(13));
                window.Show();
                Quiet("hidden crossing");
                Approach(end.AddDays(14));
                Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), new TimeSpan(17, 36, 0)), dispatcher);
                Require(Arrived() && VisualDescendants<TextBlock>(rows).Any(t => t.Text == "17:36 · 小屋站到了"), "改时未立即重算收尾");
                Quiet("saved new hours");
                Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), new TimeSpan(17, 25, 0)), dispatcher);
                Require(VisualDescendants<TextBlock>(rows).Any(t => t.Text == "17:25 · 小屋站到了"), "收尾改时保留了旧工时文案");
                Quiet("edit within arrival");
                Apply(workspace, new SavePreferencesChange("Second", 0, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
                Interrupt(15, "filter during arrival - zero pay", () => workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { UntaggedOnly = true }));
                workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
                Interrupt(16, "minimize during arrival", () => window.WindowState = WindowState.Minimized);
                window.WindowState = WindowState.Normal;
                Quiet("after minimizing");
                window.WindowState = WindowState.Minimized;
                At(end.AddDays(19).AddMilliseconds(-230));
                At(end.AddDays(19).AddMilliseconds(20));
                Require(window.ArrivalClock is null && lights.Opacity == 0 && !lights.HasAnimatedProperties,
                    "最小化跨点期间不得重建到站灯光时钟");
                window.WindowState = WindowState.Normal;
                Quiet("restored after both ticks minimized");
                Interrupt(20, "contrast during arrival", () =>
                {
                    using var contrast = ApplicationTheme.OverrideHighContrastForValidation(true);
                    Quiet("contrast on");
                });
                Interrupt(21, "calendar during arrival", () => At(end.AddYears(1)));
                Require(!Arrived() && window.IncomeText == FloatingBottomStatus.CalendarUnavailableText,
                    "缺年时日历状态应优先于零薪鼓励语");
                At(end.AddDays(21));
                Quiet("calendar restored");
                Interrupt(22, "disable animation during arrival", () =>
                {
                    animation.Dispose();
                    using var disabled = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
                    theme.Apply();
                    Quiet("animation off");
                    Approach(end.AddDays(23));
                    At(end.AddDays(23));
                    Require(Arrived(), "减弱动画未直接交接到收尾");
                    Quiet("reduced first frame");
                    CaptureEvidence(root, folder, "02-reduced");
                });
                return true;
            }, store: new SettingsStore(clock: clock));
        }
        finally { theme.Apply(); }
    }

    private static void VerifyArrivalDuration(AnimationTimeline timeline)
    {
        Require(timeline is DoubleAnimation { From: 0, To: 1, AutoReverse: true, FillBehavior: FillBehavior.Stop } &&
            timeline.Duration.HasTimeSpan && timeline.Duration.TimeSpan.TotalMilliseconds is > 0 and <= 100 &&
            timeline.RepeatBehavior == new RepeatBehavior(1) && timeline.SpeedRatio == 1 && timeline.BeginTime == TimeSpan.Zero,
            "灯光必须在 200 ms 内同步升亮并回稳，且不得循环");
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
