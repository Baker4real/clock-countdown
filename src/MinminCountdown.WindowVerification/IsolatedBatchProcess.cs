using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace MinminCountdown.WindowVerification;

internal sealed record CrashDialogDismissal(uint ProcessId, string Title, string Body);

/// <summary>
/// 隔离桌面子批进程宿主：统一为每个子批创建 Win32 Job Object（JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE）、
/// 挂起入组后恢复防孤儿竞态，并在等待期间轮询隔离桌面以清除 #32770 崩溃/断言/WerFault 对话框并记录诊断遥测。
/// 零 WPF 依赖，可供无窗口核心验证直接复用做可证伪回归测试。
/// </summary>
internal sealed class IsolatedBatchProcess : IDisposable
{
    internal const int TimeoutExitCode = 124;
    internal const int CrashDialogExitCode = 126;

    private const uint GenericAll = 0x10000000;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint CreateAlways = 2;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint BelowNormalPriorityClass = 0x00004000;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateSuspended = 0x00000004;
    private const int StartfUseStdHandles = 0x00000100;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private sealed class SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public bool InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved2Ptr;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private sealed class ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string desktop, IntPtr device, IntPtr devmode, int flags, uint desiredAccess, IntPtr securityAttributes);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string fileName, uint desiredAccess, uint shareMode, SecurityAttributes securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? applicationName, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory, StartupInfo startupInfo, ProcessInformation processInformation);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool EnumDesktopWindows(IntPtr desktop, EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    private readonly string _label;
    private readonly string _stdoutPath;
    private readonly string _stderrPath;
    private readonly int _timeoutSeconds;
    private readonly int _watchdogPollIntervalMs;
    private readonly List<CrashDialogDismissal> _dismissals = new();
    private IntPtr _desktopHandle;
    private IntPtr _jobHandle;
    private IntPtr _processHandle;
    private bool _completed;
    private int _exitCode;
    private bool _disposed;

    public int ProcessId { get; }
    public IReadOnlyList<CrashDialogDismissal> CrashDialogDismissals => _dismissals;

    private IsolatedBatchProcess(
        string label,
        string stdoutPath,
        string stderrPath,
        IntPtr desktopHandle,
        IntPtr jobHandle,
        IntPtr processHandle,
        int processId,
        int timeoutSeconds,
        int watchdogPollIntervalMs)
    {
        _label = label;
        _stdoutPath = stdoutPath;
        _stderrPath = stderrPath;
        _desktopHandle = desktopHandle;
        _jobHandle = jobHandle;
        _processHandle = processHandle;
        ProcessId = processId;
        _timeoutSeconds = timeoutSeconds;
        _watchdogPollIntervalMs = Math.Max(50, watchdogPollIntervalMs);
    }

    internal static IsolatedBatchProcess? TryStartSelf(string label, params string[] modeArguments)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("MINMIN_VALIDATE_SERIAL_BATCH"), "1", StringComparison.Ordinal))
        {
            return null;
        }

        var (exePath, prefixArgs) = ResolveCurrentExecutable();
        if (exePath is null)
        {
            return null;
        }

        var args = new List<string>(prefixArgs.Count + modeArguments.Length);
        args.AddRange(prefixArgs);
        args.AddRange(modeArguments);

        var useIsolated = !string.Equals(
            Environment.GetEnvironmentVariable("MINMIN_SUITE_ALLOW_UNISOLATED"),
            "1",
            StringComparison.Ordinal);

        try
        {
            return Start(
                label,
                exePath,
                args,
                Environment.CurrentDirectory,
                useIsolatedDesktop: useIsolated);
        }
        catch
        {
            return null;
        }
    }

    internal static (string? ExecutablePath, IReadOnlyList<string> PrefixArguments) ResolveCurrentExecutable()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return (null, Array.Empty<string>());
        }

        if (string.Equals(Path.GetFileName(exePath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            var commandArgs = Environment.GetCommandLineArgs();
            var entryLocation = commandArgs.Length > 0 ? commandArgs[0] : null;
            if (string.IsNullOrWhiteSpace(entryLocation) || !File.Exists(entryLocation))
            {
                return (null, Array.Empty<string>());
            }

            return (exePath, [Path.GetFullPath(entryLocation)]);
        }

        return (exePath, Array.Empty<string>());
    }

    internal static IsolatedBatchProcess Start(
        string label,
        string executablePath,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        bool useIsolatedDesktop,
        int timeoutSeconds = 1200,
        int watchdogPollIntervalMs = 500)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        var runTag = Guid.NewGuid().ToString("N");
        var stdoutPath = Path.Combine(Path.GetTempPath(), $"minmin-valbatch-{label}-{runTag}.out.json");
        var stderrPath = Path.Combine(Path.GetTempPath(), $"minmin-valbatch-{label}-{runTag}.err.log");

        IntPtr desktop = IntPtr.Zero;
        string? desktopStartupName = null;
        if (useIsolatedDesktop)
        {
            var desktopName = $"MinminSuiteIso-ValBatch-{label}-{Environment.ProcessId}-{runTag[..8]}";
            desktop = CreateDesktopW(desktopName, IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
            if (desktop == IntPtr.Zero)
            {
                throw new InvalidOperationException($"CreateDesktopW 失败 error={Marshal.GetLastWin32Error()}");
            }

            desktopStartupName = "winsta0\\" + desktopName;
        }

        IntPtr job = IntPtr.Zero;
        IntPtr stdinHandle = InvalidHandleValue;
        IntPtr stdoutHandle = InvalidHandleValue;
        IntPtr stderrHandle = InvalidHandleValue;
        ProcessInformation? info = null;
        var handedOff = false;
        try
        {
            job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                throw new InvalidOperationException($"CreateJobObjectW 失败 error={Marshal.GetLastWin32Error()}");
            }

            var limits = new ExtendedLimitInformation();
            limits.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
            if (!SetInformationJobObject(
                    job,
                    JobObjectExtendedLimitInformationClass,
                    ref limits,
                    (uint)Marshal.SizeOf<ExtendedLimitInformation>()))
            {
                throw new InvalidOperationException($"SetInformationJobObject 失败 error={Marshal.GetLastWin32Error()}");
            }

            stdinHandle = OpenInheritable("NUL", GenericRead, OpenExisting);
            stdoutHandle = OpenInheritable(stdoutPath, GenericWrite, CreateAlways);
            stderrHandle = OpenInheritable(stderrPath, GenericWrite, CreateAlways);

            var startup = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfo>(),
                Desktop = desktopStartupName,
                Flags = StartfUseStdHandles,
                StdInput = stdinHandle,
                StdOutput = stdoutHandle,
                StdError = stderrHandle
            };
            info = new ProcessInformation();
            var cmd = new StringBuilder(QuoteArgument(executablePath));
            foreach (var arg in arguments)
            {
                cmd.Append(' ').Append(QuoteArgument(arg));
            }

            var mutableCommandLine = new StringBuilder(cmd.ToString(), Math.Max(32768, cmd.Length + 64));
            if (!CreateProcessW(
                    executablePath,
                    mutableCommandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    BelowNormalPriorityClass | CreateNoWindow | CreateSuspended,
                    IntPtr.Zero,
                    workingDirectory,
                    startup,
                    info))
            {
                throw new InvalidOperationException(
                    $"CreateProcessW 失败: {executablePath} error={Marshal.GetLastWin32Error()}");
            }

            if (!AssignProcessToJobObject(job, info.Process))
            {
                throw new InvalidOperationException($"AssignProcessToJobObject 失败 error={Marshal.GetLastWin32Error()}");
            }

            if (ResumeThread(info.Thread) == 0xFFFFFFFF)
            {
                throw new InvalidOperationException($"ResumeThread 失败 error={Marshal.GetLastWin32Error()}");
            }

            CloseHandle(info.Thread);
            info.Thread = IntPtr.Zero;

            var handle = new IsolatedBatchProcess(
                label,
                stdoutPath,
                stderrPath,
                desktop,
                job,
                info.Process,
                info.ProcessId,
                timeoutSeconds,
                watchdogPollIntervalMs);
            handedOff = true;
            return handle;
        }
        finally
        {
            if (stdinHandle != InvalidHandleValue) CloseHandle(stdinHandle);
            if (stdoutHandle != InvalidHandleValue) CloseHandle(stdoutHandle);
            if (stderrHandle != InvalidHandleValue) CloseHandle(stderrHandle);
            if (!handedOff)
            {
                if (info is not null)
                {
                    if (info.Process != IntPtr.Zero)
                    {
                        TerminateProcess(info.Process, 1);
                        _ = WaitForSingleObject(info.Process, 5000);
                        CloseHandle(info.Process);
                    }

                    if (info.Thread != IntPtr.Zero) CloseHandle(info.Thread);
                }

                if (job != IntPtr.Zero) CloseHandle(job);
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
                TryDelete(stdoutPath);
                TryDelete(stderrPath);
            }
        }
    }

    internal int WaitForExit()
    {
        if (_completed)
        {
            return _exitCode;
        }

        var stopwatch = Stopwatch.StartNew();
        var deadlineMs = Math.Max(100, _timeoutSeconds * 1000L);
        var nextWatchdogMs = (long)_watchdogPollIntervalMs;

        while (true)
        {
            var elapsedMs = stopwatch.ElapsedMilliseconds;
            if (elapsedMs >= deadlineMs)
            {
                TerminateJobWithCode(TimeoutExitCode);
                AppendDiagnosticLine(
                    _stderrPath,
                    $"[IsolatedBatchProcess:{_label}] 子进程超过 {_timeoutSeconds}s 上限，已终止整个作业组（exit={TimeoutExitCode}）。\r\n");
                return _exitCode;
            }

            if (_desktopHandle != IntPtr.Zero && elapsedMs >= nextWatchdogMs)
            {
                nextWatchdogMs = elapsedMs + _watchdogPollIntervalMs;
                DismissCrashDialogsOnDesktop();
            }

            var remainingMs = deadlineMs - stopwatch.ElapsedMilliseconds;
            var sliceMs = (uint)Math.Clamp(remainingMs, 1, 200);
            var wait = WaitForSingleObject(_processHandle, sliceMs);
            if (wait == WaitObject0)
            {
                _exitCode = GetExitCodeProcess(_processHandle, out var code) ? unchecked((int)code) : 1;
                _completed = true;
                return _exitCode;
            }

            if (wait != WaitTimeout)
            {
                throw new InvalidOperationException($"WaitForSingleObject 失败 error={Marshal.GetLastWin32Error()}");
            }
        }
    }

    internal string ReadStdout() => ReadSharedText(_stdoutPath);

    internal string ReadStderr() => ReadSharedText(_stderrPath);

    internal TResult WaitAndReadResult<TResult>()
    {
        var exitCode = WaitForExit();
        var stdout = ReadStdout();
        var stderr = ReadStderr();
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"独立验证批次 {_label} 子进程失败（exit={exitCode}）：{stderr}");
        }

        return JsonSerializer.Deserialize<TResult>(stdout)
            ?? throw new InvalidOperationException($"独立验证批次 {_label} 返回空 JSON：{stderr}");
    }

    private void TerminateJobWithCode(int exitCode)
    {
        var code = unchecked((uint)exitCode);
        if (_jobHandle != IntPtr.Zero)
        {
            _ = TerminateJobObject(_jobHandle, code);
        }
        else if (_processHandle != IntPtr.Zero)
        {
            _ = TerminateProcess(_processHandle, code);
        }

        if (_processHandle != IntPtr.Zero)
        {
            _ = WaitForSingleObject(_processHandle, 5000);
        }

        _exitCode = exitCode;
        _completed = true;
    }

    private void DismissCrashDialogsOnDesktop()
    {
        if (_desktopHandle == IntPtr.Zero || _jobHandle == IntPtr.Zero)
        {
            return;
        }

        var candidates = new List<(uint ProcessId, string Title, string Body, bool TitleMatches)>();
        _ = EnumDesktopWindows(_desktopHandle, (window, unusedParam) =>
        {
            if (!IsWindowVisible(window))
            {
                return true;
            }

            var className = ReadClassName(window);
            if (!string.Equals(className, "#32770", StringComparison.Ordinal))
            {
                return true;
            }

            var title = ReadWindowText(window);
            var titleMatches = IsCrashDialogTitle(title);
            _ = GetWindowThreadProcessId(window, out var processId);
            var bodyParts = new List<string>();
            _ = EnumChildWindows(window, (child, unusedChildParam) =>
            {
                if (string.Equals(ReadClassName(child), "Static", StringComparison.Ordinal))
                {
                    var text = ReadWindowText(child);
                    if (text.Length > 0)
                    {
                        bodyParts.Add(text);
                    }
                }

                return true;
            }, IntPtr.Zero);

            candidates.Add((processId, title, string.Join(" | ", bodyParts), titleMatches));
            return true;
        }, IntPtr.Zero);

        foreach (var candidate in candidates)
        {
            var process = OpenProcess(ProcessTerminate | ProcessQueryLimitedInformation | Synchronize, false, candidate.ProcessId);
            if (process == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                if (!IsProcessInJob(process, _jobHandle, out var inJob) || !inJob)
                {
                    continue;
                }

                if (!candidate.TitleMatches && !IsWerFaultImage(process))
                {
                    continue;
                }

                if (!TerminateProcess(process, unchecked((uint)CrashDialogExitCode)))
                {
                    continue;
                }

                _ = WaitForSingleObject(process, 5000);
                _dismissals.Add(new CrashDialogDismissal(candidate.ProcessId, candidate.Title, candidate.Body));
                var line =
                    $"[IsolatedBatchProcess:{_label}] 隔离桌面出现崩溃对话框，已以退出码 {CrashDialogExitCode} " +
                    $"结束 pid={candidate.ProcessId}：标题=\"{candidate.Title}\" 正文=\"{candidate.Body}\"\r\n";
                AppendDiagnosticLine(_stderrPath, line);
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_completed)
        {
            try
            {
                if (_jobHandle != IntPtr.Zero)
                {
                    _ = TerminateJobObject(_jobHandle, 1);
                }
                else if (_processHandle != IntPtr.Zero)
                {
                    _ = TerminateProcess(_processHandle, 1);
                }

                if (_processHandle != IntPtr.Zero)
                {
                    _ = WaitForSingleObject(_processHandle, 5000);
                }
            }
            catch
            {
            }
        }

        if (_processHandle != IntPtr.Zero)
        {
            CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }

        if (_jobHandle != IntPtr.Zero)
        {
            CloseHandle(_jobHandle);
            _jobHandle = IntPtr.Zero;
        }

        if (_desktopHandle != IntPtr.Zero)
        {
            CloseDesktop(_desktopHandle);
            _desktopHandle = IntPtr.Zero;
        }

        TryDelete(_stdoutPath);
        TryDelete(_stderrPath);
    }

    private static bool IsWerFaultImage(IntPtr processHandle)
    {
        var buffer = new StringBuilder(1024);
        var size = (uint)buffer.Capacity;
        if (!QueryFullProcessImageNameW(processHandle, 0, buffer, ref size))
        {
            return false;
        }

        var fileName = Path.GetFileName(buffer.ToString(0, (int)size));
        return string.Equals(fileName, "WerFault.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "WerFaultSecure.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCrashDialogTitle(string title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return false;
        }

        return title.EndsWith(" has stopped working", StringComparison.Ordinal) ||
               title.Contains("已停止工作", StringComparison.Ordinal) ||
               title.Contains("Assertion Failed", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadClassName(IntPtr window)
    {
        var buffer = new StringBuilder(256);
        _ = GetClassNameW(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    // 跨进程读标题与静态文本不向目标线程发消息，崩溃进程不响应也不会卡死。
    private static string ReadWindowText(IntPtr window)
    {
        var buffer = new StringBuilder(1024);
        _ = GetWindowTextW(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static void AppendDiagnosticLine(string stderrPath, string line)
    {
        if (string.IsNullOrWhiteSpace(stderrPath))
        {
            return;
        }

        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(line);
            using var stream = new FileStream(stderrPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
        catch
        {
        }
    }

    private static string ReadSharedText(string path)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static IntPtr OpenInheritable(string path, uint access, uint disposition)
    {
        var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = true };
        var handle = CreateFileW(path, access, FileShareReadWrite, sa, disposition, FileAttributeNormal, IntPtr.Zero);
        if (handle == InvalidHandleValue)
        {
            throw new IOException($"Open {path} failed: Win32={Marshal.GetLastWin32Error()}");
        }

        return handle;
    }

    private static string QuoteArgument(string value)
    {
        if (value.Length == 0)
        {
            return "\"\"";
        }

        if (!value.Any(c => char.IsWhiteSpace(c) || c == '"'))
        {
            return value;
        }

        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }

                sb.Append(c);
            }
        }

        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }
}
