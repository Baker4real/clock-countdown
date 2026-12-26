#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Json,
    [string] $Check = 'All',
    [ValidateRange(1, 8)] [int] $MaxParallel = 4,
    [string] $BaseCommit = $env:COUNTDOWN_DIFF_BASE,
    [string] $CandidateCommit = $env:COUNTDOWN_DIFF_CANDIDATE,
    [ValidateSet('Index','Commit')][string] $EvidenceSource = $(if ($env:GITHUB_ACTIONS -eq 'true') { 'Commit' } else { 'Index' }),
    [string] $EvidenceCommit = 'HEAD'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

[System.Text.Encoding]::RegisterProvider([System.Text.CodePagesEncodingProvider]::Instance)
$script:ToolingOemFallbackEncoding = try {
    [System.Text.Encoding]::GetEncoding([System.Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)
}
catch {
    [System.Console]::OutputEncoding
}
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = $utf8NoBom
[Console]::OutputEncoding = $utf8NoBom
$OutputEncoding = $utf8NoBom

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$failures = [System.Collections.Generic.List[string]]::new()
$checks = [System.Collections.Generic.List[object]]::new()

# 子测试通过后不该在 logs\ 或仓库根留下 *-test-* 测试根（2026-10-25 清场时两处共堆了 93 个）。每登记一项检查就比一次两处的
# 目录，新出现的归给这一项：通过的算泄漏，由末尾的 tests:leftover-test-roots 判失败；失败的是留作现场，记进它自己的 Detail。
function Get-ToolingTestRoots {
    foreach ($parent in @($repoRoot, (Join-Path $repoRoot 'logs'))) {
        if (Test-Path -LiteralPath $parent -PathType Container) {
            Get-ChildItem -LiteralPath $parent -Directory -Filter '*-test-*' -Force | ForEach-Object { $_.FullName }
        }
    }
}
$testRootsSeen = [System.Collections.Generic.HashSet[string]]::new([string[]] @(Get-ToolingTestRoots), [System.StringComparer]::OrdinalIgnoreCase)
$testRootLeaks = [System.Collections.Generic.List[string]]::new()
$script:SuspendPerCheckRootLeakScan = $false

function Add-ToolingCheck {
    param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [bool] $Passed, [string] $Detail = '')
    if (-not $script:SuspendPerCheckRootLeakScan) {
        $newRoots = @(Get-ToolingTestRoots | Where-Object { $testRootsSeen.Add($_) } | ForEach-Object { [System.IO.Path]::GetRelativePath($repoRoot, $_) })
        if ($newRoots.Count -gt 0) {
            if ($Passed) { $testRootLeaks.Add("$Name 通过却留下 $($newRoots -join '、')") } else { $Detail = "$Detail；失败现场：$($newRoots -join '、')" }
        }
    }
    $checks.Add([pscustomobject]@{ Name = $Name; Status = if ($Passed) { 'processed' } else { 'failed' }; Detail = $Detail })
    if (-not $Passed) { $failures.Add("$Name：$Detail") }
}

function Test-RequiredPath {
    param([Parameter(Mandatory)] [string] $RelativePath)
    $path = Join-Path $repoRoot $RelativePath
    $exists = Test-Path -LiteralPath $path -PathType Leaf
    $detail = if ($exists) { 'exists' } else { 'missing' }
    Add-ToolingCheck -Name "path:$RelativePath" -Passed $exists -Detail $detail
}

Import-Module (Join-Path $PSScriptRoot 'Countdown.Tooling.XamlGuards.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.Tooling.CSharpGuards.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.Tooling.PowerShellGuards.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.Tooling.BaselineGuards.psm1') -Force

