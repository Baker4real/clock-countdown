using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using MinminCountdown.Core;

namespace MinminCountdown;

public sealed partial class FloatingWindow
{
    private readonly record struct Approach(DateTimeOffset At, DateTimeOffset End, TimeSpan Start, long Timestamp);
    private Approach? _approach;
    private DateTime _lastArrivalDay;
    internal AnimationClock? ArrivalClock { get; private set; }

    private void TrackArrivalInterruptions(object? sender, EventArgs args)
    {
        var source = (HwndSource)PresentationSource.FromVisual(this);
        source.AddHook(OnArrivalWindowMessage);
        Closed += (_, _) => source.RemoveHook(OnArrivalWindowMessage);
    }

    private IntPtr OnArrivalWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int showWindow = 0x0018, timeChanged = 0x001E, powerBroadcast = 0x0218;
        // 挂起、恢复或系统校时可能在两次相邻的读数之间发生。
        if (message == timeChanged || message == powerBroadcast && (int)wParam is 4 or 6 or 7 or 18)
            InterruptArrival();
        else if (message == showWindow)
        {
            if (wParam == IntPtr.Zero)
            {
                _nativeWindowHidden = true;
                InterruptArrival();
            }
            else
            {
                _nativeWindowHidden = false;
                if (_hasBeenVisible)
                {
                    Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Render,
                        new Action(() =>
                        {
                            if (!IsRenderingSuppressedByVisibility())
                            {
                                Refresh();
                            }
                        }));
                }
            }
        }
        return IntPtr.Zero;
    }

    private void InterruptArrival()
    {
        _approach = null;
        if (ArrivalClock is null) return;
        ArrivalClock.Completed -= ArrivalCompleted;
        ArrivalLights.ApplyAnimationClock(OpacityProperty, null);
        ArrivalClock.Controller?.Remove();
        ArrivalClock = null;
    }

    private void ArrivalCompleted(object? sender, EventArgs args) => InterruptArrival();

    private void RefreshArrivalApproachTick(DateTimeOffset now)
    {
        if (!IsVisible || !DuskTram.IsVisible || !ApplicationTheme.ClientAreaAnimationEnabled ||
            ApplicationTheme.HighContrastEnabled)
        {
            InterruptArrival();
            return;
        }

        if (_approach is { } last && now < last.End)
        {
            _approach = last with { At = now, Timestamp = Stopwatch.GetTimestamp() };
        }
    }

    // 只认连续显示的实际工作日投影。切页、重开、筛选与日历通知只刷新内容，不触发跨点。
    private void UpdateArrival(DateTimeOffset now, CountdownPreferences hours, FloatingCountdownView? view, bool clockTick)
    {
        if (view is null || !IsVisible || !DuskTram.IsVisible || !ApplicationTheme.ClientAreaAnimationEnabled ||
            ApplicationTheme.HighContrastEnabled)
        {
            InterruptArrival();
            return;
        }
        if (!view.ShowsWorkdayCompletion)
        {
            InterruptArrival();
            if (view.Rows.FirstOrDefault() is { Kind: FloatingCountdownRowKind.WorkdayEnd } row)
                _approach = new(now, row.TargetUtc, hours.WorkStart, Stopwatch.GetTimestamp());
            return;
        }

        var previous = _approach;
        _approach = null;
        var local = ChinaStandardTime.ToBeijingTime(now);
        if (local.Date <= _lastArrivalDay) return;
        _lastArrivalDay = local.Date;
        // 应用节拍是 250 ms，允许漏掉一拍。长间隔、换班和跳时直接到静态收尾。
        if (!clockTick || previous is not { } last || last.Start != hours.WorkStart ||
            last.End != now - local.TimeOfDay + hours.WorkEnd || last.At >= last.End ||
            (now - last.At).TotalMilliseconds > 500 || Stopwatch.GetElapsedTime(last.Timestamp).TotalMilliseconds > 500) return;

        var duration = (Duration)FindResource("MotionPopupExitDuration");
        if (!duration.HasTimeSpan || duration.TimeSpan <= TimeSpan.Zero) return;
        var pulse = new DoubleAnimation(0, 1, duration)
        {
            EasingFunction = (IEasingFunction)FindResource("MotionEaseOut"),
            AutoReverse = true,
            FillBehavior = FillBehavior.Stop
        };
        ArrivalClock = pulse.CreateClock();
        ArrivalClock.Completed += ArrivalCompleted;
        ArrivalLights.ApplyAnimationClock(OpacityProperty, ArrivalClock);
    }
}
