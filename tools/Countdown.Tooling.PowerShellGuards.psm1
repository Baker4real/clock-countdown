#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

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

function Remove-YamlCommentLines {
    param([AllowEmptyString()] [string] $WorkflowText)
    if ([string]::IsNullOrEmpty($WorkflowText)) { return '' }
    $lines = $WorkflowText.Replace("`r`n", "`n") -split "`n"
    $kept = [System.Collections.Generic.List[string]]::new($lines.Count)
    foreach ($line in $lines) {
        if ($line -match '^\s*#') { continue }
        $inSingle = $false
        $inDouble = $false
        $cutIndex = -1
        for ($i = 0; $i -lt $line.Length; $i++) {
            $ch = $line[$i]
            if ($ch -eq "'" -and -not $inDouble) {
                $inSingle = -not $inSingle
            }
            elseif ($ch -eq '"' -and -not $inSingle) {
                if ($i -eq 0 -or $line[$i - 1] -ne '\') {
                    $inDouble = -not $inDouble
                }
            }
            elseif ($ch -eq '#' -and -not $inSingle -and -not $inDouble) {
                if ($i -eq 0 -or [char]::IsWhiteSpace($line[$i - 1])) {
                    $cutIndex = $i
                    break
                }
            }
        }
        if ($cutIndex -ge 0) {
            $kept.Add($line.Substring(0, $cutIndex))
        }
        else {
            $kept.Add($line)
        }
    }
    return ($kept -join "`n")
}

function Get-CiWorkflowScripts {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    $effectiveText = Remove-YamlCommentLines -WorkflowText $WorkflowText
    foreach ($match in [regex]::Matches($effectiveText, '(?:-File\s+|&\s+)(?<path>[\w.\\/-]+\.ps1)\b')) {
        ($match.Groups['path'].Value -split '[\\/]')[-1]
    }
}

# 双向 CI 对等检查的反向覆盖（本机无窗口回归 -> CI）：
# 要求 CI 工作流覆盖无窗口 MinminCountdown.Verification.exe verify、全量无窗口 Core 分段与只读 InstallValidate。
function Get-CiHeadlessCoverageGaps {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    $effectiveText = Remove-YamlCommentLines -WorkflowText $WorkflowText
    $gaps = [System.Collections.Generic.List[string]]::new()
    if (-not [regex]::IsMatch($effectiveText, '(?m)(?:^|\s|&\s+)["'']?(?:\.[\\/])?verification[\\/]MinminCountdown\.Verification\.exe["'']?\s+verify\b')) {
        $gaps.Add('ci.yml 缺少无窗口核心验证（./verification/MinminCountdown.Verification.exe verify）')
    }
    $runsCoreStage = [regex]::IsMatch($effectiveText, '(?m)Invoke-CountdownSuiteLowImpact\.ps1[^\r\n]*-Stage\s+[^\r\n]*\bCore\b')
    $runsFullCoreScript = $false
    foreach ($match in [regex]::Matches($effectiveText, '(?m)(?:-File\s+|&\s+)(?:\.[\\/])?Countdown\.Core\.Tests\.ps1(?<rest>[^\r\n]*)')) {
        $rest = $match.Groups['rest'].Value
        if ($rest -notmatch '-(?:ReleaseContractOnly|ValidationOnly|Segment)\b') {
            $runsFullCoreScript = $true
            break
        }
    }
    if (-not $runsCoreStage -and -not $runsFullCoreScript) {
        $gaps.Add('ci.yml 未运行全量无窗口 Core 测试分段（需运行 Countdown.Core.Tests.ps1 不带窄化开关，或 -Stage Core）')
    }
    $runsInstallValidate = [regex]::IsMatch($effectiveText, '(?m)Invoke-CountdownSuiteLowImpact\.ps1[^\r\n]*-Stage\s+[^\r\n]*\bInstallValidate\b') -or
        [regex]::IsMatch($effectiveText, '(?m)(?:-File\s+|&\s+)(?:\.[\\/])?tools[\\/]Invoke-CountdownInstallValidation\.ps1\b')
    if (-not $runsInstallValidate) {
        $gaps.Add('ci.yml 缺少只读安装验证（-Stage InstallValidate 或 tools/Invoke-CountdownInstallValidation.ps1）')
    }
    @($gaps)
}

function Invoke-ToolingCiLocalParityCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $toolsDir = Join-Path $RepositoryRoot 'tools'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'file-uncovered'; Gaps = 1; Text = '& pwsh.exe -NoLogo -File .\tools\Missing.ps1 -Json' },
            @{ Name = 'file-covered'; Gaps = 0; Text = '& pwsh.exe -NoLogo -File ./Covered.ps1 -Only' },
            @{ Name = 'call-uncovered'; Gaps = 1; Text = '$range = & .\tools\Missing.ps1 -Json' },
            @{ Name = 'native-exe'; Gaps = 0; Text = '& pwsh.exe -NoLogo -NoProfile' },
            @{ Name = 'commented-script-ignored'; Gaps = 0; Text = '# & pwsh.exe -NoLogo -File .\tools\Missing.ps1 -Json' }
        )) {
        $caseGaps = @(Get-CiWorkflowScripts -WorkflowText $case.Text | Where-Object { $_ -ne 'Covered.ps1' }).Count
        if ($caseGaps -ne $case.Gaps) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Gaps) gap(s), got $caseGaps") }
    }
    foreach ($case in @(
            @{
                Name = 'ci-full-headless-covered'
                Gaps = 0
                Text = "& ./verification/MinminCountdown.Verification.exe verify`n& pwsh.exe -File ./Countdown.Core.Tests.ps1`n& pwsh.exe -File ./tools/Invoke-CountdownSuiteLowImpact.ps1 -Stage InstallValidate"
            },
            @{
                Name = 'ci-missing-verification-exe'
                Gaps = 1
                Text = "& pwsh.exe -File ./Countdown.Core.Tests.ps1`n& pwsh.exe -File ./tools/Invoke-CountdownSuiteLowImpact.ps1 -Stage InstallValidate"
            },
            @{
                Name = 'ci-narrow-release-contract-only'
                Gaps = 1
                Text = "& ./verification/MinminCountdown.Verification.exe verify`n& pwsh.exe -File ./Countdown.Core.Tests.ps1 -ReleaseContractOnly`n& pwsh.exe -File ./tools/Invoke-CountdownSuiteLowImpact.ps1 -Stage InstallValidate"
            },
            @{
                Name = 'ci-missing-install-validate'
                Gaps = 1
                Text = "& ./verification/MinminCountdown.Verification.exe verify`n& pwsh.exe -File ./Countdown.Core.Tests.ps1"
            },
            @{
                Name = 'ci-core-via-launcher-stage'
                Gaps = 0
                Text = "& ./verification/MinminCountdown.Verification.exe verify`n& pwsh.exe -File ./tools/Invoke-CountdownSuiteLowImpact.ps1 -Stage Core,InstallValidate"
            },
            @{
                Name = 'ci-commented-out-verification-exe'
                Gaps = 1
                Text = "# & ./verification/MinminCountdown.Verification.exe verify`n& pwsh.exe -File ./Countdown.Core.Tests.ps1`n& pwsh.exe -File ./tools/Invoke-CountdownSuiteLowImpact.ps1 -Stage InstallValidate"
            },
            @{
                Name = 'ci-commented-out-core-and-install'
                Gaps = 2
                Text = "& ./verification/MinminCountdown.Verification.exe verify`n  # & pwsh.exe -File ./Countdown.Core.Tests.ps1`nrun: echo ok # -Stage InstallValidate"
            }
        )) {
        $caseGaps = @(Get-CiHeadlessCoverageGaps -WorkflowText $case.Text).Count
        if ($caseGaps -ne $case.Gaps) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Gaps) gap(s), got $caseGaps") }
    }

    $locallyRunScripts = @(
        'Invoke-CountdownSuiteLowImpact.ps1'
        Get-JoinPathScriptLeaves -Path (Join-Path $toolsDir 'Invoke-CountdownSuiteLowImpact.ps1')
        Get-JoinPathScriptLeaves -Path (Join-Path $toolsDir 'Test-CountdownTooling.ps1')
    ) | Sort-Object -Unique
    $workflowText = [System.IO.File]::ReadAllText((Join-Path $RepositoryRoot '.github/workflows/ci.yml'))
    $ciScripts = @(Get-CiWorkflowScripts -WorkflowText $workflowText | Sort-Object -Unique)
    $ciToLocalGaps = @($ciScripts | Where-Object { $_ -notin $locallyRunScripts } | ForEach-Object {
            "CI 跑 $_，本机没有启动器阶段跑它：加进启动器阶段，或在本脚本里随 Tooling 跑"
        })
    $localToCiGaps = @(Get-CiHeadlessCoverageGaps -WorkflowText $workflowText)
    $problems = @($selfTestFailures) + $ciToLocalGaps + $localToCiGaps
    $detail = if ($problems.Count -eq 0) {
        "双向对等通过：CI 的 $($ciScripts.Count) 个脚本均有本机覆盖，且 CI 覆盖无窗口 Verification.exe、全量 Core 与只读 InstallValidate；自检 12 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

function Invoke-ToolingCiIdleChildArtifactCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $rawText = [IO.File]::ReadAllText((Join-Path $RepositoryRoot '.github/workflows/ci.yml'))
    $effectiveText = Remove-YamlCommentLines -WorkflowText $rawText
    $included = $effectiveText.Contains('logs/idle-processor-selftest-child.json', [StringComparison]::Ordinal)
    $commentRejected = -not (Remove-YamlCommentLines -WorkflowText "# logs/idle-processor-selftest-child.json`n").Contains('logs/idle-processor-selftest-child.json', [StringComparison]::Ordinal)
    $passed = $included -and $commentRejected
    $detail = if ($passed) { 'suite-evidence 必须包含未注释的 logs/idle-processor-selftest-child.json（注释过滤自检通过）' } else { "included=$included; commentRejected=$commentRejected" }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

function Test-CiDisplayBeforeWindowStages {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    $effectiveText = Remove-YamlCommentLines -WorkflowText $WorkflowText
    $displayPattern = 'Set-DisplayResolution\b[^\r\n]*-Width\s+1920\b[^\r\n]*-Height\s+1080\b'
    $requiredStages = @('GeometryPreflight', 'ValidationHarness', 'ExternalClose')

    # 若工作流声明了 jobs:，按顶层 job 块分别校验每个含窗口阶段的 job 内自身是否有前置 Set-DisplayResolution 1920x1080；
    # 否则保留单段文本校验以兼容简化夹具。
    $jobsHeader = [regex]::Match($effectiveText, '(?m)^jobs:\s*$')
    $scopes = [System.Collections.Generic.List[object]]::new()
    if ($jobsHeader.Success) {
        $jobsBody = $effectiveText.Substring($jobsHeader.Index + $jobsHeader.Length)
        $jobMatches = @([regex]::Matches($jobsBody, '(?m)^  ([A-Za-z0-9_-]+):\s*$'))
        for ($i = 0; $i -lt $jobMatches.Count; $i++) {
            $start = $jobMatches[$i].Index
            $end = if ($i + 1 -lt $jobMatches.Count) { $jobMatches[$i + 1].Index } else { $jobsBody.Length }
            $scopes.Add([pscustomobject]@{
                    Name = $jobMatches[$i].Groups[1].Value
                    Text = $jobsBody.Substring($start, $end - $start)
                })
        }
    }
    if ($scopes.Count -eq 0) {
        $scopes.Add([pscustomobject]@{ Name = 'workflow'; Text = $effectiveText })
    }

    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($stageName in $requiredStages) {
        $matchedScopes = @($scopes | Where-Object { [regex]::IsMatch($_.Text, "-Stage\s+[^\r\n]*\b$stageName\b") })
        if ($matchedScopes.Count -eq 0) {
            $problems.Add("ci.yml 缺少 $stageName 阶段")
            continue
        }
        foreach ($scope in $matchedScopes) {
            $displayMatch = [regex]::Match($scope.Text, $displayPattern)
            $stageMatch = [regex]::Match($scope.Text, "-Stage\s+[^\r\n]*\b$stageName\b")
            if (-not $displayMatch.Success) {
                $problems.Add("ci.yml 的 job '$($scope.Name)' 运行 $stageName 但缺少 Set-DisplayResolution -Width 1920 -Height 1080 步骤")
            }
            elseif ($displayMatch.Index -gt $stageMatch.Index) {
                $problems.Add("job '$($scope.Name)' 中 Set-DisplayResolution 1920x1080 必须排在 $stageName 之前")
            }
        }
    }
    return @($problems)
}

function Invoke-ToolingCiDisplayBeforeGeometryCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $multiJobValid = "jobs:`n  geom:`n    steps:`n      - run: Set-DisplayResolution -Width 1920 -Height 1080`n      - run: -Stage GeometryPreflight`n      - run: -Stage ExternalClose`n  harness:`n    steps:`n      - run: Set-DisplayResolution -Width 1920 -Height 1080`n      - run: -Stage ValidationHarness"
    $multiJobMissingInSecond = "jobs:`n  geom:`n    steps:`n      - run: Set-DisplayResolution -Width 1920 -Height 1080`n      - run: -Stage GeometryPreflight`n      - run: -Stage ExternalClose`n  harness:`n    steps:`n      - run: -Stage ValidationHarness"
    $selfTestOk = (
        @(Test-CiDisplayBeforeWindowStages -WorkflowText "Set-DisplayResolution -Width 1920 -Height 1080`n-Stage GeometryPreflight`n-Stage ValidationHarness,Tooling`n-Stage ExternalClose").Count -eq 0 -and
        @(Test-CiDisplayBeforeWindowStages -WorkflowText "-Stage GeometryPreflight`n-Stage ValidationHarness,Tooling`nSet-DisplayResolution -Width 1920 -Height 1080`n-Stage ExternalClose").Count -eq 2 -and
        @(Test-CiDisplayBeforeWindowStages -WorkflowText "# Set-DisplayResolution -Width 1920 -Height 1080`n-Stage GeometryPreflight`n-Stage ValidationHarness,Tooling`n-Stage ExternalClose").Count -eq 3 -and
        @(Test-CiDisplayBeforeWindowStages -WorkflowText $multiJobValid).Count -eq 0 -and
        @(Test-CiDisplayBeforeWindowStages -WorkflowText $multiJobMissingInSecond).Count -eq 1
    )
    $problems = @(Test-CiDisplayBeforeWindowStages -WorkflowText ([System.IO.File]::ReadAllText((Join-Path $RepositoryRoot '.github/workflows/ci.yml'))))
    $detail = if (-not $selfTestOk) {
        '自测失配：未能按 job 区分 Set-DisplayResolution 前置与后置/缺失'
    } elseif ($problems.Count -eq 0) {
        'ci.yml 中每个含 GeometryPreflight / ValidationHarness / ExternalClose 的 job 均在阶段前调用 Set-DisplayResolution 1920x1080（含单/多 job 正反例自测 5 例）'
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($selfTestOk -and $problems.Count -eq 0); Detail = $detail }
}

function Get-PowerShellStatementKeywordCommandIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [Parameter(Mandatory)] [string] $ContextLabel
    )
    $statementKeywords = @('try', 'catch', 'finally', 'if', 'elseif', 'else', 'switch', 'for', 'while', 'do', 'trap')
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($cmd in $Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
        $name = $cmd.GetCommandName()
        if (-not [string]::IsNullOrWhiteSpace($name) -and $name.ToLowerInvariant() -in $statementKeywords) {
            $issues.Add("$ContextLabel 第 $($cmd.Extent.StartLineNumber) 行：语句关键字 '$name' 被解析为命令（常见于括号表达式内写 try/if，运行期报 CommandNotFoundException）")
        }
    }
    return @($issues)
}

function Get-CiWorkflowPwshRunBlocks {
    param([Parameter(Mandatory)] [string] $WorkflowText)
    $lines = @($WorkflowText -split "`r?`n")
    $blocks = [System.Collections.Generic.List[object]]::new()
    $currentJob = 'workflow'
    $jobDefaultShell = ''
    $inSteps = $false
    $stepsIndent = -1
    $stepIndent = -1
    $stepName = ''
    $stepShell = ''
    $stepRunCode = $null
    $stepRunLine = 0

    $flushStep = {
        if ($null -ne $stepRunCode) {
            $effectiveShell = if (-not [string]::IsNullOrWhiteSpace($stepShell)) { $stepShell } else { $jobDefaultShell }
            if ($effectiveShell.Trim().ToLowerInvariant() -eq 'pwsh') {
                $blocks.Add([pscustomobject]@{
                        Job = $currentJob
                        Step = if (-not [string]::IsNullOrWhiteSpace($stepName)) { $stepName } else { "line-$stepRunLine" }
                        StartLine = $stepRunLine
                        Code = $stepRunCode
                    })
            }
        }
        $stepName = ''
        $stepShell = ''
        $stepRunCode = $null
        $stepRunLine = 0
    }

    $i = 0
    while ($i -lt $lines.Count) {
        $line = $lines[$i]
        $trimmed = $line.Trim()
        if ($trimmed -eq '' -or $trimmed.StartsWith('#')) { $i++; continue }
        $indent = $line.Length - $line.TrimStart(' ').Length

        if ($indent -eq 2 -and $line -match '^  ([A-Za-z0-9_-]+):\s*$') {
            . $flushStep
            $currentJob = $Matches[1]
            $jobDefaultShell = ''
            $inSteps = $false
            $stepsIndent = -1
            $stepIndent = -1
            $i++
            continue
        }

        if (-not $inSteps -and $line -match '^\s+shell:\s*([A-Za-z0-9_-]+)\s*(?:#.*)?$') {
            $jobDefaultShell = $Matches[1]
            $i++
            continue
        }

        if ($line -match '^(\s*)steps:\s*(?:#.*)?$') {
            . $flushStep
            $inSteps = $true
            $stepsIndent = $Matches[1].Length
            $stepIndent = -1
            $i++
            continue
        }

        if (-not $inSteps) { $i++; continue }

        if ($indent -le $stepsIndent) {
            . $flushStep
            $inSteps = $false
            $i++
            continue
        }

        if ($line -match '^(\s*)-\s+(.*)$') {
            $candidateIndent = $Matches[1].Length
            if ($stepIndent -lt 0 -or $candidateIndent -le $stepIndent) {
                . $flushStep
                $stepIndent = $candidateIndent
                $rest = $Matches[2]
                if ($rest -match '^name:\s*(.+)$') { $stepName = $Matches[1].Trim().Trim("'`"") }
                elseif ($rest -match '^shell:\s*([A-Za-z0-9_-]+)') { $stepShell = $Matches[1] }
                elseif ($rest -match '^run:\s*([|>][-+]?)\s*(?:#.*)?$') {
                    $stepRunLine = $i + 1
                    $runBlockIndent = $candidateIndent + 2
                    $rawLines = [System.Collections.Generic.List[string]]::new()
                    $i++
                    while ($i -lt $lines.Count) {
                        $nextLine = $lines[$i]
                        if ($nextLine.Trim() -eq '') { $rawLines.Add(''); $i++; continue }
                        $nextIndent = $nextLine.Length - $nextLine.TrimStart(' ').Length
                        if ($nextIndent -le $runBlockIndent) { break }
                        $rawLines.Add($nextLine)
                        $i++
                    }
                    $nonEmpty = @($rawLines | Where-Object { $_.Trim() -ne '' })
                    $minIndent = if ($nonEmpty.Count -gt 0) { ($nonEmpty | ForEach-Object { $_.Length - $_.TrimStart(' ').Length } | Measure-Object -Minimum).Minimum } else { 0 }
                    $stepRunCode = (@($rawLines | ForEach-Object { if ($_.Length -ge $minIndent) { $_.Substring($minIndent) } else { '' } }) -join "`n")
                    continue
                }
                elseif ($rest -match '^run:\s*(.+)$') {
                    $stepRunLine = $i + 1
                    $stepRunCode = $Matches[1].Trim()
                }
                $i++
                continue
            }
        }

        if ($stepIndent -ge 0 -and $indent -eq ($stepIndent + 2)) {
            if ($line -match '^\s+name:\s*(.+)$') {
                $stepName = $Matches[1].Trim().Trim("'`"")
            }
            elseif ($line -match '^\s+shell:\s*([A-Za-z0-9_-]+)\s*(?:#.*)?$') {
                $stepShell = $Matches[1]
            }
            elseif ($line -match '^(\s*)run:\s*([|>][-+]?)\s*(?:#.*)?$') {
                $stepRunLine = $i + 1
                $runKeyIndent = $Matches[1].Length
                $rawLines = [System.Collections.Generic.List[string]]::new()
                $i++
                while ($i -lt $lines.Count) {
                    $nextLine = $lines[$i]
                    if ($nextLine.Trim() -eq '') { $rawLines.Add(''); $i++; continue }
                    $nextIndent = $nextLine.Length - $nextLine.TrimStart(' ').Length
                    if ($nextIndent -le $runKeyIndent) { break }
                    $rawLines.Add($nextLine)
                    $i++
                }
                $nonEmpty = @($rawLines | Where-Object { $_.Trim() -ne '' })
                $minIndent = if ($nonEmpty.Count -gt 0) { ($nonEmpty | ForEach-Object { $_.Length - $_.TrimStart(' ').Length } | Measure-Object -Minimum).Minimum } else { 0 }
                $stepRunCode = (@($rawLines | ForEach-Object { if ($_.Length -ge $minIndent) { $_.Substring($minIndent) } else { '' } }) -join "`n")
                continue
            }
            elseif ($line -match '^\s+run:\s*(.+)$') {
                $stepRunLine = $i + 1
                $stepRunCode = $Matches[1].Trim()
            }
        }
        $i++
    }
    . $flushStep
    return @($blocks)
}

function Test-CiWorkflowPwshRunSyntax {
    param(
        [Parameter(Mandatory)] [string] $WorkflowText,
        [string] $WorkflowLabel = 'workflow'
    )
    $problems = [System.Collections.Generic.List[string]]::new()
    $blocks = @(Get-CiWorkflowPwshRunBlocks -WorkflowText $WorkflowText)
    foreach ($block in $blocks) {
        $sanitized = [regex]::Replace($block.Code, '\$\{\{[^}]*\}\}', "'__GHA_EXPR__'")
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseInput($sanitized, [ref] $tokens, [ref] $errors)
        $ctx = "$WorkflowLabel/$($block.Job)/$($block.Step) (line $($block.StartLine))"
        if ($errors.Count -gt 0) {
            $msgs = @($errors | ForEach-Object { $_.Message }) -join '; '
            $problems.Add("${ctx} 语法错误：$msgs")
        }
        foreach ($kwIssue in @(Get-PowerShellStatementKeywordCommandIssues -Ast $ast -ContextLabel $ctx)) {
            $problems.Add($kwIssue)
        }
    }
    return [pscustomobject]@{ BlockCount = $blocks.Count; Problems = [string[]]@($problems) }
}

function Invoke-ToolingCiPwshRunSyntaxCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestCases = @(
        @{
            Name = 'valid-multiline-try'
            ExpectedProblems = 0
            Text = "jobs:`n  build:`n    steps:`n      - name: Check SDK`n        shell: pwsh`n        run: |`n          `$ok = `$false`n          if (`$LASTEXITCODE -eq 0) {`n            try { `$ok = `$true } catch { `$ok = `$false }`n          }"
        },
        @{
            Name = 'bad-paren-try-acff6d9'
            ExpectedProblems = 1
            Text = "jobs:`n  geom:`n    steps:`n      - name: Check SDK`n        shell: pwsh`n        run: |`n          `$ok = (`$LASTEXITCODE -eq 0) -and (try { [bool] ((`$raw | ConvertFrom-Json).Valid) } catch { `$false })"
        },
        @{
            Name = 'bad-paren-if'
            ExpectedProblems = 1
            Text = "jobs:`n  lint:`n    steps:`n      - name: Run lint`n        shell: pwsh`n        run: git status && (if (Get-Command actionlint) { actionlint })"
        },
        @{
            Name = 'bad-syntax-unclosed'
            ExpectedProblems = 1
            Text = "jobs:`n  broken:`n    steps:`n      - name: Broken`n        shell: pwsh`n        run: |`n          if (`$true { 'unclosed'"
        },
        @{
            Name = 'non-pwsh-bash-ignored'
            ExpectedProblems = 0
            Text = "jobs:`n  linux:`n    steps:`n      - name: Bash step`n        shell: bash`n        run: |`n          if [ -f a ]; then echo ok; fi"
        }
    )
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $selfTestCases) {
        $res = Test-CiWorkflowPwshRunSyntax -WorkflowText $case.Text -WorkflowLabel $case.Name
        $caseProblems = @($res.Problems)
        if ($caseProblems.Count -ne $case.ExpectedProblems) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.ExpectedProblems) problem(s), got $($caseProblems.Count) ($($caseProblems -join '; '))")
        }
    }

    $workflowDir = Join-Path $RepositoryRoot '.github\workflows'
    $workflowFiles = @(if (Test-Path -LiteralPath $workflowDir -PathType Container) {
        Get-ChildItem -LiteralPath $workflowDir -File | Where-Object Extension -in @('.yml', '.yaml') | Sort-Object Name
    })
    $totalBlocks = 0
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($wf in $workflowFiles) {
        $wfText = [System.IO.File]::ReadAllText($wf.FullName)
        $res = Test-CiWorkflowPwshRunSyntax -WorkflowText $wfText -WorkflowLabel $wf.Name
        $totalBlocks += $res.BlockCount
        foreach ($p in @($res.Problems)) { $problems.Add($p) }
    }
    if ($totalBlocks -eq 0) {
        $problems.Add('未在 .github/workflows/*.yml 中提取到任何 shell: pwsh 的 run 块')
    }

    $allProblems = @($selfTestFailures) + @($problems)
    $detail = if ($allProblems.Count -eq 0) {
        "扫描 $($workflowFiles.Count) 个工作流中的 $totalBlocks 个 pwsh run 块均通过语法与语句关键字 AST 校验；自检 $($selfTestCases.Count) 例通过"
    } else {
        $allProblems -join ' | '
    }
    [pscustomobject]@{ Passed = ($allProblems.Count -eq 0); Detail = $detail }
}

