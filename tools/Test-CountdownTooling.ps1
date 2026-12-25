#requires -Version 7.0
[CmdletBinding()]
param(
    [switch] $Json,
    [ValidateSet('All')] [string] $Check = 'All',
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

foreach ($requiredPath in @(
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
        'tools/PopupValidationContract.cs'
    )) { Test-RequiredPath -RelativePath $requiredPath }

$coverageTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownTicketCoverage.Tests.ps1') | ConvertFrom-Json
Add-ToolingCheck -Name 'ticket-coverage:regression' -Passed ($LASTEXITCODE -eq 0 -and [bool] $coverageTest.Valid) -Detail ($coverageTest | ConvertTo-Json -Compress)
$schemaTest = & (Join-Path $PSScriptRoot 'Test-IssueAcceptance.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
$schemaPathAliasOk = (Get-Command (Join-Path $PSScriptRoot 'Test-IssueAcceptance.ps1')).Parameters['RecordPath'].Aliases -contains 'Path'
Add-ToolingCheck -Name 'issue-acceptance:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $schemaTest.Valid -and $schemaPathAliasOk) -Detail ("$($schemaTest | ConvertTo-Json -Compress); pathAlias=$schemaPathAliasOk")
$writebackTest = & (Join-Path $PSScriptRoot 'Invoke-IssueWriteback.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
$writebackPathAliasOk = (Get-Command (Join-Path $PSScriptRoot 'Invoke-IssueWriteback.ps1')).Parameters['RecordPath'].Aliases -contains 'Path'
Add-ToolingCheck -Name 'issue-writeback:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $writebackTest.Valid -and $writebackPathAliasOk) -Detail ("$($writebackTest | ConvertTo-Json -Compress); pathAlias=$writebackPathAliasOk")
$writebackRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-IssueWriteback.ps1') -Json | ConvertFrom-Json -Depth 20
$writebackPassed = $LASTEXITCODE -eq 0 -and [bool] $writebackRegression.Valid -and !(Test-Path -LiteralPath $writebackRegression.Root)
Add-ToolingCheck -Name 'issue-writeback:regression' -Passed $writebackPassed -Detail ($writebackRegression | ConvertTo-Json -Compress -Depth 20)
$diffRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.Tests.ps1') -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'publication-diff:regression' -Passed ($LASTEXITCODE -eq 0 -and [bool] $diffRegression.Valid) -Detail ($diffRegression | ConvertTo-Json -Compress -Depth 10)
$designTokenSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'design-token:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $designTokenSelfTest.Valid) -Detail ($designTokenSelfTest | ConvertTo-Json -Compress -Depth 10)
$designTokenDrift = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-DesignTokenDrift.ps1') -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'design-token:drift' -Passed ($LASTEXITCODE -eq 0 -and [bool] $designTokenDrift.Valid) -Detail ($designTokenDrift | ConvertTo-Json -Compress -Depth 10)
$coreSegmentSelfTest = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownCoreSegment.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'core-segment:self-test' -Passed ($LASTEXITCODE -eq 0) -Detail (($coreSegmentSelfTest -join ' ') -replace '\s+', ' ')
$idleReportWrite = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownIdleReportWrite.ps1')) -join [Environment]::NewLine
$idleReportWriteReport = $idleReportWrite | ConvertFrom-Json -Depth 8
Add-ToolingCheck -Name 'idle-processor:report-write-sharing-retry' -Passed ($LASTEXITCODE -eq 0 -and [bool] $idleReportWriteReport.Valid) -Detail $idleReportWrite
$idleProcessorSelfTest = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownIdleProcessorMeasurement.ps1')) -join [Environment]::NewLine
$idleProcessorReport = $idleProcessorSelfTest | ConvertFrom-Json -Depth 8
$idleChildReportPath = [string] $idleProcessorReport.ChildIntegrationReportPath
$idleChildReportPersisted = -not [string]::IsNullOrWhiteSpace($idleChildReportPath) -and [IO.File]::Exists($idleChildReportPath)
Add-ToolingCheck -Name 'idle-processor:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $idleProcessorReport.Valid) -Detail (($idleProcessorReport.Failures -join '; ') + "; childReport=$idleChildReportPath")
Add-ToolingCheck -Name 'idle-processor:child-report-persisted' -Passed $idleChildReportPersisted -Detail "childReport=$idleChildReportPath"

$windowPreflightContract = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownWindowPreflightContract.ps1') -Json | ConvertFrom-Json -Depth 12 -ErrorAction Stop
Add-ToolingCheck -Name 'deployment:Test-CountdownWindowPreflightContract.ps1' -Passed ($LASTEXITCODE -eq 0 -and [bool]$windowPreflightContract.Valid) -Detail ($windowPreflightContract | ConvertTo-Json -Compress -Depth 12)
$validationExtraction = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') | ConvertFrom-Json -Depth 8 -ErrorAction Stop
Add-ToolingCheck -Name 'validation:extraction-source-ownership' -Passed ($LASTEXITCODE -eq 0 -and [int]$validationExtraction.FailureCount -eq 0) -Detail ($validationExtraction | ConvertTo-Json -Compress -Depth 8)
$validationExtractionSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownValidationExtraction.ps1') -SelfTest | ConvertFrom-Json -Depth 8 -ErrorAction Stop
Add-ToolingCheck -Name 'validation:extraction-recursive-negative-control' -Passed ($LASTEXITCODE -eq 0 -and [bool]$validationExtractionSelfTest.Valid) -Detail ($validationExtractionSelfTest | ConvertTo-Json -Compress -Depth 8)

# CI 用 -File 或 & 跑的每个脚本，本机都要有启动器阶段跑到：启动器的阶段脚本，加上本脚本用 Join-Path 跑的脚本。
function Get-JoinPathScriptLeaves {
    param([Parameter(Mandatory)] [string] $Path)
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref] $tokens, [ref] $errors)
    $ast.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst] -and
            $node.GetCommandName() -eq 'Join-Path' -and
            $node.CommandElements[-1] -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
            $node.CommandElements[-1].Value -like '*.ps1'
        }, $true) | ForEach-Object { ($_.CommandElements[-1].Value -split '[\\/]')[-1] }
}

function Get-CiWorkflowScripts {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    foreach ($match in [regex]::Matches($WorkflowText, '(?:-File\s+|&\s+)(?<path>[\w.\\/-]+\.ps1)\b')) {
        ($match.Groups['path'].Value -split '[\\/]')[-1]
    }
}

$ciParitySelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'file-uncovered'; Gaps = 1; Text = '& pwsh.exe -NoLogo -File .\tools\Missing.ps1 -Json' },
        @{ Name = 'file-covered'; Gaps = 0; Text = '& pwsh.exe -NoLogo -File ./Covered.ps1 -Only' },
        @{ Name = 'call-uncovered'; Gaps = 1; Text = '$range = & .\tools\Missing.ps1 -Json' },
        @{ Name = 'native-exe'; Gaps = 0; Text = '& pwsh.exe -NoLogo -NoProfile' }
    )) {
    $caseGaps = @(Get-CiWorkflowScripts -WorkflowText $case.Text | Where-Object { $_ -ne 'Covered.ps1' }).Count
    if ($caseGaps -ne $case.Gaps) { $ciParitySelfTestFailures.Add("self-test $($case.Name): expected $($case.Gaps) gap(s), got $caseGaps") }
}
$locallyRunScripts = @(
    'Invoke-CountdownSuiteLowImpact.ps1'
    Get-JoinPathScriptLeaves -Path (Join-Path $PSScriptRoot 'Invoke-CountdownSuiteLowImpact.ps1')
    Get-JoinPathScriptLeaves -Path $PSCommandPath
) | Sort-Object -Unique
$ciScripts = @(Get-CiWorkflowScripts -WorkflowText ([System.IO.File]::ReadAllText((Join-Path $repoRoot '.github/workflows/ci.yml'))) | Sort-Object -Unique)
$ciParityProblems = @($ciParitySelfTestFailures) + @($ciScripts | Where-Object { $_ -notin $locallyRunScripts } | ForEach-Object {
        "CI 跑 $_，本机没有启动器阶段跑它：加进启动器阶段，或在本脚本里随 Tooling 跑"
    })
$ciParityDetail = if ($ciParityProblems.Count -eq 0) { "CI 的 $($ciScripts.Count) 个脚本都有本机阶段跑到；自检 4 例通过" } else { $ciParityProblems -join ' | ' }
Add-ToolingCheck -Name 'ci:local-parity' -Passed ($ciParityProblems.Count -eq 0) -Detail $ciParityDetail
$idleChildArtifactIncluded = [IO.File]::ReadAllText((Join-Path $repoRoot '.github/workflows/ci.yml')).Contains('logs/idle-processor-selftest-child.json', [StringComparison]::Ordinal)
Add-ToolingCheck -Name 'ci:idle-child-report-artifact' -Passed $idleChildArtifactIncluded -Detail 'suite-evidence 必须包含 logs/idle-processor-selftest-child.json'

# CI 的 GeometryPreflight / ValidationHarness / ExternalClose 在虚拟 1920x1032 工作区里校验原生 Win32 Popup 右轴；
# Set-DisplayResolution 1920x1080 必须先于这些窗口阶段执行，否则 windows-latest 默认 1024x720 桌面会裁切 Popup（2026-12-17 run 50048780983）。
function Test-CiDisplayBeforeWindowStages {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    $displayMatch = [regex]::Match($WorkflowText, 'Set-DisplayResolution\b[^\r\n]*-Width\s+1920\b[^\r\n]*-Height\s+1080\b')
    if (-not $displayMatch.Success) {
        return @('ci.yml 缺少 Set-DisplayResolution -Width 1920 -Height 1080 步骤')
    }
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($stageName in @('GeometryPreflight', 'ValidationHarness', 'ExternalClose')) {
        $stageMatch = [regex]::Match($WorkflowText, "-Stage\s+[^\r\n]*\b$stageName\b")
        if (-not $stageMatch.Success) {
            $problems.Add("ci.yml 缺少 $stageName 阶段")
            continue
        }
        if ($displayMatch.Index -gt $stageMatch.Index) {
            $problems.Add("Set-DisplayResolution 1920x1080 必须排在 $stageName 之前")
        }
    }
    return @($problems)
}
$ciDisplaySelfTestOk = (
    @(Test-CiDisplayBeforeWindowStages -WorkflowText "Set-DisplayResolution -Width 1920 -Height 1080`n-Stage GeometryPreflight`n-Stage ValidationHarness,Tooling`n-Stage ExternalClose").Count -eq 0 -and
    @(Test-CiDisplayBeforeWindowStages -WorkflowText "-Stage GeometryPreflight`n-Stage ValidationHarness,Tooling`nSet-DisplayResolution -Width 1920 -Height 1080`n-Stage ExternalClose").Count -eq 2
)
$ciDisplayProblems = @(Test-CiDisplayBeforeWindowStages -WorkflowText ([System.IO.File]::ReadAllText((Join-Path $repoRoot '.github/workflows/ci.yml'))))
$ciDisplayDetail = if (-not $ciDisplaySelfTestOk) {
    '自测失配：未能区分 Set-DisplayResolution 前置与后置顺序'
} elseif ($ciDisplayProblems.Count -eq 0) {
    'ci.yml 的 Set-DisplayResolution 1920x1080 位于 GeometryPreflight / ValidationHarness / ExternalClose 之前（含正反例自测）'
} else {
    $ciDisplayProblems -join ' | '
}
Add-ToolingCheck -Name 'ci:display-before-geometry' -Passed ($ciDisplaySelfTestOk -and $ciDisplayProblems.Count -eq 0) -Detail $ciDisplayDetail

$parseErrors = [System.Collections.Generic.List[string]]::new()
$scriptPaths = @(@(
    Get-ChildItem -LiteralPath $repoRoot -Filter '*.ps1' -File
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tools') -Filter '*.ps1' -File
) | Sort-Object FullName -Unique)
foreach ($scriptPath in $scriptPaths) {
    $tokens = $null
    $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($scriptPath.FullName, [ref] $tokens, [ref] $errors) | Out-Null
    if ($errors.Count -gt 0) {
        $messages = @($errors | ForEach-Object { $_.Message }) -join '; '
        $parseErrors.Add("$($scriptPath.FullName): $messages")
    }
}
$parseDetail = if ($parseErrors.Count -eq 0) { "$($scriptPaths.Count) scripts" } else { $parseErrors -join ' | ' }
Add-ToolingCheck -Name 'powershell:parse' -Passed ($parseErrors.Count -eq 0) -Detail $parseDetail

# 弹层验证夹具的 C# 否则只在有窗口的 ValidationHarness 阶段才编译。这里在子 pwsh 里用夹具同一组引用只编译、
# 不加载被测程序集也不开窗口，让 C# 错误在任何窗口阶段之前暴露。
$harnessCompile = @(& pwsh -NoLogo -NoProfile -NonInteractive -Command {
        param([string] $SourcePath)
        Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
        $references = @(
            Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -Filter '*.dll' |
                Where-Object Name -ne 'WindowsBase.dll' |
                Select-Object -ExpandProperty FullName
            [System.Windows.Window].Assembly.Location
            [System.Windows.UIElement].Assembly.Location
            [System.Windows.Threading.Dispatcher].Assembly.Location
            [System.Windows.Markup.IQueryAmbient].Assembly.Location
        )
        $compileErrors = @()
        try {
            Add-Type -ReferencedAssemblies $references -TypeDefinition ([System.IO.File]::ReadAllText($SourcePath)) -ErrorAction SilentlyContinue -ErrorVariable compileErrors
        }
        catch { $compileErrors += $_ }
        if ($compileErrors.Count -gt 0) { $compileErrors | ForEach-Object { "$_" } } else { 'compiled' }
    } -args (Join-Path $PSScriptRoot 'PopupValidationContract.cs') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'popup-harness:compile' -Passed ($LASTEXITCODE -eq 0 -and $harnessCompile.Count -eq 1 -and $harnessCompile[0] -eq 'compiled') -Detail ($harnessCompile -join ' | ')

# 按文本读子进程的重定向流时必须在同一作用域显式设置该流的编码：不设置就按控制台代码页（中文系统为 GBK）
# 解码，UTF-8 子进程的中文诊断会乱码并丢字节。只读 BaseStream 字节的流不受影响。范围是测试与 tools 脚本。
function Get-EnclosingFunctionAst {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Node)
    $current = $Node.Parent
    while ($null -ne $current -and $current -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
        $current = $current.Parent
    }
    $current
}

function Get-ProcessCaptureEncodingGaps {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast)
    $encodingAssignments = @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $node.Left -is [System.Management.Automation.Language.MemberExpressionAst] -and
                $node.Left.Member.Extent.Text -in @('StandardOutputEncoding', 'StandardErrorEncoding')
            }, $true))
    $invocations = $Ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] }, $true)
    foreach ($invocation in $invocations) {
        $method = $invocation.Member.Extent.Text
        $stream = $null
        if ($method -eq 'BeginOutputReadLine') { $stream = 'StandardOutput' }
        elseif ($method -eq 'BeginErrorReadLine') { $stream = 'StandardError' }
        elseif ($method -match '^(?:ReadToEnd|ReadLine|ReadBlock|Read)(?:Async)?$' -and
            $invocation.Expression -is [System.Management.Automation.Language.MemberExpressionAst] -and
            $invocation.Expression.Member.Extent.Text -in @('StandardOutput', 'StandardError')) {
            $stream = $invocation.Expression.Member.Extent.Text
        }
        if ($null -eq $stream) { continue }
        $scope = Get-EnclosingFunctionAst $invocation
        $declared = @($encodingAssignments | Where-Object {
                $_.Left.Member.Extent.Text -eq "${stream}Encoding" -and
                [object]::ReferenceEquals((Get-EnclosingFunctionAst $_), $scope)
            }).Count -gt 0
        if (-not $declared) { "第 $($invocation.Extent.StartLineNumber) 行按文本读 $stream，同一作用域未设置 ${stream}Encoding" }
    }
}

$captureSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'missing'; Gaps = 1; Source = 'function F { $s = [Diagnostics.ProcessStartInfo]::new("x"); $s.RedirectStandardError = $true; $p = [Diagnostics.Process]::Start($s); $p.StandardError.ReadToEnd() }' },
        @{ Name = 'declared'; Gaps = 0; Source = 'function F { $s = [Diagnostics.ProcessStartInfo]::new("x"); $s.RedirectStandardError = $true; $s.StandardErrorEncoding = [Text.UTF8Encoding]::new($false); $p = [Diagnostics.Process]::Start($s); $p.StandardError.ReadToEnd() }' },
        @{ Name = 'bytes'; Gaps = 0; Source = 'function F { $s = [Diagnostics.ProcessStartInfo]::new("x"); $s.RedirectStandardOutput = $true; $p = [Diagnostics.Process]::Start($s); $p.StandardOutput.BaseStream.CopyTo([IO.MemoryStream]::new()) }' },
        @{ Name = 'other-scope'; Gaps = 1; Source = 'function A { $s.StandardErrorEncoding = $e }; function B { $p.StandardError.ReadToEndAsync() }' }
    )) {
    $tokens = $null
    $errors = $null
    $caseAst = [System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors)
    $caseGaps = @(Get-ProcessCaptureEncodingGaps -Ast $caseAst).Count
    if ($caseGaps -ne $case.Gaps) { $captureSelfTestFailures.Add("self-test $($case.Name): expected $($case.Gaps) gap(s), got $caseGaps") }
}
$captureGaps = [System.Collections.Generic.List[string]]::new()
$capturePaths = @(@(
    Get-ChildItem -LiteralPath $repoRoot -File | Where-Object { $_.Name -like '*.Tests.ps1' -or $_.Name -like '*.Tests.*.ps1' }
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tools') -File | Where-Object Extension -in @('.ps1', '.psm1')
) | Sort-Object FullName -Unique)
foreach ($capturePath in $capturePaths) {
    $tokens = $null
    $errors = $null
    $captureAst = [System.Management.Automation.Language.Parser]::ParseFile($capturePath.FullName, [ref] $tokens, [ref] $errors)
    foreach ($gap in @(Get-ProcessCaptureEncodingGaps -Ast $captureAst)) {
        $captureGaps.Add("$([System.IO.Path]::GetRelativePath($repoRoot, $capturePath.FullName))：$gap")
    }
}
$captureProblems = @($captureSelfTestFailures) + @($captureGaps)
$captureDetail = if ($captureProblems.Count -eq 0) { "$($capturePaths.Count) 个测试与 tools 脚本；自检 4 例通过" } else { $captureProblems -join ' | ' }
Add-ToolingCheck -Name 'process-capture:explicit-encoding' -Passed ($captureProblems.Count -eq 0) -Detail $captureDetail

# 工具链与 CI dotnet 版本钉值一致性、safe-tree-delete 深度/denylist 契约，不开窗口。
$buildPreflightContract = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-BuildPreflightContract.ps1') -RepositoryRoot $repoRoot 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'build-preflight:contract' -Passed ($LASTEXITCODE -eq 0) -Detail (($buildPreflightContract -join ' ') -replace '\s+', ' ')

# 套件生命周期（成功、非零、退出码 75 延后、启动失败、超时、取消与 owner 硬中断回读），不开窗口。
$suiteRunLifecycle = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteRunLifecycle.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:lifecycle' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteRunLifecycle -join ' ') -replace '\s+', ' ')

# 套件桌面隔离门禁（默认隔离、fail-closed、泄漏匹配、已退役旧入口防回流与隔离桌面活探针），不开窗口。
$suiteIsolationGuard = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteIsolationGuard.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'isolation:guard' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteIsolationGuard -join ' ') -replace '\s+', ' ')

# 防孤儿测试脚本守卫：tools/Test-*.ps1 必须纳入本脚本、低影响启动器阶段表、经由两者可达的嵌套验证入口，
# 或显式登记的手工探针白名单；避免新增或改名后的测试脚本无人运行而静默腐烂。
function Get-OrphanToolTestScriptIssues {
    param(
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $ActualTestScripts,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $ReachableScripts,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $ManualProbeAllowlist
    )
    $actualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $ActualTestScripts, [System.StringComparer]::OrdinalIgnoreCase)
    $reachableSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $ReachableScripts, [System.StringComparer]::OrdinalIgnoreCase)
    $allowSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $ManualProbeAllowlist, [System.StringComparer]::OrdinalIgnoreCase)
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptName in ($ActualTestScripts | Sort-Object -Unique)) {
        if (-not $reachableSet.Contains($scriptName) -and -not $allowSet.Contains($scriptName)) {
            $issues.Add("未登记孤儿测试脚本 tools/$scriptName：请接入 tools/Test-CountdownTooling.ps1、tools/Invoke-CountdownSuiteLowImpact.ps1 阶段表，或明确列入受管手工探针白名单")
        }
    }
    foreach ($allowed in ($ManualProbeAllowlist | Sort-Object -Unique)) {
        if (-not $actualSet.Contains($allowed)) {
            $issues.Add("手工探针白名单项 tools/$allowed 已不存在：请从白名单移除")
        }
        elseif ($reachableSet.Contains($allowed)) {
            $issues.Add("手工探针白名单项 tools/$allowed 已被正式入口覆盖：请从白名单移除以收紧棘轮")
        }
    }
    @($issues)
}

function Get-ReachableToolTestScripts {
    param([Parameter(Mandatory)] [string] $ToolsDirectory)
    $reachable = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $queue = [System.Collections.Generic.Queue[string]]::new()
    foreach ($rootLeaf in @('Test-CountdownTooling.ps1', 'Invoke-CountdownSuiteLowImpact.ps1')) {
        if ($reachable.Add($rootLeaf)) { $queue.Enqueue($rootLeaf) }
    }
    while ($queue.Count -gt 0) {
        $currentLeaf = $queue.Dequeue()
        $currentPath = Join-Path $ToolsDirectory $currentLeaf
        if (-not (Test-Path -LiteralPath $currentPath -PathType Leaf)) { continue }
        foreach ($leaf in @(Get-JoinPathScriptLeaves -Path $currentPath)) {
            $candidatePath = Join-Path $ToolsDirectory $leaf
            if ((Test-Path -LiteralPath $candidatePath -PathType Leaf) -and $reachable.Add($leaf)) {
                $queue.Enqueue($leaf)
            }
        }
    }
    @($reachable | Sort-Object)
}

$orphanTestSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'unregistered-orphan'; Issues = 1; Actual = @('Test-Covered.ps1', 'Test-SyntheticOrphan.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @() },
        @{ Name = 'all-covered'; Issues = 0; Actual = @('Test-Covered.ps1', 'Test-ManualProbe.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-ManualProbe.ps1') },
        @{ Name = 'stale-allowlist-missing'; Issues = 1; Actual = @('Test-Covered.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-Gone.ps1') },
        @{ Name = 'stale-allowlist-covered'; Issues = 1; Actual = @('Test-Covered.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-Covered.ps1') }
    )) {
    $caseCount = @(Get-OrphanToolTestScriptIssues -ActualTestScripts $case.Actual -ReachableScripts $case.Reachable -ManualProbeAllowlist $case.Allow).Count
    if ($caseCount -ne $case.Issues) { $orphanTestSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseCount") }
}
$manualProbeTestAllowlist = @()
$actualToolTestScripts = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Test-*.ps1' -File | Sort-Object Name | ForEach-Object { $_.Name })
$reachableToolTestScripts = @(Get-ReachableToolTestScripts -ToolsDirectory $PSScriptRoot)
$orphanTestIssues = @(Get-OrphanToolTestScriptIssues -ActualTestScripts $actualToolTestScripts -ReachableScripts $reachableToolTestScripts -ManualProbeAllowlist $manualProbeTestAllowlist)
$orphanTestProblems = @($orphanTestSelfTestFailures) + @($orphanTestIssues)
$orphanTestDetail = if ($orphanTestProblems.Count -eq 0) {
    "tools/Test-*.ps1 共 $($actualToolTestScripts.Count) 个脚本全部纳入正式入口或受管白名单（白名单 $($manualProbeTestAllowlist.Count) 项）；自检 4 例通过"
} else { $orphanTestProblems -join ' | ' }
Add-ToolingCheck -Name 'tooling:no-orphan-test-scripts' -Passed ($orphanTestProblems.Count -eq 0) -Detail $orphanTestDetail

# 隔离启动器遇到崩溃对话框要立即结束进程，不挂到阶段超时；对话框只弹在自建的隔离桌面上。
$crashDialogWatchdog = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-IsolatedCrashDialogWatchdog.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'isolation:crash-dialog-watchdog' -Passed ($LASTEXITCODE -eq 0) -Detail (($crashDialogWatchdog -join ' ') -replace '\s+', ' ')

# 套件状态原子写遇到瞬时占用要重试，一直被占要在有限时间内放弃；不开窗口。
$suiteRunStateWrite = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteRunStateWrite.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:state-write-retry' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteRunStateWrite -join ' ') -replace '\s+', ' ')

$inspection = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteInspection.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:read-only-evidence' -Passed ($LASTEXITCODE -eq 0) -Detail (($inspection -join ' ') -replace '\s+', ' ')

# 套件截图留存只在临时日志树经受管回收移除测试夹具：30 次边界、摘要/部署引用保护、当前运行和清理失败隔离。
$suiteScreenshotRetention = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteScreenshotRetention.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:screenshot-retention' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteScreenshotRetention -join ' ') -replace '\s+', ' ')

# 启动器打印的失败摘要：混合编码的 err 日志逐行解码、取最后一个错误块；不开窗口。
$suiteStageExcerpt = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteStageFailureExcerpt.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:failure-excerpt' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteStageExcerpt -join ' ') -replace '\s+', ' ')

# 启动器后台负载预检用的采样 module：进程起落时只丢无效实例、缺整类样本才重取，读不全时带上错误原文；经 module 注入假计数器
# 与假等待，不读真实计数器，不开窗口。
$suiteLoadPreflight = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteLoadPreflight.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'suite-run:load-preflight' -Passed ($LASTEXITCODE -eq 0) -Detail (($suiteLoadPreflight -join ' ') -replace '\s+', ' ')

# 视觉基线留存与历史比对只在独立临时 fixture 中执行；不读真实 assets 做删除反例，不开窗口。
$visualBaselineDpi = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownVisualBaselineDpi.ps1')) -join [Environment]::NewLine
$visualBaselineDpiReport = $visualBaselineDpi | ConvertFrom-Json -Depth 8
Add-ToolingCheck -Name 'visual-baseline:dpi-preflight-self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $visualBaselineDpiReport.Valid) -Detail $visualBaselineDpi
$visualBaselineRetention = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-VisualBaselineRetention.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'visual-baseline:previous-version-retention' -Passed ($LASTEXITCODE -eq 0) -Detail (($visualBaselineRetention -join ' ') -replace '\s+', ' ')
$visualBaselineCompare = @(& pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CompareCountdownVisualBaseline.ps1') 2>&1 | ForEach-Object { "$_" })
Add-ToolingCheck -Name 'visual-baseline:compare-from-commit' -Passed ($LASTEXITCODE -eq 0) -Detail (($visualBaselineCompare -join ' ') -replace '\s+', ' ')

$evidenceRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.Tests.ps1') -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'publication-evidence:regression' -Passed ($LASTEXITCODE -eq 0 -and $evidenceRegression.Valid) -Detail ($evidenceRegression | ConvertTo-Json -Compress -Depth 10)
$publicationEvidence = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationEvidence.ps1') -RepositoryRoot $repoRoot -Source $EvidenceSource -Commit $EvidenceCommit -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'docs:local-links' -Passed $publicationEvidence.Valid -Detail ($publicationEvidence | ConvertTo-Json -Compress -Depth 10)
$completionRegression = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-SuiteCompletion.ps1') -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'suite-run:closeout-contract' -Passed ($LASTEXITCODE -eq 0 -and $completionRegression.Valid) -Detail ($completionRegression | ConvertTo-Json -Compress -Depth 10)

# Keep the positive fixture contract aligned with the current visual baseline.
# The Core suite has a separate manifest-content check; this cheap source-tree
# check catches a stale 8/4 (or other hard-coded) fixture before any windowed
# stage starts. The manifests are located from the single C# version constant,
# so a missing current manifest fails here instead of matching nothing.
Import-Module (Join-Path $repoRoot 'Countdown.Validation.psm1') -Force
$visualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $repoRoot
$coreTestSource = @(
    Get-ChildItem -LiteralPath $repoRoot -File |
        Where-Object { $_.Name -eq 'Countdown.Core.Tests.ps1' -or $_.Name -like 'Countdown.Core.Tests.*.ps1' } |
        ForEach-Object { [System.IO.File]::ReadAllText($_.FullName) }
) -join "`n"
$baselineFixtureFailures = [System.Collections.Generic.List[string]]::new()
$baselineFixtureAgreements = [System.Collections.Generic.List[string]]::new()
$fixtureDefinitions = [regex]::Matches(
    $coreTestSource,
    '(?m)(?<start>\d+)\.\.(?<end>\d+)\s*\|\s*ForEach-Object\s*\{\s*\[pscustomobject\]@\{\s*CaptureId\s*=\s*["''](?<fixtureSurface>main|floating)-\$_["'']'
)
foreach ($surface in @(
        [pscustomobject]@{ Fixture = 'floating'; Baseline = $visualBaseline.Floating },
        [pscustomobject]@{ Fixture = 'main'; Baseline = $visualBaseline.Main })) {
    $relativeDirectory = $surface.Baseline.RelativeDirectory
    if (-not (Test-Path -LiteralPath $surface.Baseline.ManifestPath -PathType Leaf)) {
        $baselineFixtureFailures.Add("missing current manifest: $relativeDirectory/manifest.json (after Set-CountdownBaselineVersion, run the launcher's BaselineGenerate stage before Tooling)")
        continue
    }
    $manifest = Get-Content -LiteralPath $surface.Baseline.ManifestPath -Raw | ConvertFrom-Json -Depth 100
    $expectedCount = @($manifest.captures).Count
    $fixtureMatches = @($fixtureDefinitions | Where-Object { $_.Groups['fixtureSurface'].Value -eq $surface.Fixture })
    if ($fixtureMatches.Count -ne 1) {
        $baselineFixtureFailures.Add("$relativeDirectory fixture definition count is $($fixtureMatches.Count); expected exactly one")
        continue
    }
    $fixtureStart = [int] $fixtureMatches[0].Groups['start'].Value
    $fixtureEnd = [int] $fixtureMatches[0].Groups['end'].Value
    $fixtureCount = if ($fixtureEnd -ge $fixtureStart) { $fixtureEnd - $fixtureStart + 1 } else { 0 }
    if ($fixtureStart -ne 1 -or $fixtureCount -ne $expectedCount) {
        $baselineFixtureFailures.Add("$relativeDirectory fixture range is $fixtureStart..$fixtureEnd ($fixtureCount captures); manifest declares $expectedCount")
    }
    else {
        $baselineFixtureAgreements.Add("${relativeDirectory}: manifest $expectedCount captures = Core $($surface.Fixture) $fixtureStart..$fixtureEnd")
    }
}
$baselineFixtureDetail = if ($baselineFixtureFailures.Count -eq 0) { $baselineFixtureAgreements -join '; ' } else { $baselineFixtureFailures -join ' | ' }
Add-ToolingCheck -Name 'visual-baseline:fixture-shape' -Passed ($baselineFixtureFailures.Count -eq 0) -Detail $baselineFixtureDetail

# DESIGN.md 里指向现役基线的叙述锚点。Set-CountdownBaselineVersion 只改代码钉点，这几行靠人工跟改：v65 重拍时 §11 只改了
# 第 1 条，悬浮窗现役帧表头和第 2–4 条仍写着 v64。每个标记在 DESIGN.md 恰好一行且写着现役版本；留存条目只核对规则，
# 不再扫描或要求上一版目录仍在工作树。改了这几行的措辞就同步改这里的标记。
$currentBaselineNumber = [int] ($visualBaseline.Version -replace '^.*-v', '')
$currentBaselineShort = "v$currentBaselineNumber"
$designAnchors = [ordered]@{
    '现役五帧与场景对应' = @("$currentBaselineShort 基线", "``$($visualBaseline.Floating.RelativeDirectory)/manifest.json``")
    '真实渲染系列，版本目录为' = @("**$currentBaselineShort**", "``$($visualBaseline.Version)``")
    '主窗口帧规模' = @("$currentBaselineShort 主窗口帧规模", "``$($visualBaseline.Main.RelativeDirectory)/manifest.json``")
    '悬浮窗帧规模' = @("$currentBaselineShort 悬浮窗帧规模")
    '工作树只保留现役版本' = @("只读取 $currentBaselineShort", '历史版本留在提交历史里')
}
$designLines = [System.IO.File]::ReadAllLines((Join-Path $repoRoot 'DESIGN.md'))
$designAnchorFailures = [System.Collections.Generic.List[string]]::new()
foreach ($anchor in $designAnchors.GetEnumerator()) {
    $lineNumbers = @(for ($index = 0; $index -lt $designLines.Count; $index++) {
            if ($designLines[$index].Contains($anchor.Key)) { $index + 1 }
        })
    if ($lineNumbers.Count -ne 1) {
        $designAnchorFailures.Add("「$($anchor.Key)」在 DESIGN.md 出现 $($lineNumbers.Count) 行，应恰好 1 行")
        continue
    }
    # 期望值后紧跟数字不算命中，避免 v6 误配 v66。
    $missing = @($anchor.Value | Where-Object { -not [regex]::IsMatch($designLines[$lineNumbers[0] - 1], [regex]::Escape($_) + '(?![0-9])') })
    if ($missing.Count -gt 0) {
        $designAnchorFailures.Add("DESIGN.md:$($lineNumbers[0])「$($anchor.Key)」缺少 $($missing -join '、')")
    }
}
$designAnchorDetail = if ($designAnchorFailures.Count -eq 0) { "DESIGN.md $($designAnchors.Count) 处锚点指向 $($visualBaseline.Version)，留存规则不依赖旧目录" } else { $designAnchorFailures -join ' | ' }
Add-ToolingCheck -Name 'visual-baseline:design-anchors' -Passed ($designAnchorFailures.Count -eq 0) -Detail $designAnchorDetail

# 换正式视觉基线删旧版 vNN 目录时，docs:local-links 默认按 Git Index 检查，未暂存前会放过工作树中仍指向旧基线的
# docs/evidence 现役源绑定（2026-12-02 v96 与 2026-12-21 v106 均在推送后 CI Step 5 才报 MissingEvidence）。
# 此处直接按工作树校验 publication-evidence.json 登记根及其 source_binding 指向的 current_source_bindings，在 git add 前拦截漂移。
function Get-CountdownLfUtf8Sha256 {
    param([Parameter(Mandatory)] [string] $Text)
    $normalized = $Text.TrimStart([char]0xFEFF) -replace "`r`n", "`n"
    return [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($normalized)))
}

function Get-VisualBaselineEvidenceBindingProblems {
    param(
        [Parameter(Mandatory)] [string] $ExpectedVersion,
        [Parameter(Mandatory)] [string] $MainManifestPath,
        [Parameter(Mandatory)] [string] $MainManifestSha256,
        [Parameter(Mandatory)] [string] $MainAggregateSha256,
        [Parameter(Mandatory)] [string] $FloatingManifestPath,
        [Parameter(Mandatory)] [string] $FloatingManifestSha256,
        [Parameter(Mandatory)] [string] $FloatingAggregateSha256,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $Documents
    )
    $problems = [System.Collections.Generic.List[string]]::new()
    $bindingDocCount = 0
    $expectedSurfaces = [ordered]@{
        'main-window' = @{ Manifest = $MainManifestPath; ManifestSha = $MainManifestSha256.ToUpperInvariant(); AggregateSha = $MainAggregateSha256.ToUpperInvariant() }
        'floating-window' = @{ Manifest = $FloatingManifestPath; ManifestSha = $FloatingManifestSha256.ToUpperInvariant(); AggregateSha = $FloatingAggregateSha256.ToUpperInvariant() }
    }
    foreach ($entry in $Documents.GetEnumerator()) {
        $docPath = ([string]$entry.Key).Replace('\', '/')
        $docText = [string]$entry.Value
        $doc = $null
        try { $doc = $docText | ConvertFrom-Json -AsHashtable -Depth 100 }
        catch { $problems.Add("${docPath} JSON 解析失败：$($_.Exception.Message)"); continue }
        if ($doc -isnot [System.Collections.IDictionary]) { continue }
        if ($doc.Contains('current_source_bindings') -and $doc['current_source_bindings'] -is [System.Collections.IDictionary]) {
            $bindingDocCount++
            $bindings = $doc['current_source_bindings']
            foreach ($surface in $expectedSurfaces.GetEnumerator()) {
                if (-not $bindings.Contains($surface.Key) -or $bindings[$surface.Key] -isnot [System.Collections.IDictionary]) {
                    $problems.Add("${docPath} 缺少 current_source_bindings.$($surface.Key)")
                    continue
                }
                $actual = $bindings[$surface.Key]
                if ([string]$actual['manifest'] -cne $surface.Value.Manifest) {
                    $problems.Add("${docPath} current_source_bindings.$($surface.Key).manifest=$($actual['manifest'])，应为 $($surface.Value.Manifest)")
                }
                if (([string]$actual['manifest_sha256']).ToUpperInvariant() -cne $surface.Value.ManifestSha) {
                    $problems.Add("${docPath} current_source_bindings.$($surface.Key).manifest_sha256 失配")
                }
                if (([string]$actual['aggregate_sha256']).ToUpperInvariant() -cne $surface.Value.AggregateSha) {
                    $problems.Add("${docPath} current_source_bindings.$($surface.Key).aggregate_sha256 失配")
                }
            }
            if ($doc.Contains('current_baseline_version') -and [string]$doc['current_baseline_version'] -cne $ExpectedVersion) {
                $problems.Add("${docPath} current_baseline_version=$($doc['current_baseline_version'])，应为 $ExpectedVersion")
            }
        }
        if ($doc.Contains('source_binding') -and $doc['source_binding'] -is [System.Collections.IDictionary]) {
            $sb = $doc['source_binding']
            if ($sb.Contains('path') -and $sb.Contains('sha256')) {
                $docDir = [System.IO.Path]::GetDirectoryName($docPath)
                $targetRel = if ([string]::IsNullOrEmpty($docDir)) { [string]$sb['path'] } else { "$($docDir.Replace('\','/'))/$($sb['path'])" }
                if ($Documents.Contains($targetRel)) {
                    $actualChildSha = Get-CountdownLfUtf8Sha256 -Text ([string]$Documents[$targetRel])
                    if (([string]$sb['sha256']).ToUpperInvariant() -cne $actualChildSha) {
                        $problems.Add("${docPath} source_binding.sha256 与工作树 $targetRel 不一致（actual=$actualChildSha）")
                    }
                }
            }
        }
    }
    if ($bindingDocCount -eq 0) {
        $problems.Add('未在已登记发布证据根中发现任何 current_source_bindings 文档')
    }
    return @($problems)
}

$evidenceBindingSelfTestFailures = [System.Collections.Generic.List[string]]::new()
$synthMainPath = 'assets/ui-references/main-window/864x1000/2026-12-23-v109/manifest.json'
$synthFloatPath = 'assets/ui-references/floating-window/520x390/2026-12-23-v109/manifest.json'
$synthMainSha = 'A' * 64
$synthMainAgg = 'B' * 64
$synthFloatSha = 'C' * 64
$synthFloatAgg = 'D' * 64
$synthGoodBinding = (@{
    current_baseline_version = '2026-12-23-v109'
    current_source_bindings = @{
        'main-window' = @{ manifest = $synthMainPath; manifest_sha256 = $synthMainSha; aggregate_sha256 = $synthMainAgg }
        'floating-window' = @{ manifest = $synthFloatPath; manifest_sha256 = $synthFloatSha; aggregate_sha256 = $synthFloatAgg }
    }
} | ConvertTo-Json -Depth 6)
$synthGoodBindingSha = Get-CountdownLfUtf8Sha256 -Text $synthGoodBinding
$synthGoodParent = (@{ source_binding = @{ path = 'final-source-binding.json'; sha256 = $synthGoodBindingSha } } | ConvertTo-Json -Depth 4)
$synthStaleVersion = $synthGoodBinding.Replace('2026-12-23-v109', '2026-12-17-v105')
$synthStaleManifestSha = $synthGoodBinding.Replace($synthFloatSha, ('E' * 64))
$synthStaleParent = (@{ source_binding = @{ path = 'final-source-binding.json'; sha256 = ('F' * 64) } } | ConvertTo-Json -Depth 4)
foreach ($case in @(
        @{ Name = 'valid'; ExpectFail = $false; Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthGoodBinding; 'docs/evidence/a/acceptance-status.json' = $synthGoodParent } },
        @{ Name = 'stale-version'; ExpectFail = $true; Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthStaleVersion } },
        @{ Name = 'stale-manifest-sha'; ExpectFail = $true; Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthStaleManifestSha } },
        @{ Name = 'stale-parent-hash'; ExpectFail = $true; Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthGoodBinding; 'docs/evidence/a/acceptance-status.json' = $synthStaleParent } }
    )) {
    $caseProblems = @(Get-VisualBaselineEvidenceBindingProblems -ExpectedVersion '2026-12-23-v109' `
        -MainManifestPath $synthMainPath -MainManifestSha256 $synthMainSha -MainAggregateSha256 $synthMainAgg `
        -FloatingManifestPath $synthFloatPath -FloatingManifestSha256 $synthFloatSha -FloatingAggregateSha256 $synthFloatAgg `
        -Documents $case.Docs)
    if (($caseProblems.Count -gt 0) -ne $case.ExpectFail) {
        $evidenceBindingSelfTestFailures.Add("self-test $($case.Name): expectedFail=$($case.ExpectFail), problems=$($caseProblems.Count)")
    }
}

$evidenceBindingProblems = [System.Collections.Generic.List[string]]::new()
$pubEvidenceIndexPath = Join-Path $repoRoot 'docs/agents/publication-evidence.json'
if (-not (Test-Path -LiteralPath $pubEvidenceIndexPath -PathType Leaf)) {
    $evidenceBindingProblems.Add('缺少 docs/agents/publication-evidence.json')
}
elseif (-not (Test-Path -LiteralPath $visualBaseline.Main.ManifestPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $visualBaseline.Floating.ManifestPath -PathType Leaf)) {
    $evidenceBindingProblems.Add("工作树缺少现役基线 manifest（$($visualBaseline.Version)）")
}
else {
    $mainManifestText = [System.IO.File]::ReadAllText($visualBaseline.Main.ManifestPath, [System.Text.Encoding]::UTF8)
    $floatManifestText = [System.IO.File]::ReadAllText($visualBaseline.Floating.ManifestPath, [System.Text.Encoding]::UTF8)
    $mainManifestObj = $mainManifestText | ConvertFrom-Json -Depth 100
    $floatManifestObj = $floatManifestText | ConvertFrom-Json -Depth 100
    $evidenceDocs = [ordered]@{}
    $pubIndex = [System.IO.File]::ReadAllText($pubEvidenceIndexPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json -Depth 20
    foreach ($rootRel in @($pubIndex.roots)) {
        $normRel = ([string]$rootRel).Replace('\', '/')
        $fullPath = Join-Path $repoRoot $normRel
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            $evidenceBindingProblems.Add("缺少登记的发布证据根：$normRel")
            continue
        }
        $rootText = [System.IO.File]::ReadAllText($fullPath, [System.Text.Encoding]::UTF8)
        $evidenceDocs[$normRel] = $rootText
        try {
            $rootObj = $rootText | ConvertFrom-Json -AsHashtable -Depth 50
            if ($rootObj -is [System.Collections.IDictionary] -and $rootObj.Contains('source_binding') -and
                $rootObj['source_binding'] -is [System.Collections.IDictionary] -and $rootObj['source_binding'].Contains('path')) {
                $parentDir = [System.IO.Path]::GetDirectoryName($normRel).Replace('\', '/')
                $childRel = "$parentDir/$($rootObj['source_binding']['path'])"
                $childFull = Join-Path $repoRoot $childRel
                if (Test-Path -LiteralPath $childFull -PathType Leaf) {
                    $evidenceDocs[$childRel] = [System.IO.File]::ReadAllText($childFull, [System.Text.Encoding]::UTF8)
                }
                else {
                    $evidenceBindingProblems.Add("$normRel 引用的 source_binding 缺失：$childRel")
                }
            }
        }
        catch {
            $evidenceBindingProblems.Add("$normRel 解析失败：$($_.Exception.Message)")
        }
    }
    foreach ($p in @(Get-VisualBaselineEvidenceBindingProblems `
            -ExpectedVersion $visualBaseline.Version `
            -MainManifestPath "$($visualBaseline.Main.RelativeDirectory)/manifest.json" `
            -MainManifestSha256 (Get-CountdownLfUtf8Sha256 -Text $mainManifestText) `
            -MainAggregateSha256 ([string]$mainManifestObj.sourceBinding.aggregateSha256) `
            -FloatingManifestPath "$($visualBaseline.Floating.RelativeDirectory)/manifest.json" `
            -FloatingManifestSha256 (Get-CountdownLfUtf8Sha256 -Text $floatManifestText) `
            -FloatingAggregateSha256 ([string]$floatManifestObj.sourceBinding.aggregateSha256) `
            -Documents $evidenceDocs)) {
        $evidenceBindingProblems.Add($p)
    }
}
$evidenceBindingAllProblems = @($evidenceBindingSelfTestFailures) + @($evidenceBindingProblems)
$evidenceBindingDetail = if ($evidenceBindingAllProblems.Count -eq 0) {
    "工作树已登记证据根 current_source_bindings 与父清单哈希均绑定现役 $($visualBaseline.Version)（含 4 例自测）"
} else {
    $evidenceBindingAllProblems -join ' | '
}
Add-ToolingCheck -Name 'visual-baseline:evidence-bindings' -Passed ($evidenceBindingAllProblems.Count -eq 0) -Detail $evidenceBindingDetail

# 增量构建跳过 restore 前必须校验各 project.assets.json 仍含 /win-x64 目标（外部探针无 RID restore 会覆盖资产文件致 NETSDK1047）。
Import-Module (Join-Path $PSScriptRoot 'Countdown.BuildPreflight.psm1') -Force
$assetsRidProblems = [System.Collections.Generic.List[string]]::new()
$ridValidJson = '{"targets":{"net10.0-windows":{},"net10.0-windows/win-x64":{}}}'
$ridMissingJson = '{"targets":{"net10.0-windows":{}}}'
if (-not (Test-CountdownProjectAssetsJsonHasRid -JsonText $ridValidJson -RuntimeIdentifier 'win-x64')) {
    $assetsRidProblems.Add('自测失配：含 net10.0-windows/win-x64 的 assets 应通过')
}
if (Test-CountdownProjectAssetsJsonHasRid -JsonText $ridMissingJson -RuntimeIdentifier 'win-x64') {
    $assetsRidProblems.Add('自测失配：缺少 /win-x64 的 RID-less assets 应被拒绝')
}
if (Test-CountdownProjectAssetsJsonHasRid -JsonText '{invalid' -RuntimeIdentifier 'win-x64') {
    $assetsRidProblems.Add('自测失配：损坏 JSON 应被拒绝')
}
$buildScriptText = [System.IO.File]::ReadAllText((Join-Path $repoRoot 'Build-CountdownApplication.ps1'), [System.Text.Encoding]::UTF8)
foreach ($proj in @('MinminCountdown.Core', 'MinminCountdown', 'MinminCountdown.Verification', 'MinminCountdown.WindowVerification')) {
    $expectedCall = "Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path `$PSScriptRoot 'src\$proj\obj\project.assets.json')"
    if (-not $buildScriptText.Contains($expectedCall)) {
        $assetsRidProblems.Add("Build-CountdownApplication.ps1 缺少对 $proj project.assets.json 的 RID 校验")
    }
}
$assetsRidDetail = if ($assetsRidProblems.Count -eq 0) {
    'Build-CountdownApplication.ps1 -Incremental 已校验 4 个项目 project.assets.json 含 /win-x64 目标（含正反例自测）'
} else {
    $assetsRidProblems -join ' | '
}
Add-ToolingCheck -Name 'build:incremental-assets-rid-guard' -Passed ($assetsRidProblems.Count -eq 0) -Detail $assetsRidDetail

# 全部验证代码归独立 runner；按名取控件的存量继续只减不增，不能因文件迁出产品而清零漏检。
# 每个类按它的全部 partial 文件合计。
$controlNameLookupPattern = [regex]'Required<[^>]+>\(\s*[A-Za-z_][\w\.]*\s*,\s*"|\.FindName\(\s*"'
$controlNameLookupCeilings = [ordered]@{
    'ValidationReport' = 334
    'ValidationExercises' = 204
}
$controlNameLookupFailures = [System.Collections.Generic.List[string]]::new()
$controlNameLookupCounts = foreach ($entry in $controlNameLookupCeilings.GetEnumerator()) {
    $count = 0
    foreach ($part in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src/MinminCountdown.WindowVerification') -File |
            Where-Object { $_.Name -eq "$($entry.Key).cs" -or $_.Name -like "$($entry.Key).*.cs" }) {
        $count += $controlNameLookupPattern.Matches([System.IO.File]::ReadAllText($part.FullName)).Count
    }
    if ($count -gt $entry.Value) {
        $controlNameLookupFailures.Add("$($entry.Key) 按名取控件 $count 处，超过上限 $($entry.Value)：新探针写进窗口的场景 partial")
    }
    elseif ($count -lt $entry.Value) {
        $controlNameLookupFailures.Add("$($entry.Key) 按名取控件已降到 $count 处：把上限从 $($entry.Value) 改成 $count")
    }
    "$($entry.Key)=$count"
}
$controlNameLookupDetail = if ($controlNameLookupFailures.Count -eq 0) { $controlNameLookupCounts -join '; ' } else { $controlNameLookupFailures -join ' | ' }
Add-ToolingCheck -Name 'validation:control-name-lookups' -Passed ($controlNameLookupFailures.Count -eq 0) -Detail $controlNameLookupDetail

