#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ToolingWindowVerificationCSharpByName {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $map = [ordered]@{}
    foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown.WindowVerification') -Filter '*.cs' -File | Sort-Object Name) {
        $map[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
    }
    $map
}

function Invoke-ToolingControlNameLookupsCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $pattern = [regex]'Required<[^>]+>\(\s*[A-Za-z_][\w\.]*\s*,\s*"|\.FindName\(\s*"'
    $ceilings = [ordered]@{
        'ValidationReport' = 334
        'ValidationExercises' = 204
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    $counts = foreach ($entry in $ceilings.GetEnumerator()) {
        $count = 0
        foreach ($part in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown.WindowVerification') -File |
                Where-Object { $_.Name -eq "$($entry.Key).cs" -or $_.Name -like "$($entry.Key).*.cs" }) {
            $count += $pattern.Matches([System.IO.File]::ReadAllText($part.FullName)).Count
        }
        if ($count -gt $entry.Value) {
            $failures.Add("$($entry.Key) 按名取控件 $count 处，超过上限 $($entry.Value)：新探针写进窗口的场景 partial")
        }
        elseif ($count -lt $entry.Value) {
            $failures.Add("$($entry.Key) 按名取控件已降到 $count 处：把上限从 $($entry.Value) 改成 $count")
        }
        "$($entry.Key)=$count"
    }
    $detail = if ($failures.Count -eq 0) { $counts -join '; ' } else { $failures -join ' | ' }
    [pscustomobject]@{ Passed = ($failures.Count -eq 0); Detail = $detail }
}

# 非空 ReminderCenterWindow 在 OnClosing 中会拦截普通 Close()，验证代码在 finally 中必须调用 ForceClose()。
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

function Invoke-ToolingReminderCenterFinallyForceCloseCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $WindowVerificationCSharp
    )
    if ($null -eq $WindowVerificationCSharp) {
        $WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $RepositoryRoot
    }
    $leaks = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName $WindowVerificationCSharp)
    $syntheticBad = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName ([ordered]@{
        'SyntheticLeak.cs' = "class C { void M() { var w = new ReminderCenterWindow(); w.AddEntry(x); try { w.Show(); } finally { w.Close(); } } }"
    }))
    $syntheticGood = @(Get-ReminderCenterFinallyCloseLeaks -CSharpByName ([ordered]@{
        'SyntheticSafe.cs' = "class C { void M() { var w = new ReminderCenterWindow(); w.AddEntry(x); try { w.Show(); } finally { w.ForceClose(); } } }"
    }))
    $selfTestOk = ($syntheticBad.Count -eq 1 -and $syntheticGood.Count -eq 0)
    $passed = ($leaks.Count -eq 0 -and $selfTestOk)
    $detail = if (-not $selfTestOk) {
        "自测失配：bad=$($syntheticBad.Count), good=$($syntheticGood.Count)"
    } elseif ($leaks.Count -eq 0) {
        "扫描 $($WindowVerificationCSharp.Count) 个窗口验证源码文件，非空 ReminderCenterWindow 的 finally 收尾均使用 ForceClose()（含正反例自测）"
    } else {
        $leaks -join ' | '
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

# 无外挂 UIA 客户端的 CI 机上调用 AutomationPeer.GetLabeledBy() 前必须先对标签与目标分别调用 CreatePeerForElement。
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

function Invoke-ToolingLabeledByPeerMaterializedCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $WindowVerificationCSharp
    )
    if ($null -eq $WindowVerificationCSharp) {
        $WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $RepositoryRoot
    }
    $leaks = @(Get-UnmaterializedLabeledByLeaks -CSharpByName $WindowVerificationCSharp)
    $bad = @(Get-UnmaterializedLabeledByLeaks -CSharpByName ([ordered]@{
        'SyntheticBad.cs' = 'class C { void M() { var p = UIElementAutomationPeer.CreatePeerForElement(target)?.GetLabeledBy(); } }'
    }))
    $good = @(Get-UnmaterializedLabeledByLeaks -CSharpByName ([ordered]@{
        'SyntheticGood.cs' = 'class C { void M() { var lp = FrameworkElementAutomationPeer.CreatePeerForElement(label); var p = FrameworkElementAutomationPeer.CreatePeerForElement(target)?.GetLabeledBy(); } }'
    }))
    $selfTestOk = ($bad.Count -eq 1 -and $good.Count -eq 0)
    $passed = ($selfTestOk -and $leaks.Count -eq 0)
    $detail = if (-not $selfTestOk) {
        "自测失配：bad=$($bad.Count), good=$($good.Count)"
    } elseif ($leaks.Count -eq 0) {
        "扫描 $($WindowVerificationCSharp.Count) 个窗口验证源码文件，所有 AutomationPeer.GetLabeledBy() 前均已分别构建标签与目标 peer（含正反例自测）"
    } else {
        $leaks -join ' | '
    }
    [pscustomobject]@{ Passed = $passed; Detail = $detail }
}

# 纯 C# 构造 System.Windows.Shapes.Path 矢量图标时必须显式声明 Stretch 或 Width+Height。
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

function Invoke-ToolingCSharpPathIconBoundsCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'missing-bounds'; Leaks = 1; Code = "class C { private static Path F() => new Path { Data = g, StrokeThickness = 1.5 }; }" },
            @{ Name = 'unrelated-following-grid-size'; Leaks = 1; Code = "class C { private static Grid F() { var p = new Path { Data = g }; var box = new Grid { Width = 16, Height = 16 }; return box; } }" },
            @{ Name = 'has-stretch'; Leaks = 0; Code = "class C { private static Path F() => new Path { Stretch = Stretch.Uniform, Data = g }; }" },
            @{ Name = 'has-width-height'; Leaks = 0; Code = "class C { private static Path F() => new System.Windows.Shapes.Path { Width = 20, Height = 20, Data = g }; }" },
            @{ Name = 'assigned-after-init'; Leaks = 0; Code = "class C { private static Path F() { var p = new Path { Data = g }; p.Width = 14; p.Height = 14; return p; } }" },
            @{ Name = 'system-io-path'; Leaks = 0; Code = "class C { private static string F() => System.IO.Path.Combine(""a"", ""b""); }" }
        )) {
        $caseLeaks = @((Get-UnboundedCodePathIconLeaks -CodeByName @{ 'Case.cs' = $case.Code }).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks") }
    }
    $knownExemptions = [System.Collections.Generic.HashSet[string]]::new(
        [string[]] @('FloatingWindow.xaml.cs:CreateAddNoteToggleContent'),
        [System.StringComparer]::Ordinal)
    $scan = Get-UnboundedCodePathIconLeaks -CodeByName $CodeByName
    $actualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($scan.Leaks), [System.StringComparer]::Ordinal)
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($leak in $scan.Leaks) {
        if (-not $knownExemptions.Contains($leak)) {
            $failures.Add("$leak 构造了带 Data 的 Path 却未声明 Stretch 或 Width+Height，会在较大容器中缩到左上角")
        }
    }
    foreach ($exempt in $knownExemptions) {
        if (-not $actualSet.Contains($exempt)) {
            $failures.Add("豁免项 $exempt 已补齐显式尺寸或 Stretch：请从 codePathIconKnownExemptions 移除以收紧棘轮")
        }
    }
    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "检查 $($scan.CheckedPaths) 处 C# Path 图标初始化（存量豁免 $($knownExemptions.Count) 项）；自检 6 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 剥离 C# 单行/多行注释，同时保留普通与逐字字符串字面量（避免误截断 "https://..."）。
function Remove-CSharpComments {
    param([AllowEmptyString()] [string] $Source)
    if ([string]::IsNullOrEmpty($Source)) { return '' }
    $pattern = '(?s)@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|//[^\r\n]*|/\*.*?\*/'
    return [regex]::Replace($Source, $pattern, {
        param($m)
        $val = $m.Value
        if ($val.StartsWith('//') -or $val.StartsWith('/*')) { return '' }
        return $val
    })
}

