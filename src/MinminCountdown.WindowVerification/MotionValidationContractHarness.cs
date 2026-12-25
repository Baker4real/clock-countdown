using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MinminCountdown;

namespace MinminCountdown.WindowVerification;

internal sealed class PopupInputObservation
{
    public string? PlacementTargetType { get; set; }
    public string? TemplatedParentType { get; set; }
    public string? InputControlType { get; set; }
    public bool? IsDropDownOpen { get; set; }
    public string? MouseCaptureType { get; set; }
    public bool MouseCaptureInPopupSource { get; set; }
    public bool? StaysOpen { get; set; }
}

internal sealed class CheckBoxBindingSource : INotifyPropertyChanged
{
    private bool _isChecked;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }
}

internal sealed class MotionObservation
{
    public string Phase { get; set; } = string.Empty;
    public double ElapsedMilliseconds { get; set; }
    public double[] Values { get; set; } = [];
    public bool HasAnimation { get; set; }
    public bool? IsOpen { get; set; }
    public PopupInputObservation? PopupInput { get; set; }
    public double? RenderingTimeMilliseconds { get; set; }
    public string? ReusedFromPhase { get; set; }
}

internal sealed class MotionSamplingWindow
{
    public string Phase { get; set; } = string.Empty;
    public int FrameRequestCount { get; set; }
    public int RenderingCallbackCount { get; set; }
    public int FrameCount { get; set; }
    public double ElapsedMilliseconds { get; set; }
    public double? FirstRenderingTimeMilliseconds { get; set; }
    public double? LastRenderingTimeMilliseconds { get; set; }
    public List<double> RequestTimesMilliseconds { get; } = [];
    public List<MotionFrameTiming> CallbackTimes { get; } = [];
    public double GcPauseMilliseconds { get; set; }
    public bool Matched { get; set; }
}

internal sealed class MotionFrameTiming
{
    public double EnteredMilliseconds { get; set; }
    public double CompletedMilliseconds { get; set; }
    public double RenderingTimeMilliseconds { get; set; }
}

internal sealed class PopupPlacementEvidence
{
    public double SurfaceTop { get; set; }
    public double SurfaceBottom { get; set; }
    public double TriggerTop { get; set; }
    public double TriggerBottom { get; set; }
    // -1：弹层在触发点下方；+1：弹层在触发点上方（含 WPF 翻转）。
    public int Side { get; set; }
}

internal sealed class MotionStallEvidence
{
    public string Kind { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public double GapMilliseconds { get; set; }
    public double ThresholdMilliseconds { get; set; }
}

internal sealed class MotionScenarioResult
{
    public string Scenario { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public double[]? TokenMilliseconds { get; set; }
    public double[]? EffectiveMilliseconds { get; set; }
    public List<MotionObservation> Observations { get; } = [];
    public List<MotionSamplingWindow> SamplingWindows { get; } = [];
    public Dictionary<string, object?> InputChecks { get; } = [];
    public List<string> Failures { get; } = [];
    public MotionStallEvidence? Stall { get; set; }
    public List<MotionScenarioResult> StarvedAttempts { get; } = [];
    public bool SystemPreferenceUnchanged { get; set; }
    public bool PreferenceRestored { get; set; }
    public bool ResourcesRestored { get; set; }
    public bool ExpectedExceptionObserved { get; set; }
    public PopupInputObservation? PopupInputBeforeOpen { get; set; }
    public bool Passed => Failures.Count == 0;
    internal Stopwatch Clock { get; } = Stopwatch.StartNew();
    internal Func<PopupInputObservation>? CapturePopupInput { get; set; }
}

internal sealed class MotionStallRetryReport
{
    public double GapThresholdMilliseconds { get; init; }
    public int MaxRetriesPerScenario { get; init; }
    public int MaxRetriesPerRun { get; init; }
    public int RetriesUsed { get; init; }
    public bool InjectedStallDetected { get; init; }
    public MotionScenarioResult InjectedStall { get; init; } = new();
    public Dictionary<string, bool> Controls { get; init; } = [];
}

internal sealed class MotionContractReport
{
    public string Scope { get; init; } = string.Empty;
    public bool SystemPreferenceBefore { get; init; }
    public bool SystemPreferenceAfter { get; init; }
    public bool ProductionStartupStayedInactive { get; init; }
    public bool ApplicationExitNotInvoked { get; init; }
    public int DeadlineMilliseconds { get; init; }
    public List<MotionScenarioResult> Results { get; init; } = [];
    public bool SnapshotClockAdvanceAccepted { get; init; }
    public Dictionary<string, bool> SnapshotClockControls { get; init; } = [];
    public Dictionary<string, bool> NegativeControls { get; init; } = [];
    public MotionStallRetryReport StallRetry { get; init; } = new();
    public bool Passed { get; init; }
}

internal static class MotionValidationContractHarness
{
    private const int DeadlineMilliseconds = 300;
    private static readonly string[] DurationKeys =
    [
        "MotionHoverDuration", "MotionPressDuration", "MotionPopupEnterDuration",
        "MotionPopupExitDuration", "MotionIndicatorDuration", "MotionRevealExpandDuration",
        "MotionRevealCollapseDuration", "MotionWorkspaceEnterDuration", "MotionCheckTickDuration",
        "MotionNoteCompletionExitDuration", "MotionStatusSuccessFadeDuration"
    ];
    private static readonly double[] EnabledMilliseconds = [120, 100, 140, 90, 160, 180, 130, 110, 100, 160, 200];
    // Quartic ease-out stays inside the 10%-90% sample band for
    // 0.9^(1/4) - 0.1^(1/4) of a transition: about 37 ms of the shortest 90 ms
    // token. One- or two-tick frame gaps cannot skip that band; a longer stall can.
    private static readonly double StallGapMilliseconds =
        EnabledMilliseconds.Min() * (Math.Pow(0.9, 0.25) - Math.Pow(0.1, 0.25));
    // Second-frame wall-clock ceiling (1.5 nominal 60 Hz frames): when the first
    // callback carries a stale RenderingTime but the second callback arrives on a
    // regular ~16 ms tick (CI 38334714613), the frame-clock step is not a stall;
    // when the second callback itself is delayed past 24 ms AND RenderingTime jumps
    // >= StallGapMilliseconds (CI 44927405880), the sample window was starved.
    private const double SecondFrameStaleClockWallCeilingMilliseconds = 24.0;
    private const int MaxStallRetriesPerScenario = 2;
    private const int MaxStallRetriesPerRun = 4;
    private const int InjectedStallMilliseconds = 150;
    // #244：弹层进入与退出的位移幅度，方向由弹层落在触发点哪一侧决定。
    private const double PopupOffset = 4;
    // ToolTip 连开夹具给长延迟所有者显式设的 BetweenShowDelay；等待它过期后再验证不连开。
    private const int ChainBetweenShowDelayMilliseconds = 1000;
    private static readonly string[] ResourceKeys =
        [.. DurationKeys, "MotionEaseOut", "MotionCubicEaseOut"];

    private static App _application = null!;
    private static ApplicationTheme _theme = null!;

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static bool ProductionServicesAbsent(App application)
    {
        string[] fieldNames =
        [
            "_options", "_logger", "_desktopWorkspace", "_floatingTrayController",
            "_instanceActivationServer", "_reminderDeliveryCoordinator", "_clockTimer"
        ];
        foreach (var name in fieldNames)
        {
            var field = typeof(App).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new MissingFieldException(typeof(App).FullName, name);
            if (field.GetValue(application) is not null)
            {
                return false;
            }
        }

        return true;
    }

    private static void Pump() => WindowValidationInput.Pump(_application.Dispatcher);

    // Headless CI software composition mixes 64 Hz VBlank-predicted RenderingTime
    // ticks (+15.625 ms) with forced PostRender QPC ticks that can trail the
    // preceding predicted tick by 1-3 ms (CI 46791557391, 46806630359).
    private static bool AdvancesRenderingClock(double? previousMilliseconds, double candidateMilliseconds) =>
        previousMilliseconds is null || candidateMilliseconds > previousMilliseconds.Value;

    // Rendering is raised after TimeManager.Tick and layout. A synchronous
    // RenderTargetBitmap capture is not an animation-clock tick source.
    private static MotionSamplingWindow SampleRendering(
        Visual visual,
        string phase,
        Func<RenderingEventArgs, bool> sample)
    {
        visual.Dispatcher.VerifyAccess();
        var sampling = new MotionSamplingWindow { Phase = phase };
        var gcPauseAtStart = GC.GetTotalPauseDuration();
        var watch = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer(DispatcherPriority.Send, visual.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(DeadlineMilliseconds)
        };
        // An isolated, idle HWND can wait for a channel commit longer than a
        // short transition. Request frames only while this observation is
        // active; animation values still come from real Rendering callbacks.
        var frameRequests = new DispatcherTimer(DispatcherPriority.Background, visual.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(10)
        };
        Exception? failure = null;
        EventHandler expired = (_, _) => frame.Continue = false;
        void OnRendering(object? sender, EventArgs args)
        {
            var rendered = (RenderingEventArgs)args;
            var callbackTiming = new MotionFrameTiming
            {
                EnteredMilliseconds = watch.Elapsed.TotalMilliseconds,
                RenderingTimeMilliseconds = rendered.RenderingTime.TotalMilliseconds
            };
            sampling.CallbackTimes.Add(callbackTiming);
            sampling.RenderingCallbackCount++;
            try
            {
                if (watch.Elapsed.TotalMilliseconds > DeadlineMilliseconds)
                {
                    frame.Continue = false;
                    return;
                }

                var time = rendered.RenderingTime.TotalMilliseconds;
                if (!AdvancesRenderingClock(sampling.LastRenderingTimeMilliseconds, time))
                {
                    return;
                }

                sampling.FirstRenderingTimeMilliseconds ??= time;
                sampling.LastRenderingTimeMilliseconds = time;
                sampling.FrameCount++;
                try
                {
                    if (sample(rendered) && watch.Elapsed.TotalMilliseconds <= DeadlineMilliseconds)
                    {
                        sampling.Matched = true;
                        frame.Continue = false;
                    }
                }
                catch (Exception error)
                {
                    failure = error;
                    frame.Continue = false;
                }
            }
            finally
            {
                callbackTiming.CompletedMilliseconds = watch.Elapsed.TotalMilliseconds;
            }
        }

        EventHandler rendering = OnRendering;
        EventHandler requestFrame = (_, _) =>
        {
            sampling.FrameRequestCount++;
            sampling.RequestTimesMilliseconds.Add(watch.Elapsed.TotalMilliseconds);
            // Adding Rendering posts a render request even when a visual is
            // already dirty; repeated InvalidateVisual calls can be coalesced.
            CompositionTarget.Rendering -= rendering;
            CompositionTarget.Rendering += rendering;
        };
        try
        {
            timeout.Tick += expired;
            frameRequests.Tick += requestFrame;
            timeout.Start();
            frameRequests.Start();
            requestFrame(null, EventArgs.Empty);
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timeout.Stop();
            timeout.Tick -= expired;
            frameRequests.Stop();
            frameRequests.Tick -= requestFrame;
            CompositionTarget.Rendering -= rendering;
            sampling.ElapsedMilliseconds = watch.Elapsed.TotalMilliseconds;
            sampling.GcPauseMilliseconds = (GC.GetTotalPauseDuration() - gcPauseAtStart).TotalMilliseconds;
            sampling.Matched &= sampling.ElapsedMilliseconds <= DeadlineMilliseconds;
        }

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return sampling;
    }

    private static void RenderTick(Visual visual)
    {
        Require(
            SampleRendering(visual, "fixture-first-frame", _ => true).Matched,
            "300 ms 内没有真实 WPF Rendering 帧；不以位图捕获或 Dispatcher Pump 代替。");
    }

    private static Window ShowFixture(FrameworkElement content, double height = 260, Point? location = null)
    {
        var window = new Window
        {
            Title = "MinminCountdown Motion Validation Contract",
            Width = 360,
            Height = height,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = content
        };
        if (location is Point at)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = at.X;
            window.Top = at.Y;
        }

        try
        {
            window.Show();
            window.UpdateLayout();
            RenderTick(content);
            Require(ProductionServicesAbsent(_application), "Dispatcher Pump 触发了生产启动流程。");
            return window;
        }
        catch
        {
            window.Close();
            Pump();
            throw;
        }
    }

    // #244：方向夹具显式摆放。贴工作区顶部时弹层落在触发点下方；贴工作区底部时下方放不下，
    // 由 WPF 自己把弹层翻到触发点上方。
    private static Point NearWorkAreaTop() =>
        new(SystemParameters.WorkArea.Left + 40, SystemParameters.WorkArea.Top + 40);

    private static Point NearWorkAreaBottom(double height) =>
        new(SystemParameters.WorkArea.Left + 40, SystemParameters.WorkArea.Bottom - height);

    // Popup 与 ToolTip 各有独立 HWND：只比较两个真实 HWND 上的屏幕坐标（设备像素），不跨原生根
    // 做视觉树变换。每次测量按阶段记入 InputChecks，作为定位证据。
    private static PopupPlacementEvidence MeasurePlacement(
        MotionScenarioResult result,
        string phase,
        FrameworkElement surface,
        FrameworkElement trigger)
    {
        Require(
            PresentationSource.FromVisual(surface) is not null && PresentationSource.FromVisual(trigger) is not null,
            phase + "：弹层或触发点没有连上真实 HWND，取不到定位证据。");
        var evidence = new PopupPlacementEvidence
        {
            SurfaceTop = surface.PointToScreen(new Point(0, 0)).Y,
            SurfaceBottom = surface.PointToScreen(new Point(0, surface.ActualHeight)).Y,
            TriggerTop = trigger.PointToScreen(new Point(0, 0)).Y,
            TriggerBottom = trigger.PointToScreen(new Point(0, trigger.ActualHeight)).Y
        };
        evidence.Side = evidence.SurfaceTop + evidence.SurfaceBottom <
            evidence.TriggerTop + evidence.TriggerBottom
                ? 1
                : -1;
        result.InputChecks[phase + "Placement"] = evidence;
        return evidence;
    }

    // 从调用后的首个真实 Rendering 帧起逐帧记录，直到条件成立（含该帧）；首帧落点与单调性都由此判定。
    private static List<MotionObservation> Trajectory(
        MotionScenarioResult result,
        string phase,
        Visual visual,
        Func<double[]> values,
        Func<bool> animated,
        Func<double[], bool> until,
        Func<bool>? isOpen = null)
    {
        var frames = new List<MotionObservation>();
        var sampling = SampleRendering(visual, phase, rendered =>
        {
            var frame = Observe(result, phase, values, animated, isOpen, rendered, record: false);
            frames.Add(frame);
            return until(frame.Values);
        });
        result.SamplingWindows.Add(sampling);
        result.InputChecks[phase + "Frames"] = frames.Select(frame => frame.Values).ToArray();
        if (!sampling.Matched)
        {
            Observe(result, phase + "-unobserved", values, animated, isOpen);
            throw Failure(
                phase + "：300 ms 内未取得所需真实样本；renderedFrames=" + sampling.FrameCount +
                "；不把终态或缺帧当通过。",
                SamplingGap(sampling));
        }

        result.Observations.Add(frames[0]);
        if (frames.Count > 1)
        {
            result.Observations.Add(frames[^1]);
        }

        return frames;
    }

    // 位移逐帧单调趋向目标：每帧都落在起点与目标之间，离目标的距离不增大。
    private static bool MonotonicToward(
        IList<MotionObservation> frames,
        double start,
        double target,
        double tolerance)
    {
        double low = Math.Min(start, target) - tolerance;
        double high = Math.Max(start, target) + tolerance;
        var previous = double.PositiveInfinity;
        foreach (var frame in frames)
        {
            var value = frame.Values[1];
            if (double.IsNaN(value) || value < low || value > high)
            {
                return false;
            }

            var distance = Math.Abs(target - value);
            if (distance > previous + tolerance)
            {
                return false;
            }

            previous = distance;
        }

        return true;
    }

    private static double[] ClosedRest(double offset) => [0.0, offset];

    // #244：进入从触发点一侧移入：在下方时首帧位移落在 (-4, 0]，在上方时落在 [0, +4)，之后逐帧
    // 单调趋向 0。首帧取调用后第一个可见（不透明度大于 0）的真实帧：WPF 在调用后的第一个新帧才
    // 启动时钟，那一帧仍是完全透明的起点，看不到位移。
    private static void RequireEntryFromTriggerSide(
        MotionScenarioResult result,
        string phase,
        IList<MotionObservation> frames,
        double offset)
    {
        var first = frames.FirstOrDefault(frame => frame.Values[0] > 0.000001);
        Require(first is not null, phase + "：没有取得可见的进入帧。");
        result.InputChecks[phase + "FirstVisibleFrame"] = first!.Values;
        var y = first.Values[1];
        var inRange = offset < 0 ? y > offset && y <= 0.000001 : y >= -0.000001 && y < offset;
        Require(
            inRange,
            phase + "：首个可见帧位移 " + y.ToString("R") + " 不在触发点一侧的 " +
            (offset < 0 ? "(-4, 0]" : "[0, +4)") + "。");
        Require(MonotonicToward(frames, offset, 0, 0.000001), phase + "：进入位移没有逐帧单调趋向 0。");
    }

    // 退出与进入镜像：从 0 朝触发点一侧单调收回，终点停在同一侧的偏移上。
    private static void RequireExitTowardTriggerSide(string phase, IList<MotionObservation> frames, double offset)
    {
        Require(MonotonicToward(frames, 0, offset, 0.000001), phase + "：退出位移没有朝触发点一侧单调收回。");
        Require(
            Math.Abs(frames[^1].Values[1] - offset) <= 0.000001,
            phase + "：退出后的静止位不在触发点一侧。");
    }

    // 用户实际看到的不透明度：表面自身乘以所在 Popup 根；已关闭或 HWND 已拆掉时为 0。
    private static double VisibleOpacity(ToolTip surface) =>
        surface.IsOpen && PresentationSource.FromVisual(surface) is PresentationSource source
            ? surface.Opacity * ((source.RootVisual as UIElement)?.Opacity ?? 1)
            : 0;