$requiredPaths = @(
    'Countdown.CSharp.Tests.ExternalClose.ps1',
    'global.json',
    'README.md',
    'docs/agents/issue-acceptance.json',
    'docs/agents/issue-acceptance.md',
    'tools/Test-IssueAcceptance.ps1',
    'tools/Test-CountdownTicketCoverage.ps1',
    'tools/Test-CountdownTicketCoverage.Tests.ps1',
    'tools/Invoke-IssueWriteback.ps1',
    'tools/Test-IssueWriteback.ps1',
    'tools/Test-CountdownPublicationDiff.ps1',
    'tools/Test-CountdownPublicationDiff.Tests.ps1',
    'tools/Test-CountdownUtf8BomDrift.ps1',
    'tools/Invoke-CountdownPreCommit.ps1',
    'tools/Test-DesignTokenDrift.ps1',
    'tools/Test-CountdownBuildPreflight.ps1',
    'tools/Test-BuildPreflightContract.ps1',
    'tools/Countdown.BuildPreflight.psm1',
    'tools/Countdown.NativeHelpers.psm1',
    'tools/Test-CountdownNativeHelpers.ps1',
    'tools/Countdown.WindowFactManifest.psm1',
    'tools/Invoke-CountdownCoreSegment.ps1',
    'tools/Test-CountdownCoreSegment.ps1',
    'tools/Countdown.SuiteRun.psm1',
    'tools/Test-SuiteRunLifecycle.ps1',
    'tools/Test-SuiteIsolationGuard.ps1',
    'tools/Get-CountdownSuiteEvidence.ps1',
    'tools/Test-SuiteInspection.ps1',
    'tools/Countdown.SuiteStages.psm1',
    'tools/Invoke-CountdownSuiteLowImpact.ps1',
    'tools/Countdown.IdleProcessorMeasurement.psm1',
    'tools/Measure-CountdownIdleProcessor.ps1',
    'tools/Invoke-CountdownIdleMeasurementChild.ps1',
    'tools/Test-CountdownIdleProcessorMeasurement.ps1',
    'tools/Test-CountdownIdleMeasurementChild.ps1',
    'tools/Test-CountdownIdleMeasurementChildFixture.ps1',
    'tools/Test-CountdownWindowPreflight.ps1',
    'tools/Test-CountdownValidationExtraction.ps1',
    'tools/Test-CountdownValidationEntryPoint.ps1',
    'tools/Countdown.Tooling.XamlGuards.psm1',
    'tools/Countdown.Tooling.CSharpGuards.psm1',
    'tools/Countdown.Tooling.PowerShellGuards.psm1',
    'tools/Countdown.Tooling.BaselineGuards.psm1'
)

# 懒加载的共享源码快照，保证 -Check All 复用单次读取、单项 -Check <Name> 按需最小读取。
$toolingCache = @{
    XamlByName = $null
    AppCodeByName = $null
    WindowVerificationCSharp = $null
    RepoScriptFiles = $null
}

function Get-CachedAppXaml {
    if ($null -eq $toolingCache.XamlByName) {
        $toolingCache.XamlByName = Get-ToolingApplicationXamlByName -RepositoryRoot $repoRoot
    }
    $toolingCache.XamlByName
}

function Get-CachedAppCode {
    if ($null -eq $toolingCache.AppCodeByName) {
        $toolingCache.AppCodeByName = Get-ToolingApplicationCodeByName -RepositoryRoot $repoRoot
    }
    $toolingCache.AppCodeByName
}

function Get-CachedWindowVerificationCSharp {
    if ($null -eq $toolingCache.WindowVerificationCSharp) {
        $toolingCache.WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $repoRoot
    }
    $toolingCache.WindowVerificationCSharp
}

function Get-CachedRepoScriptFiles {
    if ($null -eq $toolingCache.RepoScriptFiles) {
        $toolingCache.RepoScriptFiles = @(@(
            Get-ChildItem -LiteralPath $repoRoot -File
            Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }
    $toolingCache.RepoScriptFiles
}

$pwshExe = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source

function ConvertFrom-ToolingProcessBytes {
    param([byte[]] $Bytes)
    if ($null -eq $Bytes -or $Bytes.Length -eq 0) { return '' }
    try {
        return [System.Text.UTF8Encoding]::new($false, $true).GetString($Bytes)
    }
    catch [System.Text.DecoderFallbackException] {
        return $script:ToolingOemFallbackEncoding.GetString($Bytes)
    }
}

function Start-ToolingChildProcess {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $ScriptPath,
        [string[]] $ArgumentList = @()
    )

    $psi = [System.Diagnostics.ProcessStartInfo]::new($pwshExe)
    $psi.WorkingDirectory = $repoRoot
    $psi.UseShellExecute = $false
    # 继承父进程已切到 UTF-8 (CP65001) 的隐藏/父控制台；CreateNoWindow=$true 会新建 OS OEM 代码页控制台（en-US CI 为 CP437），导致子/孙 pwsh 中文输出变成 '????'。
    $psi.CreateNoWindow = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($baseArg in @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $ScriptPath)) {
        [void]$psi.ArgumentList.Add($baseArg)
    }
    foreach ($extraArg in $ArgumentList) {
        [void]$psi.ArgumentList.Add($extraArg)
    }
    $proc = [System.Diagnostics.Process]::new()
    $proc.StartInfo = $psi
    if (-not $proc.Start()) {
        $proc.Dispose()
        throw "无法启动 Tooling 子检查进程：$Name ($ScriptPath)"
    }
    $stdoutBuffer = [System.IO.MemoryStream]::new()
    $stderrBuffer = [System.IO.MemoryStream]::new()
    [pscustomobject]@{
        Name = $Name
        Process = $proc
        StdoutBuffer = $stdoutBuffer
        StderrBuffer = $stderrBuffer
        StdoutTask = $proc.StandardOutput.BaseStream.CopyToAsync($stdoutBuffer)
        StderrTask = $proc.StandardError.BaseStream.CopyToAsync($stderrBuffer)
    }
}

