#requires -Version 7.0
<#
.SYNOPSIS
    仓内统一的原生基础设施辅助模块（单一真源）：
    - 按内容哈希无锁内存字节加载动态编译缓存（Import-CountdownCachedCSharpType）
    - 无锁内存程序集加载（Import-CountdownAssemblyFromMemory）
    - 同步与异步隔离 Win32 桌面进程启动（含 KillOnJobClose 作业对象、owner 存活看护与崩溃对话框看门狗）
    - 当前线程桌面探测与隔离桌面名判定（Get-CountdownCurrentDesktopName / Test-CountdownIsIsolatedDesktop）
    - 单文件与并行批量 SHA-256 校验和（Get-CountdownFileSha256 / Get-CountdownFilesSha256）
    - 回环即时 502 拒绝联网代理（New-CountdownRefusingProxy）

    注意：随办公室发布 ZIP 分发的 Countdown.Installer.psm1 与远端单文件 Get-CountdownInstallStatus.ps1
    必须保持独立自包含，严禁反向依赖本模块。
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:DefaultAddTypeCacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'minmin-addtype-cache'

function Test-CountdownTypesLoaded {
    param([Parameter(Mandatory)] [string[]] $TypeNames)
    foreach ($typeName in $TypeNames) {
        if (-not ($typeName -as [type])) {
            return $false
        }
    }
    return $true
}

function Read-CountdownBytesWithRetry {
    param(
        [Parameter(Mandatory)] [string] $Path,
        [int] $MaxAttempts = 12,
        [int] $DelayMilliseconds = 25
    )
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            $bytes = [System.IO.File]::ReadAllBytes($Path)
            return , $bytes
        }
        catch [System.IO.IOException], [System.UnauthorizedAccessException] {
            if ($attempt -eq $MaxAttempts) { throw }
            Start-Sleep -Milliseconds $DelayMilliseconds
        }
    }
}

function Import-CountdownCachedCSharpType {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string[]] $TypeNames,
        [Parameter(Mandatory)] [string] $CacheName,
        [Parameter(Mandatory)] [string] $Source,
        [string[]] $ReferencedAssemblies = @(),
        [string] $CacheDirectory = $script:DefaultAddTypeCacheDir,
        [switch] $PassThru
    )

    if (Test-CountdownTypesLoaded -TypeNames $TypeNames) {
        if ($PassThru) {
            return [pscustomobject]@{
                CachePath = $null
                LoadedFromCache = $false
                Compiled = $false
                AlreadyLoaded = $true
            }
        }
        return
    }

    $normalizedRefs = @($ReferencedAssemblies | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object)
    $hashPayload = "v1`n$CacheName`n$($normalizedRefs -join '|')`n$Source"
    $hashHex = [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($hashPayload))).Substring(0, 16)
    $cachedDll = Join-Path $CacheDirectory "$CacheName-$hashHex.dll"

    $loadedFromCache = $false
    $compiled = $false

    try {
        if ([System.IO.File]::Exists($cachedDll)) {
            [byte[]] $cachedBytes = Read-CountdownBytesWithRetry -Path $cachedDll
            [void][System.Reflection.Assembly]::Load($cachedBytes)
            if (Test-CountdownTypesLoaded -TypeNames $TypeNames) {
                $loadedFromCache = $true
            }
        }

        if (-not (Test-CountdownTypesLoaded -TypeNames $TypeNames)) {
            [void][System.IO.Directory]::CreateDirectory($CacheDirectory)
            $tempDll = Join-Path $CacheDirectory ("$CacheName-$hashHex-" + [guid]::NewGuid().ToString('N') + '.tmp.dll')
            try {
                $addTypeArgs = @{
                    TypeDefinition = $Source
                    Language = 'CSharp'
                    OutputAssembly = $tempDll
                    ErrorAction = 'Stop'
                }
                if ($normalizedRefs.Count -gt 0) {
                    $addTypeArgs['ReferencedAssemblies'] = $normalizedRefs
                }
                Add-Type @addTypeArgs
                $compiled = $true

                $published = $false
                try {
                    [System.IO.File]::Move($tempDll, $cachedDll, $false)
                    $published = $true
                }
                catch {
                    $published = [System.IO.File]::Exists($cachedDll)
                }

                $loadSource = if ($published -and [System.IO.File]::Exists($cachedDll)) { $cachedDll } else { $tempDll }
                [byte[]] $assemblyBytes = Read-CountdownBytesWithRetry -Path $loadSource
                [void][System.Reflection.Assembly]::Load($assemblyBytes)
            }
            finally {
                if ([System.IO.File]::Exists($tempDll)) {
                    try { [System.IO.File]::Delete($tempDll) } catch { }
                }
            }
        }
    }
    catch {
        # 磁盘缓存目录不可写或暂态冲突时，回退内存 Add-Type，确保功能不降级。
    }

    if (-not (Test-CountdownTypesLoaded -TypeNames $TypeNames)) {
        $fallbackArgs = @{
            TypeDefinition = $Source
            Language = 'CSharp'
            ErrorAction = 'Stop'
        }
        if ($normalizedRefs.Count -gt 0) {
            $fallbackArgs['ReferencedAssemblies'] = $normalizedRefs
        }
        Add-Type @fallbackArgs
        $compiled = $true
    }

    if (-not (Test-CountdownTypesLoaded -TypeNames $TypeNames)) {
        throw "缓存加载 C# 类型失败（$CacheName）：缺少类型 $($TypeNames -join ', ')"
    }

    if ($PassThru) {
        return [pscustomobject]@{
            CachePath = $cachedDll
            LoadedFromCache = $loadedFromCache
            Compiled = $compiled
            AlreadyLoaded = $false
        }
    }
}

