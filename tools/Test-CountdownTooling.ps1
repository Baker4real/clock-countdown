#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Json,
    [string] $Check = 'All',
    [string] $BaseCommit = $env:COUNTDOWN_DIFF_BASE,
    [string] $CandidateCommit = $env:COUNTDOWN_DIFF_CANDIDATE,
    [ValidateSet('Index','Commit')][string] $EvidenceSource = $(if ($env:GITHUB_ACTIONS -eq 'true') { 'Commit' } else { 'Index' }),
    [string] $EvidenceCommit = 'HEAD'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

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

function Add-ToolingCheck {
    param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [bool] $Passed, [string] $Detail = '')
    $newRoots = @(Get-ToolingTestRoots | Where-Object { $testRootsSeen.Add($_) } | ForEach-Object { [System.IO.Path]::GetRelativePath($repoRoot, $_) })
    if ($newRoots.Count -gt 0) {
        if ($Passed) { $testRootLeaks.Add("$Name 通过却留下 $($newRoots -join '、')") } else { $Detail = "$Detail；失败现场：$($newRoots -join '、')" }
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

$checkRegistry = [ordered]@{}
function Register-ToolingCheck {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [scriptblock] $Action
    )
    $checkRegistry[$Name] = $Action
}

Register-ToolingCheck -Name 'required-paths' -Action {
    foreach ($requiredPath in $requiredPaths) { Test-RequiredPath -RelativePath $requiredPath }
}