function Complete-ToolingChildProcess {
    param([Parameter(Mandatory)] [object] $Handle)
    [void]$Handle.Process.WaitForExit()
    [void]$Handle.StdoutTask.GetAwaiter().GetResult()
    [void]$Handle.StderrTask.GetAwaiter().GetResult()
    $stdout = ConvertFrom-ToolingProcessBytes -Bytes $Handle.StdoutBuffer.ToArray()
    $stderr = ConvertFrom-ToolingProcessBytes -Bytes $Handle.StderrBuffer.ToArray()
    $exitCode = $Handle.Process.ExitCode
    $Handle.StdoutBuffer.Dispose()
    $Handle.StderrBuffer.Dispose()
    $Handle.Process.Dispose()
    [pscustomobject]@{
        Name = $Handle.Name
        ExitCode = $exitCode
        Stdout = $stdout
        Stderr = $stderr
    }
}

function Format-ToolingCombinedOutput {
    param([AllowNull()] [string] $Stdout, [AllowNull()] [string] $Stderr)
    $parts = @($Stdout, $Stderr) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    (($parts -join ' ') -replace '\s+', ' ').Trim()
}

$checkRegistry = [ordered]@{}
function Register-ToolingCheck {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [scriptblock] $Action
    )
    $checkRegistry[$Name] = [pscustomobject]@{ Kind = 'Inline'; Name = $Name; Action = $Action }
}

function Register-ToolingChildCheck {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $ScriptPath,
        [string[]] $ArgumentList = @(),
        [int] $Weight = 1,
        [Parameter(Mandatory)] [scriptblock] $Evaluator
    )
    $checkRegistry[$Name] = [pscustomobject]@{
        Kind = 'Child'
        Name = $Name
        ScriptPath = $ScriptPath
        ArgumentList = $ArgumentList
        Weight = $Weight
        Evaluator = $Evaluator
    }
}

function Invoke-ToolingChildEvaluation {
    param(
        [Parameter(Mandatory)] [object] $Entry,
        [Parameter(Mandatory)] [object] $Outcome
    )
    try {
        & $Entry.Evaluator $Outcome.ExitCode $Outcome.Stdout $Outcome.Stderr
    }
    catch {
        $combined = Format-ToolingCombinedOutput -Stdout $Outcome.Stdout -Stderr $Outcome.Stderr
        Add-ToolingCheck -Name $Entry.Name -Passed $false -Detail ("子检查解析异常（exit=$($Outcome.ExitCode)）：$($_.Exception.Message)；输出：$combined")
    }
}

Register-ToolingCheck -Name 'required-paths' -Action {
    foreach ($requiredPath in $requiredPaths) { Test-RequiredPath -RelativePath $requiredPath }
}

Register-ToolingChildCheck -Name 'ticket-coverage:regression' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownTicketCoverage.Tests.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $coverageTest = $stdout | ConvertFrom-Json
    Add-ToolingCheck -Name 'ticket-coverage:regression' -Passed ($exitCode -eq 0 -and [bool] $coverageTest.Valid) -Detail ($coverageTest | ConvertTo-Json -Compress)
}

