#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-CountdownLfUtf8Sha256 {
    param([Parameter(Mandatory)] [string] $Text)
    $normalized = $Text.TrimStart([char]0xFEFF) -replace "`r`n", "`n"
    return [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($normalized)))
}

function Invoke-ToolingVisualBaselineFixtureShapeCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    Import-Module (Join-Path $RepositoryRoot 'Countdown.Validation.psm1') -Force
    $visualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $RepositoryRoot
    $coreTestSource = @(
        Get-ChildItem -LiteralPath $RepositoryRoot -File |
            Where-Object { $_.Name -eq 'Countdown.Core.Tests.ps1' -or $_.Name -like 'Countdown.Core.Tests.*.ps1' } |
            ForEach-Object { [System.IO.File]::ReadAllText($_.FullName) }
    ) -join "`n"
    $failures = [System.Collections.Generic.List[string]]::new()
    $agreements = [System.Collections.Generic.List[string]]::new()
    $fixtureDefinitions = [regex]::Matches(
        $coreTestSource,
        '(?m)(?<start>\d+)\.\.(?<end>\d+)\s*\|\s*ForEach-Object\s*\{\s*\[pscustomobject\]@\{\s*CaptureId\s*=\s*["''](?<fixtureSurface>main|floating)-\$_["'']'
    )
    foreach ($surface in @(
            [pscustomobject]@{ Fixture = 'floating'; Baseline = $visualBaseline.Floating },
            [pscustomobject]@{ Fixture = 'main'; Baseline = $visualBaseline.Main })) {
        $relativeDirectory = $surface.Baseline.RelativeDirectory
        if (-not (Test-Path -LiteralPath $surface.Baseline.ManifestPath -PathType Leaf)) {
            $failures.Add("missing current manifest: $relativeDirectory/manifest.json (after Set-CountdownBaselineVersion, run the launcher's BaselineGenerate stage before Tooling)")
            continue
        }
        $manifest = Get-Content -LiteralPath $surface.Baseline.ManifestPath -Raw | ConvertFrom-Json -Depth 100
        $expectedCount = @($manifest.captures).Count
        $fixtureMatches = @($fixtureDefinitions | Where-Object { $_.Groups['fixtureSurface'].Value -eq $surface.Fixture })
        if ($fixtureMatches.Count -ne 1) {
            $failures.Add("$relativeDirectory fixture definition count is $($fixtureMatches.Count); expected exactly one")
            continue
        }
        $fixtureStart = [int] $fixtureMatches[0].Groups['start'].Value
        $fixtureEnd = [int] $fixtureMatches[0].Groups['end'].Value
        $fixtureCount = if ($fixtureEnd -ge $fixtureStart) { $fixtureEnd - $fixtureStart + 1 } else { 0 }
        if ($fixtureStart -ne 1 -or $fixtureCount -ne $expectedCount) {
            $failures.Add("$relativeDirectory fixture range is $fixtureStart..$fixtureEnd ($fixtureCount captures); manifest declares $expectedCount")
        }
        else {
            $agreements.Add("${relativeDirectory}: manifest $expectedCount captures = Core $($surface.Fixture) $fixtureStart..$fixtureEnd")
        }
    }
    $detail = if ($failures.Count -eq 0) { $agreements -join '; ' } else { $failures -join ' | ' }
    [pscustomobject]@{ Passed = ($failures.Count -eq 0); Detail = $detail }
}

