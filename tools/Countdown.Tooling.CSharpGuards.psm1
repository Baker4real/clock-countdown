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

Export-ModuleMember -Function `
    Get-ToolingWindowVerificationCSharpByName,
    Invoke-ToolingControlNameLookupsCheck,
    Get-ReminderCenterFinallyCloseLeaks,
    Invoke-ToolingReminderCenterFinallyForceCloseCheck,
    Get-UnmaterializedLabeledByLeaks,
    Invoke-ToolingLabeledByPeerMaterializedCheck,
    Get-UnboundedCodePathIconLeaks,
    Invoke-ToolingCSharpPathIconBoundsCheck