# 静态防假绿门禁 1：核对全部 WindowVerification 场景事实声明与 FactRegistry 1:1 对齐、零孤儿场景、零重复名、
# 精确匹配单锚点 ExpectedFactCount 与 CONTEXT.md，并禁止 Program.cs 回退硬编码事实或 5/6 分片死分支。
function Get-FactRegistryParityIssues {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $WindowVerificationCSharp,
        [AllowEmptyString()] [string] $ContextMarkdown = ''
    )

    $issues = [System.Collections.Generic.List[string]]::new()
    if (-not $WindowVerificationCSharp.Contains('FactRegistry.cs')) {
        $issues.Add('缺少 src/MinminCountdown.WindowVerification/FactRegistry.cs')
        return [pscustomobject]@{ Issues = @($issues); ExpectedCount = 0; ActualFactCount = 0; RegisteredScenarios = 0; FactNames = @() }
    }

    $registrySource = Remove-CSharpComments -Source ([string] $WindowVerificationCSharp['FactRegistry.cs'])
    $expectedMatch = [regex]::Match($registrySource, '\bExpectedFactCount\s*=\s*(?<count>\d+)\s*;')
    if (-not $expectedMatch.Success) {
        $issues.Add('FactRegistry.cs 缺少 ExpectedFactCount 常量锚点')
        return [pscustomobject]@{ Issues = @($issues); ExpectedCount = 0; ActualFactCount = 0; RegisteredScenarios = 0; FactNames = @() }
    }
    $expectedCount = [int] $expectedMatch.Groups['count'].Value

    # 禁止 5 分片或 6 分片死分支回退
    foreach ($checkFile in @('FactRegistry.cs', 'Program.cs')) {
        if ($WindowVerificationCSharp.Contains($checkFile)) {
            $src = Remove-CSharpComments -Source ([string] $WindowVerificationCSharp[$checkFile])
            if ($src -match '\bshardTotal\s*==\s*[56]\b') {
                $issues.Add("$checkFile 重新出现了已清理的 5/6 分片死分支（shardTotal == 5/6）")
            }
        }
    }

    # 禁止 Program.cs 重新硬编码事实常量或旧分片调度器
    if ($WindowVerificationCSharp.Contains('Program.cs')) {
        $programSrc = Remove-CSharpComments -Source ([string] $WindowVerificationCSharp['Program.cs'])
        if ($programSrc -match '\bconst\s+string\s+\w*(?:FactName|FactMeaning)\s*=') {
            $issues.Add('Program.cs 不得重新硬编码 *FactName / *FactMeaning 常量，应就地声明在各自场景类并经 FactRegistry 汇聚')
        }
        if ($programSrc -match '\b(?:FactRegistration|SelectShardFacts)\b') {
            $issues.Add('Program.cs 不得恢复旧 FactRegistration / SelectShardFacts 分片逻辑')
        }
    }

    # 解析 FactRegistry.cs 中注册的全部 ..<Scenario>.Facts 列表
    $registeredScenarios = [System.Collections.Generic.List[string]]::new()
    $registeredSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($spreadMatch in [regex]::Matches($registrySource, '\.\.\s*(?<cls>[A-Za-z_]\w*)\s*\.\s*Facts\b')) {
        $clsName = $spreadMatch.Groups['cls'].Value
        if (-not $registeredSet.Add($clsName)) {
            $issues.Add("FactRegistry.cs 重复注册了场景 $clsName.Facts")
        }
        else {
            $registeredScenarios.Add($clsName)
        }
    }

    # 扫描全部 WindowVerification 源码中声明了 Facts / FactDescriptor.Single / FactDescriptor.Split 的场景类
    $declaredByClass = [ordered]@{}
    $classDeclRegex = [regex]'(?m)^\s*(?:internal|public)\s+static\s+(?:partial\s+)?class\s+(?<cls>[A-Za-z_]\w*)\b'
    $constStringRegex = [regex]'(?s)(?:internal|private|public)\s+const\s+string\s+(?<name>[A-Za-z_]\w*)\s*=\s*(?<rhs>[^;]+);'
    $descriptorCallRegex = [regex]'(?s)FactDescriptor\s*\.\s*(?<kind>Single|Split)\s*\(\s*(?<firstArg>"[^"]+"|[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)?)'

    foreach ($entry in $WindowVerificationCSharp.GetEnumerator()) {
        $fileName = [string] $entry.Key
        if ($fileName -ceq 'FactRegistry.cs') { continue }
        $source = Remove-CSharpComments -Source ([string] $entry.Value)
        $hasFactsProp = $source -match '\bIReadOnlyList\s*<\s*FactDescriptor\s*>\s+Facts\b'
        $descriptorMatches = @($descriptorCallRegex.Matches($source))
        if (-not $hasFactsProp -and $descriptorMatches.Count -eq 0) { continue }

        $clsMatch = $classDeclRegex.Match($source)
        if (-not $clsMatch.Success) {
            $issues.Add("$fileName 声明了 FactDescriptor 但无法识别 static class 名称")
            continue
        }
        $clsName = $clsMatch.Groups['cls'].Value
        if (-not $hasFactsProp) {
            $issues.Add("$fileName ($clsName) 使用了 FactDescriptor 但未声明 IReadOnlyList<FactDescriptor> Facts")
        }
        if ($descriptorMatches.Count -eq 0) {
            $issues.Add("$fileName ($clsName) 声明了 Facts 但不包含任何 FactDescriptor.Single/Split 条目")
        }

        $localConsts = @{}
        foreach ($cm in $constStringRegex.Matches($source)) {
            $rhs = $cm.Groups['rhs'].Value.Trim()
            $literalParts = @([regex]::Matches($rhs, '"(?<val>(?:\\.|[^"\\])*)"') | ForEach-Object { $_.Groups['val'].Value })
            if ($literalParts.Count -gt 0) {
                $localConsts[$cm.Groups['name'].Value] = ($literalParts -join '')
            }
        }

        $factNamesInClass = [System.Collections.Generic.List[string]]::new()
        foreach ($dm in $descriptorMatches) {
            $rawArg = $dm.Groups['firstArg'].Value.Trim()
            if ($rawArg.StartsWith('"') -and $rawArg.EndsWith('"')) {
                $factNamesInClass.Add($rawArg.Substring(1, $rawArg.Length - 2))
            }
            elseif ($localConsts.ContainsKey($rawArg)) {
                $factNamesInClass.Add([string] $localConsts[$rawArg])
            }
            else {
                $issues.Add("$fileName ($clsName) 的 FactDescriptor.$($dm.Groups['kind'].Value) 首位参数 '$rawArg' 无法解析为确定事实名常量")
            }
        }

        if ($declaredByClass.Contains($clsName)) {
            $issues.Add("重复的场景类 Facts 声明：$clsName ($fileName)")
        }
        else {
            $declaredByClass[$clsName] = [pscustomobject]@{
                FileName = $fileName
                FactNames = @($factNamesInClass)
            }
        }
    }

    # 1-to-1 双向校验：零孤儿场景、零缺失场景
    foreach ($clsName in $declaredByClass.Keys) {
        if (-not $registeredSet.Contains($clsName)) {
            $issues.Add("孤儿场景未注册到 FactRegistry.cs：$clsName ($($declaredByClass[$clsName].FileName))")
        }
    }
    foreach ($clsName in $registeredScenarios) {
        if (-not $declaredByClass.Contains($clsName)) {
            $issues.Add("FactRegistry.cs 引用了未声明 Facts 的场景：$clsName")
        }
    }

    # 汇总全部事实名，检查零重复与总数 == ExpectedFactCount
    $allFactNames = [System.Collections.Generic.List[string]]::new()
    $seenFactNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($clsName in $registeredScenarios) {
        if (-not $declaredByClass.Contains($clsName)) { continue }
        foreach ($fn in $declaredByClass[$clsName].FactNames) {
            $allFactNames.Add($fn)
            if (-not $seenFactNames.Add($fn)) {
                $issues.Add("存在重复的验证事实名称：$fn（$clsName）")
            }
        }
    }

    if ($allFactNames.Count -ne $expectedCount) {
        $issues.Add("静态扫描到的独立验证事实总数（$($allFactNames.Count)）与 FactRegistry.ExpectedFactCount（$expectedCount）不一致")
    }

    # 校验 CONTEXT.md 中的事实总数锚点同步
    if (-not [string]::IsNullOrWhiteSpace($ContextMarkdown)) {
        $contextMatch = [regex]::Match($ContextMarkdown, '精确\s*(?<count>\d+)\s*条独立窗口事实')
        if (-not $contextMatch.Success) {
            $issues.Add('CONTEXT.md 缺少「精确 N 条独立窗口事实」锚点说明')
        }
        elseif ([int] $contextMatch.Groups['count'].Value -ne $expectedCount) {
            $issues.Add("CONTEXT.md 事实总数（$($contextMatch.Groups['count'].Value)）与 FactRegistry.ExpectedFactCount（$expectedCount）不一致")
        }
    }

    [pscustomobject]@{
        Issues = @($issues)
        ExpectedCount = $expectedCount
        ActualFactCount = $allFactNames.Count
        RegisteredScenarios = $registeredScenarios.Count
        FactNames = @($allFactNames)
    }
}

function Invoke-ToolingFactRegistryParityCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $WindowVerificationCSharp
    )

    if ($null -eq $WindowVerificationCSharp) {
        $WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $RepositoryRoot
    }

    $validRegistry = @"
internal static class FactRegistry
{
    internal const int ExpectedFactCount = 3;
    private static void Build() { var x = new[] { ..AlphaScenario.Facts, ..BetaScenario.Facts }; }
}
"@
    $validAlpha = @"
internal static class AlphaScenario
{
    internal const string FirstFactName = "AlphaOne";
    internal const string SecondFactName = "AlphaTwo";
    internal static IReadOnlyList<FactDescriptor> Facts { get; } = [
        FactDescriptor.Single(FirstFactName, "一", Run),
        FactDescriptor.Single(SecondFactName, "二", Run)
    ];
}
"@
    $validBeta = @"