function Invoke-ToolingVisualBaselineDesignAnchorsCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    Import-Module (Join-Path $RepositoryRoot 'Countdown.Validation.psm1') -Force
    $visualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $RepositoryRoot
    $currentBaselineNumber = [int] ($visualBaseline.Version -replace '^.*-v', '')
    $currentBaselineShort = "v$currentBaselineNumber"
    $designAnchors = [ordered]@{
        '现役五帧与场景对应' = @("$currentBaselineShort 基线", "``$($visualBaseline.Floating.RelativeDirectory)/manifest.json``")
        '真实渲染系列，版本目录为' = @("**$currentBaselineShort**", "``$($visualBaseline.Version)``")
        '主窗口帧规模' = @("$currentBaselineShort 主窗口帧规模", "``$($visualBaseline.Main.RelativeDirectory)/manifest.json``")
        '悬浮窗帧规模' = @("$currentBaselineShort 悬浮窗帧规模")
        '工作树只保留现役版本' = @("只读取 $currentBaselineShort", '历史版本留在提交历史里')
    }
    $designLines = [System.IO.File]::ReadAllLines((Join-Path $RepositoryRoot 'DESIGN.md'))
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($anchor in $designAnchors.GetEnumerator()) {
        $lineNumbers = @(for ($index = 0; $index -lt $designLines.Count; $index++) {
                if ($designLines[$index].Contains($anchor.Key)) { $index + 1 }
            })
        if ($lineNumbers.Count -ne 1) {
            $failures.Add("「$($anchor.Key)」在 DESIGN.md 出现 $($lineNumbers.Count) 行，应恰好 1 行")
            continue
        }
        $missing = @($anchor.Value | Where-Object { -not [regex]::IsMatch($designLines[$lineNumbers[0] - 1], [regex]::Escape($_) + '(?![0-9])') })
        if ($missing.Count -gt 0) {
            $failures.Add("DESIGN.md:$($lineNumbers[0])「$($anchor.Key)」缺少 $($missing -join '、')")
        }
    }
    $detail = if ($failures.Count -eq 0) { "DESIGN.md $($designAnchors.Count) 处锚点指向 $($visualBaseline.Version)，留存规则不依赖旧目录" } else { $failures -join ' | ' }
    [pscustomobject]@{ Passed = ($failures.Count -eq 0); Detail = $detail }
}

