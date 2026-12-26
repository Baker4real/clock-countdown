#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteStages.psm1') -Force -Global

# CSharp 跑完其余断言、只剩参考基线过期时以此退出（Countdown.Validation.psm1 的
# Complete-CountdownReferenceBaselineDeferral）：阶段记为失败但不触发红即停，其余阶段照常跑完，整轮仍判失败。
$script:ReferenceBaselinePendingExitCode = 75

function Write-SuiteRunJson {
    param([string] $Path, [object] $Value)
    $temporaryPath = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    [System.IO.File]::WriteAllText($temporaryPath, (ConvertTo-Json -InputObject $Value -Depth 12), [System.Text.UTF8Encoding]::new($false))
    # 目标被任何句柄打开（杀毒扫描、读取方）时替换报 Access denied，临时文件被占时报共享冲突。
    # 这类占用是瞬时的：短暂重试，2 秒后仍失败才抛出，不让一次扫描把整轮套件判红。
    $deadline = [datetime]::UtcNow.AddSeconds(2)
    while ($true) {
        try {
            [System.IO.File]::Move($temporaryPath, $Path, $true)
            return
        }
        catch [System.UnauthorizedAccessException], [System.IO.IOException] {
            if ([datetime]::UtcNow -ge $deadline) {
                $failure = $_.Exception
                try { [System.IO.File]::Delete($temporaryPath) } catch { }
                throw [System.IO.IOException]::new("替换 $Path 失败，重试 2 秒后仍被占用：$($failure.Message)", $failure)
            }
            Start-Sleep -Milliseconds 100
        }
    }
}

function Save-SuiteRun {
    param([object] $Run)
    $Run.UpdatedAtUtc = [datetime]::UtcNow.ToString('o')
    Write-SuiteRunJson -Path $Run.StatePath -Value $Run
    # 保留原 summary 的阶段数组和字段；run.json 是含 owner 与整体终态的权威记录。
    Write-SuiteRunJson -Path $Run.SummaryPath -Value @($Run.Stages)
}

function Get-SuiteProcessIdentity {
    param([System.Diagnostics.Process] $Process)
    [pscustomobject]@{
        ProcessId = $Process.Id
        StartedAtUtc = $Process.StartTime.ToUniversalTime().ToString('o')
    }
}

function Test-SuiteProcessIdentity {
    param([object] $Identity)
    if ($null -eq $Identity) { return $false }
    $process = $null
    try {
        $process = [System.Diagnostics.Process]::GetProcessById([int]$Identity.ProcessId)
        return -not $process.HasExited -and
            $process.StartTime.ToUniversalTime().Ticks -eq ([datetime]$Identity.StartedAtUtc).ToUniversalTime().Ticks
    }
    catch [System.ArgumentException] { return $false }
    catch [System.ComponentModel.Win32Exception] { return $false }
    catch [System.InvalidOperationException] { return $false }
    finally { if ($null -ne $process) { $process.Dispose() } }
}

function Read-SuiteRun {
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Path, [switch] $ReadOnly)
    $run = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($run.SchemaVersion -ne 1) { throw "不支持的 suite run schema：$($run.SchemaVersion)" }
    if ($run.Status -eq 'Running' -and -not (Test-SuiteProcessIdentity $run.Owner)) {
        $run.Status = 'Interrupted'
        $run.ExitCode = 1
        $run.Failure = '启动器进程身份已失效；上次运行被中断，不能作为通过证据。'
        # 查询副本时只报告失效的进程身份，无法从查询时间推断真实结束时间。
        if (-not $ReadOnly) { $run.FinishedAtUtc = [datetime]::UtcNow.ToString('o') }
        foreach ($stage in $run.Stages) {
            if ($stage.Status -in @('Pending', 'Starting', 'Running')) {
                $stage.Status = if ($stage.Status -eq 'Pending') { 'Skipped' } else { 'Interrupted' }
                $stage.ExitCode = 1
                if (-not $ReadOnly) { $stage.FinishedAtUtc = $run.FinishedAtUtc }
                $stage.Failure = $run.Failure
            }
        }
        # 回读只修复记录，不按旧 PID 终止任何进程。
        if (-not $ReadOnly) { Save-SuiteRun $run }
    }
    return $run
}

function ConvertTo-SuiteLiteral {
    param([string] $Value)
    return "'" + $Value.Replace("'", "''") + "'"
}

