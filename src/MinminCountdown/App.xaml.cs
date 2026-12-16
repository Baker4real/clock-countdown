using System.Text;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown;

// TextBoxBase copies Padding to PART_ContentHost after every template application.
// The shared template consumes that value once as Margin; clear the copied host value
// after the current template/layout pass, including controls first shown while collapsed.
internal static class TextBoxContentHostPaddingPolicy
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(TextBoxContentHostPaddingPolicy),
        new FrameworkPropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject target, bool value) =>
        target.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject target) =>
        (bool)target.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not ScrollViewer host || args.NewValue is not true) return;
        ScheduleClear(host);
        host.Loaded += (_, _) => ScheduleClear(host);
        host.LayoutUpdated += (_, _) =>
        {
            if (host.Padding != default) ScheduleClear(host);
        };
    }

    private static void ScheduleClear(ScrollViewer host)
    {
        host.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
        {
            if (host.Padding != default) host.Padding = default;
        }));
    }
}

public sealed partial class App : Application
{
    static App()
    {
        TextBoxBase.IsReadOnlyProperty.OverrideMetadata(
            typeof(DatePickerTextBox),
            new FrameworkPropertyMetadata(true));
        KeyboardFocusPolicy.RegisterClassHandlers();
        SharedWindowIcon.RegisterClassHandlers();
    }

    private readonly CancellationTokenSource _shutdownCancellation = new();
    private HostOptions? _options;
    private DiagnosticLogger? _logger;
    private DesktopWorkspace? _desktopWorkspace;
    private ApplicationTheme? _theme;
    private HolidayCalendar? _calendar;
    private ManagerWindowLifecycle? _managerLifecycle;
    private MainWindow? _mainWindow;
    private FloatingWindow? _floatingWindow;
    private FloatingTrayController? _floatingTrayController;
    private ReminderDeliveryCoordinator? _reminderDeliveryCoordinator;
    private SingleInstanceMutexLease? _singleInstanceLease;
    private InstanceActivationServer? _instanceActivationServer;
    private InstanceActivationScope? _instanceActivationScope;
    private DispatcherTimer? _clockTimer;
    private DispatcherTimer? _testExitTimer;
    private string? _applicationRoot;
    private bool _activationTestStateApplied;
    private int _activationCallbackFailureInjected;
    private bool _runtimeReceiptWritten;
    private bool _firstFrameWorkStarted;
    private bool _floatingWindowClosed;
    private bool _shuttingDown;
    private bool _exitConfirmationOpen;

    internal DiagnosticLogger? DiagnosticLogger => _logger;

    private void OnStartup(object sender, StartupEventArgs eventArgs)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var exitCode = 1;
        try
        {
            // #272：只读设置等价命令不得初始化色板、日志、单实例或任何窗口。
            if (SettingsEquivalenceCommand.IsRequested(eventArgs.Args))
            {
                exitCode = SettingsEquivalenceCommand.Run(eventArgs.Args);
                Shutdown(exitCode);
                return;
            }

            // #278：无界面设置迁移命令同样在色板、日志、单实例和窗口之前返回。
            if (SettingsMigrationCommand.IsRequested(eventArgs.Args))
            {
                exitCode = SettingsMigrationCommand.Run(eventArgs.Args);
                Shutdown(exitCode);
                return;
            }

            // 启动提示也可能持续打开，和工作区共用同一套实时系统配色与动画偏好。
            _theme = new ApplicationTheme(Resources);
            _theme.Apply();
            _options = HostOptions.Parse(eventArgs.Args);
            _applicationRoot = ApplicationPaths.ResolveApplicationRoot();
            var diagnosticPath = _options.DiagnosticLogPath ??
                                 Path.Combine(_applicationRoot, "logs", "application.jsonl");
            _logger = new DiagnosticLogger(diagnosticPath);
            _logger.Info("ProcessStarted");

            var settingsPath = _options.SettingsFile ??
                               Path.Combine(_applicationRoot, "settings.json");
            _instanceActivationScope = InstanceActivationScope.Create(_applicationRoot, settingsPath);
            _singleInstanceLease = SingleInstanceMutex.TryAcquire(_applicationRoot, settingsPath);
            if (_singleInstanceLease is null)
            {
                var activation = InstanceActivationClient.SendOnce(
                    _instanceActivationScope,
                    TimeSpan.FromSeconds(3));
                _logger.Activation(
                    activation.Outcome switch
                    {
                        InstanceActivationClientOutcome.Succeeded => "InstanceActivationSucceeded",
                        InstanceActivationClientOutcome.TimedOut => "InstanceActivationTimedOut",
                        InstanceActivationClientOutcome.ProtocolMismatch => "InstanceActivationProtocolMismatch",
                        InstanceActivationClientOutcome.ListenerFailed => "InstanceActivationListenerFailed",
                        _ => "InstanceActivationRejected"
                    },
                    new ActivationDiagnostic(
                        activation.ScopeId,
                        activation.RequestId,
                        activation.Outcome.ToString(),
                        activation.ServerProcessId,
                        activation.ForegroundPermissionGranted));
                Shutdown(InstanceActivationFailureWindow.CompleteSecondaryStartup(activation.Outcome));
                return;
            }

            _instanceActivationServer = new InstanceActivationServer(
                _instanceActivationScope,
                HandleInstanceActivation,
                _options.ActivationListenerBehavior,
                LogInstanceActivationRequestReceived,
                LogInstanceActivationListenerFailure);

            _desktopWorkspace = DesktopWorkspace.Load(
                settingsPath,
                chooseRecovery: ShowSettingsRecoveryPrompt);
            var desktopWorkspace = _desktopWorkspace;
            // #275：随包资源（节假日数据、图标、图片资产）都从程序目录读取，用户数据留在应用根目录。
            var calendar = new HolidayCalendar(_applicationRoot, AppContext.BaseDirectory);
            _calendar = calendar;
            var logger = _logger ??
                         throw new InvalidOperationException("诊断日志尚未初始化。");
            var managerLifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(desktopWorkspace, calendar, logger, AppContext.BaseDirectory),
                AttachManagerWindow);
            _managerLifecycle = managerLifecycle;
            _reminderDeliveryCoordinator = new ReminderDeliveryCoordinator(
                desktopWorkspace,
                _logger,
                (sourceKind, sourceId) => managerLifecycle.OpenReminderSource(sourceKind, sourceId),
                () =>
                {
                    var center = new ReminderCenterWindow(_floatingWindow, _logger, assetRoot: AppContext.BaseDirectory);
                    SharedWindowIcon.ApplyTo(center);
                    return center;
                });
            _floatingWindow = new FloatingWindow(
                desktopWorkspace,
                _calendar,
                _managerLifecycle,
                AppContext.BaseDirectory,
                deferAssets: true);