# 按 ADR-0005：已结案历史证据目录（docs/evidence/clock-countdown-issue-{253,339}*）恢复为冻结归档，
# 不再要求 current_source_bindings 追随现役基线版本；此处只校验已登记证据根与冻结名单完整、
# 历史文档 JSON 可解析、以及工作树中父清单 source_binding.sha256 与同目录兄弟 JSON 字节一致。
function Get-FrozenEvidenceIntegrityProblems {
    param(
        [Parameter(Mandatory)] [string] $ActiveBaselineVersion,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $Documents,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [string[]] $FrozenBindingDocuments
    )
    $problems = [System.Collections.Generic.List[string]]::new()
    $frozenSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $FrozenBindingDocuments, [System.StringComparer]::Ordinal)
    foreach ($frozenPath in $FrozenBindingDocuments) {
        if (-not $Documents.Contains($frozenPath)) {
            $problems.Add("冻结历史证据登记文档缺失：$frozenPath")
        }
    }
    foreach ($entry in $Documents.GetEnumerator()) {
        $docPath = ([string]$entry.Key).Replace('\', '/')
        $docText = [string]$entry.Value
        $doc = $null
        try { $doc = $docText | ConvertFrom-Json -AsHashtable -Depth 100 }
        catch { $problems.Add("${docPath} JSON 解析失败：$($_.Exception.Message)"); continue }
        if ($doc -isnot [System.Collections.IDictionary]) { continue }
        if ($doc.Contains('current_source_bindings') -and $doc['current_source_bindings'] -is [System.Collections.IDictionary]) {
            if (-not $frozenSet.Contains($docPath)) {
                $problems.Add("${docPath} 含 current_source_bindings 但未列入 publication-evidence.json 的 frozenHistoricalSourceBindings")
            }
            $bindings = $doc['current_source_bindings']
            foreach ($surfaceKey in @('main-window', 'floating-window')) {
                if (-not $bindings.Contains($surfaceKey) -or $bindings[$surfaceKey] -isnot [System.Collections.IDictionary]) {
                    $problems.Add("${docPath} 缺少 current_source_bindings.$surfaceKey")
                    continue
                }
                $actual = $bindings[$surfaceKey]
                if ([string]::IsNullOrWhiteSpace([string]$actual['manifest']) -or
                    ([string]$actual['manifest_sha256']) -cnotmatch '^[0-9A-Fa-f]{64}$') {
                    $problems.Add("${docPath} current_source_bindings.$surfaceKey 缺少合法 manifest 或 64 位 manifest_sha256")
                }
            }
        }
        if ($doc.Contains('source_binding') -and $doc['source_binding'] -is [System.Collections.IDictionary]) {
            $sb = $doc['source_binding']
            if ($sb.Contains('path') -and $sb.Contains('sha256')) {
                $docDir = [System.IO.Path]::GetDirectoryName($docPath)
                $targetRel = if ([string]::IsNullOrEmpty($docDir)) { [string]$sb['path'] } else { "$($docDir.Replace('\','/'))/$($sb['path'])" }
                if (-not $Documents.Contains($targetRel)) {
                    $problems.Add("${docPath} 引用的 source_binding 目标缺失：$targetRel")
                }
                else {
                    $actualChildSha = Get-CountdownLfUtf8Sha256 -Text ([string]$Documents[$targetRel])
                    if (([string]$sb['sha256']).ToUpperInvariant() -cne $actualChildSha) {
                        $problems.Add("${docPath} source_binding.sha256 与工作树 $targetRel 不一致（actual=$actualChildSha）")
                    }
                }
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($ActiveBaselineVersion)) {
        $problems.Add('现役基线版本号为空')
    }
    return @($problems)
}

function Invoke-ToolingVisualBaselineEvidenceBindingsCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    Import-Module (Join-Path $RepositoryRoot 'Countdown.Validation.psm1') -Force
    $visualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $RepositoryRoot

    # 合成证据自测统一使用固定虚拟版本号（2099-01-01-v1 / 2098-12-01-v99），不硬编码现役基线版本号。
    $virtualActiveVersion = '2099-01-01-v1'
    $virtualFrozenVersion = '2098-12-01-v99'
    $synthMainPath = "assets/ui-references/main-window/864x1000/$virtualFrozenVersion/manifest.json"
    $synthFloatPath = "assets/ui-references/floating-window/520x390/$virtualFrozenVersion/manifest.json"
    $synthMainSha = 'A' * 64
    $synthFloatSha = 'C' * 64
    $synthFrozenBinding = (@{
        current_baseline_version = $virtualFrozenVersion
        current_source_bindings = @{
            'main-window' = @{ manifest = $synthMainPath; manifest_sha256 = $synthMainSha }
            'floating-window' = @{ manifest = $synthFloatPath; manifest_sha256 = $synthFloatSha }
        }
    } | ConvertTo-Json -Depth 6)
    $synthFrozenBindingSha = Get-CountdownLfUtf8Sha256 -Text $synthFrozenBinding
    $synthGoodParent = (@{ source_binding = @{ path = 'final-source-binding.json'; sha256 = $synthFrozenBindingSha } } | ConvertTo-Json -Depth 4)
    $synthTamperedParent = (@{ source_binding = @{ path = 'final-source-binding.json'; sha256 = ('F' * 64) } } | ConvertTo-Json -Depth 4)
    $synthBadHashBinding = $synthFrozenBinding.Replace($synthFloatSha, 'bad-hash')
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'frozen-older-version-allowed'; ExpectFail = $false; Frozen = @('docs/evidence/a/final-source-binding.json'); Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthFrozenBinding; 'docs/evidence/a/acceptance-status.json' = $synthGoodParent } },
            @{ Name = 'tampered-parent-hash'; ExpectFail = $true; Frozen = @('docs/evidence/a/final-source-binding.json'); Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthFrozenBinding; 'docs/evidence/a/acceptance-status.json' = $synthTamperedParent } },
            @{ Name = 'missing-child-binding'; ExpectFail = $true; Frozen = @('docs/evidence/a/final-source-binding.json'); Docs = [ordered]@{ 'docs/evidence/a/acceptance-status.json' = $synthGoodParent } },
            @{ Name = 'unregistered-binding-doc'; ExpectFail = $true; Frozen = @(); Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthFrozenBinding } },
            @{ Name = 'invalid-binding-hash-format'; ExpectFail = $true; Frozen = @('docs/evidence/a/final-source-binding.json'); Docs = [ordered]@{ 'docs/evidence/a/final-source-binding.json' = $synthBadHashBinding } }
        )) {
        $caseProblems = @(Get-FrozenEvidenceIntegrityProblems `
                -ActiveBaselineVersion $virtualActiveVersion `
                -Documents $case.Docs `
                -FrozenBindingDocuments $case.Frozen)
        if (($caseProblems.Count -gt 0) -ne $case.ExpectFail) {
            $selfTestFailures.Add("self-test $($case.Name): expectedFail=$($case.ExpectFail), problems=$($caseProblems.Count)")
        }
    }

    $problems = [System.Collections.Generic.List[string]]::new()
    $pubEvidenceIndexPath = Join-Path $RepositoryRoot 'docs/agents/publication-evidence.json'
    if (-not (Test-Path -LiteralPath $pubEvidenceIndexPath -PathType Leaf)) {
        $problems.Add('缺少 docs/agents/publication-evidence.json')
    }
    elseif (-not (Test-Path -LiteralPath $visualBaseline.Main.ManifestPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $visualBaseline.Floating.ManifestPath -PathType Leaf)) {
        $problems.Add("工作树缺少现役基线 manifest（$($visualBaseline.Version)）")
    }
    else {
        $evidenceDocs = [ordered]@{}
        $pubIndex = [System.IO.File]::ReadAllText($pubEvidenceIndexPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json -Depth 20
        $frozenBindingList = @(if ($null -ne $pubIndex.PSObject.Properties['frozenHistoricalSourceBindings']) {
                $pubIndex.frozenHistoricalSourceBindings | ForEach-Object { ([string]$_).Replace('\', '/') }
            })
        if ($frozenBindingList.Count -eq 0) {
            $problems.Add('docs/agents/publication-evidence.json 缺少 frozenHistoricalSourceBindings 冻结名单（ADR-0005）')
        }
        foreach ($rootRel in @($pubIndex.roots)) {
            $normRel = ([string]$rootRel).Replace('\', '/')
            $fullPath = Join-Path $RepositoryRoot $normRel
            if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
                $problems.Add("缺少登记的发布证据根：$normRel")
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
                    $childFull = Join-Path $RepositoryRoot $childRel
                    if (Test-Path -LiteralPath $childFull -PathType Leaf) {
                        $evidenceDocs[$childRel] = [System.IO.File]::ReadAllText($childFull, [System.Text.Encoding]::UTF8)
                    }
                    else {
                        $problems.Add("$normRel 引用的 source_binding 缺失：$childRel")
                    }
                }
            }
            catch {
                $problems.Add("$normRel 解析失败：$($_.Exception.Message)")
            }
        }
        foreach ($p in @(Get-FrozenEvidenceIntegrityProblems `
                -ActiveBaselineVersion $visualBaseline.Version `
                -Documents $evidenceDocs `
                -FrozenBindingDocuments $frozenBindingList)) {
            $problems.Add($p)
        }
    }
    $allProblems = @($selfTestFailures) + @($problems)
    $detail = if ($allProblems.Count -eq 0) {
        "已结案历史证据目录按 ADR-0005 冻结归档（不强制追随现役 $($visualBaseline.Version)），内部兄弟哈希完整；虚拟版本自检 5 例通过"
    } else {
        $allProblems -join ' | '
    }
    [pscustomobject]@{ Passed = ($allProblems.Count -eq 0); Detail = $detail }
}

