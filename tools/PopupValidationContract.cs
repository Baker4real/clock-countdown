using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

public static class PopupValidationAssemblyResolver
{
    private static string _productPath;
    private static string _validationRoot;
    private static Assembly _validation;
    private static bool _initialized;

    public static Func<FrameworkElement, bool, RenderTargetBitmap> CaptureVisual { get; private set; }
    public static Func<string, BitmapSource, string> WriteNewPng { get; private set; }

    public static void Initialize(string assemblyPath, string validationAssemblyPath)
    {
        var productPath = Path.GetFullPath(assemblyPath);
        var validationPath = Path.GetFullPath(validationAssemblyPath);
        if (_initialized)
        {
            if (string.Equals(_productPath, productPath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_validation.Location, validationPath, StringComparison.OrdinalIgnoreCase))
                return;
            throw new InvalidOperationException("Popup validation assemblies cannot be replaced during one harness process.");
        }

        _validationRoot = Path.GetDirectoryName(validationPath);
        _productPath = productPath;
        var context = AssemblyLoadContext.Default;
        context.Resolving += Resolve;
        var product = context.LoadFromAssemblyPath(productPath);
        _validation = context.LoadFromAssemblyPath(validationPath);
        var scenarioField = _validation.GetType("MinminCountdown.MainWindowValidationScenariosRunner", true)
            .GetField("window", BindingFlags.Instance | BindingFlags.NonPublic);
        if (scenarioField == null || scenarioField.FieldType.Assembly != product)
            throw new InvalidOperationException("The popup runner resolved MainWindow from a different product assembly.");
        // Bind the actual tray callbacks before exercising any windows. Optional arguments
        // in the runner are still required by a delegate (and by MethodInfo.Invoke).
        var report = _validation.GetType("MinminCountdown.ValidationReport", true);
        CaptureVisual = Bind<Func<FrameworkElement, bool, RenderTargetBitmap>>(report, nameof(CaptureVisual));
        WriteNewPng = Bind<Func<string, BitmapSource, string>>(report, nameof(WriteNewPng));
        _initialized = true;
    }

    private static T Bind<T>(Type report, string name) where T : Delegate
    {
        var signature = typeof(T).GetMethod("Invoke");
        var parameters = signature.GetParameters().Select(p => p.ParameterType).ToArray();
        var method = report.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.ExactBinding,
            null, parameters, null);
        if (method == null || method.ReturnType != signature.ReturnType)
            throw new MissingMethodException($"Invalid tray capture contract: {report.FullName}.{name} expected {signature}");
        return method.CreateDelegate<T>();
    }

    public static Assembly LoadProduct(string assemblyPath)
    {
        if (!_initialized || !string.Equals(_productPath, Path.GetFullPath(assemblyPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Initialize the candidate product and validation assemblies first.");
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(_productPath);
    }

    public static Type Type(Assembly product, string name)
    {
        var rootName = name.Split('+')[0];
        if (rootName is "WindowValidationInput" or "WindowScenarioAccess" or "ValidationReport" or "ApplicationValidation" or
            "ValidationExercises" or "MonitorGeometryValidation" or "VisualReferenceBaseline")
            return _validation.GetType("MinminCountdown." + name, true);
        return product.GetType("MinminCountdown." + name, true);
    }

    private static Assembly Resolve(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        foreach (var root in new[] { Path.GetDirectoryName(_productPath), _validationRoot })
        {
            var candidate = Path.Combine(root, assemblyName.Name + ".dll");
            if (File.Exists(candidate)) return context.LoadFromAssemblyPath(candidate);
        }
        return null;
    }
}

public sealed class PopupValidationContractResult
{
    public string Scenario { get; set; }
    public bool EscapeReturnsFocus { get; set; }
    public bool EscapeFromTriggerClosesAndKeepsFocus { get; set; }
    public bool TriggerSecondClickCloses { get; set; }
    public bool OutsideFocusPreserved { get; set; }
    public int HandledEscapeCount { get; set; }
    public bool CleanedAfterExercise { get; set; }
    public bool? ReopenedWithInitialFocus { get; set; }
}

public static class PopupValidationContractHarness
{
    internal static object InvokeMethodWithDefaults(MethodInfo method, object owner, params object[] args)
    {
        if (method == null) throw new ArgumentNullException(nameof(method));
        var parameters = method.GetParameters();
        if (args.Length > parameters.Length)
            throw new TargetParameterCountException(method.Name);
        var bound = new object[parameters.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            if (index < args.Length)
                bound[index] = args[index];
            else if (parameters[index].HasDefaultValue)
                bound[index] = parameters[index].DefaultValue;
            else
                throw new TargetParameterCountException(method.Name);
        }
        try { return method.Invoke(owner, bound); }
        catch (TargetInvocationException error) { throw error.InnerException ?? error; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] MakePopupReferences(string assemblyPath, bool attach, bool clip)
    {
        var application = PopupValidationAssemblyResolver.LoadProduct(assemblyPath);
        var lifecycle = application.GetType("MinminCountdown.PopupFocusLifecycle", true);
        var trigger = new Button();
        var canvas = new Grid();
        canvas.Children.Add(trigger);
        var initial = new Button { Content = "Synthetic note action" };
        var surface = new Border { Child = initial };
        var popup = new Popup { PlacementTarget = trigger, Child = surface };
        if (attach)
        {
            var attachMethod = lifecycle.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static);
            var arguments = new object[] { popup, trigger, new Func<IInputElement>(() => initial), null };
            InvokeMethodWithDefaults(attachMethod, null, arguments);
            InvokeMethodWithDefaults(attachMethod, null, arguments);
        }
        if (clip)
            InvokeMethodWithDefaults(
                lifecycle.GetMethod("ClipToCanvas", BindingFlags.Public | BindingFlags.Static),
                null, popup, canvas);
        // Match discarded note menus: no explicit Detach and no menu open is needed.
        // Every edge in the menu/trigger/canvas cycle must be collectible together.
        return new[] { new WeakReference(popup), new WeakReference(trigger),
            new WeakReference(surface), new WeakReference(canvas) };
    }

    public static object CheckPopupCollectibility(string assemblyPath)
    {
        const int samples = 64;
        var plain = new List<WeakReference>();
        var attached = new List<WeakReference>();
        var clipped = new List<WeakReference>();
        var combined = new List<WeakReference>();
        for (int index = 0; index < samples; index++)
        {
            plain.AddRange(MakePopupReferences(assemblyPath, false, false));
            attached.AddRange(MakePopupReferences(assemblyPath, true, false));
            clipped.AddRange(MakePopupReferences(assemblyPath, false, true));
            combined.AddRange(MakePopupReferences(assemblyPath, true, true));
        }
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        return new { SamplesPerScenario = samples, ReferencesPerMenu = 4,
            PlainRetained = plain.Count(reference => reference.IsAlive),
            AttachedRetained = attached.Count(reference => reference.IsAlive),
            ClippedRetained = clipped.Count(reference => reference.IsAlive),
            CombinedRetained = combined.Count(reference => reference.IsAlive) };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CaptureNoteOverflowTriggers(
        DependencyObject root, DependencyProperty roleProperty, string overflowRole)
    {
        var references = new List<WeakReference>();
        void Visit(DependencyObject item)
        {
            if (item is Popup)
                throw new InvalidOperationException("Note cards must not pre-create Popup elements.");
            if (item is Button button && Equals(button.GetValue(roleProperty), overflowRole))
            {
                if (button.ContextMenu != null)
                    throw new InvalidOperationException("Note overflow triggers must not pre-create ContextMenu.");
                var card = VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(button)) ?? (DependencyObject)button;
                references.Add(new WeakReference(card));
                references.Add(new WeakReference(button));
            }
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(item); index++)
                Visit(VisualTreeHelper.GetChild(item, index));
        }
        Visit(root);
        return references.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckOverflowMenuIcons(WeakReference triggerRef, Window window, MethodInfo pump, MethodInfo findMenu)
    {
        if (triggerRef.Target is not Button trigger)
            throw new InvalidOperationException("Note overflow trigger disappeared before opening.");
        trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        pump.Invoke(null, new object[] { window.Dispatcher });
        if (findMenu.Invoke(null, new object[] { window }) is not ContextMenu menu ||
            !menu.IsOpen || !ReferenceEquals(menu.PlacementTarget, trigger))
            throw new InvalidOperationException("Expected the note overflow menu for the clicked trigger.");

        var items = menu.Items.OfType<MenuItem>().ToArray();
        if (items.Length != 2)
            throw new InvalidOperationException("Expected edit and delete commands in the note overflow menu.");
        CheckIcon(items[0], "编辑", "IconPencilGeometry");
        CheckIcon(items[1], "删除", "IconTrashGeometry");

        static void CheckIcon(MenuItem item, string header, string geometryKey)
        {
            if (!Equals(item.Header, header) || item.Icon is not System.Windows.Shapes.Path icon ||
                !item.IsAncestorOf(icon) || !icon.IsVisible || icon.ActualWidth <= 0 || icon.ActualHeight <= 0 ||
                icon.Width != 14 || icon.Height != 14 || icon.Stroke == null || icon.StrokeThickness <= 0 ||
                !ReferenceEquals(icon.Data, Application.Current.FindResource(geometryKey)))
                throw new InvalidOperationException(header + " must show the shared 14x14 " + geometryKey + " outline.");
        }
    }

    public static object CheckFloatingNoteWorkspaceCollectibility(string assemblyPath)
    {
        MotionValidationContractHarness.InitializeApplication(assemblyPath);
        var application = PopupValidationAssemblyResolver.LoadProduct(assemblyPath);
        var root = System.IO.Path.GetDirectoryName(assemblyPath);
        var core = Assembly.LoadFrom(System.IO.Path.Combine(root, "MinminCountdown.Core.dll"));
        Type CoreType(string name) => core.GetType("MinminCountdown.Core." + name, true);
        Type AppType(string name) => PopupValidationAssemblyResolver.Type(application, name);
        var settingsType = CoreType("CountdownSettings");
        var empty = settingsType.GetProperty("Empty").GetValue(null);
        var notes = Array.CreateInstance(CoreType("NoteRecord"), 2);
        for (int index = 0; index < notes.Length; index++)
            notes.SetValue(Activator.CreateInstance(CoreType("NoteRecord"), new object[] {
                Guid.NewGuid().ToString("N"), "Synthetic note " + index, "2032-02-03", false,
                Array.Empty<string>(), Array.CreateInstance(CoreType("ReminderRule"), 0) }), index);
        var settings = Activator.CreateInstance(settingsType, new object[] {
            settingsType.GetProperty("Countdowns").GetValue(empty), notes,
            settingsType.GetProperty("Tags").GetValue(empty),
            settingsType.GetProperty("Preferences").GetValue(empty) });
        var store = Activator.CreateInstance(CoreType("SettingsStore"), new object[] { null, null, null });
        var fixturePath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root),
            "logs", "memory-fixtures", Guid.NewGuid().ToString("N"), "settings.json");
        // The in-memory constructor neither loads nor saves settings. Never use
        // DesktopWorkspace.Load here: this test must not access user data.
        var workspace = Activator.CreateInstance(CoreType("DesktopWorkspace"),
            BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] {
                fixturePath, store, settings, false,
                Enum.Parse(CoreType("SettingsRecoveryOutcome"), "None") }, null);
        var calendar = (IDisposable)Activator.CreateInstance(AppType("HolidayCalendar"), new object[] { root });
        var windowType = AppType("FloatingWindow");
        var window = (Window)Activator.CreateInstance(windowType,
            BindingFlags.NonPublic | BindingFlags.Instance, null,
            new object[] { workspace, calendar, null, root, true, null }, null);
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var staticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var pump = AppType("WindowValidationInput").GetMethod("Pump", BindingFlags.Public | BindingFlags.Static);
        var roleProperty = (DependencyProperty)windowType.GetField("NoteControlRoleProperty", staticFlags).GetValue(null);
        var overflowRole = (string)windowType.GetField("NoteControlRoleOverflow", staticFlags).GetValue(null);
        var retired = new List<WeakReference>();
        const int cycles = 64;
        try
        {
            window.ShowInTaskbar = false;
            window.Show();
            var showWorkspace = windowType.GetMethod("ShowWorkspace", flags);
            var notesWorkspace = Enum.Parse(showWorkspace.GetParameters()[0].ParameterType, "Notes");
            var countdownsWorkspace = Enum.Parse(showWorkspace.GetParameters()[0].ParameterType, "Countdowns");
            showWorkspace.Invoke(window, new[] { notesWorkspace });
            pump.Invoke(null, new object[] { window.Dispatcher });
            var rows = (DependencyObject)window.FindName("FloatingRows");
            for (int index = 0; index < cycles; index++)
            {
                var batch = CaptureNoteOverflowTriggers(rows, roleProperty, overflowRole);
                if (batch.Length != notes.Length * 2)
                    throw new InvalidOperationException("Expected two live note overflow triggers.");
                if (index == 0)
                {
                    var findMenu = AppType("WindowScenarioAccess").GetMethod("FindActiveNoteOverflowMenu", staticFlags);
                    CheckOverflowMenuIcons(batch[1], window, pump, findMenu);
                }
                retired.AddRange(batch);
                // Stable ticks intentionally reuse note rows. A real workspace
                // switch retires the tree without editing or saving settings.
                showWorkspace.Invoke(window, new[] { countdownsWorkspace });
                pump.Invoke(null, new object[] { window.Dispatcher });
                if (CaptureNoteOverflowTriggers(rows, roleProperty, overflowRole).Length != 0)
                    throw new InvalidOperationException("Note triggers remained after switching workspace.");
                showWorkspace.Invoke(window, new[] { notesWorkspace });
                pump.Invoke(null, new object[] { window.Dispatcher });
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                pump.Invoke(null, new object[] { window.Dispatcher });
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            var retained = retired.Count(reference => reference.IsAlive);
            GC.KeepAlive(window);
            return new { WorkspaceSwitchCycles = cycles, Notes = notes.Length,
                ExpectedRetiredReferences = cycles * notes.Length * 2,
                ObservedRetiredReferences = retired.Count, RetainedReferences = retained,
                SettingsFileNotCreated = !System.IO.File.Exists(fixturePath) };
        }
        finally { window.Close(); calendar.Dispose(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference MakeToolTipReference(string assemblyPath, bool enableMotion)
    {
        var tooltip = new ToolTip { Content = "Dynamic tooltip", PlacementTarget = new Button() };
        if (enableMotion)
            PopupValidationAssemblyResolver.LoadProduct(assemblyPath).GetType("MinminCountdown.PopupMotionBehavior", true)
                .GetMethod("SetIsToolTipEnabled", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { tooltip, true });
        return new WeakReference(tooltip);
    }

    public static object CheckToolTipCollectibility(string assemblyPath)
    {
        var plain = MakeToolTipReference(assemblyPath, false);
        var animated = MakeToolTipReference(assemblyPath, true);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        return new { PlainCollected = !plain.IsAlive, AnimatedCollected = !animated.IsAlive };
    }

    public static object CheckClosedPopupClose(string assemblyPath, bool previouslyOpened, bool escape)
    {
        var application = PopupValidationAssemblyResolver.LoadProduct(assemblyPath);
        var input = PopupValidationAssemblyResolver.Type(application, "WindowValidationInput");
        var motion = application.GetType("MinminCountdown.PopupMotionBehavior", true);
        var lifecycle = application.GetType("MinminCountdown.PopupFocusLifecycle", true);
        var pump = input.GetMethod("Pump", BindingFlags.Public | BindingFlags.Static);
        var wait = input.GetMethod("WaitForPopupClosed", BindingFlags.Public | BindingFlags.Static);
        var close = motion.GetMethod("Close", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(Popup) }, null);
        var trigger = new Button { Content = "Open popup" };
        var initial = new Button { Content = "Popup action" };
        var window = new Window { Content = trigger, Width = 220, Height = 120, ShowInTaskbar = false };
        var popup = new Popup { Child = initial, PlacementTarget = trigger, StaysOpen = true };
        int opened = 0;
        popup.Opened += (sender, args) => opened++;
        InvokeMethodWithDefaults(motion.GetMethod("Attach", BindingFlags.NonPublic | BindingFlags.Static), null, popup);
        InvokeMethodWithDefaults(lifecycle.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static),
            null, popup, trigger, new Func<IInputElement>(() => initial), null);
        try
        {
            window.Show();
            window.Activate();
            pump.Invoke(null, new object[] { window.Dispatcher });
            bool prerequisiteClosed = true;
            if (previouslyOpened)
            {
                popup.IsOpen = true;
                pump.Invoke(null, new object[] { popup.Dispatcher });
                close.Invoke(null, new object[] { popup });
                prerequisiteClosed = (bool)wait.Invoke(null, new object[] { popup, 300 });
            }
            var previousOpened = opened;
            if (escape)
                input.GetMethod("RaisePreviewKey", BindingFlags.Public | BindingFlags.Static)
                    .Invoke(null, new object[] { trigger, Key.Escape, ModifierKeys.None });
            else
                close.Invoke(null, new object[] { popup });
            pump.Invoke(null, new object[] { popup.Dispatcher });
            bool remainedClosed = !popup.IsOpen;
            bool finalClosed = (bool)wait.Invoke(null, new object[] { popup, 300 });
            return new { PreviouslyOpened = previouslyOpened, Action = escape ? "Escape" : "Close",
                PrerequisiteClosed = prerequisiteClosed, RemainedClosed = remainedClosed,
                FinalClosed = finalClosed, OpenedEvents = opened - previousOpened };
        }
        finally
        {
            input.GetMethod("ClosePopupForCleanup", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { popup });
            window.Close();
            pump.Invoke(null, new object[] { window.Dispatcher });
        }
    }

    public static object CheckCaptureComposite(string assemblyPath)
    {
        var method = PopupValidationAssemblyResolver.Type(PopupValidationAssemblyResolver.LoadProduct(assemblyPath), "ValidationReport")
            .GetMethod("CompositeOverOpaqueBackground", BindingFlags.NonPublic | BindingFlags.Static);
        byte[] Composite(byte[] pixel, PixelFormat format, Color backdrop)
        {
            var source = BitmapSource.Create(1, 1, 96, 96, format, null, pixel, 4);
            var result = (BitmapSource)method.Invoke(null, new object[] { source, backdrop });
            var actual = new byte[4];
            result.CopyPixels(actual, 4, 0);
            return actual;
        }
        bool Matches(byte[] actual, byte b, byte g, byte r) =>
            actual[0] == b && actual[1] == g && actual[2] == r && actual[3] == 255;
        var backdrop = Color.FromRgb(20, 40, 60);
        var straight = Composite(new byte[] { 50, 100, 200, 128 }, PixelFormats.Bgra32, backdrop);
        var premultiplied = Composite(new byte[] { 128, 128, 128, 128 }, PixelFormats.Pbgra32, Colors.Black);
        var white = Composite(new byte[] { 255, 255, 255, 128 }, PixelFormats.Bgra32, Colors.White);
        var opaque = Composite(new byte[] { 30, 40, 50, 255 }, PixelFormats.Bgra32, backdrop);
        bool transparentRejected = false;
        try { Composite(new byte[] { 0, 0, 0, 0 }, PixelFormats.Bgra32, backdrop); }
        catch (TargetInvocationException exception) when (exception.InnerException is InvalidOperationException)
        { transparentRejected = true; }
        return new
        {
            StraightActualBgra = straight,
            PremultipliedActualBgra = premultiplied,
            WhiteActualBgra = white,
            StraightAlphaMatches = Matches(straight, 55, 70, 110),
            PremultipliedInputMatches = Matches(premultiplied, 128, 128, 128),
            HalfWhiteOverWhiteStaysWhite = Matches(white, 255, 255, 255),
            OpaqueSourcePreserved = Matches(opaque, 30, 40, 50),
            TransparentFrameRejected = transparentRejected
        };
    }

    public static PopupValidationContractResult Run(string assemblyPath, string scenario)
    {
        // Match ApplicationValidation's renderer on an isolated desktop, which
        // has no composited DWM surface for WPF's hardware animation clocks.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable", true);
        MotionValidationContractHarness.InitializeApplication(assemblyPath);
        Assembly application = PopupValidationAssemblyResolver.LoadProduct(assemblyPath);
        Type input = PopupValidationAssemblyResolver.Type(application, "WindowValidationInput");
        MethodInfo exercise = input.GetMethod("ExercisePopup", BindingFlags.Public | BindingFlags.Static);
        MethodInfo pump = input.GetMethod("Pump", BindingFlags.Public | BindingFlags.Static);
        Type lifecycle = application.GetType("MinminCountdown.PopupFocusLifecycle", true);
        Type motion = application.GetType("MinminCountdown.PopupMotionBehavior", true);
        MethodInfo toggle = motion.GetMethod("Toggle", BindingFlags.NonPublic | BindingFlags.Static);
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
        int handledEscapeCount = 0;
        if (scenario == "real-close" || scenario == "real-close-motion")
        {
            if (scenario == "real-close-motion")
            {
                InvokeMethodWithDefaults(motion.GetMethod("Attach", BindingFlags.NonPublic | BindingFlags.Static),
                    null, popup);
            }
            InvokeMethodWithDefaults(lifecycle.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static),
                null, popup, trigger, new Func<IInputElement>(() => initial), null);
            // Reattaching must retain the first focus callback and handlers.
            InvokeMethodWithDefaults(lifecycle.GetMethod("Attach", BindingFlags.Public | BindingFlags.Static),
                null, popup, trigger, new Func<IInputElement>(() => outside), null);
            KeyEventHandler recordEscape = (sender, args) =>
            {
                if (args.Key == Key.Escape && args.Handled) handledEscapeCount++;
            };
            surface.AddHandler(Keyboard.PreviewKeyDownEvent, recordEscape, true);
            trigger.AddHandler(Keyboard.PreviewKeyDownEvent, recordEscape, true);
        }
        else
        {
            popup.Opened += (sender, args) => popup.Dispatcher.BeginInvoke(
                DispatcherPriority.Input, new Action(() => Keyboard.Focus(initial)));
            KeyEventHandler brokenEscape = (sender, args) =>
            {
                if (args.Key != Key.Escape) return;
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
                    timer.Tick += (timerSender, timerArgs) =>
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
        trigger.Click += (sender, args) => toggle.Invoke(null, new object[] { popup });
        try
        {
            window.Show();
            window.Activate();
            pump.Invoke(null, new object[] { window.Dispatcher });
            object result = exercise.Invoke(null, new object[] { popup, trigger, initial, outside });
            Type resultType = result.GetType();
            bool cleanedAfterExercise = !popup.IsOpen;
            bool? reopenedWithInitialFocus = null;
            if (scenario == "real-close-motion")
            {
                reopenedWithInitialFocus = false;
                if (cleanedAfterExercise)
                {
                    Keyboard.Focus(outside);
                    popup.IsOpen = true;
                    pump.Invoke(null, new object[] { popup.Dispatcher });
                    reopenedWithInitialFocus = popup.IsOpen && ReferenceEquals(Keyboard.FocusedElement, initial);
                    input.GetMethod("ClosePopupForCleanup", BindingFlags.Public | BindingFlags.Static).Invoke(
                        null, new object[] { popup });
                }
            }
            return new PopupValidationContractResult
            {
                Scenario = scenario,
                EscapeReturnsFocus = (bool)resultType.GetProperty("EscapeReturnsFocus").GetValue(result),
                EscapeFromTriggerClosesAndKeepsFocus = (bool)resultType.GetProperty("EscapeFromTriggerClosesAndKeepsFocus").GetValue(result),
                TriggerSecondClickCloses = (bool)resultType.GetProperty("TriggerSecondClickCloses").GetValue(result),
                OutsideFocusPreserved = (bool)resultType.GetProperty("OutsideFocusPreserved").GetValue(result),
                HandledEscapeCount = handledEscapeCount,
                CleanedAfterExercise = cleanedAfterExercise,
                ReopenedWithInitialFocus = reopenedWithInitialFocus
            };
        }
        finally
        {
            foreach (DispatcherTimer timer in timers) timer.Stop();
            popup.IsOpen = false;
            window.Close();
            pump.Invoke(null, new object[] { window.Dispatcher });
        }
    }
}

public sealed class PopupInputObservation
{
    public string PlacementTargetType { get; set; }
    public string TemplatedParentType { get; set; }
    public string InputControlType { get; set; }
    public bool? IsDropDownOpen { get; set; }
    public string MouseCaptureType { get; set; }
    public bool MouseCaptureInPopupSource { get; set; }
    public bool? StaysOpen { get; set; }
}

public sealed class CheckBoxBindingSource : INotifyPropertyChanged
{
    private bool _isChecked;
    public event PropertyChangedEventHandler PropertyChanged;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }
    }
}

