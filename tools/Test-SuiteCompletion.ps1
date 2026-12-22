#requires -Version 7.0
[CmdletBinding()]
param([switch]$Json)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteRun.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteStages.psm1') -Force
$required=@(Get-CountdownRequiredSuiteStage)
$stages=@($required | ForEach-Object { [pscustomobject]@{Stage=$_;Status='Completed';ExitCode=0;BuildReceipt=$null} })
$run=[pscustomobject]@{Status='Completed';ExitCode=0;Stages=$stages}
$checks=[Collections.Generic.List[string]]::new()
function Check([bool]$Value,[string]$Name) { if (-not $Value) { throw "Suite completion regression: $Name" }; $checks.Add($Name) }
Check (($required -join ',') -ceq 'Build,Core,CSharp,SourceValidation,InstallValidate') 'required-stage-list-is-five-without-ui'
Check ((Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel 2 -MaxParallelBound $false -Closeout $false -Stage @('Core','CSharp')) -eq 2) 'non-closeout-keeps-default-max-parallel'
Check ((Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel 2 -MaxParallelBound $false -Closeout $true -Stage $required) -eq 2) 'closeout-five-stage-defaults-to-two-lane-parallel'
Check ((Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel 2 -MaxParallelBound $false -Closeout $true -Stage ($required + @('ValidationHarness'))) -eq 1) 'closeout-with-validation-harness-defaults-to-serial'
Check ((Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel 2 -MaxParallelBound $false -Closeout $false -Stage @('ValidationHarness','Core')) -eq 1) 'validation-harness-defaults-to-serial'
Check ((Resolve-CountdownSuiteMaxParallel -RequestedMaxParallel 3 -MaxParallelBound $true -Closeout $true -Stage $required) -eq 3) 'closeout-honors-explicit-max-parallel'
$launcherPath=Join-Path $PSScriptRoot 'Invoke-CountdownSuiteLowImpact.ps1'
$priorNativePreference=$PSNativeCommandUseErrorActionPreference
$PSNativeCommandUseErrorActionPreference=$false
$uiRejection=@(& pwsh -NoLogo -NoProfile -NonInteractive -File $launcherPath -Stage Ui -Closeout 2>&1)
$uiRejectionCode=$LASTEXITCODE
$PSNativeCommandUseErrorActionPreference=$priorNativePreference
Check ($uiRejectionCode -ne 0 -and ($uiRejection -join ' ') -match '无效 Stage：Ui') 'ui-stage-is-rejected-before-any-test-execution'
function Get-UninitializedFinallyVariables {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.ScriptBlockAst] $Ast)
    $uninitialized = [System.Collections.Generic.List[string]]::new()
    $tryWithFinallyCount = 0
    if ($null -eq $Ast.EndBlock) { return [pscustomobject]@{ TryCount = 0; Uninitialized = @() } }
    $declaredBefore = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if ($null -ne $Ast.ParamBlock) {
        foreach ($paramAst in $Ast.ParamBlock.Parameters) {
            if ($null -ne $paramAst.Name -and $null -ne $paramAst.Name.VariablePath) {
                [void]$declaredBefore.Add($paramAst.Name.VariablePath.UserPath)
            }
        }
    }
    $autoVars = [System.Collections.Generic.HashSet[string]]::new(
        [string[]]@('null', 'true', 'false', '_', 'psitem', 'lastexitcode', 'error', 'pid', 'psscriptroot', 'pscommandpath', 'psboundparameters', 'args', 'input', 'matches', 'foreach', 'switch', 'this', 'myinvocation', 'host', 'executioncontext', 'erroractionpreference', 'psnativecommanduseerroractionpreference'),
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($stmt in $Ast.EndBlock.Statements) {
        if ($stmt -is [System.Management.Automation.Language.AssignmentStatementAst]) {
            $lhs = $stmt.Left
            while ($lhs -is [System.Management.Automation.Language.ConvertExpressionAst]) { $lhs = $lhs.Child }
            if ($lhs -is [System.Management.Automation.Language.VariableExpressionAst] -and -not $lhs.VariablePath.IsDriveQualified) {
                [void]$declaredBefore.Add($lhs.VariablePath.UserPath)
            }
            continue
        }
        if ($stmt -isnot [System.Management.Automation.Language.TryStatementAst] -or $null -eq $stmt.Finally) { continue }
        $tryWithFinallyCount++
        $finallyAssigned = @{}
        foreach ($assign in $stmt.Finally.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] }, $false)) {
            $lhs = $assign.Left
            while ($lhs -is [System.Management.Automation.Language.ConvertExpressionAst]) { $lhs = $lhs.Child }
            if ($lhs -is [System.Management.Automation.Language.VariableExpressionAst] -and -not $lhs.VariablePath.IsDriveQualified) {
                $k = $lhs.VariablePath.UserPath.ToLowerInvariant()
                if (-not $finallyAssigned.ContainsKey($k) -or $assign.Extent.EndOffset -lt $finallyAssigned[$k]) {
                    $finallyAssigned[$k] = $assign.Extent.EndOffset
                }
            }
        }
        foreach ($varNode in $stmt.Finally.FindAll({ param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] }, $false)) {
            if ($varNode.VariablePath.IsDriveQualified -or $varNode.VariablePath.IsGlobal) { continue }
            $name = $varNode.VariablePath.UserPath
            if ($autoVars.Contains($name)) { continue }
            $p = $varNode.Parent
            while ($p -is [System.Management.Automation.Language.ConvertExpressionAst]) { $p = $p.Parent }
            if ($p -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $varNode.Extent.StartOffset -ge $p.Left.Extent.StartOffset -and
                $varNode.Extent.EndOffset -le $p.Left.Extent.EndOffset) { continue }
            $isLoopVar = $false
            $cursor = $varNode.Parent
            while ($null -ne $cursor -and $cursor -ne $stmt.Finally) {
                if ($cursor -is [System.Management.Automation.Language.ForEachStatementAst] -and
                    $null -ne $cursor.Variable -and
                    $cursor.Variable.VariablePath.UserPath -ieq $name -and
                    ($varNode -eq $cursor.Variable -or $varNode.Extent.StartOffset -ge $cursor.Body.Extent.StartOffset)) {
                    $isLoopVar = $true
                    break
                }
                $cursor = $cursor.Parent
            }
            if ($isLoopVar) { continue }
            if ($declaredBefore.Contains($name)) { continue }
            $lowerName = $name.ToLowerInvariant()
            if ($finallyAssigned.ContainsKey($lowerName) -and $finallyAssigned[$lowerName] -le $varNode.Extent.StartOffset) { continue }
            if (-not $uninitialized.Contains($name)) { $uninitialized.Add($name) }
        }
    }
    [pscustomobject]@{ TryCount = $tryWithFinallyCount; Uninitialized = @($uninitialized) }
}
$finallyTokens = $null
$finallyErrors = $null
$badFinallyAst = [System.Management.Automation.Language.Parser]::ParseInput("Set-StrictMode -Version Latest`n`$mutexHeld = `$false`ntry { throw 'preflight'; `$lateFlag = `$false } finally { if (`$lateFlag) { 'cleanup' }; if (`$mutexHeld) { 'release' } }", [ref]$finallyTokens, [ref]$finallyErrors)
$badFinallyCheck = Get-UninitializedFinallyVariables -Ast $badFinallyAst
$goodFinallyAst = [System.Management.Automation.Language.Parser]::ParseInput("param([string]`$Name)`n`$mutexHeld = `$false`n`$lateFlag = `$false`ntry { `$lateFlag = `$true } finally { if (`$lateFlag) { foreach (`$p in @(`$Name)) { `$env:FOO = `$p } }; if (`$mutexHeld) { 'release' } }", [ref]$finallyTokens, [ref]$finallyErrors)
$goodFinallyCheck = Get-UninitializedFinallyVariables -Ast $goodFinallyAst
$launcherFinallyAst = [System.Management.Automation.Language.Parser]::ParseFile($launcherPath, [ref]$finallyTokens, [ref]$finallyErrors)
$launcherFinallyCheck = Get-UninitializedFinallyVariables -Ast $launcherFinallyAst
Check ($badFinallyCheck.Uninitialized.Count -eq 1 -and $badFinallyCheck.Uninitialized[0] -eq 'lateFlag' -and $goodFinallyCheck.Uninitialized.Count -eq 0 -and $launcherFinallyCheck.TryCount -ge 1 -and $launcherFinallyCheck.Uninitialized.Count -eq 0) 'launcher-finally-variables-initialized-before-try'
$stages[0].BuildReceipt=[pscustomobject]@{SchemaVersion=1;Mode='Incremental';Clean=$false;ReadyToRun=$true}
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'incremental-build-zero-cannot-complete-closeout'
$stages[0].BuildReceipt=[pscustomobject]@{SchemaVersion=1;Mode='Incremental';Clean=$false;ReadyToRun=$false}
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'incremental-non-r2r-build-cannot-complete-closeout'
$stages[0].BuildReceipt=[pscustomobject]@{SchemaVersion=1;Mode='CleanR2R';Clean=$true;ReadyToRun=$true}
Check (Test-CountdownSuiteCompletion -Run $run).Valid 'clean-r2r-and-required-stages-complete-closeout'
$stages[0].BuildReceipt=$null
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'build-zero-without-mode-receipt-is-insufficient'
$stages[0].BuildReceipt=[pscustomobject]@{Mode='CleanR2R'}
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'incomplete-build-mode-receipt-fails-closed'
$stages[0].BuildReceipt=[pscustomobject]@{SchemaVersion=1;Mode='CleanR2R';Clean=$true;ReadyToRun=$false}
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'clean-without-r2r-is-insufficient'
$stages[0].BuildReceipt=[pscustomobject]@{SchemaVersion=1;Mode='CleanR2R';Clean=$true;ReadyToRun=$true}
$stages[1].Status='Failed';$stages[1].ExitCode=1
Check (-not (Test-CountdownSuiteCompletion -Run $run).Valid) 'failed-required-stage-cannot-be-masked-by-build'
$stages[1].Status='Completed';$stages[1].ExitCode=0
$missingRequired=$required[-1]
$run.Stages=@($stages | Where-Object Stage -ne $missingRequired)
$missingResult=Test-CountdownSuiteCompletion -Run $run
Check (-not $missingResult.Valid -and ($missingResult.Failures -join ';') -match [regex]::Escape($missingRequired)) 'missing-required-stage-cannot-complete-closeout'
# 经公开调度器执行真实子进程，验证解析的是构建实际输出，不能只信请求标签。
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('countdown-suite-completion-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
$pwsh=(Get-Command pwsh -CommandType Application | Select-Object -First 1).Source
try {
    $makeSpecs={
        param([string]$ActualMode)
        foreach ($name in $required) {
            $receipt=@{SchemaVersion=1;Mode=$ActualMode;Clean=$true;ReadyToRun=$true} | ConvertTo-Json -Compress
            $code=if ($name -eq 'Build') { "Write-Output 'COUNTDOWN_BUILD_RECEIPT=$receipt'; exit 0" } else { 'exit 0' }
            $spec=@{Stage=$name;FilePath=$pwsh;ArgumentList=@('-NoLogo','-NoProfile','-NonInteractive','-Command',$code);Isolated=$false}
            if ($name -eq 'Build') { $spec.BuildMode='CleanR2R' }
            $spec
        }
    }
    # 同一次调度中，Tooling 前后都不能有其他阶段占用测试根；其余阶段仍能并行。
    $mixedSpecs = foreach ($name in @("ValidationHarness", "Core", "Tooling", "SourceValidation")) {
        @{ Stage = $name; FilePath = $pwsh; ArgumentList = @("-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "exit 0"); Isolated = $false }
    }
    $mixed = Invoke-SuiteRun -StageSpecs $mixedSpecs -RepositoryRoot $fixture -LogDirectory (Join-Path $fixture "mixed") -MaxParallel 3 6>$null
    Check ($mixed.Status -eq "Completed" -and @($mixed.Stages | Where-Object Status -ne "Completed").Count -eq 0) "mixed-stages-complete"
    $harness, $core, $tooling, $source = $mixed.Stages
    Check ($harness.StartedAtUtc -lt $core.FinishedAtUtc -and $core.StartedAtUtc -lt $harness.FinishedAtUtc) "ordinary-stages-can-overlap"
    Check ($tooling.StartedAtUtc -ge $harness.FinishedAtUtc -and $tooling.StartedAtUtc -ge $core.FinishedAtUtc -and
        $source.StartedAtUtc -ge $tooling.FinishedAtUtc) "tooling-owns-test-roots-exclusively"

    # 重型 WPF 阶段 SourceValidation 与 CSharp 互相串行以避免高 GPU 负载下 DWM 帧饥饿，但二者均可与 Core 并发。
    $wpfOverlapSpecs = foreach ($name in @("SourceValidation", "Core", "CSharp")) {
        @{ Stage = $name; FilePath = $pwsh; ArgumentList = @("-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Milliseconds 350; exit 0"); Isolated = $false }
    }
    $wpfOverlap = Invoke-SuiteRun -StageSpecs $wpfOverlapSpecs -RepositoryRoot $fixture -LogDirectory (Join-Path $fixture "wpf-overlap") -MaxParallel 3 6>$null
    Check ($wpfOverlap.Status -eq "Completed" -and @($wpfOverlap.Stages | Where-Object Status -ne "Completed").Count -eq 0) "wpf-mutual-exclusion-stages-complete"
    $wpfSource, $wpfCore, $wpfCSharp = $wpfOverlap.Stages
    Check ($wpfSource.StartedAtUtc -lt $wpfCore.FinishedAtUtc -and $wpfCore.StartedAtUtc -lt $wpfSource.FinishedAtUtc) "source-validation-overlaps-core"
    Check ($wpfCSharp.StartedAtUtc -ge $wpfSource.FinishedAtUtc) "csharp-waits-for-source-validation-wpf-exclusivity"

    $good=Invoke-SuiteRun -StageSpecs @(& $makeSpecs 'CleanR2R') -RepositoryRoot $fixture -LogDirectory (Join-Path $fixture 'good') -MaxParallel 1 -Closeout 6>$null
    if ($good.Status -cne 'Completed') { Write-Host ($good | Select-Object Status,Failure,@{Name='Stages';Expression={@($_.Stages | Select-Object Stage,Failure,Status)}} | ConvertTo-Json -Depth 5 -Compress) }
    Check ($good.Status -ceq 'Completed' -and $good.Closeout.Valid -and $good.Stages[0].BuildReceipt.Mode -ceq 'CleanR2R') 'real-clean-receipt-is-persisted-and-completes-closeout'
    $wrong=Invoke-SuiteRun -StageSpecs @(& $makeSpecs 'Incremental') -RepositoryRoot $fixture -LogDirectory (Join-Path $fixture 'wrong') -MaxParallel 1 -Closeout 6>$null
    Check ($wrong.ExitCode -ne 0 -and -not $wrong.Closeout.Valid) 'actual-incremental-receipt-cannot-be-labeled-clean'
    # 前置预检使用真实入口；缺口在导入窗口隔离工具前即失败，不启动任何阶段。
    $tools=Join-Path $fixture 'tools';[void][IO.Directory]::CreateDirectory($tools)
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Invoke-CountdownSuiteLowImpact.ps1') -Destination $tools
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Countdown.SuiteStages.psm1') -Destination $tools
    @'
param([string]$RepositoryRoot,[switch]$RequireClean,[switch]$Json)
[pscustomobject]@{Valid=$false;Failures=@('unregistered-clean-root');RequireClean=[bool]$RequireClean}|ConvertTo-Json
exit 1
'@ | Set-Content -LiteralPath (Join-Path $tools 'Test-CountdownBuildPreflight.ps1') -Encoding utf8
    $prior=$PSNativeCommandUseErrorActionPreference
    $PSNativeCommandUseErrorActionPreference=$false
    $rejection=@(& $pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $tools 'Invoke-CountdownSuiteLowImpact.ps1') -Stage ($required -join ',') -Closeout 2>&1)
    $rejectionCode=$LASTEXITCODE
    $PSNativeCommandUseErrorActionPreference=$prior
    Check ($rejectionCode -ne 0 -and ($rejection -join ' ') -match 'Closeout preflight failed.*unregistered-clean-root' -and -not (Test-Path -LiteralPath (Join-Path $fixture 'logs'))) 'unregistered-clean-root-rejected-before-long-stages'

    # 验证入口前置门禁：过期 app/published-payload.json 提交号与工作树 UTF-8 BOM 漂移在启动长阶段前即被拦截。
    $gitFixture=Join-Path $fixture 'git-preflight'
    [void][IO.Directory]::CreateDirectory((Join-Path $gitFixture 'tools'))
    [void][IO.Directory]::CreateDirectory((Join-Path $gitFixture 'app'))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Invoke-CountdownSuiteLowImpact.ps1') -Destination (Join-Path $gitFixture 'tools')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Countdown.SuiteStages.psm1') -Destination (Join-Path $gitFixture 'tools')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Test-CountdownUtf8BomDrift.ps1') -Destination (Join-Path $gitFixture 'tools')
    & git -C $gitFixture init --quiet | Out-Null
    & git -C $gitFixture config user.name 'Test' | Out-Null
    & git -C $gitFixture config user.email 'test@example.invalid' | Out-Null
    $utf8NoBom=[Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText((Join-Path $gitFixture 'script.ps1'), "Write-Output 'ok'`n", $utf8NoBom)
    & git -C $gitFixture add script.ps1 | Out-Null
    & git -C $gitFixture commit --quiet -m 'c1' | Out-Null
    $firstHead=(@(& git -C $gitFixture rev-parse --verify HEAD) -join '').Trim()
    [IO.File]::WriteAllText((Join-Path $gitFixture 'app\published-payload.json'), (@{schemaVersion=1;commit="$firstHead-dirty"} | ConvertTo-Json -Compress), $utf8NoBom)
    Check (Test-CountdownSuiteEntryPreflight -RepositoryRoot $gitFixture -Stage @('Core')).Valid 'entry-preflight-accepts-matching-clean-and-dirty-payload-commit'
    [IO.File]::WriteAllText((Join-Path $gitFixture 'doc.md'), "next`n", $utf8NoBom)
    & git -C $gitFixture add doc.md | Out-Null
    & git -C $gitFixture commit --quiet -m 'c2' | Out-Null
    $staleCheck=Test-CountdownSuiteEntryPreflight -RepositoryRoot $gitFixture -Stage @('Core')
    Check (-not $staleCheck.Valid -and ($staleCheck.Failures -join ';') -match 'published-payload\.json') 'entry-preflight-rejects-stale-payload-commit-without-build-stage'
    Check (Test-CountdownSuiteEntryPreflight -RepositoryRoot $gitFixture -Stage @('IncrementalBuild','Core')).Valid 'entry-preflight-skips-stale-payload-when-build-stage-included'
    $prior=$PSNativeCommandUseErrorActionPreference
    $PSNativeCommandUseErrorActionPreference=$false
    $staleCli=@(& $pwsh -NoLogo -NoProfile -NonInteractive -File (Join-Path $gitFixture 'tools\Invoke-CountdownSuiteLowImpact.ps1') -Stage Core 2>&1)
    $staleCliCode=$LASTEXITCODE
    $PSNativeCommandUseErrorActionPreference=$prior
    Check ($staleCliCode -ne 0 -and ($staleCli -join ' ') -match 'Suite preflight failed.*published-payload\.json' -and -not (Test-Path -LiteralPath (Join-Path $gitFixture 'logs'))) 'stale-payload-cli-rejected-before-long-stages'
    $secondHead=(@(& git -C $gitFixture rev-parse --verify HEAD) -join '').Trim()
    [IO.File]::WriteAllText((Join-Path $gitFixture 'app\published-payload.json'), (@{schemaVersion=1;commit=$secondHead} | ConvertTo-Json -Compress), $utf8NoBom)
    [IO.File]::WriteAllBytes((Join-Path $gitFixture 'script.ps1'), ([byte[]]@(0xEF,0xBB,0xBF) + $utf8NoBom.GetBytes("Write-Output 'bom'`n")))
    $bomCheck=Test-CountdownSuiteEntryPreflight -RepositoryRoot $gitFixture -Stage @('Tooling')
    Check (-not $bomCheck.Valid -and ($bomCheck.Failures -join ';') -match 'UTF-8 BOM') 'entry-preflight-rejects-worktree-utf8-bom-before-long-stages'
    [IO.File]::WriteAllText((Join-Path $gitFixture 'script.ps1'), "Write-Output 'ok'`n", $utf8NoBom)
    $wvFixtureDir=Join-Path $gitFixture 'src\MinminCountdown.WindowVerification'
    [void][IO.Directory]::CreateDirectory($wvFixtureDir)
    $overflowLookups=(1..205 | ForEach-Object { 'ctrl.Template.FindName("Part' + $_ + '", ctrl);' }) -join "`n"
    [IO.File]::WriteAllText((Join-Path $wvFixtureDir 'ValidationExercises.Fixture.cs'), $overflowLookups, $utf8NoBom)
    $lookupOverflowCheck=Test-CountdownSuiteEntryPreflight -RepositoryRoot $gitFixture -Stage @('GeometryPreflight')
    Check (-not $lookupOverflowCheck.Valid -and ($lookupOverflowCheck.Failures -join ';') -match 'ValidationExercises 按名取控件 205 处，超过上限 204') 'entry-preflight-rejects-validation-exercises-lookup-overflow-before-long-stages'
} finally {
    $absolute=[IO.Path]::GetFullPath($fixture)
    if (-not $absolute.StartsWith((Join-Path ([IO.Path]::GetTempPath()) 'countdown-suite-completion-'),[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected suite fixture cleanup path.' }
    foreach ($item in @(Get-ChildItem -LiteralPath $absolute -Recurse -Force -ErrorAction SilentlyContinue)) {
        $item.Attributes = [IO.FileAttributes]::Normal
    }
    [IO.Directory]::Delete($absolute,$true)
}
[pscustomobject]@{Valid=$true;Checks=@($checks)} | ConvertTo-Json -Compress
exit 0