# 非空 ReminderCenterWindow 在 OnClosing 中会拦截普通 Close()（Cancel = true），验证代码在 finally 中若漏用 ForceClose()
# 会导致窗口无法卸载并泄漏 ApplicationTheme.PaletteChanged 与 LayoutUpdated 订阅（#370 评审检出）。
function Get-ReminderCenterFinallyCloseLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CSharpByName)
    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $declPattern = [regex]'(?:\bReminderCenterWindow\??\s+(?<v>[A-Za-z_]\w*)\b|\bvar\s+(?<v>[A-Za-z_]\w*)\s*=\s*(?:[A-Za-z_]\w*\s*\(\s*)?new\s+ReminderCenterWindow\b)'
    $finallyPattern = [regex]'\bfinally\s*\{'
    $leaks = [System.Collections.Generic.List[string]]::new()

    foreach ($entry in $CSharpByName.GetEnumerator()) {
        $raw = [string]$entry.Value
        if (-not $raw.Contains('ReminderCenterWindow')) { continue }
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })

        $braceStack = [System.Collections.Generic.Stack[int]]::new()
        $bracePairs = @{}
        for ($i = 0; $i -lt $masked.Length; $i++) {
            $ch = $masked[$i]
            if ($ch -eq '{') { $braceStack.Push($i) }
            elseif ($ch -eq '}' -and $braceStack.Count -gt 0) { $bracePairs[$braceStack.Pop()] = $i }
        }

        foreach ($decl in $declPattern.Matches($masked)) {
            $varName = $decl.Groups['v'].Value
            $scopeOpen = -1
            $scopeClose = $masked.Length - 1
            foreach ($openIdx in $bracePairs.Keys) {
                $closeIdx = [int]$bracePairs[$openIdx]
                if ($openIdx -lt $decl.Index -and $closeIdx -gt $decl.Index -and $openIdx -gt $scopeOpen) {
                    $scopeOpen = $openIdx
                    $scopeClose = $closeIdx
                }
            }
            if ($scopeOpen -lt 0) { continue }
            $scopeSlice = $masked.Substring($scopeOpen, $scopeClose - $scopeOpen + 1)
            $escapedVar = [regex]::Escape($varName)
            if ($scopeSlice -notmatch "\b$escapedVar\s*\??\.\s*AddEntry\s*\(") { continue }

            foreach ($fin in $finallyPattern.Matches($scopeSlice)) {
                $finBraceAbs = $scopeOpen + $fin.Index + $fin.Length - 1
                if (-not $bracePairs.ContainsKey($finBraceAbs)) { continue }
                $finCloseAbs = [int]$bracePairs[$finBraceAbs]
                $finBody = $masked.Substring($finBraceAbs, $finCloseAbs - $finBraceAbs + 1)
                $closeMatch = [regex]::Match($finBody, "\b$escapedVar\s*\??\.\s*Close\s*\(")
                if (-not $closeMatch.Success) { continue }
                $prefixBeforeClose = $finBody.Substring(0, $closeMatch.Index)
                if ($prefixBeforeClose -match "\b$escapedVar\s*\??\.\s*RemoveEntry\s*\(") { continue }
                $leakAbsIndex = $finBraceAbs + $closeMatch.Index
                $lineNumber = ($masked.Substring(0, $leakAbsIndex) -split "`n").Count
                $leaks.Add("$($entry.Key):$lineNumber 非空 ReminderCenterWindow 变量 '$varName' 在 finally 中调用了 Close()，请改用 ForceClose()")
            }
        }
    }
    return @($leaks | Select-Object -Unique)
}

$windowVerificationCSharp = [ordered]@{}
foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src/MinminCountdown.WindowVerification') -Filter '*.cs' -File | Sort-Object Name) {
    $windowVerificationCSharp[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
}
$reminderFinallyCloseLeaks = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName $windowVerificationCSharp)
$syntheticBadLeaks = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName ([ordered]@{
    'SyntheticLeak.cs' = "class C { void M() { var w = new ReminderCenterWindow(); w.AddEntry(x); try { w.Show(); } finally { w.Close(); } } }"
}))
$syntheticGoodLeaks = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName ([ordered]@{
    'SyntheticSafe.cs' = "class C { void M() { var w = new ReminderCenterWindow(); w.AddEntry(x); try { w.Show(); } finally { w.ForceClose(); } } }"
}))
$reminderFinallySelfTestOk = ($syntheticBadLeaks.Count -eq 1 -and $syntheticGoodLeaks.Count -eq 0)
$reminderFinallyPassed = ($reminderFinallyCloseLeaks.Count -eq 0 -and $reminderFinallySelfTestOk)
$reminderFinallyDetail = if (-not $reminderFinallySelfTestOk) {
    "自测失配：bad=$($syntheticBadLeaks.Count), good=$($syntheticGoodLeaks.Count)"
} elseif ($reminderFinallyCloseLeaks.Count -eq 0) {
    "扫描 $($windowVerificationCSharp.Count) 个窗口验证源码文件，非空 ReminderCenterWindow 的 finally 收尾均使用 ForceClose()（含正反例自测）"
} else {
    $reminderFinallyCloseLeaks -join ' | '
}
Add-ToolingCheck -Name 'validation:reminder-center-finally-force-close' -Passed $reminderFinallyPassed -Detail $reminderFinallyDetail

# WPF 的 UIElementAutomationPeer.GetLabeledByCore() 内部调 FromElement 而非 CreatePeerForElement：
# 无外挂 UIA 客户端的 CI 机上，若未先对可见标签调用 CreatePeerForElement(label)，peer.GetLabeledBy() 返回 null（2026-12-17 CI run 50048780983）。
function Get-UnmaterializedLabeledByLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CSharpByName)
    $leaks = [System.Collections.Generic.List[string]]::new()
    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $getLabeledByPattern = [regex]::new('(?<![A-Za-z0-9_])(?<!AutomationProperties\.)GetLabeledBy\s*\(\s*\)')
    $createPeerPattern = [regex]::new('(?:FrameworkElement|UIElement)AutomationPeer\.CreatePeerForElement\s*\(([^()]+)\)')
    foreach ($entry in $CSharpByName.GetEnumerator()) {
        $raw = [string]$entry.Value
        if (-not $raw.Contains('GetLabeledBy')) { continue }
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })
        foreach ($call in $getLabeledByPattern.Matches($masked)) {
            $windowStart = [Math]::Max(0, $call.Index - 900)
            $prefix = $masked.Substring($windowStart, $call.Index - $windowStart)
            $peerArgs = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach ($pm in $createPeerPattern.Matches($prefix)) {
                [void]$peerArgs.Add(($pm.Groups[1].Value -replace '\s+', ''))
            }
            if ($peerArgs.Count -lt 2) {
                $lineNumber = ($masked.Substring(0, $call.Index) -split "`n").Count
                $leaks.Add("$($entry.Key):$lineNumber 调用 AutomationPeer.GetLabeledBy() 前未先对标签与目标分别调用 CreatePeerForElement（仅找到 $($peerArgs.Count) 个不同目标）")
            }
        }
    }
    return @($leaks | Select-Object -Unique)
}
$labeledByLeaks = @(Get-UnmaterializedLabeledByLeaks -CSharpByName $windowVerificationCSharp)
$labeledByBad = @(Get-UnmaterializedLabeledByLeaks -CSharpByName ([ordered]@{
    'SyntheticBad.cs' = 'class C { void M() { var p = UIElementAutomationPeer.CreatePeerForElement(target)?.GetLabeledBy(); } }'
}))
$labeledByGood = @(Get-UnmaterializedLabeledByLeaks -CSharpByName ([ordered]@{
    'SyntheticGood.cs' = 'class C { void M() { var lp = FrameworkElementAutomationPeer.CreatePeerForElement(label); var p = FrameworkElementAutomationPeer.CreatePeerForElement(target)?.GetLabeledBy(); } }'
}))
$labeledBySelfTestOk = ($labeledByBad.Count -eq 1 -and $labeledByGood.Count -eq 0)
$labeledByPassed = ($labeledBySelfTestOk -and $labeledByLeaks.Count -eq 0)
$labeledByDetail = if (-not $labeledBySelfTestOk) {
    "自测失配：bad=$($labeledByBad.Count), good=$($labeledByGood.Count)"
} elseif ($labeledByLeaks.Count -eq 0) {
    "扫描 $($windowVerificationCSharp.Count) 个窗口验证源码文件，所有 AutomationPeer.GetLabeledBy() 前均已分别构建标签与目标 peer（含正反例自测）"
} else {
    $labeledByLeaks -join ' | '
}
Add-ToolingCheck -Name 'validation:labeled-by-peer-materialized' -Passed $labeledByPassed -Detail $labeledByDetail

# 模板自己画焦点的样式要在样式里清掉 FocusVisualStyle，否则键盘获焦时 WPF 另画一层系统默认虚线框（DESIGN.md §4 常驻焦点环）。
# 运行时判定只在本机窗口套件里跑，这里静态拦漏写的 setter：Template 里有 FocusRing、或按 FocusVisualState.IsKeyboardFocusVisible
# 触发的样式，本身或 BasedOn 链上要有 FocusVisualStyle={x:Null}。代码里建的样式不在扫描范围，仍靠运行时判定。
function Get-FocusVisualStyleLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    # BasedOn 只能是 StaticResource：按 x:Key 解析，隐式样式按 TargetType。跨文件解析，主窗样式可以基于 App.xaml 的样式。
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $selfDrawing = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $drawsFocus = @($template[0].SelectNodes('.//*') | Where-Object {
                $_.GetAttribute('Name', $xamlNamespace) -eq 'FocusRing' -or
                $_.GetAttribute('Property') -match 'FocusVisualState\.IsKeyboardFocusVisible$'
            }).Count -gt 0
        if (-not $drawsFocus) { continue }
        $selfDrawing++
        $cleared = $false
        $current = $style.Element
        for ($depth = 0; $null -ne $current -and -not $cleared -and $depth -lt 16; $depth++) {
            $cleared = @(& $setters $current | Where-Object {
                    $_.GetAttribute('Property') -eq 'FocusVisualStyle' -and $_.GetAttribute('Value') -eq '{x:Null}'
                }).Count -gt 0
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        if (-not $cleared) {
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File) 的样式 $name 模板自己画焦点，却没清掉 FocusVisualStyle")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); SelfDrawing = $selfDrawing }
}

$focusXamlRoot = '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
    'xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:focus="clr-namespace:MinminCountdown">{0}</ResourceDictionary>'
$focusRingTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="FocusRing" /></ControlTemplate></Setter.Value></Setter>'
$focusTriggerTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox"><Border x:Name="Box" />' +
    '<ControlTemplate.Triggers><MultiTrigger><MultiTrigger.Conditions><Condition Property="focus:FocusVisualState.IsKeyboardFocusVisible" Value="True" />' +
    '</MultiTrigger.Conditions></MultiTrigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>'