function Start-SuiteOwnedProcess {
    param([object] $Spec, [object] $Stage, [object] $Run)
    $arguments = @($Spec.ArgumentList)
    if ($Spec.Contains('PreflightScript')) {
        $Stage.PreflightPath = Join-Path $Run.LogDirectory "$($Run.RunId)-$($Stage.Stage)-preflight.json"
        $entryPath = Join-Path $Run.LogDirectory "$($Run.RunId)-$($Stage.Stage).stage.ps1"
        $preflightLiteral = ConvertTo-SuiteLiteral $Spec.PreflightScript
        $cleanArgument = if ($Stage.Stage -eq 'IncrementalBuild') { '' } else { '-RequireClean' }
        $rootLiteral = ConvertTo-SuiteLiteral $Run.RepositoryRoot
        $resultLiteral = ConvertTo-SuiteLiteral $Stage.PreflightPath
        $commandLiteral = ConvertTo-SuiteLiteral $Spec.FilePath
        $argumentsLiteral = '@(' + (($arguments | ForEach-Object { ConvertTo-SuiteLiteral $_ }) -join ', ') + ')'
        $entry = @"
`$ErrorActionPreference = 'Stop'
`$preflightJson = & $preflightLiteral -RepositoryRoot $rootLiteral $cleanArgument -Json
`$preflightExit = `$LASTEXITCODE
[System.IO.File]::WriteAllText($resultLiteral, (`$preflightJson -join [Environment]::NewLine), [System.Text.UTF8Encoding]::new(`$false))
`$preflight = (`$preflightJson -join [Environment]::NewLine) | ConvertFrom-Json -ErrorAction Stop
if (`$preflightExit -ne 0 -or -not `$preflight.Valid) { exit 1 }
& $commandLiteral @argumentsLiteral
exit `$LASTEXITCODE
"@
        # 数组变量须在生成脚本中绑定，避免 -ArgumentList 二次命令行绑定。
        $entry = $entry.Replace('@argumentsLiteral', $argumentsLiteral)
        [System.IO.File]::WriteAllText($entryPath, $entry, [System.Text.UTF8Encoding]::new($false))
        $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $entryPath)
    }

    if ($Stage.Isolated) {
        $launcherPath = Join-Path $PSScriptRoot 'Start-IsolatedSuiteProcess.ps1'
        $bootstrapPath = Join-Path $Run.LogDirectory "$($Run.RunId)-$($Stage.Stage).iso.ps1"
        $argumentsLiteral = '@(' + (($arguments | ForEach-Object { ConvertTo-SuiteLiteral $_ }) -join ', ') + ')'
        $invokeLine = '& ' + (ConvertTo-SuiteLiteral $launcherPath) +
            ' -FilePath ' + (ConvertTo-SuiteLiteral $Spec.FilePath) +
            ' -ArgumentList ' + $argumentsLiteral +
            ' -WorkingDirectory ' + (ConvertTo-SuiteLiteral $Run.RepositoryRoot) +
            ' -StdoutPath ' + (ConvertTo-SuiteLiteral $Stage.Stdout) +
            ' -StderrPath ' + (ConvertTo-SuiteLiteral $Stage.Stderr) +
            ' -DesktopName ' + (ConvertTo-SuiteLiteral $Stage.DesktopName) +
            ' -TimeoutSeconds ' + $Stage.TimeoutSeconds +
            ' -ProcessIdentityPath ' + (ConvertTo-SuiteLiteral $Stage.ChildIdentityPath) +
            ' -OwnerProcessId ' + $Run.Owner.ProcessId +
            ' -OwnerStartedAtUtc ' + (ConvertTo-SuiteLiteral $Run.Owner.StartedAtUtc)
        $bootstrap = @"
`$ErrorActionPreference = 'Stop'
try {
    `$output = @($invokeLine)
    exit [int] (`$output | Select-Object -Last 1)
}
catch {
    [System.IO.File]::AppendAllText($(ConvertTo-SuiteLiteral $Stage.Stderr), (`$_ | Out-String))
    exit 1
}
"@
        [System.IO.File]::WriteAllText($bootstrapPath, $bootstrap, [System.Text.UTF8Encoding]::new($false))
        $arguments = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $bootstrapPath)
    }

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Spec.FilePath)
    $startInfo.WorkingDirectory = $Run.RepositoryRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $arguments) { $startInfo.ArgumentList.Add($argument) }
    $stdout = if ($Stage.Isolated) { $Stage.LauncherStdout } else { $Stage.Stdout }
    $stderr = if ($Stage.Isolated) { $Stage.LauncherStderr } else { $Stage.Stderr }
    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $outputStream = $null
    $errorStream = $null
    try {
        $outputStream = [System.IO.File]::Open($stdout, 'Create', 'Write', 'ReadWrite')
        $errorStream = [System.IO.File]::Open($stderr, 'Create', 'Write', 'ReadWrite')
        if (-not $process.Start()) { throw 'Process.Start 未启动进程。' }
        $identity = Get-SuiteProcessIdentity $process
        $Stage.Process = $identity
        try { $process.PriorityClass = 'BelowNormal' } catch { Write-Warning $_.Exception.Message }
        return [pscustomobject]@{
            Process = $process
            Stage = $Stage
            OutputStream = $outputStream
            ErrorStream = $errorStream
            OutputTask = $process.StandardOutput.BaseStream.CopyToAsync($outputStream)
            ErrorTask = $process.StandardError.BaseStream.CopyToAsync($errorStream)
            Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        }
    }
    catch {
        if ($null -ne $outputStream) { $outputStream.Dispose() }
        if ($null -ne $errorStream) { $errorStream.Dispose() }
        try { if ($process.Id -and -not $process.HasExited) { $process.Kill($true) } } catch { }
        $process.Dispose()
        throw
    }
}

function Complete-SuiteOwnedProcess {
    param([object] $Owned, [string] $Status, [int] $ExitCode, [string] $Failure)
    $stage = $Owned.Stage
    try {
        if (-not $Owned.Process.HasExited) {
            # 持有的 Process handle 是本轮创建的对象；绝不按名称或历史 PID 杀进程。
            $Owned.Process.Kill($true)
            if (-not $Owned.Process.WaitForExit(5000)) { throw '取消后 5 秒仍未退出。' }
        }
        $stage.ProcessExitCode = $Owned.Process.ExitCode
        $drained = [System.Threading.Tasks.Task]::WaitAll(
            [System.Threading.Tasks.Task[]]@($Owned.OutputTask, $Owned.ErrorTask), 5000)
        if (-not $drained) { throw '输出管道在进程退出后 5 秒仍未结束。' }
    }
    catch {
        $Failure = ($Failure + ' ' + $_.Exception.Message).Trim()
        if ($Status -eq 'Completed') { $Status = 'Failed'; $ExitCode = 1 }
    }
    finally {
        $Owned.OutputStream.Dispose()
        $Owned.ErrorStream.Dispose()
        $Owned.Process.Dispose()
    }
    if ($Status -eq 'Completed' -and $stage.Stage -in @('Build','IncrementalBuild')) {
        try {
            $receiptLines = @([IO.File]::ReadAllLines($stage.Stdout) | Where-Object { $_.StartsWith('COUNTDOWN_BUILD_RECEIPT=',[StringComparison]::Ordinal) })
            if ($receiptLines.Count -ne 1) { throw 'Build did not emit one final build-mode receipt.' }
            $receipt = $receiptLines[0].Substring('COUNTDOWN_BUILD_RECEIPT='.Length) | ConvertFrom-Json
            if ($receipt.SchemaVersion -ne 1 -or $receipt.Mode -cne $stage.BuildMode -or
                $receipt.Clean -isnot [bool] -or $receipt.Clean -ne ($stage.BuildMode -ceq 'CleanR2R') -or
                $receipt.ReadyToRun -isnot [bool] -or ($stage.BuildMode -ceq 'CleanR2R' -and -not $receipt.ReadyToRun)) { throw 'Actual build receipt does not match the requested build mode.' }
            $stage.BuildReceipt = $receipt
        } catch { $Status='Failed';$ExitCode=1;$Failure=$_.Exception.Message }
    }
    $stage.Status = $Status
    $stage.ExitCode = $ExitCode
    $stage.Failure = $Failure
    $stage.ElapsedSeconds = [int]$Owned.Stopwatch.Elapsed.TotalSeconds
    $stage.FinishedAtUtc = [datetime]::UtcNow.ToString('o')
}

function Get-SuiteScreenshotCaptureUtc {
    param([string] $Name)
    $match = [regex]::Match($Name, '^(?:tray-menu-)?(?<stamp>\d{8}T\d{9})')
    if (-not $match.Success) { return $null }
    return [DateTimeOffset]::ParseExact(
        $match.Groups['stamp'].Value,
        'yyyyMMddTHHmmssfff',
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal).ToUniversalTime()
}

function ConvertTo-SuiteManagedRecycleResult {
    param([object[]] $Output, [int] $ExitCode, [string] $TargetPath)
    $text = @($Output | ForEach-Object { "$_" }) -join [Environment]::NewLine
    try { $json = $text | ConvertFrom-Json -DateKind String }
    catch { throw [IO.IOException]::new("受管回收输出不是 JSON（exit=$ExitCode）：$text") }
    if ($ExitCode -ne 0) { throw [IO.IOException]::new("受管回收拒绝 ${TargetPath}：$text") }
    $json
}

function Invoke-SuiteManagedRecycle {
    param(
        [Parameter(Mandatory)] [string] $TargetPath,
        [string] $ManagedRecyclePath = 'D:/Codex/.codex/scripts/Invoke-ManagedRecycle.ps1'
    )
    if (-not [IO.File]::Exists($ManagedRecyclePath)) { throw "受管回收入口不存在：$ManagedRecyclePath" }
    $output = @(& $ManagedRecyclePath -Mode Check -TargetPath $TargetPath 2>&1)
    $checked = ConvertTo-SuiteManagedRecycleResult -Output $output -ExitCode $LASTEXITCODE -TargetPath $TargetPath
    if ($checked.status -ne 'checked') { throw "受管回收 Check 未通过：$TargetPath" }
    $output = @(& $ManagedRecyclePath -Mode Plan -TargetPath $TargetPath `
        -Purpose '工单 #267：套件运行结束只保留最近 30 次运行截图' `
        -Authorization '用户要求“低影响套件启动器在运行结束时只保留最近 30 次运行的截图”' 2>&1)
    $planned = ConvertTo-SuiteManagedRecycleResult -Output $output -ExitCode $LASTEXITCODE -TargetPath $TargetPath
    if ($planned.status -ne 'planned') { throw "受管回收 Plan 未通过：$TargetPath" }
    $output = @(& $ManagedRecyclePath -Mode Apply -PlanPath ([string] $planned.planPath) `
        -ApprovedPlanSha256 ([string] $planned.planSha256) -ConfirmRecycle 2>&1)
    $applied = ConvertTo-SuiteManagedRecycleResult -Output $output -ExitCode $LASTEXITCODE -TargetPath $TargetPath
    if ($applied.status -ne 'recycled' -or $applied.targetStillExists) {
        throw "受管回收 Apply 未完成：$TargetPath"
    }
}

function Get-SuiteScreenshotRetentionPlan {
    param(
        [Parameter(Mandatory)] [string] $CaptureRoot,
        [Parameter(Mandatory)] [string[]] $TargetPath
    )
    $targets = @($TargetPath | Sort-Object | ForEach-Object {
        $path = [IO.Path]::GetFullPath($_)
        [long] $bytes = 0
        foreach ($file in [IO.Directory]::EnumerateFiles($path, '*', [IO.SearchOption]::AllDirectories)) {
            $bytes += [IO.FileInfo]::new($file).Length
        }
        [pscustomobject]@{ Path = $path; Bytes = $bytes }
    })
    [long] $totalBytes = 0
    foreach ($target in $targets) { $totalBytes += $target.Bytes }
    $content = [ordered]@{
        SchemaVersion = 1
        CaptureRoot = [IO.Path]::GetFullPath($CaptureRoot)
        Targets = $targets
        TotalBytes = $totalBytes
    }
    $json = ConvertTo-Json -InputObject $content -Depth 6 -Compress
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($json)) }
    finally { $sha.Dispose() }
    $planSha256 = ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    [pscustomobject]@{
        SchemaVersion = 1
        CaptureRoot = $content.CaptureRoot
        Targets = $targets
        TotalBytes = $totalBytes
        PlanSha256 = $planSha256
    }
}

