#requires -Version 7.0
<#
.SYNOPSIS
    低影响官方套件入口。Build 串行门禁通过后，常规阶段与 -Closeout 均默认双通道并行（2 路：WPF 通道 SourceValidation→CSharp 与非 WPF 通道 Core→InstallValidate；含 ValidationHarness 时自动降为 1）。
    窗口与控制台默认进入不可见 Win32 桌面，BelowNormal；用户桌面泄漏即失败。
    每次启动立即写 run.json / summary.json，阶段超时默认 1800 秒。
    创建 run.json 中的 CancellationPath 可请求取消；Ctrl+C 也执行终态收口。
    强杀无法执行 finally，下一次启动或 Read-SuiteRun 将失效 owner 的记录标成 Interrupted。
#>
[CmdletBinding()]
param(
    [string[]] $Stage = @(),
    [switch] $IsolatedDesktop,
    [switch] $AllowUnisolatedDesktop,
    [ValidateRange(1, 5)] [int] $MaxParallel = 2,
    [ValidateRange(1, 86400)] [int] $StageTimeoutSeconds = 1800,
    # 单实例锁按会话共享（含别的 worktree）。默认被占即拒绝；给秒数则最多等这么久。
    [ValidateRange(0, 86400)] [int] $WaitForLockSeconds = 0,
    # 后台负载预检报忙、用户确认仍要照跑时才加。
    [switch] $SkipLoadPreflight,
    [string] $TauriExecutable,
    [string] $TauriEvidenceDirectory,
    [string] $AppPath,
    [string] $ExpectedDllSha256,
    [string] $MeasurementEvidenceRoot,
    [ValidateRange(60, 570)] [int] $MeasurementSecondsPerTier = 60,
    # 正式收尾必须前置检查清理能力，并以当前必过阶段和实际Clean/R2R回执计算完成状态。
    [switch] $Closeout,
    # 首次自动截图清理只在当场核对精确计划后放行；默认闭锁且不影响阶段结果。
    [switch] $ConfirmFirstScreenshotRetention
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteStages.psm1') -Force

$allowedStages = @('Build', 'IncrementalBuild', 'GeometryPreflight', 'SourceValidation', 'Core', 'CSharp', 'InstallValidate', 'ExternalClose', 'ValidationHarness', 'Tooling', 'BaselineGenerate', 'IdleProcessorMeasurement', 'TauriGate')
$Stage = @($Stage | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -Unique)
if ($Stage.Count -eq 0) {
    throw "缺少必选参数 -Stage。允许值：$($allowedStages -join ', ')"
}
$invalid = @($Stage | Where-Object { $_ -notin $allowedStages })
if ($invalid.Count -gt 0) {
    throw "无效 Stage：$($invalid -join ', ')。允许值：$($allowedStages -join ', ')"
}
if ('BaselineGenerate' -in $Stage -and $Stage.Count -ne 1) {
    throw 'BaselineGenerate 会创建新基线，必须单独运行；生成后另行运行回归套件。'
}
if ('GeometryPreflight' -in $Stage) {
    if (-not $AppPath -or -not $ExpectedDllSha256) { throw 'GeometryPreflight 必须显式指定 -AppPath 和 -ExpectedDllSha256。' }
    if ($Stage.Count -ne 1 -or $AllowUnisolatedDesktop) { throw 'GeometryPreflight 必须单独运行并保留隔离桌面。' }
} elseif ($AppPath -or $ExpectedDllSha256) { throw '候选 DLL 参数只能用于 GeometryPreflight。' }
if ('IdleProcessorMeasurement' -in $Stage) {
    if ($Stage.Count -ne 1 -or $AllowUnisolatedDesktop) {
        throw 'IdleProcessorMeasurement 必须单独运行并保留隔离桌面；它是非门禁测量。'
    }
} elseif ($PSBoundParameters.ContainsKey('MeasurementEvidenceRoot') -or $PSBoundParameters.ContainsKey('MeasurementSecondsPerTier')) {
    throw '测量参数只能用于 IdleProcessorMeasurement 阶段。'
}
if ('TauriGate' -in $Stage) {
    if ($Stage.Count -ne 1 -or $AllowUnisolatedDesktop) {
        throw 'TauriGate 必须单独运行并保留隔离桌面。'
    }
    if ([string]::IsNullOrWhiteSpace($TauriExecutable) -or [string]::IsNullOrWhiteSpace($TauriEvidenceDirectory)) {
        throw 'TauriGate 必须显式指定 -TauriExecutable 和全新的 -TauriEvidenceDirectory。'
    }
} elseif ($TauriExecutable -or $TauriEvidenceDirectory) {
    throw 'Tauri 参数只能用于 TauriGate 阶段。'
}
if ('Build' -in $Stage -and 'IncrementalBuild' -in $Stage) { throw 'Build（Clean + R2R）与 IncrementalBuild 不能出现在同一轮。' }
$MaxParallel = Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel $MaxParallel -MaxParallelBound:($PSBoundParameters.ContainsKey('MaxParallel')) -Closeout:([bool]$Closeout) -Stage $Stage
$closeoutPreflight = $null
if ($Closeout) {
    $missing = @(@(Get-CountdownRequiredSuiteStage) | Where-Object { $_ -notin $Stage })
    if ($missing.Count -gt 0 -or 'IncrementalBuild' -in $Stage) { throw "Closeout requires every current official stage including clean Build. Missing: $($missing -join ', ')" }
    # 在负载采样、窗口初始化或任何长阶段之前，拒绝未登记的全量清理路径。
    $preflightOutput = & (Join-Path $PSScriptRoot 'Test-CountdownBuildPreflight.ps1') -RepositoryRoot (Join-Path $PSScriptRoot '..') -RequireClean -Json
    $preflightExit = $LASTEXITCODE
    $closeoutPreflight = ($preflightOutput -join [Environment]::NewLine) | ConvertFrom-Json
    if ($preflightExit -ne 0 -or -not $closeoutPreflight.Valid) { throw ('Closeout preflight failed: ' + ($closeoutPreflight.Failures -join '; ')) }
}
$entryPreflight = Test-CountdownSuiteEntryPreflight -RepositoryRoot (Join-Path $PSScriptRoot '..') -Stage $Stage
if (-not $entryPreflight.Valid) {
    throw ('Suite preflight failed: ' + ($entryPreflight.Failures -join ' | '))
}
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteIsolation.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteRun.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteBackgroundLoad.psm1') -Force
$isolation = Resolve-SuiteLauncherIsolation `
    -IsolatedDesktopBound:($PSBoundParameters.ContainsKey('IsolatedDesktop')) `
    -IsolatedDesktop:([bool]$IsolatedDesktop) -AllowUnisolatedDesktop:([bool]$AllowUnisolatedDesktop)
if ($isolation.Isolated) { Remove-Item Env:MINMIN_SUITE_ALLOW_UNISOLATED -ErrorAction SilentlyContinue }
else {
    $env:MINMIN_SUITE_ALLOW_UNISOLATED = '1'
    Write-Warning '已显式 -AllowUnisolatedDesktop：窗口会进入用户桌面。用户正在用电脑时禁止。'
}

# 命名 mutex 查不到持有者：按命令行列出别的启动器进程，只作诊断。排除本进程和祖先，
# 因为调用方（如 Agent 宿主的 pwsh -Command）的命令文本里也会出现脚本名。
function Format-SuiteLauncherHolders {
    $ancestors = [System.Collections.Generic.HashSet[int]]::new()
    $process = Get-Process -Id $PID
    while ($null -ne $process -and $ancestors.Count -lt 32 -and $ancestors.Add($process.Id)) { $process = $process.Parent }
    $holders = @(Get-CimInstance Win32_Process -Filter "Name='pwsh.exe'" -ErrorAction SilentlyContinue |
        Where-Object { -not $ancestors.Contains([int] $_.ProcessId) -and "$($_.CommandLine)" -match 'Invoke-CountdownSuiteLowImpact\.ps1' } |
        ForEach-Object { $_.ProcessId })
    if ($holders.Count -eq 0) { return '未找到别的启动器进程' }
    return "疑似持有者 PID $($holders -join ', ')"
}

$suiteMutex = [System.Threading.Mutex]::new($false, 'Local\MinminCountdown.SuiteLowImpact')
$mutexHeld = $false
$coreConcurrencyScoped = $false
$previousCoreConcurrency = $null
$previousSvPopupsDoneFile = $null
$previousCSharpPopupsDoneFile = $null
$previousCSharpEscortDoneFile = $null
$previousCorePreCSharpDoneFile = $null
$suiteSvPopupsDonePath = $null
$suiteCSharpPopupsDonePath = $null
$suiteCSharpEscortDonePath = $null
$suiteCorePreCSharpDonePath = $null
try {
    try { $mutexHeld = $suiteMutex.WaitOne(0) }
    catch [System.Threading.AbandonedMutexException] { $mutexHeld = $true }
    if (-not $mutexHeld -and $WaitForLockSeconds -gt 0) {
        Write-Host "[suite] 已有低影响套件启动器实例在运行（$(Format-SuiteLauncherHolders)），最多等待 $WaitForLockSeconds 秒。"
        $lockDeadline = [datetime]::UtcNow.AddSeconds($WaitForLockSeconds)
        while (-not $mutexHeld -and [datetime]::UtcNow -lt $lockDeadline) {
            # 分段等待，Ctrl+C 能在两段之间生效。
            try { $mutexHeld = $suiteMutex.WaitOne(1000) }
            catch [System.Threading.AbandonedMutexException] { $mutexHeld = $true }
        }
    }
    if (-not $mutexHeld) {
        $waited = if ($WaitForLockSeconds -gt 0) { "等待 $WaitForLockSeconds 秒后仍被占用，" } else { '' }
        throw "已有低影响套件启动器实例在运行（$(Format-SuiteLauncherHolders)），$($waited)拒绝并发。可加 -WaitForLockSeconds <秒> 排队。"
    }
    # 排队期间缩放可能已改变。在负载采样和构建前检查，生成器仍会在隔离桌面复核。
    Import-Module (Join-Path $PSScriptRoot 'Countdown.VisualBaselineDpi.psm1') -Force
    [void](Assert-CountdownVisualBaselineDpi -Stage $Stage)
    try { [System.Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal' }
    catch { Write-Warning "无法设置 BelowNormal 优先级：$($_.Exception.Message)" }

    # 挖矿或游戏吃满 CPU/GPU 时，窗口阶段的参考帧 300ms 超时会被误报成回归：开跑前采样（Countdown.SuiteBackgroundLoad.psm1），
    # 超阈值就列出最忙的进程并停下；计数器读不全时跳过预检，不挡运行。只报告，不结束任何进程；CI 机器专用，不查。
    if (-not $SkipLoadPreflight -and $env:GITHUB_ACTIONS -ne 'true' -and
        @($Stage | Where-Object { $_ -notin @('Build', 'Tooling') }).Count -gt 0) {
        $load = Measure-SuiteBackgroundLoad
        if ($load.Error) {
            Write-Host "[suite] 性能计数器读不全，跳过后台负载预检：$($load.Error)"
        }
        elseif ($load.CpuPercent -ge 80 -or $load.GpuPercent -ge 50) {
            throw ("后台负载过高，窗口阶段可能把参考帧超时误报成回归：CPU {0:N0}%（{1}），GPU {2} 引擎 {3:N0}%（{4}）。" +
                '请先暂停这些程序再跑；确认照跑时加 -SkipLoadPreflight。启动器不会结束任何进程。') -f
                $load.CpuPercent, $load.CpuTop, $load.GpuEngine, $load.GpuPercent, $load.GpuTop
        }
        else {
            # 放行也留一行：之后某阶段报超时，可以对照开跑时的负载。
            Write-Host ('[suite] 后台负载：CPU {0:N0}%，GPU {1} 引擎 {2:N0}%。' -f $load.CpuPercent, $load.GpuEngine, $load.GpuPercent)
        }
    }

    $repoRoot = Split-Path -Parent $PSScriptRoot
    # 本机验证 runner（Verification / WindowVerification）为框架依赖单文件：统一把受管 .NET 运行时根传给所有子阶段。
    if ([string]::IsNullOrWhiteSpace($env:DOTNET_ROOT)) {
        Import-Module (Join-Path $PSScriptRoot 'Countdown.BuildPreflight.psm1') -Force
        $resolvedDotnet = Resolve-CountdownBuildDotnet -RepositoryRoot $repoRoot
        $env:DOTNET_ROOT = Split-Path -Parent $resolvedDotnet.Path
    }
    # Core 与重型 WPF 阶段（SourceValidation/CSharp）同轮并发时，把 Core 限流为 2 路零嵌套扇出模式：
    # 前 ~29s 单进程跑纯脚本轻量段覆盖 SourceValidation 0..35s 弹层门禁，随后主进程跑 Installer+DeployEntry、
    # 仅起 1 个子进程跑 RealInstallCheck+Validation（内部统一 COUNTDOWN_CORE_CONCURRENCY=1 禁止嵌套扇出），
    # 整段 Core 约 125-145s 收口，远早于 CSharp Phase 2 起跑且不制造多路 CPU 峰值。
    $previousCoreConcurrency = $env:COUNTDOWN_CORE_CONCURRENCY
    $previousSvPopupsDoneFile = $env:MINMIN_SUITE_SV_POPUPS_DONE_FILE
    $previousCSharpPopupsDoneFile = $env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE
    $previousCSharpEscortDoneFile = $env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE
    $previousCorePreCSharpDoneFile = $env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE
    $coreConcurrencyScoped = $false
    $suiteSvPopupsDonePath = $null
    $suiteCSharpPopupsDonePath = $null
    $suiteCSharpEscortDonePath = $null
    $suiteCorePreCSharpDonePath = $null
    if ([string]::IsNullOrWhiteSpace($previousCoreConcurrency) -and
        $MaxParallel -gt 1 -and
        ('Core' -in $Stage) -and
        (('SourceValidation' -in $Stage) -or ('CSharp' -in $Stage))) {
        $env:COUNTDOWN_CORE_CONCURRENCY = '2'
        $coreConcurrencyScoped = $true
        $gateToken = [guid]::NewGuid().ToString('N')
        if ('SourceValidation' -in $Stage) {
            $suiteSvPopupsDonePath = Join-Path ([System.IO.Path]::GetTempPath()) "minmin-suite-sv-popups-done-$gateToken.flag"
            $env:MINMIN_SUITE_SV_POPUPS_DONE_FILE = $suiteSvPopupsDonePath
        }
        if ('CSharp' -in $Stage) {
            $suiteCSharpPopupsDonePath = Join-Path ([System.IO.Path]::GetTempPath()) "minmin-suite-csharp-popups-done-$gateToken.flag"
            $env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE = $suiteCSharpPopupsDonePath
            $suiteCSharpEscortDonePath = Join-Path ([System.IO.Path]::GetTempPath()) "minmin-suite-csharp-escort-done-$gateToken.flag"
            $env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE = $suiteCSharpEscortDonePath
            if ('SourceValidation' -in $Stage) {
                $suiteCorePreCSharpDonePath = Join-Path ([System.IO.Path]::GetTempPath()) "minmin-suite-core-pre-csharp-done-$gateToken.flag"
                $env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE = $suiteCorePreCSharpDonePath
            }
        }
    }
    $pwsh = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $stageTable = @{
        Build = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $repoRoot 'Build-CountdownApplication.ps1'), '-Clean')
        IncrementalBuild = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $repoRoot 'Build-CountdownApplication.ps1'), '-Incremental')
        GeometryPreflight = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $PSScriptRoot 'Test-CountdownWindowPreflight.ps1'), '-AppPath', $AppPath, '-ExpectedDllSha256', $ExpectedDllSha256)
        Core = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $repoRoot 'Countdown.Core.Tests.ps1'))
        CSharp = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $repoRoot 'Countdown.CSharp.Tests.ps1'))
        ExternalClose = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $repoRoot 'Countdown.CSharp.Tests.ps1'), '-ExternalCloseOnly')
        SourceValidation = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $repoRoot 'Invoke-CountdownSourceValidation.ps1'))
        InstallValidate = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'Invoke-CountdownInstallValidation.ps1'))
        ValidationHarness = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $PSScriptRoot 'Test-PopupValidationContract.ps1'))
        Tooling = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'Test-CountdownTooling.ps1'))
        BaselineGenerate = @('-NoLogo', '-NoProfile', '-NonInteractive', '-STA', '-File', (Join-Path $PSScriptRoot 'New-CountdownVisualBaseline.ps1'))
        IdleProcessorMeasurement = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'Measure-CountdownIdleProcessor.ps1'), '-SecondsPerTier', ([string] $MeasurementSecondsPerTier))
        TauriGate = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'Test-CountdownTauriGate.ps1'), '-CandidateExecutable', $TauriExecutable, '-EvidenceDirectory', $TauriEvidenceDirectory)
    }
    $specs = @($allowedStages | Where-Object { $_ -in $Stage } | ForEach-Object {
        $spec = [ordered]@{ Stage = $_; FilePath = $pwsh; ArgumentList = $stageTable[$_]; Isolated = [bool]$isolation.Isolated -and $_ -ne 'Tooling' }
        if ($_ -in @('Build','IncrementalBuild')) {
            $spec.PreflightScript = Join-Path $PSScriptRoot 'Test-CountdownBuildPreflight.ps1'
            $spec.BuildMode = if ($_ -eq 'Build') { 'CleanR2R' } else { 'Incremental' }
        }
        if ($_ -eq 'IdleProcessorMeasurement' -and -not [string]::IsNullOrWhiteSpace($MeasurementEvidenceRoot)) {
            $spec.ArgumentList = @($spec.ArgumentList) + @('-EvidenceRoot', $MeasurementEvidenceRoot)
        }
        $spec
    })

    $watcher = @{ Process = $null; LeakLog = $null }
    # 办公室部署只安装、不跑测试，上传前按提交核对本机套件证据：开跑与收尾各记一次 HEAD
    # 和工作树是否干净，两次是同一提交且都干净，这轮结果才代表该提交。
    $readSourceState = {
        param([string] $Root)
        $head = @(& git -C $Root rev-parse --verify HEAD 2>$null)
        $headExitCode = $LASTEXITCODE
        $status = @(& git -C $Root --no-optional-locks status --porcelain=v1 --untracked-files=all 2>$null)
        $statusExitCode = $LASTEXITCODE
        [pscustomobject]@{
            Commit = if ($headExitCode -eq 0 -and $head.Count -eq 1) { ([string] $head[0]).Trim() } else { $null }
            Clean = $statusExitCode -eq 0 -and $status.Count -eq 0
        }
    }
    $initialize = {
        param($run)
        if ($Closeout) { $run | Add-Member -NotePropertyName CloseoutPreflight -NotePropertyValue $closeoutPreflight }
        $sourceAtStart = & $readSourceState $repoRoot
        $run | Add-Member -NotePropertyName Source -NotePropertyValue ([pscustomobject]@{
                Commit = $sourceAtStart.Commit; CleanAtStart = $sourceAtStart.Clean; CommitAtEnd = $null; CleanAtEnd = $null })
        $watcher.LeakLog = Join-Path $run.LogDirectory "$($run.RunId)-desktop-leaks.log"
        $watcher.Process = Start-Process -FilePath $pwsh -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $PSScriptRoot 'Watch-DesktopWindows.ps1'), '-Seconds', '86400', '-SuiteLeakOnly', '-OutputPath', $watcher.LeakLog) -WorkingDirectory $repoRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run.LogDirectory "$($run.RunId)-watcher.out.log") -RedirectStandardError (Join-Path $run.LogDirectory "$($run.RunId)-watcher.err.log")
    }.GetNewClosure()
    $finalize = {
        param($run)
        try {
            if ($null -ne $watcher.Process) {
                try { if (-not $watcher.Process.HasExited) { $watcher.Process.Kill($true); [void]$watcher.Process.WaitForExit(5000) } }
                finally { $watcher.Process.Dispose() }
            }
        }
        finally {
            if ($null -ne $run.PSObject.Properties['Source']) {
                $sourceAtEnd = & $readSourceState $repoRoot
                $run.Source.CommitAtEnd = $sourceAtEnd.Commit
                $run.Source.CleanAtEnd = $sourceAtEnd.Clean
            }
        }
    }.GetNewClosure()
    $failureProbe = {
        param($run)
        if ([string]::IsNullOrWhiteSpace($watcher.LeakLog) -or -not [System.IO.File]::Exists($watcher.LeakLog)) { return $false }
        return @([System.IO.File]::ReadAllLines($watcher.LeakLog) | Where-Object { $_ -and $_ -notmatch '^watcher-done' }).Count -gt 0
    }.GetNewClosure()

    $confirmScreenshotRetention = $null
    if ($ConfirmFirstScreenshotRetention) {
        $confirmScreenshotRetention = {
            param($plan)
            Write-Host "[suite] 首次自动截图清理计划：$($plan.Targets.Count) 个目录，合计 $($plan.TotalBytes) 字节。"
            foreach ($target in $plan.Targets) {
                Write-Host "[suite] 待回收：$($target.Path)（$($target.Bytes) 字节）"
            }
            $expected = 'RECYCLE ' + $plan.PlanSha256
            $response = Read-Host "确认上述精确目标与字节数，输入 $expected"
            if ($response -ceq $expected) { return $plan.PlanSha256 }
            Write-Warning '首次自动截图清理确认不匹配；未执行 Apply。'
            return $null
        }.GetNewClosure()
    }
    $result = Invoke-SuiteRun -StageSpecs $specs -RepositoryRoot $repoRoot -LogDirectory (Join-Path $repoRoot 'logs/suite-runs') -MaxParallel $MaxParallel -StageTimeoutSeconds $StageTimeoutSeconds -Initialize $initialize -Finalize $finalize -FailureProbe $failureProbe -Closeout:$Closeout -ConfirmScreenshotRetention $confirmScreenshotRetention
    $result.Stages | Format-Table Stage, ExitCode, Status, ElapsedSeconds, Isolated, DesktopName -AutoSize
    Write-Host "[suite] $($result.Status)；summary：$($result.SummaryPath)"
    if ($result.ScreenshotRetention.Status -eq 'ConfirmationRequired') {
        Write-Host "[suite] 首次自动截图清理未确认，未执行 Apply；精确计划见 $($result.StatePath)。交互重跑并加 -ConfirmFirstScreenshotRetention 可当场核对确认。"
    }
    if ($result.Failure) { Write-Host "[suite] $($result.Failure)" }
    foreach ($failedStage in @($result.Stages | Where-Object Status -In @('Failed', 'TimedOut'))) {
        $excerpt = Get-SuiteStageFailureExcerpt -Stage $failedStage
        if ($null -eq $excerpt) { continue }
        Write-Host "[suite] $($failedStage.Stage) 失败摘要（$($excerpt.Path)）："
        foreach ($line in $excerpt.Lines) { Write-Host "    $line" }
        if ($null -ne $excerpt.PSObject.Properties['Diagnostics'] -and $null -ne $excerpt.Diagnostics) {
            Write-Host "[suite] 补充 stderr 诊断（可能包含测试负例）：$($excerpt.Diagnostics.Path)"
            foreach ($line in $excerpt.Diagnostics.Lines) { Write-Host "    $line" }
        }
    }
    exit $result.ExitCode
}
finally {
    if ($coreConcurrencyScoped) {
        if ($null -eq $previousCoreConcurrency) { Remove-Item Env:COUNTDOWN_CORE_CONCURRENCY -ErrorAction SilentlyContinue }
        else { $env:COUNTDOWN_CORE_CONCURRENCY = $previousCoreConcurrency }
        if ($null -eq $previousSvPopupsDoneFile) { Remove-Item Env:MINMIN_SUITE_SV_POPUPS_DONE_FILE -ErrorAction SilentlyContinue }
        else { $env:MINMIN_SUITE_SV_POPUPS_DONE_FILE = $previousSvPopupsDoneFile }
        if ($null -eq $previousCSharpPopupsDoneFile) { Remove-Item Env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE -ErrorAction SilentlyContinue }
        else { $env:MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE = $previousCSharpPopupsDoneFile }
        if ($null -eq $previousCSharpEscortDoneFile) { Remove-Item Env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE -ErrorAction SilentlyContinue }
        else { $env:MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE = $previousCSharpEscortDoneFile }
        if ($null -eq $previousCorePreCSharpDoneFile) { Remove-Item Env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE -ErrorAction SilentlyContinue }
        else { $env:MINMIN_SUITE_CORE_PRE_CSHARP_DONE_FILE = $previousCorePreCSharpDoneFile }
        foreach ($flagPath in @($suiteSvPopupsDonePath, $suiteCSharpPopupsDonePath, $suiteCSharpEscortDonePath, $suiteCorePreCSharpDonePath)) {
            if (-not [string]::IsNullOrWhiteSpace($flagPath) -and [System.IO.File]::Exists($flagPath)) {
                try { [System.IO.File]::Delete($flagPath) } catch { }
            }
        }
    }
    if ($mutexHeld) { $suiteMutex.ReleaseMutex() }
    $suiteMutex.Dispose()
}