function Invoke-ToolingIncrementalAssetsRidGuardCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    Import-Module (Join-Path $RepositoryRoot 'tools\Countdown.BuildPreflight.psm1') -Force
    $problems = [System.Collections.Generic.List[string]]::new()
    $ridValidJson = '{"targets":{"net10.0-windows":{},"net10.0-windows/win-x64":{}}}'
    $ridMissingJson = '{"targets":{"net10.0-windows":{}}}'
    if (-not (Test-CountdownProjectAssetsJsonHasRid -JsonText $ridValidJson -RuntimeIdentifier 'win-x64')) {
        $problems.Add('自测失配：含 net10.0-windows/win-x64 的 assets 应通过')
    }
    if (Test-CountdownProjectAssetsJsonHasRid -JsonText $ridMissingJson -RuntimeIdentifier 'win-x64') {
        $problems.Add('自测失配：缺少 /win-x64 的 RID-less assets 应被拒绝')
    }
    if (Test-CountdownProjectAssetsJsonHasRid -JsonText '{invalid' -RuntimeIdentifier 'win-x64') {
        $problems.Add('自测失配：损坏 JSON 应被拒绝')
    }
    $buildScriptText = [System.IO.File]::ReadAllText((Join-Path $RepositoryRoot 'Build-CountdownApplication.ps1'), [System.Text.Encoding]::UTF8)
    foreach ($proj in @('MinminCountdown.Core', 'MinminCountdown', 'MinminCountdown.Verification', 'MinminCountdown.WindowVerification')) {
        $expectedCall = "Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path `$PSScriptRoot 'src\$proj\obj\project.assets.json')"
        if (-not $buildScriptText.Contains($expectedCall)) {
            $problems.Add("Build-CountdownApplication.ps1 缺少对 $proj project.assets.json 的 RID 校验")
        }
    }
    $detail = if ($problems.Count -eq 0) {
        'Build-CountdownApplication.ps1 -Incremental 已校验 4 个项目 project.assets.json 含 /win-x64 目标（含正反例自测）'
    } else {
        $problems -join ' | '
    }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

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