Register-ToolingCheck -Name 'issue-acceptance:self-test' -Action {
    $schemaTest = & (Join-Path $PSScriptRoot 'Test-IssueAcceptance.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
    $schemaPathAliasOk = (Get-Command (Join-Path $PSScriptRoot 'Test-IssueAcceptance.ps1')).Parameters['RecordPath'].Aliases -contains 'Path'
    Add-ToolingCheck -Name 'issue-acceptance:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $schemaTest.Valid -and $schemaPathAliasOk) -Detail ("$($schemaTest | ConvertTo-Json -Compress); pathAlias=$schemaPathAliasOk")
}

Register-ToolingCheck -Name 'issue-writeback:self-test' -Action {
    $writebackTest = & (Join-Path $PSScriptRoot 'Invoke-IssueWriteback.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
    $writebackPathAliasOk = (Get-Command (Join-Path $PSScriptRoot 'Invoke-IssueWriteback.ps1')).Parameters['RecordPath'].Aliases -contains 'Path'
    Add-ToolingCheck -Name 'issue-writeback:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $writebackTest.Valid -and $writebackPathAliasOk) -Detail ("$($writebackTest | ConvertTo-Json -Compress); pathAlias=$writebackPathAliasOk")
}

Register-ToolingChildCheck -Name 'issue-writeback:regression' -ScriptPath (Join-Path $PSScriptRoot 'Test-IssueWriteback.ps1') -ArgumentList @('-Json') -Weight 23 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $writebackRegression = $stdout | ConvertFrom-Json -Depth 20
    $writebackPassed = $exitCode -eq 0 -and [bool] $writebackRegression.Valid -and !(Test-Path -LiteralPath $writebackRegression.Root)
    Add-ToolingCheck -Name 'issue-writeback:regression' -Passed $writebackPassed -Detail ($writebackRegression | ConvertTo-Json -Compress -Depth 20)
}

Register-ToolingChildCheck -Name 'publication-diff:regression' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.Tests.ps1') -ArgumentList @('-Json') -Weight 10 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $diffRegression = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'publication-diff:regression' -Passed ($exitCode -eq 0 -and [bool] $diffRegression.Valid) -Detail ($diffRegression | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'design-token:self-test' -ScriptPath (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -ArgumentList @('-SelfTest', '-Json') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $designTokenSelfTest = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'design-token:self-test' -Passed ($exitCode -eq 0 -and [bool] $designTokenSelfTest.Valid) -Detail ($designTokenSelfTest | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'design-token:drift' -ScriptPath (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -ArgumentList @('-Json') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $designTokenDrift = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'design-token:drift' -Passed ($exitCode -eq 0 -and [bool] $designTokenDrift.Valid) -Detail ($designTokenDrift | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'core-segment:self-test' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownCoreSegment.ps1') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'core-segment:self-test' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'idle-processor:report-write-sharing-retry' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownIdleReportWrite.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $idleReportWriteReport = $stdout | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'idle-processor:report-write-sharing-retry' -Passed ($exitCode -eq 0 -and [bool] $idleReportWriteReport.Valid) -Detail $stdout.Trim()
}

Register-ToolingChildCheck -Name 'idle-processor:self-test' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownIdleProcessorMeasurement.ps1') -Weight 16 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $idleProcessorReport = $stdout | ConvertFrom-Json -Depth 8
    $idleChildReportPath = [string] $idleProcessorReport.ChildIntegrationReportPath
    $idleChildReportPersisted = -not [string]::IsNullOrWhiteSpace($idleChildReportPath) -and [IO.File]::Exists($idleChildReportPath)
    Add-ToolingCheck -Name 'idle-processor:self-test' -Passed ($exitCode -eq 0 -and [bool] $idleProcessorReport.Valid) -Detail (($idleProcessorReport.Failures -join '; ') + "; childReport=$idleChildReportPath")
    Add-ToolingCheck -Name 'idle-processor:child-report-persisted' -Passed $idleChildReportPersisted -Detail "childReport=$idleChildReportPath"
}

Register-ToolingChildCheck -Name 'deployment:Test-CountdownWindowPreflightContract.ps1' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownWindowPreflightContract.ps1') -ArgumentList @('-Json') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $windowPreflightContract = $stdout | ConvertFrom-Json -Depth 12 -ErrorAction Stop
    Add-ToolingCheck -Name 'deployment:Test-CountdownWindowPreflightContract.ps1' -Passed ($exitCode -eq 0 -and [bool]$windowPreflightContract.Valid) -Detail ($windowPreflightContract | ConvertTo-Json -Compress -Depth 12)
}

Register-ToolingChildCheck -Name 'validation:extraction-source-ownership' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $validationExtraction = $stdout | ConvertFrom-Json -Depth 8 -ErrorAction Stop
    Add-ToolingCheck -Name 'validation:extraction-source-ownership' -Passed ($exitCode -eq 0 -and [int]$validationExtraction.FailureCount -eq 0) -Detail ($validationExtraction | ConvertTo-Json -Compress -Depth 8)
}

Register-ToolingChildCheck -Name 'validation:extraction-recursive-negative-control' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') -ArgumentList @('-SelfTest') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $validationExtractionSelfTest = $stdout | ConvertFrom-Json -Depth 8 -ErrorAction Stop
    Add-ToolingCheck -Name 'validation:extraction-recursive-negative-control' -Passed ($exitCode -eq 0 -and [bool]$validationExtractionSelfTest.Valid) -Detail ($validationExtractionSelfTest | ConvertTo-Json -Compress -Depth 8)
}