            desktopWorkspace.PersistMigrationIfNeeded();
            StartInteractiveHost();
            return;
        }
        catch (SettingsRecoveryDeclinedException exception)
        {
            _logger?.Info("SettingsRecoveryDeclinedExit");
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            exitCode = 1;
        }
        catch (SettingsRecoveryException exception)
        {
            _logger?.Warning("SettingsRecoveryAborted");
            SettingsRecoveryFailurePresentation.TryPresent(
                exception,
                SettingsRecoveryWindow.ShowFailure);
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            exitCode = 1;
        }
        catch (Exception exception)
        {
            _logger?.Error("FatalUnhandledException", exception);
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            exitCode = 1;
        }

        Shutdown(exitCode);
    }

    private SettingsRecoveryDecision ShowSettingsRecoveryPrompt(SettingsRecoveryPrompt prompt)
    {
        _logger?.Info("SettingsRecoveryOffered");
        var decision = SettingsRecoveryWindow.Choose(prompt);
        _logger?.Info(decision == SettingsRecoveryDecision.RecoverBackup
            ? "SettingsRecoveryApproved"
            : "SettingsRecoveryDeclined");
        return decision;
    }

    private Task<InstanceActivationHandlingResult> HandleInstanceActivation(
        string requestId,
        CancellationToken cancellationToken)
    {
        if (_options?.ActivationListenerBehavior == InstanceActivationListenerBehavior.CallbackFailureOnce &&
            Interlocked.Exchange(ref _activationCallbackFailureInjected, 1) == 0)
        {
            return Task.FromException<InstanceActivationHandlingResult>(
                new InvalidOperationException("Synthetic activation callback failure."));
        }

        if (Dispatcher.CheckAccess())
        {
            return Task.FromResult(HandleInstanceActivationCore(requestId));
        }

        return Dispatcher.InvokeAsync(
            () => HandleInstanceActivationCore(requestId),
            DispatcherPriority.Send,
            cancellationToken).Task;
    }

    private InstanceActivationHandlingResult HandleInstanceActivationCore(string requestId)
    {
        if (_floatingTrayController is null ||
            _instanceActivationScope is null ||
            _shuttingDown)
        {
            return new InstanceActivationHandlingResult(
                false,
                "Unavailable",
                "Unavailable",
                0,
                0,
                false,
                false,
                false,
                false);
        }

        var stateBefore = _floatingTrayController.ActivationState;
        var mainWindowVisibleBefore = _mainWindow?.IsVisible == true;
        var managerStateBefore = _mainWindow?.CaptureInstanceActivationState();
        var activated = _floatingTrayController.RestoreAndActivateFromExternalRequest();
        var managerStatePreserved = _mainWindow is null ||
            managerStateBefore == _mainWindow.CaptureInstanceActivationState();
        var result = new InstanceActivationHandlingResult(
            activated,
            stateBefore,
            _floatingTrayController.ActivationState,
            _floatingTrayController.InteractiveFloatingWindowCount,
            _floatingTrayController.ForegroundWindowHandle,
            _floatingTrayController.FloatingWindowIsActive,
            mainWindowVisibleBefore,
            _mainWindow?.IsVisible == true,
            managerStatePreserved);
        _logger?.Activation(
            "InstanceActivationHandled",
            new ActivationDiagnostic(
                _instanceActivationScope.ScopeId,
                requestId,
                activated ? "Activated" : "Rejected",
                StateBefore: result.StateBefore,
                StateAfter: result.StateAfter,
                InteractiveFloatingWindowCount: result.InteractiveFloatingWindowCount,
                ForegroundWindowHandle: result.ForegroundWindowHandle,
                FloatingWindowIsActive: result.FloatingWindowIsActive,
                MainWindowVisibleBefore: result.MainWindowVisibleBefore,
                MainWindowVisibleAfter: result.MainWindowVisibleAfter,
                ManagerStatePreserved: result.ManagerStatePreserved));
        return result;
    }

    private void LogInstanceActivationRequestReceived(string requestId)
    {
        if (_instanceActivationScope is null)
        {
            return;
        }

        _logger?.Activation(
            "InstanceActivationRequestReceived",
            new ActivationDiagnostic(
                _instanceActivationScope.ScopeId,
                requestId,
                "Received"));
    }

    private void LogInstanceActivationListenerFailure()
    {
        if (_instanceActivationScope is null)
        {
            return;
        }

        _logger?.Activation(
            "InstanceActivationListenerFailed",
            new ActivationDiagnostic(
                _instanceActivationScope.ScopeId,
                null,
                "ListenerFailed"));
    }

    private void AttachManagerWindow(MainWindow window)
    {
        SharedWindowIcon.ApplyTo(window);
        window.ApplyTheme();

        window.CloseRequested += (_, _) => window.Hide();
        // #213：管理窗口最小化只收起管理窗口，不把悬浮窗一起收进托盘。
        window.MinimizeToTrayRequested += (_, _) => ManagerWindowRestore.HideManagerOnly(window);
        window.Closing += (_, eventArgs) =>
        {
            if (_shuttingDown)
            {
                return;
            }

            eventArgs.Cancel = true;
            window.Hide();
        };

        _mainWindow = window;
    }

    private void StartInteractiveHost()
    {
        if (_managerLifecycle is null ||
            _floatingWindow is null ||
            _desktopWorkspace is null ||
            _calendar is null ||
            _theme is null ||
            _applicationRoot is null)
        {
            throw new InvalidOperationException("应用宿主尚未初始化。");
        }

        AttachFloatingWindow(_floatingWindow);
        _floatingWindow.ExitRequested += (_, _) => ShutdownInteractiveHost();
        _floatingWindow.Show();
    }

    private void AttachFloatingWindow(FloatingWindow window)
    {
        SharedWindowIcon.ApplyTo(window);
        // #213：Alt+F4 与标题栏关闭走同一条退出确认；取消时不关掉最后一扇窗。
        FloatingWindowCloseBridge.Attach(
            window,
            () => ShutdownInteractiveHost(),
            () => _shuttingDown);
        window.Closed += (_, _) =>
        {
            // 外部关闭后的旧实例可能迟于替换实例收到 Closed；它不能再改变新实例的状态。
            if (!ReferenceEquals(window, _floatingWindow))
            {
                return;
            }

            _floatingWindowClosed = true;
            if (!_shuttingDown)
            {
                ShutdownAfterExternalClose();
            }
        };
        window.ContentRendered += OnFloatingContentRendered;
    }

    private void WriteFirstFloatingFrameReady()
    {
        if (_runtimeReceiptWritten ||
            _applicationRoot is null ||
            _options is null)
        {
            return;
        }

        if (_options.ActivationTestState is InstanceActivationTestState.Tray)
        {
            EnsureFloatingTrayController();
        }

        ApplyInstanceActivationTestState();
        RuntimeProtocol.WriteWindowReady(
            Path.Combine(_applicationRoot, "runtime-status.json"),
            "Pending");
        _runtimeReceiptWritten = true;
        _logger?.Info("WindowReady");
    }

    private void EnsureFloatingTrayController()
    {
        if (_floatingTrayController is not null ||
            _floatingWindow is null ||
            _applicationRoot is null)
        {
            return;
        }

        // Unattended process tests still exercise the real window lifecycle, but
        // isolated desktops and SSH sessions may have no Shell notification area.
        var attachShellNotifyIcon = _options?.ExitAfterReadyForTest != true ||
                                    TrayIconHost.IsShellHostAvailable;
        if (!attachShellNotifyIcon)
        {
            _logger?.Info("TestTrayHostWithoutShell");
        }

        _floatingTrayController = new FloatingTrayController(
            _floatingWindow,
            Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
            () => !_shuttingDown,
            foregroundInterop: null,
            attachShellNotifyIcon: attachShellNotifyIcon,
            openManager: () =>
            {
                if (_managerLifecycle is not null)
                {
                    _managerLifecycle.RestorePreservingState();
                }
            });
        _floatingTrayController.Minimized +=
            (_, _) => _logger?.Info("FloatingWindowMinimizedToTray");
        _floatingTrayController.Restored +=
            (_, _) => _logger?.Info("FloatingWindowRestoredFromTray");
        _floatingTrayController.ExitRequested += (_, _) => ShutdownInteractiveHost();
    }

    private void StartInteractiveClock()
    {
        if (_clockTimer is not null)
        {
            return;
        }

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = InteractiveClockCadence.Period
        };
        _clockTimer.Tick += (_, _) => OnInteractiveClockTick();
        _clockTimer.Start();
        OnInteractiveClockTick();
    }

    private void OnInteractiveClockTick()
    {
        UpdateInteractiveState();
        // #241：下游工作做完后，按工作区快照所用的时钟重算下一拍的间隔。
        if (_clockTimer is { IsEnabled: true } && _desktopWorkspace is not null)
        {
            _clockTimer.Interval = InteractiveClockCadence.NextInterval(_desktopWorkspace.Clock.UtcNow);
        }
    }

    private void OnFloatingContentRendered(object? sender, EventArgs eventArgs)
    {
        if (_firstFrameWorkStarted ||
            _options is null ||
            _desktopWorkspace is null ||
            !ReferenceEquals(sender, _floatingWindow))
        {
            return;
        }

        _firstFrameWorkStarted = true;

        WriteFirstFloatingFrameReady();
        _floatingWindow?.LoadDeferredAssets();
        EnsureFloatingTrayController();
        StartInteractiveClock();

        if (_options.ExitAfterReadyForTest)
        {
            _testExitTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(_options.ExitAfterReadyForTestSeconds)
            };
            _testExitTimer.Tick += (_, _) =>
            {
                _testExitTimer.Stop();
                // #155：测试自动退出不进交互脏确认（无用户在场的无人值守路径）。
                ShutdownInteractiveHost(confirmDirtyExit: false);
            };
            _testExitTimer.Start();
        }

        _ = RefreshHolidayCalendarAsync(_desktopWorkspace.Clock.UtcNow);
    }

    private void ApplyInstanceActivationTestState()
    {
        if (_activationTestStateApplied ||
            _options?.ActivationTestState is null)
        {
            return;
        }

        if (_options.ActivationTestState is InstanceActivationTestState.Tray &&
            _floatingTrayController is null)
        {
            return;
        }

        _activationTestStateApplied = true;
        switch (_options.ActivationTestState)
        {
            case InstanceActivationTestState.FloatingVisible:
                break;
            case InstanceActivationTestState.Tray:
                _floatingTrayController!.MinimizeToTrayForActivationTest();
                break;
            case InstanceActivationTestState.Hidden:
                _floatingWindow?.Hide();
                break;
            case InstanceActivationTestState.Minimized:
                if (_floatingWindow is not null)
                {
                    _floatingWindow.WindowState = WindowState.Minimized;
                }
                break;
            case InstanceActivationTestState.MainVisible:
                _managerLifecycle?.EnsureCreated();
                _mainWindow?.PrepareInstanceActivationStateForTest();
                _mainWindow?.Show();
                break;
            default:
                throw new InvalidOperationException(
                    $"实例激活测试状态尚未实现：{_options.ActivationTestState}");
        }
    }

    private async Task RefreshHolidayCalendarAsync(DateTimeOffset nowUtc)
    {
        if (_calendar is null ||
            _applicationRoot is null)
        {
            return;
        }

        var refreshed = await _calendar.RefreshAsync(nowUtc, _shutdownCancellation.Token);
        if (!refreshed || _shutdownCancellation.IsCancellationRequested)
        {
            return;
        }

        try
        {
            RuntimeProtocol.WriteWindowReady(
                Path.Combine(_applicationRoot, "runtime-status.json"),
                _calendar.State);
        }
        catch (Exception exception)
        {
            _logger?.Warning("RuntimeCalendarStateWriteFailed", exception);
        }

        if (_calendar.State == "Ready")
        {
            _logger?.Info("HolidayCalendarReady");
        }
        else
        {
            _logger?.Warning("HolidayCalendarUnavailable");
        }
    }

    private void UpdateInteractiveState()
    {
        if (_desktopWorkspace is null ||
            _floatingWindow is null ||
            _theme is null ||
            _reminderDeliveryCoordinator is null)
        {
            return;
        }

        var nowUtc = _desktopWorkspace.Clock.UtcNow;
        if (_runtimeReceiptWritten && _calendar is not null && _calendar.NeedsRefresh(nowUtc))
        {
            _ = RefreshHolidayCalendarAsync(nowUtc);
        }
        _mainWindow?.UpdateTime(ChinaStandardTime.ToBeijingTime(nowUtc));
        if (!_floatingWindowClosed)
        {
            _floatingWindow.UpdateTime(nowUtc);
        }
        // #214：10 秒撤销窗口唯一的节拍来源；到期判断在工作区里按注入时钟做。
        _desktopWorkspace.ExpireUndoIfDue();
        // 退出确认打开期间旧悬浮窗已被销毁；取消后新建实例再恢复提醒派发。
        if (_floatingWindowClosed)
        {
            return;
        }

        try
        {
            _reminderDeliveryCoordinator.Tick(nowUtc);
        }
        catch (Exception exception)
        {
            _logger?.Error("NoteReminderFailed", exception);
        }
    }

    // #295 外部关闭：悬浮窗没走应用自己的关停就收到 Closed，说明它是被外部关掉的。任务计划停止任务时向进程的
    // 窗口发 WM_CLOSE；悬浮窗 ShowInTaskbar="False"，WPF 给它挂的隐藏所有者窗口收到 WM_CLOSE 就销毁自己，
    // 系统随之销毁悬浮窗，悬浮窗不经 Closing 与关闭桥。还有打开且可见的窗口能挂退出确认时照应用内退出确认；
    // 没有就跳过确认、记一条可区分的事件后以 0 正常结束，未保存的输入按进程被结束处理（DESIGN.md「外部关闭」）。
    private void ShutdownAfterExternalClose()
    {
        if (FindVisibleExitConfirmationOwner() is not null)
        {
            ShutdownInteractiveHost();
            if (!_shuttingDown && _floatingWindowClosed)
            {
                RecreateFloatingWindowAfterExternalClose();
            }

            return;
        }

        _logger?.Info("ExitConfirmationSkippedExternalClose");
        ShutdownInteractiveHost(confirmDirtyExit: false);
    }

    private void RecreateFloatingWindowAfterExternalClose()
    {
        if (_desktopWorkspace is null || _calendar is null || _managerLifecycle is null)
        {
            throw new InvalidOperationException("外部关闭后重建悬浮窗所需的宿主尚未初始化。");
        }

        // #295：用户取消退出后进程继续运行，但旧 FloatingWindow 已被系统销毁。托盘、激活与提醒都必须绑定新实例。
        _floatingTrayController?.Dispose();
        _floatingTrayController = null;
        _floatingWindow = new FloatingWindow(
            _desktopWorkspace,
            _calendar,
            _managerLifecycle,
            AppContext.BaseDirectory,
            deferAssets: false);
        _floatingWindowClosed = false;
        AttachFloatingWindow(_floatingWindow);
        _floatingWindow.ExitRequested += (_, _) => ShutdownInteractiveHost();
        _floatingWindow.Show();
        EnsureFloatingTrayController();
        _logger?.Info("FloatingWindowRecreatedAfterExternalClose");
    }

    // 退出确认挂在仍打开、可见的窗口上：优先当前活动可见窗，其次悬浮窗，再其次管理窗口。
    private Window? FindVisibleExitConfirmationOwner()
    {
        if (_mainWindow?.IsVisible == true && _mainWindow.IsActive)
        {
            return _mainWindow;
        }

        if (!_floatingWindowClosed && _floatingWindow?.IsVisible == true)
        {
            return _floatingWindow;
        }

        return _mainWindow?.IsVisible == true ? _mainWindow : null;
    }

    private void ShutdownInteractiveHost(bool confirmDirtyExit = true)
    {
        if (_shuttingDown)
        {
            return;
        }

        // #155 / #213：用户发起的进程退出（悬浮退出、托盘退出、悬浮窗关闭、Alt+F4）每次都先确认。
        // 测试自动退出（ExitAfterReadyForTest）和没有窗口能挂确认的外部关闭（#295）不进交互确认。
        // 管理窗口关闭/隐藏不经过本方法（AttachManagerWindow 继续 Cancel+Hide 并保留草稿）。
        // 取消时在置 _shuttingDown 与释放提醒派发之前返回，进程和悬浮窗都留在。
        if (confirmDirtyExit && !ConfirmDirtyExitAllowed())
        {
            return;
        }

        _shuttingDown = true;
        _shutdownCancellation.Cancel();
        _clockTimer?.Stop();
        _testExitTimer?.Stop();
        _reminderDeliveryCoordinator?.Dispose();
        _reminderDeliveryCoordinator = null;

        _instanceActivationServer?.Dispose();
        _instanceActivationServer = null;
        _floatingTrayController?.Dispose();
        _floatingTrayController = null;
        if (!_floatingWindowClosed)
        {
            _floatingWindow?.Close();
        }
        _mainWindow?.Close();
        _calendar?.Dispose();
        _singleInstanceLease?.Dispose();
        _singleInstanceLease = null;
        _logger?.Info("ProcessExited");
        Shutdown(0);
    }

    private bool ConfirmDirtyExitAllowed()
    {
        if (_exitConfirmationOpen)
        {
            return false;
        }

        var reasons = new List<string>();
        if (_mainWindow?.DescribeUnsavedExitWork() is { } mainReason)
        {
            reasons.Add(mainReason);
        }

        if (!_floatingWindowClosed && _floatingWindow?.DescribeUnsavedExitWork() is { } floatingReason)
        {
            reasons.Add(floatingReason);
        }

        // 两扇窗都不可见时（托盘退出且管理窗口已收起）挂在仍打开的悬浮窗上；#295：已关闭的悬浮窗不作所有者。
        // #213：没有未保存内容时也要确认，不能在这里直接放行。
        Window? owner = FindVisibleExitConfirmationOwner() ??
            (_floatingWindowClosed ? null : (Window?)_floatingWindow) ?? _mainWindow;
        if (owner is null)
        {
            return false;
        }

        _exitConfirmationOpen = true;
        try
        {
            _logger?.Info("ExitConfirmationOffered");
            var confirmed = ProcessExitConfirmation.Confirm(owner, reasons);
            _logger?.Info(confirmed ? "ExitConfirmationConfirmed" : "ExitConfirmationCancelled");
            return confirmed;
        }
        finally
        {
            _exitConfirmationOpen = false;
        }
    }

    protected override void OnExit(ExitEventArgs eventArgs)
    {
        _theme?.Dispose();
        _theme = null;
        _reminderDeliveryCoordinator?.Dispose();
        _reminderDeliveryCoordinator = null;
        _instanceActivationServer?.Dispose();
        _instanceActivationServer = null;
        _floatingTrayController?.Dispose();
        _floatingTrayController = null;
        base.OnExit(eventArgs);
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs eventArgs)
    {
        _logger?.Error("FatalUnhandledException", eventArgs.Exception);
        CliOutput.WriteError($"{eventArgs.Exception.GetType().FullName}: {eventArgs.Exception.Message}");
        eventArgs.Handled = true;
        _shuttingDown = true;
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
    {
        _logger?.Error("FatalUnhandledException", eventArgs.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
    {
        _logger?.Warning("UnobservedTaskException", eventArgs.Exception);
        eventArgs.SetObserved();
    }
}

// #213/#405：进程退出确认。干净状态也弹出，正文写明退出后不再提醒；有未保存项时额外列出；
// 默认安全聚焦「取消」，取消或 Esc 时精确归还宿主窗口原控件焦点。
internal static class ProcessExitConfirmation
{
    internal static bool Confirm(Window owner, IReadOnlyList<string> reasons)
    {
        var focusTarget = CaptureFocusTarget(owner);
        var message = reasons.Count == 0
            ? "退出后不再提醒。确定退出吗？"
            : string.Join(string.Empty, reasons) + "退出后不再提醒。未保存内容将丢失。确定退出吗？";
        var dialog = new ConfirmationDialog(
            owner,
            "退出敏敏子倒计时",
            message,
            confirmText: "退出",
            confirmStyleKey: "DangerButton");
        SharedWindowIcon.ApplyTo(dialog);
        dialog.Loaded += (_, _) =>
        {
            dialog.Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() =>
                {
                    if (!dialog.IsVisible || dialog.CancelButton is null)
                    {
                        return;
                    }

                    if (!dialog.CancelButton.IsKeyboardFocused &&
                        dialog.ConfirmButton?.IsKeyboardFocused != true &&
                        dialog.CancelButton.IsEnabled &&
                        dialog.CancelButton.IsVisible)
                    {
                        Keyboard.Focus(dialog.CancelButton);
                    }
                }));
        };

        var confirmed = dialog.ShowDialog() == true;
        if (!confirmed)
        {
            RestoreFocusTarget(owner, focusTarget);
        }

        return confirmed;
    }

    private static UIElement? CaptureFocusTarget(Window owner)
    {
        if (Keyboard.FocusedElement is UIElement keyboardElement && IsWithinWindow(keyboardElement, owner))
        {
            return keyboardElement;
        }

        return FocusManager.GetFocusedElement(owner) is UIElement logicalElement &&
               !ReferenceEquals(logicalElement, owner) &&
               IsWithinWindow(logicalElement, owner)
            ? logicalElement
            : null;
    }

    private static void RestoreFocusTarget(Window owner, UIElement? target)
    {
        if (!owner.IsVisible || target is null)
        {
            return;
        }

        if (!target.IsEnabled || !target.IsVisible || !target.Focusable || !IsWithinWindow(target, owner))
        {
            return;
        }

        owner.Activate();
        FocusManager.SetFocusedElement(owner, target);
        Keyboard.Focus(target);
    }

    private static bool IsWithinWindow(DependencyObject candidate, Window owner)
    {
        if (ReferenceEquals(candidate, owner))
        {
            return true;
        }

        var current = candidate;
        while (current is not null)
        {
            if (ReferenceEquals(current, owner))
            {
                return true;
            }

            var visualParent = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : null;
            current = visualParent ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}

// #405：全应用所有窗口共享同一套多分辨率 countdown-icon.ico，自动向 WPF 暴露大/小帧。
internal static class SharedWindowIcon
{
    private static readonly object Sync = new();
    private static string? _cachedPath;
    private static BitmapFrame? _cachedIcon;
    private static bool _classHandlerRegistered;

    internal static void RegisterClassHandlers()
    {
        lock (Sync)
        {
            if (_classHandlerRegistered)
            {
                return;
            }

            _classHandlerRegistered = true;
        }

        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnWindowLoaded));
    }

    internal static string? ResolveIconPath(string? preferredDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredDirectory))
        {
            var preferred = Path.Combine(preferredDirectory, "countdown-icon.ico");
            if (File.Exists(preferred))
            {
                return preferred;
            }
        }

        var baseCandidate = Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico");
        if (File.Exists(baseCandidate))
        {
            return baseCandidate;
        }

        var currentAppCandidate = Path.Combine(Environment.CurrentDirectory, "app", "countdown-icon.ico");
        if (File.Exists(currentAppCandidate))
        {
            return currentAppCandidate;
        }

        var currentRootCandidate = Path.Combine(Environment.CurrentDirectory, "countdown-icon.ico");
        return File.Exists(currentRootCandidate) ? currentRootCandidate : null;
    }

    internal static BitmapFrame? TryLoad(string? preferredDirectory = null)
    {
        var path = ResolveIconPath(preferredDirectory);
        if (path is null)
        {
            return null;
        }

        lock (Sync)
        {
            if (_cachedIcon is not null &&
                string.Equals(_cachedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return _cachedIcon;
            }

            try
            {
                var bytes = File.ReadAllBytes(path);
                using var stream = new MemoryStream(bytes, writable: false);
                var decoder = new IconBitmapDecoder(
                    stream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0)
                {
                    return null;
                }

                BitmapFrame? selected = null;
                foreach (var frame in decoder.Frames)
                {
                    if (frame.CanFreeze && !frame.IsFrozen)
                    {
                        frame.Freeze();
                    }

                    if (selected is null || frame.PixelWidth > selected.PixelWidth)
                    {
                        selected = frame;
                    }
                }

                _cachedPath = path;
                _cachedIcon = selected;
                return _cachedIcon;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    internal static void ApplyTo(Window window, string? preferredDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Icon is not null)
        {
            return;
        }

        if (TryLoad(preferredDirectory) is { } icon)
        {
            window.Icon = icon;
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is Window window)
        {
            ApplyTo(window);
        }
    }
}

// #213：系统关闭（Alt+F4）在窗口消失前转入与标题栏关闭相同的退出请求。
// 推迟到 Closing 返回之后再确认，避免在 Closing 内再次 Close。
internal static class FloatingWindowCloseBridge
{
    internal static void Attach(Window window, Action requestExit, Func<bool> isShuttingDown)
    {
        window.Closing += (_, args) =>
        {
            if (isShuttingDown())
            {
                return;
            }

            args.Cancel = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, requestExit);
        };
    }
}

// #213：管理窗口最小化只 Hide 自己；从托盘恢复时不重置草稿、筛选或工作区。
internal static class ManagerWindowRestore
{
    internal static void HideManagerOnly(Window manager) => manager.Hide();

    internal static void ShowPreservingState(Window manager)
    {
        if (!manager.IsVisible)
        {
            if (manager is MainWindow main)
            {
                main.RefreshBeforeShow();
            }

            manager.Show();
        }

        if (manager.WindowState == WindowState.Minimized)
        {
            manager.WindowState = WindowState.Normal;
        }

        manager.Activate();
    }
}

internal interface IManagerWorkspaceHost
{
    void Reveal(WorkspaceKind workspace);
    void RevealPreferences(WorkspaceKind workspace);
}

internal sealed class ManagerWindowLifecycle : IManagerWorkspaceHost
{
    private readonly Func<MainWindow> _create;
    private readonly Action<MainWindow> _attach;
    private MainWindow? _window;

    public ManagerWindowLifecycle(Func<MainWindow> create, Action<MainWindow> attach)
    {
        _create = create;
        _attach = attach;
    }

    public MainWindow? Window => _window;

    public MainWindow EnsureCreated()
    {
        if (_window is not null)
        {
            return _window;
        }

        MainWindow? window = null;
        try
        {
            window = _create();
            _attach(window);
            _window = window;
            return window;
        }
        catch
        {
            window?.Close();
            throw;
        }
    }

    public void Reveal(WorkspaceKind workspace) => EnsureCreated().Reveal(workspace);

    public void RevealPreferences(WorkspaceKind workspace) => EnsureCreated().RevealPreferences(workspace);

    public void RestorePreservingState() =>
        ManagerWindowRestore.ShowPreservingState(EnsureCreated());

    public bool OpenReminderSource(ReminderSourceKind sourceKind, string sourceId) =>
        EnsureCreated().OpenReminderSource(sourceKind, sourceId);

    /// <summary>
    ///     打开管理窗口并进入指定便签的编辑态（悬浮窗“…”菜单的编辑路径复用主窗口编辑流程）。
    /// </summary>
    public bool RevealNoteEditor(string noteId, DesktopWorkspace workspace)
    {
        var window = EnsureCreated();
        return RevealNoteEditorOnWindow(window, workspace, noteId);
    }

    /// <summary>
    ///     兼容两类宿主注入：ManagerWindowLifecycle（应用组合根）与直接注入的 MainWindow（验收/验证组合）。
    /// </summary>
    internal static bool RevealNoteEditor(
        IManagerWorkspaceHost manager,
        DesktopWorkspace workspace,
        string noteId) =>
        manager switch
        {
            ManagerWindowLifecycle lifecycle => lifecycle.RevealNoteEditor(noteId, workspace),
            MainWindow mainWindow => RevealNoteEditorOnWindow(mainWindow, workspace, noteId),
            _ => false
        };

    private static bool RevealNoteEditorOnWindow(
        MainWindow window,
        DesktopWorkspace workspace,
        string noteId)
    {
        var note = workspace.Snapshot.Settings.Notes.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, noteId, StringComparison.OrdinalIgnoreCase));
        if (note is null)
        {
            return false;
        }

        window.Reveal(WorkspaceKind.Notes);
        window.LoadNoteIntoEditor(note);
        return true;
    }
}