function Invoke-ToolingChildUtf8ConsoleCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $problems = [System.Collections.Generic.List[string]]::new()
    $toolingScript = Join-Path $RepositoryRoot 'tools\Test-CountdownTooling.ps1'
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($toolingScript, [ref] $tokens, [ref] $errors)
    $startFn = $ast.Find({
            param($n)
            $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Start-ToolingChildProcess'
        }, $true)
    if ($null -eq $startFn) {
        $problems.Add('tools/Test-CountdownTooling.ps1 缺少 Start-ToolingChildProcess 函数')
    }
    else {
        $cnwAssignments = @($startFn.FindAll({
                    param($n)
                    $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $n.Left -is [System.Management.Automation.Language.MemberExpressionAst] -and
                    $n.Left.Member.Extent.Text -eq 'CreateNoWindow'
                }, $true))
        $hasTrue = @($cnwAssignments | Where-Object { $_.Right.Extent.Text.Trim() -ieq '$true' }).Count -gt 0
        $hasFalse = @($cnwAssignments | Where-Object { $_.Right.Extent.Text.Trim() -ieq '$false' }).Count -gt 0
        if ($hasTrue -or -not $hasFalse) {
            $problems.Add('Start-ToolingChildProcess 必须设置 CreateNoWindow = $false 以继承父进程 UTF-8 (CP65001) 控制台，避免 en-US CI 退化为 CP437')
        }
    }

    # 模拟 Countdown.SuiteRun.psm1（CreateNoWindow = $true）拉起 Tooling -> 子 pwsh (CreateNoWindow = $false) -> 孙 & pwsh，
    # 核验三代全部保持 CP65001 且中文无损往返；在非 UTF-8 OEM 系统上另跑 CreateNoWindow = $true 反例证明能检出回归。
    $pwshExe = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $hostOemCp = [System.Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage
    $outerScript = @'
$u = [System.Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = $u
[Console]::OutputEncoding = $u
$OutputEncoding = $u
$pwsh = (Get-Command pwsh -CommandType Application | Select-Object -First 1).Source
function Invoke-Probe([bool]$CreateNoWindow, [string]$CommandText) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new($pwsh)
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $CreateNoWindow
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $u
    $psi.StandardErrorEncoding = $u
    foreach ($a in @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $CommandText)) { [void]$psi.ArgumentList.Add($a) }
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd().Trim()
    $p.WaitForExit()
    $p.Dispose()
    return $out
}
$childCmd = '$g = & pwsh -NoLogo -NoProfile -NonInteractive -Command ''Write-Output ([Console]::OutputEncoding.CodePage.ToString() + ":PNG 逐字节一致 1|无效 Stage：Ui")''; Write-Output ("$([Console]::OutputEncoding.CodePage)|$g")'
$goodOut = Invoke-Probe -CreateNoWindow $false -CommandText $childCmd
$negCp = Invoke-Probe -CreateNoWindow $true -CommandText 'Write-Output ([Console]::OutputEncoding.CodePage)'
[pscustomobject]@{
    OuterCp = [Console]::OutputEncoding.CodePage
    GoodOut = $goodOut
    NegCp = $negCp
} | ConvertTo-Json -Compress
'@
    $outerPsi = [System.Diagnostics.ProcessStartInfo]::new($pwshExe)
    $outerPsi.UseShellExecute = $false
    $outerPsi.CreateNoWindow = $true
    $outerPsi.RedirectStandardOutput = $true
    $outerPsi.RedirectStandardError = $true
    $outerPsi.StandardOutputEncoding = $utf8NoBom
    $outerPsi.StandardErrorEncoding = $utf8NoBom
    foreach ($a in @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $outerScript)) { [void]$outerPsi.ArgumentList.Add($a) }
    $outerProc = [System.Diagnostics.Process]::Start($outerPsi)
    $outerStdout = $outerProc.StandardOutput.ReadToEnd().Trim()
    $outerStderr = $outerProc.StandardError.ReadToEnd().Trim()
    $outerProc.WaitForExit()
    $outerExit = $outerProc.ExitCode
    $outerProc.Dispose()

    $probeSummary = ''
    if ($outerExit -ne 0 -or [string]::IsNullOrWhiteSpace($outerStdout)) {
        $problems.Add("UTF-8 控制台探针进程失败（exit=$outerExit）：$outerStderr")
    }
    else {
        try {
            $probe = $outerStdout | ConvertFrom-Json -ErrorAction Stop
            $expectedGood = '65001|65001:PNG 逐字节一致 1|无效 Stage：Ui'
            if ([int]$probe.OuterCp -ne 65001) { $problems.Add("外层编码页应为 65001，实测 $($probe.OuterCp)") }
            if ([string]$probe.GoodOut -cne $expectedGood) { $problems.Add("子/孙 pwsh 继承 UTF-8 失配：期望 '$expectedGood'，实测 '$($probe.GoodOut)'") }
            if ($hostOemCp -ne 65001 -and [string]$probe.NegCp -eq '65001') {
                $problems.Add("反例未触发退化（OEM=$hostOemCp 时 CreateNoWindow=`$true 仍返回 65001）")
            }
            $probeSummary = "Outer=$($probe.OuterCp), Inherited=$($probe.GoodOut), CreateNoWindowTrueNegCtrl=$($probe.NegCp) (OEM=$hostOemCp)"
        }
        catch {
            $problems.Add("UTF-8 控制台探针 JSON 解析失败：$($_.Exception.Message)；stdout=$outerStdout")
        }
    }

    $detail = if ($problems.Count -eq 0) {
        "Start-ToolingChildProcess 静态与跨语言运行态探针通过：$probeSummary"
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

function Invoke-ToolingPowerShellParseCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $parseErrors = [System.Collections.Generic.List[string]]::new()
    $scriptPaths = @(@(
        Get-ChildItem -LiteralPath $RepositoryRoot -File | Where-Object Extension -in @('.ps1', '.psm1')
        Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File | Where-Object Extension -in @('.ps1', '.psm1')
    ) | Sort-Object FullName -Unique)
    foreach ($scriptPath in $scriptPaths) {
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath.FullName, [ref] $tokens, [ref] $errors)
        if ($errors.Count -gt 0) {
            $messages = @($errors | ForEach-Object { $_.Message }) -join '; '
            $parseErrors.Add("$($scriptPath.FullName): $messages")
        }
        foreach ($kwIssue in @(Get-PowerShellStatementKeywordCommandIssues -Ast $ast -ContextLabel $scriptPath.Name)) {
            $parseErrors.Add($kwIssue)
        }
    }
    $detail = if ($parseErrors.Count -eq 0) { "$($scriptPaths.Count) scripts/modules（语法 + 语句关键字误用 AST 校验）" } else { $parseErrors -join ' | ' }
    [pscustomobject]@{ Passed = ($parseErrors.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingProcessCaptureEncodingCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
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
        if ($caseGaps -ne $case.Gaps) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Gaps) gap(s), got $caseGaps") }
    }
    $gaps = [System.Collections.Generic.List[string]]::new()
    $paths = @(@(
        Get-ChildItem -LiteralPath $RepositoryRoot -File | Where-Object { $_.Name -like '*.Tests.ps1' -or $_.Name -like '*.Tests.*.ps1' }
        Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File | Where-Object Extension -in @('.ps1', '.psm1')
    ) | Sort-Object FullName -Unique)
    foreach ($capturePath in $paths) {
        $tokens = $null
        $errors = $null
        $captureAst = [System.Management.Automation.Language.Parser]::ParseFile($capturePath.FullName, [ref] $tokens, [ref] $errors)
        foreach ($gap in @(Get-ProcessCaptureEncodingGaps -Ast $captureAst)) {
            $gaps.Add("$([System.IO.Path]::GetRelativePath($RepositoryRoot, $capturePath.FullName))：$gap")
        }
    }
    $problems = @($selfTestFailures) + @($gaps)
    $detail = if ($problems.Count -eq 0) { "$($paths.Count) 个测试与 tools 脚本；自检 4 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingNoOrphanTestScriptsCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $toolsDir = Join-Path $RepositoryRoot 'tools'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'unregistered-orphan'; Issues = 1; Actual = @('Test-Covered.ps1', 'Test-SyntheticOrphan.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @() },
            @{ Name = 'all-covered'; Issues = 0; Actual = @('Test-Covered.ps1', 'Test-ManualProbe.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-ManualProbe.ps1') },
            @{ Name = 'stale-allowlist-missing'; Issues = 1; Actual = @('Test-Covered.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-Gone.ps1') },
            @{ Name = 'stale-allowlist-covered'; Issues = 1; Actual = @('Test-Covered.ps1'); Reachable = @('Test-Covered.ps1'); Allow = @('Test-Covered.ps1') }
        )) {
        $caseCount = @(Get-OrphanToolTestScriptIssues -ActualTestScripts $case.Actual -ReachableScripts $case.Reachable -ManualProbeAllowlist $case.Allow).Count
        if ($caseCount -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseCount") }
    }
    $allowlist = @()
    $actual = @(Get-ChildItem -LiteralPath $toolsDir -Filter 'Test-*.ps1' -File | Sort-Object Name | ForEach-Object { $_.Name })
    $reachable = @(Get-ReachableToolTestScripts -ToolsDirectory $toolsDir)
    $issues = @(Get-OrphanToolTestScriptIssues -ActualTestScripts $actual -ReachableScripts $reachable -ManualProbeAllowlist $allowlist)
    $problems = @($selfTestFailures) + @($issues)
    $detail = if ($problems.Count -eq 0) {
        "tools/Test-*.ps1 共 $($actual.Count) 个脚本全部纳入正式入口或受管白名单（白名单 $($allowlist.Count) 项）；自检 4 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingGlossaryFormatCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'valid'; Issues = 0; Text = "---`ntype: reference`n---`n# 领域词汇`n`n## 管理窗口`n`n**管理窗口**: 完整窗口。`n_Avoid_: 主界面, 主窗口`n" },
            @{ Name = 'missing-declaration'; Issues = 2; Text = "# 领域词汇`n`n## 倒计时`n`n纯正文没有粗体词条头。`n" },
            @{ Name = 'fullwidth-colon'; Issues = 3; Text = "# 领域词汇`n`n## 倒计时`n`n**倒计时**：误用中文冒号。`n" },
            @{ Name = 'blank-before-avoid'; Issues = 1; Text = "# 领域词汇`n`n## 管理窗口`n`n**管理窗口**: 完整窗口。`n`n_Avoid_: 主窗口`n" },
            @{ Name = 'empty'; Issues = 1; Text = "# 领域词汇`n" }
        )) {
        $caseCount = @((Get-GlossaryFormatIssues -Text $case.Text).Issues).Count
        if ($caseCount -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseCount") }
    }
    $scan = Get-GlossaryFormatIssues -Text ([System.IO.File]::ReadAllText((Join-Path $RepositoryRoot 'CONTEXT.md')))
    $problems = @($selfTestFailures) + @($scan.Issues)
    $detail = if ($problems.Count -eq 0) { "CONTEXT.md $($scan.EntryCount) 个词条全部通过 glossary 格式校验；自检 5 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingForcedMoveItemCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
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
        if ($caseCount -ne $case.Count) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Count), got $caseCount") }
    }
    $ceilings = @{}
    $failures = [System.Collections.Generic.List[string]]::new()
    $paths = @(@(
        Get-ChildItem -LiteralPath $RepositoryRoot -File
        Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
    ) | Where-Object {
        $_.Extension -in @('.ps1', '.psm1') -and $_.Name -notlike '*.Tests.ps1' -and $_.Name -notlike '*.Tests.*.ps1' -and
        -not ($_.Directory.Name -eq 'tools' -and $_.Name -like 'Test-*.ps1')
    })
    $counts = foreach ($forcedMovePath in $paths) {
        $relativePath = [System.IO.Path]::GetRelativePath($RepositoryRoot, $forcedMovePath.FullName).Replace('\', '/')
        $tokens = $null
        $errors = $null
        $count = Get-ForcedMoveItemCount -Ast ([System.Management.Automation.Language.Parser]::ParseFile($forcedMovePath.FullName, [ref] $tokens, [ref] $errors))
        $ceiling = if ($ceilings.ContainsKey($relativePath)) { $ceilings[$relativePath] } else { 0 }
        if ($count -gt $ceiling) {
            $failures.Add("$relativePath 有 $count 处 Move-Item -Force，超过上限 ${ceiling}：改用 [System.IO.File]::Move(源, 目标, `$true) 并对占用做有界退避重试")
        }
        elseif ($count -lt $ceiling) {
            $failures.Add("$relativePath 的 Move-Item -Force 已降到 $count 处：把上限从 $ceiling 改成 $count")
        }
        if ($count -gt 0) { "$relativePath=$count" }
    }
    foreach ($ceilingPath in $ceilings.Keys) {
        if (-not (Test-Path -LiteralPath (Join-Path $RepositoryRoot $ceilingPath) -PathType Leaf)) {
            $failures.Add("上限表里的 $ceilingPath 已不存在：删掉这一项")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) { "$(@($counts) -join '; ')；扫描 $($paths.Count) 个生产脚本；自检 5 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingExternalScriptInvocationCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )
    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(@(
            Get-ChildItem -LiteralPath $RepositoryRoot -File
            Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }
    $retiredShimSample = 'invoke-safe-tree-delete' + '.cmd'
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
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
        if ($caseIssues -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptFile in $ScriptFiles) {
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-ExternalScriptInvocationIssues -Ast $ast)) {
            $failures.Add("$([System.IO.Path]::GetRelativePath($RepositoryRoot, $scriptFile.FullName))：$issue")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) { "扫描 $($ScriptFiles.Count) 个脚本无退役 shim 或裸 Start-Process *.ps1；自检 6 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingMixedSelectObjectStreamCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )
    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(@(
            Get-ChildItem -LiteralPath $RepositoryRoot -File
            Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }
    $cases = @(
        @{ Name = 'mixed-stream'; Issues = 1; Source = 'Get-ChildItem a | Select-Object -First 5 Name; Get-ChildItem b | Select-Object -First 5 FullName' },
        @{ Name = 'select-and-pscustomobject-var'; Issues = 1; Source = '$rows = foreach ($x in 1..2) { [pscustomobject]@{ RelativePath = $x; Length = 1; SHA256 = "A" } }; Get-Item a | Select-Object FullName, Length, LastWriteTime; $rows' },
        @{ Name = 'select-and-pscustomobject-literal'; Issues = 1; Source = 'Get-Item a | Select-Object FullName, Length; [pscustomobject]@{ Path = "b"; Hash = "C" }' },
        @{ Name = 'same-properties'; Issues = 0; Source = 'Get-ChildItem a | Select-Object Name, Length; Get-ChildItem b | Select-Object Name, Length' },
        @{ Name = 'expand-property'; Issues = 0; Source = 'Get-ChildItem a | Select-Object -First 5 Name; Get-ChildItem b | Select-Object -ExpandProperty FullName' },
        @{ Name = 'captured-variables'; Issues = 0; Source = '$x = Get-ChildItem a | Select-Object Name; $y = Get-ChildItem b | Select-Object FullName' },
        @{ Name = 'piped-to-json'; Issues = 0; Source = 'Get-ChildItem a | Select-Object Name | ConvertTo-Json; Get-ChildItem b | Select-Object FullName | ConvertTo-Json' },
        @{ Name = 'formatted-out-string'; Issues = 0; Source = '$rows = [pscustomobject]@{ RelativePath = "a"; SHA256 = "B" }; (Get-Item a | Select-Object FullName, Length | Format-Table -AutoSize | Out-String).TrimEnd(); ($rows | Format-Table -AutoSize | Out-String).TrimEnd()' }
    )
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseIssues = @(Get-MixedSelectObjectStreamIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
        if ($caseIssues -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptFile in $ScriptFiles) {
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-MixedSelectObjectStreamIssues -Ast $ast)) {
            $failures.Add("$([System.IO.Path]::GetRelativePath($RepositoryRoot, $scriptFile.FullName))：$issue")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) { "扫描 $($ScriptFiles.Count) 个脚本无同流异构 Select-Object/对象混排；自检 $($cases.Count) 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingCiPortableTempAndHardlinkCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )
    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(@(
            Get-ChildItem -LiteralPath $RepositoryRoot -File
            Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }
    $sampleCacheLeaf = 'minmin-addtype' + '-cache'
    $hostTempBackslashSample = 'D:\Codex' + "\temp\$sampleCacheLeaf"
    $hostTempSlashSample = 'D:/Codex' + '/temp/cache'
    $hardLinkTypeSample = 'Hard' + 'Link'
    $createHardLinkSample = 'CreateHard' + 'LinkW'
    $cases = @(
        @{ Name = 'hardcoded-codex-temp-backslash'; Issues = 1; Source = "`$cacheDir = '$hostTempBackslashSample'" },
        @{ Name = 'hardcoded-codex-temp-slash'; Issues = 1; Source = "`$cacheDir = '$hostTempSlashSample'" },
        @{ Name = 'new-item-hardlink'; Issues = 1; Source = "New-Item -ItemType $hardLinkTypeSample -Path `$dst -Target `$src" },
        @{ Name = 'create-hardlink-pinvoke'; Issues = 1; Source = "`$cs = 'extern bool $createHardLinkSample(string a, string b, IntPtr c);'" },
        @{ Name = 'get-temp-path-allowed'; Issues = 0; Source = "`$cacheDir = Join-Path ([System.IO.Path]::GetTempPath()) '$sampleCacheLeaf'" },
        @{ Name = 'managed-tools-path-allowed'; Issues = 0; Source = "`$dotnet = 'D:\Codex\tools\dotnet\10.0\dotnet.exe'" },
        @{ Name = 'junction-allowed'; Issues = 0; Source = "New-Item -ItemType Junction -Path `$dst -Target `$src" }
    )
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseIssues = @(Get-CiPortableTempAndHardlinkIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
        if ($caseIssues -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptFile in $ScriptFiles) {
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-CiPortableTempAndHardlinkIssues -Ast $ast)) {
            $failures.Add("$([System.IO.Path]::GetRelativePath($RepositoryRoot, $scriptFile.FullName))：$issue")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) { "扫描 $($ScriptFiles.Count) 个脚本无硬编码 D:\Codex\temp 或 NTFS 硬链接；自检 $($cases.Count) 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingInstallerRetryBudgetCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $cases = @(
        @{ Name = 'too-small-with-transient-lock'; Issues = 1; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 60' },
        @{ Name = 'adequate-with-transient-lock'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 500' },
        @{ Name = 'zero-explicit-allowed'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetryMilliseconds 0' },
        @{ Name = 'omitted-default-allowed'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = 2 }); Install-CountdownProgram -FileLockRetrySeconds 1' },
        @{ Name = 'permanent-lock-only-ignored'; Issues = 0; Source = '$locks = @([pscustomobject]@{ From = "a"; To = "b"; Remaining = -1 }); Install-CountdownProgram -FileLockRetryMilliseconds 60' }
    )
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseIssues = @(Get-InstallerTransientLockRetryBudgetIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors))).Count
        if ($caseIssues -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $caseIssues") }
    }
    $installerTestPath = Join-Path $RepositoryRoot 'Countdown.Core.Tests.Installer.ps1'
    $t = $null; $e = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($installerTestPath, [ref] $t, [ref] $e)
    $failures = @(Get-InstallerTransientLockRetryBudgetIssues -Ast $ast)
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) { "Countdown.Core.Tests.Installer.ps1 瞬时占用重试预算 >= 250ms；自检 $($cases.Count) 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

function Get-NonInteractiveMandatoryParamIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.ScriptBlockAst] $Ast,
        [string[]] $RequiredParamNames = @()
    )
    $issues = [System.Collections.Generic.List[string]]::new()
    if ($null -eq $Ast.ParamBlock) {
        $issues.Add('缺少 param 块')
        return @($issues)
    }
    foreach ($reqName in $RequiredParamNames) {
        $found = $Ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $reqName } | Select-Object -First 1
        if ($null -eq $found) {
            $issues.Add("未找到 `$$reqName 参数")
        }
    }
    foreach ($p in $Ast.ParamBlock.Parameters) {
        $pName = $p.Name.VariablePath.UserPath
        foreach ($attr in $p.Attributes) {
            if ($attr -is [System.Management.Automation.Language.AttributeAst] -and $attr.TypeName.Name -ieq 'Parameter') {
                foreach ($named in $attr.NamedArguments) {
                    if ($named.ArgumentName -ieq 'Mandatory') {
                        $issues.Add("第 $($attr.Extent.StartLineNumber) 行 `$$pName 带有 Mandatory 属性，无 TTY 漏传参数时会挂死等待 stdin；请改为默认空值并在正文立即 throw")
                    }
                }
            }
        }
    }
    @($issues)
}

function Get-SuiteLauncherMandatoryStageIssues {
    param([Parameter(Mandatory)] [System.Management.Automation.Language.ScriptBlockAst] $Ast)
    Get-NonInteractiveMandatoryParamIssues -Ast $Ast -RequiredParamNames @('Stage')
}

function Invoke-ToolingSuiteNonInteractiveStageCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'mandatory-rejected'; Issues = 1; Source = 'param([Parameter(Mandatory)] [string[]] $Stage)' },
            @{ Name = 'non-mandatory-allowed'; Issues = 0; Source = 'param([string[]] $Stage = @())' }
        )) {
        $t = $null; $e = $null
        $cnt = @(Get-SuiteLauncherMandatoryStageIssues -Ast ([System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $t, [ref] $e))).Count
        if ($cnt -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $cnt") }
    }
    $issues = [System.Collections.Generic.List[string]]::new()
    $suiteLauncherPath = Join-Path $RepositoryRoot 'tools\Invoke-CountdownSuiteLowImpact.ps1'
    $slTokens = $null; $slErrors = $null
    $slAst = [System.Management.Automation.Language.Parser]::ParseFile($suiteLauncherPath, [ref] $slTokens, [ref] $slErrors)
    foreach ($item in @(Get-SuiteLauncherMandatoryStageIssues -Ast $slAst)) { $issues.Add("Invoke-CountdownSuiteLowImpact.ps1: $item") }

    $isoLauncherPath = Join-Path $RepositoryRoot 'tools\Start-IsolatedSuiteProcess.ps1'
    $isoTokens = $null; $isoErrors = $null
    $isoAst = [System.Management.Automation.Language.Parser]::ParseFile($isoLauncherPath, [ref] $isoTokens, [ref] $isoErrors)
    foreach ($item in @(Get-NonInteractiveMandatoryParamIssues -Ast $isoAst -RequiredParamNames @('FilePath', 'WorkingDirectory', 'StdoutPath', 'StderrPath'))) {
        $issues.Add("Start-IsolatedSuiteProcess.ps1: $item")
    }

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $fastFailOut = @(& pwsh -NoLogo -NoProfile -NonInteractive -File $suiteLauncherPath 2>&1 | ForEach-Object { "$_" })
        $fastFailExit = $LASTEXITCODE
        $isoFastFailOut = @(& pwsh -NoLogo -NoProfile -NonInteractive -File $isoLauncherPath 2>&1 | ForEach-Object { "$_" })
        $isoFastFailExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevEap
    }
    if ($fastFailExit -eq 0 -or -not (($fastFailOut -join "`n") -match '缺少必选参数 -Stage')) {
        $issues.Add("Invoke-CountdownSuiteLowImpact.ps1 无 -Stage 非交互运行未快速报缺参错（exit=$fastFailExit）")
    }
    if ($isoFastFailExit -eq 0 -or -not (($isoFastFailOut -join "`n") -match '缺少必选参数')) {
        $issues.Add("Start-IsolatedSuiteProcess.ps1 漏传必选参数非交互运行未快速报缺参错（exit=$isoFastFailExit）")
    }
    $problems = @($selfTestFailures) + @($issues)
    $detail = if ($problems.Count -eq 0) { 'Invoke-CountdownSuiteLowImpact.ps1 与 Start-IsolatedSuiteProcess.ps1 漏传必选参数均立即非零退出（无 Mandatory stdin 挂起）；自检 2 例通过' } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