Register-ToolingCheck -Name 'ticket-coverage:regression' -Action {
    $coverageTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownTicketCoverage.Tests.ps1') | ConvertFrom-Json
    Add-ToolingCheck -Name 'ticket-coverage:regression' -Passed ($LASTEXITCODE -eq 0 -and [bool] $coverageTest.Valid) -Detail ($coverageTest | ConvertTo-Json -Compress)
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

Register-ToolingCheck -Name 'issue-writeback:regression' -Action {
    $writebackRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-IssueWriteback.ps1') -Json | ConvertFrom-Json -Depth 20
    $writebackPassed = $LASTEXITCODE -eq 0 -and [bool] $writebackRegression.Valid -and !(Test-Path -LiteralPath $writebackRegression.Root)
    Add-ToolingCheck -Name 'issue-writeback:regression' -Passed $writebackPassed -Detail ($writebackRegression | ConvertTo-Json -Compress -Depth 20)
}

Register-ToolingCheck -Name 'publication-diff:regression' -Action {
    $diffRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.Tests.ps1') -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'publication-diff:regression' -Passed ($LASTEXITCODE -eq 0 -and [bool] $diffRegression.Valid) -Detail ($diffRegression | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'design-token:self-test' -Action {
    $designTokenSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'design-token:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $designTokenSelfTest.Valid) -Detail ($designTokenSelfTest | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'design-token:drift' -Action {
    $designTokenDrift = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'design-token:drift' -Passed ($LASTEXITCODE -eq 0 -and [bool] $designTokenDrift.Valid) -Detail ($designTokenDrift | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'core-segment:self-test' -Action {
    $coreSegmentSelfTest = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownCoreSegment.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'core-segment:self-test' -Passed ($LASTEXITCODE -eq 0) -Detail (($coreSegmentSelfTest -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'idle-processor:report-write-sharing-retry' -Action {
    $idleReportWrite = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownIdleReportWrite.ps1')) -join [Environment]::NewLine
    $idleReportWriteReport = $idleReportWrite | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'idle-processor:report-write-sharing-retry' -Passed ($LASTEXITCODE -eq 0 -and [bool] $idleReportWriteReport.Valid) -Detail $idleReportWrite
}

Register-ToolingCheck -Name 'idle-processor:self-test' -Action {
    $idleProcessorSelfTest = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownIdleProcessorMeasurement.ps1')) -join [Environment]::NewLine
    $idleProcessorReport = $idleProcessorSelfTest | ConvertFrom-Json -Depth 8
    $idleChildReportPath = [string] $idleProcessorReport.ChildIntegrationReportPath
    $idleChildReportPersisted = -not [string]::IsNullOrWhiteSpace($idleChildReportPath) -and [IO.File]::Exists($idleChildReportPath)
    Add-ToolingCheck -Name 'idle-processor:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $idleProcessorReport.Valid) -Detail (($idleProcessorReport.Failures -join '; ') + "; childReport=$idleChildReportPath")
    Add-ToolingCheck -Name 'idle-processor:child-report-persisted' -Passed $idleChildReportPersisted -Detail "childReport=$idleChildReportPath"
}

Register-ToolingCheck -Name 'deployment:Test-CountdownWindowPreflightContract.ps1' -Action {
    $windowPreflightContract = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownWindowPreflightContract.ps1') -Json | ConvertFrom-Json -Depth 12 -ErrorAction Stop
    Add-ToolingCheck -Name 'deployment:Test-CountdownWindowPreflightContract.ps1' -Passed ($LASTEXITCODE -eq 0 -and [bool]$windowPreflightContract.Valid) -Detail ($windowPreflightContract | ConvertTo-Json -Compress -Depth 12)
}

Register-ToolingCheck -Name 'validation:extraction-source-ownership' -Action {
    $validationExtraction = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') | ConvertFrom-Json -Depth 8 -ErrorAction Stop
    Add-ToolingCheck -Name 'validation:extraction-source-ownership' -Passed ($LASTEXITCODE -eq 0 -and [int]$validationExtraction.FailureCount -eq 0) -Detail ($validationExtraction | ConvertTo-Json -Compress -Depth 8)
}

Register-ToolingCheck -Name 'validation:extraction-recursive-negative-control' -Action {
    $validationExtractionSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') -SelfTest | ConvertFrom-Json -Depth 8 -ErrorAction Stop
    Add-ToolingCheck -Name 'validation:extraction-recursive-negative-control' -Passed ($LASTEXITCODE -eq 0 -and [bool]$validationExtractionSelfTest.Valid) -Detail ($validationExtractionSelfTest | ConvertTo-Json -Compress -Depth 8)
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

Register-ToolingCheck -Name 'powershell:parse' -Action {
    $r = Invoke-ToolingPowerShellParseCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'powershell:parse' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'process-capture:explicit-encoding' -Action {
    $r = Invoke-ToolingProcessCaptureEncodingCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'process-capture:explicit-encoding' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'build-preflight:contract' -Action {
    $buildPreflightContract = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-BuildPreflightContract.ps1') -RepositoryRoot $repoRoot 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'build-preflight:contract' -Passed ($LASTEXITCODE -eq 0) -Detail (($buildPreflightContract -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'suite-run:lifecycle' -Action {
    $suiteRunLifecycle = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteRunLifecycle.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:lifecycle' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteRunLifecycle -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'isolation:guard' -Action {
    $suiteIsolationGuard = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteIsolationGuard.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'isolation:guard' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteIsolationGuard -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'tooling:no-orphan-test-scripts' -Action {
    $r = Invoke-ToolingNoOrphanTestScriptsCheck -RepositoryRoot $repoRoot
    Add-ToolingCheck -Name 'tooling:no-orphan-test-scripts' -Passed $r.Passed -Detail $r.Detail
}

Register-ToolingCheck -Name 'isolation:crash-dialog-watchdog' -Action {
    $crashDialogWatchdog = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-IsolatedCrashDialogWatchdog.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'isolation:crash-dialog-watchdog' -Passed ($LASTEXITCODE -eq 0) -Detail (($crashDialogWatchdog -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'native-helpers:unit-tests' -Action {
    $nativeHelpersOut = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownNativeHelpers.ps1')) -join [Environment]::NewLine
    $nativeHelpersReport = $nativeHelpersOut | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'native-helpers:unit-tests' -Passed ($LASTEXITCODE -eq 0 -and [bool] $nativeHelpersReport.Valid) -Detail $nativeHelpersOut
}

Register-ToolingCheck -Name 'suite-run:state-write-retry' -Action {
    $suiteRunStateWrite = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteRunStateWrite.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:state-write-retry' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteRunStateWrite -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'suite-run:read-only-evidence' -Action {
    $inspection = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteInspection.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:read-only-evidence' -Passed ($LASTEXITCODE -eq 0) -Detail (($inspection -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'suite-run:screenshot-retention' -Action {
    $suiteScreenshotRetention = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteScreenshotRetention.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:screenshot-retention' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteScreenshotRetention -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'suite-run:failure-excerpt' -Action {
    $suiteStageExcerpt = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteStageFailureExcerpt.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:failure-excerpt' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteStageExcerpt -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'suite-run:load-preflight' -Action {
    $suiteLoadPreflight = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteLoadPreflight.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'suite-run:load-preflight' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteLoadPreflight -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'visual-baseline:dpi-preflight-self-test' -Action {
    $visualBaselineDpi = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownVisualBaselineDpi.ps1')) -join [Environment]::NewLine
    $visualBaselineDpiReport = $visualBaselineDpi | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'visual-baseline:dpi-preflight-self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $visualBaselineDpiReport.Valid) -Detail $visualBaselineDpi
}

Register-ToolingCheck -Name 'visual-baseline:previous-version-retention' -Action {
    $visualBaselineRetention = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-VisualBaselineRetention.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'visual-baseline:previous-version-retention' -Passed ($LASTEXITCODE -eq 0) -Detail (($visualBaselineRetention -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'visual-baseline:compare-from-commit' -Action {
    $visualBaselineCompare = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CompareCountdownVisualBaseline.ps1') 2>&1 | ForEach-Object { "$_" })
    Add-ToolingCheck -Name 'visual-baseline:compare-from-commit' -Passed ($LASTEXITCODE -eq 0) -Detail (($visualBaselineCompare -join ' ') -replace '\s+', ' ')
}

Register-ToolingCheck -Name 'publication-evidence:regression' -Action {
    $evidenceRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.Tests.ps1') -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'publication-evidence:regression' -Passed ($LASTEXITCODE -eq 0 -and $evidenceRegression.Valid) -Detail ($evidenceRegression | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'docs:local-links' -Action {
    $publicationEvidence = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.ps1') -RepositoryRoot $repoRoot -Source $EvidenceSource -Commit $EvidenceCommit -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'docs:local-links' -Passed $publicationEvidence.Valid -Detail ($publicationEvidence | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'suite-run:closeout-contract' -Action {
    $completionRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteCompletion.ps1') -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'suite-run:closeout-contract' -Passed ($LASTEXITCODE -eq 0 -and $completionRegression.Valid) -Detail ($completionRegression | ConvertTo-Json -Compress -Depth 10)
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

Register-ToolingCheck -Name 'live-window-inspector:self-test' -Action {
    $liveInspectorOut = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Inspect-CountdownLiveWindow.ps1') -SelfTest -Json) -join [Environment]::NewLine
    $liveInspectorReport = $liveInspectorOut | ConvertFrom-Json -Depth 8
    Add-ToolingCheck -Name 'live-window-inspector:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $liveInspectorReport.Valid) -Detail $liveInspectorOut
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

Register-ToolingCheck -Name 'git:publication-diff-check' -Action {
    $diffCheck = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.ps1') -RepositoryRoot $repoRoot -BaseCommit $BaseCommit -CandidateCommit $CandidateCommit -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'git:publication-diff-check' -Passed ($LASTEXITCODE -eq 0 -and [bool] $diffCheck.Valid) -Detail ($diffCheck | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'utf8-bom-drift:self-test' -Action {
    $bomSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'utf8-bom-drift:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $bomSelfTest.Valid) -Detail ($bomSelfTest | ConvertTo-Json -Compress -Depth 10)
}

Register-ToolingCheck -Name 'git:utf8-bom-drift' -Action {
    $bomDriftCheck = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -RepositoryRoot $repoRoot -BaseCommit $BaseCommit -CandidateCommit $CandidateCommit -Json | ConvertFrom-Json -Depth 10
    Add-ToolingCheck -Name 'git:utf8-bom-drift' -Passed ($LASTEXITCODE -eq 0 -and [bool] $bomDriftCheck.Valid) -Detail ($bomDriftCheck | ConvertTo-Json -Compress -Depth 10)
}

if ($Check -ieq 'All') {
    foreach ($entry in $checkRegistry.GetEnumerator()) {
        & $entry.Value
    }
    $testRootDetail = if ($testRootLeaks.Count -eq 0) { '通过的子测试没在 logs\ 与仓库根留下 *-test-* 测试根' } else { "$($testRootLeaks -join ' | ')：断言全部通过后删掉测试根，断言失败时才留作现场" }
    Add-ToolingCheck -Name 'tests:leftover-test-roots' -Passed ($testRootLeaks.Count -eq 0) -Detail $testRootDetail
}
else {
    $matchedKey = @($checkRegistry.Keys | Where-Object { $_ -ieq $Check } | Select-Object -First 1)
    if ($matchedKey.Count -eq 1) {
        & $checkRegistry[$matchedKey[0]]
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
