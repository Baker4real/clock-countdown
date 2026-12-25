using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal static class ApplicationValidation
{
    public static IReadOnlyDictionary<string, object?> Run(
        ValidationHostOptions options,
        string applicationRoot,
        DiagnosticLogger logger,
        ResourceDictionary resources,
        ValidationUnhandledExceptionHandler unhandledExceptions)
    {
        PrepareRuntime();
        // #211：窗口几何与工作区解析在验证全程注入确定性大工作区（96 DPI），
        // 使 864×1000 首选构图与窗口夹取与机器真实显示拓扑解耦；基线像素仍绑定
        // 生成时的显示缩放（见 DESIGN.md「视觉基线演进口径」）。
        // 几何探针在其内再注入小工作区并以栈式恢复收口。
        using var validationWorkArea = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 2560, 1600), 1, 1));
        logger.Info(
            "ValidationRenderMode " +
            $"tier=0x{RenderCapability.Tier:X} " +
            $"renderEvenWhenNoDisplayDevices={IsRenderEvenWhenNoDisplayDevicesEnabled()}");

        var settingsPath = ResolveSettingsPath(options, applicationRoot);
        MainWindow? mainWindow = null;
        FloatingWindow? floatingWindow = null;
        FloatingTrayController? floatingTrayController = null;
        HolidayCalendar? calendar = null;

        try
        {
            if (string.Equals(
                    Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_EMPTY_DAY_PROBE"),
                    "1",
                    StringComparison.Ordinal))
            {
                ValidationReport.RunEmptyDayCaptureProbe(resources, AppContext.BaseDirectory);
                return new Dictionary<string, object?>
                {
                    ["EmptyDayProbeAligned"] = true
                };
            }

            if (options.ExercisePersistenceFailures)
            {
                var persistenceWorkspace = DesktopWorkspace.Load(settingsPath);
                return ValidationReport.CreatePersistenceFailureFixture(persistenceWorkspace);
            }

            // 独立启动/生命周期校验（设置恢复窗、实例激活失败提示、状态相等性、懒加载管理窗、装饰按需解码）
            // 已并入 ValidationReport.Create 的并发静态批次并保留完全相同的 fail-closed 异常语义。
            var desktopWorkspace = DesktopWorkspace.Load(settingsPath);
            using var theme = new ApplicationTheme(resources);
            theme.Apply();
            calendar = new HolidayCalendar(applicationRoot, AppContext.BaseDirectory);
            mainWindow = new MainWindow(
                desktopWorkspace,
                logger,
                AppContext.BaseDirectory);
            mainWindow.ApplyTheme();
            floatingWindow = new FloatingWindow(
                desktopWorkspace,
                calendar,
                mainWindow,
                AppContext.BaseDirectory);
            floatingTrayController = ProductValidationProbes.CreateTrayController(
                floatingWindow,
                Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
                // Validate-only must be allowed to exercise tray transitions; this is not an acceptance gate.
                static () => true,
                foregroundInterop: null,
                openManager: () => ManagerWindowRestore.ShowPreservingState(mainWindow));
            // #213：与生产宿主相同，最小化只收起管理窗口。
            mainWindow.MinimizeToTrayRequested += (_, _) =>
                ManagerWindowRestore.HideManagerOnly(mainWindow);

            floatingWindow.ApplyTheme();

            if (options.ExerciseDispatcherFatalDiagnostic)
            {
                mainWindow.Dispatcher.BeginInvoke(
                    DispatcherPriority.Send,
                    new Action(() => throw new InvalidOperationException(
                        "Synthetic dispatcher fatal diagnostic probe.")));
                try
                {
                    WindowValidationInput.Pump(mainWindow.Dispatcher);
                }
                catch (Exception) when (unhandledExceptions.FatalExitRequested)
                {
                    // The runner-local Dispatcher handler already logged and reported
                    // the original exception; resource cleanup still owns this path.
                }
            }

            if (unhandledExceptions.FatalExitRequested)
            {
                return new Dictionary<string, object?>();
            }

            if (options.ExerciseRestoreWriteFailure)
            {
                return new Dictionary<string, object?> { ["RestoreWriteFailureProbe"] = true };
            }

            var report = ValidationReport.Create(
                mainWindow,
                floatingWindow,
                floatingTrayController,
                desktopWorkspace,
                calendar,
                theme,
                options,
                AppContext.BaseDirectory);
            return report;
        }
        finally
        {
            floatingTrayController?.Dispose();
            foreach (Window window in Application.Current.Windows.Cast<Window>().ToArray())
            {
                window.Close();
            }

            calendar?.Dispose();
            logger.Info("ValidationResourcesReleased");
        }
    }

    public static IReadOnlyDictionary<string, object?> RunSourceSmoke(
        ValidationHostOptions options,
        string applicationRoot,
        DiagnosticLogger logger,
        ResourceDictionary resources,
        ValidationUnhandledExceptionHandler unhandledExceptions)
    {
        PrepareRuntime();
        using var validationWorkArea = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 2560, 1600), 1, 1));
        var settingsPath = ResolveSettingsPath(options, applicationRoot);
        MainWindow? mainWindow = null;
        FloatingWindow? floatingWindow = null;
        FloatingTrayController? floatingTrayController = null;
        HolidayCalendar? calendar = null;
        var mainCreatedAndLoaded = false;
        var floatingCreatedAndLoaded = false;
        var mainClosed = false;
        var floatingClosed = false;
        var iconLoaded = false;
        var loadedCountdowns = -1;
        var loadedNotes = -1;
        var loadedTags = -1;

        try
        {
            var desktopWorkspace = DesktopWorkspace.Load(settingsPath);
            loadedCountdowns = desktopWorkspace.Snapshot.Settings.Countdowns.Count;
            loadedNotes = desktopWorkspace.Snapshot.Settings.Notes.Count;
            loadedTags = desktopWorkspace.Snapshot.Settings.Tags.Count;
            using var theme = new ApplicationTheme(resources);
            theme.Apply();
            calendar = new HolidayCalendar(applicationRoot, AppContext.BaseDirectory);
            mainWindow = new MainWindow(
                desktopWorkspace,
                logger,
                AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            mainWindow.ApplyTheme();
            floatingWindow = new FloatingWindow(
                desktopWorkspace,
                calendar,
                mainWindow,
                AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                Opacity = 1
            };
            floatingTrayController = ProductValidationProbes.CreateTrayController(
                floatingWindow,
                Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
                static () => true,
                foregroundInterop: null,
                openManager: () => ManagerWindowRestore.ShowPreservingState(mainWindow));
            mainWindow.MinimizeToTrayRequested += (_, _) =>
                ManagerWindowRestore.HideManagerOnly(mainWindow);
            floatingWindow.ApplyTheme();

            mainWindow.Closed += (_, _) => mainClosed = true;
            floatingWindow.Closed += (_, _) => floatingClosed = true;

            mainWindow.Show();
            WindowValidationInput.Pump(mainWindow.Dispatcher);
            mainWindow.UpdateLayout();
            floatingWindow.Show();
            WindowValidationInput.Pump(floatingWindow.Dispatcher);
            floatingWindow.UpdateLayout();
            floatingWindow.Reanchor();
            WindowValidationInput.Pump(floatingWindow.Dispatcher);

            mainCreatedAndLoaded = mainWindow.IsLoaded && mainWindow.Content is FrameworkElement;
            floatingCreatedAndLoaded = floatingWindow.IsLoaded && floatingWindow.Content is FrameworkElement;
            iconLoaded = mainWindow.Icon is not null;

            if (unhandledExceptions.FatalExitRequested)
            {
                return new Dictionary<string, object?>();
            }

            floatingWindow.Close();
            mainWindow.Close();
            WindowValidationInput.Pump(Application.Current.Dispatcher);
        }
        finally
        {
            floatingTrayController?.Dispose();
            foreach (Window window in Application.Current.Windows.Cast<Window>().ToArray())
            {
                window.Close();
            }

            calendar?.Dispose();
            logger.Info("ValidationResourcesReleased");
        }

        var valid = mainCreatedAndLoaded &&
                    floatingCreatedAndLoaded &&
                    mainClosed &&
                    floatingClosed &&
                    iconLoaded &&
                    loadedCountdowns == 0 &&
                    loadedNotes == 0 &&
                    loadedTags == 0 &&
                    !unhandledExceptions.FatalExitRequested;
        if (!valid)
        {
            throw new InvalidOperationException(
                $"源码空设置双窗冒烟未通过：mainLoaded={mainCreatedAndLoaded}, floatingLoaded={floatingCreatedAndLoaded}, " +
                $"mainClosed={mainClosed}, floatingClosed={floatingClosed}, iconLoaded={iconLoaded}, " +
                $"counts={loadedCountdowns}/{loadedNotes}/{loadedTags}。");
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Valid"] = true,
            ["Mode"] = "SourceSmoke",
            ["MainWindowCreatedAndClosed"] = mainCreatedAndLoaded && mainClosed,
            ["FloatingWindowCreatedAndClosed"] = floatingCreatedAndLoaded && floatingClosed,
            ["LoadedCountdowns"] = loadedCountdowns,
            ["LoadedNotes"] = loadedNotes,
            ["LoadedTags"] = loadedTags,
            ["WindowIconLoaded"] = iconLoaded
        };
    }

    private const string RenderEvenWhenNoDisplayDevicesSwitch =
        "Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable";

    internal static void PrepareRuntime(bool allowUnisolatedOverride = true)
    {
        // Isolated Win32 desktops do not provide a composited DWM surface for
        // WPF's default hardware renderer. Validation captures must still
        // produce pixels, while normal application startup keeps its default.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        // Set before the first MediaContext is created; unattended sessions can
        // otherwise skip all rendering when Windows reports no display device.
        AppContext.SetSwitch(RenderEvenWhenNoDisplayDevicesSwitch, true);
        EnsureIsolatedValidationDesktop(allowUnisolatedOverride);
    }

    internal static App InitializeValidationApp()
    {
        var app = new App();
        var productionStartup = typeof(App).GetMethod(
            "OnStartup",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
            binder: null,
            types: [typeof(object), typeof(StartupEventArgs)],
            modifiers: null)
            ?.CreateDelegate<StartupEventHandler>(app)
            ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
        try
        {
            app.InitializeComponent();
        }
        finally
        {
            // App.xaml 的 Startup 事件接线只服务生产宿主；独立验证宿主加载资源后立即解除它，避免误进生产启动。
            app.Startup -= productionStartup;
        }

        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        return app;
    }

    internal static Guid VerifyProductAssemblyIdentity(Guid? expectedAppMvid)
    {
        var actualMvid = typeof(MainWindow).Assembly.ManifestModule.ModuleVersionId;
        if (expectedAppMvid is { } expected && expected != actualMvid)
        {
            throw new InvalidOperationException(
                $"候选产品程序集身份不匹配：期望 MinminCountdown MVID={expected:D}，实际编译期验证程序内嵌 MVID={actualMvid:D}。请先运行与候选程序集匹配的 Build / IncrementalBuild。");
        }

        return actualMvid;
    }

    internal static void EnsureIsolatedValidationDesktop(bool allowUnisolatedOverride = true)
    {
        if (allowUnisolatedOverride &&
            string.Equals(
                Environment.GetEnvironmentVariable("MINMIN_SUITE_ALLOW_UNISOLATED"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var desktopName = IsolatedValidationDesktop.GetCurrentName();
        if (desktopName.Equals("MinminSuiteIso", StringComparison.Ordinal) ||
            (desktopName.StartsWith("MinminSuiteIso-", StringComparison.Ordinal) &&
             desktopName.Length > "MinminSuiteIso-".Length &&
             char.IsLetter(desktopName["MinminSuiteIso-".Length])))
        {
            return;
        }

        throw new InvalidOperationException(
            "拒绝在用户桌面直跑窗口验证（当前桌面='" + desktopName +
            "'）。请经 tools/Invoke-CountdownSuiteLowImpact.ps1 运行；用户正在用电脑时禁止 -AllowUnisolatedDesktop。");
    }

    private static class IsolatedValidationDesktop
    {
        private const int UoiName = 2;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetThreadDesktop(uint threadId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetUserObjectInformationW(
            IntPtr handle,
            int index,
            StringBuilder info,
            int maxLength,
            out uint lengthNeeded);

        internal static string GetCurrentName()
        {
            var handle = GetThreadDesktop(GetCurrentThreadId());
            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    "GetThreadDesktop 失败 error=" + Marshal.GetLastWin32Error());
            }

            var builder = new StringBuilder(256);
            if (!GetUserObjectInformationW(handle, UoiName, builder, 256, out _))
            {
                throw new InvalidOperationException(
                    "GetUserObjectInformationW 失败 error=" + Marshal.GetLastWin32Error());
            }

            return builder.ToString();
        }
    }

    internal static bool IsRenderEvenWhenNoDisplayDevicesEnabled() =>
        AppContext.TryGetSwitch(RenderEvenWhenNoDisplayDevicesSwitch, out var enabled) && enabled;

    internal static string ResolveSettingsPath(ValidationHostOptions options, string applicationRoot)
    {
        var settingsPath = options.SettingsFile ??
                           throw new ArgumentException(
                               "--validate-only 必须显式指定 --settings-file。");
        var resolvedSettingsPath = Path.GetFullPath(settingsPath);
        var rootSettingsPath = Path.GetFullPath(Path.Combine(applicationRoot, "settings.json"));
        if (string.Equals(
                resolvedSettingsPath,
                rootSettingsPath,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "--validate-only 拒绝使用应用根 settings.json；请指定唯一临时设置文件。");
        }

        return resolvedSettingsPath;
    }
}