function Get-NativeHelperDuplicationIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [Parameter(Mandatory)] [string] $RelativePath
    )

    $normalized = $RelativePath.Replace('\', '/')
    $isNativeHelpers = $normalized -ieq 'tools/Countdown.NativeHelpers.psm1'
    $isInstaller = $normalized -ieq 'Countdown.Installer.psm1'
    $allowCacheTemplate = $isNativeHelpers -or $isInstaller
    $allowParallelSha = $isNativeHelpers -or $isInstaller

    $cacheDirLiteral = 'minmin-addtype' + '-cache'
    $loadFromMemberName = 'Load' + 'From'
    $loadFromPattern = '(?i)\bAssembly(?:\]\s*::|\.)Load' + 'From\s*\('
    $createDesktopPattern = '\bCreate' + 'DesktopW\s*\('
    $refusingProxyToken = 'Refusing' + 'Proxy'
    $refusingProxyClassPattern = '\bclass\s+\w*Refusing' + 'Proxy\b'
    $parallelForPattern = '\bParallel\.For(?:Each)?\s*\('
    $sha256Pattern = '\bSHA256\.(?:HashData|Create)\s*\('

    $issues = [System.Collections.Generic.List[string]]::new()

    if (-not $allowCacheTemplate) {
        foreach ($cmd in $Ast.FindAll({
                    param($n)
                    $n -is [System.Management.Automation.Language.CommandAst] -and
                    $n.GetCommandName() -ieq 'Add-Type'
                }, $true)) {
            $hasOutputAssembly = @($cmd.CommandElements | Where-Object {
                    $_ -is [System.Management.Automation.Language.CommandParameterAst] -and
                    $_.ParameterName -imatch '^OutputAss'
                }).Count -gt 0
            if ($hasOutputAssembly) {
                $issues.Add("第 $($cmd.Extent.StartLineNumber) 行重复书写 Add-Type -OutputAssembly 动态编译缓存模板（应统一调用 tools/Countdown.NativeHelpers.psm1 的 Import-CountdownCachedCSharpType）")
            }
        }
    }

    foreach ($inv in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
                $n.Static -and
                $n.Member.Extent.Text -ieq $loadFromMemberName
            }, $true)) {
        if ($inv.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and
            $inv.Expression.TypeName.FullName -imatch '(?:^|\.)Assembly$') {
            $issues.Add("第 $($inv.Extent.StartLineNumber) 行使用锁文件的 Assembly::LoadFrom（应改用 Import-CountdownCachedCSharpType 或 Import-CountdownAssemblyFromMemory 无锁内存字节加载）")
        }
    }

    if (-not $isNativeHelpers) {
        foreach ($typeDef in $Ast.FindAll({
                    param($n)
                    $n -is [System.Management.Automation.Language.TypeDefinitionAst] -and
                    $n.Name -imatch $refusingProxyToken
                }, $true)) {
            $issues.Add("第 $($typeDef.Extent.StartLineNumber) 行重复定义 RefusingProxy 类型 '$($typeDef.Name)'（应统一调用 New-CountdownRefusingProxy）")
        }
    }

    foreach ($strNode in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -or
                $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst]
            }, $true)) {
        $val = $strNode.Value
        if ($val -match $loadFromPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行在内联源码或子脚本字符串中使用锁文件的 Assembly.LoadFrom（应改用无锁内存字节加载）")
        }
        if (-not $allowCacheTemplate -and $val.IndexOf($cacheDirLiteral, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行直接引用动态编译缓存目录 '$cacheDirLiteral'（应统一经 Import-CountdownCachedCSharpType 管理）")
        }
        if (-not $isNativeHelpers -and $val -match $createDesktopPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行在内联源码中重复声明或调用 CreateDesktopW（应统一经 Start-CountdownIsolatedProcess 调用）")
        }
        if (-not $isNativeHelpers -and $val -match $refusingProxyClassPattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行在内联源码中重复定义 RefusingProxy 类（应统一经 New-CountdownRefusingProxy 创建）")
        }
        if (-not $allowParallelSha -and $val -match $parallelForPattern -and $val -match $sha256Pattern) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行在内联源码中重复实现并行 SHA-256（应统一经 Get-CountdownFilesSha256 计算）")
        }
    }

    @($issues)
}

