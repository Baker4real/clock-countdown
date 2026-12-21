#requires -Version 7.0

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-CountdownBuildDotnet {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot,
        [string]$DotnetExe
    )

    $candidates = [System.Collections.Generic.List[object]]::new()
    $pathCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not [string]::IsNullOrWhiteSpace($DotnetExe)) {
        $candidates.Add([pscustomobject]@{ Path = $DotnetExe; Source = 'parameter' })
    } elseif (-not [string]::IsNullOrWhiteSpace($env:COUNTDOWN_DOTNET_EXE)) {
        $candidates.Add([pscustomobject]@{ Path = $env:COUNTDOWN_DOTNET_EXE; Source = 'COUNTDOWN_DOTNET_EXE' })
    } else {
        $candidates.Add([pscustomobject]@{ Path = 'D:\Codex\tools\dotnet\10.0\dotnet.exe'; Source = 'managed' })
    }
    if ($null -ne $pathCommand) {
        $candidates.Add([pscustomobject]@{ Path = [string]$pathCommand.Source; Source = 'PATH' })
    }

    foreach ($candidate in $candidates) {
        $candidateText = [string]$candidate.Path
        $candidatePath = if ([System.IO.Path]::IsPathRooted($candidateText)) {
            [System.IO.Path]::GetFullPath($candidateText)
        } else {
            [System.IO.Path]::GetFullPath((Join-Path $RepositoryRoot $candidateText))
        }
        if (Test-Path -LiteralPath $candidatePath -PathType Leaf) {
            return [pscustomobject]@{
                Path = $candidatePath
                Source = [string]$candidate.Source
            }
        }
    }
    throw "未找到可用 dotnet：$([string]($candidates | ForEach-Object Path) -join ', ')"
}

function Get-CountdownBuildSdkRequirement {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepositoryRoot)

    $globalJson = Join-Path $RepositoryRoot 'global.json'
    if (-not (Test-Path -LiteralPath $globalJson -PathType Leaf)) {
        throw "未找到 global.json：$globalJson"
    }
    $document = Get-Content -Raw -LiteralPath $globalJson | ConvertFrom-Json -Depth 8
    if ($null -eq $document.sdk -or [string]::IsNullOrWhiteSpace([string]$document.sdk.version)) {
        throw "global.json 缺少 sdk.version：$globalJson"
    }
    $version = [System.Version]::Parse([string]$document.sdk.version)
    $rollForward = if ([string]::IsNullOrWhiteSpace([string]$document.sdk.rollForward)) { 'patch' } else { [string]$document.sdk.rollForward }
    $allowPrerelease = if ($null -eq $document.sdk.allowPrerelease) { $false } else { [bool]$document.sdk.allowPrerelease }
    return [pscustomobject]@{
        Version = $version
        VersionText = [string]$document.sdk.version
        RollForward = $rollForward
        AllowPrerelease = $allowPrerelease
        Path = $globalJson
    }
}

function Get-CountdownDotnetSdkVersion {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$DotnetPath,
        [Parameter(Mandatory)][string]$RepositoryRoot
    )

    $previousLocation = Get-Location
    try {
        Set-Location -LiteralPath $RepositoryRoot
        $output = @(& $DotnetPath '--version' 2>&1)
        $exitCode = $LASTEXITCODE
    } finally {
        Set-Location -LiteralPath $previousLocation.Path
    }
    if ($exitCode -ne 0 -or $output.Count -eq 0) {
        throw "dotnet --version 失败：path=$DotnetPath exit=$exitCode output=$($output -join ' ')"
    }
    $versionText = ([string]$output[-1]).Trim()
    try { $version = [System.Version]::Parse($versionText) } catch { throw "dotnet --version 输出非法：$versionText" }
    return [pscustomobject]@{ Version = $version; VersionText = $versionText }
}

function Test-CountdownSdkVersionMatch {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][System.Version]$Actual,
        [Parameter(Mandatory)][System.Version]$Required,
        [Parameter(Mandatory)][string]$RollForward
    )

    $matches = switch ($RollForward) {
        'disable' { $Actual -eq $Required }
        'patch' { $Actual.Major -eq $Required.Major -and $Actual.Minor -eq $Required.Minor -and [math]::Floor($Actual.Build / 100) -eq [math]::Floor($Required.Build / 100) -and $Actual -ge $Required }
        'latestPatch' { $Actual.Major -eq $Required.Major -and $Actual.Minor -eq $Required.Minor -and [math]::Floor($Actual.Build / 100) -eq [math]::Floor($Required.Build / 100) -and $Actual -ge $Required }
        'feature' { $Actual.Major -eq $Required.Major -and $Actual.Minor -eq $Required.Minor -and $Actual.Build -ge $Required.Build }
        'latestFeature' { $Actual.Major -eq $Required.Major -and $Actual.Minor -eq $Required.Minor -and $Actual.Build -ge $Required.Build }
        'minor' { $Actual.Major -eq $Required.Major -and ($Actual.Minor -gt $Required.Minor -or ($Actual.Minor -eq $Required.Minor -and $Actual.Build -ge $Required.Build)) }
        'latestMinor' { $Actual.Major -eq $Required.Major -and ($Actual.Minor -gt $Required.Minor -or ($Actual.Minor -eq $Required.Minor -and $Actual.Build -ge $Required.Build)) }
        'major' { $Actual -ge $Required }
        'latestMajor' { $Actual -ge $Required }
        default { $false }
    }
    return [bool]$matches
}