internal sealed class ReminderDeliveryCoordinator : IDisposable
{
    private readonly DesktopWorkspace _workspace;
    private readonly DiagnosticLogger? _logger;
    private readonly Action<ReminderSourceKind, string>? _openSource;
    private readonly Func<ReminderCenterWindow>? _windowFactory;
    private readonly Dictionary<ActiveReminderOccurrenceKey, ActiveReminder> _active = new();
    private ReminderCenterWindow? _window;
    private bool _persistenceWriteInFlight;
    private bool _disposed;

    public ReminderDeliveryCoordinator(
        DesktopWorkspace workspace,
        DiagnosticLogger? logger,
        Action<ReminderSourceKind, string>? openSource = null,
        Func<ReminderCenterWindow>? windowFactory = null)
    {
        _workspace = workspace;
        _logger = logger;
        _openSource = openSource;
        _windowFactory = windowFactory;
        _workspace.StateChanged += OnWorkspaceStateChanged;
    }

    internal bool IsDispatching => !_disposed;

    internal ReminderCenterWindow? ActiveWindow => _window;

    internal int ActiveWindowCount => _window?.IsVisible == true ? 1 : 0;

    internal int ActiveEntryCount => _active.Count;

    internal bool ActiveOccurrenceConfirmed =>
        _active.Count == 1 && _active.Values.Single().Confirmed;