function Test-SuiteScreenshotRetentionConfirmation {
    param(
        [Parameter(Mandatory)] [object] $HistoricalRun,
        [Parameter(Mandatory)] [string] $CaptureRoot
    )
    $retentionProperty = $HistoricalRun.PSObject.Properties['ScreenshotRetention']
    if ($null -eq $retentionProperty -or $null -eq $retentionProperty.Value) { return $false }
    $retention = $retentionProperty.Value
    $confirmationProperty = $retention.PSObject.Properties['FirstRunConfirmation']
    if ($retention.Status -ne 'Completed' -or $null -eq $confirmationProperty -or $null -eq $confirmationProperty.Value) { return $false }
    $confirmation = $confirmationProperty.Value
    $planProperty = $confirmation.PSObject.Properties['PlanSha256']
    $rootProperty = $confirmation.PSObject.Properties['CaptureRoot']
    return $null -ne $planProperty -and $null -ne $rootProperty -and
        [string] $planProperty.Value -match '\A[0-9a-f]{64}\z' -and
        [string]::Equals([IO.Path]::GetFullPath([string] $rootProperty.Value), [IO.Path]::GetFullPath($CaptureRoot), [StringComparison]::OrdinalIgnoreCase)
}

# 当前运行也占一个保留名额；只按截图目录的 UTC 时间戳回收早于第 30 次运行起点的目录。
# run.json / summary.json 与无法解析时间的目录永不进入回收集合，部署引用因此不因截图清理失效。
function Invoke-SuiteScreenshotRetention {
    param(
        [Parameter(Mandatory)] [object] $Run,
        [scriptblock] $ConfirmScreenshotRetention,
        [string] $ManagedRecyclePath = 'D:/Codex/.codex/scripts/Invoke-ManagedRecycle.ps1'
    )
    $captureRoot = Join-Path (Split-Path -Parent $Run.LogDirectory) 'ui-captures'
    $runStarts = [Collections.Generic.List[DateTimeOffset]]::new()
    $firstRunAlreadyConfirmed = $false
    $runStarts.Add([DateTimeOffset]::Parse([string] $Run.StartedAtUtc, [Globalization.CultureInfo]::InvariantCulture).ToUniversalTime())
    foreach ($runPath in [IO.Directory]::EnumerateFiles($Run.LogDirectory, '*-run.json')) {
        if ([string]::Equals([IO.Path]::GetFullPath($runPath), [IO.Path]::GetFullPath($Run.StatePath), [StringComparison]::OrdinalIgnoreCase)) { continue }
        $historicalRun = [IO.File]::ReadAllText($runPath, [Text.UTF8Encoding]::new($false, $true)) | ConvertFrom-Json -DateKind String
        $runStarts.Add([DateTimeOffset]::Parse([string] $historicalRun.StartedAtUtc, [Globalization.CultureInfo]::InvariantCulture).ToUniversalTime())
        if (-not $firstRunAlreadyConfirmed) {
            $firstRunAlreadyConfirmed = Test-SuiteScreenshotRetentionConfirmation -HistoricalRun $historicalRun -CaptureRoot $captureRoot
        }
    }
    $orderedStarts = @($runStarts | Sort-Object -Descending)
    $cutoff = if ($orderedStarts.Count -gt 30) { $orderedStarts[29] } else { $null }
    $targets = [Collections.Generic.List[string]]::new()
    if ($null -ne $cutoff -and [IO.Directory]::Exists($captureRoot)) {
        foreach ($capture in [IO.Directory]::EnumerateDirectories($captureRoot)) {
            $name = [IO.Path]::GetFileName($capture)
            $captureUtc = Get-SuiteScreenshotCaptureUtc -Name $name
            if ($null -eq $captureUtc -or $captureUtc -ge $cutoff) { continue }
            if (([IO.File]::GetAttributes($capture) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw [IO.IOException]::new("截图清理拒绝重解析点目录：$capture")
            }
            $targets.Add($capture)
        }
    }
    $confirmationPlan = $null
    $requiresFirstRunConfirmation = $targets.Count -gt 0 -and -not $firstRunAlreadyConfirmed
    if ($requiresFirstRunConfirmation) {
        $confirmationPlan = Get-SuiteScreenshotRetentionPlan -CaptureRoot $captureRoot -TargetPath $targets.ToArray()
        $approvedPlanSha256 = if ($null -ne $ConfirmScreenshotRetention) { & $ConfirmScreenshotRetention $confirmationPlan } else { $null }
        if ($approvedPlanSha256 -isnot [string] -or $approvedPlanSha256 -cne $confirmationPlan.PlanSha256) {
            return [pscustomobject]@{
                Status = 'ConfirmationRequired'; RetainedRunLimit = 30
                CutoffUtc = $cutoff.ToString('o'); DeletedDirectoryCount = 0; Error = $null
                ConfirmationPlan = $confirmationPlan; FirstRunConfirmation = $null
            }
        }
        $currentPlan = Get-SuiteScreenshotRetentionPlan -CaptureRoot $captureRoot -TargetPath $targets.ToArray()
        if ($currentPlan.PlanSha256 -cne $confirmationPlan.PlanSha256) {
            throw [IO.IOException]::new('首次截图清理的精确目标或字节数在确认后发生变化；未执行 Apply。')
        }
    }
    $deletedCount = 0
    foreach ($capture in $targets) {
        Invoke-SuiteManagedRecycle -TargetPath $capture -ManagedRecyclePath $ManagedRecyclePath
        $deletedCount++
    }
    $firstRunConfirmation = if ($requiresFirstRunConfirmation) {
        [pscustomobject]@{
            CaptureRoot = [IO.Path]::GetFullPath($captureRoot)
            PlanSha256 = $confirmationPlan.PlanSha256
            ConfirmedAtUtc = [DateTime]::UtcNow.ToString('o')
        }
    } else { $null }
    [pscustomobject]@{
        Status = 'Completed'; RetainedRunLimit = 30
        CutoffUtc = if ($null -eq $cutoff) { $null } else { $cutoff.ToString('o') }
        DeletedDirectoryCount = $deletedCount; Error = $null
        ConfirmationPlan = $confirmationPlan; FirstRunConfirmation = $firstRunConfirmation
    }
}

function Invoke-SuiteRun {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object[]] $StageSpecs,
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [Parameter(Mandatory)] [string] $LogDirectory,
        [ValidateRange(1, 5)] [int] $MaxParallel = 2,
        [ValidateRange(1, 86400)] [int] $StageTimeoutSeconds = 1800,
        [scriptblock] $Initialize,
        [scriptblock] $Finalize,
        [scriptblock] $FailureProbe,
        [scriptblock] $ConfirmScreenshotRetention,
        [string] $ManagedRecyclePath = 'D:/Codex/.codex/scripts/Invoke-ManagedRecycle.ps1',
        [switch] $Closeout
    )
    [void][System.IO.Directory]::CreateDirectory($LogDirectory)
    foreach ($oldPath in [System.IO.Directory]::EnumerateFiles($LogDirectory, '*-run.json')) {
        $null = Read-SuiteRun -Path $oldPath
    }
    $runId = [datetime]::Now.ToString('yyyyMMddTHHmmssfff') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $run = [pscustomobject]@{
        SchemaVersion = 1; RunId = $runId; RepositoryRoot = $RepositoryRoot; LogDirectory = $LogDirectory
        StatePath = Join-Path $LogDirectory "$runId-run.json"
        SummaryPath = Join-Path $LogDirectory "$runId-summary.json"
        CancellationPath = Join-Path $LogDirectory "$runId-cancel.request"
        Owner = Get-SuiteProcessIdentity ([System.Diagnostics.Process]::GetCurrentProcess())
        Status = 'Running'; ExitCode = $null; Failure = $null; Closeout = $null
        StartedAtUtc = [datetime]::UtcNow.ToString('o'); FinishedAtUtc = $null; UpdatedAtUtc = $null
        Stages = @($StageSpecs | ForEach-Object {
            $name = $_.Stage
            $isolated = $_.Contains('Isolated') -and [bool]$_.Isolated
            [pscustomobject]@{
                Stage = $name; ExitCode = $null; ProcessExitCode = $null; Status = 'Pending'; ElapsedSeconds = 0
                BuildMode = $(if ($_.Contains('BuildMode')) { $_.BuildMode } else { $null }); BuildReceipt = $null
                Isolated = $isolated; DesktopName = $(if ($isolated) { "MinminSuiteIso-$name" } else { $null })
                Stdout = Join-Path $LogDirectory "$runId-$name.out.log"
                Stderr = Join-Path $LogDirectory "$runId-$name.err.log"
                LauncherStdout = $(if ($isolated) { Join-Path $LogDirectory "$runId-$name.iso.out.log" } else { $null })
                LauncherStderr = $(if ($isolated) { Join-Path $LogDirectory "$runId-$name.iso.err.log" } else { $null })
                ChildIdentityPath = $(if ($isolated) { Join-Path $LogDirectory "$runId-$name-process.json" } else { $null })
                Process = $null; ChildProcess = $null; PreflightPath = $null; Preflight = $null
                TimeoutSeconds = $StageTimeoutSeconds; StartedAtUtc = $null; FinishedAtUtc = $null; Failure = $null
            }
        })
    }
    Save-SuiteRun $run
    Write-Host "[suite] run：$($run.StatePath)；取消：创建 $($run.CancellationPath)"
    $ownedProcesses = [System.Collections.Generic.List[object]]::new()
    $normalReturn = $false
    try {
        if ($null -ne $Initialize) { & $Initialize $run }
        while ($true) {
            if ([System.IO.File]::Exists($run.CancellationPath)) {
                $run.Status = 'Cancelled'; $run.Failure = '收到本轮取消请求。'; Save-SuiteRun $run; break
            }
            if ($null -ne $FailureProbe -and (& $FailureProbe $run)) {
                $run.Status = 'Failed'; $run.Failure = '用户桌面出现套件窗口泄漏。'; Save-SuiteRun $run; break
            }
            foreach ($owned in @($ownedProcesses)) {
                $stage = $owned.Stage
                if ($stage.Isolated -and $null -eq $stage.ChildProcess -and [System.IO.File]::Exists($stage.ChildIdentityPath)) {
                    $stage.ChildProcess = Get-Content -LiteralPath $stage.ChildIdentityPath -Raw -Encoding UTF8 | ConvertFrom-Json
                    Save-SuiteRun $run
                }
                if ($null -ne $stage.PreflightPath -and $null -eq $stage.Preflight -and [System.IO.File]::Exists($stage.PreflightPath)) {
                    $stage.Preflight = Get-Content -LiteralPath $stage.PreflightPath -Raw -Encoding UTF8 | ConvertFrom-Json
                    Save-SuiteRun $run
                }
                if ($owned.Process.HasExited) {
                    $code = $owned.Process.ExitCode
                    $status = if ($code -eq 0) { 'Completed' } elseif ($code -eq 124) { 'TimedOut' } else { 'Failed' }
                    $failure = if ($code -eq $script:ReferenceBaselinePendingExitCode) { '参考基线待重拍：本阶段其余断言已跑完。' } else { '' }
                    Complete-SuiteOwnedProcess $owned $status $code $failure
                }
                elseif ($owned.Stopwatch.Elapsed.TotalSeconds -ge $stage.TimeoutSeconds) {
                    Complete-SuiteOwnedProcess $owned 'TimedOut' 124 "阶段超过 $($stage.TimeoutSeconds) 秒上限。"
                }
                else { continue }
                [void]$ownedProcesses.Remove($owned)
                Save-SuiteRun $run
                Write-Host "[suite] $($stage.Stage)：$($stage.Status)，退出码 $($stage.ExitCode)"
                if ($stage.Status -ne 'Completed' -and $stage.ExitCode -ne $script:ReferenceBaselinePendingExitCode) {
                    $run.Status = $stage.Status; $run.Failure = "阶段 $($stage.Stage) 未通过。"
                }
            }
            if ($run.Status -ne 'Running') { break }
            $build = @($run.Stages | Where-Object Stage -In @('Build','IncrementalBuild'))
            $gatePending = $build.Count -gt 0 -and $build[0].Status -ne 'Completed'
            foreach ($stage in @($run.Stages | Where-Object Status -EQ 'Pending')) {
                if ($ownedProcesses.Count -ge $MaxParallel) { break }
                if ($gatePending -and $stage.Stage -notin @('Build','IncrementalBuild')) { continue }
                # Tooling 比对仓库根和 logs 的测试目录快照；其他阶段的临时目录会被误判为泄漏。
                if ($ownedProcesses.Count -gt 0 -and ($stage.Stage -eq 'Tooling' -or $ownedProcesses[0].Stage.Stage -eq 'Tooling')) { break }
                # SourceValidation 与 CSharp 均含 300ms WPF 弹层渲染预算：两者互斥运行以免高 GPU 负载下 DWM 帧饥饿，
                # 但各自仍与无窗口阶段（Core、InstallValidate）并发。
                $heavyWpfStages = @('CSharp', 'SourceValidation')
                if ($stage.Stage -in $heavyWpfStages -and @($ownedProcesses | Where-Object { $_.Stage.Stage -in $heavyWpfStages }).Count -gt 0) { continue }
                $stage.Status = 'Starting'; $stage.StartedAtUtc = [datetime]::UtcNow.ToString('o')
                Save-SuiteRun $run
                try {
                    $spec = $StageSpecs | Where-Object Stage -EQ $stage.Stage | Select-Object -First 1
                    $owned = Start-SuiteOwnedProcess $spec $stage $run
                    $ownedProcesses.Add($owned)
                    $stage.Status = 'Running'
                    Save-SuiteRun $run
                    Write-Host "[suite] 启动 $($stage.Stage)，PID $($stage.Process.ProcessId)，时限 $StageTimeoutSeconds 秒"
                }
                catch {
                    $stage.Status = 'Failed'; $stage.ExitCode = 1; $stage.Failure = $_.Exception.Message
                    $stage.FinishedAtUtc = [datetime]::UtcNow.ToString('o')
                    throw
                }
            }
            if ($ownedProcesses.Count -eq 0) {
                $pendingBaselineStages = @($run.Stages | Where-Object ExitCode -EQ $script:ReferenceBaselinePendingExitCode)
                if ($pendingBaselineStages.Count -gt 0) {
                    $run.Status = 'Failed'
                    $run.Failure = "参考基线待重拍：$(@($pendingBaselineStages.Stage) -join '、') 其余断言已跑完；按 README「本机验证」处理后重跑。"
                }
                else { $run.Status = 'Completed' }
                break
            }
            Start-Sleep -Milliseconds 100
        }
        $normalReturn = $true
    }
    catch {
        $run.Status = if ($_.Exception -is [System.Management.Automation.PipelineStoppedException]) { 'Cancelled' } else { 'Failed' }
        $run.Failure = $_.Exception.Message
        Save-SuiteRun $run
    }
    finally {
        if ($run.Status -eq 'Running') {
            $run.Status = 'Cancelled'; $run.Failure = '启动器执行被取消。'
        }
        foreach ($owned in @($ownedProcesses)) {
            Complete-SuiteOwnedProcess $owned 'Cancelled' 130 $run.Failure
        }
        foreach ($stage in $run.Stages) {
            if ($stage.Status -in @('Pending', 'Starting', 'Running')) {
                $stage.Status = if ($stage.Status -eq 'Pending') { 'Skipped' } else { 'Cancelled' }
                $stage.ExitCode = 1; $stage.Failure = $run.Failure; $stage.FinishedAtUtc = [datetime]::UtcNow.ToString('o')
            }
        }
        try { if ($null -ne $Finalize) { & $Finalize $run } }
        catch { $run.Status = 'Failed'; $run.Failure = $_.Exception.Message }
        try {
            if ($null -ne $FailureProbe -and (& $FailureProbe $run)) {
                $run.Status = 'Failed'; $run.Failure = '用户桌面出现套件窗口泄漏。'
            }
        }
        catch { $run.Status = 'Failed'; $run.Failure = $_.Exception.Message }
        $run.ExitCode = if ($run.Status -eq 'Completed') { 0 } else { 1 }
        $run.FinishedAtUtc = [datetime]::UtcNow.ToString('o')
        if ($Closeout) {
            $run.Closeout = Test-CountdownSuiteCompletion -Run $run
            if (-not $run.Closeout.Valid) { $run.Status='Failed';$run.ExitCode=1;$run.Failure=$run.Closeout.Failures -join '; ' }
        }
        try {
            $screenshotRetention = Invoke-SuiteScreenshotRetention -Run $run -ConfirmScreenshotRetention $ConfirmScreenshotRetention -ManagedRecyclePath $ManagedRecyclePath
        }
        catch {
            $screenshotRetention = [pscustomobject]@{
                Status = 'Failed'; RetainedRunLimit = 30; CutoffUtc = $null; DeletedDirectoryCount = $null
                Error = $_.Exception.Message; ConfirmationPlan = $null; FirstRunConfirmation = $null
            }
        }
        $run | Add-Member -NotePropertyName ScreenshotRetention -NotePropertyValue $screenshotRetention
        Save-SuiteRun $run
    }
    return $run
}