    private static bool RootAnimated(FrameworkElement surface) =>
        PresentationSource.FromVisual(surface)?.RootVisual is UIElement root &&
        Animated(root, UIElement.OpacityProperty);

    // 表面到 Popup 根的不透明度链，用来区分本应用的动效与 WPF 自带的弹层动画。
    private static object[] OpacityChain(FrameworkElement surface)
    {
        var chain = new List<object>();
        for (DependencyObject? current = surface; current is UIElement element;
            current = VisualTreeHelper.GetParent(current))
        {
            chain.Add(new
            {
                Type = element.GetType().Name,
                element.Opacity,
                Animated = Animated(element, UIElement.OpacityProperty)
            });
        }

        return chain.ToArray();
    }

    // 只推进 Dispatcher，不阻塞渲染线程。
    private static void Settle(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, _application.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        EventHandler elapsed = (_, _) => frame.Continue = false;
        timer.Tick += elapsed;
        try
        {
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
            timer.Tick -= elapsed;
        }
    }

    private static bool Animated(DependencyObject owner, DependencyProperty property) =>
        DependencyPropertyHelper.GetValueSource(owner, property).IsAnimated;

    private static TranslateTransform? Translation(FrameworkElement visual)
    {
        if (visual.RenderTransform is TranslateTransform direct)
        {
            return direct;
        }

        if (visual.RenderTransform is TransformGroup group)
        {
            return group.Children.OfType<TranslateTransform>().LastOrDefault();
        }

        return null;
    }

    private static ScaleTransform? Scale(FrameworkElement? visual)
    {
        if (visual is null)
        {
            return null;
        }

        if (visual.RenderTransform is ScaleTransform direct)
        {
            return direct;
        }

        if (visual.RenderTransform is TransformGroup group)
        {
            return group.Children.OfType<ScaleTransform>().LastOrDefault();
        }

        return null;
    }

    private static MotionObservation Observe(
        MotionScenarioResult result,
        string phase,
        Func<double[]> values,
        Func<bool> animated,
        Func<bool>? isOpen = null,
        RenderingEventArgs? rendering = null,
        bool record = true)
    {
        var observation = new MotionObservation
        {
            Phase = phase,
            ElapsedMilliseconds = result.Clock.Elapsed.TotalMilliseconds,
            Values = values(),
            HasAnimation = animated(),
            IsOpen = isOpen is null ? null : isOpen(),
            PopupInput = result.CapturePopupInput?.Invoke(),
            RenderingTimeMilliseconds = rendering?.RenderingTime.TotalMilliseconds
        };
        if (record)
        {
            result.Observations.Add(observation);
        }

        return observation;
    }

    private static MotionObservation ObserveFrame(
        MotionScenarioResult result,
        string phase,
        Visual visual,
        Func<double[]> values,
        Func<bool> animated,
        Func<bool>? isOpen = null) =>
        WaitFor(result, phase, visual, values, animated, _ => true, isOpen);

    private static MotionObservation WaitFor(
        MotionScenarioResult result,
        string phase,
        Visual visual,
        Func<double[]> values,
        Func<bool> animated,
        Func<double[], bool> condition,
        Func<bool>? isOpen = null,
        MotionObservation? firstFrame = null)
    {
        // The caller already checked continuity. Its first real rendered frame
        // may also be the required intermediate sample; do not discard it.
        if (firstFrame?.RenderingTimeMilliseconds is not null &&
            ReferenceEquals(result.Observations.LastOrDefault(), firstFrame) &&
            result.Clock.Elapsed.TotalMilliseconds - firstFrame.ElapsedMilliseconds <= DeadlineMilliseconds &&
            condition(firstFrame.Values))
        {
            var reused = new MotionObservation
            {
                Phase = phase,
                ElapsedMilliseconds = firstFrame.ElapsedMilliseconds,
                Values = firstFrame.Values.ToArray(),
                HasAnimation = firstFrame.HasAnimation,
                IsOpen = firstFrame.IsOpen,
                PopupInput = firstFrame.PopupInput,
                RenderingTimeMilliseconds = firstFrame.RenderingTimeMilliseconds,
                ReusedFromPhase = firstFrame.Phase
            };
            result.Observations.Add(reused);
            return reused;
        }

        MotionObservation? observed = null;
        var sampling = SampleRendering(visual, phase, rendered =>
        {
            var candidate = Observe(result, phase, values, animated, isOpen, rendered, record: false);
            if (!condition(candidate.Values))
            {
                return false;
            }

            observed = candidate;
            return true;
        });
        result.SamplingWindows.Add(sampling);
        if (sampling.Matched && observed is not null)
        {
            result.Observations.Add(observed);
            return observed;
        }

        Observe(result, phase + "-unobserved", values, animated, isOpen);
        throw Failure(
            phase + "：300 ms 内未取得所需真实样本；renderedFrames=" +
            sampling.FrameCount + "；不把终态或缺帧当通过。",
            SamplingGap(sampling));
    }

    // Longest stretch in which a window could not see the transition: Stopwatch
    // time from the window start, between distinct rendered frames and up to the
    // deadline, or frame-clock advance between frames. A stale first-frame
    // RenderingTime followed by a regular ~16 ms tick is ignored, while a
    // delayed second frame (> 24 ms wall gap) with a frame-clock jump IS counted.
    private static double LongestFrameGap(MotionSamplingWindow sampling)
    {
        double longest = 0;
        double entered = 0;
        double? rendering = null;
        var frames = 0;
        foreach (var callback in sampling.CallbackTimes)
        {
            if (callback.EnteredMilliseconds > DeadlineMilliseconds)
            {
                break;
            }

            if (!AdvancesRenderingClock(rendering, callback.RenderingTimeMilliseconds))
            {
                continue;
            }

            var enteredGap = callback.EnteredMilliseconds - entered;
            longest = Math.Max(longest, enteredGap);
            if (++frames > 2 || (frames == 2 && enteredGap > SecondFrameStaleClockWallCeilingMilliseconds))
            {
                longest = Math.Max(longest, callback.RenderingTimeMilliseconds - rendering!.Value);
            }

            entered = callback.EnteredMilliseconds;
            rendering = callback.RenderingTimeMilliseconds;
        }

        return Math.Max(longest, Math.Min(sampling.ElapsedMilliseconds, DeadlineMilliseconds) - entered);
    }

    private static MotionStallEvidence? SamplingGap(MotionSamplingWindow sampling)
    {
        var gap = LongestFrameGap(sampling);
        return gap < StallGapMilliseconds
            ? null
            : new MotionStallEvidence
            {
                Kind = "sampling-gap",
                Phase = sampling.Phase,
                GapMilliseconds = gap,
                ThresholdMilliseconds = StallGapMilliseconds
            };
    }

    // A first frame no earlier than the whole transition cannot show continuity
    // either way; the stall starved the verdict instead of refuting it.
    private static MotionStallEvidence? LateFirstFrame(
        MotionObservation before,
        MotionObservation after,
        double durationMs)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        return elapsed < durationMs
            ? null
            : new MotionStallEvidence
            {
                Kind = "late-first-frame",
                Phase = after.Phase,
                GapMilliseconds = elapsed,
                ThresholdMilliseconds = durationMs
            };
    }

    private static InvalidOperationException Failure(string message, MotionStallEvidence? stall) =>
        stall is null ? new InvalidOperationException(message) : new MotionEvidenceStarvedException(message, stall);

    private static void Require([DoesNotReturnIf(false)] bool condition, string message, MotionStallEvidence? stall)
    {
        if (!condition)
        {
            throw Failure(message, stall);
        }
    }

    private static bool Near(double[] actual, double[] expected, double tolerance) =>
        actual.Length == expected.Length &&
        actual.Zip(expected, (left, right) =>
            !double.IsNaN(left) && Math.Abs(left - right) <= tolerance).All(value => value);

    private static bool Intermediate(double[] start, double[] current, double[] end)
    {
        if (start.Length != current.Length || current.Length != end.Length ||
            current.Any(value => double.IsNaN(value) || double.IsInfinity(value)))
        {
            return false;
        }

        var changed = false;
        for (var index = 0; index < start.Length; index++)
        {
            var span = end[index] - start[index];
            if (Math.Abs(span) < 0.000001)
            {
                continue;
            }

            var progress = (current[index] - start[index]) / span;
            if (progress < 0.1 || progress > 0.9)
            {
                return false;
            }

            changed = true;
        }

        return changed;
    }

    // Bound the first rendered observation by the real elapsed time and the
    // contract's quartic ease-out; a whole skipped transition is not evidence.
    private static bool Continues(
        MotionObservation before,
        MotionObservation after,
        double[] target,
        double durationMs,
        double tolerance)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        if (elapsed < 0 || elapsed >= durationMs || before.Values.Length != after.Values.Length)
        {
            return false;
        }

        var maximum = 1 - Math.Pow(1 - Math.Min(1, (elapsed + 1) / durationMs), 4);
        var moved = false;
        for (var index = 0; index < target.Length; index++)
        {
            var span = target[index] - before.Values[index];
            var step = after.Values[index] - before.Values[index];
            if (double.IsNaN(step) || double.IsInfinity(step))
            {
                return false;
            }

            if (Math.Abs(span) <= tolerance)
            {
                if (Math.Abs(step) > tolerance)
                {
                    return false;
                }

                continue;
            }

            if (step * Math.Sign(span) < -tolerance ||
                Math.Abs(step) > Math.Abs(span) * maximum + tolerance)
            {
                return false;
            }

            if (Math.Abs(target[index] - after.Values[index]) > tolerance)
            {
                moved = true;
            }
        }