internal static class BetaScenario
{
    internal const string FactName = "BetaOne";
    internal static IReadOnlyList<FactDescriptor> Facts { get; } = [
        FactDescriptor.Split(FactName, "三", Run, 1000, [])
    ];
}
"@
    $validProgram = 'internal static class Program { static int Main(string[] args) => 0; }'
    $validContext = '默认 `MinminCountdown.WindowVerification` 产出精确 3 条独立窗口事实。'

    $selfTestCases = @(
        @{
            Name = 'valid-registry'
            ExpectZero = $true
            Files = @{ 'FactRegistry.cs' = $validRegistry; 'Program.cs' = $validProgram; 'AlphaScenario.cs' = $validAlpha; 'BetaScenario.cs' = $validBeta }
            Context = $validContext
        },
        @{
            Name = 'unregistered-orphan-scenario'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
                'OrphanScenario.cs' = 'internal static class OrphanScenario { internal const string FactName = "Orphan"; internal static IReadOnlyList<FactDescriptor> Facts { get; } = [ FactDescriptor.Single(FactName, "孤儿", Run) ]; }'
            }
            Context = $validContext
        },
        @{
            Name = 'missing-registered-scenario'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry.Replace('..BetaScenario.Facts', '..BetaScenario.Facts, ..GhostScenario.Facts')
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
            }
            Context = $validContext
        },
        @{
            Name = 'fact-count-mismatch'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry.Replace('ExpectedFactCount = 3;', 'ExpectedFactCount = 4;')
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
            }
            Context = $validContext.Replace('3 条', '4 条')
        },
        @{
            Name = 'duplicate-fact-name'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta.Replace('"BetaOne"', '"AlphaOne"')
            }
            Context = $validContext
        },
        @{
            Name = 'program-hardcoded-fact-regression'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry
                'Program.cs' = 'internal static class Program { internal const string OldFactName = "Legacy"; }'
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
            }
            Context = $validContext
        },
        @{
            Name = 'commented-out-registry-spread'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = $validRegistry.Replace('..BetaScenario.Facts', '// ..BetaScenario.Facts')
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
            }
            Context = $validContext
        },
        @{
            Name = 'dead-5-6-shard-branch-regression'
            ExpectZero = $false
            Files = @{
                'FactRegistry.cs' = ($validRegistry + "`nclass Dummy { void M(int shardTotal) { if (shardTotal == 5) {} } }")
                'Program.cs' = $validProgram
                'AlphaScenario.cs' = $validAlpha
                'BetaScenario.cs' = $validBeta
            }
            Context = $validContext
        }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $selfTestCases) {
        $caseScan = Get-FactRegistryParityIssues -WindowVerificationCSharp $case.Files -ContextMarkdown $case.Context
        $caseIssues = @($caseScan.Issues)
        if ($case.ExpectZero -and $caseIssues.Count -ne 0) {
            $selfTestFailures.Add("self-test $($case.Name): expected 0 issues, got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
        elseif (-not $case.ExpectZero -and $caseIssues.Count -eq 0) {
            $selfTestFailures.Add("self-test $($case.Name): expected >=1 issue, got 0")
        }
    }

    $contextText = [System.IO.File]::ReadAllText((Join-Path $RepositoryRoot 'CONTEXT.md'))
    $scan = Get-FactRegistryParityIssues -WindowVerificationCSharp $WindowVerificationCSharp -ContextMarkdown $contextText
    $problems = @($selfTestFailures) + @($scan.Issues)
    $detail = if ($problems.Count -eq 0) {
        "FactRegistry 与 $($scan.RegisteredScenarios) 个场景类 1:1 匹配全部 $($scan.ActualFactCount) 条独立事实（锚点=$($scan.ExpectedCount)，无孤儿场景、无重复名、无 Program.cs 硬编码事实与 5/6 分片死分支）；自检 $($selfTestCases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止非 MainWindow 产品源码引用 MainWindow 静态成员（如 MainWindow.LoadImage / MainWindow.TagChipMaxWidth），
# 防止底层控件、海岸装饰与悬浮窗重新长出向管理窗口的反向耦合（#424）。
function Get-MainWindowStaticReferenceLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName)
    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $staticRefPattern = [regex]'\bMainWindow\s*\.\s*(?<member>[A-Za-z_]\w*)'
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        if ($fileName -ieq 'MainWindow.xaml.cs' -or $fileName -ilike 'MainWindow.*.cs') { continue }
        $checkedFiles++
        $raw = [string]$entry.Value
        if (-not $raw.Contains('MainWindow')) { continue }
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })
        foreach ($match in $staticRefPattern.Matches($masked)) {
            $lineNumber = ($masked.Substring(0, $match.Index) -split "`n").Count
            $member = $match.Groups['member'].Value
            $leaks.Add("${fileName}:${lineNumber} 禁止在非 MainWindow 源码中引用 MainWindow.${member}（请改用共享模块）")
        }
    }

    [pscustomobject]@{ Leaks = @($leaks); CheckedFiles = $checkedFiles }
}

function Invoke-ToolingNoMainWindowStaticRefsCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'call-load-image'; Leaks = 1; Code = @{ 'FloatingWindow.Dusk.cs' = 'class F { object M(string p) => MainWindow.LoadImage(p); }' } },
            @{ Name = 'read-tag-chip-max-width'; Leaks = 1; Code = @{ 'TagSelectorControl.cs' = 'class T { double W => MainWindow.TagChipMaxWidth; }' } },
            @{ Name = 'mainwindow-self-allowed'; Leaks = 0; Code = @{ 'MainWindow.xaml.cs' = 'class MainWindow { static void H() {} void M() => MainWindow.H(); }' } },
            @{ Name = 'mainwindow-partial-allowed'; Leaks = 0; Code = @{ 'MainWindow.Helpers.cs' = 'partial class MainWindow { void M() => MainWindow.H(); }' } },
            @{ Name = 'instance-and-trivia-allowed'; Leaks = 0; Code = @{ 'App.xaml.cs' = 'class App { /* MainWindow.LoadImage */ MainWindow? _w; string S = "MainWindow.TagChipMaxWidth"; void M(object o) { if (o is MainWindow m) _w = m; } }' } },
            @{ Name = 'shared-loader-clean'; Leaks = 0; Code = @{ 'MainCoast.cs' = 'class C { object M(string p) => SharedBitmapLoader.Load(p); }' } }
        )) {
        $caseLeaks = @((Get-MainWindowStaticReferenceLeaks -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }
    $scan = Get-MainWindowStaticReferenceLeaks -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个非 MainWindow 产品源码文件，对 MainWindow 静态成员引用归零；自检 6 例通过"
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 锁定 src/MinminCountdown.WindowVerification/ 内视觉树查找辅助（Required<T>、FindByAutomationId、
# VisualDescendants<T> 等）与 App.OnStartup 解除反射的唯一定义上限（<= 1），并强制全项目统一
# 使用规范命名空间 MinminCountdown.WindowVerification（#423）。
function Get-WindowVerificationHelperDuplicationIssues {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $WindowVerificationCSharp)

    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $requiredDeclPattern = [regex]'\b(?:private|internal|public)\s+static\s+\S+\s+(?:Required|RequiredByName|RequiredElement)\s*<[^>]+>\s*\('
    $automationIdDeclPattern = [regex]'\b(?:private|internal|public)\s+static\s+[^\r\n(=;{}]*\b(?:Find\w*|TryFind\w*|By|Element\w*)AutomationId\s*(?:<[^>]+>)?\s*\('
    $exactFindByAutomationIdPattern = [regex]'\b(?:private|internal|public)\s+static\s+[^\r\n(=;{}]*\bFindByAutomationId\s*<[^>]+>\s*\('
    $descendantsDeclPattern = [regex]'\b(?:private|internal|public)\s+static\s+[^\r\n(=;{}]*\b\w*Descendants\s*<[^>]+>\s*\('
    $exactVisualDescendantsPattern = [regex]'\b(?:private|internal|public)\s+static\s+[^\r\n(=;{}]*\bVisualDescendants\s*<[^>]+>\s*\('
    $appCtorPattern = [regex]'\bnew\s+App\s*\('
    $onStartupReflectPattern = [regex]'typeof\s*\(\s*App\s*\)\s*\.\s*GetMethod\s*\(\s*"OnStartup"'
    $namespaceDeclPattern = [regex]'(?m)^namespace\s+(?<ns>[A-Za-z_][\w\.]*)\s*[;{]'

    $issues = [System.Collections.Generic.List[string]]::new()
    $requiredCount = 0
    $findByAutomationIdCount = 0
    $visualDescendantsCount = 0
    $appUnbindCount = 0

    if (-not $WindowVerificationCSharp.Contains('VisualTreeLookup.cs')) {
        $issues.Add('缺少共享视觉树查找模块 src/MinminCountdown.WindowVerification/VisualTreeLookup.cs')
    }
    if (-not $WindowVerificationCSharp.Contains('ApplicationValidation.cs')) {
        $issues.Add('缺少共享验证宿主模块 src/MinminCountdown.WindowVerification/ApplicationValidation.cs')
    }

    foreach ($entry in $WindowVerificationCSharp.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $raw = [string]$entry.Value
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })
        $noComments = Remove-CSharpComments -Source $raw

        # 1. 统一规范命名空间校验
        foreach ($nsMatch in $namespaceDeclPattern.Matches($masked)) {
            $ns = $nsMatch.Groups['ns'].Value
            if ($ns -cne 'MinminCountdown.WindowVerification') {
                $lineNumber = ($masked.Substring(0, $nsMatch.Index) -split "`n").Count
                $issues.Add("${fileName}:${lineNumber} 必须使用规范命名空间 MinminCountdown.WindowVerification（实际：$ns）")
            }
        }

        # 2. Required<T> / RequiredByName<T> / RequiredElement<T>
        foreach ($m in $requiredDeclPattern.Matches($masked)) {
            $requiredCount++
            if ($fileName -cne 'VisualTreeLookup.cs') {
                $lineNumber = ($masked.Substring(0, $m.Index) -split "`n").Count
                $issues.Add("${fileName}:${lineNumber} 禁止在 VisualTreeLookup.cs 之外重复定义 Required<T> 类控件查找辅助")
            }
        }

        # 3. FindByAutomationId / ByAutomationId / ElementByAutomationId 等
        foreach ($m in $exactFindByAutomationIdPattern.Matches($masked)) {
            $findByAutomationIdCount++
        }
        foreach ($m in $automationIdDeclPattern.Matches($masked)) {
            if ($fileName -cne 'VisualTreeLookup.cs') {
                $lineNumber = ($masked.Substring(0, $m.Index) -split "`n").Count
                $issues.Add("${fileName}:${lineNumber} 禁止在 VisualTreeLookup.cs 之外重复定义 AutomationId 查找辅助")
            }
        }

        # 4. VisualDescendants<T> / Descendants<T> / LogicalDescendants<T> 等
        foreach ($m in $exactVisualDescendantsPattern.Matches($masked)) {
            $visualDescendantsCount++
        }
        foreach ($m in $descendantsDeclPattern.Matches($masked)) {
            if ($fileName -cne 'VisualTreeLookup.cs') {
                $lineNumber = ($masked.Substring(0, $m.Index) -split "`n").Count
                $issues.Add("${fileName}:${lineNumber} 禁止在 VisualTreeLookup.cs 之外重复定义 *Descendants<T> 树遍历辅助")
            }
        }

        # 5. App 构造与 OnStartup 解除反射唯一归口 ApplicationValidation.cs
        $appHits = @($appCtorPattern.Matches($masked))
        $startupHits = @($onStartupReflectPattern.Matches($noComments))
        if ($fileName -ceq 'ApplicationValidation.cs') {
            $appUnbindCount += $startupHits.Count
            if ($appHits.Count -gt 1) {
                $issues.Add("${fileName} 只能包含一处 new App() 验证宿主构造（实际：$($appHits.Count)）")
            }
        }
        else {
            foreach ($m in $appHits) {
                $lineNumber = ($masked.Substring(0, $m.Index) -split "`n").Count
                $issues.Add("${fileName}:${lineNumber} 禁止在 ApplicationValidation.cs 之外直接构造 new App()，请调用 ApplicationValidation.InitializeValidationApp()")
            }
            foreach ($m in $startupHits) {
                $appUnbindCount++
                $issues.Add("${fileName} 禁止在 ApplicationValidation.cs 之外重复反射解除 App.OnStartup")
            }
        }
    }

    if ($requiredCount -ne 1) {
        $issues.Add("WindowVerification 中 Required<T> 定义数必须恰好为 1（实际：$requiredCount）")
    }
    if ($findByAutomationIdCount -ne 1) {
        $issues.Add("WindowVerification 中 FindByAutomationId<T> 定义数必须恰好为 1（实际：$findByAutomationIdCount）")
    }
    if ($visualDescendantsCount -ne 1) {
        $issues.Add("WindowVerification 中 VisualDescendants<T> 定义数必须恰好为 1（实际：$visualDescendantsCount）")
    }
    if ($appUnbindCount -ne 1) {
        $issues.Add("WindowVerification 中 App.OnStartup 解除反射定义数必须恰好为 1（实际：$appUnbindCount）")
    }

    [pscustomobject]@{
        Issues = @($issues)
        RequiredCount = $requiredCount
        FindByAutomationIdCount = $findByAutomationIdCount
        VisualDescendantsCount = $visualDescendantsCount
        AppUnbindCount = $appUnbindCount
        CheckedFiles = $WindowVerificationCSharp.Count
    }
}