function Get-CountdownBuildPaths {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepositoryRoot)

    $root = [System.IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\')
    $projects = @('MinminCountdown.Core', 'MinminCountdown', 'MinminCountdown.Verification', 'MinminCountdown.WindowVerification') | ForEach-Object { Join-Path $root "src\$_" }
    $paths = [System.Collections.Generic.List[string]]::new()
    $paths.Add((Join-Path $root 'app'))
    $paths.Add((Join-Path $root 'verification'))
    $paths.Add((Join-Path $root 'window-verification'))
    foreach ($project in $projects) {
        $paths.Add((Join-Path $project 'bin'))
        $paths.Add((Join-Path $project 'obj'))
    }
    return [pscustomobject]@{
        RepositoryRoot = $root
        Projects = @($projects)
        CleanCandidates = @($paths)
        ExistingCleanCandidates = @($paths | Where-Object { Test-Path -LiteralPath $_ -PathType Container })
    }
}

# 载荷清单记录的提交标识（#276）：构建根是 Git 工作树顶层时取 HEAD，工作树有任何改动（含未跟踪文件）时加 -dirty。
# 构建根不是工作树顶层（例如从 git archive 导出的源码、或嵌在别的仓库里）或找不到 git 时返回 $null，表示未知。
function Get-CountdownBuildSourceCommit {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepositoryRoot)

    if ($null -eq (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) { return $null }
    # 不在工作树里时 git 以 128 退出，这是要识别的情况，不是错误。
    $PSNativeCommandUseErrorActionPreference = $false
    # --show-cdup 在顶层输出空行，只含 ASCII，不受控制台代码页影响。
    $cdup = @(& git -C $RepositoryRoot rev-parse --show-cdup 2>$null)
    if ($LASTEXITCODE -ne 0 -or ($cdup -join '').Trim() -ne '') { return $null }
    $head = @(& git -C $RepositoryRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or $head.Count -ne 1 -or [string]$head[0] -notmatch '^[0-9a-f]{40,64}$') { return $null }
    $changes = @(& git -C $RepositoryRoot --no-optional-locks status --porcelain=v1 --untracked-files=all 2>$null)
    if ($LASTEXITCODE -ne 0) { return $null }
    if ($changes.Count -gt 0) { return "$($head[0])-dirty" }
    return [string]$head[0]
}

function Read-CountdownSafeDeletePolicy {
    [CmdletBinding()]
    param([string]$PolicyPath = 'D:\agents\projects\统一环境\managed\safe-tree-delete\policy.json')

    if (-not (Test-Path -LiteralPath $PolicyPath -PathType Leaf)) {
        throw "未找到 safe-tree-delete policy：$PolicyPath"
    }
    $policy = Get-Content -Raw -LiteralPath $PolicyPath | ConvertFrom-Json -Depth 32
    if ([string]$policy.artifactType -cne 'env-governance.codex-safe-tree-delete-policy') { throw 'safe-delete policy artifact 非法。' }
    if ($policy.schemaVersion -notin @(3, 4, 5) -or $policy.entries -isnot [array] -or @($policy.entries).Count -eq 0) {
        throw 'safe-delete policy schema 或 entries 非法。'
    }
    return $policy
}