public sealed class MotionObservation
{
    public string Phase { get; set; }
    public double ElapsedMilliseconds { get; set; }
    public double[] Values { get; set; }
    public bool HasAnimation { get; set; }
    public bool? IsOpen { get; set; }
    public PopupInputObservation PopupInput { get; set; }
    public double? RenderingTimeMilliseconds { get; set; }
    public string ReusedFromPhase { get; set; }
}

public sealed class MotionSamplingWindow
{
    public string Phase { get; set; }
    public int FrameRequestCount { get; set; }
    public int RenderingCallbackCount { get; set; }
    public int FrameCount { get; set; }
    public double ElapsedMilliseconds { get; set; }
    public double? FirstRenderingTimeMilliseconds { get; set; }
    public double? LastRenderingTimeMilliseconds { get; set; }
    public List<double> RequestTimesMilliseconds { get; } = new List<double>();
    public List<MotionFrameTiming> CallbackTimes { get; } = new List<MotionFrameTiming>();
    public double GcPauseMilliseconds { get; set; }
    public bool Matched { get; set; }
}

public sealed class MotionFrameTiming
{
    public double EnteredMilliseconds { get; set; }
    public double CompletedMilliseconds { get; set; }
    public double RenderingTimeMilliseconds { get; set; }
}

public sealed class PopupPlacementEvidence
{
    public double SurfaceTop { get; set; }
    public double SurfaceBottom { get; set; }
    public double TriggerTop { get; set; }
    public double TriggerBottom { get; set; }
    // -1：弹层在触发点下方；+1：弹层在触发点上方（含 WPF 翻转）。
    public int Side { get; set; }
}

public sealed class MotionStallEvidence
{
    public string Kind { get; set; }
    public string Phase { get; set; }
    public double GapMilliseconds { get; set; }
    public double ThresholdMilliseconds { get; set; }
}

public sealed class MotionScenarioResult
{
    public string Scenario { get; set; }
    public bool Enabled { get; set; }
    public double[] TokenMilliseconds { get; set; }
    public double[] EffectiveMilliseconds { get; set; }
    public List<MotionObservation> Observations { get; } = new List<MotionObservation>();
    public List<MotionSamplingWindow> SamplingWindows { get; } = new List<MotionSamplingWindow>();
    public Dictionary<string, object> InputChecks { get; } = new Dictionary<string, object>();
    public List<string> Failures { get; } = new List<string>();
    public MotionStallEvidence Stall { get; set; }
    public List<MotionScenarioResult> StarvedAttempts { get; } = new List<MotionScenarioResult>();
    public bool SystemPreferenceUnchanged { get; set; }
    public bool PreferenceRestored { get; set; }
    public bool ResourcesRestored { get; set; }
    public bool ExpectedExceptionObserved { get; set; }
    public PopupInputObservation PopupInputBeforeOpen { get; set; }
    public bool Passed => Failures.Count == 0;
    internal Stopwatch Clock = Stopwatch.StartNew();
    internal Func<PopupInputObservation> CapturePopupInput;
}

public static class MotionValidationContractHarness
{
    private const int DeadlineMilliseconds = 300;
    private static readonly string[] DurationKeys = {
        "MotionHoverDuration", "MotionPressDuration", "MotionPopupEnterDuration",
        "MotionPopupExitDuration", "MotionIndicatorDuration", "MotionRevealExpandDuration",
        "MotionRevealCollapseDuration", "MotionWorkspaceEnterDuration", "MotionCheckTickDuration"
    };
    private static readonly double[] EnabledMilliseconds = { 120, 100, 140, 90, 160, 180, 130, 110, 100 };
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
    private static readonly string[] ResourceKeys = DurationKeys.Concat(
        new[] { "MotionEaseOut", "MotionCubicEaseOut" }).ToArray();
    private static Assembly _assembly;
    private static Application _application;
    private static object _theme;
    private static bool _applicationExitObserved;

    private static Type AppType(string name) => PopupValidationAssemblyResolver.Type(_assembly, name);

    private static bool ArgumentsMatch(ParameterInfo[] parameters, object[] args)
    {
        if (args.Length > parameters.Length) return false;
        for (int index = 0; index < parameters.Length; index++)
        {
            if (index < args.Length)
            {
                if (args[index] == null)
                {
                    if (parameters[index].ParameterType.IsValueType &&
                        Nullable.GetUnderlyingType(parameters[index].ParameterType) == null)
                        return false;
                }
                else if (!parameters[index].ParameterType.IsInstanceOfType(args[index]))
                {
                    return false;
                }
            }
            else if (!parameters[index].HasDefaultValue)
            {
                return false;
            }
        }
        return true;
    }

    private static object Invoke(Type type, object owner, string name, params object[] args)
    {
        var flags = BindingFlags.Public | BindingFlags.NonPublic |
            (owner == null ? BindingFlags.Static : BindingFlags.Instance);
        var candidates = type.GetMethods(flags).Where(candidate =>
            candidate.Name == name && ArgumentsMatch(candidate.GetParameters(), args)).ToArray();
        var method = candidates.Length == 1
            ? candidates[0]
            : candidates.Single(candidate => candidate.GetParameters().Length == args.Length);
        return PopupValidationContractHarness.InvokeMethodWithDefaults(method, owner, args);
    }

    private static string OptionalReflectionProbe(int required, string optional = "default-tag", bool flag = true) =>
        $"{required}:{optional}:{flag}";

    private static object Call(string type, string name, params object[] args) =>
        Invoke(AppType(type), null, name, args);

