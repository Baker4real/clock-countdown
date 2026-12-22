#requires -Version 7.0

[CmdletBinding()]
param(
    [switch] $ReleaseContractOnly,
    [switch] $ValidationOnly,
    [ValidateSet('', 'Validation', 'InstallerValidation', 'DeployEntry', 'RealInstallCheck', 'DeployAndValidation', 'RealInstallCheckAndValidation', 'RealInstallCheckAndDeployEntry', 'CoreHeavyWorker', 'CoreAuxAndRealExe', 'InstallerRealExe', 'InstallStatusAndValidation', 'InstallerFakePorts')]
    [string] $Segment = ''
)

# CI 环境检测
$isCIEnvironment = $env:GITHUB_ACTIONS -eq 'true' -or $env:CI -eq 'true'

$ErrorActionPreference = 'Stop'
# Native validation children emit UTF-8; decoding with Windows' cached 936
# code page can consume the closing JSON quote after a Chinese path.
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
if ([string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
    Import-Module (Join-Path $PSScriptRoot 'tools\Countdown.BuildPreflight.psm1') -Force
    $env:DOTNET_ROOT = Split-Path -Parent (Resolve-CountdownBuildDotnet -RepositoryRoot $PSScriptRoot).Path
}

# #126 分段计时插桩：计时行只走 stderr，保持 stdout 单一 JSON 报告契约
# （Countdown.Validation.psm1 的 Invoke-CountdownValidationProcess 严格解析整个 stdout）。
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

Import-Module (Join-Path $PSScriptRoot 'Countdown.ReleaseContract.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.Validation.psm1') -Force

$failures = [System.Collections.Generic.List[string]]::new()
$script:assertions = 0
function Assert-Equal($Expected, $Actual, [string] $Name) {
    $script:assertions++
    if ($Expected -ne $Actual) {
        $failures.Add("$Name expected=[$Expected] actual=[$Actual]")
    }
}

function Remove-CountdownReleaseContractTestTree {
    param([Parameter(Mandatory)] [string] $Path)

    $resolvedPath = [System.IO.Path]::GetFullPath($Path)
    $expectedParent = [System.IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
    if (-not [string]::Equals(
            [System.IO.Path]::GetDirectoryName($resolvedPath),
            $expectedParent,
            [System.StringComparison]::OrdinalIgnoreCase) -or
        -not [System.IO.Path]::GetFileName($resolvedPath).StartsWith(
            'release-contract-test-',
            [System.StringComparison]::Ordinal)) {
        throw "拒绝清理未受管的发布契约测试目录：$resolvedPath"
    }
    if (-not (Test-Path -LiteralPath $resolvedPath -PathType Container)) {
        return
    }

    foreach ($file in [System.IO.Directory]::EnumerateFiles($resolvedPath, '*', [System.IO.SearchOption]::AllDirectories)) {
        try { [System.IO.File]::SetAttributes($file, [System.IO.FileAttributes]::Normal) } catch { }
    }
    [System.IO.Directory]::Delete($resolvedPath, $true)
}

function Remove-CountdownIsolatedTestTree {
    param(
        [Parameter(Mandatory)] [string] $Path,
        [Parameter(Mandatory)] [string] $AllowedRoot
    )

    $resolvedPath = [System.IO.Path]::GetFullPath($Path)
    $resolvedRoot = [System.IO.Path]::GetFullPath($AllowedRoot).TrimEnd('\') + '\'
    if (-not $resolvedPath.StartsWith($resolvedRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝清理隔离测试根目录之外的路径：$resolvedPath"
    }
    if (-not (Test-Path -LiteralPath $resolvedPath -PathType Container)) {
        return
    }

    foreach ($file in [System.IO.Directory]::EnumerateFiles($resolvedPath, '*', [System.IO.SearchOption]::AllDirectories)) {
        try { [System.IO.File]::SetAttributes($file, [System.IO.FileAttributes]::Normal) } catch { }
    }
    [System.IO.Directory]::Delete($resolvedPath, $true)
}

# 等线程作业结束、取回输出再移除。不用 Receive-Job -Wait -AutoRemoveJob：作业恰在它等待时结束，它会移除两次，第二次报
# “作业不存在”（本机 pwsh 7.6.9 实测 200 次里 4 次）；先 Wait-Job 再取回、移除没有这个竞态。
function Receive-CountdownTestThreadJob {
    param([Parameter(Mandatory)] [System.Management.Automation.Job] $Job)

    [void] (Wait-Job -Job $Job)
    try { Receive-Job -Job $Job }
    finally { Remove-Job -Job $Job -Force }
}

# 另一个运行持有全机安装锁：另一个线程取得测试自己的锁名并一直持有，直到 Stop-CountdownTestLockHolder 放开。
# 安装锁按线程归属，同一线程再取会重入成功，所以持有者与探测都在别的线程里。
function Start-CountdownTestLockHolder {
    param([Parameter(Mandatory)] [string] $Name)

    $held = [System.Threading.ManualResetEventSlim]::new($false)
    $release = [System.Threading.ManualResetEventSlim]::new($false)
    $job = Start-ThreadJob -ArgumentList $Name, $held, $release -ScriptBlock {
        param($Name, $Held, $Release)
        $mutex = [System.Threading.Mutex]::new($false, $Name)
        try {
            [void] $mutex.WaitOne()
            $Held.Set()
            [void] $Release.Wait(120000)
            $mutex.ReleaseMutex()
        }
        finally { $mutex.Dispose() }
    }
    if (-not $held.Wait(30000)) { throw "另一个线程 30 秒内没能取得锁 $Name。" }
    [pscustomobject]@{ Job = $job; Release = $release }
}

function Stop-CountdownTestLockHolder {
    param([Parameter(Mandatory)] [object] $Holder)

    $Holder.Release.Set()
    [void] (Receive-CountdownTestThreadJob -Job $Holder.Job)
}

# 从另一个线程试取一次锁（不等待），取到就马上放开：返回锁此刻是否空闲。
function Test-CountdownTestLockFree {
    param([Parameter(Mandatory)] [string] $Name)

    $job = Start-ThreadJob -ArgumentList $Name -ScriptBlock {
        param($Name)
        $mutex = [System.Threading.Mutex]::new($false, $Name)
        try {
            $acquired = try { $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $true }
            if ($acquired) { $mutex.ReleaseMutex() }
            $acquired
        }
        finally { $mutex.Dispose() }
    }
    [bool] (Receive-CountdownTestThreadJob -Job $job)
}

function Get-CountdownValidationSettingsArtifactPaths {
    param([Parameter(Mandatory)] [string] $SettingsPath)

    @(
        $SettingsPath,
        "$SettingsPath.tmp",
        "$SettingsPath.backup1",
        "$SettingsPath.backup1.tmp",
        "$SettingsPath.backup1.rollback",
        "$SettingsPath.backup2",
        "$SettingsPath.backup2.tmp",
        "$SettingsPath.backup2.rollback"
    )
}

function Remove-CountdownValidationSettingsArtifactFixture {
    param([Parameter(Mandatory)] [string] $SettingsPath)

    foreach ($path in Get-CountdownValidationSettingsArtifactPaths -SettingsPath $SettingsPath) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            Remove-Item -LiteralPath $path -Force
        }
    }
    foreach ($path in Get-CountdownValidationSettingsArtifactPaths -SettingsPath $SettingsPath) {
        if (Test-Path -LiteralPath $path -PathType Container) {
            Remove-Item -LiteralPath $path -Force
        }
    }
}

Write-TestSegmentTiming -Name 'Setup'
if (-not [string]::IsNullOrWhiteSpace($Segment)) {
    switch ($Segment) {
        'DeployAndValidation' {
            # DeployEntry 先于 Validation 执行：把 Validation 的两次 dotnet publish 错开 SourceValidation 起步 0-24s 弹层窗口。
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.DeployEntry.ps1')
            Write-TestSegmentTiming -Name 'DeployEntry'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Validation.ps1')
            Write-TestSegmentTiming -Name 'Validation'
        }
        'RealInstallCheckAndValidation' {
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.RealInstallCheck.ps1')
            Write-TestSegmentTiming -Name 'RealInstallCheck'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Validation.ps1')
            Write-TestSegmentTiming -Name 'Validation'
        }
        'DeployEntry' {
            $prevSegConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
            try {
                $env:COUNTDOWN_CORE_CONCURRENCY = '1'
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.DeployEntry.ps1')
                Write-TestSegmentTiming -Name 'DeployEntry'
            }
            finally {
                if ($null -eq $prevSegConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
                else { $env:COUNTDOWN_CORE_CONCURRENCY = $prevSegConcurrency }
            }
        }
        'RealInstallCheck' {
            $prevSegConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
            try {
                $env:COUNTDOWN_CORE_CONCURRENCY = '1'
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.RealInstallCheck.ps1')
                Write-TestSegmentTiming -Name 'RealInstallCheck'
            }
            finally {
                if ($null -eq $prevSegConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
                else { $env:COUNTDOWN_CORE_CONCURRENCY = $prevSegConcurrency }
            }
        }
        'RealInstallCheckAndDeployEntry' {
            $prevSegConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
            try {
                $env:COUNTDOWN_CORE_CONCURRENCY = '1'
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.DeployEntry.ps1')
                Write-TestSegmentTiming -Name 'DeployEntry'
                $env:COUNTDOWN_CORE_CONCURRENCY = '2'
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.RealInstallCheck.ps1')
                Write-TestSegmentTiming -Name 'RealInstallCheck'
            }
            finally {
                if ($null -eq $prevSegConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
                else { $env:COUNTDOWN_CORE_CONCURRENCY = $prevSegConcurrency }
            }
        }
        'CoreHeavyWorker' {
            # 与重型 WPF 同轮并发时的唯一配对子进程（全程 COUNTDOWN_CORE_CONCURRENCY=1，零嵌套扇出，纯小文件零 WPF）：
            # 仅在主进程完成 InstallerFakePorts（即 ApplicationValidation 尾段基本收口）后拉起，单路跑完 MainDomain + DeployEntry，
            # 避免 ApplicationValidation 尾段出现额外重 IO 与 Defender 扫描竞争。
            $prevWorkerConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
            $env:COUNTDOWN_CORE_CONCURRENCY = '1'
            try {
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.MainDomain.ps1')
                Write-TestSegmentTiming -Name 'MainDomain'
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.DeployEntry.ps1')
                Write-TestSegmentTiming -Name 'DeployEntry'
            }
            finally {
                if ($null -eq $prevWorkerConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
                else { $env:COUNTDOWN_CORE_CONCURRENCY = $prevWorkerConcurrency }
            }
        }
        'CoreAuxAndRealExe' {
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.ReleaseContract.ps1')
            Write-TestSegmentTiming -Name 'ReleaseContract'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.MainDomain.ps1')
            Write-TestSegmentTiming -Name 'MainDomain'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallStatus.ps1')
            Write-TestSegmentTiming -Name 'InstallStatus'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallerValidation.ps1')
            Write-TestSegmentTiming -Name 'InstallerValidation'
            $script:InstallerSegmentMode = 'RealExeOnly'
            try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
            finally { $script:InstallerSegmentMode = 'All' }
            Write-TestSegmentTiming -Name 'InstallerRealExe'
        }
        'InstallerRealExe' {
            $script:InstallerSegmentMode = 'RealExeOnly'
            try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
            finally { $script:InstallerSegmentMode = 'All' }
            Write-TestSegmentTiming -Name 'InstallerRealExe'
        }
        'InstallStatusAndValidation' {
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallStatus.ps1')
            Write-TestSegmentTiming -Name 'InstallStatus'
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallerValidation.ps1')
            Write-TestSegmentTiming -Name 'InstallerValidation'
        }
        'InstallerFakePorts' {
            $script:InstallerSegmentMode = 'FakePortsOnly'
            try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
            finally { $script:InstallerSegmentMode = 'All' }
            Write-TestSegmentTiming -Name 'InstallerFakePorts'
        }
        default {
            . (Join-Path $PSScriptRoot "Countdown.Core.Tests.$Segment.ps1")
            Write-TestSegmentTiming -Name $Segment
        }
    }
    Write-TestSegmentTotal
    $segmentJson = [pscustomobject]@{
        Segment = $Segment
        Passed = $script:assertions
        Failed = $failures.Count
        Failures = @($failures)
    } | ConvertTo-Json -Depth 6 -Compress
    Write-Output "CORE_SEGMENT_RESULT=$segmentJson"
    exit $(if ($failures.Count -gt 0) { 1 } else { 0 })
}

if ($ValidationOnly) {
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Validation.ps1')
    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { Write-Error $_ }
        exit 1
    }
    Write-TestSegmentTiming -Name 'Validation'
    Write-TestSegmentTotal
    [pscustomobject]@{ Passed = $script:assertions; Failed = 0; Scope = 'Validation' } | ConvertTo-Json
    exit 0
}

if ($ReleaseContractOnly) {
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.ReleaseContract.ps1')
    Write-TestSegmentTiming -Name 'ReleaseContract'
    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { Write-Error $_ }
        exit 1
    }
    Write-TestSegmentTotal
    [pscustomobject]@{ Passed = $script:assertions; Failed = 0; Scope = 'ReleaseContract' } | ConvertTo-Json
    exit 0
}

# 完整 Core：将相互隔离的分段均衡拆成并发（默认 4 路；与重型 WPF 阶段并发运行时由 COUNTDOWN_CORE_CONCURRENCY=2 限流为 2 路）。
# 主进程跑 Installer 假端口 + SourceContracts，子进程分别跑 RealInstallCheck、Validation+DeployEntry、
# ReleaseContract+MainDomain+InstallStatus+InstallerValidation+InstallerRealExe。
# 每路使用独立临时目录、独立安装锁名和独立模块作用域，全部断言计数与失败明细回并到同一终态报告。
$corePwsh = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$coreUtf8 = [System.Text.UTF8Encoding]::new($false)
$coreMaxConcurrency = 4
if (-not [string]::IsNullOrWhiteSpace($env:COUNTDOWN_CORE_CONCURRENCY)) {
    $parsedCoreConcurrency = 0
    if ([int]::TryParse($env:COUNTDOWN_CORE_CONCURRENCY, [ref] $parsedCoreConcurrency) -and $parsedCoreConcurrency -ge 1) {
        $coreMaxConcurrency = $parsedCoreConcurrency
    }
}
if ($coreMaxConcurrency -eq 1) {
    # 显式单进程顺序模式：零子进程启动与零 Roslyn Add-Type 重复编译，DeployEntry 置尾。
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.SourceContracts.ps1')
    Write-TestSegmentTiming -Name 'SourceContracts'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.ReleaseContract.ps1')
    Write-TestSegmentTiming -Name 'ReleaseContract'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.MainDomain.ps1')
    Write-TestSegmentTiming -Name 'MainDomain'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallStatus.ps1')
    Write-TestSegmentTiming -Name 'InstallStatus'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallerValidation.ps1')
    Write-TestSegmentTiming -Name 'InstallerValidation'
    $script:InstallerSegmentMode = 'All'
    $script:SkipRealInstallCheckInInstaller = $true
    try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
    finally { $script:SkipRealInstallCheckInInstaller = $false }
    Write-TestSegmentTiming -Name 'Installer'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.RealInstallCheck.ps1')
    Write-TestSegmentTiming -Name 'RealInstallCheck'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Validation.ps1')
    Write-TestSegmentTiming -Name 'Validation'
    . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.DeployEntry.ps1')
    Write-TestSegmentTiming -Name 'DeployEntry'
    Write-TestSegmentTotal
    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
        exit 1
    }

    $beijingNow = [System.TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow, 'China Standard Time')
    [pscustomobject]@{ Passed = $script:assertions; Failed = 0; TimeZone = $beijingNow.Offset.ToString() } | ConvertTo-Json
    exit 0
}
$coreOverlapWpfMode = $coreMaxConcurrency -le 2
$maxActiveChildWorkers = if ($coreOverlapWpfMode) { 0 } else { $coreMaxConcurrency - 1 }
$pendingSegmentQueue = [System.Collections.Generic.Queue[string]]::new()
if ($coreOverlapWpfMode) {
    # 与重型 WPF（SourceValidation/CSharp）并行时的门禁协同严格单路零子进程模式：
    # 全程无嵌套子 worker，把多余 CPU 核完整留给 4 分片 CSharp 阶段，避免低余量主机上 >6 路争核导致帧预算抖动。
}
else {
    foreach ($segmentName in @('CoreAuxAndRealExe', 'DeployEntry', 'Validation', 'RealInstallCheck')) {
        $pendingSegmentQueue.Enqueue($segmentName)
    }
}
$parallelWorkers = [System.Collections.Generic.List[object]]::new()
$activeWorkers = [System.Collections.Generic.List[object]]::new()

function Start-CoreSegmentWorker {
    param([Parameter(Mandatory)] [string] $SegmentName)
    $psi = [System.Diagnostics.ProcessStartInfo]::new($corePwsh)
    $psi.WorkingDirectory = $PSScriptRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $coreUtf8
    $psi.StandardErrorEncoding = $coreUtf8
    foreach ($arg in @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath, '-Segment', $SegmentName)) {
        [void] $psi.ArgumentList.Add($arg)
    }
    $proc = [System.Diagnostics.Process]::new()
    $proc.StartInfo = $psi
    if (-not $proc.Start()) {
        $proc.Dispose()
        throw "无法启动 Core 并发分段 $SegmentName。"
    }
    $worker = [pscustomobject]@{
        Name = $SegmentName
        Process = $proc
        StdoutTask = $proc.StandardOutput.ReadToEndAsync()
        StderrTask = $proc.StandardError.ReadToEndAsync()
        Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        Collected = $false
    }
    $parallelWorkers.Add($worker)
    $activeWorkers.Add($worker)
}

function Collect-CoreSegmentWorker {
    param([Parameter(Mandatory)] [object] $Worker)
    if ($Worker.Collected) { return }
    $Worker.Process.WaitForExit()
    $Worker.Stopwatch.Stop()
    $Worker.Collected = $true
    $stdout = $Worker.StdoutTask.GetAwaiter().GetResult()
    $stderr = $Worker.StderrTask.GetAwaiter().GetResult()
    if (-not [string]::IsNullOrWhiteSpace($stderr)) {
        [Console]::Error.WriteLine(("[parallel-core:{0}]`n{1}" -f $Worker.Name, $stderr.TrimEnd()))
    }
    [Console]::Error.WriteLine(
        ('[test-segment] name={0}Parallel seconds={1:F3}' -f $Worker.Name, $Worker.Stopwatch.Elapsed.TotalSeconds))
    $jsonLine = @($stdout -split "`r?`n" | Where-Object { $_.StartsWith('CORE_SEGMENT_RESULT=', [System.StringComparison]::Ordinal) } | Select-Object -Last 1)
    if ($jsonLine.Count -ne 1) {
        $failures.Add("Core 并发分段 $($Worker.Name) 未产出结构化 JSON 结果（exit=$($Worker.Process.ExitCode)）：$($stdout.Trim()) $($stderr.Trim())")
        return
    }
    $segmentReport = $jsonLine[0].Substring('CORE_SEGMENT_RESULT='.Length) | ConvertFrom-Json -Depth 6
    $script:assertions += [int] $segmentReport.Passed
    foreach ($segmentFailure in @($segmentReport.Failures)) {
        $failures.Add("[$($Worker.Name)] $segmentFailure")
    }
    if ($Worker.Process.ExitCode -ne 0 -and @($segmentReport.Failures).Count -eq 0) {
        $failures.Add("Core 并发分段 $($Worker.Name) 退出码非零（$($Worker.Process.ExitCode)）：$($stderr.Trim())")
    }
}

function Pump-CoreSegmentWorkers {
    for ($idx = $activeWorkers.Count - 1; $idx -ge 0; $idx--) {
        if ($activeWorkers[$idx].Process.HasExited) {
            $finished = $activeWorkers[$idx]
            $activeWorkers.RemoveAt($idx)
            Collect-CoreSegmentWorker -Worker $finished
        }
    }
    while ($activeWorkers.Count -lt $maxActiveChildWorkers -and $pendingSegmentQueue.Count -gt 0) {
        Start-CoreSegmentWorker -SegmentName $pendingSegmentQueue.Dequeue()
    }
}

try {
    Pump-CoreSegmentWorkers

    if ($coreOverlapWpfMode) {
        # 严格门禁保护 + 护航后双路收口：
        # 1) SV 门禁前仅运行 0.1s 零子进程 SourceContracts，随后零 CPU 等 SV 跨过门禁，避免拉慢 SV 门禁；
        # 2) SV 跨过门禁后在 SV 尾段依次跑 ReleaseContract + Validation + MainDomain + InstallStatus，落盘 CORE_PRE_CSHARP_DONE；
        # 3) CSharp 弹层门禁期零 CPU 让行；
        # 4) CSharp 跨过门禁后主进程先单路跑 InstallerFakePorts（护航 AppVal 尾段）+ InstallerValidation（护航 Shard 2/3 头部敏感窗），
        #    护航窗结束后派生唯一子进程 RealInstallCheckAndDeployEntry（DeployEntry 单路 + RealInstallCheck 2 路），
        #    主进程同步完成 InstallerRealExe，确保 Core + InstallValidate 早于 CSharp 收口。
        $previousNestedConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
        $env:COUNTDOWN_CORE_CONCURRENCY = '1'
        try {
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.SourceContracts.ps1')
            Write-TestSegmentTiming -Name 'SourceContracts'

            $svMainDoneFile = $env:MINMIN_SUITE_SV_POPUPS_DONE_FILE
            if (-not [string]::IsNullOrWhiteSpace($svMainDoneFile)) {
                $svMainWait = [System.Diagnostics.Stopwatch]::StartNew()
                while (-not [System.IO.File]::Exists($svMainDoneFile) -and $svMainWait.Elapsed.TotalSeconds -lt 95) {
                    Start-Sleep -Milliseconds 150
                }
            }
            Write-TestSegmentTiming -Name 'WaitSvPopupsGate'

            try {
                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.ReleaseContract.ps1')
                Write-TestSegmentTiming -Name 'ReleaseContract'

                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Validation.ps1')
                Write-TestSegmentTiming -Name 'Validation'

                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.MainDomain.ps1')
                Write-TestSegmentTiming -Name 'MainDomain'

                . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallStatus.ps1')
                Write-TestSegmentTiming -Name 'InstallStatus'
            }
            finally {
                if (-not [string]::IsNullOrWhiteSpace($env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE)) {
                    try { [System.IO.File]::WriteAllText($env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE, 'done') } catch { }
                }
            }

            $csDoneFile = $env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE
            if (-not [string]::IsNullOrWhiteSpace($csDoneFile)) {
                $csDeployWait = [System.Diagnostics.Stopwatch]::StartNew()
                while (-not [System.IO.File]::Exists($csDoneFile) -and $csDeployWait.Elapsed.TotalSeconds -lt 180) {
                    Start-Sleep -Milliseconds 150
                }
            }
            Write-TestSegmentTiming -Name 'WaitCSharpPopupsGate'

            $script:InstallerSegmentMode = 'FakePortsOnly'
            try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
            finally { $script:InstallerSegmentMode = 'All' }
            Write-TestSegmentTiming -Name 'InstallerFakePorts'

            # 显式等待 CSharp 跨过 Shard 2/3 低并发护航窗（空闲主机下 InstallerFakePorts 仅 ~35s，
            # 若立即启动 432 文件打包/解压与 Defender 扫描会撞上 Shard 2 #387 的 300ms 弹层打开）。
            $csEscortDoneFile = $env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE
            if (-not [string]::IsNullOrWhiteSpace($csEscortDoneFile)) {
                $csEscortWait = [System.Diagnostics.Stopwatch]::StartNew()
                while (-not [System.IO.File]::Exists($csEscortDoneFile) -and $csEscortWait.Elapsed.TotalSeconds -lt 120) {
                    Start-Sleep -Milliseconds 150
                }
            }
            Write-TestSegmentTiming -Name 'WaitCSharpEscortGate'

            # 护航窗放行后派生唯一子进程 RealInstallCheckAndDeployEntry（先跑纯小文件 DeployEntry，待主进程 InstallerRealExe
            # 基本收口后再跑 2 路 RealInstallCheck），与主进程 InstallerValidation + InstallerRealExe 错峰收口，
            # 既杜绝两路 432 文件拷贝重叠，又确保 Core + InstallValidate 在 CSharp 结束前完成。
            $maxActiveChildWorkers = 1
            $pendingSegmentQueue.Enqueue('RealInstallCheckAndDeployEntry')
            Pump-CoreSegmentWorkers

            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.InstallerValidation.ps1')
            Write-TestSegmentTiming -Name 'InstallerValidation'

            $script:InstallerSegmentMode = 'RealExeOnly'
            try { . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1') }
            finally { $script:InstallerSegmentMode = 'All' }
            Write-TestSegmentTiming -Name 'InstallerRealExe'
        }
        finally {
            if ($null -eq $previousNestedConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
            else { $env:COUNTDOWN_CORE_CONCURRENCY = $previousNestedConcurrency }
        }
    }
    else {
        $script:InstallerSegmentMode = 'FakePortsOnly'
        try {
            . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.Installer.ps1')
        }
        finally {
            $script:InstallerSegmentMode = 'All'
        }
        Write-TestSegmentTiming -Name 'InstallerFakePorts'
        Pump-CoreSegmentWorkers

        . (Join-Path $PSScriptRoot 'Countdown.Core.Tests.SourceContracts.ps1')
        Write-TestSegmentTiming -Name 'SourceContracts'
    }

    # 主进程活干完后释放自身占位，子 worker 上限对齐 $coreMaxConcurrency（总并发仍严格不超过上限）。
    $maxActiveChildWorkers = $coreMaxConcurrency
    while ($activeWorkers.Count -gt 0 -or $pendingSegmentQueue.Count -gt 0) {
        Pump-CoreSegmentWorkers
        if ($activeWorkers.Count -gt 0) {
            $handles = @($activeWorkers | ForEach-Object { $_.Process.Handle })
            if ($handles.Count -gt 0) {
                [void] ($activeWorkers[0].Process.WaitForExit(150))
            }
        }
    }
}
finally {
    foreach ($worker in $parallelWorkers) {
        if ($null -ne $worker.Process) {
            try { if (-not $worker.Process.HasExited) { $worker.Process.Kill($true) } } catch { }
            $worker.Process.Dispose()
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE) -and
        -not [System.IO.File]::Exists($env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE)) {
        try { [System.IO.File]::WriteAllText($env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE, 'done') } catch { }
    }
}
Write-TestSegmentTotal
if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    exit 1
}

$beijingNow = [System.TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow, 'China Standard Time')
[pscustomobject]@{ Passed = $script:assertions; Failed = 0; TimeZone = $beijingNow.Offset.ToString() } | ConvertTo-Json