        return moved;
    }

    // Popup调用或indicator的Loaded提交完成后，控制器已提交捕获的当前值。
    // WPF frame-clock progress is not the Stopwatch interval between these reads.
    // Require that snapshot, a live nonterminal frame in the target direction, and
    // leave each caller's subsequent real 10%-90% observation mandatory.
    private static bool ContinuesFromSnapshot(
        MotionObservation before,
        MotionObservation committed,
        MotionObservation after,
        double[] target,
        double durationMs,
        double tolerance)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        if (committed.ElapsedMilliseconds < before.ElapsedMilliseconds ||
            after.ElapsedMilliseconds < committed.ElapsedMilliseconds ||
            elapsed < 0 || elapsed >= durationMs || !after.HasAnimation ||
            before.Values.Length != target.Length || after.Values.Length != target.Length ||
            !Near(committed.Values, before.Values, tolerance))
        {
            return false;
        }

        var unfinished = false;
        for (var index = 0; index < target.Length; index++)
        {
            var span = target[index] - before.Values[index];
            var step = after.Values[index] - before.Values[index];
            if (double.IsNaN(step) || double.IsInfinity(step) ||
                double.IsNaN(span) || double.IsInfinity(span))
            {
                return false;
            }

            if (Math.Abs(span) <= tolerance)
            {
                if (Math.Abs(step) > tolerance)
                {
                    return false;
                }

                continue;
            }

            if (step * Math.Sign(span) < -tolerance || Math.Abs(step) > Math.Abs(span) + tolerance ||
                Math.Abs(target[index] - after.Values[index]) <= tolerance)
            {
                return false;
            }

            unfinished = true;
        }

        return unfinished;
    }

    private static bool Immediate(double[] values, double[] target, bool animated, double tolerance) =>
        !animated && Near(values, target, tolerance);

    private static MotionScenarioResult RunCase(
        string scenario,
        bool enabled,
        Action<MotionScenarioResult> exercise,
        bool expectedException = false)
    {
        var result = new MotionScenarioResult { Scenario = scenario, Enabled = enabled };
        var systemBefore = SystemParameters.ClientAreaAnimation;
        var saved = ResourceKeys.ToDictionary(key => key, key => _application.Resources[key]);
        IDisposable? scope = null;
        try
        {
            scope = ApplicationTheme.OverrideAnimationPreferenceForValidation(enabled);
            _theme.Apply();
            result.TokenMilliseconds = DurationKeys.Select(key =>
                ((Duration)_application.Resources[key]).TimeSpan.TotalMilliseconds).ToArray();
            result.EffectiveMilliseconds = EnabledMilliseconds.Select(value =>
                ApplicationTheme.GetEffectiveMotionDuration(TimeSpan.FromMilliseconds(value)).TotalMilliseconds).ToArray();
            var expected = enabled ? EnabledMilliseconds : new double[EnabledMilliseconds.Length];
            Require(
                Near(result.TokenMilliseconds, expected, 0) &&
                Near(result.EffectiveMilliseconds, expected, 0),
                "token 或有效时长不符合注入模式。");
            Require(
                _application.Resources["MotionEaseOut"] is PowerEase easing &&
                easing.Power == 4 && easing.EasingMode == EasingMode.EaseOut,
                "生产缓动不是 quartic ease-out。");
            exercise(result);
            Require(!expectedException, "异常恢复负例没有实际抛出。");
        }
        catch (ExpectedFixtureException)
        {
            result.ExpectedExceptionObserved = expectedException;
            if (!expectedException)
            {
                result.Failures.Add("意外夹具异常。");
            }
        }
        catch (Exception error)
        {
            result.Failures.Add(error.GetType().Name + ": " + error.Message);
            result.Stall = (error as MotionEvidenceStarvedException)?.Stall;
        }
        finally
        {
            try
            {
                scope?.Dispose();
            }
            catch (Exception error)
            {
                result.Failures.Add("偏好恢复失败：" + error.Message);
            }

            var durationsRestoredByApply = false;
            try
            {
                _theme.Apply();
                durationsRestoredByApply = DurationKeys.All(key => Equals(_application.Resources[key], saved[key]));
            }
            catch (Exception error)
            {
                result.Failures.Add("主题动效恢复失败：" + error.Message);
            }

            foreach (var item in saved)
            {
                _application.Resources[item.Key] = item.Value;
            }

            result.SystemPreferenceUnchanged = SystemParameters.ClientAreaAnimation == systemBefore;
            result.PreferenceRestored =
                !ApplicationTheme.HasAnimationPreferenceOverrideForValidation &&
                ApplicationTheme.ClientAreaAnimationEnabled == SystemParameters.ClientAreaAnimation;
            result.ResourcesRestored =
                durationsRestoredByApply &&
                saved.All(item => Equals(_application.Resources[item.Key], item.Value));
            if (!result.SystemPreferenceUnchanged || !result.PreferenceRestored || !result.ResourcesRestored)
            {
                result.Failures.Add("系统偏好、输入偏好或 token 资源没有恢复。");
            }
        }

        return result;
    }

    // Rerun a case only when its sole failure was a measured stall that left the
    // required real sample unobservable. Every attempt stays in the evidence, and
    // the verdict still comes from one complete attempt.
    private static MotionScenarioResult RunCaseWithStallRetry(
        string scenario,
        bool enabled,
        Action<MotionScenarioResult> exercise,
        ref int retriesLeft)
    {
        var result = RunCase(scenario, enabled, exercise);
        var starved = new List<MotionScenarioResult>();
        while (StarvedOnly(result) && starved.Count < MaxStallRetriesPerScenario && retriesLeft > 0)
        {
            retriesLeft--;
            starved.Add(result);
            result = RunCase(scenario, enabled, exercise);
        }

        result.StarvedAttempts.AddRange(starved);
        return result;
    }

    private static bool StarvedOnly(MotionScenarioResult result) =>
        result.Stall is not null && result.Failures.Count == 1;

    private sealed class ExpectedFixtureException : Exception;

    private sealed class MotionEvidenceStarvedException : InvalidOperationException
    {
        public MotionEvidenceStarvedException(string message, MotionStallEvidence stall) : base(message) =>
            Stall = stall;

        public MotionStallEvidence Stall { get; }
    }

    private static double[] ColorValues(Border surface)
    {
        // #357 主行动使用纵向渐变；动画仍按对应 stop 插值，夹具读取末 stop 与 MainAction* 纯色语义对照。
        var color = surface.Background switch
        {
            SolidColorBrush solid => solid.Color,
            LinearGradientBrush gradient when gradient.GradientStops.Count > 0 =>
                gradient.GradientStops.OrderBy(stop => stop.Offset).Last().Color,
            _ => throw new InvalidOperationException("主行动 Surface 必须是纯色或带 stops 的线性渐变。")
        };
        return [(double)color.R, color.G, color.B];
    }

    // #361：高度揭示必须取真实 Rendering 帧；同步属性、仅有时钟或终态截图都不能替代这些断言。
    private static void HeightReveal(MotionScenarioResult result)
    {
        var content = new Border { Width = 180, Height = 96, Background = Brushes.White };
        var host = new Border { Visibility = Visibility.Collapsed, Child = content };
        var panel = new StackPanel { Children = { host } };
        Window? window = null;
        double[] Values() => [host.Visibility == Visibility.Visible ? host.ActualHeight : 0, host.Opacity];
        bool IsAnimated() =>
            Animated(host, FrameworkElement.HeightProperty) ||
            Animated(host, UIElement.OpacityProperty);
        bool IsVisible() => host.Visibility == Visibility.Visible;
        void SetExpanded(bool expanded, bool immediate) => HeightRevealMotion.SetExpanded(host, expanded, immediate);
        double[] expandedTarget = [96.0, 1.0];
        double[] collapsedTarget = [0.0, 0.0];
        try
        {
            // 未 Loaded 的程序初始化即使没显式传 immediate，也必须直接到终态。
            SetExpanded(true, false);
            Require(
                IsVisible() && double.IsNaN(host.Height) && host.Opacity == 1 && !IsAnimated(),
                "height-reveal：初始化未直接写入 Auto 高度、完全不透明且无时钟的展开状态。");
            window = ShowFixture(panel);
            var initial = ObserveFrame(result, "height-reveal-initial-first-frame", host, Values, IsAnimated, IsVisible);
            Require(
                Immediate(initial.Values, expandedTarget, initial.HasAnimation, 0.000001) && IsVisible(),
                "height-reveal：初始化首帧仍有活动时钟或未保持展开终态。");
            SetExpanded(false, true);
            Require(!IsVisible() && !IsAnimated(), "height-reveal：即时复位没有 Collapsed。");
            if (!result.Enabled)
            {
                SetExpanded(true, false);
                var offOpen = ObserveFrame(result, "height-reveal-off-open-first-frame", host, Values, IsAnimated, IsVisible);
                Require(
                    IsVisible() && Immediate(offOpen.Values, expandedTarget, offOpen.HasAnimation, 0.000001),
                    "height-reveal：reduced 展开首帧不是无时钟终态。");
                SetExpanded(false, false);
                var offClose = ObserveFrame(result, "height-reveal-off-close-first-frame", host, Values, IsAnimated, IsVisible);
                Require(
                    !IsVisible() && Immediate(offClose.Values, collapsedTarget, offClose.HasAnimation, 0.000001),
                    "height-reveal：reduced 收起首帧没有立即 Collapsed。");
                return;
            }

            SetExpanded(true, false);
            var opening = Trajectory(
                result,
                "height-reveal-opening",
                host,
                Values,
                IsAnimated,
                value => IsVisible() && Intermediate(collapsedTarget, value, expandedTarget),
                IsVisible);
            Require(
                opening.All(frame => frame.IsOpen == true && frame.Values[0] >= 0 && frame.Values[1] >= 0) &&
                host.ClipToBounds && opening[^1].Values[1] > 0,
                "height-reveal：展开过程未保持可见、非负实时高度/不透明度和裁剪。");
            var before = Observe(result, "height-reveal-close-before", Values, IsAnimated, IsVisible);
            SetExpanded(false, false);
            var committed = Observe(result, "height-reveal-close-committed", Values, IsAnimated, IsVisible);
            Require(IsVisible(), "height-reveal：收起动画开始时就提前 Collapsed。");
            var after = ObserveFrame(result, "height-reveal-close-first-frame", host, Values, IsAnimated, IsVisible);
            Require(
                ContinuesFromSnapshot(before, committed, after, collapsedTarget, 130, 0.002),
                "height-reveal：展开中途收起的首帧没有从实时高度和不透明度续接。",
                LateFirstFrame(before, after, 130));
            WaitFor(
                result,
                "height-reveal-closing-middle",
                host,
                Values,
                IsAnimated,
                value => IsVisible() && Intermediate(before.Values, value, collapsedTarget),
                IsVisible,
                after);
            before = Observe(result, "height-reveal-reopen-before", Values, IsAnimated, IsVisible);
            SetExpanded(true, false);
            committed = Observe(result, "height-reveal-reopen-committed", Values, IsAnimated, IsVisible);
            after = ObserveFrame(result, "height-reveal-reopen-first-frame", host, Values, IsAnimated, IsVisible);
            Require(
                ContinuesFromSnapshot(before, committed, after, expandedTarget, 180, 0.002),
                "height-reveal：收起中途展开的首帧没有从实时高度和不透明度续接。",
                LateFirstFrame(before, after, 180));
            WaitFor(
                result,
                "height-reveal-reopening-middle",
                host,
                Values,
                IsAnimated,
                value => IsVisible() && Intermediate(before.Values, value, expandedTarget),
                IsVisible,
                after);
            WaitFor(
                result,
                "height-reveal-expanded-final",
                host,
                Values,
                IsAnimated,
                value => IsVisible() && !IsAnimated() && Near(value, expandedTarget, 0.000001),
                IsVisible);
            Require(
                double.IsNaN(host.Height) && host.ClipToBounds,
                "height-reveal：展开完成后残留固定 Height 或撤销裁剪，后续内容可能被截断。");

            SetExpanded(false, false);
            WaitFor(
                result,
                "height-reveal-collapse-final",
                host,
                Values,
                IsAnimated,
                value => !IsVisible() && !IsAnimated() && Near(value, collapsedTarget, 0.000001),
                IsVisible);
            SetExpanded(true, false);
            WaitFor(
                result,
                "height-reveal-keyboard-interrupt-before",
                host,
                Values,
                IsAnimated,
                value => IsVisible() && Intermediate(collapsedTarget, value, expandedTarget),
                IsVisible);
            SetExpanded(true, true);
            var keyboardOpen = ObserveFrame(result, "height-reveal-keyboard-open-first-frame", host, Values, IsAnimated, IsVisible);
            Require(
                IsVisible() && double.IsNaN(host.Height) &&
                Immediate(keyboardOpen.Values, expandedTarget, keyboardOpen.HasAnimation, 0.000001),
                "height-reveal：键盘/即时展开首帧仍有活动时钟或固定裁剪高度。");
            SetExpanded(false, true);
            var keyboardClose = ObserveFrame(result, "height-reveal-keyboard-close-first-frame", host, Values, IsAnimated, IsVisible);
            Require(
                !IsVisible() && Immediate(keyboardClose.Values, collapsedTarget, keyboardClose.HasAnimation, 0.000001),
                "height-reveal：键盘/即时收起首帧仍有活动时钟或没有 Collapsed。");
        }
        finally
        {
            if (window is not null)
            {
                try
                {
                    SetExpanded(false, true);
                }
                catch
                {
                }

                window.Close();
                Pump();
            }
        }
    }

    // #361：生产模板的真实指针/键盘/Binding 路径；对勾缩放只能由指针勾选启动。
    private static void CheckboxTick(MotionScenarioResult result)
    {
        foreach (var resourceKey in new string?[] { null, "CompletionCheckBox" })
        {
            var source = new CheckBoxBindingSource { IsChecked = true };
            var check = new CheckBox
            {
                Content = resourceKey ?? "Shared",
                Style = resourceKey is null
                    ? (Style)_application.FindResource(typeof(CheckBox))
                    : (Style)_application.FindResource(resourceKey)
            };
            BindingOperations.SetBinding(
                check,
                ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding(nameof(CheckBoxBindingSource.IsChecked))
                {
                    Source = source,
                    Mode = BindingMode.TwoWay
                });
            var panel = new StackPanel { Children = { check } };
            Window? window = null;
            System.Windows.Shapes.Path? tick = null;
            var label = resourceKey ?? "shared-checkbox";
            double[] Values() => [Scale(tick)?.ScaleX ?? double.NaN, Scale(tick)?.ScaleY ?? double.NaN];
            bool IsAnimated() =>
                Scale(tick) is ScaleTransform scale &&
                (Animated(scale, ScaleTransform.ScaleXProperty) || Animated(scale, ScaleTransform.ScaleYProperty));
            double[] target = [1.0, 1.0];
            try
            {
                window = ShowFixture(panel);
                check.ApplyTemplate();
                tick = check.Template.FindName("Tick", check) as System.Windows.Shapes.Path;
                Require(tick is not null, label + "：生产模板缺少 Tick Path。");
                var initial = ObserveFrame(result, label + "-binding-initial-first-frame", tick!, Values, IsAnimated);
                Require(
                    check.IsChecked == true && tick!.Visibility == Visibility.Visible &&
                    tick.RenderTransformOrigin == new Point(0.5, 0.5) &&
                    Immediate(initial.Values, target, initial.HasAnimation, 0.000001),
                    label + "：初始 Binding 勾选首帧不应有对勾动画。");
                source.IsChecked = false;
                source.IsChecked = true;
                var binding = ObserveFrame(result, label + "-binding-refresh-first-frame", tick, Values, IsAnimated);
                Require(
                    Immediate(binding.Values, target, binding.HasAnimation, 0.000001),
                    label + "：Binding 刷新首帧仍有对勾时钟。");
                source.IsChecked = false;
                if (!result.Enabled)
                {
                    PointerClick(check);
                    var off = ObserveFrame(result, label + "-off-pointer-first-frame", tick, Values, IsAnimated);
                    Require(
                        check.IsChecked == true && Immediate(off.Values, target, off.HasAnimation, 0.000001),
                        label + "：reduced 指针勾选首帧仍有对勾时钟。");
                    PointerClick(check);
                    var offUncheck = ObserveFrame(result, label + "-off-uncheck-first-frame", tick, Values, IsAnimated);
                    Require(
                        check.IsChecked == false && Immediate(offUncheck.Values, target, offUncheck.HasAnimation, 0.000001),
                        label + "：reduced 取消勾选仍有对勾时钟。");
                    continue;
                }

                window.Activate();
                Keyboard.Focus(check);
                WindowValidationInput.RaisePreviewKey(check, Key.Space, ModifierKeys.None);
                WindowValidationInput.RaiseKey(check, Key.Space, ModifierKeys.None);
                var keyboard = ObserveFrame(result, label + "-keyboard-first-frame", tick, Values, IsAnimated);
                Require(
                    check.IsChecked == true && Immediate(keyboard.Values, target, keyboard.HasAnimation, 0.000001),
                    label + "：键盘 Space 勾选首帧仍有对勾时钟。");
                WindowValidationInput.RaisePreviewKey(check, Key.Space, ModifierKeys.None);
                WindowValidationInput.RaiseKey(check, Key.Space, ModifierKeys.None);
                Require(check.IsChecked == false && !IsAnimated(), label + "：键盘取消勾选未即时复位。");

                PointerClick(check);
                double[] start = [0.65, 0.65];
                var opening = Trajectory(
                    result,
                    label + "-pointer-tick",
                    tick,
                    Values,
                    IsAnimated,
                    value => check.IsChecked == true && tick.Visibility == Visibility.Visible &&
                        Intermediate(start, value, target));
                Require(
                    opening.All(frame => frame.Values.All(value => value >= 0.649999 && value <= 1.000001)),
                    label + "：指针对勾不是中心 0.65→1.0 缩放。");
                PointerClick(check);
                var uncheck = ObserveFrame(result, label + "-pointer-uncheck-first-frame", tick, Values, IsAnimated);
                Require(
                    check.IsChecked == false && Immediate(uncheck.Values, target, uncheck.HasAnimation, 0.000001),
                    label + "：指针取消勾选首帧未即时清钟并复位。");
            }
            finally
            {
                if (window is not null)
                {
                    window.Close();
                    Pump();
                }
            }
        }

        static void PointerClick(CheckBox check)
        {
            WindowValidationInput.RaisePickerPointer(check, UIElement.PreviewMouseLeftButtonDownEvent);
            var released = WindowValidationInput.RaisePickerPointer(check, UIElement.PreviewMouseLeftButtonUpEvent);
            Require(released, "CheckBox 原生指针 release 未被处理。");
        }
    }

    // #361：切页只给新进入工作区的 Opacity/Translate.X，方向由显式调用参数而不是输入设备嗅探决定。
    private static void WorkspaceEntry(MotionScenarioResult result)
    {
        var entering = new Border { Width = 220, Height = 100, Background = Brushes.White };
        var panel = new Grid { Children = { entering } };
        void Enter(WorkspaceEntryDirection direction, bool immediate) =>
            WorkspaceEntryMotion.Enter(entering, direction, immediate);
        double[] Values() => [entering.Opacity, Translation(entering)?.X ?? double.NaN];
        bool IsAnimated() =>
            Animated(entering, UIElement.OpacityProperty) ||
            (Translation(entering) is TranslateTransform move && Animated(move, TranslateTransform.XProperty));
        double[] target = [1.0, 0.0];
        Window? window = null;
        try
        {
            Enter(WorkspaceEntryDirection.Forward, false);
            Require(
                Immediate(Values(), target, IsAnimated(), 0.000001),
                "workspace-entry：初始化未直接到终态。");
            window = ShowFixture(panel);
            var initial = ObserveFrame(result, "workspace-entry-initial-first-frame", entering, Values, IsAnimated);
            Require(
                Immediate(initial.Values, target, initial.HasAnimation, 0.000001),
                "workspace-entry：初始化首帧仍有活动时钟。");
            if (!result.Enabled)
            {
                Enter(WorkspaceEntryDirection.Forward, false);
                var off = ObserveFrame(result, "workspace-entry-off-first-frame", entering, Values, IsAnimated);
                Require(
                    Immediate(off.Values, target, off.HasAnimation, 0.000001),
                    "workspace-entry：reduced 首帧仍有活动时钟。");
                return;
            }

            Enter(WorkspaceEntryDirection.Forward, false);
            double[] fromRight = [0.35, 4.0];
            var opening = Trajectory(
                result,
                "workspace-entry-forward",
                entering,
                Values,
                IsAnimated,
                value => Intermediate(fromRight, value, target));
            Require(
                opening.All(frame => frame.Values[1] <= 4.000001 && frame.Values[1] >= -0.000001),
                "workspace-entry：正向进入不是从右侧 4 DIP 同向微滑。");
            var before = Observe(result, "workspace-entry-reverse-before", Values, IsAnimated);
            Enter(WorkspaceEntryDirection.Backward, false);
            var committed = Observe(result, "workspace-entry-reverse-committed", Values, IsAnimated);
            var after = ObserveFrame(result, "workspace-entry-reverse-first-frame", entering, Values, IsAnimated);
            Require(
                ContinuesFromSnapshot(before, committed, after, target, 110, 0.002),
                "workspace-entry：反向切换没有从实时 Opacity/X 续接。",
                LateFirstFrame(before, after, 110));
            WaitFor(
                result,
                "workspace-entry-reverse-final",
                entering,
                Values,
                IsAnimated,
                value => !IsAnimated() && Near(value, target, 0.000001),
                firstFrame: after);

            Enter(WorkspaceEntryDirection.Backward, false);
            double[] fromLeft = [0.35, -4.0];
            var backwardOpening = Trajectory(
                result,
                "workspace-entry-backward",
                entering,
                Values,
                IsAnimated,
                value => Intermediate(fromLeft, value, target));
            Require(
                backwardOpening.All(frame => frame.Values[1] >= -4.000001 && frame.Values[1] <= 0.000001),
                "workspace-entry：反向进入不是从左侧 -4 DIP 同向微滑。");
            Enter(WorkspaceEntryDirection.Forward, true);
            var keyboard = ObserveFrame(result, "workspace-entry-keyboard-first-frame", entering, Values, IsAnimated);
            Require(
                Immediate(keyboard.Values, target, keyboard.HasAnimation, 0.000001),
                "workspace-entry：键盘即时路径首帧仍有活动时钟。");
        }
        finally
        {
            try
            {
                Enter(WorkspaceEntryDirection.Forward, true);
            }
            catch
            {
            }

            if (window is not null)
            {
                window.Close();
                Pump();
            }
        }
    }

    private static void Buttons(MotionScenarioResult result)
    {
        var button = new Button
        {
            Content = "Motion fixture",
            Width = 140,
            Height = 40,
            Style = (Style)_application.FindResource("PrimaryButton")
        };
        var panel = new StackPanel { Children = { button } };
        Window? window = null;
        FrameworkElement? host = null;
        try
        {
            window = ShowFixture(panel);
            button.ApplyTemplate();
            host = button.Template.FindName("InteractionSurface", button) as FrameworkElement;
            var surface = button.Template.FindName("Surface", button) as Border;
            Require(host is not null && surface is not null, "PrimaryButton 生产模板缺少交互面。");
            void SetInput(bool hover, bool pressed) => MotionBehavior.SetInputForValidation(host!, hover, pressed);
            void Commit() => _application.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
            double[] Color() => ColorValues(surface!);
            bool ColorClock() => Animated(surface!, Border.BackgroundProperty);
            double[] ScaleValues()
            {
                var transform = (ScaleTransform)surface!.RenderTransform;
                return [transform.ScaleX, transform.ScaleY];
            }

            bool ScaleClock()
            {
                var transform = (ScaleTransform)surface!.RenderTransform;
                return Animated(transform, ScaleTransform.ScaleXProperty) ||
                    Animated(transform, ScaleTransform.ScaleYProperty);
            }

            double[] ExpectedColor(string key)
            {
                var value = ((SolidColorBrush)_application.FindResource(key)).Color;
                return [(double)value.R, value.G, value.B];
            }

            var normal = ExpectedColor("MainActionBrush");
            var hoverTarget = ExpectedColor("MainActionHoverBrush");
            var pressedTarget = ExpectedColor("MainActionPressedBrush");
            var size = button.RenderSize;
            SetInput(false, false);
            Commit();
            WaitFor(result, "button-normal", surface!, Color, ColorClock, value => Near(value, normal, 1));
            SetInput(true, false);
            Commit();
            Observe(result, "hover-immediate", Color, ColorClock);
            if (!result.Enabled)
            {
                Require(Immediate(Color(), hoverTarget, ColorClock(), 0), "off hover 未直接到目标色。");
                SetInput(true, true);
                Commit();
                Observe(result, "press-off", ScaleValues, ScaleClock);
                Require(
                    Immediate(ScaleValues(), [0.97, 0.97], ScaleClock(), 0.000001) &&
                    Immediate(Color(), pressedTarget, ColorClock(), 0),
                    "off press 仍有动画或目标错误。");
                SetInput(false, false);
                Commit();
                Observe(result, "release-off", ScaleValues, ScaleClock);
                Require(
                    Immediate(ScaleValues(), [1.0, 1.0], ScaleClock(), 0.000001) &&
                    Immediate(Color(), normal, ColorClock(), 0),
                    "off release 未直接复位。");
            }
            else
            {
                _ = WaitFor(
                    result,
                    "hover-middle",
                    surface!,
                    Color,
                    ColorClock,
                    value => Intermediate(normal, value, hoverTarget));
                var before = Observe(result, "hover-reverse-before", Color, ColorClock);
                SetInput(false, false);
                Commit();
                Observe(result, "hover-reverse-committed", Color, ColorClock);
                var after = ObserveFrame(result, "hover-reverse-first-frame", surface!, Color, ColorClock);
                Require(
                    Continues(before, after, normal, 120, 1),
                    "hover 反转首帧未从当前颜色续接。",
                    LateFirstFrame(before, after, 120));
                WaitFor(
                    result,
                    "hover-reverse-middle",
                    surface!,
                    Color,
                    ColorClock,
                    value => Intermediate(before.Values, value, normal),
                    firstFrame: after);
                SetInput(true, true);
                Commit();
                _ = WaitFor(
                    result,
                    "press-middle",
                    surface!,
                    ScaleValues,
                    ScaleClock,
                    value => Intermediate([1.0, 1.0], value, [0.97, 0.97]));
                before = Observe(result, "release-before", ScaleValues, ScaleClock);
                SetInput(true, false);
                Commit();
                Observe(result, "release-committed", ScaleValues, ScaleClock);
                after = ObserveFrame(result, "release-first-frame", surface!, ScaleValues, ScaleClock);
                Require(
                    Continues(before, after, [1.0, 1.0], 100, 0.0002),
                    "press 中断释放未从当前缩放续接。",
                    LateFirstFrame(before, after, 100));
                WaitFor(
                    result,
                    "release-middle",
                    surface!,
                    ScaleValues,
                    ScaleClock,
                    value => Intermediate(before.Values, value, [1.0, 1.0]),
                    firstFrame: after);
                before = Observe(result, "repress-before", ScaleValues, ScaleClock);
                SetInput(true, true);
                Commit();
                after = ObserveFrame(result, "repress-first-frame", surface!, ScaleValues, ScaleClock);
                Require(
                    Continues(before, after, [0.97, 0.97], 100, 0.0002),
                    "连续 press 反转未从当前缩放续接。",
                    LateFirstFrame(before, after, 100));
                WaitFor(
                    result,
                    "press-final",
                    surface!,
                    ScaleValues,
                    ScaleClock,
                    value => Near(value, [0.97, 0.97], 0.00001));
                SetInput(false, false);
                Commit();
                WaitFor(
                    result,
                    "release-final",
                    surface!,
                    ScaleValues,
                    ScaleClock,
                    value => Near(value, [1.0, 1.0], 0.00001));
            }

            Require(button.RenderSize == size, "按钮动效改变了布局尺寸。");
        }
        finally
        {
            try
            {
                if (host is not null)
                {
                    MotionBehavior.ClearInputForValidation(host);
                }

                Pump();
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    // #361：缩放与既有 140ms 位移/淡入必须落在同一可视 Surface 上，不能以透明外槽代替。
    private static void AnchoredPopupScale(MotionScenarioResult result, bool above, bool contextMenu)
    {
        var trigger = new Button
        {
            Content = "Anchored scale",
            Width = 160,
            Height = 38,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top
        };
        var panel = new Grid { Children = { trigger } };
        DependencyObject owner;
        Action open;
        Action close;
        Func<bool> isOpen;
        Func<FrameworkElement> resolveVisual;
        var surface = new Border { Width = 180, Height = above ? 240 : 90, Background = Brushes.White };
        if (contextMenu)
        {
            var menu = new MotionContextMenu
            {
                PlacementTarget = trigger,
                Placement = PlacementMode.Bottom
            };
            menu.Items.Add(new MenuItem { Header = "Motion" });
            SharedMenuStyles.Apply(menu);
            PopupMotionBehavior.AttachContextMenu(menu);
            owner = menu;
            open = () => PopupMotionBehavior.OpenContextMenu(menu, false);
            close = () => PopupMotionBehavior.CloseContextMenu(menu, false);
            isOpen = () => menu.IsOpen;
            resolveVisual = () =>
            {
                menu.ApplyTemplate();
                return menu.Template?.FindName("Surface", menu) as FrameworkElement ?? menu;
            };
        }
        else
        {
            var popup = new Popup
            {
                PlacementTarget = trigger,
                Placement = PlacementMode.Bottom,
                Child = surface,
                AllowsTransparency = true
            };
            OverlaySurfaceMaterial.Apply(popup);
            PopupMotionBehavior.Attach(popup);
            owner = popup;
            open = () => PopupMotionBehavior.Open(popup);
            close = () => PopupMotionBehavior.Close(popup);
            isOpen = () => popup.IsOpen;
            resolveVisual = () => OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
        }

        Window? window = null;
        FrameworkElement? visual = null;
        var offset = above ? PopupOffset : -PopupOffset;
        double[] closedTarget = [0.0, offset, 0.96, 0.96];
        double[] openTarget = [1.0, 0.0, 1.0, 1.0];
        var label = (contextMenu ? "context-menu" : "popup") + (above ? "-above" : "-below");
        double[] Values() =>
        [
            visual!.Opacity,
            Translation(visual)?.Y ?? double.NaN,
            Scale(visual)?.ScaleX ?? double.NaN,
            Scale(visual)?.ScaleY ?? double.NaN
        ];
        bool IsAnimated() =>
            Animated(visual!, UIElement.OpacityProperty) ||
            (Translation(visual!) is TranslateTransform move && Animated(move, TranslateTransform.YProperty)) ||
            (Scale(visual!) is ScaleTransform scale && (Animated(scale, ScaleTransform.ScaleXProperty) ||
                Animated(scale, ScaleTransform.ScaleYProperty)));
        try
        {
            window = ShowFixture(panel, 260, above ? NearWorkAreaBottom(260) : NearWorkAreaTop());
            open();
            visual = resolveVisual();
            Require(visual is not null, label + "：没有可视 Surface。");
            if (!result.Enabled)
            {
                var offOpen = ObserveFrame(result, label + "-off-open-first-frame", visual!, Values, IsAnimated, isOpen);
                Require(
                    isOpen() && Immediate(offOpen.Values, openTarget, offOpen.HasAnimation, 0.000001),
                    label + "：reduced 打开首帧仍有缩放/平移/透明度时钟或未到终态。");
                close();
                var offClose = ObserveFrame(result, label + "-off-close-first-frame", visual!, Values, IsAnimated, isOpen);
                Require(
                    !isOpen() && Immediate(offClose.Values, closedTarget, offClose.HasAnimation, 0.000001),
                    label + "：reduced 关闭首帧仍有缩放时钟或静止值错误。");
                return;
            }

            _ = Trajectory(
                result,
                label + "-opening",
                visual!,
                Values,
                IsAnimated,
                value => isOpen() && Intermediate(closedTarget, value, openTarget),
                isOpen);
            var origin = visual!.RenderTransformOrigin;
            var expectedOrigin = above ? new Point(1, 0) : new Point(0.5, 0);
            Require(
                Near([origin.X, origin.Y], [expectedOrigin.X, expectedOrigin.Y], 0),
                label + "：缩放锚点不是定位完成后的 " + expectedOrigin + "。");
            Require(
                MeasurePlacement(result, label + "-opened", visual, trigger).Side == (above ? 1 : -1),
                label + "：夹具实际方位与锚点断言不一致。");
            if (above)
            {
                WaitFor(
                    result,
                    label + "-final",
                    visual,
                    Values,
                    IsAnimated,
                    value => isOpen() && !IsAnimated() && Near(value, openTarget, 0.000001),
                    isOpen);
                close();
                WaitFor(
                    result,
                    label + "-closed",
                    visual,
                    Values,
                    IsAnimated,
                    value => !isOpen() && !IsAnimated() && Near(value, closedTarget, 0.000001),
                    isOpen);
                return;
            }

            var before = Observe(result, label + "-close-before", Values, IsAnimated, isOpen);
            close();
            var committed = Observe(result, label + "-close-committed", Values, IsAnimated, isOpen);
            var after = ObserveFrame(result, label + "-close-first-frame", visual, Values, IsAnimated, isOpen);
            Require(
                ContinuesFromSnapshot(before, committed, after, closedTarget, 90, 0.002),
                label + "：打开中途关闭时缩放没有从实时值续接。",
                LateFirstFrame(before, after, 90));
            WaitFor(
                result,
                label + "-closing-middle",
                visual,
                Values,
                IsAnimated,
                value => isOpen() && Intermediate(before.Values, value, closedTarget),
                isOpen,
                after);
            before = Observe(result, label + "-reopen-before", Values, IsAnimated, isOpen);
            open();
            committed = Observe(result, label + "-reopen-committed", Values, IsAnimated, isOpen);
            after = ObserveFrame(result, label + "-reopen-first-frame", visual, Values, IsAnimated, isOpen);
            Require(
                ContinuesFromSnapshot(before, committed, after, openTarget, 140, 0.002),
                label + "：退出中途重开时缩放没有从实时值续接。",
                LateFirstFrame(before, after, 140));
            WaitFor(
                result,
                label + "-reopening-middle",
                visual,
                Values,
                IsAnimated,
                value => isOpen() && Intermediate(before.Values, value, openTarget),
                isOpen,
                after);
            WaitFor(
                result,
                label + "-reopen-final",
                visual,
                Values,
                IsAnimated,
                value => isOpen() && !IsAnimated() && Near(value, openTarget, 0.000001),
                isOpen);
        }
        finally
        {
            try
            {
                if (owner is Popup popup)
                {
                    WindowValidationInput.ClosePopupForCleanup(popup);
                }

                if (owner is ContextMenu menu)
                {
                    PopupMotionBehavior.CloseContextMenu(menu, true);
                    PopupMotionBehavior.SetIsContextMenuEnabled(menu, false);
                    menu.IsOpen = false;
                }
            }
            catch (Exception error)
            {
                result.Failures.Add("锚定缩放夹具清理失败：" + error.Message);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    private static void ExercisePopupMotion(MotionScenarioResult result, string category)
    {
        var panel = new StackPanel();
        var trigger = new Button { Content = category, Width = 160, Height = 38 };
        panel.Children.Add(trigger);
        DependencyObject? owner = null;
        FrameworkElement? visual = null;
        FrameworkElement? inputControl = null;
        Window? window = null;
        Action open;
        Action close;
        Func<bool> isOpen;
        // #244：夹具贴工作区顶部，四类弹层都落在触发点下方：进入从 -4 移入，退出收回 -4。
        const double offset = -PopupOffset;
        var closedRest = ClosedRest(offset);
        double[] openRest = [1.0, 0.0];
        var location = NearWorkAreaTop();
        try
        {
            if (category == "calendar")
            {
                var picker = new WpfUiDatePicker
                {
                    SelectedDate = new DateTime(2026, 10, 8),
                    Width = 220
                };
                inputControl = picker;
                panel.Children.Add(picker);
                window = ShowFixture(panel, location: location);
                picker.ApplyTemplate();
                var popup = (Popup)picker.Template.FindName("PART_Popup", picker)!;
                owner = popup;
                visual = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
                open = () => picker.IsDropDownOpen = true;
                close = () => picker.IsDropDownOpen = false;
                isOpen = () => popup.IsOpen;
            }
            else if (category == "combobox")
            {
                var combo = new ComboBox { Width = 220, Items = { "One", "Two" }, SelectedIndex = 0 };
                inputControl = combo;
                panel.Children.Add(combo);
                window = ShowFixture(panel, location: location);
                combo.ApplyTemplate();
                var popup = (Popup)combo.Template.FindName("PART_Popup", combo)!;
                owner = popup;
                visual = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
                open = () => combo.IsDropDownOpen = true;
                close = () => combo.IsDropDownOpen = false;
                isOpen = () => popup.IsOpen;
            }
            else if (category == "tags")
            {
                var tags = new TagSelector();
                inputControl = tags;
                panel.Children.Add(tags);
                window = ShowFixture(panel, location: location);
                var popup = tags.Popup;
                owner = popup;
                visual = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
                open = () => tags.IsPopupOpen = true;
                close = () => tags.IsPopupOpen = false;
                isOpen = () => popup.IsOpen;
            }
            else
            {
                var tooltip = new ToolTip
                {
                    Content = "Production tooltip motion",
                    PlacementTarget = trigger,
                    Placement = PlacementMode.Bottom,
                    Style = (Style)_application.FindResource(typeof(ToolTip))
                };
                inputControl = trigger;
                owner = tooltip;
                visual = tooltip;
                window = ShowFixture(panel, location: location);
                open = () => PopupMotionBehavior.Open(tooltip);
                close = () => PopupMotionBehavior.Close(tooltip);
                isOpen = () => tooltip.IsOpen;
                Require(PopupMotionBehavior.GetIsToolTipEnabled(tooltip), "ToolTip 没有生产动效样式。");
            }

            Require(owner is not null && visual is not null, category + " 没有真实弹层内容。");
            // 定位证据的参照点：放置目标；没有显式目标时用模板父级。
            var sideAnchor = (owner is Popup placed
                ? placed.PlacementTarget ?? placed.TemplatedParent as UIElement
                : ((ToolTip)owner!).PlacementTarget) as FrameworkElement ?? inputControl!;
            result.CapturePopupInput = () =>
            {
                var placementTarget = owner is Popup popupState
                    ? popupState.PlacementTarget
                    : (owner as ToolTip)?.PlacementTarget;
                return new PopupInputObservation
                {
                    PlacementTargetType = placementTarget?.GetType().FullName,
                    TemplatedParentType = (owner as FrameworkElement)?.TemplatedParent?.GetType().FullName,
                    InputControlType = inputControl?.GetType().FullName,
                    IsDropDownOpen = inputControl is ComboBox comboState
                        ? comboState.IsDropDownOpen
                        : inputControl is DatePicker pickerState
                            ? pickerState.IsDropDownOpen
                            : null,
                    MouseCaptureType = Mouse.Captured?.GetType().FullName,
                    MouseCaptureInPopupSource = Mouse.Captured is Visual captured &&
                        PresentationSource.FromVisual(visual!) is PresentationSource popupSource &&
                        ReferenceEquals(PresentationSource.FromVisual(captured), popupSource),
                    StaysOpen = owner is Popup capturedPopup ? capturedPopup.StaysOpen : null
                };
            };
            result.PopupInputBeforeOpen = result.CapturePopupInput();
            if (owner is Popup actualPopup)
            {
                Require(PopupMotionBehavior.IsAttached(actualPopup), category + " 未附加生产动效。");
            }

            double[] Values() => [visual!.Opacity, Translation(visual)?.Y ?? double.NaN];
            bool IsAnimated() =>
                Animated(visual!, UIElement.OpacityProperty) ||
                (Translation(visual!) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            open();
            var initial = Observe(result, category + "-open-immediate", Values, IsAnimated, isOpen);
            if (!result.Enabled)
            {
                Require(
                    isOpen() && Immediate(initial.Values, openRest, IsAnimated(), 0.000001),
                    category + " off 打开不是即时终态。");
                Require(
                    MeasurePlacement(result, category + "-off-opened", visual!, sideAnchor).Side < 0,
                    category + "：夹具贴工作区顶部，弹层应落在触发点下方。");
                close();
                var closed = Observe(result, category + "-close-immediate", Values, IsAnimated, isOpen);
                Require(
                    !isOpen() && Immediate(closed.Values, closedRest, IsAnimated(), 0.000001),
                    category + " off 关闭没有即时停在触发点一侧的静止位。");
                return;
            }

            // 进入只按不透明度取到 10%-90% 的中间帧为止，位移方向交给下面的断言判定。
            var opening = Trajectory(
                result,
                category + "-opening",
                visual!,
                Values,
                IsAnimated,
                value => value[0] >= 0.1 && value[0] <= 0.9,
                isOpen);
            Require(
                MeasurePlacement(result, category + "-opened", visual!, sideAnchor).Side < 0,
                category + "：夹具贴工作区顶部，弹层应落在触发点下方。");
            RequireEntryFromTriggerSide(result, category + "-opening", opening, offset);
            Require(
                Intermediate(closedRest, opening[^1].Values, openRest),
                category + " 打开中途样本不是从触发点一侧进入的 10%-90% 真实中间帧。");
            var before = Observe(result, category + "-close-before", Values, IsAnimated, isOpen);
            close();
            var immediate = Observe(result, category + "-close-committed", Values, IsAnimated, isOpen);
            Require(isOpen(), category + " 有动画关闭未保留当前可见弹层。");
            Require(
                immediate.PopupInput?.IsDropDownOpen != true,
                category + " 退出期间把宿主关闭请求回写成了打开。");
            var after = ObserveFrame(result, category + "-close-first-frame", visual!, Values, IsAnimated, isOpen);
            Require(
                ContinuesFromSnapshot(before, immediate, after, closedRest, 90, 0.002),
                category + " 打开中途关闭未从当前值续接。",
                LateFirstFrame(before, after, 90));
            WaitFor(
                result,
                category + "-closing-middle",
                visual!,
                Values,
                IsAnimated,
                value => Intermediate(before.Values, value, closedRest),
                isOpen,
                after);
            before = Observe(result, category + "-reopen-before", Values, IsAnimated, isOpen);
            open();
            immediate = Observe(result, category + "-reopen-committed", Values, IsAnimated, isOpen);
            after = ObserveFrame(result, category + "-reopen-first-frame", visual!, Values, IsAnimated, isOpen);
            Require(
                ContinuesFromSnapshot(before, immediate, after, openRest, 140, 0.002),
                category + " 退出中途重开未从当前值续接。",
                LateFirstFrame(before, after, 140));
            WaitFor(
                result,
                category + "-reopening-middle",
                visual!,
                Values,
                IsAnimated,
                value => isOpen() && Intermediate(before.Values, value, openRest),
                isOpen,
                after);
            WaitFor(
                result,
                category + "-reopen-final",
                visual!,
                Values,
                IsAnimated,
                value => isOpen() && Near(value, openRest, 0.000001),
                isOpen);
            if (owner is Popup nativePopup && inputControl is DatePicker or ComboBox)
            {
                before = Observe(result, category + "-native-close-before", Values, IsAnimated, isOpen);
                nativePopup.SetCurrentValue(Popup.IsOpenProperty, false);
                immediate = Observe(result, category + "-native-close-committed", Values, IsAnimated, isOpen);
                Require(
                    isOpen() && immediate.PopupInput?.IsDropDownOpen == false,
                    category + " 原生关闭没有分离宿主请求与仍可见的退出表面。");
                after = ObserveFrame(result, category + "-native-close-first-frame", visual!, Values, IsAnimated, isOpen);
                Require(
                    ContinuesFromSnapshot(before, immediate, after, closedRest, 90, 0.002),
                    category + " 原生关闭没有从当前值退出。",
                    LateFirstFrame(before, after, 90));
                WaitFor(
                    result,
                    category + "-native-closing-middle",
                    visual!,
                    Values,
                    IsAnimated,
                    value => Intermediate(before.Values, value, closedRest),
                    isOpen,
                    after);
                before = Observe(result, category + "-native-reopen-before", Values, IsAnimated, isOpen);
                open();
                immediate = Observe(result, category + "-native-reopen-committed", Values, IsAnimated, isOpen);
                after = ObserveFrame(result, category + "-native-reopen-first-frame", visual!, Values, IsAnimated, isOpen);
                Require(
                    ContinuesFromSnapshot(before, immediate, after, openRest, 140, 0.002),
                    category + " 原生退出中途重开没有从当前值续接。",
                    LateFirstFrame(before, after, 140));
                WaitFor(
                    result,
                    category + "-native-reopening-middle",
                    visual!,
                    Values,
                    IsAnimated,
                    value => isOpen() && Intermediate(before.Values, value, openRest),
                    isOpen,
                    after);
                WaitFor(
                    result,
                    category + "-native-reopen-final",
                    visual!,
                    Values,
                    IsAnimated,
                    value => isOpen() && Near(value, openRest, 0.000001),
                    isOpen);
            }

            // Reopen at the real final animation frame, while the native hide
            // is queued. The earlier close must not win over this new request.
            close();
            var completionReopened = false;
            WaitFor(result, category + "-completion-reopen", visual!, Values, IsAnimated, value =>
            {
                if (!isOpen() || IsAnimated() || !Near(value, closedRest, 0.000001))
                {
                    return false;
                }

                open();
                completionReopened = isOpen();
                return completionReopened;
            }, isOpen);
            Require(completionReopened, category + " 退出完成帧的新打开请求没有生效。");
            WaitFor(
                result,
                category + "-completion-reopen-final",
                visual!,
                Values,
                IsAnimated,
                value => isOpen() && Near(value, openRest, 0.000001),
                isOpen);
            result.InputChecks["CompletionReopenSurvivedQueuedClose"] = true;
            close();
            // 退出与进入镜像：从静止的 0 朝触发点一侧单调收回，HWND 拆掉后停在同一侧。
            var exit = Trajectory(
                result,
                category + "-close",
                visual!,
                Values,
                IsAnimated,
                value => !isOpen() && PresentationSource.FromVisual(visual!) is null && !IsAnimated(),
                isOpen);
            RequireExitTowardTriggerSide(category + "-close", exit, offset);
            open();
            WaitFor(
                result,
                category + "-detach-open-final",
                visual!,
                Values,
                IsAnimated,
                value => isOpen() && Near(value, openRest, 0.000001),
                isOpen);
            close();
            WaitFor(result, category + "-detach-at-completion", visual!, Values, IsAnimated, value =>
            {
                if (!isOpen() || IsAnimated() || !Near(value, closedRest, 0.000001))
                {
                    return false;
                }

                var popupSource = PresentationSource.FromVisual(visual!);
                if (owner is ToolTip)
                {
                    PopupMotionBehavior.SetIsToolTipEnabled(owner, false);
                }
                else
                {
                    PopupMotionBehavior.SetIsEnabled(owner!, false);
                }

                Require(!isOpen(), category + " 禁用行为后遗留了透明打开弹层。");
                Require(
                    Mouse.Captured is not Visual captured ||
                    !ReferenceEquals(PresentationSource.FromVisual(captured), popupSource),
                    category + " 禁用行为后仍由透明弹层捕获鼠标。");
                return true;
            }, isOpen);
            WaitFor(
                result,
                category + "-detach-closed",
                visual!,
                Values,
                IsAnimated,
                value => !isOpen() && PresentationSource.FromVisual(visual!) is null,
                isOpen);
            result.InputChecks["CompletionDetachSettledClose"] = true;
        }
        finally
        {
            result.CapturePopupInput = null;
            try
            {
                if (owner is Popup popup)
                {
                    WindowValidationInput.ClosePopupForCleanup(popup);
                }
                else if (owner is ToolTip tooltip)
                {
                    // Cleanup follows the recorded verdict; it is not a close observation.
                    PopupMotionBehavior.SetIsToolTipEnabled(tooltip, false);
                    tooltip.IsOpen = false;
                }
            }
            catch (Exception error)
            {
                result.Failures.Add("夹具清理失败：" + error.Message);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    // #242：键盘路径显式请求即时。打开与关闭各从静止出发一次；开启动画时再打断一次
    // 进行中的打开（打开变体）或退出（关闭变体）。即时请求后的首个真实帧必须已是终态、
    // 没有动画时钟；即时关闭在调用返回时就不再保留退出阶段。
    private static void ExerciseImmediatePopupMotion(MotionScenarioResult result, bool closeVariant)
    {
        var panel = new StackPanel();
        var trigger = new Button { Content = "Immediate popup", Width = 160, Height = 38 };
        panel.Children.Add(trigger);
        var visual = new Border { Width = 180, Height = 90, Background = Brushes.White };
        var popup = new Popup
        {
            PlacementTarget = trigger,
            Child = visual,
            StaysOpen = false,
            AllowsTransparency = true
        };
        Window? window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            PopupMotionBehavior.Attach(popup);
            double[] Values() => [visual.Opacity, Translation(visual)?.Y ?? double.NaN];
            bool IsAnimated() =>
                Animated(visual, UIElement.OpacityProperty) ||
                (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            bool IsOpen() => popup.IsOpen;
            void Open() => PopupMotionBehavior.Open(popup);
            void OpenImmediate() => PopupMotionBehavior.Open(popup, immediate: true);
            void Close() => PopupMotionBehavior.Close(popup);
            void CloseImmediate() => PopupMotionBehavior.Close(popup, immediate: true);
            bool IsClosing() => PopupMotionBehavior.IsClosing(popup);
            double[] openTarget = [1.0, 0.0];
            // #244：夹具贴工作区顶部，弹层在触发点下方，关闭后的静止位在 -4。
            var closedTarget = ClosedRest(-PopupOffset);
            void RequireOpenedFirstFrame(string phase)
            {
                var frame = ObserveFrame(result, phase, visual, Values, IsAnimated, IsOpen);
                Require(
                    IsOpen() && !IsClosing() &&
                    Immediate(frame.Values, openTarget, frame.HasAnimation, 0.000001),
                    phase + "：即时打开后的首帧未到终态或仍保留动画时钟。");
                Require(
                    MeasurePlacement(result, phase, visual, trigger).Side < 0,
                    phase + "：夹具贴工作区顶部，弹层应落在触发点下方。");
            }

            void RequireClosedFirstFrame(string phase)
            {
                var committed = !IsOpen() && !IsClosing();
                var frame = ObserveFrame(result, phase, visual, Values, IsAnimated, IsOpen);
                Require(
                    committed && !IsOpen() &&
                    Immediate(frame.Values, closedTarget, frame.HasAnimation, 0.000001),
                    phase + "：即时关闭保留了退出阶段，或首帧仍可见、仍有动画时钟。");
            }

            if (!closeVariant)
            {
                if (result.Enabled)
                {
                    Open();
                    WaitFor(
                        result,
                        "popup-immediate-open-interrupt-before",
                        visual,
                        Values,
                        IsAnimated,
                        value => Intermediate(closedTarget, value, openTarget),
                        IsOpen);
                    OpenImmediate();
                    RequireOpenedFirstFrame("popup-immediate-open-interrupt-first-frame");
                    Close();
                    WaitFor(
                        result,
                        "popup-immediate-open-rest-before",
                        visual,
                        Values,
                        IsAnimated,
                        value => !IsOpen() && Near(value, closedTarget, 0.000001),
                        IsOpen);
                }

                OpenImmediate();
                RequireOpenedFirstFrame("popup-immediate-open-rest-first-frame");
                return;
            }

            Open();
            WaitFor(
                result,
                "popup-immediate-close-rest-before",
                visual,
                Values,
                IsAnimated,
                value => IsOpen() && !IsAnimated() && Near(value, openTarget, 0.000001),
                IsOpen);
            Require(
                MeasurePlacement(result, "popup-immediate-close-rest-before", visual, trigger).Side < 0,
                "popup-immediate-close：夹具贴工作区顶部，弹层应落在触发点下方。");
            CloseImmediate();
            RequireClosedFirstFrame("popup-immediate-close-rest-first-frame");
            if (!result.Enabled)
            {
                return;
            }

            Open();
            WaitFor(
                result,
                "popup-immediate-close-interrupt-open",
                visual,
                Values,
                IsAnimated,
                value => IsOpen() && !IsAnimated() && Near(value, openTarget, 0.000001),
                IsOpen);
            Close();
            WaitFor(
                result,
                "popup-immediate-close-interrupt-before",
                visual,
                Values,
                IsAnimated,
                value => Intermediate(openTarget, value, closedTarget),
                IsOpen);
            CloseImmediate();
            RequireClosedFirstFrame("popup-immediate-close-interrupt-first-frame");
        }
        finally
        {
            try
            {
                WindowValidationInput.ClosePopupForCleanup(popup);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    // #244：触发点贴工作区底部，下方放不下，由 WPF 自己把弹层与 ToolTip 翻到触发点上方。进入从 +4
    // 移入，退出朝上收回到 +4；关闭动画时直接到终态，静止位同样在上方一侧。
    private static void ExerciseFlippedPopupMotion(MotionScenarioResult result)
    {
        const double height = 260;
        const double offset = PopupOffset;
        var closedRest = ClosedRest(offset);
        double[] openRest = [1.0, 0.0];
        var trigger = new Button
        {
            Content = "Flipped trigger",
            Width = 160,
            Height = 38,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        var panel = new Grid { Children = { trigger } };
        var surface = new Border { Width = 180, Height = 240, Background = Brushes.White };
        var popup = new Popup
        {
            PlacementTarget = trigger,
            Placement = PlacementMode.Bottom,
            Child = surface,
            AllowsTransparency = true
        };
        var tooltip = new ToolTip
        {
            Content = "Flipped production tooltip motion",
            PlacementTarget = trigger,
            Placement = PlacementMode.Bottom,
            Style = (Style)_application.FindResource(typeof(ToolTip))
        };
        Window? window = null;
        try
        {
            window = ShowFixture(panel, height, NearWorkAreaBottom(height));
            PopupMotionBehavior.Attach(popup);
            Require(PopupMotionBehavior.GetIsToolTipEnabled(tooltip), "ToolTip 没有生产动效样式。");
            var cases = new (string Name, FrameworkElement Surface, Action Open, Action Close, Func<bool> IsOpen)[]
            {
                ("flipped-popup", surface, () => PopupMotionBehavior.Open(popup),
                    () => PopupMotionBehavior.Close(popup), () => popup.IsOpen),
                ("flipped-tooltip", tooltip, () => PopupMotionBehavior.Open(tooltip),
                    () => PopupMotionBehavior.Close(tooltip), () => tooltip.IsOpen)
            };
            foreach (var item in cases)
            {
                var visual = item.Surface;
                double[] Values() => [visual.Opacity, Translation(visual)?.Y ?? double.NaN];
                bool IsAnimated() =>
                    Animated(visual, UIElement.OpacityProperty) ||
                    (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
                // 这里验证普通进入，先让上一个 ToolTip 的连开窗口过期。
                Settle(300);
                item.Open();
                var initial = Observe(result, item.Name + "-open-immediate", Values, IsAnimated, item.IsOpen);
                if (!result.Enabled)
                {
                    Require(
                        item.IsOpen() && Immediate(initial.Values, openRest, IsAnimated(), 0.000001),
                        item.Name + " off 打开不是即时终态。");
                }
                else
                {
                    var entry = Trajectory(
                        result,
                        item.Name + "-opening",
                        visual,
                        Values,
                        IsAnimated,
                        value => item.IsOpen() && !IsAnimated() && Near(value, openRest, 0.000001),
                        item.IsOpen);
                    RequireEntryFromTriggerSide(result, item.Name + "-opening", entry, offset);
                    Require(
                        entry.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                        item.Name + "：没有从触发点上方动画进入。");
                }

                var placement = MeasurePlacement(result, item.Name + "-opened", visual, trigger);
                Require(
                    placement.Side > 0 && placement.SurfaceBottom <= placement.TriggerTop + 1,
                    item.Name + "：夹具贴工作区底部，WPF 应把弹层翻到触发点上方。");
                if (result.Enabled)
                {
                    // 翻转定位测的是普通关闭。进入完成后让隔离桌面提交打开的画面，
                    // 避免关闭时同步等待上一段的绘制。中途反转由 ExercisePopupMotion 验证。
                    Settle(250);
                    Require(
                        item.IsOpen() && Immediate(Values(), openRest, IsAnimated(), 0.000001),
                        item.Name + "：关闭前没有保持打开静止位。");
                }

                item.Close();
                if (!result.Enabled)
                {
                    var closed = Observe(result, item.Name + "-close-immediate", Values, IsAnimated, item.IsOpen);
                    Require(
                        !item.IsOpen() && Immediate(closed.Values, closedRest, IsAnimated(), 0.000001),
                        item.Name + " off 关闭没有即时停在触发点上方一侧的静止位。");
                    continue;
                }

                var exit = Trajectory(
                    result,
                    item.Name + "-close",
                    visual,
                    Values,
                    IsAnimated,
                    value => !item.IsOpen() && !IsAnimated(),
                    item.IsOpen);
                RequireExitTowardTriggerSide(item.Name + "-close", exit, offset);
                Require(
                    exit.Any(frame => frame.HasAnimation && Intermediate(openRest, frame.Values, closedRest)),
                    item.Name + "：没有朝触发点上方动画收回。");
            }
        }
        finally
        {
            try
            {
                WindowValidationInput.ClosePopupForCleanup(popup);
                PopupMotionBehavior.SetIsToolTipEnabled(tooltip, false);
                tooltip.IsOpen = false;
            }
            catch (Exception error)
            {
                result.Failures.Add("夹具清理失败：" + error.Message);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    // 140 ms quartic ease-out：每个中间帧按 1-(1-t)^4 反推出的起点应一致，时长或缓动变了就会漂移。
    private static double[] ImpliedBegins(IEnumerable<MotionObservation> frames, double durationMs) =>
        frames.Where(frame => frame.HasAnimation && frame.RenderingTimeMilliseconds is not null &&
                frame.Values[0] > 0.001 && frame.Values[0] < 0.999)
            .Select(frame => frame.RenderingTimeMilliseconds!.Value -
                durationMs * (1 - Math.Pow(1 - frame.Values[0], 0.25)))
            .ToArray();

    // 打开的 ToolTip 从调用后的首帧起每帧都是终态（含 WPF 弹层根，不叠加系统淡入），上一个 ToolTip
    // 在这些帧里都不可见。
    private static void RequireInstantChainFrames(
        MotionScenarioResult result,
        string phase,
        ToolTip opened,
        ToolTip previous,
        Func<ToolTip, double[]> values,
        Func<ToolTip, bool> animated)
    {
        var frames = new List<object>();
        MotionSamplingWindow? sampling = null;
        try
        {
            sampling = SampleRendering(opened, phase, rendered =>
            {
                var index = frames.Count;
                var openedValues = values(opened);
                var openedAnimated = animated(opened);
                var rootAnimated = RootAnimated(opened);
                var openedVisible = VisibleOpacity(opened);
                var previousVisible = VisibleOpacity(previous);
                frames.Add(new
                {
                    RenderingTime = rendered.RenderingTime.TotalMilliseconds,
                    Values = openedValues,
                    Animated = openedAnimated,
                    RootAnimated = rootAnimated,
                    Visible = openedVisible,
                    PreviousOpen = previous.IsOpen,
                    PreviousVisible = previousVisible,
                    OpacityChain = index == 0 ? OpacityChain(opened) : null
                });
                Require(
                    opened.IsOpen && Immediate(openedValues, [1.0, 0.0], openedAnimated, 0.000001),
                    phase + "：第 " + (index + 1) + " 帧不是即时终态。");
                Require(
                    !rootAnimated && Math.Abs(openedVisible - 1) <= 0.000001,
                    phase + "：第 " + (index + 1) + " 帧叠加了系统弹层淡入，实际可见度 " + openedVisible.ToString("R") + "。");
                Require(
                    !previous.IsOpen && previousVisible <= 0.000001,
                    phase + "：第 " + (index + 1) + " 帧两个 ToolTip 同时可见。");
                return frames.Count >= 8;
            });
        }
        finally
        {
            result.InputChecks[phase + "Frames"] = frames.ToArray();
            if (sampling is not null)
            {
                result.SamplingWindows.Add(sampling);
            }
        }

        if (!sampling!.Matched)
        {
            throw Failure(
                phase + "：300 ms 内没有取得 8 个真实帧；renderedFrames=" + sampling.FrameCount + "。",
                SamplingGap(sampling));
        }
    }

    // #244：ToolTip 连开。第一个 ToolTip 保持原有显示延迟与 140 ms 进入；上一个仍在退出时打开的第二个，
    // 以及上一个关闭后不到上一个所有者 BetweenShowDelay 就打开的第三个，首帧即终值，上一个的退出立即结束，
    // 没有一帧同时看到两个。第三个所有者自己的 BetweenShowDelay 为 0：连开只看上一个所有者。最后等
    // BetweenShowDelay 过期，第一个重新按动画进入，连开状态没有卡住。
    // ToolTipService 打开和关闭 ToolTip 都是直接写 IsOpen，夹具照做。
    private static void ExerciseToolTipChain(MotionScenarioResult result)
    {
        const double offset = -PopupOffset;
        var closedRest = ClosedRest(offset);
        double[] openRest = [1.0, 0.0];
        var owners = Enumerable.Range(0, 3).Select(index => new Button
        {
            Content = "Chain " + (char)('A' + index),
            Width = 96,
            Height = 38,
            Margin = new Thickness(0, 0, 12, 0)
        }).ToArray();
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var owner in owners)
        {
            panel.Children.Add(owner);
        }

        var tips = owners.Select(owner => new ToolTip
        {
            Content = "Chained tooltip " + owner.Content,
            PlacementTarget = owner,
            Placement = PlacementMode.Bottom,
            Style = (Style)_application.FindResource(typeof(ToolTip))
        }).ToArray();
        ToolTipService.SetBetweenShowDelay(owners[1], ChainBetweenShowDelayMilliseconds);
        ToolTipService.SetBetweenShowDelay(owners[2], 0);
        var defaultInitialShowDelay = (int)ToolTipService.InitialShowDelayProperty
            .GetMetadata(typeof(Button)).DefaultValue;
        var defaultBetweenShowDelay = (int)ToolTipService.BetweenShowDelayProperty
            .GetMetadata(typeof(Button)).DefaultValue;
        Window? window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            foreach (var tip in tips)
            {
                Require(PopupMotionBehavior.GetIsToolTipEnabled(tip), "ToolTip 没有生产动效样式。");
            }

            double[] ValuesOf(ToolTip tip) => [tip.Opacity, Translation(tip)?.Y ?? double.NaN];
            bool AnimatedOf(ToolTip tip) =>
                Animated(tip, UIElement.OpacityProperty) ||
                (Translation(tip) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            var a = tips[0];
            var b = tips[1];
            var c = tips[2];
            // 先让之前场景里关闭的 ToolTip 都过了任何所有者的 BetweenShowDelay。
            Settle(ChainBetweenShowDelayMilliseconds + 200);
            if (!result.Enabled)
            {
                // 关闭动画时每个 ToolTip 都直接到终态，连开的第二个同样如此，也不叠加系统淡入。
                foreach (var tip in new[] { a, b })
                {
                    var name = tip == a ? "chain-off-first" : "chain-off-second";
                    tip.IsOpen = true;
                    var frame = ObserveFrame(
                        result,
                        name + "-open-first-frame",
                        tip,
                        () => ValuesOf(tip),
                        () => AnimatedOf(tip),
                        () => tip.IsOpen);
                    result.InputChecks[name + "OpacityChain"] = OpacityChain(tip);
                    Require(
                        tip.IsOpen && Immediate(frame.Values, openRest, frame.HasAnimation, 0.000001),
                        name + "：关闭动画时 ToolTip 打开后的首帧不是终态。");
                    Require(
                        !RootAnimated(tip) && Math.Abs(VisibleOpacity(tip) - 1) <= 0.000001,
                        name + "：关闭动画时 ToolTip 仍叠加系统弹层淡入，实际可见度 " +
                        VisibleOpacity(tip).ToString("R") + "。");
                    Require(
                        MeasurePlacement(result, name + "-opened", tip, (FrameworkElement)tip.PlacementTarget).Side < 0,
                        name + "：夹具贴工作区顶部，ToolTip 应落在触发点下方。");
                    tip.IsOpen = false;
                    var closed = Observe(
                        result,
                        name + "-close-immediate",
                        () => ValuesOf(tip),
                        () => AnimatedOf(tip),
                        () => tip.IsOpen);
                    Require(
                        !tip.IsOpen && Immediate(closed.Values, closedRest, closed.HasAnimation, 0.000001),
                        name + "：关闭动画时 ToolTip 关闭没有即时停在触发点一侧的静止位。");
                }

                return;
            }

            // 1. 第一个 ToolTip：140 ms quartic 进入。
            a.IsOpen = true;
            var entry = Trajectory(
                result,
                "chain-first-opening",
                a,
                () => ValuesOf(a),
                () => AnimatedOf(a),
                value => a.IsOpen && Near(value, openRest, 0.000001),
                () => a.IsOpen);
            result.InputChecks["chain-first-openedOpacityChain"] = OpacityChain(a);
            var begins = ImpliedBegins(entry, 140);
            result.InputChecks["chain-first-openingImpliedBegins"] = begins;
            Require(
                begins.Length >= 2 && begins.Max() - begins.Min() <= 1,
                "第一个 ToolTip 没有按原有 140 ms quartic 动画进入。");
            Require(
                MeasurePlacement(result, "chain-first-opened", a, owners[0]).Side < 0,
                "夹具贴工作区顶部，ToolTip 应落在触发点下方。");

            // 2. 第一个退出到中途时打开第二个。
            a.IsOpen = false;
            WaitFor(
                result,
                "chain-first-closing-middle",
                a,
                () => ValuesOf(a),
                () => AnimatedOf(a),
                value => a.IsOpen && value[0] >= 0.1 && value[0] <= 0.9,
                () => a.IsOpen);
            b.IsOpen = true;
            var firstEnded = Observe(
                result,
                "chain-first-after-second-open",
                () => ValuesOf(a),
                () => AnimatedOf(a),
                () => a.IsOpen);
            var secondOpened = Observe(
                result,
                "chain-second-open-committed",
                () => ValuesOf(b),
                () => AnimatedOf(b),
                () => b.IsOpen);
            Require(
                !a.IsOpen && Immediate(firstEnded.Values, closedRest, firstEnded.HasAnimation, 0.000001),
                "上一个 ToolTip 仍在退出时打开第二个，上一个的退出没有立即结束。");
            Require(
                b.IsOpen && Immediate(secondOpened.Values, openRest, secondOpened.HasAnimation, 0.000001),
                "上一个 ToolTip 仍在退出时打开的 ToolTip 没有即时出现。");
            RequireInstantChainFrames(result, "chain-second", b, a, ValuesOf, AnimatedOf);

            // 3. 第二个正常退出结束后，不到第二个所有者的 BetweenShowDelay 就打开第三个；第三个所有者
            //    自己的 BetweenShowDelay 为 0，按它判定就不会连开。
            b.IsOpen = false;
            var secondExit = Trajectory(
                result,
                "chain-second-close",
                b,
                () => ValuesOf(b),
                () => AnimatedOf(b),
                value => !b.IsOpen && !AnimatedOf(b),
                () => b.IsOpen);
            Require(
                secondExit.Any(frame => frame.HasAnimation && frame.Values[0] > 0.001 && frame.Values[0] < 0.999),
                "即时出现的 ToolTip 之后的普通关闭没有按退出动画收回。");
            var secondClosedAt = result.Clock.Elapsed.TotalMilliseconds;
            c.IsOpen = true;
            var thirdOpened = Observe(
                result,
                "chain-third-open-committed",
                () => ValuesOf(c),
                () => AnimatedOf(c),
                () => c.IsOpen);
            result.InputChecks["chain-third-open-after-close-ms"] = thirdOpened.ElapsedMilliseconds - secondClosedAt;
            Require(
                thirdOpened.ElapsedMilliseconds - secondClosedAt < ChainBetweenShowDelayMilliseconds,
                "第三个 ToolTip 没有在 BetweenShowDelay 内打开，夹具无效。");
            Require(
                c.IsOpen && Immediate(thirdOpened.Values, openRest, thirdOpened.HasAnimation, 0.000001),
                "上一个 ToolTip 关闭后不到上一个所有者 BetweenShowDelay 就打开的 ToolTip 没有即时出现" +
                "（新所有者自己的 BetweenShowDelay 为 0）。");
            RequireInstantChainFrames(result, "chain-third", c, b, ValuesOf, AnimatedOf);
            c.IsOpen = false;
            Trajectory(
                result,
                "chain-third-close",
                c,
                () => ValuesOf(c),
                () => AnimatedOf(c),
                value => !c.IsOpen && !AnimatedOf(c),
                () => c.IsOpen);

            // 4. BetweenShowDelay 过期后第一个重新按动画进入，退出镜像收回。
            Settle(ChainBetweenShowDelayMilliseconds + 200);
            a.IsOpen = true;
            var again = Trajectory(
                result,
                "chain-first-reopening",
                a,
                () => ValuesOf(a),
                () => AnimatedOf(a),
                value => a.IsOpen && Near(value, openRest, 0.000001),
                () => a.IsOpen);
            Require(
                again.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "BetweenShowDelay 过期后 ToolTip 没有恢复动画进入，连开状态卡住。");
            RequireEntryFromTriggerSide(result, "chain-first-reopening", again, offset);
            RequireEntryFromTriggerSide(result, "chain-first-opening", entry, offset);
            a.IsOpen = false;
            var exit = Trajectory(
                result,
                "chain-first-close",
                a,
                () => ValuesOf(a),
                () => AnimatedOf(a),
                value => !a.IsOpen && !AnimatedOf(a),
                () => a.IsOpen);
            RequireExitTowardTriggerSide("chain-first-close", exit, offset);
            RequireExitTowardTriggerSide("chain-second-close", secondExit, offset);

            // 原有显示延迟与各所有者的 BetweenShowDelay 都没有被改写。
            result.InputChecks["chain-owner-delays"] = owners.Select(owner => new
            {
                InitialShowDelay = ToolTipService.GetInitialShowDelay(owner),
                BetweenShowDelay = ToolTipService.GetBetweenShowDelay(owner)
            }).ToArray();
            Require(
                owners.All(owner => ToolTipService.GetInitialShowDelay(owner) == defaultInitialShowDelay) &&
                ToolTipService.GetBetweenShowDelay(owners[0]) == defaultBetweenShowDelay &&
                ToolTipService.GetBetweenShowDelay(owners[1]) == ChainBetweenShowDelayMilliseconds &&
                ToolTipService.GetBetweenShowDelay(owners[2]) == 0,
                "ToolTip 连开改写了所有者的原有显示延迟。");
        }
        finally
        {
            try
            {
                foreach (var tip in tips)
                {
                    PopupMotionBehavior.SetIsToolTipEnabled(tip, false);
                    tip.IsOpen = false;
                }
            }
            catch (Exception error)
            {
                result.Failures.Add("夹具清理失败：" + error.Message);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    // #244：连开看上一个 ToolTip 所有者的 BetweenShowDelay，不看新 ToolTip 所有者的。上一个所有者的
    // BetweenShowDelay 为 0：它的退出结束之后不久（远小于新所有者的 BetweenShowDelay）打开的 ToolTip，
    // 即使自己的所有者设了长 BetweenShowDelay，也按动画从触发点一侧进入。关闭动画时所有 ToolTip 都即时
    // 出现，由 tooltip-chain 覆盖，这里只跑开启动画。
    private static void ExerciseToolTipChainExpiredPreviousOwner(MotionScenarioResult result)
    {
        const double offset = -PopupOffset;
        var closedRest = ClosedRest(offset);
        double[] openRest = [1.0, 0.0];
        var owners = new[] { "Short", "Long" }.Select(name => new Button
        {
            Content = name,
            Width = 96,
            Height = 38,
            Margin = new Thickness(0, 0, 12, 0)
        }).ToArray();
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var owner in owners)
        {
            panel.Children.Add(owner);
        }

        var tips = owners.Select(owner => new ToolTip
        {
            Content = "Tooltip " + owner.Content,
            PlacementTarget = owner,
            Placement = PlacementMode.Bottom,
            Style = (Style)_application.FindResource(typeof(ToolTip))
        }).ToArray();
        ToolTipService.SetBetweenShowDelay(owners[0], 0);
        ToolTipService.SetBetweenShowDelay(owners[1], ChainBetweenShowDelayMilliseconds);
        Window? window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            foreach (var tip in tips)
            {
                Require(PopupMotionBehavior.GetIsToolTipEnabled(tip), "ToolTip 没有生产动效样式。");
            }

            double[] ValuesOf(ToolTip tip) => [tip.Opacity, Translation(tip)?.Y ?? double.NaN];
            bool AnimatedOf(ToolTip tip) =>
                Animated(tip, UIElement.OpacityProperty) ||
                (Translation(tip) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            var previous = tips[0];
            var next = tips[1];
            // 先让之前场景里关闭的 ToolTip 都过了任何所有者的 BetweenShowDelay。
            Settle(ChainBetweenShowDelayMilliseconds + 200);

            previous.IsOpen = true;
            Trajectory(
                result,
                "expired-previous-opening",
                previous,
                () => ValuesOf(previous),
                () => AnimatedOf(previous),
                value => previous.IsOpen && !AnimatedOf(previous) && Near(value, openRest, 0.000001),
                () => previous.IsOpen);
            previous.IsOpen = false;
            Trajectory(
                result,
                "expired-previous-close",
                previous,
                () => ValuesOf(previous),
                () => AnimatedOf(previous),
                value => !previous.IsOpen && !AnimatedOf(previous),
                () => previous.IsOpen);
            var previousClosedAt = result.Clock.Elapsed.TotalMilliseconds;

            // 上一个退出结束后约 100 ms 再打开（生产默认 BetweenShowDelay 的量级），仍远小于新所有者的
            // 1000 ms，两种理解照样分得开。退出结束后一帧之内就打开时，新 ToolTip 的进入在头几帧里会读回
            // 静止位再继续，而控制器只启动了一次进入；那与连开判定无关，不在这里测。
            Settle(100);
            next.IsOpen = true;
            var openedAfterClose = result.Clock.Elapsed.TotalMilliseconds - previousClosedAt;
            result.InputChecks["expired-next-open-after-close-ms"] = openedAfterClose;
            var entry = Trajectory(
                result,
                "expired-next-opening",
                next,
                () => ValuesOf(next),
                () => AnimatedOf(next),
                value => next.IsOpen && Near(value, openRest, 0.000001),
                () => next.IsOpen);
            Require(
                openedAfterClose < ChainBetweenShowDelayMilliseconds,
                "新 ToolTip 没有在其所有者的 BetweenShowDelay 内打开，夹具无效。");
            Require(
                entry.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "上一个 ToolTip 所有者的 BetweenShowDelay 为 0，它退出结束之后打开的 ToolTip 却按自己所有者的 " +
                "BetweenShowDelay 即时出现。");
            Require(
                MeasurePlacement(result, "expired-next-opened", next, owners[1]).Side < 0,
                "夹具贴工作区顶部，ToolTip 应落在触发点下方。");
            RequireEntryFromTriggerSide(result, "expired-next-opening", entry, offset);
            next.IsOpen = false;
            var exit = Trajectory(
                result,
                "expired-next-close",
                next,
                () => ValuesOf(next),
                () => AnimatedOf(next),
                value => !next.IsOpen && !AnimatedOf(next),
                () => next.IsOpen);
            RequireExitTowardTriggerSide("expired-next-close", exit, offset);

            // 刚关闭的是长延迟所有者的 ToolTip：等它的 BetweenShowDelay 过期，上一个重新按动画进入，
            // 长延迟同样会过期，连开状态没有卡住。
            Settle(ChainBetweenShowDelayMilliseconds + 200);
            previous.IsOpen = true;
            var reopened = Trajectory(
                result,
                "expired-previous-reopening",
                previous,
                () => ValuesOf(previous),
                () => AnimatedOf(previous),
                value => previous.IsOpen && !AnimatedOf(previous) && Near(value, openRest, 0.000001),
                () => previous.IsOpen);
            Require(
                reopened.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "长延迟所有者的 BetweenShowDelay 过期后 ToolTip 没有恢复动画进入，连开状态卡住。");
            previous.IsOpen = false;
            Trajectory(
                result,
                "expired-previous-reclose",
                previous,
                () => ValuesOf(previous),
                () => AnimatedOf(previous),
                value => !previous.IsOpen && !AnimatedOf(previous),
                () => previous.IsOpen);
            Require(
                ToolTipService.GetBetweenShowDelay(owners[0]) == 0 &&
                ToolTipService.GetBetweenShowDelay(owners[1]) == ChainBetweenShowDelayMilliseconds,
                "ToolTip 连开改写了所有者的原有显示延迟。");
        }
        finally
        {
            try
            {
                foreach (var tip in tips)
                {
                    PopupMotionBehavior.SetIsToolTipEnabled(tip, false);
                    tip.IsOpen = false;
                }
            }
            catch (Exception error)
            {
                result.Failures.Add("夹具清理失败：" + error.Message);
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    private static void DatePickerInterruptedInput(MotionScenarioResult result, bool textTrigger)
    {
        var selected = new DateTime(2026, 10, 12);
        static string DescribeChange(SelectionChangedEventArgs args) =>
            "[" + string.Join(",", args.RemovedItems.Cast<DateTime>().Select(date => date.ToString("yyyy-MM-dd"))) +
            "] -> [" + string.Join(",", args.AddedItems.Cast<DateTime>().Select(date => date.ToString("yyyy-MM-dd"))) + "]";
        var expectedRollback = "[" + selected.AddDays(1).ToString("yyyy-MM-dd") + "] -> [" + selected.ToString("yyyy-MM-dd") + "]";
        // Native DatePicker coercion synchronously feeds Calendar's selection
        // back into the picker. Match that notification sequence rather than
        // requiring fewer events than the unmodified framework emits.
        var nativePicker = new DatePicker { SelectedDate = selected.AddDays(1) };
        var nativeDateEvents = new List<string>();
        nativePicker.SelectedDateChanged += (_, args) => nativeDateEvents.Add(DescribeChange(args));
        nativePicker.SetCurrentValue(DatePicker.SelectedDateProperty, selected);
        Require(
            nativeDateEvents.Count > 0 && nativeDateEvents.All(change => change == expectedRollback),
            "原生 DatePicker 日期回写对照未产生预期通知。");
        result.InputChecks["NativePickerRollbackDateEvents"] = nativeDateEvents.ToArray();
        var picker = new WpfUiDatePicker
        {
            SelectedDate = new DateTime(2026, 10, 8),
            Width = 220
        };
        var outside = new TextBox
        {
            Name = "OutsideInput",
            Text = "External focus fixture",
            Margin = new Thickness(0, 330, 0, 0)
        };
        var panel = new StackPanel { Children = { picker, outside } };
        Window? window = null;
        Popup? popup = null;
        WindowValidationInput.PickerPointerState? pointerState = null;
        // #244：夹具贴工作区顶部，日历在触发点下方，关闭后的静止位在 -4。
        var closedRest = ClosedRest(-PopupOffset);
        try
        {
            window = ShowFixture(panel, 500, NearWorkAreaTop());
            window.Activate();
            picker.ApplyTemplate();
            popup = (Popup)picker.Template.FindName("PART_Popup", picker)!;
            var calendar = (Calendar)popup.Child;
            var motionSurface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
            var trigger = (Control)picker.Template.FindName(textTrigger ? "PART_TextToggle" : "PART_Button", picker)!;
            int openedCount = 0;
            int closedCount = 0;
            popup.Opened += (_, _) => openedCount++;
            popup.Closed += (_, _) => closedCount++;
            pointerState = new WindowValidationInput.PickerPointerState();
            var pointerActions = new List<object>();
            result.InputChecks["PointerActions"] = pointerActions;
            void Click(Control target, bool advanceDispatcher = true)
            {
                var pressed = WindowValidationInput.RaisePickerPointer(target, UIElement.PreviewMouseLeftButtonDownEvent);
                if (advanceDispatcher)
                {
                    Pump();
                }

                var focusedOnPress = target.IsKeyboardFocusWithin;
                var released = WindowValidationInput.RaisePickerPointer(target, UIElement.PreviewMouseLeftButtonUpEvent);
                if (advanceDispatcher)
                {
                    Pump();
                }

                pointerActions.Add(new
                {
                    Target = target.Name,
                    Type = target.GetType().FullName,
                    Visible = target.IsVisible,
                    Enabled = target.IsEnabled,
                    PressHandled = pressed,
                    ReleaseHandled = released,
                    FocusedOnPress = focusedOnPress,
                    FocusedAfterRelease = target.IsKeyboardFocusWithin
                });
                if (target is TextBox)
                {
                    Require(focusedOnPress && target.IsKeyboardFocusWithin, "隔离 pointer 未把焦点交给外部输入框。");
                }
                else
                {
                    Require(released, "隔离 pointer release 未被触发器处理：" + target.Name);
                }
            }

            double[] Values() => [motionSurface.Opacity, Translation(motionSurface)?.Y ?? double.NaN];
            bool IsAnimated() => Animated(motionSurface, UIElement.OpacityProperty);
            bool IsOpen() => popup.IsOpen;
            bool PopupCapture() =>
                Mouse.Captured is Visual captured &&
                PresentationSource.FromVisual(calendar) is PresentationSource popupSource &&
                ReferenceEquals(PresentationSource.FromVisual(captured), popupSource);

            // The hidden desktop has no physical cursor over the popup HWND.
            // Activate that input source, then let WPF's StaysOpen callback
            // acquire its own PopupRoot capture. Never substitute child capture.
            void ActivatePopupCapture(string phase)
            {
                var popupSource = PresentationSource.FromVisual(calendar) as HwndSource;
                Require(popupSource?.RootVisual is Visual, "日历没有可激活的真实 Popup HWND。");
                var selectedBeforeActivation = picker.SelectedDate;
                var openEventsBeforeActivation = openedCount;
                var closeEventsBeforeActivation = closedCount;
                result.InputChecks[phase + "CaptureBeforeSourceActivation"] = Mouse.Captured?.GetType().FullName ?? "none";
                Require(!popup.StaysOpen, "日历捕获前提要求原生外点关闭。");
                popup.SetCurrentValue(Popup.StaysOpenProperty, true);
                try
                {
                    WindowValidationInput.PickerNativeInput.SetCapture(popupSource!.Handle);
                    Require(
                        WindowValidationInput.PickerNativeInput.GetCapture() == popupSource.Handle,
                        "隔离日历 HWND 未能激活输入源。");
                    var point = calendar.TransformToAncestor((Visual)popupSource.RootVisual).Transform(
                        new Point(calendar.ActualWidth / 2, 1));
                    point = popupSource.CompositionTarget.TransformToDevice.Transform(point);
                    var coordinates = new IntPtr(((int)point.Y << 16) | ((int)point.X & 0xffff));
                    WindowValidationInput.PickerNativeInput.SendMessage(
                        popupSource.Handle,
                        0x0200,
                        IntPtr.Zero,
                        coordinates);
                }
                finally
                {
                    popup.SetCurrentValue(Popup.StaysOpenProperty, false);
                }

                Pump();
                var keptState = picker.IsDropDownOpen && popup.IsOpen &&
                    picker.SelectedDate == selectedBeforeActivation && openedCount == openEventsBeforeActivation &&
                    closedCount == closeEventsBeforeActivation;
                result.InputChecks[phase + "SourceActivationKeptPickerState"] = keptState;
                Require(keptState, "隔离输入源激活意外改变了日期或弹层开关。");
                var established = PopupCapture();
                result.InputChecks[phase + "PopupCaptureEstablished"] = established;
                Require(established, "隔离输入源激活后未建立原生 PopupRoot 捕获。");
            }

            Click(outside);
            Click(trigger);
            Require(picker.IsDropDownOpen && popup.IsOpen, "真实触发器 pointer 没有打开日历。");
            WaitFor(
                result,
                "pointer-open-final",
                motionSurface,
                Values,
                IsAnimated,
                value => IsOpen() && Near(value, [1.0, 0.0], 0.000001),
                IsOpen);
            Require(
                MeasurePlacement(result, "pointer-open-final", calendar, picker).Side < 0,
                "夹具贴工作区顶部，日历应落在触发点下方。");
            ActivatePopupCapture("Initial");
            result.InputChecks["CaptureBeforeEscape"] = Mouse.Captured?.GetType().FullName ?? "none";
            result.InputChecks["PopupCapturedBeforeEscape"] = PopupCapture();
            Require(PopupCapture(), "日历打开后未建立捕获，不能据此验证退出时释放捕获。");
            var handled = WindowValidationInput.RaisePreviewKey(calendar, Key.Escape, ModifierKeys.None);
            var closeStart = Observe(result, "pointer-escape-committed", Values, IsAnimated, IsOpen);
            result.InputChecks["EscapeHandled"] = handled;
            result.InputChecks["LogicalClosedWhileVisible"] = !picker.IsDropDownOpen && popup.IsOpen;
            result.InputChecks["CaptureDuringExit"] = Mouse.Captured?.GetType().FullName ?? "none";
            result.InputChecks["PopupCapturedDuringExit"] = PopupCapture();
            Require(handled && !picker.IsDropDownOpen && popup.IsOpen, "Esc 未启动逻辑关闭与可见退出。");
            Require(!PopupCapture(), "退出中的日历仍抓捕鼠标，下一次宿主点击不可达。");
            WaitFor(
                result,
                "pointer-escape-middle",
                motionSurface,
                Values,
                IsAnimated,
                value => Intermediate(closeStart.Values, value, closedRest),
                IsOpen);
            Require(
                popup.IsOpen && PopupMotionBehavior.IsClosing(popup),
                "重开注入前日历已完成退出，未覆盖中途重开。");
            var openedBeforeReopen = openedCount;
            var closedBeforeReopen = closedCount;
            Click(trigger, advanceDispatcher: false);
            result.InputChecks["PointerReopenedDuringExit"] = picker.IsDropDownOpen && popup.IsOpen;
            result.InputChecks["EscapeReopenRetainedSurface"] =
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen;
            Require(picker.IsDropDownOpen && popup.IsOpen, "退出期间真实触发器 pointer 没有重新打开日历。");
            Require(
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "Esc 后的重开已重建弹层，未覆盖同一表面的中途反向。");
            result.InputChecks["DismissPolicyRestoredAfterReopen"] = !popup.StaysOpen;
            Require(!popup.StaysOpen, "重开日历后未恢复原生外点关闭策略。");
            WaitFor(
                result,
                "pointer-reopen-final",
                motionSurface,
                Values,
                IsAnimated,
                value => IsOpen() && Near(value, [1.0, 0.0], 0.000001),
                IsOpen);
            Require(
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "重开的后续真实帧出现了延迟弹层重建。");
            ActivatePopupCapture("Outside");
            Click(outside);
            var outsideFocused = outside.IsKeyboardFocusWithin;
            result.InputChecks["OutsideFocusedBeforeClose"] = outsideFocused;
            WaitFor(
                result,
                "pointer-outside-close-final",
                motionSurface,
                Values,
                IsAnimated,
                value => !IsOpen() && Near(value, closedRest, 0.000001),
                IsOpen);
            Pump();
            result.InputChecks["OutsideFocusPreserved"] = outside.IsKeyboardFocusWithin;
            Require(
                outsideFocused && outside.IsKeyboardFocusWithin,
                "Esc 被重开打断后，旧关闭标记夺走了外部输入框的焦点。");

            Click(trigger);
            WaitFor(
                result,
                "selection-open-final",
                motionSurface,
                Values,
                IsAnimated,
                value => IsOpen() && Near(value, [1.0, 0.0], 0.000001),
                IsOpen);
            calendar.SelectedDate = selected;
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            Require(
                picker.SelectedDate == selected && !picker.IsDropDownOpen && popup.IsOpen,
                "日期选择与原生关闭没有保留新日期及退出表面。");
            Require(PopupMotionBehavior.IsClosing(popup), "日期选择后的重开注入前已完成退出。");
            openedBeforeReopen = openedCount;
            closedBeforeReopen = closedCount;
            Click(trigger, advanceDispatcher: false);
            Require(picker.IsDropDownOpen, "选择日期后的退出没有被真实触发器重新打开。");
            result.InputChecks["SelectionReopenRetainedSurface"] =
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen;
            Require(
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "选择日期后的重开已重建弹层，未覆盖同一表面的中途反向。");
            WaitFor(
                result,
                "selection-reopen-final",
                motionSurface,
                Values,
                IsAnimated,
                value => IsOpen() && Near(value, [1.0, 0.0], 0.000001),
                IsOpen);
            Require(
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "日期选择后重开的后续真实帧出现了延迟弹层重建。");
            ActivatePopupCapture("Selection");
            CalendarDayButton? FindSelectedDay(DependencyObject root)
            {
                if (root is CalendarDayButton candidate && candidate.DataContext is DateTime date && date.Date == selected)
                {
                    return candidate;
                }

                for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                {
                    var found = FindSelectedDay(VisualTreeHelper.GetChild(root, index));
                    if (found is not null)
                    {
                        return found;
                    }
                }

                return null;
            }

            var selectedDay = FindSelectedDay(calendar);
            Require(selectedDay is not null && selectedDay.IsVisible, "日历缺少已选日期的真实单元格。");
            Keyboard.Focus(selectedDay!);
            Pump();
            Require(
                ReferenceEquals(Keyboard.FocusedElement, selectedDay) && selectedDay!.IsKeyboardFocused,
                "Esc 前焦点未进入真实日期单元格。");
            WindowValidationInput.RaiseKey(selectedDay, Key.Right, ModifierKeys.None);
            Pump();
            var previewDate = selected.AddDays(1);
            var escapeTarget = Keyboard.FocusedElement as CalendarDayButton;
            Require(
                picker.SelectedDate == previewDate && escapeTarget?.DataContext is DateTime focusedDate &&
                focusedDate.Date == previewDate,
                "真实方向键没有进入本轮待取消的日期预选。");
            result.InputChecks["KeyboardPreviewDate"] = picker.SelectedDate?.ToString("yyyy-MM-dd");
            var pickerDateEvents = new List<string>();
            var calendarDateEvents = new List<string>();
            picker.SelectedDateChanged += (_, args) => pickerDateEvents.Add(DescribeChange(args));
            calendar.SelectedDatesChanged += (_, args) => calendarDateEvents.Add(DescribeChange(args));
            result.InputChecks["FinalEscapeTarget"] = Keyboard.FocusedElement?.GetType().FullName;
            Require(
                WindowValidationInput.RaisePreviewKey(escapeTarget!, Key.Escape, ModifierKeys.None),
                "重新打开后 Esc 没有被生产控件处理。");
            WaitFor(
                result,
                "selection-escape-final",
                motionSurface,
                Values,
                IsAnimated,
                value => !IsOpen() && Near(value, closedRest, 0.000001),
                IsOpen);
            result.InputChecks["SelectedDateAfterReopenEscape"] = picker.SelectedDate?.ToString("yyyy-MM-dd");
            Require(picker.SelectedDate == selected, "重新打开后的 Esc 回滚到了上一轮打开前的日期。");
            picker.CoerceValue(DatePicker.SelectedDateProperty);
            var survivesRecoercion = picker.SelectedDate == selected;
            result.InputChecks["SelectionSurvivesRecoercion"] = survivesRecoercion;
            Require(survivesRecoercion, "再次 coercion 暴露了潜伏的旧日期基值。");
            result.InputChecks["PickerEscapeDateEvents"] = pickerDateEvents.ToArray();
            result.InputChecks["CalendarEscapeDateEvents"] = calendarDateEvents.ToArray();
            Require(
                pickerDateEvents.SequenceEqual(nativeDateEvents) &&
                calendarDateEvents.SequenceEqual([expectedRollback]),
                "Esc 日期通知泄露了旧日期或偏离原生回写序列。");
            picker.SelectedDate = selected.AddDays(2);
            var laterAccepted = picker.SelectedDate == selected.AddDays(2);
            result.InputChecks["LaterSelectionAccepted"] = laterAccepted;
            Require(laterAccepted, "Esc 路由结束后仍阻止正常日期修改。");
            result.InputChecks["DismissPolicyRestoredAfterClose"] = !popup.StaysOpen;
            Require(!popup.StaysOpen, "日历完成退出后未恢复外点关闭策略。");
        }
        finally
        {
            try
            {
                if (popup is not null)
                {
                    WindowValidationInput.ClosePopupForCleanup(popup);
                }
            }
            catch (Exception error)
            {
                result.Failures.Add("夹具清理失败：" + error.Message);
            }
            finally
            {
                pointerState?.Dispose();
                window?.Close();
                Pump();
            }
        }
    }

    private static void PillIndicator(MotionScenarioResult result, bool immediateMove = false)
    {
        var root = new Grid { Width = 240, Height = 44 };
        var targets = new Canvas();
        static ToggleButton Target(double width, double x)
        {
            var surface = new FrameworkElementFactory(typeof(Border), "Surface");
            surface.SetValue(Border.MarginProperty, new Thickness(3));
            surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(19));
            var control = new ToggleButton
            {
                Width = width,
                Height = 44,
                Template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = surface }
            };
            Canvas.SetLeft(control, x);
            return control;
        }

        var left = Target(112, 0);
        var right = Target(95, 114);
        targets.Children.Add(left);
        targets.Children.Add(right);
        var layer = new Canvas();
        var indicator = new Border { Width = 1, Height = 38, CornerRadius = new CornerRadius(19) };
        layer.Children.Add(indicator);
        root.Children.Add(targets);
        root.Children.Add(layer);
        var controller = new SegmentIndicator(root, layer, indicator);
        Window? window = null;
        try
        {
            window = ShowFixture(root);
            left.ApplyTemplate();
            right.ApplyTemplate();
            // Surface 的 0.97 按压只影响按钮内容；底板仍须按未缩放的布局矩形取样。
            foreach (var segment in new[] { left, right })
            {
                ((Border)segment.Template.FindName("Surface", segment)!).RenderTransform =
                    new ScaleTransform(0.97, 0.97);
            }

            root.UpdateLayout();
            double[] TargetValues(ToggleButton segment)
            {
                var bounds = segment.TransformToAncestor(root).TransformBounds(new Rect(segment.RenderSize));
                return [bounds.Left + 3, bounds.Width - 6, bounds.Top + 3, bounds.Height - 6];
            }

            var leftTarget = TargetValues(left);
            var rightTarget = TargetValues(right);
            double[] Values()
            {
                Require(
                    indicator.RenderTransform is TranslateTransform,
                    "滑动胶囊仍在使用 TransformGroup/ScaleTransform。");
                Require(
                    indicator.Height == 38 && indicator.CornerRadius == new CornerRadius(19),
                    "滑动胶囊帧几何不再保持 38 DIP 高与 19 DIP 全圆角。");
                Require(
                    Math.Abs(left.ActualWidth - 112) <= 0.75 && left.ActualHeight == 44 &&
                    Math.Abs(right.ActualWidth - 95) <= 0.75 && right.ActualHeight == 44 &&
                    Canvas.GetLeft(right) == 114,
                    "滑动胶囊重排了同级页签。left=" + left.ActualWidth.ToString("R") + "x" +
                    left.ActualHeight.ToString("R") + ", right=" + right.ActualWidth.ToString("R") +
                    "x" + right.ActualHeight.ToString("R") + ", rightX=" + Canvas.GetLeft(right).ToString("R"));
                var bounds = controller.CurrentVisualBounds;
                return [bounds.X, bounds.Width, bounds.Y, bounds.Height];
            }

            bool IsAnimated() =>
                Animated(indicator, FrameworkElement.WidthProperty) ||
                Translation(indicator)?.HasAnimatedProperties == true;

            // 第一次可用几何不得从 1 DIP/原点播放入场动画。
            controller.MoveTo(left);
            var initial = ObserveFrame(result, "pill-initial-first-frame", indicator, Values, IsAnimated);
            Require(
                Immediate(initial.Values, leftTarget, initial.HasAnimation, 0.00001),
                "滑动胶囊首次显示未在首帧即时对齐。");

            if (immediateMove)
            {
                var destination = right;
                var expected = rightTarget;
                if (result.Enabled)
                {
                    controller.MoveTo(right);
                    WaitFor(
                        result,
                        "pill-immediate-before",
                        indicator,
                        Values,
                        IsAnimated,
                        value => Intermediate(leftTarget, value, rightTarget));
                    destination = left;
                    expected = leftTarget;
                }

                controller.MoveTo(destination, immediate: true);
                var immediate = ObserveFrame(result, "pill-immediate-first-frame", indicator, Values, IsAnimated);
                Require(
                    Immediate(immediate.Values, expected, immediate.HasAnimation, 0.00001),
                    "滑动胶囊即时调用的首帧仍有 Width/Translate 动画时钟或几何偏差。");
                _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
                var afterCommit = Observe(result, "pill-immediate-after-commit", Values, IsAnimated);
                Require(
                    Immediate(afterCommit.Values, expected, afterCommit.HasAnimation, 0.00001) &&
                    controller.IsAlignedTo(destination, 0.0),
                    "滑动胶囊即时路径在 Loaded 复核后重新启动或偏离。");
                return;
            }

            controller.MoveTo(right);
            if (!result.Enabled)
            {
                var reducedFirstFrame = ObserveFrame(
                    result,
                    "pill-reduced-pointer-first-frame",
                    indicator,
                    Values,
                    IsAnimated);
                Require(
                    Immediate(reducedFirstFrame.Values, rightTarget, reducedFirstFrame.HasAnimation, 0.00001),
                    "减弱动画下指针切换的首个 Rendering 帧未同时即时完成 Width 与 Translate。");
                _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
                var reducedAfterCommit = Observe(result, "pill-reduced-after-commit", Values, IsAnimated);
                Require(
                    Immediate(reducedAfterCommit.Values, rightTarget, reducedAfterCommit.HasAnimation, 0.00001) &&
                    controller.IsAlignedTo(right, 0.0),
                    "减弱动画下指针切换在 Loaded 复核后重新启动或偏离。");
                return;
            }

            _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
            _ = Observe(result, "pill-right-committed", Values, IsAnimated);
            WaitFor(
                result,
                "pill-middle",
                indicator,
                Values,
                IsAnimated,
                value => Intermediate(leftTarget, value, rightTarget));
            var before = Observe(result, "pill-reverse-before", Values, IsAnimated);
            controller.MoveTo(left);
            _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
            var reverseCommitted = Observe(result, "pill-reverse-committed", Values, IsAnimated);
            var after = ObserveFrame(result, "pill-reverse-first-frame", indicator, Values, IsAnimated);
            Require(
                ContinuesFromSnapshot(before, reverseCommitted, after, leftTarget, 160, 0.02),
                "滑动胶囊中途反向没有从当前 X/Width 快照折返。",
                LateFirstFrame(before, after, 160));
            WaitFor(
                result,
                "pill-reverse-middle",
                indicator,
                Values,
                IsAnimated,
                value => Intermediate(before.Values, value, leftTarget),
                firstFrame: after);
            controller.MoveTo(right);
            WaitFor(
                result,
                "pill-last-target",
                indicator,
                Values,
                IsAnimated,
                value => Near(value, rightTarget, 0.00001));
            Require(
                controller.IsAlignedTo(right, 0.01),
                "滑动胶囊终态没有在 0.01 DIP 内重合右侧 Surface。");
        }
        finally
        {
            window?.Close();
            Pump();
        }
    }

    // Proves the stall gate on the production popup exit clock: blocking the
    // dispatcher at the first frame for longer than the whole 90 ms transition
    // leaves the 10%-90% band unobservable and must count as starved. It runs
    // once: in CI the block also starved the next attempt, so the rerun path
    // is proven by a synthetic control instead.
    private static void InjectedStall(MotionScenarioResult result)
    {
        var trigger = new Button { Content = "Stall fixture", Width = 160, Height = 38 };
        var panel = new StackPanel { Children = { trigger } };
        var surface = new Border { Width = 160, Height = 60, Background = Brushes.White };
        var popup = new Popup { PlacementTarget = trigger, Child = surface };
        Window? window = null;
        try
        {
            PopupMotionBehavior.SetIsEnabled(popup, true);
            window = ShowFixture(panel, location: NearWorkAreaTop());
            double[] Values() => [surface.Opacity, Translation(surface)?.Y ?? double.NaN];
            bool IsAnimated() =>
                Animated(surface, UIElement.OpacityProperty) ||
                (Translation(surface) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            bool IsOpen() => popup.IsOpen;
            PopupMotionBehavior.Open(popup);
            WaitFor(
                result,
                "injected-stall-popup-open-final",
                surface,
                Values,
                IsAnimated,
                value => IsOpen() && Near(value, [1.0, 0.0], 0.000001),
                IsOpen);
            var before = Observe(result, "injected-stall-popup-exit-before", Values, IsAnimated, IsOpen);
            PopupMotionBehavior.Close(popup);
            Observe(result, "injected-stall-popup-exit-committed", Values, IsAnimated, IsOpen);
            var frames = 0;
            WaitFor(result, "injected-stall-popup-exit-middle", surface, Values, IsAnimated, value =>
            {
                if (frames++ == 0)
                {
                    Thread.Sleep(InjectedStallMilliseconds);
                    return false;
                }

                return Intermediate(before.Values, value, ClosedRest(-PopupOffset));
            }, IsOpen);
        }
        finally
        {
            try
            {
                PopupMotionBehavior.SetIsEnabled(popup, false);
                popup.IsOpen = false;
            }
            finally
            {
                window?.Close();
                Pump();
            }
        }
    }

    private static MotionSamplingWindow SyntheticWindow(
        IEnumerable<int> ticks,
        Func<int, double> entered,
        Func<int, double> rendering)
    {
        var sampling = new MotionSamplingWindow { Phase = "synthetic", ElapsedMilliseconds = 300.4 };
        foreach (var tick in ticks)
        {
            sampling.CallbackTimes.Add(new MotionFrameTiming
            {
                EnteredMilliseconds = entered(tick),
                CompletedMilliseconds = entered(tick),
                RenderingTimeMilliseconds = rendering(tick)
            });
        }

        return sampling;
    }

    internal static MotionContractReport Run(App application, ApplicationTheme theme, Func<bool> applicationExitObserved)
    {
        _application = application;
        _theme = theme;
        Require(ReferenceEquals(Application.Current, _application), "验证 Application 被替换。");
        Require(ProductionServicesAbsent(_application), "资源夹具意外启动了生产服务。");

        var systemBefore = SystemParameters.ClientAreaAnimation;
        var results = new List<MotionScenarioResult>();
        var stallRetriesLeft = MaxStallRetriesPerRun;
        foreach (var enabled in new[] { false, true })
        {
            results.Add(RunCaseWithStallRetry("height-reveal", enabled, HeightReveal, ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("workspace-entry", enabled, WorkspaceEntry, ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("checkbox-tick", enabled, CheckboxTick, ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("popup-anchored-scale-below", enabled,
                result => AnchoredPopupScale(result, above: false, contextMenu: false), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("popup-anchored-scale-above", enabled,
                result => AnchoredPopupScale(result, above: true, contextMenu: false), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("context-menu-anchored-scale", enabled,
                result => AnchoredPopupScale(result, above: false, contextMenu: true), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("button-hover-press", enabled, Buttons, ref stallRetriesLeft));
            foreach (var category in new[] { "calendar", "combobox", "tags", "tooltip" })
            {
                results.Add(RunCaseWithStallRetry("popup-" + category, enabled,
                    result => ExercisePopupMotion(result, category), ref stallRetriesLeft));
            }

            results.Add(RunCaseWithStallRetry("popup-flipped", enabled, ExerciseFlippedPopupMotion,
                ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("tooltip-chain", enabled, ExerciseToolTipChain,
                ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("popup-immediate-open", enabled,
                result => ExerciseImmediatePopupMotion(result, closeVariant: false), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("popup-immediate-close", enabled,
                result => ExerciseImmediatePopupMotion(result, closeVariant: true), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("segment-pill", enabled,
                result => PillIndicator(result), ref stallRetriesLeft));
            results.Add(RunCaseWithStallRetry("segment-pill-immediate", enabled,
                result => PillIndicator(result, immediateMove: true), ref stallRetriesLeft));
        }

        results.Add(RunCaseWithStallRetry("tooltip-chain-expired-previous-owner", true,
            ExerciseToolTipChainExpiredPreviousOwner, ref stallRetriesLeft));
        results.Add(RunCaseWithStallRetry("datepicker-text-interrupted-input", true,
            result => DatePickerInterruptedInput(result, textTrigger: true), ref stallRetriesLeft));
        results.Add(RunCaseWithStallRetry("datepicker-arrow-interrupted-input", true,
            result => DatePickerInterruptedInput(result, textTrigger: false), ref stallRetriesLeft));
        results.Add(RunCase("override-restoration-after-exception", false,
            _ => throw new ExpectedFixtureException(), expectedException: true));

        var injection = RunCase("stall-retry-injection", true, InjectedStall);
        var injectedStallDetected = StarvedOnly(injection) &&
            injection.Stall?.Kind == "sampling-gap" &&
            injection.Stall.GapMilliseconds >= 90;
        var syntheticStall = new MotionStallEvidence { Kind = "synthetic", Phase = "synthetic" };
        static MotionScenarioResult FailedSynthetic(MotionStallEvidence? stall, int failureCount)
        {
            var result = new MotionScenarioResult { Scenario = "synthetic", Stall = stall };
            for (var index = 0; index < failureCount; index++)
            {
                result.Failures.Add("synthetic");
            }

            return result;
        }

        var recoveryAttempts = 0;
        var recoveryBudget = MaxStallRetriesPerRun;
        var recovered = RunCaseWithStallRetry("stall-retry-recovery", true, _ =>
        {
            if (++recoveryAttempts == 1)
            {
                throw Failure("synthetic starved sample", syntheticStall);
            }
        }, ref recoveryBudget);
        var perScenarioBudget = MaxStallRetriesPerRun;
        var perScenarioCapped = RunCaseWithStallRetry("stall-retry-scenario-cap", true,
            _ => throw Failure("synthetic starved sample", syntheticStall), ref perScenarioBudget);
        var perRunBudget = 1;
        var perRunCapped = RunCaseWithStallRetry("stall-retry-run-cap", true,
            _ => throw Failure("synthetic starved sample", syntheticStall), ref perRunBudget);

        var stallControls = new Dictionary<string, bool>
        {
            // CI 38334714613 calendar-opening-middle: a stale first frame clock
            // (+50 ms) with regular callbacks still observed the band.
            ["stale-first-frame-clock-not-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Range(0, 19).Where(tick => tick != 9),
                tick => tick == 0 ? 0.4 : 4 + 15.625 * tick,
                tick => tick == 0 ? 9956.7 : 9991.2 + 15.625 * tick)) is null,
            // CI 44927405880 calendar-closing-middle: second frame itself arrived
            // 28.09 ms late alongside a +44.0 ms RenderingTime jump, starving the band.
            ["second-frame-delayed-clock-jump-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Range(0, 18),
                tick => tick == 0 ? 0.10 : 28.19 + 15.625 * (tick - 1),
                tick => tick == 0 ? 8020.26 : 8064.26 + 15.625 * (tick - 1)))?.Kind == "sampling-gap",
            // CI 46791557391-1 / 46806630359: out-of-band QPC callback trailing a
            // 15.625 ms VBlank-predicted tick (7500.4995 -> 7497.6867 -> 7516.1245)
            // must not be sampled as a forward frame or distort frame-gap accounting.
            ["non-advancing-frame-clock-skipped"] =
                AdvancesRenderingClock(null, 7500.4995) &&
                !AdvancesRenderingClock(7500.4995, 7500.4995) &&
                !AdvancesRenderingClock(7500.4995, 7497.6867) &&
                AdvancesRenderingClock(7500.4995, 7516.1245) &&
                SamplingGap(SyntheticWindow(
                    Enumerable.Range(0, 20),
                    tick => tick == 4 ? 62.4107 : 0.25 + 15.6 * tick,
                    tick => tick == 4 ? 7497.6867 : 7453.6245 + 15.625 * (tick > 4 ? tick - 1 : tick))) is null,
            // CI 38281951585 90 ms transition: no callback for 50.9 ms after the first one.
            ["callback-gap-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Range(0, 17),
                tick => tick == 0 ? 0.12 : 51.05 + 15.625 * (tick - 1),
                tick => tick == 0 ? 20607.95 : 20654.82 + 15.625 * (tick - 1)))?.Kind == "sampling-gap",
            ["frame-clock-jump-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Range(0, 19),
                tick => 0.3 + 15.625 * tick,
                tick => 5000 + 15.625 * tick + (tick >= 6 ? 31.25 : 0))) is not null,
            ["no-frame-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Empty<int>(),
                _ => 0,
                _ => 0)) is not null,
            // CI 38340245943 attempt 2 hover: first reversed frame 143.8 ms later.
            ["late-first-frame-stall"] = LateFirstFrame(
                new MotionObservation { ElapsedMilliseconds = 36.81 },
                new MotionObservation { ElapsedMilliseconds = 180.60 },
                120)?.Kind == "late-first-frame",
            ["timely-first-frame-not-stall"] = LateFirstFrame(
                new MotionObservation { ElapsedMilliseconds = 10 },
                new MotionObservation { ElapsedMilliseconds = 99.9 },
                90) is null,
            ["sole-stall-retried"] = StarvedOnly(FailedSynthetic(syntheticStall, 1)),
            ["starved-attempt-rerun-passes"] = recovered.Passed && recovered.StarvedAttempts.Count == 1 &&
                recovered.StarvedAttempts[0].Stall == syntheticStall && recoveryBudget == MaxStallRetriesPerRun - 1,
            ["stall-with-other-failure-not-retried"] = !StarvedOnly(FailedSynthetic(syntheticStall, 2)),
            ["failure-without-stall-not-retried"] = !StarvedOnly(FailedSynthetic(null, 1)),
            ["retries-capped-per-scenario"] = !perScenarioCapped.Passed &&
                perScenarioCapped.StarvedAttempts.Count == MaxStallRetriesPerScenario &&
                perScenarioBudget == MaxStallRetriesPerRun - MaxStallRetriesPerScenario,
            ["retries-capped-per-run"] = !perRunCapped.Passed &&
                perRunCapped.StarvedAttempts.Count == 1 && perRunBudget == 0
        };

        var before = new MotionObservation { ElapsedMilliseconds = 10, Values = [0.65] };
        var committed = new MotionObservation { ElapsedMilliseconds = 10.2, Values = [0.65] };
        var firstFrame = new MotionObservation
        {
            ElapsedMilliseconds = 10.8,
            Values = [0.75],
            HasAnimation = true
        };
        var snapshotClockAdvanceAccepted = ContinuesFromSnapshot(
            new MotionObservation { ElapsedMilliseconds = 57.582, Values = [0.8365065194954957] },
            new MotionObservation { ElapsedMilliseconds = 57.7731, Values = [0.8365065194954957] },
            new MotionObservation
            {
                ElapsedMilliseconds = 58.3934,
                Values = [0.8814214647463753],
                HasAnimation = true
            },
            [1.0],
            90,
            0.002);
        // #256组合回归实测：Loaded提交保持快照，首帧墙钟仅过0.4964ms，
        // RenderingTime却前进8.4033ms；实际位移精确匹配后者的160ms quartic进度。
        var indicatorBefore = new MotionObservation
        {
            ElapsedMilliseconds = 222.4371,
            Values = [23.292466773414645, 83.8820777955691]
        };
        var indicatorCommitted = new MotionObservation
        {
            ElapsedMilliseconds = 222.8585,
            Values = [23.292466773414645, 83.8820777955691]
        };
        var indicatorFirstFrame = new MotionObservation
        {
            ElapsedMilliseconds = 222.9335,
            Values = [18.771308370159435, 83.12855139502656],
            HasAnimation = true
        };
        var snapshotClockControls = new Dictionary<string, bool>
        {
            ["popup-frame-clock-advance"] = snapshotClockAdvanceAccepted,
            ["indicator-frame-clock-advance"] = ContinuesFromSnapshot(
                indicatorBefore,
                indicatorCommitted,
                indicatorFirstFrame,
                [0.0, 80.0],
                160,
                0.02)
        };
        var negatives = new Dictionary<string, bool>
        {
            ["missing-intermediate"] = !Intermediate([0.0], [1.0], [1.0]),
            ["nonfinite-intermediate"] = !Intermediate([0.0], [double.NaN], [1.0]),
            ["restart-from-origin"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 11, Values = [0.0] },
                [1.0], 90, 0.002),
            ["reverse-jumps-to-target"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 11, Values = [0.0] },
                [0.0], 90, 0.002),
            ["whole-transition-missed"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 110, Values = [1.0] },
                [1.0], 90, 0.002),
            ["snapshot-commit-restarts-at-origin"] = !ContinuesFromSnapshot(before,
                new MotionObservation { ElapsedMilliseconds = 10.2, Values = [0.0] },
                firstFrame, [1.0], 90, 0.002),
            ["snapshot-commit-jumps-to-target"] = !ContinuesFromSnapshot(before,
                new MotionObservation { ElapsedMilliseconds = 10.2, Values = [1.0] },
                firstFrame, [1.0], 90, 0.002),
            ["snapshot-frame-restarts-at-origin"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = [0.0], HasAnimation = true },
                [1.0], 90, 0.002),
            ["snapshot-frame-jumps-to-target"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = [1.0], HasAnimation = true },
                [1.0], 90, 0.002),
            ["snapshot-frame-nonfinite"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = [double.NaN], HasAnimation = true },
                [1.0], 90, 0.002),
            ["snapshot-whole-transition-missed"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 110, Values = [0.75], HasAnimation = true },
                [1.0], 90, 0.002),
            ["off-retains-clock"] = !Immediate([1.0], [1.0], true, 0),
            ["off-wrong-target"] = !Immediate([0.6], [1.0], false, 0)
        };
        var startupAbsent = ProductionServicesAbsent(_application);
        var exitNotInvoked = !applicationExitObserved();
        var systemUnchanged = SystemParameters.ClientAreaAnimation == systemBefore;
        return new MotionContractReport
        {
            Scope = "production-WPF-rendering-events-with-fixture-inputs",
            SystemPreferenceBefore = systemBefore,
            SystemPreferenceAfter = SystemParameters.ClientAreaAnimation,
            ProductionStartupStayedInactive = startupAbsent,
            ApplicationExitNotInvoked = exitNotInvoked,
            DeadlineMilliseconds = DeadlineMilliseconds,
            Results = results,
            SnapshotClockAdvanceAccepted = snapshotClockControls.Values.All(value => value),
            SnapshotClockControls = snapshotClockControls,
            NegativeControls = negatives,
            StallRetry = new MotionStallRetryReport
            {
                GapThresholdMilliseconds = StallGapMilliseconds,
                MaxRetriesPerScenario = MaxStallRetriesPerScenario,
                MaxRetriesPerRun = MaxStallRetriesPerRun,
                RetriesUsed = MaxStallRetriesPerRun - stallRetriesLeft,
                InjectedStallDetected = injectedStallDetected,
                InjectedStall = injection,
                Controls = stallControls
            },
            Passed = startupAbsent && exitNotInvoked && systemUnchanged &&
                results.All(result => result.Passed) &&
                snapshotClockControls.Values.All(value => value) &&
                negatives.Values.All(value => value) &&
                injectedStallDetected &&
                stallControls.Values.All(value => value)
        };
    }
}