    private static object Property(Type type, object owner, string name) =>
        type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic |
            (owner == null ? BindingFlags.Static : BindingFlags.Instance)).GetValue(owner);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void InitializeApplication(string assemblyPath)
    {
        if (_application != null)
        {
            Require(ReferenceEquals(Application.Current, _application), "验证 Application 被替换。");
            return;
        }

        Require(Application.Current == null, "不能把动效夹具接到已有的非夹具 Application。");
        _assembly = PopupValidationAssemblyResolver.LoadProduct(assemblyPath);
        var appType = AppType("App");
        var startup = appType.GetMethod("OnStartup", BindingFlags.NonPublic | BindingFlags.Instance |
            BindingFlags.DeclaredOnly, null, new[] { typeof(object), typeof(StartupEventArgs) }, null);
        Require(startup != null, "无法确认生产 Startup 处理器，拒绝初始化资源。");
        var initialize = appType.GetMethod("InitializeComponent", BindingFlags.Public | BindingFlags.Instance);
        Require(initialize != null, "无法找到生产 App.xaml 资源入口。");
        var app = (Application)Activator.CreateInstance(appType);
        var handler = (StartupEventHandler)Delegate.CreateDelegate(typeof(StartupEventHandler), app, startup);
        try { initialize.Invoke(app, null); }
        finally { app.Startup -= handler; }
        // No App.Run / Shutdown / OnExit calls. In particular, pump only after
        // removing the handler registered by generated InitializeComponent.
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.Exit += (sender, args) => _applicationExitObserved = true;
        _application = app;
        _theme = Activator.CreateInstance(AppType("ApplicationTheme"),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, new object[] { app.Resources }, null);
        Invoke(_theme.GetType(), _theme, "Apply");
        Require(ProductionServicesAbsent(), "资源夹具意外启动了生产服务。");
    }

    private static bool ProductionServicesAbsent()
    {
        return new[] { "_options", "_logger", "_desktopWorkspace", "_floatingTrayController",
            "_instanceActivationServer", "_reminderDeliveryCoordinator", "_clockTimer" }
            .All(name => AppType("App").GetField(name, BindingFlags.NonPublic |
                BindingFlags.Instance).GetValue(_application) == null);
    }

    private static void Pump() => Call("WindowValidationInput", "Pump", _application.Dispatcher);

    // Headless CI software composition mixes 64 Hz VBlank-predicted RenderingTime
    // ticks (+15.625 ms) with forced PostRender QPC ticks that can trail the
    // preceding predicted tick by 1-3 ms (CI 46791557391, 46806630359).
    private static bool AdvancesRenderingClock(double? previousMilliseconds, double candidateMilliseconds) =>
        previousMilliseconds == null || candidateMilliseconds > previousMilliseconds.Value;

    // Rendering is raised after TimeManager.Tick and layout. A synchronous
    // RenderTargetBitmap capture is not an animation-clock tick source.
    private static MotionSamplingWindow SampleRendering(Visual visual, string phase,
        Func<RenderingEventArgs, bool> sample)
    {
        visual.Dispatcher.VerifyAccess();
        var sampling = new MotionSamplingWindow { Phase = phase };
        var gcPauseAtStart = GC.GetTotalPauseDuration();
        var watch = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer(DispatcherPriority.Send, visual.Dispatcher) {
            Interval = TimeSpan.FromMilliseconds(DeadlineMilliseconds)
        };
        // An isolated, idle HWND can wait for a channel commit longer than a
        // short transition. Request frames only while this observation is
        // active; animation values still come from real Rendering callbacks.
        var frameRequests = new DispatcherTimer(DispatcherPriority.Background, visual.Dispatcher) {
            Interval = TimeSpan.FromMilliseconds(10)
        };
        Exception failure = null;
        EventHandler expired = (sender, args) => frame.Continue = false;
        void OnRendering(object sender, EventArgs args) {
            var callbackTiming = new MotionFrameTiming {
                EnteredMilliseconds = watch.Elapsed.TotalMilliseconds,
                RenderingTimeMilliseconds = ((RenderingEventArgs)args).RenderingTime.TotalMilliseconds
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
            var rendered = (RenderingEventArgs)args;
            var time = rendered.RenderingTime.TotalMilliseconds;
            if (!AdvancesRenderingClock(sampling.LastRenderingTimeMilliseconds, time)) return;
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
            catch (Exception error) { failure = error; frame.Continue = false; }
            }
            finally { callbackTiming.CompletedMilliseconds = watch.Elapsed.TotalMilliseconds; }
        }
        EventHandler rendering = OnRendering;
        EventHandler requestFrame = (sender, args) => {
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
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return sampling;
    }

    private static void RenderTick(Visual visual)
    {
        Require(SampleRendering(visual, "fixture-first-frame", rendered => true).Matched,
            "300 ms 内没有真实 WPF Rendering 帧；不以位图捕获或 Dispatcher Pump 代替。");
    }

    private static Window ShowFixture(FrameworkElement content, double height = 260, Point? location = null)
    {
        var window = new Window {
            Title = "MinminCountdown Motion Validation Contract",
            Width = 360, Height = height, ShowInTaskbar = false,
            ShowActivated = false, Content = content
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
            Require(ProductionServicesAbsent(), "Dispatcher Pump 触发了生产启动流程。");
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
        new Point(SystemParameters.WorkArea.Left + 40, SystemParameters.WorkArea.Top + 40);

    private static Point NearWorkAreaBottom(double height) =>
        new Point(SystemParameters.WorkArea.Left + 40, SystemParameters.WorkArea.Bottom - height);

    // Popup 与 ToolTip 各有独立 HWND：只比较两个真实 HWND 上的屏幕坐标（设备像素），不跨原生根
    // 做视觉树变换。每次测量按阶段记入 InputChecks，作为定位证据。
    private static PopupPlacementEvidence MeasurePlacement(MotionScenarioResult result, string phase,
        FrameworkElement surface, FrameworkElement trigger)
    {
        Require(PresentationSource.FromVisual(surface) != null && PresentationSource.FromVisual(trigger) != null,
            phase + "：弹层或触发点没有连上真实 HWND，取不到定位证据。");
        var evidence = new PopupPlacementEvidence {
            SurfaceTop = surface.PointToScreen(new Point(0, 0)).Y,
            SurfaceBottom = surface.PointToScreen(new Point(0, surface.ActualHeight)).Y,
            TriggerTop = trigger.PointToScreen(new Point(0, 0)).Y,
            TriggerBottom = trigger.PointToScreen(new Point(0, trigger.ActualHeight)).Y
        };
        evidence.Side = evidence.SurfaceTop + evidence.SurfaceBottom <
            evidence.TriggerTop + evidence.TriggerBottom ? 1 : -1;
        result.InputChecks[phase + "Placement"] = evidence;
        return evidence;
    }

    // 从调用后的首个真实 Rendering 帧起逐帧记录，直到条件成立（含该帧）；首帧落点与单调性都由此判定。
    private static List<MotionObservation> Trajectory(MotionScenarioResult result, string phase,
        Visual visual, Func<double[]> values, Func<bool> animated, Func<double[], bool> until,
        Func<bool> isOpen = null)
    {
        var frames = new List<MotionObservation>();
        var sampling = SampleRendering(visual, phase, rendered => {
            var frame = Observe(result, phase, values, animated, isOpen, rendered, record: false);
            frames.Add(frame);
            return until(frame.Values);
        });
        result.SamplingWindows.Add(sampling);
        result.InputChecks[phase + "Frames"] = frames.Select(frame => frame.Values).ToArray();
        if (!sampling.Matched)
        {
            Observe(result, phase + "-unobserved", values, animated, isOpen);
            throw Failure(phase + "：300 ms 内未取得所需真实样本；renderedFrames=" + sampling.FrameCount +
                "；不把终态或缺帧当通过。", SamplingGap(sampling));
        }
        result.Observations.Add(frames[0]);
        if (frames.Count > 1) result.Observations.Add(frames[frames.Count - 1]);
        return frames;
    }

    // 位移逐帧单调趋向目标：每帧都落在起点与目标之间，离目标的距离不增大。
    private static bool MonotonicToward(IList<MotionObservation> frames, double start, double target,
        double tolerance)
    {
        double low = Math.Min(start, target) - tolerance, high = Math.Max(start, target) + tolerance;
        var previous = double.PositiveInfinity;
        foreach (var frame in frames)
        {
            var value = frame.Values[1];
            if (double.IsNaN(value) || value < low || value > high) return false;
            var distance = Math.Abs(target - value);
            if (distance > previous + tolerance) return false;
            previous = distance;
        }
        return true;
    }

    private static double[] ClosedRest(double offset) => new[] { 0.0, offset };

    // #244：进入从触发点一侧移入：在下方时首帧位移落在 (-4, 0]，在上方时落在 [0, +4)，之后逐帧
    // 单调趋向 0。首帧取调用后第一个可见（不透明度大于 0）的真实帧：WPF 在调用后的第一个新帧才
    // 启动时钟，那一帧仍是完全透明的起点，看不到位移。
    private static void RequireEntryFromTriggerSide(MotionScenarioResult result, string phase,
        IList<MotionObservation> frames, double offset)
    {
        var first = frames.FirstOrDefault(frame => frame.Values[0] > 0.000001);
        Require(first != null, phase + "：没有取得可见的进入帧。");
        result.InputChecks[phase + "FirstVisibleFrame"] = first.Values;
        var y = first.Values[1];
        var inRange = offset < 0 ? y > offset && y <= 0.000001 : y >= -0.000001 && y < offset;
        Require(inRange, phase + "：首个可见帧位移 " + y.ToString("R") + " 不在触发点一侧的 " +
            (offset < 0 ? "(-4, 0]" : "[0, +4)") + "。");
        Require(MonotonicToward(frames, offset, 0, 0.000001), phase + "：进入位移没有逐帧单调趋向 0。");
    }

    // 退出与进入镜像：从 0 朝触发点一侧单调收回，终点停在同一侧的偏移上。
    private static void RequireExitTowardTriggerSide(string phase, IList<MotionObservation> frames, double offset)
    {
        Require(MonotonicToward(frames, 0, offset, 0.000001), phase + "：退出位移没有朝触发点一侧单调收回。");
        Require(Math.Abs(frames[frames.Count - 1].Values[1] - offset) <= 0.000001,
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
        for (DependencyObject current = surface; current is UIElement element;
            current = VisualTreeHelper.GetParent(current))
        {
            chain.Add(new { Type = element.GetType().Name, element.Opacity,
                Animated = Animated(element, UIElement.OpacityProperty) });
        }
        return chain.ToArray();
    }

    // 只推进 Dispatcher，不阻塞渲染线程。
    private static void Settle(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, _application.Dispatcher) {
            Interval = TimeSpan.FromMilliseconds(milliseconds)
        };
        EventHandler elapsed = (sender, args) => frame.Continue = false;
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

    private static TranslateTransform Translation(FrameworkElement visual)
    {
        if (visual.RenderTransform is TranslateTransform direct) return direct;
        if (visual.RenderTransform is TransformGroup group)
            return group.Children.OfType<TranslateTransform>().LastOrDefault();
        return null;
    }

    private static ScaleTransform Scale(FrameworkElement visual)
    {
        if (visual.RenderTransform is ScaleTransform direct) return direct;
        if (visual.RenderTransform is TransformGroup group)
            return group.Children.OfType<ScaleTransform>().LastOrDefault();
        return null;
    }

    private static MotionObservation Observe(MotionScenarioResult result, string phase,
        Func<double[]> values, Func<bool> animated, Func<bool> isOpen = null,
        RenderingEventArgs rendering = null, bool record = true)
    {
        var observation = new MotionObservation {
            Phase = phase, ElapsedMilliseconds = result.Clock.Elapsed.TotalMilliseconds,
            Values = values(), HasAnimation = animated(), IsOpen = isOpen == null ? (bool?)null : isOpen(),
            PopupInput = result.CapturePopupInput?.Invoke(),
            RenderingTimeMilliseconds = rendering?.RenderingTime.TotalMilliseconds
        };
        if (record) result.Observations.Add(observation);
        return observation;
    }

    private static MotionObservation ObserveFrame(MotionScenarioResult result, string phase,
        Visual visual, Func<double[]> values, Func<bool> animated, Func<bool> isOpen = null) =>
        WaitFor(result, phase, visual, values, animated, current => true, isOpen);

    private static MotionObservation WaitFor(MotionScenarioResult result, string phase,
        Visual visual, Func<double[]> values, Func<bool> animated,
        Func<double[], bool> condition, Func<bool> isOpen = null, MotionObservation firstFrame = null)
    {
        // The caller already checked continuity. Its first real rendered frame
        // may also be the required intermediate sample; do not discard it.
        if (firstFrame?.RenderingTimeMilliseconds != null &&
            ReferenceEquals(result.Observations.LastOrDefault(), firstFrame) &&
            result.Clock.Elapsed.TotalMilliseconds - firstFrame.ElapsedMilliseconds <= DeadlineMilliseconds &&
            condition(firstFrame.Values))
        {
            var reused = new MotionObservation {
                Phase = phase, ElapsedMilliseconds = firstFrame.ElapsedMilliseconds,
                Values = firstFrame.Values.ToArray(), HasAnimation = firstFrame.HasAnimation,
                IsOpen = firstFrame.IsOpen, PopupInput = firstFrame.PopupInput,
                RenderingTimeMilliseconds = firstFrame.RenderingTimeMilliseconds,
                ReusedFromPhase = firstFrame.Phase
            };
            result.Observations.Add(reused);
            return reused;
        }
        MotionObservation observed = null;
        var sampling = SampleRendering(visual, phase, rendered => {
            var candidate = Observe(result, phase, values, animated, isOpen, rendered, record: false);
            if (!condition(candidate.Values)) return false;
            observed = candidate;
            return true;
        });
        result.SamplingWindows.Add(sampling);
        if (sampling.Matched)
        {
            result.Observations.Add(observed);
            return observed;
        }
        Observe(result, phase + "-unobserved", values, animated, isOpen);
        throw Failure(phase + "：300 ms 内未取得所需真实样本；renderedFrames=" +
            sampling.FrameCount + "；不把终态或缺帧当通过。", SamplingGap(sampling));
    }

    // Longest stretch in which a window could not see the transition: Stopwatch
    // time from the window start, between distinct rendered frames and up to the
    // deadline, or frame-clock advance between frames. A stale first-frame
    // RenderingTime followed by a regular ~16 ms tick is ignored, while a
    // delayed second frame (> 24 ms wall gap) with a frame-clock jump IS counted.
    private static double LongestFrameGap(MotionSamplingWindow sampling)
    {
        double longest = 0, entered = 0;
        double? rendering = null;
        var frames = 0;
        foreach (var callback in sampling.CallbackTimes)
        {
            if (callback.EnteredMilliseconds > DeadlineMilliseconds) break;
            if (!AdvancesRenderingClock(rendering, callback.RenderingTimeMilliseconds)) continue;
            var enteredGap = callback.EnteredMilliseconds - entered;
            longest = Math.Max(longest, enteredGap);
            if (++frames > 2 || (frames == 2 && enteredGap > SecondFrameStaleClockWallCeilingMilliseconds))
                longest = Math.Max(longest, callback.RenderingTimeMilliseconds - rendering.Value);
            entered = callback.EnteredMilliseconds;
            rendering = callback.RenderingTimeMilliseconds;
        }
        return Math.Max(longest, Math.Min(sampling.ElapsedMilliseconds, DeadlineMilliseconds) - entered);
    }

    private static MotionStallEvidence SamplingGap(MotionSamplingWindow sampling)
    {
        var gap = LongestFrameGap(sampling);
        return gap < StallGapMilliseconds ? null : new MotionStallEvidence {
            Kind = "sampling-gap", Phase = sampling.Phase,
            GapMilliseconds = gap, ThresholdMilliseconds = StallGapMilliseconds
        };
    }

    // A first frame no earlier than the whole transition cannot show continuity
    // either way; the stall starved the verdict instead of refuting it.
    private static MotionStallEvidence LateFirstFrame(MotionObservation before,
        MotionObservation after, double durationMs)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        return elapsed < durationMs ? null : new MotionStallEvidence {
            Kind = "late-first-frame", Phase = after.Phase,
            GapMilliseconds = elapsed, ThresholdMilliseconds = durationMs
        };
    }

    private static InvalidOperationException Failure(string message, MotionStallEvidence stall) =>
        stall == null ? new InvalidOperationException(message) : new MotionEvidenceStarvedException(message, stall);

    private static void Require(bool condition, string message, MotionStallEvidence stall)
    {
        if (!condition) throw Failure(message, stall);
    }

    private static bool Near(double[] actual, double[] expected, double tolerance) =>
        actual.Length == expected.Length && actual.Zip(expected, (left, right) =>
            !double.IsNaN(left) && Math.Abs(left - right) <= tolerance).All(value => value);

    private static bool Intermediate(double[] start, double[] current, double[] end)
    {
        if (start.Length != current.Length || current.Length != end.Length ||
            current.Any(value => double.IsNaN(value) || double.IsInfinity(value))) return false;
        var changed = false;
        for (int index = 0; index < start.Length; index++)
        {
            var span = end[index] - start[index];
            if (Math.Abs(span) < 0.000001) continue;
            var progress = (current[index] - start[index]) / span;
            if (progress < 0.1 || progress > 0.9) return false;
            changed = true;
        }
        return changed;
    }

    // Bound the first rendered observation by the real elapsed time and the
    // contract's quartic ease-out; a whole skipped transition is not evidence.
    private static bool Continues(MotionObservation before, MotionObservation after,
        double[] target, double durationMs, double tolerance)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        if (elapsed < 0 || elapsed >= durationMs || before.Values.Length != after.Values.Length)
            return false;
        var maximum = 1 - Math.Pow(1 - Math.Min(1, (elapsed + 1) / durationMs), 4);
        var moved = false;
        for (int index = 0; index < target.Length; index++)
        {
            var span = target[index] - before.Values[index];
            var step = after.Values[index] - before.Values[index];
            if (double.IsNaN(step) || double.IsInfinity(step)) return false;
            if (Math.Abs(span) <= tolerance)
            {
                if (Math.Abs(step) > tolerance) return false;
                continue;
            }
            if (step * Math.Sign(span) < -tolerance ||
                Math.Abs(step) > Math.Abs(span) * maximum + tolerance) return false;
            if (Math.Abs(target[index] - after.Values[index]) > tolerance) moved = true;
        }
        return moved;
    }

    // Popup调用或indicator的Loaded提交完成后，控制器已提交捕获的当前值。
    // WPF frame-clock progress is not the Stopwatch interval between these reads.
    // Require that snapshot, a live nonterminal frame in the target direction, and
    // leave each caller's subsequent real 10%-90% observation mandatory.
    private static bool ContinuesFromSnapshot(MotionObservation before, MotionObservation committed,
        MotionObservation after, double[] target, double durationMs, double tolerance)
    {
        var elapsed = after.ElapsedMilliseconds - before.ElapsedMilliseconds;
        if (committed.ElapsedMilliseconds < before.ElapsedMilliseconds ||
            after.ElapsedMilliseconds < committed.ElapsedMilliseconds ||
            elapsed < 0 || elapsed >= durationMs || !after.HasAnimation ||
            before.Values.Length != target.Length || after.Values.Length != target.Length ||
            !Near(committed.Values, before.Values, tolerance)) return false;
        var unfinished = false;
        for (int index = 0; index < target.Length; index++)
        {
            var span = target[index] - before.Values[index];
            var step = after.Values[index] - before.Values[index];
            if (double.IsNaN(span) || double.IsInfinity(span) ||
                double.IsNaN(step) || double.IsInfinity(step)) return false;
            if (Math.Abs(span) <= tolerance)
            {
                if (Math.Abs(step) > tolerance) return false;
                continue;
            }
            if (step * Math.Sign(span) < -tolerance || Math.Abs(step) > Math.Abs(span) + tolerance ||
                Math.Abs(target[index] - after.Values[index]) <= tolerance) return false;
            unfinished = true;
        }
        return unfinished;
    }

    private static bool Immediate(double[] values, double[] target, bool animated, double tolerance) =>
        !animated && Near(values, target, tolerance);

    private static MotionScenarioResult RunCase(string scenario, bool enabled,
        Action<MotionScenarioResult> exercise, bool expectedException = false)
    {
        var result = new MotionScenarioResult { Scenario = scenario, Enabled = enabled };
        var systemBefore = SystemParameters.ClientAreaAnimation;
        var saved = ResourceKeys.ToDictionary(key => key, key => _application.Resources[key]);
        IDisposable scope = null;
        try
        {
            scope = (IDisposable)Call("ApplicationTheme", "OverrideAnimationPreferenceForValidation", enabled);
            Invoke(_theme.GetType(), _theme, "Apply");
            result.TokenMilliseconds = DurationKeys.Select(key =>
                ((Duration)_application.Resources[key]).TimeSpan.TotalMilliseconds).ToArray();
            result.EffectiveMilliseconds = EnabledMilliseconds.Select(value =>
                ((TimeSpan)Call("ApplicationTheme", "GetEffectiveMotionDuration",
                    TimeSpan.FromMilliseconds(value))).TotalMilliseconds).ToArray();
            var expected = enabled ? EnabledMilliseconds : new double[EnabledMilliseconds.Length];
            Require(Near(result.TokenMilliseconds, expected, 0) &&
                Near(result.EffectiveMilliseconds, expected, 0), "token 或有效时长不符合注入模式。");
            Require(_application.Resources["MotionEaseOut"] is PowerEase easing &&
                easing.Power == 4 && easing.EasingMode == EasingMode.EaseOut,
                "生产缓动不是 quartic ease-out。");
            exercise(result);
            Require(!expectedException, "异常恢复负例没有实际抛出。");
        }
        catch (ExpectedFixtureException)
        {
            result.ExpectedExceptionObserved = expectedException;
            if (!expectedException) result.Failures.Add("意外夹具异常。");
        }
        catch (Exception error)
        {
            result.Failures.Add(error.GetType().Name + ": " + error.Message);
            result.Stall = (error as MotionEvidenceStarvedException)?.Stall;
        }
        finally
        {
            try { scope?.Dispose(); }
            catch (Exception error) { result.Failures.Add("偏好恢复失败：" + error.Message); }
            foreach (var item in saved) _application.Resources[item.Key] = item.Value;
            result.SystemPreferenceUnchanged = SystemParameters.ClientAreaAnimation == systemBefore;
            result.PreferenceRestored = !(bool)Property(AppType("ApplicationTheme"), null,
                "HasAnimationPreferenceOverrideForValidation") &&
                (bool)Property(AppType("ApplicationTheme"), null, "ClientAreaAnimationEnabled") ==
                    SystemParameters.ClientAreaAnimation;
            result.ResourcesRestored = saved.All(item => Equals(_application.Resources[item.Key], item.Value));
            if (!result.SystemPreferenceUnchanged || !result.PreferenceRestored || !result.ResourcesRestored)
                result.Failures.Add("系统偏好、输入偏好或 token 资源没有恢复。");
        }
        return result;
    }

    // Rerun a case only when its sole failure was a measured stall that left the
    // required real sample unobservable. Every attempt stays in the evidence, and
    // the verdict still comes from one complete attempt.
    private static MotionScenarioResult RunCaseWithStallRetry(string scenario, bool enabled,
        Action<MotionScenarioResult> exercise, ref int retriesLeft)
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
        result.Stall != null && result.Failures.Count == 1;

    private sealed class ExpectedFixtureException : Exception { }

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
        return new[] { (double)color.R, color.G, color.B };
    }

    // #361：高度揭示必须取真实 Rendering 帧；同步属性、仅有时钟或终态截图都不能替代这些断言。
    private static void HeightReveal(MotionScenarioResult result)
    {
        var content = new Border { Width = 180, Height = 96, Background = Brushes.White };
        var host = new Border { Visibility = Visibility.Collapsed, Child = content };
        var panel = new StackPanel { Children = { host } };
        Window window = null;
        Func<double[]> values = () => new[] { host.Visibility == Visibility.Visible ? host.ActualHeight : 0, host.Opacity };
        Func<bool> animated = () => Animated(host, FrameworkElement.HeightProperty) ||
            Animated(host, UIElement.OpacityProperty);
        Func<bool> visible = () => host.Visibility == Visibility.Visible;
        Action<bool, bool> setExpanded = (expanded, immediate) =>
            Call("HeightRevealMotion", "SetExpanded", host, expanded, immediate);
        var expandedTarget = new[] { 96.0, 1.0 };
        var collapsedTarget = new[] { 0.0, 0.0 };
        try
        {
            // 未 Loaded 的程序初始化即使没显式传 immediate，也必须直接到终态。
            setExpanded(true, false);
            Require(visible() && double.IsNaN(host.Height) && host.Opacity == 1 && !animated(),
                "height-reveal：初始化未直接写入 Auto 高度、完全不透明且无时钟的展开状态。");
            window = ShowFixture(panel);
            var initial = ObserveFrame(result, "height-reveal-initial-first-frame", host, values, animated, visible);
            Require(Immediate(initial.Values, expandedTarget, initial.HasAnimation, 0.000001) && visible(),
                "height-reveal：初始化首帧仍有活动时钟或未保持展开终态。");
            setExpanded(false, true);
            Require(!visible() && !animated(), "height-reveal：即时复位没有 Collapsed。");
            if (!result.Enabled)
            {
                setExpanded(true, false);
                var offOpen = ObserveFrame(result, "height-reveal-off-open-first-frame", host, values, animated, visible);
                Require(visible() && Immediate(offOpen.Values, expandedTarget, offOpen.HasAnimation, 0.000001),
                    "height-reveal：reduced 展开首帧不是无时钟终态。");
                setExpanded(false, false);
                var offClose = ObserveFrame(result, "height-reveal-off-close-first-frame", host, values, animated, visible);
                Require(!visible() && Immediate(offClose.Values, collapsedTarget, offClose.HasAnimation, 0.000001),
                    "height-reveal：reduced 收起首帧没有立即 Collapsed。");
                return;
            }

            setExpanded(true, false);
            var opening = Trajectory(result, "height-reveal-opening", host, values, animated,
                value => visible() && Intermediate(collapsedTarget, value, expandedTarget), visible);
            Require(opening.All(frame => frame.IsOpen == true && frame.Values[0] >= 0 && frame.Values[1] >= 0) &&
                host.ClipToBounds && opening[opening.Count - 1].Values[1] > 0,
                "height-reveal：展开过程未保持可见、非负实时高度/不透明度和裁剪。");
            var before = Observe(result, "height-reveal-close-before", values, animated, visible);
            setExpanded(false, false);
            var committed = Observe(result, "height-reveal-close-committed", values, animated, visible);
            Require(visible(), "height-reveal：收起动画开始时就提前 Collapsed。");
            var after = ObserveFrame(result, "height-reveal-close-first-frame", host, values, animated, visible);
            Require(ContinuesFromSnapshot(before, committed, after, collapsedTarget, 130, 0.002),
                "height-reveal：展开中途收起的首帧没有从实时高度和不透明度续接。",
                LateFirstFrame(before, after, 130));
            WaitFor(result, "height-reveal-closing-middle", host, values, animated,
                value => visible() && Intermediate(before.Values, value, collapsedTarget), visible, after);
            before = Observe(result, "height-reveal-reopen-before", values, animated, visible);
            setExpanded(true, false);
            committed = Observe(result, "height-reveal-reopen-committed", values, animated, visible);
            after = ObserveFrame(result, "height-reveal-reopen-first-frame", host, values, animated, visible);
            Require(ContinuesFromSnapshot(before, committed, after, expandedTarget, 180, 0.002),
                "height-reveal：收起中途展开的首帧没有从实时高度和不透明度续接。",
                LateFirstFrame(before, after, 180));
            WaitFor(result, "height-reveal-reopening-middle", host, values, animated,
                value => visible() && Intermediate(before.Values, value, expandedTarget), visible, after);
            WaitFor(result, "height-reveal-expanded-final", host, values, animated,
                value => visible() && !animated() && Near(value, expandedTarget, 0.000001), visible);
            Require(double.IsNaN(host.Height) && host.ClipToBounds,
                "height-reveal：展开完成后残留固定 Height 或撤销裁剪，后续内容可能被截断。");

            setExpanded(false, false);
            WaitFor(result, "height-reveal-collapse-final", host, values, animated,
                value => !visible() && !animated() && Near(value, collapsedTarget, 0.000001), visible);
            setExpanded(true, false);
            WaitFor(result, "height-reveal-keyboard-interrupt-before", host, values, animated,
                value => visible() && Intermediate(collapsedTarget, value, expandedTarget), visible);
            setExpanded(true, true);
            var keyboardOpen = ObserveFrame(result, "height-reveal-keyboard-open-first-frame", host, values, animated, visible);
            Require(visible() && double.IsNaN(host.Height) &&
                Immediate(keyboardOpen.Values, expandedTarget, keyboardOpen.HasAnimation, 0.000001),
                "height-reveal：键盘/即时展开首帧仍有活动时钟或固定裁剪高度。");
            setExpanded(false, true);
            var keyboardClose = ObserveFrame(result, "height-reveal-keyboard-close-first-frame", host, values, animated, visible);
            Require(!visible() && Immediate(keyboardClose.Values, collapsedTarget, keyboardClose.HasAnimation, 0.000001),
                "height-reveal：键盘/即时收起首帧仍有活动时钟或没有 Collapsed。");
        }
        finally
        {
            if (window != null)
            {
                try { setExpanded(false, true); } catch { }
                window.Close();
                Pump();
            }
        }
    }

    // #361：生产模板的真实指针/键盘/Binding 路径；对勾缩放只能由指针勾选启动。
    private static void CheckboxTick(MotionScenarioResult result)
    {
        foreach (var resourceKey in new string[] { null, "CompletionCheckBox" })
        {
            var source = new CheckBoxBindingSource { IsChecked = true };
            var check = new CheckBox {
                Content = resourceKey ?? "Shared",
                Style = resourceKey == null
                    ? (Style)_application.FindResource(typeof(CheckBox))
                    : (Style)_application.FindResource(resourceKey)
            };
            BindingOperations.SetBinding(check, ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding(nameof(CheckBoxBindingSource.IsChecked)) {
                    Source = source, Mode = BindingMode.TwoWay
                });
            var panel = new StackPanel { Children = { check } };
            Window window = null;
            System.Windows.Shapes.Path tick = null;
            var label = resourceKey ?? "shared-checkbox";
            Func<double[]> values = () => new[] { Scale(tick)?.ScaleX ?? double.NaN,
                Scale(tick)?.ScaleY ?? double.NaN };
            Func<bool> animated = () => Scale(tick) is ScaleTransform scale &&
                (Animated(scale, ScaleTransform.ScaleXProperty) || Animated(scale, ScaleTransform.ScaleYProperty));
            var target = new[] { 1.0, 1.0 };
            try
            {
                window = ShowFixture(panel);
                check.ApplyTemplate();
                tick = check.Template.FindName("Tick", check) as System.Windows.Shapes.Path;
                Require(tick != null, label + "：生产模板缺少 Tick Path。");
                var initial = ObserveFrame(result, label + "-binding-initial-first-frame", tick, values, animated);
                Require(check.IsChecked == true && tick.Visibility == Visibility.Visible &&
                    tick.RenderTransformOrigin == new Point(0.5, 0.5) &&
                    Immediate(initial.Values, target, initial.HasAnimation, 0.000001),
                    label + "：初始 Binding 勾选首帧不应有对勾动画。");
                source.IsChecked = false;
                source.IsChecked = true;
                var binding = ObserveFrame(result, label + "-binding-refresh-first-frame", tick, values, animated);
                Require(Immediate(binding.Values, target, binding.HasAnimation, 0.000001),
                    label + "：Binding 刷新首帧仍有对勾时钟。");
                source.IsChecked = false;
                if (!result.Enabled)
                {
                    PointerClick(check);
                    var off = ObserveFrame(result, label + "-off-pointer-first-frame", tick, values, animated);
                    Require(check.IsChecked == true && Immediate(off.Values, target, off.HasAnimation, 0.000001),
                        label + "：reduced 指针勾选首帧仍有对勾时钟。");
                    PointerClick(check);
                    var offUncheck = ObserveFrame(result, label + "-off-uncheck-first-frame", tick, values, animated);
                    Require(check.IsChecked == false && Immediate(offUncheck.Values, target, offUncheck.HasAnimation, 0.000001),
                        label + "：reduced 取消勾选仍有对勾时钟。");
                    continue;
                }

                window.Activate();
                Keyboard.Focus(check);
                Call("WindowValidationInput", "RaisePreviewKey", check, Key.Space, ModifierKeys.None);
                Call("WindowValidationInput", "RaiseKey", check, Key.Space, ModifierKeys.None);
                var keyboard = ObserveFrame(result, label + "-keyboard-first-frame", tick, values, animated);
                Require(check.IsChecked == true && Immediate(keyboard.Values, target, keyboard.HasAnimation, 0.000001),
                    label + "：键盘 Space 勾选首帧仍有对勾时钟。");
                Call("WindowValidationInput", "RaisePreviewKey", check, Key.Space, ModifierKeys.None);
                Call("WindowValidationInput", "RaiseKey", check, Key.Space, ModifierKeys.None);
                Require(check.IsChecked == false && !animated(), label + "：键盘取消勾选未即时复位。");

                PointerClick(check);
                var start = new[] { 0.65, 0.65 };
                var opening = Trajectory(result, label + "-pointer-tick", tick, values, animated,
                    value => check.IsChecked == true && tick.Visibility == Visibility.Visible &&
                        Intermediate(start, value, target));
                Require(opening.All(frame => frame.Values.All(value => value >= 0.649999 && value <= 1.000001)),
                    label + "：指针对勾不是中心 0.65→1.0 缩放。");
                PointerClick(check);
                var uncheck = ObserveFrame(result, label + "-pointer-uncheck-first-frame", tick, values, animated);
                Require(check.IsChecked == false && Immediate(uncheck.Values, target, uncheck.HasAnimation, 0.000001),
                    label + "：指针取消勾选首帧未即时清钟并复位。");
            }
            finally
            {
                if (window != null) { window.Close(); Pump(); }
            }
        }

        static void PointerClick(CheckBox check)
        {
            Call("WindowValidationInput", "RaisePickerPointer", check, UIElement.PreviewMouseLeftButtonDownEvent);
            var released = (bool)Call("WindowValidationInput", "RaisePickerPointer", check,
                UIElement.PreviewMouseLeftButtonUpEvent);
            Require(released, "CheckBox 原生指针 release 未被处理。");
        }
    }

    // #361：切页只给新进入工作区的 Opacity/Translate.X，方向由显式调用参数而不是输入设备嗅探决定。
    private static void WorkspaceEntry(MotionScenarioResult result)
    {
        var entering = new Border { Width = 220, Height = 100, Background = Brushes.White };
        var panel = new Grid { Children = { entering } };
        var forward = Enum.Parse(AppType("WorkspaceEntryDirection"), "Forward");
        var backward = Enum.Parse(AppType("WorkspaceEntryDirection"), "Backward");
        Action<object, bool> enter = (direction, immediate) =>
            Call("WorkspaceEntryMotion", "Enter", entering, direction, immediate);
        Func<double[]> values = () => new[] { entering.Opacity, Translation(entering)?.X ?? double.NaN };
        Func<bool> animated = () => Animated(entering, UIElement.OpacityProperty) ||
            (Translation(entering) is TranslateTransform move && Animated(move, TranslateTransform.XProperty));
        var target = new[] { 1.0, 0.0 };
        Window window = null;
        try
        {
            enter(forward, false);
            Require(Immediate(values(), target, animated(), 0.000001),
                "workspace-entry：初始化未直接到终态。");
            window = ShowFixture(panel);
            var initial = ObserveFrame(result, "workspace-entry-initial-first-frame", entering, values, animated);
            Require(Immediate(initial.Values, target, initial.HasAnimation, 0.000001),
                "workspace-entry：初始化首帧仍有活动时钟。");
            if (!result.Enabled)
            {
                enter(forward, false);
                var off = ObserveFrame(result, "workspace-entry-off-first-frame", entering, values, animated);
                Require(Immediate(off.Values, target, off.HasAnimation, 0.000001),
                    "workspace-entry：reduced 首帧仍有活动时钟。");
                return;
            }

            enter(forward, false);
            var fromRight = new[] { 0.35, 4.0 };
            var opening = Trajectory(result, "workspace-entry-forward", entering, values, animated,
                value => Intermediate(fromRight, value, target));
            Require(opening.All(frame => frame.Values[1] <= 4.000001 && frame.Values[1] >= -0.000001),
                "workspace-entry：正向进入不是从右侧 4 DIP 同向微滑。");
            var before = Observe(result, "workspace-entry-reverse-before", values, animated);
            enter(backward, false);
            var committed = Observe(result, "workspace-entry-reverse-committed", values, animated);
            var after = ObserveFrame(result, "workspace-entry-reverse-first-frame", entering, values, animated);
            Require(ContinuesFromSnapshot(before, committed, after, target, 110, 0.002),
                "workspace-entry：反向切换没有从实时 Opacity/X 续接。",
                LateFirstFrame(before, after, 110));
            WaitFor(result, "workspace-entry-reverse-final", entering, values, animated,
                value => !animated() && Near(value, target, 0.000001), firstFrame: after);

            enter(backward, false);
            var fromLeft = new[] { 0.35, -4.0 };
            var backwardOpening = Trajectory(result, "workspace-entry-backward", entering, values, animated,
                value => Intermediate(fromLeft, value, target));
            Require(backwardOpening.All(frame => frame.Values[1] >= -4.000001 && frame.Values[1] <= 0.000001),
                "workspace-entry：反向进入不是从左侧 -4 DIP 同向微滑。");
            enter(forward, true);
            var keyboard = ObserveFrame(result, "workspace-entry-keyboard-first-frame", entering, values, animated);
            Require(Immediate(keyboard.Values, target, keyboard.HasAnimation, 0.000001),
                "workspace-entry：键盘即时路径首帧仍有活动时钟。");
        }
        finally
        {
            try { enter(forward, true); } catch { }
            if (window != null) { window.Close(); Pump(); }
        }
    }

    private static void Buttons(MotionScenarioResult result)
    {
        var button = new Button { Content = "Motion fixture", Width = 140, Height = 40,
            Style = (Style)_application.FindResource("PrimaryButton") };
        var panel = new StackPanel { Children = { button } };
        Window window = null;
        FrameworkElement host = null;
        try
        {
            window = ShowFixture(panel);
            button.ApplyTemplate();
            host = (FrameworkElement)button.Template.FindName("InteractionSurface", button);
            var surface = (Border)button.Template.FindName("Surface", button);
            Require(host != null && surface != null, "PrimaryButton 生产模板缺少交互面。");
            Action<bool, bool> input = (hover, pressed) =>
                Call("MotionBehavior", "SetInputForValidation", host, hover, pressed);
            Action commit = () => _application.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
            Func<double[]> color = () => ColorValues(surface);
            Func<bool> colorClock = () => Animated(surface, Border.BackgroundProperty);
            Func<double[]> scale = () => {
                var transform = (ScaleTransform)surface.RenderTransform;
                return new[] { transform.ScaleX, transform.ScaleY };
            };
            Func<bool> scaleClock = () => {
                var transform = (ScaleTransform)surface.RenderTransform;
                return Animated(transform, ScaleTransform.ScaleXProperty) ||
                    Animated(transform, ScaleTransform.ScaleYProperty);
            };
            Func<string, double[]> expectedColor = key => {
                var value = ((SolidColorBrush)_application.FindResource(key)).Color;
                return new[] { (double)value.R, value.G, value.B };
            };
            var normal = expectedColor("MainActionBrush");
            var hoverTarget = expectedColor("MainActionHoverBrush");
            var pressedTarget = expectedColor("MainActionPressedBrush");
            var size = button.RenderSize;
            input(false, false); commit();
            WaitFor(result, "button-normal", surface, color, colorClock, value => Near(value, normal, 1));
            input(true, false); commit();
            Observe(result, "hover-immediate", color, colorClock);
            if (!result.Enabled)
            {
                Require(Immediate(color(), hoverTarget, colorClock(), 0), "off hover 未直接到目标色。");
                input(true, true); commit();
                Observe(result, "press-off", scale, scaleClock);
                Require(Immediate(scale(), new[] { 0.97, 0.97 }, scaleClock(), 0.000001) &&
                    Immediate(color(), pressedTarget, colorClock(), 0), "off press 仍有动画或目标错误。");
                input(false, false); commit();
                Observe(result, "release-off", scale, scaleClock);
                Require(Immediate(scale(), new[] { 1.0, 1.0 }, scaleClock(), 0.000001) &&
                    Immediate(color(), normal, colorClock(), 0), "off release 未直接复位。");
            }
            else
            {
                var hoverMiddle = WaitFor(result, "hover-middle", surface, color, colorClock,
                    value => Intermediate(normal, value, hoverTarget));
                var before = Observe(result, "hover-reverse-before", color, colorClock);
                input(false, false); commit();
                Observe(result, "hover-reverse-committed", color, colorClock);
                var after = ObserveFrame(result, "hover-reverse-first-frame", surface, color, colorClock);
                Require(Continues(before, after, normal, 120, 1), "hover 反转首帧未从当前颜色续接。",
                    LateFirstFrame(before, after, 120));
                WaitFor(result, "hover-reverse-middle", surface, color, colorClock,
                    value => Intermediate(before.Values, value, normal), firstFrame: after);
                input(true, true); commit();
                var pressed = WaitFor(result, "press-middle", surface, scale, scaleClock,
                    value => Intermediate(new[] { 1.0, 1.0 }, value, new[] { 0.97, 0.97 }));
                before = Observe(result, "release-before", scale, scaleClock);
                input(true, false); commit();
                Observe(result, "release-committed", scale, scaleClock);
                after = ObserveFrame(result, "release-first-frame", surface, scale, scaleClock);
                Require(Continues(before, after, new[] { 1.0, 1.0 }, 100, 0.0002),
                    "press 中断释放未从当前缩放续接。", LateFirstFrame(before, after, 100));
                WaitFor(result, "release-middle", surface, scale, scaleClock,
                    value => Intermediate(before.Values, value, new[] { 1.0, 1.0 }), firstFrame: after);
                before = Observe(result, "repress-before", scale, scaleClock);
                input(true, true); commit();
                after = ObserveFrame(result, "repress-first-frame", surface, scale, scaleClock);
                Require(Continues(before, after, new[] { 0.97, 0.97 }, 100, 0.0002),
                    "连续 press 反转未从当前缩放续接。", LateFirstFrame(before, after, 100));
                WaitFor(result, "press-final", surface, scale, scaleClock,
                    value => Near(value, new[] { 0.97, 0.97 }, 0.00001));
                input(false, false); commit();
                WaitFor(result, "release-final", surface, scale, scaleClock,
                    value => Near(value, new[] { 1.0, 1.0 }, 0.00001));
            }
            Require(button.RenderSize == size, "按钮动效改变了布局尺寸。");
        }
        finally
        {
            try
            {
                if (host != null) Call("MotionBehavior", "ClearInputForValidation", host);
                Pump();
            }
            finally { window?.Close(); Pump(); }
        }
    }

    // #361：缩放与既有 140ms 位移/淡入必须落在同一可视 Surface 上，不能以透明外槽代替。
    private static void AnchoredPopupScale(MotionScenarioResult result, bool above, bool contextMenu)
    {
        var trigger = new Button { Content = "Anchored scale", Width = 160, Height = 38,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top };
        var panel = new Grid { Children = { trigger } };
        DependencyObject owner;
        Action open;
        Action close;
        Func<bool> isOpen;
        Func<FrameworkElement> resolveVisual;
        var surface = new Border { Width = 180, Height = above ? 240 : 90, Background = Brushes.White };
        if (contextMenu)
        {
            var menu = (ContextMenu)Activator.CreateInstance(AppType("MotionContextMenu"), true);
            menu.PlacementTarget = trigger;
            menu.Placement = PlacementMode.Bottom;
            menu.Items.Add(new MenuItem { Header = "Motion" });
            Call("SharedMenuStyles", "Apply", menu);
            Call("PopupMotionBehavior", "AttachContextMenu", menu);
            owner = menu;
            open = () => Call("PopupMotionBehavior", "OpenContextMenu", menu, false);
            close = () => Call("PopupMotionBehavior", "CloseContextMenu", menu, false);
            isOpen = () => menu.IsOpen;
            resolveVisual = () => {
                menu.ApplyTemplate();
                return menu.Template?.FindName("Surface", menu) as FrameworkElement ?? menu;
            };
        }
        else
        {
            var popup = new Popup { PlacementTarget = trigger, Placement = PlacementMode.Bottom,
                Child = surface, AllowsTransparency = true };
            Call("OverlaySurfaceMaterial", "Apply", popup);
            Call("PopupMotionBehavior", "Attach", popup);
            owner = popup;
            open = () => Call("PopupMotionBehavior", "Open", popup);
            close = () => Call("PopupMotionBehavior", "Close", popup);
            isOpen = () => popup.IsOpen;
            resolveVisual = () => (FrameworkElement)Call("OverlaySurfaceMaterial", "ResolveVisibleSurface", popup);
        }

        Window window = null;
        FrameworkElement visual = null;
        var offset = above ? PopupOffset : -PopupOffset;
        var closedTarget = new[] { 0.0, offset, 0.96, 0.96 };
        var openTarget = new[] { 1.0, 0.0, 1.0, 1.0 };
        var label = (contextMenu ? "context-menu" : "popup") + (above ? "-above" : "-below");
        Func<double[]> values = () => new[] { visual.Opacity, Translation(visual)?.Y ?? double.NaN,
            Scale(visual)?.ScaleX ?? double.NaN, Scale(visual)?.ScaleY ?? double.NaN };
        Func<bool> animated = () => Animated(visual, UIElement.OpacityProperty) ||
            (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty)) ||
            (Scale(visual) is ScaleTransform scale && (Animated(scale, ScaleTransform.ScaleXProperty) ||
                Animated(scale, ScaleTransform.ScaleYProperty)));
        try
        {
            window = ShowFixture(panel, above ? 260 : 260,
                above ? NearWorkAreaBottom(260) : NearWorkAreaTop());
            open();
            visual = resolveVisual();
            Require(visual != null, label + "：没有可视 Surface。");
            if (!result.Enabled)
            {
                var offOpen = ObserveFrame(result, label + "-off-open-first-frame", visual, values, animated, isOpen);
                Require(isOpen() && Immediate(offOpen.Values, openTarget, offOpen.HasAnimation, 0.000001),
                    label + "：reduced 打开首帧仍有缩放/平移/透明度时钟或未到终态。");
                close();
                var offClose = ObserveFrame(result, label + "-off-close-first-frame", visual, values, animated, isOpen);
                Require(!isOpen() && Immediate(offClose.Values, closedTarget, offClose.HasAnimation, 0.000001),
                    label + "：reduced 关闭首帧仍有缩放时钟或静止值错误。");
                return;
            }

            var opening = Trajectory(result, label + "-opening", visual, values, animated,
                value => isOpen() && Intermediate(closedTarget, value, openTarget), isOpen);
            var origin = visual.RenderTransformOrigin;
            var expectedOrigin = above ? new Point(1, 0) : new Point(0.5, 0);
            Require(Near(new[] { origin.X, origin.Y }, new[] { expectedOrigin.X, expectedOrigin.Y }, 0),
                label + "：缩放锚点不是定位完成后的 " + expectedOrigin + "。");
            Require(MeasurePlacement(result, label + "-opened", visual, trigger).Side == (above ? 1 : -1),
                label + "：夹具实际方位与锚点断言不一致。");
            if (above)
            {
                WaitFor(result, label + "-final", visual, values, animated,
                    value => isOpen() && !animated() && Near(value, openTarget, 0.000001), isOpen);
                close();
                WaitFor(result, label + "-closed", visual, values, animated,
                    value => !isOpen() && !animated() && Near(value, closedTarget, 0.000001), isOpen);
                return;
            }

            var before = Observe(result, label + "-close-before", values, animated, isOpen);
            close();
            var committed = Observe(result, label + "-close-committed", values, animated, isOpen);
            var after = ObserveFrame(result, label + "-close-first-frame", visual, values, animated, isOpen);
            Require(ContinuesFromSnapshot(before, committed, after, closedTarget, 90, 0.002),
                label + "：打开中途关闭时缩放没有从实时值续接。", LateFirstFrame(before, after, 90));
            WaitFor(result, label + "-closing-middle", visual, values, animated,
                value => isOpen() && Intermediate(before.Values, value, closedTarget), isOpen, after);
            before = Observe(result, label + "-reopen-before", values, animated, isOpen);
            open();
            committed = Observe(result, label + "-reopen-committed", values, animated, isOpen);
            after = ObserveFrame(result, label + "-reopen-first-frame", visual, values, animated, isOpen);
            Require(ContinuesFromSnapshot(before, committed, after, openTarget, 140, 0.002),
                label + "：退出中途重开时缩放没有从实时值续接。", LateFirstFrame(before, after, 140));
            WaitFor(result, label + "-reopening-middle", visual, values, animated,
                value => isOpen() && Intermediate(before.Values, value, openTarget), isOpen, after);
            WaitFor(result, label + "-reopen-final", visual, values, animated,
                value => isOpen() && !animated() && Near(value, openTarget, 0.000001), isOpen);
        }
        finally
        {
            try
            {
                if (owner is Popup popup) Call("WindowValidationInput", "ClosePopupForCleanup", popup);
                if (owner is ContextMenu menu)
                {
                    Call("PopupMotionBehavior", "CloseContextMenu", menu, true);
                    Call("PopupMotionBehavior", "SetIsContextMenuEnabled", menu, false);
                    menu.IsOpen = false;
                }
            }
            catch (Exception error) { result.Failures.Add("锚定缩放夹具清理失败：" + error.Message); }
            finally { window?.Close(); Pump(); }
        }
    }

    private static void ExercisePopupMotion(MotionScenarioResult result, string category)
    {
        var panel = new StackPanel();
        var trigger = new Button { Content = category, Width = 160, Height = 38 };
        panel.Children.Add(trigger);
        DependencyObject owner = null;
        FrameworkElement visual = null;
        FrameworkElement inputControl = null;
        Window window = null;
        Action open = null;
        Action close = null;
        Func<bool> isOpen = null;
        // #244：夹具贴工作区顶部，四类弹层都落在触发点下方：进入从 -4 移入，退出收回 -4。
        const double offset = -PopupOffset;
        var closedRest = ClosedRest(offset);
        var openRest = new[] { 1.0, 0.0 };
        var location = NearWorkAreaTop();
        try
        {
            if (category == "calendar")
            {
                var picker = (DatePicker)Activator.CreateInstance(AppType("WpfUiDatePicker"), true);
                picker.SelectedDate = new DateTime(2026, 10, 8);
                picker.Width = 220;
                inputControl = picker;
                panel.Children.Add(picker);
                window = ShowFixture(panel, location: location); picker.ApplyTemplate();
                var popup = (Popup)picker.Template.FindName("PART_Popup", picker);
                owner = popup; visual = (FrameworkElement)Call("OverlaySurfaceMaterial", "ResolveVisibleSurface", popup);
                open = () => picker.IsDropDownOpen = true;
                close = () => picker.IsDropDownOpen = false;
                isOpen = () => popup.IsOpen;
            }
            else if (category == "combobox")
            {
                var combo = new ComboBox { Width = 220, Items = { "One", "Two" }, SelectedIndex = 0 };
                inputControl = combo;
                panel.Children.Add(combo);
                window = ShowFixture(panel, location: location); combo.ApplyTemplate();
                var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
                owner = popup; visual = (FrameworkElement)Call("OverlaySurfaceMaterial", "ResolveVisibleSurface", popup);
                open = () => combo.IsDropDownOpen = true;
                close = () => combo.IsDropDownOpen = false;
                isOpen = () => popup.IsOpen;
            }
            else if (category == "tags")
            {
                var tags = (FrameworkElement)Activator.CreateInstance(AppType("TagSelector"), true);
                inputControl = tags;
                panel.Children.Add(tags);
                window = ShowFixture(panel, location: location);
                var popup = (Popup)Property(tags.GetType(), tags, "Popup");
                owner = popup; visual = (FrameworkElement)Call("OverlaySurfaceMaterial", "ResolveVisibleSurface", popup);
                var property = tags.GetType().GetProperty("IsPopupOpen");
                open = () => property.SetValue(tags, true);
                close = () => property.SetValue(tags, false);
                isOpen = () => popup.IsOpen;
            }
            else
            {
                var tooltip = new ToolTip { Content = "Production tooltip motion", PlacementTarget = trigger,
                    Placement = PlacementMode.Bottom, Style = (Style)_application.FindResource(typeof(ToolTip)) };
                inputControl = trigger;
                owner = tooltip; visual = tooltip;
                window = ShowFixture(panel, location: location);
                open = () => Call("PopupMotionBehavior", "Open", tooltip);
                close = () => Call("PopupMotionBehavior", "Close", tooltip);
                isOpen = () => tooltip.IsOpen;
                Require((bool)Call("PopupMotionBehavior", "GetIsToolTipEnabled", tooltip),
                    "ToolTip 没有生产动效样式。");
            }
            Require(owner != null && visual != null, category + " 没有真实弹层内容。");
            // 定位证据的参照点：放置目标；没有显式目标时用模板父级。
            var sideAnchor = (owner is Popup placed
                ? placed.PlacementTarget ?? placed.TemplatedParent as UIElement
                : ((ToolTip)owner).PlacementTarget) as FrameworkElement ?? inputControl;
            result.CapturePopupInput = () => {
                var placementTarget = owner is Popup popupState
                    ? popupState.PlacementTarget : (owner as ToolTip)?.PlacementTarget;
                return new PopupInputObservation {
                    PlacementTargetType = placementTarget?.GetType().FullName,
                    TemplatedParentType = (owner as FrameworkElement)?.TemplatedParent?.GetType().FullName,
                    InputControlType = inputControl?.GetType().FullName,
                    IsDropDownOpen = inputControl is ComboBox comboState ? (bool?)comboState.IsDropDownOpen :
                        inputControl is DatePicker pickerState ? (bool?)pickerState.IsDropDownOpen : null,
                    MouseCaptureType = Mouse.Captured?.GetType().FullName,
                    MouseCaptureInPopupSource = Mouse.Captured is Visual captured &&
                        PresentationSource.FromVisual(visual) is PresentationSource popupSource &&
                        ReferenceEquals(PresentationSource.FromVisual(captured), popupSource),
                    StaysOpen = owner is Popup capturedPopup ? (bool?)capturedPopup.StaysOpen : null
                };
            };
            result.PopupInputBeforeOpen = result.CapturePopupInput();
            if (owner is Popup actualPopup)
                Require((bool)Call("PopupMotionBehavior", "IsAttached", actualPopup),
                    category + " 未附加生产动效。");
            Func<double[]> values = () => new[] { visual.Opacity, Translation(visual)?.Y ?? double.NaN };
            Func<bool> animated = () => Animated(visual, UIElement.OpacityProperty) ||
                (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            open();
            var initial = Observe(result, category + "-open-immediate", values, animated, isOpen);
            if (!result.Enabled)
            {
                Require(isOpen() && Immediate(initial.Values, openRest, animated(), 0.000001),
                    category + " off 打开不是即时终态。");
                Require(MeasurePlacement(result, category + "-off-opened", visual, sideAnchor).Side < 0,
                    category + "：夹具贴工作区顶部，弹层应落在触发点下方。");
                close();
                var closed = Observe(result, category + "-close-immediate", values, animated, isOpen);
                Require(!isOpen() && Immediate(closed.Values, closedRest, animated(), 0.000001),
                    category + " off 关闭没有即时停在触发点一侧的静止位。");
                return;
            }
            // 进入只按不透明度取到 10%-90% 的中间帧为止，位移方向交给下面的断言判定。
            var opening = Trajectory(result, category + "-opening", visual, values, animated,
                value => value[0] >= 0.1 && value[0] <= 0.9, isOpen);
            Require(MeasurePlacement(result, category + "-opened", visual, sideAnchor).Side < 0,
                category + "：夹具贴工作区顶部，弹层应落在触发点下方。");
            RequireEntryFromTriggerSide(result, category + "-opening", opening, offset);
            Require(Intermediate(closedRest, opening[opening.Count - 1].Values, openRest),
                category + " 打开中途样本不是从触发点一侧进入的 10%-90% 真实中间帧。");
            var before = Observe(result, category + "-close-before", values, animated, isOpen);
            close();
            var immediate = Observe(result, category + "-close-committed", values, animated, isOpen);
            Require(isOpen(), category + " 有动画关闭未保留当前可见弹层。");
            Require(immediate.PopupInput.IsDropDownOpen != true,
                category + " 退出期间把宿主关闭请求回写成了打开。");
            var after = ObserveFrame(result, category + "-close-first-frame", visual, values, animated, isOpen);
            Require(ContinuesFromSnapshot(before, immediate, after, closedRest, 90, 0.002),
                category + " 打开中途关闭未从当前值续接。", LateFirstFrame(before, after, 90));
            WaitFor(result, category + "-closing-middle", visual, values, animated,
                value => Intermediate(before.Values, value, closedRest), isOpen, after);
            before = Observe(result, category + "-reopen-before", values, animated, isOpen);
            open();
            immediate = Observe(result, category + "-reopen-committed", values, animated, isOpen);
            after = ObserveFrame(result, category + "-reopen-first-frame", visual, values, animated, isOpen);
            Require(ContinuesFromSnapshot(before, immediate, after, openRest, 140, 0.002),
                category + " 退出中途重开未从当前值续接。", LateFirstFrame(before, after, 140));
            WaitFor(result, category + "-reopening-middle", visual, values, animated,
                value => isOpen() && Intermediate(before.Values, value, openRest), isOpen, after);
            WaitFor(result, category + "-reopen-final", visual, values, animated,
                value => isOpen() && Near(value, openRest, 0.000001), isOpen);
            if (owner is Popup nativePopup && (inputControl is DatePicker || inputControl is ComboBox))
            {
                before = Observe(result, category + "-native-close-before", values, animated, isOpen);
                nativePopup.SetCurrentValue(Popup.IsOpenProperty, false);
                immediate = Observe(result, category + "-native-close-committed", values, animated, isOpen);
                Require(isOpen() && immediate.PopupInput.IsDropDownOpen == false,
                    category + " 原生关闭没有分离宿主请求与仍可见的退出表面。");
                after = ObserveFrame(result, category + "-native-close-first-frame", visual, values, animated, isOpen);
                Require(ContinuesFromSnapshot(before, immediate, after, closedRest, 90, 0.002),
                    category + " 原生关闭没有从当前值退出。", LateFirstFrame(before, after, 90));
                WaitFor(result, category + "-native-closing-middle", visual, values, animated,
                    value => Intermediate(before.Values, value, closedRest), isOpen, after);
                before = Observe(result, category + "-native-reopen-before", values, animated, isOpen);
                open();
                immediate = Observe(result, category + "-native-reopen-committed", values, animated, isOpen);
                after = ObserveFrame(result, category + "-native-reopen-first-frame", visual, values, animated, isOpen);
                Require(ContinuesFromSnapshot(before, immediate, after, openRest, 140, 0.002),
                    category + " 原生退出中途重开没有从当前值续接。", LateFirstFrame(before, after, 140));
                WaitFor(result, category + "-native-reopening-middle", visual, values, animated,
                    value => isOpen() && Intermediate(before.Values, value, openRest), isOpen, after);
                WaitFor(result, category + "-native-reopen-final", visual, values, animated,
                    value => isOpen() && Near(value, openRest, 0.000001), isOpen);
            }
            // Reopen at the real final animation frame, while the native hide
            // is queued. The earlier close must not win over this new request.
            close();
            var completionReopened = false;
            WaitFor(result, category + "-completion-reopen", visual, values, animated, value => {
                if (!isOpen() || animated() || !Near(value, closedRest, 0.000001)) return false;
                open();
                completionReopened = isOpen();
                return completionReopened;
            }, isOpen);
            Require(completionReopened, category + " 退出完成帧的新打开请求没有生效。");
            WaitFor(result, category + "-completion-reopen-final", visual, values, animated,
                value => isOpen() && Near(value, openRest, 0.000001), isOpen);
            result.InputChecks["CompletionReopenSurvivedQueuedClose"] = true;
            close();
            // 退出与进入镜像：从静止的 0 朝触发点一侧单调收回，HWND 拆掉后停在同一侧。
            var exit = Trajectory(result, category + "-close", visual, values, animated,
                value => !isOpen() && PresentationSource.FromVisual(visual) == null && !animated(), isOpen);
            RequireExitTowardTriggerSide(category + "-close", exit, offset);
            open();
            WaitFor(result, category + "-detach-open-final", visual, values, animated,
                value => isOpen() && Near(value, openRest, 0.000001), isOpen);
            close();
            WaitFor(result, category + "-detach-at-completion", visual, values, animated, value => {
                if (!isOpen() || animated() || !Near(value, closedRest, 0.000001)) return false;
                var popupSource = PresentationSource.FromVisual(visual);
                Call("PopupMotionBehavior", owner is ToolTip ? "SetIsToolTipEnabled" : "SetIsEnabled", owner, false);
                Require(!isOpen(), category + " 禁用行为后遗留了透明打开弹层。");
                Require(!(Mouse.Captured is Visual captured) ||
                    !ReferenceEquals(PresentationSource.FromVisual(captured), popupSource),
                    category + " 禁用行为后仍由透明弹层捕获鼠标。");
                return true;
            }, isOpen);
            WaitFor(result, category + "-detach-closed", visual, values, animated,
                value => !isOpen() && PresentationSource.FromVisual(visual) == null, isOpen);
            result.InputChecks["CompletionDetachSettledClose"] = true;
        }
        finally
        {
            result.CapturePopupInput = null;
            try
            {
                if (owner is Popup popup)
                    Call("WindowValidationInput", "ClosePopupForCleanup", popup);
                else if (owner is ToolTip tooltip)
                {
                    // Cleanup follows the recorded verdict; it is not a close observation.
                    Call("PopupMotionBehavior", "SetIsToolTipEnabled", tooltip, false);
                    tooltip.IsOpen = false;
                }
            }
            catch (Exception error) { result.Failures.Add("夹具清理失败：" + error.Message); }
            finally { window?.Close(); Pump(); }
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
        var popup = new Popup {
            PlacementTarget = trigger, Child = visual, StaysOpen = false, AllowsTransparency = true
        };
        Window window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            Call("PopupMotionBehavior", "Attach", popup);
            Func<double[]> values = () => new[] { visual.Opacity, Translation(visual)?.Y ?? double.NaN };
            Func<bool> animated = () => Animated(visual, UIElement.OpacityProperty) ||
                (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            Func<bool> isOpen = () => popup.IsOpen;
            Action open = () => Call("PopupMotionBehavior", "Open", popup);
            Action openImmediate = () => Call("PopupMotionBehavior", "Open", popup, true);
            Action close = () => Call("PopupMotionBehavior", "Close", popup);
            Action closeImmediate = () => Call("PopupMotionBehavior", "Close", popup, true);
            Func<bool> isClosing = () => (bool)Call("PopupMotionBehavior", "IsClosing", popup);
            var openTarget = new[] { 1.0, 0.0 };
            // #244：夹具贴工作区顶部，弹层在触发点下方，关闭后的静止位在 -4。
            var closedTarget = ClosedRest(-PopupOffset);
            Action<string> requireOpenedFirstFrame = phase => {
                var frame = ObserveFrame(result, phase, visual, values, animated, isOpen);
                Require(isOpen() && !isClosing() &&
                    Immediate(frame.Values, openTarget, frame.HasAnimation, 0.000001),
                    phase + "：即时打开后的首帧未到终态或仍保留动画时钟。");
                Require(MeasurePlacement(result, phase, visual, trigger).Side < 0,
                    phase + "：夹具贴工作区顶部，弹层应落在触发点下方。");
            };
            Action<string> requireClosedFirstFrame = phase => {
                var committed = !isOpen() && !isClosing();
                var frame = ObserveFrame(result, phase, visual, values, animated, isOpen);
                Require(committed && !isOpen() &&
                    Immediate(frame.Values, closedTarget, frame.HasAnimation, 0.000001),
                    phase + "：即时关闭保留了退出阶段，或首帧仍可见、仍有动画时钟。");
            };
            if (!closeVariant)
            {
                if (result.Enabled)
                {
                    open();
                    WaitFor(result, "popup-immediate-open-interrupt-before", visual, values, animated,
                        value => Intermediate(closedTarget, value, openTarget), isOpen);
                    openImmediate();
                    requireOpenedFirstFrame("popup-immediate-open-interrupt-first-frame");
                    close();
                    WaitFor(result, "popup-immediate-open-rest-before", visual, values, animated,
                        value => !isOpen() && Near(value, closedTarget, 0.000001), isOpen);
                }
                openImmediate();
                requireOpenedFirstFrame("popup-immediate-open-rest-first-frame");
                return;
            }

            open();
            WaitFor(result, "popup-immediate-close-rest-before", visual, values, animated,
                value => isOpen() && !animated() && Near(value, openTarget, 0.000001), isOpen);
            Require(MeasurePlacement(result, "popup-immediate-close-rest-before", visual, trigger).Side < 0,
                "popup-immediate-close：夹具贴工作区顶部，弹层应落在触发点下方。");
            closeImmediate();
            requireClosedFirstFrame("popup-immediate-close-rest-first-frame");
            if (!result.Enabled) return;
            open();
            WaitFor(result, "popup-immediate-close-interrupt-open", visual, values, animated,
                value => isOpen() && !animated() && Near(value, openTarget, 0.000001), isOpen);
            close();
            WaitFor(result, "popup-immediate-close-interrupt-before", visual, values, animated,
                value => Intermediate(openTarget, value, closedTarget), isOpen);
            closeImmediate();
            requireClosedFirstFrame("popup-immediate-close-interrupt-first-frame");
        }
        finally
        {
            try { Call("WindowValidationInput", "ClosePopupForCleanup", popup); }
            finally { window?.Close(); Pump(); }
        }
    }

    // #244：触发点贴工作区底部，下方放不下，由 WPF 自己把弹层与 ToolTip 翻到触发点上方。进入从 +4
    // 移入，退出朝上收回到 +4；关闭动画时直接到终态，静止位同样在上方一侧。
    private static void ExerciseFlippedPopupMotion(MotionScenarioResult result)
    {
        const double height = 260;
        const double offset = PopupOffset;
        var closedRest = ClosedRest(offset);
        var openRest = new[] { 1.0, 0.0 };
        var trigger = new Button { Content = "Flipped trigger", Width = 160, Height = 38,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        var panel = new Grid { Children = { trigger } };
        var surface = new Border { Width = 180, Height = 240, Background = Brushes.White };
        var popup = new Popup { PlacementTarget = trigger, Placement = PlacementMode.Bottom, Child = surface,
            AllowsTransparency = true };
        var tooltip = new ToolTip { Content = "Flipped production tooltip motion", PlacementTarget = trigger,
            Placement = PlacementMode.Bottom, Style = (Style)_application.FindResource(typeof(ToolTip)) };
        Window window = null;
        try
        {
            window = ShowFixture(panel, height, NearWorkAreaBottom(height));
            Call("PopupMotionBehavior", "Attach", popup);
            Require((bool)Call("PopupMotionBehavior", "GetIsToolTipEnabled", tooltip), "ToolTip 没有生产动效样式。");
            var cases = new (string Name, FrameworkElement Surface, Action Open, Action Close, Func<bool> IsOpen)[] {
                ("flipped-popup", surface, () => Call("PopupMotionBehavior", "Open", popup),
                    () => Call("PopupMotionBehavior", "Close", popup), () => popup.IsOpen),
                ("flipped-tooltip", tooltip, () => Call("PopupMotionBehavior", "Open", tooltip),
                    () => Call("PopupMotionBehavior", "Close", tooltip), () => tooltip.IsOpen)
            };
            foreach (var item in cases)
            {
                var visual = item.Surface;
                Func<double[]> values = () => new[] { visual.Opacity, Translation(visual)?.Y ?? double.NaN };
                Func<bool> animated = () => Animated(visual, UIElement.OpacityProperty) ||
                    (Translation(visual) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
                // 这里验证普通进入，先让上一个 ToolTip 的连开窗口过期。
                Settle(300);
                item.Open();
                var initial = Observe(result, item.Name + "-open-immediate", values, animated, item.IsOpen);
                if (!result.Enabled)
                {
                    Require(item.IsOpen() && Immediate(initial.Values, openRest, animated(), 0.000001),
                        item.Name + " off 打开不是即时终态。");
                }
                else
                {
                    var entry = Trajectory(result, item.Name + "-opening", visual, values, animated,
                        value => item.IsOpen() && !animated() && Near(value, openRest, 0.000001), item.IsOpen);
                    RequireEntryFromTriggerSide(result, item.Name + "-opening", entry, offset);
                    Require(entry.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                        item.Name + "：没有从触发点上方动画进入。");
                }
                var placement = MeasurePlacement(result, item.Name + "-opened", visual, trigger);
                Require(placement.Side > 0 && placement.SurfaceBottom <= placement.TriggerTop + 1,
                    item.Name + "：夹具贴工作区底部，WPF 应把弹层翻到触发点上方。");
                if (result.Enabled)
                {
                    // 翻转定位测的是普通关闭。进入完成后让隔离桌面提交打开的画面，
                    // 避免关闭时同步等待上一段的绘制。中途反转由 ExercisePopupMotion 验证。
                    Settle(250);
                    Require(item.IsOpen() && Immediate(values(), openRest, animated(), 0.000001),
                        item.Name + "：关闭前没有保持打开静止位。");
                }
                item.Close();
                if (!result.Enabled)
                {
                    var closed = Observe(result, item.Name + "-close-immediate", values, animated, item.IsOpen);
                    Require(!item.IsOpen() && Immediate(closed.Values, closedRest, animated(), 0.000001),
                        item.Name + " off 关闭没有即时停在触发点上方一侧的静止位。");
                    continue;
                }
                var exit = Trajectory(result, item.Name + "-close", visual, values, animated,
                    value => !item.IsOpen() && !animated(), item.IsOpen);
                RequireExitTowardTriggerSide(item.Name + "-close", exit, offset);
                Require(exit.Any(frame => frame.HasAnimation && Intermediate(openRest, frame.Values, closedRest)),
                    item.Name + "：没有朝触发点上方动画收回。");
            }
        }
        finally
        {
            try
            {
                Call("WindowValidationInput", "ClosePopupForCleanup", popup);
                Call("PopupMotionBehavior", "SetIsToolTipEnabled", tooltip, false);
                tooltip.IsOpen = false;
            }
            catch (Exception error) { result.Failures.Add("夹具清理失败：" + error.Message); }
            finally { window?.Close(); Pump(); }
        }
    }

    // 140 ms quartic ease-out：每个中间帧按 1-(1-t)^4 反推出的起点应一致，时长或缓动变了就会漂移。
    private static double[] ImpliedBegins(IEnumerable<MotionObservation> frames, double durationMs) =>
        frames.Where(frame => frame.HasAnimation && frame.RenderingTimeMilliseconds != null &&
                frame.Values[0] > 0.001 && frame.Values[0] < 0.999)
            .Select(frame => frame.RenderingTimeMilliseconds.Value -
                durationMs * (1 - Math.Pow(1 - frame.Values[0], 0.25)))
            .ToArray();

    // 打开的 ToolTip 从调用后的首帧起每帧都是终态（含 WPF 弹层根，不叠加系统淡入），上一个 ToolTip
    // 在这些帧里都不可见。
    private static void RequireInstantChainFrames(MotionScenarioResult result, string phase,
        ToolTip opened, ToolTip previous, Func<ToolTip, double[]> values, Func<ToolTip, bool> animated)
    {
        var frames = new List<object>();
        MotionSamplingWindow sampling = null;
        try
        {
            sampling = SampleRendering(opened, phase, rendered => {
                var index = frames.Count;
                var openedValues = values(opened);
                var openedAnimated = animated(opened);
                var rootAnimated = RootAnimated(opened);
                var openedVisible = VisibleOpacity(opened);
                var previousVisible = VisibleOpacity(previous);
                frames.Add(new {
                    RenderingTime = rendered.RenderingTime.TotalMilliseconds, Values = openedValues,
                    Animated = openedAnimated, RootAnimated = rootAnimated, Visible = openedVisible,
                    PreviousOpen = previous.IsOpen, PreviousVisible = previousVisible,
                    OpacityChain = index == 0 ? OpacityChain(opened) : null
                });
                Require(opened.IsOpen && Immediate(openedValues, new[] { 1.0, 0.0 }, openedAnimated, 0.000001),
                    phase + "：第 " + (index + 1) + " 帧不是即时终态。");
                Require(!rootAnimated && Math.Abs(openedVisible - 1) <= 0.000001,
                    phase + "：第 " + (index + 1) + " 帧叠加了系统弹层淡入，实际可见度 " + openedVisible.ToString("R") + "。");
                Require(!previous.IsOpen && previousVisible <= 0.000001,
                    phase + "：第 " + (index + 1) + " 帧两个 ToolTip 同时可见。");
                return frames.Count >= 8;
            });
        }
        finally
        {
            result.InputChecks[phase + "Frames"] = frames.ToArray();
            if (sampling != null) result.SamplingWindows.Add(sampling);
        }
        if (!sampling.Matched)
            throw Failure(phase + "：300 ms 内没有取得 8 个真实帧；renderedFrames=" + sampling.FrameCount + "。",
                SamplingGap(sampling));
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
        var openRest = new[] { 1.0, 0.0 };
        var owners = Enumerable.Range(0, 3).Select(index => new Button {
            Content = "Chain " + (char)('A' + index), Width = 96, Height = 38, Margin = new Thickness(0, 0, 12, 0)
        }).ToArray();
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var owner in owners) panel.Children.Add(owner);
        var tips = owners.Select(owner => new ToolTip {
            Content = "Chained tooltip " + owner.Content, PlacementTarget = owner, Placement = PlacementMode.Bottom,
            Style = (Style)_application.FindResource(typeof(ToolTip))
        }).ToArray();
        ToolTipService.SetBetweenShowDelay(owners[1], ChainBetweenShowDelayMilliseconds);
        ToolTipService.SetBetweenShowDelay(owners[2], 0);
        var defaultInitialShowDelay = (int)ToolTipService.InitialShowDelayProperty
            .GetMetadata(typeof(Button)).DefaultValue;
        var defaultBetweenShowDelay = (int)ToolTipService.BetweenShowDelayProperty
            .GetMetadata(typeof(Button)).DefaultValue;
        Window window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            foreach (var tip in tips)
                Require((bool)Call("PopupMotionBehavior", "GetIsToolTipEnabled", tip), "ToolTip 没有生产动效样式。");
            Func<ToolTip, double[]> valuesOf = tip => new[] { tip.Opacity, Translation(tip)?.Y ?? double.NaN };
            Func<ToolTip, bool> animatedOf = tip => Animated(tip, UIElement.OpacityProperty) ||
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
                    var frame = ObserveFrame(result, name + "-open-first-frame", tip, () => valuesOf(tip),
                        () => animatedOf(tip), () => tip.IsOpen);
                    result.InputChecks[name + "OpacityChain"] = OpacityChain(tip);
                    Require(tip.IsOpen && Immediate(frame.Values, openRest, frame.HasAnimation, 0.000001),
                        name + "：关闭动画时 ToolTip 打开后的首帧不是终态。");
                    Require(!RootAnimated(tip) && Math.Abs(VisibleOpacity(tip) - 1) <= 0.000001,
                        name + "：关闭动画时 ToolTip 仍叠加系统弹层淡入，实际可见度 " +
                        VisibleOpacity(tip).ToString("R") + "。");
                    Require(MeasurePlacement(result, name + "-opened", tip, (FrameworkElement)tip.PlacementTarget).Side < 0,
                        name + "：夹具贴工作区顶部，ToolTip 应落在触发点下方。");
                    tip.IsOpen = false;
                    var closed = Observe(result, name + "-close-immediate", () => valuesOf(tip),
                        () => animatedOf(tip), () => tip.IsOpen);
                    Require(!tip.IsOpen && Immediate(closed.Values, closedRest, closed.HasAnimation, 0.000001),
                        name + "：关闭动画时 ToolTip 关闭没有即时停在触发点一侧的静止位。");
                }
                return;
            }

            // 1. 第一个 ToolTip：140 ms quartic 进入。
            a.IsOpen = true;
            var entry = Trajectory(result, "chain-first-opening", a, () => valuesOf(a), () => animatedOf(a),
                value => a.IsOpen && Near(value, openRest, 0.000001), () => a.IsOpen);
            result.InputChecks["chain-first-openedOpacityChain"] = OpacityChain(a);
            var begins = ImpliedBegins(entry, 140);
            result.InputChecks["chain-first-openingImpliedBegins"] = begins;
            Require(begins.Length >= 2 && begins.Max() - begins.Min() <= 1,
                "第一个 ToolTip 没有按原有 140 ms quartic 动画进入。");
            Require(MeasurePlacement(result, "chain-first-opened", a, owners[0]).Side < 0,
                "夹具贴工作区顶部，ToolTip 应落在触发点下方。");

            // 2. 第一个退出到中途时打开第二个。
            a.IsOpen = false;
            WaitFor(result, "chain-first-closing-middle", a, () => valuesOf(a), () => animatedOf(a),
                value => a.IsOpen && value[0] >= 0.1 && value[0] <= 0.9, () => a.IsOpen);
            b.IsOpen = true;
            var firstEnded = Observe(result, "chain-first-after-second-open", () => valuesOf(a),
                () => animatedOf(a), () => a.IsOpen);
            var secondOpened = Observe(result, "chain-second-open-committed", () => valuesOf(b),
                () => animatedOf(b), () => b.IsOpen);
            Require(!a.IsOpen && Immediate(firstEnded.Values, closedRest, firstEnded.HasAnimation, 0.000001),
                "上一个 ToolTip 仍在退出时打开第二个，上一个的退出没有立即结束。");
            Require(b.IsOpen && Immediate(secondOpened.Values, openRest, secondOpened.HasAnimation, 0.000001),
                "上一个 ToolTip 仍在退出时打开的 ToolTip 没有即时出现。");
            RequireInstantChainFrames(result, "chain-second", b, a, valuesOf, animatedOf);

            // 3. 第二个正常退出结束后，不到第二个所有者的 BetweenShowDelay 就打开第三个；第三个所有者
            //    自己的 BetweenShowDelay 为 0，按它判定就不会连开。
            b.IsOpen = false;
            var secondExit = Trajectory(result, "chain-second-close", b, () => valuesOf(b), () => animatedOf(b),
                value => !b.IsOpen && !animatedOf(b), () => b.IsOpen);
            Require(secondExit.Any(frame => frame.HasAnimation && frame.Values[0] > 0.001 && frame.Values[0] < 0.999),
                "即时出现的 ToolTip 之后的普通关闭没有按退出动画收回。");
            var secondClosedAt = result.Clock.Elapsed.TotalMilliseconds;
            c.IsOpen = true;
            var thirdOpened = Observe(result, "chain-third-open-committed", () => valuesOf(c),
                () => animatedOf(c), () => c.IsOpen);
            result.InputChecks["chain-third-open-after-close-ms"] = thirdOpened.ElapsedMilliseconds - secondClosedAt;
            Require(thirdOpened.ElapsedMilliseconds - secondClosedAt < ChainBetweenShowDelayMilliseconds,
                "第三个 ToolTip 没有在 BetweenShowDelay 内打开，夹具无效。");
            Require(c.IsOpen && Immediate(thirdOpened.Values, openRest, thirdOpened.HasAnimation, 0.000001),
                "上一个 ToolTip 关闭后不到上一个所有者 BetweenShowDelay 就打开的 ToolTip 没有即时出现" +
                "（新所有者自己的 BetweenShowDelay 为 0）。");
            RequireInstantChainFrames(result, "chain-third", c, b, valuesOf, animatedOf);
            c.IsOpen = false;
            Trajectory(result, "chain-third-close", c, () => valuesOf(c), () => animatedOf(c),
                value => !c.IsOpen && !animatedOf(c), () => c.IsOpen);

            // 4. BetweenShowDelay 过期后第一个重新按动画进入，退出镜像收回。
            Settle(ChainBetweenShowDelayMilliseconds + 200);
            a.IsOpen = true;
            var again = Trajectory(result, "chain-first-reopening", a, () => valuesOf(a), () => animatedOf(a),
                value => a.IsOpen && Near(value, openRest, 0.000001), () => a.IsOpen);
            Require(again.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "BetweenShowDelay 过期后 ToolTip 没有恢复动画进入，连开状态卡住。");
            RequireEntryFromTriggerSide(result, "chain-first-reopening", again, offset);
            RequireEntryFromTriggerSide(result, "chain-first-opening", entry, offset);
            a.IsOpen = false;
            var exit = Trajectory(result, "chain-first-close", a, () => valuesOf(a), () => animatedOf(a),
                value => !a.IsOpen && !animatedOf(a), () => a.IsOpen);
            RequireExitTowardTriggerSide("chain-first-close", exit, offset);
            RequireExitTowardTriggerSide("chain-second-close", secondExit, offset);

            // 原有显示延迟与各所有者的 BetweenShowDelay 都没有被改写。
            result.InputChecks["chain-owner-delays"] = owners.Select(owner => new {
                InitialShowDelay = ToolTipService.GetInitialShowDelay(owner),
                BetweenShowDelay = ToolTipService.GetBetweenShowDelay(owner)
            }).ToArray();
            Require(owners.All(owner => ToolTipService.GetInitialShowDelay(owner) == defaultInitialShowDelay) &&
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
                    Call("PopupMotionBehavior", "SetIsToolTipEnabled", tip, false);
                    tip.IsOpen = false;
                }
            }
            catch (Exception error) { result.Failures.Add("夹具清理失败：" + error.Message); }
            finally { window?.Close(); Pump(); }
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
        var openRest = new[] { 1.0, 0.0 };
        var owners = new[] { "Short", "Long" }.Select(name => new Button {
            Content = name, Width = 96, Height = 38, Margin = new Thickness(0, 0, 12, 0)
        }).ToArray();
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var owner in owners) panel.Children.Add(owner);
        var tips = owners.Select(owner => new ToolTip {
            Content = "Tooltip " + owner.Content, PlacementTarget = owner, Placement = PlacementMode.Bottom,
            Style = (Style)_application.FindResource(typeof(ToolTip))
        }).ToArray();
        ToolTipService.SetBetweenShowDelay(owners[0], 0);
        ToolTipService.SetBetweenShowDelay(owners[1], ChainBetweenShowDelayMilliseconds);
        Window window = null;
        try
        {
            window = ShowFixture(panel, location: NearWorkAreaTop());
            foreach (var tip in tips)
                Require((bool)Call("PopupMotionBehavior", "GetIsToolTipEnabled", tip), "ToolTip 没有生产动效样式。");
            Func<ToolTip, double[]> valuesOf = tip => new[] { tip.Opacity, Translation(tip)?.Y ?? double.NaN };
            Func<ToolTip, bool> animatedOf = tip => Animated(tip, UIElement.OpacityProperty) ||
                (Translation(tip) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            var previous = tips[0];
            var next = tips[1];
            // 先让之前场景里关闭的 ToolTip 都过了任何所有者的 BetweenShowDelay。
            Settle(ChainBetweenShowDelayMilliseconds + 200);

            previous.IsOpen = true;
            Trajectory(result, "expired-previous-opening", previous, () => valuesOf(previous),
                () => animatedOf(previous), value => previous.IsOpen && !animatedOf(previous) && Near(value, openRest, 0.000001),
                () => previous.IsOpen);
            previous.IsOpen = false;
            Trajectory(result, "expired-previous-close", previous, () => valuesOf(previous),
                () => animatedOf(previous), value => !previous.IsOpen && !animatedOf(previous),
                () => previous.IsOpen);
            var previousClosedAt = result.Clock.Elapsed.TotalMilliseconds;

            // 上一个退出结束后约 100 ms 再打开（生产默认 BetweenShowDelay 的量级），仍远小于新所有者的
            // 1000 ms，两种理解照样分得开。退出结束后一帧之内就打开时，新 ToolTip 的进入在头几帧里会读回
            // 静止位再继续，而控制器只启动了一次进入；那与连开判定无关，不在这里测。
            Settle(100);
            next.IsOpen = true;
            var openedAfterClose = result.Clock.Elapsed.TotalMilliseconds - previousClosedAt;
            result.InputChecks["expired-next-open-after-close-ms"] = openedAfterClose;
            var entry = Trajectory(result, "expired-next-opening", next, () => valuesOf(next),
                () => animatedOf(next), value => next.IsOpen && Near(value, openRest, 0.000001), () => next.IsOpen);
            Require(openedAfterClose < ChainBetweenShowDelayMilliseconds,
                "新 ToolTip 没有在其所有者的 BetweenShowDelay 内打开，夹具无效。");
            Require(entry.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "上一个 ToolTip 所有者的 BetweenShowDelay 为 0，它退出结束之后打开的 ToolTip 却按自己所有者的 " +
                "BetweenShowDelay 即时出现。");
            Require(MeasurePlacement(result, "expired-next-opened", next, owners[1]).Side < 0,
                "夹具贴工作区顶部，ToolTip 应落在触发点下方。");
            RequireEntryFromTriggerSide(result, "expired-next-opening", entry, offset);
            next.IsOpen = false;
            var exit = Trajectory(result, "expired-next-close", next, () => valuesOf(next),
                () => animatedOf(next), value => !next.IsOpen && !animatedOf(next), () => next.IsOpen);
            RequireExitTowardTriggerSide("expired-next-close", exit, offset);

            // 刚关闭的是长延迟所有者的 ToolTip：等它的 BetweenShowDelay 过期，上一个重新按动画进入，
            // 长延迟同样会过期，连开状态没有卡住。
            Settle(ChainBetweenShowDelayMilliseconds + 200);
            previous.IsOpen = true;
            var reopened = Trajectory(result, "expired-previous-reopening", previous, () => valuesOf(previous),
                () => animatedOf(previous), value => previous.IsOpen && !animatedOf(previous) && Near(value, openRest, 0.000001),
                () => previous.IsOpen);
            Require(reopened.Any(frame => frame.HasAnimation && Intermediate(closedRest, frame.Values, openRest)),
                "长延迟所有者的 BetweenShowDelay 过期后 ToolTip 没有恢复动画进入，连开状态卡住。");
            previous.IsOpen = false;
            Trajectory(result, "expired-previous-reclose", previous, () => valuesOf(previous),
                () => animatedOf(previous), value => !previous.IsOpen && !animatedOf(previous), () => previous.IsOpen);
            Require(ToolTipService.GetBetweenShowDelay(owners[0]) == 0 &&
                ToolTipService.GetBetweenShowDelay(owners[1]) == ChainBetweenShowDelayMilliseconds,
                "ToolTip 连开改写了所有者的原有显示延迟。");
        }
        finally
        {
            try
            {
                foreach (var tip in tips)
                {
                    Call("PopupMotionBehavior", "SetIsToolTipEnabled", tip, false);
                    tip.IsOpen = false;
                }
            }
            catch (Exception error) { result.Failures.Add("夹具清理失败：" + error.Message); }
            finally { window?.Close(); Pump(); }
        }
    }

    private static void DatePickerInterruptedInput(MotionScenarioResult result, bool textTrigger)
    {
        var selected = new DateTime(2026, 10, 12);
        Func<SelectionChangedEventArgs, string> describeChange = args =>
            "[" + string.Join(",", args.RemovedItems.Cast<DateTime>().Select(date => date.ToString("yyyy-MM-dd"))) +
            "] -> [" + string.Join(",", args.AddedItems.Cast<DateTime>().Select(date => date.ToString("yyyy-MM-dd"))) + "]";
        var expectedRollback = "[" + selected.AddDays(1).ToString("yyyy-MM-dd") + "] -> [" + selected.ToString("yyyy-MM-dd") + "]";
        // Native DatePicker coercion synchronously feeds Calendar's selection
        // back into the picker. Match that notification sequence rather than
        // requiring fewer events than the unmodified framework emits.
        var nativePicker = new DatePicker { SelectedDate = selected.AddDays(1) };
        var nativeDateEvents = new List<string>();
        nativePicker.SelectedDateChanged += (sender, args) => nativeDateEvents.Add(describeChange(args));
        nativePicker.SetCurrentValue(DatePicker.SelectedDateProperty, selected);
        Require(nativeDateEvents.Count > 0 && nativeDateEvents.All(change => change == expectedRollback),
            "原生 DatePicker 日期回写对照未产生预期通知。");
        result.InputChecks["NativePickerRollbackDateEvents"] = nativeDateEvents.ToArray();
        var picker = (DatePicker)Activator.CreateInstance(AppType("WpfUiDatePicker"), true);
        picker.SelectedDate = new DateTime(2026, 10, 8);
        picker.Width = 220;
        var outside = new TextBox { Name = "OutsideInput", Text = "External focus fixture", Margin = new Thickness(0, 330, 0, 0) };
        var panel = new StackPanel { Children = { picker, outside } };
        Window window = null;
        Popup popup = null;
        IDisposable pointerState = null;
        // #244：夹具贴工作区顶部，日历在触发点下方，关闭后的静止位在 -4。
        var closedRest = ClosedRest(-PopupOffset);
        try
        {
            window = ShowFixture(panel, 500, NearWorkAreaTop());
            window.Activate();
            picker.ApplyTemplate();
            popup = (Popup)picker.Template.FindName("PART_Popup", picker);
            var calendar = (Calendar)popup.Child;
            var motionSurface = (FrameworkElement)Call("OverlaySurfaceMaterial", "ResolveVisibleSurface", popup);
            var trigger = (Control)picker.Template.FindName(textTrigger ? "PART_TextToggle" : "PART_Button", picker);
            int openedCount = 0, closedCount = 0;
            popup.Opened += (sender, args) => openedCount++;
            popup.Closed += (sender, args) => closedCount++;
            pointerState = (IDisposable)Activator.CreateInstance(AppType("WindowValidationInput+PickerPointerState"), true);
            var pointerActions = new List<object>();
            result.InputChecks["PointerActions"] = pointerActions;
            void click(Control target, bool advanceDispatcher = true)
            {
                var pressed = (bool)Call("WindowValidationInput", "RaisePickerPointer", target,
                    UIElement.PreviewMouseLeftButtonDownEvent);
                if (advanceDispatcher) Pump();
                var focusedOnPress = target.IsKeyboardFocusWithin;
                var released = (bool)Call("WindowValidationInput", "RaisePickerPointer", target,
                    UIElement.PreviewMouseLeftButtonUpEvent);
                if (advanceDispatcher) Pump();
                pointerActions.Add(new {
                    Target = target.Name, Type = target.GetType().FullName,
                    Visible = target.IsVisible, Enabled = target.IsEnabled,
                    PressHandled = pressed, ReleaseHandled = released,
                    FocusedOnPress = focusedOnPress, FocusedAfterRelease = target.IsKeyboardFocusWithin
                });
                if (target is TextBox)
                    Require(focusedOnPress && target.IsKeyboardFocusWithin, "隔离 pointer 未把焦点交给外部输入框。");
                else
                    Require(released, "隔离 pointer release 未被触发器处理：" + target.Name);
            }
            Func<double[]> values = () => new[] { motionSurface.Opacity, Translation(motionSurface)?.Y ?? double.NaN };
            Func<bool> animated = () => Animated(motionSurface, UIElement.OpacityProperty);
            Func<bool> isOpen = () => popup.IsOpen;
            Func<bool> popupCapture = () => Mouse.Captured is Visual captured &&
                PresentationSource.FromVisual(calendar) is PresentationSource popupSource &&
                ReferenceEquals(PresentationSource.FromVisual(captured), popupSource);
            // The hidden desktop has no physical cursor over the popup HWND.
            // Activate that input source, then let WPF's StaysOpen callback
            // acquire its own PopupRoot capture. Never substitute child capture.
            Action<string> activatePopupCapture = phase => {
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
                    Call("WindowValidationInput+PickerNativeInput", "SetCapture", popupSource.Handle);
                    Require((IntPtr)Call("WindowValidationInput+PickerNativeInput", "GetCapture") == popupSource.Handle,
                        "隔离日历 HWND 未能激活输入源。");
                    var point = calendar.TransformToAncestor((Visual)popupSource.RootVisual).Transform(
                        new Point(calendar.ActualWidth / 2, 1));
                    point = popupSource.CompositionTarget.TransformToDevice.Transform(point);
                    var coordinates = new IntPtr(((int)point.Y << 16) | ((int)point.X & 0xffff));
                    Call("WindowValidationInput+PickerNativeInput", "SendMessage",
                        popupSource.Handle, (uint)0x0200, IntPtr.Zero, coordinates);
                }
                finally { popup.SetCurrentValue(Popup.StaysOpenProperty, false); }
                Pump();
                result.InputChecks[phase + "SourceActivationKeptPickerState"] = picker.IsDropDownOpen && popup.IsOpen &&
                    picker.SelectedDate == selectedBeforeActivation && openedCount == openEventsBeforeActivation &&
                    closedCount == closeEventsBeforeActivation;
                Require((bool)result.InputChecks[phase + "SourceActivationKeptPickerState"],
                    "隔离输入源激活意外改变了日期或弹层开关。");
                result.InputChecks[phase + "PopupCaptureEstablished"] = popupCapture();
                Require(popupCapture(), "隔离输入源激活后未建立原生 PopupRoot 捕获。");
            };
            click(outside);
            click(trigger);
            Require(picker.IsDropDownOpen && popup.IsOpen, "真实触发器 pointer 没有打开日历。");
            WaitFor(result, "pointer-open-final", motionSurface, values, animated,
                value => isOpen() && Near(value, new[] { 1.0, 0.0 }, 0.000001), isOpen);
            Require(MeasurePlacement(result, "pointer-open-final", calendar, picker).Side < 0,
                "夹具贴工作区顶部，日历应落在触发点下方。");
            activatePopupCapture("Initial");
            result.InputChecks["CaptureBeforeEscape"] = Mouse.Captured?.GetType().FullName ?? "none";
            result.InputChecks["PopupCapturedBeforeEscape"] = popupCapture();
            Require(popupCapture(), "日历打开后未建立捕获，不能据此验证退出时释放捕获。");
            var handled = (bool)Call("WindowValidationInput", "RaisePreviewKey", calendar, Key.Escape, ModifierKeys.None);
            var closeStart = Observe(result, "pointer-escape-committed", values, animated, isOpen);
            result.InputChecks["EscapeHandled"] = handled;
            result.InputChecks["LogicalClosedWhileVisible"] = !picker.IsDropDownOpen && popup.IsOpen;
            result.InputChecks["CaptureDuringExit"] = Mouse.Captured?.GetType().FullName ?? "none";
            result.InputChecks["PopupCapturedDuringExit"] = popupCapture();
            Require(handled && !picker.IsDropDownOpen && popup.IsOpen, "Esc 未启动逻辑关闭与可见退出。");
            Require(!popupCapture(), "退出中的日历仍抓捕鼠标，下一次宿主点击不可达。");
            WaitFor(result, "pointer-escape-middle", motionSurface, values, animated,
                value => Intermediate(closeStart.Values, value, closedRest), isOpen);
            Require(popup.IsOpen && (bool)Call("PopupMotionBehavior", "IsClosing", popup),
                "重开注入前日历已完成退出，未覆盖中途重开。");
            var openedBeforeReopen = openedCount;
            var closedBeforeReopen = closedCount;
            click(trigger, false);
            result.InputChecks["PointerReopenedDuringExit"] = picker.IsDropDownOpen && popup.IsOpen;
            result.InputChecks["EscapeReopenRetainedSurface"] =
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen;
            Require(picker.IsDropDownOpen && popup.IsOpen, "退出期间真实触发器 pointer 没有重新打开日历。");
            Require(openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "Esc 后的重开已重建弹层，未覆盖同一表面的中途反向。");
            result.InputChecks["DismissPolicyRestoredAfterReopen"] = !popup.StaysOpen;
            Require(!popup.StaysOpen, "重开日历后未恢复原生外点关闭策略。");
            WaitFor(result, "pointer-reopen-final", motionSurface, values, animated,
                value => isOpen() && Near(value, new[] { 1.0, 0.0 }, 0.000001), isOpen);
            Require(openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "重开的后续真实帧出现了延迟弹层重建。");
            activatePopupCapture("Outside");
            click(outside);
            var outsideFocused = outside.IsKeyboardFocusWithin;
            result.InputChecks["OutsideFocusedBeforeClose"] = outsideFocused;
            WaitFor(result, "pointer-outside-close-final", motionSurface, values, animated,
                value => !isOpen() && Near(value, closedRest, 0.000001), isOpen);
            Pump();
            result.InputChecks["OutsideFocusPreserved"] = outside.IsKeyboardFocusWithin;
            Require(outsideFocused && outside.IsKeyboardFocusWithin,
                "Esc 被重开打断后，旧关闭标记夺走了外部输入框的焦点。");

            click(trigger);
            WaitFor(result, "selection-open-final", motionSurface, values, animated,
                value => isOpen() && Near(value, new[] { 1.0, 0.0 }, 0.000001), isOpen);
            calendar.SelectedDate = selected;
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
            Require(picker.SelectedDate == selected && !picker.IsDropDownOpen && popup.IsOpen,
                "日期选择与原生关闭没有保留新日期及退出表面。");
            Require((bool)Call("PopupMotionBehavior", "IsClosing", popup),
                "日期选择后的重开注入前已完成退出。");
            openedBeforeReopen = openedCount;
            closedBeforeReopen = closedCount;
            click(trigger, false);
            Require(picker.IsDropDownOpen, "选择日期后的退出没有被真实触发器重新打开。");
            result.InputChecks["SelectionReopenRetainedSurface"] =
                openedCount == openedBeforeReopen && closedCount == closedBeforeReopen;
            Require(openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "选择日期后的重开已重建弹层，未覆盖同一表面的中途反向。");
            WaitFor(result, "selection-reopen-final", motionSurface, values, animated,
                value => isOpen() && Near(value, new[] { 1.0, 0.0 }, 0.000001), isOpen);
            Require(openedCount == openedBeforeReopen && closedCount == closedBeforeReopen,
                "日期选择后重开的后续真实帧出现了延迟弹层重建。");
            activatePopupCapture("Selection");
            CalendarDayButton FindSelectedDay(DependencyObject root)
            {
                if (root is CalendarDayButton candidate && candidate.DataContext is DateTime date && date.Date == selected)
                    return candidate;
                for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                {
                    var found = FindSelectedDay(VisualTreeHelper.GetChild(root, index));
                    if (found != null) return found;
                }
                return null;
            }
            var selectedDay = FindSelectedDay(calendar);
            Require(selectedDay != null && selectedDay.IsVisible, "日历缺少已选日期的真实单元格。");
            Keyboard.Focus(selectedDay);
            Pump();
            Require(ReferenceEquals(Keyboard.FocusedElement, selectedDay) && selectedDay.IsKeyboardFocused,
                "Esc 前焦点未进入真实日期单元格。");
            Call("WindowValidationInput", "RaiseKey", selectedDay, Key.Right, ModifierKeys.None);
            Pump();
            var previewDate = selected.AddDays(1);
            var escapeTarget = Keyboard.FocusedElement as CalendarDayButton;
            Require(picker.SelectedDate == previewDate && escapeTarget?.DataContext is DateTime focusedDate &&
                focusedDate.Date == previewDate, "真实方向键没有进入本轮待取消的日期预选。");
            result.InputChecks["KeyboardPreviewDate"] = picker.SelectedDate?.ToString("yyyy-MM-dd");
            var pickerDateEvents = new List<string>();
            var calendarDateEvents = new List<string>();
            picker.SelectedDateChanged += (sender, args) => pickerDateEvents.Add(describeChange(args));
            calendar.SelectedDatesChanged += (sender, args) => calendarDateEvents.Add(describeChange(args));
            result.InputChecks["FinalEscapeTarget"] = Keyboard.FocusedElement.GetType().FullName;
            Require((bool)Call("WindowValidationInput", "RaisePreviewKey", escapeTarget, Key.Escape, ModifierKeys.None),
                "重新打开后 Esc 没有被生产控件处理。");
            WaitFor(result, "selection-escape-final", motionSurface, values, animated,
                value => !isOpen() && Near(value, closedRest, 0.000001), isOpen);
            result.InputChecks["SelectedDateAfterReopenEscape"] = picker.SelectedDate?.ToString("yyyy-MM-dd");
            Require(picker.SelectedDate == selected, "重新打开后的 Esc 回滚到了上一轮打开前的日期。");
            picker.CoerceValue(DatePicker.SelectedDateProperty);
            result.InputChecks["SelectionSurvivesRecoercion"] = picker.SelectedDate == selected;
            Require((bool)result.InputChecks["SelectionSurvivesRecoercion"], "再次 coercion 暴露了潜伏的旧日期基值。");
            result.InputChecks["PickerEscapeDateEvents"] = pickerDateEvents.ToArray();
            result.InputChecks["CalendarEscapeDateEvents"] = calendarDateEvents.ToArray();
            Require(pickerDateEvents.SequenceEqual(nativeDateEvents) &&
                calendarDateEvents.SequenceEqual(new[] { expectedRollback }),
                "Esc 日期通知泄露了旧日期或偏离原生回写序列。");
            picker.SelectedDate = selected.AddDays(2);
            result.InputChecks["LaterSelectionAccepted"] = picker.SelectedDate == selected.AddDays(2);
            Require((bool)result.InputChecks["LaterSelectionAccepted"], "Esc 路由结束后仍阻止正常日期修改。");
            result.InputChecks["DismissPolicyRestoredAfterClose"] = !popup.StaysOpen;
            Require(!popup.StaysOpen, "日历完成退出后未恢复外点关闭策略。");
        }
        finally
        {
            try
            {
                if (popup != null) Call("WindowValidationInput", "ClosePopupForCleanup", popup);
            }
            catch (Exception error) { result.Failures.Add("夹具清理失败：" + error.Message); }
            finally { pointerState?.Dispose(); window?.Close(); Pump(); }
        }
    }

    private static void PillIndicator(MotionScenarioResult result, bool immediateMove = false)
    {
        var root = new Grid { Width = 240, Height = 44 };
        var targets = new Canvas();
        Func<double, double, ToggleButton> target = (width, x) => {
            var surface = new FrameworkElementFactory(typeof(Border), "Surface");
            surface.SetValue(Border.MarginProperty, new Thickness(3));
            surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(19));
            var control = new ToggleButton {
                Width = width,
                Height = 44,
                Template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = surface }
            };
            Canvas.SetLeft(control, x);
            return control;
        };
        var left = target(112, 0);
        var right = target(95, 114);
        targets.Children.Add(left);
        targets.Children.Add(right);
        var layer = new Canvas();
        var indicator = new Border { Width = 1, Height = 38, CornerRadius = new CornerRadius(19) };
        layer.Children.Add(indicator);
        root.Children.Add(targets);
        root.Children.Add(layer);
        var type = AppType("SegmentIndicator");
        var controller = Activator.CreateInstance(type, BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance, null, new object[] { root, layer, indicator }, null);
        Window window = null;
        try
        {
            window = ShowFixture(root);
            left.ApplyTemplate();
            right.ApplyTemplate();
            // Surface 的 0.97 按压只影响按钮内容；底板仍须按未缩放的布局矩形取样。
            foreach (var segment in new[] { left, right })
            {
                ((Border)segment.Template.FindName("Surface", segment)).RenderTransform =
                    new ScaleTransform(0.97, 0.97);
            }
            root.UpdateLayout();
            Func<ToggleButton, double[]> targetValues = segment => {
                var bounds = segment.TransformToAncestor(root).TransformBounds(new Rect(segment.RenderSize));
                return new[] { bounds.Left + 3, bounds.Width - 6, bounds.Top + 3, bounds.Height - 6 };
            };
            var leftTarget = targetValues(left);
            var rightTarget = targetValues(right);
            Func<double[]> values = () => {
                Require(indicator.RenderTransform is TranslateTransform,
                    "滑动胶囊仍在使用 TransformGroup/ScaleTransform。");
                Require(indicator.Height == 38 && indicator.CornerRadius == new CornerRadius(19),
                    "滑动胶囊帧几何不再保持 38 DIP 高与 19 DIP 全圆角。");
                Require(Math.Abs(left.ActualWidth - 112) <= 0.75 && left.ActualHeight == 44 &&
                    Math.Abs(right.ActualWidth - 95) <= 0.75 && right.ActualHeight == 44 &&
                    Canvas.GetLeft(right) == 114,
                    "滑动胶囊重排了同级页签。left=" + left.ActualWidth.ToString("R") + "x" +
                    left.ActualHeight.ToString("R") + ", right=" + right.ActualWidth.ToString("R") +
                    "x" + right.ActualHeight.ToString("R") + ", rightX=" + Canvas.GetLeft(right).ToString("R"));
                var bounds = (Rect)Property(type, controller, "CurrentVisualBounds");
                return new[] { bounds.X, bounds.Width, bounds.Y, bounds.Height };
            };
            Func<bool> animated = () =>
                Animated(indicator, FrameworkElement.WidthProperty) ||
                Translation(indicator)?.HasAnimatedProperties == true;
            Action<FrameworkElement> move = targetElement => Invoke(type, controller, "MoveTo", targetElement);

            // 第一次可用几何不得从 1 DIP/原点播放入场动画。
            move(left);
            var initial = ObserveFrame(result, "pill-initial-first-frame", indicator, values, animated);
            Require(Immediate(initial.Values, leftTarget, initial.HasAnimation, 0.00001),
                "滑动胶囊首次显示未在首帧即时对齐。");

            if (immediateMove)
            {
                var destination = right;
                var expected = rightTarget;
                if (result.Enabled)
                {
                    move(right);
                    WaitFor(result, "pill-immediate-before", indicator, values, animated,
                        value => Intermediate(leftTarget, value, rightTarget));
                    destination = left;
                    expected = leftTarget;
                }
                Invoke(type, controller, "MoveTo", destination, true);
                var immediate = ObserveFrame(result, "pill-immediate-first-frame", indicator, values, animated);
                Require(Immediate(immediate.Values, expected, immediate.HasAnimation, 0.00001),
                    "滑动胶囊即时调用的首帧仍有 Width/Translate 动画时钟或几何偏差。");
                _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
                var afterCommit = Observe(result, "pill-immediate-after-commit", values, animated);
                Require(Immediate(afterCommit.Values, expected, afterCommit.HasAnimation, 0.00001) &&
                    (bool)Invoke(type, controller, "IsAlignedTo", destination, 0.0),
                    "滑动胶囊即时路径在 Loaded 复核后重新启动或偏离。");
                return;
            }

            move(right);
            if (!result.Enabled)
            {
                var reducedFirstFrame = ObserveFrame(
                    result, "pill-reduced-pointer-first-frame", indicator, values, animated);
                Require(Immediate(reducedFirstFrame.Values, rightTarget, reducedFirstFrame.HasAnimation, 0.00001),
                    "减弱动画下指针切换的首个 Rendering 帧未同时即时完成 Width 与 Translate。");
                _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
                var reducedAfterCommit = Observe(result, "pill-reduced-after-commit", values, animated);
                Require(Immediate(reducedAfterCommit.Values, rightTarget, reducedAfterCommit.HasAnimation, 0.00001) &&
                    (bool)Invoke(type, controller, "IsAlignedTo", right, 0.0),
                    "减弱动画下指针切换在 Loaded 复核后重新启动或偏离。");
                return;
            }
            _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
            var committed = Observe(result, "pill-right-committed", values, animated);
            WaitFor(result, "pill-middle", indicator, values, animated,
                value => Intermediate(leftTarget, value, rightTarget));
            var before = Observe(result, "pill-reverse-before", values, animated);
            move(left);
            _application.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));
            var reverseCommitted = Observe(result, "pill-reverse-committed", values, animated);
            var after = ObserveFrame(result, "pill-reverse-first-frame", indicator, values, animated);
            Require(ContinuesFromSnapshot(before, reverseCommitted, after, leftTarget, 160, 0.02),
                "滑动胶囊中途反向没有从当前 X/Width 快照折返。", LateFirstFrame(before, after, 160));
            WaitFor(result, "pill-reverse-middle", indicator, values, animated,
                value => Intermediate(before.Values, value, leftTarget), firstFrame: after);
            move(right);
            WaitFor(result, "pill-last-target", indicator, values, animated,
                value => Near(value, rightTarget, 0.00001));
            Require((bool)Invoke(type, controller, "IsAlignedTo", right, 0.01),
                "滑动胶囊终态没有在 0.01 DIP 内重合右侧 Surface。");
        }
        finally { window?.Close(); Pump(); }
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
        Window window = null;
        try
        {
            Call("PopupMotionBehavior", "SetIsEnabled", popup, true);
            window = ShowFixture(panel, location: NearWorkAreaTop());
            Func<double[]> values = () => new[] { surface.Opacity, Translation(surface)?.Y ?? double.NaN };
            Func<bool> animated = () => Animated(surface, UIElement.OpacityProperty) ||
                (Translation(surface) is TranslateTransform move && Animated(move, TranslateTransform.YProperty));
            Func<bool> isOpen = () => popup.IsOpen;
            Call("PopupMotionBehavior", "Open", popup);
            WaitFor(result, "injected-stall-popup-open-final", surface, values, animated,
                value => isOpen() && Near(value, new[] { 1.0, 0.0 }, 0.000001), isOpen);
            var before = Observe(result, "injected-stall-popup-exit-before", values, animated, isOpen);
            Call("PopupMotionBehavior", "Close", popup);
            Observe(result, "injected-stall-popup-exit-committed", values, animated, isOpen);
            var frames = 0;
            WaitFor(result, "injected-stall-popup-exit-middle", surface, values, animated, value => {
                if (frames++ == 0)
                {
                    System.Threading.Thread.Sleep(InjectedStallMilliseconds);
                    return false;
                }
                return Intermediate(before.Values, value, ClosedRest(-PopupOffset));
            }, isOpen);
        }
        finally
        {
            try
            {
                Call("PopupMotionBehavior", "SetIsEnabled", popup, false);
                popup.IsOpen = false;
            }
            finally { window?.Close(); Pump(); }
        }
    }

    private static MotionSamplingWindow SyntheticWindow(IEnumerable<int> ticks,
        Func<int, double> entered, Func<int, double> rendering)
    {
        var sampling = new MotionSamplingWindow { Phase = "synthetic", ElapsedMilliseconds = 300.4 };
        foreach (var tick in ticks)
            sampling.CallbackTimes.Add(new MotionFrameTiming {
                EnteredMilliseconds = entered(tick), CompletedMilliseconds = entered(tick),
                RenderingTimeMilliseconds = rendering(tick)
            });
        return sampling;
    }

    public static object Run(string assemblyPath)
    {
        InitializeApplication(assemblyPath);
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
                results.Add(RunCaseWithStallRetry("popup-" + category, enabled,
                    result => ExercisePopupMotion(result, category), ref stallRetriesLeft));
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
            result => DatePickerInterruptedInput(result, true), ref stallRetriesLeft));
        results.Add(RunCaseWithStallRetry("datepicker-arrow-interrupted-input", true,
            result => DatePickerInterruptedInput(result, false), ref stallRetriesLeft));
        results.Add(RunCase("override-restoration-after-exception", false,
            result => { throw new ExpectedFixtureException(); }, true));
        var injection = RunCase("stall-retry-injection", true, InjectedStall);
        var injectedStallDetected = StarvedOnly(injection) && injection.Stall.Kind == "sampling-gap" &&
            injection.Stall.GapMilliseconds >= 90;
        var syntheticStall = new MotionStallEvidence { Kind = "synthetic", Phase = "synthetic" };
        Func<MotionStallEvidence, int, MotionScenarioResult> failed = (stall, failures) => {
            var result = new MotionScenarioResult { Scenario = "synthetic", Stall = stall };
            for (var index = 0; index < failures; index++) result.Failures.Add("synthetic");
            return result;
        };
        var recoveryAttempts = 0;
        var recoveryBudget = MaxStallRetriesPerRun;
        var recovered = RunCaseWithStallRetry("stall-retry-recovery", true, result => {
            if (++recoveryAttempts == 1) throw Failure("synthetic starved sample", syntheticStall);
        }, ref recoveryBudget);
        var perScenarioBudget = MaxStallRetriesPerRun;
        var perScenarioCapped = RunCaseWithStallRetry("stall-retry-scenario-cap", true,
            result => { throw Failure("synthetic starved sample", syntheticStall); }, ref perScenarioBudget);
        var perRunBudget = 1;
        var perRunCapped = RunCaseWithStallRetry("stall-retry-run-cap", true,
            result => { throw Failure("synthetic starved sample", syntheticStall); }, ref perRunBudget);
        var stallControls = new Dictionary<string, bool> {
            // CI 38334714613 calendar-opening-middle: a stale first frame clock
            // (+50 ms) with regular callbacks still observed the band.
            ["stale-first-frame-clock-not-stall"] = SamplingGap(SyntheticWindow(
                Enumerable.Range(0, 19).Where(tick => tick != 9),
                tick => tick == 0 ? 0.4 : 4 + 15.625 * tick,
                tick => tick == 0 ? 9956.7 : 9991.2 + 15.625 * tick)) == null,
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
                    tick => tick == 4 ? 7497.6867 : 7453.6245 + 15.625 * (tick > 4 ? tick - 1 : tick))) == null,
            ["optional-parameter-reflection-defaults"] =
                Equals(Invoke(typeof(MotionValidationContractHarness), null, "OptionalReflectionProbe", 7), "7:default-tag:True") &&
                Equals(Invoke(typeof(MotionValidationContractHarness), null, "OptionalReflectionProbe", 7, "custom"), "7:custom:True") &&
                Equals(Invoke(typeof(MotionValidationContractHarness), null, "OptionalReflectionProbe", 7, "custom", false), "7:custom:False"),
            // CI 38281951585 90 ms transition: no callback for 50.9 ms after the first one.
            ["callback-gap-stall"] = SamplingGap(SyntheticWindow(Enumerable.Range(0, 17),
                tick => tick == 0 ? 0.12 : 51.05 + 15.625 * (tick - 1),
                tick => tick == 0 ? 20607.95 : 20654.82 + 15.625 * (tick - 1)))?.Kind == "sampling-gap",
            ["frame-clock-jump-stall"] = SamplingGap(SyntheticWindow(Enumerable.Range(0, 19),
                tick => 0.3 + 15.625 * tick,
                tick => 5000 + 15.625 * tick + (tick >= 6 ? 31.25 : 0))) != null,
            ["no-frame-stall"] = SamplingGap(SyntheticWindow(Enumerable.Empty<int>(),
                tick => 0, tick => 0)) != null,
            // CI 38340245943 attempt 2 hover: first reversed frame 143.8 ms later.
            ["late-first-frame-stall"] = LateFirstFrame(
                new MotionObservation { ElapsedMilliseconds = 36.81 },
                new MotionObservation { ElapsedMilliseconds = 180.60 }, 120)?.Kind == "late-first-frame",
            ["timely-first-frame-not-stall"] = LateFirstFrame(
                new MotionObservation { ElapsedMilliseconds = 10 },
                new MotionObservation { ElapsedMilliseconds = 99.9 }, 90) == null,
            ["sole-stall-retried"] = StarvedOnly(failed(syntheticStall, 1)),
            ["starved-attempt-rerun-passes"] = recovered.Passed && recovered.StarvedAttempts.Count == 1 &&
                recovered.StarvedAttempts[0].Stall == syntheticStall && recoveryBudget == MaxStallRetriesPerRun - 1,
            ["stall-with-other-failure-not-retried"] = !StarvedOnly(failed(syntheticStall, 2)),
            ["failure-without-stall-not-retried"] = !StarvedOnly(failed(null, 1)),
            ["retries-capped-per-scenario"] = !perScenarioCapped.Passed &&
                perScenarioCapped.StarvedAttempts.Count == MaxStallRetriesPerScenario &&
                perScenarioBudget == MaxStallRetriesPerRun - MaxStallRetriesPerScenario,
            ["retries-capped-per-run"] = !perRunCapped.Passed &&
                perRunCapped.StarvedAttempts.Count == 1 && perRunBudget == 0
        };
        var before = new MotionObservation { ElapsedMilliseconds = 10, Values = new[] { 0.65 } };
        var committed = new MotionObservation { ElapsedMilliseconds = 10.2, Values = new[] { 0.65 } };
        var firstFrame = new MotionObservation {
            ElapsedMilliseconds = 10.8, Values = new[] { 0.75 }, HasAnimation = true };
        var snapshotClockAdvanceAccepted = ContinuesFromSnapshot(
            new MotionObservation { ElapsedMilliseconds = 57.582, Values = new[] { 0.8365065194954957 } },
            new MotionObservation { ElapsedMilliseconds = 57.7731, Values = new[] { 0.8365065194954957 } },
            new MotionObservation {
                ElapsedMilliseconds = 58.3934, Values = new[] { 0.8814214647463753 }, HasAnimation = true },
            new[] { 1.0 }, 90, 0.002);
        // #256组合回归实测：Loaded提交保持快照，首帧墙钟仅过0.4964ms，
        // RenderingTime却前进8.4033ms；实际位移精确匹配后者的160ms quartic进度。
        var indicatorBefore = new MotionObservation {
            ElapsedMilliseconds = 222.4371,
            Values = new[] { 23.292466773414645, 83.8820777955691 } };
        var indicatorCommitted = new MotionObservation {
            ElapsedMilliseconds = 222.8585,
            Values = new[] { 23.292466773414645, 83.8820777955691 } };
        var indicatorFirstFrame = new MotionObservation {
            ElapsedMilliseconds = 222.9335,
            Values = new[] { 18.771308370159435, 83.12855139502656 }, HasAnimation = true };
        var snapshotClockControls = new Dictionary<string, bool> {
            ["popup-frame-clock-advance"] = snapshotClockAdvanceAccepted,
            ["indicator-frame-clock-advance"] = ContinuesFromSnapshot(
                indicatorBefore, indicatorCommitted, indicatorFirstFrame, new[] { 0.0, 80.0 }, 160, 0.02)
        };
        var negatives = new Dictionary<string, bool> {
            ["missing-intermediate"] = !Intermediate(new[] { 0.0 }, new[] { 1.0 }, new[] { 1.0 }),
            ["nonfinite-intermediate"] = !Intermediate(new[] { 0.0 }, new[] { double.NaN }, new[] { 1.0 }),
            ["restart-from-origin"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 11, Values = new[] { 0.0 } },
                new[] { 1.0 }, 90, 0.002),
            ["reverse-jumps-to-target"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 11, Values = new[] { 0.0 } },
                new[] { 0.0 }, 90, 0.002),
            ["whole-transition-missed"] = !Continues(before,
                new MotionObservation { ElapsedMilliseconds = 110, Values = new[] { 1.0 } },
                new[] { 1.0 }, 90, 0.002),
            ["snapshot-commit-restarts-at-origin"] = !ContinuesFromSnapshot(before,
                new MotionObservation { ElapsedMilliseconds = 10.2, Values = new[] { 0.0 } },
                firstFrame, new[] { 1.0 }, 90, 0.002),
            ["snapshot-commit-jumps-to-target"] = !ContinuesFromSnapshot(before,
                new MotionObservation { ElapsedMilliseconds = 10.2, Values = new[] { 1.0 } },
                firstFrame, new[] { 1.0 }, 90, 0.002),
            ["snapshot-frame-restarts-at-origin"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = new[] { 0.0 }, HasAnimation = true },
                new[] { 1.0 }, 90, 0.002),
            ["snapshot-frame-jumps-to-target"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = new[] { 1.0 }, HasAnimation = true },
                new[] { 1.0 }, 90, 0.002),
            ["snapshot-frame-nonfinite"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 11, Values = new[] { double.NaN }, HasAnimation = true },
                new[] { 1.0 }, 90, 0.002),
            ["snapshot-whole-transition-missed"] = !ContinuesFromSnapshot(before, committed,
                new MotionObservation { ElapsedMilliseconds = 110, Values = new[] { 0.75 }, HasAnimation = true },
                new[] { 1.0 }, 90, 0.002),
            ["off-retains-clock"] = !Immediate(new[] { 1.0 }, new[] { 1.0 }, true, 0),
            ["off-wrong-target"] = !Immediate(new[] { 0.6 }, new[] { 1.0 }, false, 0)
        };
        var startupAbsent = ProductionServicesAbsent();
        var systemUnchanged = SystemParameters.ClientAreaAnimation == systemBefore;
        return new {
            Scope = "production-WPF-rendering-events-with-fixture-inputs",
            SystemPreferenceBefore = systemBefore,
            SystemPreferenceAfter = SystemParameters.ClientAreaAnimation,
            ProductionStartupStayedInactive = startupAbsent,
            ApplicationExitNotInvoked = !_applicationExitObserved,
            DeadlineMilliseconds,
            Results = results,
            SnapshotClockAdvanceAccepted = snapshotClockControls.Values.All(value => value),
            SnapshotClockControls = snapshotClockControls,
            NegativeControls = negatives,
            StallRetry = new {
                GapThresholdMilliseconds = StallGapMilliseconds,
                MaxRetriesPerScenario = MaxStallRetriesPerScenario,
                MaxRetriesPerRun = MaxStallRetriesPerRun,
                RetriesUsed = MaxStallRetriesPerRun - stallRetriesLeft,
                InjectedStallDetected = injectedStallDetected,
                InjectedStall = injection,
                Controls = stallControls
            },
            Passed = startupAbsent && !_applicationExitObserved && systemUnchanged && results.All(result => result.Passed) &&
                snapshotClockControls.Values.All(value => value) && negatives.Values.All(value => value) &&
                injectedStallDetected && stallControls.Values.All(value => value)
        };
    }
}