function Invoke-ToolingCoreVisualBaselineCoverageCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'unbound-new-core-file'; Issues = 1; Core = @('src/MinminCountdown.Core/NewOrdering.cs'); Bound = @(); Exempt = @() },
            @{ Name = 'bound-core-file-passes'; Issues = 0; Core = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Bound = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Exempt = @() },
            @{ Name = 'duplicate-bound-and-exempt'; Issues = 1; Core = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Bound = @('src/MinminCountdown.Core/CountdownOrdering.cs'); Exempt = @('src/MinminCountdown.Core/CountdownOrdering.cs') }
        )) {
        $cnt = @(Get-CoreVisualBaselineCoverageIssues -CoreFiles $case.Core -BoundCorePaths $case.Bound -NonVisualExemptPaths $case.Exempt).Count
        if ($cnt -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $cnt") }
    }
    $nonVisualCoreExempt = @(
        'src/MinminCountdown.Core/CalendarOccurrenceCalculator.cs',     # 纯提醒日历发生项计算，不直接渲染双窗基线帧
        'src/MinminCountdown.Core/ConfirmationCopy.cs',                 # 仅确认对话框文案
        'src/MinminCountdown.Core/IReminderCenterSurface.cs',           # 无界面提醒中心表面接缝定义，不参与双窗渲染
        'src/MinminCountdown.Core/ReminderDeliveryCoordinator.cs',      # 无界面提醒送达协调器与指数退避节拍，不参与双窗渲染
        'src/MinminCountdown.Core/ReminderEditing.cs',                  # 仅提醒规则编辑器校验逻辑
        'src/MinminCountdown.Core/SettingsDeploymentEquivalence.cs',    # 仅无界面部署等价比较 CLI
        'src/MinminCountdown.Core/SettingsFileOperations.cs',           # 仅磁盘原子写与备份 I/O
        'src/MinminCountdown.Core/SettingsRecovery.cs',                 # 仅启动损坏设置备份恢复流
        'src/MinminCountdown.Core/SettingsStore.cs',                    # 仅设置文件读写锁编排
        'src/MinminCountdown.Core/SettingsSynchronization.cs'           # 仅跨进程命名互斥体同步
    )
    $actualCoreFiles = @(Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'src\MinminCountdown.Core') -Filter '*.cs' -File |
        Sort-Object Name | ForEach-Object { "src/MinminCountdown.Core/$($_.Name)" })
    $baselineSourceText = [System.IO.File]::ReadAllText((Join-Path $RepositoryRoot 'src\MinminCountdown.WindowVerification\VisualReferenceBaseline.cs'))
    $boundCoreMatches = @([regex]::Matches($baselineSourceText, '"(src/MinminCountdown\.Core/[^"]+\.cs)"') |
        ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    $issues = @(Get-CoreVisualBaselineCoverageIssues -CoreFiles $actualCoreFiles -BoundCorePaths $boundCoreMatches -NonVisualExemptPaths $nonVisualCoreExempt)
    $problems = @($selfTestFailures) + @($issues)
    $detail = if ($problems.Count -eq 0) { "src/MinminCountdown.Core $($actualCoreFiles.Count) 个源码已全部归类（绑定 $($boundCoreMatches.Count) + 非视觉豁免 $($nonVisualCoreExempt.Count)）；自检 3 例通过" } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

# MinminCountdown.csproj 的 <Content> 声明与 Countdown.ReleaseContract.psm1 的 BuildAssets 必须精确集合相等。
function Get-CsprojContentAssetMappings {
    param(
        [Parameter(Mandatory)] [string] $CsprojXmlText,
        [string] $ProjectRelativeDirectory = 'src\MinminCountdown'
    )
    $doc = [xml] $CsprojXmlText
    $virtualRoot = 'C:\countdown-virtual-repo'
    $projectDir = [System.IO.Path]::Combine($virtualRoot, $ProjectRelativeDirectory.Replace('/', '\'))
    $mappings = [System.Collections.Generic.List[object]]::new()
    foreach ($node in @($doc.SelectNodes('//*[local-name()="Content"]'))) {
        $include = [string] $node.GetAttribute('Include')
        if ([string]::IsNullOrWhiteSpace($include)) { continue }
        $fullSource = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($projectDir, $include.Replace('/', '\')))
        $sourceRel = [System.IO.Path]::GetRelativePath($virtualRoot, $fullSource).Replace('/', '\')
        $link = [string] $node.GetAttribute('Link')
        if ([string]::IsNullOrWhiteSpace($link)) {
            $linkChild = $node.SelectSingleNode('./*[local-name()="Link"]')
            if ($null -ne $linkChild) { $link = [string] $linkChild.InnerText }
        }
        $normalizedLink = if ([string]::IsNullOrWhiteSpace($link)) { $sourceRel } else { $link.Replace('/', '\').TrimStart('\') }
        $publishedRel = "app\$normalizedLink"
        $copyMode = [string] $node.GetAttribute('CopyToOutputDirectory')
        if ([string]::IsNullOrWhiteSpace($copyMode)) {
            $copyChild = $node.SelectSingleNode('./*[local-name()="CopyToOutputDirectory"]')
            if ($null -ne $copyChild) { $copyMode = [string] $copyChild.InnerText }
        }
        $mappings.Add([pscustomobject]@{
            SourcePath = $sourceRel
            PublishedPath = $publishedRel
            CopyToOutputDirectory = $copyMode.Trim()
            Mapping = "$sourceRel=>$publishedRel"
        })
    }
    @($mappings)
}

function Get-CsprojBuildAssetParityIssues {
    param(
        [Parameter(Mandatory)] [string] $CsprojXmlText,
        [Parameter(Mandatory)] [AllowEmptyCollection()] [object[]] $ContractBuildAssets,
        [string] $ProjectRelativeDirectory = 'src\MinminCountdown'
    )
    $issues = [System.Collections.Generic.List[string]]::new()
    $csprojEntries = @(Get-CsprojContentAssetMappings -CsprojXmlText $CsprojXmlText -ProjectRelativeDirectory $ProjectRelativeDirectory)
    $csprojSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $csprojEntries) {
        if ($entry.CopyToOutputDirectory -notin @('PreserveNewest', 'Always')) {
            $issues.Add("MinminCountdown.csproj <Content> 缺少有效的 CopyToOutputDirectory（PreserveNewest/Always）：$($entry.Mapping)（实际='$($entry.CopyToOutputDirectory)'）")
        }
        if (-not $csprojSet.Add($entry.Mapping)) {
            $issues.Add("MinminCountdown.csproj 存在重复 <Content> 映射：$($entry.Mapping)")
        }
    }
    $contractSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($asset in $ContractBuildAssets) {
        $mapping = "$($asset.SourcePath)=>$($asset.PublishedPath)"
        if (-not $contractSet.Add($mapping)) {
            $issues.Add("Countdown.ReleaseContract.psm1 BuildAssets 存在重复映射：$mapping")
        }
    }
    foreach ($mapping in ($csprojSet | Sort-Object)) {
        if (-not $contractSet.Contains($mapping)) {
            $issues.Add("MinminCountdown.csproj 多出未登记在 ReleaseContract.BuildAssets 的 <Content>：$mapping")
        }
    }
    foreach ($mapping in ($contractSet | Sort-Object)) {
        if (-not $csprojSet.Contains($mapping)) {
            $issues.Add("ReleaseContract.BuildAssets 声明的资产未出现在 MinminCountdown.csproj <Content>：$mapping")
        }
    }
    @($issues)
}

function Invoke-ToolingCsprojContentParityCheck {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)
    $synthContract = @(
        [pscustomobject]@{ SourcePath = 'assets\a.png'; PublishedPath = 'app\assets\a.png' }
        [pscustomobject]@{ SourcePath = 'countdown-icon.ico'; PublishedPath = 'app\countdown-icon.ico' }
    )
    $synthBaseXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Content Include="..\..\assets\a.png" Link="assets\a.png" CopyToOutputDirectory="PreserveNewest" />
    <Content Include="..\..\countdown-icon.ico" Link="countdown-icon.ico" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
    $synthExtraXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Content Include="..\..\assets\a.png" Link="assets\a.png" CopyToOutputDirectory="PreserveNewest" />
    <Content Include="..\..\countdown-icon.ico" Link="countdown-icon.ico" CopyToOutputDirectory="PreserveNewest" />
    <Content Include="..\..\assets\rogue.png" Link="assets\rogue.png" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
    $synthMissingXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Content Include="..\..\assets\a.png" Link="assets\a.png" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
    $synthWrongLinkXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Content Include="..\..\assets\a.png" Link="wrong\a.png" CopyToOutputDirectory="PreserveNewest" />
    <Content Include="..\..\countdown-icon.ico" Link="countdown-icon.ico" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
    $synthNoCopyXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Content Include="..\..\assets\a.png" Link="assets\a.png" />
    <Content Include="..\..\countdown-icon.ico" Link="countdown-icon.ico" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
    $selfTestFailures = [System.Collections.Generic.List[string]]::new()
    foreach ($case in @(
            @{ Name = 'exact-match'; Issues = 0; Xml = $synthBaseXml },
            @{ Name = 'extra-csproj-content'; Issues = 1; Xml = $synthExtraXml },
            @{ Name = 'missing-csproj-content'; Issues = 1; Xml = $synthMissingXml },
            @{ Name = 'wrong-link-target'; Issues = 2; Xml = $synthWrongLinkXml },
            @{ Name = 'missing-copy-mode'; Issues = 1; Xml = $synthNoCopyXml }
        )) {
        $cnt = @(Get-CsprojBuildAssetParityIssues -CsprojXmlText $case.Xml -ContractBuildAssets $synthContract).Count
        if ($cnt -ne $case.Issues) { $selfTestFailures.Add("self-test $($case.Name): expected $($case.Issues), got $cnt") }
    }

    Import-Module (Join-Path $RepositoryRoot 'Countdown.ReleaseContract.psm1') -Force
    $releaseContract = Get-CountdownReleaseContract
    $csprojPath = Join-Path $RepositoryRoot 'src\MinminCountdown\MinminCountdown.csproj'
    $csprojXml = [System.IO.File]::ReadAllText($csprojPath, [System.Text.Encoding]::UTF8)
    $issues = @(Get-CsprojBuildAssetParityIssues -CsprojXmlText $csprojXml -ContractBuildAssets @($releaseContract.BuildAssets))
    $problems = @($selfTestFailures) + @($issues)
    $detail = if ($problems.Count -eq 0) {
        "MinminCountdown.csproj <Content> 与 ReleaseContract.BuildAssets 精确集合一致（共 $(@($releaseContract.BuildAssets).Count) 项）；自检 5 例通过"
    } else { $problems -join ' | ' }
    [pscustomobject]@{ Passed = ($problems.Count -eq 0); Detail = $detail }
}

Export-ModuleMember -Function `
    Get-CountdownLfUtf8Sha256,
    Invoke-ToolingVisualBaselineFixtureShapeCheck,
    Invoke-ToolingVisualBaselineDesignAnchorsCheck,
    Get-FrozenEvidenceIntegrityProblems,
    Invoke-ToolingVisualBaselineEvidenceBindingsCheck,
    Invoke-ToolingIncrementalAssetsRidGuardCheck,
    Get-CoreVisualBaselineCoverageIssues,
    Invoke-ToolingCoreVisualBaselineCoverageCheck,
    Get-CsprojContentAssetMappings,
    Get-CsprojBuildAssetParityIssues,
    Invoke-ToolingCsprojContentParityCheck