function Invoke-ToolingWindowVerificationHelperDedupCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $WindowVerificationCSharp
    )
    if ($null -eq $WindowVerificationCSharp) {
        $WindowVerificationCSharp = Get-ToolingWindowVerificationCSharpByName -RepositoryRoot $RepositoryRoot
    }

    $validLookup = @'
namespace MinminCountdown.WindowVerification;
internal static class VisualTreeLookup
{
    internal static T Required<T>(FrameworkElement root, string name) where T : class => null!;
    internal static T FindByAutomationId<T>(DependencyObject root, string automationId) where T : DependencyObject => null!;
    internal static IEnumerable<T> VisualDescendants<T>(DependencyObject root, bool includeSelf = false) where T : DependencyObject { yield break; }
}
'@
    $validAppHost = @'
namespace MinminCountdown.WindowVerification;
internal static class ApplicationValidation
{
    internal static App InitializeValidationApp()
    {
        var app = new App();
        var m = typeof(App).GetMethod("OnStartup", BindingFlags.Instance | BindingFlags.NonPublic);
        return app;
    }
}
'@
    $validScenario = @'
namespace MinminCountdown.WindowVerification;
internal static class SampleScenario
{
    // Comments mentioning private static T Required<T>(FrameworkElement r, string n) must be ignored.
    private const string Doc = "private static T FindByAutomationId<T>(DependencyObject r, string id)";
    internal static void Run(FrameworkElement root) { _ = Required<Button>(root, "Ok"); }
}
'@

    $selfTestCases = @(
        @{
            Name = 'clean-canonical-tree'
            ExpectZero = $true
            Files = [ordered]@{ 'VisualTreeLookup.cs' = $validLookup; 'ApplicationValidation.cs' = $validAppHost; 'SampleScenario.cs' = $validScenario }
        },
        @{
            Name = 'duplicate-required-in-scenario'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static T Required<T>(FrameworkElement r, string n) where T : class => null!; }"
            }
        },
        @{
            Name = 'duplicate-required-by-name-in-scenario'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static T RequiredByName<T>(FrameworkElement r, string n) where T : class => null!; }"
            }
        },
        @{
            Name = 'duplicate-find-by-automation-id'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static T FindByAutomationId<T>(DependencyObject r, string id) where T : DependencyObject => null!; }"
            }
        },
        @{
            Name = 'duplicate-by-automation-id-alias'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static T ByAutomationId<T>(DependencyObject r, string id) where T : DependencyObject => null!; }"
            }
        },
        @{
            Name = 'duplicate-visual-descendants'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static IEnumerable<T> VisualDescendants<T>(DependencyObject r) where T : DependencyObject { yield break; } }"
            }
        },
        @{
            Name = 'duplicate-logical-descendants'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'BadScenario.cs' = "namespace MinminCountdown.WindowVerification;`nclass S { private static IEnumerable<T> LogicalDescendants<T>(DependencyObject r) where T : DependencyObject { yield break; } }"
            }
        },
        @{
            Name = 'duplicate-app-startup-unbind'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'RogueHarness.cs' = "namespace MinminCountdown.WindowVerification;`nclass H { void M() { var a = new App(); var m = typeof(App).GetMethod(`"OnStartup`"); } }"
            }
        },
        @{
            Name = 'non-canonical-namespace'
            ExpectZero = $false
            Files = [ordered]@{
                'VisualTreeLookup.cs' = $validLookup
                'ApplicationValidation.cs' = $validAppHost
                'LegacyNsScenario.cs' = "namespace MinminCountdown;`nclass S {}"
            }
        },
        @{
            Name = 'missing-visual-tree-lookup'
            ExpectZero = $false
            Files = [ordered]@{
                'ApplicationValidation.cs' = $validAppHost
                'SampleScenario.cs' = $validScenario
            }
        }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $selfTestCases) {
        $caseScan = Get-WindowVerificationHelperDuplicationIssues -WindowVerificationCSharp $case.Files
        $caseIssues = @($caseScan.Issues)
        if ($case.ExpectZero -and $caseIssues.Count -ne 0) {
            $selfTestFailures.Add("self-test $($case.Name): expected 0 issues, got $($caseIssues.Count) ($($caseIssues -join '; '))")
        }
        elseif (-not $case.ExpectZero -and $caseIssues.Count -eq 0) {
            $selfTestFailures.Add("self-test $($case.Name): expected >=1 issue, got 0")
        }
    }

    $scan = Get-WindowVerificationHelperDuplicationIssues -WindowVerificationCSharp $WindowVerificationCSharp
    $problems = @($selfTestFailures) + @($scan.Issues)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个窗口验证源码文件：Required<T>=$($scan.RequiredCount)、FindByAutomationId<T>=$($scan.FindByAutomationIdCount)、VisualDescendants<T>=$($scan.VisualDescendantsCount)、App.OnStartup 解除=$($scan.AppUnbindCount)，全项目统一 MinminCountdown.WindowVerification 命名空间；自检 $($selfTestCases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止在 src/MinminCountdown/ 中新增裸 [DllImport] / [LibraryImport] 声明，统一收口到 NativeMethods.txt (CsWin32)；
# 仅保留 ColorEmojiRendering.cs 底层 DirectWrite/D2D/OLE32 COM 工厂创建的三处显式白名单（#425）。
function Get-RawPInvokeLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName,
        [AllowEmptyCollection()] [string[]] $AllowedEntries = @(
            'ColorEmojiRendering.cs:DWriteCreateFactory',
            'ColorEmojiRendering.cs:D2D1CreateFactory',
            'ColorEmojiRendering.cs:CoCreateInstance'
        )
    )
    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $attrPattern = [regex]'\[\s*(?:(?:global::)?(?:System\.Runtime\.InteropServices\.)?)(?<kind>DllImport|LibraryImport)(?:Attribute)?\s*\('
    $methodAfterPattern = [regex]'(?s)\bextern\s+[^\r\n;]*?\b(?<method>[A-Za-z_]\w*)\s*\(|\bpartial\s+[^\r\n;]*?\b(?<method>[A-Za-z_]\w*)\s*\('
    $allowedSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $AllowedEntries, [System.StringComparer]::Ordinal)
    $observedAllowed = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $checkedFiles++
        $raw = [string]$entry.Value
        if (-not ($raw.Contains('DllImport') -or $raw.Contains('LibraryImport'))) { continue }
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })
        foreach ($match in $attrPattern.Matches($masked)) {
            $lineNumber = ($masked.Substring(0, $match.Index) -split "`n").Count
            $kind = $match.Groups['kind'].Value
            $tailLength = [Math]::Min(400, $masked.Length - $match.Index)
            $tail = $masked.Substring($match.Index, $tailLength)
            $methodMatch = $methodAfterPattern.Match($tail)
            $methodName = if ($methodMatch.Success) { $methodMatch.Groups['method'].Value } else { '<unknown>' }
            $allowKey = "${fileName}:${methodName}"
            if ($allowedSet.Contains($allowKey)) {
                [void]$observedAllowed.Add($allowKey)
                continue
            }
            $leaks.Add("${fileName}:${lineNumber} 禁止裸 [${kind}] 声明 ${methodName}，请迁入 src/MinminCountdown/NativeMethods.txt 经 CsWin32 PInvoke 调用")
        }
    }

    foreach ($allowKey in $allowedSet) {
        if (-not $observedAllowed.Contains($allowKey)) {
            $leaks.Add("裸原生调用白名单项 ${allowKey} 已不再存在：请从白名单移除以收紧棘轮")
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedFiles = $checkedFiles
        AllowedHitCount = $observedAllowed.Count
    }
}

function Invoke-ToolingNoRawPInvokeCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }

    $allowlistedEmoji = @'