$focusNullSetter = '<Setter Property="FocusVisualStyle" Value="{x:Null}" />'
$focusVisualSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'missing-setter'; Leaks = 1; Body = "<Style x:Key=""A"" TargetType=""Button"">$focusRingTemplate</Style>" },
        @{ Name = 'has-setter'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button"">$focusNullSetter$focusRingTemplate</Style>" },
        @{ Name = 'trigger-only'; Leaks = 1; Body = "<Style TargetType=""{x:Type CheckBox}"">$focusTriggerTemplate</Style>" },
        @{ Name = 'based-on'; Leaks = 0; Body = "<Style x:Key=""Base"" TargetType=""Button"">$focusNullSetter</Style><Style x:Key=""Derived"" TargetType=""Button"" BasedOn=""{StaticResource Base}"">$focusRingTemplate</Style>" },
        @{ Name = 'element-binding'; Leaks = 0; Body = '<Style TargetType="Border"><Style.Triggers><MultiDataTrigger><MultiDataTrigger.Conditions><Condition Binding="{Binding Path=(focus:FocusVisualState.IsKeyboardFocusVisible), ElementName=Income}" Value="True" /></MultiDataTrigger.Conditions></MultiDataTrigger></Style.Triggers></Style>' }
    )) {
    $caseLeaks = @((Get-FocusVisualStyleLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $focusVisualSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
$focusXaml = [ordered]@{}
foreach ($xamlFile in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src/MinminCountdown') -Filter '*.xaml' -File) {
    $focusXaml[$xamlFile.Name] = [System.IO.File]::ReadAllText($xamlFile.FullName)
}
$focusVisualScan = Get-FocusVisualStyleLeaks -XamlByName $focusXaml
$focusVisualProblems = @($focusVisualSelfTestFailures) + @($focusVisualScan.Leaks)
$focusVisualDetail = if ($focusVisualProblems.Count -eq 0) { "扫描 $($focusXaml.Count) 个 XAML，$($focusVisualScan.SelfDrawing) 个自画焦点的样式都清了 FocusVisualStyle；自检 5 例通过" } else { $focusVisualProblems -join ' | ' }
Add-ToolingCheck -Name 'xaml:focus-visual-style-null' -Passed ($focusVisualProblems.Count -eq 0) -Detail $focusVisualDetail

# 挂载 MotionBehavior.IsEnabled="True" 的控件样式，其模板 Surface/Box 若保留非零边框厚度且未由宿主代画焦点，
# 样式（含 BasedOn 链）必须显式设置 BorderBrush（无边框填 Transparent），否则 MotionBehavior 会回退读取
# WPF Control 默认冷灰色（#707070）覆盖模板表面边框（如 MainNoteSegmentButton 曾泄漏灰黑细框，由 #338 修复）。
function Get-MotionSurfaceBorderBrushLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $resolveChainSetter = {
        param($startElement, [regex] $propertyPattern)
        $current = $startElement
        for ($depth = 0; $null -ne $current -and $depth -lt 16; $depth++) {
            $hit = @(& $setters $current | Where-Object { $_.GetAttribute('Property') -match $propertyPattern } | Select-Object -First 1)
            if ($hit.Count -gt 0) { return $hit[0].GetAttribute('Value') }
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        return $null
    }
    $isZeroThickness = {
        param([string] $raw)
        -not [string]::IsNullOrWhiteSpace($raw) -and $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedStyles = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $allNodes = @($template[0].SelectNodes('.//*'))
        $motionEnabled = @($allNodes | Where-Object {
                @($_.Attributes | Where-Object { $_.LocalName -eq 'MotionBehavior.IsEnabled' -and $_.Value -eq 'True' }).Count -gt 0
            }).Count -gt 0
        if (-not $motionEnabled) { continue }
        $hostDraws = & $resolveChainSetter $style.Element '(?:^|:|\.)FocusVisualState\.HostDrawsFocus$'
        if ($hostDraws -eq 'True') { continue }
        $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Surface' } | Select-Object -First 1)
        if ($surface.Count -eq 0) {
            $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Box' } | Select-Object -First 1)
        }
        if ($surface.Count -eq 0) { continue }
        $surfaceThickness = $surface[0].GetAttribute('BorderThickness')
        if (& $isZeroThickness $surfaceThickness) { continue }
        if ($surfaceThickness -match '^\{TemplateBinding\s+BorderThickness\}$') {
            $styleThickness = & $resolveChainSetter $style.Element '^(?:Control\.)?BorderThickness$'
            if (& $isZeroThickness $styleThickness) { continue }
        }
        $checkedStyles++
        $borderBrushValue = & $resolveChainSetter $style.Element '^(?:Control\.)?BorderBrush$'
        if ([string]::IsNullOrWhiteSpace($borderBrushValue)) {
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedStyles = $checkedStyles }
}

$motionBorderSelfTestFailures = [System.Collections.Generic.List[string]]::new()
$motionSurfaceTemplate = '<Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToggleButton">' +
    '<Grid focus:MotionBehavior.IsEnabled="True"><Border x:Name="Surface" BorderThickness="{0}" BorderBrush="Transparent" /></Grid>' +
    '</ControlTemplate></Setter.Value></Setter>'
foreach ($case in @(
        @{ Name = 'missing-borderbrush'; Leaks = 1; Body = "<Style x:Key=""A"" TargetType=""ToggleButton""><Setter Property=""BorderThickness"" Value=""0"" />$($motionSurfaceTemplate -f '1')</Style>" },
        @{ Name = 'explicit-transparent'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""ToggleButton""><Setter Property=""BorderBrush"" Value=""Transparent"" />$($motionSurfaceTemplate -f '1')</Style>" },
        @{ Name = 'based-on-inherits'; Leaks = 0; Body = "<Style x:Key=""Base"" TargetType=""ToggleButton""><Setter Property=""BorderBrush"" Value=""Transparent"" /></Style><Style x:Key=""Derived"" TargetType=""ToggleButton"" BasedOn=""{StaticResource Base}"">$($motionSurfaceTemplate -f '1')</Style>" },
        @{ Name = 'zero-template-bound'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button""><Setter Property=""BorderThickness"" Value=""0"" />$($motionSurfaceTemplate -f '{TemplateBinding BorderThickness}')</Style>" },
        @{ Name = 'host-draws-focus'; Leaks = 0; Body = "<Style x:Key=""A"" TargetType=""Button""><Setter Property=""focus:FocusVisualState.HostDrawsFocus"" Value=""True"" />$($motionSurfaceTemplate -f '1')</Style>" }
    )) {
    $caseLeaks = @((Get-MotionSurfaceBorderBrushLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $motionBorderSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
# MainNoteSegmentButton 的 #338 冷灰边框豁免已收零；后续样式不得重新进入豁免集。
$motionBorderKnownExemptions = [System.Collections.Generic.HashSet[string]]::new(
    [string[]] @(),
    [System.StringComparer]::Ordinal)
$motionBorderScan = Get-MotionSurfaceBorderBrushLeaks -XamlByName $focusXaml
$motionBorderActualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($motionBorderScan.Leaks), [System.StringComparer]::Ordinal)
$motionBorderFailures = [System.Collections.Generic.List[string]]::new()
foreach ($leak in $motionBorderScan.Leaks) {
    if (-not $motionBorderKnownExemptions.Contains($leak)) {
        $motionBorderFailures.Add("$leak 启用了 MotionBehavior 且模板表面有非零边框，样式未显式设置 BorderBrush（会泄漏系统默认 #707070 冷灰边）")
    }
}
foreach ($exempt in $motionBorderKnownExemptions) {
    if (-not $motionBorderActualSet.Contains($exempt)) {
        $motionBorderFailures.Add("豁免项 $exempt 已补齐 BorderBrush：请从 motionBorderKnownExemptions 移除以收紧棘轮")
    }
}
$motionBorderProblems = @($motionBorderSelfTestFailures) + @($motionBorderFailures)
$motionBorderDetail = if ($motionBorderProblems.Count -eq 0) {
    "检查 $($motionBorderScan.CheckedStyles) 个有边框 MotionBehavior 样式（存量豁免 $($motionBorderKnownExemptions.Count) 项）；自检 5 例通过"
} else { $motionBorderProblems -join ' | ' }
Add-ToolingCheck -Name 'xaml:motion-surface-border-brush' -Passed ($motionBorderProblems.Count -eq 0) -Detail $motionBorderDetail

# WPF TextBoxBase.OnApplyTemplate 在 PART_ContentHost 为 Control（如 ScrollViewer）时会把控件自身的 Padding
# 复制给 PART_ContentHost.Padding；若模板同时写 Margin="{TemplateBinding Padding}" 且未显式加 Padding="0"，
# 水平与垂直内边距会被双重计入，导致输入文字起点与占位提示发生偏移（存量由 #341 收零）。
function Get-ContentHostDoublePaddingLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $styles = @(foreach ($entry in $XamlByName.GetEnumerator()) {
            foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
                [pscustomobject]@{ File = $entry.Key; Element = $style }
            }
        })
    $stylesByKey = @{}
    foreach ($style in $styles) {
        $key = $style.Element.GetAttribute('Key', $xamlNamespace)
        if (-not $key) { $key = $style.Element.GetAttribute('TargetType') -replace '^\{x:Type\s+|\}$', '' }
        if ($key) { $stylesByKey[$key] = $style.Element }
    }
    $setters = { param($element) @($element.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' }) }
    $resolveChainSetter = {
        param($startElement, [regex] $propertyPattern)
        $current = $startElement
        for ($depth = 0; $null -ne $current -and $depth -lt 16; $depth++) {
            $hit = @(& $setters $current | Where-Object { $_.GetAttribute('Property') -match $propertyPattern } | Select-Object -First 1)
            if ($hit.Count -gt 0) { return $hit[0].GetAttribute('Value') }
            $basedOn = [regex]::Match($current.GetAttribute('BasedOn'), '^\{StaticResource\s+(?:\{x:Type\s+)?([^\s{}]+)\}?\}$')
            $current = if ($basedOn.Success) { $stylesByKey[$basedOn.Groups[1].Value] } else { $null }
        }
        return $null
    }
    $isZeroThickness = {
        param([string] $raw)
        -not [string]::IsNullOrWhiteSpace($raw) -and $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedHosts = 0
    foreach ($style in $styles) {
        $template = @(& $setters $style.Element | Where-Object { $_.GetAttribute('Property') -eq 'Template' } |
            ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
        if ($template.Count -eq 0) { continue }
        $hosts = @($template[0].SelectNodes('.//*') | Where-Object {
                $_.GetAttribute('Name', $xamlNamespace) -eq 'PART_ContentHost' -and $_.LocalName -eq 'ScrollViewer'
            })
        foreach ($hostNode in $hosts) {
            $checkedHosts++
            $marginAttr = $hostNode.GetAttribute('Margin')
            if ($marginAttr -notmatch '^\{TemplateBinding\s+(?:Control\.)?Padding\}$') { continue }
            $hostPadding = $hostNode.GetAttribute('Padding')
            if (& $isZeroThickness $hostPadding) { continue }
            $stylePadding = & $resolveChainSetter $style.Element '^(?:Control\.)?Padding$'
            if (& $isZeroThickness $stylePadding) { continue }
            $name = $style.Element.GetAttribute('Key', $xamlNamespace)
            if (-not $name) { $name = "TargetType=$($style.Element.GetAttribute('TargetType'))" }
            $leaks.Add("$($style.File):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedHosts = $checkedHosts }
}

$contentHostSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'double-margin-padding'; Leaks = 1; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'margin-with-zero-host-padding'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" Padding="0" /></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'host-padding-only'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" /></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'zero-style-padding'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Padding" Value="0" /><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'decorator-host'; Leaks = 0; Body = '<Style TargetType="{x:Type TextBox}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type TextBox}"><Decorator x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" /></ControlTemplate></Setter.Value></Setter></Style>' }
    )) {
    $caseLeaks = @((Get-ContentHostDoublePaddingLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $contentHostSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
$contentHostScan = Get-ContentHostDoublePaddingLeaks -XamlByName $focusXaml
$contentHostFailures = [System.Collections.Generic.List[string]]::new()
foreach ($leak in $contentHostScan.Leaks) {
    $contentHostFailures.Add("$leak 的 ScrollViewer PART_ContentHost 绑定了 Margin={TemplateBinding Padding} 却未显式设 Padding=""0""，会叠加双重内边距")
}
$contentHostProblems = @($contentHostSelfTestFailures) + @($contentHostFailures)
$contentHostDetail = if ($contentHostProblems.Count -eq 0) {
    "检查 $($contentHostScan.CheckedHosts) 个 ScrollViewer PART_ContentHost 模板；自检 5 例通过"
} else { $contentHostProblems -join ' | ' }
Add-ToolingCheck -Name 'xaml:content-host-single-padding' -Passed ($contentHostProblems.Count -eq 0) -Detail $contentHostDetail

# TextBox / ComboBox / DatePicker 模板的可见外框 Surface 均为零外边距，若 Button 样式模板为给外层 FocusRing
# 留位而给可见 Surface 设置非零内缩 Margin（如 2、3 或 FocusBorderThickness），同行等高排列的按钮可见高度会比
# 相邻输入框矮 4–6 DIP（标准动作按钮存量由 #358 改为 Surface Margin="0" + FocusRing 外扩绘制后收紧）。
function Get-ButtonSurfaceInsetMarginLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName)
    $presentation = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $isZeroOrNegativeThickness = {
        param([string] $raw)
        [string]::IsNullOrWhiteSpace($raw) -or
        $raw.Trim() -match '^0(?:\s*,\s*0){0,3}$' -or
        $raw.Trim() -match '^-'
    }
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedButtons = 0
    foreach ($entry in $XamlByName.GetEnumerator()) {
        foreach ($style in ([xml] $entry.Value).GetElementsByTagName('Style', $presentation)) {
            $targetType = $style.GetAttribute('TargetType')
            if ($targetType -notmatch '(?:^|\{x:Type\s+)Button\}?$') { continue }
            $template = @($style.ChildNodes | Where-Object { $_.LocalName -eq 'Setter' -and $_.GetAttribute('Property') -eq 'Template' } |
                ForEach-Object { $_.GetElementsByTagName('ControlTemplate', $presentation) } | Select-Object -First 1)
            if ($template.Count -eq 0) { continue }
            $allNodes = @($template[0].SelectNodes('.//*'))
            $hasFocusRing = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'FocusRing' }).Count -gt 0
            if (-not $hasFocusRing) { continue }
            $surface = @($allNodes | Where-Object { $_.GetAttribute('Name', $xamlNamespace) -eq 'Surface' } | Select-Object -First 1)
            if ($surface.Count -eq 0) { continue }
            $checkedButtons++
            $surfaceMargin = $surface[0].GetAttribute('Margin')
            if (& $isZeroOrNegativeThickness $surfaceMargin) { continue }
            $key = $style.GetAttribute('Key', $xamlNamespace)
            $name = if ($key) { $key } else { "TargetType=$targetType" }
            $leaks.Add("$($entry.Key):$name")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedButtons = $checkedButtons }
}

$buttonSurfaceSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'numeric-inset-margin'; Leaks = 1; Body = '<Style x:Key="A" TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="2" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'resource-inset-margin'; Leaks = 1; Body = '<Style TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="{DynamicResource FocusBorderThickness}" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'explicit-zero-margin'; Leaks = 0; Body = '<Style x:Key="A" TargetType="{x:Type Button}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type Button}"><Grid><Border x:Name="FocusRing" Margin="-3" /><Border x:Name="Surface" Margin="0" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'omitted-margin'; Leaks = 0; Body = '<Style x:Key="A" TargetType="Button"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Grid><Border x:Name="FocusRing" Margin="-3" /><Border x:Name="Surface" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' },
        @{ Name = 'toggle-segment-ignored'; Leaks = 0; Body = '<Style x:Key="Seg" TargetType="{x:Type ToggleButton}"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type ToggleButton}"><Grid><Border x:Name="FocusRing" /><Border x:Name="Surface" Margin="3" /></Grid></ControlTemplate></Setter.Value></Setter></Style>' }
    )) {
    $caseLeaks = @((Get-ButtonSurfaceInsetMarginLeaks -XamlByName @{ 'case.xaml' = ($focusXamlRoot -f $case.Body) }).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $buttonSurfaceSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
$buttonSurfaceScan = Get-ButtonSurfaceInsetMarginLeaks -XamlByName $focusXaml
$buttonSurfaceFailures = [System.Collections.Generic.List[string]]::new()
foreach ($leak in $buttonSurfaceScan.Leaks) {
    $buttonSurfaceFailures.Add("$leak 的 Button 模板同时含 FocusRing 与非零内缩 Surface Margin，会导致同行按钮可见高度矮于输入框")
}
$buttonSurfaceProblems = @($buttonSurfaceSelfTestFailures) + @($buttonSurfaceFailures)
$buttonSurfaceDetail = if ($buttonSurfaceProblems.Count -eq 0) {
    "检查 $($buttonSurfaceScan.CheckedButtons) 个带 FocusRing 的 Button 模板；自检 5 例通过"
} else { $buttonSurfaceProblems -join ' | ' }
Add-ToolingCheck -Name 'xaml:button-surface-zero-margin' -Passed ($buttonSurfaceProblems.Count -eq 0) -Detail $buttonSurfaceDetail

# CONTEXT.md 须持续满足 to-spec / to-tickets 的 glossary_hits.py 解析规则：每个「## 词条」小节下须有匹配的
# ASCII 冒号「**词条**: 说明」声明，_Avoid_: 行须紧跟定义段且不隔空行，不得出现中文冒号词条头或无词空表。
function Get-GlossaryFormatIssues {
    param([Parameter(Mandatory)] [string] $Text)
    $entryRegex = [regex]'^\s*(?:[-*+]\s+)?\*\*(?<names>[^*\r\n]+?)(?::\*\*|\*\*\s*:)\s*(?<rest>.*)$'
    $avoidRegex = [regex]'(?i)^\s*(?:[-*+]\s+)?_Avoid_\s*:\s*(?<words>.+)$'
    $entryStartRegex = [regex]'^\s*(?:[-*+]\s+)?\*\*'
    $boldPrefixRegex = [regex]'^\s*(?:[-*+]\s+)?\*\*(?<names>[^*\r\n]+)\*\*(?<tail>.*)$'
    $avoidStartRegex = [regex]'(?i)^\s*(?:[-*+]\s+)?_Avoid(?:_|\b)'
    $h2Regex = [regex]'^##\s+(?<heading>\S.*)$'
    $headingRegex = [regex]'^\s*#'
    $lines = $Text.Replace("`r`n", "`n") -split "`n"
    $startIndex = 0
    if ($lines.Count -gt 0 -and $lines[0].Trim() -eq '---') {
        for ($i = 1; $i -lt $lines.Count; $i++) {
            if ($lines[$i].Trim() -eq '---') { $startIndex = $i + 1; break }
        }
    }
    $issues = [System.Collections.Generic.List[string]]::new()
    $entryCount = 0
    $inEntry = $false
    $pendingHeading = $null
    $pendingHeadingLine = 0
    for ($idx = $startIndex; $idx -lt $lines.Count; $idx++) {
        $lineNo = $idx + 1
        $line = $lines[$idx]
        $h2Match = $h2Regex.Match($line)
        if ($h2Match.Success) {
            if ($null -ne $pendingHeading) {
                $issues.Add("第 $pendingHeadingLine 行小节 '## $pendingHeading' 缺少 '**${pendingHeading}**:' 词条声明")
            }
            $pendingHeading = $h2Match.Groups['heading'].Value.Trim()
            $pendingHeadingLine = $lineNo
            $inEntry = $false
            continue
        }
        $entryMatch = $entryRegex.Match($line)
        if ($entryStartRegex.IsMatch($line) -and -not $entryMatch.Success) {
            $boldMatch = $boldPrefixRegex.Match($line)
            $names = if ($boldMatch.Success) { $boldMatch.Groups['names'].Value.TrimEnd() } else { '' }
            $tail = if ($boldMatch.Success) { $boldMatch.Groups['tail'].Value } else { '' }
            $continuation = $inEntry -and $boldMatch.Success -and $tail.Trim().Length -gt 0 -and
                -not $tail.TrimStart().StartsWith(':') -and -not $tail.TrimStart().StartsWith('：') -and
                -not $names.EndsWith(':') -and -not $names.EndsWith('：')
            if (-not $continuation) {
                $issues.Add("第 $lineNo 行词条声明格式错误（应使用 ASCII 半角冒号 '**词条**: 说明'）")
            }
        }
        if ($avoidStartRegex.IsMatch($line)) {
            $avoidMatch = $avoidRegex.Match($line)
            $words = @(if ($avoidMatch.Success) { $avoidMatch.Groups['words'].Value -split '[,，、]' | ForEach-Object { $_.Trim() } | Where-Object { $_ } })
            if ($words.Count -eq 0) {
                $issues.Add("第 $lineNo 行 _Avoid_ 格式错误（应为 '_Avoid_: 禁用词1, 禁用词2'）")
            }
            elseif (-not $inEntry) {
                $issues.Add("第 $lineNo 行 _Avoid_ 必须紧跟词条定义段，中间不能有空行或标题")
            }
            continue
        }
        if ($entryMatch.Success) {
            $namesList = @($entryMatch.Groups['names'].Value -split '\s+/\s+' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
            if ($namesList.Count -eq 0) {
                $issues.Add("第 $lineNo 行词条声明缺少名称")
            }
            else {
                $entryCount++
                $inEntry = $true
                if ($null -ne $pendingHeading) {
                    if ($namesList -contains $pendingHeading) {
                        $pendingHeading = $null
                    }
                    else {
                        $issues.Add("第 $lineNo 行词条声明 '$($namesList -join ' / ')' 与第 $pendingHeadingLine 行小节标题 '## $pendingHeading' 不一致")
                        $pendingHeading = $null
                    }
                }
            }
        }
        elseif (-not $line.Trim() -or $headingRegex.IsMatch($line)) {
            $inEntry = $false
        }
    }
    if ($null -ne $pendingHeading) {
        $issues.Add("第 $pendingHeadingLine 行小节 '## $pendingHeading' 缺少 '**${pendingHeading}**:' 词条声明")
    }
    if ($entryCount -eq 0) {
        $issues.Add('未解析到任何 glossary 词条声明')
    }
    [pscustomobject]@{ Issues = @($issues); EntryCount = $entryCount }
}

$glossarySelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'valid'; Issues = 0; Text = "---`ntype: reference`n---`n# 领域词汇`n`n## 管理窗口`n`n**管理窗口**: 完整窗口。`n_Avoid_: 主界面, 主窗口`n" },
        @{ Name = 'missing-declaration'; Issues = 2; Text = "# 领域词汇`n`n## 倒计时`n`n纯正文没有粗体词条头。`n" },
        @{ Name = 'fullwidth-colon'; Issues = 3; Text = "# 领域词汇`n`n## 倒计时`n`n**倒计时**：误用中文冒号。`n" },
        @{ Name = 'blank-before-avoid'; Issues = 1; Text = "# 领域词汇`n`n## 管理窗口`n`n**管理窗口**: 完整窗口。`n`n_Avoid_: 主窗口`n" },
        @{ Name = 'empty'; Issues = 1; Text = "# 领域词汇`n" }
    )) {
    $caseCount = @((Get-GlossaryFormatIssues -Text $case.Text).Issues).Count
    if ($caseCount -ne $case.Issues) { $glossarySelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseCount") }
}
$contextGlossaryScan = Get-GlossaryFormatIssues -Text ([System.IO.File]::ReadAllText((Join-Path $repoRoot 'CONTEXT.md')))
$glossaryProblems = @($glossarySelfTestFailures) + @($contextGlossaryScan.Issues)
$glossaryDetail = if ($glossaryProblems.Count -eq 0) { "CONTEXT.md $($contextGlossaryScan.EntryCount) 个词条全部通过 glossary 格式校验；自检 5 例通过" } else { $glossaryProblems -join ' | ' }
Add-ToolingCheck -Name 'glossary:context-md-format' -Passed ($glossaryProblems.Count -eq 0) -Detail $glossaryDetail

# App.xaml 的隐式 <Style TargetType="{x:Type Window}"> 不会应用到 Window 子类，
# 每个 XAML 窗口根和纯代码 : Window 子类都必须显式绑定 UiFontFamily，避免子类退回系统默认字体。
function Get-WindowUiFontFamilyLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $XamlByName,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName
    )
    $xamlNamespace = 'http://schemas.microsoft.com/winfx/2006/xaml'
    $leaks = [System.Collections.Generic.List[string]]::new()
    $xamlWindowClasses = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $checkedWindows = 0
    foreach ($entry in $XamlByName.GetEnumerator()) {
        $doc = [xml] $entry.Value
        $root = $doc.DocumentElement
        if ($null -eq $root -or $root.LocalName -ne 'Window') { continue }
        $checkedWindows++
        $className = $root.GetAttribute('Class', $xamlNamespace)
        if (-not [string]::IsNullOrWhiteSpace($className)) {
            [void] $xamlWindowClasses.Add(($className -split '\.')[-1])
        }
        $fontFamily = $root.GetAttribute('FontFamily')
        if ($fontFamily -notmatch '^\{(DynamicResource|StaticResource)\s+UiFontFamily\}$') {
            $leaks.Add("$($entry.Key) 的 <Window> 根缺少 FontFamily=""{DynamicResource UiFontFamily}""")
        }
    }
    $classDeclPattern = [regex]'(?m)\bclass\s+(?<name>[A-Za-z_]\w*)\b'
    $windowSubclassPattern = [regex]'(?m)\bclass\s+(?<name>[A-Za-z_]\w*)\s*:\s*(?:System\.Windows\.)?Window\b'
    $fontBindingPattern = [regex]'SetResourceReference\s*\(\s*(?:(?:Window|Control|TextElement)\.)?FontFamilyProperty\s*,\s*"UiFontFamily"\s*\)|FontFamily\s*=\s*\(FontFamily\)FindResource\(\s*"UiFontFamily"\s*\)'
    foreach ($entry in $CodeByName.GetEnumerator()) {
        $source = [string] $entry.Value
        $allClasses = @($classDeclPattern.Matches($source))
        foreach ($match in $windowSubclassPattern.Matches($source)) {
            $name = $match.Groups['name'].Value
            if ($xamlWindowClasses.Contains($name)) { continue }
            $checkedWindows++
            $nextClass = $allClasses | Where-Object { $_.Index -gt $match.Index } | Select-Object -First 1
            $sliceLength = if ($null -ne $nextClass) { $nextClass.Index - $match.Index } else { $source.Length - $match.Index }
            $slice = $source.Substring($match.Index, $sliceLength)
            if (-not $fontBindingPattern.IsMatch($slice)) {
                $leaks.Add("$($entry.Key) 的 Window 子类 $name 缺少 UiFontFamily 资源绑定（SetResourceReference(Window.FontFamilyProperty, ""UiFontFamily"")）")
            }
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedWindows = $checkedWindows }
}

$windowFontSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'xaml-missing'; Leaks = 1; Xaml = @{ 'A.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" />' }; Code = @{ 'A.xaml.cs' = 'public sealed partial class WinA : Window { }' } },
        @{ Name = 'xaml-valid'; Leaks = 0; Xaml = @{ 'A.xaml' = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="App.WinA" FontFamily="{DynamicResource UiFontFamily}" />' }; Code = @{ 'A.xaml.cs' = 'public sealed partial class WinA : Window { }' } },
        @{ Name = 'code-missing'; Leaks = 1; Xaml = @{}; Code = @{ 'B.cs' = 'internal sealed class WinB : Window { public WinB() { Title = "B"; } }' } },
        @{ Name = 'code-valid'; Leaks = 0; Xaml = @{}; Code = @{ 'B.cs' = 'internal sealed class WinB : Window { public WinB() { SetResourceReference(Window.FontFamilyProperty, "UiFontFamily"); } }' } },
        @{ Name = 'two-classes-second-missing'; Leaks = 1; Xaml = @{}; Code = @{ 'Pair.cs' = 'internal sealed class Win1 : Window { public Win1() { SetResourceReference(Window.FontFamilyProperty, "UiFontFamily"); } } internal sealed class Win2 : Window { public Win2() { Title = "2"; } }' } }
    )) {
    $caseLeaks = @((Get-WindowUiFontFamilyLeaks -XamlByName $case.Xaml -CodeByName $case.Code).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $windowFontSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
$windowCodeByName = [ordered]@{}
foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src/MinminCountdown') -Filter '*.cs' -File) {
    $windowCodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
}
$windowFontScan = Get-WindowUiFontFamilyLeaks -XamlByName $focusXaml -CodeByName $windowCodeByName
$windowFontProblems = @($windowFontSelfTestFailures) + @($windowFontScan.Leaks)
$windowFontDetail = if ($windowFontProblems.Count -eq 0) { "检查 $($windowFontScan.CheckedWindows) 个 Window 子类均显式绑定 UiFontFamily；自检 5 例通过" } else { $windowFontProblems -join ' | ' }
Add-ToolingCheck -Name 'xaml:window-uifont-family' -Passed ($windowFontProblems.Count -eq 0) -Detail $windowFontDetail

# Move-Item -Force 第一次改名撞上读句柄就先删目标再改名：失败时旧文件已经没了（运行状态文件这样坏过）。
# 生产脚本里的存量只减不增；替换文件用 [System.IO.File]::Move(源, 目标, $true) 一次改名，撞上占用时有界退避重试。
function Get-ForcedMoveItemCount {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast)
    @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -in @('Move-Item', 'move', 'mi', 'mv') -and
                @($node.CommandElements | Where-Object {
                        $_ -is [System.Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -eq 'Force'
                    }).Count -gt 0
            }, $true)).Count
}

$forcedMoveSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'code'; Count = 1; Source = 'Move-Item -LiteralPath $a -Destination $b -Force' },
        @{ Name = 'alias'; Count = 1; Source = 'mv $a $b -Force' },
        @{ Name = 'no-force'; Count = 0; Source = 'Move-Item -LiteralPath $a -Destination $b -ErrorAction Stop' },
        @{ Name = 'comment'; Count = 0; Source = '# Move-Item -Force 会先删目标再改名' },
        @{ Name = 'string'; Count = 0; Source = '$text = ''Move-Item -LiteralPath $a -Destination $b -Force''' }
    )) {
    $tokens = $null
    $errors = $null
    $caseCount = Get-ForcedMoveItemCount -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))
    if ($caseCount -ne $case.Count) { $forcedMoveSelfTestFailures.Add("self-test $($case.Name): expected $($case.Count), got $caseCount") }
}
$forcedMoveCeilings = @{}
$forcedMoveFailures = [System.Collections.Generic.List[string]]::new()
$forcedMovePaths = @(@(
    Get-ChildItem -LiteralPath $repoRoot -File
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tools') -File
) | Where-Object {
    $_.Extension -in @('.ps1', '.psm1') -and $_.Name -notlike '*.Tests.ps1' -and $_.Name -notlike '*.Tests.*.ps1' -and
    -not ($_.Directory.Name -eq 'tools' -and $_.Name -like 'Test-*.ps1')
})
$forcedMoveCounts = foreach ($forcedMovePath in $forcedMovePaths) {
    $relativePath = [System.IO.Path]::GetRelativePath($repoRoot, $forcedMovePath.FullName).Replace('\', '/')
    $tokens = $null
    $errors = $null
    $count = Get-ForcedMoveItemCount -Ast ([System.Management.Automation.Language.Parser]::ParseFile($forcedMovePath.FullName, [ref] $tokens, [ref] $errors))
    $ceiling = if ($forcedMoveCeilings.ContainsKey($relativePath)) { $forcedMoveCeilings[$relativePath] } else { 0 }
    if ($count -gt $ceiling) {
        $forcedMoveFailures.Add("$relativePath 有 $count 处 Move-Item -Force，超过上限 ${ceiling}：改用 [System.IO.File]::Move(源, 目标, `$true) 并对占用做有界退避重试")
    }
    elseif ($count -lt $ceiling) {
        $forcedMoveFailures.Add("$relativePath 的 Move-Item -Force 已降到 $count 处：把上限从 $ceiling 改成 $count")
    }
    if ($count -gt 0) { "$relativePath=$count" }
}
foreach ($ceilingPath in $forcedMoveCeilings.Keys) {
    if (-not (Test-Path -LiteralPath (Join-Path $repoRoot $ceilingPath) -PathType Leaf)) {
        $forcedMoveFailures.Add("上限表里的 $ceilingPath 已不存在：删掉这一项")
    }
}
$forcedMoveProblems = @($forcedMoveSelfTestFailures) + @($forcedMoveFailures)
$forcedMoveDetail = if ($forcedMoveProblems.Count -eq 0) { "$(@($forcedMoveCounts) -join '; ')；扫描 $($forcedMovePaths.Count) 个生产脚本；自检 5 例通过" } else { $forcedMoveProblems -join ' | ' }
Add-ToolingCheck -Name 'powershell:forced-move-item' -Passed ($forcedMoveProblems.Count -eq 0) -Detail $forcedMoveDetail

# 外部脚本与子进程调用守卫：禁止引用已退役的 invoke-safe-tree-delete 批处理 shim，也禁止把 *.ps1
# 直接传给 Start-Process -FilePath（Windows 下非可执行文件会报「%1 不是有效的 Win32 应用程序」）。
function Get-ExternalScriptInvocationIssues {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast)
    $retiredShimPattern = 'invoke-safe-tree-delete' + '\.cmd'
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($strNode in $Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
                $node -is [System.Management.Automation.Language.ExpandableStringExpressionAst]
            }, $true)) {
        if ($strNode.Value -match $retiredShimPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行引用已退役 shim（改用 pwsh.exe -File Invoke-SafeTreeDelete.ps1）")
        }
    }
    foreach ($cmd in $Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -in @('Start-Process', 'saps', 'start')
            }, $true)) {
        $elements = $cmd.CommandElements
        $filePathElement = $null
        for ($i = 1; $i -lt $elements.Count; $i++) {
            $el = $elements[$i]
            if ($el -is [System.Management.Automation.Language.CommandParameterAst]) {
                if ($el.ParameterName -in @('FilePath', 'File', 'Path')) {
                    if ($null -ne $el.Argument) { $filePathElement = $el.Argument; break }
                    elseif ($i + 1 -lt $elements.Count) { $filePathElement = $elements[$i + 1]; break }
                }
                elseif ($null -eq $el.Argument -and $el.ParameterName -notin @('NoNewWindow', 'PassThru', 'Wait', 'LoadUserProfile', 'UseNewEnvironment')) {
                    $i++
                }
            }
            elseif ($null -eq $filePathElement) {
                $filePathElement = $el
                break
            }
        }
        if ($filePathElement -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
            $filePathElement -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) {
            if ($filePathElement.Value.Trim() -match '\.ps1$') {
                $issues.Add("第 $($cmd.Extent.StartLineNumber) 行将 .ps1 直接传给 $($cmd.GetCommandName())（应改用 pwsh.exe -File）")
            }
        }
    }
    @($issues)
}