function Invoke-ToolingNativeHelpersSingleSourceCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )

    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(@(
            Get-ChildItem -LiteralPath $RepositoryRoot -File
            Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }

    $outputParam = '-Output' + 'Assembly'
    $loadFromCall = 'Load' + 'From'
    $cacheDirSample = 'minmin-addtype' + '-cache'
    $createDesktopCall = 'Create' + 'DesktopW'
    $refusingProxyName = 'CountdownFastRefusing' + 'Proxy'
    $parallelCall = 'Parallel.' + 'For'
    $shaCall = 'SHA256.' + 'HashData'

    $cases = @(
        @{ Name = 'non-whitelist-output-assembly'; Path = 'Build-CountdownApplication.ps1'; Issues = 1; Source = "Add-Type -TypeDefinition `$src -Language CSharp $outputParam `$tmp" },
        @{ Name = 'whitelist-native-helpers-output-assembly'; Path = 'tools/Countdown.NativeHelpers.psm1'; Issues = 0; Source = "Add-Type -TypeDefinition `$src -Language CSharp $outputParam `$tmp" },
        @{ Name = 'whitelist-installer-output-assembly'; Path = 'Countdown.Installer.psm1'; Issues = 0; Source = "Add-Type -TypeDefinition `$src -Language CSharp $outputParam `$tmp" },
        @{ Name = 'loadfrom-ps-ast-rejected'; Path = 'Countdown.CSharp.Tests.ExternalClose.ps1'; Issues = 1; Source = "[void][System.Reflection.Assembly]::$loadFromCall(`$dll)" },
        @{ Name = 'loadfrom-short-type-rejected'; Path = 'Countdown.CSharp.Tests.ps1'; Issues = 1; Source = "`$a = [Reflection.Assembly]::$loadFromCall(`$dll)" },
        @{ Name = 'loadfrom-inline-string-rejected'; Path = 'Countdown.CSharp.Tests.ps1'; Issues = 1; Source = "`$probe = '[System.Reflection.Assembly]::$loadFromCall(`$p)'" },
        @{ Name = 'loadfrom-rejected-even-in-installer'; Path = 'Countdown.Installer.psm1'; Issues = 1; Source = "[void][System.Reflection.Assembly]::$loadFromCall(`$dll)" },
        @{ Name = 'lock-free-load-bytes-allowed'; Path = 'Countdown.CSharp.Tests.ps1'; Issues = 0; Source = '[void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dll))' },
        @{ Name = 'create-desktop-outside-rejected'; Path = 'tools/Start-IsolatedSuiteProcess.ps1'; Issues = 1; Source = "`$cs = 'extern IntPtr $createDesktopCall(string d);'" },
        @{ Name = 'create-desktop-in-native-helpers-allowed'; Path = 'tools/Countdown.NativeHelpers.psm1'; Issues = 0; Source = "`$cs = 'extern IntPtr $createDesktopCall(string d);'" },
        @{ Name = 'refusing-proxy-outside-rejected'; Path = 'Countdown.CSharp.Tests.ExternalClose.ps1'; Issues = 1; Source = "`$cs = 'public sealed class $refusingProxyName : IDisposable {}'" },
        @{ Name = 'refusing-proxy-in-native-helpers-allowed'; Path = 'tools/Countdown.NativeHelpers.psm1'; Issues = 0; Source = "`$cs = 'public sealed class $refusingProxyName : IDisposable {}'" },
        @{ Name = 'parallel-sha-outside-rejected'; Path = 'Build-CountdownApplication.ps1'; Issues = 1; Source = "`$cs = '$parallelCall(0, n, i => { $shaCall(s); });'" },
        @{ Name = 'parallel-sha-in-installer-allowed'; Path = 'Countdown.Installer.psm1'; Issues = 0; Source = "`$cs = '$parallelCall(0, n, i => { $shaCall(s); });'" },
        @{ Name = 'cache-dir-literal-outside-rejected'; Path = 'tools/Watch-DesktopWindows.ps1'; Issues = 1; Source = "`$d = Join-Path `$tmp '$cacheDirSample'" },
        @{ Name = 'comments-ignored'; Path = 'tools/Start-IsolatedSuiteProcess.ps1'; Issues = 0; Source = "# $createDesktopCall(x) [System.Reflection.Assembly]::$loadFromCall(`$p)" }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseAst = [System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors)
        $caseIssues = @(Get-NativeHelperDuplicationIssues -Ast $caseAst -RelativePath $case.Path)
        if ($caseIssues.Count -ne $case.Issues) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
    }

    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptFile in $ScriptFiles) {
        $relativePath = [System.IO.Path]::GetRelativePath($RepositoryRoot, $scriptFile.FullName).Replace('\', '/')
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-NativeHelperDuplicationIssues -Ast $ast -RelativePath $relativePath)) {
            $failures.Add("${relativePath}：$issue")
        }
    }

    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($ScriptFiles.Count) 个脚本无重复动态缓存模板、锁文件 Assembly.LoadFrom、CreateDesktopW、RefusingProxy 或并行 SHA-256（白名单仅 tools/Countdown.NativeHelpers.psm1 与自包含 Countdown.Installer.psm1）；自检 $($cases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 静态防假绿门禁 2：禁止 Countdown.CSharp.Tests.ps1 回退硬编码窗口事实字典或拆分事实子键表，
# 强制经 Countdown.WindowFactManifest.psm1 动态消费 WindowVerification --list-facts 并用活体负例验证门禁不假绿。
function Get-HardcodedWindowFactsIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [Parameter(Mandatory)] [string[]] $KnownFactNames,
        [Parameter(Mandatory)] [int] $ExpectedCount
    )

    $issues = [System.Collections.Generic.List[string]]::new()
    $knownSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $KnownFactNames, [System.StringComparer]::Ordinal)

    # 1) 必须调用动态清单获取与分片归并
    $commandCalls = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
    $hasManifestFetch = @($commandCalls | Where-Object { $_.GetCommandName() -eq 'Get-CountdownWindowFactManifest' }).Count -gt 0
    $hasShardMerge = @($commandCalls | Where-Object { $_.GetCommandName() -eq 'Merge-CountdownWindowShardResults' }).Count -gt 0
    if (-not $hasManifestFetch) {
        $issues.Add('Countdown.CSharp.Tests.ps1 必须经 Get-CountdownWindowFactManifest 动态读取 WindowVerification --list-facts')
    }
    if (-not $hasShardMerge) {
        $issues.Add('Countdown.CSharp.Tests.ps1 必须经 Merge-CountdownWindowShardResults 按动态清单归并分片事实')
    }

    # 2) 单一事实总数锚点必须与 FactRegistry.ExpectedFactCount 一致
    $anchorAssigns = @($Ast.FindAll({
        param($n)
        $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $n.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $n.Left.VariablePath.UserPath -eq 'expectedStandaloneFactCount'
    }, $true))
    if ($anchorAssigns.Count -ne 1) {
        $issues.Add("Countdown.CSharp.Tests.ps1 必须且只能声明 1 处 `$expectedStandaloneFactCount 锚点（当前=$($anchorAssigns.Count)）")
    }
    else {
        $anchorValText = $anchorAssigns[0].Right.Extent.Text.Trim()
        if ($anchorValText -ne [string] $ExpectedCount) {
            $issues.Add("Countdown.CSharp.Tests.ps1 的 `$expectedStandaloneFactCount（$anchorValText）与 FactRegistry.ExpectedFactCount（$ExpectedCount）不一致")
        }
    }

    # 3) 禁止把哈希表字面量赋给 $windowVerificationFacts，或任何哈希表包含 >=2 个已知独立事实名
    foreach ($assign in @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] }, $true))) {
        if ($assign.Left -is [System.Management.Automation.Language.VariableExpressionAst]) {
            $varName = $assign.Left.VariablePath.UserPath
            if ($varName -eq 'windowVerificationFacts') {
                $rhsHashtables = @($assign.Right.FindAll({ param($n) $n -is [System.Management.Automation.Language.HashtableAst] }, $true))
                if ($rhsHashtables.Count -gt 0) {
                    $issues.Add("第 $($assign.Extent.StartLineNumber) 行禁止把硬编码哈希表赋给 `$windowVerificationFacts")
                }
            }
            if ($varName -in @('mainCoastSubKeys', 'allowedSubKeys')) {
                $issues.Add("第 $($assign.Extent.StartLineNumber) 行禁止重新硬编码拆分事实子键变量 `$$varName")
            }
        }
    }

    foreach ($ht in @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.HashtableAst] }, $true))) {
        $matchedKeys = [System.Collections.Generic.List[string]]::new()
        foreach ($kvp in $ht.KeyValuePairs) {
            $k = $kvp.Item1.Extent.Text.Trim("'", '"')
            if ($knownSet.Contains($k)) {
                $matchedKeys.Add($k)
            }
        }
        if ($matchedKeys.Count -ge 2) {
            $issues.Add("第 $($ht.Extent.StartLineNumber) 行哈希表硬编码了 $($matchedKeys.Count) 条独立窗口事实名（示例：$($matchedKeys[0]), $($matchedKeys[1])）")
        }
    }

    # 4) 禁止硬编码 <FactName>#<N> 拆分事实子键字面量
    foreach ($strNode in @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] }, $true))) {
        $val = $strNode.Value
        if ($val -match '^(?<base>[A-Za-z0-9_]+)#\d+$' -and $knownSet.Contains($Matches['base'])) {
            $issues.Add("第 $($strNode.Extent.StartLineNumber) 行硬编码了拆分事实子键 '$val'（应由 --list-facts 的 executionUnits 动态提供）")
        }
    }

    @($issues)
}