class ColorEmojiEngine {
    [DllImport("dwrite.dll", ExactSpelling = true)]
    private static extern int DWriteCreateFactory(int t, in Guid iid, out nint f);
    [DllImport("d2d1.dll", ExactSpelling = true)]
    private static extern int D2D1CreateFactory(int t, in Guid iid, nint o, out nint f);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid c, nint o, uint ctx, in Guid iid, out nint p);
}
'@
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'raw-dllimport-user32'; Leaks = 1; Code = @{ 'ColorEmojiRendering.cs' = $allowlistedEmoji; 'ReminderRulesEditorWindow.cs' = 'class W { [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i); }' } },
            @{ Name = 'raw-libraryimport'; Leaks = 1; Code = @{ 'ColorEmojiRendering.cs' = $allowlistedEmoji; 'Foo.cs' = 'partial class F { [LibraryImport("user32.dll")] private static partial int SetWindowLong(IntPtr h, int i, int v); }' } },
            @{ Name = 'fully-qualified-dllimport'; Leaks = 1; Code = @{ 'ColorEmojiRendering.cs' = $allowlistedEmoji; 'Bar.cs' = 'class B { [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetTickCount(); }' } },
            @{ Name = 'unlisted-method-in-allowlisted-file'; Leaks = 1; Code = @{ 'ColorEmojiRendering.cs' = ($allowlistedEmoji + "`nclass Extra { [DllImport(""user32.dll"")] private static extern int MessageBox(nint h); }") } },
            @{ Name = 'comment-and-string-ignored'; Leaks = 0; Code = @{ 'ColorEmojiRendering.cs' = $allowlistedEmoji; 'Doc.cs' = 'class D { /* [DllImport("user32.dll")] */ string S = "[LibraryImport(\"user32.dll\")]"; }' } },
            @{ Name = 'allowlisted-emoji-only-clean'; Leaks = 0; Code = @{ 'ColorEmojiRendering.cs' = $allowlistedEmoji; 'ReminderRulesEditorWindow.cs' = 'class W { void M() { PInvoke.GetWindowLong(default, default); } }' } }
        )) {
        $caseLeaks = @((Get-RawPInvokeLeaks -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }

    $scan = Get-RawPInvokeLeaks -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个产品源码文件，裸 [DllImport]/[LibraryImport] 归零（仅保留 ColorEmojiRendering.cs 底层工厂白名单 $($scan.AllowedHitCount) 项）；自检 6 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止在 ApplicationTheme 声明式局部色板作用域之外散落写入画刷/色板 ResourceDictionary 键
# （如 Resources["...Brush..."] = ...、Resources[role] = ...、resources[wpfUiKey] = ...），
# 统一经 ApplicationTheme.AttachScopedPalette / RegisterSharedScopedPalette / ApplyDayScopedPalette 管理（#425）。
function Get-ScatteredBrushResourceWriteLeaks {
    param(
        [Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName,
        [AllowEmptyCollection()] [string[]] $KnownExemptFiles = @(
            'SharedMenuStyles.cs',
            'FloatingWindow.Dusk.cs',
            'FloatingWindow.Notes.cs',
            'FloatingWindow.xaml.cs'
        )
    )
    $commentMaskPattern = [regex]'@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*''|//[^\r\n]*|/\*[\s\S]*?\*/'
    $aliasDeclPattern = [regex]'(?:\bResourceDictionary\??\s+(?<v>[A-Za-z_]\w*)\b|\b(?:var\s+)?(?<v>[A-Za-z_]\w*)\s*=\s*(?:[A-Za-z_][\w\.\(\)]*\.)?Resources\b)'
    $paletteLiteralPattern = [regex]'(?:Brush|Color)$|^(?:MessageBox(?:Background|Foreground|TopOverlay|Separator)|Button(?:Background|BorderBrush|Foreground)|AccentButton|TextOnAccent|FloatingIndicatorOverlay)'
    $exemptSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $KnownExemptFiles, [System.StringComparer]::Ordinal)
    $observedExempt = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        if ($fileName -ceq 'ApplicationTheme.cs') { continue }
        $checkedFiles++
        $raw = [string]$entry.Value
        if (-not ($raw.Contains('Resources') -or $raw.Contains('ResourceDictionary'))) { continue }
        $masked = $commentMaskPattern.Replace($raw, {
            param($m)
            $val = $m.Value
            if ($val.StartsWith('//') -or $val.StartsWith('/*')) {
                return [regex]::Replace($val, '[^\r\n]', ' ')
            }
            return $val
        })

        $aliases = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($am in $aliasDeclPattern.Matches($masked)) {
            $aliasName = $am.Groups['v'].Value
            if (-not [string]::IsNullOrWhiteSpace($aliasName) -and $aliasName -cne 'Resources') {
                [void]$aliases.Add($aliasName)
            }
        }

        $targetPattern = if ($aliases.Count -gt 0) {
            $escapedAliases = (@($aliases) | ForEach-Object { [regex]::Escape($_) }) -join '|'
            "(?:(?:\b[A-Za-z_][\w\.\?\(\)]*\.)?Resources|\b(?:$escapedAliases))"
        }
        else {
            '(?:\b[A-Za-z_][\w\.\?\(\)]*\.)?Resources'
        }
        $writePattern = [regex]"${targetPattern}\s*\[\s*(?<key>[^\]\r\n]+?)\s*\]\s*=(?![=>])"
        $addPattern = [regex]"${targetPattern}\s*\.\s*Add\s*\(\s*(?<key>[^,\r\n]+?)\s*,"

        $fileHitLines = [System.Collections.Generic.List[string]]::new()
        foreach ($pattern in @($writePattern, $addPattern)) {
            foreach ($wm in $pattern.Matches($masked)) {
                $keyExpr = $wm.Groups['key'].Value.Trim()
                if ($keyExpr -match '^typeof\s*\(' -or $keyExpr -match '^SystemParameters\.') { continue }
                $isBrushOrPaletteWrite = $false
                if ($keyExpr -match '^"(?<lit>[^"]+)"$') {
                    $lit = $Matches['lit']
                    if ($paletteLiteralPattern.IsMatch($lit)) {
                        $isBrushOrPaletteWrite = $true
                    }
                }
                else {
                    $isBrushOrPaletteWrite = $true
                }
                if (-not $isBrushOrPaletteWrite) { continue }
                $lineNumber = ($masked.Substring(0, $wm.Index) -split "`n").Count
                $fileHitLines.Add("${fileName}:${lineNumber} [$keyExpr]")
            }
        }

        if ($fileHitLines.Count -gt 0) {
            if ($exemptSet.Contains($fileName)) {
                [void]$observedExempt.Add($fileName)
            }
            else {
                foreach ($hit in $fileHitLines) {
                    $leaks.Add("${hit} 禁止在 ApplicationTheme 声明式色板作用域外散落写入画刷/色板资源字典")
                }
            }
        }
    }

    foreach ($exemptFile in $exemptSet) {
        if (-not $observedExempt.Contains($exemptFile)) {
            $leaks.Add("散落画刷写入豁免文件 ${exemptFile} 已不再包含散落写入：请从 KnownExemptFiles 移除以收紧棘轮")
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedFiles = $checkedFiles
        ExemptHitCount = $observedExempt.Count
    }
}

function Invoke-ToolingNoScatteredBrushWritesCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'direct-brush-literal'; Leaks = 1; Code = @{ 'MainCoast.cs' = 'class C { void M() { Resources["DangerBrush"] = b; } }' } },
            @{ Name = 'direct-dynamic-role'; Leaks = 1; Code = @{ 'ReminderCoast.cs' = 'class C { void M(Window w, string role) { w.Resources[role] = b; } }' } },
            @{ Name = 'local-resources-alias-chained'; Leaks = 2; Code = @{ 'SettingsRecoveryWindow.cs' = 'class C { void M(Window window) { var resources = window.Resources; resources["ActiveBrush"] = resources["MainActionFocusBrush"] = b; } }' } },
            @{ Name = 'resource-dictionary-param-dynamic'; Leaks = 1; Code = @{ 'ConfirmationDialog.cs' = 'class C { void Apply(ResourceDictionary resources, string wpfUiKey, object v) { resources[wpfUiKey] = v; } }' } },
            @{ Name = 'wpf-ui-palette-literal'; Leaks = 1; Code = @{ 'Dialog.cs' = 'class C { void M(Window d) { d.Resources["MessageBoxBackground"] = b; } }' } },
            @{ Name = 'application-theme-owner-allowed'; Leaks = 0; Code = @{ 'ApplicationTheme.cs' = 'class ApplicationTheme { void M(ResourceDictionary resources, string k) { resources["CanvasBrush"] = b; resources[k] = b; } }' } },
            @{ Name = 'style-and-system-params-allowed'; Leaks = 0; Code = @{ 'ReminderWindow.cs' = 'class W { void M(ScrollViewer s, ContextMenu m) { s.Resources[typeof(ScrollBar)] = st; m.Resources[SystemParameters.MenuPopupAnimationKey] = a; } }' } },
            @{ Name = 'non-brush-layout-and-swatch-allowed'; Leaks = 0; Code = @{ 'MainWindow.xaml.cs' = 'class W { void M(FrameworkElement o) { Resources["CoastValueSize"] = 40d; o.Resources["FilterTagColorSwatch"] = s; } }' } },
            @{ Name = 'commented-write-allowed'; Leaks = 0; Code = @{ 'Clean.cs' = 'class C { void M(Window w) { /* w.Resources["ActiveBrush"] = b; */ // w.Resources[role] = b; } }' } },
            @{ Name = 'declarative-scoped-palette-clean'; Leaks = 0; Code = @{ 'ReminderRulesCoast.cs' = 'class C { static readonly ApplicationTheme.ScopedPaletteMapping[] Map = [new("CanvasBrush", "LavenderMistBrush")]; void M(Window w) => ApplicationTheme.AttachScopedPalette(w, Map); }' } },
            @{ Name = 'direct-resources-add-brush-literal'; Leaks = 1; Code = @{ 'MainCoast.cs' = 'class C { void M() { Resources.Add("DangerBrush", b); } }' } },
            @{ Name = 'alias-resources-add-dynamic'; Leaks = 1; Code = @{ 'ReminderCoast.cs' = 'class C { void M(Window w, string role) { var r = w.Resources; r.Add(role, b); } }' } },
            @{ Name = 'resources-add-style-allowed'; Leaks = 0; Code = @{ 'ReminderWindow.cs' = 'class W { void M(ScrollViewer s) { s.Resources.Add(typeof(ScrollBar), st); } }' } }
        )) {
        $caseLeaks = @((Get-ScatteredBrushResourceWriteLeaks -CodeByName $case.Code -KnownExemptFiles @()).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }

    $scan = Get-ScatteredBrushResourceWriteLeaks -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个非 ApplicationTheme 产品源码文件，五窗散落画刷/色板字典写入归零（存量桥接/悬浮窗棘轮豁免 $($scan.ExemptHitCount) 项）；自检 13 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 校验 src/MinminCountdown/ 中进程级静态事件（SystemEvents.*、SystemParameters.*、CompositionTarget.*、
# ApplicationTheme.PaletteChanged/SystemPreferenceChanged、InputManager.*、CommandManager.*、
# AppDomain.CurrentDomain.*、TaskScheduler.*、UiAccessibility.Announced）以及 LayoutUpdated 订阅 (+=)
# 在同一类型内均具备配对退订 (-=)，并禁止直接订阅无法退订的匿名 lambda/delegate（#427）。
function Get-UnpairedStaticOrLayoutEventLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName)

    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $typeDeclPattern = [regex]'(?:(?<![:,])\b(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|ref|file)\s+(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|ref|file)\s+)*|(?m)^\s*)(?:class|struct|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_]\w*)\b[^;{]*\{'
    $eventOpPattern = [regex]@'