$retiredShimSample = 'invoke-safe-tree-delete' + '.cmd'
$externalInvocationSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'retired-cmd'; Issues = 1; Source = "`$p = 'D:\Codex\.codex\scripts\$retiredShimSample'" },
        @{ Name = 'active-ps1'; Issues = 0; Source = "`$p = 'D:\Codex\.codex\scripts\Invoke-SafeTreeDelete.ps1'" },
        @{ Name = 'start-process-named-ps1'; Issues = 1; Source = "Start-Process -FilePath '.\tools\Run.ps1'" },
        @{ Name = 'start-process-positional-ps1'; Issues = 1; Source = "saps '.\tools\Run.ps1' -NoNewWindow" },
        @{ Name = 'start-process-pwsh-file'; Issues = 0; Source = "Start-Process -FilePath `$pwsh -ArgumentList @('-File', '.\tools\Run.ps1')" },
        @{ Name = 'comment-only'; Issues = 0; Source = "# Start-Process -FilePath foo.ps1 $retiredShimSample" }
    )) {
    $tokens = $null
    $errors = $null
    $caseIssues = @(Get-ExternalScriptInvocationIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
    if ($caseIssues -ne $case.Issues) { $externalInvocationSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
}
$externalInvocationFailures = [System.Collections.Generic.List[string]]::new()
$externalInvocationPaths = @(@(
    Get-ChildItem -LiteralPath $repoRoot -File
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tools') -File
) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
foreach ($scriptFile in $externalInvocationPaths) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
    foreach ($issue in @(Get-ExternalScriptInvocationIssues -Ast $ast)) {
        $externalInvocationFailures.Add("$([System.IO.Path]::GetRelativePath($repoRoot, $scriptFile.FullName))：$issue")
    }
}
$externalInvocationProblems = @($externalInvocationSelfTestFailures) + @($externalInvocationFailures)
$externalInvocationDetail = if ($externalInvocationProblems.Count -eq 0) { "扫描 $($externalInvocationPaths.Count) 个脚本无退役 shim 或裸 Start-Process *.ps1；自检 6 例通过" } else { $externalInvocationProblems -join ' | ' }
Add-ToolingCheck -Name 'powershell:external-script-invocation' -Passed ($externalInvocationProblems.Count -eq 0) -Detail $externalInvocationDetail

# 纯 C# 构造 System.Windows.Shapes.Path 矢量图标时默认 Stretch=None，若对象初始化器与紧随语句既未设 Stretch
# 也未同时给 Width 与 Height，图形会按原始坐标贴死在较大容器左上角（如 ReminderWindow 存量 #352）。
function Get-UnboundedCodePathIconLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName)
    $pathInitPattern = [regex]'(?s)(?:(?<var>[A-Za-z_]\w*)\s*=\s*)?\bnew\s+(?:System\.Windows\.Shapes\.)?Path\s*\{(?<body>[^{}]*)\}'
    $memberDeclPattern = [regex]'(?m)^\s*(?:private|public|internal|protected)\s+(?:static\s+|sealed\s+|override\s+|async\s+)*[\w<>.,\[\]\?\s]+\s+(?<member>[A-Za-z_]\w*)\s*\('
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedPaths = 0
    foreach ($entry in $CodeByName.GetEnumerator()) {
        $source = [string] $entry.Value
        $memberMatches = @($memberDeclPattern.Matches($source))
        foreach ($match in $pathInitPattern.Matches($source)) {
            $body = $match.Groups['body'].Value
            if ($body -notmatch '\bData\s*=') { continue }
            $checkedPaths++
            $hasStretch = $body -match '\bStretch\s*='
            $hasWidth = $body -match '\bWidth\s*='
            $hasHeight = $body -match '\bHeight\s*='
            $varName = $match.Groups['var'].Value
            if (-not ($hasStretch -or ($hasWidth -and $hasHeight)) -and -not [string]::IsNullOrWhiteSpace($varName)) {
                $tailLength = [Math]::Min(320, $source.Length - ($match.Index + $match.Length))
                $afterText = if ($tailLength -gt 0) { $source.Substring($match.Index + $match.Length, $tailLength) } else { '' }
                $escapedVar = [regex]::Escape($varName)
                if ($afterText -match "\b$escapedVar\s*\.\s*Stretch\s*=") { $hasStretch = $true }
                if ($afterText -match "\b$escapedVar\s*\.\s*Width\s*=") { $hasWidth = $true }
                if ($afterText -match "\b$escapedVar\s*\.\s*Height\s*=") { $hasHeight = $true }
            }
            if ($hasStretch -or ($hasWidth -and $hasHeight)) { continue }
            $enclosing = $memberMatches | Where-Object { $_.Index -lt $match.Index } | Select-Object -Last 1
            $memberName = if ($null -ne $enclosing) { $enclosing.Groups['member'].Value } else { '<top>' }
            $leaks.Add("$($entry.Key):$memberName")
        }
    }
    [pscustomobject]@{ Leaks = @($leaks); CheckedPaths = $checkedPaths }
}

$codePathIconSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'missing-bounds'; Leaks = 1; Code = "class C { private static Path F() => new Path { Data = g, StrokeThickness = 1.5 }; }" },
        @{ Name = 'unrelated-following-grid-size'; Leaks = 1; Code = "class C { private static Grid F() { var p = new Path { Data = g }; var box = new Grid { Width = 16, Height = 16 }; return box; } }" },
        @{ Name = 'has-stretch'; Leaks = 0; Code = "class C { private static Path F() => new Path { Stretch = Stretch.Uniform, Data = g }; }" },
        @{ Name = 'has-width-height'; Leaks = 0; Code = "class C { private static Path F() => new System.Windows.Shapes.Path { Width = 20, Height = 20, Data = g }; }" },
        @{ Name = 'assigned-after-init'; Leaks = 0; Code = "class C { private static Path F() { var p = new Path { Data = g }; p.Width = 14; p.Height = 14; return p; } }" },
        @{ Name = 'system-io-path'; Leaks = 0; Code = "class C { private static string F() => System.IO.Path.Combine(""a"", ""b""); }" }
    )) {
    $caseLeaks = @((Get-UnboundedCodePathIconLeaks -CodeByName @{ 'Case.cs' = $case.Code }).Leaks).Count
    if ($caseLeaks -ne $case.Leaks) { $codePathIconSelfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
}
$codePathIconKnownExemptions = [System.Collections.Generic.HashSet[string]]::new(
    [string[]] @(
        'FloatingWindow.xaml.cs:CreateAddNoteToggleContent'
    ),
    [System.StringComparer]::Ordinal)
$codePathIconScan = Get-UnboundedCodePathIconLeaks -CodeByName $windowCodeByName
$codePathIconActualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($codePathIconScan.Leaks), [System.StringComparer]::Ordinal)
$codePathIconFailures = [System.Collections.Generic.List[string]]::new()
foreach ($leak in $codePathIconScan.Leaks) {
    if (-not $codePathIconKnownExemptions.Contains($leak)) {
        $codePathIconFailures.Add("$leak 构造了带 Data 的 Path 却未声明 Stretch 或 Width+Height，会在较大容器中缩到左上角")
    }
}
foreach ($exempt in $codePathIconKnownExemptions) {
    if (-not $codePathIconActualSet.Contains($exempt)) {
        $codePathIconFailures.Add("豁免项 $exempt 已补齐显式尺寸或 Stretch：请从 codePathIconKnownExemptions 移除以收紧棘轮")
    }
}
$codePathIconProblems = @($codePathIconSelfTestFailures) + @($codePathIconFailures)
$codePathIconDetail = if ($codePathIconProblems.Count -eq 0) {
    "检查 $($codePathIconScan.CheckedPaths) 处 C# Path 图标初始化（存量豁免 $($codePathIconKnownExemptions.Count) 项）；自检 6 例通过"
} else { $codePathIconProblems -join ' | ' }
Add-ToolingCheck -Name 'csharp:path-icon-explicit-bounds' -Passed ($codePathIconProblems.Count -eq 0) -Detail $codePathIconDetail

# PowerShell 同一语句块向默认输出流连续写出两个不同显式属性集的未捕获 Select-Object 管道时，
# 首个对象的默认表格列头会锁死后续格式器，导致后一条 Select-Object 的异名属性静默输出为空行。
function Get-SelectObjectPropertySignature {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.CommandAst] $Command)
    if ($Command.GetCommandName() -notin @('Select-Object', 'select')) { return $null }
    $elements = $Command.CommandElements
    $props = [System.Collections.Generic.List[string]]::new()
    $consumeArgument = {
        param($argAst)
        if ($argAst -is [System.Management.Automation.Language.ArrayLiteralAst]) {
            foreach ($sub in $argAst.Elements) {
                if ($sub -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $sub.Value -ne '*') {
                    $props.Add($sub.Value.Trim().ToLowerInvariant())
                }
                else { return $false }
            }
            return $true
        }
        if ($argAst -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $argAst.Value -ne '*') {
            $props.Add($argAst.Value.Trim().ToLowerInvariant())
            return $true
        }
        return $false
    }
    for ($i = 1; $i -lt $elements.Count; $i++) {
        $el = $elements[$i]
        if ($el -is [System.Management.Automation.Language.CommandParameterAst]) {
            $pName = $el.ParameterName
            if ($pName -match '^Expand') { return $null }
            if ($pName -match '^Prop') {
                $arg = if ($null -ne $el.Argument) { $el.Argument } elseif ($i + 1 -lt $elements.Count) { $i++; $elements[$i] } else { $null }
                if ($null -eq $arg -or -not (& $consumeArgument $arg)) { return $null }
            }
            elseif ($pName -in @('Unique', 'Wait', 'CaseInsensitive')) {
                continue
            }
            else {
                if ($null -eq $el.Argument -and $i + 1 -lt $elements.Count -and $elements[$i + 1] -isnot [System.Management.Automation.Language.CommandParameterAst]) {
                    $i++
                }
            }
        }
        else {
            if (-not (& $consumeArgument $el)) { return $null }
        }
    }
    if ($props.Count -eq 0) { return $null }
    return ($props -join ',')
}

function Get-PsCustomObjectLiteralSignature {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Node)
    if ($Node -isnot [System.Management.Automation.Language.ConvertExpressionAst]) { return $null }
    if ($Node.Type.TypeName.Name -notmatch '^(?i)pscustomobject$') { return $null }
    $ht = $Node.Child
    if ($ht -is [System.Management.Automation.Language.ConvertExpressionAst] -and $ht.Type.TypeName.Name -match '^(?i)ordered$') {
        $ht = $ht.Child
    }
    if ($ht -isnot [System.Management.Automation.Language.HashtableAst]) { return $null }
    $keys = [System.Collections.Generic.List[string]]::new()
    foreach ($kv in $ht.KeyValuePairs) {
        if ($kv.Item1 -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
            $keys.Add($kv.Item1.Value.Trim().ToLowerInvariant())
        }
        else { return $null }
    }
    if ($keys.Count -eq 0) { return $null }
    return ($keys -join ',')
}

function Get-MixedSelectObjectStreamIssues {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast)
    $issues = [System.Collections.Generic.List[string]]::new()
    $blocks = @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.StatementBlockAst] -or
                $node -is [System.Management.Automation.Language.NamedBlockAst]
            }, $true))
    foreach ($block in $blocks) {
        $varSignatures = @{}
        $firstSig = $null
        $firstLine = 0
        $firstHasSelect = $false
        foreach ($stmt in $block.Statements) {
            if ($stmt -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $stmt.Left -is [System.Management.Automation.Language.VariableExpressionAst]) {
                $varName = $stmt.Left.VariablePath.UserPath.ToLowerInvariant()
                $assignedSig = $null
                if ($stmt.Right -is [System.Management.Automation.Language.PipelineAst] -and
                    $stmt.Right.PipelineElements.Count -gt 0 -and
                    $stmt.Right.PipelineElements[-1] -is [System.Management.Automation.Language.CommandAst]) {
                    $assignedSig = Get-SelectObjectPropertySignature -Command $stmt.Right.PipelineElements[-1]
                }
                if ([string]::IsNullOrWhiteSpace($assignedSig)) {
                    $psNodes = @($stmt.Right.FindAll({
                                param($n)
                                $n -is [System.Management.Automation.Language.ConvertExpressionAst] -and
                                $n.Type.TypeName.Name -match '^(?i)pscustomobject$'
                            }, $false))
                    $foundSigs = [System.Collections.Generic.HashSet[string]]::new()
                    foreach ($pn in $psNodes) {
                        $candidateSig = Get-PsCustomObjectLiteralSignature -Node $pn
                        if (-not [string]::IsNullOrWhiteSpace($candidateSig)) { [void] $foundSigs.Add($candidateSig) }
                    }
                    if ($foundSigs.Count -eq 1) { $assignedSig = @($foundSigs)[0] }
                }
                if (-not [string]::IsNullOrWhiteSpace($assignedSig)) { $varSignatures[$varName] = $assignedSig }
                else { [void] $varSignatures.Remove($varName) }
                continue
            }
            if ($stmt -isnot [System.Management.Automation.Language.PipelineAst]) { continue }
            if ($stmt.PipelineElements.Count -eq 0) { continue }
            $sig = $null
            $isSelect = $false
            if ($stmt.PipelineElements.Count -eq 1 -and
                $stmt.PipelineElements[0] -is [System.Management.Automation.Language.CommandExpressionAst] -and
                $stmt.PipelineElements[0].Redirections.Count -eq 0) {
                $expr = $stmt.PipelineElements[0].Expression
                $sig = Get-PsCustomObjectLiteralSignature -Node $expr
                if ([string]::IsNullOrWhiteSpace($sig) -and $expr -is [System.Management.Automation.Language.VariableExpressionAst]) {
                    $vn = $expr.VariablePath.UserPath.ToLowerInvariant()
                    if ($varSignatures.ContainsKey($vn)) { $sig = $varSignatures[$vn] }
                }
            }
            else {
                $lastElement = $stmt.PipelineElements[-1]
                if ($lastElement -is [System.Management.Automation.Language.CommandAst] -and $lastElement.Redirections.Count -eq 0) {
                    $sig = Get-SelectObjectPropertySignature -Command $lastElement
                    if (-not [string]::IsNullOrWhiteSpace($sig)) { $isSelect = $true }
                }
            }
            if ([string]::IsNullOrWhiteSpace($sig)) { continue }
            if ($null -eq $firstSig) {
                $firstSig = $sig
                $firstLine = $stmt.Extent.StartLineNumber
                $firstHasSelect = $isSelect
            }
            elseif ($sig -ne $firstSig -and ($firstHasSelect -or $isSelect)) {
                $issues.Add("第 $($stmt.Extent.StartLineNumber) 行与第 $firstLine 行在同一输出流混排不同属性集的 Select-Object/对象输出（[$firstSig] vs [$sig]）")
            }
        }
    }
    @($issues)
}

$mixedSelectSelfTestCases = @(
    @{ Name = 'mixed-stream'; Issues = 1; Source = 'Get-ChildItem a | Select-Object -First 5 Name; Get-ChildItem b | Select-Object -First 5 FullName' },
    @{ Name = 'select-and-pscustomobject-var'; Issues = 1; Source = '$rows = foreach ($x in 1..2) { [pscustomobject]@{ RelativePath = $x; Length = 1; SHA256 = "A" } }; Get-Item a | Select-Object FullName, Length, LastWriteTime; $rows' },
    @{ Name = 'select-and-pscustomobject-literal'; Issues = 1; Source = 'Get-Item a | Select-Object FullName, Length; [pscustomobject]@{ Path = "b"; Hash = "C" }' },
    @{ Name = 'same-properties'; Issues = 0; Source = 'Get-ChildItem a | Select-Object Name, Length; Get-ChildItem b | Select-Object Name, Length' },
    @{ Name = 'expand-property'; Issues = 0; Source = 'Get-ChildItem a | Select-Object -First 5 Name; Get-ChildItem b | Select-Object -ExpandProperty FullName' },
    @{ Name = 'captured-variables'; Issues = 0; Source = '$x = Get-ChildItem a | Select-Object Name; $y = Get-ChildItem b | Select-Object FullName' },
    @{ Name = 'piped-to-json'; Issues = 0; Source = 'Get-ChildItem a | Select-Object Name | ConvertTo-Json; Get-ChildItem b | Select-Object FullName | ConvertTo-Json' },
    @{ Name = 'formatted-out-string'; Issues = 0; Source = '$rows = [pscustomobject]@{ RelativePath = "a"; SHA256 = "B" }; (Get-Item a | Select-Object FullName, Length | Format-Table -AutoSize | Out-String).TrimEnd(); ($rows | Format-Table -AutoSize | Out-String).TrimEnd()' }
)
$mixedSelectSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in $mixedSelectSelfTestCases) {
    $tokens = $null
    $errors = $null
    $caseIssues = @(Get-MixedSelectObjectStreamIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
    if ($caseIssues -ne $case.Issues) { $mixedSelectSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
}
$mixedSelectFailures = [System.Collections.Generic.List[string]]::new()
foreach ($scriptFile in $externalInvocationPaths) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
    foreach ($issue in @(Get-MixedSelectObjectStreamIssues -Ast $ast)) {
        $mixedSelectFailures.Add("$([System.IO.Path]::GetRelativePath($repoRoot, $scriptFile.FullName))：$issue")
    }
}
$mixedSelectProblems = @($mixedSelectSelfTestFailures) + @($mixedSelectFailures)
$mixedSelectDetail = if ($mixedSelectProblems.Count -eq 0) { "扫描 $($externalInvocationPaths.Count) 个脚本无同流异构 Select-Object/对象混排；自检 $($mixedSelectSelfTestCases.Count) 例通过" } else { $mixedSelectProblems -join ' | ' }
Add-ToolingCheck -Name 'powershell:mixed-select-object-stream' -Passed ($mixedSelectProblems.Count -eq 0) -Detail $mixedSelectDetail

# CI 可移植临时目录与 NTFS 硬链接禁令：
# 1) 禁止硬编码本机 D:\Codex\temp 缓存路径（GitHub Actions windows-latest 无 D:\ 盘，应改用 [System.IO.Path]::GetTempPath() 或 $env:TEMP）；
# 2) 禁止对文件创建 NTFS 硬链接（New-Item -ItemType HardLink / CreateHardLink），否则 Build -Clean 的 safe-tree-delete 会因链接计数/占用语义受阻，应改用 %TEMP% Directory Junction 或复制。
function Get-CiPortableTempAndHardlinkIssues {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast)
    $hostTempPattern = '(?i)D:[\\/]' + 'Codex[\\/]' + 'temp(?:[\\/]|$)'
    $createHardLinkPattern = '\bCreateHard' + 'Link[AW]?\b'
    $forbiddenItemType = 'Hard' + 'Link'
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($strNode in $Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
                $node -is [System.Management.Automation.Language.ExpandableStringExpressionAst]
            }, $true)) {
        if ($strNode.Value -match $hostTempPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行硬编码本机临时目录（CI 无 D:\ 盘，应改用 [System.IO.Path]::GetTempPath() 或 `$env:TEMP）")
        }
        if ($strNode.Value -match $createHardLinkPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行引用 Win32 硬链接 API（NTFS 硬链接会破坏 Build -Clean 的 safe-tree-delete，应改用 %TEMP% Directory Junction 或复制）")
        }
    }
    foreach ($cmd in $Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -in @('New-Item', 'ni')
            }, $true)) {
        $elements = $cmd.CommandElements
        for ($i = 1; $i -lt $elements.Count; $i++) {
            $el = $elements[$i]
            if ($el -is [System.Management.Automation.Language.CommandParameterAst] -and
                $el.ParameterName -in @('ItemType', 'Type')) {
                $arg = if ($null -ne $el.Argument) { $el.Argument } elseif ($i + 1 -lt $elements.Count) { $elements[$i + 1] } else { $null }
                if (($arg -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
                        $arg -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) -and
                    $arg.Value.Trim() -ieq $forbiddenItemType) {
                    $issues.Add("第 $($cmd.Extent.StartLineNumber) 行使用 $($cmd.GetCommandName()) -ItemType $forbiddenItemType（NTFS 硬链接会破坏 safe-tree-delete，应改用 -ItemType Junction 或复制）")
                }
            }
        }
    }
    @($issues)
}

$hostTempBackslashSample = 'D:\Codex' + '\temp\minmin-addtype-cache'
$hostTempSlashSample = 'D:/Codex' + '/temp/cache'
$hardLinkTypeSample = 'Hard' + 'Link'
$createHardLinkSample = 'CreateHard' + 'LinkW'
$ciTempHardlinkSelfTestCases = @(
    @{ Name = 'hardcoded-codex-temp-backslash'; Issues = 1; Source = "`$cacheDir = '$hostTempBackslashSample'" },
    @{ Name = 'hardcoded-codex-temp-slash'; Issues = 1; Source = "`$cacheDir = '$hostTempSlashSample'" },
    @{ Name = 'new-item-hardlink'; Issues = 1; Source = "New-Item -ItemType $hardLinkTypeSample -Path `$dst -Target `$src" },
    @{ Name = 'create-hardlink-pinvoke'; Issues = 1; Source = "`$cs = 'extern bool $createHardLinkSample(string a, string b, IntPtr c);'" },
    @{ Name = 'get-temp-path-allowed'; Issues = 0; Source = "`$cacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'minmin-addtype-cache'" },
    @{ Name = 'managed-tools-path-allowed'; Issues = 0; Source = "`$dotnet = 'D:\Codex\tools\dotnet\10.0\dotnet.exe'" },
    @{ Name = 'junction-allowed'; Issues = 0; Source = "New-Item -ItemType Junction -Path `$dst -Target `$src" }
)
$ciTempHardlinkSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in $ciTempHardlinkSelfTestCases) {
    $tokens = $null
    $errors = $null
    $caseIssues = @(Get-CiPortableTempAndHardlinkIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
    if ($caseIssues -ne $case.Issues) { $ciTempHardlinkSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
}
$ciTempHardlinkFailures = [System.Collections.Generic.List[string]]::new()
foreach ($scriptFile in $externalInvocationPaths) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
    foreach ($issue in @(Get-CiPortableTempAndHardlinkIssues -Ast $ast)) {
        $ciTempHardlinkFailures.Add("$([System.IO.Path]::GetRelativePath($repoRoot, $scriptFile.FullName))：$issue")
    }
}
$ciTempHardlinkProblems = @($ciTempHardlinkSelfTestFailures) + @($ciTempHardlinkFailures)
$ciTempHardlinkDetail = if ($ciTempHardlinkProblems.Count -eq 0) { "扫描 $($externalInvocationPaths.Count) 个脚本无硬编码 D:\Codex\temp 或 NTFS 硬链接；自检 $($ciTempHardlinkSelfTestCases.Count) 例通过" } else { $ciTempHardlinkProblems -join ' | ' }
Add-ToolingCheck -Name 'powershell:ci-portable-temp-and-no-hardlink' -Passed ($ciTempHardlinkProblems.Count -eq 0) -Detail $ciTempHardlinkDetail

# 安装器瞬时锁重试预算守卫：Countdown.Core.Tests.Installer.ps1 含 Remaining >= 2 的瞬时占用重试用例（需第 3 次尝试成功），
# 在 Windows 15.6ms 计时粒度与 BelowNormal 调度抖动下，传入正整数 -FileLockRetryMilliseconds < 250ms 会饿死第 3 次重试。
function Get-InstallerTransientLockRetryBudgetIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [int] $MinRetryMilliseconds = 250
    )
    $maxTransientRemaining = 0
    foreach ($ht in $Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.HashtableAst] }, $true)) {
        foreach ($kv in $ht.KeyValuePairs) {
            if ($kv.Item1 -isnot [System.Management.Automation.Language.StringConstantExpressionAst] -or
                $kv.Item1.Value -ine 'Remaining') { continue }
            $valExpr = $null
            if ($kv.Item2 -is [System.Management.Automation.Language.PipelineAst] -and
                $kv.Item2.PipelineElements.Count -eq 1 -and
                $kv.Item2.PipelineElements[0] -is [System.Management.Automation.Language.CommandExpressionAst]) {
                $valExpr = $kv.Item2.PipelineElements[0].Expression
            }
            elseif ($kv.Item2 -is [System.Management.Automation.Language.ExpressionAst]) {
                $valExpr = $kv.Item2
            }
            if ($valExpr -is [System.Management.Automation.Language.ConstantExpressionAst] -and
                ($valExpr.Value -is [int] -or $valExpr.Value -is [long])) {
                $rem = [int] $valExpr.Value
                if ($rem -gt $maxTransientRemaining) { $maxTransientRemaining = $rem }
            }
        }
    }
    if ($maxTransientRemaining -lt 2) { return @() }
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($cmd in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                $n.GetCommandName() -eq 'Install-CountdownProgram'
            }, $true)) {
        $elements = $cmd.CommandElements
        for ($i = 1; $i -lt $elements.Count; $i++) {
            $el = $elements[$i]
            if ($el -is [System.Management.Automation.Language.CommandParameterAst] -and
                $el.ParameterName -eq 'FileLockRetryMilliseconds') {
                $arg = if ($null -ne $el.Argument) { $el.Argument } elseif ($i + 1 -lt $elements.Count) { $elements[$i + 1] } else { $null }
                if ($arg -is [System.Management.Automation.Language.ConstantExpressionAst] -and
                    ($arg.Value -is [int] -or $arg.Value -is [long] -or $arg.Value -is [double])) {
                    $ms = [int] $arg.Value
                    if ($ms -gt 0 -and $ms -lt $MinRetryMilliseconds) {
                        $issues.Add("第 $($cmd.Extent.StartLineNumber) 行 -FileLockRetryMilliseconds $ms 低于 $MinRetryMilliseconds ms（存在 Remaining=$maxTransientRemaining 的瞬时占用用例，低预算会在 Windows 15.6ms 计时粒度与 BelowNormal 抖动下饿死重试）")
                    }
                }
            }
        }
    }
    @($issues)
}

