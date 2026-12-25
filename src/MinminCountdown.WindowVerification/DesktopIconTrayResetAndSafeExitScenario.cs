using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// PRD #377 / Issue #405（28 桌面图标、托盘复位与带草稿安全退出）端到端行为与像素实拍验收场景。
/// 独立落盘到 logs/ui-captures/&lt;ts&gt;-issue405，不污染 #406 的检查目录。
/// </summary>
internal static class DesktopIconTrayResetAndSafeExitScenario
{
    private static readonly int[] ExpectedIconSizes = [16, 24, 32, 48, 64, 128, 256];
    private static readonly DateTimeOffset BaseMomentUtc = new(2032, 7, 15, 2, 0, 0, TimeSpan.Zero);

    internal static void Run(ICollection<string> failures)
    {
        var folder = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue405")).FullName;
        var root = Directory.CreateTempSubdirectory("MinminCountdown-issue405-");
        try
        {
            Check("AC1.IconsAndBindings", () => ExerciseDesktopAndTrayIcons(folder));
            Check("AC2.TrayMenuAndClickRestore", () => ExerciseTrayMenuAndClickRestore(root.CreateSubdirectory("ac2-menu").FullName, folder));
            Check("AC2.ResetAndManualPlacement", () => ExerciseResetAndManualPlacementProtection(root.CreateSubdirectory("ac2-reset").FullName));
            Check("AC3.HideRemindersAndThreeExitPaths", () => ExerciseHideKeepsRemindersAndThreePathSafeExit(root.CreateSubdirectory("ac3-exit").FullName, folder));
            Check("AC4.ExternalCloseIsolatedZeroBlock", () => ExerciseExternalCloseIsolatedZeroBlock(root.CreateSubdirectory("ac4-external").FullName, folder));
        }
        finally
        {
            try
            {
                root.Delete(recursive: true);
            }
            catch
            {
                // Best-effort cleanup of temp fixture folder.
            }
        }

        void Check(string name, Action run)
        {
            try
            {
                run();
                File.AppendAllText(Path.Combine(folder, "cases.txt"), $"{name} passed{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                failures.Add($"#405 {name}：{ex.Message}");
                File.AppendAllText(Path.Combine(folder, "failure.txt"), $"{name}: {ex}{Environment.NewLine}");
            }
        }
    }

    private static void ExerciseDesktopAndTrayIcons(string folder)
    {
        var icoPath = SharedWindowIcon.ResolveIconPath()
            ?? throw new InvalidOperationException("找不到可供验证的 countdown-icon.ico。");
        var icoBytes = File.ReadAllBytes(icoPath);

        // 若工作树根与 app/ 同时存在 countdown-icon.ico，确认已构建同步为完全相同字节。
        var repoRoot = ApplicationPaths.ResolveApplicationRoot();
        var repoIco = Path.Combine(repoRoot, "countdown-icon.ico");
        var appIco = Path.Combine(repoRoot, "app", "countdown-icon.ico");
        if (File.Exists(repoIco) && File.Exists(appIco))
        {
            var repoBytes = File.ReadAllBytes(repoIco);
            var appBytes = File.ReadAllBytes(appIco);
            Require(repoBytes.SequenceEqual(appBytes),
                "app/countdown-icon.ico 与仓库根 countdown-icon.ico 字节不一致，请先重新执行 Build。");
            icoPath = appIco;
            icoBytes = appBytes;
        }

        // 1) 解析原始 .ico 目录项：必须精确包含 16, 24, 32, 48, 64, 128, 256 七档独立 32-bit 帧。
        var rawFrames = ParseRawIcoFrames(icoBytes);
        Require(rawFrames.Keys.OrderBy(static size => size).SequenceEqual(ExpectedIconSizes),
            $"countdown-icon.ico 帧尺寸集合不符：{string.Join(",", rawFrames.Keys.OrderBy(static s => s))}");

        // 2) 用 WPF IconBitmapDecoder 解码并检查像素语义：
        //    - 大图标（48/64/128/256）：暮蓝晚空 + 珍珠表盘 + 珊瑚电车车身与暖黄光窗
        //    - 小图标（16/24/32）：简化表盘 + 暮蓝底 + 珊瑚底座，绝非大图标直接糊缩
        //    - 全尺寸在纯白浅底与深暗底均具备清晰轮廓与高对比覆盖
        var decodedFrames = new Dictionary<int, BitmapSource>();
        using (var stream = new MemoryStream(icoBytes, writable: false))
        {
            var decoder = new IconBitmapDecoder(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            Require(decoder.Frames.Count == ExpectedIconSizes.Length,
                $"IconBitmapDecoder 解码帧数异常：{decoder.Frames.Count}");
            foreach (var frame in decoder.Frames)
            {
                Require(frame.PixelWidth == frame.PixelHeight, $"存在非正方形图标帧：{frame.PixelWidth}x{frame.PixelHeight}");
                var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                bgra.Freeze();
                decodedFrames[frame.PixelWidth] = bgra;
            }
        }

        Require(decodedFrames.Keys.OrderBy(static s => s).SequenceEqual(ExpectedIconSizes),
            "IconBitmapDecoder 缺少必需尺寸帧。");

        var large256 = decodedFrames[256];
        foreach (var size in ExpectedIconSizes)
        {
            var frame = decodedFrames[size];
            var pixels = ReadBgraPixels(frame);
            RequireVisibleOnBackground(pixels, size, 255, 255, 255, $"浅色背景 {size}px");
            RequireVisibleOnBackground(pixels, size, 20, 22, 32, $"深色背景 {size}px");

            if (size <= 32)
            {
                VerifySimplifiedSmallIconPixels(pixels, size, large256);
            }
            else
            {
                VerifyCoastalLargeIconPixels(pixels, size);
            }
        }

        // 3) 核验 MinminCountdown.exe 内嵌 Win32 PE 图标资源与 app/countdown-icon.ico 逐帧一致。
        var exePath = Path.Combine(repoRoot, "app", "MinminCountdown.exe");
        if (File.Exists(exePath))
        {
            var exeIconFrames = ReadExeEmbeddedIconResources(exePath);
            Require(exeIconFrames.Keys.OrderBy(static s => s).SequenceEqual(ExpectedIconSizes),
                $"MinminCountdown.exe 内嵌 PE 图标尺寸不全：{string.Join(",", exeIconFrames.Keys.OrderBy(static s => s))}");
            foreach (var size in ExpectedIconSizes)
            {
                Require(exeIconFrames[size].SequenceEqual(rawFrames[size]),
                    $"MinminCountdown.exe 内嵌 {size}px 图标字节与 countdown-icon.ico 不一致。");
            }
        }

        // 4) 核验托盘 TrayIconHost.LoadSmallIcon 在 100%/125%/150%/200% 缩放下精确加载 16/24/24/32px 简化小图标。
        foreach (var (dpiScale, expectedSize) in new[] { (1.0, 16), (1.25, 24), (1.5, 24), (2.0, 32) })
        {
            Require(TrayIconHost.ResolveTrayIconPixelSize(dpiScale) == expectedSize,
                $"托盘缩放 {dpiScale:P0} 期望图标像素尺寸 {expectedSize}，实际 {TrayIconHost.ResolveTrayIconPixelSize(dpiScale)}。");
            using var trayIcon = TrayIconHost.LoadSmallIcon(icoPath, dpiScale);
            Require(trayIcon.Width == expectedSize && trayIcon.Height == expectedSize,
                $"TrayIconHost.LoadSmallIcon({dpiScale:P0}) 返回尺寸 {trayIcon.Width}x{trayIcon.Height}，期望 {expectedSize}x{expectedSize}。");
            using var bmp = trayIcon.ToBitmap();
            var coralBaseFound = false;
            var dialPearlFound = false;
            for (var y = 0; y < bmp.Height; y++)
            {
                for (var x = 0; x < bmp.Width; x++)
                {
                    var p = bmp.GetPixel(x, y);
                    if (p.A < 180) continue;
                    if (y < bmp.Height * 0.65 && p.R >= 235 && p.G >= 225 && p.B >= 210)
                    {
                        dialPearlFound = true;
                    }

                    if (y >= bmp.Height * 0.68 && p.R >= 195 && p.R - p.B >= 80 && p.G >= 65)
                    {
                        coralBaseFound = true;
                    }
                }
            }

            Require(dialPearlFound && coralBaseFound,
                $"托盘 {dpiScale:P0}({expectedSize}px) 实际图标缺少珍珠表盘或珊瑚底座像素。");
        }

        // 5) 核验主窗口、悬浮窗及各类次级窗口均绑定同一多分辨率 Window.Icon，且 Win32 WM_GETICON 有效。
        VerifyAllWindowsShareIcon(icoPath);

        // 6) 导出浅/深背景多尺寸图标实拍拼图 PNG 供人工目视复核。
        var sheetPath = Path.Combine(folder, "28-icons-light-dark-sheet.png");
        RenderIconProofSheet(decodedFrames, sheetPath);
        File.AppendAllText(Path.Combine(folder, "frames.txt"),
            $"{DateTimeOffset.UtcNow:o} 28-icons-light-dark-sheet ico={icoPath} frames={string.Join(",", ExpectedIconSizes)}{Environment.NewLine}");
    }

    private static void ExerciseTrayMenuAndClickRestore(string directory, string folder)
    {
        var settingsPath = Path.Combine(directory, "settings.json");
        var logPath = Path.Combine(directory, "application.jsonl");
        var clock = new FixedClock(BaseMomentUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        using var calendar = new HolidayCalendar(directory, AppContext.BaseDirectory);
        var logger = new DiagnosticLogger(logPath);

        var openManagerCount = 0;
        var restoreCount = 0;
        var resetCount = 0;
        var exitCount = 0;
        var (menu, openManagerItem, restoreItem, resetItem, exitItem) = TrayMenuFactory.Create(
            () => openManagerCount++,
            () => restoreCount++,
            () => resetCount++,
            () => exitCount++);

        var expectedHeaders = new[] { "打开管理窗口", "打开悬浮窗", "复位窗口位置", "退出" };
        var actionItems = new[] { openManagerItem, restoreItem, resetItem, exitItem };
        Require(menu.Items.Count == 5 &&
                actionItems.Select(static item => item.Header as string).SequenceEqual(expectedHeaders) &&
                menu.Items[3] is Separator,
            "AC2: 托盘右键菜单必须精确保留 4 项动作与分隔线，顺序不变。");

        Window? menuOwner = null;
        IDisposable? menuInput = null;
        try
        {
            menuOwner = new Window
            {
                Title = "Issue405 Tray Menu Host",
                Width = 200,
                Height = 100,
                Left = 24,
                Top = 24,
                ShowInTaskbar = false,
                Content = new Border()
            };
            menuOwner.Show();
            menuOwner.Activate();
            WindowValidationInput.Pump(menuOwner.Dispatcher);

            menu.PlacementTarget = menuOwner;
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = 40;
            menu.VerticalOffset = 100;
            menu.IsOpen = true;
            WindowValidationInput.Pump(menu.Dispatcher);
            menu.UpdateLayout();
            CaptureElement(menu, folder, "32-tray-menu-open");

            menuInput = WindowValidationInput.AcquireContextMenuInputForValidation(menu);
            Keyboard.Focus(menu);
            WindowValidationInput.Pump(menu.Dispatcher);
            WindowValidationInput.RaiseKey(menu, Key.Down);
            WindowValidationInput.Pump(menu.Dispatcher);
            Require(openManagerItem.IsHighlighted && openManagerItem.IsKeyboardFocused,
                "AC2: 托盘菜单键盘导航必须高亮首项「打开管理窗口」。");
            CaptureElement(menu, folder, "32-tray-menu-highlight");

            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(
                    Colors.Black, Colors.White, Colors.DarkSlateGray, Colors.White,
                    Colors.Yellow, Colors.Black, Colors.Silver));
                WindowValidationInput.Pump(menu.Dispatcher);
                menu.UpdateLayout();
                Require(menu.Background is SolidColorBrush { Color: var hcBg } && hcBg == Colors.Black &&
                        openManagerItem.Background is SolidColorBrush { Color: var hcHi } && hcHi == Colors.Yellow &&
                        openManagerItem.Foreground is SolidColorBrush { Color: var hcFg } && hcFg == Colors.Black,
                    "AC2: 托盘菜单在系统高对比度下未正确切换配色。");
                CaptureElement(menu, folder, "32-tray-menu-contrast");
            }

            WindowValidationInput.Pump(menu.Dispatcher);
            Require(menu.Background is SolidColorBrush { Color: var restoredBg } &&
                    restoredBg == ApplicationTheme.DayColorFor("OverlaySurfaceBrush"),
                "AC2: 关闭系统高对比度后托盘菜单未恢复日间表面色。");
        }
        finally
        {
            menu.IsOpen = false;
            WindowValidationInput.Pump(menu.Dispatcher);
            menuInput?.Dispose();
            menuOwner?.Close();
        }

        // 托盘单击恢复：收起到托盘后单击图标恢复悬浮窗，保留当前工作区、未保存草稿与手动位置。
        MainWindow? main = null;
        FloatingWindow? floating = null;
        FloatingTrayController? tray = null;
        try
        {
            var lifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory),
                window =>
                {
                    SharedWindowIcon.ApplyTo(window);
                    main = window;
                });
            floating = new FloatingWindow(workspace, calendar, lifecycle, AppContext.BaseDirectory);
            SharedWindowIcon.ApplyTo(floating);
            floating.Show();
            WindowValidationInput.Pump(floating.Dispatcher);

            var workArea = MonitorWorkAreaResolver.ResolveForWindow(floating).WorkAreaDip;
            var manualLeft = workArea.Left + 88;
            var manualTop = workArea.Top + 76;
            floating.Left = manualLeft;
            floating.Top = manualTop;
            WindowValidationInput.Pump(floating.Dispatcher);

            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.FloatingNoteText.Text = "托盘单击保留草稿";
            WindowValidationInput.Pump(floating.Dispatcher);

            tray = new FloatingTrayController(
                floating,
                SharedWindowIcon.ResolveIconPath() ?? Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
                canTransition: static () => true,
                foregroundInterop: new AlwaysAcceptForegroundInterop(),
                attachShellNotifyIcon: false,
                openManager: () => lifecycle.RestorePreservingState());

            var restoredEvents = 0;
            tray.Restored += (_, _) => restoredEvents++;

            tray.MinimizeToTray();
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(!floating.IsVisible && tray.IsTrayIconVisible,
                "AC2: 收起到托盘后悬浮窗应隐藏且托盘图标常驻可见。");

            tray.InvokeIconClickForValidation();
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(restoredEvents == 1 &&
                    floating.IsVisible &&
                    floating.WindowState == WindowState.Normal &&
                    tray.IsTrayIconVisible &&
                    floating.FloatingNotesButton.IsChecked == true &&
                    string.Equals(floating.FloatingNoteText.Text, "托盘单击保留草稿", StringComparison.Ordinal) &&
                    Math.Abs(floating.Left - manualLeft) <= 1.0 &&
                    Math.Abs(floating.Top - manualTop) <= 1.0,
                $"AC2: 托盘单击恢复必须保留便签工作区、草稿与手动位置（left={floating.Left}/{manualLeft}, top={floating.Top}/{manualTop}）。");
        }
        finally
        {
            tray?.Dispose();
            floating?.Close();
            main?.Close();
        }
    }

    private static void ExerciseResetAndManualPlacementProtection(string directory)
    {
        var settingsPath = Path.Combine(directory, "settings.json");
        var logPath = Path.Combine(directory, "application.jsonl");
        var clock = new MutableClock(BaseMomentUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        using var calendar = new HolidayCalendar(directory, AppContext.BaseDirectory);
        var logger = new DiagnosticLogger(logPath);

        MainWindow? main = null;
        FloatingWindow? floating = null;
        FloatingTrayController? tray = null;
        using var monitors = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1.0, 1.0),
            new MonitorWorkArea(new Rect(-1536, 0, 1536, 826), 1.25, 1.25));
        try
        {
            var lifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory),
                window =>
                {
                    SharedWindowIcon.ApplyTo(window);
                    window.CloseRequested += (_, _) => window.Hide();
                    window.MinimizeToTrayRequested += (_, _) => ManagerWindowRestore.HideManagerOnly(window);
                    main = window;
                });

            floating = new FloatingWindow(workspace, calendar, lifecycle, AppContext.BaseDirectory);
            floating.Show();
            WindowValidationInput.Pump(floating.Dispatcher);

            // 1) 普通时钟刷新与数据刷新绝不覆盖用户手动拖放位置
            var manualFloatingLeft = -1320.0;
            var manualFloatingTop = 128.0;
            floating.Left = manualFloatingLeft;
            floating.Top = manualFloatingTop;
            WindowValidationInput.Pump(floating.Dispatcher);

            for (var step = 1; step <= 4; step++)
            {
                clock.Advance(TimeSpan.FromSeconds(15));
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            SaveNote(workspace, "普通刷新不改手动位置验证便签", floating.Dispatcher);
            floating.UpdateTime(clock.UtcNow.AddSeconds(10));
            WindowValidationInput.Pump(floating.Dispatcher);

            Require(Math.Abs(floating.Left - manualFloatingLeft) <= 0.5 &&
                    Math.Abs(floating.Top - manualFloatingTop) <= 0.5,
                $"AC2: 普通定时刷新或数据刷新覆盖了悬浮窗手动位置（actual=({floating.Left},{floating.Top}), expected=({manualFloatingLeft},{manualFloatingTop})）。");

            // 2) Ctrl+R 把离屏悬浮窗夹回当前显示器工作区
            floating.Left = -1850.0;
            floating.Top = -140.0;
            WindowValidationInput.Pump(floating.Dispatcher);
            WindowValidationInput.RaisePreviewKey(floating, Key.R, ModifierKeys.Control);
            WindowValidationInput.Pump(floating.Dispatcher);
            var secondaryArea = new Rect(-1536, 0, 1536, 826);
            Require(WindowStrictlyInsideWorkArea(floating, secondaryArea),
                $"AC2: Ctrl+R 未将离屏悬浮窗夹回副屏工作区（left={floating.Left}, top={floating.Top}）。");

            // 3) 托盘「复位窗口位置」能恢复隐藏离屏窗口并夹回工作区
            tray = new FloatingTrayController(
                floating,
                SharedWindowIcon.ResolveIconPath() ?? Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
                canTransition: static () => true,
                foregroundInterop: new AlwaysAcceptForegroundInterop(),
                attachShellNotifyIcon: false,
                openManager: () => lifecycle.RestorePreservingState());

            floating.Left = -1900.0;
            floating.Top = 980.0;
            floating.Hide();
            WindowValidationInput.Pump(floating.Dispatcher);
            tray.InvokeResetPositionForValidation();
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(floating.IsVisible &&
                    floating.WindowState == WindowState.Normal &&
                    WindowStrictlyInsideWorkArea(floating, secondaryArea),
                $"AC2: 托盘复位未恢复并夹回离屏隐藏悬浮窗（visible={floating.IsVisible}, left={floating.Left}, top={floating.Top}）。");

            // 4) 管理窗口收起后经托盘「打开管理窗口」重开：保留工作区、未保存草稿与手动位置，普通刷新不覆盖手动位置
            main = lifecycle.EnsureCreated();
            main.Show();
            WindowValidationInput.Pump(main.Dispatcher);
            main.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(main.Dispatcher);
            main.NoteText.Text = "管理窗重开保留便签草稿";
            main.MonthlySalary.Text = "12345.67";
            var manualMainLeft = 64.0;
            var manualMainTop = 32.0;
            main.Left = manualMainLeft;
            main.Top = manualMainTop;
            WindowValidationInput.Pump(main.Dispatcher);

            // 普通刷新不覆盖管理窗手动位置
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow.AddMinutes(1)));
            SaveNote(workspace, "管理窗数据刷新验证便签", main.Dispatcher);
            WindowValidationInput.Pump(main.Dispatcher);
            Require(Math.Abs(main.Left - manualMainLeft) <= 1.0 &&
                    Math.Abs(main.Top - manualMainTop) <= 1.0,
                $"AC2: 普通刷新覆盖了管理窗口手动位置（actual=({main.Left},{main.Top})）。");

            main.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowValidationInput.Pump(main.Dispatcher);
            Require(!main.IsVisible, "AC2: 管理窗口关闭按钮应仅收起隐藏。");

            tray.InvokeOpenManagerForValidation();
            WindowValidationInput.Pump(main.Dispatcher);
            Require(main.IsVisible &&
                    main.NotesTab.IsChecked == true &&
                    string.Equals(main.NoteText.Text, "管理窗重开保留便签草稿", StringComparison.Ordinal) &&
                    main.DescribeUnsavedExitWork()?.Contains("显示设置", StringComparison.Ordinal) == true &&
                    main.DescribeUnsavedExitWork()?.Contains("便签编辑器", StringComparison.Ordinal) == true,
                "AC2: 托盘重新打开管理窗口未保留便签工作区与未保存草稿。");
        }
        finally
        {
            tray?.Dispose();
            floating?.Close();
            main?.Close();
        }
    }

    private static void ExerciseHideKeepsRemindersAndThreePathSafeExit(string directory, string folder)
    {
        var settingsPath = Path.Combine(directory, "settings.json");
        var logPath = Path.Combine(directory, "application.jsonl");
        var clock = new MutableClock(BaseMomentUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        using var calendar = new HolidayCalendar(directory, AppContext.BaseDirectory);
        var logger = new DiagnosticLogger(logPath);

        // 准备一条用于编辑草稿验证的倒计时，以及一条即将到点的提醒便签。
        var dispatcher = Dispatcher.CurrentDispatcher;
        var countdownId = SaveCountdown(workspace, "安全退出倒计时目标", 3, dispatcher);
        var dueRule = new AbsoluteOnceReminderRule("issue405-rule-1", BaseMomentUtc.AddMinutes(5));
        Apply(
            workspace,
            new SaveNoteChange(null, "收起管理窗仍须送达的提醒", null, false, Array.Empty<string>(), new ReminderRule[] { dueRule }),
            dispatcher);

        MainWindow? main = null;
        FloatingWindow? floating = null;
        FloatingTrayController? tray = null;
        ReminderDeliveryCoordinator? coordinator = null;
        var shuttingDown = false;
        var exitConfirmCount = 0;
        using var motion = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);

        try
        {
            var lifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory),
                window =>
                {
                    SharedWindowIcon.ApplyTo(window);
                    window.CloseRequested += (_, _) => window.Hide();
                    window.MinimizeToTrayRequested += (_, _) => ManagerWindowRestore.HideManagerOnly(window);
                    window.Closing += (_, args) =>
                    {
                        if (shuttingDown) return;
                        args.Cancel = true;
                        window.Hide();
                    };
                    main = window;
                });

            main = lifecycle.EnsureCreated();
            floating = new FloatingWindow(workspace, calendar, lifecycle, AppContext.BaseDirectory);
            SharedWindowIcon.ApplyTo(floating);

            coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () =>
                {
                    var center = new ReminderCenterWindow(floating, logger, assetRoot: AppContext.BaseDirectory);
                    SharedWindowIcon.ApplyTo(center);
                    return center;
                },
                (kind, id) => lifecycle.OpenReminderSource(kind, id),
                logger.Error);

            void RequestShutdown()
            {
                if (shuttingDown) return;
                var reasons = new List<string>();
                if (main?.DescribeUnsavedExitWork() is { } mainReason) reasons.Add(mainReason);
                if (floating?.DescribeUnsavedExitWork() is { } floatingReason) reasons.Add(floatingReason);
                var owner = floating is { IsVisible: true } ? (Window)floating
                    : main is { IsVisible: true } ? main : floating!;
                exitConfirmCount++;
                if (!ProcessExitConfirmation.Confirm(owner, reasons))
                {
                    return;
                }

                shuttingDown = true;
                coordinator?.Dispose();
                floating?.Close();
                main?.Close();
            }

            FloatingWindowCloseBridge.Attach(floating, RequestShutdown, () => shuttingDown);
            floating.ExitRequested += (_, _) => RequestShutdown();
            tray = new FloatingTrayController(
                floating,
                SharedWindowIcon.ResolveIconPath() ?? Path.Combine(AppContext.BaseDirectory, "countdown-icon.ico"),
                canTransition: () => !shuttingDown,
                foregroundInterop: new AlwaysAcceptForegroundInterop(),
                attachShellNotifyIcon: false,
                openManager: () => lifecycle.RestorePreservingState());
            tray.ExitRequested += (_, _) => RequestShutdown();

            main.Show();
            floating.Show();
            WindowValidationInput.Pump(floating.Dispatcher);

            // 1) 管理窗口点关闭/收起仅隐藏，绝不停止后台提醒调度与送达
            main.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowValidationInput.Pump(main.Dispatcher);
            Require(!main.IsVisible && floating.IsVisible && coordinator.IsDispatching,
                "AC3: 管理窗口关闭仅隐藏，不得停止悬浮窗或提醒调度。");

            clock.Advance(TimeSpan.FromMinutes(6));
            coordinator.Tick(clock.UtcNow);
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(coordinator.ActiveEntryCount == 1 && coordinator.ActiveSurface?.IsVisible == true,
                "AC3: 管理窗口隐藏后，到点提醒仍必须正常调度并弹出提醒中心。");
            coordinator.ActiveSurface!.ForceClose();
            WindowValidationInput.Pump(floating.Dispatcher);

            // 2) 搜索词绝不当作未保存草稿（负例对照）
            main.Show();
            WindowValidationInput.Pump(main.Dispatcher);
            main.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(main.Dispatcher);
            main.NoteSearch.Text = "仅搜索词不是草稿";
            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.FloatingNoteSearch.Text = "悬浮搜索词不是草稿";
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(main.DescribeUnsavedExitWork() is null && floating.DescribeUnsavedExitWork() is null,
                $"AC3: 搜索词被误报为未保存草稿（main=「{main.DescribeUnsavedExitWork()}」, floating=「{floating.DescribeUnsavedExitWork()}」）。");

            // 干净状态确认对照（仅搜索词，无草稿 -> 不得出现“未保存”，必须包含“退出后不再提醒”）
            var cleanChecked = false;
            ObserveConfirmationDialog(floating, dialog =>
            {
                CaptureElement(dialog, folder, "35-exit-confirm-clean");
                cleanChecked =
                    string.Equals(dialog.Title, "退出敏敏子倒计时", StringComparison.Ordinal) &&
                    dialog.BodyText.Text.Contains("退出后不再提醒", StringComparison.Ordinal) &&
                    !dialog.BodyText.Text.Contains("未保存", StringComparison.Ordinal) &&
                    dialog.CancelButton.IsDefault &&
                    dialog.CancelButton.IsCancel &&
                    dialog.CancelButton.IsKeyboardFocused;
                PressKeyOnDialog(dialog, dialog.CancelButton, Key.Escape);
            }, () => tray.InvokeExitForValidation());
            Require(cleanChecked && !shuttingDown && floating.IsVisible && coordinator.IsDispatching,
                "AC3: 干净状态退出确认必须说明停止提醒、不误报未保存、默认聚焦取消且 Esc 不退出。");

            // 3) 构造完整未保存草稿：倒计时编辑 + 便签编辑草稿 + 显示设置草稿 + 悬浮窗快速新增草稿
            main.ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(main.Dispatcher);
            var editCountdownButton = VisualDescendants<Button>(main.CountdownRows).FirstOrDefault(button =>
                string.Equals(button.Content?.ToString(), "编辑", StringComparison.Ordinal) &&
                string.Equals(button.Tag as string, countdownId, StringComparison.OrdinalIgnoreCase));
            Require(editCountdownButton is not null, "AC3: 未找到倒计时行的编辑按钮。");
            editCountdownButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowValidationInput.Pump(main.Dispatcher);
            main.NoteText.Text = "未保存便签草稿内容";
            main.MonthlySalary.Text = "23456.78";
            floating.FloatingAddNoteToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.FloatingNoteText.Text = "悬浮快速新增未保存草稿";
            WindowValidationInput.Pump(floating.Dispatcher);

            var mainDirty = main.DescribeUnsavedExitWork() ?? string.Empty;
            var floatingDirty = floating.DescribeUnsavedExitWork() ?? string.Empty;
            Require(mainDirty.Contains("显示设置", StringComparison.Ordinal) &&
                    mainDirty.Contains("倒计时编辑器", StringComparison.Ordinal) &&
                    mainDirty.Contains("便签编辑器", StringComparison.Ordinal) &&
                    floatingDirty.Contains("悬浮窗便签草稿", StringComparison.Ordinal),
                $"AC3: DescribeUnsavedExitWork 未覆盖全部实际未保存草稿（main=「{mainDirty}」, floating=「{floatingDirty}」）。");

            // 路径 1：托盘「退出」 -> 检查草稿清单、高对比、默认聚焦取消、Esc 取消并准确恢复焦点到 FloatingNoteText
            floating.Activate();
            Keyboard.Focus(floating.FloatingNoteText);
            WindowValidationInput.Pump(floating.Dispatcher);
            Require(floating.FloatingNoteText.IsKeyboardFocused, "AC3 前置：悬浮便签草稿框未取得初始焦点。");

            var trayExitChecked = false;
            ObserveConfirmationDialog(floating, dialog =>
            {
                CaptureElement(dialog, folder, "35-exit-confirm-drafts");
                var body = dialog.BodyText.Text;
                var textOk =
                    body.Contains("退出后不再提醒", StringComparison.Ordinal) &&
                    body.Contains("显示设置", StringComparison.Ordinal) &&
                    body.Contains("倒计时编辑器", StringComparison.Ordinal) &&
                    body.Contains("便签编辑器", StringComparison.Ordinal) &&
                    body.Contains("悬浮窗便签草稿", StringComparison.Ordinal) &&
                    !body.Contains("仅搜索词不是草稿", StringComparison.Ordinal) &&
                    !body.Contains("悬浮搜索词不是草稿", StringComparison.Ordinal);
                var safeDefaultOk =
                    dialog.CancelButton.IsDefault &&
                    dialog.CancelButton.IsCancel &&
                    dialog.CancelButton.IsKeyboardFocused &&
                    !dialog.ConfirmButton.IsDefault &&
                    !dialog.ConfirmButton.IsCancel &&
                    string.Equals(dialog.ConfirmButton.Content?.ToString(), "退出", StringComparison.Ordinal);

                using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(
                        Colors.Black, Colors.White, Colors.DarkSlateGray, Colors.White,
                        Colors.Yellow, Colors.Black, Colors.Silver));
                    WindowValidationInput.Pump(dialog.Dispatcher);
                    CaptureElement(dialog, folder, "35-exit-confirm-contrast");
                }

                WindowValidationInput.Pump(dialog.Dispatcher);
                trayExitChecked = textOk && safeDefaultOk;
                PressKeyOnDialog(dialog, dialog.CancelButton, Key.Escape);
            }, () => tray.InvokeExitForValidation());

            WindowValidationInput.Pump(floating.Dispatcher);
            Require(trayExitChecked && !shuttingDown && floating.IsVisible && coordinator.IsDispatching &&
                    floating.FloatingNoteText.IsKeyboardFocused &&
                    string.Equals(floating.FloatingNoteText.Text, "悬浮快速新增未保存草稿", StringComparison.Ordinal),
                $"AC3 路径1（托盘退出）取消失败或未恢复原控件焦点（focused={Keyboard.FocusedElement}）。");

            // 路径 2：悬浮窗退出按钮 -> Enter 默认安全取消且恢复焦点到 CloseFloatingButton
            floating.Activate();
            Keyboard.Focus(floating.CloseFloatingButton);
            WindowValidationInput.Pump(floating.Dispatcher);
            var floatingButtonExitChecked = false;
            ObserveConfirmationDialog(floating, dialog =>
            {
                floatingButtonExitChecked =
                    dialog.BodyText.Text.Contains("退出后不再提醒", StringComparison.Ordinal) &&
                    dialog.BodyText.Text.Contains("悬浮窗便签草稿", StringComparison.Ordinal) &&
                    dialog.CancelButton.IsDefault &&
                    dialog.CancelButton.IsKeyboardFocused;
                PressKeyOnDialog(dialog, dialog.CancelButton, Key.Enter);
            }, () => floating.CloseFloatingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));

            WindowValidationInput.Pump(floating.Dispatcher);
            Require(floatingButtonExitChecked && !shuttingDown && floating.IsVisible && coordinator.IsDispatching &&
                    floating.CloseFloatingButton.IsKeyboardFocused,
                $"AC3 路径2（悬浮窗退出按钮）取消失败或未恢复原焦点（focused={Keyboard.FocusedElement}）。");

            // 路径 3：打开的窗口按 Alt+F4（Win32 WM_CLOSE 走 FloatingWindowCloseBridge）-> Esc 取消并恢复焦点，最后确认退出
            floating.Activate();
            Keyboard.Focus(floating.FloatingNoteText);
            WindowValidationInput.Pump(floating.Dispatcher);
            var altF4CancelChecked = false;
            ObserveConfirmationDialog(floating, dialog =>
            {
                altF4CancelChecked =
                    dialog.BodyText.Text.Contains("退出后不再提醒", StringComparison.Ordinal) &&
                    dialog.BodyText.Text.Contains("倒计时编辑器", StringComparison.Ordinal) &&
                    dialog.CancelButton.IsDefault &&
                    dialog.CancelButton.IsKeyboardFocused;
                PressKeyOnDialog(dialog, dialog.CancelButton, Key.Escape);
            }, () =>
            {
                var hwnd = new WindowInteropHelper(floating).Handle;
                NativeWindowMessage.Send(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
                WindowValidationInput.Pump(floating.Dispatcher);
            });

            WindowValidationInput.Pump(floating.Dispatcher);
            Require(altF4CancelChecked && !shuttingDown && floating.IsVisible && coordinator.IsDispatching &&
                    floating.FloatingNoteText.IsKeyboardFocused,
                $"AC3 路径3（Alt+F4/WM_CLOSE）取消失败或未恢复焦点（focused={Keyboard.FocusedElement}）。");

            // 确认退出：仅点击「退出」确认后才真正关停并停止提醒
            ObserveConfirmationDialog(floating, dialog =>
            {
                Require(WindowValidationInput.InvokeButton(dialog.ConfirmButton), "AC3: 无法点击退出确认按钮。");
            }, () =>
            {
                var hwnd = new WindowInteropHelper(floating).Handle;
                NativeWindowMessage.Send(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
                WindowValidationInput.Pump(floating.Dispatcher);
            });

            WindowValidationInput.Pump(floating.Dispatcher);
            Require(shuttingDown && !floating.IsVisible && !coordinator.IsDispatching && exitConfirmCount == 5,
                $"AC3: 确认退出后必须停止提醒并关闭窗口（shuttingDown={shuttingDown}, visible={floating.IsVisible}, dispatching={coordinator.IsDispatching}, offers={exitConfirmCount}）。");
        }
        finally
        {
            shuttingDown = true;
            coordinator?.Dispose();
            tray?.Dispose();
            if (floating is { IsLoaded: true }) floating.Close();
            if (main is { IsLoaded: true }) main.Close();
        }
    }

    private static void ExerciseExternalCloseIsolatedZeroBlock(string directory, string folder)
    {
        var repoRoot = ApplicationPaths.ResolveApplicationRoot();
        var sourceAppDir = Path.Combine(repoRoot, "app");
        var sourceExe = Path.Combine(sourceAppDir, "MinminCountdown.exe");
        if (!File.Exists(sourceExe))
        {
            throw new InvalidOperationException($"未找到构建后的宿主程序以验证外部关闭：{sourceExe}");
        }

        // 复制到隔离临时安装根（install-root/app），避免任何运行回执或日志写入工作树。
        var installRoot = Path.Combine(directory, "install-root");
        var targetAppDir = Path.Combine(installRoot, "app");
        CopyDirectory(sourceAppDir, targetAppDir);

        // 预写入基线 settings.json 并记录原始 SHA-256，用于证明外部关闭不额外保存草稿、不改写设置文件。
        var settingsPath = Path.Combine(installRoot, "settings.json");
        var seed = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(BaseMomentUtc)));
        SaveNote(seed, "外部关闭原样保留便签", Dispatcher.CurrentDispatcher);
        var settingsHashBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(settingsPath)));

        var logPath = Path.Combine(installRoot, "logs", "application.jsonl");
        using var refusingProxy = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        refusingProxy.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var proxyPort = ((IPEndPoint)refusingProxy.LocalEndPoint!).Port;

        Process? child = null;
        try
        {
            var startInfo = new ProcessStartInfo(Path.Combine(targetAppDir, "MinminCountdown.exe"))
            {
                WorkingDirectory = installRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            foreach (var arg in new[]
                     {
                         "--exit-after-ready-for-test",
                         "--exit-after-ready-seconds", "120",
                         "--settings-file", settingsPath,
                         "--diagnostic-log-path", logPath
                     })
            {
                startInfo.ArgumentList.Add(arg);
            }

            foreach (var proxyVar in new[] { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY" })
            {
                startInfo.Environment[proxyVar] = $"http://127.0.0.1:{proxyPort}";
            }

            startInfo.Environment.Remove("NO_PROXY");
            child = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动隔离 MinminCountdown.exe。");
            var stdoutTask = child.StandardOutput.ReadToEndAsync();
            var stderrTask = child.StandardError.ReadToEndAsync();

            var receiptPath = Path.Combine(installRoot, "runtime-status.json");
            var deadline = DateTimeOffset.UtcNow.AddSeconds(45);
            IntPtr floatingHwnd = IntPtr.Zero;
            while (floatingHwnd == IntPtr.Zero && !child.HasExited && DateTimeOffset.UtcNow < deadline)
            {
                if (File.Exists(receiptPath))
                {
                    floatingHwnd = FindProcessTopLevelWindowByTitle(child.Id, "敏敏子悬浮窗");
                }

                if (floatingHwnd == IntPtr.Zero)
                {
                    Thread.Sleep(50);
                }
            }

            Require(floatingHwnd != IntPtr.Zero, "AC4: 隔离实例首帧就绪后未找到悬浮窗句柄。");
            var ownerHwnd = GetWindow(floatingHwnd, 4); // GW_OWNER
            Require(ownerHwnd != IntPtr.Zero && !IsWindowVisible(ownerHwnd),
                "AC4: 悬浮窗的不可见 Win32 所有者窗口未就绪。");
            Require(PostMessageW(ownerHwnd, 0x0010, IntPtr.Zero, IntPtr.Zero),
                "AC4: 向隐藏所有者投递 WM_CLOSE 失败。");

            var exited = child.WaitForExit(20_000);
            Require(exited, "AC4: 外部关闭后隔离实例未在期限内自动结束（可能被阻塞）。");
            var exitCode = child.ExitCode;
            var stderr = stderrTask.GetAwaiter().GetResult();
            _ = stdoutTask.GetAwaiter().GetResult();

            var events = ReadDiagnosticEventNames(logPath, child.Id);
            var settingsHashAfter = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(settingsPath)));

            File.AppendAllText(Path.Combine(folder, "frames.txt"),
                $"{DateTimeOffset.UtcNow:o} AC4-external-close pid={child.Id} exitCode={exitCode} events={string.Join(",", events)} settingsUnchanged={settingsHashBefore == settingsHashAfter}{Environment.NewLine}");

            Require(exitCode == 0, $"AC4: 外部关闭退出码必须为 0，实际为 {exitCode}；stderr={stderr}");
            Require(events.Count(static e => e == "ExitConfirmationSkippedExternalClose") == 1 &&
                    events.Count(static e => e == "ProcessExited") == 1 &&
                    events.Count(static e => e == "ExitConfirmationOffered") == 0 &&
                    events.Count(static e => e == "FatalUnhandledException") == 0,
                $"AC4: 外部关闭诊断事件异常：[{string.Join(", ", events)}]");
            Require(string.Equals(settingsHashBefore, settingsHashAfter, StringComparison.Ordinal),
                "AC4: 无可见确认宿主的外部关闭不得额外改写 settings.json。");
        }
        finally
        {
            if (child is not null)
            {
                if (!child.HasExited)
                {
                    child.Kill();
                    child.WaitForExit(5000);
                }

                child.Dispose();
            }
        }
    }

    private static void VerifySimplifiedSmallIconPixels(byte[] pixels, int size, BitmapSource large256)
    {
        var pearlDialCount = 0;
        var coralBaseCount = 0;
        var indigoFillCount = 0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var idx = (y * size + x) * 4;
                var b = pixels[idx];
                var g = pixels[idx + 1];
                var r = pixels[idx + 2];
                var a = pixels[idx + 3];
                if (a < 180) continue;
                if (y >= size * 0.14 && y <= size * 0.66 && r >= 235 && g >= 225 && b >= 205)
                {
                    pearlDialCount++;
                }

                if (y >= size * 0.68 && y <= size * 0.92 && r >= 195 && r - b >= 85 && g >= 65)
                {
                    coralBaseCount++;
                }

                if (b > r + 15 && b >= 70 && b <= 135 && r >= 35 && r <= 85)
                {
                    indigoFillCount++;
                }
            }
        }

        Require(pearlDialCount >= Math.Max(12, size * size / 14),
            $"AC1: {size}px 小图标缺少高对比珍珠白表盘像素（count={pearlDialCount}）。");
        Require(coralBaseCount >= Math.Max(8, size * size / 28),
            $"AC1: {size}px 小图标缺少珊瑚红底座像素（count={coralBaseCount}）。");
        Require(indigoFillCount >= Math.Max(12, size * size / 16),
            $"AC1: {size}px 小图标缺少暮蓝底色对比轮廓（count={indigoFillCount}）。");

        // 负例校验：把 256px 大图标直接缩放到 size×size，验证 16/24/32 绝不是大图标糊缩。
        var scaled = new TransformedBitmap(large256, new ScaleTransform(size / 256.0, size / 256.0));
        var downscaled = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        var downPixels = ReadBgraPixels(downscaled);
        double totalDiff = 0;
        var channelCount = size * size * 3;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            totalDiff += Math.Abs(pixels[i] - downPixels[i]) +
                         Math.Abs(pixels[i + 1] - downPixels[i + 1]) +
                         Math.Abs(pixels[i + 2] - downPixels[i + 2]);
        }

        var meanAbsDiff = totalDiff / channelCount;
        Require(meanAbsDiff >= 25.0,
            $"AC1: {size}px 小图标与 256px 大图标缩小图过于接近（MAD={meanAbsDiff:F1}），疑似直接糊缩而非独立简化设计。");
    }

    private static void VerifyCoastalLargeIconPixels(byte[] pixels, int size)
    {
        var duskSkyCount = 0;
        var pearlClockCount = 0;
        var coralTramCount = 0;
        var warmWindowCount = 0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var idx = (y * size + x) * 4;
                var b = pixels[idx];
                var g = pixels[idx + 1];
                var r = pixels[idx + 2];
                var a = pixels[idx + 3];
                if (a < 200) continue;

                if (y >= size * 0.08 && y <= size * 0.36 && b > r + 18 && b >= 170)
                {
                    duskSkyCount++;
                }

                if (y >= size * 0.14 && y <= size * 0.48 && x >= size * 0.30 && x <= size * 0.70 &&
                    r >= 235 && g >= 230 && b >= 218)
                {
                    pearlClockCount++;
                }

                if (y >= size * 0.64 && y <= size * 0.78 && x >= size * 0.10 && x <= size * 0.76 &&
                    r >= 170 && r - g >= 75 && r - b >= 80)
                {
                    coralTramCount++;
                }

                if (y >= size * 0.58 && y <= size * 0.70 && x >= size * 0.12 && x <= size * 0.74 &&
                    r >= 210 && g >= 160 && b <= 175)
                {
                    warmWindowCount++;
                }
            }
        }

        var area = size * size;
        Require(duskSkyCount >= Math.Max(20, area / 60), $"AC1: {size}px 大图标缺少暮蓝晚空像素（count={duskSkyCount}）。");
        Require(pearlClockCount >= Math.Max(20, area / 40), $"AC1: {size}px 大图标缺少清晰珍珠表盘（count={pearlClockCount}）。");
        Require(coralTramCount >= Math.Max(20, area / 65), $"AC1: {size}px 大图标缺少珊瑚红电车车身（count={coralTramCount}）。");
        Require(warmWindowCount >= Math.Max(10, area / 120), $"AC1: {size}px 大图标缺少电车暖光车窗（count={warmWindowCount}）。");
    }

    private static void RequireVisibleOnBackground(byte[] pixels, int size, byte bgR, byte bgG, byte bgB, string label)
    {
        var distinctPixels = 0;
        var total = size * size;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3] / 255.0;
            var r = pixels[i + 2] * alpha + bgR * (1.0 - alpha);
            var g = pixels[i + 1] * alpha + bgG * (1.0 - alpha);
            var b = pixels[i] * alpha + bgB * (1.0 - alpha);
            var dist = Math.Sqrt((r - bgR) * (r - bgR) + (g - bgG) * (g - bgG) + (b - bgB) * (b - bgB));
            if (dist >= 60.0)
            {
                distinctPixels++;
            }
        }

        var ratio = (double)distinctPixels / total;
        Require(ratio >= 0.25, $"AC1: {label} 可辨识像素占比过低（{ratio:P1} < 25%）。");
    }

    private static void VerifyAllWindowsShareIcon(string expectedIcoPath)
    {
        var tempRoot = Directory.CreateTempSubdirectory("MinminCountdown-icon-windows-");
        var settingsPath = Path.Combine(tempRoot.FullName, "settings.json");
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(BaseMomentUtc)));
        using var calendar = new HolidayCalendar(tempRoot.FullName, AppContext.BaseDirectory);
        var logger = new DiagnosticLogger(Path.Combine(tempRoot.FullName, "app.jsonl"));

        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderCenterWindow? reminder = null;
        ReminderRulesEditorWindow? rules = null;
        SettingsRecoveryWindow? recovery = null;
        InstanceActivationFailureWindow? activation = null;
        ConfirmationDialog? confirmation = null;
        try
        {
            var lifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory),
                window => SharedWindowIcon.ApplyTo(window));
            main = lifecycle.EnsureCreated();
            floating = new FloatingWindow(workspace, calendar, lifecycle, AppContext.BaseDirectory);
            reminder = new ReminderCenterWindow(floating, logger, assetRoot: AppContext.BaseDirectory);
            rules = new ReminderRulesEditorWindow(Array.Empty<ReminderRule>(), new FixedClock(BaseMomentUtc));
            recovery = SettingsRecoveryWindow.CreateForValidation("图标验证", canRecover: true);
            activation = InstanceActivationFailureWindow.CreateForValidation();

            var windows = new Window[] { main, floating, reminder, rules, recovery, activation };
            foreach (var window in windows)
            {
                PrepareOffscreen(window);
                window.Show();
                WindowValidationInput.Pump(window.Dispatcher);
                VerifyWindowIcon(window, expectedIcoPath);
            }

            confirmation = new ConfirmationDialog(main, "退出敏敏子倒计时", "退出后不再提醒。确定退出吗？", "退出", "DangerButton");
            PrepareOffscreen(confirmation);
            confirmation.Show();
            WindowValidationInput.Pump(confirmation.Dispatcher);
            VerifyWindowIcon(confirmation, expectedIcoPath);

            // 验证主窗口真实 Win32 HWND 已收到 WM_SETICON（ICON_SMALL=0、ICON_BIG=1 均非零）
            var mainHwnd = new WindowInteropHelper(main).Handle;
            var smallIcon = SendMessageW(mainHwnd, 0x007F, IntPtr.Zero, IntPtr.Zero);
            var bigIcon = SendMessageW(mainHwnd, 0x007F, (IntPtr)1, IntPtr.Zero);
            Require(smallIcon != IntPtr.Zero && bigIcon != IntPtr.Zero,
                $"AC1: 主窗口 Win32 HWND 未挂接大/小图标句柄（small={smallIcon}, big={bigIcon}）。");
        }
        finally
        {
            confirmation?.Close();
            activation?.Close();
            recovery?.Close();
            rules?.Close();
            reminder?.ForceClose();
            floating?.Close();
            main?.Close();
            try { tempRoot.Delete(recursive: true); } catch { }
        }
    }

    private static void VerifyWindowIcon(Window window, string expectedIcoPath)
    {
        Require(window.Icon is BitmapFrame { Decoder: IconBitmapDecoder decoder } &&
                decoder.Frames.Select(static f => f.PixelWidth).OrderBy(static s => s).SequenceEqual(ExpectedIconSizes),
            $"AC1: 窗口 {window.GetType().Name} 未加载完整 7 档多分辨率 countdown-icon.ico（path={expectedIcoPath}）。");
    }

    private static void RenderIconProofSheet(IReadOnlyDictionary<int, BitmapSource> frames, string outputPath)
    {
        const int width = 1040;
        const int height = 1020;
        var visual = new DrawingVisual();
        var typeface = new Typeface("Segoe UI");
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(236, 236, 244)), null, new Rect(0, 0, width, height));

            DrawNativeStrip(dc, typeface, frames, "Light (#FFFFFF) - True 1:1 native pixels (256, 128, 64, 48, 32, 24, 16)",
                Color.FromRgb(255, 255, 255), Color.FromRgb(49, 52, 86), 0, 310, width);
            DrawNativeStrip(dc, typeface, frames, "Dark (#141620) - True 1:1 native pixels (256, 128, 64, 48, 32, 24, 16)",
                Color.FromRgb(20, 22, 32), Color.FromRgb(245, 242, 252), 316, 626, width);

            DrawSmallZoomStrip(dc, typeface, frames, "Light Taskbar (#F3F3F3) - Small 16/24/32 (1x + 4x nearest-neighbor zoom)",
                Color.FromRgb(243, 243, 243), Color.FromRgb(49, 52, 86), 632, 822, width);
            DrawSmallZoomStrip(dc, typeface, frames, "Dark Taskbar (#1F222B) - Small 16/24/32 (1x + 4x nearest-neighbor zoom)",
                Color.FromRgb(31, 34, 43), Color.FromRgb(245, 242, 252), 828, 1020, width);
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        SavePng(rtb, outputPath);
    }

    private static void DrawNativeStrip(
        DrawingContext dc,
        Typeface typeface,
        IReadOnlyDictionary<int, BitmapSource> frames,
        string heading,
        Color bg,
        Color fg,
        int y0,
        int y1,
        int width)
    {
        var fgBrush = new SolidColorBrush(fg);
        dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, y0, width, y1 - y0));
        dc.DrawText(new FormattedText(heading, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, fgBrush, 1.0),
            new Point(20, y0 + 10));

        double x = 24;
        double baseline = y1 - 26;
        foreach (var size in new[] { 256, 128, 64, 48, 32, 24, 16 })
        {
            dc.DrawImage(frames[size], new Rect(x, baseline - size, size, size));
            dc.DrawText(new FormattedText($"{size}px", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, fgBrush, 1.0),
                new Point(x, baseline + 5));
            x += size + 36;
        }
    }

    private static void DrawSmallZoomStrip(
        DrawingContext dc,
        Typeface typeface,
        IReadOnlyDictionary<int, BitmapSource> frames,
        string heading,
        Color bg,
        Color fg,
        int y0,
        int y1,
        int width)
    {
        var fgBrush = new SolidColorBrush(fg);
        dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, y0, width, y1 - y0));
        dc.DrawText(new FormattedText(heading, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, fgBrush, 1.0),
            new Point(20, y0 + 10));

        double x = 28;
        double midY = y0 + 106;
        foreach (var size in new[] { 16, 24, 32 })
        {
            var img = frames[size];
            dc.DrawImage(img, new Rect(x, midY - size / 2.0, size, size));
            dc.DrawText(new FormattedText($"{size}px 1x", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, fgBrush, 1.0),
                new Point(x, y1 - 24));
            x += size + 26;

            var zoomed = UpscaleNearestNeighbor(img, 4);
            var zw = size * 4;
            dc.DrawImage(zoomed, new Rect(x, midY - zw / 2.0, zw, zw));
            dc.DrawText(new FormattedText($"{size}px 4x", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, fgBrush, 1.0),
                new Point(x, y1 - 24));
            x += zw + 44;
        }
    }

    private static BitmapSource UpscaleNearestNeighbor(BitmapSource source, int factor)
    {
        var srcW = source.PixelWidth;
        var srcH = source.PixelHeight;
        var src = ReadBgraPixels(source);
        var dstW = srcW * factor;
        var dstH = srcH * factor;
        var dst = new byte[dstW * dstH * 4];
        for (var y = 0; y < srcH; y++)
        {
            for (var x = 0; x < srcW; x++)
            {
                var srcIdx = (y * srcW + x) * 4;
                for (var dy = 0; dy < factor; dy++)
                {
                    for (var dx = 0; dx < factor; dx++)
                    {
                        var dstIdx = ((y * factor + dy) * dstW + (x * factor + dx)) * 4;
                        dst[dstIdx] = src[srcIdx];
                        dst[dstIdx + 1] = src[srcIdx + 1];
                        dst[dstIdx + 2] = src[srcIdx + 2];
                        dst[dstIdx + 3] = src[srcIdx + 3];
                    }
                }
            }
        }

        var wb = BitmapSource.Create(dstW, dstH, 96, 96, PixelFormats.Bgra32, null, dst, dstW * 4);
        wb.Freeze();
        return wb;
    }

    private static byte[] ReadBgraPixels(BitmapSource source)
    {
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static Dictionary<int, byte[]> ParseRawIcoFrames(byte[] icoBytes)
    {
        Require(icoBytes.Length >= 6, "ICO 文件头不完整。");
        var icoType = BitConverter.ToUInt16(icoBytes, 2);
        var count = BitConverter.ToUInt16(icoBytes, 4);
        Require(icoType == 1 && count > 0, $"ICO 文件头无效（type={icoType}, count={count}）。");

        var frames = new Dictionary<int, byte[]>();
        for (var i = 0; i < count; i++)
        {
            var entryOffset = 6 + i * 16;
            int w = icoBytes[entryOffset];
            int h = icoBytes[entryOffset + 1];
            var size = BitConverter.ToInt32(icoBytes, entryOffset + 8);
            var dataOffset = BitConverter.ToInt32(icoBytes, entryOffset + 12);
            var actualW = w == 0 ? 256 : w;
            var actualH = h == 0 ? 256 : h;
            Require(actualW == actualH && dataOffset >= 0 && dataOffset + size <= icoBytes.Length,
                $"ICO 帧 [{i}] 偏移或尺寸越界。");
            var copy = new byte[size];
            Buffer.BlockCopy(icoBytes, dataOffset, copy, 0, size);
            frames[actualW] = copy;
        }

        return frames;
    }

    private static Dictionary<int, byte[]> ReadExeEmbeddedIconResources(string exePath)
    {
        var module = LoadLibraryExW(exePath, IntPtr.Zero, 0x22);
        Require(module != IntPtr.Zero, $"无法加载 EXE 资源：{exePath}");
        try
        {
            var groupIds = new List<IntPtr>();
            EnumResNameProc callback = (_, _, name, _) =>
            {
                groupIds.Add(name);
                return false;
            };
            EnumResourceNamesW(module, (IntPtr)14, callback, IntPtr.Zero);
            Require(groupIds.Count > 0, "EXE 中未找到 RT_GROUP_ICON 资源。");

            var groupBytes = ReadPeResource(module, groupIds[0], (IntPtr)14);
            Require(groupBytes.Length >= 6, "RT_GROUP_ICON 资源头不完整。");
            var count = BitConverter.ToUInt16(groupBytes, 4);
            var frames = new Dictionary<int, byte[]>();
            for (var i = 0; i < count; i++)
            {
                var off = 6 + i * 14;
                int w = groupBytes[off];
                var actualW = w == 0 ? 256 : w;
                var iconId = BitConverter.ToUInt16(groupBytes, off + 12);
                frames[actualW] = ReadPeResource(module, (IntPtr)iconId, (IntPtr)3);
            }

            return frames;
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    private static byte[] ReadPeResource(IntPtr module, IntPtr name, IntPtr type)
    {
        var res = FindResourceW(module, name, type);
        Require(res != IntPtr.Zero, $"未找到 PE 资源 type={type}, name={name}。");
        var size = SizeofResource(module, res);
        var handle = LoadResource(module, res);
        var ptr = LockResource(handle);
        Require(ptr != IntPtr.Zero && size > 0, $"无法读取 PE 资源 type={type}, name={name}。");
        var bytes = new byte[size];
        Marshal.Copy(ptr, bytes, 0, bytes.Length);
        return bytes;
    }

    private static void ObserveConfirmationDialog(Window owner, Action<ConfirmationDialog> inspect, Action trigger)
    {
        var inspected = false;
        Exception? capturedError = null;
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, owner.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        var attempts = 0;
        timer.Tick += (_, _) =>
        {
            attempts++;
            var dialog = owner.OwnedWindows.OfType<ConfirmationDialog>().FirstOrDefault(w => w.IsVisible)
                         ?? Application.Current.Windows.OfType<ConfirmationDialog>().FirstOrDefault(w => w.IsVisible);
            if (dialog is not null && dialog.CancelButton is not null && dialog.ConfirmButton is not null)
            {
                timer.Stop();
                inspected = true;
                try
                {
                    inspect(dialog);
                }
                catch (Exception ex)
                {
                    capturedError = ex;
                    if (dialog.IsVisible) dialog.Close();
                }

                return;
            }

            if (attempts >= 120)
            {
                timer.Stop();
                capturedError = new TimeoutException("等待退出确认框打开超时。");
            }
        };
        timer.Start();
        try
        {
            trigger();
            WindowValidationInput.Pump(owner.Dispatcher);
        }
        finally
        {
            timer.Stop();
        }

        if (capturedError is not null)
        {
            throw capturedError;
        }

        Require(inspected, "触发退出后未弹出退出确认框。");
    }

    private static void PressKeyOnDialog(Window dialog, Button button, Key key)
    {
        Require(button.IsKeyboardFocused, $"在确认框上发送 {key} 前，预期按钮未获键盘焦点。");
        var source = PresentationSource.FromVisual(button)
            ?? throw new InvalidOperationException("确认框按钮没有有效的 PresentationSource。");
        foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
        {
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            {
                RoutedEvent = routed,
                Source = button
            });
            WindowValidationInput.Pump(dialog.Dispatcher);
            if (!dialog.IsVisible) break;
        }

        Require(!dialog.IsVisible, $"在确认框按下 {key} 后窗口未关闭。");
    }

    private static bool WindowStrictlyInsideWorkArea(Window window, Rect area) =>
        window.Left >= area.Left - 0.5 &&
        window.Top >= area.Top - 0.5 &&
        window.Left + window.ActualWidth <= area.Right + 0.5 &&
        window.Top + window.ActualHeight <= area.Bottom + 0.5;

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
    }

    private static void CaptureElement(FrameworkElement element, string folder, string name)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        var pixelW = Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX));
        var pixelH = Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY));
        var rtb = new RenderTargetBitmap(pixelW, pixelH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(element);
        SavePng(rtb, Path.Combine(folder, name + ".png"));
        File.AppendAllText(Path.Combine(folder, "frames.txt"),
            $"{DateTimeOffset.UtcNow:o} {name} {element.RenderSize} DIP, {pixelW}x{pixelH}px, DPI={dpi.PixelsPerInchX}, contrast={ApplicationTheme.HighContrastEnabled}{Environment.NewLine}");
    }

    private static void SavePng(BitmapSource bitmap, string path)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)));
        }
    }

    private static List<string> ReadDiagnosticEventNames(string logPath, int processId)
    {
        var events = new List<string>();
        if (!File.Exists(logPath)) return events;
        foreach (var line in File.ReadLines(logPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("processId", out var pidProp) &&
                pidProp.GetInt32() == processId &&
                doc.RootElement.TryGetProperty("event", out var eventProp) &&
                eventProp.GetString() is { } name)
            {
                events.Add(name);
            }
        }

        return events;
    }

    private static IntPtr FindProcessTopLevelWindowByTitle(int processId, string title)
    {
        var found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if ((int)pid != processId) return true;
            var length = GetWindowTextLengthW(hwnd);
            if (length <= 0) return true;
            var buffer = new StringBuilder(length + 1);
            _ = GetWindowTextW(hwnd, buffer, buffer.Capacity);
            if (string.Equals(buffer.ToString(), title, StringComparison.Ordinal))
            {
                found = hwnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class MutableClock(DateTimeOffset initialUtc) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = initialUtc;

        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }

    private sealed class AlwaysAcceptForegroundInterop : TrayForegroundInterop
    {
        internal override bool Activate(FloatingWindow window) => true;

        internal override bool Focus(FloatingWindow window) => true;

        internal override bool TrySetForeground(IntPtr handle) => true;

        internal override bool IsForegroundOrActive(FloatingWindow window, IntPtr handle) => true;
    }

    private delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumResourceNamesW(IntPtr module, IntPtr type, EnumResNameProc lpEnumFunc, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResourceW(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LockResource(IntPtr resourceData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);
}