(?x)
(?<event>
    (?:global::)?(?:Microsoft\.Win32\.)?SystemEvents\.[A-Za-z_]\w*
  | (?:global::)?(?:System\.Windows\.)?SystemParameters\.[A-Za-z_]\w*
  | (?:global::)?(?:System\.Windows\.Media\.)?CompositionTarget\.[A-Za-z_]\w*
  | (?:global::)?ApplicationTheme\.(?:PaletteChanged|SystemPreferenceChanged)
  | (?<![A-Za-z0-9_\.])SystemPreferenceChanged\b
  | (?:global::)?(?:System\.Windows\.Input\.)?InputManager\.(?:Current\.)?[A-Za-z_]\w*
  | (?:global::)?(?:System\.Windows\.Input\.)?CommandManager\.[A-Za-z_]\w*
  | (?:global::)?(?:System\.)?AppDomain\.CurrentDomain\.[A-Za-z_]\w*
  | (?:global::)?(?:System\.Threading\.Tasks\.)?TaskScheduler\.[A-Za-z_]\w*
  | (?:global::)?UiAccessibility\.Announced\b
  | (?:(?:\b[A-Za-z_][\w\.\?\(\)]*\s*\.\s*))?LayoutUpdated\b
)
\s*(?<op>\+=|-=)\s*(?<rhs>[^;\r\n]+)
'@
    $lambdaRhsPattern = [regex]'^(?:async\s+)?(?:\([^)]*\)|[A-Za-z_]\w*)\s*=>|^delegate\b'
    $delegateCtorPattern = [regex]'^new\s+[A-Za-z_][\w\.<>,\s]*\(\s*(?<target>[^)]+?)\s*\)$'

    $normalizeEventKey = {
        param([string] $RawEvent)
        $clean = ($RawEvent -replace '\s+', '') -replace '^global::', ''
        if ($clean -match '^(?<receiver>.+)\.LayoutUpdated$') {
            $receiver = $Matches['receiver']
            $receiver = $receiver -replace '^this\.', ''
            $receiver = $receiver -replace '\?$', ''
            $receiver = $receiver -replace '\?\.', '.'
            if ([string]::IsNullOrWhiteSpace($receiver) -or $receiver -ceq 'this') {
                return 'LayoutUpdated'
            }
            return "${receiver}.LayoutUpdated"
        }
        if ($clean -ceq 'LayoutUpdated') { return 'LayoutUpdated' }
        if ($clean -match '^Microsoft\.Win32\.(SystemEvents\..+)$') { return $Matches[1] }
        if ($clean -match '^System\.Windows\.(SystemParameters\..+)$') { return $Matches[1] }
        if ($clean -match '^System\.Windows\.Media\.(CompositionTarget\..+)$') { return $Matches[1] }
        if ($clean -match '^System\.Windows\.Input\.InputManager\.(?:Current\.)?([A-Za-z_]\w*)$') { return "InputManager.$($Matches[1])" }
        if ($clean -match '^InputManager\.(?:Current\.)?([A-Za-z_]\w*)$') { return "InputManager.$($Matches[1])" }
        if ($clean -match '^System\.Windows\.Input\.(CommandManager\..+)$') { return $Matches[1] }
        if ($clean -match '^System\.(AppDomain\.CurrentDomain\..+)$') { return $Matches[1] }
        if ($clean -match '^System\.Threading\.Tasks\.(TaskScheduler\..+)$') { return $Matches[1] }
        if ($clean -ceq 'SystemPreferenceChanged') { return 'ApplicationTheme.SystemPreferenceChanged' }
        return $clean
    }

    $normalizeHandler = {
        param([string] $RawRhs)
        $trimmed = $RawRhs.Trim()
        # 裁掉表达式体末尾的闭合花括号（如 Closed += (_, _) => ApplicationTheme.PaletteChanged -= h; }）
        $trimmed = $trimmed -replace '\s*\}\s*$', ''
        if ($lambdaRhsPattern.IsMatch($trimmed)) {
            return [pscustomobject]@{ IsLambda = $true; Key = '<lambda>' }
        }
        $candidate = $trimmed
        $ctorMatch = $delegateCtorPattern.Match($candidate)
        if ($ctorMatch.Success) {
            $candidate = $ctorMatch.Groups['target'].Value.Trim()
            if ($lambdaRhsPattern.IsMatch($candidate)) {
                return [pscustomobject]@{ IsLambda = $true; Key = '<lambda>' }
            }
        }
        $candidate = ($candidate -replace '\s+', '') -replace '^this\.', ''
        return [pscustomobject]@{ IsLambda = $false; Key = $candidate }
    }

    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0
    $checkedSubscriptions = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $checkedFiles++
        $raw = [string]$entry.Value
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })

        $eventMatches = @($eventOpPattern.Matches($masked))
        if ($eventMatches.Count -eq 0) { continue }

        $braceStack = [System.Collections.Generic.Stack[int]]::new()
        $bracePairs = @{}
        for ($i = 0; $i -lt $masked.Length; $i++) {
            $ch = $masked[$i]
            if ($ch -eq '{') { $braceStack.Push($i) }
            elseif ($ch -eq '}' -and $braceStack.Count -gt 0) { $bracePairs[$braceStack.Pop()] = $i }
        }

        $typeSpans = [System.Collections.Generic.List[object]]::new()
        foreach ($tm in $typeDeclPattern.Matches($masked)) {
            $openIdx = $tm.Index + $tm.Length - 1
            if ($bracePairs.ContainsKey($openIdx)) {
                $typeSpans.Add([pscustomobject]@{
                    Name = $tm.Groups['name'].Value
                    Open = $openIdx
                    Close = [int]$bracePairs[$openIdx]
                })
            }
        }

        $resolveEnclosingType = {
            param([int] $Pos)
            $best = $null
            foreach ($span in $typeSpans) {
                if ($span.Open -lt $Pos -and $span.Close -gt $Pos) {
                    if ($null -eq $best -or $span.Open -gt $best.Open) {
                        $best = $span
                    }
                }
            }
            if ($null -eq $best) {
                return [pscustomobject]@{ Key = '<top>'; Name = '<top>' }
            }
            return [pscustomobject]@{ Key = "$($best.Name)@$($best.Open)"; Name = $best.Name }
        }

        $subscribes = [System.Collections.Generic.List[object]]::new()
        $unsubscribes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

        foreach ($em in $eventMatches) {
            $eventKey = & $normalizeEventKey $em.Groups['event'].Value
            $op = $em.Groups['op'].Value
            $handler = & $normalizeHandler $em.Groups['rhs'].Value
            $typeInfo = & $resolveEnclosingType $em.Index

            if ($op -eq '+=') {
                $checkedSubscriptions++
                $lineNumber = ($masked.Substring(0, $em.Index) -split "`n").Count
                $subscribes.Add([pscustomobject]@{
                    LineNumber = $lineNumber
                    TypeKey = $typeInfo.Key
                    TypeName = $typeInfo.Name
                    EventKey = $eventKey
                    HandlerKey = $handler.Key
                    IsLambda = $handler.IsLambda
                })
            }
            elseif (-not $handler.IsLambda) {
                [void]$unsubscribes.Add("$($typeInfo.Key)|$eventKey|$($handler.Key)")
            }
        }

        foreach ($sub in $subscribes) {
            if ($sub.IsLambda) {
                $leaks.Add("${fileName}:$($sub.LineNumber) ($($sub.TypeName)) 禁止向 $($sub.EventKey) 订阅匿名 lambda/delegate（无法配对退订 -=）")
                continue
            }
            $pairKey = "$($sub.TypeKey)|$($sub.EventKey)|$($sub.HandlerKey)"
            if (-not $unsubscribes.Contains($pairKey)) {
                $leaks.Add("${fileName}:$($sub.LineNumber) ($($sub.TypeName)) 订阅了 $($sub.EventKey) += $($sub.HandlerKey)，但同类型内缺少配对退订 $($sub.EventKey) -= $($sub.HandlerKey)")
            }
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedFiles = $checkedFiles
        CheckedSubscriptions = $checkedSubscriptions
    }
}

