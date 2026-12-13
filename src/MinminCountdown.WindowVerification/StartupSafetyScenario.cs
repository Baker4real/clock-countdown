using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static class StartupSafetyScenario
{
    private enum Case { Close, Escape, Exit, Restore, Unreadable, NoBackup, WriteFailure, ReadbackFailure, RollbackFailure, FirstRun }

    private const string Damaged = "{broken";
    private const string BackupNote = "测试备份";
    private const string BackupTime = "可用备份：2031 年 1 月 2 日 03:04（北京时间）";
    private const string Impact = "恢复将用备份替换当前设置。若原文件可读，会先逐字节另存。";

    internal static void Run(ICollection<string> failures)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "logs", "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue406")).FullName;
        var root = Directory.CreateTempSubdirectory("MinminCountdown-startup-");
        try
        {
            foreach (var mode in Enum.GetValues<Case>())
            {
                Check(mode.ToString(), () => ExerciseSettings(root.CreateSubdirectory(mode.ToString()).FullName, folder, mode));
            }
            foreach (var outcome in Enum.GetValues<InstanceActivationClientOutcome>())
                Check($"Activation.{outcome}", () => ExerciseActivation(folder, outcome));
        }
        finally { root.Delete(recursive: true); }

        void Check(string name, Action run)
        {
            try
            {
                run();
                File.AppendAllText(Path.Combine(folder, "cases.txt"), $"{name} passed{Environment.NewLine}");
            }
            catch (Exception ex)
            {
                failures.Add($"#406 {name}：{ex.Message}");
                File.AppendAllText(Path.Combine(folder, "failure.txt"), $"{name}: {ex}{Environment.NewLine}");
            }
        }
    }

    private static void ExerciseSettings(string directory, string folder, Case mode)
    {
        var path = Path.Combine(directory, "settings.json");
        var evidence = Path.Combine(directory, "settings-recovery-evidence");
        if (mode == Case.FirstRun)
        {
            var fresh = DesktopWorkspace.Load(path, chooseRecovery: _ => throw new InvalidOperationException("首次运行不应恢复"));
            RequireEmptyData(fresh);
            Require(fresh.Recovery == SettingsRecoveryOutcome.None && !Directory.EnumerateFileSystemEntries(directory).Any(),
                "首次启动错误提示恢复或写入了文件");
            return;
        }

        File.WriteAllText(path, Damaged);
        File.WriteAllText(path + ".backup1", "broken backup");
        var backup = path + ".backup2";
        if (mode != Case.NoBackup)
        {
            SaveNote(DesktopWorkspace.Load(backup), BackupNote, Dispatcher.CurrentDispatcher);
            File.SetLastWriteTimeUtc(backup, new DateTime(2031, 1, 1, 19, 4, 0, DateTimeKind.Utc));
        }
        var originalBackup = File.Exists(backup) ? File.ReadAllBytes(backup) : null;
        var store = mode is Case.Unreadable or Case.WriteFailure or Case.ReadbackFailure or Case.RollbackFailure
            ? new SettingsStore(fileOperations: new RecoveryFiles(path, mode)) : new SettingsStore();
        var offers = 0;
        DesktopWorkspace? workspace = null;
        try
        {
            workspace = DesktopWorkspace.Load(path, store, prompt =>
            {
                Require(++offers == 1 && prompt.BackupGeneration == 2 && !Directory.Exists(evidence) &&
                    File.ReadAllText(path) == Damaged, "未确认就写入或提供了错误备份");
                return ObserveDialog<SettingsRecoveryWindow, SettingsRecoveryDecision>(
                    () => SettingsRecoveryWindow.Choose(prompt), window => Choose(window, folder, mode));
            });
            Require(mode is Case.Restore or Case.Unreadable, "取消或失败后错误进入工作区");
        }
        catch (SettingsRecoveryDeclinedException declined) when (mode is Case.Exit or Case.Close or Case.Escape)
        {
            Require(!SettingsRecoveryFailurePresentation.TryPresent(declined, _ => throw new InvalidOperationException("取消触发失败窗")),
                "取消不应显示失败");
        }
        catch (SettingsRecoveryException failure) when (mode is Case.NoBackup or Case.WriteFailure or Case.ReadbackFailure or Case.RollbackFailure)
        {
            var message = mode switch
            {
                Case.NoBackup => "设置无法读取或校验失败，且没有可用备份。\n应用将退出，不会更改设置。",
                Case.WriteFailure => "无法安全地用备份替换当前设置。应用将退出。",
                Case.ReadbackFailure => "恢复后未能通过回读校验。已还原原文件，应用将退出。",
                Case.RollbackFailure => "恢复后未能通过回读校验，也未能还原原文件。\n原文件已保留，应用将退出。",
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
            if (mode == Case.RollbackFailure)
            {
                var rollback = Directory.GetFiles(directory, "settings.json.recovery-rollback-*").Single();
                Require(failure.InnerException is AggregateException { InnerExceptions.Count: 2 } &&
                    File.ReadAllBytes(rollback).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Damaged)) &&
                    File.ReadAllText(path) != Damaged && !failure.Message.Contains("已还原"),
                    "回读和还原均失败时必须保留两项异常和原件，不能声称已还原");
            }
            ObserveDialog<SettingsRecoveryWindow, bool>(
                () => SettingsRecoveryFailurePresentation.TryPresent(failure, SettingsRecoveryWindow.ShowFailure), window =>
                {
                    Capture(window, folder, "29-" + mode);
                    CheckText(window, "设置恢复失败", message);
                    var only = VisualDescendants<Button>(window).Single();
                    Require(only.IsDefault && only.IsCancel && only.IsKeyboardFocused && Equals(only.Content, "退出"),
                        "失败时应只能选择退出");
                    Press(window, only, mode == Case.WriteFailure ? Key.Escape : Key.Enter);
                });
        }

        Require(offers == (mode == Case.NoBackup ? 0 : 1) && File.ReadAllText(path + ".backup1") == "broken backup" &&
            (originalBackup is null ? !File.Exists(backup) : File.ReadAllBytes(backup).SequenceEqual(originalBackup)),
            "恢复选择次数或备份字节异常");
        if (mode is Case.Restore or Case.WriteFailure or Case.ReadbackFailure)
            Require(File.ReadAllBytes(Directory.GetFiles(evidence).Single()).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Damaged)),
                "原文件没有逐字节另存");
        else Require(!Directory.Exists(evidence), "退出、无备份或原文件不可读时虚构副本");
        if (workspace is null)
        {
            if (mode == Case.RollbackFailure)
                Require(File.ReadAllText(Directory.GetFiles(directory, "settings.json.recovery-rollback-*").Single()) == Damaged,
                    "安全退出时丢失回滚原件");
            else Require(File.ReadAllText(path) == Damaged, "取消或回读失败后未保留原始文件");
            return;
        }

        Require(workspace.Snapshot.Settings.Notes.Single().Text == BackupNote &&
            new SettingsStore().Load(path).Settings.Notes.Single().Text == BackupNote, "备份记录没有通过实际主路径回读");
        using var calendar = new HolidayCalendar(directory, AppContext.BaseDirectory);
        var manager = new ManagerWindowLifecycle(() => throw new InvalidOperationException("恢复时不应打开管理窗"), _ => { });
        var floating = new FloatingWindow(workspace, calendar, manager, AppContext.BaseDirectory);
        try
        {
            floating.Show();
            WindowValidationInput.Pump(floating.Dispatcher);
            var status = VisualDescendants<TextBlock>(floating).Single(text =>
                AutomationProperties.GetAutomationId(text) == "SettingsRecoveryCompletedStatus");
            var expected = mode == Case.Restore ? "已恢复备份；原文件已另存。" : "已恢复备份；原文件无法读取，未能另存。";
            Require(status.IsVisible && status.Text == expected && AutomationProperties.GetName(status) == expected,
                "实际恢复结果与副本状态不符");
            Capture(floating, folder, "29-" + mode);
        }
        finally { floating.Close(); }
    }

    private static void Choose(SettingsRecoveryWindow window, string folder, Case mode)
    {
        var buttons = VisualDescendants<Button>(window).ToArray();
        var exit = buttons.First();
        var restore = buttons.Last();
        Require(buttons.Length == 2 && !exit.IsDefault && exit.IsCancel && exit.IsKeyboardFocused && restore.IsDefault &&
            !restore.IsCancel && Equals(exit.Content, "不改设置，退出") && Equals(restore.Content, "恢复备份并继续") &&
            Bounds(exit, window).Right < Bounds(restore, window).Left, "恢复提示缺少退出焦点、按键契约或左右顺序错误");
        CheckText(window, "设置暂时无法读取", BackupTime, Impact);
        if (mode == Case.Close)
        {
            Capture(window, folder, "29-recovery");
            CheckContrast(window, exit, folder, "29");
            NativeWindowMessage.Send(new WindowInteropHelper(window).Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Require(!window.IsVisible, "系统关闭未退出");
            return;
        }
        if (mode == Case.Exit)
        {
            Press(window, exit, Key.Enter);
            return;
        }
        exit.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Require(restore.IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(restore), "Tab 未聚焦恢复或焦点环异常");
        if (mode == Case.Restore) Capture(window, folder, "29-tab");
        Press(window, restore, mode == Case.Escape ? Key.Escape : Key.Space);
    }

    private static void ExerciseActivation(string folder, InstanceActivationClientOutcome outcome)
    {
        var before = Application.Current.Windows.OfType<Window>().ToArray();
        var success = outcome == InstanceActivationClientOutcome.Succeeded;
        var result = ObserveDialog<InstanceActivationFailureWindow, int>(
            () => InstanceActivationFailureWindow.CompleteSecondaryStartup(outcome), Inspect, expectDialog: !success);
        Require(result == (success ? 0 : 1) && Application.Current.Windows.OfType<Window>().SequenceEqual(before),
            "次实例退出码错误、创建额外窗口或关闭了已有窗口");

        void Inspect(InstanceActivationFailureWindow window)
        {
            var dismiss = VisualDescendants<Button>(window).Single();
            Require(Application.Current.Windows.OfType<Window>().Except(before).Single() == window,
                "次实例在提示期间打开第二个工作区");
            CheckText(window, "未能打开已有窗口", "请从任务栏或托盘打开已有窗口，或关闭此提示后重试。", "若仍无响应，请保存其他工作并正常重启电脑。");
            Require(dismiss.IsCancel && dismiss.IsDefault && Equals(dismiss.Content, "知道了"), "未保留激活失败的唯一退出按钮");
            if (outcome == InstanceActivationClientOutcome.TimedOut)
            {
                Capture(window, folder, "30-activation");
                CheckContrast(window, dismiss, folder, "30");
            }
            Press(window, dismiss, outcome == InstanceActivationClientOutcome.Rejected ? Key.Enter : Key.Escape);
        }
    }

    private static void CheckText(Window window, params string[] expected)
    {
        var texts = VisualDescendants<TextBlock>(window).Where(text => text.IsVisible && text.TemplatedParent is null).ToArray();
        var names = texts.Select(text => UIElementAutomationPeer.CreatePeerForElement(text)?.GetName()).ToArray();
        Require(texts.Select(text => text.Text).SequenceEqual(expected) && names.SequenceEqual(expected),
            $"可见文案和朗读次序应完整、不重复，实际为 {string.Join(" / ", names)}");
        Require(texts.All(text => text.FontSize >= 16 && ApplicationTheme.MeetsContrast(window.Background, text.Foreground, 4.5)) &&
            texts.Zip(texts.Skip(1)).All(pair => Bounds(pair.First, window).Bottom <= Bounds(pair.Second, window).Top),
            "启动窗正文对比度、大小或排列异常");
    }

    private static void CheckContrast(Window window, Button focused, string folder, string name)
    {
        var frame = (Border)window.Content;
        Require(frame.Background is SolidColorBrush { Color: var canvas } && canvas == Color.FromRgb(238, 234, 249) &&
            VisualDescendants<TextBlock>(window).First().Foreground is SolidColorBrush { Color: var ink } &&
            ink == Color.FromRgb(49, 52, 86), "缺少薄雾紫底与暮蓝墨标题");
        CheckControls();
        using (var motion = ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White,
                Colors.DarkSlateGray, Colors.White, Colors.Yellow, Colors.Black, Colors.Silver));
            WindowValidationInput.Pump(window.Dispatcher);
            Capture(window, folder, name + "-contrast");
            Require(frame.Background is SolidColorBrush { Color: var background } && background == Colors.Black &&
                VisualDescendants<TextBlock>(window).Where(text => text.TemplatedParent is null).All(text =>
                    text.Foreground is SolidColorBrush { Color: var value } && value == Colors.White), "提示没有跟随系统对比度");
            CheckControls();
        }
        WindowValidationInput.Pump(window.Dispatcher);
        Require(frame.Background is SolidColorBrush { Color: var restored } && restored == Color.FromRgb(238, 234, 249),
            "关闭系统对比度后启动窗未恢复");
        CheckControls();

        void CheckControls()
        {
            var ring = VisualDescendants<Border>(focused).Single(border => border.Name == "FocusRing");
            Require(focused.IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(focused) &&
                ApplicationTheme.MeetsContrast(frame.Background, ring.BorderBrush, 3), "焦点丢失、重叠或对比度不足");
            foreach (var button in VisualDescendants<Button>(window))
            {
                var surface = VisualDescendants<Border>(button).Single(border => border.Name == "Surface");
                Require(UIElementAutomationPeer.CreatePeerForElement(button)?.GetName() == button.Content.ToString() &&
                    ApplicationTheme.MeetsContrast(surface.Background, button.Foreground, button.IsDefault ? 5.1 : 4.5),
                    "按钮名称或实际模板对比度错误");
            }
        }
    }

    private static void Press(Window dialog, Button button, Key key)
    {
        Require(button.IsKeyboardFocused, $"{key} 没有实际焦点");
        var source = PresentationSource.FromVisual(button)!;
        foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
        {
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                { RoutedEvent = routed, Source = button });
            if (!dialog.IsVisible) break;
        }
        Require(!dialog.IsVisible, $"{key} 未关闭启动提示");
    }

    private static TResult ObserveDialog<TWindow, TResult>(Func<TResult> show, Action<TWindow> inspect, bool expectDialog = true)
        where TWindow : Window
    {
        var operation = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            var dialog = Application.Current.Windows.OfType<TWindow>().Single(window => window.IsVisible);
            try { inspect(dialog); }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ContextIdle);
        try
        {
            var result = show();
            Require(operation.Task.IsCompleted == expectDialog, "启动提示显示时机错误");
            if (expectDialog) operation.Task.GetAwaiter().GetResult();
            return result;
        }
        finally { operation.Abort(); }
    }

    private static void Capture(Window window, string folder, string name)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        File.AppendAllText(Path.Combine(folder, "frames.txt"),
            $"{DateTimeOffset.UtcNow:o} {name} {root.RenderSize} DIP, DPI={dpi.PixelsPerInchX}, workArea={SystemParameters.WorkArea}, " +
            $"contrast={ApplicationTheme.HighContrastEnabled}, motion={ApplicationTheme.ClientAreaAnimationEnabled}, " +
            $"module={typeof(App).Assembly.ManifestModule.ModuleVersionId}{Environment.NewLine}");
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(stream);
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class RecoveryFiles(string main, Case mode) : ISettingsFileOperations
    {
        private bool _replaced;

        public SettingsPathState GetPathState(string path) => File.Exists(path) ? SettingsPathState.RegularFile : SettingsPathState.Absent;
        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => mode is Case.ReadbackFailure or Case.RollbackFailure && _replaced && path == main
            ? throw new IOException("模拟回读失败") : File.ReadAllText(path);
        public byte[] ReadFileBytes(string path) => mode is Case.Unreadable or Case.RollbackFailure && path == main
            ? throw new UnauthorizedAccessException("模拟原文件不可读") : File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
        public void WriteUtf8NoBomText(string path, string content)
        {
            if (mode == Case.WriteFailure) throw new IOException("模拟写入失败");
            File.WriteAllText(path, content);
        }
        public void CopyFile(string source, string destination, bool overwrite) => File.Copy(source, destination, overwrite);
        public void MoveFile(string source, string destination, bool overwrite) => File.Move(source, destination, overwrite);
        public void ReplaceFile(string source, string destination, string? backup, bool ignoreMetadataErrors)
        {
            if (mode == Case.RollbackFailure && _replaced && destination == main && backup is null)
                throw new IOException("模拟原文件还原失败");
            SettingsFileReplace.Replace(source, destination, backup, ignoreMetadataErrors);
            _replaced = true;
        }
        public void DeleteFile(string path) => File.Delete(path);
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);
        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
        {
            using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
    }
}