    internal bool ActiveOccurrenceRendered =>
        _active.Count == 1 && _active.Values.Single().Rendered;

    internal int PersistenceFailureCount =>
        _active.Count == 1
            ? _active.Values.Single().PersistenceFailureCount +
              _active.Values.Single().AcknowledgementFailureCount +
              _active.Values.Single().SnoozeFailureCount +
              _active.Values.Single().CompletionFailureCount
            : 0;

    internal bool HasPendingPersistenceRetry =>
        _active.Count == 1 &&
        (_active.Values.Single().NextPersistenceRetryUtc is not null ||
         _active.Values.Single().NextAcknowledgementRetryUtc is not null ||
         _active.Values.Single().NextSnoozeRetryUtc is not null ||
         _active.Values.Single().NextCompletionRetryUtc is not null);

    internal DateTimeOffset? NextPersistenceRetryUtc =>
        _active.Count == 1
            ? _active.Values.Single().NextPersistenceRetryUtc ??
              _active.Values.Single().NextAcknowledgementRetryUtc ??
              _active.Values.Single().NextSnoozeRetryUtc ??
              _active.Values.Single().NextCompletionRetryUtc
            : null;

    internal int GetFailureCount(ActiveReminderOccurrenceKey key) =>
        _active.TryGetValue(key, out var active)
            ? active.PersistenceFailureCount +
              active.AcknowledgementFailureCount +
              active.SnoozeFailureCount +
              active.CompletionFailureCount
            : 0;