function Invoke-ToolingNoHardcodedWindowFactsCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $WindowVerificationCSharp
    )

    $manifestModulePath = Join-Path $RepositoryRoot 'tools/Countdown.WindowFactManifest.psm1'
    if (-not (Test-Path -LiteralPath $manifestModulePath -PathType Leaf)) {
        return [pscustomobject]@{ Passed = $false; Detail = '缺少 tools/Countdown.WindowFactManifest.psm1' }
    }
    Import-Module $manifestModulePath -Global -Force

    # 从 FactRegistry 静态扫描拿到真实事实名与锚点总数
    $csharpModulePath = Join-Path $RepositoryRoot 'tools/Countdown.Tooling.CSharpGuards.psm1'
    Import-Module $csharpModulePath -Global -Force
    if ($null -eq $WindowVerificationCSharp) {
        $WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $RepositoryRoot
    }
    $parity = Get-FactRegistryParityIssues -WindowVerificationCSharp $WindowVerificationCSharp -ContextMarkdown ''
    $knownNames = @($parity.FactNames)
    $expectedCount = [int] $parity.ExpectedCount

    # 1) 合成 AST 自检（4 例）
    $astCases = @(
        @{
            Name = 'dynamic-consumer-valid'
            ExpectZero = $true
            Source = "`$expectedStandaloneFactCount = 2`n`$cat = Get-CountdownWindowFactManifest -RunnerPath `$r -ExpectedCount `$expectedStandaloneFactCount`n`$windowVerificationFacts = `$cat.FactMeanings`n`$merged = Merge-CountdownWindowShardResults -Catalog `$cat -RawShardFacts `$raw"
        },
        @{
            Name = 'hardcoded-fact-dict-rejected'
            ExpectZero = $false
            Source = "`$expectedStandaloneFactCount = 2`n`$windowVerificationFacts = [ordered]@{ AlphaFact = 'a'; BetaFact = 'b' }`n`$cat = Get-CountdownWindowFactManifest -RunnerPath `$r -ExpectedCount `$expectedStandaloneFactCount`n`$merged = Merge-CountdownWindowShardResults -Catalog `$cat -RawShardFacts `$raw"
        },
        @{
            Name = 'hardcoded-split-subkeys-rejected'
            ExpectZero = $false
            Source = "`$expectedStandaloneFactCount = 2`n`$cat = Get-CountdownWindowFactManifest -RunnerPath `$r -ExpectedCount `$expectedStandaloneFactCount`n`$sub = 'AlphaFact#0'`n`$merged = Merge-CountdownWindowShardResults -Catalog `$cat -RawShardFacts `$raw"
        },
        @{
            Name = 'missing-dynamic-manifest-rejected'
            ExpectZero = $false
            Source = "`$expectedStandaloneFactCount = 2`n`$windowVerificationFacts = `$other"
        }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $astCases) {
        $tokens = $null
        $errors = $null
        $caseAst = [System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors)
        $caseIssues = @(Get-HardcodedWindowFactsIssues -Ast $caseAst -KnownFactNames @('AlphaFact', 'BetaFact') -ExpectedCount 2)
        if ($case.ExpectZero -and $caseIssues.Count -ne 0) {
            $selfTestFailures.Add("ast-self-test $($case.Name): expected 0 issues, got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
        elseif (-not $case.ExpectZero -and $caseIssues.Count -eq 0) {
            $selfTestFailures.Add("ast-self-test $($case.Name): expected >=1 issue, got 0")
        }
    }

    # 2) 活体可证伪负例 + 正控自检（针对 Assert-CountdownWindowFactManifest 与 Merge-CountdownWindowShardResults）
    $syntheticManifest = [pscustomobject]@{
        schemaVersion = 1
        factCount = 2
        defaultShardCount = 2
        facts = @(
            [pscustomobject]@{
                name = 'AlphaFact'
                meaning = '事实甲'
                weightMs = 1000
                profile = 'Regular'
                isSplit = $true
                executionUnits = @(
                    [pscustomobject]@{ unitName = 'AlphaFact#0'; meaning = '甲0'; weightMs = 500; profile = 'Regular'; shardIndex = 0 },
                    [pscustomobject]@{ unitName = 'AlphaFact#1'; meaning = '甲1'; weightMs = 500; profile = 'Regular'; shardIndex = 1 }
                )
            },
            [pscustomobject]@{
                name = 'BetaFact'
                meaning = '事实乙'
                weightMs = 1000
                profile = 'Regular'
                isSplit = $false
                executionUnits = @(
                    [pscustomobject]@{ unitName = 'BetaFact'; meaning = '事实乙'; weightMs = 1000; profile = 'Regular'; shardIndex = 1 }
                )
            }
        )
        shards = @(
            [pscustomobject]@{ shardIndex = 0; unitNames = @('AlphaFact#0'); estimatedWeightMs = 500 },
            [pscustomobject]@{ shardIndex = 1; unitNames = @('AlphaFact#1', 'BetaFact'); estimatedWeightMs = 1500 }
        )
    }

    $validCatalog = $null
    try {
        $validCatalog = Assert-CountdownWindowFactManifest -Manifest $syntheticManifest -ExpectedCount 2
        $okMerge = Merge-CountdownWindowShardResults -Catalog $validCatalog -RawShardFacts @{ 'AlphaFact#0' = $true; 'AlphaFact#1' = $true; 'BetaFact' = $true }
        if ($okMerge.MergedFacts.Count -ne 2 -or -not $okMerge.MergedFacts['AlphaFact'] -or -not $okMerge.MergedFacts['BetaFact']) {
            $selfTestFailures.Add('live-self-test valid-merge: merged results unexpected')
        }
    }
    catch {
        $selfTestFailures.Add("live-self-test valid-positive-control threw: $($_.Exception.Message)")
    }

    $negativeProbes = @(
        @{ Name = 'empty-manifest'; Action = { Assert-CountdownWindowFactManifest -Manifest ([pscustomobject]@{ schemaVersion = 1; factCount = 0; defaultShardCount = 1; facts = @(); shards = @([pscustomobject]@{ shardIndex = 0; unitNames = @() }) }) -ExpectedCount 2 } },
        @{ Name = 'anchor-mismatch'; Action = { Assert-CountdownWindowFactManifest -Manifest $syntheticManifest -ExpectedCount 3 } },
        @{ Name = 'duplicate-fact'; Action = {
            $dup = [pscustomobject]@{
                schemaVersion = 1; factCount = 2; defaultShardCount = 1
                facts = @(
                    [pscustomobject]@{ name = 'DupFact'; meaning = 'a'; isSplit = $false; executionUnits = @([pscustomobject]@{ unitName = 'DupFact' }) },
                    [pscustomobject]@{ name = 'DupFact'; meaning = 'b'; isSplit = $false; executionUnits = @([pscustomobject]@{ unitName = 'DupFact' }) }
                )
                shards = @([pscustomobject]@{ shardIndex = 0; unitNames = @('DupFact') })
            }
            Assert-CountdownWindowFactManifest -Manifest $dup -ExpectedCount 2
        } },
        @{ Name = 'missing-split-unit'; Action = { Merge-CountdownWindowShardResults -Catalog $validCatalog -RawShardFacts @{ 'AlphaFact#0' = $true; 'BetaFact' = $true } } },
        @{ Name = 'missing-single-fact'; Action = { Merge-CountdownWindowShardResults -Catalog $validCatalog -RawShardFacts @{ 'AlphaFact#0' = $true; 'AlphaFact#1' = $true } } },
        @{ Name = 'unexpected-fact-key'; Action = { Merge-CountdownWindowShardResults -Catalog $validCatalog -RawShardFacts @{ 'AlphaFact#0' = $true; 'AlphaFact#1' = $true; 'BetaFact' = $true; 'UnregisteredFact' = $true } } }
    )
    foreach ($probe in $negativeProbes) {
        $threw = $false
        try { & $probe.Action | Out-Null } catch { $threw = $true }
        if (-not $threw) {
            $selfTestFailures.Add("live-self-test $($probe.Name): expected throw, but succeeded")
        }
    }

    # 3) 扫描真实 Countdown.CSharp.Tests.ps1
    $csharpTestsPath = Join-Path $RepositoryRoot 'Countdown.CSharp.Tests.ps1'
    $tokens = $null
    $errors = $null
    $csharpAst = [System.Management.Automation.Language.Parser]::ParseFile($csharpTestsPath, [ref] $tokens, [ref] $errors)
    $realIssues = @(Get-HardcodedWindowFactsIssues -Ast $csharpAst -KnownFactNames $knownNames -ExpectedCount $expectedCount)

    $problems = @($selfTestFailures) + @($realIssues)
    $detail = if ($problems.Count -eq 0) {
        "Countdown.CSharp.Tests.ps1 已彻底移除硬编码 84 事实字典与拆分映射，改为经 Get-CountdownWindowFactManifest/Merge-CountdownWindowShardResults 动态消费（锚点=$expectedCount）；AST 自检 $($astCases.Count) 例 + 活体正反例 $($negativeProbes.Count + 1) 例全过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止 tools/ 目录新增依赖 WPF/WinForms 界面框架的运行期 Add-Type 动态编译或程序集加载（#421）：
# 弹层动效与托盘菜单夹具已并入 MinminCountdown.WindowVerification 编译期子命令。
# 仅保留极窄棘轮白名单 tools/Test-CountdownWindowPreflight.ps1 的 -AssemblyName 加载（该文件同样禁止 WPF C# Add-Type 编译）。
function Get-WpfAddTypeIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [Parameter(Mandatory)] [string] $RelativePath,
        [AllowEmptyCollection()] [string[]] $AssemblyNameOnlyAllowlist = @('tools/Test-CountdownWindowPreflight.ps1')
    )

    $normalized = $RelativePath.Replace('\', '/')
    if (-not $normalized.StartsWith('tools/', [System.StringComparison]::OrdinalIgnoreCase)) {
        return @()
    }

    $allowAssemblyLoadOnly = @($AssemblyNameOnlyAllowlist | Where-Object { $_ -ieq $normalized }).Count -gt 0
    $uiAssemblyPattern = '(?i)\b(?:Presentation' + 'Framework|Presentation' + 'Core|Windows' + 'Base|System\.Xaml|System\.Windows\.' + 'Forms)\b'
    $uiCodePattern = '(?i)(?:\busing\s+System\.Windows(?:\.[A-Za-z0-9_]+)*\s*;|\bSystem\.Windows\.(?:Window|UIElement|FrameworkElement|Controls|Media|Input|Threading|Markup|Interop|Forms|Shapes|Data|Application|DependencyObject|DependencyProperty)\b|\[(?:System\.)?Windows\.[A-Za-z0-9_.]+\]|' + $uiAssemblyPattern + ')'

    # 收集同文件内变量赋值文本，用于解析 Add-Type -TypeDefinition $src / -ReferencedAssemblies $refs 的间接引用。
    $varAssignments = @{}
    foreach ($assign in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $n.Left -is [System.Management.Automation.Language.VariableExpressionAst]
            }, $true)) {
        $varName = $assign.Left.VariablePath.UserPath.ToLowerInvariant()
        if (-not $varAssignments.ContainsKey($varName)) {
            $varAssignments[$varName] = [System.Collections.Generic.List[string]]::new()
        }
        $varAssignments[$varName].Add($assign.Right.Extent.Text)
    }

    $resolveArgText = {
        param([System.Management.Automation.Language.Ast] $ArgAst)
        if ($null -eq $ArgAst) { return '' }
        $parts = [System.Collections.Generic.List[string]]::new()
        $parts.Add($ArgAst.Extent.Text)
        foreach ($v in $ArgAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] }, $true)) {
            $vn = $v.VariablePath.UserPath.ToLowerInvariant()
            if ($varAssignments.ContainsKey($vn)) {
                foreach ($rhsText in $varAssignments[$vn]) {
                    $parts.Add($rhsText)
                }
            }
        }
        return ($parts -join "`n")
    }

    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($cmd in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                $n.GetCommandName() -ieq 'Add-Type'
            }, $true)) {
        $elements = $cmd.CommandElements
        $assemblyNameArgs = [System.Collections.Generic.List[System.Management.Automation.Language.Ast]]::new()
        $compileArgs = [System.Collections.Generic.List[System.Management.Automation.Language.Ast]]::new()
        $hasCompileParam = $false
        $hasAssemblyNameParam = $false

        for ($i = 1; $i -lt $elements.Count; $i++) {
            $el = $elements[$i]
            if ($el -is [System.Management.Automation.Language.CommandParameterAst]) {
                $pName = $el.ParameterName
                $arg = if ($null -ne $el.Argument) {
                    $el.Argument
                } elseif ($i + 1 -lt $elements.Count -and $elements[$i + 1] -isnot [System.Management.Automation.Language.CommandParameterAst]) {
                    $i++
                    $elements[$i]
                } else {
                    $null
                }
                if ($pName -imatch '^AssemblyName$|^Assembly$') {
                    $hasAssemblyNameParam = $true
                    if ($null -ne $arg) { $assemblyNameArgs.Add($arg) }
                }
                elseif ($pName -imatch '^(?:TypeDefinition|MemberDefinition|Path|LiteralPath|ReferencedAssemblies)$') {
                    $hasCompileParam = $true
                    if ($null -ne $arg) { $compileArgs.Add($arg) }
                }
            }
            else {
                # 位置参数或 splat 变量
                $compileArgs.Add($el)
            }
        }

        if ($hasAssemblyNameParam) {
            $asmText = @($assemblyNameArgs | ForEach-Object { & $resolveArgText $_ }) -join "`n"
            if ($asmText -match $uiAssemblyPattern -and -not $allowAssemblyLoadOnly) {
                $issues.Add("第 $($cmd.Extent.StartLineNumber) 行禁止在 tools/ 中通过 Add-Type -AssemblyName 加载 WPF/WinForms 程序集（窗口与弹层/托盘夹具必须作为 MinminCountdown.WindowVerification 编译期子命令实现）")
            }
        }

        if ($hasCompileParam -or (-not $hasAssemblyNameParam -and $compileArgs.Count -gt 0)) {
            $combinedCompileText = @($compileArgs | ForEach-Object { & $resolveArgText $_ }) -join "`n"
            if ($combinedCompileText -match $uiCodePattern) {
                $issues.Add("第 $($cmd.Extent.StartLineNumber) 行禁止在 tools/ 中通过 Add-Type 动态编译依赖 WPF/WinForms 的 C# 代码（应并入 src/MinminCountdown.WindowVerification 编译期受管源码）")
            }
        }
    }

    # 检查通过受管缓存包装函数 Import-CountdownCachedCSharpType 间接编译/引用 WPF/WinForms。
    foreach ($cmd in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                $n.GetCommandName() -ieq 'Import-CountdownCachedCSharpType'
            }, $true)) {
        $elements = $cmd.CommandElements
        $cachedCompileArgs = [System.Collections.Generic.List[System.Management.Automation.Language.Ast]]::new()
        for ($i = 1; $i -lt $elements.Count; $i++) {
            $el = $elements[$i]
            if ($el -is [System.Management.Automation.Language.CommandParameterAst]) {
                $pName = $el.ParameterName
                $arg = if ($null -ne $el.Argument) {
                    $el.Argument
                } elseif ($i + 1 -lt $elements.Count -and $elements[$i + 1] -isnot [System.Management.Automation.Language.CommandParameterAst]) {
                    $i++
                    $elements[$i]
                } else {
                    $null
                }
                if ($pName -imatch '^(?:ReferencedAssemblies|Source|TypeDefinition)$' -and $null -ne $arg) {
                    $cachedCompileArgs.Add($arg)
                }
            }
            else {
                $cachedCompileArgs.Add($el)
            }
        }
        $combinedCachedText = @($cachedCompileArgs | ForEach-Object { & $resolveArgText $_ }) -join "`n"
        if ($combinedCachedText -match $uiCodePattern) {
            $issues.Add("第 $($cmd.Extent.StartLineNumber) 行禁止在 tools/ 中通过 Import-CountdownCachedCSharpType 动态编译或引用 WPF/WinForms（应并入 src/MinminCountdown.WindowVerification 编译期受管源码）")
        }
    }

    # 检查通过 [System.Reflection.Assembly]::Load* / LoadWithPartialName 直接加载 WPF/WinForms 程序集。
    foreach ($inv in $Ast.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
                $n.Static -and
                $n.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and
                $n.Expression.TypeName.FullName -imatch '(?:^|\.)Assembly$' -and
                $n.Member.Extent.Text -imatch '^Load(?:WithPartialName|From|File)?$|^UnsafeLoadFrom$'
            }, $true)) {
        $argText = @($inv.Arguments | ForEach-Object { & $resolveArgText $_ }) -join "`n"
        if ($argText -match $uiAssemblyPattern) {
            $issues.Add("第 $($inv.Extent.StartLineNumber) 行禁止在 tools/ 中通过 [Assembly]::$($inv.Member.Extent.Text) 加载 WPF/WinForms 程序集（应并入 src/MinminCountdown.WindowVerification 编译期受管源码）")
        }
    }

    @($issues)
}