function Invoke-ToolingPairedEventUnsubscriptionCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }

    $selfTestCases = @(
        @{
            Name = 'clean-paired-palette-and-layout'
            Leaks = 0
            Code = @{
                'Clean.cs' = @'
internal sealed class CleanHost
{
    void Attach(ScrollViewer host) { host.LayoutUpdated += OnLayout; ApplicationTheme.PaletteChanged += OnPalette; }
    void Detach(ScrollViewer host) { host.LayoutUpdated -= OnLayout; ApplicationTheme.PaletteChanged -= OnPalette; }
    void OnLayout(object? s, EventArgs e) {}
    void OnPalette(object? s, EventArgs e) {}
}
'@
            }
        },
        @{
            Name = 'clean-paired-delegate-variable-and-system-events'
            Leaks = 0
            Code = @{
                'CleanMenu.cs' = @'
internal static class CleanMenu
{
    static void Apply(ContextMenu menu)
    {
        EventHandler refresh = (_, _) => {};
        menu.Opened += (_, _) => { ApplicationTheme.PaletteChanged += refresh; };
        menu.Closed += (_, _) => ApplicationTheme.PaletteChanged -= refresh;
    }
}
internal sealed class ThemeHost
{
    void Attach() { Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPref; SystemParameters.StaticPropertyChanged += OnParam; }
    void Detach() { Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPref; SystemParameters.StaticPropertyChanged -= OnParam; }
}
'@
            }
        },
        @{
            Name = 'comments-and-strings-ignored'
            Leaks = 0
            Code = @{
                'Docs.cs' = 'class D { /* host.LayoutUpdated += (_, _) => {}; */ string S = "SystemEvents.UserPreferenceChanged += OnX;"; }'
            }
        },
        @{
            Name = 'unpaired-layout-updated-lambda-leak'
            Leaks = 1
            Code = @{
                'App.xaml.cs' = 'internal static class TextBoxContentHostPaddingPolicy { static void Attach(ScrollViewer host) { host.LayoutUpdated += (_, _) => { }; } }'
            }
        },
        @{
            Name = 'unpaired-layout-updated-named-handler'
            Leaks = 1
            Code = @{
                'LeakyLayout.cs' = 'internal sealed class Leaky { void A(UIElement e) { e.LayoutUpdated += OnLayout; } void OnLayout(object? s, EventArgs a) {} }'
            }
        },
        @{
            Name = 'unpaired-system-events-static-leak'
            Leaks = 1
            Code = @{
                'LeakySys.cs' = 'internal sealed class LeakySys { void A() { SystemEvents.UserPreferenceChanged += OnPref; } }'
            }
        },
        @{
            Name = 'unpaired-composition-target-rendering-leak'
            Leaks = 1
            Code = @{
                'LeakyRender.cs' = 'internal sealed class LeakyRender { void A() { CompositionTarget.Rendering += OnRender; } }'
            }
        },
        @{
            Name = 'unpaired-input-manager-leak'
            Leaks = 1
            Code = @{
                'LeakyInput.cs' = 'internal sealed class LeakyInput { void A() { InputManager.Current.PreProcessInput += OnInput; } }'
            }
        },
        @{
            Name = 'unpaired-task-scheduler-leak'
            Leaks = 1
            Code = @{
                'LeakyTask.cs' = 'internal sealed class LeakyTask { void A() { TaskScheduler.UnobservedTaskException += OnEx; } }'
            }
        },
        @{
            Name = 'sibling-class-unsubscribe-does-not-satisfy'
            Leaks = 1
            Code = @{
                'TwoClasses.cs' = 'internal sealed class ClassA { void A() { ApplicationTheme.PaletteChanged += OnP; } } internal sealed class ClassB { void B() { ApplicationTheme.PaletteChanged -= OnP; } }'
            }
        },
        @{
            Name = 'mismatched-handler-name-leak'
            Leaks = 1
            Code = @{
                'Mismatch.cs' = 'internal sealed class M { void A() { SystemParameters.StaticPropertyChanged += OnA; } void D() { SystemParameters.StaticPropertyChanged -= OnB; } }'
            }
        },
        @{
            Name = 'mismatched-layout-updated-receiver-leak'
            Leaks = 1
            Code = @{
                'MismatchReceiver.cs' = 'internal sealed class M { void A(UIElement a, UIElement b) { a.LayoutUpdated += OnLayout; b.LayoutUpdated -= OnLayout; } void OnLayout(object? s, EventArgs e) {} }'
            }
        },
        @{
            Name = 'clean-this-qualified-layout-updated'
            Leaks = 0
            Code = @{
                'CleanThis.cs' = 'internal sealed class C { void A() { this.LayoutUpdated += OnLayout; } void D() { LayoutUpdated -= OnLayout; } void OnLayout(object? s, EventArgs e) {} }'
            }
        }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $selfTestCases) {
        $caseLeaks = @((Get-UnpairedStaticOrLayoutEventLeaks -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }

    $scan = Get-UnpairedStaticOrLayoutEventLeaks -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个产品源码文件，共核对 $($scan.CheckedSubscriptions) 处进程级静态事件与 LayoutUpdated 订阅，全部在同类型内配对退订；自检 $($selfTestCases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 禁止在 src/MinminCountdown/ 中将 IManagerWorkspaceHost 或管理窗口宿主抽象向下转型为具体 MainWindow
# （含 is MainWindow、as MainWindow、(MainWindow) 强转、case MainWindow 与 switch 表达式臂 MainWindow x =>），
# 所有跨窗口管理操作必须经正式 IManagerWorkspaceHost 接口分派（#428）。
function Get-ManagerHostDowncastLeaks {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName)

    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $downcastPatterns = @(
        @{ Kind = 'is MainWindow'; Regex = [regex]'\bis\s+(?:not\s+)?MainWindow\b' },
        @{ Kind = 'as MainWindow'; Regex = [regex]'\bas\s+MainWindow\b' },
        @{ Kind = '(MainWindow)'; Regex = [regex]'\(\s*MainWindow\s*\)' },
        @{ Kind = 'case MainWindow'; Regex = [regex]'\bcase\s+MainWindow\b' },
        @{ Kind = 'switch MainWindow =>'; Regex = [regex]'(?m)^\s*MainWindow\s+(?:[A-Za-z_]\w*|_|\{[^}\r\n]*\})\s*(?:when\b[^\r\n]*?)?=>' }
    )

    $leaks = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $checkedFiles++
        $raw = [string]$entry.Value
        if (-not $raw.Contains('MainWindow')) { continue }
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })
        $seenLines = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($rule in $downcastPatterns) {
            foreach ($match in $rule.Regex.Matches($masked)) {
                $lineNumber = ($masked.Substring(0, $match.Index) -split "`n").Count
                $key = "${fileName}:${lineNumber}:$($rule.Kind)"
                if ($seenLines.Add($key)) {
                    $leaks.Add("${fileName}:${lineNumber} 禁止向具体类型 MainWindow 向下转型（命中 $($rule.Kind)），请经 IManagerWorkspaceHost 正式接口或强类型参数调用")
                }
            }
        }
    }

    [pscustomobject]@{
        Leaks = @($leaks)
        CheckedFiles = $checkedFiles
    }
}

function Invoke-ToolingNoManagerHostDowncastCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }

    $selfTestCases = @(
        @{ Name = 'is-pattern-downcast'; Leaks = 1; Code = @{ 'App.xaml.cs' = 'class C { void M(IManagerWorkspaceHost manager) { if (manager is MainWindow main) main.RefreshBeforeShow(); } }' } },
        @{ Name = 'as-downcast'; Leaks = 1; Code = @{ 'App.xaml.cs' = 'class C { void M(IManagerWorkspaceHost manager) { var main = manager as MainWindow; } }' } },
        @{ Name = 'c-style-cast-downcast'; Leaks = 1; Code = @{ 'FloatingWindow.Notes.cs' = 'class C { void M(IManagerWorkspaceHost manager) { ((MainWindow)manager).Reveal(default); } }' } },
        @{ Name = 'switch-expression-arm-downcast'; Leaks = 1; Code = @{ 'App.xaml.cs' = "class C { bool M(IManagerWorkspaceHost manager) => manager switch {`n    MainWindow mainWindow => true,`n    _ => false`n}; }" } },
        @{ Name = 'switch-case-downcast'; Leaks = 1; Code = @{ 'App.xaml.cs' = 'class C { void M(IManagerWorkspaceHost manager) { switch (manager) { case MainWindow m: break; } } }' } },
        @{ Name = 'clean-interface-dispatch'; Leaks = 0; Code = @{ 'FloatingWindow.Notes.cs' = 'class C { void M(IManagerWorkspaceHost manager, string id) { manager.RevealNoteEditor(id); } }' } },
        @{ Name = 'clean-concrete-field-and-ctor'; Leaks = 0; Code = @{ 'App.xaml.cs' = 'class C { MainWindow? _w; MainWindow Build() => new MainWindow(ws, logger, root); void Show(MainWindow manager) => manager.RefreshBeforeShow(); }' } },
        @{ Name = 'comments-and-strings-ignored'; Leaks = 0; Code = @{ 'Doc.cs' = 'class D { /* manager is MainWindow m; (MainWindow)manager */ string S = "manager as MainWindow"; }' } }
    )

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in $selfTestCases) {
        $caseLeaks = @((Get-ManagerHostDowncastLeaks -CodeByName $case.Code).Leaks).Count
        if ($caseLeaks -ne $case.Leaks) {
            $selfTestFailures.Add("self-test $($case.Name): expected $($case.Leaks), got $caseLeaks")
        }
    }

    $scan = Get-ManagerHostDowncastLeaks -CodeByName $CodeByName
    $problems = @($selfTestFailures) + @($scan.Leaks)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个产品源码文件，向 MainWindow 向下转型归零；自检 $($selfTestCases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# 冻结产品程序集 src/MinminCountdown/ 中 *ForValidation 声明存量上限（只减不增），并禁止已外迁的
# 产品内验证断言与界面变异探针回流产品代码，闭合 ADR-0003 验证程序集抽离（#428）。
function Get-ProductValidationHookDeclarations {
    param([Parameter(Mandatory)] [System.Collections.IDictionary] $CodeByName)

    $triviaPattern = [regex]'//[^\r\n]*|/\*[\s\S]*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\r\n])*"|''(?:\\.|[^''\\\r\n])*'''
    $typeDeclPattern = [regex]'\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_]\w*ForValidation)\b'
    $memberDeclPattern = [regex]'(?m)^\s*(?:(?:public|internal|protected|private)\s+)+(?:(?:static|virtual|override|sealed|abstract|new|readonly|const|volatile|async|extern|unsafe|partial|required)\s+)*[A-Za-z_][\w\.<>,\?\*\[\]\s\(\)]*?\b(?<name>[A-Za-z_]\w*ForValidation)\b\s*(?:<[^>]+>)?\s*(?:\(|=>|\{|;|=)'
    $interfaceMemberPattern = [regex]'(?m)^\s*(?!return\b|throw\b|await\b|yield\b|var\b|else\b|case\b|new\b)(?:void|[A-Za-z_][\w\.<>,\?\*\[\]]*)\s+(?<name>[A-Za-z_]\w*ForValidation)\s*(?:<[^>]+>)?\s*(?:\(|=>|\{)'
    $retiredAssertionNames = @(
        'CountdownRemainingLayoutMatches',
        'MainNoteCompletionStyleIsScoped',
        'VisibleSegmentIndicatorsSettledForCapture',
        'HasLiveStatusRegions',
        'HasAccessibleCoreControls',
        'HasOnDemandPanels',
        'CharacterBackgroundRemainsSubtle',
        'CharacterBackgroundOpacity',
        'MainReferenceDecorationsAreNonInteractive',
        'MainReferenceDecorationsFollowActiveTheme',
        'CharacterPanelDocksFollowActiveTheme',
        'CharacterPanelDecorationsAreNonInteractive',
        'TagChipsHaveAccessibleThemeText',
        'UsesDedicatedThemePalette',
        'DayRasterComponentAssetNames',
        'DayRasterShellAndHeaderLoaded',
        'DayRasterDecorationsAreNonInteractive',
        'DynamicHeaderControlsRemainWpf',
        'HasAccessibleThemeTextContrast',
        'HeaderControlsHaveAccessibleStates',
        'IsBottomAnchored',
        'ProbeCreateAction',
        'PopupSurfaceFollowsActiveTheme',
        'CreateButtonIsDefault',
        'CreateActionVisible'
    )
    $retiredAlternation = ($retiredAssertionNames | ForEach-Object { [regex]::Escape($_) }) -join '|'
    $retiredDeclPattern = [regex]"(?m)^\s*(?:(?:public|internal|protected|private)\s+)+(?:(?:static|virtual|override|sealed|new|readonly)\s+)*[A-Za-z_][\w\.<>,\?\*\[\]\s\(\)]*?\b(?<name>$retiredAlternation)\b\s*(?:\(|=>|\{)"

    $declarations = [System.Collections.Generic.List[string]]::new()
    $retiredViolations = [System.Collections.Generic.List[string]]::new()
    $checkedFiles = 0

    foreach ($entry in $CodeByName.GetEnumerator()) {
        $fileName = [string]$entry.Key
        $checkedFiles++
        $raw = [string]$entry.Value
        $masked = $triviaPattern.Replace($raw, { param($m) [regex]::Replace($m.Value, '[^\r\n]', ' ') })

        if ($masked.Contains('ForValidation')) {
            $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
            foreach ($pattern in @($typeDeclPattern, $memberDeclPattern, $interfaceMemberPattern)) {
                foreach ($m in $pattern.Matches($masked)) {
                    $name = $m.Groups['name'].Value
                    $lineNumber = ($masked.Substring(0, $m.Index) -split "`n").Count
                    $key = "${fileName}:${lineNumber}:${name}"
                    if ($seen.Add($key)) {
                        $declarations.Add($key)
                    }
                }
            }
        }

        foreach ($rm in $retiredDeclPattern.Matches($masked)) {
            $name = $rm.Groups['name'].Value
            $lineNumber = ($masked.Substring(0, $rm.Index) -split "`n").Count
            $retiredViolations.Add("${fileName}:${lineNumber} 禁止在产品程序集回流已外迁验证断言/探针 ${name}")
        }
    }

    [pscustomobject]@{
        Declarations = @($declarations)
        RetiredViolations = @($retiredViolations)
        CheckedFiles = $checkedFiles
    }
}

function Invoke-ToolingProductValidationHookCeilingCheck {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [System.Collections.IDictionary] $CodeByName,
        [int] $Ceiling = 34
    )
    if ($null -eq $CodeByName) {
        $CodeByName = [ordered]@{}
        foreach ($csFile in Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src/MinminCountdown') -Filter '*.cs' -File | Sort-Object Name) {
            $CodeByName[$csFile.Name] = [System.IO.File]::ReadAllText($csFile.FullName)
        }
    }

    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    $selfTestCases = @(
        @{ Name = 'property-and-method-counted'; ExpectedDecls = 2; ExpectedRetired = 0; Code = @{ 'Sample.cs' = "class C {`n    internal int CountForValidation { get; private set; }`n    internal void ResetForValidation() {}`n    void Use() { CountForValidation++; ResetForValidation(); }`n}" } },
        @{ Name = 'interface-method-counted'; ExpectedDecls = 1; ExpectedRetired = 0; Code = @{ 'Host.cs' = "interface IHost {`n    void InvokeRestoreForValidation();`n}" } },
        @{ Name = 'type-decl-counted'; ExpectedDecls = 1; ExpectedRetired = 0; Code = @{ 'Scope.cs' = 'internal sealed class ScopeForValidation {}' } },
        @{ Name = 'comments-and-strings-ignored'; ExpectedDecls = 0; ExpectedRetired = 0; Code = @{ 'Doc.cs' = 'class D { /* internal bool FooForValidation => true; */ string S = "internal bool HasAccessibleThemeTextContrast => true;"; }' } },
        @{ Name = 'retired-product-assertion-blocked'; ExpectedDecls = 0; ExpectedRetired = 2; Code = @{ 'Window.cs' = "class W {`n    internal bool HasAccessibleThemeTextContrast => true;`n    public bool ProbeCreateAction(string q) => false;`n}" } }
    )
    foreach ($case in $selfTestCases) {
        $caseScan = Get-ProductValidationHookDeclarations -CodeByName $case.Code
        if (@($caseScan.Declarations).Count -ne $case.ExpectedDecls -or @($caseScan.RetiredViolations).Count -ne $case.ExpectedRetired) {
            $selfTestFailures.Add("self-test $($case.Name): expected decls=$($case.ExpectedDecls) retired=$($case.ExpectedRetired), got decls=$(@($caseScan.Declarations).Count) retired=$(@($caseScan.RetiredViolations).Count)")
        }
    }

    $scan = Get-ProductValidationHookDeclarations -CodeByName $CodeByName
    $actualCount = @($scan.Declarations).Count
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($v in $scan.RetiredViolations) {
        $failures.Add($v)
    }
    if ($actualCount -gt $Ceiling) {
        $failures.Add("产品程序集 *ForValidation 声明共 $actualCount 处，超过棘轮上限 $Ceiling（禁止新增，新探针请写在 src/MinminCountdown.WindowVerification/）：$($scan.Declarations -join ', ')")
    }
    elseif ($actualCount -lt $Ceiling) {
        $failures.Add("产品程序集 *ForValidation 声明已降至 $actualCount 处：请将棘轮上限从 $Ceiling 收紧为 $actualCount")
    }

    $problems = @($selfTestFailures) + @($failures)
    $detail = if ($problems.Count -eq 0) {
        "扫描 $($scan.CheckedFiles) 个产品源码文件，*ForValidation 最小运行时 seam 精确锁定 $actualCount/$Ceiling 处，已外迁产品断言零回流；自检 $($selfTestCases.Count) 例通过"
    }
    else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

Export-ModuleMember -Function `
    Get-ToolingWindowVerificationCSharpByName,
    Invoke-ToolingControlNameLookupsCheck,
    Get-ReminderCenterFinallyCloseLeaks,
    Invoke-ToolingReminderCenterFinallyForceCloseCheck,
    Get-UnmaterializedLabeledByLeaks,
    Invoke-ToolingLabeledByPeerMaterializedCheck,
    Get-UnboundedCodePathIconLeaks,
    Invoke-ToolingCSharpPathIconBoundsCheck,
    Get-FactRegistryParityIssues,
    Invoke-ToolingFactRegistryParityCheck,
    Get-MainWindowStaticReferenceLeaks,
    Invoke-ToolingNoMainWindowStaticRefsCheck,
    Get-WindowVerificationHelperDuplicationIssues,
    Invoke-ToolingWindowVerificationHelperDedupCheck,
    Get-RawPInvokeLeaks,
    Invoke-ToolingNoRawPInvokeCheck,
    Get-ScatteredBrushResourceWriteLeaks,
    Invoke-ToolingNoScatteredBrushWritesCheck,
    Get-UnpairedStaticOrLayoutEventLeaks,
    Invoke-ToolingPairedEventUnsubscriptionCheck,
    Get-ManagerHostDowncastLeaks,
    Invoke-ToolingNoManagerHostDowncastCheck,
    Get-ProductValidationHookDeclarations,
    Invoke-ToolingProductValidationHookCeilingCheck