function Read-SuiteLogLines {
    param([string] $Path)
    # 阶段日志是原始字节：多数进程写 UTF-8，未自设编码的 pwsh 按控制台代码页（中文 Windows 为 936）
    # 写错误块，同一文件里两种都有。按 LF 切行（两种编码的多字节序列都不含 0x0A），逐行先按严格 UTF-8 解码，失败再按 936。
    $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try {
        $buffer = [System.IO.MemoryStream]::new()
        $stream.CopyTo($buffer)
        $bytes = $buffer.ToArray()
    }
    finally { $stream.Dispose() }
    $strict = [System.Text.UTF8Encoding]::new($false, $true)
    $fallback = [System.Text.Encoding]::GetEncoding(936)
    $lines = [System.Collections.Generic.List[string]]::new()
    $start = 0
    while ($start -lt $bytes.Length) {
        $end = [Array]::IndexOf($bytes, [byte] 10, $start)
        if ($end -lt 0) { $end = $bytes.Length }
        $text = try { $strict.GetString($bytes, $start, $end - $start) } catch { $fallback.GetString($bytes, $start, $end - $start) }
        $lines.Add($text.TrimEnd("`r"))
        $start = $end + 1
    }
    return $lines.ToArray()
}

function Test-CountdownSuiteCompletion {
    <# Closeout requires the actual successful clean/R2R receipt and every required stage, independently of an exit-zero build label. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][object]$Run)
    $failures=[Collections.Generic.List[string]]::new()
    if ($Run.Status -cne 'Completed' -or $Run.ExitCode -ne 0) { $failures.Add('Suite is not completed successfully.') }
    foreach ($name in @(Get-CountdownRequiredSuiteStage)) {
        $records=@($Run.Stages | Where-Object Stage -CEQ $name)
        if ($records.Count -ne 1 -or $records[0].Status -cne 'Completed' -or $records[0].ExitCode -ne 0) { $failures.Add("Required stage incomplete: $name"); continue }
        if ($name -eq 'Build') {
            $property=$records[0].PSObject.Properties['BuildReceipt']
            $receipt=if ($null -ne $property) { $property.Value } else { $null }
            $shapeValid = $null -ne $receipt -and @(@('SchemaVersion','Mode','Clean','ReadyToRun') | Where-Object { $null -eq $receipt.PSObject.Properties[$_] }).Count -eq 0
            if (-not $shapeValid -or $receipt.SchemaVersion -ne 1 -or $receipt.Mode -cne 'CleanR2R' -or
                $receipt.Clean -isnot [bool] -or -not $receipt.Clean -or
                $receipt.ReadyToRun -isnot [bool] -or -not $receipt.ReadyToRun) {
                $failures.Add('Closeout requires an actual CleanR2R build receipt; incremental or unspecified builds are insufficient.')
            }
        }
    }
    [pscustomobject]@{Valid=$failures.Count -eq 0;BuildRequirement='CleanR2R';Failures=@($failures)}
}