$retryBudgetSelfTestCases = @(
    @{ Name = 'too-small-with-transient-lock'; Issues = 1; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 60' },
    @{ Name = 'adequate-with-transient-lock'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 500' },
    @{ Name = 'zero-explicit-allowed'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 0' },
    @{ Name = 'omitted-default-allowed'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetrySeconds 1' },
    @{ Name = 'permanent-lock-only-ignored'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = -1 }); Install-CountdownProgram -FileLockRetryMilliseconds 60' }
)
$retryBudgetSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in $retryBudgetSelfTestCases) {
    $tokens = $null
    $errors = $null
    $caseIssues = @(Get-InstallerTransientLockRetryBudgetIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
    if ($caseIssues -ne $case.Issues) { $retryBudgetSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
}
$installerTestPath = Join-Path $repoRoot 'Countdown.Core.Tests.Installer.ps1'
$retryBudgetTokens = $null
$retryBudgetErrors = $null
$installerTestAst = [System.Management.Automation.Language.Parser]::ParseFile($installerTestPath, [ref] $retryBudgetTokens, [ref] $retryBudgetErrors)
$retryBudgetFailures = @(Get-InstallerTransientLockRetryBudgetIssues -Ast $installerTestAst)
$retryBudgetProblems = @($retryBudgetSelfTestFailures) + @($retryBudgetFailures)
$retryBudgetDetail = if ($retryBudgetProblems.Count -eq 0) { "Countdown.Core.Tests.Installer.ps1 瞬时占用重试预算 >= 250ms；自检 $($retryBudgetSelfTestCases.Count) 例通过" } else { $retryBudgetProblems -join ' | ' }
Add-ToolingCheck -Name 'installer:transient-lock-retry-budget' -Passed ($retryBudgetProblems.Count -eq 0) -Detail $retryBudgetDetail

# 2026-12-23 /retro 守卫 1：Invoke-CountdownSuiteLowImpact.ps1 的 -Stage 禁止使用 [Parameter(Mandatory)]，
# 否则非交互/无 TTY 子进程漏传 -Stage 会挂死在交互提示等待 stdin；须在参数校验中立即非零报错。
function Get-SuiteLauncherMandatoryStageIssues {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.ScriptBlockAst] $Ast)
    $issues = [System.Collections.Generic.List[string]]::new()
    if ($null -eq $Ast.ParamBlock) {
        $issues.Add('缺少 param 块')
        return @($issues)
    }
    $stageParam = $Ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Stage' } | Select-Object -First 1
    if ($null -eq $stageParam) {
        $issues.Add('未找到 $Stage 参数')
        return @($issues)
    }
    foreach ($attr in $stageParam.Attributes) {
        if ($attr -is [System.Management.Automation.Language.AttributeAst] -and $attr.TypeName.Name -ieq 'Parameter') {
            foreach ($named in $attr.NamedArguments) {
                if ($named.ArgumentName -ieq 'Mandatory') {
                    $issues.Add('第 ' + $attr.Extent.StartLineNumber + ' 行 $Stage 带有 Mandatory 属性，无 TTY 漏传参数时会挂死等待 stdin；请改为默认空数组并在正文立即 throw')
                }
            }
        }
    }
    @($issues)
}

$stageGuardSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'mandatory-rejected'; Issues = 1; Source = 'param([Parameter(Mandatory)] [string[]] $Stage)' },
        @{ Name = 'non-mandatory-allowed'; Issues = 0; Source = 'param([string[]] $Stage = @())' }
    )) {
    $t = $null; $e = $null
    $cnt = @(Get-SuiteLauncherMandatoryStageIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $t, [ref] $e))).Count
    if ($cnt -ne $case.Issues) { $stageGuardSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $cnt") }
}
$suiteLauncherPath = Join-Path $PSScriptRoot 'Invoke-CountdownSuiteLowImpact.ps1'
$slTokens = $null; $slErrors = $null
$slAst = [System.Management.Automation.Language.Parser]::ParseFile($suiteLauncherPath, [ref] $slTokens, [ref] $slErrors)
$stageGuardIssues = @(Get-SuiteLauncherMandatoryStageIssues -Ast $slAst)
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $fastFailOut = @(& pwsh -NoLogo -NoProfile -NonInteractive -File $suiteLauncherPath 2>&1 | ForEach-Object { "$_" })
    $fastFailExit = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = $prevEap
}
if ($fastFailExit -eq 0 -or -not (($fastFailOut -join "`n") -match '缺少必选参数 -Stage')) {
    $stageGuardIssues += "无 -Stage 非交互运行未快速报缺参错（exit=$fastFailExit）"
}
$stageGuardProblems = @($stageGuardSelfTestFailures) + @($stageGuardIssues)
$stageGuardDetail = if ($stageGuardProblems.Count -eq 0) { 'Invoke-CountdownSuiteLowImpact.ps1 漏传 -Stage 立即非零退出（无 Mandatory stdin 挂起）；自检 2 例通过' } else { $stageGuardProblems -join ' | ' }
Add-ToolingCheck -Name 'suite:non-interactive-stage-validation' -Passed ($stageGuardProblems.Count -eq 0) -Detail $stageGuardDetail

# 2026-12-23 /retro 守卫 2：src/MinminCountdown.Core/*.cs 每个源码文件必须显式归类为
# VisualReferenceBaseline.CanonicalSourcePaths（主窗或悬浮窗）或非视觉核心豁免表，防止新增排序/投影文件漏绑基线。
function Get-CoreVisualBaselineCoverageIssues {
    param(
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $CoreFiles,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $BoundCorePaths,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $NonVisualExemptPaths
    )
    $bound = [System.Collections.Generic.HashSet[string]]::new([string[]] $BoundCorePaths, [System.StringComparer]::OrdinalIgnoreCase)
    $exempt = [System.Collections.Generic.HashSet[string]]::new([string[]] $NonVisualExemptPaths, [System.StringComparer]::OrdinalIgnoreCase)
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($path in $CoreFiles) {
        if (-not $bound.Contains($path) -and -not $exempt.Contains($path)) {
            $issues.Add("新增核心源码 $path 未登记在 VisualReferenceBaseline.CanonicalSourcePaths 或非视觉核心豁免表")
        }
    }
    foreach ($path in $NonVisualExemptPaths) {
        if ($bound.Contains($path)) {
            $issues.Add("$path 已在 VisualReferenceBaseline 绑定，不应同时保留在非视觉豁免表")
        }
    }
    @($issues)
}

$coreCoverageSelfTestFailures = [System.Collections.Generic.List[string]]::new()
foreach ($case in @(
        @{ Name = 'unbound-new-core-file'; Issues = 1; Core = @('src/MinminCountdown.Core/NewOrdering.cs'); Bound = @(); Exempt = @() },
        @{ Name = 'bound-core-file-passes'; Issues = 0; Core = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Bound = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Exempt = @() },
        @{ Name = 'duplicate-bound-and-exempt'; Issues = 1; Core = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Bound = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Exempt = @('src/MinminCountdown.Core/CountdownOrdering.cs') }
    )) {
    $cnt = @(Get-CoreVisualBaselineCoverageIssues -CoreFiles $case.Core -BoundCorePaths $case.Bound -NonVisualExemptPaths $case.Exempt).Count
    if ($cnt -ne $case.Issues) { $coreCoverageSelfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $cnt") }
}
$nonVisualCoreExempt = @(
    'src/MinminCountdown.Core/CalendarOccurrenceCalculator.cs',     # 纯提醒日历发生项计算，不直接渲染双窗基线帧
    'src/MinminCountdown.Core/ConfirmationCopy.cs',                 # 仅确认对话框文案
    'src/MinminCountdown.Core/ReminderEditing.cs',                  # 仅提醒规则编辑器校验逻辑
    'src/MinminCountdown.Core/SettingsDeploymentEquivalence.cs',    # 仅无界面部署等价比较 CLI
    'src/MinminCountdown.Core/SettingsFileOperations.cs',           # 仅磁盘原子写与备份 I/O
    'src/MinminCountdown.Core/SettingsRecovery.cs',                 # 仅启动损坏设置备份恢复流
    'src/MinminCountdown.Core/SettingsStore.cs',                    # 仅设置文件读写锁编排
    'src/MinminCountdown.Core/SettingsSynchronization.cs'           # 仅跨进程命名互斥体同步
)
$actualCoreFiles = @(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src\MinminCountdown.Core') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { "src/MinminCountdown.Core/$($_.Name)" })
$baselineSourceText = [System.IO.File]::ReadAllText((Join-Path $repoRoot 'src\MinminCountdown.WindowVerification\VisualReferenceBaseline.cs'))
$boundCoreMatches = @([regex]::Matches($baselineSourceText, '"(src/MinminCountdown\.Core/[^"]+\.cs)"') |
    ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
$coreCoverageIssues = @(Get-CoreVisualBaselineCoverageIssues -CoreFiles $actualCoreFiles -BoundCorePaths $boundCoreMatches -NonVisualExemptPaths $nonVisualCoreExempt)
$coreCoverageProblems = @($coreCoverageSelfTestFailures) + @($coreCoverageIssues)
$coreCoverageDetail = if ($coreCoverageProblems.Count -eq 0) { "src/MinminCountdown.Core $($actualCoreFiles.Count) 个源码已全部归类（绑定 $($boundCoreMatches.Count) + 非视觉豁免 $($nonVisualCoreExempt.Count)）；自检 3 例通过" } else { $coreCoverageProblems -join ' | ' }
Add-ToolingCheck -Name 'visual-baseline:core-source-coverage' -Passed ($coreCoverageProblems.Count -eq 0) -Detail $coreCoverageDetail

if ([string]::IsNullOrWhiteSpace($BaseCommit)) { $BaseCommit = 'origin/main' }
if ([string]::IsNullOrWhiteSpace($CandidateCommit)) { $CandidateCommit = 'HEAD' }
$diffCheck = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownPublicationDiff.ps1') -RepositoryRoot $repoRoot -BaseCommit $BaseCommit -CandidateCommit $CandidateCommit -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'git:publication-diff-check' -Passed ($LASTEXITCODE -eq 0 -and [bool] $diffCheck.Valid) -Detail ($diffCheck | ConvertTo-Json -Compress -Depth 10)
$bomSelfTest = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -SelfTest -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'utf8-bom-drift:self-test' -Passed ($LASTEXITCODE -eq 0 -and [bool] $bomSelfTest.Valid) -Detail ($bomSelfTest | ConvertTo-Json -Compress -Depth 10)
$bomDriftCheck = & pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -RepositoryRoot $repoRoot -BaseCommit $BaseCommit -CandidateCommit $CandidateCommit -Json | ConvertFrom-Json -Depth 10
Add-ToolingCheck -Name 'git:utf8-bom-drift' -Passed ($LASTEXITCODE -eq 0 -and [bool] $bomDriftCheck.Valid) -Detail ($bomDriftCheck | ConvertTo-Json -Compress -Depth 10)

$testRootDetail = if ($testRootLeaks.Count -eq 0) { '通过的子测试没在 logs\ 与仓库根留下 *-test-* 测试根' } else { "$($testRootLeaks -join ' | ')：断言全部通过后删掉测试根，断言失败时才留作现场" }
Add-ToolingCheck -Name 'tests:leftover-test-roots' -Passed ($testRootLeaks.Count -eq 0) -Detail $testRootDetail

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