    internal DateTimeOffset? GetNextRetryUtc(ActiveReminderOccurrenceKey key) =>
        _active.TryGetValue(key, out var active)
            ? active.NextPersistenceRetryUtc ??
              active.NextAcknowledgementRetryUtc ??
              active.NextSnoozeRetryUtc ??
              active.NextCompletionRetryUtc
            : null;

    public void Tick(DateTimeOffset nowUtc)
    {
        if (_active.Count > 0)
        {
            foreach (var active in _active.Values.ToArray())
            {
                if (!IsActive(active))
                {
                    continue;
                }

                if (!OccurrenceIsCurrent(active))
                {
                    Remove(active);
                    continue;
                }

                if (active.NextAcknowledgementRetryUtc is { } acknowledgementRetryUtc &&
                    nowUtc >= acknowledgementRetryUtc)
                {
                    if (active.AcknowledgementBatch is { } batch)
                    {
                        var remaining = ResolveActiveBatch(batch);
                        if (remaining.Length > 0)
                        {
                            AcknowledgeAll(remaining, nowUtc);
                        }
                    }
                    else
                    {
                        Acknowledge(active, nowUtc);
                    }
                    continue;
                }

                if (active.NextSnoozeRetryUtc is { } snoozeRetryUtc &&
                    nowUtc >= snoozeRetryUtc)
                {
                    Snooze(
                        active,
                        active.PendingSnoozeOption,
                        active.PendingCustomSnoozeBeijing,
                        nowUtc);
                    continue;
                }

                if (active.NextCompletionRetryUtc is { } completionRetryUtc &&
                    nowUtc >= completionRetryUtc)
                {
                    CompleteNote(active, nowUtc);
                    continue;
                }

                if (active.NextPersistenceRetryUtc is { } retryUtc && nowUtc >= retryUtc)
                {
                    ConfirmRenderedOccurrence(active, nowUtc);
                }
            }
        }

        var dueOccurrences = _workspace.GetDueReminderOccurrences(nowUtc);
        var added = false;
        if (dueOccurrences.Count > 0)
        {
            CountdownSettings? settingsForOrdering = null;
            Dictionary<string, int>? countdownOrder = null;
            Dictionary<string, int>? noteOrder = null;
            foreach (var occurrence in dueOccurrences)
            {
                var source = occurrence.Source;
                var key = ActiveReminderOccurrenceKey.Create(occurrence);
                if (HasActiveRule(key.RuleId) || _active.ContainsKey(key))
                {
                    continue;
                }

                settingsForOrdering ??= _workspace.Snapshot.Settings;
                int recordOrder;
                if (source.Kind == ReminderSourceKind.Countdown)
                {
                    countdownOrder ??= BuildRecordOrder(settingsForOrdering.Countdowns, static countdown => countdown.Id);
                    recordOrder = countdownOrder.GetValueOrDefault(source.Id, int.MaxValue);
                }
                else
                {
                    noteOrder ??= BuildRecordOrder(settingsForOrdering.Notes, static note => note.Id);
                    recordOrder = noteOrder.GetValueOrDefault(source.Id, int.MaxValue);
                }

                Add(
                    key,
                    source,
                    recordOrder,
                    RuleOrder(source, key.RuleId));
                added = true;
            }
        }

        if (added)
        {
            if (_window?.IsVisible != true)
            {
                ShowCenter();
            }

            // #215：窗口可见但未激活时闪烁任务栏按钮，不抢焦点。
            _window?.NotifyReminderArrived();
        }
        _window?.UpdateTime(nowUtc);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _workspace.StateChanged -= OnWorkspaceStateChanged;
        _active.Clear();
        if (_window is { } window)
        {
            _window = null;
            if (window.IsVisible)
            {
                window.ForceClose();
            }
        }
    }