function Invoke-ToolingNoWpfAddTypeInToolsCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )

    $toolsDir = Join-Path $RepositoryRoot 'tools'
    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(
            Get-ChildItem -LiteralPath $toolsDir -File |
                Where-Object { $_.Extension -in @('.ps1', '.psm1') } |
                Sort-Object FullName -Unique
        )
    }
    else {
        $ScriptFiles = @(
            $ScriptFiles | Where-Object {
                $rel = [System.IO.Path]::GetRelativePath($RepositoryRoot, $_.FullName).Replace('\', '/')
                $rel.StartsWith('tools/', [System.StringComparison]::OrdinalIgnoreCase)
            }
        )
    }

    $pf = 'Presentation' + 'Framework'
    $pc = 'Presentation' + 'Core'
    $wb = 'Windows' + 'Base'
    $sx = 'System.' + 'Xaml'
    $wf = 'System.Windows.' + 'Forms'
    $winNs = 'System.Windows.' + 'Controls'
    $winType = 'System.Windows.' + 'Window'
    $addTypeCmd = 'Add-' + 'Type'

    $cases = @(
        @{ Name = 'assembly-presentation-framework-rejected'; Path = 'tools/Test-SyntheticPopup.ps1'; Issues = 1; Source = "$addTypeCmd -AssemblyName $pf" },
        @{ Name = 'assembly-presentation-core-windowsbase-rejected'; Path = 'tools/Test-SyntheticTray.ps1'; Issues = 1; Source = "$addTypeCmd -AssemblyName $pc, $wb, $sx" },
        @{ Name = 'assembly-winforms-rejected'; Path = 'tools/Test-SyntheticDialog.ps1'; Issues = 1; Source = "$addTypeCmd -AssemblyName $wf" },
        @{ Name = 'assembly-window-preflight-ratchet-allowed'; Path = 'tools/Test-CountdownWindowPreflight.ps1'; Issues = 0; Source = "$addTypeCmd -AssemblyName $pf, $pc, $wb, $sx" },
        @{ Name = 'typedef-wpf-using-rejected'; Path = 'tools/Test-SyntheticHarness.ps1'; Issues = 1; Source = "$addTypeCmd -TypeDefinition 'using $winNs; public class SyntheticWpf {}'" },
        @{ Name = 'typedef-wpf-even-in-window-preflight-rejected'; Path = 'tools/Test-CountdownWindowPreflight.ps1'; Issues = 1; Source = "$addTypeCmd -TypeDefinition 'using $winNs; public class DisallowedInPreflight {}'" },
        @{ Name = 'typedef-referenced-assemblies-wpf-var-rejected'; Path = 'tools/Test-SyntheticRefs.ps1'; Issues = 1; Source = "`$refs = @([$winType].Assembly.Location); $addTypeCmd -ReferencedAssemblies `$refs -TypeDefinition 'public class X {}'" },
        @{ Name = 'typedef-winforms-rejected'; Path = 'tools/Test-SyntheticWinForms.ps1'; Issues = 1; Source = "$addTypeCmd -TypeDefinition 'using $wf; public class Y {}'" },
        @{ Name = 'typedef-native-pinvoke-allowed'; Path = 'tools/Countdown.VisualBaselineDpi.psm1'; Issues = 0; Source = "$addTypeCmd -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class Native {}'" },
        @{ Name = 'assembly-system-drawing-allowed'; Path = 'tools/Compare-CountdownVisualBaseline.ps1'; Issues = 0; Source = "$addTypeCmd -AssemblyName System.Drawing" },
        @{ Name = 'comment-only-ignored'; Path = 'tools/Test-Clean.ps1'; Issues = 0; Source = "# $addTypeCmd -AssemblyName $pf" },
        @{ Name = 'cached-csharp-referenced-assemblies-wpf-rejected'; Path = 'tools/Test-SyntheticCached.ps1'; Issues = 1; Source = "Import-CountdownCachedCSharpType -TypeNames @('X') -CacheName 'x' -ReferencedAssemblies @('$pf') -Source 'public class X {}'" },
        @{ Name = 'cached-csharp-source-wpf-rejected'; Path = 'tools/Test-SyntheticCachedSrc.ps1'; Issues = 1; Source = "Import-CountdownCachedCSharpType -TypeNames @('X') -CacheName 'x' -Source 'using $winNs; public class X {}'" },
        @{ Name = 'cached-csharp-typedef-wpf-rejected'; Path = 'tools/Test-SyntheticCachedTd.ps1'; Issues = 1; Source = "Import-CountdownCachedCSharpType -TypeNames @('X') -CacheName 'x' -TypeDefinition 'using $wf; public class X {}'" },
        @{ Name = 'cached-csharp-native-pinvoke-allowed'; Path = 'tools/Test-SyntheticCachedNative.ps1'; Issues = 0; Source = "Import-CountdownCachedCSharpType -TypeNames @('N') -CacheName 'n' -Source 'using System.Runtime.InteropServices; public static class N {}'" },
        @{ Name = 'reflection-assembly-load-wpf-rejected'; Path = 'tools/Test-SyntheticLoad.ps1'; Issues = 1; Source = "[System.Reflection.Assembly]::Load('$pf')" },
        @{ Name = 'reflection-assembly-loadwithpartialname-wpf-rejected'; Path = 'tools/Test-SyntheticPartial.ps1'; Issues = 1; Source = "[Reflection.Assembly]::LoadWithPartialName('$wb')" },
        @{ Name = 'reflection-assembly-load-bytes-allowed'; Path = 'tools/Countdown.NativeHelpers.psm1'; Issues = 0; Source = '[System.Reflection.Assembly]::Load($cachedBytes)' }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseAst = [System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors)
        $caseIssues = @(Get-WpfAddTypeIssues -Ast $caseAst -RelativePath $case.Path)
        if ($caseIssues.Count -ne $case.Issues) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
    }

    $allowlist = @('tools/Test-CountdownWindowPreflight.ps1')
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($scriptFile in $ScriptFiles) {
        $relativePath = [System.IO.Path]::GetRelativePath($RepositoryRoot, $scriptFile.FullName).Replace('\', '/')
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-WpfAddTypeIssues -Ast $ast -RelativePath $relativePath -AssemblyNameOnlyAllowlist $allowlist)) {
            $failures.Add("${relativePath}：$issue")
        }
    }

    # 棘轮自检：若白名单脚本已不再需要 WPF -AssemblyName，提示立即收紧白名单。
    foreach ($allowedPath in $allowlist) {
        $fullAllowed = Join-Path $RepositoryRoot $allowedPath
        if (-not (Test-Path -LiteralPath $fullAllowed -PathType Leaf)) {
            $failures.Add("WPF Add-Type 白名单项 $allowedPath 已不存在，请从白名单移除")
            continue
        }
        $t = $null; $e = $null
        $allowedAst = [System.Management.Automation.Language.Parser]::ParseFile($fullAllowed, [ref] $t, [ref] $e)
        $withoutAllow = @(Get-WpfAddTypeIssues -Ast $allowedAst -RelativePath $allowedPath -AssemblyNameOnlyAllowlist @())
        if ($withoutAllow.Count -eq 0) {
            $failures.Add("WPF Add-Type 白名单项 $allowedPath 已不再使用 WPF Add-Type -AssemblyName，请从白名单移除以收紧棘轮")
        }
    }

    # 同时禁止在 tools/ 下残留独立未编译 .cs 夹具源码（如旧 tools/PopupValidationContract.cs）。
    $strayCsFiles = @(Get-ChildItem -LiteralPath $toolsDir -Filter '*.cs' -File -Recurse | Sort-Object FullName)
    foreach ($csFile in $strayCsFiles) {
        $relCs = [System.IO.Path]::GetRelativePath($RepositoryRoot, $csFile.FullName).Replace('\', '/')
        $failures.Add("${relCs}：禁止在 tools/ 保留独立运行期编译 .cs 源码（请迁入 src/MinminCountdown.WindowVerification 编译期受管）")
    }

    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "扫描 tools/ 下 $($ScriptFiles.Count) 个脚本无 WPF/WinForms 运行期 Add-Type 动态编译且零独立 .cs 夹具源码（-AssemblyName 棘轮白名单 $($allowlist.Count) 项）；自检 $($cases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止仓内 PowerShell 脚本再使用走系统 ANSI 代码页（CP_ACP）的 WScript.Shell 创建/读取快捷方式：
# en-US Windows（CP1252）会把“敏敏子倒计时.lnk”等中文路径 best-fit 成非法问号，造成“本机 zh-CN 绿、CI 红”。
# 快捷方式读写统一使用纯 UTF-16 Unicode 的 IShellLinkW / IPersistFile COM interop（见 Countdown.Installer.psm1）。
function Get-WScriptShellShortcutIssues {
    param(
        [Parameter(Mandatory)] [System.Management.Automation.Language.Ast] $Ast,
        [Parameter(Mandatory)] [string] $RelativePath
    )

    $issues = [System.Collections.Generic.List[string]]::new()
    $wscriptProgId = 'WScript.' + 'Shell'
    $createShortcutName = 'Create' + 'Shortcut'

    $stringHits = @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                $node.Value.IndexOf($wscriptProgId, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
            }, $true))
    foreach ($hit in $stringHits) {
        $effectiveLines = @(
            ($hit.Value.Replace("`r`n", "`n") -split "`n") |
                Where-Object { $_ -notmatch '^\s*//' }
        )
        $effectiveText = $effectiveLines -join "`n"
        if ($effectiveText.IndexOf($wscriptProgId, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $issues.Add("${RelativePath}:$($hit.Extent.StartLineNumber)：禁止引用 $wscriptProgId（非中文 Windows 会因 CP_ACP 破坏中文 .lnk 路径，请改用纯 UTF-16 IShellLinkW/IPersistFile）")
        }
    }

    $invokeHits = @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
                $node.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                [string]::Equals($node.Member.Value, $createShortcutName, [System.StringComparison]::OrdinalIgnoreCase)
            }, $true))
    foreach ($hit in $invokeHits) {
        $issues.Add("${RelativePath}:$($hit.Extent.StartLineNumber)：禁止调用 $createShortcutName（请改用纯 UTF-16 IShellLinkW/IPersistFile）")
    }

    @($issues)
}