function Initialize-CountdownMemoryAssemblyLoaderType {
    $source = @'
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;

public static class CountdownMemoryAssemblyLoader
{
    private static readonly ConcurrentDictionary<string, byte> SiblingDirectories =
        new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Assembly> LoadedByPath =
        new ConcurrentDictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
    private static readonly object HookLock = new object();
    private static bool _hooked;

    [ThreadStatic]
    private static bool _resolving;

    public static Assembly LoadFromMemory(string path, bool resolveSiblings)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("找不到待加载的程序集：" + fullPath, fullPath);
        }

        if (resolveSiblings)
        {
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                SiblingDirectories.TryAdd(dir, 0);
                EnsureResolveHook();
            }
        }

        return LoadedByPath.GetOrAdd(fullPath, p => Assembly.Load(File.ReadAllBytes(p)));
    }

    private static void EnsureResolveHook()
    {
        if (_hooked) return;
        lock (HookLock)
        {
            if (_hooked) return;
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            _hooked = true;
        }
    }

    private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
    {
        if (_resolving || string.IsNullOrWhiteSpace(args.Name)) return null;
        string simpleName;
        try
        {
            simpleName = new AssemblyName(args.Name).Name;
        }
        catch
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(simpleName) ||
            simpleName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        _resolving = true;
        try
        {
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                {
                    return loaded;
                }
            }

            string fileName = simpleName + ".dll";
            foreach (var dir in SiblingDirectories.Keys)
            {
                string candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return LoadedByPath.GetOrAdd(candidate, p => Assembly.Load(File.ReadAllBytes(p)));
                }
            }

            return null;
        }
        finally
        {
            _resolving = false;
        }
    }
}
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownMemoryAssemblyLoader') `
        -CacheName 'CountdownMemoryAssemblyLoader' `
        -Source $source
}

function Import-CountdownAssemblyFromMemory {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $Path,
        [switch] $ResolveSiblings
    )

    if (-not $ResolveSiblings) {
        $fullPath = [System.IO.Path]::GetFullPath($Path)
        if (-not [System.IO.File]::Exists($fullPath)) {
            throw "找不到待加载的程序集：$fullPath"
        }
        return [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($fullPath))
    }

    Initialize-CountdownMemoryAssemblyLoaderType
    return [CountdownMemoryAssemblyLoader]::LoadFromMemory($Path, $true)
}

function Get-CountdownFileSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $LiteralPath
    )

    $stream = [System.IO.File]::Open($LiteralPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        return [System.Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($stream))
    }
    finally {
        $stream.Dispose()
    }
}

function Initialize-CountdownNativeFileHashType {
    $source = @'
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

public sealed class CountdownFileSha256Entry
{
    public string Path { get; }
    public string RelativePath { get; }
    public string Sha256 { get; }

    public CountdownFileSha256Entry(string path, string relativePath, string sha256)
    {
        Path = path;
        RelativePath = relativePath;
        Sha256 = sha256;
    }
}

public static class CountdownNativeFileHash
{
    public static CountdownFileSha256Entry[] ComputeSha256(
        string[] paths,
        string baseDirectory,
        string prefix,
        int maxDegree,
        bool allowMissing)
    {
        if (paths == null || paths.Length == 0)
        {
            return Array.Empty<CountdownFileSha256Entry>();
        }

        var results = new CountdownFileSha256Entry[paths.Length];
        int degree = Math.Max(1, Math.Min(maxDegree, paths.Length));
        bool computeRelative = !string.IsNullOrEmpty(baseDirectory);
        string safePrefix = prefix ?? string.Empty;

        Action<int> work = i =>
        {
            string fullPath = paths[i];
            string relative = computeRelative
                ? safePrefix + Path.GetRelativePath(baseDirectory, fullPath).Replace('/', '\\')
                : null;
            if (allowMissing && !File.Exists(fullPath))
            {
                results[i] = new CountdownFileSha256Entry(fullPath, relative, null);
                return;
            }
            string sha;
            using (var stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                sha = Convert.ToHexString(SHA256.HashData(stream));
            }
            results[i] = new CountdownFileSha256Entry(fullPath, relative, sha);
        };

        if (degree <= 1 || paths.Length < 24)
        {
            for (int i = 0; i < paths.Length; i++) work(i);
        }
        else
        {
            Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = degree }, work);
        }

        return results;
    }
}
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownFileSha256Entry', 'CountdownNativeFileHash') `
        -CacheName 'CountdownNativeFileHash' `
        -Source $source
}

function Get-CountdownFilesSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $Paths,
        [string] $BaseDirectory,
        [AllowEmptyString()] [string] $Prefix = '',
        [ValidateRange(1, 64)] [int] $MaxDegreeOfParallelism = 4,
        [switch] $AllowMissing
    )

    if ($Paths.Count -eq 0) {
        return
    }

    Initialize-CountdownNativeFileHashType
    $entries = [CountdownNativeFileHash]::ComputeSha256(
        [string[]] $Paths,
        $BaseDirectory,
        $Prefix,
        $MaxDegreeOfParallelism,
        [bool] $AllowMissing)
    foreach ($entry in $entries) {
        $entry
    }
}

function Initialize-CountdownRefusingProxyType {
    $source = @'
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public sealed class CountdownRefusingProxy : IDisposable
{
    private static readonly byte[] ResponseBytes = Encoding.ASCII.GetBytes(
        "HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new CancellationTokenSource();

    public int Port { get; }
    public string ProxyUri => "http://127.0.0.1:" + Port;

    public CountdownRefusingProxy()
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
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownRefusingProxy') `
        -CacheName 'CountdownRefusingProxy' `
        -Source $source
}

function New-CountdownRefusingProxy {
    [CmdletBinding()]
    param()

    Initialize-CountdownRefusingProxyType
    return [CountdownRefusingProxy]::new()
}

function Initialize-CountdownDesktopProbeType {
    $source = @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class CountdownDesktopProbe
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetThreadDesktop(uint threadId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder info, int maxLength, out uint lengthNeeded);

    public static string GetThreadDesktopName()
    {
        IntPtr handle = GetThreadDesktop(GetCurrentThreadId());
        if (handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetThreadDesktop 失败 error=" + Marshal.GetLastWin32Error());
        }
        var builder = new StringBuilder(256);
        uint lengthNeeded;
        if (!GetUserObjectInformationW(handle, 2, builder, builder.Capacity * 2, out lengthNeeded))
        {
            throw new InvalidOperationException("GetUserObjectInformationW 失败 error=" + Marshal.GetLastWin32Error());
        }
        return builder.ToString();
    }
}
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownDesktopProbe') `
        -CacheName 'CountdownDesktopProbe' `
        -Source $source
}

function Get-CountdownCurrentDesktopName {
    [CmdletBinding()]
    param()

    Initialize-CountdownDesktopProbeType
    return [CountdownDesktopProbe]::GetThreadDesktopName()
}

function Test-CountdownIsIsolatedDesktop {
    [CmdletBinding()]
    param(
        [AllowNull()] [AllowEmptyString()] [string] $DesktopName
    )

    $name = if ($PSBoundParameters.ContainsKey('DesktopName')) {
        [string] $DesktopName
    }
    else {
        Get-CountdownCurrentDesktopName
    }
    return ($name -cmatch '^MinminSuiteIso(-[A-Za-z][A-Za-z0-9]*)?$')
}

function Initialize-CountdownIsolatedProcessType {
    $source = @'
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public sealed class CountdownIsolatedProcessHandle : IDisposable
{
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x00000102;

    private IntPtr _desktop;
    private IntPtr _job;
    private IntPtr _process;
    private IntPtr _thread;
    private readonly string _stderrPath;
    private readonly string _diagnosticPrefix;
    private readonly DateTime _deadlineUtc;
    private readonly int _ownerProcessId;
    private readonly string _ownerStartedAtUtc;
    private DateTime _nextCrashScanUtc;
    private bool _exited;
    private int _exitCode;
    private bool _disposed;

    public int ProcessId { get; }

    internal CountdownIsolatedProcessHandle(
        IntPtr desktop,
        IntPtr job,
        IntPtr process,
        IntPtr thread,
        int processId,
        string stderrPath,
        string diagnosticPrefix,
        int timeoutSeconds,
        int ownerProcessId,
        string ownerStartedAtUtc)
    {
        _desktop = desktop;
        _job = job;
        _process = process;
        _thread = thread;
        ProcessId = processId;
        _stderrPath = stderrPath;
        _diagnosticPrefix = string.IsNullOrWhiteSpace(diagnosticPrefix) ? "Start-CountdownIsolatedProcess" : diagnosticPrefix;
        _deadlineUtc = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        _ownerProcessId = ownerProcessId;
        _ownerStartedAtUtc = ownerStartedAtUtc;
        _nextCrashScanUtc = DateTime.UtcNow.AddSeconds(1);
    }

    public bool HasExited
    {
        get
        {
            if (_exited || _disposed || _process == IntPtr.Zero) return true;
            if (CountdownIsolatedProcessRunner.WaitForSingleObject(_process, 0) == WaitObject0)
            {
                RecordExitCode();
                return true;
            }
            PollOwnerTimeoutAndCrashDialogs();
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
        if (_process != IntPtr.Zero && CountdownIsolatedProcessRunner.GetExitCodeProcess(_process, out code))
        {
            _exitCode = unchecked((int)code);
        }
        _exited = true;
    }

    private void TerminateJobWithCode(uint code)
    {
        if (_job != IntPtr.Zero)
        {
            CountdownIsolatedProcessRunner.TerminateJobObject(_job, code);
        }
        else if (_process != IntPtr.Zero)
        {
            CountdownIsolatedProcessRunner.TerminateProcess(_process, code);
        }
        if (_process != IntPtr.Zero)
        {
            CountdownIsolatedProcessRunner.WaitForSingleObject(_process, 5000);
        }
        _exitCode = unchecked((int)code);
        _exited = true;
    }

    private void PollOwnerTimeoutAndCrashDialogs()
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return;
        if (!CountdownIsolatedProcessRunner.IsOwnerAlive(_ownerProcessId, _ownerStartedAtUtc))
        {
            TerminateJobWithCode(125);
            return;
        }
        var now = DateTime.UtcNow;
        if (now >= _deadlineUtc)
        {
            TerminateJobWithCode(124);
            return;
        }
        if (now >= _nextCrashScanUtc)
        {
            _nextCrashScanUtc = now.AddSeconds(1);
            CountdownIsolatedProcessRunner.TerminateCrashDialogOwners(_desktop, _job, _stderrPath, _diagnosticPrefix);
        }
    }

    public bool WaitForExit(int timeoutMilliseconds)
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return true;
        var endUtc = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMilliseconds));
        while (true)
        {
            PollOwnerTimeoutAndCrashDialogs();
            if (_exited) return true;
            var remainingCallMs = (int)Math.Ceiling((endUtc - DateTime.UtcNow).TotalMilliseconds);
            var remainingDeadlineMs = (int)Math.Ceiling((_deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
            var bounded = Math.Min(remainingCallMs, Math.Max(0, remainingDeadlineMs));
            var slice = (uint)Math.Max(0, Math.Min(250, bounded));
            var wait = CountdownIsolatedProcessRunner.WaitForSingleObject(_process, slice);
            if (wait == WaitObject0)
            {
                RecordExitCode();
                return true;
            }
            if (wait != WaitTimeout)
            {
                throw new InvalidOperationException("WaitForSingleObject 失败 error=" + Marshal.GetLastWin32Error());
            }
            PollOwnerTimeoutAndCrashDialogs();
            if (_exited) return true;
            if (DateTime.UtcNow >= endUtc) return false;
        }
    }

    public void WaitForExit()
    {
        if (_exited || _disposed || _process == IntPtr.Zero) return;
        while (!_exited)
        {
            PollOwnerTimeoutAndCrashDialogs();
            if (_exited) return;
            var remainingMs = (int)Math.Ceiling((_deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
            var slice = (uint)Math.Max(1, Math.Min(250, remainingMs));
            var wait = CountdownIsolatedProcessRunner.WaitForSingleObject(_process, slice);
            if (wait == WaitObject0)
            {
                RecordExitCode();
                return;
            }
            if (wait != WaitTimeout)
            {
                throw new InvalidOperationException("WaitForSingleObject 失败 error=" + Marshal.GetLastWin32Error());
            }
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
            CountdownIsolatedProcessRunner.TerminateJobObject(_job, 1);
        }
        if (_process != IntPtr.Zero)
        {
            CountdownIsolatedProcessRunner.TerminateProcess(_process, 1);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_process != IntPtr.Zero) { CountdownIsolatedProcessRunner.CloseHandle(_process); _process = IntPtr.Zero; }
        if (_thread != IntPtr.Zero) { CountdownIsolatedProcessRunner.CloseHandle(_thread); _thread = IntPtr.Zero; }
        if (_job != IntPtr.Zero) { CountdownIsolatedProcessRunner.CloseHandle(_job); _job = IntPtr.Zero; }
        if (_desktop != IntPtr.Zero) { CountdownIsolatedProcessRunner.CloseDesktop(_desktop); _desktop = IntPtr.Zero; }
    }
}

public static class CountdownIsolatedProcessRunner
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

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    private static string ReadClassName(IntPtr window)
    {
        var buffer = new StringBuilder(256);
        GetClassNameW(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    // 跨进程读标题与静态文本不向目标线程发消息，崩溃进程不响应也不会卡住这里。
    private static string ReadWindowText(IntPtr window)
    {
        var buffer = new StringBuilder(1024);
        GetWindowTextW(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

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

    internal static bool IsOwnerAlive(int ownerProcessId, string ownerStartedAtUtc)
    {
        if (ownerProcessId <= 0 || string.IsNullOrWhiteSpace(ownerStartedAtUtc)) return true;
        try
        {
            using (var owner = Process.GetProcessById(ownerProcessId))
            {
                if (owner.HasExited) return false;
                var expected = DateTime.Parse(ownerStartedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
                return owner.StartTime.ToUniversalTime().Ticks == expected.Ticks;
            }
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private static bool IsWerFaultImage(IntPtr processHandle)
    {
        var buffer = new StringBuilder(1024);
        uint size = (uint)buffer.Capacity;
        if (!QueryFullProcessImageNameW(processHandle, 0, buffer, ref size)) return false;
        var fileName = Path.GetFileName(buffer.ToString(0, (int)size));
        return string.Equals(fileName, "WerFault.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, "WerFaultSecure.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCrashDialogTitle(string title)
    {
        if (string.IsNullOrEmpty(title)) return false;
        return title.EndsWith(" has stopped working", StringComparison.Ordinal) ||
            title.IndexOf("已停止工作", StringComparison.Ordinal) >= 0 ||
            title.IndexOf("Assertion Failed", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void AppendDiagnosticLine(string stderrPath, string line)
    {
        if (string.IsNullOrWhiteSpace(stderrPath)) return;
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(line);
            using (var stream = new FileStream(stderrPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
        }
        catch { }
    }

    // 崩溃对话框在隔离桌面上永远等不到点击，进程已崩溃却会挂到阶段超时。来源不止 WER：
    // 输入法等注入的第三方崩溃处理器（如 CrashRpt 在 CrashSender.exe 缺失时）或断言框也弹同类对话框，
    // 只处理本 job 内进程，以免同名桌面上别的运行被误杀。
    internal static void TerminateCrashDialogOwners(IntPtr desktop, IntPtr job, string stderrPath, string diagnosticPrefix)
    {
        if (desktop == IntPtr.Zero || job == IntPtr.Zero) return;
        var candidates = new List<Tuple<uint, string, bool>>();
        EnumDesktopWindows(desktop, (window, unused) =>
        {
            if (!IsWindowVisible(window)) return true;
            var className = ReadClassName(window);
            var title = ReadWindowText(window);
            bool titleMatch = className == "#32770" && IsCrashDialogTitle(title);
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            if (!titleMatch && className != "#32770") return true;
            var body = new List<string>();
            EnumChildWindows(window, (child, unusedChild) =>
            {
                if (ReadClassName(child) == "Static")
                {
                    var text = ReadWindowText(child);
                    if (text.Length > 0) body.Add(text);
                }
                return true;
            }, IntPtr.Zero);
            candidates.Add(Tuple.Create(processId, "标题=\"" + title + "\" 正文=\"" + string.Join(" | ", body) + "\"", titleMatch));
            return true;
        }, IntPtr.Zero);

        foreach (var candidate in candidates)
        {
            IntPtr process = OpenProcess(ProcessTerminate | ProcessQueryLimitedInformation | Synchronize, false, candidate.Item1);
            if (process == IntPtr.Zero) continue;
            try
            {
                bool inJob;
                if (!IsProcessInJob(process, job, out inJob) || !inJob) continue;
                if (!candidate.Item3 && !IsWerFaultImage(process)) continue;
                if (!TerminateProcess(process, CrashDialogExitCode)) continue;
                WaitForSingleObject(process, 5000);
                var line = "[" + diagnosticPrefix + "] 隔离桌面出现崩溃对话框，已以退出码 " + CrashDialogExitCode +
                    " 结束 pid=" + candidate.Item1 + "：" + candidate.Item2 + "\r\n";
                AppendDiagnosticLine(stderrPath, line);
            }
            finally
            {
                CloseHandle(process);
            }
        }
    }

    public static CountdownIsolatedProcessHandle Start(
        string desktopName,
        string filePath,
        string[] argumentList,
        string workingDirectory,
        string stdoutPath,
        string stderrPath,
        IDictionary environmentOverrides,
        int timeoutSeconds,
        string identityPath,
        int ownerProcessId,
        string ownerStartedAtUtc,
        string diagnosticPrefix)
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

            bool created;
            if (environmentOverrides != null && environmentOverrides.Count > 0)
            {
                var envBytes = BuildEnvironmentBlock(environmentOverrides);
                var envHandle = GCHandle.Alloc(envBytes, GCHandleType.Pinned);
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
            }
            else
            {
                created = CreateProcessW(
                    filePath,
                    mutableCommandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    BelowNormalPriorityClass | CreateUnicodeEnvironment | CreateSuspended,
                    IntPtr.Zero,
                    workingDirectory,
                    startup,
                    info);
            }

            if (!created)
            {
                throw new InvalidOperationException("CreateProcessW 失败: " + filePath + " error=" + Marshal.GetLastWin32Error());
            }
            if (!AssignProcessToJobObject(job, info.Process))
            {
                throw new InvalidOperationException("AssignProcessToJobObject 失败 error=" + Marshal.GetLastWin32Error());
            }
            if (!string.IsNullOrWhiteSpace(identityPath))
            {
                DateTime started;
                using (var startedProc = Process.GetProcessById(info.ProcessId))
                {
                    started = startedProc.StartTime.ToUniversalTime();
                }
                var identityJson = "{\"ProcessId\":" + info.ProcessId + ",\"StartedAtUtc\":\"" + started.ToString("o") + "\"}";
                var identityTempPath = identityPath + ".tmp-" + Guid.NewGuid().ToString("N");
                File.WriteAllText(identityTempPath, identityJson, new UTF8Encoding(false));
                File.Move(identityTempPath, identityPath, true);
            }
            if (ResumeThread(info.Thread) == 0xFFFFFFFF)
            {
                throw new InvalidOperationException("ResumeThread 失败 error=" + Marshal.GetLastWin32Error());
            }

            var result = new CountdownIsolatedProcessHandle(
                desktop,
                job,
                info.Process,
                info.Thread,
                info.ProcessId,
                stderrPath,
                diagnosticPrefix,
                timeoutSeconds,
                ownerProcessId,
                ownerStartedAtUtc);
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
                    if (info.Process != IntPtr.Zero)
                    {
                        TerminateProcess(info.Process, 1);
                        WaitForSingleObject(info.Process, 5000);
                        CloseHandle(info.Process);
                    }
                    if (info.Thread != IntPtr.Zero) CloseHandle(info.Thread);
                }
                if (job != IntPtr.Zero) CloseHandle(job);
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
            }
        }
    }

    public static int Run(
        string desktopName,
        string filePath,
        string[] argumentList,
        string workingDirectory,
        string stdoutPath,
        string stderrPath,
        IDictionary environmentOverrides,
        int timeoutSeconds,
        string identityPath,
        int ownerProcessId,
        string ownerStartedAtUtc,
        string diagnosticPrefix)
    {
        using (var handle = Start(
            desktopName,
            filePath,
            argumentList,
            workingDirectory,
            stdoutPath,
            stderrPath,
            environmentOverrides,
            timeoutSeconds,
            identityPath,
            ownerProcessId,
            ownerStartedAtUtc,
            diagnosticPrefix))
        {
            handle.WaitForExit();
            return handle.ExitCode;
        }
    }
}
'@
    Import-CountdownCachedCSharpType `
        -TypeNames @('CountdownIsolatedProcessHandle', 'CountdownIsolatedProcessRunner') `
        -CacheName 'CountdownIsolatedProcess' `
        -Source $source
}