function Get-PopupFailureLines {
    param([object] $Report)
    if ($Report.Suite -isnot [string] -or $Report.Suite -cne 'PopupValidationContract' -or
        $Report.Passed -isnot [bool] -or $Report.Passed -or
        $Report.Failures -isnot [array] -or !$Report.Failures.Count -or
        $Report.Motion.Passed -isnot [bool] -or $Report.Motion.Results -isnot [array]) { return }
    foreach ($failure in $Report.Failures) {
        if ($failure -isnot [string] -or [string]::IsNullOrWhiteSpace($failure)) { return }
    }

    # 完整验证后再输出，避免将损坏报告的前半段当成最终结论。
    $lines = [System.Collections.Generic.List[string]]::new()
    if (-not $Report.Motion.Passed) {
        foreach ($case in $Report.Motion.Results) {
            if ($case.Passed -isnot [bool]) { return }
            if ($case.Passed) { continue }
            if ($case.Enabled -isnot [bool] -or $case.Scenario -isnot [string] -or !$case.Scenario -or
                $case.Failures -isnot [array] -or !$case.Failures.Count -or $case.Failures[0] -isnot [string] -or
                $case.SamplingWindows -isnot [array] -or $case.StarvedAttempts -isnot [array]) { return }
            $stall = $case.Stall
            $sample = $case.SamplingWindows | Where-Object {
                if ($null -ne $stall) { $_.Phase -ceq $stall.Phase } else { !$_.Matched }
            } | Select-Object -Last 1
            $line = "$($case.Scenario) Enabled=$($case.Enabled)"
            if ($null -ne $sample) {
                $line += " phase=$($sample.Phase) frames=$($sample.FrameCount) elapsedMs=$($sample.ElapsedMilliseconds)"
            } elseif ($null -ne $stall) { $line += " phase=$($stall.Phase)" }
            if ($null -ne $stall) { $line += " gapMs=$($stall.GapMilliseconds)" }
            $lines.Add("$line retries=$($case.StarvedAttempts.Count) $($case.Failures[0])")
        }
    }
    $lines
    $Report.Failures
}

