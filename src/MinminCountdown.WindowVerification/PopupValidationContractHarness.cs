using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal sealed class PopupValidationContractResult
{
    public string Scenario { get; set; } = string.Empty;
    public bool EscapeReturnsFocus { get; set; }
    public bool EscapeFromTriggerClosesAndKeepsFocus { get; set; }
    public bool TriggerSecondClickCloses { get; set; }
    public bool OutsideFocusPreserved { get; set; }
    public int HandledEscapeCount { get; set; }
    public bool CleanedAfterExercise { get; set; }
    public bool? ReopenedWithInitialFocus { get; set; }
}

internal sealed class PopupCollectibilityResult
{
    public int SamplesPerScenario { get; init; }
    public int ReferencesPerMenu { get; init; }
    public int PlainRetained { get; init; }
    public int AttachedRetained { get; init; }
    public int ClippedRetained { get; init; }
    public int CombinedRetained { get; init; }
}

internal sealed class ToolTipCollectibilityResult
{
    public bool PlainCollected { get; init; }
    public bool AnimatedCollected { get; init; }
}

internal sealed class FloatingNoteWorkspaceCollectibilityResult
{
    public int WorkspaceSwitchCycles { get; init; }
    public int Notes { get; init; }
    public int ExpectedRetiredReferences { get; init; }
    public int ObservedRetiredReferences { get; init; }
    public int RetainedReferences { get; init; }
    public bool SettingsFileNotCreated { get; init; }
}

internal sealed class ClosedPopupCloseResult
{
    public bool PreviouslyOpened { get; init; }
    public string Action { get; init; } = string.Empty;
    public bool PrerequisiteClosed { get; init; }
    public bool RemainedClosed { get; init; }
    public bool FinalClosed { get; init; }
    public int OpenedEvents { get; init; }
}

internal sealed class CaptureCompositeResult
{
    public int[] StraightActualBgra { get; init; } = [];
    public int[] PremultipliedActualBgra { get; init; } = [];
    public int[] WhiteActualBgra { get; init; } = [];
    public bool StraightAlphaMatches { get; init; }
    public bool PremultipliedInputMatches { get; init; }
    public bool HalfWhiteOverWhiteStaysWhite { get; init; }
    public bool OpaqueSourcePreserved { get; init; }
    public bool TransparentFrameRejected { get; init; }
}

internal sealed class PopupContractCliReport
{
    public string ProductAssemblyMvid { get; init; } = string.Empty;
    public List<PopupValidationContractResult> Results { get; init; } = [];
    public CaptureCompositeResult CaptureComposite { get; init; } = new();
    public List<ClosedPopupCloseResult> ClosedPopupResults { get; init; } = [];
    public PopupCollectibilityResult PopupCollectibility { get; init; } = new();
    public FloatingNoteWorkspaceCollectibilityResult FloatingNoteWorkspaceCollectibility { get; init; } = new();
    public ToolTipCollectibilityResult ToolTipCollectibility { get; init; } = new();
    public MotionContractReport Motion { get; init; } = new();
    public List<string> Failures { get; init; } = [];
    public bool Passed => Failures.Count == 0;
}