    private void OnWorkspaceStateChanged(object? sender, EventArgs eventArgs)
    {
        if (_disposed || _persistenceWriteInFlight)
        {
            return;
        }

        foreach (var active in _active.Values.ToArray())
        {
            if (!OccurrenceIsCurrent(active))
            {
                Remove(active);
            }
        }
    }

    private void Add(
        ActiveReminderOccurrenceKey key,
        ReminderSource source,
        int recordOrder,
        int ruleOrder)
    {
        var window = EnsureCenter();
        var active = new ActiveReminder(key, source);
        _active.Add(key, active);
        window.AddEntry(new ReminderCenterItem(key, source, recordOrder, ruleOrder));
    }

    private ReminderCenterWindow EnsureCenter()
    {
        if (_window is not null)
        {
            return _window;
        }

        var window = _windowFactory?.Invoke() ?? new ReminderCenterWindow(logger: _logger);
        _window = window;
        window.EntryRendered += (_, args) => OnEntryRendered(args.Key);
        window.AcknowledgeRequested += (_, args) => OnAcknowledgeRequested(args.Key);
        window.AcknowledgeAllRequested += (_, _) => OnAcknowledgeAllRequested();
        window.SnoozeRequested += (_, args) => OnSnoozeRequested(args);
        window.CompleteRequested += (_, args) => OnCompleteRequested(args.Key);
        window.OpenSourceRequested += (_, args) => OnOpenSourceRequested(args.Key);
        window.RetryRequested += (_, args) => OnRetryRequested(args.Key);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        return window;
    }

    private void ShowCenter()
    {
        var window = _window ?? throw new InvalidOperationException("提醒中心尚未创建。");
        try
        {
            window.Show();
        }
        catch
        {
            try
            {
                foreach (var key in _active.Keys)
                {
                    window.RemoveEntry(key);
                }
            }
            finally
            {
                // 条目回滚自身抛异常时也必须清理协调器状态，否则会缓存半建窗口。
                _active.Clear();
                _window = null;
            }

            throw;
        }
    }

    private void OnEntryRendered(ActiveReminderOccurrenceKey key)
    {
        if (!_active.TryGetValue(key, out var active) || active.Rendered)
        {
            return;
        }

        active.Rendered = true;
        ConfirmRenderedOccurrence(active, _workspace.Snapshot.UtcNow);
    }

    private void ConfirmRenderedOccurrence(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (!IsActive(active) || active.Confirmed || !active.Rendered)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextPersistenceRetryUtc ??= nowUtc.Add(delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.ConfirmReminderDisplayed(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            active.Confirmed = true;
            active.PersistenceFailureCount = 0;
            active.NextPersistenceRetryUtc = null;
            _window?.SetDeliveryReady(active.Key);
            return;
        }

        active.PersistenceFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.PersistenceFailureCount);
        active.NextPersistenceRetryUtc = nowUtc.Add(retryDelay);
        _window?.ShowDeliveryFailure(active.Key, retryDelay);
        _logger?.Error(
            "OneTimeReminderDeliveryPersistFailed",
            new IOException(result.Error));
    }

    private void OnAcknowledgeRequested(ActiveReminderOccurrenceKey key)
    {
        if (_active.TryGetValue(key, out var active) &&
            active.Confirmed &&
            active.NextAcknowledgementRetryUtc is null &&
            active.NextSnoozeRetryUtc is null &&
            active.NextCompletionRetryUtc is null)
        {
            Acknowledge(active, _workspace.Snapshot.UtcNow);
        }
    }

    private void Acknowledge(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (!IsActive(active) || !active.Confirmed)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextAcknowledgementRetryUtc ??= nowUtc.Add(delay);
            _window?.ShowAcknowledgementFailure(active.Key, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.AcknowledgeReminder(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            Remove(active);
            return;
        }

        active.AcknowledgementFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.AcknowledgementFailureCount);
        active.NextAcknowledgementRetryUtc = nowUtc.Add(retryDelay);
        _window?.ShowAcknowledgementFailure(active.Key, retryDelay);
        _logger?.Error(
            "ReminderAcknowledgementPersistFailed",
            new IOException(result.Error));
    }

    private void OnAcknowledgeAllRequested()
    {
        var eligible = _active.Values
            .Where(active =>
                active.Confirmed &&
                active.NextAcknowledgementRetryUtc is null &&
                active.NextSnoozeRetryUtc is null &&
                active.NextCompletionRetryUtc is null)
            .OrderBy(active => active.Key.ScheduledUtc)
            .ThenBy(active => active.Key.RuleId, StringComparer.Ordinal)
            .ToArray();
        if (eligible.Length == 0)
        {
            return;
        }

        AcknowledgeAll(eligible, _workspace.Snapshot.UtcNow);
    }

    private void AcknowledgeAll(IReadOnlyList<ActiveReminder> batch, DateTimeOffset nowUtc)
    {
        if (batch.Count == 0)
        {
            return;
        }

        foreach (var active in batch)
        {
            active.AcknowledgementBatch = batch;
        }
        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            foreach (var active in batch)
            {
                active.NextAcknowledgementRetryUtc ??= nowUtc.Add(delay);
                _window?.ShowAcknowledgementFailure(active.Key, delay);
            }

            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.AcknowledgeReminders(batch
                .Select(active => new ReminderAcknowledgementRequest(
                    active.Source.Kind,
                    active.Source.Id,
                    active.Key.RuleId,
                    active.Key.ScheduledUtc))
                .ToArray());
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            foreach (var active in batch)
            {
                Remove(active);
            }

            return;
        }