function Get-SuiteStageFailureExcerpt {
    <#
    .SYNOPSIS
        失败阶段 err 日志的摘要：从最后一个 PowerShell 错误块（`Line |` 标记的上一行）起取若干行，没有错误块时取末尾。
        以 75 退出的阶段把参考基线延后清单写在日志末尾，直接取末尾。
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object] $Stage,
        [ValidateRange(1, 200)] [int] $MaxLines = 12,
        [ValidateRange(40, 4000)] [int] $MaxLineLength = 300
    )
    # 仅解析有明确 stdout 合同的阶段。负例的 stderr 仍保留作补充诊断。
    if ($Stage.Stage -cin @('Tooling', 'ValidationHarness') -and $null -ne $Stage.PSObject.Properties['Stdout'] -and [IO.File]::Exists([string]$Stage.Stdout)) {
        try {
            $report = [IO.File]::ReadAllText([string]$Stage.Stdout,[Text.UTF8Encoding]::new($false,$true)) | ConvertFrom-Json -Depth 20
            $messages = @(
                if ($Stage.Stage -ceq 'ValidationHarness') { Get-PopupFailureLines -Report $report }
                elseif ($report.Valid -is [bool] -and -not $report.Valid) {
                    foreach ($check in $report.Checks) {
                        if ($check.Status -ceq 'failed') { '{0}: {1}' -f $check.Name, $check.Detail }
                    }
                }
            )
            if ($messages.Count -gt 0) {
                $summaryLines = @($messages | Select-Object -First $MaxLines | ForEach-Object {
                    $line = [string]$_ -replace '\s+', ' '
                    if ($line.Length -gt $MaxLineLength) { $line.Substring(0,$MaxLineLength) + '…' } else { $line }
                })
                $diagnosticStage = [pscustomobject]@{
                    Stage='Diagnostics';Stderr=$Stage.Stderr
                    LauncherStderr=$(if ($null -ne $Stage.PSObject.Properties['LauncherStderr']) { $Stage.LauncherStderr } else { $null })
                }
                $diagnostics = Get-SuiteStageFailureExcerpt -Stage $diagnosticStage -MaxLines $MaxLines -MaxLineLength $MaxLineLength
                return [pscustomobject]@{Path=[string]$Stage.Stdout;Lines=$summaryLines;Diagnostics=$diagnostics}
            }
        } catch [System.ArgumentException], [System.IO.IOException], [System.Management.Automation.RuntimeException] {
            # 无有效的阶段级结果（包括截断或非JSON输出）时，保留原有stderr/launcher回退。
        }
    }
    foreach ($property in @('Stderr', 'LauncherStderr')) {
        $path = if ($null -ne $Stage.PSObject.Properties[$property]) { [string] $Stage.$property } else { '' }
        if ([string]::IsNullOrWhiteSpace($path) -or -not [System.IO.File]::Exists($path)) { continue }
        $lines = @(Read-SuiteLogLines $path | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($lines.Count -eq 0) { continue }
        $marker = -1
        $pendingBaseline = $null -ne $Stage.PSObject.Properties['ExitCode'] -and $Stage.ExitCode -eq $script:ReferenceBaselinePendingExitCode
        if (-not $pendingBaseline) {
            for ($index = $lines.Count - 1; $index -ge 0; $index--) {
                if ($lines[$index] -match '^\s*Line \|') { $marker = $index; break }
            }
        }
        $first = if ($marker -ge 0) { [Math]::Max(0, $marker - 1) } else { [Math]::Max(0, $lines.Count - $MaxLines) }
        $last = [Math]::Min($lines.Count, $first + $MaxLines) - 1
        return [pscustomobject]@{
            Path = $path
            Lines = @($lines[$first..$last] | ForEach-Object {
                    if ($_.Length -gt $MaxLineLength) { $_.Substring(0, $MaxLineLength) + '…' } else { $_ }
                })
        }
    }
    return $null
}

Export-ModuleMember -Function Invoke-SuiteRun, Read-SuiteRun, Test-SuiteProcessIdentity, Get-SuiteStageFailureExcerpt, Test-CountdownSuiteCompletion