internal static class PopupValidationContractHarness
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    internal static int RunCli(Guid? expectedAppMvid = null)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            ApplicationValidation.PrepareRuntime(allowUnisolatedOverride: false);
            var productAssemblyMvid = ApplicationValidation.VerifyProductAssemblyIdentity(expectedAppMvid);
            var app = ApplicationValidation.InitializeValidationApp();
            var applicationExitObserved = false;
            app.Exit += (_, _) => applicationExitObserved = true;
            using var theme = new ApplicationTheme(app.Resources);
            theme.Apply();

            var failures = new List<string>();
            var results = new List<PopupValidationContractResult>();
            foreach (var scenario in new[] { "real-close", "real-close-motion", "handled-without-close", "close-after-deadline" })
            {
                results.Add(RunScenario(scenario));
            }

            var popupCollectibility = CheckPopupCollectibility();
            if (popupCollectibility.PlainRetained != 0 ||
                popupCollectibility.AttachedRetained != 0 ||
                popupCollectibility.ClippedRetained != 0 ||
                popupCollectibility.CombinedRetained != 0)
            {
                failures.Add("丢弃的便签菜单、触发器和画布必须可回收；焦点注册与画布约束不能成为静态强引用根。");
            }

            var tooltipCollectibility = CheckToolTipCollectibility();
            var floatingNoteCollectibility = CheckFloatingNoteWorkspaceCollectibility();
            if (floatingNoteCollectibility.ObservedRetiredReferences != floatingNoteCollectibility.ExpectedRetiredReferences ||
                floatingNoteCollectibility.RetainedReferences != 0 ||
                !floatingNoteCollectibility.SettingsFileNotCreated)
            {
                failures.Add("真实悬浮窗连续切换工作区后，已替换的便签菜单及按钮必须全部可回收。");
            }

            if (!(tooltipCollectibility.PlainCollected && tooltipCollectibility.AnimatedCollected))
            {
                failures.Add("临时 ToolTip 及其动效监听器应可回收；普通 ToolTip 是 GC 正向对照。");
            }

            var closedPopupResults = new List<ClosedPopupCloseResult>();
            foreach (var previouslyOpened in new[] { false, true })
            {
                foreach (var escape in new[] { true, false })
                {
                    closedPopupResults.Add(CheckClosedPopupClose(previouslyOpened, escape));
                }
            }

            foreach (var closedPopup in closedPopupResults)
            {
                if (!(closedPopup.PrerequisiteClosed && closedPopup.RemainedClosed && closedPopup.FinalClosed) ||
                    closedPopup.OpenedEvents != 0)
                {
                    failures.Add($"关闭态 Popup 不应被 {closedPopup.Action} 闪开；previouslyOpened={closedPopup.PreviouslyOpened}。");
                }
            }

            var captureComposite = CheckCaptureComposite();
            if (!(captureComposite.StraightAlphaMatches &&
                  captureComposite.PremultipliedInputMatches &&
                  captureComposite.HalfWhiteOverWhiteStaysWhite &&
                  captureComposite.OpaqueSourcePreserved &&
                  captureComposite.TransparentFrameRejected))
            {
                failures.Add("参考帧一像素透明合成或全透明拒绝合同未通过。");
            }

            var motion = MotionValidationContractHarness.Run(app, theme, () => applicationExitObserved);
            if (!motion.Passed)
            {
                failures.Add("生产 WPF 动效模式、连续中断、负例、作用域恢复或卡顿重跑自检未通过；详见 Motion.Results 与 Motion.StallRetry。");
            }

            foreach (var result in results)
            {
                if (result.HandledEscapeCount < 1)
                {
                    failures.Add($"{result.Scenario}：未实际走到已处理的 Esc 事件。");
                }

                if (!result.CleanedAfterExercise)
                {
                    failures.Add($"{result.Scenario}：验证方法 finally 未清理弹层。");
                }

                if (result.Scenario == "real-close-motion" && result.ReopenedWithInitialFocus != true)
                {
                    failures.Add("带动画的弹层清理后重开未恢复初始键盘焦点。");
                }

                if (result.Scenario is "real-close" or "real-close-motion")
                {
                    if (!(result.EscapeReturnsFocus &&
                          result.EscapeFromTriggerClosesAndKeepsFocus &&
                          result.TriggerSecondClickCloses &&
                          result.OutsideFocusPreserved))
                    {
                        failures.Add("真实 PopupFocusLifecycle 关闭和焦点回归未通过。");
                    }
                }
                else if (result.EscapeReturnsFocus)
                {
                    failures.Add($"{result.Scenario}：Esc 未按时关闭，却被验证器或后续清理误判为通过。");
                }

                if (result.Scenario == "handled-without-close" && result.EscapeFromTriggerClosesAndKeepsFocus)
                {
                    failures.Add("触发按钮的 Esc 仅设 Handled=true 而不关闭，被错误接受。");
                }
            }

            var report = new PopupContractCliReport
            {
                ProductAssemblyMvid = productAssemblyMvid.ToString("D"),
                Results = results,
                CaptureComposite = captureComposite,
                ClosedPopupResults = closedPopupResults,
                PopupCollectibility = popupCollectibility,
                FloatingNoteWorkspaceCollectibility = floatingNoteCollectibility,
                ToolTipCollectibility = tooltipCollectibility,
                Motion = motion,
                Failures = failures
            };

            Console.Out.Write(JsonSerializer.Serialize(report, JsonOptions));
            return report.Passed ? 0 : 1;
        }
        catch (Exception exception)
        {
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] MakePopupReferences(bool attach, bool clip)
    {
        var trigger = new Button();
        var canvas = new Grid();
        canvas.Children.Add(trigger);
        var initial = new Button { Content = "Synthetic note action" };
        var surface = new Border { Child = initial };
        var popup = new Popup { PlacementTarget = trigger, Child = surface };
        if (attach)
        {
            PopupFocusLifecycle.Attach(popup, trigger, () => initial);
            PopupFocusLifecycle.Attach(popup, trigger, () => initial);
        }

        if (clip)
        {
            PopupFocusLifecycle.ClipToCanvas(popup, canvas);
        }

        // Match discarded note menus: no explicit Detach and no menu open is needed.
        // Every edge in the menu/trigger/canvas cycle must be collectible together.
        return
        [
            new WeakReference(popup),
            new WeakReference(trigger),
            new WeakReference(surface),
            new WeakReference(canvas)
        ];
    }

    private static PopupCollectibilityResult CheckPopupCollectibility()
    {
        const int samples = 64;
        var plain = new List<WeakReference>();
        var attached = new List<WeakReference>();
        var clipped = new List<WeakReference>();
        var combined = new List<WeakReference>();
        for (var index = 0; index < samples; index++)
        {
            plain.AddRange(MakePopupReferences(attach: false, clip: false));
            attached.AddRange(MakePopupReferences(attach: true, clip: false));
            clipped.AddRange(MakePopupReferences(attach: false, clip: true));
            combined.AddRange(MakePopupReferences(attach: true, clip: true));
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        return new PopupCollectibilityResult
        {
            SamplesPerScenario = samples,
            ReferencesPerMenu = 4,
            PlainRetained = plain.Count(reference => reference.IsAlive),
            AttachedRetained = attached.Count(reference => reference.IsAlive),
            ClippedRetained = clipped.Count(reference => reference.IsAlive),
            CombinedRetained = combined.Count(reference => reference.IsAlive)
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CaptureNoteOverflowTriggers(DependencyObject root)
    {
        var references = new List<WeakReference>();
        void Visit(DependencyObject item)
        {
            if (item is Popup)
            {
                throw new InvalidOperationException("Note cards must not pre-create Popup elements.");
            }

            if (item is Button button &&
                Equals(button.GetValue(FloatingWindow.NoteControlRoleProperty), FloatingWindow.NoteControlRoleOverflow))
            {
                if (button.ContextMenu is not null)
                {
                    throw new InvalidOperationException("Note overflow triggers must not pre-create ContextMenu.");
                }

                var card = VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(button)) ?? (DependencyObject)button;
                references.Add(new WeakReference(card));
                references.Add(new WeakReference(button));
            }

            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(item); index++)
            {
                Visit(VisualTreeHelper.GetChild(item, index));
            }
        }

        Visit(root);
        return references.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckOverflowMenuIcons(WeakReference triggerRef, FloatingWindow window)
    {
        if (triggerRef.Target is not Button trigger)
        {
            throw new InvalidOperationException("Note overflow trigger disappeared before opening.");
        }

        trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        if (window.FindActiveNoteOverflowMenu() is not { IsOpen: true } menu ||
            !ReferenceEquals(menu.PlacementTarget, trigger))
        {
            throw new InvalidOperationException("Expected the note overflow menu for the clicked trigger.");
        }

        var items = menu.Items.OfType<MenuItem>().ToArray();
        if (items.Length != 2)
        {
            throw new InvalidOperationException("Expected edit and delete commands in the note overflow menu.");
        }

        CheckIcon(items[0], "编辑", "IconPencilGeometry");
        CheckIcon(items[1], "删除", "IconTrashGeometry");

        static void CheckIcon(MenuItem item, string header, string geometryKey)
        {
            if (!Equals(item.Header, header) || item.Icon is not System.Windows.Shapes.Path icon ||
                !item.IsAncestorOf(icon) || !icon.IsVisible || icon.ActualWidth <= 0 || icon.ActualHeight <= 0 ||
                icon.Width != 14 || icon.Height != 14 || icon.Stroke is null || icon.StrokeThickness <= 0 ||
                !ReferenceEquals(icon.Data, Application.Current.FindResource(geometryKey)))
            {
                throw new InvalidOperationException($"{header} must show the shared 14x14 {geometryKey} outline.");
            }
        }
    }

    private static FloatingNoteWorkspaceCollectibilityResult CheckFloatingNoteWorkspaceCollectibility()
    {
        var empty = CountdownSettings.Empty;
        var notes = Enumerable.Range(0, 2)
            .Select(index => new NoteRecord(
                Guid.NewGuid().ToString("N"),
                "Synthetic note " + index,
                "2032-02-03",
                IsCompleted: false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()))
            .ToArray();
        var settings = new CountdownSettings(
            empty.Countdowns,
            notes,
            empty.Tags,
            empty.Preferences,
            empty.ReminderStates);
        var serializer = new SettingsStore();
        var serializedSettings = serializer.Serialize(settings);
        var fixturePath = Path.Combine(
            Path.GetTempPath(),
            "minmin-memory-fixtures",
            Guid.NewGuid().ToString("N"),
            "settings.json");
        // The read-only in-memory file operations adapter never touches disk or user data.
        var store = new SettingsStore(fileOperations: new ReadOnlyMemorySettingsFileOperations(fixturePath, serializedSettings));
        var workspace = DesktopWorkspace.Load(fixturePath, store);
        var assetRoot = AppContext.BaseDirectory;
        using var calendar = new HolidayCalendar(assetRoot);
        var window = new FloatingWindow(
            workspace,
            calendar,
            manager: null!,
            assetRoot,
            deferAssets: true,
            diagnostics: null);
        var retired = new List<WeakReference>();
        const int cycles = 64;
        try
        {
            window.ShowInTaskbar = false;
            window.Show();
            window.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);
            var rows = (DependencyObject)window.FindName("FloatingRows")!;
            for (var index = 0; index < cycles; index++)
            {
                var batch = CaptureNoteOverflowTriggers(rows);
                if (batch.Length != notes.Length * 2)
                {
                    throw new InvalidOperationException("Expected two live note overflow triggers.");
                }

                if (index == 0)
                {
                    CheckOverflowMenuIcons(batch[1], window);
                }

                retired.AddRange(batch);
                // Stable ticks intentionally reuse note rows. A real workspace
                // switch retires the tree without editing or saving settings.
                window.ShowWorkspace(WorkspaceKind.Countdowns);
                WindowValidationInput.Pump(window.Dispatcher);
                if (CaptureNoteOverflowTriggers(rows).Length != 0)
                {
                    throw new InvalidOperationException("Note triggers remained after switching workspace.");
                }

                window.ShowWorkspace(WorkspaceKind.Notes);
                WindowValidationInput.Pump(window.Dispatcher);
            }

            for (var attempt = 0; attempt < 3; attempt++)
            {
                WindowValidationInput.Pump(window.Dispatcher);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            var retained = retired.Count(reference => reference.IsAlive);
            GC.KeepAlive(window);
            return new FloatingNoteWorkspaceCollectibilityResult
            {
                WorkspaceSwitchCycles = cycles,
                Notes = notes.Length,
                ExpectedRetiredReferences = cycles * notes.Length * 2,
                ObservedRetiredReferences = retired.Count,
                RetainedReferences = retained,
                SettingsFileNotCreated = !File.Exists(fixturePath)
            };
        }
        finally
        {
            window.Close();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference MakeToolTipReference(bool enableMotion)
    {
        var tooltip = new ToolTip { Content = "Dynamic tooltip", PlacementTarget = new Button() };
        if (enableMotion)
        {
            PopupMotionBehavior.SetIsToolTipEnabled(tooltip, true);
        }

        return new WeakReference(tooltip);
    }

    private static ToolTipCollectibilityResult CheckToolTipCollectibility()
    {
        var plain = MakeToolTipReference(enableMotion: false);
        var animated = MakeToolTipReference(enableMotion: true);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        return new ToolTipCollectibilityResult
        {
            PlainCollected = !plain.IsAlive,
            AnimatedCollected = !animated.IsAlive
        };
    }

    private static ClosedPopupCloseResult CheckClosedPopupClose(bool previouslyOpened, bool escape)
    {
        var trigger = new Button { Content = "Open popup" };
        var initial = new Button { Content = "Popup action" };
        var window = new Window { Content = trigger, Width = 220, Height = 120, ShowInTaskbar = false };
        var popup = new Popup { Child = initial, PlacementTarget = trigger, StaysOpen = true };
        var opened = 0;
        popup.Opened += (_, _) => opened++;
        PopupMotionBehavior.Attach(popup);
        PopupFocusLifecycle.Attach(popup, trigger, () => initial);
        try
        {
            window.Show();
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            var prerequisiteClosed = true;
            if (previouslyOpened)
            {
                popup.IsOpen = true;
                WindowValidationInput.Pump(popup.Dispatcher);
                PopupMotionBehavior.Close(popup);
                prerequisiteClosed = WindowValidationInput.WaitForPopupClosed(popup, 300);
            }

            var previousOpened = opened;
            if (escape)
            {
                WindowValidationInput.RaisePreviewKey(trigger, Key.Escape, ModifierKeys.None);
            }
            else
            {
                PopupMotionBehavior.Close(popup);
            }

            WindowValidationInput.Pump(popup.Dispatcher);
            var remainedClosed = !popup.IsOpen;
            var finalClosed = WindowValidationInput.WaitForPopupClosed(popup, 300);
            return new ClosedPopupCloseResult
            {
                PreviouslyOpened = previouslyOpened,
                Action = escape ? "Escape" : "Close",
                PrerequisiteClosed = prerequisiteClosed,
                RemainedClosed = remainedClosed,
                FinalClosed = finalClosed,
                OpenedEvents = opened - previousOpened
            };
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(popup);
            window.Close();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private static CaptureCompositeResult CheckCaptureComposite()
    {
        static byte[] Composite(byte[] pixel, PixelFormat format, Color backdrop)
        {
            var source = BitmapSource.Create(1, 1, 96, 96, format, null, pixel, 4);
            var result = ValidationReport.CompositeOverOpaqueBackground(source, backdrop);
            var actual = new byte[4];
            result.CopyPixels(actual, 4, 0);
            return actual;
        }

        static bool Matches(byte[] actual, byte b, byte g, byte r) =>
            actual[0] == b && actual[1] == g && actual[2] == r && actual[3] == 255;

        static int[] ToIntArray(byte[] bytes) => bytes.Select(static b => (int)b).ToArray();

        var backdrop = Color.FromRgb(20, 40, 60);
        var straight = Composite([50, 100, 200, 128], PixelFormats.Bgra32, backdrop);
        var premultiplied = Composite([128, 128, 128, 128], PixelFormats.Pbgra32, Colors.Black);
        var white = Composite([255, 255, 255, 128], PixelFormats.Bgra32, Colors.White);
        var opaque = Composite([30, 40, 50, 255], PixelFormats.Bgra32, backdrop);
        var transparentRejected = false;
        try
        {
            Composite([0, 0, 0, 0], PixelFormats.Bgra32, backdrop);
        }
        catch (InvalidOperationException)
        {
            transparentRejected = true;
        }

        return new CaptureCompositeResult
        {
            StraightActualBgra = ToIntArray(straight),
            PremultipliedActualBgra = ToIntArray(premultiplied),
            WhiteActualBgra = ToIntArray(white),
            StraightAlphaMatches = Matches(straight, 55, 70, 110),
            PremultipliedInputMatches = Matches(premultiplied, 128, 128, 128),
            HalfWhiteOverWhiteStaysWhite = Matches(white, 255, 255, 255),
            OpaqueSourcePreserved = Matches(opaque, 30, 40, 50),
            TransparentFrameRejected = transparentRejected
        };
    }

    private static PopupValidationContractResult RunScenario(string scenario)
    {
        var trigger = new Button { Content = "Open popup", Width = 130, Height = 30 };
        var outside = new TextBox { Text = "Outside focus", Width = 160, Height = 30 };
        var initial = new Button { Content = "Popup action", Width = 130, Height = 30 };
        var surface = new StackPanel();
        surface.Children.Add(initial);
        var host = new StackPanel();
        host.Children.Add(trigger);
        host.Children.Add(outside);
        var window = new Window
        {
            Title = "MinminCountdown Popup Validation Contract",
            Width = 300,
            Height = 200,
            Content = host,
            ShowInTaskbar = false
        };
        var popup = new Popup
        {
            PlacementTarget = trigger,
            Placement = PlacementMode.Bottom,
            Child = surface,
            StaysOpen = true
        };
        var timers = new List<DispatcherTimer>();
        var handledEscapeCount = 0;
        if (scenario is "real-close" or "real-close-motion")
        {
            if (scenario == "real-close-motion")
            {
                PopupMotionBehavior.Attach(popup);
            }

            PopupFocusLifecycle.Attach(popup, trigger, () => initial);
            // Reattaching must retain the first focus callback and handlers.
            PopupFocusLifecycle.Attach(popup, trigger, () => outside);
            KeyEventHandler recordEscape = (_, args) =>
            {
                if (args.Key == Key.Escape && args.Handled)
                {
                    handledEscapeCount++;
                }
            };
            surface.AddHandler(Keyboard.PreviewKeyDownEvent, recordEscape, true);
            trigger.AddHandler(Keyboard.PreviewKeyDownEvent, recordEscape, true);
        }
        else
        {
            popup.Opened += (_, _) => popup.Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() => Keyboard.Focus(initial)));
            KeyEventHandler brokenEscape = (_, args) =>
            {
                if (args.Key != Key.Escape)
                {
                    return;
                }

                args.Handled = true;
                handledEscapeCount++;
                window.Activate();
                FocusManager.SetFocusedElement(window, trigger);
                Keyboard.Focus(trigger);
                if (scenario == "close-after-deadline")
                {
                    // The validator's 300ms deadline must fail before this close.
                    var timer = new DispatcherTimer(DispatcherPriority.Normal, popup.Dispatcher)
                    {
                        Interval = TimeSpan.FromMilliseconds(650)
                    };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        popup.IsOpen = false;
                    };
                    timers.Add(timer);
                    timer.Start();
                }
            };
            surface.AddHandler(Keyboard.PreviewKeyDownEvent, brokenEscape, true);
            trigger.AddHandler(Keyboard.PreviewKeyDownEvent, brokenEscape, true);
        }

        trigger.Click += (_, _) => PopupMotionBehavior.Toggle(popup);
        try
        {
            window.Show();
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            var result = WindowValidationInput.ExercisePopup(popup, trigger, initial, outside);
            var cleanedAfterExercise = !popup.IsOpen;
            bool? reopenedWithInitialFocus = null;
            if (scenario == "real-close-motion")
            {
                reopenedWithInitialFocus = false;
                if (cleanedAfterExercise)
                {
                    Keyboard.Focus(outside);
                    popup.IsOpen = true;
                    WindowValidationInput.Pump(popup.Dispatcher);
                    reopenedWithInitialFocus = popup.IsOpen && ReferenceEquals(Keyboard.FocusedElement, initial);
                    WindowValidationInput.ClosePopupForCleanup(popup);
                }
            }

            return new PopupValidationContractResult
            {
                Scenario = scenario,
                EscapeReturnsFocus = result.EscapeReturnsFocus,
                EscapeFromTriggerClosesAndKeepsFocus = result.EscapeFromTriggerClosesAndKeepsFocus,
                TriggerSecondClickCloses = result.TriggerSecondClickCloses,
                OutsideFocusPreserved = result.OutsideFocusPreserved,
                HandledEscapeCount = handledEscapeCount,
                CleanedAfterExercise = cleanedAfterExercise,
                ReopenedWithInitialFocus = reopenedWithInitialFocus
            };
        }
        finally
        {
            foreach (var timer in timers)
            {
                timer.Stop();
            }

            popup.IsOpen = false;
            window.Close();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private sealed class ReadOnlyMemorySettingsFileOperations : ISettingsFileOperations
    {
        private readonly string _settingsPath;
        private readonly string _content;
        private readonly byte[] _bytes;

        public ReadOnlyMemorySettingsFileOperations(string settingsPath, string content)
        {
            _settingsPath = Path.GetFullPath(settingsPath);
            _content = content;
            _bytes = new UTF8Encoding(false).GetBytes(content);
        }

        private bool IsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path) =>
            IsTarget(path) ? SettingsPathState.RegularFile : SettingsPathState.Absent;

        public bool FileExists(string path) => IsTarget(path);

        public string ReadUtf8Text(string path) =>
            IsTarget(path) ? _content : throw new FileNotFoundException("Memory fixture file not found.", path);

        public byte[] ReadFileBytes(string path) =>
            IsTarget(path) ? (byte[])_bytes.Clone() : throw new FileNotFoundException("Memory fixture file not found.", path);

        public DateTime GetLastWriteTimeUtc(string path) => DateTime.UnixEpoch;

        public void WriteUtf8NoBomText(string path, string content) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not write settings.");

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not copy settings.");

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not move settings.");

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not replace settings.");

        public void DeleteFile(string path) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not delete settings.");

        public void CreateDirectory(string path) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not create directories.");

        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content) =>
            throw new InvalidOperationException("In-memory collectibility fixture must not write files.");
    }
}