        foreach (var active in batch)
        {
            active.AcknowledgementFailureCount++;
            var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.AcknowledgementFailureCount);
            active.NextAcknowledgementRetryUtc = nowUtc.Add(retryDelay);
            _window?.ShowAcknowledgementFailure(active.Key, retryDelay);
        }

        _logger?.Error(
            "ReminderAcknowledgementPersistFailed",
            new IOException(result.Error));
    }

    private bool OnSnoozeRequested(ReminderCenterSnoozeEventArgs args)
    {
        if (_active.TryGetValue(args.Key, out var active) &&
            active.Confirmed &&
            active.NextAcknowledgementRetryUtc is null &&
            active.NextSnoozeRetryUtc is null &&
            active.NextCompletionRetryUtc is null)
        {
            Snooze(active, args.Option, args.CustomBeijing, _workspace.Snapshot.UtcNow);
            return true;
        }

        return false;
    }

    internal bool InvokeSnoozeRequestForValidation(
        ActiveReminderOccurrenceKey key,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing) =>
        OnSnoozeRequested(new ReminderCenterSnoozeEventArgs(key, option, customBeijing));

    internal static bool RoutesToCustomSnoozeError(
        ReminderSnoozeOption option,
        DesktopWorkspaceChangeResult result) =>
        option == ReminderSnoozeOption.Custom &&
        result.SnoozeErrorCode == ReminderSnoozeErrorCode.CustomSnoozeNotInFuture;

    private void Snooze(
        ActiveReminder active,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing,
        DateTimeOffset nowUtc)
    {
        if (!IsActive(active) || !active.Confirmed)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.PendingSnoozeOption = option;
            active.PendingCustomSnoozeBeijing = customBeijing;
            active.NextSnoozeRetryUtc ??= nowUtc.Add(delay);
            _window?.ShowSnoozeFailure(active.Key, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.SnoozeReminder(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc,
                option,
                customBeijing);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            Remove(active);
            return;
        }

        if (RoutesToCustomSnoozeError(option, result))
        {
            active.PendingSnoozeOption = ReminderSnoozeOption.TenMinutes;
            active.PendingCustomSnoozeBeijing = null;
            active.SnoozeFailureCount = 0;
            active.NextSnoozeRetryUtc = null;
            _window?.ShowCustomSnoozeError(active.Key, result.Error);
            return;
        }

        active.PendingSnoozeOption = option;
        active.PendingCustomSnoozeBeijing = customBeijing;
        active.SnoozeFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.SnoozeFailureCount);
        active.NextSnoozeRetryUtc = nowUtc.Add(retryDelay);
        _window?.ShowSnoozeFailure(active.Key, retryDelay);
        _logger?.Error(
            "ReminderSnoozePersistFailed",
            new IOException(result.Error));
    }

    private void OnCompleteRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed ||
            !_active.TryGetValue(key, out var active) ||
            !active.Confirmed ||
            active.NextAcknowledgementRetryUtc is not null ||
            active.NextSnoozeRetryUtc is not null ||
            active.NextCompletionRetryUtc is not null ||
            active.Source is not NoteReminderSource noteSource)
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        var hadFocusInCenter = false;
        if (_window is { } center)
        {
            hadFocusInCenter = center.IsActive || center.IsKeyboardFocusWithin;
            var currentNoteText = FindSource(
                _workspace.Snapshot.Settings,
                ReminderSourceKind.Note,
                noteSource.Note.Id) is NoteReminderSource currentNote
                ? currentNote.Note.Text
                : noteSource.Note.Text;

            // #155/#403：「完成便签」先确认再提交——用户主动点击时以取消为安全默认；
            // 取消后焦点安全回落至发起项；确认后复核来源有效性防止模态期竞态；
            // 写盘失败后的自动/手动重试路径直接走 CompleteNote，不重复弹窗。
            // 「全部知道了」继续是批量「知道了」，不经过本入口。
            if (new ConfirmationDialog(
                    center,
                    "完成便签",
                    ConfirmationCopy.Complete(currentNoteText),
                    confirmText: "确认完成",
                    confirmStyleKey: "SecondaryButton").ShowDialog() != true)
            {
                if (!_disposed && IsActive(active) && ReferenceEquals(_window, center) && center.IsVisible)
                {
                    center.RestoreFocusToCompleteButton(active.Key);
                }

                return;
            }

            if (_disposed || !IsActive(active) || !OccurrenceIsCurrent(active))
            {
                if (!_disposed && IsActive(active))
                {
                    Remove(active);
                }

                return;
            }
        }

        var preferredFocusIndex = _window?.GetEntryIndex(active.Key) ?? 0;
        CompleteNote(active, _workspace.Snapshot.UtcNow);
        if (!_disposed &&
            _active.Count > 0 &&
            _window is { IsVisible: true } remainingCenter &&
            (hadFocusInCenter || remainingCenter.IsActive || remainingCenter.IsKeyboardFocusWithin))
        {
            remainingCenter.FocusRemainingEntry(preferredFocusIndex, forceKeyboardFocus: hadFocusInCenter);
        }
    }

    private void CompleteNote(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (_disposed ||
            !IsActive(active) ||
            !active.Confirmed ||
            active.Source is not NoteReminderSource noteSource)
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextCompletionRetryUtc ??= nowUtc.Add(delay);
            _window?.ShowCompletionFailure(active.Key, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.Apply(new SetNoteCompletionChange(noteSource.Note.Id, true));
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            foreach (var noteOccurrence in _active.Values
                         .Where(candidate =>
                             candidate.Source is NoteReminderSource candidateNote &&
                             string.Equals(
                             candidateNote.Note.Id,
                             noteSource.Note.Id,
                             StringComparison.OrdinalIgnoreCase))
                         .ToArray())
            {
                Remove(noteOccurrence);
            }

            return;
        }

        active.CompletionFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.CompletionFailureCount);
        active.NextCompletionRetryUtc = nowUtc.Add(retryDelay);
        _window?.ShowCompletionFailure(active.Key, retryDelay);
        _logger?.Error(
            "ReminderNoteCompletionPersistFailed",
            new IOException(result.Error));
    }

    private void OnOpenSourceRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed || !_active.TryGetValue(key, out var active))
        {
            return;
        }

        if (FindSource(_workspace.Snapshot.Settings, active.Source.Kind, active.Source.Id) is null ||
            !OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        _openSource?.Invoke(active.Source.Kind, active.Source.Id);
    }

    private void OnRetryRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed || _persistenceWriteInFlight || !_active.TryGetValue(key, out var active))
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        var nowUtc = _workspace.Snapshot.UtcNow;
        if (active.NextAcknowledgementRetryUtc is not null)
        {
            if (active.AcknowledgementBatch is { } batch)
            {
                var remaining = ResolveActiveBatch(batch);
                if (remaining.Length > 0)
                {
                    AcknowledgeAll(remaining, nowUtc);
                }
            }
            else
            {
                Acknowledge(active, nowUtc);
            }

            return;
        }

        if (active.NextSnoozeRetryUtc is not null)
        {
            Snooze(
                active,
                active.PendingSnoozeOption,
                active.PendingCustomSnoozeBeijing,
                nowUtc);
            return;
        }

        if (active.NextCompletionRetryUtc is not null)
        {
            CompleteNote(active, nowUtc);
            return;
        }

        if (active.NextPersistenceRetryUtc is not null)
        {
            ConfirmRenderedOccurrence(active, nowUtc);
        }
    }

    private ActiveReminder[] ResolveActiveBatch(IReadOnlyList<ActiveReminder> batch)
    {
        var remaining = new List<ActiveReminder>(batch.Count);
        foreach (var member in batch)
        {
            if (!IsActive(member))
            {
                continue;
            }

            if (!OccurrenceIsCurrent(member))
            {
                Remove(member);
                continue;
            }

            remaining.Add(member);
        }

        return remaining.ToArray();
    }

    private void Remove(ActiveReminder active)
    {
        if (!IsActive(active))
        {
            return;
        }

        _active.Remove(active.Key);
        var window = _window;
        window?.RemoveEntry(active.Key);
        if (_active.Count == 0 && window?.IsVisible == true)
        {
            window.CloseWhenEmpty();
        }
    }

    private bool OccurrenceIsCurrent(ActiveReminder active)
    {
        var settings = _workspace.Snapshot.Settings;
        var current = FindSource(settings, active.Source.Kind, active.Source.Id);
        var currentRule = current?.ReminderRules.FirstOrDefault(rule =>
            string.Equals(rule.Id, active.Key.RuleId, StringComparison.OrdinalIgnoreCase));
        var expectedRule = active.Source.ReminderRules.FirstOrDefault(rule =>
            string.Equals(rule.Id, active.Key.RuleId, StringComparison.OrdinalIgnoreCase));
        if (current is null ||
            current is NoteReminderSource { Note.IsCompleted: true } ||
            currentRule is null ||
            !ReminderRuleSchedule.AreEquivalent(currentRule, expectedRule))
        {
            return false;
        }

        if (!ReminderSchedule.IsOccurrence(
                currentRule,
                active.Key.ScheduledUtc,
                current.CountdownTargetUtc) &&
            !(active.Confirmed && currentRule is CountdownRelativeReminderRule))
        {
            return false;
        }

        if (!settings.ReminderStates.TryGetValue(currentRule.Id, out var state) ||
            state.HandledThroughUtc is not { } handledThroughUtc ||
            handledThroughUtc < active.Key.ScheduledUtc)
        {
            return true;
        }

        var occurrenceKey = MinminCountdown.Core.ReminderOccurrenceKey.Create(
            currentRule,
            active.Key.ScheduledUtc).ToString();
        if (handledThroughUtc > active.Key.ScheduledUtc ||
            !string.Equals(
                state.LastDeliveredOccurrenceKey,
                occurrenceKey,
                StringComparison.Ordinal))
        {
            return false;
        }

        return !MinminCountdown.Core.ReminderOccurrenceKey.TryParse(
                   state.LastDispositionOccurrenceKey,
                   out var disposition) ||
               disposition.ScheduledUtc < active.Key.ScheduledUtc;
    }

    private bool IsActive(ActiveReminder expected) =>
        _active.TryGetValue(expected.Key, out var current) && ReferenceEquals(current, expected);

    private bool HasActiveRule(string ruleId)
    {
        foreach (var active in _active.Values)
        {
            if (string.Equals(active.Key.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, int> BuildRecordOrder<TRecord>(
        IReadOnlyList<TRecord> records,
        Func<TRecord, string> getId)
    {
        var order = new Dictionary<string, int>(records.Count, StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < records.Count; index++)
        {
            order[getId(records[index])] = index;
        }

        return order;
    }

    private static ReminderSource? FindSource(
        CountdownSettings settings,
        ReminderSourceKind sourceKind,
        string sourceId) =>
        sourceKind == ReminderSourceKind.Countdown
            ? settings.Countdowns
                .Where(countdown => string.Equals(
                    countdown.Id,
                    sourceId,
                    StringComparison.OrdinalIgnoreCase))
                .Select(static countdown => (ReminderSource)new CountdownReminderSource(countdown))
                .FirstOrDefault()
            : settings.Notes
                .Where(note => string.Equals(
                    note.Id,
                    sourceId,
                    StringComparison.OrdinalIgnoreCase))
                .Select(static note => (ReminderSource)new NoteReminderSource(note))
                .FirstOrDefault();

    private static int RuleOrder(ReminderSource source, string ruleId)
    {
        for (var index = 0; index < source.ReminderRules.Count; index++)
        {
            if (string.Equals(source.ReminderRules[index].Id, ruleId, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    private sealed class ActiveReminder
    {
        public ActiveReminder(
            ActiveReminderOccurrenceKey key,
            ReminderSource source)
        {
            Key = key;
            Source = source;
        }

        public ActiveReminderOccurrenceKey Key { get; }

        public ReminderSource Source { get; }

        public bool Rendered { get; set; }

        public bool Confirmed { get; set; }

        public int PersistenceFailureCount { get; set; }

        public DateTimeOffset? NextPersistenceRetryUtc { get; set; }

        public int AcknowledgementFailureCount { get; set; }

        public DateTimeOffset? NextAcknowledgementRetryUtc { get; set; }

        public IReadOnlyList<ActiveReminder>? AcknowledgementBatch { get; set; }

        public ReminderSnoozeOption PendingSnoozeOption { get; set; }

        public DateTimeOffset? PendingCustomSnoozeBeijing { get; set; }

        public int SnoozeFailureCount { get; set; }

        public DateTimeOffset? NextSnoozeRetryUtc { get; set; }

        public int CompletionFailureCount { get; set; }

        public DateTimeOffset? NextCompletionRetryUtc { get; set; }
    }
}

internal readonly record struct ActiveReminderOccurrenceKey(string RuleId, DateTimeOffset ScheduledUtc)
{
    public static ActiveReminderOccurrenceKey Create(DueReminderOccurrence occurrence) =>
        new(occurrence.Rule.Id, occurrence.ScheduledUtc.ToUniversalTime());

    public static ActiveReminderOccurrenceKey Create(NoteRecord note, DateTimeOffset nowUtc)
    {
        var rule = note.ReminderRules.FirstOrDefault();
        if (rule is null)
        {
            throw new InvalidOperationException("没有提醒规则的便签不存在 occurrence。");
        }

        return new ActiveReminderOccurrenceKey(
            rule.Id,
            ReminderSchedule.GetScheduledUtc(rule, nowUtc));
    }
}

internal static class ReminderPersistenceRetrySchedule
{
    public static TimeSpan GetDelay(int failureCount) => failureCount switch
    {
        <= 0 => throw new ArgumentOutOfRangeException(nameof(failureCount)),
        1 => TimeSpan.FromSeconds(5),
        2 => TimeSpan.FromSeconds(10),
        3 => TimeSpan.FromSeconds(20),
        _ => TimeSpan.FromSeconds(30)
    };
}

// #241：交互时钟仍是每 250ms 一拍；每拍后按当前时刻重算间隔，让下一拍落在下一个
// 四分之一秒边界之后 20ms。DispatcherTimer 按 Environment.TickCount 计到期，TickCount 随系统时钟
// 中断量化（约 15.6ms），计时器最多早一格触发；余量大于这一格，提前触发的拍点也仍在边界之后。
// 上限是一个周期加余量：正好在边界上时下一拍瞄准下一个边界。只看当前时刻，系统时间跳变或
// 睡眠恢复后下一拍就重新对齐。
internal static class InteractiveClockCadence
{
    public static readonly TimeSpan Period = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan LandingOffset = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan MaximumInterval = Period + LandingOffset;

    public static TimeSpan NextInterval(DateTimeOffset nowUtc)
    {
        var phaseTicks = nowUtc.UtcTicks % Period.Ticks;
        var intervalTicks = Period.Ticks - phaseTicks + LandingOffset.Ticks;
        return TimeSpan.FromTicks(Math.Clamp(intervalTicks, MinimumInterval.Ticks, MaximumInterval.Ticks));
    }
}

internal static class CliOutput
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static void WriteJson<T>(T value)
    {
        Write(Console.OpenStandardOutput(), JsonSerializer.Serialize(value, JsonOptions));
    }

    public static void WriteError(string value)
    {
        Write(Console.OpenStandardError(), value);
    }

    private static void Write(Stream stream, string value)
    {
        if (!stream.CanWrite)
        {
            return;
        }

        using var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 1024, leaveOpen: true)
        {
            AutoFlush = true
        };
        writer.WriteLine(value);
    }
}