function Get-CountdownSafeDeleteCheck {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepositoryRoot,
        [Parameter(Mandatory)][string[]]$Candidates,
        [string]$PolicyPath = 'D:\agents\projects\统一环境\managed\safe-tree-delete\policy.json',
        [string]$RunEvidenceCapabilityRoot = 'D:\agents\run-evidence',
        [switch]$RequireClean
    )

    $result = [ordered]@{ PolicyPath = $PolicyPath; Available = $false; Entries = @(); Failures = @() }
    try { $policy = Read-CountdownSafeDeletePolicy -PolicyPath $PolicyPath; $result.Available = $true }
    catch { $result.Failures += $_.Exception.Message; return [pscustomobject]$result }

    $resolvedRunEvidenceRoot = [System.IO.Path]::GetFullPath($RunEvidenceCapabilityRoot).TrimEnd('\')
    $resolvedRunEvidencePrefix = $resolvedRunEvidenceRoot + '\'
    $runEvidenceEntry = @($policy.entries | Where-Object { [System.IO.Path]::GetFullPath([string]$_.capabilityRoot).TrimEnd('\') -ieq $resolvedRunEvidenceRoot })

    foreach ($candidate in $Candidates) {
        $full = [System.IO.Path]::GetFullPath($candidate)
        $fullTrimmed = $full.TrimEnd('\')
        $entry = @($policy.entries | Where-Object { [System.IO.Path]::GetFullPath([string]$_.capabilityRoot).TrimEnd('\') -ieq $fullTrimmed })
        $exists = Test-Path -LiteralPath $full -PathType Container
        $registered = $entry.Count -eq 1
        $item = [ordered]@{ Path = $full; Exists = $exists; Registered = $registered; Depth = $null; MinimumDepth = $null; Purpose = $null; EntryId = $null; Valid = $true }
        if ($registered) {
            $item.EntryId = [string]$entry[0].id; $item.MinimumDepth = [int]$entry[0].minimumDescendantDepth; $item.Purpose = [string]$entry[0].rootDeletionPurpose; $item.Depth = 0
            if ($exists -and ($item.MinimumDepth -ne 0 -or $item.Purpose -cne 'rebuildable-build-output')) {
                $item.Valid = $false
                if ($RequireClean) { $result.Failures += "构建目录 capability root 的策略用途/深度不适用于清理：$full" }
            }
            if ($exists -and @($entry[0].deniedExactPaths | Where-Object { [System.IO.Path]::GetFullPath([string]$_).TrimEnd('\') -ieq $fullTrimmed }).Count -gt 0) {
                $item.Valid = $false
                if ($RequireClean) { $result.Failures += "构建目录命中 safe-delete denylist：$full" }
            }
        }
        elseif ($runEvidenceEntry.Count -eq 1 -and $fullTrimmed.StartsWith($resolvedRunEvidencePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $registered = $true
            $item.Registered = $true
            $relativeSegments = @($fullTrimmed.Substring($resolvedRunEvidencePrefix.Length) -split '[\\/]' | Where-Object { $_ -ne '' })
            $depth = $relativeSegments.Count
            $item.EntryId = [string]$runEvidenceEntry[0].id; $item.MinimumDepth = [int]$runEvidenceEntry[0].minimumDescendantDepth; $item.Purpose = [string]$runEvidenceEntry[0].rootDeletionPurpose; $item.Depth = $depth
            if ($exists -and $depth -lt $item.MinimumDepth) {
                $item.Valid = $false
                if ($RequireClean) { $result.Failures += "构建目录在 capability root 下的后代深度不足（depth=$depth, minimum=$($item.MinimumDepth)）：$full" }
            }
            $deniedAncestors = @($runEvidenceEntry[0].deniedExactPaths | Where-Object {
                $denied = [System.IO.Path]::GetFullPath([string]$_).TrimEnd('\')
                $fullTrimmed -ieq $denied -or $fullTrimmed.StartsWith($denied + '\', [System.StringComparison]::OrdinalIgnoreCase)
            })
            if ($exists -and $deniedAncestors.Count -gt 0) {
                $item.Valid = $false
                if ($RequireClean) { $result.Failures += "构建目录命中 safe-delete denylist：$full" }
            }
        }
        if ($RequireClean -and $exists -and -not $registered) { $item.Valid = $false; $result.Failures += "构建目录未登记 capability root：$full" }
        $result.Entries += [pscustomobject]$item
    }
    return [pscustomobject]$result
}

function Test-CountdownProjectAssetsJsonHasRid {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$JsonText,
        [string]$RuntimeIdentifier = 'win-x64'
    )

    if ([string]::IsNullOrWhiteSpace($JsonText)) {
        return $false
    }
    try {
        $document = $JsonText | ConvertFrom-Json -Depth 12
        if ($null -eq $document -or $null -eq $document.targets) {
            return $false
        }
        $suffix = '/' + $RuntimeIdentifier
        foreach ($prop in $document.targets.PSObject.Properties) {
            if ($prop.Name.EndsWith($suffix, [System.StringComparison]::OrdinalIgnoreCase)) {
                return $true
            }
        }
        return $false
    }
    catch {
        return $false
    }
}

function Test-CountdownProjectAssetsHasRid {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$AssetsPath,
        [string]$RuntimeIdentifier = 'win-x64'
    )

    if (-not (Test-Path -LiteralPath $AssetsPath -PathType Leaf)) {
        return $false
    }
    try {
        $jsonText = [System.IO.File]::ReadAllText($AssetsPath, [System.Text.Encoding]::UTF8)
        return Test-CountdownProjectAssetsJsonHasRid -JsonText $jsonText -RuntimeIdentifier $RuntimeIdentifier
    }
    catch {
        return $false
    }
}

Export-ModuleMember -Function Resolve-CountdownBuildDotnet,Get-CountdownBuildSdkRequirement,Get-CountdownDotnetSdkVersion,Test-CountdownSdkVersionMatch,Get-CountdownBuildPaths,Get-CountdownBuildSourceCommit,Read-CountdownSafeDeletePolicy,Get-CountdownSafeDeleteCheck,Test-CountdownProjectAssetsJsonHasRid,Test-CountdownProjectAssetsHasRid