function Invoke-ToolingNoWScriptShellShortcutCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.IO.FileInfo[]] $ScriptFiles
    )

    if ($null -eq $ScriptFiles) {
        $ScriptFiles = @(@(
            Get-ChildItem -LiteralPath $RepositoryRoot -File
            Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'tools') -File
        ) | Where-Object { $_.Extension -in @('.ps1', '.psm1') } | Sort-Object FullName -Unique)
    }

    $wscriptProgId = 'WScript.' + 'Shell'
    $createShortcutName = 'Create' + 'Shortcut'
    $cases = @(
        @{ Name = 'comobject-progid-rejected'; Path = 'Countdown.Installer.psm1'; Issues = 1; Source = "`$w = New-Object -ComObject '$wscriptProgId'" },
        @{ Name = 'create-shortcut-call-rejected'; Path = 'tools/Helper.ps1'; Issues = 1; Source = "`$lnk = `$shell.$createShortcutName(`$path)" },
        @{ Name = 'unicode-shell-link-allowed'; Path = 'Countdown.Installer.psm1'; Issues = 0; Source = '[CountdownInstallerFastIo]::WriteShortcut($path, $target, $args, $wd, $icon)' },
        @{ Name = 'csharp-comment-in-herestring-ignored'; Path = 'Countdown.Installer.psm1'; Issues = 0; Source = "`$src = @'`n// avoid $wscriptProgId ANSI bug`npublic class Demo {}`n'@" },
        @{ Name = 'csharp-progid-in-herestring-rejected'; Path = 'Countdown.Installer.psm1'; Issues = 1; Source = "`$src = @'`nvar t = Type.GetTypeFromProgID(`"$wscriptProgId`");`n'@" },
        @{ Name = 'comment-ignored'; Path = 'Countdown.Installer.psm1'; Issues = 0; Source = "# 不要使用 $wscriptProgId 的 $createShortcutName" }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $cases) {
        $tokens = $null
        $errors = $null
        $caseAst = [System.Management.Automation.Language.Parser]::ParseInput($case.Source, [ref] $tokens, [ref] $errors)
        $caseIssues = @(Get-WScriptShellShortcutIssues -Ast $caseAst -RelativePath $case.Path)
        if ($caseIssues.Count -ne $case.Issues) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues) issue(s), got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
    }

    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($file in $ScriptFiles) {
        $rel = [System.IO.Path]::GetRelativePath($RepositoryRoot, $file.FullName).Replace('\', '/')
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref] $tokens, [ref] $errors)
        foreach ($issue in @(Get-WScriptShellShortcutIssues -Ast $ast -RelativePath $rel)) {
            $failures.Add($issue)
        }
    }

    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "扫描全仓 $($ScriptFiles.Count) 个 PowerShell 脚本零 $wscriptProgId/$createShortcutName 残留（快捷方式读写全走纯 UTF-16 IShellLinkW/IPersistFile）；自检 $($cases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

Export-ModuleMember -Function `
    Get-JoinPathScriptLeaves,
    Get-CiWorkflowScripts,
    Get-CiHeadlessCoverageGaps,
    Invoke-ToolingCiLocalParityCheck,
    Invoke-ToolingCiIdleChildArtifactCheck,
    Test-CiDisplayBeforeWindowStages,
    Invoke-ToolingCiDisplayBeforeGeometryCheck,
    Get-PowerShellStatementKeywordCommandIssues,
    Get-CiWorkflowPwshRunBlocks,
    Test-CiWorkflowPwshRunSyntax,
    Invoke-ToolingCiPwshRunSyntaxCheck,
    Invoke-ToolingChildUtf8ConsoleCheck,
    Invoke-ToolingPowerShellParseCheck,
    Get-EnclosingFunctionAst,
    Get-ProcessCaptureEncodingGaps,
    Invoke-ToolingProcessCaptureEncodingCheck,
    Get-OrphanToolTestScriptIssues,
    Get-ReachableToolTestScripts,
    Invoke-ToolingNoOrphanTestScriptsCheck,
    Get-GlossaryFormatIssues,
    Invoke-ToolingGlossaryFormatCheck,
    Get-ForcedMoveItemCount,
    Invoke-ToolingForcedMoveItemCheck,
    Get-ExternalScriptInvocationIssues,
    Invoke-ToolingExternalScriptInvocationCheck,
    Get-SelectObjectPropertySignature,
    Get-PsCustomObjectLiteralSignature,
    Get-MixedSelectObjectStreamIssues,
    Invoke-ToolingMixedSelectObjectStreamCheck,
    Get-CiPortableTempAndHardlinkIssues,
    Invoke-ToolingCiPortableTempAndHardlinkCheck,
    Get-InstallerTransientLockRetryBudgetIssues,
    Invoke-ToolingInstallerRetryBudgetCheck,
    Get-SuiteLauncherMandatoryStageIssues,
    Invoke-ToolingSuiteNonInteractiveStageCheck,
    Get-NativeHelperDuplicationIssues,
    Invoke-ToolingNativeHelpersSingleSourceCheck,
    Get-HardcodedWindowFactsIssues,
    Invoke-ToolingNoHardcodedWindowFactsCheck,
    Get-WpfAddTypeIssues,
    Invoke-ToolingNoWpfAddTypeInToolsCheck,
    Get-WScriptShellShortcutIssues,
    Invoke-ToolingNoWScriptShellShortcutCheck
