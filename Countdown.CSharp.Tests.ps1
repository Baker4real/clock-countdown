#requires -Version 7.0

[CmdletBinding()]
param(
    [switch] $InstanceActivationOnly,
    [switch] $InstanceActivationMatrix,
    [switch] $AllowForegroundWindowedSteps,
    [switch] $ExternalCloseOnly,
    [ValidateSet('FloatingVisible', 'Tray', 'Hidden', 'Minimized', 'MainVisible')]
    [string] $InstanceActivationTestState = 'FloatingVisible',
    [ValidateSet('Normal', 'Timeout', 'ProtocolMismatch', 'Disconnect', 'CallbackFailureOnce')]
    [string] $InstanceActivationListenerBehavior = 'Normal',
    [ValidateSet('Normal', 'ValidateExercise', 'StalledRecovery', 'DiagnosticConcurrency', 'DisposeRace', 'Scope')]
    [string] $InstanceActivationClientMode = 'Normal'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
# 与 Core 及验证套件入口一致按 UTF-8 输出：启动器的隐藏控制台沿用 936 代码页，
# 不设置时阶段日志里的中文是 GBK 字节，共享控制台的 pwsh 子进程也随之按 GBK 输出。
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
if ([string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
    Import-Module (Join-Path $PSScriptRoot 'tools\Countdown.BuildPreflight.psm1') -Force
    $env:DOTNET_ROOT = Split-Path -Parent (Resolve-CountdownBuildDotnet -RepositoryRoot $PSScriptRoot).Path
}
$script:assertions = 0

# #126 分段计时插桩：计时行只走 stderr，保持 stdout 单一 JSON 报告契约
# （Countdown.Validation.psm1 的 Invoke-CountdownValidationProcess 严格解析整个 stdout，
# 本脚本 -InstanceActivationOnly 等子运行的 stdout 也被父进程按 JSON 解析）。
$script:testClock = [System.Diagnostics.Stopwatch]::StartNew()
$script:segmentClock = [System.Diagnostics.Stopwatch]::StartNew()
function Write-TestSegmentTiming {
    param([Parameter(Mandatory)] [string] $Name)
    $script:segmentClock.Stop()
    [Console]::Error.WriteLine(
        ('[test-segment] name={0} seconds={1:F3}' -f $Name, $script:segmentClock.Elapsed.TotalSeconds))
    $script:segmentClock.Restart()
}
function Write-TestSegmentTotal {
    [Console]::Error.WriteLine(
        ('[test-segment-total] seconds={0:F3}' -f $script:testClock.Elapsed.TotalSeconds))
}

Import-Module (Join-Path $PSScriptRoot 'Countdown.Validation.psm1') -Force
$visualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $PSScriptRoot
$floatingReferenceBaselineManifest = $visualBaseline.Floating.ManifestPath
$floatingReferenceBaselineRequired = Test-Path -LiteralPath $floatingReferenceBaselineManifest -PathType Leaf
$mainReferenceBaselineManifest = $visualBaseline.Main.ManifestPath
$mainReferenceBaselineRequired = Test-Path -LiteralPath $mainReferenceBaselineManifest -PathType Leaf

function Resolve-ReferenceBaselineMode {
    param(
        [Parameter(Mandatory)] [bool] $MainManifestAvailable,
        [Parameter(Mandatory)] [bool] $FloatingManifestAvailable
    )

    if ($MainManifestAvailable -and $FloatingManifestAvailable) {
        return 'SourceTree'
    }

    if (-not $MainManifestAvailable -and -not $FloatingManifestAvailable) {
        return 'ReleasePackage'
    }

    throw '主窗口与悬浮窗视觉 manifest 必须同时存在或同时缺失；部分基线状态已失败闭锁。'
}

function Get-FloatingInformationFontTokenFailures {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    [xml] $xaml = Get-Content -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown/FloatingWindow.xaml') -Raw
    foreach ($element in $xaml.SelectNodes('//*[local-name()="TextBlock" or local-name()="InteractiveStatusTextBlock" or local-name()="SilentTextBlock"]')) {
        if ($element.GetAttribute('FontSize') -notmatch '^\{DynamicResource \w+FontSize\}$') {
            'XAML:' + $element.GetAttribute('Name', 'http://schemas.microsoft.com/winfx/2006/xaml') + ':' + $element.GetAttribute('Text')
        }
    }
    foreach ($file in @('FloatingWindow.xaml.cs', 'FloatingWindow.Notes.cs', 'FloatingWindow.Countdowns.cs')) {
        $source = Get-Content -LiteralPath (Join-Path $RepositoryRoot "src/MinminCountdown/$file") -Raw
        foreach ($block in [regex]::Matches($source, '(?s)new TextBlock\s*\{(?<body>.*?)\r?\n\s*\}')) {
            if ($block.Groups['body'].Value -notmatch 'FontSize\s*=\s*(?:\(double\)FindResource\("\w+FontSize"\)|fontSize\b|unitFontSize\b|isPrimary\s*\?\s*valueFontPrimary\s*:\s*valueFontSecondary)') {
                "$file`:TextBlock at offset $($block.Index)"
            }
        }
        if ($file -eq 'FloatingWindow.xaml.cs' -and
            $source -notmatch '(?s)private TextBlock EmptyText\(string text\)\r?\n    \{(?:(?!\r?\n    \}).)*?FontSize = \(double\)FindResource\("TypeCaptionFontSize"\)') {
            "$file`:EmptyText"
        }
    }
}

function Invoke-CheckedNativeCommand {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList,
        [Parameter(Mandatory)] [string] $Operation
    )

    $output = @(& $FilePath @ArgumentList)
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        $detail = if ($output.Count -gt 0) {
            $output -join [Environment]::NewLine
        }
        else {
            '无标准输出。'
        }
        throw "$Operation 失败，退出码：$exitCode。$([Environment]::NewLine)$detail"
    }

    return $output -join [Environment]::NewLine
}

function Invoke-NativeCommandResult {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList
    )

    $output = @(& $FilePath @ArgumentList)
    [pscustomobject]@{
        ExitCode = $LASTEXITCODE
        Output = $output -join [Environment]::NewLine
    }
}

function Invoke-CapturedNativeProcess {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList,
        [Parameter(Mandatory)] [string] $WorkingDirectory,
        [hashtable] $EnvironmentVariables = @{}
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $FilePath
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($name in $EnvironmentVariables.Keys) {
        $startInfo.Environment[$name] = [string] $EnvironmentVariables[$name]
    }
    # 应用与探针按 UTF-8 输出；不显式指定就按控制台代码页（中文系统为 GBK）解码，中文诊断会乱码并丢字节。
    $startInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
    $startInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
    foreach ($argument in $ArgumentList) {
        [void] $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw "无法启动进程：$FilePath"
        }

        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            Stdout = $stdoutTask.GetAwaiter().GetResult()
            Stderr = $stderrTask.GetAwaiter().GetResult()
        }
    }
    finally {
        $process.Dispose()
    }
}

function Invoke-CapturedNativeProcessBatch {
    param(
        [Parameter(Mandatory)] [object[]] $Specs,
        [int] $MaxConcurrency = 2,
        [scriptblock] $OnBatchProgress = $null
    )

    if ($MaxConcurrency -lt 1) {
        $MaxConcurrency = 1
    }

    $results = [object[]]::new($Specs.Count)
    for ($offset = 0; $offset -lt $Specs.Count; $offset += $MaxConcurrency) {
        $end = [Math]::Min($offset + $MaxConcurrency, $Specs.Count)
        $running = [System.Collections.Generic.List[object]]::new()
        try {
            for ($i = $offset; $i -lt $end; $i++) {
                $spec = $Specs[$i]
                $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
                $startInfo.FileName = [string] $spec.FilePath
                $startInfo.WorkingDirectory = [string] $spec.WorkingDirectory
                $startInfo.UseShellExecute = $false
                $startInfo.CreateNoWindow = $true
                $startInfo.RedirectStandardOutput = $true
                $startInfo.RedirectStandardError = $true
                $startInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
                $startInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
                if ($null -ne $spec.PSObject.Properties['EnvironmentVariables'] -and $null -ne $spec.EnvironmentVariables) {
                    foreach ($name in $spec.EnvironmentVariables.Keys) {
                        $startInfo.Environment[$name] = [string] $spec.EnvironmentVariables[$name]
                    }
                }
                foreach ($argument in @($spec.ArgumentList)) {
                    [void] $startInfo.ArgumentList.Add([string] $argument)
                }

                $process = [System.Diagnostics.Process]::new()
                $process.StartInfo = $startInfo
                $startedUtc = [DateTimeOffset]::UtcNow
                if (-not $process.Start()) {
                    $process.Dispose()
                    throw "无法启动进程：$($spec.FilePath)"
                }
                $running.Add([pscustomobject]@{
                    Index = $i
                    Process = $process
                    StdoutTask = $process.StandardOutput.ReadToEndAsync()
                    StderrTask = $process.StandardError.ReadToEndAsync()
                    StartedUtc = $startedUtc
                })
            }

            foreach ($item in $running) {
                $item.Process.WaitForExit()
                $endedUtc = [DateTimeOffset]::UtcNow
                $results[$item.Index] = [pscustomobject]@{
                    ExitCode = $item.Process.ExitCode
                    Stdout = $item.StdoutTask.GetAwaiter().GetResult()
                    Stderr = $item.StderrTask.GetAwaiter().GetResult()
                    StartedUtc = $item.StartedUtc
                    EndedUtc = $endedUtc
                }
            }
        }
        finally {
            foreach ($item in $running) {
                try {
                    if (-not $item.Process.HasExited) {
                        $item.Process.Kill()
                        [void] $item.Process.WaitForExit(5000)
                    }
                }
                catch { }
                finally {
                    $item.Process.Dispose()
                }
            }
        }
        if ($null -ne $OnBatchProgress) {
            & $OnBatchProgress
        }
    }

    return , $results
}

function Assert-Equal {
    param(
        [AllowNull()] $Expected,
        [AllowNull()] $Actual,
        [Parameter(Mandatory)] [string] $Name
    )

    $script:assertions++
    if ($Expected -ne $Actual) {
        throw "$Name 失败：expected=[$Expected] actual=[$Actual]"
    }
}

function Assert-ExactReportFields {
    param(
        [Parameter(Mandatory)] $Report,
        [Parameter(Mandatory)] [string[]] $ExpectedNames,
        [Parameter(Mandatory)] [string] $Name
    )

    $actualNames = @($Report.PSObject.Properties.Name | Sort-Object)
    $expectedNames = @($ExpectedNames | Sort-Object)
    Assert-Equal $expectedNames.Count $actualNames.Count "$Name：字段数"
    Assert-Equal $true ([string]::Equals(
        $expectedNames -join ',',
        $actualNames -join ',',
        [System.StringComparison]::Ordinal)) "$Name：精确字段集"
}

Import-Module -Name (Join-Path $PSScriptRoot 'tools\Countdown.SuiteIsolation.psm1') -Force
$script:allowForegroundDesktopSuite =
    ($InstanceActivationOnly -or $InstanceActivationMatrix) -and
    $AllowForegroundWindowedSteps
Assert-SuiteIsolatedDesktop -AllowForegroundAuthorized:$script:allowForegroundDesktopSuite

if (-not $InstanceActivationOnly -and -not $ExternalCloseOnly) {
    $sourceFiles = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File -Recurse
    $constantAcceptanceMembers = @(
        foreach ($sourceFile in $sourceFiles) {
            $sourceText = Get-Content -LiteralPath $sourceFile.FullName -Raw -Encoding UTF8
            foreach ($pattern in @(
                    '(?m)^\s*internal\s+bool\s+\w+\s*=>\s*true\s*;',
                    '(?ms)^\s*internal\s+bool\s+\w+\s*\{\s*get\s*\{\s*return\s+true\s*;\s*\}\s*\}'
                )) {
                foreach ($match in [regex]::Matches($sourceText, $pattern)) {
                    '{0}: {1}' -f $sourceFile.FullName, $match.Value.Trim()
                }
            }
        }
    )
    Assert-Equal 0 $constantAcceptanceMembers.Count 'src 不包含返回字面 true 的 internal bool 验收属性'

    $validationReportSource = @(
        Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification') -File |
            Where-Object { $_.Name -eq 'ValidationReport.cs' -or $_.Name -like 'ValidationReport.*.cs' } |
            ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 }
    ) -join "`n"
    $constantNamedValidationFields = @(
        foreach ($match in [regex]::Matches(
                $validationReportSource,
                '(?m)^\s*\["(?<Name>[A-Za-z][A-Za-z0-9]*)"\]\s*=\s*true\s*,?\s*$')) {
            # Valid is the report-wide completion status, not an individual acceptance gate.
            if ($match.Groups['Name'].Value -ne 'Valid') {
                $match.Groups['Name'].Value
            }
        }
    )
    Assert-Equal 0 $constantNamedValidationFields.Count 'ValidationReport 不包含硬编码为 true 的具名验收字段'
}

if (-not ('MinminCountdownActivationWindowProbe' -as [type]) -or
    -not ('MinminCountdownIsolatedChildRunner' -as [type]) -or
    -not ('MinminCountdownFastIo' -as [type]) -or
    -not ('MinminCountdown.Tests.BundleAssetProbe' -as [type]) -or
    -not ('CountdownFastRefusingProxy' -as [type])) {
    $csharpTestHelpersSource = @'
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public static class MinminCountdownActivationWindowProbe
{
    public delegate bool EnumWindowsProc(IntPtr windowHandle, IntPtr state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetWindowText(IntPtr windowHandle, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetClassName(IntPtr windowHandle, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern IntPtr FindWindowW(string className, string windowName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder info, int maxLength, out uint lengthNeeded);

    public static string GetInputDesktopName()
    {
        IntPtr desktop = OpenInputDesktop(0, false, 0x0001); // DESKTOP_READOBJECTS
        if (desktop == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var name = new StringBuilder(256);
            if (!GetUserObjectInformationW(desktop, 2, name, name.Capacity * 2, out _))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return name.ToString();
        }
        finally { CloseDesktop(desktop); }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr windowHandle, uint message, IntPtr wParam, IntPtr lParam);

    // uCmd 4 = GW_OWNER：取顶层窗口的所有者窗口。
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetWindow(IntPtr windowHandle, uint command);
}

public sealed class CountdownFastRefusingProxy : IDisposable
{
    private static readonly byte[] ResponseBytes = Encoding.ASCII.GetBytes(
        "HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new CancellationTokenSource();

    public int Port { get; }

    public CountdownFastRefusingProxy()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(16);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() =>
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        stream.ReadTimeout = 200;
                        var buffer = new byte[1024];
                        _ = stream.Read(buffer, 0, buffer.Length);
                        stream.Write(ResponseBytes, 0, ResponseBytes.Length);
                        stream.Flush();
                        try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                    }
                    catch { }
                }
            });
        }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}

public sealed class MinminCountdownIsolatedChildHandle : IDisposable
{
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x00000102;
    private const uint CrashDialogExitCode = 126;
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;

    private IntPtr _desktop;
    private IntPtr _job;
    private IntPtr _process;
    private IntPtr _thread;
    private readonly string _stderrPath;
    private readonly DateTime _deadlineUtc;
    private DateTime _nextCrashScanUtc;
    private bool _exited;
    private int _exitCode;
    private bool _disposed;

    public int ProcessId { get; }

    internal MinminCountdownIsolatedChildHandle(
        IntPtr desktop,
        IntPtr job,
        IntPtr process,
        IntPtr thread,
        int processId,
        string stderrPath,
        int timeoutSeconds)
    {
        _desktop = desktop;
        _job = job;
        _process = process;
        _thread = thread;
        ProcessId = processId;
        _stderrPath = stderrPath;
        _deadlineUtc = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        _nextCrashScanUtc = DateTime.UtcNow.AddSeconds(1);
    }

    public bool HasExited
    {
        get
        {
            if (_exited || _disposed || _process == IntPtr.Zero) return true;
            if (MinminCountdownIsolatedChildRunner.WaitForSingleObject(_process, 0) == WaitObject0)
            {
                RecordExitCode();
                return true;
            }
            PollTimeoutAndCrashDialogs();
            return _exited;
        }
    }

    public int ExitCode
    {
        get
        {
            if (!_exited && !_disposed && _process != IntPtr.Zero)
            {
                WaitForExit();
            }
            return _exitCode;
        }
    }

    private void RecordExitCode()
    {
        if (_exited) return;
        uint code;
        if (_process != IntPtr.Zero && MinminCountdownIsolatedChildRunner.GetExitCodeProcess(_process, out code))
        {
            _exitCode = unchecked((int)code);
        }
        _exited = true;
    }

    private void PollTimeoutAndCrashDialogs()
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return;
        var now = DateTime.UtcNow;
        if (now >= _deadlineUtc)
        {
            MinminCountdownIsolatedChildRunner.TerminateJobObject(_job, 124);
            MinminCountdownIsolatedChildRunner.WaitForSingleObject(_process, 5000);
            _exitCode = 124;
            _exited = true;
            return;
        }
        if (now >= _nextCrashScanUtc)
        {
            _nextCrashScanUtc = now.AddSeconds(1);
            MinminCountdownIsolatedChildRunner.TerminateCrashDialogOwners(_desktop, _job, _stderrPath);
        }
    }

    public bool WaitForExit(int timeoutMilliseconds)
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return true;
        var endUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMilliseconds));
        while (true)
        {
            var remainingMs = (int)Math.Ceiling((endUtc - DateTime.UtcNow).TotalMilliseconds);
            var slice = (uint)Math.Max(0, Math.Min(250, remainingMs));
            var wait = MinminCountdownIsolatedChildRunner.WaitForSingleObject(_process, slice);
            if (wait == WaitObject0)
            {
                RecordExitCode();
                return true;
            }
            if (wait != WaitTimeout)
            {
                throw new InvalidOperationException("WaitForSingleObject 失败 error=" + Marshal.GetLastWin32Error());
            }
            PollTimeoutAndCrashDialogs();
            if (_exited) return true;
            if (DateTime.UtcNow >= endUtc) return false;
        }
    }

    public void WaitForExit()
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return;
        while (!_exited)
        {
            var wait = MinminCountdownIsolatedChildRunner.WaitForSingleObject(_process, 250);
            if (wait == WaitObject0)
            {
                RecordExitCode();
                return;
            }
            if (wait != WaitTimeout)
            {
                throw new InvalidOperationException("WaitForSingleObject 失败 error=" + Marshal.GetLastWin32Error());
            }
            PollTimeoutAndCrashDialogs();
        }
    }

    public void Kill()
    {
        Kill(true);
    }

    public void Kill(bool entireProcessTree)
    {
        if (_disposed || _exited) return;
        if (entireProcessTree && _job != IntPtr.Zero)
        {
            MinminCountdownIsolatedChildRunner.TerminateJobObject(_job, 1);
        }
        if (_process != IntPtr.Zero)
        {
            MinminCountdownIsolatedChildRunner.TerminateProcess(_process, 1);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_process != IntPtr.Zero) { MinminCountdownIsolatedChildRunner.CloseHandle(_process); _process = IntPtr.Zero; }
        if (_thread != IntPtr.Zero) { MinminCountdownIsolatedChildRunner.CloseHandle(_thread); _thread = IntPtr.Zero; }
        if (_job != IntPtr.Zero) { MinminCountdownIsolatedChildRunner.CloseHandle(_job); _job = IntPtr.Zero; }
        if (_desktop != IntPtr.Zero) { MinminCountdownIsolatedChildRunner.CloseDesktop(_desktop); _desktop = IntPtr.Zero; }
    }
}

public static class MinminCountdownIsolatedChildRunner
{
    private const uint GenericAll = 0x10000000;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint CreateAlways = 2;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint BelowNormalPriorityClass = 0x00004000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateSuspended = 0x00000004;
    private const int StartfUseStdHandles = 0x00000100;
    private const uint CrashDialogExitCode = 126;
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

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
        public string Reserved;
        public string Desktop;
        public string Title;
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
    internal static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string fileName, uint desiredAccess, uint shareMode, SecurityAttributes securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string applicationName, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string currentDirectory, StartupInfo startupInfo, ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateJobObject(IntPtr job, uint exitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr jobAttributes, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CloseHandle(IntPtr handle);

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

    private static string QuoteArg(string arg)
    {
        if (arg == null) return "\"\"";
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
        {
            return arg;
        }
        var sb = new StringBuilder();
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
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

    private static byte[] BuildEnvironmentBlock(IDictionary overrides)
    {
        var map = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var key = entry.Key as string;
            var val = entry.Value as string;
            if (!string.IsNullOrEmpty(key) && val != null)
            {
                map[key] = val;
            }
        }
        if (overrides != null)
        {
            foreach (DictionaryEntry entry in overrides)
            {
                var key = entry.Key as string;
                if (string.IsNullOrEmpty(key)) continue;
                if (entry.Value == null) map.Remove(key);
                else map[key] = Convert.ToString(entry.Value);
            }
        }
        var sb = new StringBuilder();
        foreach (var pair in map)
        {
            sb.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
        }
        sb.Append('\0');
        return Encoding.Unicode.GetBytes(sb.ToString());
    }

    private static IntPtr OpenInheritableFile(string path, uint access, uint creationDisposition)
    {
        var attributes = new SecurityAttributes
        {
            Length = Marshal.SizeOf(typeof(SecurityAttributes)),
            InheritHandle = true
        };
        IntPtr handle = CreateFileW(path, access, FileShareReadWrite, attributes, creationDisposition, FileAttributeNormal, IntPtr.Zero);
        if (handle == InvalidHandleValue)
        {
            throw new InvalidOperationException("CreateFileW 失败: " + path + " error=" + Marshal.GetLastWin32Error());
        }
        return handle;
    }

    internal static void TerminateCrashDialogOwners(IntPtr desktop, IntPtr job, string stderrPath)
    {
        if (desktop == IntPtr.Zero || job == IntPtr.Zero) return;
        var dialogs = new List<KeyValuePair<uint, string>>();
        EnumDesktopWindows(desktop, (window, unused) =>
        {
            if (!IsWindowVisible(window)) return true;
            var classBuf = new StringBuilder(256);
            GetClassNameW(window, classBuf, classBuf.Capacity);
            if (classBuf.ToString() != "#32770") return true;
            var titleBuf = new StringBuilder(1024);
            GetWindowTextW(window, titleBuf, titleBuf.Capacity);
            var title = titleBuf.ToString();
            if (!title.EndsWith(" has stopped working", StringComparison.Ordinal) &&
                title.IndexOf("已停止工作", StringComparison.Ordinal) < 0) return true;
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            var body = new List<string>();
            EnumChildWindows(window, (child, unusedChild) =>
            {
                var childClass = new StringBuilder(256);
                GetClassNameW(child, childClass, childClass.Capacity);
                if (childClass.ToString() == "Static")
                {
                    var childText = new StringBuilder(1024);
                    GetWindowTextW(child, childText, childText.Capacity);
                    if (childText.Length > 0) body.Add(childText.ToString());
                }
                return true;
            }, IntPtr.Zero);
            dialogs.Add(new KeyValuePair<uint, string>(pid, "标题=\"" + title + "\" 正文=\"" + string.Join(" | ", body) + "\""));
            return true;
        }, IntPtr.Zero);

        foreach (var dialog in dialogs)
        {
            IntPtr process = OpenProcess(ProcessTerminate | ProcessQueryLimitedInformation | Synchronize, false, dialog.Key);
            if (process == IntPtr.Zero) continue;
            try
            {
                bool inJob;
                if (!IsProcessInJob(process, job, out inJob) || !inJob) continue;
                if (!TerminateProcess(process, CrashDialogExitCode)) continue;
                WaitForSingleObject(process, 5000);
                try
                {
                    var line = "[MinminCountdownIsolatedChildRunner] 隔离桌面出现崩溃对话框，已以退出码 " + CrashDialogExitCode +
                        " 结束 pid=" + dialog.Key + "：" + dialog.Value + "\r\n";
                    File.AppendAllText(stderrPath, line, new UTF8Encoding(false));
                }
                catch { }
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }

    public static MinminCountdownIsolatedChildHandle Start(
        string desktopName,
        string filePath,
        string[] argumentList,
        string workingDirectory,
        string stdoutPath,
        string stderrPath,
        IDictionary environmentOverrides,
        int timeoutSeconds)
    {
        IntPtr desktop = CreateDesktopW(desktopName, IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
        if (desktop == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateDesktopW 失败 error=" + Marshal.GetLastWin32Error());
        }

        IntPtr stdin = IntPtr.Zero;
        IntPtr stdout = IntPtr.Zero;
        IntPtr stderr = IntPtr.Zero;
        IntPtr job = IntPtr.Zero;
        ProcessInformation info = null;
        bool handedOff = false;
        try
        {
            stdin = OpenInheritableFile("NUL", GenericRead, OpenExisting);
            stdout = OpenInheritableFile(stdoutPath, GenericWrite, CreateAlways);
            stderr = OpenInheritableFile(stderrPath, GenericWrite, CreateAlways);

            var startup = new StartupInfo
            {
                Size = Marshal.SizeOf(typeof(StartupInfo)),
                Desktop = "winsta0\\" + desktopName,
                Flags = StartfUseStdHandles,
                StdInput = stdin,
                StdOutput = stdout,
                StdError = stderr
            };
            info = new ProcessInformation();
            job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateJobObjectW 失败 error=" + Marshal.GetLastWin32Error());
            }
            var limits = new ExtendedLimitInformation();
            limits.BasicLimitInformation.LimitFlags = 0x00002000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimitInformation))))
            {
                throw new InvalidOperationException("SetInformationJobObject 失败 error=" + Marshal.GetLastWin32Error());
            }

            var cmdBuilder = new StringBuilder();
            cmdBuilder.Append('"').Append(filePath).Append('"');
            if (argumentList != null)
            {
                foreach (var arg in argumentList)
                {
                    cmdBuilder.Append(' ').Append(QuoteArg(arg));
                }
            }
            var mutableCommandLine = new StringBuilder(cmdBuilder.ToString(), Math.Max(32768, cmdBuilder.Length + 64));

            var envBytes = BuildEnvironmentBlock(environmentOverrides);
            var envHandle = GCHandle.Alloc(envBytes, GCHandleType.Pinned);
            bool created;
            try
            {
                created = CreateProcessW(
                    filePath,
                    mutableCommandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    BelowNormalPriorityClass | CreateUnicodeEnvironment | CreateSuspended,
                    envHandle.AddrOfPinnedObject(),
                    workingDirectory,
                    startup,
                    info);
            }
            finally
            {
                envHandle.Free();
            }
            if (!created)
            {
                throw new InvalidOperationException("CreateProcessW 失败: " + filePath + " error=" + Marshal.GetLastWin32Error());
            }
            if (!AssignProcessToJobObject(job, info.Process))
            {
                throw new InvalidOperationException("AssignProcessToJobObject 失败 error=" + Marshal.GetLastWin32Error());
            }
            if (ResumeThread(info.Thread) == 0xFFFFFFFF)
            {
                throw new InvalidOperationException("ResumeThread 失败 error=" + Marshal.GetLastWin32Error());
            }
            var result = new MinminCountdownIsolatedChildHandle(desktop, job, info.Process, info.Thread, info.ProcessId, stderrPath, timeoutSeconds);
            handedOff = true;
            return result;
        }
        finally
        {
            if (stdin != IntPtr.Zero) CloseHandle(stdin);
            if (stdout != IntPtr.Zero) CloseHandle(stdout);
            if (stderr != IntPtr.Zero) CloseHandle(stderr);
            if (!handedOff)
            {
                if (info != null)
                {
                    if (info.Process != IntPtr.Zero) { TerminateProcess(info.Process, 1); CloseHandle(info.Process); }
                    if (info.Thread != IntPtr.Zero) CloseHandle(info.Thread);
                }
                if (job != IntPtr.Zero) CloseHandle(job);
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
            }
        }
    }
}

public static class MinminCountdownFastIo
{
    public static string[] HashFiles(string[] fullPaths)
    {
        var results = new string[fullPaths.Length];
        Parallel.For(0, fullPaths.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            using (var stream = File.Open(fullPaths[i], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                results[i] = Convert.ToHexString(SHA256.HashData(stream));
            }
        });
        return results;
    }

    public static void CopyDirectoryFast(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destDir, Path.GetRelativePath(sourceDir, subDir)));
        }
        var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
        Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            var rel = Path.GetRelativePath(sourceDir, files[i]);
            File.Copy(files[i], Path.Combine(destDir, rel), true);
        });
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass, IntPtr processInformation, int processInformationLength, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    public static string TryGetProcessImagePath(IntPtr processHandle)
    {
        if (processHandle == IntPtr.Zero) return null;
        int capacity = 1024;
        var builder = new StringBuilder(capacity);
        if (!QueryFullProcessImageNameW(processHandle, 0, builder, ref capacity)) return null;
        return builder.ToString(0, capacity);
    }

    public static string TryGetProcessCommandLine(IntPtr processHandle)
    {
        if (processHandle == IntPtr.Zero) return null;
        int length = 0;
        NtQueryInformationProcess(processHandle, 60, IntPtr.Zero, 0, out length);
        if (length <= 0) return null;
        IntPtr buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (NtQueryInformationProcess(processHandle, 60, buffer, length, out length) != 0) return null;
            var str = Marshal.PtrToStructure<UNICODE_STRING>(buffer);
            if (str.Buffer == IntPtr.Zero || str.Length == 0) return string.Empty;
            return Marshal.PtrToStringUni(str.Buffer, str.Length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}

namespace MinminCountdown.Tests
{
    public static class BundleAssetProbe
    {
        public static string[] FindPayloadNames(string bundlePath, string[] payloadNames)
        {
            var bundle = File.ReadAllBytes(bundlePath);
            var matches = new List<string>();
            foreach (var payloadName in payloadNames)
            {
                var utf8 = Encoding.UTF8.GetBytes(payloadName);
                var utf16 = Encoding.Unicode.GetBytes(payloadName);
                if (bundle.AsSpan().IndexOf(utf8) >= 0 || bundle.AsSpan().IndexOf(utf16) >= 0)
                {
                    matches.Add(payloadName);
                }
            }

            return matches.ToArray();
        }
    }
}
'@
    $helperCacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'minmin-addtype-cache'
    $helperSourceHash = [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($csharpTestHelpersSource))).Substring(0, 16)
    $helperCachedDll = Join-Path $helperCacheDir "CSharpTestHelpers-$helperSourceHash.dll"
    try {
        if (-not [System.IO.File]::Exists($helperCachedDll)) {
            [void][System.IO.Directory]::CreateDirectory($helperCacheDir)
            $helperTempDll = Join-Path $helperCacheDir ("CSharpTestHelpers-$helperSourceHash-" + [guid]::NewGuid().ToString('N') + '.tmp.dll')
            Add-Type -TypeDefinition $csharpTestHelpersSource -Language CSharp -OutputAssembly $helperTempDll
            try { [System.IO.File]::Move($helperTempDll, $helperCachedDll, $true) }
            catch {
                try { [System.IO.File]::Copy($helperTempDll, $helperCachedDll, $true) } catch { }
                try { [System.IO.File]::Delete($helperTempDll) } catch { }
            }
        }
        if ((-not ('MinminCountdownActivationWindowProbe' -as [type]) -or
                -not ('MinminCountdownIsolatedChildRunner' -as [type]) -or
                -not ('MinminCountdownFastIo' -as [type])) -and
            [System.IO.File]::Exists($helperCachedDll)) {
            [void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($helperCachedDll))
        }
    }
    catch { }
    if (-not ('MinminCountdownActivationWindowProbe' -as [type]) -or
        -not ('MinminCountdownIsolatedChildRunner' -as [type]) -or
        -not ('MinminCountdownFastIo' -as [type])) {
        Add-Type -TypeDefinition $csharpTestHelpersSource -Language CSharp
    }
}

function Test-ActivationWindowEvidence {
    param(
        [bool] $ForegroundMatches,
        [bool] $FloatingIsActive,
        [AllowEmptyString()] [string] $ThreadDesktop,
        [AllowEmptyString()] [string] $InputDesktop
    )

    # AllowSetForegroundWindow grants permission; it does not make an isolated desktop the input desktop.
    # Only a positively identified, non-input suite desktop may use WPF activation as its observable.
    $isolatedNonInputDesktop = (Test-SuiteIsolatedDesktopName -DesktopName $ThreadDesktop) -and
        -not [string]::IsNullOrWhiteSpace($InputDesktop) -and
        -not [string]::Equals($ThreadDesktop, $InputDesktop, [StringComparison]::OrdinalIgnoreCase)
    return $ForegroundMatches -or ($FloatingIsActive -and $isolatedNonInputDesktop)
}

Assert-Equal $true (Test-ActivationWindowEvidence $false $true 'MinminSuiteIso-CSharp' 'Default') '隔离非输入桌面使用真实 WPF 激活证据'
Assert-Equal $false (Test-ActivationWindowEvidence $false $false 'MinminSuiteIso-CSharp' 'Default') '隔离桌面未激活不能通过'
Assert-Equal $false (Test-ActivationWindowEvidence $false $true 'Default' 'Default') '输入桌面仍要求真实前台 HWND'
Assert-Equal $false (Test-ActivationWindowEvidence $false $true 'MinminSuiteIso-CSharp' 'MinminSuiteIso-CSharp') '成为输入桌面的套件仍要求真实前台 HWND'
Assert-Equal $false (Test-ActivationWindowEvidence $false $true 'MinminSuiteIso-CSharp' '') '输入桌面未知不能降级'
Assert-Equal $true (Test-ActivationWindowEvidence $true $false 'Default' 'Default') '真实前台 HWND 是直接激活证据'

function Get-ProcessTopLevelWindows {
    param(
        [Parameter(Mandatory)] [int] $ProcessId,
        [switch] $VisibleOnly
    )

    $windows = [System.Collections.Generic.List[object]]::new()
    $callback = [MinminCountdownActivationWindowProbe+EnumWindowsProc] {
        param([IntPtr] $windowHandle, [IntPtr] $state)
        [uint32] $ownerProcessId = 0
        [void] [MinminCountdownActivationWindowProbe]::GetWindowThreadProcessId(
            $windowHandle,
            [ref] $ownerProcessId)
        if ($ownerProcessId -eq $ProcessId -and
            (-not $VisibleOnly -or
             [MinminCountdownActivationWindowProbe]::IsWindowVisible($windowHandle))) {
            $title = [System.Text.StringBuilder]::new(512)
            $className = [System.Text.StringBuilder]::new(256)
            [void] [MinminCountdownActivationWindowProbe]::GetWindowText($windowHandle, $title, $title.Capacity)
            [void] [MinminCountdownActivationWindowProbe]::GetClassName($windowHandle, $className, $className.Capacity)
            $windows.Add([pscustomobject]@{
                Handle = $windowHandle.ToInt64()
                Title = $title.ToString()
                ClassName = $className.ToString()
            })
        }
        return $true
    }
    [void] [MinminCountdownActivationWindowProbe]::EnumWindows($callback, [IntPtr]::Zero)
    return @($windows)
}

function Get-VisibleProcessWindows {
    param([Parameter(Mandatory)] [int] $ProcessId)

    return @(Get-ProcessTopLevelWindows -ProcessId $ProcessId -VisibleOnly)
}

function Close-InstanceActivationFailurePrompt {
    param(
        [Parameter(Mandatory)] [System.Diagnostics.Process] $Process,
        [Parameter(Mandatory)] [string] $DiagnosticLogPath,
        [int] $FailureEventTimeoutMilliseconds = 20000,
        [int] $TimeoutMilliseconds = 6000
    )

    # 先锚定应用自身的激活失败诊断事件，再轮询提示窗。固定墙钟窗口从进程创建起算会
    # 把冷启动与协议等待的方差计入提示窗预算：2026-08-31 高负载实测 ProcessStarted
    # 1156-2691ms、InstanceActivationTimedOut 固定 +3000ms、首窗可见再 +1500-2600ms，
    # 合计 6194-7860ms，稳定越过从进程创建起算的 6000ms 窗口；锚定失败事件后，
    # 6s 轮询预算只需覆盖事件到窗口可见（实测最差 2.6s，余量约 2.3 倍）。
    $failureEventDeadline = [DateTimeOffset]::UtcNow.AddMilliseconds($FailureEventTimeoutMilliseconds)
    $failureEventObserved = $false
    while ([DateTimeOffset]::UtcNow -lt $failureEventDeadline -and -not $Process.HasExited) {
        if (Test-Path -LiteralPath $DiagnosticLogPath -PathType Leaf) {
            $failureEventObserved = @(
                Get-Content -LiteralPath $DiagnosticLogPath -Encoding UTF8 |
                    ForEach-Object { try { $_ | ConvertFrom-Json } catch { $null } } |
                    Where-Object {
                        $null -ne $_ -and
                        $_.processId -eq $Process.Id -and
                        $_.event -in @(
                            'InstanceActivationTimedOut',
                            'InstanceActivationProtocolMismatch',
                            'InstanceActivationListenerFailed',
                            'InstanceActivationRejected'
                        )
                    }
            ).Count -gt 0
        }
        if ($failureEventObserved) {
            break
        }
        Start-Sleep -Milliseconds 100
    }
    Assert-Equal $true $failureEventObserved '激活失败的第二实例记录激活失败诊断事件'

    $deadline = [DateTimeOffset]::UtcNow.AddMilliseconds($TimeoutMilliseconds)
    $promptWindow = $null
    while ([DateTimeOffset]::UtcNow -lt $deadline -and -not $Process.HasExited) {
        # 次实例 ShowDialog 在无交互桌面（办公室 SSH）上可以已创建且标题正确，但
        # IsWindowVisible=false。与悬浮窗激活成功路径相同：不要求 Win32 可见枚举。
        $promptWindow = @(
            Get-ProcessTopLevelWindows -ProcessId $Process.Id |
                Where-Object Title -eq '敏敏子倒计时'
        ) | Select-Object -First 1
        if ($null -ne $promptWindow) {
            break
        }
        Start-Sleep -Milliseconds 50
    }
    Assert-Equal $true ($null -ne $promptWindow) '激活失败的第二实例显示模态提示窗口'
    Assert-Equal $true ([MinminCountdownActivationWindowProbe]::PostMessage(
        [IntPtr]::new([long] $promptWindow.Handle),
        0x0010,
        [IntPtr]::Zero,
        [IntPtr]::Zero)) '向激活失败提示窗口发送 WM_CLOSE'
}

function Assert-HiddenTopLevelWindowEnumeration {
    Add-Type -AssemblyName PresentationFramework
    $probeTitle = 'MinminCountdownHiddenWindowEnumProbe'
    $window = $null
    try {
        $window = [System.Windows.Window]::new()
        $window.Title = $probeTitle
        $window.ShowInTaskbar = $false
        $window.Width = 120
        $window.Height = 80
        $window.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
        $window.Left = -32000
        $window.Top = -32000
        $window.ShowActivated = $false
        [void] $window.Show()
        $window.Hide()
        $processId = [System.Diagnostics.Process]::GetCurrentProcess().Id
        $visible = @(
            Get-VisibleProcessWindows -ProcessId $processId |
                Where-Object Title -eq $probeTitle
        )
        $all = @(
            Get-ProcessTopLevelWindows -ProcessId $processId |
                Where-Object Title -eq $probeTitle
        )
        Assert-Equal 0 $visible.Count '隐藏顶层窗口不出现在 Win32 可见枚举中'
        Assert-Equal 1 $all.Count '隐藏顶层窗口仍出现在全部顶层窗口枚举中'
    }
    finally {
        if ($null -ne $window) {
            $window.Close()
        }
    }
}

Assert-HiddenTopLevelWindowEnumeration

function Get-InstanceActivationPipeName {
    param(
        [Parameter(Mandatory)] [string] $ApplicationRoot,
        [Parameter(Mandatory)] [string] $SettingsPath
    )

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $scope = '{0}|{1}' -f (
        [System.IO.Path]::GetFullPath($ApplicationRoot).ToUpperInvariant()
    ), (
        [System.IO.Path]::GetFullPath($SettingsPath).ToUpperInvariant()
    )
    $scopeHash = [Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData($utf8NoBom.GetBytes($scope)))
    $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $mutexName = 'Local\MinminCountdown-{0}-{1}' -f $sid, $scopeHash.Substring(0, 24)
    $activationScope = [Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData($utf8NoBom.GetBytes($mutexName)))
    return 'MinminCountdown.Activation-{0}' -f $activationScope.Substring(0, 32)
}

function Read-SharedTestEvidenceText {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return ''
    }

    $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
    $source = [System.IO.File]::Open(
        $Path,
        [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read,
        $share)
    try {
        $reader = [System.IO.StreamReader]::new(
            $source,
            [System.Text.UTF8Encoding]::new($false),
            $true,
            1024,
            $true)
        try {
            return $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $source.Dispose()
    }
}

function Copy-DiagnosticConcurrencyEvidenceFile {
    param(
        [Parameter(Mandatory)] [string] $SourcePath,
        [Parameter(Mandatory)] [string] $DestinationPath
    )

    $destinationDirectory = [System.IO.Path]::GetDirectoryName($DestinationPath)
    if (-not [string]::IsNullOrWhiteSpace($destinationDirectory) -and
        -not (Test-Path -LiteralPath $destinationDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
    }

    $share = [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete
    $source = [System.IO.File]::Open(
        $SourcePath,
        [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read,
        $share)
    try {
        $destination = [System.IO.File]::Open(
            $DestinationPath,
            [System.IO.FileMode]::Create,
            [System.IO.FileAccess]::Write,
            [System.IO.FileShare]::Read)
        try {
            $source.CopyTo($destination)
        }
        finally {
            $destination.Dispose()
        }
    }
    finally {
        $source.Dispose()
    }
}

function Save-DiagnosticConcurrencyFailureEvidence {
    param(
        [Parameter(Mandatory)] [string] $Reason,
        [Parameter(Mandatory)] [string] $Message,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $DiagnosticPath,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $ClientProcesses,
        [AllowNull()] [System.Diagnostics.Process] $PrimaryProcess,
        [Nullable[DateTimeOffset]] $DeadlineUtc,
        [AllowNull()] $ProbeCompletionCounts,
        [AllowEmptyCollection()] [object[]] $WorkerOutputs
    )

    $createdumpRoot = 'D:\Codex\tools\dotnet\10.0\shared\Microsoft.NETCore.App'
    $createdumpPath = $null
    if (Test-Path -LiteralPath $createdumpRoot -PathType Container) {
        $latestCreatedump = Get-ChildItem -LiteralPath $createdumpRoot -Directory |
            Where-Object { $_.Name -match '^10\.0\.\d+$' } |
            Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'createdump.exe' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
            Select-Object -First 1
        $createdumpPath = $latestCreatedump
    }
    if ([string]::IsNullOrWhiteSpace($createdumpPath)) {
        $createdumpPath = Join-Path $createdumpRoot '10.0.15\createdump.exe'
    }
    $evidenceRoot = 'D:\agents\run-evidence\migration-preflight-20260825T013156Z\clock-countdown-instance-activation-tests\diag-concurrency'
    $runId = '{0}-{1}' -f `
        [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ'),
        [guid]::NewGuid().ToString('N')
    $evidenceDirectory = Join-Path $evidenceRoot $runId
    New-Item -ItemType Directory -Path $evidenceDirectory -Force | Out-Null

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $blockedLeafNames = [System.Collections.Generic.HashSet[string]]::new(
        [string[]] @('settings.json'),
        [System.StringComparer]::OrdinalIgnoreCase)
    $copiedFiles = [System.Collections.Generic.List[object]]::new()
    $copyFailures = [System.Collections.Generic.List[object]]::new()
    $dumps = [System.Collections.Generic.List[object]]::new()
    $clients = @($ClientProcesses)
    $createdumpPresent = Test-Path -LiteralPath $createdumpPath -PathType Leaf

    $copyEvidenceFile = {
        param([string] $SourcePath, [string] $DestinationName)
        $leaf = [System.IO.Path]::GetFileName($SourcePath)
        if (-not [string]::IsNullOrWhiteSpace($leaf) -and $blockedLeafNames.Contains($leaf)) {
            $copyFailures.Add([ordered]@{
                sourceName = $DestinationName
                skipped = 'privacy-blocklist'
            })
            return
        }
        if (-not (Test-Path -LiteralPath $SourcePath -PathType Leaf)) {
            $copiedFiles.Add([ordered]@{
                name = $DestinationName
                copied = $false
                missing = $true
            })
            return
        }

        $destinationPath = Join-Path $evidenceDirectory $DestinationName
        try {
            Copy-DiagnosticConcurrencyEvidenceFile `
                -SourcePath $SourcePath `
                -DestinationPath $destinationPath
            $copiedFiles.Add([ordered]@{
                name = $DestinationName
                copied = $true
            })
        }
        catch {
            $copyFailures.Add([ordered]@{
                sourceName = $DestinationName
                message = [string] $_.Exception.Message
            })
        }
    }

    for ($index = 0; $index -lt $clients.Count; $index++) {
        & $copyEvidenceFile (Join-Path $TestRoot "parallel-$index.stdout.txt") "parallel-$index.stdout.txt"
        & $copyEvidenceFile (Join-Path $TestRoot "parallel-$index.stderr.txt") "parallel-$index.stderr.txt"
    }
    foreach ($prefix in @('logger', 'isolation-logger', 'isolation-pass')) {
        for ($index = 0; $index -lt 8; $index++) {
            $stdoutPath = Join-Path $TestRoot ("{0}-{1}.stdout.txt" -f $prefix, $index)
            $stderrPath = Join-Path $TestRoot ("{0}-{1}.stderr.txt" -f $prefix, $index)
            if ($prefix -ne 'logger' -and
                -not (Test-Path -LiteralPath $stdoutPath -PathType Leaf) -and
                -not (Test-Path -LiteralPath $stderrPath -PathType Leaf)) {
                continue
            }
            & $copyEvidenceFile $stdoutPath ("{0}-{1}.stdout.txt" -f $prefix, $index)
            & $copyEvidenceFile $stderrPath ("{0}-{1}.stderr.txt" -f $prefix, $index)
        }
    }
    foreach ($suffix in @('', '.1', '.2', '.3')) {
        $sourcePath = "$DiagnosticPath$suffix"
        $leaf = [System.IO.Path]::GetFileName($sourcePath)
        if ([string]::IsNullOrWhiteSpace($leaf)) {
            $leaf = "application.jsonl$suffix"
        }
        & $copyEvidenceFile $sourcePath $leaf
    }

    if (-not $createdumpPresent) {
        [System.IO.File]::WriteAllText(
            (Join-Path $evidenceDirectory 'createdump-missing.txt'),
            $createdumpPath,
            $utf8NoBom)
    }

    $readProcessState = {
        param([AllowNull()] [System.Diagnostics.Process] $Process)
        if ($null -eq $Process) {
            return [ordered]@{
                pid = $null
                hasExited = $true
                exitCode = $null
            }
        }
        try {
            $hasExited = $Process.HasExited
            return [ordered]@{
                pid = $Process.Id
                hasExited = $hasExited
                exitCode = if ($hasExited) { $Process.ExitCode } else { $null }
            }
        }
        catch {
            return [ordered]@{
                pid = $null
                hasExited = $true
                exitCode = $null
                error = [string] $_.Exception.Message
            }
        }
    }

    $clientStates = [System.Collections.Generic.List[object]]::new()
    for ($index = 0; $index -lt $clients.Count; $index++) {
        $client = $clients[$index]
        $state = & $readProcessState $client
        $state['index'] = $index
        $clientStates.Add($state)

        if ([bool] $state.hasExited) {
            $dumps.Add([ordered]@{
                index = $index
                pid = $state.pid
                dumped = $false
                skipped = 'exited'
            })
            continue
        }
        if (-not $createdumpPresent) {
            $dumps.Add([ordered]@{
                index = $index
                pid = $state.pid
                dumped = $false
                missingTool = $createdumpPath
            })
            continue
        }

        $dumpName = 'client-{0}-pid-{1}.dmp' -f $index, $state.pid
        $dumpPath = Join-Path $evidenceDirectory $dumpName
        try {
            $dumpCapture = Invoke-CapturedNativeProcess `
                -FilePath $createdumpPath `
                -ArgumentList @('-n', '--name', $dumpPath, [string] $state.pid) `
                -WorkingDirectory $evidenceDirectory
            $dumpLog = @(@(
                [string] $dumpCapture.Stdout
                [string] $dumpCapture.Stderr
            ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            if ($dumpLog.Count -gt 0) {
                [System.IO.File]::WriteAllText(
                    (Join-Path $evidenceDirectory ("client-{0}-pid-{1}.createdump.log" -f $index, $state.pid)),
                    ($dumpLog -join [Environment]::NewLine),
                    $utf8NoBom)
            }
            $dumpExists = Test-Path -LiteralPath $dumpPath -PathType Leaf
            $dumps.Add([ordered]@{
                index = $index
                pid = $state.pid
                dumped = ($dumpCapture.ExitCode -eq 0 -and $dumpExists)
                dumpFile = $dumpName
                exitCode = [int] $dumpCapture.ExitCode
                dumpFilePresent = $dumpExists
            })
        }
        catch {
            $dumps.Add([ordered]@{
                index = $index
                pid = $state.pid
                dumped = $false
                error = [string] $_.Exception.Message
            })
        }
    }

    $summary = [ordered]@{
        schemaVersion = 1
        capturedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        reason = $Reason
        message = $Message
        deadlineUtc = if ($null -eq $DeadlineUtc) {
            $null
        }
        else {
            ([DateTimeOffset] $DeadlineUtc).ToString('o')
        }
        createdumpPath = $createdumpPath
        createdumpPresent = $createdumpPresent
        primary = & $readProcessState $PrimaryProcess
        clients = @($clientStates)
        probeCompletionCounts = $ProbeCompletionCounts
        workerOutputs = @(
            @($WorkerOutputs | Where-Object { $null -ne $_ }) |
                ForEach-Object {
                    [ordered]@{
                        index = $_.Index
                        stdoutLength = ([string] $_.Stdout).Length
                        stderrLength = ([string] $_.Stderr).Length
                        stdout = [string] $_.Stdout
                        stderr = [string] $_.Stderr
                    }
                }
        )
        copiedFiles = @($copiedFiles)
        copyFailures = @($copyFailures)
        dumps = @($dumps)
    }
    [System.IO.File]::WriteAllText(
        (Join-Path $evidenceDirectory 'capture-summary.json'),
        ($summary | ConvertTo-Json -Depth 8),
        $utf8NoBom)

    return [pscustomobject]@{
        Directory = $evidenceDirectory
        Summary = $summary
    }
}

function Complete-DiagnosticConcurrencyFailure {
    param(
        [Parameter(Mandatory)] [string] $Reason,
        [Parameter(Mandatory)] [string] $Message,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $DiagnosticPath,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $ClientProcesses,
        [AllowNull()] [System.Diagnostics.Process] $PrimaryProcess,
        [Nullable[DateTimeOffset]] $DeadlineUtc,
        [AllowNull()] $ProbeCompletionCounts,
        [AllowEmptyCollection()] [object[]] $WorkerOutputs
    )

    $evidenceDirectory = $null
    try {
        $evidence = Save-DiagnosticConcurrencyFailureEvidence `
            -Reason $Reason `
            -Message $Message `
            -TestRoot $TestRoot `
            -DiagnosticPath $DiagnosticPath `
            -ClientProcesses $ClientProcesses `
            -PrimaryProcess $PrimaryProcess `
            -DeadlineUtc $DeadlineUtc `
            -ProbeCompletionCounts $ProbeCompletionCounts `
            -WorkerOutputs @($WorkerOutputs)
        $evidenceDirectory = [string] $evidence.Directory
    }
    catch {
        [Console]::Error.WriteLine("WARNING: 并发激活失败证据保全未完成：$($_.Exception.Message)")
    }

    if ([string]::IsNullOrWhiteSpace($evidenceDirectory)) {
        throw $Message
    }
    throw "$Message，证据：$evidenceDirectory"
}

# #62 probe 共享截止：真实矩阵 Wait（barrier 后 8×100 强制 1MB 滚动写），不是隔离 5 次。2026-08-24 五次完成 [1035, 1037, 1101, 1160, 1248]；2026-08-23 矩阵超时证据 20260823T1510260920479Z 完成计数 [27, 24, 25, 34, 27, 32, 23, 21]，最慢写手 21/100 @ 6800ms 线性外推 32381ms。取最差 32381 +20% 取整 38900ms（未过 40s 上限）。
$script:DiagnosticConcurrencyProbeDeadlineMilliseconds = 38900

function Get-CountdownTestJsonProperty {
    param(
        $Object,
        [Parameter(Mandatory)] [string] $Name
    )

    if ($null -eq $Object) {
        return $null
    }

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }

    return $property.Value
}

function Get-IndependentTestDiagnosticMutexName {
    param([Parameter(Mandatory)] [string] $Path)

    $normalizedPath = [System.IO.Path]::GetFullPath($Path).ToUpperInvariant()
    $hex = [Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.UTF8Encoding]::new($false).GetBytes($normalizedPath)))
    "Local\MinminCountdown.Diagnostic-$($hex.Substring(0, 32))"
}

function Get-DiagnosticConcurrencyProbeCompletionCounts {
    param(
        [Parameter(Mandatory)] [string] $DiagnosticPath,
        [Parameter(Mandatory)] [int] $WorkerCount
    )

    $counts = New-Object int[] $WorkerCount
    foreach ($path in @($DiagnosticPath, "$DiagnosticPath.1", "$DiagnosticPath.2", "$DiagnosticPath.3")) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            continue
        }

        foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
            if ([string]::IsNullOrWhiteSpace($line)) {
                continue
            }

            try {
                $entry = $line | ConvertFrom-Json
            }
            catch {
                continue
            }

            $eventName = [string] (Get-CountdownTestJsonProperty -Object $entry -Name 'event')
            if ($eventName -match '^InstanceActivationListenerFailedWorker(\d+)-(\d+)$') {
                $worker = [int] $Matches[1]
                if ($worker -ge 0 -and $worker -lt $WorkerCount) {
                    $counts[$worker]++
                }
            }
        }
    }

    return ,$counts
}

function Read-DiagnosticConcurrencyWorkerOutputs {
    param(
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [int] $WorkerCount,
        [string] $Prefix = 'logger'
    )

    $items = [System.Collections.Generic.List[object]]::new()
    for ($index = 0; $index -lt $WorkerCount; $index++) {
        $stdoutPath = Join-Path $TestRoot ("{0}-{1}.stdout.txt" -f $Prefix, $index)
        $stderrPath = Join-Path $TestRoot ("{0}-{1}.stderr.txt" -f $Prefix, $index)
        $stdout = Read-SharedTestEvidenceText -Path $stdoutPath
        $stderr = Read-SharedTestEvidenceText -Path $stderrPath
        $items.Add([pscustomobject]@{
            Index = $index
            Stdout = $stdout
            Stderr = $stderr
        })
    }

    return @($items)
}

function Wait-DiagnosticConcurrencyWriterProcesses {
    param(
        [Parameter(Mandatory)] [AllowEmptyCollection()] [System.Diagnostics.Process[]] $Processes,
        [Parameter(Mandatory)] [int] $TimeoutMilliseconds,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $DiagnosticPath,
        [Parameter(Mandatory)] [int] $WorkerCount,
        [AllowNull()] [System.Diagnostics.Process] $PrimaryProcess,
        [string] $OutputPrefix = 'logger'
    )

    $deadline = [DateTimeOffset]::UtcNow.AddMilliseconds($TimeoutMilliseconds)
    $writers = @($Processes)
    while ($true) {
        $pending = @(
            $writers |
                Where-Object { $null -ne $_ -and -not $_.HasExited }
        )
        if ($pending.Count -eq 0) {
            break
        }

        $remainingMs = [int] [Math]::Floor(
            ($deadline - [DateTimeOffset]::UtcNow).TotalMilliseconds)
        if ($remainingMs -le 0) {
            $outputs = Read-DiagnosticConcurrencyWorkerOutputs `
                -TestRoot $TestRoot `
                -WorkerCount $WorkerCount `
                -Prefix $OutputPrefix
            $counts = Get-DiagnosticConcurrencyProbeCompletionCounts `
                -DiagnosticPath $DiagnosticPath `
                -WorkerCount $WorkerCount
            $pendingPids = (
                $pending |
                    ForEach-Object { $_.Id }
            ) -join ','
            $countText = @($counts) -join ','
            $outputText = (
                $outputs |
                    ForEach-Object {
                        'worker{0} stdoutChars={1} stderrChars={2} stderr={3}' -f `
                            $_.Index,
                            ([string] $_.Stdout).Length,
                            ([string] $_.Stderr).Length,
                            (([string] $_.Stderr) -replace '\s+', ' ').Trim()
                    }
            ) -join '; '
            Complete-DiagnosticConcurrencyFailure `
                -Reason 'ProbeSharedDeadlineExceeded' `
                -Message (
                    "诊断并发 probe 未在 ${TimeoutMilliseconds}ms 共享截止期内退出：pendingPid=$pendingPids 完成计数=$countText $outputText"
                ) `
                -TestRoot $TestRoot `
                -DiagnosticPath $DiagnosticPath `
                -ClientProcesses $writers `
                -PrimaryProcess $PrimaryProcess `
                -DeadlineUtc $deadline `
                -ProbeCompletionCounts @($counts) `
                -WorkerOutputs $outputs
        }

        $waitMs = [Math]::Min(100, $remainingMs)
        [void] $pending[0].WaitForExit($waitMs)
    }

    foreach ($process in $writers) {
        if ($null -eq $process) {
            continue
        }
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            $outputs = Read-DiagnosticConcurrencyWorkerOutputs `
                -TestRoot $TestRoot `
                -WorkerCount $WorkerCount `
                -Prefix $OutputPrefix
            $counts = Get-DiagnosticConcurrencyProbeCompletionCounts `
                -DiagnosticPath $DiagnosticPath `
                -WorkerCount $WorkerCount
            $countText = @($counts) -join ','
            Complete-DiagnosticConcurrencyFailure `
                -Reason 'ProbeNonZeroExit' `
                -Message (
                    "诊断并发 probe 退出码非零：PID=$($process.Id) expected=[0] actual=[$($process.ExitCode)] 完成计数=$countText"
                ) `
                -TestRoot $TestRoot `
                -DiagnosticPath $DiagnosticPath `
                -ClientProcesses $writers `
                -PrimaryProcess $PrimaryProcess `
                -DeadlineUtc $deadline `
                -ProbeCompletionCounts @($counts) `
                -WorkerOutputs $outputs
        }
        Assert-Equal 0 $process.ExitCode "诊断并发 probe 正常退出：PID=$($process.Id)"
    }
}

function Start-DiagnosticConcurrencyIsolationWorker {
    param(
        [Parameter(Mandatory)] [string] $PwshPath,
        [Parameter(Mandatory)] [string] $ProbePath,
        [Parameter(Mandatory)] [string] $AssemblyPath,
        [Parameter(Mandatory)] [string] $LogPath,
        [Parameter(Mandatory)] [string] $BarrierPath,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $OutputPrefix,
        [Parameter(Mandatory)] [int] $WriteCount
    )

    return Start-Process -FilePath $PwshPath -ArgumentList @(
        '-NoLogo',
        '-NoProfile',
        '-File',
        $ProbePath,
        '-AssemblyPath',
        $AssemblyPath,
        '-LogPath',
        $LogPath,
        '-BarrierPath',
        $BarrierPath,
        '-Worker',
        0,
        '-WriteCount',
        $WriteCount
    ) -WorkingDirectory $TestRoot -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $TestRoot "$OutputPrefix-0.stdout.txt") `
        -RedirectStandardError (Join-Path $TestRoot "$OutputPrefix-0.stderr.txt")
}

function Assert-DiagnosticConcurrencyProbeGateIsolationBehavior {
    param(
        [Parameter(Mandatory)] [string] $AssemblyPath,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $PwshPath
    )

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $probePath = Join-Path $TestRoot 'isolation-logger-probe.ps1'
    $probe = @'
param(
    [Parameter(Mandatory)] [string] $AssemblyPath,
    [Parameter(Mandatory)] [string] $LogPath,
    [Parameter(Mandatory)] [string] $BarrierPath,
    [Parameter(Mandatory)] [int] $Worker,
    [Parameter(Mandatory)] [int] $WriteCount
)
$assembly = [System.Reflection.Assembly]::LoadFrom($AssemblyPath)
$loggerType = $assembly.GetType('MinminCountdown.DiagnosticLogger', $true)
$logger = [Activator]::CreateInstance($loggerType, [object[]] @($LogPath))
$info = $loggerType.GetMethod('Info')
while (-not (Test-Path -LiteralPath $BarrierPath -PathType Leaf)) {
    Start-Sleep -Milliseconds 5
}
for ($index = 0; $index -lt $WriteCount; $index++) {
    [void] $info.Invoke($logger, [object[]] @("InstanceActivationListenerFailedWorker$Worker-$index"))
}
'@
    [System.IO.File]::WriteAllText($probePath, $probe, $utf8NoBom)

    $passLog = Join-Path $TestRoot 'isolation-pass.jsonl'
    $passBarrier = Join-Path $TestRoot 'isolation-pass.start'
    $passWorker = Start-DiagnosticConcurrencyIsolationWorker `
        -PwshPath $PwshPath `
        -ProbePath $probePath `
        -AssemblyPath $AssemblyPath `
        -LogPath $passLog `
        -BarrierPath $passBarrier `
        -TestRoot $TestRoot `
        -OutputPrefix 'isolation-pass' `
        -WriteCount 1
    try {
        Start-Sleep -Milliseconds 200
        [System.IO.File]::WriteAllText($passBarrier, 'start', $utf8NoBom)
        Wait-DiagnosticConcurrencyWriterProcesses `
            -Processes @($passWorker) `
            -TimeoutMilliseconds 5000 `
            -TestRoot $TestRoot `
            -DiagnosticPath $passLog `
            -WorkerCount 1 `
            -PrimaryProcess $null `
            -OutputPrefix 'isolation-pass'
        Assert-Equal 0 $passWorker.ExitCode '未占用互斥体时 isolation probe 通过'
    }
    finally {
        if ($null -ne $passWorker -and -not $passWorker.HasExited) {
            $passWorker.Kill($true)
            [void] $passWorker.WaitForExit(2000)
        }
        if ($null -ne $passWorker) {
            $passWorker.Dispose()
        }
    }

    $blockLog = Join-Path $TestRoot 'isolation-block.jsonl'
    $blockBarrier = Join-Path $TestRoot 'isolation-block.start'
    $mutexName = Get-IndependentTestDiagnosticMutexName -Path $blockLog
    $mutex = [System.Threading.Mutex]::new($false, $mutexName)
    $held = $mutex.WaitOne(1000)
    Assert-Equal $true $held '隔离夹具占用同名诊断互斥体'
    $blockWorker = $null
    try {
        $blockWorker = Start-DiagnosticConcurrencyIsolationWorker `
            -PwshPath $PwshPath `
            -ProbePath $probePath `
            -AssemblyPath $AssemblyPath `
            -LogPath $blockLog `
            -BarrierPath $blockBarrier `
            -TestRoot $TestRoot `
            -OutputPrefix 'isolation-logger' `
            -WriteCount 1
        Start-Sleep -Milliseconds 200
        [System.IO.File]::WriteAllText($blockBarrier, 'start', $utf8NoBom)
        $timedOut = $false
        $timeoutMessage = ''
        try {
            Wait-DiagnosticConcurrencyWriterProcesses `
                -Processes @($blockWorker) `
                -TimeoutMilliseconds 3000 `
                -TestRoot $TestRoot `
                -DiagnosticPath $blockLog `
                -WorkerCount 1 `
                -PrimaryProcess $null `
                -OutputPrefix 'isolation-logger'
        }
        catch {
            $timeoutMessage = [string] $_.Exception.Message
            if (-not $timeoutMessage.Contains('共享截止')) {
                throw
            }
            $timedOut = $true
        }
        Assert-Equal $true $timedOut '占用同名互斥体时 probe 共享截止门禁变红'
        Assert-Equal $true $timeoutMessage.Contains('完成计数') '超时消息包含完成计数'
        Assert-Equal $true (
            $timeoutMessage.Contains('stdoutChars') -or $timeoutMessage.Contains('stderrChars')
        ) '超时先读取 worker stdout/stderr'
    }
    finally {
        if ($null -ne $blockWorker -and -not $blockWorker.HasExited) {
            $blockWorker.Kill($true)
            [void] $blockWorker.WaitForExit(2000)
        }
        if ($null -ne $blockWorker) {
            $blockWorker.Dispose()
        }
        if ($held) {
            try { [void] $mutex.ReleaseMutex() } catch { }
        }
        $mutex.Dispose()
    }
}

function Get-ManagedTestRootPurgeRefusal {
    param(
        [Parameter(Mandatory)] [AllowEmptyString()] [string] $StdoutText
    )

    # safe-tree-delete 按 stdout JSON 的 refusalReason + 退出码报告拒绝；门禁拒绝（互斥体超时、维护标记）时 stderr 为空。
    if ([string]::IsNullOrWhiteSpace($StdoutText)) {
        return 'stdoutChars={0}' -f $StdoutText.Length
    }
    try {
        $refusal = $StdoutText | ConvertFrom-Json
        $reason = $refusal.PSObject.Properties['refusalReason']
        if ($null -ne $reason -and -not [string]::IsNullOrWhiteSpace([string] $reason.Value)) {
            return 'refusalReason={0}' -f ([string] $reason.Value).Trim()
        }
    }
    catch {
    }

    $excerpt = ($StdoutText -replace '\s+', ' ').Trim() `
        -replace '(?i)(token|password|passwd|secret|api[-_]?key|cookie|authorization)("?\s*[:=]\s*"?)(?:(?:bearer|basic)\s+)?[^\s",;&]+', '$1$2[redacted]' `
        -replace '://[^/\s@]+@', '://[redacted]@'
    if ($excerpt.Length -gt 200) {
        $excerpt = $excerpt.Substring(0, 200) + '...'
    }
    'stdoutChars={0} stdout={1}' -f $StdoutText.Length, $excerpt
}

function Remove-CountdownIsolatedCSharpTestTree {
    param(
        [Parameter(Mandatory)] [string] $Path,
        [Parameter(Mandatory)] [string] $AllowedRoot
    )

    $resolvedPath = [System.IO.Path]::GetFullPath($Path)
    $resolvedRoot = [System.IO.Path]::GetFullPath($AllowedRoot).TrimEnd('\') + '\'
    if (-not $resolvedPath.StartsWith($resolvedRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝清理隔离 C# 测试根目录之外的路径：$resolvedPath"
    }
    if (-not (Test-Path -LiteralPath $resolvedPath -PathType Container)) {
        return
    }

    foreach ($file in [System.IO.Directory]::EnumerateFiles($resolvedPath, '*', [System.IO.SearchOption]::AllDirectories)) {
        try { [System.IO.File]::SetAttributes($file, [System.IO.FileAttributes]::Normal) } catch { }
    }
    [System.IO.Directory]::Delete($resolvedPath, $true)
}

function Invoke-ManagedTestRootPurge {
    param(
        [Parameter(Mandatory)] [string] $SafeTreeDelete,
        [Parameter(Mandatory)] [string] $TestRoot,
        [Parameter(Mandatory)] [string] $CapabilityRoot,
        [Parameter(Mandatory)] [string] $FailedMessage,
        [Parameter(Mandatory)] [string] $IncompleteMessage,
        [int] $MaxAttempts = 3,
        [int] $RetryDelayMilliseconds = 300
    )

    $lastExitCode = $null
    $lastCompleted = $null
    $lastPurgedCount = $null
    $lastError = $null
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $purgeTempRoot = 'D:\Codex\.codex\tmp'
    if (-not (Test-Path -LiteralPath $purgeTempRoot -PathType Container)) {
        New-Item -ItemType Directory -Path $purgeTempRoot -Force | Out-Null
    }
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        $lastError = $null
        $process = $null
        $stdoutFile = Join-Path $purgeTempRoot (
            'countdown-test-purge-{0}.stdout.txt' -f [guid]::NewGuid().ToString('N'))
        $stderrFile = Join-Path $purgeTempRoot (
            'countdown-test-purge-{0}.stderr.txt' -f [guid]::NewGuid().ToString('N'))
        try {
            $processFilePath = $SafeTreeDelete
            $processArguments = @(
                '-Mode', 'BatchPurge',
                '-TargetPaths', $TestRoot,
                '-CapabilityRoot', $CapabilityRoot,
                '-ConfirmApply',
                '-ConfirmPurge',
                '-Json'
            )
            if ([System.String]::Equals(
                    [System.IO.Path]::GetExtension($SafeTreeDelete),
                    '.ps1',
                    [System.StringComparison]::OrdinalIgnoreCase
                )) {
                $processFilePath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
                $processArguments = @(
                    '-NoLogo', '-NoProfile', '-NonInteractive',
                    '-File', $SafeTreeDelete
                ) + $processArguments
            }
            $process = Start-Process -FilePath $processFilePath `
                -ArgumentList $processArguments `
                -WorkingDirectory $purgeTempRoot `
                -Wait -PassThru -NoNewWindow `
                -RedirectStandardOutput $stdoutFile `
                -RedirectStandardError $stderrFile
            $lastExitCode = [int] $process.ExitCode
            $cleanupJson = if (Test-Path -LiteralPath $stdoutFile -PathType Leaf) {
                [System.IO.File]::ReadAllText($stdoutFile, $utf8NoBom)
            }
            else {
                ''
            }
            $stderrText = if (Test-Path -LiteralPath $stderrFile -PathType Leaf) {
                [System.IO.File]::ReadAllText($stderrFile, $utf8NoBom)
            }
            else {
                ''
            }
            if (-not [string]::IsNullOrWhiteSpace($stderrText)) {
                $lastError = $stderrText.Trim()
            }
            if ($lastExitCode -ne 0) {
                $refusal = Get-ManagedTestRootPurgeRefusal -StdoutText $cleanupJson
                $lastError = if ($null -eq $lastError) { $refusal } else { "$refusal stderr=$lastError" }
            }
            if ($lastExitCode -eq 0) {
                $cleanup = $cleanupJson | ConvertFrom-Json
                $lastCompleted = [bool] $cleanup.completed
                $lastPurgedCount = [int] $cleanup.purgedCount
                if ($lastCompleted -and $lastPurgedCount -eq 1) {
                    return
                }
            }
        }
        catch {
            $lastError = [string] $_.Exception.Message
            if ($null -eq $lastExitCode -and $null -ne $process) {
                try {
                    $lastExitCode = [int] $process.ExitCode
                }
                catch {
                }
            }
        }
        finally {
            Remove-Item -LiteralPath $stdoutFile, $stderrFile -Force -ErrorAction SilentlyContinue
        }

        if ($attempt -lt $MaxAttempts) {
            # 调用点都在 finally 中，此时 stdout 已写出单一 JSON 报告；重试提示只走 stderr（Write-Warning 在重定向的 -File 运行下会落到 stdout）。
            [Console]::Error.WriteLine((
                "WARNING: 受管测试目录清理将重试（第 {0}/{1} 次未成功）：root={2} exit={3} completed={4} purgedCount={5} {6}" -f `
                    $attempt,
                    $MaxAttempts,
                    $TestRoot,
                    $lastExitCode,
                    $lastCompleted,
                    $lastPurgedCount,
                    $lastError))
            Start-Sleep -Milliseconds $RetryDelayMilliseconds
        }
    }

    if ($lastExitCode -ne 0) {
        if (-not [string]::IsNullOrWhiteSpace($lastError)) {
            throw "${FailedMessage}：${TestRoot}。$lastError"
        }
        throw "${FailedMessage}：${TestRoot}"
    }
    if (-not [string]::IsNullOrWhiteSpace($lastError)) {
        throw "${IncompleteMessage}：${TestRoot}。$lastError"
    }
    throw "${IncompleteMessage}：${TestRoot}"
}

function Invoke-InstanceActivationProcessTests {
    $dotnet = 'D:\Codex\tools\dotnet\10.0\dotnet.exe'
    $sourceApplication = Join-Path $PSScriptRoot 'src\MinminCountdown\bin\Release\net10.0-windows\MinminCountdown.dll'
    $sourceValidationRunner = Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\bin\Release\net10.0-windows\win-x64\MinminCountdown.WindowVerification.dll'
    $testTempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    $testGroupRoot = Join-Path $testTempRoot 'clock-countdown-instance-activation-tests'
    $testRoot = [System.IO.Path]::GetFullPath(
        (Join-Path $testGroupRoot ("run-" + [guid]::NewGuid().ToString('N')))
    )
    $primaryProcess = $null
    $secondaryProcess = $null
    $firstSecondaryProcess = $null
    $stalledPipe = $null
    $originalError = $null
    $parallelProcesses = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()

    if ($InstanceActivationClientMode -ne 'Normal' -and
        $InstanceActivationListenerBehavior -ne 'Normal') {
        throw '客户端抑制与监听器故障场景必须分别运行。'
    }

    if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) {
        throw "未找到受管 .NET 运行时：$dotnet"
    }
    if (-not (Test-Path -LiteralPath $sourceApplication -PathType Leaf)) {
        throw "未找到源码构建应用：$sourceApplication。请先构建 MinminCountdown.csproj。"
    }

    try {
        # #275：源码构建输出不在 app\ 下，应用根取各次启动显式给的工作目录 $testRoot；
        # 测试根不再需要 adapter 作根标记，图标随程序目录（构建输出）读取。
        New-Item -ItemType Directory -Path $testRoot | Out-Null

        $settingsPath = Join-Path $testRoot 'settings.json'
        $diagnosticPath = Join-Path $testRoot 'logs\application.jsonl'
        $runtimeStatusPath = Join-Path $testRoot 'runtime-status.json'
        $primaryOutputPath = Join-Path $testRoot 'primary.stdout.txt'
        $primaryErrorPath = Join-Path $testRoot 'primary.stderr.txt'
        $secondaryOutputPath = Join-Path $testRoot 'secondary.stdout.txt'
        $secondaryErrorPath = Join-Path $testRoot 'secondary.stderr.txt'
        $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
        $settingsJson = @'
{
  "schemaVersion": 11,
  "timeZoneId": "China Standard Time",
  "displayPrecision": "Minute",
  "monthlySalary": 0,
  "workStart": "09:00",
  "workEnd": "18:00",
  "themePreference": "Day",
  "tags": [],
  "countdowns": [],
  "notes": [],
  "reminderStates": {},
  "countdownOrderMode": "ByDeadline",
  "customCountdownOrderIds": []
}
'@
        [System.IO.File]::WriteAllText($settingsPath, $settingsJson, $utf8NoBom)
        $settingsHashBefore = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash

        $primaryArguments = @(
            $sourceApplication,
            '--exit-after-ready-for-test',
            '--instance-activation-test-state',
            $InstanceActivationTestState,
            '--settings-file',
            $settingsPath,
            '--diagnostic-log-path',
            $diagnosticPath
        )
        if ($InstanceActivationClientMode -eq 'Normal' -and $InstanceActivationListenerBehavior -eq 'Normal') {
            $primaryArguments += @('--exit-after-ready-seconds', '5')
        }
        if ($InstanceActivationListenerBehavior -ne 'Normal') {
            $primaryArguments += @(
                '--instance-activation-listener-behavior',
                $InstanceActivationListenerBehavior
            )
        }
        $primaryProcess = Start-Process -FilePath $dotnet -ArgumentList $primaryArguments `
            -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $primaryOutputPath -RedirectStandardError $primaryErrorPath

        $readyDeadline = [DateTimeOffset]::UtcNow.AddSeconds(15)
        while (
            -not (Test-Path -LiteralPath $runtimeStatusPath -PathType Leaf) -and
            -not $primaryProcess.HasExited -and
            [DateTimeOffset]::UtcNow -lt $readyDeadline
        ) {
            Start-Sleep -Milliseconds 50
        }
        if (-not (Test-Path -LiteralPath $runtimeStatusPath -PathType Leaf)) {
            $primaryError = if (Test-Path -LiteralPath $primaryErrorPath -PathType Leaf) {
                Get-Content -LiteralPath $primaryErrorPath -Raw
            }
            else { '' }
            throw "首个源码应用未进入窗口就绪状态：$primaryError"
        }

        $runtimeStatus = Get-Content -LiteralPath $runtimeStatusPath -Raw -Encoding UTF8 | ConvertFrom-Json
        Assert-Equal $primaryProcess.Id ([int] $runtimeStatus.processId) '激活测试回执绑定首个源码应用进程'
        Assert-Equal $false $primaryProcess.HasExited '第二次启动前主实例仍存活'

        if ($InstanceActivationClientMode -in @('StalledRecovery', 'DisposeRace')) {
            $pipeName = Get-InstanceActivationPipeName -ApplicationRoot $testRoot -SettingsPath $settingsPath
            $stalledPipe = [System.IO.Pipes.NamedPipeClientStream]::new(
                '.',
                $pipeName,
                [System.IO.Pipes.PipeDirection]::InOut,
                [System.IO.Pipes.PipeOptions]::Asynchronous
            )
            $stalledPipe.Connect(2000)
            Assert-Equal $true $stalledPipe.IsConnected '停滞客户端已建立真实命名管道连接'
        }

        $secondaryArguments = @(
            $sourceApplication,
            '--settings-file',
            $settingsPath,
            '--diagnostic-log-path',
            $diagnosticPath
        )
        if ($InstanceActivationClientMode -eq 'ValidateExercise') {
            if (-not (Test-Path -LiteralPath $sourceValidationRunner -PathType Leaf)) {
                throw "未找到源码构建窗口验证程序：$sourceValidationRunner。请先构建 WindowVerification.csproj。"
            }
            $secondaryArguments = @(
                $sourceValidationRunner,
                '--validate-only',
                '--exercise-fatal-diagnostic',
                '--settings-file',
                $settingsPath,
                '--diagnostic-log-path',
                $diagnosticPath
            )
        }

        if ($InstanceActivationClientMode -eq 'DiagnosticConcurrency') {
            Assert-DiagnosticConcurrencyProbeGateIsolationBehavior `
                -AssemblyPath $sourceApplication `
                -TestRoot $testRoot `
                -PwshPath 'D:\Codex\tools\PowerShell\7.6.4\pwsh.exe'
            $padding = [ordered]@{
                schemaVersion = 1
                event = 'Padding'
                padding = 'x' * 1048400
            } | ConvertTo-Json -Compress
            [System.IO.File]::WriteAllText(
                $diagnosticPath,
                $padding + [Environment]::NewLine,
                $utf8NoBom)
            $clientCount = 8
            for ($index = 0; $index -lt $clientCount; $index++) {
                $client = Start-Process -FilePath $dotnet -ArgumentList $secondaryArguments `
                    -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                    -RedirectStandardOutput (Join-Path $testRoot "parallel-$index.stdout.txt") `
                    -RedirectStandardError (Join-Path $testRoot "parallel-$index.stderr.txt")
                $parallelProcesses.Add($client)
            }
            $activationClients = @($parallelProcesses)
            # 主实例 --exit-after-ready-for-test 约 30s 后关停；25s 共享截止避免慢客户端抢互斥体。
            $clientWaitDeadline = [DateTimeOffset]::UtcNow.AddSeconds(25)
            while ($true) {
                if ($primaryProcess.HasExited) {
                    Complete-DiagnosticConcurrencyFailure `
                        -Reason 'PrimaryExited' `
                        -Message ('并发激活等待期间主实例已退出，停止等待以免客户端抢占互斥体：primaryPid={0}' -f $primaryProcess.Id) `
                        -TestRoot $testRoot `
                        -DiagnosticPath $diagnosticPath `
                        -ClientProcesses $activationClients `
                        -PrimaryProcess $primaryProcess `
                        -DeadlineUtc $clientWaitDeadline
                }

                $pendingClients = @(
                    $activationClients |
                        Where-Object { -not $_.HasExited }
                )
                if ($pendingClients.Count -eq 0) {
                    break
                }

                $remainingMs = [int][Math]::Floor(
                    ($clientWaitDeadline - [DateTimeOffset]::UtcNow).TotalMilliseconds)
                if ($remainingMs -le 0) {
                    $pendingPids = (
                        $pendingClients |
                            ForEach-Object { $_.Id }
                    ) -join ','
                    Complete-DiagnosticConcurrencyFailure `
                        -Reason 'SharedDeadlineExceeded' `
                        -Message "并发激活客户端未在 25s 共享绝对截止期内退出：PID=$pendingPids" `
                        -TestRoot $testRoot `
                        -DiagnosticPath $diagnosticPath `
                        -ClientProcesses $activationClients `
                        -PrimaryProcess $primaryProcess `
                        -DeadlineUtc $clientWaitDeadline
                }

                $waitMs = [Math]::Min(100, $remainingMs)
                [void] $pendingClients[0].WaitForExit($waitMs)
            }
            foreach ($client in $activationClients) {
                $client.WaitForExit()
                if ($client.ExitCode -ne 0) {
                    Complete-DiagnosticConcurrencyFailure `
                        -Reason 'ClientNonZeroExit' `
                        -Message "并发激活客户端收到匹配 ACK：PID=$($client.Id) 失败：expected=[0] actual=[$($client.ExitCode)]" `
                        -TestRoot $testRoot `
                        -DiagnosticPath $diagnosticPath `
                        -ClientProcesses $activationClients `
                        -PrimaryProcess $primaryProcess `
                        -DeadlineUtc $clientWaitDeadline
                }
                Assert-Equal 0 $client.ExitCode "并发激活客户端收到匹配 ACK：PID=$($client.Id)"
            }

            $allDiagnosticEntries = [System.Collections.Generic.List[object]]::new()
            foreach ($path in @($diagnosticPath, "$diagnosticPath.1", "$diagnosticPath.2", "$diagnosticPath.3")) {
                if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                    continue
                }
                foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
                    $allDiagnosticEntries.Add(($line | ConvertFrom-Json))
                }
            }
            $parallelIds = @($parallelProcesses | ForEach-Object Id)
            Assert-Equal $true (Test-Path -LiteralPath "$diagnosticPath.1" -PathType Leaf) `
                '跨进程并发写入触发并保留 rollover'
            Assert-Equal $clientCount @(
                $allDiagnosticEntries |
                    Where-Object {
                        $_.event -eq 'InstanceActivationSucceeded' -and
                        $_.processId -in $parallelIds
                    }
            ).Count '并发客户端激活结果无静默丢失'
            Assert-Equal $clientCount @(
                $allDiagnosticEntries |
                    Where-Object {
                        $_.event -eq 'InstanceActivationHandled' -and
                        $_.processId -eq $primaryProcess.Id
                    }
            ).Count '主实例并发激活处理诊断无静默丢失'

            [System.IO.File]::WriteAllText(
                $diagnosticPath,
                $padding + [Environment]::NewLine,
                $utf8NoBom)
            $loggerProbePath = Join-Path $testRoot 'diagnostic-concurrency-probe.ps1'
            $loggerBarrierPath = Join-Path $testRoot 'diagnostic-concurrency.start'
            $loggerProbe = @'
param(
    [Parameter(Mandatory)] [string] $AssemblyPath,
    [Parameter(Mandatory)] [string] $LogPath,
    [Parameter(Mandatory)] [string] $BarrierPath,
    [Parameter(Mandatory)] [int] $Worker,
    [Parameter(Mandatory)] [int] $WriteCount
)
$assembly = [System.Reflection.Assembly]::LoadFrom($AssemblyPath)
$loggerType = $assembly.GetType('MinminCountdown.DiagnosticLogger', $true)
$logger = [Activator]::CreateInstance($loggerType, [object[]] @($LogPath))
$info = $loggerType.GetMethod('Info')
while (-not (Test-Path -LiteralPath $BarrierPath -PathType Leaf)) {
    Start-Sleep -Milliseconds 5
}
for ($index = 0; $index -lt $WriteCount; $index++) {
    [void] $info.Invoke($logger, [object[]] @("InstanceActivationListenerFailedWorker$Worker-$index"))
}
'@
            [System.IO.File]::WriteAllText($loggerProbePath, $loggerProbe, $utf8NoBom)
            $loggerWorkerCount = 8
            $writesPerWorker = 100
            for ($worker = 0; $worker -lt $loggerWorkerCount; $worker++) {
                $probeLogPath = if ($worker % 2 -eq 0) {
                    $diagnosticPath
                }
                else {
                    Join-Path $testRoot 'logs\..\logs\application.jsonl'
                }
                $probe = Start-Process -FilePath 'D:\Codex\tools\PowerShell\7.6.4\pwsh.exe' -ArgumentList @(
                    '-NoLogo',
                    '-NoProfile',
                    '-File',
                    $loggerProbePath,
                    '-AssemblyPath',
                    $sourceApplication,
                    '-LogPath',
                    $probeLogPath,
                    '-BarrierPath',
                    $loggerBarrierPath,
                    '-Worker',
                    $worker,
                    '-WriteCount',
                    $writesPerWorker
                ) -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                    -RedirectStandardOutput (Join-Path $testRoot "logger-$worker.stdout.txt") `
                    -RedirectStandardError (Join-Path $testRoot "logger-$worker.stderr.txt")
                $parallelProcesses.Add($probe)
            }
            Start-Sleep -Milliseconds 300
            [System.IO.File]::WriteAllText($loggerBarrierPath, 'start', $utf8NoBom)
            Wait-DiagnosticConcurrencyWriterProcesses `
                -Processes @($parallelProcesses | Select-Object -Last $loggerWorkerCount) `
                -TimeoutMilliseconds $script:DiagnosticConcurrencyProbeDeadlineMilliseconds `
                -TestRoot $testRoot `
                -DiagnosticPath $diagnosticPath `
                -WorkerCount $loggerWorkerCount `
                -PrimaryProcess $primaryProcess `
                -OutputPrefix 'logger'
            $probeEntries = [System.Collections.Generic.List[object]]::new()
            foreach ($path in @($diagnosticPath, "$diagnosticPath.1", "$diagnosticPath.2", "$diagnosticPath.3")) {
                if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                    continue
                }
                foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
                    $probeEntries.Add(($line | ConvertFrom-Json))
                }
            }
            Assert-Equal ($loggerWorkerCount * $writesPerWorker) @(
                $probeEntries |
                    Where-Object { $_.event -like 'InstanceActivationListenerFailedWorker*' }
            ).Count '规范化同路径的跨进程 rotate+append 无静默丢失'
            Assert-Equal $settingsHashBefore (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash `
                '诊断并发与 rollover 不写设置'
            [pscustomobject]@{
                Passed = $script:assertions
                Failed = 0
                InstanceActivationOnly = $true
                ProcessScenarios = 1
            } | ConvertTo-Json
            return
        }

        if ($InstanceActivationClientMode -eq 'DisposeRace') {
            $floatingWindows = @(Get-VisibleProcessWindows -ProcessId $primaryProcess.Id |
                Where-Object Title -eq '敏敏子悬浮窗')
            Assert-Equal 1 $floatingWindows.Count 'Dispose 竞态前存在唯一真实悬浮窗'
            Assert-Equal $true ([MinminCountdownActivationWindowProbe]::PostMessage(
                [IntPtr]::new([long] $floatingWindows[0].Handle),
                0x0010,
                [IntPtr]::Zero,
                [IntPtr]::Zero)) '向真实悬浮窗发送 WM_CLOSE'
            if (-not $primaryProcess.WaitForExit(5000)) {
                throw '停滞连接存在时主实例 Dispose 未有界收口。'
            }
            $primaryProcess.WaitForExit()
            Assert-Equal 0 $primaryProcess.ExitCode '停滞连接存在时主实例正常退出'
            $stalledPipe.Dispose()
            $stalledPipe = $null
            $primaryProcess.Dispose()
            $primaryProcess = $null
            [System.IO.File]::Delete($runtimeStatusPath)
            $primaryProcess = Start-Process -FilePath $dotnet -ArgumentList $primaryArguments `
                -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput $primaryOutputPath -RedirectStandardError $primaryErrorPath
            $restartDeadline = [DateTimeOffset]::UtcNow.AddSeconds(15)
            while (-not (Test-Path -LiteralPath $runtimeStatusPath -PathType Leaf) -and
                -not $primaryProcess.HasExited -and
                [DateTimeOffset]::UtcNow -lt $restartDeadline) {
                Start-Sleep -Milliseconds 50
            }
            Assert-Equal $true (Test-Path -LiteralPath $runtimeStatusPath -PathType Leaf) `
                'Dispose 后同 scope 可重新取得租约并进入 window-ready'
            Assert-Equal $false $primaryProcess.HasExited 'Dispose 后新主实例保持存活'
            Assert-Equal $settingsHashBefore (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash `
                'Dispose 竞态与同 scope 重启不写设置'
            [pscustomobject]@{
                Passed = $script:assertions
                Failed = 0
                InstanceActivationOnly = $true
                ProcessScenarios = 1
            } | ConvertTo-Json
            return
        }

        if ($InstanceActivationClientMode -eq 'Scope') {
            $settingsPathB = Join-Path $testRoot 'settings-b.json'
            $diagnosticPathB = Join-Path $testRoot 'logs\application-b.jsonl'
            [System.IO.File]::WriteAllText($settingsPathB, $settingsJson, $utf8NoBom)
            $settingsHashBeforeB = (Get-FileHash -LiteralPath $settingsPathB -Algorithm SHA256).Hash
            $scopeBPrimary = Start-Process -FilePath $dotnet -ArgumentList @(
                $sourceApplication,
                '--exit-after-ready-for-test',
                '--instance-activation-test-state',
                'FloatingVisible',
                '--settings-file',
                $settingsPathB,
                '--diagnostic-log-path',
                $diagnosticPathB
            ) -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput (Join-Path $testRoot 'scope-b-primary.stdout.txt') `
                -RedirectStandardError (Join-Path $testRoot 'scope-b-primary.stderr.txt')
            $parallelProcesses.Add($scopeBPrimary)
            $scopeReadyDeadline = [DateTimeOffset]::UtcNow.AddSeconds(15)
            do {
                $scopeBReady = (Read-SharedTestEvidenceText -Path $diagnosticPathB).Contains(
                    'WindowReady',
                    [StringComparison]::Ordinal)
                if ($scopeBReady) { break }
                Start-Sleep -Milliseconds 50
            } while (-not $scopeBPrimary.HasExited -and [DateTimeOffset]::UtcNow -lt $scopeReadyDeadline)
            Assert-Equal $true $scopeBReady '不同设置路径的第二个主实例进入 window-ready'
            Assert-Equal $false $primaryProcess.HasExited 'scope A 主实例保持存活'
            Assert-Equal $false $scopeBPrimary.HasExited 'scope B 主实例保持存活'

            $scopeClients = @(
                @{ Settings = $settingsPath; Diagnostic = $diagnosticPath; ServerPid = $primaryProcess.Id; Name = 'a' },
                @{ Settings = $settingsPathB; Diagnostic = $diagnosticPathB; ServerPid = $scopeBPrimary.Id; Name = 'b' }
            )
            foreach ($scopeClient in $scopeClients) {
                $client = Start-Process -FilePath $dotnet -ArgumentList @(
                    $sourceApplication,
                    '--settings-file',
                    $scopeClient.Settings,
                    '--diagnostic-log-path',
                    $scopeClient.Diagnostic
                ) -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                    -RedirectStandardOutput (Join-Path $testRoot "scope-$($scopeClient.Name)-client.stdout.txt") `
                    -RedirectStandardError (Join-Path $testRoot "scope-$($scopeClient.Name)-client.stderr.txt")
                $parallelProcesses.Add($client)
                if (-not $client.WaitForExit(7000)) {
                    throw "scope $($scopeClient.Name) 客户端未有界退出。"
                }
                $client.WaitForExit()
                Assert-Equal 0 $client.ExitCode "scope $($scopeClient.Name) 客户端收到 ACK"
                $clientEntry = Get-Content -LiteralPath $scopeClient.Diagnostic -Encoding UTF8 |
                    ForEach-Object { $_ | ConvertFrom-Json } |
                    Where-Object {
                        $_.event -eq 'InstanceActivationSucceeded' -and
                        $_.processId -eq $client.Id
                    }
                Assert-Equal 1 @($clientEntry).Count "scope $($scopeClient.Name) 客户端只记录一次成功"
                Assert-Equal ([int] $scopeClient.ServerPid) ([int] $clientEntry.activationServerProcessId `
                    ) "scope $($scopeClient.Name) ACK 绑定自己的 server PID"
            }
            Assert-Equal $settingsHashBefore (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash `
                'scope A 激活不写设置'
            Assert-Equal $settingsHashBeforeB (Get-FileHash -LiteralPath $settingsPathB -Algorithm SHA256).Hash `
                'scope B 激活不写设置'
            [pscustomobject]@{
                Passed = $script:assertions
                Failed = 0
                InstanceActivationOnly = $true
                ProcessScenarios = 2
            } | ConvertTo-Json
            return
        }

        if ($InstanceActivationListenerBehavior -eq 'CallbackFailureOnce') {
            $firstSecondaryOutputPath = Join-Path $testRoot 'secondary-first.stdout.txt'
            $firstSecondaryErrorPath = Join-Path $testRoot 'secondary-first.stderr.txt'
            $firstSecondaryProcess = Start-Process -FilePath $dotnet -ArgumentList $secondaryArguments `
                -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput $firstSecondaryOutputPath -RedirectStandardError $firstSecondaryErrorPath
            Close-InstanceActivationFailurePrompt -Process $firstSecondaryProcess -DiagnosticLogPath $diagnosticPath
            if (-not $firstSecondaryProcess.WaitForExit(7000)) {
                throw '回调故障场景的首次第二实例未在有界期限内退出。'
            }
            $firstSecondaryProcess.WaitForExit()
            Assert-Equal 1 $firstSecondaryProcess.ExitCode '首次回调故障不能冒充激活成功'
        }

        $secondaryProcess = Start-Process -FilePath $dotnet -ArgumentList $secondaryArguments `
            -WorkingDirectory $testRoot -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $secondaryOutputPath -RedirectStandardError $secondaryErrorPath
        $expectedSecondaryExitCode = if (
            $InstanceActivationListenerBehavior -in @('Normal', 'CallbackFailureOnce') -and
            $InstanceActivationClientMode -in @('Normal', 'StalledRecovery')
        ) { 0 } else { 1 }
        if ($expectedSecondaryExitCode -eq 1 -and
            $InstanceActivationClientMode -in @('Normal', 'StalledRecovery')) {
            Close-InstanceActivationFailurePrompt -Process $secondaryProcess -DiagnosticLogPath $diagnosticPath
        }
        if (-not $secondaryProcess.WaitForExit(7000)) {
            throw '真实第二个普通实例未在有界激活期限内退出。'
        }
        $secondaryProcess.WaitForExit()
        Assert-Equal $expectedSecondaryExitCode $secondaryProcess.ExitCode '第二实例只在匹配激活 ACK 后成功退出'
        $primaryProcess.Refresh()
        Assert-Equal $false $primaryProcess.HasExited '第二实例请求结束后主实例仍存活'

        $diagnosticEntries = @(
            Get-Content -LiteralPath $diagnosticPath -Encoding UTF8 |
                ForEach-Object { $_ | ConvertFrom-Json }
        )
        $expectedClientEvent = if ($InstanceActivationClientMode -eq 'ValidateExercise') {
            'FatalUnhandledException'
        }
        else {
            switch ($InstanceActivationListenerBehavior) {
                'Timeout' { 'InstanceActivationTimedOut' }
                'ProtocolMismatch' { 'InstanceActivationProtocolMismatch' }
                'Disconnect' { 'InstanceActivationListenerFailed' }
                'CallbackFailureOnce' { 'InstanceActivationSucceeded' }
                default { 'InstanceActivationSucceeded' }
            }
        }
        $activationClientResult = @(
            $diagnosticEntries |
                Where-Object { $_.event -eq $expectedClientEvent }
        )
        $activationHandled = @(
            $diagnosticEntries |
                Where-Object { $_.event -eq 'InstanceActivationHandled' }
        )
        $activationRequestsReceived = @(
            $diagnosticEntries |
                Where-Object { $_.event -eq 'InstanceActivationRequestReceived' }
        )
        Assert-Equal 1 $activationClientResult.Count '第二实例记录一次明确激活结果'
        Assert-Equal 0 @(
            $diagnosticEntries |
                Where-Object {
                    $_.event -eq 'InstanceActivationSucceeded' -and
                    $expectedClientEvent -ne 'InstanceActivationSucceeded'
                }
        ).Count '超时或协议/监听失败不冒充激活成功'
        $expectedRequestCount = if ($InstanceActivationListenerBehavior -eq 'CallbackFailureOnce') {
            2
        }
        elseif ($InstanceActivationClientMode -in @('Normal', 'StalledRecovery')) {
            1
        }
        else { 0 }
        Assert-Equal $expectedRequestCount $activationRequestsReceived.Count '第二个普通实例只发送一次请求，非交互模式零请求'
        $allowedActivationDiagnosticFields = @(
            'schemaVersion',
            'timestampUtc',
            'level',
            'event',
            'processId',
            'sessionId',
            'runtimeVersion',
            'activationScopeId',
            'activationRequestId',
            'activationServerProcessId',
            'activationForegroundPermissionGranted',
            'activationResult',
            'activationStateBefore',
            'activationStateAfter',
            'interactiveFloatingWindowCount',
            'activationForegroundWindowHandle',
            'activationFloatingWindowIsActive',
            'mainWindowVisibleBefore',
            'mainWindowVisibleAfter',
            'managerStatePreserved'
        )
        $unexpectedActivationDiagnosticFields = @(
            $diagnosticEntries |
                Where-Object { $_.event -like 'InstanceActivation*' } |
                ForEach-Object { $_.PSObject.Properties.Name } |
                Where-Object { $_ -notin $allowedActivationDiagnosticFields }
        )
        Assert-Equal 0 $unexpectedActivationDiagnosticFields.Count '激活诊断只含结果与非内容身份/窗口状态'
        if ($InstanceActivationListenerBehavior -in @('Normal', 'CallbackFailureOnce') -and
            $InstanceActivationClientMode -in @('Normal', 'StalledRecovery')) {
            Assert-Equal 1 $activationHandled.Count '主实例处理一次激活请求'
            Assert-Equal (
                [string] $activationClientResult[0].activationScopeId
            ) (
                [string] $activationHandled[0].activationScopeId
            ) '激活 ACK 绑定同一非内容 scope identity'
            Assert-Equal (
                [string] $activationClientResult[0].activationRequestId
            ) (
                [string] $activationHandled[0].activationRequestId
            ) '激活 ACK 绑定同一 request identity'
            Assert-Equal $primaryProcess.Id ([int] $activationClientResult[0].activationServerProcessId `
                ) '前台授权只绑定命名管道真实 server PID'
            $expectedStateBefore = switch ($InstanceActivationTestState) {
                'Tray' { 'Tray' }
                'Hidden' { 'Hidden' }
                'Minimized' { 'Minimized' }
                default { 'VisibleNormal' }
            }
            Assert-Equal $expectedStateBefore ([string] $activationHandled[0].activationStateBefore) '悬浮窗激活前状态'
            Assert-Equal 'VisibleNormal' ([string] $activationHandled[0].activationStateAfter) '激活后悬浮窗恢复为可见正常状态'
            Assert-Equal (
                $InstanceActivationTestState -eq 'MainVisible'
            ) (
                [bool] $activationHandled[0].mainWindowVisibleBefore
            ) '激活前管理窗口可见状态保持测试输入'
            Assert-Equal (
                [bool] $activationHandled[0].mainWindowVisibleBefore
            ) (
                [bool] $activationHandled[0].mainWindowVisibleAfter
            ) '激活不显示或隐藏管理窗口'
            Assert-Equal 1 ([int] $activationHandled[0].interactiveFloatingWindowCount) '第二次普通启动后仍只有一个交互悬浮窗'
            Assert-Equal $true ([bool] $activationHandled[0].managerStatePreserved `
                ) '激活保持工作区、筛选与编辑草稿状态'
            $visibleWindows = @(Get-VisibleProcessWindows -ProcessId $primaryProcess.Id)
            $floatingWindows = @($visibleWindows | Where-Object Title -eq '敏敏子悬浮窗')
            $activationThreadDesktop = Get-SuiteThreadDesktopName
            $activationInputDesktop = [MinminCountdownActivationWindowProbe]::GetInputDesktopName()
            if ($floatingWindows.Count -eq 0) {
                Assert-Equal $true (Test-ActivationWindowEvidence -ForegroundMatches $false `
                    -FloatingIsActive ([bool] $activationHandled[0].activationFloatingWindowIsActive) `
                    -ThreadDesktop $activationThreadDesktop -InputDesktop $activationInputDesktop `
                ) '不可枚举时仍要求已确认的隔离非输入桌面与真实 WPF 激活证据'
            }
            else {
                Assert-Equal 1 $floatingWindows.Count 'Win32 枚举确认主进程只有一个可见悬浮窗'
                $foregroundMatchesFloating = [long] $floatingWindows[0].Handle -eq
                    [long] $activationHandled[0].activationForegroundWindowHandle
                $activationWindowEvidenceMatches = Test-ActivationWindowEvidence `
                    -ForegroundMatches $foregroundMatchesFloating `
                    -FloatingIsActive ([bool] $activationHandled[0].activationFloatingWindowIsActive) `
                    -ThreadDesktop $activationThreadDesktop -InputDesktop $activationInputDesktop
                [Console]::Error.WriteLine(('ACTIVATION_DESKTOP_EVIDENCE: thread={0}; input={1}; foregroundMatches={2}; floatingIsActive={3}' -f `
                    $activationThreadDesktop, $activationInputDesktop, $foregroundMatchesFloating,
                    $activationHandled[0].activationFloatingWindowIsActive))
                if (-not $activationWindowEvidenceMatches) {
                    # Preserve only the already-validated non-content activation fields before fixture purge.
                    $activationFailureEvidence = [ordered]@{
                        clientMode = $InstanceActivationClientMode
                        testState = $InstanceActivationTestState
                        floatingHandle = [long] $floatingWindows[0].Handle
                        primary = $activationHandled[0] | Select-Object -Property $allowedActivationDiagnosticFields
                        client = $activationClientResult[0] | Select-Object -Property $allowedActivationDiagnosticFields
                    }
                    [Console]::Error.WriteLine(('INSTANCE_ACTIVATION_FAILURE_EVIDENCE=' +
                            ($activationFailureEvidence | ConvertTo-Json -Depth 4 -Compress)))
                }
                Assert-Equal $true $activationWindowEvidenceMatches (
                    "匹配 ACK 由真实前台 HWND 或 WPF IsActive 证明（foregroundMatches={0}, floatingIsActive={1}, permissionGranted={2}, observedForeground={3}, floatingHandle={4}）" -f `
                        $foregroundMatchesFloating, $activationHandled[0].activationFloatingWindowIsActive,
                        $activationClientResult[0].activationForegroundPermissionGranted,
                        $activationHandled[0].activationForegroundWindowHandle, $floatingWindows[0].Handle)
                Assert-Equal $floatingWindows.Count ([int] $activationHandled[0].interactiveFloatingWindowCount `
                    ) 'WPF FloatingWindow 计数与外部可见窗口枚举一致'
            }
            if ($InstanceActivationListenerBehavior -eq 'CallbackFailureOnce') {
                Assert-Equal 1 @(
                    $diagnosticEntries |
                        Where-Object {
                            $_.event -eq 'InstanceActivationListenerFailed' -and
                            $_.processId -eq $primaryProcess.Id
                        }
                ).Count '主实例记录首次回调故障且 listener 继续服务'
            }
            if ($InstanceActivationClientMode -eq 'StalledRecovery') {
                Assert-Equal 1 @(
                    $diagnosticEntries |
                        Where-Object {
                            $_.event -eq 'InstanceActivationListenerFailed' -and
                            $_.processId -eq $primaryProcess.Id
                        }
                ).Count '主实例记录停滞连接超时且 listener 继续服务'
            }
        }
        elseif ($InstanceActivationClientMode -eq 'ValidateExercise') {
            Assert-Equal 0 $activationHandled.Count 'validate-only exercise 探针不发送激活请求'
            Assert-Equal 0 @(
                $diagnosticEntries |
                    Where-Object { $_.event -like 'InstanceActivation*' }
            ).Count 'validate-only exercise 探针不记录交互激活结果'
        }
        Assert-Equal $settingsHashBefore (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash '激活不写设置'

        [pscustomobject]@{
            Passed = $script:assertions
            Failed = 0
            InstanceActivationOnly = $true
            ProcessScenarios = 1
        } | ConvertTo-Json
    }
    catch {
        # 记下主失败，finally 里的清理失败据此只告警。
        $originalError = $_
        throw
    }
    finally {
        if ($null -ne $stalledPipe) {
            $stalledPipe.Dispose()
        }
        foreach ($process in @($secondaryProcess, $firstSecondaryProcess) + @($parallelProcesses) + @($primaryProcess)) {
            if ($null -eq $process) {
                continue
            }
            try {
                if (-not $process.HasExited) {
                    $process.Kill($true)
                    [void] $process.WaitForExit(5000)
                }
            }
            finally {
                $process.Dispose()
            }
        }

        if (Test-Path -LiteralPath $testRoot -PathType Container) {
            try {
                Remove-CountdownIsolatedCSharpTestTree -Path $testRoot -AllowedRoot $testGroupRoot
            }
            catch {
                if ($null -eq $originalError) {
                    throw
                }
                [Console]::Error.WriteLine("WARNING: 测试已失败，清理失败不覆盖原始错误：$($_.Exception.Message)")
            }
        }
    }
}

function Read-CountdownRuntimeReceipt {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $null
    }

    try {
        return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

function Copy-CountdownApplicationPayload {
    param(
        [Parameter(Mandatory)] [string] $SourceHost,
        [Parameter(Mandatory)] [string] $DestinationHost
    )

    $sourceApp = [System.IO.Path]::GetFullPath((Split-Path -Parent $SourceHost))
    $destinationApp = [System.IO.Path]::GetFullPath((Split-Path -Parent $DestinationHost))
    if (-not (Test-Path -LiteralPath $sourceApp -PathType Container)) {
        throw "未找到发布宿主目录：$sourceApp"
    }

    Remove-CountdownApplicationPayload -DestinationHost $DestinationHost
    $parent = Split-Path -Parent $destinationApp
    if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    New-Item -ItemType Junction -Path $destinationApp -Target $sourceApp | Out-Null
    if (-not (Test-Path -LiteralPath $DestinationHost -PathType Leaf)) {
        throw "发布宿主未连接到隔离目录：$DestinationHost"
    }
}

function Remove-CountdownApplicationPayload {
    param([Parameter(Mandatory)] [string] $DestinationHost)

    $destinationApp = [System.IO.Path]::GetFullPath((Split-Path -Parent $DestinationHost))
    if (Test-Path -LiteralPath $destinationApp) {
        [System.IO.Directory]::Delete($destinationApp)
    }
}

function Invoke-InstanceActivationMatrixTests {
    $pwsh = 'D:\Codex\tools\PowerShell\7.6.4\pwsh.exe'
    $scenarios = @(
        [pscustomobject]@{ Name = 'State-FloatingVisible'; Arguments = @('-InstanceActivationTestState', 'FloatingVisible') },
        [pscustomobject]@{ Name = 'State-Tray'; Arguments = @('-InstanceActivationTestState', 'Tray') },
        [pscustomobject]@{ Name = 'State-Hidden'; Arguments = @('-InstanceActivationTestState', 'Hidden') },
        [pscustomobject]@{ Name = 'State-Minimized'; Arguments = @('-InstanceActivationTestState', 'Minimized') },
        [pscustomobject]@{ Name = 'State-MainVisible'; Arguments = @('-InstanceActivationTestState', 'MainVisible') },
        [pscustomobject]@{ Name = 'Listener-Timeout'; Arguments = @('-InstanceActivationListenerBehavior', 'Timeout') },
        [pscustomobject]@{ Name = 'Listener-ProtocolMismatch'; Arguments = @('-InstanceActivationListenerBehavior', 'ProtocolMismatch') },
        [pscustomobject]@{ Name = 'Listener-Disconnect'; Arguments = @('-InstanceActivationListenerBehavior', 'Disconnect') },
        [pscustomobject]@{ Name = 'Listener-CallbackFailureOnce'; Arguments = @('-InstanceActivationListenerBehavior', 'CallbackFailureOnce') },
        [pscustomobject]@{ Name = 'Client-ValidateExercise'; Arguments = @('-InstanceActivationClientMode', 'ValidateExercise') },
        [pscustomobject]@{ Name = 'Client-StalledRecovery'; Arguments = @('-InstanceActivationClientMode', 'StalledRecovery') },
        [pscustomobject]@{ Name = 'Client-DiagnosticConcurrency'; Arguments = @('-InstanceActivationClientMode', 'DiagnosticConcurrency') },
        [pscustomobject]@{ Name = 'Client-DisposeRace'; Arguments = @('-InstanceActivationClientMode', 'DisposeRace') },
        [pscustomobject]@{ Name = 'Client-Scope'; Arguments = @('-InstanceActivationClientMode', 'Scope') }
    )
    $totalPassed = 0
    $processScenarios = 0

    foreach ($scenario in $scenarios) {
        Write-Host "[instance-activation-matrix] START $($scenario.Name)"
        $childArguments = @(
            '-NoLogo',
            '-NoProfile',
            '-File',
            $PSCommandPath,
            '-InstanceActivationOnly'
        ) + @($scenario.Arguments)
        $output = & $pwsh @childArguments
        $exitCode = $LASTEXITCODE
        $outputText = @($output) -join [Environment]::NewLine
        if ($exitCode -ne 0) {
            throw "实例激活矩阵场景失败：$($scenario.Name)，exit=$exitCode`n$outputText"
        }

        try {
            $result = $outputText | ConvertFrom-Json
        }
        catch {
            throw "实例激活矩阵场景未返回有效 JSON：$($scenario.Name)`n$outputText"
        }
        if ([int] $result.Failed -ne 0 -or -not [bool] $result.InstanceActivationOnly) {
            throw "实例激活矩阵场景返回失败结果：$($scenario.Name)`n$outputText"
        }

        $totalPassed += [int] $result.Passed
        $processScenarios += [int] $result.ProcessScenarios
        Write-Host "[instance-activation-matrix] PASS $($scenario.Name) assertions=$($result.Passed)"
    }

    [pscustomobject]@{
        Passed = $totalPassed
        Failed = 0
        InstanceActivationMatrix = $true
        MatrixScenarios = $scenarios.Count
        ProcessScenarios = $processScenarios
    } | ConvertTo-Json
}

. (Join-Path $PSScriptRoot 'Countdown.CSharp.Tests.ExternalClose.ps1')
Write-TestSegmentTiming -Name 'Setup'
if ($ExternalCloseOnly) {
    if ($InstanceActivationOnly -or $InstanceActivationMatrix -or $AllowForegroundWindowedSteps) {
        throw '-ExternalCloseOnly 不能与其他测试范围或前台桌面开关组合。'
    }
    $externalCloseOnlyResult = Invoke-ExternalCloseOnlyTests -RepositoryRoot $PSScriptRoot
    Write-TestSegmentTiming -Name 'ExternalCloseOnly'
    Write-TestSegmentTotal
    $externalCloseOnlyResult | ConvertTo-Json
    exit 0
}
if ($InstanceActivationMatrix) {
    if ($InstanceActivationOnly -or
        $InstanceActivationTestState -ne 'FloatingVisible' -or
        $InstanceActivationListenerBehavior -ne 'Normal' -or
        $InstanceActivationClientMode -ne 'Normal') {
        throw '-InstanceActivationMatrix 不能与单场景参数组合。'
    }
    Invoke-InstanceActivationMatrixTests
    Write-TestSegmentTiming -Name 'InstanceActivationMatrix'
    Write-TestSegmentTotal
    exit 0
}

if ($InstanceActivationOnly) {
    Invoke-InstanceActivationProcessTests
    Write-TestSegmentTiming -Name 'InstanceActivationOnly'
    Write-TestSegmentTotal
    exit 0
}

$sourceTreeBaselineMode = Resolve-ReferenceBaselineMode `
    -MainManifestAvailable $true `
    -FloatingManifestAvailable $true
$releasePackageBaselineMode = Resolve-ReferenceBaselineMode `
    -MainManifestAvailable $false `
    -FloatingManifestAvailable $false
Assert-Equal 'SourceTree' $sourceTreeBaselineMode '双 manifest 存在时选择源码树视觉验证模式'
Assert-Equal 'ReleasePackage' $releasePackageBaselineMode '双 manifest 缺失时选择发布包验证模式'
foreach ($partialBaseline in @(
    @{ Main = $true; Floating = $false },
    @{ Main = $false; Floating = $true }
)) {
    $partialBaselineRejected = $false
    try {
        $null = Resolve-ReferenceBaselineMode `
            -MainManifestAvailable $partialBaseline.Main `
            -FloatingManifestAvailable $partialBaseline.Floating
    }
    catch {
        $partialBaselineRejected = $true
    }

    Assert-Equal $true $partialBaselineRejected '只存在一套视觉 manifest 时失败闭锁'
}

$referenceBaselineMode = Resolve-ReferenceBaselineMode `
    -MainManifestAvailable $mainReferenceBaselineRequired `
    -FloatingManifestAvailable $floatingReferenceBaselineRequired
[Environment]::SetEnvironmentVariable(
    'MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT',
    $(if ($referenceBaselineMode -eq 'SourceTree') { $PSScriptRoot } else { $null }),
    [EnvironmentVariableTarget]::Process
)
[Environment]::SetEnvironmentVariable(
    'MINMIN_COUNTDOWN_FLOATING_BASELINE_GENERATE',
    $null,
    [EnvironmentVariableTarget]::Process
)
[Environment]::SetEnvironmentVariable(
    'MINMIN_COUNTDOWN_MAIN_BASELINE_GENERATE',
    $null,
    [EnvironmentVariableTarget]::Process
)

Write-TestSegmentTiming -Name 'Preflight'

$verificationRunner = Join-Path $PSScriptRoot 'verification\MinminCountdown.Verification.exe'
$windowVerificationRunner = Join-Path $PSScriptRoot 'window-verification\MinminCountdown.WindowVerification.exe'
$application = Join-Path $PSScriptRoot 'app\MinminCountdown.exe'
$pwsh = (Get-Process -Id $PID).Path

if (-not (Test-Path -LiteralPath $verificationRunner -PathType Leaf)) {
    throw "未找到自包含 C# 验证程序：$verificationRunner。请先运行 Build-CountdownApplication.ps1。"
}
if (-not (Test-Path -LiteralPath $windowVerificationRunner -PathType Leaf)) {
    throw "未找到独立窗口验证程序：$windowVerificationRunner。请先运行 Build-CountdownApplication.ps1。"
}
if (-not (Test-Path -LiteralPath $application -PathType Leaf)) {
    throw "未找到待验证的 C# 应用宿主：$application。请先运行 Build-CountdownApplication.ps1。"
}
$publishedPayloadManifest = Join-Path $PSScriptRoot 'app\published-payload.json'
if (-not (Test-Path -LiteralPath $publishedPayloadManifest -PathType Leaf)) {
    throw "未找到 C# 发布载荷清单：$publishedPayloadManifest。请先运行 Build-CountdownApplication.ps1。"
}
$publishedPayload = Get-Content -LiteralPath $publishedPayloadManifest -Raw -Encoding UTF8 | ConvertFrom-Json
$publishedPayloadPaths = @($publishedPayload.files | ForEach-Object { [string] $_.path })
Assert-Equal 0 @($publishedPayloadPaths | Where-Object {
    $_ -match '(^|\\)window-verification(\\|$)|MinminCountdown\.WindowVerification'
}).Count '产品载荷清单不包含独立窗口验证 runner'
foreach ($trayDependency in @(
        'app\H.NotifyIcon.Wpf.dll',
        'app\H.NotifyIcon.dll',
        'app\H.GeneratedIcons.System.Drawing.dll',
        'app\System.Drawing.Common.dll'
    )) {
    Assert-Equal $true ($trayDependency -in $publishedPayloadPaths) "H.NotifyIcon 托盘发布闭包包含 $trayDependency"
}
$dayRasterComponentFiles = @(
    'dusk-bay.png',
    'dusk-tram.png',
    'dusk-cinnamoroll.png',
    'dusk-mymelody.png',
    'dusk-kuromi.png',
    'dusk-petals.png'
)
$coastLayers = @('dusk-bay.png', 'dusk-tram.png', 'dusk-cinnamoroll.png', 'dusk-mymelody.png', 'dusk-kuromi.png', 'dusk-petals.png', 'dusk-spring.png', 'dusk-autumn.png', 'dusk-winter.png')
foreach ($file in $coastLayers) {
    $source = Join-Path $PSScriptRoot "assets\floating-plush\$file"
    $copy = Join-Path $PSScriptRoot "app\assets\floating-plush\$file"
    Assert-Equal (Get-FileHash -LiteralPath $source).Hash (Get-FileHash -LiteralPath $copy).Hash "工作日图层 $file 发布字节一致"
}
# #231/#407（3B）：三张派生姿态参考图与六张已退役旧暖粉装饰图只留仓库供 v101 sourceBinding 与静态校验，不随应用或发布包分发。
$verificationOnlyReferenceFiles = @(
    'floating-plush\floating-plush-mymelody-reference.png',
    'floating-plush\floating-plush-cinnamoroll-reference.png',
    'floating-plush\floating-plush-kuromi-reference.png',
    'floating-plush\component-day-outer-shell.png',
    'floating-plush\component-day-header-blank.png',
    'floating-plush\component-day-card-blank.png',
    'floating-plush\component-day-mascots.png',
    'main-decorations\main-countdown-scene-day.png',
    'main-decorations\main-notes-scene-day.png'
)
foreach ($file in $verificationOnlyReferenceFiles) {
    $publishedReference = Join-Path $PSScriptRoot "app\assets\$file"
    if (Test-Path -LiteralPath $publishedReference -PathType Leaf) {
        throw "C# 发布不应包含验证专用或已退役旧暖粉图：$publishedReference"
    }

    $repositoryReference = Join-Path $PSScriptRoot "assets\$file"
    if (-not (Test-Path -LiteralPath $repositoryReference -PathType Leaf)) {
        throw "验证专用/v101 源绑定图必须留在仓库：$repositoryReference"
    }
}
Import-Module (Join-Path $PSScriptRoot 'Countdown.ReleaseContract.psm1') -Force
$releaseContract = Get-CountdownReleaseContract
$releaseReferenceLeaks = @(
    @($releaseContract.PackageFiles) +
    @($releaseContract.InstalledFiles) +
    @($releaseContract.BuildAssets.SourcePath) +
    @($releaseContract.BuildAssets.PublishedPath) |
        Where-Object {
            [string] $_ -like 'assets\ui-references\*' -or
            [string] $_ -like 'app\assets\ui-references\*'
        }
)
Assert-Equal 0 $releaseReferenceLeaks.Count '520×390 参考 PNG 与 manifest 不进入发布文件清单'
$retiredFloatingRuntimeAssetFiles = @(
    'floating-plush-mymelody-front.png',
    'floating-plush-mymelody-pose.png',
    'floating-plush-cinnamoroll-front.png',
    'floating-plush-cinnamoroll-pose.png',
    'floating-plush-kuromi-front.png',
    'floating-plush-kuromi-pose.png'
)
foreach ($file in $retiredFloatingRuntimeAssetFiles) {
    $retiredRelativePath = "app\assets\floating-plush\$file"
    Assert-Equal $false ($retiredRelativePath -in $publishedPayloadPaths) "C# 载荷清单不包含已淘汰的旧悬浮窗资产：$file"
    $retiredPublishedAsset = Join-Path $PSScriptRoot $retiredRelativePath
    if (Test-Path -LiteralPath $retiredPublishedAsset -PathType Leaf) {
        throw "C# 发布仍包含已淘汰的旧悬浮窗资产：$retiredPublishedAsset"
    }
}
$embeddedRetiredAssets = [MinminCountdown.Tests.BundleAssetProbe]::FindPayloadNames(
    $application,
    [string[]] $retiredFloatingRuntimeAssetFiles
)
Assert-Equal '' ($embeddedRetiredAssets -join ',') 'C# 单文件 EXE 不包含已淘汰的旧悬浮窗 PNG 资产名'
if (-not [string]::Equals(
        [System.IO.Path]::GetFileName($pwsh),
        'pwsh.exe',
        [System.StringComparison]::OrdinalIgnoreCase
    )) {
    throw "C# 验证必须由 pwsh.exe 执行，当前宿主：$pwsh"
}

$testTempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$testGroupRoot = Join-Path $testTempRoot 'clock-countdown-csharp-tests'
$testCapabilityRootPrefix = $testGroupRoot.TrimEnd(
    [System.IO.Path]::DirectorySeparatorChar,
    [System.IO.Path]::AltDirectorySeparatorChar
) + [System.IO.Path]::DirectorySeparatorChar
$testRoot = [System.IO.Path]::GetFullPath(
    (Join-Path $testGroupRoot ("run-" + [guid]::NewGuid().ToString('N')))
)
if (-not $testRoot.StartsWith($testCapabilityRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "拒绝在隔离临时测试根外创建 C# 测试数据：$testRoot"
}

$fixturePath = Join-Path $testRoot 'settings-input.json'
$canonicalInputPath = Join-Path $testRoot 'settings-canonical-input.json'
$populatedFixturePath = Join-Path $testRoot 'populated-fixture-input.json'
$roundTripPath = Join-Path $testRoot 'settings-round-trip.json'
$themeExercisePath = Join-Path $testRoot 'theme-exercise.settings.json'
$persistenceExercisePath = Join-Path $testRoot 'persistence-exercise.settings.json'
$mutexSettingsPath = Join-Path $testRoot 'mutex.settings.json'
$mutexReadyPath = Join-Path $testRoot 'mutex-ready.json'
$mutexHolderOutputPath = Join-Path $testRoot 'mutex-holder.stdout.txt'
$mutexHolderErrorPath = Join-Path $testRoot 'mutex-holder.stderr.txt'
    $captureHelperProbePath = Join-Path $testRoot 'capture-helper-probe.ps1'
    $applicationValidationDiagnosticPath = Join-Path $testRoot 'application-validation.jsonl'
$nightMigrationDiagnosticPath = Join-Path $testRoot 'night-migration-application.jsonl'
$failedValidationDiagnosticPath = Join-Path $testRoot 'failed-validation-application.jsonl'
$noteExercisePath = Join-Path $testRoot 'note-exercise.settings.json'
$noteExerciseDiagnosticPath = Join-Path $testRoot 'note-exercise-application.jsonl'
$interactiveRoot = Join-Path $testRoot 'interactive-application-root'
$interactiveApplicationDirectory = Join-Path $interactiveRoot 'app'
$interactiveApplicationPath = Join-Path $interactiveApplicationDirectory 'MinminCountdown.exe'
$interactiveSettingsPath = Join-Path $interactiveRoot 'settings.json'
$interactiveRuntimeStatusPath = Join-Path $interactiveRoot 'runtime-status.json'
$interactiveDiagnosticPath = Join-Path $interactiveRoot 'logs\application.jsonl'
$interactiveLaunchOutputPath = Join-Path $testRoot 'interactive-application.stdout.txt'
$interactiveLaunchErrorPath = Join-Path $testRoot 'interactive-application.stderr.txt'
$duplicateApplicationOutputPath = Join-Path $testRoot 'duplicate-application.stdout.txt'
$duplicateApplicationErrorPath = Join-Path $testRoot 'duplicate-application.stderr.txt'
$retiredStartupOptionOutputPath = Join-Path $testRoot 'retired-startup-option.stdout.txt'
$retiredStartupOptionErrorPath = Join-Path $testRoot 'retired-startup-option.stderr.txt'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
function Save-CSharpValidationEvidence {
    param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [string] $Text)
    $captureDirectory = $env:COUNTDOWN_VALIDATION_EVIDENCE_CAPTURE_DIR
    if ([string]::IsNullOrWhiteSpace($captureDirectory)) { return }
    [void][System.IO.Directory]::CreateDirectory($captureDirectory)
    [System.IO.File]::WriteAllText(
        (Join-Path $captureDirectory $Name),
        $Text,
        [System.Text.UTF8Encoding]::new($false))
}
$mutexHolderProcess = $null
$interactiveLaunchProcess = $null
$interactiveApplicationProcess = $null
$duplicateApplicationProcess = $null
$parallelCSharpRunners = [System.Collections.Generic.List[object]]::new()
$originalError = $null
$fixture = @'
{
  "schemaVersion": 7,
  "timeZoneId": "China Standard Time",
  "displayPrecision": "Second",
  "monthlySalary": 23000,
  "workStart": "09:00",
  "workEnd": "18:00",
  "tags": [
    {
      "id": "work",
      "name": "Work",
      "color": "#F4B183"
    }
  ],
  "countdowns": [
    {
      "id": "migration-test",
      "name": "Migration verification",
      "targetUtc": "2026-12-31T10:00:00.0000000+00:00",
      "tagIds": [
        "work"
      ]
    }
  ],
  "notes": [
    {
      "id": "migration-note",
      "text": "Round-trip verification",
      "date": "2026-12-31",
      "isCompleted": false,
      "tagIds": [
        "work"
      ],
      "reminderIntervalMinutes": null,
      "reminderStartUtc": null
    }
  ]
}
'@
# #264：Ui ListValidation / TagInteractionExercise 的 populated 输入独立迁移，
# 不改原 CSharp fixture 所守护的“Expired 筛选无结果”等既有场景。
$populatedFixture = @'
{
  "schemaVersion": 6,
  "timeZoneId": "China Standard Time",
  "displayPrecision": "Second",
  "monthlySalary": 23000,
  "workStart": "09:00",
  "workEnd": "18:00",
  "tags": [
    {
      "id": "seed-tag",
      "name": "种子标签"
    }
  ],
  "countdowns": [
    {
      "id": "expired",
      "name": "已到期项目",
      "targetUtc": "2000-01-01T00:00:00Z",
      "tagIds": []
    },
    {
      "id": "future",
      "name": "未来项目",
      "targetUtc": "2099-01-01T00:00:00Z",
      "tagIds": [
        "seed-tag"
      ]
    }
  ],
  "notes": [
    {
      "id": "note-active-old",
      "text": "未完成旧日期",
      "date": "2026-07-18",
      "isCompleted": false,
      "tagIds": [
        "seed-tag"
      ]
    },
    {
      "id": "note-active-new-first",
      "text": "未完成新日期甲",
      "date": "2026-07-22",
      "isCompleted": false,
      "tagIds": []
    },
    {
      "id": "note-active-new-second",
      "text": "未完成新日期乙",
      "date": "2026-07-22",
      "isCompleted": false,
      "tagIds": []
    },
    {
      "id": "note-completed-old",
      "text": "已完成旧日期",
      "date": "2026-07-18",
      "isCompleted": true,
      "tagIds": []
    },
    {
      "id": "note-completed-new",
      "text": "已完成新日期",
      "date": "2026-07-22",
      "isCompleted": true,
      "tagIds": []
    }
  ]
}
'@

try {
    New-Item -ItemType Directory -Path $testRoot | Out-Null
    # 改了视觉源码而尚未重拍时，validate-only 把参考基线过期项记进这份记录、照常输出报告；本套件跑完其余断言后以 75 退出。
    $referenceBaselineDeferralPath = Join-Path $testRoot 'reference-baseline-deferrals.log'
    Enable-CountdownReferenceBaselineDeferral -Path $referenceBaselineDeferralPath
    $captureArgumentMarker = 'argument with spaces;not-a-command'
    $captureHelperProbeSource = @'
param([Parameter(Mandatory)] [string] $Value)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::Out.Write($Value)
[Console]::Error.Write('captured-stderr：中文诊断')
exit 23
'@
    [System.IO.File]::WriteAllText($captureHelperProbePath, $captureHelperProbeSource, $utf8NoBom)
    $captureHelperProbe = Invoke-CapturedNativeProcess `
        -FilePath $pwsh `
        -WorkingDirectory $testRoot `
        -ArgumentList @(
            '-NoLogo',
            '-NoProfile',
            '-File',
            $captureHelperProbePath,
            '-Value',
            $captureArgumentMarker
        )
    Assert-Equal 23 $captureHelperProbe.ExitCode '进程捕获 helper 保留非零退出码而不转绿'
    Assert-Equal $captureArgumentMarker $captureHelperProbe.Stdout '进程捕获 helper 通过 ArgumentList 保留参数边界'
    Assert-Equal 'captured-stderr：中文诊断' $captureHelperProbe.Stderr '进程捕获 helper 独立捕获 stderr，并按 UTF-8 解码中文诊断'
    Write-TestSegmentTiming -Name 'ProcessCaptureProbe'

    function Start-IsolatedCSharpBackgroundRunner {
        param(
            [Parameter(Mandatory)] [string] $Label,
            [Parameter(Mandatory)] [string] $FilePath,
            [Parameter(Mandatory)] [string[]] $ArgumentList,
            [Parameter(Mandatory)] [string] $WorkingDirectory,
            [Parameter(Mandatory)] [string] $DesktopName,
            [hashtable] $EnvironmentVariables = @{}
        )

        $stdoutPath = Join-Path $testRoot "bg-$Label.stdout.txt"
        $stderrPath = Join-Path $testRoot "bg-$Label.stderr.txt"
        $useIsolated = $env:MINMIN_SUITE_ALLOW_UNISOLATED -ne '1'
        if ($useIsolated) {
            # 直接经已缓存的 Win32 隔离启动器在独立桌面和 KillOnJobClose 作业对象内拉起目标进程，
            # 彻底免去每片额外 pwsh 包装进程与 Roslyn Add-Type 冷启动。
            $child = [MinminCountdownIsolatedChildRunner]::Start(
                $DesktopName,
                $FilePath,
                [string[]] $ArgumentList,
                $WorkingDirectory,
                $stdoutPath,
                $stderrPath,
                $EnvironmentVariables,
                1200)
            $handle = [pscustomobject]@{
                Label = $Label
                UseIsolated = $true
                Process = $child
                StdoutPath = $stdoutPath
                StderrPath = $stderrPath
                LauncherStdoutTask = $null
                LauncherStderrTask = $null
                Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            }
            $parallelCSharpRunners.Add($handle)
            return $handle
        }

        $psi = [System.Diagnostics.ProcessStartInfo]::new($FilePath)
        $psi.WorkingDirectory = $WorkingDirectory
        foreach ($arg in $ArgumentList) {
            [void] $psi.ArgumentList.Add($arg)
        }
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = $utf8NoBom
        $psi.StandardErrorEncoding = $utf8NoBom
        foreach ($entry in $EnvironmentVariables.GetEnumerator()) {
            if ($null -eq $entry.Value) {
                [void] $psi.Environment.Remove([string] $entry.Key)
            }
            else {
                $psi.Environment[[string] $entry.Key] = [string] $entry.Value
            }
        }
        $proc = [System.Diagnostics.Process]::new()
        $proc.StartInfo = $psi
        if (-not $proc.Start()) {
            $proc.Dispose()
            throw "无法启动并发 C# 验证进程：$Label"
        }
        $handle = [pscustomobject]@{
            Label = $Label
            UseIsolated = $false
            Process = $proc
            StdoutPath = $stdoutPath
            StderrPath = $stderrPath
            LauncherStdoutTask = $proc.StandardOutput.ReadToEndAsync()
            LauncherStderrTask = $proc.StandardError.ReadToEndAsync()
            Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        }
        $parallelCSharpRunners.Add($handle)
        return $handle
    }

    function Complete-IsolatedCSharpBackgroundRunner {
        param([Parameter(Mandatory)] [object] $Handle)

        $Handle.Process.WaitForExit()
        if ($Handle.Stopwatch.IsRunning) {
            $Handle.Stopwatch.Stop()
        }
        $exitCode = [int] $Handle.Process.ExitCode
        if ($Handle.UseIsolated) {
            $Handle.Process.Dispose()
            $stdout = if ([System.IO.File]::Exists($Handle.StdoutPath)) { [System.IO.File]::ReadAllText($Handle.StdoutPath, $utf8NoBom) } else { '' }
            $stderr = if ([System.IO.File]::Exists($Handle.StderrPath)) { [System.IO.File]::ReadAllText($Handle.StderrPath, $utf8NoBom) } else { '' }
        }
        else {
            $stdout = $Handle.LauncherStdoutTask.GetAwaiter().GetResult()
            $stderr = $Handle.LauncherStderrTask.GetAwaiter().GetResult()
        }
        [pscustomobject]@{
            Label = $Handle.Label
            ExitCode = $exitCode
            Stdout = $stdout
            Stderr = $stderr
            ElapsedSeconds = $Handle.Stopwatch.Elapsed.TotalSeconds
        }
    }

    # #273/#274/...：独立窗口验证 84 项事实按 4 路 LPT 分片并发运行在 4 个专属隔离桌面（MinminSuiteIso-CSharp-S0..S3），
    # 同时在独立隔离桌面（MinminSuiteIso-CSharp-Val）并发运行 --validate-only；主桌面同时推进直接启动、迁移与交互测试，
    # 全部断言覆盖率 100% 不变。
    $windowVerificationFacts = [ordered]@{
        MainCoastWorkbenchAndNearestCountdown = '管理窗口海岸页头、最近目标与快速录入（#389）'
        MainEmptyStatesFitListViewport = '两个列表的首次、筛选无结果与分段无内容空态在首选、工作区缩小、720×560 与 DPI 变化窗口里都没有虚假滚动范围，在列表实际视口居中且滚进窗口后完整可见（#248）'
        MainEmptyStatesGuideToSingleAddEntry = '首次空态给说明与只聚焦表单、保留草稿的轻量填写引导，筛选无结果只给重置且重置恢复结果，分段无内容说明记录在另一分段，空态里没有写着「添加」的第二个入口（#248）'
        MainListOverflowScrollsAndReachesActions = '两个列表真实溢出时保留滚动条，滚轮、thumb 与 PageDown 能滚动并到底，末行与每行操作都能滚进视口（#248）'
        FloatingWindowRendersAndFindsManagerButton = '悬浮窗在隔离桌面完成首帧，并能按自动化标识找到“打开管理窗口”按钮（#297）'
        FloatingNoteSearchExpandsAndFocusesWithoutReentry = '悬浮窗从 Ctrl+F、搜索按钮和提示条词钮展开搜索都在布局后聚焦输入框，连续触发不在入口返回前重入；#366 补齐 14x14 放大镜、32 DIP 文本/占位、非空 28x28 清除与清空保焦、28 DIP 底栏蜜桃激活槽、140 字无断行词末尾可达且不被清除钮遮碰、101 字提示 310 DIP 省略及可中断高度揭示，共享搜索词与 Esc 语义不变'
        ReminderCenterRendersAndFindsAcknowledgeAll = '提醒中心在隔离桌面完成首帧，并能按自动化标识找到“全部知道了”按钮（#297）'
        ReminderCenterLongTitleDisclosure = '长标题在真实提醒中心收起为两行省略，键盘展开/收起显示全文并同步可访问名，整行保留完整正文；相对时间原位更新不改展开状态、焦点或滚动（#321）'
        ReminderCenterTwoRowLayoutAndLazyCustomSnooze = '提醒中心在默认 460 与最小 400 DIP 宽度下动作区恰为两行，两行左缘对齐、互不重叠且不裁切，第二行保持固有宽度；条目不预创建自定义稍后控件，首次选「自定义」才创建并展开日期、时分与确认按钮，无效自定义时间错误紧邻其下（#320）'
        ReminderCenterSnoozeMenuBehaviorAndDomainSemantics = '提醒中心稍后提醒菜单应用 #360 纯暖瓷 Surface/透明安全槽/暖棕阴影与菜单项透明零框，五项齐全且「明天 09:00」与「自定义」之间有不可聚焦 1 DIP 暖粉分隔线；角色为 Menu/MenuItem，支持方向键/Enter/Esc 与 Esc 回焦，选预设一次完成稍后；送达、失败重试与关闭语义不变（#320/#360）'
        ReminderCenterLeftAxisFlowAndMotionMenu = '提醒中心便签来源 40x40 DIP 容器带 1 DIP 暖边，文档 18x18 等比居中，打开来源 14x14 等比缩放；原计划时间在 460 DIP 同行、400 DIP 将「（北京时间）」整体换行，标题、计划时间、两行动作与自定义稍后表单共享左轴；稍后菜单使用 MotionContextMenu，真实 140/90ms 锚定缩放与淡入淡出、顶层 HWND、键盘 Enter/Esc 回焦及 reduced-motion 即时路径均通过（#367）'
        ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock = '提醒中心采用暖奶油窗底与清透暖瓷卡片色温层级、顶栏计数胶囊与幽灵收起、12/8 DIP 同心圆角、紧凑主次与第二行幽灵延伸动作及 460x520 首屏双卡容量；外置窄轨纵向滚动槽按可见性动态同步 12/2 DIP 右边距，使单条无溢出与十条以上溢出在 460/400 DIP 宽度下卡片右外缘均与收起按钮右外缘对齐在 0.5 DIP 内，静止浅陶土滑块保 8 DIP 间隙、悬停命中轨或拖动展开点亮强调色并适配系统对比度与边缘渐隐（#370/#375）'
        ReminderRulesEditorRendersAndFindsMode = '规则编辑器在隔离桌面完成首帧，并能按自动化标识找到“提醒规则类型”下拉框（#297）'
        ConfirmationDialogRendersAndFindsCancel = '确认框在隔离桌面完成首帧，并能按自动化标识找到“取消”按钮（#297）'
        ReminderRulesEditorSinglePrimaryActionAndDirtyAccept = '规则编辑器仅窗口级「完成」使用实心主行动，表单提交为次级按钮；有未提交输入时点「完成」自动提交有效输入、拦住无效输入并保留草稿，不悄悄丢弃（#322）'
        ReminderRulesEditorContentSizedListAndReachableActions = '规则编辑器在少规则与多规则下列表按内容取高、超上限后列表内滚动、列表与表单间距不超过区块间距、初始高度随内容且不超上限，688/826/1032 DIP 工作区高度下底部按钮与缩放手柄均可达，且取消、8 条上限与字段校验位置不变（#322）'
        ReminderRulesEditorHeaderCardsPlaceholdersAndUnits = '提醒规则编辑器标题保留并将 0/8 条计数胶囊化，36x36 DIP 关闭按钮排除拖拽命中且与底部取消/Esc 一样放弃草稿；空态暖白浅卡、规则卡与独立暖白表单卡分层，无 min/max 窗口样式；月日 13x13 glyph 与「选择月份/选择日期」静默占位在未选、选择及清空恢复时正确，固定间隔和倒计时提前量显示分钟，日历周期单位实时切换天/周/个月/年（#367）'
        ReminderRulesEditorPlainLanguageLabelsAndAccessibility = '规则编辑器表单不再出现“日历频率 / 重复间隔 / 日历选择”等实现用语，改用最终日常词表；字段可访问名与可见标签一致且 LabeledBy 关系保持完整；四个规则类型名、类型化领域记录、规则 ID 与持久化 JSON 不变（#323）'
        ReminderRulesEditorLivePreviewMatchesSavedSummary = '规则编辑器表单中的一句话预览随所有输入实时更新，在四类规则与各日历周期下均与保存后规则行摘要完全一致，并在输入未补全或越界时给出清晰提示、适配系统高对比度（#323）'
        FloatingQuickAddActionPinnedInErrorState = '悬浮窗快速新增使用 319 DIP 纯暖白固定闭环外壳、四边 1 DIP/6 DIP 圆角/12 DIP 阴影、24 DIP 顶壳与固定 18x3 珊瑚短标，字段区接入共享滚动渐隐而底栏及 1 DIP 分隔固定；提醒按钮含铃铛和动态条数，零规则摘要折叠，显隐复用可中断 HeightRevealMotion；原有出错可达、展开回顶、170 DIP 限高与 Tab 顺序不变（#318/#366）'
        SecondaryWindowsUseDwmRoundedChromeAndBorderColor = '提醒中心与规则编辑器改为不透明无边框窗口，支持系统窗铬时请求系统圆角、投影与 1 DIP 暖色边框并随系统对比度切换同步更新；提醒中心不抢焦点/不置顶/头部拖动/右上首次放置保留手动位置，规则编辑器居中/夹取/高度与缩放手柄可达均保持不变（#324）'
        SecondaryWindowsFallbackSquareChromeWhenDwmUnsupported = '系统不支持 DWM 圆角、投影或边框色时（较旧 Windows、DWM 返回失败或抛出异常），提醒中心与规则编辑器均照常显示并可操作，保持非分层不透明与直角回退，由内容边界承担 1 DIP 暖边，并写出与管理窗口同类的回退诊断事件（#324）'
        MainWindowDwmWarmBorderRequestAndFallback = '管理窗口首个 HWND 初始化在支持环境请求 DWMWA_BORDER_COLOR=当前 PeachLineColor 的原生 1 DIP 暖粉边；不支持系统不调用，仅边框返回失败时保留既有圆角/投影、记录 MainWindowDwmBorderColorFallback 且不抛异常（#360）'
        ConfirmationDialogTitleAppearsOnce = '确认框标题在可见树只出现一次，窗口名称不变；危险删除/退出使用砖红警示圆标、普通完成使用暖珊瑚对勾圆标，均不进入自动化朗读树，正文行高 24 DIP；取消仍是唯一安全默认、Enter/Esc 不执行危险动作且自动化标识不变（#314/#368）'
        ConfirmationDialogReusesLocalWpfUiResources = '连续打开多个确认框复用同一份局部 WPF-UI 资源字典，WPF-UI 资源不进入应用级资源；运行中切换系统对比度配色后已开与新开确认框配色正确、纯装饰语义圆标隐藏，关闭系统对比度后圆标与暖粉日间配色恢复（#314/#368）'
        ConfirmationDialogUsesNativeWarmChromeAndSingleSurface = '危险删除/退出与普通完成确认在支持 DWM 时请求系统圆角、柔和阴影与 PeachLine COLORREF 原生 1 DIP 暖边；不支持或仅原生暖边失败时由唯一内容根承担 8 DIP 圆角与 1 DIP 暖边，无框套框；危险/完成语义圆标不进入自动化树、正文 24 DIP、取消保持 Enter/Esc 安全默认（#368）'
        StartupDialogsUseNativeWarmChromeStylesAndDrag = '设置恢复与单实例激活失败窗请求 DWM 圆角、阴影与 FloatingCoastRule 原生边框。回退时内容根绘制 8 DIP 圆角与单层 1 DIP 边框。靛蓝主按钮与珍珠白次按钮用 9 DIP 圆角，只有标题空白可拖动。恢复窗初始聚焦退出，核对备份读回、失败回滚、恢复播报及已有实例唤起（#368/#406）'
        MainTagRenameSyncsAcrossAllSurfaces = '标签管理改名后，管理窗口倒计时行、便签卡、筛选标签与标签选择器立即显示新名称，倒计时行同步更新标签名称与颜色且行的其他内容、键盘焦点和滚动位置不变（#298）'
        MainCountdownInputFocusAndErrorStates = '文本框、下拉框与日期框使用 #357 InputSlotHoverBorderBrush 悬停边和主行动色焦点；倒计时编辑器的有效焦点、错误无焦点与错误有焦点分别为 2/1/2 DIP 且不挤布局，首错聚焦、修正即清、帮助文本与礼貌播报保持，系统对比度映射不同系统角色（#303/#357）'
        SharedScrollBarRestingThinAndExpandBehavior = '共享滚动条在管理窗口列表与窗口级滚动、提醒中心、规则编辑器与弹层内静止可见宽 4 DIP、悬停命中轨或拖动展开到 10 DIP、命中轨保持 10 DIP 且颜色对邻近表面对比度不低于 3:1，悬浮窗 4 DIP 滚动条不变（#306）'
        SharedScrollBarMotionAndInteractionsWork = '共享滚动条展开与收起仅以变换消费 MotionHoverDuration 缓出过渡并在系统关闭动画时直接到位，滚轮、拖动滑块、键盘翻页与点击轨道翻页照常可用（#306）'
        FloatingBottomStatusPublicAutomationTree = '悬浮窗底部状态以互斥的鼓励语无 peer 元素与可朗读/可调用状态元素进出自动化树；鼓励语不在树中，金额与日历状态名称同步，遮罩态子树不泄密且指针与键盘均可切换；#366 金额显示/遮罩同为半角 ¥、同字族字重与宽度，至少 3ch 数字槽加空白区，可点击时真实 hover 加深并在离开恢复，三模式往返同步，直播区播报正常工作（#316/#366）'
        DisabledStateUnifiedAndPreserved = '全部受影响控件的禁用透明度与系统对比度分支收为单一可复用定义；日间与系统对比度（含换色与恢复）下禁用外观、分段样式继承保留与退出确认死代码删除均通过（#310）'
        MainWindowCommandBarHeaderAndNoteRowsAligned = '管理窗口命令栏三枚命令按钮等高居中并与数量文字共用垂直中线、右缘对齐内容区右缘，页签对称槽保持 51 DIP 外部高度；切页前后主标题水平位置不变并保留两页标题装饰；便签新增与编辑态正文列吸收剩余宽度、行尾留白等于行首留白且取消内边距与次级按钮一致（#304）'
        MainWorkspaceSlidingPillGeometryFocusAndContrast = '管理窗口工作区页签使用 #362 的 216×50 对称暖边槽、共享 14x14 图标与底层 38/19 PinkTint 滑动胶囊；胶囊与 Surface 重合、不可命中且退出自动化树，选中/未选中 hover、单层焦点环、reduced pointer 点击与 Ctrl+1/2/隐藏揭示的首个真实 Rendering 帧及系统对比度 2 DIP Highlight 往返均符合 #337，命令栏和内容区零漂移'
        MainNotesSlidingPillGeometryBordersAndContrast = '便签未完成/已完成工具条保持 42 DIP 并与搜索同中线，对称 CardAlt/PeachLine 槽承载底层 32/16 PeachTint 滑动胶囊；两段无 #707070 冷灰边，保留 #363 的 3×12/左距 11/圆角 1.5 暖橙短轨、完整数量徽章、hover、Tab 与可访问名，reduced pointer 点击后的首个真实 Rendering 帧即目标几何且无 Width/Translate 时钟，系统对比度 2 DIP Highlight 往返符合 #338'
        MainNotesSlidingPillDynamicCountGeometry = '新增、完成、撤销与筛选让便签计数经过 0、9、113 等位数变化时，变更前订阅的首个真实 Rendering 帧即证明激活段自身 Width 与非激活兄弟变宽造成的 X 移动都即时清钟贴合，不再播放 160ms，数量徽章始终完整位于胶囊内部（#338）'
        MainWindowEmptyStateAffordanceAndHighContrastRibbonCollapse = '管理窗口首次空态填写引导常态可辨认为可点（暖粉底色、#357 SecondaryCapsuleBorderBrush 轻柔暖边、≥7:1 浓墨图文与方向提示、悬停/焦点/系统对比度），点击只聚焦表单输入不新增不清草稿；系统对比度开启时装饰带布局空间收起不留空白，关闭后恢复原样（#304/#357）'
        FloatingWorkdayCompletionBottomNoDuplicateAndCardMask = '下班收尾期间悬浮窗底部改为鼓励语并退出自动化树、不含金额文字；收尾卡内金额支持指针、键盘回车/空格与自动化 Invoke 切换遮罩且遮罩态子树与 ToolTip 不泄密、焦点环规范且状态不持久化；月薪为零时折叠金额行、不复读底栏鼓励文案且不伪造金额或遮罩按钮，下班起点、北京时间次日零点终点、筛选与日历未覆盖当年守卫均保持不变（#317）'
        ReminderRulesEditorFixedIntervalNumericInput = '规则编辑器固定间隔支持上下键与滚轮在 1 到 1440 整数范围内增减、超出范围或非法输入当场提示且错误文案不变；ViewModel 属性为可空数值且对外保存、脏态与预览行为不变（#330）'
        ReminderRulesEditorFixedIntervalVisualAndIsolationContract = '规则编辑器固定间隔输入满足单层焦点描边、暖金焦点与危险错误边框（不挤布局）、对比度基线、系统对比度主题、可见标签 LabeledBy 关系，且 WPF-UI 资源不进入应用级资源、其他窗口外观不受影响（#330）'
        OverlaySurfaceBordersMeetContrastWithoutShadow = '筛选、标签管理、显示设置与标签选择四个业务弹层（含主窗两处与浮窗一处标签选择器）及共享下拉/日历均有左右 10、上 6、下 14 DIP 透明安全槽，真实可视 Surface 为 #FFFFFE 配 1 DIP #E6CBC0 和 #1E3B190D/20/6/270° 暖棕弥散阴影，外槽尺寸比 Surface 增加 20×20 DIP；系统高对比开启与换色时去阴影并映射 Window/WindowText 1 DIP 硬边，关闭后完整恢复（#360；沿用原事实 ID）'
        FilterMatchModeDisclosureAndOverlayFocusLifecycle = '筛选弹层仅在已选不少于两个具体标签时显示并可聚焦匹配方式（默认任一匹配），0/1 个标签或「无标签」时完全折叠且不可聚焦；「无标签」位于同标签芯片组并与具体标签互斥，筛选结果语义不变；四类弹层均保持打开聚焦首项、层内 Tab 循环与 Esc 关闭返焦生命周期（#305）'
        DatePickerSingleBoxGeometryAndFocus = '六处日期框均采用单一外框且与下拉框高度、圆角与箭头列宽一致，箭头位于边界之内、无内层双边与缝隙；整框键盘焦点只画单层边界（有效暖金/错误危险色且不挤布局、系统对比度可区分、禁用态同步），箭头按钮仍为 Tab 停靠点（#312）'
        DatePickerSingleBoxInteractionAndLongestDateFit = '六处日期框均支持点击文字区与箭头打开主题化日历并渲染 7+6×7 月视图，保持只读中文日期格式、Esc 取消并还原旧日期、日历方向键导航与焦点归还，且最长日期「2031 年 12 月 31 日」在全部六处完整无裁切（含规则编辑器最小宽与提醒中心最小宽）（#312）'
        MainNoteSearchCoalescesAndPreservesTagControls = '管理窗口便签搜索连续输入合并约 150 毫秒后仅渲染一次，按 Enter 立即单次渲染无重复尾随，清除与悬浮窗共享筛选同步双向一致；搜索不重建标签选择器、筛选标签和标签管理行，仅标签集合变化时更新（#302）'
        MainWindowHiddenDefersRebuildsAndRefreshesFirstFrame = '管理窗口隐藏期间多次工作区改动不重建行控件并保留未保存草稿与筛选条件，经提醒“打开来源”、悬浮窗入口和托盘菜单重新显示时在首帧前仅刷新一次且首帧内容与最新设置一致（#302）'
        SpacingTokensWiredAcrossWindows = 'SpacingUnit/SpacingFieldRow/SpacingBlockGap/SpacingCardPadding 四个间距 token 在主窗口、悬浮窗、提醒中心、规则编辑器与标签选择器的同值同义位置真正消费资源值，碰巧同值但语义不同的字面量保持不变，默认值几何与现役一致（#311）'
        TagManagerAutoSaveOnEnterAndBlur = '标签管理行移除“保存”按钮并保留“删除”与新建流程；名称输入框按 Enter 与失焦各提交一次改名并同步四处界面，内容未变化（含仅首尾空白）不产生提交也不重建行（#308）'
        TagManagerRenameErrorsEscDiscardAndDelete = '标签管理重名或空名失败时错误贴在该行、保留用户输入并把焦点放回该输入框，修正即清；Esc 放弃未提交改名并关闭弹层返焦，删除标签保持取消默认确认与只解除关联、不删记录语义（#308）'
        FloatingNoteOverflowMenuNativeAndLazy = '悬浮窗便签「…」懒创建并跨卡复用原生 ContextMenu / MenuItem；#360 菜单 Surface 为纯暖瓷+透明安全槽+暖棕阴影，项常态透明零框、0,1/12,8 间距并带 14×14 铅笔/垃圾桶，危险聚焦为砖红+浅白且 ≥4.5:1；自动化角色、对象名、高对比去阴影与实拍保持完整'
        FloatingNoteOverflowMenuInteractionsAndMotion = '悬浮窗便签「…」支持方向键移动、Enter/空格激活编辑与删除（删除保持以取消为安全默认的确认框与 10 秒撤销，卡片 Delete 行为不变）、Esc 立即关闭并把焦点还给「…」触发器、点外部关闭；危险项键盘高亮用 DangerBrush 且浅白字 ≥4.5:1（#360）；指针/键盘/减弱动画时序不变（#319）'
        MainCountdownDeadlineTimeTypingAndStepping = '管理窗口倒计时截止时刻改为单一可键入 HH:mm:ss 文本框：新增默认当前北京时间、直接键入与编辑保存保持精确领域值，光标按时/分/秒分段支持上下键步进与边界回绕，复用 TimeInputBehavior 兼顾 HH:mm 格式（#328）'
        MainCountdownDeadlineTimeValidationAndAccessibility = '倒计时截止时刻在失焦与提交时校验空值、越界与非时刻文本，错误行贴字段下方且礼貌播报，提交失败聚焦时间框（含收起态重展开），有效/出错无焦/出错有焦为 2/1/2 DIP 不挤布局且修正即清，保留可见标签 LabeledBy 与等价可访问名并适配系统对比度（#328）'
        RuleEditorRepeatAndLeadNumericInputs = '规则编辑器每隔几个周期（1..999）与提前分钟（0..5256000）均支持上下键/滚轮步进、范围校验、越界当场提示与不变错误文案，ViewModel 属性均为可空整数，且焦点、错误边、对比度、系统对比度与标签关系均符合契约（#331）'
        MonthlySalaryDecimalInputAndDownstreamContract = '主窗口显示设置月薪支持两位小数与千位分隔显示、上下键与获焦滚轮步进、范围/格式校验及不变错误文案与位置、单层暖金焦点与 1/2 DIP 危险错误边（不挤布局）、对比度与系统对比度、LabeledBy 标签关系、零 WPF-UI 资源污染，且月薪为零时悬浮窗仍显示鼓励语等下游行为不变（#331）'
        RuleEditorTimeInputTypingValidationAndPreview = '规则编辑器首次提醒与日历本地时刻改为单一可键入 HH:mm 文本框：支持直接键入与上下键分段步进、失焦与提交校验、暖金/危险边框不挤布局、实时规则预览同步与精确持久化领域值，保留 LabeledBy 标签关系并适配系统对比度（#329）'
        ReminderCenterCustomSnoozeTypeableTimeInput = '提醒中心懒创建自定义稍后时间改为单一可键入 HH:mm 文本框：保留懒创建与默认值、支持直接键入与上下键步进、非法格式与不晚于当前北京时间错误紧贴下方且带错误边框、合法稍后精确持久化，保留 LabeledBy 与系统对比度（#329）'
        MainWorkHoursTypeableTimeInputAndValidation = '管理窗口显示设置上下班时间接入可键入 HH:mm 与上下键分段步进：支持失焦与提交校验非法格式与下班不晚于上班、错误贴于对应字段下方并带错误边框、保留 LabeledBy 标签关系，保存后精确持久化并驱动工作日计算（#329）'
        SharedIconGeometriesFrozenAndDeduplicated = '全部图标几何集中为 App.xaml 冻结共享 Geometry 资源，同类图标跨窗口与代码复用同一冻结实例，管理窗实心齿轮与浮窗描边齿轮保留各自独立几何（#307）'
        VectorizedTextGlyphIconsPreserveAccessibilityAndGeometry = '日历翻月、悬浮搜索清除、主窗添加按钮加号与悬浮便签「…」四处文本字形改为共享冻结矢量 Path，描边规格一致，可访问名、命中区、Tab 顺序、提示与 #319 原生菜单不变（#307）'
        MainAndFloatingFormErrorBordersSpread = '主窗口便签增改、显示设置多字段、标签管理新建与行改名、主/浮标签选择器与悬浮快速新增均按统一规则呈现 1/2 DIP 危险错误边框与 2 DIP 暖金焦点且零布局位移，修正即清、提交聚焦首错、HelpText 同步、播报不变并区分系统对比度；悬浮搜索确认无校验错误态并保持暖金焦点（#313）'
        SecondaryWindowsFormErrorBordersSpread = '规则编辑器全部错误字段（含模式、首次日期/时刻、固定与自定义间隔、提前分钟、重复周期/间隔与按月按年选择器）及提醒中心自定义稍后日期/时间均按统一规则呈现 1/2 DIP 危险边框与 2 DIP 暖金焦点且零布局位移，修正即清、提交聚焦首错、HelpText 同步、原有播报不变并区分系统对比度（#313）'
        ReminderViewModelsUseSourceGeneratorsWithoutBehaviorDrift = '提醒中心与规则编辑器的全部 ViewModel 均改由 CommunityToolkit.Mvvm 源生成器生成属性与命令，不引入消息总线；对外属性名、访问级别、PropertyChanged 通知时机、命令 CanExecute 条件与实时预览/脏态/校验行为保持不变（#332）'
        FloatingNoteBodyWidthOptionBGeometryAndDateStrip = '悬浮窗便签采用方案 B 上缘单行日期（319 DIP 卡宽内 36/245/36 列、正文可用 237 DIP、18 DIP 日期条与 4 DIP 间距、RadiusChip 圆角、pastel 轮换、系统高对比度映射、有日期与无日期文案及 ≥36 DIP 命中区，520×390 外壳与玩偶/x≤396 安全区不变）（#335）'
        FloatingNoteBodyWidthOptionBScrollSearchTagsAndSticky = '悬浮窗便签方案 B 下验证长便签自然折行、5 个标签绑定与筛选、唯一外层滚动与滚动提示、视口裁切与搜索展开时的上缘单行粘性置顶不覆盖搜索槽/底部命令栏/勾选/…菜单且回顶归零（#335）'
        FloatingVectorCardSurfacesGeometryAndContrast = '悬浮窗倒计时次项与便签卡使用 #EBFFFDFB 半透明暖白、12 DIP 圆角和 1 DIP #F2DCD0 柔边；次项右界≤396并保留54 DIP角色安全区，319 DIP便签卡与4 DIP滚动条保持净间距且正文不越界；Ink/Body/Muted在合成底对比度达标且白字负控制可辨，系统高对比Window/WindowText直角硬边换色与关闭恢复（#359）'
        ThemeLayeredControlSurfacesAndContrast = '真实 TextBox/ComboBox/DatePicker、全局与管理窗口次级按钮及主行动模板逐层测量白槽/玫瑰边/1 DIP 顶缘、软胶囊常态与 hover/pressed、浓墨图文对比、冻结纵向渐变/最亮端文字对比与 1 DIP 内高光；系统高对比按 Window/WindowText/Highlight/HighlightText 实心映射并在关闭后恢复（#357）；共享下拉与日历天/月/年真实指针 hover 为 #FCEAE3，选中与今天描边优先（#360）'
        FormControlSurfaceAlignmentAndFocusRingOutset = '全局基础按钮与管理窗口主次按钮可见面填满标称框，单层键盘焦点环宽 2 DIP，管理主行动外扩 4 DIP，其他按钮外扩 3 DIP，四边实际像素不被裁剪。倒计时、筛选日期、标签新建与显示设置同行输入和动作顶底差不超过 0.5 DIP。便签正文 46 DIP，日期和保存取消 40 DIP，提醒和标签 41 DIP，顶对齐（#358/#363/#389）'
        TextBoxSinglePaddingAndPlaceholderAlignment = '共享 TextBox 与日期文本宿主只消费一次 Padding；月薪、上下班、新标签/改名/搜索、便签、快速新增、提醒时刻与数值间隔实测文字左起点为 11..12 DIP，倒计时名称/时刻与管理窗便签搜索的正文和 36 DIP 占位在 1 DIP 内重合，悬浮搜索正文/占位为 32 DIP，首字符切换不跳动且不遮碰图标（#358/#366）'
        WorkspaceAndDedicatedCheckboxMotionWired = '管理窗口与悬浮窗指针切页真实 Rendering 中间帧为 Opacity 0.35→1 配同向 4 DIP 微滑，Ctrl+1、页签 Space 与程序切换首帧即时；真实 MainTopmostCheck/MainNoteCompletionCheck 模板仅指针勾选产生 0.65→1 对勾中间帧，取消、Space 与程序刷新首帧无时钟（#361）'
        MainWindowPopupAxesFilterPreferencesHeaderAndMotion = '管理窗口筛选和标签弹层在两工作区分别测量可视面与 10 DIP 透明外槽，两页右轴均距窗边 30 DIP。筛选激活画刷/半粗体往返、日期清除 40 DIP 齐平与重置前 1 DIP 分隔线齐全；显式取消恢复持久化值、清错、关闭并返焦齿轮，Esc/窗外轻触保留草稿。便签小屋 16x16、描边 1.5 DIP、标题 x=30、页签 14x14 图标、216 槽、工具区高 44。指针切页 110ms、Ctrl+1/2 即时，更多选项两行可中断高度揭示且键盘即时（#362）'
        MainWindowNoteEditorSearchBatchAndGroupMotion = '管理窗口便签编辑卡标签去冗余图标，正文 46 DIP、日期和保存取消 40 DIP、提醒和标签 41 DIP，14x14 铃铛与第四列同行摘要回收列表视口。搜索非空显示 24x24 清除且清空保焦；短轨 3x12/左距 11 且对比度≥3:1；蜜桃批量横幅有直播计数、对勾/垃圾桶和透明危险删除；横幅、状态及日期分组复用可中断 HeightRevealMotion，键盘/reduced 首帧即时（#363）'
        MainTagPaletteChipsGhostActionsHeroAndStatus = '管理窗口四色单选支持中文可访问名、真实指针/键盘与按标签数轮换，管理行/选择器展示 10x10 暖边色块；三处共享 # 标签芯片、双幽灵动作、首条未到期主角标题旁「最近期待」微章、完整 30 字标题不侵入剩余时间列、空态/细删除线，以及底栏静默/筛选摘要/成功 3 秒加 200ms 淡出/悬停焦点暂停/错误常驻和 720+52 几何均符合 #364/#389'
        FloatingStickyDateStripAndSharedScrollContextHint = '16 张长便签在中段与底端真实滚动时，同卡底护板覆盖日期条下沿外 2 DIP 且不漏残字，sticky 日期条 100% 不透明；六个真实列表与虚拟化夹具按 offset/viewport/extent 在滚动 1.2 秒后显示上 0.18/下 0.10、共享上下各 18 DIP、sticky 日期条下沿起 18 DIP 渐隐，sticky 另有独立不透明护板，边界立即归零，覆盖布局/内容/工作区重算、系统对比度往返及 0→30→0（#365）'
        FloatingDuskWorkdayReadingAndContrast = '夏季工作日 16:31:24 显示 01 时 28 分 36 秒，下一秒原位更新。核对实际工时车位、分段光照、补班与休息日、跨年日历恢复、焦点和系统对比度（#382/#383）'
        FloatingWorkdayCompletionCeremonySecondaryRailsAndStableEarnings = '下班系统卡使用指定暖金微光与柔边、30 DIP 内容边距与 24/15/13 排版，标题右侧蜜桃满行高徽章含 10x10 共享凹弧四芒星矢量，下班时刻与休息副文案沿左阅读轴对齐；主次导轨分色，次项 2.5x20/55%/顶底 8 DIP 且剩余列保持 194；今日已赚显示与遮罩同为半角 ¥、同字族字重、至少 3ch 数字槽加空白区且切换同宽，真实 hover 加深；系统卡不持久化、筛选退出且高对比隐藏装饰（#366）'
        CrossWindowVisualParityAndWarmPinkRetirement = '跨七大表面统一暮蓝金霞色板与海岸结构层、全量退役旧暖粉分支与零消费者死键、保留用户已有标签色、统一排版/间距/8与12 DIP圆角/十项动效时长，确认框 144 DPI 标准 2-4 行正文无垂直滚动条且超长可滚，托盘菜单、筛选芯片、清除筛选与居中悬浮快速新增（x=260）均通过 144 DPI 实拍核验（#407）'
        CrossDpiScreenReaderAndHighContrastParity = '在全应用暮蓝金霞样式下验证四档窗口与次级表面 100%/125%/150% 及真实 WM_DPICHANGED 跨屏缩放零裁切零装饰命中与草稿选区保留，六大已开表面实时深色/浅色自定义系统对比度换色与恢复（含装饰占位隐藏、零标签色回写及最不利合成底色 4.5/5.1/3.0 对比度），以及纯键盘闭环、单层焦点环无鼠标残留、UIA 金额隐私/零装饰/零重复计数与五项独立失败反例（#408）'
        MotionInterruptionReducedMotionAndIdleGateParity = '在全应用暮蓝金霞候选上实测连续切页(160/110ms)、按钮悬停按压(120/100ms)、菜单与弹层(140/90ms)、悬浮窗快速新增(180/130ms)与单项勾选邻项补位(100/160ms)的原生中间帧连续反向续接与最终命中，核对全部场景在键盘触发与减弱动画模式及中途切换减弱动画下的首帧到位与零残余动画时钟，并验证秒位跳动/批量操作/稳定刷新零演出、工作日下班到站(180ms)唯一一次点亮与全反例不重播，以及 WPF/Win32 隐藏与最小化停止视觉更新、恢复首帧直出当前准确时间且零补播（#409）'
        ColorEmojiRenderingAcrossInputsAndDisplays = 'DirectWrite/Direct2D 彩色字体管线把 🌸/🎉/❤️/⭐/👨‍👩‍👧‍👦/1️⃣/🖤/♠️/✈️ 等彩色非文字字符按原色渲染，同时保持 ♡/✓/✕/→/普通中文与 U+FE0E 文本变体单色及零 Emoji 快路径；真实管理窗 TextBox（含 🌸hua、选区与高对比）、渐变倒计时标题、便签正文、标签芯片、悬浮窗与确认框均实测彩色像素，截断省略号隐藏溢出 Emoji 且保留完整可访问名'
        CountdownPointerDragReorder = '管理窗口未到期倒计时支持整卡任意非按钮区域指针拖拽排序（含主角卡与边缘自动滚动）、已到期不可拖且边界夹紧、取消与零位移不写盘、拖拽期每秒刷新不打断及到期/保存失败安全回退，并在筛选/提醒来源/内联编辑/少于两条时禁用且适配系统对比度与减弱动画（#413）'
        CountdownKeyboardBadgeAndReset = '管理窗口未到期倒计时支持行内焦点 Alt+↑/↓/Home 键盘调序（抑制长按连发、边界静默无写盘、重建后焦点留在原触发按钮并礼貌播报新位次、拖拽或筛选/提醒来源/内联编辑/少于两条时禁用）、主角卡「最近期待」与「优先关注」徽章切换（含 864/720 DIP 30 字长标题零裁切不侵入剩余列）、命令栏「恢复时间排序」条件显隐与 10 秒撤销（含悬停/聚焦暂停计时、自定义序下删除再撤销还原位次及写盘失败原子保留）及系统对比度与减弱动画往返（#414）'
        CountdownCrossWindowSyncAndRestart = '管理窗口与悬浮窗实时同步倒计时排序（指针拖拽、键盘 Alt+↑/↓/Home、自定义序删除与10秒撤销、恢复时间排序与10秒撤销）；工作日无筛选下「距离下班」与「下班啦」系统卡保持首位而自定义个人倒计时紧随其后，休息日/节假日/日历未就绪/筛选态下自定义首项自动升为主项；悬浮窗无卡片拖拽手势且整窗拖动与工作区夹取正常；跨重启保留自定义顺序、恢复按钮与「优先关注」徽章，且同计划时刻倒计时在提醒中心触发与渲染顺序不变（#415）'
    }
    $windowVerificationProgressPath = Join-Path $PSScriptRoot 'logs\window-verification-progress.log'
    [void] [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($windowVerificationProgressPath))
    if ([System.IO.File]::Exists($windowVerificationProgressPath)) { [System.IO.File]::Delete($windowVerificationProgressPath) }
    [Console]::Error.WriteLine("WINDOW_VERIFICATION_PROGRESS: $windowVerificationProgressPath")

    # 预先生成 --validate-only 所需 populated canonical 设置输入，使 4 路 WindowVerification 分片与 ApplicationValidationRun 立即并发起跑。
    [System.IO.File]::WriteAllText($populatedFixturePath, $populatedFixture, $utf8NoBom)
    $populatedFixtureHash = (Get-FileHash -LiteralPath $populatedFixturePath -Algorithm SHA256).Hash
    $populatedCanonicalOutput = Invoke-CheckedNativeCommand -FilePath $verificationRunner -Operation '生成 populated C# canonical 测试输入' -ArgumentList @(
        'round-trip',
        '--input',
        $populatedFixturePath,
        '--output',
        $themeExercisePath,
        '--migration-utc',
        '2031-09-10T02:16:00.0000000+00:00',
        '--json'
    )
    $populatedCanonicalOutput | ConvertFrom-Json | Out-Null
    Assert-Equal $populatedFixtureHash (Get-FileHash -LiteralPath $populatedFixturePath -Algorithm SHA256).Hash 'populated C# canonical 输入生成保持来源 fixture 不变'
    Assert-Equal 11 ([int] (Get-Content -LiteralPath $themeExercisePath -Raw -Encoding UTF8 | ConvertFrom-Json).schemaVersion) 'Ui populated fixture 经 C# canonical schema-v11 合同生成'
    $themeExerciseHash = (Get-FileHash -LiteralPath $themeExercisePath -Algorithm SHA256).Hash

    # 先并发运行 2-way 门禁（含 Batch B 主窗参考帧）+ 4-way 尾段 ApplicationValidationRun：
    # 1) 门禁期（仅 2 路 WPF 活跃、零 GPU 争抢）主进程以单路零 WPF 无头 CLI 消化 FixtureRoundTrip / SettingsEquivalenceCli / SettingsMigrationCli 无头段，
    # 三波错峰低争核排程（全 84 项事实 100% 不变）：
    # 1) 阶段 1（t=0..gate≈44s）：仅 ApplicationValidation 2-way 跑满弹层/主窗参考帧门禁，CSharp 主线程与 Core 零 CPU 让行；
    # 4 分片四波错峰排程（守住 85% CPU + 100% GPU 满载下全部 100/160/200/300ms 动效与弹层门禁）：
    # 1) 早发波（t≈44s）：ApplicationValidation 跨过弹层预门闸后同步唤醒 Core 与唯一纯睡眠 Shard 0；
    # 2) 护航波 A（t≈91..109s）：ApplicationValidation 退出后先单独放行 Shard 3（头部 #409 独占 WPF/DWM），
    #    主进程同步跑 Assertions/Fatal/Mutex/HostOptions/NightMigration/PersistenceFailure；
    # 3) 护航波 B（t≈109..130s）：PersistenceFailure 结束后（#409 已完成）放行 Shard 2（头部 MonthlySalary/#387/FloatingDusk 到站），
    #    主进程同步跑低 CPU 的 InteractiveLaunch（含 6s 纯等待）与单进程 ExternalClose；
    # 4) 全速波（t≈130s+）：ExternalClose 结束后放行 Shard 1、Core 432 文件重型段、NoteExercise 与 DirectProgramLaunch/DesktopShortcut。
    $windowVerificationShardCount = 4
    $windowVerificationShardHandles = [System.Collections.Generic.List[object]]::new()
    $windowShardEarly0Specs = [System.Collections.Generic.Queue[object]]::new()
    $windowShardPhase2Specs = [System.Collections.Generic.Queue[object]]::new()
    $windowShardPhase2BSpecs = [System.Collections.Generic.Queue[object]]::new()
    $windowShardPhase3Specs = [System.Collections.Generic.Queue[object]]::new()
    for ($shardIndex = 0; $shardIndex -lt $windowVerificationShardCount; $shardIndex++) {
        $shardProgressPath = Join-Path $testRoot "window-verification-progress-s$shardIndex.log"
        $spec = [pscustomobject]@{
            Index = $shardIndex
            ProgressPath = $shardProgressPath
        }
        if ($shardIndex -eq 0) {
            $windowShardEarly0Specs.Enqueue($spec)
        }
        elseif ($shardIndex -eq 3) {
            $windowShardPhase2Specs.Enqueue($spec)
        }
        elseif ($shardIndex -eq 2) {
            $windowShardPhase2BSpecs.Enqueue($spec)
        }
        else {
            $windowShardPhase3Specs.Enqueue($spec)
        }
    }
    $maxConcurrentWindowShards = 4
    $allowPhase2WindowShards = $false
    $allowPhase2BWindowShards = $false
    $allowPhase3WindowShards = $false
    $activeBackgroundWpf = [System.Collections.Generic.List[object]]::new()
    function Start-PendingWindowShardSpec {
        param([Parameter(Mandatory)] [object] $Spec)

        $shardHandle = Start-IsolatedCSharpBackgroundRunner `
            -Label "window-shard-$($Spec.Index)" `
            -FilePath $windowVerificationRunner `
            -WorkingDirectory $PSScriptRoot `
            -DesktopName "MinminSuiteIso-CSharpS$($Spec.Index)" `
            -EnvironmentVariables @{ MINMIN_WINDOW_VERIFICATION_PROGRESS = $Spec.ProgressPath } `
            -ArgumentList @('--fact-shard', "$($Spec.Index)/$windowVerificationShardCount")
        $windowVerificationShardHandles.Add([pscustomobject]@{
            Index = $Spec.Index
            ProgressPath = $Spec.ProgressPath
            Handle = $shardHandle
        })
        $activeBackgroundWpf.Add($shardHandle)
    }
    function Pump-CSharpBackgroundWpfPool {
        for ($i = $activeBackgroundWpf.Count - 1; $i -ge 0; $i--) {
            if ($activeBackgroundWpf[$i].Process.HasExited) {
                if ($activeBackgroundWpf[$i].Stopwatch.IsRunning) {
                    $activeBackgroundWpf[$i].Stopwatch.Stop()
                }
                $activeBackgroundWpf.RemoveAt($i)
            }
        }
        $popupsGatePassed = $appValidationHandle.Process.HasExited -or [System.IO.File]::Exists($appValidationPopupsDonePath)
        if ($popupsGatePassed) {
            while ($activeBackgroundWpf.Count -lt $maxConcurrentWindowShards -and $windowShardEarly0Specs.Count -gt 0) {
                Start-PendingWindowShardSpec -Spec ($windowShardEarly0Specs.Dequeue())
            }
        }
        if (-not $appValidationHandle.Process.HasExited -or -not $allowPhase2WindowShards) {
            return
        }
        while ($activeBackgroundWpf.Count -lt $maxConcurrentWindowShards -and $windowShardPhase2Specs.Count -gt 0) {
            Start-PendingWindowShardSpec -Spec ($windowShardPhase2Specs.Dequeue())
        }
        if (-not $allowPhase2BWindowShards) {
            return
        }
        while ($activeBackgroundWpf.Count -lt $maxConcurrentWindowShards -and $windowShardPhase2BSpecs.Count -gt 0) {
            Start-PendingWindowShardSpec -Spec ($windowShardPhase2BSpecs.Dequeue())
        }
        if (-not $allowPhase3WindowShards) {
            return
        }
        while ($activeBackgroundWpf.Count -lt $maxConcurrentWindowShards -and $windowShardPhase3Specs.Count -gt 0) {
            Start-PendingWindowShardSpec -Spec ($windowShardPhase3Specs.Dequeue())
        }
    }
    $appValidationPopupsDonePath = Join-Path $testRoot 'app-validation-main-popups-done.flag'
    $suiteCSharpPopupsDoneFile = $env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE
    $suiteCorePreCSharpDoneFile = $env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE
    if (-not [string]::IsNullOrWhiteSpace($suiteCorePreCSharpDoneFile)) {
        $corePreWait = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not [System.IO.File]::Exists($suiteCorePreCSharpDoneFile) -and $corePreWait.Elapsed.TotalSeconds -lt 45) {
            Start-Sleep -Milliseconds 100
        }
    }
    $appValidationHandle = Start-IsolatedCSharpBackgroundRunner `
        -Label 'application-validate-only' `
        -FilePath $windowVerificationRunner `
        -WorkingDirectory $PSScriptRoot `
        -DesktopName 'MinminSuiteIso-CSharpVal' `
        -EnvironmentVariables @{ MINMIN_VALIDATION_MAIN_POPUPS_DONE_FILE = $appValidationPopupsDonePath } `
        -ArgumentList @(
            '--validate-only',
            '--settings-file',
            $themeExercisePath,
            '--diagnostic-log-path',
            $applicationValidationDiagnosticPath
        )
    $activeBackgroundWpf.Add($appValidationHandle)
    Write-TestSegmentTiming -Name 'ParallelWindowRunnersLaunch'

    $hashSingleFileSha256 = {
        param([string] $FilePath)
        $stream = [System.IO.File]::Open($FilePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
        try { [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
    }
    $script:csharpPopupsGateSignaled = $false
    $syncCSharpPopupsGate = {
        if (-not $script:csharpPopupsGateSignaled -and
            ($appValidationHandle.Process.HasExited -or [System.IO.File]::Exists($appValidationPopupsDonePath))) {
            $script:csharpPopupsGateSignaled = $true
            if (-not [string]::IsNullOrWhiteSpace($suiteCSharpPopupsDoneFile)) {
                try { [System.IO.File]::WriteAllText($suiteCSharpPopupsDoneFile, 'done') } catch { }
            }
            Pump-CSharpBackgroundWpfPool
        }
    }

    # 阶段 1：零 CPU 等待 ApplicationValidation 跨过全部 300ms 弹层与主窗参考帧门禁，避免 CLI/拷贝触发 Defender 拖慢门禁；
    # 跨过门禁的瞬间同步唤醒 Core 并拉起唯一纯睡眠 Shard 0，随后利用 ApplicationValidation 尾段并行跑完 Fixture/Equivalence/Migration。
    while (-not $script:csharpPopupsGateSignaled) {
        & $syncCSharpPopupsGate
        if (-not $script:csharpPopupsGateSignaled) {
            Start-Sleep -Milliseconds 100
        }
    }
    Write-TestSegmentTiming -Name 'WaitValidationPopupsGate'

    [System.IO.File]::WriteAllText($fixturePath, $fixture, $utf8NoBom)
    $fixtureHash = & $hashSingleFileSha256 $fixturePath
    $fixtureInitBatch = Invoke-CapturedNativeProcessBatch -MaxConcurrency 2 -Specs @(
        [pscustomobject]@{
            FilePath = $verificationRunner
            WorkingDirectory = $PSScriptRoot
            ArgumentList = @(
                'round-trip',
                '--input', $fixturePath,
                '--output', $canonicalInputPath,
                '--migration-utc', '2031-09-10T02:16:00.0000000+00:00',
                '--json'
            )
        },
        [pscustomobject]@{
            FilePath = $verificationRunner
            WorkingDirectory = $PSScriptRoot
            ArgumentList = @('verify', '--json', '--settings-file', $fixturePath)
        }
    )
    if ($fixtureInitBatch[0].ExitCode -ne 0) {
        throw "生成 C# canonical 测试输入 失败，退出码：$($fixtureInitBatch[0].ExitCode)。$([Environment]::NewLine)$($fixtureInitBatch[0].Stdout)$([Environment]::NewLine)$($fixtureInitBatch[0].Stderr)"
    }
    $fixtureInitBatch[0].Stdout | ConvertFrom-Json | Out-Null
    if ($fixtureInitBatch[1].ExitCode -ne 0) {
        throw "运行 C# 内建验证 失败，退出码：$($fixtureInitBatch[1].ExitCode)。$([Environment]::NewLine)$($fixtureInitBatch[1].Stdout)$([Environment]::NewLine)$($fixtureInitBatch[1].Stderr)"
    }
    $fixtureInitBatch[1].Stdout | ConvertFrom-Json | Out-Null
    Assert-Equal $fixtureHash (& $hashSingleFileSha256 $fixturePath) 'C# canonical 输入生成保持来源 fixture 不变'
    $canonicalInputHash = & $hashSingleFileSha256 $canonicalInputPath
    Assert-Equal $fixtureHash (& $hashSingleFileSha256 $fixturePath) 'C# 内建验证保持输入设置不变'

    $roundTripOutput = Invoke-CheckedNativeCommand -FilePath $verificationRunner -Operation '复读 C# canonical 设置' -ArgumentList @(
        'round-trip',
        '--input',
        $canonicalInputPath,
        '--output',
        $roundTripPath,
        '--json'
    )
    & $syncCSharpPopupsGate
    $roundTripOutput | ConvertFrom-Json | Out-Null
    Assert-Equal $canonicalInputHash (& $hashSingleFileSha256 $canonicalInputPath) 'C# round-trip 保持 canonical 输入设置不变'
    Assert-Equal $fixtureHash (& $hashSingleFileSha256 $fixturePath) 'C# canonical 往返保持来源 fixture 不变'
    if (-not (Test-Path -LiteralPath $roundTripPath -PathType Leaf)) {
        throw "C# round-trip 未生成显式输出：$roundTripPath"
    }
    $canonicalSettings = Get-Content -LiteralPath $roundTripPath -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Equal 11 $canonicalSettings.schemaVersion 'C# round-trip 输出 schemaVersion'
    Assert-Equal 'China Standard Time' $canonicalSettings.timeZoneId 'C# round-trip 输出时区'
    Assert-Equal 'Auto' $canonicalSettings.themePreference 'C# round-trip 为旧设置补齐自动主题偏好'
    Assert-Equal $canonicalInputHash (& $hashSingleFileSha256 $roundTripPath) 'C# canonical v11 复读后字节稳定'
    & $syncCSharpPopupsGate
    Write-TestSegmentTiming -Name 'FixtureRoundTrip'

    # #272：部署设置等价命令是产品 EXE 的只读、无窗口 CLI；在隔离目录捕获完整 stdout。
    $equivalenceRoot = Join-Path $testRoot 'settings-equivalence-cli'
    New-Item -ItemType Directory -Path $equivalenceRoot | Out-Null
    $equivalenceApplicationRoot = Split-Path -Parent $application
    $equivalenceApplicationPaths = [string[]]@(Get-ChildItem -LiteralPath $equivalenceApplicationRoot -File -Recurse | ForEach-Object { $_.FullName })
    $equivalenceApplicationHashList = [MinminCountdownFastIo]::HashFiles($equivalenceApplicationPaths)
    $equivalenceApplicationHashes = @{}
    for ($i = 0; $i -lt $equivalenceApplicationPaths.Count; $i++) {
        $equivalenceApplicationHashes[$equivalenceApplicationPaths[$i]] = $equivalenceApplicationHashList[$i]
    }
    $equivalenceBeforePath = Join-Path $equivalenceRoot 'before.json'
    $equivalenceAfterPath = Join-Path $equivalenceRoot 'after.json'
    [System.IO.File]::Copy($fixturePath, $equivalenceBeforePath)
    [System.IO.File]::Copy($canonicalInputPath, $equivalenceAfterPath)
    $equivalenceChangedPath = Join-Path $equivalenceRoot 'changed.json'
    $equivalenceChanged = Get-Content -LiteralPath $equivalenceAfterPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $equivalenceChanged.monthlySalary = 1
    [System.IO.File]::WriteAllText(
        $equivalenceChangedPath,
        ($equivalenceChanged | ConvertTo-Json -Depth 20),
        $utf8NoBom)
    $equivalenceCorruptPath = Join-Path $equivalenceRoot 'corrupt.json'
    [System.IO.File]::WriteAllText($equivalenceCorruptPath, '{not-json', $utf8NoBom)
    $equivalenceInputHashes = @{}
    foreach ($path in @($equivalenceBeforePath, $equivalenceAfterPath, $equivalenceChangedPath, $equivalenceCorruptPath)) {
        $equivalenceInputHashes[$path] = & $hashSingleFileSha256 $path
    }

    $equivalenceMigrationArgs = @(
        '--settings-equivalence',
        '--before-settings',
        $equivalenceBeforePath,
        '--after-settings',
        $equivalenceAfterPath,
        '--migration-utc',
        '2031-09-10T02:16:00.0000000+00:00'
    )
    $equivalenceUnchangedArgs = @($equivalenceMigrationArgs)
    $equivalenceUnchangedArgs[2] = $equivalenceAfterPath
    $equivalenceDifferentArgs = @($equivalenceMigrationArgs)
    $equivalenceDifferentArgs[4] = $equivalenceChangedPath
    $equivalenceMissingPath = Join-Path $equivalenceRoot 'missing.json'
    $equivalenceMissingArgs = @($equivalenceMigrationArgs)
    $equivalenceMissingArgs[4] = $equivalenceMissingPath
    $equivalenceCorruptArgs = @($equivalenceMigrationArgs)
    $equivalenceCorruptArgs[4] = $equivalenceCorruptPath

    $equivalenceBatch = Invoke-CapturedNativeProcessBatch -MaxConcurrency 2 -Specs @(
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = $equivalenceMigrationArgs },
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = $equivalenceUnchangedArgs },
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = $equivalenceDifferentArgs },
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = @('--settings-equivalence') },
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = $equivalenceMissingArgs },
        [pscustomobject]@{ FilePath = $application; WorkingDirectory = $equivalenceRoot; ArgumentList = $equivalenceCorruptArgs }
    )
    $equivalenceMigrationResult = $equivalenceBatch[0]
    Assert-Equal 0 $equivalenceMigrationResult.ExitCode '设置等价命令接受严格 v7→v11 迁移'
    Assert-Equal '' $equivalenceMigrationResult.Stderr '设置等价命令成功路径不写 stderr'
    $equivalenceMigration = $equivalenceMigrationResult.Stdout | ConvertFrom-Json
    Assert-Equal $true ([bool] $equivalenceMigration.equivalent) '设置等价命令输出等价=true'
    Assert-Equal 'migrated' ([string] $equivalenceMigration.reasonCategory) '设置等价命令报告迁移等价原因'

    $equivalenceUnchangedResult = $equivalenceBatch[1]
    Assert-Equal 0 $equivalenceUnchangedResult.ExitCode '设置等价命令接受字节不变输入'
    $equivalenceUnchanged = $equivalenceUnchangedResult.Stdout | ConvertFrom-Json
    Assert-Equal $true ([bool] $equivalenceUnchanged.equivalent) '字节不变输入等价'
    Assert-Equal 'unchanged' ([string] $equivalenceUnchanged.reasonCategory) '字节不变原因类别'

    $equivalenceDifferentResult = $equivalenceBatch[2]
    Assert-Equal 1 $equivalenceDifferentResult.ExitCode '非等价设置使用独立非零退出码'
    $equivalenceDifferent = $equivalenceDifferentResult.Stdout | ConvertFrom-Json
    Assert-Equal $false ([bool] $equivalenceDifferent.equivalent) '非等价设置输出等价=false'
    Assert-Equal 'data-mismatch' ([string] $equivalenceDifferent.reasonCategory) '非等价设置报告数据差异原因'

    $equivalenceUsageResult = $equivalenceBatch[3]
    Assert-Equal 2 $equivalenceUsageResult.ExitCode '设置等价命令用法错误使用独立退出码'
    $equivalenceUsage = $equivalenceUsageResult.Stdout | ConvertFrom-Json
    Assert-Equal $false ([bool] $equivalenceUsage.equivalent) '用法错误也输出可解析 JSON'
    Assert-Equal 'usage' ([string] $equivalenceUsage.reasonCategory) '用法错误原因类别'
    Assert-Equal $true (-not [string]::IsNullOrWhiteSpace([string] $equivalenceUsage.message)) '用法错误输出明确消息'

    $equivalenceMissingResult = $equivalenceBatch[4]
    Assert-Equal 1 $equivalenceMissingResult.ExitCode '缺失输入是非等价结果而非未处理异常'
    $equivalenceMissing = $equivalenceMissingResult.Stdout | ConvertFrom-Json
    Assert-Equal 'invalid-input' ([string] $equivalenceMissing.reasonCategory) '缺失输入原因类别'
    Assert-Equal $true ([string] $equivalenceMissing.message.Contains('missing.json', [StringComparison]::Ordinal)) '缺失输入消息指出具体文件'

    $equivalenceCorruptResult = $equivalenceBatch[5]
    Assert-Equal 1 $equivalenceCorruptResult.ExitCode '损坏输入是非等价结果而非未处理异常'
    $equivalenceCorrupt = $equivalenceCorruptResult.Stdout | ConvertFrom-Json
    Assert-Equal 'invalid-settings' ([string] $equivalenceCorrupt.reasonCategory) '损坏输入原因类别'
    Assert-Equal $true (-not [string]::IsNullOrWhiteSpace([string] $equivalenceCorrupt.message)) '损坏输入输出明确消息'

    foreach ($report in @($equivalenceMigration, $equivalenceUnchanged, $equivalenceDifferent, $equivalenceUsage, $equivalenceMissing, $equivalenceCorrupt)) {
        Assert-Equal 1 ([int] $report.schemaVersion) "设置等价 JSON schema 版本：$($report.reasonCategory)"
    }
    foreach ($result in @($equivalenceMigrationResult, $equivalenceUnchangedResult, $equivalenceDifferentResult, $equivalenceUsageResult, $equivalenceMissingResult, $equivalenceCorruptResult)) {
        Assert-Equal '' $result.Stderr "设置等价命令不写未处理异常 stderr：$($result.ExitCode)"
    }
    foreach ($path in $equivalenceInputHashes.Keys) {
        Assert-Equal $equivalenceInputHashes[$path] (& $hashSingleFileSha256 $path) "设置等价命令不改输入：$([IO.Path]::GetFileName($path))"
    }
    $equivalenceApplicationFilesAfter = @(Get-ChildItem -LiteralPath $equivalenceApplicationRoot -File -Recurse)
    Assert-Equal $equivalenceApplicationHashes.Count $equivalenceApplicationFilesAfter.Count '设置等价命令不增删发布目录文件'
    $equivalenceApplicationPathsAfter = [string[]]@($equivalenceApplicationHashes.Keys)
    $equivalenceApplicationHashesAfter = [MinminCountdownFastIo]::HashFiles($equivalenceApplicationPathsAfter)
    for ($i = 0; $i -lt $equivalenceApplicationPathsAfter.Count; $i++) {
        $path = $equivalenceApplicationPathsAfter[$i]
        Assert-Equal $equivalenceApplicationHashes[$path] $equivalenceApplicationHashesAfter[$i] "设置等价命令不改发布文件：$([IO.Path]::GetFileName($path))"
    }
    Assert-Equal 'after.json,before.json,changed.json,corrupt.json' (
        @((Get-ChildItem -LiteralPath $equivalenceRoot -File).Name | Sort-Object) -join ','
    ) '设置等价命令不写日志、备份、回执或其他文件'
    & $syncCSharpPopupsGate
    Write-TestSegmentTiming -Name 'SettingsEquivalenceCli'
    # #129 去重：直连 exe 的 validate-only 烟测（原 C1 执行点）删除。其唯一断言（设置哈希不变）
    # 由 validate-only 断言面末尾对同一 $roundTripPath 的哈希断言逐字覆盖（DS-4）。
    $canonicalHash = & $hashSingleFileSha256 $roundTripPath

    # #264/#277：populated canonical 设置已在启动阶段生成并并发启动 --validate-only。
    # US34/US38：正常产品 EXE 不再承载验证入口；完整报告只由独立 runner 生成。
    $productValidationRejection = Invoke-CapturedNativeProcess -FilePath $application -WorkingDirectory $PSScriptRoot -ArgumentList @(
        '--validate-only',
        '--settings-file',
        $themeExercisePath,
        '--diagnostic-log-path',
        ($applicationValidationDiagnosticPath + '.product')
    )
    Assert-Equal $true ($productValidationRejection.ExitCode -ne 0) '正常产品 EXE 拒绝 --validate-only'
    Assert-Equal $true ($productValidationRejection.Stderr.Contains('不支持的启动参数：--validate-only', [StringComparison]::Ordinal)) '正常产品 EXE 的验证入口拒绝原因明确'

    $productAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'app\MinminCountdown.dll'))
    $productValidationTypes = @($productAssembly.GetTypes() | Where-Object {
        $name = $_.FullName
        $name -eq 'MinminCountdown.ApplicationValidation' -or
        $name -eq 'MinminCountdown.ValidationHostOptions' -or
        $name -eq 'MinminCountdown.ValidationEntryPoint' -or
        $name.StartsWith('MinminCountdown.ValidationReport', [StringComparison]::Ordinal) -or
        $name.StartsWith('MinminCountdown.ValidationExercises', [StringComparison]::Ordinal) -or
        $name.StartsWith('MinminCountdown.WindowValidationScenarios', [StringComparison]::Ordinal) -or
        $name.StartsWith('MinminCountdown.WindowValidationInput', [StringComparison]::Ordinal) -or
        $name.EndsWith('ValidationScenariosRunner', [StringComparison]::Ordinal)
    })
    Assert-Equal 0 $productValidationTypes.Count '产品程序集不含验证入口、options、报告、输入适配器或任何 ValidationScenariosRunner 类型'
    $productHostOptionNames = @($productAssembly.GetType('MinminCountdown.HostOptions', $true).GetProperties().Name)
    Assert-Equal 0 @($productHostOptionNames | Where-Object { $_ -in @('ValidateOnly', 'ExerciseNoteAdd', 'ExercisePersistenceFailures', 'ExerciseTagInteractions', 'ExerciseFatalDiagnostic', 'ExerciseRestoreWriteFailure', 'ExerciseDispatcherFatalDiagnostic', 'NightMigrationOnly') }).Count '产品 HostOptions 不含验证或 exercise 选项'

    # #278：无界面设置迁移命令（完全独立于下方 ApplicationValidation 断言与护航窗；延后到 NoteExerciseJoin 后的
    # WindowVerificationJoin 空档执行，消除 ApplicationValidation 尾段 ~15s 争核延迟并让 Shard 2/3 提前起跑）。
    $runSettingsMigrationCli = {
    $migrationInstallRoot = Join-Path $testRoot 'settings-migration-install-root'
    $migrationProgramDirectory = Join-Path $migrationInstallRoot 'app'
    $migrationApplicationPath = Join-Path $migrationProgramDirectory 'MinminCountdown.exe'
    $migrationLiveSettingsPath = Join-Path $migrationInstallRoot 'settings.json'
    $migrationDiagnosticPath = Join-Path $migrationInstallRoot 'logs\application.jsonl'
    $migrationAppErrorPath = Join-Path $testRoot 'settings-migration-app.stderr.txt'
    $migrationAppProcess = $null
    $migrationReportFields = @('schemaVersion', 'succeeded', 'migrated', 'migrationUtc', 'reasonCategory', 'message')
    $migrationFixtures = @(
        [pscustomobject]@{ Version = 1; Json = '{"schemaVersion":1,"timeZoneId":"China Standard Time","targetUtc":"2030-01-02T03:04:05.0000000+00:00"}' },
        [pscustomobject]@{ Version = 2; Json = '{"schemaVersion":2,"timeZoneId":"China Standard Time","countdowns":[{"id":"countdown-v2","name":"版本二倒计时","targetUtc":"2030-02-03T04:05:06.0000000+00:00"}]}' },
        [pscustomobject]@{ Version = 3; Json = '{"schemaVersion":3,"timeZoneId":"China Standard Time","displayPrecision":"Minute","monthlySalary":12345.67,"workStart":"08:30","workEnd":"17:45","countdowns":[{"id":"countdown-v3","name":"版本三倒计时","targetUtc":"2030-03-04T05:06:07.0000000+00:00"}]}' },
        [pscustomobject]@{ Version = 4; Json = '{"schemaVersion":4,"timeZoneId":"China Standard Time","displayPrecision":"Hour","monthlySalary":8800,"workStart":"09:00","workEnd":"18:00","countdowns":[{"id":"countdown-v4","name":"版本四倒计时","targetUtc":"2030-04-05T06:07:08.0000000+00:00"}],"notes":[{"id":"note-v4","text":"版本四便签","isCompleted":true}]}' },
        [pscustomobject]@{ Version = 5; Json = '{"schemaVersion":5,"timeZoneId":"China Standard Time","displayPrecision":"Second","monthlySalary":10000,"workStart":"09:15","workEnd":"18:15","tags":[{"id":"tag-work","name":"工作","color":"#FF8A70"}],"countdowns":[{"id":"countdown-v5","name":"版本五倒计时","targetUtc":"2030-05-06T07:08:09.0000000+00:00","tagIds":["tag-work"]}],"notes":[{"id":"note-v5","text":"版本五便签","isCompleted":false,"tagIds":["tag-work"]}]}' },
        [pscustomobject]@{ Version = 6; Json = '{"schemaVersion":6,"timeZoneId":"China Standard Time","displayPrecision":"Day","monthlySalary":15000,"workStart":"08:00","workEnd":"17:00","tags":[{"id":"tag-life","name":"生活"}],"countdowns":[{"id":"countdown-v6","name":"版本六倒计时","targetUtc":"2030-06-07T08:09:10.0000000+00:00","tagIds":[]}],"notes":[{"id":"note-v6","text":"版本六便签","date":"2030-06-07","isCompleted":false,"tagIds":["tag-life"]}]}' },
        [pscustomobject]@{ Version = 7; Json = '{"schemaVersion":7,"timeZoneId":"China Standard Time","displayPrecision":"Second","monthlySalary":20000.50,"workStart":"09:00","workEnd":"18:30","tags":[{"id":"tag-focus","name":"专注","color":"#FFD36B"}],"countdowns":[{"id":"countdown-v7","name":"版本七倒计时","targetUtc":"2030-07-08T09:10:11.0000000+00:00","tagIds":["tag-focus"]}],"notes":[{"id":"note-v7","text":"版本七便签","date":"2030-07-08","isCompleted":false,"tagIds":["tag-focus"],"reminderIntervalMinutes":30,"reminderStartUtc":"2030-07-08T01:00:00.0000000+00:00"}]}' },
        [pscustomobject]@{ Version = 8; Json = '{"schemaVersion":8,"timeZoneId":"China Standard Time","displayPrecision":"Second","monthlySalary":20000.50,"workStart":"09:00","workEnd":"18:30","tags":[{"id":"tag-focus","name":"专注","color":"#FFD36B"}],"countdowns":[{"id":"countdown-v8","name":"版本八倒计时","targetUtc":"2030-08-09T10:11:12.0000000+00:00","tagIds":["tag-focus"]}],"notes":[{"id":"note-v8","text":"版本八便签","date":"2030-08-09","isCompleted":false,"tagIds":["tag-focus"],"reminder":{"type":"none"}}]}' },
        # v9 的循环提醒已经开始：迁移出的 cursor 取决于迁移时刻，演练链必须把命令报告的时刻原样交给等价判定。
        [pscustomobject]@{ Version = 9; Json = '{"schemaVersion":9,"timeZoneId":"China Standard Time","displayPrecision":"Second","monthlySalary":20000.50,"workStart":"09:00","workEnd":"18:30","themePreference":"Night","tags":[],"countdowns":[{"id":"countdown-v9","name":"版本九倒计时","targetUtc":"2031-09-10T11:12:13.0000000+00:00","tagIds":[]}],"notes":[{"id":"note-v9-pending","text":"待送达一次提醒","date":"2031-09-10","isCompleted":false,"tagIds":[],"reminder":{"type":"once","firstDueUtc":"2031-09-10T01:30:00.0000000+00:00","delivery":"pending"}},{"id":"note-v9-delivered","text":"已送达一次提醒","date":"2031-09-10","isCompleted":false,"tagIds":[],"reminder":{"type":"once","firstDueUtc":"2031-09-10T02:30:00.0000000+00:00","delivery":"delivered"}},{"id":"note-v9-repeat","text":"已开始循环提醒","date":"2031-09-10","isCompleted":false,"tagIds":[],"reminder":{"type":"repeat","firstDueUtc":"2026-01-01T00:00:00.0000000+00:00","intervalMinutes":30}}]}' },
        [pscustomobject]@{ Version = 10; Json = '{"schemaVersion":10,"timeZoneId":"China Standard Time","displayPrecision":"Minute","monthlySalary":18000,"workStart":"08:30","workEnd":"17:30","themePreference":"Day","tags":[],"countdowns":[{"id":"countdown-v10","name":"版本十倒计时","targetUtc":"2032-10-11T12:13:14.0000000+00:00","tagIds":[],"reminderRules":[{"id":"rule-countdown-once","type":"absoluteOnce","scheduledUtc":"2032-10-11T10:00:00.0000000+00:00"},{"id":"rule-countdown-repeat","type":"fixedInterval","firstDueUtc":"2032-10-10T10:00:00.0000000+00:00","intervalMinutes":60}]}],"notes":[{"id":"note-v10","text":"版本十便签","date":"2032-10-11","isCompleted":false,"tagIds":[],"reminderRules":[{"id":"rule-note-once","type":"absoluteOnce","scheduledUtc":"2032-10-11T01:30:00.0000000+00:00"},{"id":"rule-note-repeat","type":"fixedInterval","firstDueUtc":"2032-10-11T02:00:00.0000000+00:00","intervalMinutes":30}]}],"reminderStates":{"rule-note-once":{"handledThroughUtc":"2032-10-11T01:30:00.0000000+00:00","lastDeliveredOccurrenceKey":"rule-note-once|2032-10-11T01:30:00.0000000+00:00","lastDispositionOccurrenceKey":"rule-note-once|2032-10-11T01:30:00.0000000+00:00","activeSnooze":null},"rule-note-repeat":{"handledThroughUtc":"2032-10-11T03:00:00.0000000+00:00","lastDeliveredOccurrenceKey":"rule-note-repeat|2032-10-11T03:00:00.0000000+00:00","lastDispositionOccurrenceKey":null,"activeSnooze":null}}}' },
        [pscustomobject]@{ Version = 11; Json = '{"schemaVersion":11,"timeZoneId":"China Standard Time","displayPrecision":"Minute","monthlySalary":18000,"workStart":"08:30","workEnd":"17:30","themePreference":"Day","tags":[],"countdowns":[{"id":"countdown-v11-a","name":"版本十一较近","targetUtc":"2032-10-11T12:13:14.0000000+00:00","tagIds":[],"reminderRules":[]},{"id":"countdown-v11-b","name":"版本十一较远","targetUtc":"2033-10-11T12:13:14.0000000+00:00","tagIds":[],"reminderRules":[]}],"notes":[],"reminderStates":{},"countdownOrderMode":"Custom","customCountdownOrderIds":["countdown-v11-b","countdown-v11-a"]}' }
    )
    # 每份副本都带两代既有备份：合法的 backup 1 迁移后应轮转为 backup 2。
    $migrationPreviousBackup = '{"schemaVersion":10,"timeZoneId":"China Standard Time","displayPrecision":"Minute","monthlySalary":0,"workStart":"09:00","workEnd":"18:00","themePreference":"Day","tags":[],"countdowns":[],"notes":[],"reminderStates":{}}'
    $migrationOlderBackup = ($migrationFixtures | Where-Object Version -eq 1).Json
    $migrationLiveFixture = ($migrationFixtures | Where-Object Version -eq 6).Json
    $writeSettingsFamily = {
        param([Parameter(Mandatory)] [string] $SettingsPath, [Parameter(Mandatory)] [string] $MainJson)
        $directory = Split-Path -Parent $SettingsPath
        if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
            New-Item -ItemType Directory -Path $directory | Out-Null
        }
        [System.IO.File]::WriteAllText($SettingsPath, $MainJson, $utf8NoBom)
        [System.IO.File]::WriteAllText("$SettingsPath.backup1", $migrationPreviousBackup, $utf8NoBom)
        [System.IO.File]::WriteAllText("$SettingsPath.backup2", $migrationOlderBackup, $utf8NoBom)
    }
    $readSettingsFamily = {
        param([Parameter(Mandatory)] [string] $SettingsPath)
        $family = [ordered]@{}
        foreach ($member in @(
                [pscustomobject]@{ Name = 'Main'; Path = $SettingsPath },
                [pscustomobject]@{ Name = 'Backup1'; Path = "$SettingsPath.backup1" },
                [pscustomobject]@{ Name = 'Backup2'; Path = "$SettingsPath.backup2" })) {
            $family[$member.Name] = if (Test-Path -LiteralPath $member.Path -PathType Leaf) {
                & $hashSingleFileSha256 $member.Path
            }
            else {
                $null
            }
        }
        [pscustomobject] $family
    }
    $formatSettingsFamily = {
        param([Parameter(Mandatory)] $Family)
        'main={0};backup1={1};backup2={2}' -f $Family.Main, $Family.Backup1, $Family.Backup2
    }
    $listDirectory = {
        param([Parameter(Mandatory)] [string] $Directory)
        @(Get-ChildItem -LiteralPath $Directory -Force | ForEach-Object Name | Sort-Object) -join ','
    }
    $assertMigrationRun = {
        param([Parameter(Mandatory)] $Run, [Parameter(Mandatory)] [string] $Name)
        Assert-Equal '' $Run.Stderr "${Name}：不写 stderr"
        $report = $Run.Stdout | ConvertFrom-Json -DateKind String
        Assert-ExactReportFields -Report $report -ExpectedNames $migrationReportFields -Name "${Name}：JSON 字段"
        Assert-Equal 1 ([int] $report.schemaVersion) "${Name}：JSON schema 版本"
        if (-not $report.succeeded) {
            Assert-Equal $false ([bool] $report.migrated) "${Name}：失败时不声称迁移"
            Assert-Equal $null $report.migrationUtc "${Name}：失败时没有迁移时刻"
            Assert-Equal $true (-not [string]::IsNullOrWhiteSpace([string] $report.message)) "${Name}：失败时给出明确消息"
        }
        [pscustomobject]@{ ExitCode = $Run.ExitCode; Report = $report; StartedUtc = $Run.StartedUtc; EndedUtc = $Run.EndedUtc }
    }
    $invokeSettingsMigration = {
        param([Parameter(Mandatory)] [string[]] $Arguments, [Parameter(Mandatory)] [string] $Name)
        $startedUtc = [DateTimeOffset]::UtcNow
        $run = Invoke-CapturedNativeProcess `
            -FilePath $migrationApplicationPath `
            -WorkingDirectory $migrationInstallRoot `
            -ArgumentList $Arguments
        $endedUtc = [DateTimeOffset]::UtcNow
        & $assertMigrationRun -Run ([pscustomobject]@{ ExitCode = $run.ExitCode; Stdout = $run.Stdout; Stderr = $run.Stderr; StartedUtc = $startedUtc; EndedUtc = $endedUtc }) -Name $Name
    }

    Copy-CountdownApplicationPayload -SourceHost $application -DestinationHost $migrationApplicationPath
    try {
        & $writeSettingsFamily -SettingsPath $migrationLiveSettingsPath -MainJson $migrationLiveFixture
        $migrationLiveOriginal = & $readSettingsFamily -SettingsPath $migrationLiveSettingsPath
        $migrationProgramListing = @(
            Get-ChildItem -LiteralPath $migrationProgramDirectory -File -Recurse |
                ForEach-Object { '{0}|{1}|{2}' -f $_.FullName, $_.Length, $_.LastWriteTimeUtc.Ticks }
        ) -join "`n"

        # ApplicationValidation 已跨过弹层门禁，无头迁移/复读/等价/错误校验 2 路并行消化并完全重叠在 ApplicationValidation 尾段内。
        $migrationCliConcurrency = 2
        $migrationPrepared = [System.Collections.Generic.List[object]]::new()
        $migrationRound1Specs = [System.Collections.Generic.List[object]]::new()
        foreach ($migrationFixture in $migrationFixtures) {
            $migrationVersion = [int] $migrationFixture.Version
            $migrationCase = "无界面迁移 schema v$migrationVersion"
            $migrationSettingsPath = Join-Path $testRoot "settings-migration-v$migrationVersion\settings.json"
            & $writeSettingsFamily -SettingsPath $migrationSettingsPath -MainJson $migrationFixture.Json
            $migrationBefore = & $readSettingsFamily -SettingsPath $migrationSettingsPath
            $migrationPrepared.Add([pscustomobject]@{
                Version = $migrationVersion
                Case = $migrationCase
                SettingsPath = $migrationSettingsPath
                Before = $migrationBefore
                Run = $null
                After = $null
            })
            $migrationRound1Specs.Add([pscustomobject]@{
                FilePath = $migrationApplicationPath
                WorkingDirectory = $migrationInstallRoot
                ArgumentList = @('--settings-migration', '--settings-file', $migrationSettingsPath)
            })
        }
        $migrationRound1Runs = Invoke-CapturedNativeProcessBatch -MaxConcurrency $migrationCliConcurrency -OnBatchProgress $syncCSharpPopupsGate -Specs $migrationRound1Specs.ToArray()
        & $syncCSharpPopupsGate

        $migrationReloadTargets = [System.Collections.Generic.List[object]]::new()
        $migrationReloadSpecs = [System.Collections.Generic.List[object]]::new()
        for ($idx = 0; $idx -lt $migrationPrepared.Count; $idx++) {
            $entry = $migrationPrepared[$idx]
            $migrationVersion = $entry.Version
            $migrationCase = $entry.Case
            $migrationSettingsPath = $entry.SettingsPath
            $migrationBefore = $entry.Before
            $migrationRun = & $assertMigrationRun -Run $migrationRound1Runs[$idx] -Name $migrationCase
            $entry.Run = $migrationRun
            Assert-Equal 0 $migrationRun.ExitCode "${migrationCase}：成功退出码"
            Assert-Equal $true ([bool] $migrationRun.Report.succeeded) "${migrationCase}：报告成功"
            $reportedMigrationUtc = [DateTimeOffset]::ParseExact(
                [string] $migrationRun.Report.migrationUtc,
                'o',
                [System.Globalization.CultureInfo]::InvariantCulture,
                [System.Globalization.DateTimeStyles]::RoundtripKind)
            Assert-Equal ([TimeSpan]::Zero) $reportedMigrationUtc.Offset "${migrationCase}：迁移时刻是 UTC"
            Assert-Equal $true (
                $reportedMigrationUtc -ge $migrationRun.StartedUtc.AddSeconds(-2) -and
                $reportedMigrationUtc -le $migrationRun.EndedUtc.AddSeconds(2)
            ) "${migrationCase}：迁移时刻取自本次运行的时钟"
            $migrationAfter = & $readSettingsFamily -SettingsPath $migrationSettingsPath
            $entry.After = $migrationAfter
            if ($migrationVersion -lt 11) {
                Assert-Equal $true ([bool] $migrationRun.Report.migrated) "${migrationCase}：报告发生迁移"
                Assert-Equal 'migrated' ([string] $migrationRun.Report.reasonCategory) "${migrationCase}：原因类别"
                Assert-Equal $migrationBefore.Main $migrationAfter.Backup1 "${migrationCase}：backup1 是迁移前主文件的原始字节"
                Assert-Equal $migrationBefore.Backup1 $migrationAfter.Backup2 "${migrationCase}：合法的旧 backup1 轮转为 backup2"
                $migrationWritten = Get-Content -LiteralPath $migrationSettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json -DateKind String
                Assert-Equal 11 ([int] $migrationWritten.schemaVersion) "${migrationCase}：落盘为当前 schema v11"
                $migrationReloadTargets.Add($entry)
                $migrationReloadSpecs.Add([pscustomobject]@{
                    FilePath = $migrationApplicationPath
                    WorkingDirectory = $migrationInstallRoot
                    ArgumentList = @('--settings-migration', '--settings-file', $migrationSettingsPath)
                })
            }
            else {
                Assert-Equal $false ([bool] $migrationRun.Report.migrated) "${migrationCase}：已是当前 schema 时报告没有迁移"
                Assert-Equal 'current-schema' ([string] $migrationRun.Report.reasonCategory) "${migrationCase}：原因类别"
                Assert-Equal (& $formatSettingsFamily -Family $migrationBefore) (
                    & $formatSettingsFamily -Family $migrationAfter
                ) "${migrationCase}：设置与两代备份逐字节不变"
            }
        }

        $migrationReloadRuns = Invoke-CapturedNativeProcessBatch -MaxConcurrency $migrationCliConcurrency -OnBatchProgress $syncCSharpPopupsGate -Specs $migrationReloadSpecs.ToArray()
        & $syncCSharpPopupsGate
        $migrationChainTargets = [System.Collections.Generic.List[object]]::new()
        $migrationChainSpecs = [System.Collections.Generic.List[object]]::new()
        for ($idx = 0; $idx -lt $migrationReloadTargets.Count; $idx++) {
            $entry = $migrationReloadTargets[$idx]
            $migrationCase = $entry.Case
            $migrationSettingsPath = $entry.SettingsPath
            $migrationReload = & $assertMigrationRun -Run $migrationReloadRuns[$idx] -Name "${migrationCase} 结果复读"
            Assert-Equal 0 $migrationReload.ExitCode "${migrationCase}：结果复读成功"
            Assert-Equal $false ([bool] $migrationReload.Report.migrated) "${migrationCase}：结果已是当前 schema"
            Assert-Equal 'current-schema' ([string] $migrationReload.Report.reasonCategory) "${migrationCase}：结果复读原因类别"
            Assert-Equal (& $formatSettingsFamily -Family $entry.After) (
                & $formatSettingsFamily -Family (& $readSettingsFamily -SettingsPath $migrationSettingsPath)
            ) "${migrationCase}：结果复读不改任何文件"
            if ($entry.Version -ge 3) {
                $migrationChainTargets.Add($entry)
                $migrationChainSpecs.Add([pscustomobject]@{
                    FilePath = $migrationApplicationPath
                    WorkingDirectory = $migrationInstallRoot
                    ArgumentList = @(
                        '--settings-equivalence',
                        '--before-settings', "$migrationSettingsPath.backup1",
                        '--after-settings', $migrationSettingsPath,
                        '--migration-utc', [string] $entry.Run.Report.migrationUtc)
                })
            }
        }

        $migrationChainRuns = Invoke-CapturedNativeProcessBatch -MaxConcurrency $migrationCliConcurrency -OnBatchProgress $syncCSharpPopupsGate -Specs $migrationChainSpecs.ToArray()
        & $syncCSharpPopupsGate
        for ($idx = 0; $idx -lt $migrationChainTargets.Count; $idx++) {
            $entry = $migrationChainTargets[$idx]
            $migrationCase = $entry.Case
            $migrationChain = $migrationChainRuns[$idx]
            Assert-Equal 0 $migrationChain.ExitCode "${migrationCase}：等价判定接受迁移结果；$($migrationChain.Stdout)"
            Assert-Equal 'migrated' ([string] ($migrationChain.Stdout | ConvertFrom-Json).reasonCategory) "${migrationCase}：等价判定原因类别"
        }

        foreach ($entry in $migrationPrepared) {
            Assert-Equal 'settings.json,settings.json.backup1,settings.json.backup2' (
                & $listDirectory -Directory (Split-Path -Parent $entry.SettingsPath)
            ) "$($entry.Case)：只留下设置与两代备份"
        }

        $migrationMissingPath = Join-Path $testRoot 'settings-migration-missing\settings.json'
        New-Item -ItemType Directory -Path (Split-Path -Parent $migrationMissingPath) | Out-Null
        $migrationCorruptPath = Join-Path $testRoot 'settings-migration-corrupt\settings.json'
        New-Item -ItemType Directory -Path (Split-Path -Parent $migrationCorruptPath) | Out-Null
        [System.IO.File]::WriteAllText($migrationCorruptPath, '{not-json', $utf8NoBom)
        $migrationCorruptHash = & $hashSingleFileSha256 $migrationCorruptPath
        # 只读主文件无法替换：迁移结果没有落盘，返回失败而不是声称成功。
        $migrationReadOnlyPath = Join-Path $testRoot 'settings-migration-read-only\settings.json'
        New-Item -ItemType Directory -Path (Split-Path -Parent $migrationReadOnlyPath) | Out-Null
        [System.IO.File]::WriteAllText($migrationReadOnlyPath, ($migrationFixtures | Where-Object Version -eq 3).Json, $utf8NoBom)
        $migrationReadOnlyHash = & $hashSingleFileSha256 $migrationReadOnlyPath
        [System.IO.File]::SetAttributes($migrationReadOnlyPath, [System.IO.FileAttributes]::ReadOnly)
        try {
            $migrationErrorRuns = Invoke-CapturedNativeProcessBatch -MaxConcurrency $migrationCliConcurrency -OnBatchProgress $syncCSharpPopupsGate -Specs @(
                [pscustomobject]@{ FilePath = $migrationApplicationPath; WorkingDirectory = $migrationInstallRoot; ArgumentList = @('--settings-migration', '--settings-file', $migrationMissingPath) },
                [pscustomobject]@{ FilePath = $migrationApplicationPath; WorkingDirectory = $migrationInstallRoot; ArgumentList = @('--settings-migration', '--settings-file', $migrationCorruptPath) },
                [pscustomobject]@{ FilePath = $migrationApplicationPath; WorkingDirectory = $migrationInstallRoot; ArgumentList = @('--settings-migration', '--settings-file', $migrationReadOnlyPath) },
                [pscustomobject]@{ FilePath = $migrationApplicationPath; WorkingDirectory = $migrationInstallRoot; ArgumentList = @('--settings-migration') },
                [pscustomobject]@{ FilePath = $migrationApplicationPath; WorkingDirectory = $migrationInstallRoot; ArgumentList = @('--settings-migration', '--settings-path', $migrationMissingPath) }
            )
        }
        finally {
            [System.IO.File]::SetAttributes($migrationReadOnlyPath, [System.IO.FileAttributes]::Normal)
        }
        & $syncCSharpPopupsGate

        $migrationMissing = & $assertMigrationRun -Run $migrationErrorRuns[0] -Name '无界面迁移缺失输入'
        Assert-Equal 1 $migrationMissing.ExitCode '无界面迁移缺失输入使用失败退出码'
        Assert-Equal 'invalid-input' ([string] $migrationMissing.Report.reasonCategory) '无界面迁移缺失输入原因类别'
        Assert-Equal $true (([string] $migrationMissing.Report.message).Contains($migrationMissingPath, [StringComparison]::Ordinal)) '无界面迁移缺失输入消息指出具体文件'
        Assert-Equal '' (& $listDirectory -Directory (Split-Path -Parent $migrationMissingPath)) '无界面迁移缺失输入不创建任何文件'

        $migrationCorrupt = & $assertMigrationRun -Run $migrationErrorRuns[1] -Name '无界面迁移损坏输入'
        Assert-Equal 1 $migrationCorrupt.ExitCode '无界面迁移损坏输入使用失败退出码'
        Assert-Equal 'invalid-settings' ([string] $migrationCorrupt.Report.reasonCategory) '无界面迁移损坏输入原因类别'
        Assert-Equal $migrationCorruptHash (& $hashSingleFileSha256 $migrationCorruptPath) '无界面迁移损坏输入保持原字节'
        Assert-Equal 'settings.json' (& $listDirectory -Directory (Split-Path -Parent $migrationCorruptPath)) '无界面迁移损坏输入不生成备份或临时文件'

        $migrationReadOnly = & $assertMigrationRun -Run $migrationErrorRuns[2] -Name '无界面迁移写入失败'
        Assert-Equal 1 $migrationReadOnly.ExitCode '无界面迁移写入失败使用失败退出码'
        Assert-Equal 'write-failed' ([string] $migrationReadOnly.Report.reasonCategory) '无界面迁移写入失败原因类别'
        Assert-Equal $migrationReadOnlyHash (& $hashSingleFileSha256 $migrationReadOnlyPath) '无界面迁移写入失败保持原字节'
        Assert-Equal 'settings.json' (& $listDirectory -Directory (Split-Path -Parent $migrationReadOnlyPath)) '无界面迁移写入失败不留下备份或临时文件'

        $migrationUsageCases = @(
            [pscustomobject]@{ Name = '缺少设置路径'; Run = $migrationErrorRuns[3] },
            [pscustomobject]@{ Name = '未知参数'; Run = $migrationErrorRuns[4] }
        )
        foreach ($migrationUsageCase in $migrationUsageCases) {
            $migrationUsage = & $assertMigrationRun -Run $migrationUsageCase.Run -Name "无界面迁移用法错误：$($migrationUsageCase.Name)"
            Assert-Equal 2 $migrationUsage.ExitCode "无界面迁移用法错误使用独立退出码：$($migrationUsageCase.Name)"
            Assert-Equal 'usage' ([string] $migrationUsage.Report.reasonCategory) "无界面迁移用法错误原因类别：$($migrationUsageCase.Name)"
        }

        Assert-Equal (& $formatSettingsFamily -Family $migrationLiveOriginal) (
            & $formatSettingsFamily -Family (& $readSettingsFamily -SettingsPath $migrationLiveSettingsPath)
        ) '无界面迁移不碰安装根里的现役设置与备份'
        Assert-Equal 'app,settings.json,settings.json.backup1,settings.json.backup2' (
            & $listDirectory -Directory $migrationInstallRoot
        ) '无界面迁移不在安装根写日志、回执或其他文件'
        Assert-Equal $migrationProgramListing (@(
                Get-ChildItem -LiteralPath $migrationProgramDirectory -File -Recurse |
                    ForEach-Object { '{0}|{1}|{2}' -f $_.FullName, $_.Length, $_.LastWriteTimeUtc.Ticks }
            ) -join "`n") '无界面迁移不改程序目录'

        # 正常启动参照：应用经普通交互启动迁移安装根里的现役设置。运行期间命令对迁移前的副本执行，
        # 落盘的设置与两代备份和正常启动逐字节相同，且命令不写应用日志、不触发单实例激活。
        $migrationAppProcess = Start-Process -FilePath $migrationApplicationPath -ArgumentList @(
            '--exit-after-ready-for-test',
            '--exit-after-ready-seconds',
            '6',
            '--settings-file',
            ('"{0}"' -f $migrationLiveSettingsPath),
            '--diagnostic-log-path',
            ('"{0}"' -f $migrationDiagnosticPath)
        ) -WorkingDirectory $migrationInstallRoot -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $testRoot 'settings-migration-app.stdout.txt') `
            -RedirectStandardError $migrationAppErrorPath
        $migrationReadyDeadline = [DateTimeOffset]::UtcNow.AddSeconds(30)
        $migrationAppReady = $false
        while (-not $migrationAppReady -and
            -not $migrationAppProcess.HasExited -and
            [DateTimeOffset]::UtcNow -lt $migrationReadyDeadline) {
            $migrationAppReady = (Read-SharedTestEvidenceText -Path $migrationDiagnosticPath).Contains(
                '"event":"WindowReady"',
                [StringComparison]::Ordinal)
            if (-not $migrationAppReady) {
                Start-Sleep -Milliseconds 100
            }
        }
        if (-not $migrationAppReady) {
            throw "正常启动参照未进入窗口就绪：$(Read-SharedTestEvidenceText -Path $migrationAppErrorPath)"
        }

        $migrationLiveStarted = & $readSettingsFamily -SettingsPath $migrationLiveSettingsPath
        Assert-Equal $migrationLiveOriginal.Main $migrationLiveStarted.Backup1 '正常启动参照把迁移前的现役设置轮转为 backup1'
        $migrationCopyPath = Join-Path $testRoot 'settings-migration-running\settings.json'
        & $writeSettingsFamily -SettingsPath $migrationCopyPath -MainJson $migrationLiveFixture
        $migrationCopyRun = & $invokeSettingsMigration -Arguments @('--settings-migration', '--settings-file', $migrationCopyPath) -Name '应用运行期间的无界面迁移'
        $migrationAppProcess.Refresh()
        Assert-Equal $false $migrationAppProcess.HasExited '命令返回时正在运行的应用仍存活'
        Assert-Equal 0 $migrationCopyRun.ExitCode '应用运行期间命令对副本成功迁移'
        Assert-Equal $true ([bool] $migrationCopyRun.Report.migrated) '应用运行期间命令报告发生迁移'
        Assert-Equal (& $formatSettingsFamily -Family $migrationLiveStarted) (
            & $formatSettingsFamily -Family (& $readSettingsFamily -SettingsPath $migrationCopyPath)
        ) '命令落盘的设置与两代备份和正常启动的迁移逐字节相同'

        # 与运行中实例同一安装根、同一设置路径的命令也不进单实例：现役设置已被正常启动迁移为当前 schema，
        # 命令只读不写，运行中的实例收不到激活请求。
        $migrationLiveRun = & $invokeSettingsMigration -Arguments @('--settings-migration', '--settings-file', $migrationLiveSettingsPath) -Name '应用运行期间对现役路径的无界面迁移'
        $migrationAppProcess.Refresh()
        Assert-Equal $false $migrationAppProcess.HasExited '现役路径命令返回时正在运行的应用仍存活'
        Assert-Equal 0 $migrationLiveRun.ExitCode '应用运行期间现役路径命令成功'
        Assert-Equal 'current-schema' ([string] $migrationLiveRun.Report.reasonCategory) '应用运行期间现役设置已是当前 schema'
        Assert-Equal (& $formatSettingsFamily -Family $migrationLiveStarted) (
            & $formatSettingsFamily -Family (& $readSettingsFamily -SettingsPath $migrationLiveSettingsPath)
        ) '应用运行期间命令不碰现役设置'

        if (-not $migrationAppProcess.WaitForExit(45000)) {
            throw '正常启动参照未在自退期限内结束。'
        }
        $migrationAppProcess.WaitForExit()
        Assert-Equal 0 $migrationAppProcess.ExitCode '正常启动参照按测试参数正常退出'
        $migrationEntries = @(
            (Read-SharedTestEvidenceText -Path $migrationDiagnosticPath) -split "`r?`n" |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
                ForEach-Object { $_ | ConvertFrom-Json }
        )
        Assert-Equal 0 @($migrationEntries | Where-Object { [int] $_.processId -ne $migrationAppProcess.Id }).Count '命令不写正在运行应用的诊断日志'
        Assert-Equal 0 @($migrationEntries | Where-Object { ([string] $_.event).StartsWith('InstanceActivation', [StringComparison]::Ordinal) }).Count '命令不触发单实例激活'
        Assert-Equal 1 @($migrationEntries | Where-Object event -eq 'ProcessExited').Count '正常启动参照完整退出'
    }
    finally {
        try {
            if ($null -ne $migrationAppProcess) {
                try {
                    if (-not $migrationAppProcess.HasExited) {
                        $migrationAppProcess.Kill()
                        [void] $migrationAppProcess.WaitForExit(5000)
                    }
                }
                finally {
                    $migrationAppProcess.Dispose()
                }
            }
        }
        finally {
            Remove-CountdownApplicationPayload -DestinationHost $migrationApplicationPath
        }
    }
    Write-TestSegmentTiming -Name 'SettingsMigrationCli'
    }
    $allowPhase2WindowShards = $true

    while (-not $appValidationHandle.Process.HasExited) {
        Pump-CSharpBackgroundWpfPool
        Start-Sleep -Milliseconds 150
    }
    Pump-CSharpBackgroundWpfPool
    $applicationValidationResult = Complete-IsolatedCSharpBackgroundRunner -Handle $appValidationHandle
    [Console]::Error.WriteLine(('[test-segment] name=ApplicationValidationWall seconds={0:F3}' -f $applicationValidationResult.ElapsedSeconds))
    if ($applicationValidationResult.ExitCode -ne 0) {
        $applicationValidationFailureDetail = @(
            "独立窗口验证 --validate-only 失败，退出码：$($applicationValidationResult.ExitCode)。",
            "标准输出：$([Environment]::NewLine)$($applicationValidationResult.Stdout)",
            "标准错误：$([Environment]::NewLine)$($applicationValidationResult.Stderr)"
        ) -join [Environment]::NewLine
        throw $applicationValidationFailureDetail
    }
    $applicationValidationOutput = [string] $applicationValidationResult.Stdout
    Save-CSharpValidationEvidence -Name 'application-validation.json' -Text $applicationValidationOutput
    $applicationValidationDocument = [System.Text.Json.JsonDocument]::Parse($applicationValidationOutput)
    try {
        $applicationValidationJsonKinds = [System.Collections.Generic.Dictionary[string, string]]::new(
            [System.StringComparer]::Ordinal)
        $applicationValidationPropertyNames = @(
            foreach ($property in $applicationValidationDocument.RootElement.EnumerateObject()) {
                $jsonKind = switch ($property.Value.ValueKind.ToString()) {
                    'Null' { 'Null' }
                    'True' { 'Boolean' }
                    'False' { 'Boolean' }
                    'String' { 'String' }
                    'Object' { 'Object' }
                    'Array' { 'Array' }
                    'Number' { 'Number' }
                    default { throw "未知的 validate-only JSON 值类型：$($property.Value.ValueKind)" }
                }
                $applicationValidationJsonKinds.Add($property.Name, $jsonKind)
                $property.Name
            }
        )
    }
    finally {
        $applicationValidationDocument.Dispose()
    }
    $applicationValidation = $applicationValidationOutput | ConvertFrom-Json
    # 参考基线过期已延后时，复述基线比对结果的断言（Validated、门禁、实拍与基线 SHA、像素阈值、残留诊断）
    # 留到重拍后的重跑；其余断言照常执行，套件收尾以 75 退出。
    $deferredReferenceBaselines = @(
        if ($null -ne $applicationValidation.PSObject.Properties['DeferredReferenceBaselineFailures']) {
            $applicationValidation.DeferredReferenceBaselineFailures
        })
    $mainReferenceBaselineDeferred = @($deferredReferenceBaselines |
        Where-Object { ([string] $_).StartsWith('MainReferenceBaseline ', [StringComparison]::Ordinal) }).Count -gt 0
    $floatingReferenceBaselineDeferred = @($deferredReferenceBaselines |
        Where-Object { ([string] $_).StartsWith('FloatingReferenceBaseline ', [StringComparison]::Ordinal) }).Count -gt 0
    $applicationValidationDiagnosticEvents = @(
        Get-Content -LiteralPath $applicationValidationDiagnosticPath |
            ForEach-Object { ($_ | ConvertFrom-Json).event }
    )
    $syntheticTrayLogCount = @(
        $applicationValidationDiagnosticEvents |
            Where-Object { $_ -in @('FloatingWindowMinimizedToTray', 'FloatingWindowRestoredFromTray') }
    ).Count
    $validationResourcesReleasedIndex = [Array]::IndexOf(
        [object[]] $applicationValidationDiagnosticEvents,
        'ValidationResourcesReleased'
    )
    $validationCompletedIndex = [Array]::IndexOf(
        [object[]] $applicationValidationDiagnosticEvents,
        'ValidationCompleted'
    )
    Assert-Equal 0 $syntheticTrayLogCount 'validate-only 托盘演练不伪造用户操作日志'
    Assert-Equal $true (
        $validationResourcesReleasedIndex -ge 0 -and
        $validationCompletedIndex -gt $validationResourcesReleasedIndex
    ) 'validate-only 在报告完成前释放真实 WPF 场景资源'
    Assert-Equal $themeExerciseHash (Get-FileHash -LiteralPath $themeExercisePath -Algorithm SHA256).Hash '主题迁移启动用例（Auto→日间）不报错且不被强制回写'
    Assert-Equal 'Auto' ([string] (Get-Content -LiteralPath $themeExercisePath -Raw -Encoding UTF8 | ConvertFrom-Json).themePreference) '主题迁移启动用例隔离设置保留旧 Auto 偏好'
    Assert-Equal 'Day' ([string]::Join(',', @($applicationValidation.FloatingThemeBoundaryModes))) '旧 Auto 主题设置启动一律按日间解释：悬浮窗'
    Assert-Equal '#FFEEEAF9' ([string] $applicationValidation.MainThemeBackgroundColors) '旧 Auto 主题设置启动一律按日间解释：主窗口背景'
    Write-TestSegmentTiming -Name 'ApplicationValidationRun'

    # 阶段 2 首段（~20s）先顺序执行轻量单进程断言（NightMigration / PersistenceFailureFixture /
    # ApplicationValidationAssertions / FatalDiagnosticExercise），保护刚起步的 Shard 2/3 全部 200ms/300ms 敏感场景；
    # 随后再点源执行下方的直接启动（3 波×2 路）、桌面快捷方式与外部关闭，并与后台 NoteExercise / OrdinaryActivation 重叠收口。
    $runDirectAndShortcutLaunch = {
    # #275 直接启动：安装根里只有程序目录和用户数据，没有 adapter、启动请求和安装根随包资源。
    # 工作目录放一份诱饵 adapter：安装根只能由程序目录的位置决定。联网拉取经本机即时返回 502 的
    # 拒绝代理在毫秒级失败（避免未监听端口在 Windows 上触发 2 秒 TCP SYN 重试），节假日日历是否就绪只取决于程序目录随包数据与安装根缓存。

    function Start-DirectProgramLaunch {
        param(
            [Parameter(Mandatory)] [string] $Application,
            [Parameter(Mandatory)] [string] $InstallRoot,
            [Parameter(Mandatory)] [string] $WorkingDirectory
        )

        $refusingProxy = [CountdownFastRefusingProxy]::new()
        try {
            $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Application)
            $startInfo.WorkingDirectory = $WorkingDirectory
            $startInfo.UseShellExecute = $false
            $startInfo.CreateNoWindow = $true
            $startInfo.RedirectStandardOutput = $true
            $startInfo.RedirectStandardError = $true
            $startInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
            $startInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
            foreach ($argument in @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '3')) {
                $startInfo.ArgumentList.Add($argument)
            }
            foreach ($proxyVariable in @('HTTPS_PROXY', 'HTTP_PROXY', 'ALL_PROXY')) {
                $startInfo.Environment[$proxyVariable] = "http://127.0.0.1:$($refusingProxy.Port)"
            }
            [void] $startInfo.Environment.Remove('NO_PROXY')
            $process = [System.Diagnostics.Process]::Start($startInfo)
            return [pscustomobject]@{
                InstallRoot = $InstallRoot
                Process = $process
                StdoutTask = $process.StandardOutput.ReadToEndAsync()
                StderrTask = $process.StandardError.ReadToEndAsync()
                RefusingProxy = $refusingProxy
            }
        }
        catch {
            $refusingProxy.Dispose()
            throw
        }
    }

    function Complete-DirectProgramLaunch {
        param([Parameter(Mandatory)] [object] $Handle)

        try {
            # 代理毫秒级拒连后就绪即完成离线回退，1 秒后按测试开关自退；有界等待覆盖隔离桌面冷启动。
            $exited = $Handle.Process.WaitForExit(90000)
            if (-not $exited) {
                $Handle.Process.Kill()
                [void] $Handle.Process.WaitForExit(5000)
            }
            $receiptText = Read-SharedTestEvidenceText -Path (Join-Path $Handle.InstallRoot 'runtime-status.json')
            [pscustomobject]@{
                ProcessId = $Handle.Process.Id
                Exited = $exited
                ExitCode = if ($exited) { $Handle.Process.ExitCode } else { $null }
                Receipt = if ([string]::IsNullOrWhiteSpace($receiptText)) { $null } else { $receiptText | ConvertFrom-Json }
                Stdout = $Handle.StdoutTask.GetAwaiter().GetResult()
                Stderr = $Handle.StderrTask.GetAwaiter().GetResult()
            }
        }
        finally {
            if ($null -ne $Handle.Process) {
                if (-not $Handle.Process.HasExited) {
                    $Handle.Process.Kill()
                    [void] $Handle.Process.WaitForExit(5000)
                }
                $Handle.Process.Dispose()
            }
            $Handle.RefusingProxy.Dispose()
        }
    }

    function Copy-CountdownDirectoryFast {
        param(
            [Parameter(Mandatory)] [string] $SourceDirectory,
            [Parameter(Mandatory)] [string] $DestinationDirectory
        )

        # 严禁对 app\ 建硬链接：若进程被中断，残留硬链接会阻止 safe-tree-delete 清理 app\；改用 2 路 C# 并行真拷贝。
        [MinminCountdownFastIo]::CopyDirectoryFast($SourceDirectory, $DestinationDirectory)
    }

    function Assert-DirectProgramLaunchReady {
        param(
            [Parameter(Mandatory)] $Launch,
            [Parameter(Mandatory)] [string] $DecoyRoot,
            [Parameter(Mandatory)] [string] $Name
        )

        $detail = "exit=$($Launch.ExitCode)；stderr=$($Launch.Stderr)；诱饵工作目录内容=$(
            @(Get-ChildItem -LiteralPath $DecoyRoot -Recurse -Force | ForEach-Object { $_.Name }) -join ',')；诱饵目录回执=$(
            (Read-SharedTestEvidenceText -Path (Join-Path $DecoyRoot 'runtime-status.json')) -replace '\s+', ' ')"
        Assert-Equal $true $Launch.Exited "$Name 在有界期限内按测试开关自退；$detail"
        Assert-Equal 0 $Launch.ExitCode "$Name 正常退出；$detail"
        Assert-Equal $true ($null -ne $Launch.Receipt) "$Name 在安装根写出运行状态回执；$detail"
        Assert-Equal 5 ([int] $Launch.Receipt.schemaVersion) "$Name 回执 schemaVersion"
        Assert-Equal 'window-ready' ([string] $Launch.Receipt.stage) "$Name 回执在悬浮窗首帧后写出"
        Assert-Equal $Launch.ProcessId ([int] $Launch.Receipt.processId) "$Name 回执属于这次启动的 EXE"
        Assert-Equal ([System.Diagnostics.Process]::GetCurrentProcess().SessionId) ([int] $Launch.Receipt.sessionId) "$Name 回执属于当前会话"
        Assert-Equal 'Ready' ([string] $Launch.Receipt.calendarState) "$Name 离线时节假日日历就绪；$detail"
        Assert-Equal 'China Standard Time' ([string] $Launch.Receipt.timeZoneId) "$Name 回执保留北京时间时区标识"
        $receiptFields = @($Launch.Receipt.PSObject.Properties.Name | Sort-Object -CaseSensitive)
        Assert-Equal 'calendarState,processId,readyAtUtc,schemaVersion,sessionId,stage,timeZoneId' ($receiptFields -join ',') `
            "$Name 回执精确字段集不含启动令牌或 adapter 路径"
        $receiptReadyAtUtc = [DateTimeOffset]::MinValue
        Assert-Equal $true ([DateTimeOffset]::TryParse([string] $Launch.Receipt.readyAtUtc, [ref] $receiptReadyAtUtc)) `
            "$Name 回执保留可解析的首帧 UTC 时刻"
    }

    $directLaunchRoot = Join-Path $testRoot 'direct-program-launch'
    $directInstallRoot = Join-Path $directLaunchRoot 'install-root'
    $directProgramDirectory = Join-Path $directInstallRoot 'app'
    $directDecoyRoot = Join-Path $directLaunchRoot 'decoy-working-directory'
    New-Item -ItemType Directory -Path $directInstallRoot, $directDecoyRoot | Out-Null
    $directBeijingYear = [System.TimeZoneInfo]::ConvertTimeBySystemTimeZoneId(
        [DateTimeOffset]::UtcNow, 'China Standard Time').Year
    Copy-CountdownDirectoryFast -SourceDirectory (Split-Path -Parent $application) -DestinationDirectory $directProgramDirectory
    [System.IO.File]::WriteAllText((Join-Path $directDecoyRoot '敏敏子倒计时.ps1'), '# decoy only: never read or executed', $utf8NoBom)
    $directSettingsPath = Join-Path $directInstallRoot 'settings.json'
    [System.IO.File]::WriteAllText($directSettingsPath, $fixture, $utf8NoBom)
    $directProgramApplication = Join-Path $directProgramDirectory 'MinminCountdown.exe'
    $directProgramFilesBefore = @(
        Get-ChildItem -LiteralPath $directProgramDirectory -File -Recurse |
            ForEach-Object { [System.IO.Path]::GetRelativePath($directProgramDirectory, $_.FullName) })

    # 正常启动完全不消费旧安装器文件。每个反例放入独立安装根（零拷贝联接 app）与直接启动/安装根缓存分 3 波 2 路并行。
    $legacyStartupCases = @(
        [pscustomobject]@{
            Name = 'active 启动请求与损坏验收文件'
            StartupRequest = '{"schemaVersion":1,"launchToken":"legacy-active","requestedAtUtc":"2026-07-20T02:16:00.0000000+00:00","acceptanceReadOnly":true,"acceptanceState":"active"}'
            AcceptanceStatus = '{broken-json'
        },
        [pscustomobject]@{
            Name = '损坏启动请求'
            StartupRequest = '{broken-json'
            AcceptanceStatus = $null
        },
        [pscustomobject]@{
            Name = 'finalized 启动请求'
            StartupRequest = '{"schemaVersion":1,"launchToken":"legacy-finalized","requestedAtUtc":"2026-07-20T02:16:00.0000000+00:00","acceptanceReadOnly":false,"acceptanceState":"finalized"}'
            AcceptanceStatus = '{"schemaVersion":1,"stage":"finalized-ready","launchToken":"legacy-finalized"}'
        },
        [pscustomobject]@{
            Name = '未知 schema 启动请求'
            StartupRequest = '{"schemaVersion":999,"launchToken":"legacy-unknown","requestedAtUtc":"2026-07-20T02:16:00.0000000+00:00","acceptanceReadOnly":true,"acceptanceState":"active"}'
            AcceptanceStatus = $null
        }
    )
    $legacyPreparedCases = [System.Collections.Generic.List[object]]::new()
    try {
        for ($legacyIdx = 0; $legacyIdx -lt $legacyStartupCases.Count; $legacyIdx++) {
            $legacyCase = $legacyStartupCases[$legacyIdx]
            $legacyCaseRoot = Join-Path $directLaunchRoot "legacy-case-$legacyIdx"
            $legacyInstallRoot = Join-Path $legacyCaseRoot 'install-root'
            $legacyAppExe = Join-Path $legacyInstallRoot 'app\MinminCountdown.exe'
            $legacyDecoyRoot = Join-Path $legacyCaseRoot 'decoy-working-directory'
            New-Item -ItemType Directory -Path $legacyInstallRoot, $legacyDecoyRoot | Out-Null
            Copy-CountdownApplicationPayload -SourceHost $application -DestinationHost $legacyAppExe
            [System.IO.File]::WriteAllText((Join-Path $legacyDecoyRoot '敏敏子倒计时.ps1'), '# decoy only: never read or executed', $utf8NoBom)
            $legacySettingsPath = Join-Path $legacyInstallRoot 'settings.json'
            $legacyStartupPath = Join-Path $legacyInstallRoot 'startup-request.json'
            $legacyAcceptancePath = Join-Path $legacyInstallRoot 'acceptance-status.json'
            [System.IO.File]::WriteAllText($legacySettingsPath, $fixture, $utf8NoBom)
            [System.IO.File]::WriteAllText($legacyStartupPath, $legacyCase.StartupRequest, $utf8NoBom)
            if ($null -ne $legacyCase.AcceptanceStatus) {
                [System.IO.File]::WriteAllText($legacyAcceptancePath, $legacyCase.AcceptanceStatus, $utf8NoBom)
            }
            $legacyPreparedCases.Add([pscustomobject]@{
                Case = $legacyCase
                InstallRoot = $legacyInstallRoot
                AppExe = $legacyAppExe
                DecoyRoot = $legacyDecoyRoot
                SettingsPath = $legacySettingsPath
                StartupPath = $legacyStartupPath
                AcceptancePath = $legacyAcceptancePath
                StartupHash = (Get-FileHash -LiteralPath $legacyStartupPath -Algorithm SHA256).Hash
                Launch = $null
            })
        }

        $assertLegacyCaseResult = {
            param([Parameter(Mandatory)] $Entry)
            $legacyCase = $Entry.Case
            Assert-DirectProgramLaunchReady -Launch $Entry.Launch -DecoyRoot $Entry.DecoyRoot -Name $legacyCase.Name
            $legacySettings = Get-Content -LiteralPath $Entry.SettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
            Assert-Equal 11 ([int] $legacySettings.schemaVersion) "$($legacyCase.Name) 不阻止旧设置迁移保存"
            Assert-Equal $Entry.StartupHash (Get-FileHash -LiteralPath $Entry.StartupPath -Algorithm SHA256).Hash `
                "$($legacyCase.Name) 不被正常启动改写"
            $unexpectedAcceptanceCreated = $null -eq $legacyCase.AcceptanceStatus -and
                (Test-Path -LiteralPath $Entry.AcceptancePath -PathType Leaf)
            Assert-Equal $false $unexpectedAcceptanceCreated "$($legacyCase.Name) 不创建验收确认回执"
            Assert-Equal '敏敏子倒计时.ps1' (@(Get-ChildItem -LiteralPath $Entry.DecoyRoot -Recurse -Force | ForEach-Object { $_.Name }) -join ',') `
                "$($legacyCase.Name) 不往工作目录写任何文件"
        }

        # 波次 1（2 路并行）：直接启动 + 反例 0（避免 3 路叠加 4 分片与 NoteExercise 挤占空闲核）
        $wave1Direct = Start-DirectProgramLaunch -Application $directProgramApplication -InstallRoot $directInstallRoot -WorkingDirectory $directDecoyRoot
        $wave1Legacy0 = Start-DirectProgramLaunch -Application $legacyPreparedCases[0].AppExe -InstallRoot $legacyPreparedCases[0].InstallRoot -WorkingDirectory $legacyPreparedCases[0].DecoyRoot
        $directLaunch = Complete-DirectProgramLaunch -Handle $wave1Direct
        $legacyPreparedCases[0].Launch = Complete-DirectProgramLaunch -Handle $wave1Legacy0

        Assert-DirectProgramLaunchReady -Launch $directLaunch -DecoyRoot $directDecoyRoot -Name '直接启动'
        $directEvents = @(
            Get-Content -LiteralPath (Join-Path $directInstallRoot 'logs\application.jsonl') -Encoding UTF8 |
                ForEach-Object { [string] ($_ | ConvertFrom-Json).event })
        foreach ($expectedEvent in @('ProcessStarted', 'WindowReady', 'HolidayCalendarReady')) {
            Assert-Equal $true ($expectedEvent -in $directEvents) "直接启动的诊断日志写在安装根并记录 $expectedEvent"
        }
        foreach ($unexpectedEvent in @('AcceptanceReadOnlyEnabled', 'FatalUnhandledException', 'HolidayCalendarUnavailable')) {
            Assert-Equal $false ($unexpectedEvent -in $directEvents) "直接启动不出现 $unexpectedEvent"
        }
        $directSettings = Get-Content -LiteralPath $directSettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
        Assert-Equal 11 ([int] $directSettings.schemaVersion) '直接启动可编辑：安装根的旧版设置被迁移并写回原处'
        Assert-Equal $false (Test-Path -LiteralPath (Join-Path $directInstallRoot 'startup-request.json')) `
            '缺少启动请求的正常启动不创建启动请求'
        Assert-Equal $false (Test-Path -LiteralPath (Join-Path $directInstallRoot 'acceptance-status.json')) `
            '缺少验收文件的正常启动不创建验收确认回执'
        & $assertLegacyCaseResult -Entry $legacyPreparedCases[0]

        # 波次 2（2 路并行）：安装根缓存优先 + 反例 1
        # 安装根缓存优先于随包数据：程序目录里当年的随包数据换成无效内容、安装根放一份有效缓存，
        # 日历仍就绪只能来自安装根的节假日缓存。
        $directPackagedYearPath = Join-Path $directProgramDirectory "holiday-data\$directBeijingYear.json"
        $directCacheDirectory = Join-Path $directInstallRoot 'holiday-cache'
        New-Item -ItemType Directory -Path $directCacheDirectory | Out-Null
        Copy-Item -LiteralPath $directPackagedYearPath -Destination (Join-Path $directCacheDirectory "$directBeijingYear.json")
        [System.IO.File]::WriteAllText($directPackagedYearPath, '{}', $utf8NoBom)
        $wave2Cache = Start-DirectProgramLaunch -Application $directProgramApplication -InstallRoot $directInstallRoot -WorkingDirectory $directDecoyRoot
        $wave2Legacy1 = Start-DirectProgramLaunch -Application $legacyPreparedCases[1].AppExe -InstallRoot $legacyPreparedCases[1].InstallRoot -WorkingDirectory $legacyPreparedCases[1].DecoyRoot
        $directCacheLaunch = Complete-DirectProgramLaunch -Handle $wave2Cache
        $legacyPreparedCases[1].Launch = Complete-DirectProgramLaunch -Handle $wave2Legacy1
        & $assertLegacyCaseResult -Entry $legacyPreparedCases[1]
        Assert-DirectProgramLaunchReady -Launch $directCacheLaunch -DecoyRoot $directDecoyRoot -Name '安装根缓存直接启动'

        # 波次 3（2 路并行）：反例 2 + 反例 3
        $wave3Legacy2 = Start-DirectProgramLaunch -Application $legacyPreparedCases[2].AppExe -InstallRoot $legacyPreparedCases[2].InstallRoot -WorkingDirectory $legacyPreparedCases[2].DecoyRoot
        $wave3Legacy3 = Start-DirectProgramLaunch -Application $legacyPreparedCases[3].AppExe -InstallRoot $legacyPreparedCases[3].InstallRoot -WorkingDirectory $legacyPreparedCases[3].DecoyRoot
        $legacyPreparedCases[2].Launch = Complete-DirectProgramLaunch -Handle $wave3Legacy2
        $legacyPreparedCases[3].Launch = Complete-DirectProgramLaunch -Handle $wave3Legacy3
        & $assertLegacyCaseResult -Entry $legacyPreparedCases[2]
        & $assertLegacyCaseResult -Entry $legacyPreparedCases[3]
    }
    finally {
        foreach ($entry in $legacyPreparedCases) {
            Remove-CountdownApplicationPayload -DestinationHost $entry.AppExe
        }
    }

    $directProgramFilesAfter = @(
        Get-ChildItem -LiteralPath $directProgramDirectory -File -Recurse |
            ForEach-Object { [System.IO.Path]::GetRelativePath($directProgramDirectory, $_.FullName) })
    Assert-Equal '' (@($directProgramFilesAfter | Where-Object { $_ -notin $directProgramFilesBefore }) -join ',') `
        '直接启动不在程序目录写设置、备份、日志、回执或节假日缓存'
    Assert-Equal $directProgramFilesBefore.Count $directProgramFilesAfter.Count '直接启动不增删程序目录文件'
    Assert-Equal '敏敏子倒计时.ps1' (@(Get-ChildItem -LiteralPath $directDecoyRoot -Recurse -Force | ForEach-Object { $_.Name }) -join ',') `
        '直接启动不把工作目录里的 adapter 当安装根，也不往那里写任何文件'
    Pump-CSharpBackgroundWpfPool
    Write-TestSegmentTiming -Name 'DirectProgramLaunch'

    # 独立普通激活子进程（独立 temp 根/管道/互斥体）在专属隔离桌面后台启动，
    # 与 DesktopShortcutLaunch / ExternalClose / InteractiveLaunch 重叠隐藏串行启动耗时；
    # ExternalClose 保持内联执行以防在空闲核受限时与多路分片争核。
    $script:ordinaryActivationHandle = Start-IsolatedCSharpBackgroundRunner `
        -Label 'ordinary-activation' `
        -FilePath $pwsh `
        -WorkingDirectory $PSScriptRoot `
        -DesktopName 'MinminSuiteIso-CSharpAct' `
        -ArgumentList @(
            '-NoLogo',
            '-NoProfile',
            '-NonInteractive',
            '-File',
            $PSCommandPath,
            '-InstanceActivationOnly'
        )

    # #281 桌面快捷方式：安装器的登记函数用生产 port（WScript.Shell）在本次测试根下的临时桌面目录里创建 敏敏子倒计时.lnk，
    # 指向上面的已安装 EXE；不碰真实桌面。打开快捷方式走 ShellExecute（与双击同一条路径：解析 .lnk 后启动目标）。
    # 没有实例在运行时打开：启动的是已安装 EXE、不带参数，这个进程在安装根写出 window-ready 回执（悬浮窗首帧已渲染）。
    # 隔离桌面没有 Shell 托盘，不带测试开关的实例在首帧之后按普通启动的规则因原生托盘失败退出（见 ordinary-no-shell 段），
    # 所以“启动后常驻、托盘图标可用”留给真实桌面上的人工核对。已安装 EXE 作为主实例运行、悬浮窗收在托盘时再打开快捷方式：
    # 第二个实例经单实例激活把已有的悬浮窗恢复为可见正常状态，收到确认后正常退出，悬浮窗仍只有一个。
    function Start-DesktopShortcutForTest {
        param([Parameter(Mandatory)] [string] $Path)

        $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Path)
        $startInfo.UseShellExecute = $true
        $process = [System.Diagnostics.Process]::Start($startInfo)
        if ($null -eq $process) {
            throw "打开快捷方式没有得到它启动的进程：$Path"
        }
        $process
    }

    function Wait-DirectWindowReadyReceipt {
        param(
            [Parameter(Mandatory)] [string] $Path,
            [Parameter(Mandatory)] [System.Diagnostics.Process] $Process
        )

        # 有界等待覆盖隔离桌面上的冷启动；进程先退出时再读一次回执就停。应用原子替换回执的瞬间读不到时下一轮再读。
        $deadline = [DateTimeOffset]::UtcNow.AddSeconds(90)
        while ($true) {
            $exited = $Process.HasExited
            $receiptText = try { Read-SharedTestEvidenceText -Path $Path } catch [System.IO.IOException], [System.UnauthorizedAccessException] { '' }
            if (-not [string]::IsNullOrWhiteSpace($receiptText)) {
                $receipt = try { $receiptText | ConvertFrom-Json } catch { $null }
                if ($null -ne $receipt -and [string] $receipt.stage -eq 'window-ready' -and [int] $receipt.processId -eq $Process.Id) {
                    return $receipt
                }
            }
            if ($exited -or [DateTimeOffset]::UtcNow -ge $deadline) {
                return $null
            }
            Start-Sleep -Milliseconds 100
        }
    }

    $shortcutDesktop = Join-Path $directLaunchRoot 'desktop'
    New-Item -ItemType Directory -Path $shortcutDesktop | Out-Null
    $shortcutInstallerModulePath = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'Countdown.Installer.psm1'))
    $shortcutLoadedInstallers = @(Get-Module -Name 'Countdown.Installer')
    $shortcutInstallerModule = if ($shortcutLoadedInstallers.Count -eq 1 -and
        -not [string]::IsNullOrWhiteSpace($shortcutLoadedInstallers[0].Path) -and
        [string]::Equals([System.IO.Path]::GetFullPath($shortcutLoadedInstallers[0].Path), $shortcutInstallerModulePath, [System.StringComparison]::OrdinalIgnoreCase)) {
        $shortcutLoadedInstallers[0]
    }
    else {
        Import-Module $shortcutInstallerModulePath -Force -PassThru
    }
    $shortcutRegistration = & $shortcutInstallerModule {
        param([string] $DesktopDirectory, [string] $ExecutablePath)
        Register-CountdownDesktopShortcut -DesktopDirectory $DesktopDirectory -ExecutablePath $ExecutablePath -Ports (New-CountdownInstallerWindowsPorts)
    } $shortcutDesktop $directProgramApplication
    Assert-Equal 'created' ([string] $shortcutRegistration.action) '安装器在临时桌面上创建快捷方式'
    $shortcutPath = Join-Path $shortcutDesktop ([string] $shortcutRegistration.name)
    $directRuntimeStatusPath = Join-Path $directInstallRoot 'runtime-status.json'
    $directDiagnosticPath = Join-Path $directInstallRoot 'logs\application.jsonl'
    $shortcutFirstProcess = $null
    $shortcutPrimaryProcess = $null
    $shortcutSecondProcess = $null
    $shortcutRefusingProxy = [System.Net.Sockets.Socket]::new(
        [System.Net.Sockets.AddressFamily]::InterNetwork,
        [System.Net.Sockets.SocketType]::Stream,
        [System.Net.Sockets.ProtocolType]::Tcp)
    try {
        [System.IO.File]::Delete($directRuntimeStatusPath)
        $shortcutFirstProcess = Start-DesktopShortcutForTest -Path $shortcutPath
        $shortcutFirstExecutablePath = [MinminCountdownFastIo]::TryGetProcessImagePath($shortcutFirstProcess.Handle)
        $shortcutFirstCommandLine = [MinminCountdownFastIo]::TryGetProcessCommandLine($shortcutFirstProcess.Handle)
        if ([string]::IsNullOrWhiteSpace($shortcutFirstExecutablePath) -or [string]::IsNullOrWhiteSpace($shortcutFirstCommandLine)) {
            $shortcutFirstImage = Get-CimInstance Win32_Process -Filter "ProcessId=$($shortcutFirstProcess.Id)" -OperationTimeoutSec 10 -ErrorAction SilentlyContinue
            if ($null -ne $shortcutFirstImage) {
                if ([string]::IsNullOrWhiteSpace($shortcutFirstExecutablePath)) { $shortcutFirstExecutablePath = [string] $shortcutFirstImage.ExecutablePath }
                if ([string]::IsNullOrWhiteSpace($shortcutFirstCommandLine)) { $shortcutFirstCommandLine = [string] $shortcutFirstImage.CommandLine }
            }
        }
        Assert-Equal $true ([string]::Equals([string] $shortcutFirstExecutablePath, $directProgramApplication, [System.StringComparison]::OrdinalIgnoreCase)) `
            "双击快捷方式启动的是已安装 EXE：$shortcutFirstExecutablePath"
        Assert-Equal $true ([string]::Equals(([string] $shortcutFirstCommandLine).Trim().Trim('"'), $directProgramApplication, [System.StringComparison]::OrdinalIgnoreCase)) `
            "双击快捷方式不带参数启动：$shortcutFirstCommandLine"
        $shortcutFirstReceipt = Wait-DirectWindowReadyReceipt -Path $directRuntimeStatusPath -Process $shortcutFirstProcess
        Assert-Equal $true ($null -ne $shortcutFirstReceipt) `
            "双击快捷方式启动的进程渲染悬浮窗首帧并在安装根写出 window-ready 回执；回执=$((Read-SharedTestEvidenceText -Path $directRuntimeStatusPath) -replace '\s+', ' ')"
        # 隔离桌面上它在首帧之后自行退出；有 Shell 托盘时它会常驻，这时才结束它（不在写日志途中强杀）。
        if (-not $shortcutFirstProcess.WaitForExit(15000)) {
            $shortcutFirstProcess.Kill()
            [void] $shortcutFirstProcess.WaitForExit(5000)
        }
        Assert-Equal $true $shortcutFirstProcess.HasExited '主实例启动前，快捷方式打开的普通实例已结束'

        [System.IO.File]::Delete($directRuntimeStatusPath)
        $shortcutRefusingProxy.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 0))
        $shortcutPrimaryStart = [System.Diagnostics.ProcessStartInfo]::new($directProgramApplication)
        $shortcutPrimaryStart.WorkingDirectory = $directProgramDirectory
        $shortcutPrimaryStart.UseShellExecute = $false
        $shortcutPrimaryStart.CreateNoWindow = $true
        # 激活测试状态要求显式给出设置与诊断路径；这里给的正是安装布局的默认路径，快捷方式不带参数启动的第二个实例
        # 按默认路径落进同一个单实例范围。
        foreach ($argument in @(
                '--exit-after-ready-for-test', '--instance-activation-test-state', 'Tray',
                '--settings-file', $directSettingsPath, '--diagnostic-log-path', $directDiagnosticPath)) {
            $shortcutPrimaryStart.ArgumentList.Add($argument)
        }
        foreach ($proxyVariable in @('HTTPS_PROXY', 'HTTP_PROXY', 'ALL_PROXY')) {
            $shortcutPrimaryStart.Environment[$proxyVariable] = "http://127.0.0.1:$($shortcutRefusingProxy.LocalEndPoint.Port)"
        }
        [void] $shortcutPrimaryStart.Environment.Remove('NO_PROXY')
        $shortcutPrimaryProcess = [System.Diagnostics.Process]::Start($shortcutPrimaryStart)
        $shortcutPrimaryReceipt = Wait-DirectWindowReadyReceipt -Path $directRuntimeStatusPath -Process $shortcutPrimaryProcess
        Assert-Equal $true ($null -ne $shortcutPrimaryReceipt -and -not $shortcutPrimaryProcess.HasExited) `
            "已安装 EXE 作为主实例运行，悬浮窗收在托盘；已退出=$($shortcutPrimaryProcess.HasExited)；诊断日志末尾=$(
                @((Read-SharedTestEvidenceText -Path $directDiagnosticPath) -split "`r?`n" | Where-Object { $_ } | Select-Object -Last 3) -join ' ')"

        $shortcutSecondProcess = Start-DesktopShortcutForTest -Path $shortcutPath
        Assert-Equal $true $shortcutSecondProcess.WaitForExit(30000) '应用已在运行时，双击快捷方式启动的第二个实例在有界期限内退出'
        $shortcutSecondProcess.WaitForExit()
        Assert-Equal 0 $shortcutSecondProcess.ExitCode '第二个实例收到单实例激活的确认后正常退出'
        $shortcutPrimaryProcess.Refresh()
        Assert-Equal $false $shortcutPrimaryProcess.HasExited '单实例激活之后主实例仍在运行'
        $shortcutEntries = @(
            Get-Content -LiteralPath $directDiagnosticPath -Encoding UTF8 |
                ForEach-Object { $_ | ConvertFrom-Json })
        $shortcutClientResult = @($shortcutEntries | Where-Object { $_.event -eq 'InstanceActivationSucceeded' -and $_.processId -eq $shortcutSecondProcess.Id })
        $shortcutHandled = @($shortcutEntries | Where-Object { $_.event -eq 'InstanceActivationHandled' -and $_.processId -eq $shortcutPrimaryProcess.Id })
        Assert-Equal 1 $shortcutClientResult.Count '快捷方式启动的第二个实例记录一次激活成功'
        Assert-Equal $shortcutPrimaryProcess.Id ([int] $shortcutClientResult[0].activationServerProcessId) '激活确认来自运行中的主实例'
        Assert-Equal 1 $shortcutHandled.Count '主实例处理一次激活请求'
        Assert-Equal ([string] $shortcutClientResult[0].activationRequestId) ([string] $shortcutHandled[0].activationRequestId) '激活确认与主实例处理的是同一个请求'
        Assert-Equal 'Tray|VisibleNormal|1' `
            "$($shortcutHandled[0].activationStateBefore)|$($shortcutHandled[0].activationStateAfter)|$($shortcutHandled[0].interactiveFloatingWindowCount)" `
            '单实例激活把收在托盘的悬浮窗恢复为可见正常状态，悬浮窗仍只有一个'
    }
    finally {
        foreach ($shortcutProcess in @($shortcutFirstProcess, $shortcutSecondProcess, $shortcutPrimaryProcess)) {
            if ($null -eq $shortcutProcess) {
                continue
            }
            try {
                if (-not $shortcutProcess.HasExited) {
                    $shortcutProcess.Kill()
                    [void] $shortcutProcess.WaitForExit(5000)
                }
            }
            finally {
                $shortcutProcess.Dispose()
            }
        }
        $shortcutRefusingProxy.Dispose()
    }
    Pump-CSharpBackgroundWpfPool
    Write-TestSegmentTiming -Name 'DesktopShortcutLaunch'
    }

    $runNightAndPersistenceFixtures = {
    # 主题迁移启动用例（Night→日间）：旧设置 themePreference=Night 必须按日间解释、不报错、不被强制回写。
    $nightMigrationPath = Join-Path $testRoot 'theme-migration-night.settings.json'
    $nightMigrationSettings = Get-Content -LiteralPath $roundTripPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $nightMigrationSettings.themePreference = 'Night'
    [System.IO.File]::WriteAllText(
        $nightMigrationPath,
        ($nightMigrationSettings | ConvertTo-Json -Depth 100),
        $utf8NoBom)
    Assert-Equal 'Night' ([string] (Get-Content -LiteralPath $nightMigrationPath -Raw -Encoding UTF8 | ConvertFrom-Json).themePreference) '主题迁移启动用例隔离设置写入旧 Night 偏好'
    $nightMigrationHash = (Get-FileHash -LiteralPath $nightMigrationPath -Algorithm SHA256).Hash
    $nightMigrationResult = Invoke-CapturedNativeProcess -FilePath $windowVerificationRunner -WorkingDirectory $PSScriptRoot -ArgumentList @(
        '--validate-only',
        '--night-migration-only',
        '--settings-file',
        $nightMigrationPath,
        '--diagnostic-log-path',
        $nightMigrationDiagnosticPath
    )
    if ($nightMigrationResult.ExitCode -ne 0) {
        throw "旧 Night 主题设置启动失败，退出码：$($nightMigrationResult.ExitCode)。$([Environment]::NewLine)$($nightMigrationResult.Stdout)$([Environment]::NewLine)$($nightMigrationResult.Stderr)"
    }
    Assert-Equal $nightMigrationHash (Get-FileHash -LiteralPath $nightMigrationPath -Algorithm SHA256).Hash '旧 Night 主题设置启动不报错且不被强制回写'
    $nightMigrationReport = [string] $nightMigrationResult.Stdout | ConvertFrom-Json
    Assert-Equal 'Day' ([string]::Join(',', @($nightMigrationReport.FloatingThemeBoundaryModes))) '旧 Night 主题设置启动一律按日间解释：悬浮窗'
    Assert-Equal '#FFEEEAF9' ([string] $nightMigrationReport.MainThemeBackgroundColors) '旧 Night 主题设置启动一律按日间解释：主窗口背景'
    # #264：List populated fixture 含已到期记录，原 C2 的 Expired 无结果场景移到本原夹具报告，不断言削弱。
    Assert-Equal $true ([bool] $nightMigrationReport.CountdownNoResultsResetWorks) '倒计时筛选无结果状态通过指针重置完整筛选条件'
    Assert-Equal $true ([bool] $nightMigrationReport.CountdownEmptyPointerResetRestoresResults) '倒计时空态指针重置恢复默认筛选、列表和摘要'
    Assert-Equal $true ([bool] $nightMigrationReport.CountdownEmptyKeyboardResetRestoresResults) '倒计时空态聚焦按钮可由键盘恢复默认筛选、列表和摘要'
    Assert-Equal $true ([bool] $nightMigrationReport.MainCountdownBlocksGeometryMatches) '主窗分格保持约 2:3；四分格主项使用 6 DIP 紧凑间距，其余使用标准间距，单位字不低于辅助下限'
    Assert-ExactReportFields -Report $nightMigrationReport -ExpectedNames @(
        'CountdownEmptyKeyboardResetRestoresResults',
        'CountdownEmptyPointerResetRestoresResults',
        'CountdownNoResultsResetWorks',
        'FloatingThemeBoundaryModes',
        'MainCountdownBlocksGeometryMatches',
        'MainThemeBackgroundColors'
    ) -Name 'NightMigration 只输出被断言字段'
    Write-TestSegmentTiming -Name 'NightMigration'

    [System.IO.File]::Copy($roundTripPath, $persistenceExercisePath)
    $persistenceExerciseHash = (Get-FileHash -LiteralPath $persistenceExercisePath -Algorithm SHA256).Hash
    $blockedTemporaryPath = $persistenceExercisePath + '.tmp'
    New-Item -ItemType Directory -Path $blockedTemporaryPath | Out-Null
    $blockedTemporaryPathRemainsDirectory = $false
    try {
        # WPF 应用是 GUI 子系统：经 & 调用时 PowerShell 不等它退出，必须用显式等待的进程 helper；
        # stderr 照旧转给本测试的 stderr（原先经 adapter 时由继承句柄直接写出）。
        $failedValidationResult = Invoke-CapturedNativeProcess -FilePath $windowVerificationRunner -WorkingDirectory $PSScriptRoot -ArgumentList @(
        '--validate-only',
            '--exercise-persistence-failures',
            '--settings-file',
            $persistenceExercisePath,
            '--diagnostic-log-path',
            $failedValidationDiagnosticPath
        )
        [Console]::Error.Write($failedValidationResult.Stderr)
    }
    finally {
        # #129 去重迁移（U6 独有磁盘证据）：演练结束后阻塞 tmp 路径必须仍是目录。
        $blockedTemporaryPathRemainsDirectory = Test-Path -LiteralPath $blockedTemporaryPath -PathType Container
        if (Test-Path -LiteralPath $blockedTemporaryPath) {
            Remove-Item -LiteralPath $blockedTemporaryPath -Force -Recurse
        }
    }
    Assert-Equal $true $blockedTemporaryPathRemainsDirectory '受控持久化失败演练后阻塞 tmp 路径仍为目录'
    Assert-Equal 0 $failedValidationResult.ExitCode 'validate-only 受控持久化失败演练退出码'
    $persistenceFailureValidation = $failedValidationResult.Stdout | ConvertFrom-Json
    Assert-Equal $true ([bool] $persistenceFailureValidation.Valid) 'validate-only 受控持久化失败演练报告有效'
    foreach ($fieldName in @(
        'CountdownSaveFailurePreservesState',
        'PreferenceSaveFailurePreservesState',
        'CountdownSaveFailureRetainsDraft',
        'PreferenceSaveFailureRetainsDraft',
        'TagSaveFailurePreservesState',
        'TagSaveFailureRetainsDraft',
        'TagSaveFailureRetainsFilter',
        'PersistenceFailureTempPathRemainsDirectory'
    )) {
        Assert-Equal $true ([bool] $persistenceFailureValidation.$fieldName) "受控持久化失败演练通过：$fieldName"
    }
    $failedValidationEvents = @(
        Get-Content -LiteralPath $failedValidationDiagnosticPath |
            ForEach-Object { ($_ | ConvertFrom-Json).event }
    )
    $failedResourcesReleasedIndex = [Array]::IndexOf(
        [object[]] $failedValidationEvents,
        'ValidationResourcesReleased'
    )
    $fatalValidationIndex = [Array]::IndexOf(
        [object[]] $failedValidationEvents,
        'FatalUnhandledException'
    )
    $failedValidationCompletedIndex = [Array]::IndexOf(
        [object[]] $failedValidationEvents,
        'ValidationCompleted'
    )
    Assert-Equal -1 $fatalValidationIndex 'validate-only 受控持久化失败演练不触发致命异常'
    Assert-Equal $true (
        $failedResourcesReleasedIndex -ge 0 -and
        $failedValidationCompletedIndex -gt $failedResourcesReleasedIndex
    ) 'validate-only 受控持久化失败演练在报告完成前释放真实 WPF 资源'
    Assert-Equal $persistenceExerciseHash (Get-FileHash -LiteralPath $persistenceExercisePath -Algorithm SHA256).Hash '受控持久化失败演练不改变隔离设置'
    Assert-ExactReportFields -Report $persistenceFailureValidation -ExpectedNames @(
        'CountdownSaveFailurePreservesState',
        'CountdownSaveFailureRetainsDraft',
        'PreferenceSaveFailurePreservesState',
        'PreferenceSaveFailureRetainsDraft',
        'PersistenceFailureTempPathRemainsDirectory',
        'TagSaveFailurePreservesState',
        'TagSaveFailureRetainsDraft',
        'TagSaveFailureRetainsFilter',
        'Valid'
    ) -Name 'PersistenceFailureFixture 只输出被断言字段'
    # #264：迁入 Ui U5 唯一反例。上一轮的阻塞 tmp 目录已在 finally 移除，此运行必须失败闭锁且不产出报告。
    $unblockedPersistenceResult = Invoke-CapturedNativeProcess -FilePath $windowVerificationRunner -WorkingDirectory $PSScriptRoot -ArgumentList @(
        '--validate-only',
        '--exercise-persistence-failures',
        '--settings-file',
        $persistenceExercisePath,
        '--diagnostic-log-path',
        (Join-Path $testRoot 'unblocked-persistence-application.jsonl')
    )
    [Console]::Error.Write($unblockedPersistenceResult.Stderr)
    Assert-Equal $true ($unblockedPersistenceResult.ExitCode -ne 0) '持久化失败演练拒绝未阻塞的临时路径'
    Assert-Equal $persistenceExerciseHash (Get-FileHash -LiteralPath $persistenceExercisePath -Algorithm SHA256).Hash '被拒绝的未阻塞临时路径演练不改设置'
    Write-TestSegmentTiming -Name 'PersistenceFailureFixture'
    }
    Assert-Equal $true ([bool] $applicationValidation.Valid) 'validate-only 返回有效 C# 验证报告'
    Assert-Equal $true ([bool] $applicationValidation.ValidationReportContractBehavior) 'validate-only 报告可序列化且行为字段完整'
    Assert-Equal $applicationValidationPropertyNames.Count @($applicationValidationPropertyNames | Sort-Object -Unique).Count 'validate-only JSON 顶层键唯一'
    Assert-Equal 'Number' $applicationValidationJsonKinds['FloatingTitleTextRequiredWidth'] 'validate-only JSON 数值形状不受整数或小数布局度量影响'
    Assert-Equal $true ([bool] $applicationValidation.NoteStatusSegmentSwitch) 'validate-only 验证便签状态分段切换控件：并排两段、固定标签、徽章计数与激活态互斥'
    # #264：迁入 Ui ListValidation 依赖 populated fixture 的输入与真实列表行为；复用本次 adapter 报告。
    Assert-Equal 2 ([int] $applicationValidation.LoadedCountdowns) 'populated fixture 载入两个倒计时'
    Assert-Equal '未来项目,已到期项目' ([string]::Join(',', @($applicationValidation.SortedNames))) '倒计时按现役顺序呈现'
    Assert-Equal $true ([bool] $applicationValidation.PersistenceRoundTrip) '倒计时 canonical 持久化往返稳定'
    Assert-Equal 1 ([int] $applicationValidation.LoadedTags) 'populated fixture 载入一个共享标签'
    Assert-Equal $true ([bool] $applicationValidation.TagPersistenceRoundTrip) '共享标签 canonical 持久化往返稳定'
    Assert-Equal 5 ([int] $applicationValidation.LoadedNotes) 'populated fixture 载入五张便签'
    Assert-Equal $true (3 -eq [int] $applicationValidation.ActiveNoteCount -and 2 -eq [int] $applicationValidation.CompletedNoteCount) '便签按完成状态正确分组计数'
    Assert-Equal $true ([bool] $applicationValidation.NotePersistenceRoundTrip) '便签 canonical 持久化往返稳定'
    Assert-Equal $true ([bool] $applicationValidation.NoteActionsBoundByTag) '便签行动作绑定记录 ID'
    Assert-Equal $true ([bool] $applicationValidation.NoteStatusLabelsPresent) '便签真实行包含状态标签'
    Assert-Equal $true ([bool] $applicationValidation.HasNoteDateControls) '管理窗与悬浮窗均有便签日期控件'
    Assert-Equal $true ([bool] $applicationValidation.NoteDatesRendered) '便签真实行渲染日历日期'
    Assert-Equal $true ([bool] $applicationValidation.NotesGroupedByDay) '便签真实行按日历日分组'
    Assert-Equal '未完成新日期乙,未完成新日期甲,未完成旧日期,已完成新日期,已完成旧日期' ([string]::Join(',', @($applicationValidation.SortedNoteTexts))) '便签按新日期及同日期新条目优先排序'
    Assert-Equal 'note-active-new-second,note-active-new-first,note-active-old,note-completed-new,note-completed-old' ([string]::Join(',', @($applicationValidation.RenderedManagerNoteIds))) '管理窗真实便签行遵循共享排序'
    Assert-Equal 'note-active-new-second,note-active-new-first,note-active-old' ([string]::Join(',', @($applicationValidation.RenderedFloatingNoteIds))) '悬浮窗真实便签行遵循共享排序'
    Assert-Equal $true ([bool] $applicationValidation.NoteDateDefaultsTrackBeijingDay) '便签默认日期随北京日历日推进'
    Assert-Equal $true ([bool] $applicationValidation.NoteDateChoicesSurviveBeijingDayChange) '北京跨日不覆盖已选日期与草稿'
    Assert-Equal $true ([bool] $applicationValidation.CompletedNotesCollapsed) '已完成便签默认收起'
    Assert-Equal $false ([bool] $applicationValidation.SettingsWereMigrated) 'canonical populated fixture 不被误报为旧设置'
    Assert-Equal $true ([bool] $applicationValidation.CardActionsBoundByTag) '倒计时行动作绑定记录 ID'
    Assert-Equal 1 ([int] $applicationValidation.FloatingCountdownCount) '悬浮窗只呈现一个未到期用户倒计时'
    Assert-Equal $true (1 -eq @($applicationValidation.FloatingCountdownTexts).Count -and [string] $applicationValidation.FloatingCountdownTexts[0] -match '天 .*小时 .*分钟 .*秒') '悬浮倒计时使用统一单位格式'
    Assert-Equal $true ([string] $applicationValidation.FloatingIncomeText -match '今日已赚 ¥|节假日安排未就绪：距离下班和今日已赚暂不可用，联网后自动恢复|节假日日历正在加载|加油！美好的事情正在靠近') '悬浮底部显示收入、节假日状态或鼓励文案'
    Assert-Equal $true ([bool] $applicationValidation.FloatingEmptyStateTextIsolationBehavior) '悬浮空态文案映射隔离行为通过'
    # #156 辅助技术与快捷键：朗读、Ctrl+F、清除名称与位置复位（新增 2 个顶层键 + 源码契约）。
    Assert-Equal 'True' ([string] $applicationValidation.MainKeyboardBehavior.CommandResults.NoteSearch) '主窗便签页 Ctrl+F 聚焦便签搜索（#156）'
    Assert-Equal 'True' ([string] $applicationValidation.MainKeyboardBehavior.CommandResults.Filter) '倒计时页没有正文搜索时 Ctrl+F 仍打开筛选（#156）'
    # #155 源码契约：删除/完成/退出流的行为钉在实现面，运行态由上述探针共同钉住。
    $appHostSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\App.xaml.cs') -Raw -Encoding UTF8
    $uiControlsSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\UiControls.cs') -Raw -Encoding UTF8
    $floatingNotesDeleteSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.Notes.cs') -Raw -Encoding UTF8
    $confirmationDialogCtorBody = [regex]::Match(
        $uiControlsSource,
        'public ConfirmationDialog\(\r?\n\s*Window owner,\r?\n\s*string title,\r?\n\s*string message,\r?\n\s*string confirmText = "确认删除",\r?\n\s*string confirmStyleKey = "DangerButton"\)',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($confirmationDialogCtorBody.Length -gt 0) '确认框构造参数化且删除场景保持「确认删除」+ DangerButton 默认（#155 源码契约）'
    Assert-Equal $true (
        $appHostSource -match 'confirmText: "退出"' -and
        $appHostSource -match 'confirmStyleKey: "DangerButton"' -and
        $appHostSource -match '退出后不再提醒' -and
        $appHostSource -notmatch 'if \(reasons\.Count == 0\)\s*\{\s*return true;') '进程退出确认每次都弹出，正文包含「退出后不再提醒」，确认文案为「退出」，没有未保存内容时也不直接放行（#213）'
    $shutdownInteractiveHostBody = [regex]::Match(
        $appHostSource,
        'private void ShutdownInteractiveHost\(bool confirmDirtyExit = true\).*?\r?\n    private bool ConfirmDirtyExitAllowed',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($shutdownInteractiveHostBody.Length -gt 0) 'ShutdownInteractiveHost 方法体可定位（#155 源码契约）'
    Assert-Equal $true (
        $shutdownInteractiveHostBody -match 'confirmDirtyExit && !ConfirmDirtyExitAllowed\(\)' -and
        $shutdownInteractiveHostBody -match '_shuttingDown = true') '进程退出在确认被拒绝时不进入关停状态（#155 源码契约）'
    $confirmDirtyExitAllowedBody = [regex]::Match(
        $appHostSource,
        'private bool ConfirmDirtyExitAllowed\(\).*?\r?\n    protected override void OnExit',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $confirmDirtyExitAllowedBody -match '_mainWindow\?\.DescribeUnsavedExitWork\(\)' -and
        $confirmDirtyExitAllowedBody -match '_floatingWindow\?\.DescribeUnsavedExitWork\(\)' -and
        $confirmDirtyExitAllowedBody -match 'ProcessExitConfirmation\.Confirm\(owner, reasons\)' -and
        $confirmDirtyExitAllowedBody -notmatch 'if \(reasons\.Count == 0\)') '退出确认咨询主窗与悬浮窗的未保存描述，干净状态也经统一确认入口（#213 源码契约）'
    Assert-Equal $true (
        $appHostSource -match 'FloatingWindowCloseBridge\.Attach\(' -and
        $appHostSource -match 'ManagerWindowRestore\.HideManagerOnly\(window\)' -and
        $appHostSource -notmatch '_floatingTrayController\?\.MinimizeToTray\(\)') 'Alt+F4 走关闭桥，管理窗口最小化不再把悬浮窗收进托盘（#213 源码契约）'
    Assert-Equal $true (
        $appHostSource -match 'ShutdownInteractiveHost\(confirmDirtyExit: false\);') '测试自动退出（ExitAfterReadyForTest）不进交互脏确认（#155 源码契约）'
    Assert-Equal $true (
        $appHostSource -match '_floatingWindow\.ExitRequested \+= \(_, _\) => ShutdownInteractiveHost\(\);' -and
        $appHostSource -match '_floatingTrayController\.ExitRequested \+= \(_, _\) => ShutdownInteractiveHost\(\);' -and
        $appHostSource -notmatch 'NoteDeleted') '悬浮退出、托盘退出走脏确认；悬浮窗删除撤销不再转交主窗（#214 源码契约）'
    $onCompleteRequestedBody = [regex]::Match(
        $appHostSource,
        'private void OnCompleteRequested\(ActiveReminderOccurrenceKey key\).*?\r?\n    private void CompleteNote',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($onCompleteRequestedBody.Length -gt 0) '提醒中心完成请求方法体可定位（#155 源码契约）'
    Assert-Equal $true (
        $onCompleteRequestedBody -match 'new ConfirmationDialog\(' -and
        $onCompleteRequestedBody -match '"完成便签"' -and
        $onCompleteRequestedBody -match 'confirmText: "确认完成"' -and
        $onCompleteRequestedBody -match 'confirmStyleKey: "SecondaryButton"' -and
        $onCompleteRequestedBody -match 'ShowDialog\(\) != true' -and
        $onCompleteRequestedBody -match 'CompleteNote\(active, _workspace\.Snapshot\.UtcNow\)') '「完成便签」先经确认框（取消即返回）再提交完成（#155 源码契约）'
    $onAcknowledgeAllRequestedBody = [regex]::Match(
        $appHostSource,
        'private void OnAcknowledgeAllRequested\(\).*?\r?\n    private ',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $onAcknowledgeAllRequestedBody.Length -gt 0 -and
        $onAcknowledgeAllRequestedBody -notmatch 'ConfirmationDialog') '「全部已读」保持批量知道了、不另加确认（#155 反例源码契约）'
    $requestNoteDeleteBody = [regex]::Match(
        $floatingNotesDeleteSource,
        'private void RequestNoteDelete\(NoteRecord note\).*?\r?\n    private static void SetNoteCardError',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $requestNoteDeleteBody -match 'new ConfirmationDialog\(\s*this,\s*"删除便签"' -and
        $requestNoteDeleteBody -match 'DeleteConfirmationCopy\.For\(note\.Text\)' -and
        $requestNoteDeleteBody -match 'ShowDialog\(\) != true[\s\S]*ApplyWithUndo\(new DeleteNoteChange\(note\.Id\), WorkspaceUndoSurface\.Floating\)' -and
        $requestNoteDeleteBody -notmatch 'NoteDeleted') '悬浮窗删除便签确认写明 10 秒可撤销，确认后才带撤销提交、在悬浮窗就地登记撤销载荷（#214 源码契约）'
    $updateInteractiveStateBody = [regex]::Match(
        $appHostSource,
        'private void UpdateInteractiveState\(\).*?\r?\n    private void ShutdownAfterExternalClose',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $updateInteractiveStateBody -match '_desktopWorkspace\.ExpireUndoIfDue\(\);') '应用节拍驱动工作区检查 10 秒撤销是否到期；validate-only 没有这个节拍（#214 源码契约）'
    # #156 源码契约：朗读退出映射、标签关系、快捷键与窗口复位钉在实现面，运行态由探针共同钉住。
    Assert-Equal $true (
        $uiControlsSource -match 'internal sealed class SilentTextBlock : TextBlock' -and
        $uiControlsSource -match 'protected override AutomationPeer\? OnCreateAutomationPeer\(\) => null;') 'SilentTextBlock 以无自动化 peer 退出控件朗读，是 aria-hidden 的 WPF 映射（#156 源码契约）'
    $mainWindowXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MainWindow.xaml') -Raw -Encoding UTF8
    $floatingWindowXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml') -Raw -Encoding UTF8
    Assert-Equal 0 @(Get-FloatingInformationFontTokenFailures -RepositoryRoot $PSScriptRoot).Count '悬浮窗所有 XAML 与动态信息 TextBlock 显式消费字号 token（#229）'
    $mainWindowCodeSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MainWindow.xaml.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $mainWindowXamlSource -notmatch 'AutomationProperties\.Name="装饰文案"' -and
        ([regex]::Matches($mainWindowXamlSource, 'local:SilentTextBlock')).Count -ge 5 -and
        $mainWindowXamlSource -match 'x:Name="ActiveNotesCount"' -and
        $mainWindowXamlSource -match 'x:Name="CompletedNotesCount"') '主窗装饰手写体与分段裸数字均为 SilentTextBlock 且不再携带「装饰文案」名（#156 源码契约）'
    Assert-Equal $true (
        ([regex]::Matches($floatingWindowXamlSource, 'local:SilentTextBlock')).Count -ge 2) '悬浮窗手写体装饰退出控件朗读（#156 源码契约）'
    $wireFieldLabelRelationsBody = [regex]::Match(
        $mainWindowCodeSource,
        'private void WireFieldLabelRelations\(\).*?\r?\n    private static void LabelFor',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $wireFieldLabelRelationsBody -match 'LabelFor\(CountdownNameLabel, CountdownName\)' -and
        $wireFieldLabelRelationsBody -match 'LabelFor\(NoteSearchLabel, NoteSearch\)' -and
        $wireFieldLabelRelationsBody -match 'LabelFor\(NoteDateFilterLabel, NoteDateFilter, "按便签日期筛选"\)') '主窗可见标签经标签关系指向输入，原语境降级为帮助文本（#156 源码契约）'
    $labelForBody = [regex]::Match(
        $mainWindowCodeSource,
        'private static void LabelFor\(FrameworkElement label, FrameworkElement input, string\? helpText = null\).*?\r?\n    }',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $labelForBody -match 'AutomationProperties\.SetLabeledBy\(input, label\)' -and
        $labelForBody -notmatch 'AutomationProperties\.SetName\(input') '标签关系只设置 LabeledBy，不写入重复显式名，避免同一字段被读两遍（#156 反例源码契约）'
    $tryExecuteShortcutBody = [regex]::Match(
        $mainWindowCodeSource,
        'internal bool TryExecuteShortcut\(ModifierKeys modifiers, Key key\).*?\r?\n    internal void PrepareInstanceActivationStateForTest',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $tryExecuteShortcutBody -match '_workspace == WorkspaceKind\.Notes' -and
        $tryExecuteShortcutBody -match 'NoteSearch\.Focus\(\)' -and
        $tryExecuteShortcutBody -match 'PopupMotionBehavior\.Open\(FilterPopup\b') '便签页 Ctrl+F 聚焦便签搜索，倒计时页 Ctrl+F 仍打开筛选（#156 源码契约）'
    Assert-Equal $true (
        $mainWindowCodeSource -match 'UiAccessibility\.MarkLive\(RecordCountText\);' -and
        $mainWindowCodeSource -match 'SetRecordCountText\(RecordCountText,') '命令栏数量文字是唯一的数量直播区且只在数值变化时更新（#156 源码契约）'
    # #216 源码契约：全仓直播区文本只经 Announce 更新，并在文本写入之后触发 LiveRegionChanged。
    $narratorSources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown') -Filter *.cs
    $narratorRaiseFiles = New-Object System.Collections.Generic.List[string]
    $narratorViolations = New-Object System.Collections.Generic.List[string]
    $narratorLiveNames = @(
        'StatusText', 'RecordCountText', 'CountdownMessage', 'NoteMessage', 'TagManagerMessage',
        'EmptyCountdownMessage', 'EmptyNotesMessage',
        'CountdownNameError', 'CountdownDateError', 'CountdownTimeError', 'NoteTextError', 'NoteDateError',
        'MonthlySalaryError', 'WorkStartError', 'WorkEndError',
        'FloatingNoteTextError', 'FloatingNoteDateError', 'FloatingReminderMessage', 'FloatingNoteMessage'
    )
    foreach ($narratorFile in $narratorSources) {
        $narratorText = Get-Content -LiteralPath $narratorFile.FullName -Raw -Encoding UTF8
        if ([regex]::IsMatch($narratorText, 'RaiseAutomationEvent\(AutomationEvents\.LiveRegionChanged\)')) {
            $narratorRaiseFiles.Add($narratorFile.Name)
        }
        foreach ($narratorLiveName in $narratorLiveNames) {
            if ([regex]::IsMatch($narratorText, "\b$([regex]::Escape($narratorLiveName))\.Text\s*=")) {
                $narratorViolations.Add("$($narratorFile.Name): $narratorLiveName.Text")
            }
        }
        foreach ($narratorMark in [regex]::Matches($narratorText, '(?:MarkLive|SetLiveSetting)\(\s*([A-Za-z_][A-Za-z0-9_]*)')) {
            $narratorIdent = $narratorMark.Groups[1].Value
            if ([regex]::IsMatch($narratorText, "\b$([regex]::Escape($narratorIdent))\.Text\s*=")) {
                $narratorViolations.Add("$($narratorFile.Name): $narratorIdent.Text")
            }
        }
        if ([regex]::IsMatch($narratorText, 'BindEntry\(\s*(error|customError)\s*,\s*TextBlock\.TextProperty')) {
            $narratorViolations.Add("$($narratorFile.Name): BindEntry live TextProperty")
        }
        if ([regex]::IsMatch($narratorText, 'Bind\(\s*target\s*,\s*TextBlock\.TextProperty')) {
            $narratorViolations.Add("$($narratorFile.Name): BindError TextProperty")
        }
    }
    $narratorUiSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\UiControls.cs') -Raw -Encoding UTF8
    $narratorAnnounceBody = [regex]::Match(
        $narratorUiSource,
        'public static void Announce\(TextBlock target, string text, Action<TextBlock>\? afterText = null\).*?\r?\n    public static void BindAnnouncedText',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorTextAssignAt = $narratorAnnounceBody.IndexOf('target.Text = text')
    $narratorRaiseAt = $narratorAnnounceBody.IndexOf('RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)')
    $narratorFloatingCode = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml.cs') -Raw -Encoding UTF8
    $narratorNotesCode = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.Notes.cs') -Raw -Encoding UTF8
    $narratorRulesCode = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\ReminderRulesEditorWindow.cs') -Raw -Encoding UTF8
    $narratorSetMessage = [regex]::Match($mainWindowCodeSource, 'private void SetMessage\(TextBlock target, string text, bool isError\).*?\r?\n    // #151', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorSetFieldError = [regex]::Match($mainWindowCodeSource, 'private static void SetFieldError\(TextBlock field, string message\).*?\r?\n    private IEnumerable<Control> CountdownValidationControls', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorSetCount = [regex]::Match($mainWindowCodeSource, 'private static void SetRecordCountText\(TextBlock target, string text\).*?\r?\n    // #156：可见标签', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorSetNoteMessage = [regex]::Match($narratorFloatingCode, 'private void SetNoteMessage\(string text\).*?\r?\n    private void ClearNoteFieldErrors', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorSetNoteField = [regex]::Match($narratorFloatingCode, 'private static void SetNoteFieldError\(TextBlock field, string message\).*?\r?\n    private IEnumerable<Control> NoteValidationControls', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorSetCardError = [regex]::Match($narratorNotesCode, 'private static void SetNoteCardError\(TextBlock error, Control source, string message\).*?\r?\n    private Border CreateCalendarIndexDateStamp', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorBindError = [regex]::Match($narratorRulesCode, 'private void BindError\(TextBlock target, string textPath, string visibilityPath, Func<string\?> readText\).*?\r?\n    private void BindHelpText', [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    $narratorUpdaters = @(
        $narratorSetMessage, $narratorSetFieldError, $narratorSetCount,
        $narratorSetNoteMessage, $narratorSetNoteField, $narratorSetCardError, $narratorBindError
    )
    $narratorUpdaterOk = $true
    foreach ($narratorUpdater in $narratorUpdaters) {
        if ([string]::IsNullOrWhiteSpace($narratorUpdater) -or
            $narratorUpdater -match '\.Text\s*=' -or
            $narratorUpdater -notmatch 'UiAccessibility\.(Announce|BindAnnouncedText)\(') {
            $narratorUpdaterOk = $false
        }
    }
    $narratorViolationText = if ($narratorViolations.Count -eq 0) { '' } else { ' 越界：' + ($narratorViolations -join ', ') }
    Assert-Equal $true (
        $narratorRaiseFiles.Count -eq 1 -and
        $narratorRaiseFiles[0] -eq 'UiControls.cs' -and
        $narratorViolations.Count -eq 0 -and
        $narratorTextAssignAt -ge 0 -and
        $narratorRaiseAt -gt $narratorTextAssignAt -and
        $narratorUpdaterOk) "直播区文本只经 Announce 更新，并在写入之后触发 LiveRegionChanged（#216 源码契约）。$narratorViolationText"
    Assert-Equal $true (
        $mainWindowCodeSource -match 'NameControl\(ClearNoteDateFilter, "清除便签日期筛选"\);') '筛选「清除」的可访问名说明清除的是便签日期筛选（#156 源码契约）'
    $trayIconHostSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\TrayIconHost.cs') -Raw -Encoding UTF8
    $trayProjectSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MinminCountdown.csproj') -Raw -Encoding UTF8
    $floatingTraySource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingTrayController.cs') -Raw -Encoding UTF8
    $floatingWindowHostSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $trayIconHostSource -match '"复位窗口位置"' -and
        $trayIconHostSource -match 'InvokeResetPositionForValidation') '托盘菜单提供「复位窗口位置」入口（#156 源码契约）'
    Assert-Equal $true (
        $trayProjectSource -match '<PackageReference Include="H\.NotifyIcon\.Wpf" Version="2\.4\.1"' -and
        $trayProjectSource -notmatch '<UseWindowsForms>true</UseWindowsForms>' -and
        $trayProjectSource -notmatch 'System\.Windows\.Forms') '托盘使用精确锁定的 H.NotifyIcon.Wpf 2.4.1 且应用项目不再启用 WinForms（#202 依赖契约）'
    Assert-Equal $true (
        $trayIconHostSource -match 'using H\.NotifyIcon;' -and
        $trayIconHostSource -match 'TaskbarIcon' -and
        $trayIconHostSource -match 'TrayLeftMouseUp' -and
        $trayIconHostSource -notmatch 'TrayLeftMouseDoubleClick' -and
        $trayIconHostSource -match '打开管理窗口' -and
        $trayIconHostSource -notmatch 'System\.Windows\.Forms') 'H.NotifyIcon 托盘单击恢复，菜单含打开管理窗口（#213/#232）'
    Assert-Equal $true (
        $floatingTraySource -match 'private void ResetWindowPosition\(\) => _floatingWindow\.ResetPositionIntoWorkArea\(\);') '托盘复位动作直达悬浮窗夹取实现（#156 源码契约）'
    $resetPositionBody = [regex]::Match(
        $floatingWindowHostSource,
        'internal void ResetPositionIntoWorkArea\(\).*?\r?\n    internal void ParkOffscreenForValidation',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $resetPositionBody -match 'Show\(\)' -and
        $resetPositionBody -match 'WindowState = System\.Windows\.WindowState\.Normal' -and
        $resetPositionBody -match 'Reanchor\(\)') '复位入口隐藏态先恢复、再以正常态夹回工作区（#156 源码契约）'
    Assert-Equal $true (
        $floatingWindowHostSource -match 'args\.Key == Key\.R' -and
        $floatingWindowHostSource -match 'ResetPositionIntoWorkArea\(\);') '悬浮窗 Ctrl+R 是非拖动的窗口复位入口（#156 源码契约）'
    # #157：迁移后不再用方法文本证明视口右缘；真实负向夹具必须拒绝 ViewportWidth、
    # 第二套右缘算术及其它几何漂移，且不误伤无关门禁。
    Assert-Equal $true ([bool] $applicationValidation.FloatingScrollBarGateIsolationBehavior) `
        '悬浮视口右缘与滚动条几何由真实负向夹具闭锁（#157 行为契约，替代源码正则）'
    # #137 主窗口便签交互与状态回归：便签卡四列重构后，标签选择弹层按需收起，
    # 已完成便签的删除线 + 弱化语义不得被视觉重构丢弃（AC1 删除线语义）。
    $mainWindowNotesSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MainWindow.xaml.cs') -Raw -Encoding UTF8
    $uiControlsSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\UiControls.cs') -Raw -Encoding UTF8
    $createNoteRowBody = [regex]::Match(
        $mainWindowNotesSource,
        'private FrameworkElement CreateNoteRow\(NoteRecord note, DateTimeOffset nowUtc, int visibleIndex\).*?\r?\n    private ',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($createNoteRowBody.Length -gt 0) '便签行 CreateNoteRow 方法体可定位（#137 删除线语义源码契约）'
    Assert-Equal $true (
        $createNoteRowBody -match 'if \(note\.IsCompleted\)[\s\S]*?noteText\.SetResourceReference\(TextBlock\.TextDecorationsProperty, "CompletedNoteStrikeDecoration"\)') '已完成便签正文绑定共享 1 DIP 删除线且未完成正文不进入绑定分支（#137/#364 删除线语义源码契约）'
    Assert-Equal $true (
        $createNoteRowBody -match 'note\.IsCompleted\s*\?\s*"MutedBrush"\s*:\s*"InkBrush"') '已完成便签正文弱化为 MutedBrush、未完成正文保持 InkBrush（#137 删除线语义源码契约）'
    # #153 便签列表源码契约：键盘生命周期、间距 token 与中文日期格式钉在实现面，运行态由探针共同钉住。
    Assert-Equal $false ($mainWindowNotesSource -match 'AttachNoteRowOverflowMenu|NoteRowOverflowMenu') '主便签行不再创建重复溢出菜单；悬浮菜单合同仍独立保留（#227）'
    Assert-Equal $true (
        $mainWindowNotesSource -match '(?s)Uid = "CountdownRowTitleText",.*?FontSize = \(double\)FindResource\("TypeBodyFontSize"\)') '倒计时列表条目标题字号引用 TypeBodyFontSize token（管理窗整体降一档后比区块标题 H2 低一档；#153 源码契约）'
    Assert-Equal $true (
        $mainWindowNotesSource -match 'Padding = new Thickness\(\(double\)FindResource\("SpacingCardPadding"\)\)') '便签卡内边距消费 SpacingCardPadding token（#153 源码契约）'
    Assert-Equal $true (
        $mainWindowNotesSource -match 'FindResource\("SpacingBlockGap"\)') '日期章节间距消费 SpacingBlockGap token（#153 源码契约）'
    Assert-Equal $true (
        $uiControlsSource -match 'TextWrapping = TextWrapping\.NoWrap' -and
        $uiControlsSource -match 'TextTrimming = TextTrimming\.CharacterEllipsis' -and
        $uiControlsSource -match 'MaxWidth = (?:MainWindow\.)?TagChipMaxWidth' -and
        $uiControlsSource -match 'ToolTip = tag\.Name') '共享标签芯片单行省略并携带全文提示（#153/#364 源码契约）'
    Assert-Equal $true (
        $uiControlsSource -match 'KeyboardNavigation\.SetTabNavigation\(surface, KeyboardNavigationMode\.Cycle\)') '弹层焦点生命周期在层内启用 Tab 循环（#153 源码契约）'
    $appXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\App.xaml') -Raw -Encoding UTF8
    # #197 字号阶梯与字族资源：实现前先钉住公开视觉合同，避免回退到散落字面量。
    foreach ($fontToken in @{
            TypeCaptionFontSize = 13
            TypeBodyFontSize = 16
            TypeH2FontSize = 20
            TypeH1FontSize = 26
            TypeDisplayFontSize = 32
            SecondaryWindowMinorFontSize = 13
            SecondaryWindowBodyFontSize = 16
            SecondaryWindowSectionFontSize = 20
            SecondaryWindowTitleFontSize = 26
        }.GetEnumerator()) {
        $expectedToken = '<sys:Double x:Key="{0}">{1}</sys:Double>' -f $fontToken.Key, $fontToken.Value
        Assert-Equal $true (
            $appXamlSource -match [regex]::Escape($expectedToken)) "#197 排版 token $($fontToken.Key) 固定为阶梯值 $($fontToken.Value)"
    }
    Assert-Equal $true (
        $appXamlSource -match '<FontFamily x:Key="UiFontFamily">Microsoft YaHei UI, Microsoft YaHei, DengXian, Segoe UI, Arial, sans-serif</FontFamily>') '#197 UI 字族以 Microsoft YaHei UI 优先并声明尾部 fallback'
    Assert-Equal $true (
        $appXamlSource -match '<FontFamily x:Key="NumeralFontFamily">Bahnschrift SemiCondensed, Bahnschrift, Microsoft YaHei UI, Microsoft YaHei, DengXian, Segoe UI, Arial, sans-serif</FontFamily>') '#197 数字字族通过 NumeralFontFamily 资源提供 Bahnschrift 与 fallback'
    $countdownTypographySources = @(
        $mainWindowNotesSource,
        (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.Countdowns.cs') -Raw -Encoding UTF8),
        (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.Notes.cs') -Raw -Encoding UTF8))
    Assert-Equal 0 @($countdownTypographySources | Where-Object { $_ -match 'new FontFamily\("(?:Bahnschrift|Microsoft YaHei UI)' }).Count '#197 倒计时与日期数字不在代码中直接构造字族字面量'
    Assert-Equal $true (
        $appXamlSource.Contains('StringFormat={x:Static core:DateDisplay.FullDateBindingFormat}')) '#225 日期选择器消费统一中文日期格式'
    $visibleDateConsumers = @(
        'MainWindow.xaml.cs', 'ReminderWindow.cs', 'FloatingWindow.Notes.cs',
        'FloatingWindow.Countdowns.cs', 'ReminderRulesEditorViewModel.cs', 'SettingsRecoveryWindow.cs', 'UiControls.cs')
    foreach ($relativeDateConsumer in $visibleDateConsumers) {
        $dateConsumerSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot "src\MinminCountdown\$relativeDateConsumer") -Raw -Encoding UTF8
        Assert-Equal $true ($dateConsumerSource.Contains('DateDisplay.')) "#225 $relativeDateConsumer 消费统一日期入口"
        Assert-Equal $false ($dateConsumerSource -match '(?:yyyy[-年]|M ?月 ?d ?日).*HH:mm|yyyy 年 M 月 d 日') "#225 $relativeDateConsumer 不散落可见日期格式"
    }
    $mainWindowXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MainWindow.xaml') -Raw -Encoding UTF8
    Assert-Equal $true (
        $mainWindowXamlSource -match '<ScrollViewer x:Name="MainWindowScrollHost"' -and
        $mainWindowXamlSource -match '<Grid x:Name="MainScaleViewport"' -and
        $mainWindowXamlSource -match 'Width="864"\s+Height="1000"\s+MinWidth="720"\s+MinHeight="560"' -and
        $mainWindowXamlSource -notmatch '<Viewbox[^>]+x:Name="MainScaleViewport"') '#211 主窗口首选 864×1000、最小 720×560，业务内容由窗口级滚动容器承载，不以 Viewbox 缩放'
    Assert-Equal $true (
        $mainWindowXamlSource -match 'x:Name="NoteDateFilterLabel"') '筛选弹层便签日期带可见标签元素（#153 源码契约）'
    # #274：空态换行改由 WindowVerification 在真实 TextBlock.TextWrapping 上判定，不再匹配 XAML 源码文本。
    # #154/#307：漏斗填充、输入框搜索镜、管理窗与悬浮窗最小/关闭矢量路径均已收口为 App.xaml 冻结共享 Geometry，
    # 由运行态事实（FilterFunnelIconSurvivesAliasedCapture、NotesSearchDuplicateMagnifierRemoved、
    # MainWindowChromeButtonsUseVectorPaths 与独立窗口验证 SharedIconGeometriesFrozenAndDeduplicated）共同钉住，
    # 不再按旧内联 Data="M ..." 源码正则断言。
    $floatingXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml') -Raw -Encoding UTF8
    Assert-Equal $true (
        $mainWindowNotesSource -match 'FilterButtonText\.Text = count == 0 \? "筛选"') '筛选摘要刷新只更新具名文字、不再整体替换 Button.Content 销毁漏斗图标（#154 源码契约）'
    Assert-Equal $true (
        $mainWindowNotesSource -notmatch 'FilterButton\.Content\s*=') '不存在 FilterButton.Content 字符串赋值（#154 源码契约）'
    Assert-Equal $false (
        $mainWindowXamlSource.Contains('M 8,2.5 C 11,2.5 13.5,5 13.5,8')) '便签页标签旁重复搜索镜已移除（#154 源码契约）'
    Assert-Equal $true (
        $mainWindowXamlSource -notmatch 'Content="−"' -and
        $mainWindowXamlSource -notmatch 'Content="×"') '管理窗窗铬不再是文本字形（#154 源码契约）'
    Assert-Equal $true (
        $mainWindowXamlSource -notmatch 'Content="⚙"' -and
        $mainWindowXamlSource -notmatch 'Content="⌄"' -and
        $mainWindowCodeSource -notmatch '"⌃"|"⌄"' -and
        $mainWindowXamlSource -match '(?s)x:Name="PreferencesButton"[^>]*Padding="0"[^>]*>\s*<Path\b' -and
        $mainWindowXamlSource -match '(?s)x:Name="CountdownEditorExpandButton"[^>]*Padding="0"[^>]*>\s*<Path\b') '命令栏设置齿轮与展开入口为矢量路径且内边距归零，不再是 ⚙/⌄/⌃ 文本字形（源码契约）'
    $mainSegmentStyleBody = [regex]::Match(
        $mainWindowXamlSource,
        'x:Key="MainSegmentButton".*?x:Key="MainIconButton"',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $mainSegmentStyleBody -match 'CornerRadius="22"' -and
        $mainSegmentStyleBody -match 'CornerRadius="19"') '主窗页签模板激活胶囊短边一半全圆角（环 22 / Surface 19）（#154 源码契约）'
    $mainNoteSegmentStyleBody = [regex]::Match(
        $mainWindowXamlSource,
        'x:Key="MainNoteSegmentButton".*?x:Key="MainNoteDateDisclosureButton"',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $mainNoteSegmentStyleBody -match 'CornerRadius="18"' -and
        $mainNoteSegmentStyleBody -match 'CornerRadius="16"') '便签状态分段激活胶囊短边一半全圆角（环 18 / Surface 16）（#154 源码契约）'
    Assert-Equal $true (
        $appXamlSource -match '(?s)x:Key="FloatingHeaderSegmentButton".*?CornerRadius="18"') '悬浮工作区分段激活胶囊圆角 18 = 短边 36 一半（#154 源码契约）'
    Assert-Equal $true (
        $floatingXamlSource -notmatch '<DropShadowEffect') '悬浮外壳无字面色 DropShadowEffect 元素（#154 源码契约）'
    Assert-Equal $true (
        $mainWindowXamlSource -match 'Canvas\.Left="395"(?s).*?每一个期待，都值得被认真对待' -and
        $mainWindowXamlSource -match 'Canvas\.Left="653"(?s).*?生活很忙，但别忘了可爱') '倒计时页手写体装饰落点为 CountdownWorkspace Canvas 绝对坐标（#154 源码契约）'
    $mainWindowRootElement = [regex]::Match(
        $mainWindowXamlSource,
        '(?s)<Window\s[^>]*>').Value
    Assert-Equal $true (
        $mainWindowRootElement.Length -gt 0 -and
        -not $mainWindowRootElement.Contains('AllowsTransparency')) '管理窗根元素不开整窗透明（弹层 Popup 的透明不受限）（#154 源码契约）'
    Assert-Equal $true (
        $mainWindowXamlSource -match '<shell:WindowChrome.WindowChrome>(?s).*?CornerRadius="0"(?s).*?GlassFrameThickness="0"') '管理窗保留无透明 WPF 窗铬基线，圆角交给 DWM（#200 源码契约）'
    $dwmWindowChromeSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\DwmWindowChrome.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $mainWindowNotesSource -match 'SourceInitialized\s*\+=' -and
        $dwmWindowChromeSource -match 'DWMWA_WINDOW_CORNER_PREFERENCE' -and
        $dwmWindowChromeSource -match 'DWMWCP_ROUND' -and
        $dwmWindowChromeSource -match 'DwmSetWindowAttribute' -and
        $dwmWindowChromeSource -match 'MainWindowDwmRoundedCornersFallback' -and
        $dwmWindowChromeSource -match 'catch \(Exception') '主窗口 SourceInitialized 请求 Windows 11 DWM 原生圆角，失败只记录降级且不启用整窗透明（#200 源码契约）'
    Assert-Equal 0 @($applicationValidationPropertyNames | Where-Object { $_ -in @('DeepModuleCount', 'DeepModuleInterfaces') }).Count 'validate-only 不输出类型清单或固定 deep module 计数'
    foreach ($factName in $windowVerificationFacts.Keys) {
        Assert-Equal $false ($factName -in @($applicationValidationPropertyNames)) `
            "#273/#274/#297 产品 validate-only 不再产出已迁入独立窗口项目的同名字段：$factName"
    }
    Assert-Equal $true ([bool] $applicationValidation.ValidationReportModuleDeep) '兼容字段由验证报告真实 JSON 契约计算'
    # #129 去重迁移（U1 独有断言）：DatePicker 文本点击与主题弹层系列。
    Assert-Equal $true ([double] $applicationValidation.DatePickerTextAvailableWidth -gt 0) '日期框实测可用宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.DatePickerTextRequiredWidth -gt 0) '日期框实测需求宽度为正（#129 自 U1 迁移）'
    $productionDatePickerMeasurements = @($applicationValidation.DatePickerProductionMeasurements)
    # 管理窗等比收缩后正文降一档而日期模板下拉列不缩，#312 将全部六处生产日期框纳入裁切几何断言。
    $clippingGuardedDatePickers = @('Main.CountdownDate', 'Main.NoteDate', 'Main.NoteDateFilter', 'Floating.NoteDate', 'ReminderRules.FirstDueDate')
    foreach ($measurement in @(
        $productionDatePickerMeasurements |
            Where-Object { $_.Name -in $clippingGuardedDatePickers }
    )) {
        Assert-Equal $true ([bool] $measurement.TextFit.Fits) "日期框完整中文日期不裁切：$($measurement.Name)（#190 / #237 / #312）"
        Assert-Equal $true (
            [double] $measurement.TextFit.Available -gt 0 -and
            [double] $measurement.TextFit.Required -gt 0 -and
            [double] $measurement.TextFit.Available -ge [double] $measurement.TextFit.Required
        ) "日期框文本宽度不超过可用宽度：$($measurement.Name)（#190 / #237 / #312）"
    }
    Assert-Equal 5 @(
        $productionDatePickerMeasurements |
            Where-Object { $_.Name -in $clippingGuardedDatePickers }
    ).Count '主窗口三处、悬浮窗与规则编辑器日期框均纳入裁切几何断言（#190 / #237 / #312）'
    $reminderCenterDateMeasurement = $applicationValidation.DatePickerReminderCenterMeasurement
    Assert-Equal $true ([bool] $reminderCenterDateMeasurement.TextFit.Fits) '提醒中心自定义稍后日期框完整中文日期不裁切（#312）'
    Assert-Equal $true (
        [double] $reminderCenterDateMeasurement.TextFit.Available -gt 0 -and
        [double] $reminderCenterDateMeasurement.TextFit.Required -gt 0 -and
        [double] $reminderCenterDateMeasurement.TextFit.Available -ge [double] $reminderCenterDateMeasurement.TextFit.Required
    ) '提醒中心自定义稍后日期框文本宽度不超过可用宽度（#312）'
    Assert-Equal $true ([double] $applicationValidation.CalendarHeaderTextAvailableWidth -gt 0) '日历头部实测可用宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.CalendarHeaderTextRequiredWidth -gt 0) '日历头部实测需求宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([bool] $applicationValidation.MainEmptyStateGuidance.CountdownElementsVisible) '倒计时首次空态显示角色、标题、说明和填写引导'
    Assert-Equal $true ([bool] $applicationValidation.MainEmptyStateGuidance.NotesElementsVisible) '便签首次空态显示角色、标题、说明和填写引导'
    Assert-Equal $true ([bool] $applicationValidation.MainEmptyStateGuidance.AddActionsFocusEditors) '两个空态填写引导聚焦对应编辑器'
    Assert-Equal $true ([bool] $applicationValidation.MainEmptyStateGuidance.DecorationsAreNonInteractive) '空态角色插画不参与读屏和命中测试'
    Assert-Equal $true ([bool] $applicationValidation.MainEmptyStateGuidance.PopulatedListsRestoreEmptyState) '列表空态与非空列表切换后可恢复'
    Assert-Equal $mainReferenceBaselineRequired ([bool] $applicationValidation.MainReferenceBaselineRequested) '主窗口参考基线只在源码树存在双 manifest 时请求'
    Assert-Equal $mainReferenceBaselineRequired ([bool] $applicationValidation.MainReferenceBaselineManifestAvailable) '主窗口参考 manifest 可用状态匹配源码树或发布包模式'
    Assert-Equal 'alpha-metrics-mismatch,content-roi-mismatch,duplicate-capture-id,duplicate-path,duplicate-scenario,duplicate-state-fingerprint,executable-hash-mismatch,malformed-manifest,missing-png,orphan-png,pixel-metrics-mismatch,png-hash-mismatch,reused-frame,source-hash-mismatch,state-fingerprint-mismatch,wrong-dimensions' ((@($applicationValidation.MainReferenceBaselineNegativeFixtures) | Sort-Object) -join ',') '主窗口正式视觉负向夹具集合完整'
    if ($mainReferenceBaselineRequired) {
    Assert-Equal (-not $mainReferenceBaselineDeferred) ([bool] $applicationValidation.MainReferenceBaselineValidated) '主窗口八场景真实 WPF 帧通过正式 manifest（基线过期已延后时如实记为未通过）'
    Assert-Equal "$($visualBaseline.Main.RelativeDirectory)/manifest.json" ([string] $applicationValidation.MainReferenceBaselineManifestPath) '主窗口 manifest 报告路径保持仓库相对格式'
    Assert-Equal 64 ([string] $applicationValidation.MainReferenceBaselineSourceAggregateSha256).Length '主窗口视觉源码聚合使用 SHA-256'
    Assert-Equal 64 ([string] $applicationValidation.MainReferenceBaselineExecutableSha256).Length '主窗口正式参考帧绑定最终 EXE SHA-256'
    if (-not $mainReferenceBaselineDeferred) {
        Assert-Equal 16 @($applicationValidation.MainReferenceBaselineGates.PSObject.Properties | Where-Object { [bool] $_.Value }).Count '主窗口正式 manifest 十六项门禁全部通过'
    }
    $mainReferenceCaptures = @($applicationValidation.MainReferenceBaselineCaptures)
    $expectedMainReferenceCaptureIds = @(
        'main-day-countdowns-empty',
        'main-day-countdowns-representative',
        'main-day-countdowns-stress',
        'main-day-notes-edit',
        'main-day-notes-empty',
        'main-day-notes-filter-open',
        'main-day-notes-representative',
        'main-day-notes-selected',
        'main-day-notes-stress'
    )
    Assert-Equal 9 $mainReferenceCaptures.Count '主窗口正式 manifest 严格绑定九帧'
    Assert-Equal ($expectedMainReferenceCaptureIds -join ',') ((@($mainReferenceCaptures.CaptureId) | Sort-Object) -join ',') '主窗口八场景 capture ID 固定'
    Assert-Equal 9 @($mainReferenceCaptures | ForEach-Object { "$($_.Theme)|$($_.Workspace)|$($_.State)" } | Sort-Object -Unique).Count '主窗口九个 Theme/Workspace/State 组合唯一'
    Assert-Equal 9 @($mainReferenceCaptures.BaselineSha256 | Sort-Object -Unique).Count '主窗口九帧 PNG hash 全部唯一'
    Assert-Equal 9 @($mainReferenceCaptures.StateFingerprint.Sha256 | Sort-Object -Unique).Count '主窗口九帧状态指纹全部唯一'
    Assert-Equal 0 @($mainReferenceCaptures | Where-Object { $_.Path -notlike "$($visualBaseline.Main.RelativeDirectory)/*.png" -or (-not $mainReferenceBaselineDeferred -and $_.BaselineSha256 -ne $_.ActualSha256) }).Count '主窗口九帧路径可移植且基线与实拍 SHA 一致（基线过期已延后时只核对路径）'
    Assert-Equal 0 @($mainReferenceCaptures | Where-Object { $_.Alpha.Minimum -ne 255 -or $_.Alpha.Maximum -ne 255 -or $_.Alpha.NonOpaquePixelCount -ne 0 -or $_.Alpha.OpaquePixelCount -ne 864000 }).Count '主窗口九帧 864×1000 画布全部不透明'
    Assert-Equal 0 @($mainReferenceCaptures | Where-Object { $_.ContentRoi.Algorithm -ne 'fixed full-canvas ROI for opaque 864x1000 main-window surface' -or $_.ContentRoi.X -ne 0 -or $_.ContentRoi.Y -ne 0 -or $_.ContentRoi.Width -ne 864 -or $_.ContentRoi.Height -ne 1000 -or $_.ContentRoi.PixelCount -ne 864000 }).Count '主窗口 opaque surface 使用固定全画布 ROI 而非透明 alpha ROI'
    if (-not $mainReferenceBaselineDeferred) {
        Assert-Equal 0 @($mainReferenceCaptures | Where-Object { [int] $_.Comparison.MaxAbsoluteChannelDelta -gt 8 -or [double] $_.Comparison.MeanAbsoluteError -gt 0.02 -or [double] $_.Comparison.RootMeanSquareError -gt 0.25 -or [int] $_.Comparison.ChangedPixelCount -gt 500 }).Count '主窗口九帧像素指标未超过 manifest 固定阈值'
    }
    Assert-Equal 2 @($mainReferenceCaptures | Where-Object { $_.StateFingerprint.CountdownCount -eq 0 -and $_.StateFingerprint.NoteCount -eq 0 }).Count '主窗口 Empty 两态确实绑定零数据设置'
    Assert-Equal 2 @($mainReferenceCaptures | Where-Object { $_.State -eq 'Representative' -and $_.StateFingerprint.CountdownCount -eq 3 -and $_.StateFingerprint.NoteCount -eq 3 -and $_.StateFingerprint.ActiveNoteCount -eq 3 }).Count '主窗口 Representative 两态绑定少量倒计时、未完成便签与提醒'
    Assert-Equal 1 @($mainReferenceCaptures | Where-Object { $_.State -eq 'Edit' -and $_.StateFingerprint.CountdownCount -eq 3 -and $_.StateFingerprint.NoteCount -eq 3 }).Count '主窗口 Edit 便签帧绑定 Representative 数据并打开编辑器'
    Assert-Equal 1 @($mainReferenceCaptures | Where-Object { $_.State -eq 'FilterOpen' -and $_.StateFingerprint.CountdownCount -eq 3 -and $_.StateFingerprint.NoteCount -eq 3 }).Count '主窗口 FilterOpen 便签帧绑定 Representative 数据并打开筛选弹层'
    Assert-Equal 2 @($mainReferenceCaptures | Where-Object { $_.State -eq 'Stress' -and $_.StateFingerprint.CountdownCount -eq 9 -and $_.StateFingerprint.NoteCount -eq 8 -and $_.StateFingerprint.ActiveNoteCount -eq 4 -and $_.StateFingerprint.CompletedNoteCount -eq 4 }).Count '主窗口 Stress 两态绑定极长标题、长便签、提醒、完成状态与多日期组'
    Assert-Equal $true ([bool] $applicationValidation.MainStressCountdownTitleVisuals) '主窗口 Stress 30 字符标题通过真实 WPF 可见性与操作区隔离门禁'
    $stressCountdownTitleMeasurements = @($applicationValidation.MainStressCountdownTitleMeasurements)
    Assert-Equal 1 $stressCountdownTitleMeasurements.Count '主窗口 Stress 标题精确测量单一日间态'
    Assert-Equal 'main-day-countdowns-stress' ((@($stressCountdownTitleMeasurements.CaptureId) | Sort-Object) -join ',') '主窗口 Stress 标题测量 capture ID 固定'
    Assert-Equal 0 @($stressCountdownTitleMeasurements | Where-Object {
        $_.RenderedText -ne '极长倒计时标题用于验证主窗口列表不会挤压操作区或破坏暖纸层级' -or
        -not $_.ExactTitleRendered -or
        $_.TextWrapping -ne 'Wrap' -or
        $_.TextTrimming -ne 'None' -or
        -not $_.TextFits -or
        -not $_.FullyVisibleInViewport -or
        -not $_.SeparatedFromRemaining -or
        -not $_.SeparatedFromActions
    }).Count '主窗口 Stress 标题日间态完整换行显示且不与剩余时间或操作按钮相交'
    $noteCardReminderMeasurements = @($applicationValidation.MainNoteCardReminderFontMeasurements)
    Assert-Equal 2 $noteCardReminderMeasurements.Count '主窗口 Representative/Stress 日间便签帧均有提醒摘要取样'
    Assert-Equal 'main-day-notes-representative,main-day-notes-stress' ((@($noteCardReminderMeasurements.CaptureId) | Sort-Object) -join ',') '主窗口便签卡提醒摘要测量 capture ID 固定'
    Assert-Equal 0 @($noteCardReminderMeasurements | Where-Object { [int] $_.SampleCount -le 0 }).Count '每帧提醒摘要取样至少命中一张可见便签卡'
    $noteCardReminderFontSizeDip = [double] $applicationValidation.MainNoteCardReminderFontSizeDip
    if ($noteCardReminderFontSizeDip -lt 12) {
        throw "便签卡提醒摘要真实渲染字号未达合同 12 DIP：actual=[$noteCardReminderFontSizeDip]"
    }
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCardReminderFontSizeMeetsContract) '主窗口便签卡提醒摘要真实渲染达到 12 DIP'
    Assert-Equal 0 @($noteCardReminderMeasurements | Where-Object { [double] $_.FontSizeDip -lt 12 -or -not $_.MeetsContract }).Count '每份便签卡提醒摘要取样真实渲染均 ≥ 12 DIP'
    if (-not $mainReferenceBaselineDeferred) {
        Assert-Equal 0 @($applicationValidation.MainReferenceBaselineDiagnostics).Count '主窗口正式 manifest 验证没有残留诊断'
    }
    Assert-Equal $true ([bool] $applicationValidation.MainDaySingleBorderGate) '主窗口日间态在声明装饰带之外只保留一层控件边框'
    Assert-Equal $true ([bool] $applicationValidation.MainDaySingleBorderGateIsolationBehavior) '主窗口意外控件边、标签相交和下半装饰缺失负夹具逐项失败'
    Assert-Equal 'unexpected-control-edge,label-intersection,missing-lower-ornament' ((@($applicationValidation.MainDaySingleBorderNegativeFixtures) -join ',')) '主窗口单边框负向夹具集合固定'
    $singleBorderMeasurements = @($applicationValidation.MainDaySingleBorder.Measurements | Sort-Object StateId)
    Assert-Equal 'Countdown-Day,Notes-Day' ((@($singleBorderMeasurements.StateId) -join ',')) '主窗口单边框精确覆盖日间两个工作区'
    Assert-Equal 0 @($singleBorderMeasurements | Where-Object { -not $_.ExactControlEdges -or -not $_.LabelsClear -or -not $_.LowerDecorationPresent -or [int] $_.LowerDecorationPixelCount -le 0 }).Count '主窗口两态控件边、标签隔离和声明下半装饰均由像素测量通过'
    Assert-Equal 'Countdown-Day:893/894/895/932/933:889:174;Notes-Day:819/820/836/837/842/843/848/849/864/865/866:813:174' ((@($singleBorderMeasurements | ForEach-Object { "$($_.StateId):$(@($_.EdgeRows) -join '/'):$($_.ControlScanTop):$($_.DeclaredBottomBandStart)" }) -join ';')) '主窗口实时渲染暮蓝金霞空列表单边框、标签隔离区与顶部海岸装饰带边界精确固定（#407 2A）'
    }
    else {
        Assert-Equal $false ([bool] $applicationValidation.MainReferenceBaselineValidated) '发布包不伪造未携带主窗口参考资产时的视觉验收'
        Assert-Equal 0 @($applicationValidation.MainReferenceBaselineCaptures).Count '发布包不伪造主窗口参考帧度量'
        Assert-Equal $false ([bool] $applicationValidation.MainStressCountdownTitleVisuals) '发布包不伪造未执行的 Stress 标题真实 WPF 验收'
        Assert-Equal 0 @($applicationValidation.MainStressCountdownTitleMeasurements).Count '发布包不伪造 Stress 标题测量'
        Assert-Equal $false ([bool] $applicationValidation.MainNoteCardReminderFontSizeMeetsContract) '发布包不伪造便签卡提醒摘要 12 DIP 门'
        Assert-Equal 0 @($applicationValidation.MainNoteCardReminderFontMeasurements).Count '发布包不伪造便签卡提醒摘要测量'
    }
    $countdownEmptyContrastMeasurements = @($applicationValidation.CountdownEmptyStateContrastMeasurements)
    Assert-Equal 1 $countdownEmptyContrastMeasurements.Count '倒计时空态对比度精确覆盖日间态'
    Assert-Equal 'Day' ((@($countdownEmptyContrastMeasurements.Theme) | Sort-Object) -join ',') '倒计时空态对比度主题集合固定'
    Assert-Equal 0 @($countdownEmptyContrastMeasurements | Where-Object { [double] $_.ContrastRatio -lt 4.5 -or -not $_.ForegroundUsesMutedBrush -or -not $_.ActualBackgroundMatchesBackdrop -or -not $_.TransparentAncestors -or -not $_.TextWithinBackdrop }).Count '倒计时空态使用真实可见背景与动态主题资源'
    Assert-Equal 0 @($countdownEmptyContrastMeasurements | Where-Object { [double] $_.HeadingContrastRatio -lt 4.5 -or -not $_.HeadingUsesInkBrush -or -not $_.HeadingTextWithinBackdrop }).Count '倒计时空态标题另行使用 InkBrush 且对可见背景达到 4.5:1'
    # #129 去重迁移（U1 独有断言）：紧凑布局实测宽度、时间下拉与主窗口控件存在性系列。
    Assert-Equal $true ([double] $applicationValidation.CountdownInputHeight -gt 0) '倒计时输入实测高度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.CountdownNameWidth -gt 0) '名称输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.TargetDateWidth -gt 0) '日期输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.TargetTimeWidth -gt 0) '截止时刻输入实测宽度为正（#328 替代原三联时/分/秒下拉）'
    Assert-Equal $true ([double] $applicationValidation.DisplayPrecisionWidth -gt 0) '精度输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedTargetDateWidth -gt 0) '展开态日期输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedTargetTimeWidth -gt 0) '展开态截止时刻输入实测宽度为正（#328 替代原三联时/分/秒下拉）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedDisplayPrecisionWidth -gt 0) '展开态精度输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.CountdownPreferenceInputHeight -gt 0) '偏好输入实测高度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.MonthlySalaryWidth -gt 0) '月薪输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.WorkStartWidth -gt 0) '上班时间输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.WorkEndWidth -gt 0) '下班时间输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedMonthlySalaryWidth -gt 0) '展开态月薪输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedWorkStartWidth -gt 0) '展开态上班输入实测宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.ExpandedWorkEndWidth -gt 0) '展开态下班输入实测宽度为正（#129 自 U1 迁移）'
    $noteEmptyContrastMeasurements = @($applicationValidation.NoteEmptyStateContrastMeasurements)
    Assert-Equal 1 $noteEmptyContrastMeasurements.Count '便签空态对比度精确覆盖日间态'
    Assert-Equal 'Day' ((@($noteEmptyContrastMeasurements.Theme) | Sort-Object) -join ',') '便签空态对比度主题集合固定'
    Assert-Equal 0 @($noteEmptyContrastMeasurements | Where-Object { [double] $_.ContrastRatio -lt 4.5 -or -not $_.ForegroundUsesMutedBrush -or -not $_.ActualBackgroundMatchesBackdrop -or -not $_.TransparentAncestors -or -not $_.TextWithinBackdrop }).Count '便签空态使用真实可见背景与 MutedBrush 动态主题资源'
    Assert-Equal 0 @($noteEmptyContrastMeasurements | Where-Object { [double] $_.HeadingContrastRatio -lt 4.5 -or -not $_.HeadingUsesInkBrush -or -not $_.HeadingTextWithinBackdrop }).Count '便签空态标题另行使用 InkBrush 且对可见背景达到 4.5:1'
    Assert-Equal $true ([bool] $applicationValidation.CountdownIncrementalRefreshIdentityMatches) '主窗口倒计时 tick 保留行控件与文字目标实例'
    Assert-Equal $true ([bool] $applicationValidation.CountdownExpiryVisualsFlipTogether) '主窗口倒计时到期同时翻转卡片背景和危险文字色'
    $countdownIncrementalRefresh = $applicationValidation.CountdownIncrementalRefresh
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.FocusPreserved) '普通 tick 保留倒计时行内真实键盘焦点'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.NonZeroScrollPreserved) '普通 tick 保留倒计时列表非零滚动位置'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.PointerStatePreserved) '普通 tick 保留倒计时行真实 mouse capture pointer 状态'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.CollectionChangeRebuilt) '倒计时集合变化触发行重建并呈现新记录'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.FilterChangeRebuilt) '倒计时筛选结果变化触发行重建并移除不匹配记录'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.PrecisionChangeRebuilt) '显示精度变化触发行重建'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.ExpiryChangeRebuilt) '倒计时到期状态跨界触发行重建'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.ExpiryBackgroundFlipped) '倒计时到期背景独立翻转为 ExpiredBrush'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.ExpiryRemainingTextFlipped) '倒计时到期文字独立翻转为主项数字色（到期不用删除红）'
    Assert-Equal $true ([bool] $countdownIncrementalRefresh.TriggerMatrixRebuilt) '集合、筛选、精度、到期四触发全部重建'
    Assert-Equal 6 @($applicationValidation.CountdownRemainingSamples).Count '主窗口倒计时剩余时间覆盖四种精度、超长天数及 999 天'
    Assert-Equal 0 @($applicationValidation.CountdownRemainingSamples | Where-Object { [Math]::Abs([double] $_.ColumnWidth - 228) -gt 0.01 -or [Math]::Abs([double] $_.ActualColumnWidth - 228) -gt 0.5 -or -not $_.IsFullyVisible }).Count '主窗口六项剩余时间样本均完整位于实际 228px 固定列'
    Assert-Equal '20;20;20;20' ((@($applicationValidation.CountdownRemainingSamples)[0..3] | ForEach-Object { $_.FontSize }) -join ';') '主窗口四种普通精度保持 20 DIP'
    Assert-Equal $true ([bool] ([double] @($applicationValidation.CountdownRemainingSamples)[4].FontSize -ge 13 -and [double] @($applicationValidation.CountdownRemainingSamples)[4].FontSize -lt 20)) '主窗口超长天数仅对长文本执行有界字号适配'
    Assert-Equal 0 @($applicationValidation.CountdownRemainingSamples | Where-Object { -not $_.BlocksFullyVisible -or $_.RenderedBlockText -ne $_.ExpectedText.Replace('小时', '时').Replace('分钟', '分') }).Count '主窗口真实数字色块全部完整单行显示'
    Assert-Equal 0 @(@($applicationValidation.CountdownRemainingSamples)[0..3] | Where-Object { -not $_.IsPrimary -or $_.ValueFontSize -ne 30 -or $_.ValueFontSize -le $_.TitleFontSize }).Count '主窗口普通主项实际数值为 30 DIP 且大于标题'
    $main999 = @($applicationValidation.CountdownRemainingSamples | Where-Object Precision -eq 'Second999Days')
    Assert-Equal 1 $main999.Count '主窗口显式覆盖 999 天主项'
    Assert-Equal '999 天 13 时 18 分 59 秒' $main999[0].RenderedBlockText '主窗口 999 天各数值和单位无裁切'
    Assert-Equal $true ([bool] ($main999[0].IsPrimary -and $main999[0].BlocksFullyVisible -and $main999[0].ValueFontSize -gt $main999[0].TitleFontSize)) '主窗口 999 天主项完整可读并保持数值层级'
    $mainNoteCompletionMeasurements = @($applicationValidation.MainNoteCompletionMeasurements)
    Assert-Equal 3 $mainNoteCompletionMeasurements.Count '主窗口、标签选择器与悬浮窗均有真实 WPF 尺寸测量'
    Assert-Equal 'FloatingWindow,MainWindow,TagSelector' ((@($mainNoteCompletionMeasurements.User) | Sort-Object) -join ',') '便签完成复选框测量用户集合固定'
    $mainNoteCompletionMeasurement = @($mainNoteCompletionMeasurements | Where-Object User -eq 'MainWindow')[0]
    Assert-Equal $true ([double] $mainNoteCompletionMeasurement.BoxWidth -ge 17.5 -and [double] $mainNoteCompletionMeasurement.BoxHeight -ge 17.5 -and [double] $mainNoteCompletionMeasurement.TickWidth -ge 9.5 -and [double] $mainNoteCompletionMeasurement.TickHeight -ge 6.5 -and [bool] $mainNoteCompletionMeasurement.UsesDedicatedStyle -and [bool] $mainNoteCompletionMeasurement.UsesWarmTokens -and [double] $mainNoteCompletionMeasurement.CornerRadius -ge 4) '主窗口专用模板方框、勾号、圆角与暖色 token 达标'
    Assert-Equal 0 @($mainNoteCompletionMeasurements | Where-Object { $_.User -ne 'MainWindow' -and ([math]::Abs([double] $_.BoxWidth - 18) -gt 0.5 -or [math]::Abs([double] $_.BoxHeight - 18) -gt 0.5 -or [math]::Abs([double] $_.TickWidth - 10) -gt 0.5 -or [math]::Abs([double] $_.TickHeight - 7) -gt 0.5 -or [bool] $_.UsesDedicatedStyle) }).Count '标签选择器与悬浮窗仍使用 18px 全局模板'
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCompletionInteractionBehavior.Checked) '主窗口真实复选框可勾选'
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCompletionInteractionBehavior.Unchecked) '主窗口真实复选框可取消'
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCompletionInteractionBehavior.PersistenceFailureRolledBack) '主窗口便签完成写盘失败时 UI 与状态回滚'
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCompletionInteractionBehavior.AccessibleNamesUpdated) '主窗口便签完成复选框可访问名称随状态更新'
    Assert-Equal $true ([bool] $applicationValidation.MainNoteCompletionInteractionBehavior.AccessibleNamesHaveNoLineBreaks) 'settings JSON 注入含换行便签后可访问名称不含换行'
    Assert-Equal 3 ([int] $applicationValidation.MainCharacterPanelDockCount) '主窗口角色场景栏保留三个玩偶底座'
    Assert-Equal $floatingReferenceBaselineRequired ([bool] $applicationValidation.FloatingReferenceBaselineRequested) '悬浮窗参考基线只在源码树存在 manifest 时请求'
    Assert-Equal $floatingReferenceBaselineRequired ([bool] $applicationValidation.FloatingReferenceBaselineManifestAvailable) '悬浮窗参考 manifest 可用状态匹配源码树'
    Assert-Equal 'alpha-metrics-mismatch,content-roi-mismatch,duplicate-path,duplicate-scenario-theme,executable-hash-mismatch,malformed-manifest,missing-png,orphan-png,pixel-metrics-mismatch,png-hash-mismatch,source-hash-mismatch,wrong-dimensions' ((@($applicationValidation.FloatingReferenceBaselineNegativeFixtures) | Sort-Object) -join ',') '悬浮窗参考 manifest 负向夹具集合完整'
    Assert-Equal 'duplicate-capture-id,duplicate-state-fingerprint,long-note-layout-unreachable,long-note-typography-mismatch,reused-frame,state-fingerprint-mismatch,swapped-top-bottom,top-bottom-pixel-difference-too-small' ((@($applicationValidation.FloatingReferenceFreshnessNegativeFixtures) | Sort-Object) -join ',') '长便签帧新鲜度与排版负向夹具集合完整'
    $expectedLongNoteCaptureIds = 'long-notes-day-bottom,long-notes-day-top'
    $longNoteMeasurements = @($applicationValidation.FloatingLongNotesMeasurements)
    Assert-Equal 2 $longNoteMeasurements.Count '长便签真实 WPF 精确测量日间 top/bottom 两态'
    Assert-Equal $expectedLongNoteCaptureIds ((@($longNoteMeasurements.CaptureId) | Sort-Object) -join ',') '长便签测量 capture ID 固定'
    Assert-Equal 0 @($longNoteMeasurements | Where-Object { -not $_.BodyHasNoManualLineBreaks -or -not $_.NaturalWraps -or -not $_.UsesOnlyOuterScroller -or -not $_.OuterScrollable -or -not $_.PrimaryAnchorReachable -or -not $_.SafeAreaMatches }).Count '长便签每态均证明无手工换行、自然折行、仅外层滚动、锚点可达和安全区'
    Assert-Equal 0 @($longNoteMeasurements | Where-Object { [double] $_.BodyFontSize -ne 13 -or [double] $_.BodyLineHeight -ne 18 -or [double] $_.ReminderFontSize -ne 13 -or [double] $_.ReminderLineHeight -ne 17 -or -not $_.TypographyMatches }).Count '长便签日间 top/bottom 两态均满足正文与提醒 13px 显式排版'
    Assert-Equal 0 @($longNoteMeasurements | Where-Object { $_.State -eq 'Top' -and [math]::Abs([double] $_.VerticalOffset) -gt 1 }).Count '长便签 top 四舍五入 offset 约等于零'
    Assert-Equal 0 @($longNoteMeasurements | Where-Object { $_.State -eq 'Bottom' -and [math]::Abs([double] $_.VerticalOffset - [double] $_.ScrollableHeight) -gt 1 }).Count '长便签 bottom offset 约等于 ScrollableHeight'
    Assert-Equal 0 @($longNoteMeasurements | Where-Object { ([string] $_.NoteTextSha256).Length -ne 64 -or [string]::IsNullOrWhiteSpace([string] $_.FirstVisibleAnchor) -or [string]::IsNullOrWhiteSpace([string] $_.LastVisibleAnchor) }).Count '长便签每态绑定正文 SHA-256 与可见首尾锚点'
    $longNoteCaptures = @($applicationValidation.FloatingLongNotesCaptures)
    Assert-Equal 2 $longNoteCaptures.Count '长便签真实 WPF 写出两态帧'
    Assert-Equal $expectedLongNoteCaptureIds ((@($longNoteCaptures.CaptureId) | Sort-Object) -join ',') '长便签两态 capture ID 固定'
    Assert-Equal 2 @($longNoteCaptures.PngSha256 | Sort-Object -Unique).Count '长便签两态 PNG hash 全部唯一'
    Assert-Equal 2 @($longNoteCaptures.StateFingerprint.Sha256 | Sort-Object -Unique).Count '长便签两态 fingerprint 全部唯一'
    if ($floatingReferenceBaselineRequired) {
        $floatingReferenceBaselineDefinition = Get-Content -LiteralPath $floatingReferenceBaselineManifest -Raw |
            ConvertFrom-Json -Depth 100
        Assert-Equal (-not $floatingReferenceBaselineDeferred) ([bool] $applicationValidation.FloatingReferenceBaselineValidated) '当前真实 WPF 日间截图通过版本化 manifest（基线过期已延后时如实记为未通过）'
        Assert-Equal "$($visualBaseline.Floating.RelativeDirectory)/manifest.json" ([string] $applicationValidation.FloatingReferenceBaselineManifestPath) 'manifest 报告路径保持仓库相对可移植格式'
        Assert-Equal $visualBaseline.Version ([string] $floatingReferenceBaselineDefinition.baselineVersion) '悬浮窗正式 manifest 版本与测试路径一致'
        Assert-Equal 64 ([string] $applicationValidation.FloatingReferenceBaselineSourceAggregateSha256).Length '悬浮窗视觉源码聚合使用 SHA-256'
        Assert-Equal 64 ([string] $applicationValidation.FloatingReferenceBaselineExecutableSha256).Length '悬浮窗参考帧绑定生成 EXE SHA-256'
        if (-not $floatingReferenceBaselineDeferred) {
            Assert-Equal 12 @($applicationValidation.FloatingReferenceBaselineGates.PSObject.Properties | Where-Object { [bool] $_.Value }).Count '悬浮窗参考 manifest 十二个真实门禁全部通过'
        }
        Assert-Equal 5 @($applicationValidation.FloatingReferenceBaselineCaptures).Count '悬浮窗参考 manifest 严格绑定五帧（#236 收尾场景）'
        Assert-Equal 'floating-countdowns-day,floating-workday-complete-day,long-notes-day-bottom,long-notes-day-top,notes-search-expanded-day' ((@($applicationValidation.FloatingReferenceBaselineCaptures.CaptureId) | Sort-Object) -join ',') '悬浮窗参考 manifest capture ID 固定'
        if (-not $floatingReferenceBaselineDeferred) {
            Assert-Equal 8 @($applicationValidation.FloatingReferenceFreshnessGates.PSObject.Properties | Where-Object { [bool] $_.Value }).Count '长便签八个真实新鲜度与排版门禁全部通过'
        }
        Assert-Equal 5 @($applicationValidation.FloatingReferenceBaselineCaptures.BaselineSha256 | Sort-Object -Unique).Count '五帧 PNG hash 全部唯一'
        Assert-Equal 5 @($floatingReferenceBaselineDefinition.captures).Count '悬浮窗正式 manifest 严格声明五帧'
        foreach ($expectedCapture in @($floatingReferenceBaselineDefinition.captures)) {
            $reportedCapture = @($applicationValidation.FloatingReferenceBaselineCaptures |
                Where-Object CaptureId -eq ([string] $expectedCapture.captureId))
            Assert-Equal 1 $reportedCapture.Count "悬浮窗 capture ID 唯一绑定正式 manifest：$($expectedCapture.captureId)"
            Assert-Equal ([string] $expectedCapture.path) ([string] $reportedCapture[0].Path) "悬浮窗 capture 路径绑定正式 manifest：$($expectedCapture.captureId)"
            Assert-Equal ([string] $expectedCapture.pngSha256) ([string] $reportedCapture[0].BaselineSha256) "悬浮窗 baseline SHA 绑定正式 manifest：$($expectedCapture.captureId)"
            if (-not $floatingReferenceBaselineDeferred) {
                Assert-Equal ([string] $expectedCapture.pngSha256) ([string] $reportedCapture[0].ActualSha256) "悬浮窗实拍 SHA 绑定正式 manifest：$($expectedCapture.captureId)"
            }
        }
        if (-not $floatingReferenceBaselineDeferred) {
            Assert-Equal 0 @($applicationValidation.FloatingReferenceBaselineCaptures | Where-Object { [int] $_.Comparison.MaxAbsoluteChannelDelta -gt 8 -or [double] $_.Comparison.MeanAbsoluteError -gt 0.02 -or [double] $_.Comparison.RootMeanSquareError -gt 0.25 -or [int] $_.Comparison.ChangedPixelCount -gt 500 }).Count '当前真实帧像素指标未超过 manifest 固定阈值'
            Assert-Equal 0 @($applicationValidation.FloatingReferenceBaselineDiagnostics).Count '悬浮窗参考 manifest 验证没有残留诊断'
        }
    }
    else {
        Assert-Equal $false ([bool] $applicationValidation.FloatingReferenceBaselineValidated) '发布包不伪造未携带参考资产时的视觉验收'
        Assert-Equal 0 @($applicationValidation.FloatingReferenceBaselineCaptures).Count '发布包不伪造参考帧度量'
    }
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.SearchButtonShowsClosedMagnifier) '悬浮窗搜索按钮渲染闭合放大镜而不是残缺 C'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.HintNamesDescribeAction) '悬浮窗提示条词按钮可访问名称含展开动作语义且可见文本与清除钮名称不变'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.LongHintTermTrimsWithinSlot) '悬浮窗 140 字搜索词在提示条省略显示且不溢出槽位或清除钮'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.NoteFilterEmptyStateDistinguished) '悬浮窗便签筛选无匹配空态与无数据空态文案区分'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.CountdownFilterEmptyStateDistinguished) '悬浮窗倒计时筛选无匹配空态与无数据空态文案区分'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.SearchRefreshLeavesPlacementUnchanged) '悬浮窗搜索词刷新在 ActualSize 不变时不改 Left/Top'
    Assert-Equal $true ([bool] $applicationValidation.FloatingNoteSearch.ConstrainedEmptyProvidesAction) '悬浮窗搜索/筛选两种无匹配空态互斥且约束空态有下一步（#149）'
    Assert-Equal 0 ([int] $applicationValidation.FloatingReferenceContentOverlapCount) '悬浮窗参考场景没有角色与内容墨迹重叠'
    Assert-Equal 0 @($applicationValidation.FloatingReferenceContentOverlapTargets).Count '悬浮窗受保护内容遮挡明细清单为空（#129 自 U1 迁移）'
    $primaryDeadlineMeasurements = @($applicationValidation.FloatingPrimaryDeadlineMeasurements)
    Assert-Equal 2 $primaryDeadlineMeasurements.Count '主项截止行覆盖有无滚动条两份实测宽度'
    Assert-Equal $true ([bool] (@($primaryDeadlineMeasurements | Where-Object { -not $_.FullyVisible -or [double] $_.ActualWidth + 0.01 -lt [double] $_.RequiredWidth }).Count -eq 0)) '主项截止行实测宽度足以容纳完整 M 月 d 日 HH:mm'
    Assert-Equal 5 @($applicationValidation.FloatingSecondaryRemainingSamples).Count '次级倒计时门禁覆盖四种精度及长天数'
    Assert-Equal 'Day;Hour;Minute;Second;SecondLongDays' ((@($applicationValidation.FloatingSecondaryRemainingSamples) | ForEach-Object { $_.Precision }) -join ';') '次级倒计时门禁覆盖精度顺序稳定'
    Assert-Equal '4 天;4 天 13 小时;4 天 13 小时 18 分钟;4 天 13 小时 18 分钟 59 秒;2000000 天 00 小时 00 分钟 00 秒' ((@($applicationValidation.FloatingSecondaryRemainingSamples) | ForEach-Object { $_.RenderedText }) -join ';') '次级倒计时 WPF 文本逐项保留单位分隔空格'
    Assert-Equal $true ([bool] (@($applicationValidation.FloatingSecondaryRemainingSamples) | ForEach-Object { [Math]::Abs([double] $_.ColumnWidth - 194) -le 0.01 } | Where-Object { -not $_ } | Measure-Object).Count -eq 0) '次级倒计时所有样本声明 194px 固定列'
    Assert-Equal $true ([bool] (@($applicationValidation.FloatingSecondaryRemainingSamples) | ForEach-Object { [Math]::Abs([double] $_.ActualWidth - 194) -le 0.5 } | Where-Object { -not $_ } | Measure-Object).Count -eq 0) '次级倒计时所有样本实际布局宽度保持在 194px 舍入容差内'
    Assert-Equal '20;20;20;20' ((@($applicationValidation.FloatingSecondaryRemainingSamples)[0..3] | ForEach-Object { $_.FontSize }) -join ';') '次级倒计时四种常规精度保持 20px'
    Assert-Equal $true ([bool] ([double] @($applicationValidation.FloatingSecondaryRemainingSamples)[4].FontSize -ge 10 -and [double] @($applicationValidation.FloatingSecondaryRemainingSamples)[4].FontSize -lt 20)) '超长次级倒计时在 194px 列内保持可读字号并完整分格显示'
    $floatingScrollBarSamples = @($applicationValidation.FloatingScrollBarStateMeasurements)
    Assert-Equal 3 $floatingScrollBarSamples.Count '悬浮窗滚动条覆盖日间 normal/hover/drag 三态'
    Assert-Equal 'Day;Day;Day' (($floatingScrollBarSamples | ForEach-Object { $_.Theme }) -join ';') '悬浮窗滚动条日间状态顺序稳定'
    Assert-Equal 'normal;hover;drag' (($floatingScrollBarSamples | ForEach-Object { $_.State }) -join ';') '悬浮窗滚动条交互状态顺序稳定'
    Assert-Equal $true ([bool] (@($floatingScrollBarSamples | Where-Object { [Math]::Abs([double] $_.HitTargetWidth - 10) -gt 0.01 }).Count -eq 0)) '悬浮窗滚动条三态保留 10px 命中区'
    Assert-Equal $true ([bool] (@($floatingScrollBarSamples | Where-Object { [Math]::Abs([double] $_.ThumbVisualWidth - 4) -gt 0.01 }).Count -eq 0)) '悬浮窗滚动条三态只显示 4px thumb'
    Assert-Equal '0.52;0.78;0.96' (($floatingScrollBarSamples[0..2] | ForEach-Object { $_.ThumbOpacity }) -join ';') '悬浮窗滚动条 hover/drag 只增强可见度'
    Assert-Equal $true ([bool] (@($floatingScrollBarSamples | Where-Object { [double] $_.ThumbVisualRight -gt 485.01 -or [double] $_.MaximumVisibleCardRight -gt ([double] $_.ThumbVisualLeft - 8) -or -not [bool] $_.DoesNotObscureContent }).Count -eq 0)) '工作日滚动条三态距卡片至少 8 DIP 且不越过 x=485'
    Assert-Equal $true ([bool] ([double] @($applicationValidation.FloatingScrollBarWheelOffsets)[1] -gt [double] @($applicationValidation.FloatingScrollBarWheelOffsets)[0])) '真实滚轮输入改变悬浮窗 ScrollViewer 偏移'
    Assert-Equal $true ([bool] ([double] @($applicationValidation.FloatingScrollBarDragOffsets)[1] -gt [double] @($applicationValidation.FloatingScrollBarDragOffsets)[0])) '真实 Thumb 拖动输入改变悬浮窗 ScrollViewer 偏移'
    Assert-Equal 'day-normal;day-hover;day-drag' ((@($applicationValidation.FloatingScrollBarCaptureNames)) -join ';') '悬浮窗滚动条日间三态截图清单完整'
    Assert-Equal (
        $dayRasterComponentFiles -join ','
    ) (
        [string]::Join(',', @($applicationValidation.FloatingDayRasterComponentAssetNames))
    ) '悬浮窗加载四个日间无文字 raster 组件'
    # #129 去重迁移（U1 独有断言）：悬浮窗存在性、工作区底部锚定、标题与页签文字测量系列。
    Assert-Equal $true ([double] $applicationValidation.FloatingCountdownBottomMargin -gt 0) '悬浮倒计时底部留白为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingNotesBottomMargin -gt 0) '悬浮便签底部留白为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingTitleTextAvailableWidth -gt 0) '悬浮标题实测可用宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingTitleTextRequiredWidth -gt 0) '悬浮标题实测需求宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingTitleTextAvailableHeight -gt 0) '悬浮标题实测可用高度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingTitleTextRequiredHeight -gt 0) '悬浮标题实测需求高度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingCountdownButtonTextAvailableWidth -gt 0) '悬浮倒计时页签实测可用宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingCountdownButtonTextRequiredWidth -gt 0) '悬浮倒计时页签实测需求宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingNotesButtonTextAvailableWidth -gt 0) '悬浮便签页签实测可用宽度为正（#129 自 U1 迁移）'
    Assert-Equal $true ([double] $applicationValidation.FloatingNotesButtonTextRequiredWidth -gt 0) '悬浮便签页签实测需求宽度为正（#129 自 U1 迁移）'
    Assert-Equal 'Day' ([string]::Join(',', @($applicationValidation.FloatingThemeBoundaryModes))) '悬浮窗固定单一日间主题'
    Assert-Equal '#FFFFFEFD' ([string]::Join(',', @($applicationValidation.FloatingThemePanelColors))) '悬浮窗面板使用暮蓝金霞珍珠白配色'
    Assert-Equal '#FF484371' ([string]::Join(',', @($applicationValidation.FloatingThemePlushGlowColors))) '悬浮窗角色场景使用站台靛阴影语义'
    Assert-Equal 'DayRaster' ([string]::Join(',', @($applicationValidation.FloatingMascotPresentationModes))) '悬浮窗固定使用日间单一角色层'
    $primaryContrastMeasurements = @($applicationValidation.FloatingPrimaryCountdownContrastMeasurements)
    Assert-Equal 3 $primaryContrastMeasurements.Count '悬浮窗主倒计时覆盖工作日、普通主项和 999 天真实 WPF 测量'
    Assert-Equal 'Day' ((@($primaryContrastMeasurements.Theme) | Sort-Object -Unique) -join ',') '悬浮窗主倒计时测量覆盖日间主题'
    $dayPrimaryContrast = @($primaryContrastMeasurements | Where-Object Theme -eq 'Day')[0]
    Assert-Equal 'Workday' $dayPrimaryContrast.Scenario '首条测量对应实际工作日'
    Assert-Equal '#FFAD304B' ([string] $dayPrimaryContrast.Foreground) '工作日秒位使用玫红 token'
    Assert-Equal 62 $dayPrimaryContrast.FontSize '工作日秒位真实字号 62 DIP'
    Assert-Equal $true ($dayPrimaryContrast.ContrastRatio -ge 4.5) '工作日全部字形下方最差底色对比度'
    foreach ($scenario in @('Ordinary', '999Days')) {
        $samples = @($primaryContrastMeasurements | Where-Object Scenario -eq $scenario)
        Assert-Equal 1 $samples.Count "$scenario 应有且仅有一次普通主项实测"
        $ordinary = $samples[0]
        Assert-Equal '#FFAD304B' ([string] $ordinary.Foreground) "$scenario 秒位为真实玫红"
        Assert-Equal 46 $ordinary.FontSize "$scenario 四组数值均为 46 DIP"
        Assert-Equal $true ($ordinary.ContrastRatio -ge 4.5) "$scenario 所有字形下最差底色对比度达到 4.5"
        Assert-Equal $true $ordinary.UsesExpectedSemanticAccent "$scenario 数字格无底色，暮蓝数字及单位、玫红秒位正确"
    }
    Assert-Equal 0 @($primaryContrastMeasurements | Where-Object { -not $_.UsesExpectedSemanticAccent -or -not $_.AccentTrackUsesAccentToken -or -not $_.AccentDiffersFromPlushGlow }).Count '三组主读数的玫红秒位与暮蓝正文和玩偶阴影独立'
    Assert-Equal 0 @($primaryContrastMeasurements | Where-Object { -not $_.IsSingleLineAndFullyVisible -or $_.FontSize -le $_.TitleFontSize }).Count '悬浮窗主项数字完整单行且明确大于标题'
    Assert-Equal '999 天 13 时 18 分 59 秒' (@($primaryContrastMeasurements | Where-Object Scenario -eq '999Days')[0].RemainingText) '悬浮窗显式覆盖 999 天完整主项'
    $quickAddPaletteBindings = @($applicationValidation.FloatingQuickAddPaletteBindings)
    Assert-Equal 1 $quickAddPaletteBindings.Count '悬浮窗快速新增报告精确包含单一日间真实控件绑定'
    Assert-Equal 'Day' ((@($quickAddPaletteBindings.Theme) | Sort-Object) -join ',') '悬浮窗快速新增绑定报告覆盖日间主题'
    $expectedQuickAddPaletteKeys = @{
        Day = 'PanelBrush,FloatingDayNoteInputTextBrush,FloatingDayErrorBrush,FloatingDayNoteInputTextBrush,FloatingDayErrorBrush'
    }
    foreach ($binding in $quickAddPaletteBindings) {
        $reportedExpected = @(
            $binding.Expected.InputSurfaceResourceKey,
            $binding.Expected.InputTextResourceKey,
            $binding.Expected.ErrorTextResourceKey,
            $binding.Expected.ReminderTextResourceKey,
            $binding.Expected.ReminderErrorResourceKey
        ) -join ','
        $reportedActual = @(
            $binding.Actual.InputSurfaceResourceKey,
            $binding.Actual.InputTextResourceKey,
            $binding.Actual.ErrorTextResourceKey,
            $binding.Actual.ReminderTextResourceKey,
            $binding.Actual.ReminderErrorResourceKey
        ) -join ','
        Assert-Equal $expectedQuickAddPaletteKeys[[string] $binding.Theme] $reportedExpected "悬浮窗快速新增 $($binding.Theme) 固定期望资源键"
        Assert-Equal $expectedQuickAddPaletteKeys[[string] $binding.Theme] $reportedActual "悬浮窗快速新增 $($binding.Theme) 真实控件解析资源键"
        foreach ($gateName in @('InputSurfaceMatches', 'InputTextMatches', 'ErrorTextMatches')) {
            Assert-Equal $true ([bool] $binding.Gates.$gateName) "悬浮窗快速新增 $($binding.Theme) 具体绑定门通过：$gateName"
        }
        Assert-Equal 0 @($binding.Gates.FailedChecks).Count "悬浮窗快速新增 $($binding.Theme) 三项具体绑定门没有失败项"
        Assert-Equal $true ([bool] $binding.Gates.Passed) "悬浮窗快速新增 $($binding.Theme) 三项具体绑定门汇总通过"
    }
    Assert-Equal 'TextBox,DatePicker,DatePickerPopup,ComboBox,ComboBoxPopup,TagSelector,TagSelectorPopup,CheckBox,ScrollViewer,ScrollBar' ([string]::Join(',', @($applicationValidation.FloatingQuickAddDayResourceChecks.PSObject.Properties.Name))) '悬浮窗快速新增日间资源枚举覆盖全部真实控件族'
    Assert-Equal 0 @($applicationValidation.FloatingQuickAddDayResourceChecks.PSObject.Properties | Where-Object { -not [bool] $_.Value }).Count '悬浮窗快速新增日间资源枚举没有失败项'
    Assert-Equal '#FFFFFEFD' ([string] $applicationValidation.FloatingQuickAddLocalCanvasColor) '悬浮窗快速新增局部表面使用珍珠白'
    Assert-Equal '#FF403969' ([string] $applicationValidation.FloatingQuickAddLocalActiveColor) '悬浮窗快速新增焦点和按压使用釉面靛 Active，不复用 Danger（#232/#407）'
    Assert-Equal '#FFEEEAF9' ([string] $applicationValidation.MainThemeBackgroundColors) '主窗口背景使用预期的海岸浅薰衣草底色'
    Assert-Equal '8' ([string] $applicationValidation.MainThemeCharacterOpacities) '主窗口角色装饰在日间主题下保持低对比度'
    Assert-Equal '#FFEEEAF9' ([string] $applicationValidation.MainThemeCharacterPanelColors) '主窗口角色场景栏使用薄雾紫配色'
    Assert-Equal $true ([int] $applicationValidation.MainDynamicCountdownCardSampleCount -gt 0) '主窗口动态倒计时卡片至少命中一个样本'
    Assert-Equal $true ([int] $applicationValidation.MainDynamicNoteCardSampleCount -gt 0) '主窗口动态便签卡片至少命中一个样本'
    Assert-Equal '#FF403969' ([string] $applicationValidation.MainActionPalette.Default) '主行动纯色语义与悬浮窗同为站台靛釉面底端色（#357/#407）'
    Assert-Equal '#FF484371' ([string] $applicationValidation.MainActionPalette.Hover) '主行动纯色悬停语义使用站台靛色（#357/#407）'
    Assert-Equal '#FF313456' ([string] $applicationValidation.MainActionPalette.Pressed) '主行动按压使用暮蓝墨纯色（#357/#407）'
    Assert-Equal ([string] $applicationValidation.MainActionPalette.Default) ([string] $applicationValidation.MainActionPalette.Floating) '主窗口与悬浮窗纯色主行动语义一致（#357/#407）'
    Assert-Equal '#FFFFFEFD' ([string] $applicationValidation.MainActionPalette.Text) '主行动文字使用珍珠白（#357/#407）'
    Assert-Equal '#FF992E3D' ([string] $applicationValidation.MainActionPalette.Danger) 'Danger 删除操作使用暮色危险深红且不复用主行动靛紫（#199/#217/#407）'
    Assert-Equal $true ([bool] $applicationValidation.ReminderCenterSourceLabelContrast.TextContrast) '提醒中心来源标签对便签卡对比度达到 4.5:1'
    Assert-Equal $true ([bool] $applicationValidation.SystemDialogPrimaryButtonContrast.TextContrast) '设置恢复与激活失败主按钮文字对比度达到 5.1:1'
    Assert-Equal $true ([bool] $applicationValidation.SystemDialogPrimaryButtonContrast.UsesActiveStaticPalette) '设置恢复与激活失败窗使用不透明淡紫底和单层海岸线边框，随系统对比度切换并恢复（#368/#406）'
    Assert-Equal $true ([bool] $applicationValidation.KeyboardFocusRingContrast.PairsMeetContrast) '键盘焦点环对画布/状态带/便签卡/容器浅色达到 3:1'
    # #152 主窗可操作：常驻焦点环、唯一焦点描边、悬停区分、按压禁用、帮助聚焦、紧凑命中。
    Assert-Equal $true ([bool] $applicationValidation.KeyboardFocusRingContrast.TabRingGapAvoidsSelectedFill) '选中粉底页签的焦点环以 1px 间隙避开粉底，邻色为容器浅色'
    Assert-Equal $true ([bool] $applicationValidation.KeyboardFocusRingContrast.FloatingCapsuleFocusRingMeetsContrast) '悬浮两页签的键盘焦点环对实际外邻色达到 3:1，海湾页的内侧留有浅色间隙'
    Assert-Equal $true ([bool] $applicationValidation.KeyboardFocusRingContrast.FloatingCapsuleUsesWorkspaceFocusToken) '悬浮焦点环按工作区使用唯一角色：海湾页深靛，便签页主按钮焦点色'
    $countdownDesignSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'DESIGN.md') -Raw -Encoding UTF8
    Assert-Equal $true (
        $countdownDesignSource -match '主项 `38 x 57`、次项 `34 x 51`' -and
        $countdownDesignSource -match '#239：秒位发生变化时直接切换，不再淡入') '主/次倒计时分格几何与秒位直接切换合同同步写入 DESIGN（#239）'
    Assert-Equal $true ([bool] $applicationValidation.ComboBoxTextClick.TextClickOpens) '主窗口、提醒中心与规则编辑器下拉点击文字区域可打开'
    Assert-Equal $true ([bool] $applicationValidation.ComboBoxTextClick.KeyboardPathsWork) '生产下拉支持 F4、Alt+Down、方向键，并在正常动画下以 Esc 完成关闭'
    Assert-Equal $true ([bool] $applicationValidation.ComboBoxTextClick.ArrowIsNotTabStop) '生产 ComboBox 箭头测量均非 Tab 停靠点'
    Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowHeaderDrag.HeaderRequestsDrag) '提醒中心、规则编辑器、设置恢复与激活失败窗标题空白均请求原生 DragMove（#368）'
    Assert-Equal '打开日历' ([string] $applicationValidation.DatePickerOpenCalendarAccessibleName) '日期框打开日历按钮具有可访问名称'
    # #129 去重迁移（U1 独有断言）：日历翻月按钮可访问名称非空。
    Assert-Equal $true (-not [string]::IsNullOrWhiteSpace([string] $applicationValidation.CalendarPreviousMonthAccessibleName)) '日历上一个月按钮具有非空可访问名称（#129 自 U1 迁移）'
    Assert-Equal $true (-not [string]::IsNullOrWhiteSpace([string] $applicationValidation.CalendarNextMonthAccessibleName)) '日历下一个月按钮具有非空可访问名称（#129 自 U1 迁移）'
    Assert-Equal $true ([bool] $applicationValidation.ActiveNotesSegmentSelectedByDefault) '分段切换默认选中未完成并显示未完成分组'
    # #129 去重迁移（U1 独有断言）：便签提醒派发、工作区切换与表单无障碍系列。
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardNavigationGates.InitialFocusSafe) '主窗口 Loaded 后实际焦点满足安全初始焦点门'
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardNavigationGates.CompleteTabSequence) (
        '主窗口倒计时与便签完整 Tab 路径双向对称且焦点可见；' +
        'countdown(forward=' + [bool] $applicationValidation.MainKeyboardBehavior.CountdownTabPath.ForwardMatches +
        ',back=' + [bool] $applicationValidation.MainKeyboardBehavior.CountdownTabPath.BackwardSymmetric +
        ',visual=' + [bool] $applicationValidation.MainKeyboardBehavior.CountdownTabPath.FocusVisualsVisible +
        ',backward=[' + [string]::Join(',', @($applicationValidation.MainKeyboardBehavior.CountdownTabPath.BackwardSequence)) +
        ']) notes(forward=' + [bool] $applicationValidation.MainKeyboardBehavior.NotesTabPath.ForwardMatches +
        ',back=' + [bool] $applicationValidation.MainKeyboardBehavior.NotesTabPath.BackwardSymmetric +
        ',visual=' + [bool] $applicationValidation.MainKeyboardBehavior.NotesTabPath.FocusVisualsVisible +
        ')')
    # #129 去重迁移（U1 独有断言）：键盘焦点基线帧不受影响；证据里的版本直接取自视觉基线常量。
    Assert-Equal $false ([bool] $applicationValidation.KeyboardFocusBaselineFramesAffected) '键盘焦点像素基线帧未被标记受影响（#129 自 U1 迁移）'
    Assert-Equal 'CountdownTab' ([string] $applicationValidation.MainKeyboardBehavior.InitialFocusedAutomationId) '主窗口 Loaded 后真实焦点落到倒计时工作区'
    Assert-Equal 'CountdownTab,NotesTab,PreferencesButton,FilterButton,TagManagerButton' ([string]::Join(',', @($applicationValidation.MainKeyboardBehavior.TabSequence))) '主窗口真实 Tab 前缀遵循视觉顺序'
    $countdownTabPath = $applicationValidation.MainKeyboardBehavior.CountdownTabPath
    $expectedCountdownTabPath = 'TopmostCheck,MinimizeButton,CloseButton,CountdownTab,NotesTab,PreferencesButton,FilterButton,TagManagerButton,CountdownName,CountdownDate,SaveCountdownButton,CountdownEditorExpandButton,CountdownListRegion,StatusText'
    Assert-Equal $expectedCountdownTabPath ([string]::Join(',', @($countdownTabPath.ExpectedSequence))) '倒计时工作区完整 Tab 契约包含标签触发器和列表区'
    Assert-Equal $expectedCountdownTabPath ([string]::Join(',', @($countdownTabPath.ForwardSequence))) '倒计时工作区真实正向 Tab 路径完整'
    $expectedCountdownTabPathBackward = @($countdownTabPath.ExpectedSequence)
    [array]::Reverse($expectedCountdownTabPathBackward)
    Assert-Equal ($expectedCountdownTabPathBackward -join ',') ([string]::Join(',', @($countdownTabPath.BackwardSequence))) '倒计时工作区真实反向 Tab 路径严格对称'
    Assert-Equal $true ([bool] $countdownTabPath.FocusVisualsVisible) '倒计时工作区每个 Tab 目标都有可见焦点样式'
    # #264：Ui ListValidation 的两条倒计时各自遍历 Edit/Delete，而非只覆盖单行。
    $expectedCountdownFocusedTargets = 'TopmostCheck,MinimizeButton,CloseButton,CountdownTab,NotesTab,PreferencesButton,FilterButton,TagManagerButton,CountdownName,CountdownDate,SaveCountdownButton,CountdownEditorExpandButton,CountdownListRegion,CountdownListRegion.Edit,CountdownListRegion.Delete,CountdownListRegion.Edit,CountdownListRegion.Delete,StatusText'
    Assert-Equal $expectedCountdownFocusedTargets ([string]::Join(',', @($countdownTabPath.ForwardFocusedTargets))) '倒计时动态列表行的编辑和删除均被真实遍历'
    $expectedCountdownFocusedTargetsBackward = @($countdownTabPath.ForwardFocusedTargets)
    [array]::Reverse($expectedCountdownFocusedTargetsBackward)
    Assert-Equal ($expectedCountdownFocusedTargetsBackward -join ',') ([string]::Join(',', @($countdownTabPath.BackwardFocusedTargets))) '倒计时每个实际焦点目标反向严格对称'
    $notesTabPath = $applicationValidation.MainKeyboardBehavior.NotesTabPath
    $expectedNotesTabPath = 'TopmostCheck,MinimizeButton,CloseButton,CountdownTab,NotesTab,PreferencesButton,FilterButton,TagManagerButton,NoteText,NoteDate,SaveNoteButton,ManageNoteReminderRulesButton,NoteTags,ActiveNotesSegment,CompletedNotesSegment,NoteSearch,NotesListRegion,StatusText'
    Assert-Equal $expectedNotesTabPath ([string]::Join(',', @($notesTabPath.ExpectedSequence))) '便签工作区完整 Tab 契约包含标签触发器和列表区'
    Assert-Equal $expectedNotesTabPath ([string]::Join(',', @($notesTabPath.ForwardSequence))) '便签工作区真实正向 Tab 路径完整'
    $expectedNotesTabPathBackward = @($notesTabPath.ExpectedSequence)
    [array]::Reverse($expectedNotesTabPathBackward)
    Assert-Equal ($expectedNotesTabPathBackward -join ',') ([string]::Join(',', @($notesTabPath.BackwardSequence))) '便签工作区真实反向 Tab 路径严格对称'
    Assert-Equal $true ([bool] $notesTabPath.FocusVisualsVisible) '便签工作区每个 Tab 目标都有可见焦点样式'
    # #264：Ui ListValidation 的五个日期分组/便签行均进入真实 Tab 路径。
    $expectedNotesFocusedTargets = 'TopmostCheck,MinimizeButton,CloseButton,CountdownTab,NotesTab,PreferencesButton,FilterButton,TagManagerButton,NoteText,NoteDate,SaveNoteButton,ManageNoteReminderRulesButton,NoteTags,ActiveNotesSegment,CompletedNotesSegment,NoteSearch,NotesListRegion,NotesListRegion.DateSection,NotesListRegion.NoteSelectionCard,NotesListRegion.Completion,NotesListRegion.Edit,NotesListRegion.Delete,NotesListRegion.NoteSelectionCard,NotesListRegion.Completion,NotesListRegion.Edit,NotesListRegion.Delete,NotesListRegion.DateSection,NotesListRegion.NoteSelectionCard,NotesListRegion.Completion,NotesListRegion.Edit,NotesListRegion.Delete,StatusText'
    Assert-Equal $expectedNotesFocusedTargets ([string]::Join(',', @($notesTabPath.ForwardFocusedTargets))) '便签动态分组、日期、完成框、编辑和删除均被真实遍历'
    $expectedNotesFocusedTargetsBackward = @($notesTabPath.ForwardFocusedTargets)
    [array]::Reverse($expectedNotesFocusedTargetsBackward)
    Assert-Equal ($expectedNotesFocusedTargetsBackward -join ',') ([string]::Join(',', @($notesTabPath.BackwardFocusedTargets))) '便签每个实际焦点目标反向严格对称'
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardBehavior.CommandResults.Minimize) '最小化按钮和 Ctrl+M 只收起管理窗口，悬浮窗保持可见（#213）'
    Assert-Equal 'CountdownsWorkspace,Filter,Minimize,NoteSearch,NotesWorkspace,SaveCountdown,SaveNote,SavePreferences,TagManager' ((@($applicationValidation.MainKeyboardBehavior.CommandResults.PSObject.Properties.Name) | Sort-Object) -join ',') '主窗口真实 KeyEvent 精确覆盖九个命令（#224 新增便签保存）'
    Assert-Equal 0 @($applicationValidation.MainKeyboardBehavior.CommandResults.PSObject.Properties | Where-Object { -not [bool] $_.Value }).Count '主窗口九个快捷键均产生真实预期结果'
    Assert-Equal 'CountdownsWorkspace,Filter,Minimize,NoteSearch,NotesWorkspace,SaveCountdown,SaveNote,SavePreferences,TagManager' ((@($applicationValidation.MainKeyboardBehavior.CommandDiagnostics.PSObject.Properties.Name) | Sort-Object) -join ',') '主窗口九个快捷键均报告真实 handled 与效果诊断'
    Assert-Equal 0 @($applicationValidation.MainKeyboardBehavior.CommandDiagnostics.PSObject.Properties | Where-Object { -not [bool] $_.Value.Handled -or -not [bool] $_.Value.EffectObserved }).Count '主窗口九个快捷键均由真实 KeyEvent handled 且观察到效果'
    Assert-Equal '倒计时已保存。' ([string] $applicationValidation.MainKeyboardBehavior.CommandDiagnostics.SaveCountdown.StatusText) 'Ctrl+S 报告真实倒计时持久化成功状态'
    Assert-Equal '设置已保存' ([string] $applicationValidation.MainKeyboardBehavior.CommandDiagnostics.SavePreferences.StatusText) 'Ctrl+Shift+S 报告真实偏好持久化成功状态'
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardBehavior.TextInputPreserved) '主窗口输入焦点不会被快捷键入口劫持'
    Assert-Equal 0 @($applicationValidation.MainKeyboardBehavior.InputGuards.PSObject.Properties | Where-Object { -not [bool] $_.Value }).Count 'TextBox、DatePicker 与 ComboBox 允许已支持Ctrl组合，保留原生输入（#224）'
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardBehavior.PopupGuarded) '主窗口弹层打开时不响应窗口快捷键'
    Assert-Equal $true ([bool] $applicationValidation.MainKeyboardBehavior.ModalOwnerGuarded) '主窗口作为禁用模态 owner 时不响应窗口快捷键'
    Assert-Equal 0 @($applicationValidation.MainShortcutGates.FailedChecks).Count '主窗口快捷键 mapping/event evaluator 全部通过'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.CountdownWorkspaceSelectionIsAccessible) '倒计时页签选中及可访问名称表达工作区，状态栏不重复显示当前工作区（#222）'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.NotesWorkspaceSelectionIsAccessible) '便签页签选中及可访问名称表达工作区，状态栏不重复显示当前工作区（#222）'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.FilterResultAnnounced) '筛选生效后通过可见 polite 文本播报结果数量'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.CountdownFirstUseEmptyAnnounced) '倒计时首次空态通过可见 polite 文本播报原因'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.NotesFirstUseEmptyAnnounced) '便签首次空态通过可见 polite 文本播报原因'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.CountdownFilterEmptyAnnounced) '倒计时筛选无结果通过不同可见 polite 文本播报原因'
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncements.NotesFilterEmptyAnnounced) '便签筛选无结果通过不同可见 polite 文本播报原因'
    $structuralAnnouncementGateNames = @(
        'WorkspaceSelectionWithoutRedundantStatus',
        'FilterResultAnnouncement',
        'EmptyStateAnnouncements'
    )
    foreach ($gateName in $structuralAnnouncementGateNames) {
        Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncementGates.$gateName) "结构变化通知具体 evaluator 门通过：$gateName"
    }
    Assert-Equal $true ([bool] $applicationValidation.MainStructuralAnnouncementGates.AllPassed) '结构变化通知三门 evaluator 汇总通过'
    Assert-Equal 0 @($applicationValidation.MainStructuralAnnouncementGates.FailedChecks).Count '结构变化通知三门 evaluator 没有失败项'
    $structuralAnnouncementFailedChecksFixture = [pscustomobject]@{
        WorkspaceSelectionWithoutRedundantStatus = $true
        FilterResultAnnouncement = $true
        EmptyStateAnnouncements = $true
        AllPassed = $true
        FailedChecks = @('WorkspaceSelectionWithoutRedundantStatus')
    }
    $structuralAnnouncementFailedChecksFixturePassed =
        @($structuralAnnouncementGateNames | Where-Object {
                -not [bool] $structuralAnnouncementFailedChecksFixture.$_
            }).Count -eq 0 -and
        [bool] $structuralAnnouncementFailedChecksFixture.AllPassed -and
        @($structuralAnnouncementFailedChecksFixture.FailedChecks).Count -eq 0
    Assert-Equal $false $structuralAnnouncementFailedChecksFixturePassed '结构变化通知 evaluator 拒绝合成的非空 FailedChecks'
    $secondaryTypographyWindows = @($applicationValidation.SecondaryWindowTypography.Windows)
    Assert-Equal 5 $secondaryTypographyWindows.Count '五个次级窗口都有真实字号测量'
    Assert-Equal 'ConfirmationDialog,InstanceActivationFailure,ReminderCenter,ReminderRulesEditor,SettingsRecovery' ((@($secondaryTypographyWindows.Window) | Sort-Object) -join ',') '次级窗口字号报告精确覆盖五种窗口'
    foreach ($measurement in $secondaryTypographyWindows) {
        Assert-Equal 26 ([double] $measurement.TitleFontSize) "次级窗口 $($measurement.Window) 标题真实渲染 26 DIP"
        Assert-Equal 16 ([double] $measurement.BodyFontSize) "次级窗口 $($measurement.Window) 正文真实渲染 16 DIP"
        Assert-Equal 16 ([double] $measurement.ContentRootFontSize) "次级窗口 $($measurement.Window) 内容根真实渲染 16 DIP"
        Assert-Equal $true ([bool] $measurement.ContentRootDeclaresFontSize) "次级窗口 $($measurement.Window) 内容根本地声明字号"
        if ($measurement.Window -eq 'ReminderCenter') {
            Assert-Equal 20 ([double] $measurement.SectionFontSize) "次级窗口 $($measurement.Window) 段落标题真实渲染 20 DIP"
            Assert-Equal 13 ([double] $measurement.MinorFontSize) "次级窗口 $($measurement.Window) 次要文字真实渲染 13 DIP"
        }
        elseif ($measurement.Window -eq 'ReminderRulesEditor') {
            Assert-Equal $null $measurement.SectionFontSize "$($measurement.Window) 移除旧时分冒号后不虚构段落标题字号角色（#329）"
            Assert-Equal 13 ([double] $measurement.MinorFontSize) "次级窗口 $($measurement.Window) 次要文字真实渲染 13 DIP"
        }
        else {
            Assert-Equal $null $measurement.SectionFontSize "$($measurement.Window) 不虚构段落标题字号角色"
            Assert-Equal $null $measurement.MinorFontSize "$($measurement.Window) 不虚构次要文字字号角色"
        }
    }
    Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowTypography.RenderedScaleMatches) '五个次级窗口真实渲染字号符合共享刻度'
    Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowTypography.ContentRootsDeclareFontSize) '五个次级窗口内容根显式声明字号资源'
    Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowTypography.FloatingTypographyUnchanged) '悬浮便签正文和提醒摘要保持 13 DIP 阶梯'
    Assert-Equal 13 ([double] $applicationValidation.SecondaryWindowTypography.FloatingBodyFontSize) '悬浮便签正文真实渲染仍为 13 DIP'
    Assert-Equal 13 ([double] $applicationValidation.SecondaryWindowTypography.FloatingReminderFontSize) '悬浮提醒摘要真实渲染收敛为 13 DIP'
    $secondaryTypographyGateNames = @(
        'RenderedScaleMatches',
        'ContentRootsDeclareFontSize',
        'FloatingTypographyUnchanged'
    )
    foreach ($gateName in $secondaryTypographyGateNames) {
        Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowTypography.Gates.$gateName) "次级窗口字号具体 evaluator 门通过：$gateName"
    }
    Assert-Equal $true ([bool] $applicationValidation.SecondaryWindowTypography.Gates.AllPassed) '次级窗口字号 evaluator 三门汇总通过'
    Assert-Equal 0 @($applicationValidation.SecondaryWindowTypography.Gates.FailedChecks).Count '次级窗口字号 evaluator 没有失败项'
    $secondaryTypographyFailedChecksFixture = [pscustomobject]@{
        RenderedScaleMatches = $true
        ContentRootsDeclareFontSize = $true
        FloatingTypographyUnchanged = $true
        AllPassed = $true
        FailedChecks = @('RenderedScaleMatches')
    }
    $secondaryTypographyFailedChecksFixturePassed =
        @($secondaryTypographyGateNames | Where-Object {
                -not [bool] $secondaryTypographyFailedChecksFixture.$_
            }).Count -eq 0 -and
        [bool] $secondaryTypographyFailedChecksFixture.AllPassed -and
        @($secondaryTypographyFailedChecksFixture.FailedChecks).Count -eq 0
    Assert-Equal $false $secondaryTypographyFailedChecksFixturePassed '次级窗口字号 evaluator 拒绝合成的非空 FailedChecks'
    $confirmationMeasurements = @($applicationValidation.ConfirmationDialog.Measurements)
    Assert-Equal 2 $confirmationMeasurements.Count '删除确认精确覆盖便签/倒计时日间两状态'
    Assert-Equal 'Countdown-Day,Note-Day' ((@($confirmationMeasurements.StateId) | Sort-Object) -join ',') '删除确认矩阵状态 ID 精确'
    foreach ($measurement in $confirmationMeasurements) {
        $expectedSubjectLength = if ($measurement.ContentKind -eq 'Note') { 140 } elseif ($measurement.ContentKind -eq 'Countdown') { 30 } else { -1 }
        Assert-Equal $expectedSubjectLength ([int] $measurement.SubjectLength) "删除确认 $($measurement.StateId) 使用领域输入上限"
        Assert-Equal ($expectedSubjectLength + 8) ([int] $measurement.MessageLength) "删除确认 $($measurement.StateId) 使用完整生产提示格式"
        Assert-Equal $true ([bool] $measurement.ProductionMessageExact) "删除确认 $($measurement.StateId) 提示逐字匹配生产格式"
        Assert-Equal $true ([bool] $measurement.ButtonsVisible) "删除确认 $($measurement.StateId) 两按钮完整可见"
        Assert-Equal $true ([bool] $measurement.BodyReachable) "删除确认 $($measurement.StateId) 正文由真实滚动区承载"
        Assert-Equal $true ([bool] $measurement.BodyEndReached) "删除确认 $($measurement.StateId) 实际滚动到正文末尾"
        Assert-Equal $true ([bool] $measurement.OwnerMatches) "删除确认 $($measurement.StateId) 使用真实主窗口 owner"
        Assert-Equal 'CenterOwner' ([string] $measurement.StartupLocation) "删除确认 $($measurement.StateId) 保持 CenterOwner"
        Assert-Equal $true ([bool] $measurement.CenteredOnOwner) "删除确认 $($measurement.StateId) 实测中心与 owner 对齐"
        Assert-Equal $true ([bool] $measurement.EnterDidNotConfirm) "删除确认 $($measurement.StateId) 真实 Enter 不确认删除"
        Assert-Equal $true ([bool] $measurement.EscapeDidNotConfirm) "删除确认 $($measurement.StateId) 真实 Esc 不确认删除"
        Assert-Equal $true ([bool] $measurement.CancelDidNotConfirm) "删除确认 $($measurement.StateId) 取消不确认删除"
    }
    $confirmationDialogGateNames = @(
        'ButtonsVisible',
        'BodyReachable',
        'CancelIsSafeDefault',
        'ProductionMatrixComplete',
        'BodyEndReachable',
        'CenteredOnOwner',
        'EnterIsSafe',
        'CancelAndEscapeAreSafe'
    )
    foreach ($gateName in $confirmationDialogGateNames) {
        Assert-Equal $true ([bool] $applicationValidation.ConfirmationDialog.Gates.$gateName) "删除确认具体 evaluator 门通过：$gateName"
    }
    Assert-Equal $true ([bool] $applicationValidation.ConfirmationDialog.Gates.AllPassed) '删除确认 evaluator 八门汇总通过'
    Assert-Equal 0 @($applicationValidation.ConfirmationDialog.Gates.FailedChecks).Count '删除确认 evaluator 没有失败项'
    $confirmationDialogFailedChecksFixture = [pscustomobject]@{
        ButtonsVisible = $true
        BodyReachable = $true
        CancelIsSafeDefault = $true
        ProductionMatrixComplete = $true
        BodyEndReachable = $true
        CenteredOnOwner = $true
        EnterIsSafe = $true
        CancelAndEscapeAreSafe = $true
        AllPassed = $true
        FailedChecks = @('ButtonsVisible')
    }
    $confirmationDialogFailedChecksFixturePassed =
        @($confirmationDialogGateNames | Where-Object {
                -not [bool] $confirmationDialogFailedChecksFixture.$_
            }).Count -eq 0 -and
        [bool] $confirmationDialogFailedChecksFixture.AllPassed -and
        @($confirmationDialogFailedChecksFixture.FailedChecks).Count -eq 0
    Assert-Equal $false $confirmationDialogFailedChecksFixturePassed '删除确认 evaluator 拒绝合成的非空 FailedChecks'
    # #140 主窗口倒计时提醒与编辑回归：补齐 C# 验证面已计算但断言面缺失的倒计时规则/目标重算事务字段；
    # 0–8 条规则边界、删除确认与编辑回填无运行态字段（665 冻结，#154 后），按 #137 先例落源码契约。
    # 三态映射（不提醒清空、按时间到点 absoluteOnce、自定义打开编辑器、取消回落与反显）由
    # CountdownReminderModeMappingWorks 断言（#139 增补）覆盖，本块不重复。
    $mainWindowCountdownBehaviorSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\MainWindow.xaml.cs') -Raw -Encoding UTF8
    $beginEditCountdownBody = [regex]::Match(
        $mainWindowCountdownBehaviorSource,
        'private void BeginEditCountdown\(CountdownRecord record\).*?\r?\n    private ',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($beginEditCountdownBody.Length -gt 0) '倒计时编辑回填 BeginEditCountdown 方法体可定位（#140 编辑回填源码契约）'
    Assert-Equal $true (
        $beginEditCountdownBody -match 'CountdownName\.Text = record\.Name' -and
        $beginEditCountdownBody -match 'CountdownDate\.SelectedDate = beijing\.Date' -and
        $beginEditCountdownBody -match 'TimeInputBehavior\.SetValue\(CountdownTime, new TimeSpan\(beijing\.Hour, beijing\.Minute, beijing\.Second\)\)' -and
        $beginEditCountdownBody -match 'CountdownTags\.SetSelection\(record\.TagIds\)' -and
        $beginEditCountdownBody -match '_countdownReminderRules = Array\.AsReadOnly\(record\.ReminderRules\.ToArray\(\)\)' -and
        $beginEditCountdownBody -match 'SyncCountdownReminderModeFromRules\(\)') '倒计时编辑回填按记录原值还原名称、日期、截止时刻、标签与提醒规则并同步三态，极长标题/标签原样回填不截断（#140/#328 编辑回填源码契约）'
    $onDeleteCountdownBody = [regex]::Match(
        $mainWindowCountdownBehaviorSource,
        'private void OnDeleteCountdown\(object sender, RoutedEventArgs eventArgs\).*?\r?\n    private ',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($onDeleteCountdownBody.Length -gt 0) '倒计时删除 OnDeleteCountdown 方法体可定位（#140 删除确认源码契约）'
    Assert-Equal $true (
        $onDeleteCountdownBody -match 'new ConfirmationDialog\(\s*this,\s*"删除倒计时"' -and
        $onDeleteCountdownBody -match 'ShowDialog\(\) != true' -and
        $onDeleteCountdownBody -match 'new DeleteCountdownChange\(id\)') '倒计时删除先经确认弹层（取消即返回不删）再提交 DeleteCountdownChange（#140 删除确认源码契约）'
    Assert-Equal $true (
        $onDeleteCountdownBody -match 'ShowDialog\(\) != true[\s\S]*ApplyWithUndo\(new DeleteCountdownChange\(id\), WorkspaceUndoSurface\.Main\)') '倒计时删除确认后才带撤销提交，记录与规则提醒状态由工作区在提交时捕获并经状态条呈现（#155/#214 源码契约）'
    $onDeleteNoteBody = [regex]::Match(
        $mainWindowCountdownBehaviorSource,
        'private void OnDeleteNote\(object sender, RoutedEventArgs eventArgs\).*?\r?\n    // #155',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true ($onDeleteNoteBody.Length -gt 0) '便签删除 OnDeleteNote 方法体可定位（#155 源码契约）'
    Assert-Equal $true (
        $onDeleteNoteBody -match 'new ConfirmationDialog\(\s*this,\s*"删除便签"' -and
        $onDeleteNoteBody -match 'ShowDialog\(\) != true[\s\S]*ApplyWithUndo\(new DeleteNoteChange\(id\), WorkspaceUndoSurface\.Main\)') '便签删除先经确认弹层（取消即返回不删），确认后才带撤销提交 DeleteNoteChange 并经状态条提供撤销（#155/#214 源码契约）'
    $mainUndoChangedBody = [regex]::Match(
        $mainWindowCountdownBehaviorSource,
        'private void OnMainUndoChanged\(object\? sender, WorkspaceUndoChangedEventArgs change\).*?\r?\n    private void CommitMainUndo',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $mainUndoChangedBody.Length -gt 0 -and
        $mainUndoChangedBody -match 'WorkspaceUndoSurface\.Main' -and
        $mainUndoChangedBody -match 'MainStatusUndoButton\.Visibility = Visibility\.Visible' -and
        $mainUndoChangedBody -match 'MainStatusUndoButton\.Visibility = Visibility\.Collapsed') '主窗只呈现自己发起的撤销载荷，槽换走或收起时收起状态条入口（#155/#214 源码契约）'
    Assert-Equal $true (
        $mainWindowCountdownBehaviorSource -match 'Key\.Z' -and
        $mainWindowCountdownBehaviorSource -match 'SetUndoHovered\(WorkspaceUndoSurface\.Main, true\)' -and
        $mainWindowCountdownBehaviorSource -match 'SetUndoFocused\(WorkspaceUndoSurface\.Main, true\)') '管理窗口撤销期间 Ctrl+Z 生效，焦点或悬停暂停计时（#214 源码契约）'
    $floatingWindowCodeSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml.cs') -Raw -Encoding UTF8
    $deleteUndoOfferSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\DeleteUndoOffer.cs') -Raw -Encoding UTF8
    $desktopWorkspaceUndoSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown.Core\DesktopWorkspace.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $deleteUndoOfferSource -match '删除后 10 秒内可撤销' -and
        $desktopWorkspaceUndoSource -match 'UndoWindow \{ get; \} = TimeSpan\.FromSeconds\(10\)') '删除确认写明 10 秒可撤销，撤销窗口为 10 秒（#214 源码契约）'
    Assert-Equal $true (
        $floatingWindowCodeSource -match 'Key\.Z' -and
        $floatingWindowCodeSource -match 'WorkspaceUndoSurface\.Floating' -and
        $floatingWindowCodeSource -match 'SetUndoHovered\(WorkspaceUndoSurface\.Floating, true\)' -and
        $floatingWindowCodeSource -match 'SetUndoFocused\(WorkspaceUndoSurface\.Floating, true\)' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingDeleteUndoLine"[\s\S]{0,240}Visibility="Collapsed"' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingDeleteUndoButton"') '悬浮窗底部撤销行常态收起，Ctrl+Z 与悬停/焦点暂停接到同一撤销槽（#214 源码契约）'
    $describeUnsavedExitWorkBody = [regex]::Match(
        $mainWindowCountdownBehaviorSource,
        'internal string\? DescribeUnsavedExitWork\(\).*?\r?\n    private void OnNoteCompletionChanged',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $describeUnsavedExitWorkBody -match 'HasUnsavedSettingsEdits' -and
        $describeUnsavedExitWorkBody -match '_editingCountdownId is not null' -and
        $describeUnsavedExitWorkBody -match '_editingNoteId is not null \|\| _noteDateDirty \|\| !string\.IsNullOrEmpty\(NoteText\.Text\)') '退出脏描述覆盖显示设置、倒计时编辑器与便签编辑器（#155 源码契约）'
    $reminderRuleEditingSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown.Core\ReminderEditing.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $reminderRuleEditingSource -match 'else if \(existingRules\.Count >= 8\)' -and
        $reminderRuleEditingSource -match '每条记录最多只能包含 8 条提醒规则。') '共享提醒规则编辑器在已有 8 条时拒绝新增第 9 条并归位 Collection 错误（#140 规则 0–8 边界源码契约）'
    $settingsContractSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown.Core\SettingsContract.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $settingsContractSource -match 'rules\.Count > 8' -and
        $settingsContractSource -match '最多只能包含 8 条提醒规则。') '设置契约在持久化边界拒绝超过 8 条提醒规则（#140 规则 0–8 边界源码契约）'
    $reminderRulesEditorWindowSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\ReminderRulesEditorWindow.cs') -Raw -Encoding UTF8
    $reminderRulesEditorViewModelSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\ReminderRulesEditorViewModel.cs') -Raw -Encoding UTF8
    Assert-Equal $true (
        $reminderRulesEditorViewModelSource -match 'public string CountText => .*8 条' -and
        $reminderRulesEditorViewModelSource -match '"当前不提醒"' -and
        $reminderRulesEditorWindowSource -match 'DataContext = _viewModel' -and
        $reminderRulesEditorWindowSource -match 'ReminderRulesEditorViewModel.CountText' -and
        $reminderRulesEditorWindowSource -notmatch '_countText\.Text\s*=') '规则编辑器由 ViewModel 绑定呈现 N / 8 条和“当前不提醒”空态，窗口不直接改写计数文字（#140/#204 规则 0–8 边界源码契约）'
    # #143 悬浮窗小尺寸可访问性回归：520×390 内快速操作命中区 ≥36px、相邻命令间距 ≥8px。
    # validate-only JSON 形状冻结（665 顶层键，#154 后），几何契约沿用 #140 源码契约模式钉在 canonical 面；
    # 运行态遮挡/隔离字段沿用 #145「已计算未断言补齐」模式。
    $floatingWindowXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.xaml') -Raw -Encoding UTF8
    $floatingNotesSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\FloatingWindow.Notes.cs') -Raw -Encoding UTF8
    $appThemeXamlSource = Get-Content -LiteralPath (
        Join-Path $PSScriptRoot 'src\MinminCountdown\App.xaml') -Raw -Encoding UTF8
    Assert-Equal $true (
        $floatingWindowXamlSource -match 'x:Name="FloatingCountdownsButton"[^>]*Height="36"' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingNotesButton"[^>]*Height="36"') '悬浮窗倒计时/便签页签命中高度 36px（#143 命中区源码契约）'
    Assert-Equal $true (
        $floatingWindowXamlSource -match 'x:Name="MinimizeToTrayButton"[^>]*Width="36"' -and
        $floatingWindowXamlSource -match 'x:Name="OpenManagerButton"[^>]*Width="36"' -and
        $floatingWindowXamlSource -match 'x:Name="CloseFloatingButton"[^>]*Width="36"') '悬浮窗托盘/管理/退出图标按钮命中宽度 36px（#143 命中区源码契约）'
    $floatingHeaderIconButtonStyle = [regex]::Match(
        $appThemeXamlSource,
        '<Style x:Key="FloatingHeaderIconButton".*?</Style>',
        [System.Text.RegularExpressions.RegexOptions]::Singleline).Value
    Assert-Equal $true (
        $floatingHeaderIconButtonStyle -match 'Property="MinWidth" Value="36"' -and
        $floatingHeaderIconButtonStyle -match 'Property="Width" Value="36"' -and
        $floatingHeaderIconButtonStyle -match 'Property="Height" Value="36"') '悬浮窗头部图标按钮样式钉 36×36 命中区（#143 命中区源码契约）'
    Assert-Equal $true (
        $floatingWindowXamlSource -match 'x:Name="FloatingNoteSearch"\s+MaxLength="140"\s+MinHeight="36"') '悬浮便签搜索输入行 36px 高（#143 命中区源码契约）'
    Assert-Equal $true (
        $floatingWindowXamlSource -match 'x:Name="FloatingNoteSearchHintTerm"[^>]*MinHeight="36"[^>]*Height="36"' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingNoteSearchHintClear"[^>]*Width="36"[^>]*MinWidth="36"[^>]*MinHeight="36"[^>]*Height="36"') '悬浮搜索提示行词钮与清除钮 36px 命中（#143 命中区源码契约）'
    Assert-Equal $true (
        $floatingWindowXamlSource -match 'x:Name="FloatingAddNoteToggle"[^>]*MinHeight="38"' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingSearchNotes"[^>]*Width="38"[^>]*MinWidth="38"[^>]*MinHeight="38"' -and
        $floatingWindowXamlSource -match 'x:Name="FloatingOpenSettings"[^>]*MinHeight="38"') '悬浮底部命令三按钮保持 38px 命中高度（#143 命中区源码契约）'
    # #311：上述四枚悬浮相邻命令按钮横向 8px 间距已改绑 SpacingUnit token，默认值（8）与 token 联动由
    # 独立窗口验证事实 SpacingTokensWiredAcrossWindows 在真实悬浮窗上运行态守住，不再用旧字面量正则。
    Assert-Equal $true (
        $floatingNotesSource -match 'CalendarIndexCheckboxSlotWidth = 36' -and
        $floatingNotesSource -match 'new GridLength\(CalendarIndexCheckboxSlotWidth\)') '悬浮便签复选框槽位 36px（#143 命中区源码契约）'
    Assert-Equal $true (
        $floatingNotesSource -match 'CalendarIndexOverflowMenuWidth = 36' -and
        $floatingNotesSource -match 'Width = CalendarIndexOverflowMenuWidth' -and
        $floatingNotesSource -match 'Height = CalendarIndexOverflowMenuWidth') '悬浮便签…菜单触发器 36×36 命中（#143 命中区源码契约）'
    Assert-Equal 0 @($applicationValidation.FloatingQuickAddDayResourceDiagnostics).Count '悬浮窗快速新增日间资源诊断清单为空（#143 已计算未断言补齐）'
    Assert-Equal $canonicalHash (Get-FileHash -LiteralPath $roundTripPath -Algorithm SHA256).Hash 'validate-only 保持设置不变'
    Write-TestSegmentTiming -Name 'ApplicationValidationAssertions'

    # #264：迁入 Ui FatalDiagnosticExercise；这是预期失败的诊断演练，不产出整份验证报告。
    $fatalDiagnosticPath = Join-Path $testRoot 'fatal-diagnostic-application.jsonl'
    $fatalDiagnosticResult = Invoke-CapturedNativeProcess `
        -FilePath $windowVerificationRunner `
        -WorkingDirectory $PSScriptRoot `
        -ArgumentList @(
            '--validate-only',
            '--exercise-fatal-diagnostic',
            '--settings-file',
            $themeExercisePath,
            '--diagnostic-log-path',
            $fatalDiagnosticPath
        )
    Assert-Equal $true ($fatalDiagnosticResult.ExitCode -ne 0) '致命诊断演练必须非零退出'
    Assert-Equal $true (Test-Path -LiteralPath $fatalDiagnosticPath -PathType Leaf) '致命诊断演练写出日志'
    $fatalDiagnosticEntries = @(
        Get-Content -LiteralPath $fatalDiagnosticPath -Encoding UTF8 |
            ForEach-Object { $_ | ConvertFrom-Json }
    )
    Assert-Equal 1 @($fatalDiagnosticEntries | Where-Object event -eq 'ProcessStarted').Count '致命诊断演练记录唯一进程启动'
    $fatalDiagnosticEntry = $fatalDiagnosticEntries |
        Where-Object event -eq 'FatalUnhandledException' |
        Select-Object -Last 1
    Assert-Equal $true ($null -ne $fatalDiagnosticEntry -and $fatalDiagnosticEntry.exceptionType -eq 'System.InvalidOperationException') '致命诊断演练记录指定未处理异常'
    Write-TestSegmentTiming -Name 'FatalDiagnosticExercise'

    # 轻量 Mutex 与 HostOptions 探针移至阶段 2 护航窗（不挤占阶段 1 ApplicationValidation 尾段），
    # 断言与契约 100% 不变。
    $mutexHolderArguments = @(
        'hold-mutex',
        '--settings-path',
        ('"{0}"' -f $mutexSettingsPath),
        '--ready-file',
        ('"{0}"' -f $mutexReadyPath),
        '--milliseconds',
        '5000',
        '--json'
    )
    $mutexHolderProcess = Start-Process -FilePath $verificationRunner -ArgumentList $mutexHolderArguments -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $mutexHolderOutputPath -RedirectStandardError $mutexHolderErrorPath
    $mutexReadyDeadline = [DateTimeOffset]::UtcNow.AddSeconds(5)
    while (-not (Test-Path -LiteralPath $mutexReadyPath -PathType Leaf) -and
        -not $mutexHolderProcess.HasExited -and
        [DateTimeOffset]::UtcNow -lt $mutexReadyDeadline) {
        Start-Sleep -Milliseconds 50
    }
    if (-not (Test-Path -LiteralPath $mutexReadyPath -PathType Leaf)) {
        $holderError = if (Test-Path -LiteralPath $mutexHolderErrorPath) {
            Get-Content -LiteralPath $mutexHolderErrorPath -Raw
        }
        else {
            ''
        }
        throw "C# mutex holder 未进入持锁状态：$holderError"
    }

    $blockedCSharpProbe = Invoke-NativeCommandResult -FilePath $verificationRunner -ArgumentList @(
        'mutex-probe',
        '--settings-path',
        $mutexSettingsPath,
        '--timeout-seconds',
        '1',
        '--json'
    )
    Assert-Equal 1 $blockedCSharpProbe.ExitCode 'C# 持锁时第二个 C# probe 超时退出码'
    $blockedCSharpProbeJson = $blockedCSharpProbe.Output | ConvertFrom-Json
    Assert-Equal $false ([bool] $blockedCSharpProbeJson.acquired) 'C# 持锁时第二个 C# 进程不得获取 mutex'
    if (-not $mutexHolderProcess.WaitForExit(15000)) {
        throw 'C# mutex holder 未在预期时间内释放。'
    }
    Assert-Equal 0 $mutexHolderProcess.ExitCode 'C# mutex holder 退出码'
    $mutexHolderProcess = $null

    $releasedCSharpProbe = Invoke-CheckedNativeCommand -FilePath $verificationRunner -Operation '验证 C# 释放后另一个 C# 进程获取 mutex' -ArgumentList @(
        'mutex-probe',
        '--settings-path',
        $mutexSettingsPath,
        '--timeout-seconds',
        '1',
        '--json'
    ) | ConvertFrom-Json
    Assert-Equal $true ([bool] $releasedCSharpProbe.acquired) 'C# 释放后另一个 C# 进程可获取 mutex'
    Write-TestSegmentTiming -Name 'CSharpMutexContract'

    # ExitAfterReadyForTest 自退间隔参数契约（#122）：轻量无窗校验紧随 Mutex 之后执行。
    $hostOptionsProbeAssembly = Join-Path $PSScriptRoot 'src\MinminCountdown\bin\Release\net10.0-windows\MinminCountdown.dll'
    if (-not (Test-Path -LiteralPath $hostOptionsProbeAssembly -PathType Leaf)) {
        throw "未找到源码构建应用：$hostOptionsProbeAssembly。请先构建 MinminCountdown.csproj。"
    }
    $hostOptionsProbeSource = @'
param([Parameter(Mandatory)] [string] $AssemblyPath)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$assembly = [System.Reflection.Assembly]::LoadFrom($AssemblyPath)
$hostOptionsType = $assembly.GetType('MinminCountdown.HostOptions', $true)
$parseMethod = $hostOptionsType.GetMethod(
    'Parse',
    [System.Reflection.BindingFlags] 'Public,Static',
    $null,
    @([System.Collections.Generic.IReadOnlyList[string]]),
    $null)
if ($null -eq $parseMethod) { throw '未找到 HostOptions.Parse(IReadOnlyList<string>)。' }
function Invoke-Parse([string[]] $Arguments) {
    $argumentList = [System.Collections.Generic.List[string]]::new()
    foreach ($argument in $Arguments) { [void] $argumentList.Add($argument) }
    # ,(逗号) 防止 PowerShell 把 List 展开成多个 Invoke 参数。
    return $parseMethod.Invoke($null, (, $argumentList))
}
function Get-OptionSeconds([string[]] $Arguments) {
    $options = Invoke-Parse $Arguments
    [pscustomobject]@{
        ExitAfterReadyForTest = [bool] $hostOptionsType.GetProperty('ExitAfterReadyForTest').GetValue($options)
        Seconds = [int] $hostOptionsType.GetProperty('ExitAfterReadyForTestSeconds').GetValue($options)
    }
}
function Get-RejectionMessage([string[]] $Arguments) {
    try {
        [void] (Invoke-Parse $Arguments)
    }
    catch {
        # PowerShell 把反射调用的 TargetInvocationException 包装成 MethodInvocationException，
        # 消息体里保留原始 ArgumentException 文本，直接取 Exception.Message 做包含断言。
        return [string] $_.Exception.Message
    }
    throw 'HostOptions.Parse 未按预期拒绝参数。'
}
[pscustomobject]@{
    Default = Get-OptionSeconds @()
    ExplicitShort = Get-OptionSeconds @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '3')
    WithoutSwitchMessage = Get-RejectionMessage @('--exit-after-ready-seconds', '3')
    ZeroMessage = Get-RejectionMessage @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '0')
    NegativeMessage = Get-RejectionMessage @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '-1')
    NonNumericMessage = Get-RejectionMessage @('--exit-after-ready-for-test', '--exit-after-ready-seconds', 'abc')
    OverflowMessage = Get-RejectionMessage @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '601')
    MissingValueMessage = Get-RejectionMessage @('--exit-after-ready-for-test', '--exit-after-ready-seconds')
} | ConvertTo-Json -Compress
'@
    $hostOptionsProbePath = Join-Path $testRoot 'host-options-parse-probe.ps1'
    [System.IO.File]::WriteAllText($hostOptionsProbePath, $hostOptionsProbeSource, $utf8NoBom)
    $hostOptionsProbe = Invoke-CapturedNativeProcess -FilePath $pwsh -WorkingDirectory $testRoot -ArgumentList @(
        '-NoLogo',
        '-NoProfile',
        '-NonInteractive',
        '-File',
        $hostOptionsProbePath,
        '-AssemblyPath',
        $hostOptionsProbeAssembly
    )
    if ($hostOptionsProbe.ExitCode -ne 0) {
        throw "宿主选项解析探针失败，退出码：$($hostOptionsProbe.ExitCode)。$([Environment]::NewLine)$($hostOptionsProbe.Stderr)"
    }
    $hostOptionsContract = $hostOptionsProbe.Stdout | ConvertFrom-Json
    Assert-Equal $false $hostOptionsContract.Default.ExitAfterReadyForTest '默认解析不开启测试自退'
    Assert-Equal 30 $hostOptionsContract.Default.Seconds '自退间隔未传参时默认 30 秒（行为与现状一致）'
    Assert-Equal $true $hostOptionsContract.ExplicitShort.ExitAfterReadyForTest '显式开关开启测试自退'
    Assert-Equal 3 $hostOptionsContract.ExplicitShort.Seconds '自退间隔接受显式秒数'
    Assert-Equal $true $hostOptionsContract.WithoutSwitchMessage.Contains(
        '--exit-after-ready-seconds 只能与 --exit-after-ready-for-test 一起使用',
        [System.StringComparison]::Ordinal) '自退间隔拒绝脱离自退开关'
    foreach ($hostOptionsRejection in @(
            @{ Name = 'Zero'; Message = $hostOptionsContract.ZeroMessage },
            @{ Name = 'Negative'; Message = $hostOptionsContract.NegativeMessage },
            @{ Name = 'NonNumeric'; Message = $hostOptionsContract.NonNumericMessage },
            @{ Name = 'Overflow'; Message = $hostOptionsContract.OverflowMessage }
        )) {
        Assert-Equal $true $hostOptionsRejection.Message.Contains(
            '必须是 1..600 之间的整数',
            [System.StringComparison]::Ordinal) "自退间隔拒绝非法值：$($hostOptionsRejection.Name)"
    }
    Assert-Equal $true $hostOptionsContract.MissingValueMessage.Contains(
        '缺少秒数值',
        [System.StringComparison]::Ordinal) '自退间隔拒绝缺少秒数值'
    [Console]::Error.WriteLine('HOST_OPTIONS_PARSE_CONTRACT_SECONDS_ASSERTED=10')
    Write-TestSegmentTiming -Name 'HostOptionsParseProbe'

    . $runNightAndPersistenceFixtures

    # 护航波 A 结束（Shard 3 头部 #409 已过关且 NightMigration/PersistenceFailure 已退出）：
    # 放行 Shard 2，在 InteractiveLaunch（6s 纯等待）+ ExternalClose 低负载窗内无竞争完成 MonthlySalary/#387/FloatingDusk 到站。
    $allowPhase2BWindowShards = $true
    Pump-CSharpBackgroundWpfPool

    New-Item -ItemType Directory -Path $interactiveApplicationDirectory | Out-Null
    Copy-CountdownApplicationPayload -SourceHost $application -DestinationHost $interactiveApplicationPath
    $retiredStartupOptionProcess = Start-Process -FilePath $interactiveApplicationPath -ArgumentList @('--require-startup-request') `
        -PassThru -Wait -WindowStyle Hidden `
        -RedirectStandardOutput $retiredStartupOptionOutputPath `
        -RedirectStandardError $retiredStartupOptionErrorPath
    try {
        Assert-Equal 1 $retiredStartupOptionProcess.ExitCode '已退役启动请求开关按未知参数失败'
        $retiredStartupOptionError = Get-Content -LiteralPath $retiredStartupOptionErrorPath -Raw -Encoding UTF8
        Assert-Equal $true $retiredStartupOptionError.Contains(
            '不支持的启动参数：--require-startup-request',
            [System.StringComparison]::Ordinal) '已退役启动请求开关不再被 HostOptions 接受'
    }
    finally {
        $retiredStartupOptionProcess.Dispose()
    }
    $interactiveLegacySettings = $fixture | ConvertFrom-Json
    $interactiveLegacySettings.schemaVersion = 9
    $interactiveLegacySettings | Add-Member -NotePropertyName themePreference -NotePropertyValue 'Auto' -Force
    # 让已运行十个周期的提醒在本次启动前刚好到期。下次送达留在首实例自退之后，
    # 避免跨整分钟时，首实例正常写回送达状态干扰第二实例激活的文件哈希断言。
    $interactiveReminderAnchor = [DateTimeOffset]::FromUnixTimeSeconds([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())
    foreach ($note in @($interactiveLegacySettings.notes)) {
        $note.PSObject.Properties.Remove('reminderIntervalMinutes')
        $note.PSObject.Properties.Remove('reminderStartUtc')
        $note | Add-Member -NotePropertyName reminder -NotePropertyValue ([pscustomobject]@{
                type = 'repeat'
                firstDueUtc = $interactiveReminderAnchor.AddMinutes(-10).ToString('o')
                intervalMinutes = 1
            }) -Force
    }
    $interactiveLegacyJson = $interactiveLegacySettings | ConvertTo-Json -Depth 20
    [System.IO.File]::WriteAllText($interactiveSettingsPath, $interactiveLegacyJson, $utf8NoBom)
    $interactiveLegacySnapshotPath = Join-Path $testRoot 'interactive-before.settings.json'
    [System.IO.File]::WriteAllText($interactiveLegacySnapshotPath, $interactiveLegacyJson, $utf8NoBom)
    $interactiveLegacyHash = (Get-FileHash -LiteralPath $interactiveSettingsPath -Algorithm SHA256).Hash
    $interactiveMigrationStartedUtc = [DateTimeOffset]::UtcNow

    $interactiveApplicationArguments = @(
        '--exit-after-ready-for-test',
        # 自退间隔 6 秒：首帧、真实第二实例激活与迁移保存都完成后再验证正常自退。
        '--exit-after-ready-seconds',
        '6',
        '--settings-file',
        ('"{0}"' -f $interactiveSettingsPath),
        '--diagnostic-log-path',
        ('"{0}"' -f $interactiveDiagnosticPath)
    )
    Write-TestSegmentTiming -Name 'InteractiveStartupSetup'
    $interactiveLaunchProcess = Start-Process -FilePath $interactiveApplicationPath -ArgumentList $interactiveApplicationArguments `
        -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $interactiveLaunchOutputPath `
        -RedirectStandardError $interactiveLaunchErrorPath
    $runtimeReceiptDeadline = [DateTimeOffset]::UtcNow.AddSeconds(30)
    while (
        -not (Test-Path -LiteralPath $interactiveRuntimeStatusPath -PathType Leaf) -and
        -not $interactiveLaunchProcess.HasExited -and
        [DateTimeOffset]::UtcNow -lt $runtimeReceiptDeadline
    ) {
        Start-Sleep -Milliseconds 50
    }
    if (-not (Test-Path -LiteralPath $interactiveRuntimeStatusPath -PathType Leaf)) {
        $interactiveLaunchError = if (Test-Path -LiteralPath $interactiveLaunchErrorPath -PathType Leaf) {
            Get-Content -LiteralPath $interactiveLaunchErrorPath -Raw
        }
        else {
            ''
        }
        throw "交互启动未生成 runtime-status.json：$interactiveLaunchError"
    }

    $runtimeReceipt = Get-Content -LiteralPath $interactiveRuntimeStatusPath -Raw -Encoding UTF8 |
        ConvertFrom-Json
    $interactiveReadyObservedUtc = [DateTimeOffset]::UtcNow
    Assert-Equal 5 ([int] $runtimeReceipt.schemaVersion) '交互启动回执 schemaVersion'
    Assert-Equal 'window-ready' ([string] $runtimeReceipt.stage) '交互启动回执阶段'
    Assert-Equal 'China Standard Time' ([string] $runtimeReceipt.timeZoneId) '交互启动回执时区'
    $interactiveReceiptFields = @($runtimeReceipt.PSObject.Properties.Name | Sort-Object -CaseSensitive)
    Assert-Equal 'calendarState,processId,readyAtUtc,schemaVersion,sessionId,stage,timeZoneId' ($interactiveReceiptFields -join ',') `
        '交互启动回执精确字段集不含启动令牌或 adapter 路径'
    Assert-Equal (
        [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    ) (
        [int] $runtimeReceipt.sessionId
    ) '交互启动回执属于当前交互会话'

    $interactiveApplicationProcess = [System.Diagnostics.Process]::GetProcessById(
        [int] $runtimeReceipt.processId
    )
    Assert-Equal (
        [System.IO.Path]::GetFullPath($interactiveApplicationPath)
    ) (
        [System.IO.Path]::GetFullPath($interactiveApplicationProcess.Path)
    ) '交互启动 PID 对应临时应用根内 C# EXE'
    Assert-Equal $interactiveLaunchProcess.Id ([int] $runtimeReceipt.processId) 'window-ready 回执属于直接启动的 C# EXE 进程'
    $interactiveDiagnostic = Read-SharedTestEvidenceText -Path $interactiveDiagnosticPath
    Assert-Equal $false $interactiveDiagnostic.Contains('AcceptanceReadOnlyEnabled', [System.StringComparison]::Ordinal) '正常启动没有只读验收模式'

    $interactiveMigratedJson = Get-Content -LiteralPath $interactiveSettingsPath -Raw -Encoding UTF8
    $interactiveMigratedHash = (Get-FileHash -LiteralPath $interactiveSettingsPath -Algorithm SHA256).Hash
    $interactiveMigratedSettings = $interactiveMigratedJson | ConvertFrom-Json
    $interactiveMigrationFinishedUtc = [DateTimeOffset]::UtcNow
    Assert-Equal 11 ([int] $interactiveMigratedSettings.schemaVersion) '正常启动把 schema v9 写回 canonical v11'
    Assert-Equal 'Auto' ([string] $interactiveMigratedSettings.themePreference) '正常启动保留 schema v9 自动主题偏好'
    Assert-Equal $false ($interactiveLegacyHash -eq $interactiveMigratedHash) '正常启动实际写回迁移后的设置'
    $interactiveRuleId = [string] $interactiveMigratedSettings.notes[0].reminderRules[0].id
    $interactiveReminderState = $interactiveMigratedSettings.reminderStates.PSObject.Properties[$interactiveRuleId].Value
    $interactiveMigrationUtc = ([DateTimeOffset] $interactiveReminderState.handledThroughUtc).ToUniversalTime()
    # 游标应落在启动时已经到达的最后一个一分钟周期上。
    Assert-Equal $interactiveReminderAnchor $interactiveMigrationUtc '迁移按提醒起点计算最近的完整周期'
    Assert-Equal $true ($interactiveMigrationUtc -gt $interactiveMigrationStartedUtc.AddMinutes(-1) -and $interactiveMigrationUtc -le $interactiveMigrationFinishedUtc) `
        '正常迁移游标来自本次启动实时时钟的一分钟发生点，而不是安装器请求冻结时刻'
    $interactiveEquivalenceResult = Invoke-CapturedNativeProcess -FilePath $interactiveApplicationPath -WorkingDirectory $testRoot -ArgumentList @(
        '--settings-equivalence',
        '--before-settings',
        $interactiveLegacySnapshotPath,
        '--after-settings',
        $interactiveSettingsPath,
        '--migration-utc',
        $interactiveMigrationUtc.ToString('o')
    )
    if ($interactiveEquivalenceResult.ExitCode -ne 0) {
        throw "正常启动迁移由产品 EXE 判定为等价失败，退出码：$($interactiveEquivalenceResult.ExitCode)。stdout=$($interactiveEquivalenceResult.Stdout)；stderr=$($interactiveEquivalenceResult.Stderr)"
    }
    Assert-Equal 0 $interactiveEquivalenceResult.ExitCode '正常启动迁移由产品 EXE 判定为等价'
    Assert-Equal '' $interactiveEquivalenceResult.Stderr '正常启动迁移等价判定不写 stderr'
    $interactiveEquivalence = $interactiveEquivalenceResult.Stdout | ConvertFrom-Json
    Assert-Equal $true ([bool] $interactiveEquivalence.equivalent) '正常启动迁移保持 schema v9 数据语义'
    Assert-Equal 'migrated' ([string] $interactiveEquivalence.reasonCategory) '正常启动迁移等价原因类别'
    Assert-Equal $interactiveLegacyHash (Get-FileHash -LiteralPath $interactiveLegacySnapshotPath -Algorithm SHA256).Hash '正常启动等价判定保持迁移前快照不变'

    $interactiveLegacyStartupPath = Join-Path $interactiveRoot 'startup-request.json'
    $interactiveLegacyAcceptancePath = Join-Path $interactiveRoot 'acceptance-status.json'
    [System.IO.File]::WriteAllText($interactiveLegacyStartupPath, '{broken-startup-request', $utf8NoBom)
    [System.IO.File]::WriteAllText($interactiveLegacyAcceptancePath, '{broken-acceptance-status', $utf8NoBom)
    $duplicateApplicationArguments = @(
        '--settings-file',
        ('"{0}"' -f $interactiveSettingsPath),
        '--diagnostic-log-path',
        ('"{0}"' -f $interactiveDiagnosticPath)
    )
    $duplicateApplicationProcess = Start-Process -FilePath $interactiveApplicationPath -ArgumentList $duplicateApplicationArguments `
        -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $duplicateApplicationOutputPath `
        -RedirectStandardError $duplicateApplicationErrorPath
    if (-not $duplicateApplicationProcess.WaitForExit(7000)) {
        $duplicateError = if (Test-Path -LiteralPath $duplicateApplicationErrorPath -PathType Leaf) {
            Get-Content -LiteralPath $duplicateApplicationErrorPath -Raw
        }
        else { '' }
        $duplicateLog = if (Test-Path -LiteralPath $interactiveDiagnosticPath -PathType Leaf) {
            Get-Content -LiteralPath $interactiveDiagnosticPath -Raw -Encoding UTF8
        }
        else { '' }
        $interactiveApplicationProcess.Refresh()
        throw "真实第二个 C# EXE 未在单实例门禁期限内退出；首实例已退出=$($interactiveApplicationProcess.HasExited)；stderr=$duplicateError；diagnostic=$duplicateLog"
    }
    $duplicateApplicationProcess.WaitForExit()
    Assert-Equal 0 $duplicateApplicationProcess.ExitCode '损坏旧启动文件不妨碍第二实例收到交互激活 ACK'
    $interactiveApplicationProcess.Refresh()
    Assert-Equal $false $interactiveApplicationProcess.HasExited '第二实例激活后首个 C# EXE 仍存活'
    $duplicateDiagnostic = Read-SharedTestEvidenceText -Path $interactiveDiagnosticPath
    Assert-Equal $true $duplicateDiagnostic.Contains('InstanceActivationSucceeded', [System.StringComparison]::Ordinal) '普通主实例监听时第二实例记录激活成功'
    Assert-Equal $true $duplicateDiagnostic.Contains('InstanceActivationHandled', [System.StringComparison]::Ordinal) '普通主实例处理第二实例恢复请求'
    Assert-Equal $false $duplicateDiagnostic.Contains('InstanceActivationTimedOut', [System.StringComparison]::Ordinal) '正常单实例激活不再等待只读验收超时'
    $interactiveEntries = @(
        Get-Content -LiteralPath $interactiveDiagnosticPath -Encoding UTF8 |
            ForEach-Object { $_ | ConvertFrom-Json }
    )
    if ([MinminCountdownActivationWindowProbe]::FindWindowW('Shell_TrayWnd', $null) -eq [IntPtr]::Zero) {
        Assert-Equal 1 @($interactiveEntries | Where-Object {
            $_.processId -eq $interactiveApplicationProcess.Id -and $_.event -eq 'TestTrayHostWithoutShell'
        }).Count '无 Shell 的测试主实例明确记录内存托盘边界'
    }
    Assert-Equal 0 @($interactiveEntries | Where-Object event -eq 'FatalUnhandledException').Count '真实激活期间主次实例均无致命异常'
    Assert-Equal 0 @($interactiveEntries | Where-Object {
        $_.processId -eq $duplicateApplicationProcess.Id -and $_.event -eq 'TestTrayHostWithoutShell'
    }).Count '普通次实例在激活失败路径不进入测试托盘宿主'
    $duplicateApplicationProcess.Dispose()
    $duplicateApplicationProcess = $null

    Assert-Equal $interactiveMigratedHash (Get-FileHash -LiteralPath $interactiveSettingsPath -Algorithm SHA256).Hash '第二实例激活不写设置'
    Assert-Equal '{broken-startup-request' ([System.IO.File]::ReadAllText($interactiveLegacyStartupPath)) '第二实例不读取或改写损坏启动请求'
    Assert-Equal '{broken-acceptance-status' ([System.IO.File]::ReadAllText($interactiveLegacyAcceptancePath)) '第二实例不读取或改写验收状态文件'

    # Nested HWND/IsActive ACK must not share the desktop foreground with this host.
    $interactiveSelfExitWait = [System.Diagnostics.Stopwatch]::StartNew()
    if (-not $interactiveLaunchProcess.WaitForExit(45000)) {
        throw '交互启动未在测试退出期限内结束。'
    }
    $interactiveSelfExitWait.Stop()
    $interactiveReadyToExitSeconds = (
        [DateTimeOffset]::UtcNow - $interactiveReadyObservedUtc).TotalSeconds
    if ($interactiveSelfExitWait.Elapsed.TotalSeconds -ge 14) {
        throw ("交互启动纯等待退化到 {0:F1}s；-ExitAfterReadyForTestSeconds 6 下应明显低于默认 30 秒行为。" -f `
                $interactiveSelfExitWait.Elapsed.TotalSeconds)
    }
    if ($interactiveReadyToExitSeconds -ge 18) {
        throw ("交互启动从窗口就绪到自退耗时 {0:F1}s；-ExitAfterReadyForTestSeconds 6 下应约 6 秒量级。" -f `
                $interactiveReadyToExitSeconds)
    }
    [Console]::Error.WriteLine(("CSHARP_INTERACTIVE_PURE_WAIT_SECONDS={0:F1}" -f $interactiveSelfExitWait.Elapsed.TotalSeconds))
    [Console]::Error.WriteLine(("CSHARP_INTERACTIVE_READY_TO_EXIT_SECONDS={0:F1}" -f $interactiveReadyToExitSeconds))
    $interactiveLaunchProcess.WaitForExit()
    Assert-Equal 0 $interactiveLaunchProcess.ExitCode '直接启动的 C# EXE 按测试参数正常退出'
    $interactiveApplicationProcess.Refresh()
    Assert-Equal $true $interactiveApplicationProcess.HasExited '测试参数触发 C# EXE 退出'
    Write-TestSegmentTiming -Name 'InteractiveLaunch'

    if ([MinminCountdownActivationWindowProbe]::FindWindowW('Shell_TrayWnd', $null) -eq [IntPtr]::Zero) {
        # Same isolated fixture, now without the explicit unattended-test switch:
        # production must try the real Shell host instead of claiming a fake tray.
        $ordinaryDiagnosticPath = Join-Path $testRoot 'ordinary-no-shell.jsonl'
        $ordinaryErrorPath = Join-Path $testRoot 'ordinary-no-shell.stderr.txt'
        $ordinaryProcess = Start-Process -FilePath $interactiveApplicationPath -ArgumentList @(
            '--settings-file', ('"{0}"' -f $interactiveSettingsPath),
            '--diagnostic-log-path', ('"{0}"' -f $ordinaryDiagnosticPath)
        ) -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $testRoot 'ordinary-no-shell.stdout.txt') `
            -RedirectStandardError $ordinaryErrorPath
        try {
            Assert-Equal $true $ordinaryProcess.WaitForExit(25000) '普通启动在无 Shell 时真实失败而非静默使用测试托盘'
            $ordinaryProcess.WaitForExit()
            Assert-Equal 1 $ordinaryProcess.ExitCode '普通启动保留真实 Shell 初始化失败退出码'
            $ordinaryEntries = @(
                Get-Content -LiteralPath $ordinaryDiagnosticPath -Encoding UTF8 |
                    ForEach-Object { $_ | ConvertFrom-Json }
            )
            Assert-Equal 0 @($ordinaryEntries | Where-Object event -eq 'TestTrayHostWithoutShell').Count '普通启动不得进入内存托盘测试边界'
            Assert-Equal 1 @($ordinaryEntries | Where-Object {
                $_.event -eq 'FatalUnhandledException' -and $_.stackTrace.Contains('H.NotifyIcon.', [StringComparison]::Ordinal)
            }).Count '普通启动实际调用原生托盘组件并记录其失败'
        }
        finally {
            if (-not $ordinaryProcess.HasExited) {
                $ordinaryProcess.Kill()
                [void] $ordinaryProcess.WaitForExit(5000)
            }
            $ordinaryProcess.Dispose()
        }
    }

    Invoke-ExternalCloseProcessTests -Application $application -TestRoot $testRoot

    # 护航窗结束（~48s 满载 / ~22s 空闲低并发窗已完整覆盖 Shard 2 头部 MonthlySalary/#387/FloatingDusk 到站与
    # Shard 3 全部时序敏感项 MotionInterruption409/MainNoteSearchCoalesce/MotionFoundation/#363/ScrollBar/#362）：
    # 放行 Shard 1、放行 Core 432 文件重型段，并拉起后台 NoteExercise 与剩余主线程用例。
    $allowPhase3WindowShards = $true
    if (-not [string]::IsNullOrWhiteSpace($env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE)) {
        try { [System.IO.File]::WriteAllText($env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE, 'done') } catch { }
    }
    Pump-CSharpBackgroundWpfPool

    # #264：NoteAdd 与 TagInteractions 共用 Ui populated 输入和同一份报告，在独立隔离桌面后台并发启动，
    # 与 DirectProgramLaunch / DesktopShortcutLaunch / ExternalClose / OrdinaryActivation 重叠推进，断言覆盖 100% 不变。
    [System.IO.File]::Copy($themeExercisePath, $noteExercisePath)
    # #129 去重迁移（U3 独有断言）：便签日期校验、选期/状态保持与落库结构断言迁入 C5；
    # 落库日期按北京时间“运行时刻 +2 天”计算，跨零点用运行前后窗口兼容。
    $noteExerciseDateBefore = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId(
        [DateTimeOffset]::UtcNow,
        'China Standard Time'
    ).AddDays(2).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $noteExerciseHandle = Start-IsolatedCSharpBackgroundRunner `
        -Label 'note-exercise' `
        -FilePath $windowVerificationRunner `
        -WorkingDirectory $PSScriptRoot `
        -DesktopName 'MinminSuiteIso-CSharpNote' `
        -ArgumentList @(
            '--validate-only',
            '--exercise-note-add',
            '--exercise-tag-interactions',
            '--settings-file',
            $noteExercisePath,
            '--diagnostic-log-path',
            $noteExerciseDiagnosticPath
        )
    Write-TestSegmentTiming -Name 'NoteExerciseLaunch'

    . $runDirectAndShortcutLaunch

    $ordinaryActivationResult = Complete-IsolatedCSharpBackgroundRunner -Handle $script:ordinaryActivationHandle
    [Console]::Error.WriteLine(('[test-segment] name=OrdinaryActivationWall seconds={0:F3}' -f $ordinaryActivationResult.ElapsedSeconds))
    if ($ordinaryActivationResult.ExitCode -ne 0) {
        throw "使用独立 canonical v11 设置验证普通实例激活 失败，退出码：$($ordinaryActivationResult.ExitCode)。$([Environment]::NewLine)$($ordinaryActivationResult.Stdout)$([Environment]::NewLine)$($ordinaryActivationResult.Stderr)"
    }
    $ordinaryActivation = $ordinaryActivationResult.Stdout | ConvertFrom-Json
    Assert-Equal 0 ([int] $ordinaryActivation.Failed) '独立普通激活场景全部通过'
    Assert-Equal $true ([bool] $ordinaryActivation.InstanceActivationOnly) '独立普通激活使用真实进程 seam'
    Assert-Equal 1 ([int] $ordinaryActivation.ProcessScenarios) '独立普通激活只运行一个进程场景'
    Write-TestSegmentTiming -Name 'OrdinaryActivation'

    $noteExerciseResult = Complete-IsolatedCSharpBackgroundRunner -Handle $noteExerciseHandle
    [Console]::Error.WriteLine(('[test-segment] name=NoteExerciseWall seconds={0:F3}' -f $noteExerciseResult.ElapsedSeconds))
    [Console]::Error.Write($noteExerciseResult.Stderr)
    if ($noteExerciseResult.ExitCode -ne 0) {
        throw "经真实 UI 点击验证跨天便签提醒 失败，退出码：$($noteExerciseResult.ExitCode)。$([Environment]::NewLine)$($noteExerciseResult.Stdout)"
    }
    $noteExercise = $noteExerciseResult.Stdout | ConvertFrom-Json
    Assert-Equal $true ([bool] $noteExercise.NoteAddViaClick) '主窗口真实点击添加便签'
    Assert-Equal $true ([bool] $noteExercise.NoteReminderViaSelector) '主窗口真实点击保存跨天提醒时间'
    Assert-Equal $true ([bool] $noteExercise.FloatingCrossDayReminderViaClick) '悬浮窗真实点击保存跨天提醒时间'
    Assert-Equal $true ([bool] $noteExercise.MainNoReminderViaClick) '主窗口真实点击保存不提醒'
    Assert-Equal $true ([bool] $noteExercise.MainOnceReminderViaClick) '主窗口真实点击保存一次性提醒'
    Assert-Equal $true ([bool] $noteExercise.MainRepeatingReminderViaClick) '主窗口真实点击保存重复提醒'
    Assert-Equal $true ([bool] $noteExercise.FloatingNoReminderViaClick) '悬浮窗真实点击保存不提醒'
    Assert-Equal $true ([bool] $noteExercise.FloatingOnceReminderViaClick) '悬浮窗真实点击保存一次性提醒'
    Assert-Equal $true ([bool] $noteExercise.FloatingRepeatingReminderViaClick) '悬浮窗真实点击保存重复提醒'
    $noteExerciseSettings = Get-Content -LiteralPath $noteExercisePath -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Equal $true (@($noteExerciseSettings.notes | Where-Object text -eq '验证快速跨天提醒').Count -eq 1) '悬浮跨天提醒真实写入隔离设置'
    # #129 去重迁移（U3 独有断言）：日期校验与选期/状态保持。
    Assert-Equal $true ([bool] $noteExercise.NoteDateRequired) '便签添加流程拒绝缺失日历日期并保留草稿（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.NewNoteRejectsEmptyDate) '新便签路径拒绝空日期（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.UndatedNoteEditSavesWithoutDate) '编辑无日期便签可在不指派日期时保存且不虚构日期（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.DatedNoteEditRejectsClearedDate) '编辑有日期便签拒绝清空日期（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.NoteDateValidationMessagesDistinguished) '新便签与编辑路径的日期校验消息可区分（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.NoteDateViaPicker) '点击添加保留所选便签日历日期（#129 自 U3 迁移）'
    Assert-Equal $true ([bool] $noteExercise.NoteStatusViaCheckbox) '便签完成状态经复选框真实切换（#129 自 U3 迁移）'
    # #264：Ui TagInteractionExercise 迁入同一次 NoteExercise 报告；先断言，后接 exercise 开关。
    Assert-Equal $true ([bool] $noteExercise.TagInteractionsExecuted) '标签交互演练真实执行'
    Assert-Equal $true ([bool] $noteExercise.TagCreationAndAssociation) '标签创建及倒计时关联通过'
    Assert-Equal $true ([bool] $noteExercise.TagAnyAllFilter) '标签任意/全部匹配与未打标签筛选通过'
    Assert-Equal $true ([bool] $noteExercise.TagEditorSummaryIsCompact) '标签编辑器摘要保持紧凑'
    Assert-Equal $true ([bool] $noteExercise.TagSearchCreateAvoidsDefaultSubmit) '标签搜索创建不会触发默认表单提交'
    Assert-Equal $true ([bool] $noteExercise.TagUntaggedAndCountdownStatus) '倒计时与无标签筛选组合正确'
    Assert-Equal $true ([bool] $noteExercise.TagNoteStatusSearchAndCompletion) '便签状态、搜索与完成交互正确'
    Assert-Equal $true ([bool] $noteExercise.NoteDateFilterControls) '便签日历日期筛选与清除控件存在'
    Assert-Equal $true ([bool] $noteExercise.NoteDateFilterBehavior) '便签日期筛选、跨日保留与清除行为正确'
    Assert-Equal $true ([bool] $noteExercise.TagFloatingNoteInheritsTags) '悬浮窗新建便签继承当前标签'
    Assert-Equal $true ([bool] $noteExercise.TagFloatingNoteDateViaPicker) '悬浮窗日期选择器真实提交所选日期'
    Assert-Equal $true ([bool] $noteExercise.TagFloatingNotePopupOnDemand) '悬浮窗便签按真实点击切换标签与日历弹层'
    Assert-Equal $true ([bool] $noteExercise.TagFloatingNoteCanOverrideTags) '悬浮窗便签可清空继承标签'
    Assert-Equal $true ([bool] $noteExercise.TagNoteEditingPersistsTags) '编辑便签保留标签修改'
    Assert-Equal $true ([bool] $noteExercise.TagNoteEditingPersistsDate) '编辑便签保留日期修改'
    Assert-Equal $true ([bool] $noteExercise.TagRenameAndDeleteDetachOnly) '标签重命名与删除只解除关联，不删除用户记录'
    $noteExerciseDateAfter = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId(
        [DateTimeOffset]::UtcNow,
        'China Standard Time'
    ).AddDays(2).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $expectedNoteExerciseDates = @($noteExerciseDateBefore, $noteExerciseDateAfter) | Select-Object -Unique
    Assert-Equal $true (@($noteExerciseSettings.notes | Where-Object {
                $rules = @($_.reminderRules)
                $_.text -eq '验证点击添加便签' -and
                $_.date -in $expectedNoteExerciseDates -and
                -not $_.isCompleted -and
                $rules.Count -eq 1 -and
                $rules[0].type -eq 'fixedInterval' -and
                $rules[0].intervalMinutes -eq 30 -and
                $null -ne $rules[0].firstDueUtc
            }).Count -eq 1) '主窗口点击添加真实写入带日期与 30 分钟固定间隔规则的未完成便签（#129 自 U3 迁移）'
    Assert-Equal $true (@($noteExerciseSettings.countdowns).Count -ge 5) '标签演练倒计时记录真实落盘'
    Assert-Equal $true (@($noteExerciseSettings.notes).Count -ge 4) '标签演练便签记录真实落盘'
    Assert-Equal $true (@($noteExerciseSettings.tags).Count -ge 2) '标签演练标签真实落盘'
    Assert-Equal 'Auto' ([string] $noteExerciseSettings.themePreference) '标签演练保持 Auto 主题偏好'
    Assert-ExactReportFields -Report $noteExercise -ExpectedNames @(
        'DatedNoteEditRejectsClearedDate',
        'FloatingCrossDayReminderViaClick',
        'FloatingNoReminderViaClick',
        'FloatingOnceReminderViaClick',
        'FloatingRepeatingReminderViaClick',
        'MainNoReminderViaClick',
        'MainOnceReminderViaClick',
        'MainRepeatingReminderViaClick',
        'NewNoteRejectsEmptyDate',
        'NoteAddViaClick',
        'NoteDateFilterBehavior',
        'NoteDateFilterControls',
        'NoteDateRequired',
        'NoteDateValidationMessagesDistinguished',
        'NoteDateViaPicker',
        'NoteReminderViaSelector',
        'NoteStatusViaCheckbox',
        'TagAnyAllFilter',
        'TagCreationAndAssociation',
        'TagEditorSummaryIsCompact',
        'TagFloatingNoteCanOverrideTags',
        'TagFloatingNoteDateViaPicker',
        'TagFloatingNoteInheritsTags',
        'TagFloatingNotePopupOnDemand',
        'TagInteractionsExecuted',
        'TagNoteEditingPersistsDate',
        'TagNoteEditingPersistsTags',
        'TagNoteStatusSearchAndCompletion',
        'TagRenameAndDeleteDetachOnly',
        'TagSearchCreateAvoidsDefaultSubmit',
        'TagUntaggedAndCountdownStatus',
        'UndatedNoteEditSavesWithoutDate'
    ) -Name 'NoteExercise 只输出被断言字段'
    Write-TestSegmentTiming -Name 'NoteExerciseJoin'

    . $runSettingsMigrationCli
    Pump-CSharpBackgroundWpfPool

    # 收拢 4 路并发 WindowVerification 分片，先将池中剩余分片全部排空，再还原 84 项完整注册事实与合并进度日志。
    while ($windowShardEarly0Specs.Count -gt 0 -or $windowShardPhase2Specs.Count -gt 0 -or $windowShardPhase3Specs.Count -gt 0 -or @($activeBackgroundWpf | Where-Object { -not $_.Process.HasExited }).Count -gt 0) {
        Pump-CSharpBackgroundWpfPool
        Start-Sleep -Milliseconds 150
    }
    $rawShardFacts = [ordered]@{}
    $shardErrors = [System.Collections.Generic.List[string]]::new()
    $mergedProgressLines = [System.Collections.Generic.List[string]]::new()
    $duplicateShardKeys = [System.Collections.Generic.List[string]]::new()
    foreach ($shard in $windowVerificationShardHandles) {
        $shardResult = Complete-IsolatedCSharpBackgroundRunner -Handle $shard.Handle
        [Console]::Error.WriteLine(('[test-segment] name=WindowVerificationShard{0} seconds={1:F3}' -f $shard.Index, $shardResult.ElapsedSeconds))
        Assert-Equal 0 $shardResult.ExitCode "独立窗口验证分片 $($shard.Index) 退出码；$($shardResult.Stderr)"
        if (-not [string]::IsNullOrWhiteSpace($shardResult.Stderr)) {
            $shardErrors.Add("[shard-$($shard.Index)] $($shardResult.Stderr.Trim())")
        }
        $shardObj = $shardResult.Stdout | ConvertFrom-Json
        foreach ($prop in $shardObj.PSObject.Properties) {
            if ($rawShardFacts.Contains($prop.Name)) {
                $duplicateShardKeys.Add($prop.Name)
            }
            $rawShardFacts[$prop.Name] = [bool] $prop.Value
        }
        if (Test-Path -LiteralPath $shard.ProgressPath -PathType Leaf) {
            foreach ($line in Get-Content -LiteralPath $shard.ProgressPath -Encoding UTF8) {
                $mergedProgressLines.Add($line)
            }
        }
    }
    Assert-Equal 0 $duplicateShardKeys.Count "窗口验证分片不得产出重复键：$($duplicateShardKeys -join ',')"

    $combinedShardStderr = $shardErrors -join [Environment]::NewLine
    $mergedWindowVerification = [ordered]@{}
    $mainCoastSubKeys = @(
        'MainCoastWorkbenchAndNearestCountdown#0',
        'MainCoastWorkbenchAndNearestCountdown#1',
        'MainCoastWorkbenchAndNearestCountdown#2',
        'MainCoastWorkbenchAndNearestCountdown#3',
        'MainCoastWorkbenchAndNearestCountdown#4',
        'MainCoastWorkbenchAndNearestCountdown#5',
        'MainCoastWorkbenchAndNearestCountdown#6'
    )
    foreach ($factName in $windowVerificationFacts.Keys) {
        if ($factName -eq 'MainCoastWorkbenchAndNearestCountdown') {
            $allPresent = @($mainCoastSubKeys | Where-Object { $rawShardFacts.Contains($_) }).Count -eq $mainCoastSubKeys.Count
            Assert-Equal $true $allPresent "MainCoastWorkbenchAndNearestCountdown 七段分片必须齐全：$($mainCoastSubKeys -join ',')"
            $mergedWindowVerification[$factName] = $allPresent -and (@($mainCoastSubKeys | Where-Object { -not [bool] $rawShardFacts[$_] }).Count -eq 0)
        }
        elseif ($factName -eq 'FloatingStickyDateStripAndSharedScrollContextHint') {
            $subKeys = @('FloatingStickyDateStripAndSharedScrollContextHint#0', 'FloatingStickyDateStripAndSharedScrollContextHint#1')
            $allPresent = @($subKeys | Where-Object { $rawShardFacts.Contains($_) }).Count -eq $subKeys.Count
            Assert-Equal $true $allPresent "FloatingStickyDateStripAndSharedScrollContextHint 两段分片必须齐全：$($subKeys -join ',')"
            $mergedWindowVerification[$factName] = $allPresent -and (@($subKeys | Where-Object { -not [bool] $rawShardFacts[$_] }).Count -eq 0)
        }
        elseif ($rawShardFacts.Contains($factName)) {
            $mergedWindowVerification[$factName] = [bool] $rawShardFacts[$factName]
        }
    }
    $allowedSubKeys = @($mainCoastSubKeys + @(
        'FloatingStickyDateStripAndSharedScrollContextHint#0',
        'FloatingStickyDateStripAndSharedScrollContextHint#1'))
    $unexpectedShardKeys = @(
        $rawShardFacts.Keys | Where-Object {
            -not $windowVerificationFacts.Contains($_) -and
            $_ -notin $allowedSubKeys
        }
    )
    Assert-Equal 0 $unexpectedShardKeys.Count "窗口验证分片不得产出未注册事实：$($unexpectedShardKeys -join ',')"
    $windowVerification = [pscustomobject] $mergedWindowVerification
    Save-CSharpValidationEvidence -Name 'window-verification.json' -Text ($windowVerification | ConvertTo-Json -Compress)
    Assert-ExactReportFields `
        -Report $windowVerification `
        -ExpectedNames @($windowVerificationFacts.Keys) `
        -Name '窗口验证只产出注册的独立窗口验证事实，不生成整份产品报告'
    foreach ($factName in $windowVerificationFacts.Keys) {
        Assert-Equal $true ([bool] $windowVerification.$factName) `
            "$($windowVerificationFacts[$factName])；$combinedShardStderr"
    }

    $sortedProgressLines = @($mergedProgressLines | Sort-Object)
    [System.IO.File]::WriteAllLines($windowVerificationProgressPath, $sortedProgressLines, $utf8NoBom)
    Save-CSharpValidationEvidence -Name 'window-verification-progress.log' -Text ($(if ($sortedProgressLines.Count -eq 0) { '<missing>' } else { $sortedProgressLines -join [Environment]::NewLine }))
    $expectedUnitNames = @(
        foreach ($factName in $windowVerificationFacts.Keys) {
            if ($factName -eq 'MainCoastWorkbenchAndNearestCountdown') {
                $mainCoastSubKeys
            }
            elseif ($factName -eq 'FloatingStickyDateStripAndSharedScrollContextHint') {
                'FloatingStickyDateStripAndSharedScrollContextHint#0', 'FloatingStickyDateStripAndSharedScrollContextHint#1'
            }
            else {
                $factName
            }
        }
    ) | Sort-Object
    $windowProgressStartNames = @($sortedProgressLines | ForEach-Object {
            if ($_ -match '^\[window-fact\] \S+ START (.+)$') { $Matches[1] }
        }) | Sort-Object
    $windowProgressEndNames = @($sortedProgressLines | ForEach-Object {
            if ($_ -match '^\[window-fact\] \S+ END (.+) passed=(True|False)$') { $Matches[1] }
        }) | Sort-Object
    $windowProgressErrors = @($sortedProgressLines | Where-Object { $_ -match ' ERROR ' })
    Assert-Equal ($expectedUnitNames -join ',') ($windowProgressStartNames -join ',') '窗口验证进度完整记录每个事实分片 START'
    Assert-Equal ($expectedUnitNames -join ',') ($windowProgressEndNames -join ',') '窗口验证进度完整记录每个事实分片 END'
    Assert-Equal 0 $windowProgressErrors.Count '窗口验证全部事实完成且进度日志没有 ERROR'
    Write-TestSegmentTiming -Name 'WindowVerificationJoin'
    Write-TestSegmentTotal
    [pscustomobject]@{
        Passed = $script:assertions
        Failed = 0
        SchemaVersion = $canonicalSettings.schemaVersion
        TimeZone = $canonicalSettings.timeZoneId
        TempIsolation = $true
        RuntimeSchemaVersion = $runtimeReceipt.schemaVersion
    } | ConvertTo-Json
    Complete-CountdownReferenceBaselineDeferral -Path $referenceBaselineDeferralPath -Suite 'CSharp'
}
catch {
    # 记下主失败，finally 里的清理失败据此只告警。
    $originalError = $_
    throw
}
finally {
    foreach ($runner in $parallelCSharpRunners) {
        if ($null -ne $runner -and $null -ne $runner.Process) {
            try {
                if (-not $runner.Process.HasExited) {
                    $runner.Process.Kill($true)
                    [void] $runner.Process.WaitForExit(5000)
                }
            }
            catch { }
            finally {
                $runner.Process.Dispose()
            }
        }
    }
    if ($null -ne $duplicateApplicationProcess) {
        try {
            if (-not $duplicateApplicationProcess.HasExited) {
                $duplicateApplicationProcess.Kill()
                [void] $duplicateApplicationProcess.WaitForExit(5000)
            }
        }
        finally {
            $duplicateApplicationProcess.Dispose()
        }
    }
    if ($null -ne $interactiveApplicationProcess) {
        try {
            if (-not $interactiveApplicationProcess.HasExited) {
                $interactiveApplicationProcess.Kill()
                [void] $interactiveApplicationProcess.WaitForExit(5000)
            }
        }
        finally {
            $interactiveApplicationProcess.Dispose()
        }
    }
    if ($null -ne $interactiveLaunchProcess) {
        try {
            if (-not $interactiveLaunchProcess.HasExited) {
                $interactiveLaunchProcess.Kill($true)
                [void] $interactiveLaunchProcess.WaitForExit(5000)
            }
        }
        finally {
            $interactiveLaunchProcess.Dispose()
        }
    }
    if ($null -ne $mutexHolderProcess -and -not $mutexHolderProcess.HasExited) {
        Stop-Process -Id $mutexHolderProcess.Id -Force -ErrorAction SilentlyContinue
        [void] $mutexHolderProcess.WaitForExit(5000)
    }
    if (-not [string]::IsNullOrWhiteSpace($env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE) -and
        -not [System.IO.File]::Exists($env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE)) {
        try { [System.IO.File]::WriteAllText($env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE, 'done') } catch { }
    }
    if (-not [string]::IsNullOrWhiteSpace($env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE) -and
        -not [System.IO.File]::Exists($env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE)) {
        try { [System.IO.File]::WriteAllText($env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE, 'done') } catch { }
    }
    if (Test-Path -LiteralPath $testRoot -PathType Container) {
        if (-not $testRoot.StartsWith($testCapabilityRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "拒绝清理隔离临时测试根外的 C# 测试数据：$testRoot"
        }
        if (Test-Path -LiteralPath $interactiveApplicationPath -PathType Leaf) {
            Remove-CountdownApplicationPayload -DestinationHost $interactiveApplicationPath
        }
        try {
            Remove-CountdownIsolatedCSharpTestTree -Path $testRoot -AllowedRoot $testGroupRoot
        }
        catch {
            if ($null -eq $originalError) {
                throw
            }
            [Console]::Error.WriteLine("WARNING: 测试已失败，清理失败不覆盖原始错误：$($_.Exception.Message)")
        }
    }
}