function Start-CountdownIsolatedProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [string[]] $ArgumentList = @(),
        [Parameter(Mandatory)] [string] $WorkingDirectory,
        [Parameter(Mandatory)] [string] $StdoutPath,
        [Parameter(Mandatory)] [string] $StderrPath,
        [string] $DesktopName = 'MinminSuiteIso',
        [ValidateRange(1, 86400)] [int] $TimeoutSeconds = 1800,
        [System.Collections.IDictionary] $EnvironmentVariables,
        [string] $ProcessIdentityPath,
        [int] $OwnerProcessId = 0,
        [string] $OwnerStartedAtUtc,
        [string] $DiagnosticPrefix = 'Start-CountdownIsolatedProcess',
        [switch] $Wait
    )

    Initialize-CountdownIsolatedProcessType

    if ($Wait) {
        return [CountdownIsolatedProcessRunner]::Run(
            $DesktopName,
            $FilePath,
            [string[]] $ArgumentList,
            $WorkingDirectory,
            $StdoutPath,
            $StderrPath,
            $EnvironmentVariables,
            $TimeoutSeconds,
            $ProcessIdentityPath,
            $OwnerProcessId,
            $OwnerStartedAtUtc,
            $DiagnosticPrefix)
    }

    return [CountdownIsolatedProcessRunner]::Start(
        $DesktopName,
        $FilePath,
        [string[]] $ArgumentList,
        $WorkingDirectory,
        $StdoutPath,
        $StderrPath,
        $EnvironmentVariables,
        $TimeoutSeconds,
        $ProcessIdentityPath,
        $OwnerProcessId,
        $OwnerStartedAtUtc,
        $DiagnosticPrefix)
}

Export-ModuleMember -Function @(
    'Import-CountdownCachedCSharpType',
    'Import-CountdownAssemblyFromMemory',
    'Get-CountdownFileSha256',
    'Get-CountdownFilesSha256',
    'New-CountdownRefusingProxy',
    'Get-CountdownCurrentDesktopName',
    'Test-CountdownIsIsolatedDesktop',
    'Start-CountdownIsolatedProcess'
)