Register-ToolingCheck -Name 'ci:local-parity' -Action {
    $r = Invoke-ToolingCiLocalParityCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'ci:local-parity' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'ci:idle-child-report-artifact' -Action {
    $r = Invoke-ToolingCiIdleChildArtifactCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'ci:idle-child-report-artifact' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'ci:display-before-geometry' -Action {
    $r = Invoke-ToolingCiDisplayBeforeGeometryCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'ci:display-before-geometry' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'ci:pwsh-run-syntax' -Action {
    $r = Invoke-ToolingCiPwshRunSyntaxCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'ci:pwsh-run-syntax' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:parse' -Action {
    $r = Invoke-ToolingPowerShellParseCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'powershell:parse' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'process-capture:explicit-encoding' -Action {
    $r = Invoke-ToolingProcessCaptureEncodingCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'process-capture:explicit-encoding' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'tooling:child-utf8-console' -Action {
    $r = Invoke-ToolingChildUtf8ConsoleCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'tooling:child-utf8-console' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingChildCheck -Name 'build-preflight:contract' -ScriptPath (Join-Path $PSScriptRoot 'Test-BuildPreflightContract.ps1') -ArgumentList @('-RepositoryRoot', $repoRoot) -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'build-preflight:contract' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'suite-run:lifecycle' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteRunLifecycle.ps1') -Weight 7 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:lifecycle' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'isolation:guard' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteIsolationGuard.ps1') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'isolation:guard' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingCheck -Name 'tooling:no-orphan-test-scripts' -Action {
    $r = Invoke-ToolingNoOrphanTestScriptsCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'tooling:no-orphan-test-scripts' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingChildCheck -Name 'isolation:crash-dialog-watchdog' -ScriptPath (Join-Path $PSScriptRoot 'Test-IsolatedCrashDialogWatchdog.ps1') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'isolation:crash-dialog-watchdog' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'native-helpers:unit-tests' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownNativeHelpers.ps1') -Weight 4 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $nativeHelpersReport = $stdout | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'native-helpers:unit-tests' -Passed ($exitCode -eq 0 -and [bool] $nativeHelpersReport.Valid) -Detail $stdout.Trim()
}

Register-ToolingChildCheck -Name 'suite-run:state-write-retry' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteRunStateWrite.ps1') -Weight 3 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:state-write-retry' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'suite-run:read-only-evidence' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteInspection.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:read-only-evidence' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'suite-run:screenshot-retention' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteScreenshotRetention.ps1') -Weight 4 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:screenshot-retention' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'suite-run:failure-excerpt' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteStageFailureExcerpt.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:failure-excerpt' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'suite-run:load-preflight' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteLoadPreflight.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'suite-run:load-preflight' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'visual-baseline:dpi-preflight-self-test' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownVisualBaselineDpi.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $visualBaselineDpiReport = $stdout | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'visual-baseline:dpi-preflight-self-test' -Passed ($exitCode -eq 0 -and [bool] $visualBaselineDpiReport.Valid) -Detail $stdout.Trim()
}

Register-ToolingChildCheck -Name 'visual-baseline:previous-version-retention' -ScriptPath (Join-Path $PSScriptRoot 'Test-VisualBaselineRetention.ps1') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'visual-baseline:previous-version-retention' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'visual-baseline:compare-from-commit' -ScriptPath (Join-Path $PSScriptRoot 'Test-CompareCountdownVisualBaseline.ps1') -Weight 2 -Evaluator {
    param($exitCode, $stdout, $stderr)
    Add-ToolingCheck -Name 'visual-baseline:compare-from-commit' -Passed ($exitCode -eq 0) -Detail (Format-ToolingCombinedOutput -Stdout $stdout -Stderr $stderr)
}

Register-ToolingChildCheck -Name 'publication-evidence:regression' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.Tests.ps1') -ArgumentList @('-Json') -Weight 18 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $evidenceRegression = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'publication-evidence:regression' -Passed ($exitCode -eq 0 -and $evidenceRegression.Valid) -Detail ($evidenceRegression | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'docs:local-links' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.ps1') -ArgumentList @('-RepositoryRoot', $repoRoot, '-Source', $EvidenceSource, '-Commit', $EvidenceCommit, '-Json') -Weight 11 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $publicationEvidence = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'docs:local-links' -Passed ($exitCode -eq 0 -and [bool] $publicationEvidence.Valid) -Detail ($publicationEvidence | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'suite-run:closeout-contract' -ScriptPath (Join-Path $PSScriptRoot 'Test-SuiteCompletion.ps1') -ArgumentList @('-Json') -Weight 11 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $completionRegression = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'suite-run:closeout-contract' -Passed ($exitCode -eq 0 -and $completionRegression.Valid) -Detail ($completionRegression | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'visual-baseline:fixture-shape' -Action {
    $r = Invoke-ToolingVisualBaselineFixtureShapeCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'visual-baseline:fixture-shape' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'visual-baseline:design-anchors' -Action {
    $r = Invoke-ToolingVisualBaselineDesignAnchorsCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'visual-baseline:design-anchors' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'visual-baseline:evidence-bindings' -Action {
    $r = Invoke-ToolingVisualBaselineEvidenceBindingsCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'visual-baseline:evidence-bindings' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'build:incremental-assets-rid-guard' -Action {
    $r = Invoke-ToolingIncrementalAssetsRidGuardCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'build:incremental-assets-rid-guard' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'release-contract:csproj-content-parity' -Action {
    $r = Invoke-ToolingCsprojContentParityCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'release-contract:csproj-content-parity' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'validation:control-name-lookups' -Action {
    $r = Invoke-ToolingControlNameLookupsCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'validation:control-name-lookups' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'validation:fact-registry-parity' -Action {
    $r = Invoke-ToolingFactRegistryParityCheck -RepositoryRoot $repoRoot -WindowVerificationCSharp (Get-CachedWindowVerificationCSharp)
    Add-ToolingCheck -Name 'validation:fact-registry-parity' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'validation:helper-deduplication' -Action {
    $r = Invoke-ToolingWindowVerificationHelperDedupCheck -RepositoryRoot $repoRoot -WindowVerificationCSharp (Get-CachedWindowVerificationCSharp)
    Add-ToolingCheck -Name 'validation:helper-deduplication' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:no-hardcoded-window-facts' -Action {
    $r = Invoke-ToolingNoHardcodedWindowFactsCheck -RepositoryRoot $repoRoot -WindowVerificationCSharp (Get-CachedWindowVerificationCSharp)
    Add-ToolingCheck -Name 'powershell:no-hardcoded-window-facts' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'validation:reminder-center-finally-force-close' -Action {
    $r = Invoke-ToolingReminderCenterFinallyForceCloseCheck -RepositoryRoot $repoRoot -WindowVerificationCSharp (Get-CachedWindowVerificationCSharp)
    Add-ToolingCheck -Name 'validation:reminder-center-finally-force-close' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'validation:labeled-by-peer-materialized' -Action {
    $r = Invoke-ToolingLabeledByPeerMaterializedCheck -RepositoryRoot $repoRoot -WindowVerificationCSharp (Get-CachedWindowVerificationCSharp)
    Add-ToolingCheck -Name 'validation:labeled-by-peer-materialized' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:focus-visual-style-null' -Action {
    $r = Invoke-ToolingFocusVisualStyleCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml)
    Add-ToolingCheck -Name 'xaml:focus-visual-style-null' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:motion-surface-border-brush' -Action {
    $r = Invoke-ToolingMotionSurfaceBorderBrushCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml)
    Add-ToolingCheck -Name 'xaml:motion-surface-border-brush' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:content-host-single-padding' -Action {
    $r = Invoke-ToolingContentHostSinglePaddingCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml)
    Add-ToolingCheck -Name 'xaml:content-host-single-padding' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:button-surface-zero-margin' -Action {
    $r = Invoke-ToolingButtonSurfaceZeroMarginCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml)
    Add-ToolingCheck -Name 'xaml:button-surface-zero-margin' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'glossary:context-md-format' -Action {
    $r = Invoke-ToolingGlossaryFormatCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'glossary:context-md-format' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:window-uifont-family' -Action {
    $r = Invoke-ToolingWindowUiFontFamilyCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml) -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'xaml:window-uifont-family' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:no-raw-decorative-image' -Action {
    $r = Invoke-ToolingNoRawDecorativeImageCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml)
    Add-ToolingCheck -Name 'xaml:no-raw-decorative-image' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'xaml:transparent-fixed-window-dpi-guard' -Action {
    $r = Invoke-ToolingTransparentFixedWindowDpiGuardCheck -RepositoryRoot $repoRoot -XamlByName (Get-CachedAppXaml) -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'xaml:transparent-fixed-window-dpi-guard' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:no-mainwindow-static-refs' -Action {
    $r = Invoke-ToolingNoMainWindowStaticRefsCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:no-mainwindow-static-refs' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:no-raw-pinvoke' -Action {
    $r = Invoke-ToolingNoRawPInvokeCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:no-raw-pinvoke' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:no-scattered-brush-resource-writes' -Action {
    $r = Invoke-ToolingNoScatteredBrushWritesCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:no-scattered-brush-resource-writes' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:paired-event-unsubscriptions' -Action {
    $r = Invoke-ToolingPairedEventUnsubscriptionCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:paired-event-unsubscriptions' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:no-manager-host-downcast' -Action {
    $r = Invoke-ToolingNoManagerHostDowncastCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:no-manager-host-downcast' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:product-validation-hook-ceiling' -Action {
    $r = Invoke-ToolingProductValidationHookCeilingCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:product-validation-hook-ceiling' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:forced-move-item' -Action {
    $r = Invoke-ToolingForcedMoveItemCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'powershell:forced-move-item' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:external-script-invocation' -Action {
    $r = Invoke-ToolingExternalScriptInvocationCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:external-script-invocation' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'csharp:path-icon-explicit-bounds' -Action {
    $r = Invoke-ToolingCSharpPathIconBoundsCheck -RepositoryRoot $repoRoot -CodeByName (Get-CachedAppCode)
    Add-ToolingCheck -Name 'csharp:path-icon-explicit-bounds' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:mixed-select-object-stream' -Action {
    $r = Invoke-ToolingMixedSelectObjectStreamCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:mixed-select-object-stream' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:ci-portable-temp-and-no-hardlink' -Action {
    $r = Invoke-ToolingCiPortableTempAndHardlinkCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:ci-portable-temp-and-no-hardlink' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:native-helpers-single-source' -Action {
    $r = Invoke-ToolingNativeHelpersSingleSourceCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:native-helpers-single-source' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:no-wpf-add-type-in-tools' -Action {
    $r = Invoke-ToolingNoWpfAddTypeInToolsCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:no-wpf-add-type-in-tools' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'powershell:no-wscript-shell-shortcut' -Action {
    $r = Invoke-ToolingNoWScriptShellShortcutCheck -RepositoryRoot $repoRoot -ScriptFiles (Get-CachedRepoScriptFiles)
    Add-ToolingCheck -Name 'powershell:no-wscript-shell-shortcut' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingChildCheck -Name 'live-window-inspector:self-test' -ScriptPath (Join-Path $PSScriptRoot 'Inspect-CountdownLiveWindow.ps1') -ArgumentList @('-SelfTest', '-Json') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $liveInspectorReport = $stdout | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'live-window-inspector:self-test' -Passed ($exitCode -eq 0 -and [bool] $liveInspectorReport.Valid) -Detail $stdout.Trim()
}

Register-ToolingCheck -Name 'installer:transient-lock-retry-budget' -Action {
    $r = Invoke-ToolingInstallerRetryBudgetCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'installer:transient-lock-retry-budget' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'suite:non-interactive-stage-validation' -Action {
    $r = Invoke-ToolingSuiteNonInteractiveStageCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'suite:non-interactive-stage-validation' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'visual-baseline:core-source-coverage' -Action {
    $r = Invoke-ToolingCoreVisualBaselineCoverageCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'visual-baseline:core-source-coverage' -Passed $r.Passed -Detail $r.Detail
}

if ([string]::IsNullOrWhiteSpace($BaseCommit)) { $BaseCommit = 'origin/main' }
if ([string]::IsNullOrWhiteSpace($CandidateCommit)) { $CandidateCommit = 'HEAD' }

Register-ToolingChildCheck -Name 'git:publication-diff-check' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.ps1') -ArgumentList @('-RepositoryRoot', $repoRoot, '-BaseCommit', $BaseCommit, '-CandidateCommit', $CandidateCommit, '-Json') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $diffCheck = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'git:publication-diff-check' -Passed ($exitCode -eq 0 -and [bool] $diffCheck.Valid) -Detail ($diffCheck | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'utf8-bom-drift:self-test' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -ArgumentList @('-SelfTest', '-Json') -Weight 5 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $bomSelfTest = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'utf8-bom-drift:self-test' -Passed ($exitCode -eq 0 -and [bool] $bomSelfTest.Valid) -Detail ($bomSelfTest | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingChildCheck -Name 'git:utf8-bom-drift' -ScriptPath (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -ArgumentList @('-RepositoryRoot', $repoRoot, '-BaseCommit', $BaseCommit, '-CandidateCommit', $CandidateCommit, '-Json') -Weight 1 -Evaluator {
    param($exitCode, $stdout, $stderr)
    $bomDriftCheck = $stdout | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'git:utf8-bom-drift' -Passed ($exitCode -eq 0 -and [bool] $bomDriftCheck.Valid) -Detail ($bomDriftCheck | ConvertTo-Json -Compress -Depth 10)
}

if ($Check -ieq 'All') {
    if ($MaxParallel -gt 1) {
        $script:SuspendPerCheckRootLeakScan = $true
        $childQueue = [System.Collections.Generic.Queue[object]]::new()
        $childEntries = @($checkRegistry.Values | Where-Object { $_.Kind -eq 'Child' } | Sort-Object -Property @{ Expression = { $_.Weight }; Descending = $true })
        foreach ($entry in $childEntries) { $childQueue.Enqueue($entry) }

        $running = [System.Collections.Generic.List[object]]::new()
        $completedOutcomes = @{}

        $pumpPool = {
            for ($i = $running.Count - 1; $i -ge 0; $i--) {
                $slot = $running[$i]
                if ($slot.Handle.Process.HasExited) {
                    $completedOutcomes[$slot.Entry.Name] = Complete-ToolingChildProcess -Handle $slot.Handle
                    $running.RemoveAt($i)
                }
            }
            while ($running.Count -lt $MaxParallel -and $childQueue.Count -gt 0) {
                $nextEntry = $childQueue.Dequeue()
                $handle = Start-ToolingChildProcess -Name $nextEntry.Name -ScriptPath $nextEntry.ScriptPath -ArgumentList $nextEntry.ArgumentList
                $running.Add([pscustomobject]@{ Entry = $nextEntry; Handle = $handle })
            }
        }

        try {
            & $pumpPool
            foreach ($entry in @($checkRegistry.Values | Where-Object { $_.Kind -eq 'Inline' })) {
                & $entry.Action
                & $pumpPool
            }
            while ($running.Count -gt 0 -or $childQueue.Count -gt 0) {
                & $pumpPool
                if ($running.Count -gt 0) {
                    [System.Threading.Thread]::Sleep(15)
                }
            }
        }
        finally {
            foreach ($slot in $running) {
                try { if (-not $slot.Handle.Process.HasExited) { $slot.Handle.Process.Kill($true) } } catch { }
                try { $slot.Handle.Process.Dispose() } catch { }
            }
            $script:SuspendPerCheckRootLeakScan = $false
        }

        foreach ($entry in @($checkRegistry.Values | Where-Object { $_.Kind -eq 'Child' })) {
            Invoke-ToolingChildEvaluation -Entry $entry -Outcome $completedOutcomes[$entry.Name]
        }

        $finalNewRoots = @(Get-ToolingTestRoots | Where-Object { $testRootsSeen.Add($_) } | ForEach-Object { [System.IO.Path]::GetRelativePath($repoRoot, $_) })
        if ($finalNewRoots.Count -gt 0 -and $failures.Count -eq 0) {
            $testRootLeaks.Add("并发子测试通过却留下 $($finalNewRoots -join '、')")
        }
    }
    else {
        foreach ($entry in $checkRegistry.Values) {
            if ($entry.Kind -eq 'Inline') {
                & $entry.Action
            }
            else {
                $handle = Start-ToolingChildProcess -Name $entry.Name -ScriptPath $entry.ScriptPath -ArgumentList $entry.ArgumentList
                $outcome = Complete-ToolingChildProcess -Handle $handle
                Invoke-ToolingChildEvaluation -Entry $entry -Outcome $outcome
            }
        }
    }
    $testRootDetail = if ($testRootLeaks.Count -eq 0) { '通过的子测试没在 logs\ 与仓库根留下 *-test-* 测试根' } else { "$($testRootLeaks -join ' | ')：断言全部通过后删掉测试根，断言失败时才留作现场" }
    Add-ToolingCheck -Name 'tests:leftover-test-roots' -Passed ($testRootLeaks.Count -eq 0) -Detail $testRootDetail
}
else {
    $matchedKey = @($checkRegistry.Keys | Where-Object { $_ -ieq $Check } | Select-Object -First 1)
    if ($matchedKey.Count -eq 1) {
        $entry = $checkRegistry[$matchedKey[0]]
        if ($entry.Kind -eq 'Inline') {
            & $entry.Action
        }
        else {
            $handle = Start-ToolingChildProcess -Name $entry.Name -ScriptPath $entry.ScriptPath -ArgumentList $entry.ArgumentList
            $outcome = Complete-ToolingChildProcess -Handle $handle
            Invoke-ToolingChildEvaluation -Entry $entry -Outcome $outcome
        }
        if ($testRootLeaks.Count -gt 0) {
            Add-ToolingCheck -Name 'tests:leftover-test-roots' -Passed $false -Detail "$($testRootLeaks -join ' | ')：断言全部通过后删掉测试根，断言失败时才留作现场"
        }
    }
    elseif ($Check -like 'path:*') {
        $rel = $Check.Substring(5)
        Test-RequiredPath -RelativePath $rel
    }
    else {
        $availableNames = ($checkRegistry.Keys -join ', ')
        Add-ToolingCheck -Name 'tooling:check-selection' -Passed $false -Detail "未知检查项 '$Check'。可用检查项：All, $availableNames"
    }
}

$result = [pscustomobject]@{
    Valid = $failures.Count -eq 0
    Checks = @($checks)
    Failures = @($failures)
}
if ($Json) { $result | ConvertTo-Json -Depth 10 } else {
    $result | ConvertTo-Json -Depth 10
}
if ($failures.Count -gt 0) { exit 1 }
exit 0
