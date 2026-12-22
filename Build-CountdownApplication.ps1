#requires -Version 7.0

[CmdletBinding()]
param(
    [string] $DotnetExe,
    [switch] $Clean,
    [switch] $Incremental
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'tools\Countdown.BuildPreflight.psm1') -Force

if ($Incremental -and $Clean) {
    throw '-Incremental 与 -Clean 互斥：增量构建不清理受管构建目录，发布收口仍走全量 -Clean。'
}
if ($Incremental) {
    Write-Output 'BUILD_MODE=incremental（本地迭代开发：跳过受管清理、保留增量编译；产物不用于发布收口，收口仍走全量 -Clean + R2R）'
}

function Write-BuildSegmentTiming {
    param([Parameter(Mandatory)] [string] $Name)
    $now = $script:buildSegmentStopwatch.Elapsed
    $seconds = ($now - $script:buildSegmentStart).TotalSeconds
    $script:buildSegmentStart = $now
    Write-Output ("BUILD_SEGMENT_SECONDS {0}={1}" -f $Name, $seconds.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture))
}

function Get-FastFileSha256 {
    param([Parameter(Mandatory)] [string] $LiteralPath)
    $stream = [System.IO.File]::Open($LiteralPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        return [System.Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($stream))
    }
    finally {
        $stream.Dispose()
    }
}

$script:buildFastHashTypeLoaded = $false
function Initialize-CountdownBuildFastHash {
    if ($script:buildFastHashTypeLoaded -or ('CountdownBuildFastHash' -as [type])) {
        $script:buildFastHashTypeLoaded = $true
        return
    }
    $csSource = @'
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

public static class CountdownBuildFastHash
{
    public static string[] ComputeRelativeAndSha256(string baseDirectory, string[] fullPaths, string prefix, int maxDegree)
    {
        if (fullPaths == null || fullPaths.Length == 0)
        {
            return Array.Empty<string>();
        }
        var results = new string[fullPaths.Length];
        int degree = Math.Max(1, Math.Min(maxDegree, fullPaths.Length));
        Action<int> work = i =>
        {
            string fullPath = fullPaths[i];
            string sha;
            using (var stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                sha = Convert.ToHexString(SHA256.HashData(stream));
            }
            string rel = Path.GetRelativePath(baseDirectory, fullPath).Replace('/', '\\');
            results[i] = prefix + rel + "\0" + sha;
        };
        if (degree <= 1 || fullPaths.Length < 24)
        {
            for (int i = 0; i < fullPaths.Length; i++) work(i);
        }
        else
        {
            Parallel.For(0, fullPaths.Length, new ParallelOptions { MaxDegreeOfParallelism = degree }, work);
        }
        return results;
    }
}
'@
    $cacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'minmin-addtype-cache'
    $hashBytes = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes("v1`n$csSource"))
    $hashHex = [System.Convert]::ToHexString($hashBytes).Substring(0, 16)
    $dllPath = Join-Path $cacheDir "CountdownBuildFastHash-$hashHex.dll"
    if (Test-Path -LiteralPath $dllPath -PathType Leaf) {
        try {
            [void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dllPath))
            $script:buildFastHashTypeLoaded = $true
            return
        }
        catch { }
    }
    try {
        [void][System.IO.Directory]::CreateDirectory($cacheDir)
        $tmpDll = Join-Path $cacheDir ("CountdownBuildFastHash-$hashHex." + [guid]::NewGuid().ToString('N') + '.tmp.dll')
        try {
            Add-Type -TypeDefinition $csSource -Language CSharp -OutputAssembly $tmpDll -ErrorAction Stop
            try { [System.IO.File]::Move($tmpDll, $dllPath, $false) } catch { }
            [void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dllPath))
            $script:buildFastHashTypeLoaded = $true
            return
        }
        finally {
            if (Test-Path -LiteralPath $tmpDll -PathType Leaf) {
                try { [System.IO.File]::Delete($tmpDll) } catch { }
            }
        }
    }
    catch {
        Add-Type -TypeDefinition $csSource -Language CSharp -ErrorAction Stop
        $script:buildFastHashTypeLoaded = $true
    }
}

function Get-CountdownHashedEntries {
    param(
        [Parameter(Mandatory)] [string] $BaseDirectory,
        [Parameter(Mandatory)] [string[]] $FullPaths,
        [Parameter(Mandatory)] [AllowEmptyString()] [string] $Prefix
    )
    if ($FullPaths.Count -eq 0) {
        return @()
    }
    Initialize-CountdownBuildFastHash
    $pairs = [CountdownBuildFastHash]::ComputeRelativeAndSha256($BaseDirectory, $FullPaths, $Prefix, 4)
    $results = [System.Collections.Generic.List[object]]::new($pairs.Length)
    foreach ($pair in $pairs) {
        $sep = $pair.IndexOf([char]0)
        $results.Add([pscustomobject]@{
            RelativePath = $pair.Substring(0, $sep)
            Sha256 = $pair.Substring($sep + 1)
        })
    }
    return $results.ToArray()
}

function Start-CountdownDotnetBackgroundProcess {
    param(
        [Parameter(Mandatory)] [string] $DotnetPath,
        [Parameter(Mandatory)] [string] $WorkingDirectory,
        [Parameter(Mandatory)] [string[]] $ArgumentList,
        [Parameter(Mandatory)] [string] $Label
    )
    $psi = [System.Diagnostics.ProcessStartInfo]::new($DotnetPath)
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    foreach ($arg in $ArgumentList) {
        [void]$psi.ArgumentList.Add($arg)
    }
    $proc = [System.Diagnostics.Process]::new()
    $proc.StartInfo = $psi
    if (-not $proc.Start()) {
        $proc.Dispose()
        throw "$Label 无法启动后台 dotnet 进程。"
    }
    [pscustomobject]@{
        Label = $Label
        Process = $proc
        StdoutTask = $proc.StandardOutput.ReadToEndAsync()
        StderrTask = $proc.StandardError.ReadToEndAsync()
        Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    }
}

function Complete-CountdownDotnetBackgroundProcess {
    param([Parameter(Mandatory)] [object] $Handle)
    $Handle.Process.WaitForExit()
    $Handle.Stopwatch.Stop()
    $stdout = $Handle.StdoutTask.GetAwaiter().GetResult()
    $stderr = $Handle.StderrTask.GetAwaiter().GetResult()
    $exitCode = $Handle.Process.ExitCode
    if (-not [string]::IsNullOrWhiteSpace($stdout)) {
        Write-Output $stdout.TrimEnd()
    }
    if ($exitCode -ne 0) {
        $detail = (@($stdout, $stderr) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join [Environment]::NewLine
        throw "$($Handle.Label) 失败，退出码：$exitCode`n$detail"
    }
}

function Get-CountdownBuildInputFingerprint {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [Parameter(Mandatory)] [string] $DotnetPath,
        [Parameter(Mandatory)] [object[]] $AssetManifest
    )
    $rootFull = [System.IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\')
    $paths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($fixedRelative in @(
            'global.json',
            'Build-CountdownApplication.ps1',
            'Countdown.ReleaseContract.psm1',
            'tools\Countdown.BuildPreflight.psm1',
            'docs\third-party\H.NotifyIcon\2.4.1\LICENSE.md')) {
        $candidate = Join-Path $rootFull $fixedRelative
        if ([System.IO.File]::Exists($candidate)) {
            [void]$paths.Add([System.IO.Path]::GetFullPath($candidate))
        }
    }
    foreach ($asset in $AssetManifest) {
        [void]$paths.Add([System.IO.Path]::GetFullPath([string]$asset.Source))
    }
    $srcRoot = Join-Path $rootFull 'src'
    foreach ($file in [System.IO.Directory]::EnumerateFiles($srcRoot, '*', [System.IO.SearchOption]::AllDirectories)) {
        $rel = [System.IO.Path]::GetRelativePath($srcRoot, $file)
        if ($rel -match '(^|[\\/])(bin|obj)([\\/]|$)') { continue }
        [void]$paths.Add([System.IO.Path]::GetFullPath($file))
    }
    $dotnetItem = Get-Item -LiteralPath $DotnetPath
    $builder = [System.Text.StringBuilder]::new()
    [void]$builder.Append('dotnet').Append([char]0).Append($dotnetItem.FullName).Append('|').Append($dotnetItem.Length).Append('|').Append($dotnetItem.LastWriteTimeUtc.Ticks).Append([char]10)
    $hashedEntries = Get-CountdownHashedEntries -BaseDirectory $rootFull -FullPaths ([string[]]@($paths)) -Prefix ''
    $sorted = @($hashedEntries | Sort-Object -Property RelativePath)
    foreach ($entry in $sorted) {
        [void]$builder.Append($entry.RelativePath).Append([char]0).Append($entry.Sha256).Append([char]10)
    }
    return [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($builder.ToString())))
}

function Get-CountdownRestoreFingerprint {
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [Parameter(Mandatory)] [string] $DotnetPath
    )
    $rootFull = [System.IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\')
    $dotnetItem = Get-Item -LiteralPath $DotnetPath
    $builder = [System.Text.StringBuilder]::new()
    [void]$builder.Append('dotnet=').Append($dotnetItem.FullName).Append('|').Append($dotnetItem.Length).Append('|runners=fdd-singlefile').Append([char]10)
    foreach ($rel in @(
            'global.json',
            'src\MinminCountdown.Core\MinminCountdown.Core.csproj',
            'src\MinminCountdown\MinminCountdown.csproj',
            'src\MinminCountdown.Verification\MinminCountdown.Verification.csproj',
            'src\MinminCountdown.WindowVerification\MinminCountdown.WindowVerification.csproj')) {
        $full = Join-Path $rootFull $rel
        [void]$builder.Append($rel).Append([char]0).Append((Get-FastFileSha256 -LiteralPath $full)).Append([char]10)
    }
    return [System.Convert]::ToHexString(
        [System.Security.Cryptography.SHA256]::HashData(
            [System.Text.Encoding]::UTF8.GetBytes($builder.ToString())))
}

function Get-CountdownThirdPartyLicenseFiles {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $RestoredAssets
    )

    # Pin the actual package license bytes, not a license URL or the latest package.
    # H.NotifyIcon's three nupkgs omit the license, so their shared upstream text is vendored below.
    $packages = @(
        @{
            Id = 'CommunityToolkit.Mvvm'; Version = '8.4.2'
            Commit = '35dfe7b12da0e64384bfaec7ebc0883196a89f9f'
            Files = [ordered]@{
                'License.md' = '651997EF19DBB9ECB8DD660DBC86444A65AF21F18CFE08DAA69BF201CD5CFDFC'
                'ThirdPartyNotices.txt' = '7774F8B0AB66BFB47EC154CE24A2D6D574FEBC44A74D940B8A037D1C56756163'
            }
        }
        @{
            Id = 'WPF-UI'; Version = '4.3.0'
            Commit = '153baadeaf475875a81a4605881ca5c2dbe53972'
            Files = [ordered]@{
                'LICENSE.md' = 'EFB68DBCCB1BE73CD78729B76F39720132126BACFF8194EED934323BAB6455B7'
                'ThirdPartyNotices.txt' = '871E788E025383423FAE377A97229DAFCB9254687CE917D63EBBF7B10F34C588'
            }
        }
        @{
            Id = 'WPF-UI.Abstractions'; Version = '4.3.0'
            Commit = '153baadeaf475875a81a4605881ca5c2dbe53972'
            Files = [ordered]@{
                'LICENSE.md' = 'EFB68DBCCB1BE73CD78729B76F39720132126BACFF8194EED934323BAB6455B7'
                'ThirdPartyNotices.txt' = '871E788E025383423FAE377A97229DAFCB9254687CE917D63EBBF7B10F34C588'
            }
        }
        @{ Id = 'H.NotifyIcon.Wpf'; Version = '2.4.1'; Commit = 'bcaaabecf16566dd910a3798fe874014e251b28d'; Files = @{} }
        @{ Id = 'H.NotifyIcon'; Version = '2.4.1'; Commit = 'bcaaabecf16566dd910a3798fe874014e251b28d'; Files = @{} }
        @{ Id = 'H.GeneratedIcons.System.Drawing'; Version = '2.4.1'; Commit = 'bcaaabecf16566dd910a3798fe874014e251b28d'; Files = @{} }
    )
    $files = [System.Collections.Generic.List[object]]::new()
    foreach ($package in $packages) {
        $identity = "$($package.Id)/$($package.Version)"
        $cachePath = "$($package.Id.ToLowerInvariant())/$($package.Version)"
        if (-not $RestoredAssets.libraries.Contains($identity) -or
            $RestoredAssets.libraries[$identity].type -ne 'package' -or
            $RestoredAssets.libraries[$identity].path -ne $cachePath) {
            throw "发布许可证包版本或缓存路径不符合固定清单：$identity"
        }
        $packageDirectory = $null
        $nuspecName = $package.Id.ToLowerInvariant() + '.nuspec'
        foreach ($folder in $RestoredAssets.packageFolders.Keys) {
            $candidate = Join-Path $folder $cachePath
            if (Test-Path -LiteralPath (Join-Path $candidate $nuspecName) -PathType Leaf) {
                $packageDirectory = $candidate
                break
            }
        }
        if (-not $packageDirectory) {
            throw "本次还原的 NuGet cache 缺少发布许可证来源包：$identity"
        }
        $nuspec = [xml](Get-Content -LiteralPath (Join-Path $packageDirectory $nuspecName) -Raw -Encoding UTF8)
        $metadata = $nuspec.package.metadata
        if ([string]$metadata.id -ne $package.Id -or [string]$metadata.version -ne $package.Version -or
            [string]$metadata.license.type -ne 'expression' -or [string]$metadata.license.InnerText -ne 'MIT' -or
            [string]$metadata.repository.commit -ne $package.Commit) {
            throw "发布许可证来源包的身份、许可证或源码提交发生变化：$identity"
        }
        foreach ($license in $package.Files.GetEnumerator()) {
            $files.Add([pscustomobject]@{
                Source = Join-Path $packageDirectory $license.Key
                RelativePath = Join-Path 'licenses' "$identity/$($license.Key)"
                SHA256 = [string]$license.Value
            })
        }
    }
    $files.Add([pscustomobject]@{
        Source = Join-Path $RepositoryRoot 'docs/third-party/H.NotifyIcon/2.4.1/LICENSE.md'
        RelativePath = Join-Path 'licenses' 'H.NotifyIcon/2.4.1/LICENSE.md'
        SHA256 = 'B41F5ADB8391601E3C693462925317E4CBE446270BCD646BDB8D02572821FE80'
    })
    foreach ($file in $files) {
        if (-not (Test-Path -LiteralPath $file.Source -PathType Leaf)) {
            throw "发布缺少许可证或 notices 源文件：$($file.Source)"
        }
        if ((Get-FastFileSha256 -LiteralPath $file.Source) -ne $file.SHA256) {
            throw "发布许可证哈希不符合已核实来源：$($file.Source)"
        }
    }
    return $files.ToArray()
}

$dotnetResolution = Resolve-CountdownBuildDotnet -RepositoryRoot $PSScriptRoot -DotnetExe $DotnetExe
$dotnet = $dotnetResolution.Path

$env:DOTNET_ROOT = Split-Path -Parent $dotnet
if (-not $env:DOTNET_CLI_HOME -and (Test-Path -LiteralPath 'D:\Codex\.dotnet-cli' -PathType Container)) {
    $env:DOTNET_CLI_HOME = 'D:\Codex\.dotnet-cli'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$coreProject = Join-Path $PSScriptRoot 'src\MinminCountdown.Core\MinminCountdown.Core.csproj'
$applicationProject = Join-Path $PSScriptRoot 'src\MinminCountdown\MinminCountdown.csproj'
$verificationProject = Join-Path $PSScriptRoot 'src\MinminCountdown.Verification\MinminCountdown.Verification.csproj'
$windowVerificationProject = Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\MinminCountdown.WindowVerification.csproj'
$applicationOutput = Join-Path $PSScriptRoot 'app'
$verificationOutput = Join-Path $PSScriptRoot 'verification'
$windowVerificationOutput = Join-Path $PSScriptRoot 'window-verification'
$applicationAssetsOutput = Join-Path $applicationOutput 'assets'

# -Clean 必须先于发布契约加载。导入时会读取 app\published-payload.json；
# 残留清单若仍列出已淘汰文件，会在清理前把构建打停。
$buildSegmentStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$buildSegmentStart = $buildSegmentStopwatch.Elapsed

if ($Clean) {
    $safeTreeDelete = 'D:\Codex\.codex\scripts\invoke-safe-tree-delete.ps1'
    $runEvidenceCapabilityRoot = 'D:\agents\run-evidence'
    if (-not (Test-Path -LiteralPath $safeTreeDelete -PathType Leaf)) {
        throw "未找到受管构建目录清理入口：$safeTreeDelete"
    }
    $buildPaths = Get-CountdownBuildPaths -RepositoryRoot $PSScriptRoot
    $managedCleanCandidates = @($buildPaths.CleanCandidates)
    $expectedCleanPaths = @($buildPaths.CleanCandidates | ForEach-Object { [System.IO.Path]::GetFullPath($_) })
    $repositoryRootPrefix = [System.IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\') + '\'
    $runEvidenceRootPrefix = [System.IO.Path]::GetFullPath($runEvidenceCapabilityRoot).TrimEnd('\') + '\'
    $cleanupBatches = [ordered]@{}
    foreach ($cleanPath in $managedCleanCandidates) {
        if (-not (Test-Path -LiteralPath $cleanPath -PathType Container)) { continue }
        $resolvedCleanPath = [System.IO.Path]::GetFullPath($cleanPath)
        if (-not $resolvedCleanPath.StartsWith($repositoryRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "拒绝清理仓库外构建目录：$resolvedCleanPath"
        }
        if ($resolvedCleanPath -notin $expectedCleanPaths) {
            throw "拒绝清理非受管构建目录：$resolvedCleanPath"
        }
        $cleanupCapabilityRoot = if ($resolvedCleanPath.StartsWith($runEvidenceRootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            $runEvidenceCapabilityRoot
        }
        else {
            $resolvedCleanPath
        }
        if (-not $cleanupBatches.Contains($cleanupCapabilityRoot)) {
            $cleanupBatches[$cleanupCapabilityRoot] = [System.Collections.Generic.List[string]]::new()
        }
        $cleanupBatches[$cleanupCapabilityRoot].Add($resolvedCleanPath)
    }
    if ($cleanupBatches.Count -eq 1) {
        foreach ($batchEntry in $cleanupBatches.GetEnumerator()) {
            $cleanupCapabilityRoot = [string]$batchEntry.Key
            $batchTargets = @($batchEntry.Value)
            $batchLabel = $batchTargets -join ', '
            # 删除门的全局锁被别的会话的长批次占着时，门等 2 分钟后报 deployment-mutex-acquire-timeout。
            # 这不是本次构建的错：只对这一种拒绝有限重试，其余失败照旧立即抛出。
            $cleanupAttempts = 5
            for ($cleanupAttempt = 1; ; $cleanupAttempt++) {
                $cleanupJson = & $safeTreeDelete `
                    -Mode BatchPurge `
                    -TargetPaths ($batchTargets -join '::') `
                    -CapabilityRoot $cleanupCapabilityRoot `
                    -ConfirmApply `
                    -ConfirmPurge `
                    -Json | Out-String
                $cleanupExitCode = $LASTEXITCODE
                if ($cleanupExitCode -eq 0) { break }
                $refusal = $null
                try { $refusal = $cleanupJson | ConvertFrom-Json -ErrorAction Stop } catch { }
                $gateBusy = $null -ne $refusal -and $null -ne $refusal.PSObject.Properties['refusalReason'] -and
                    $refusal.refusalReason -eq 'deployment-mutex-acquire-timeout'
                if (-not $gateBusy -or $cleanupAttempt -ge $cleanupAttempts) {
                    throw "受管构建目录清理失败：$batchLabel（退出码 $cleanupExitCode，第 $cleanupAttempt 次尝试）：$($cleanupJson.Trim())"
                }
                Write-Host "删除门锁被别的会话占用（$($cleanupJson.Trim())），第 $cleanupAttempt/$cleanupAttempts 次尝试未取得，继续等待。"
            }
            $cleanup = $cleanupJson | ConvertFrom-Json
            if (-not $cleanup.completed -or $cleanup.purgedCount -ne $batchTargets.Count) {
                throw "受管构建目录未完成清理：$batchLabel：$($cleanupJson.Trim())"
            }
        }
    }
    elseif ($cleanupBatches.Count -gt 1) {
        $allCleanTargets = [System.Collections.Generic.List[string]]::new()
        foreach ($batchEntry in $cleanupBatches.GetEnumerator()) {
            foreach ($targetItem in @($batchEntry.Value)) {
                $allCleanTargets.Add([string]$targetItem)
            }
        }
        $batchTargets = @($allCleanTargets)
        $batchLabel = $batchTargets -join ', '
        $cleanupAttempts = 5
        for ($cleanupAttempt = 1; ; $cleanupAttempt++) {
            $cleanupJson = & $safeTreeDelete `
                -Mode BatchPurge `
                -TargetPaths ($batchTargets -join '::') `
                -AllowMultipleCapabilityRoots `
                -ConfirmApply `
                -ConfirmPurge `
                -Json | Out-String
            $cleanupExitCode = $LASTEXITCODE
            if ($cleanupExitCode -eq 0) { break }
            $refusal = $null
            try { $refusal = $cleanupJson | ConvertFrom-Json -ErrorAction Stop } catch { }
            $gateBusy = $null -ne $refusal -and $null -ne $refusal.PSObject.Properties['refusalReason'] -and
                $refusal.refusalReason -eq 'deployment-mutex-acquire-timeout'
            if (-not $gateBusy -or $cleanupAttempt -ge $cleanupAttempts) {
                throw "受管构建目录清理失败：$batchLabel（退出码 $cleanupExitCode，第 $cleanupAttempt 次尝试）：$($cleanupJson.Trim())"
            }
            Write-Host "删除门锁被别的会话占用（$($cleanupJson.Trim())），第 $cleanupAttempt/$cleanupAttempts 次尝试未取得，继续等待。"
        }
        $cleanup = $cleanupJson | ConvertFrom-Json
        if (-not $cleanup.completed -or $cleanup.purgedCount -ne $batchTargets.Count) {
            throw "受管构建目录未完成清理：$batchLabel：$($cleanupJson.Trim())"
        }
    }
}
Write-BuildSegmentTiming -Name 'ManagedClean'

Import-Module (Join-Path $PSScriptRoot 'Countdown.ReleaseContract.psm1') -Force
$releaseContract = Get-CountdownReleaseContract
$assetManifest = @(
    foreach ($asset in $releaseContract.BuildAssets) {
        $source = Join-Path $PSScriptRoot $asset.SourcePath
        $target = Join-Path $PSScriptRoot $asset.PublishedPath
        [pscustomobject]@{
            Source = $source
            Target = $target
            RelativePath = [System.IO.Path]::GetRelativePath($applicationOutput, $target)
        }
    }
)

if (-not (Test-Path -LiteralPath $applicationProject -PathType Leaf)) {
    throw "未找到 C# WPF 项目：$applicationProject"
}
if (-not (Test-Path -LiteralPath $verificationProject -PathType Leaf)) {
    throw "未找到 C# 验证项目：$verificationProject"
}
if (-not (Test-Path -LiteralPath $windowVerificationProject -PathType Leaf)) {
    throw "未找到独立窗口验证项目：$windowVerificationProject"
}
foreach ($asset in $assetManifest) {
    if (-not (Test-Path -LiteralPath $asset.Source -PathType Leaf)) {
        throw "未找到发布资产：$($asset.Source)"
    }
}
$applicationProjectXml = [xml] (Get-Content -Raw -LiteralPath $applicationProject)
$applicationProjectDirectory = Split-Path -Parent $applicationProject
$projectAssetMappings = @(
    $applicationProjectXml.SelectNodes('/Project/ItemGroup/Content') |
        ForEach-Object {
            $sourcePath = [System.IO.Path]::GetFullPath((Join-Path $applicationProjectDirectory ([string] $_.Include)))
            $sourceRelativePath = [System.IO.Path]::GetRelativePath($PSScriptRoot, $sourcePath)
            $publishedRelativePath = Join-Path 'app' ([string] $_.Link)
            "$sourceRelativePath=>$publishedRelativePath"
        } |
        Sort-Object
)
$contractAssetMappings = @(
    $releaseContract.BuildAssets |
        ForEach-Object { "$($_.SourcePath)=>$($_.PublishedPath)" } |
        Sort-Object
)
if (($projectAssetMappings -join ',') -ne ($contractAssetMappings -join ',')) {
    throw "C# 项目必须显式打包发布契约声明的 $($contractAssetMappings.Count) 个应用资产，且不得使用通配。"
}

$application = Join-Path $applicationOutput 'MinminCountdown.exe'
$applicationDllPath = Join-Path $applicationOutput 'MinminCountdown.dll'
$sourceApplicationDll = Join-Path $PSScriptRoot 'src\MinminCountdown\bin\Release\net10.0-windows\MinminCountdown.dll'
$verification = Join-Path $verificationOutput 'MinminCountdown.Verification.exe'
$windowVerification = Join-Path $windowVerificationOutput 'MinminCountdown.WindowVerification.exe'
$sourceWindowVerificationDll = Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\bin\Release\net10.0-windows\win-x64\MinminCountdown.WindowVerification.dll'
$payloadManifestPath = Join-Path $applicationOutput 'published-payload.json'
$buildCachePath = Join-Path $applicationProjectDirectory 'obj\countdown-build-cache.json'
$restoreStatePath = Join-Path $applicationProjectDirectory 'obj\countdown-restore-state.json'
$enableReadyToRun = -not [bool]$Incremental
$readyToRunArg = if ($enableReadyToRun) { 'true' } else { 'false' }
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$currentInputFingerprint = Get-CountdownBuildInputFingerprint -RepositoryRoot $PSScriptRoot -DotnetPath $dotnet -AssetManifest $assetManifest

if ($Incremental -and (Test-Path -LiteralPath $buildCachePath -PathType Leaf) -and (Test-Path -LiteralPath $payloadManifestPath -PathType Leaf)) {
    $cacheHit = $false
    $cachedState = $null
    $cachedPayloadDoc = $null
    try {
        $cachedState = [System.IO.File]::ReadAllText($buildCachePath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
        $cachedPayloadDoc = [System.IO.File]::ReadAllText($payloadManifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
        if ($cachedState.SchemaVersion -eq 1 -and
            [string]$cachedState.InputFingerprint -ceq $currentInputFingerprint -and
            [string]$cachedPayloadDoc.aggregateSha256 -ceq [string]$cachedState.PayloadAggregateSha256 -and
            (Test-Path -LiteralPath $application -PathType Leaf) -and
            (Test-Path -LiteralPath $applicationDllPath -PathType Leaf) -and
            (Test-Path -LiteralPath $sourceApplicationDll -PathType Leaf) -and
            (Test-Path -LiteralPath $verification -PathType Leaf) -and
            (Test-Path -LiteralPath $windowVerification -PathType Leaf) -and
            (Test-Path -LiteralPath $sourceWindowVerificationDll -PathType Leaf) -and
            (Get-FastFileSha256 -LiteralPath $applicationDllPath) -ceq [string]$cachedState.ApplicationDllSha256 -and
            (Get-FastFileSha256 -LiteralPath $sourceApplicationDll) -ceq [string]$cachedState.SourceDllSha256 -and
            (Get-FastFileSha256 -LiteralPath $verification) -ceq [string]$cachedState.VerificationExeSha256 -and
            (Get-FastFileSha256 -LiteralPath $windowVerification) -ceq [string]$cachedState.WindowVerificationExeSha256 -and
            (Get-FastFileSha256 -LiteralPath $sourceWindowVerificationDll) -ceq [string]$cachedState.SourceWindowVerificationDllSha256) {
            $expectedPayloadMap = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
            foreach ($entry in @($cachedPayloadDoc.files)) {
                $expectedPayloadMap[[string]$entry.path] = [string]$entry.sha256
            }
            $diskFiles = @(Get-ChildItem -LiteralPath $applicationOutput -File -Recurse | Where-Object { $_.Name -ne 'published-payload.json' })
            if ($diskFiles.Count -eq $expectedPayloadMap.Count) {
                $allMatch = $true
                $diskHashes = Get-CountdownHashedEntries -BaseDirectory $applicationOutput -FullPaths ([string[]]@($diskFiles | ForEach-Object { $_.FullName })) -Prefix 'app\'
                foreach ($diskHash in $diskHashes) {
                    $expectedSha = $null
                    if (-not $expectedPayloadMap.TryGetValue($diskHash.RelativePath, [ref]$expectedSha) -or
                        $diskHash.Sha256 -cne $expectedSha) {
                        $allMatch = $false
                        break
                    }
                }
                if ($allMatch) {
                    foreach ($contentRoot in @(
                            $windowVerificationOutput,
                            (Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\bin\Release\net10.0-windows\win-x64'))) {
                        if (-not (Test-Path -LiteralPath (Join-Path $contentRoot 'assets') -PathType Container) -or
                            -not (Test-Path -LiteralPath (Join-Path $contentRoot 'holiday-data') -PathType Container) -or
                            -not (Test-Path -LiteralPath (Join-Path $contentRoot 'countdown-icon.ico') -PathType Leaf)) {
                            $allMatch = $false
                            break
                        }
                    }
                }
                $cacheHit = $allMatch
            }
        }
    }
    catch {
        $cacheHit = $false
    }

    if ($cacheHit) {
        $currentCommit = Get-CountdownBuildSourceCommit -RepositoryRoot $PSScriptRoot
        if ([string]$cachedPayloadDoc.commit -cne [string]$currentCommit) {
            $updatedPayloadDoc = [ordered]@{
                schemaVersion = 1
                commit = $currentCommit
                aggregateSha256 = [string]$cachedPayloadDoc.aggregateSha256
                files = @($cachedPayloadDoc.files | ForEach-Object { [ordered]@{ path = [string]$_.path; sha256 = [string]$_.sha256 } })
            }
            [System.IO.File]::WriteAllText($payloadManifestPath, ($updatedPayloadDoc | ConvertTo-Json -Depth 6), $utf8NoBom)
        }
        $assetResults = foreach ($asset in $assetManifest) {
            $targetItem = Get-Item -LiteralPath $asset.Target
            [pscustomobject]@{
                RelativePath = $asset.RelativePath
                Length = $targetItem.Length
                SHA256 = Get-FastFileSha256 -LiteralPath $asset.Target
            }
        }
        Write-Output 'INCREMENTAL_CACHE_HIT=true'
        Write-BuildSegmentTiming -Name 'DotnetRestore'
        Write-BuildSegmentTiming -Name 'SharedWinX64Build'
        Write-BuildSegmentTiming -Name 'ApplicationPublish'
        Write-BuildSegmentTiming -Name 'SourceDllBuild'
        Write-Output "PUBLISHED_PAYLOAD_COUNT=$(@($cachedPayloadDoc.files).Count)"
        Write-Output "PUBLISHED_PAYLOAD_AGGREGATE=$([string]$cachedState.PayloadAggregateSha256)"
        Write-Output "PUBLISHED_LICENSE_COUNT=$([int]$cachedState.LicenseCount)"
        Write-BuildSegmentTiming -Name 'AssetValidationAndPayloadHash'
        Write-BuildSegmentTiming -Name 'VerificationPublish'
        Write-BuildSegmentTiming -Name 'WindowVerificationPublish'
        (Get-Item -LiteralPath $application, $verification, $windowVerification | Select-Object FullName, Length, LastWriteTime | Format-Table -AutoSize | Out-String).TrimEnd()
        ($assetResults | Format-Table -AutoSize | Out-String).TrimEnd()
        $cachedBuildReceipt = [ordered]@{
            SchemaVersion = 1
            Mode = 'Incremental'
            Clean = $false
            ReadyToRun = [bool]$cachedState.ReadyToRun
            ApplicationDllSha256 = [string]$cachedState.ApplicationDllSha256
            PayloadAggregateSha256 = [string]$cachedState.PayloadAggregateSha256
        }
        Write-Output ('COUNTDOWN_BUILD_RECEIPT=' + ($cachedBuildReceipt | ConvertTo-Json -Compress))
        return
    }
}

$currentRestoreFingerprint = Get-CountdownRestoreFingerprint -RepositoryRoot $PSScriptRoot -DotnetPath $dotnet
$allAssetsRestored = $Incremental -and
    (Test-Path -LiteralPath $restoreStatePath -PathType Leaf) -and
    ([System.IO.File]::ReadAllText($restoreStatePath, [System.Text.Encoding]::UTF8).Trim() -ceq $currentRestoreFingerprint) -and
    (Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path $PSScriptRoot 'src\MinminCountdown.Core\obj\project.assets.json')) -and
    (Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path $PSScriptRoot 'src\MinminCountdown\obj\project.assets.json')) -and
    (Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path $PSScriptRoot 'src\MinminCountdown.Verification\obj\project.assets.json')) -and
    (Test-CountdownProjectAssetsHasRid -AssetsPath (Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\obj\project.assets.json'))

if (-not $allAssetsRestored) {
    # 本机验证 runner 走框架依赖单文件（减少 R2R 与运行时副本开销），最后再以自包含 R2R 还原主应用，
    # 确保 Core 与 MinminCountdown 的 obj\project.assets.json 始终保持 win-x64 自包含与 R2R 图。
    & $dotnet restore $verificationProject -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "MinminCountdown.Verification 还原失败，退出码：$LASTEXITCODE" }
    & $dotnet restore $windowVerificationProject -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "MinminCountdown.WindowVerification 还原失败，退出码：$LASTEXITCODE" }
    & $dotnet restore $applicationProject -r win-x64 -p:SelfContained=true -p:PublishSingleFile=false -p:PublishReadyToRun=true -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "MinminCountdown 还原失败，退出码：$LASTEXITCODE" }
    [System.IO.File]::WriteAllText($restoreStatePath, $currentRestoreFingerprint, $utf8NoBom)
}
Write-BuildSegmentTiming -Name 'DotnetRestore'

# Build win-x64 Core + MinminCountdown once first with deterministic no-debug flags,
# skipping redundant self-contained runtime pack copies in bin\ (dotnet publish copies the exact
# CleanR2R runtime payload into app\, saving ~409 duplicate files from bin\ and ManagedClean),
# then run SourceDllBuild, ApplicationPublish, VerificationPublish, and WindowVerificationPublish
# in parallel across disjoint output directories.
$noSourceRevisionProperty = '-p:' + 'IncludeSourceRevisionInInformationalVersion=false'
& $dotnet build $applicationProject -c Release -r win-x64 --self-contained true --no-restore `
    -p:CopyLocalLockFileAssemblies=false `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=$readyToRunArg `
    $noSourceRevisionProperty `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -nologo -v quiet
if ($LASTEXITCODE -ne 0) {
    throw "C# WPF win-x64 共享编译失败，退出码：$LASTEXITCODE"
}
Write-BuildSegmentTiming -Name 'SharedWinX64Build'

$sourceDllHandle = $null
$appPublishHandle = $null
$verPublishHandle = $null
try {
    $sourceDllHandle = Start-CountdownDotnetBackgroundProcess `
        -DotnetPath $dotnet `
        -WorkingDirectory $PSScriptRoot `
        -Label '源码 DLL 构建' `
        -ArgumentList @(
            'build', $applicationProject, '-c', 'Release',
            '--no-restore', '-p:BuildProjectReferences=false',
            '-m:2',
            $noSourceRevisionProperty,
            '-p:DebugType=None',
            '-p:DebugSymbols=false',
            '-nologo', '-v', 'quiet'
        )

    $appPublishHandle = Start-CountdownDotnetBackgroundProcess `
        -DotnetPath $dotnet `
        -WorkingDirectory $PSScriptRoot `
        -Label 'C# WPF 发布' `
        -ArgumentList @(
            'publish', $applicationProject, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
            '--no-restore', '--no-build',
            '-m:2',
            '-p:PublishSingleFile=false',
            "-p:PublishReadyToRun=$readyToRunArg",
            '-p:IncludeSourceRevisionInInformationalVersion=false',
            '-p:DebugType=None',
            '-p:DebugSymbols=false',
            '-nologo', '-v', 'quiet',
            '-o', $applicationOutput
        )

    $verPublishHandle = Start-CountdownDotnetBackgroundProcess `
        -DotnetPath $dotnet `
        -WorkingDirectory $PSScriptRoot `
        -Label 'C# 验证程序发布' `
        -ArgumentList @(
            'publish', $verificationProject, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
            '--no-restore', '-p:BuildProjectReferences=false',
            '-m:2',
            '-p:PublishSingleFile=true',
            '-p:IncludeSourceRevisionInInformationalVersion=false',
            '-p:DebugType=None',
            '-p:DebugSymbols=false',
            '-nologo', '-v', 'quiet',
            '-o', $verificationOutput
        )

    # #273：独立 WPF 验证宿主单独发布；纯 C# Verification 保持无窗口且不引用这个产品项目。
    # 两个本机验证 runner 不进办公室交付包，使用框架依赖单文件跳过独立运行时与 CrossGen2；产品 app\ 仍保持自包含 CleanR2R。
    & $dotnet publish $windowVerificationProject -c Release -r win-x64 --self-contained false `
        --no-restore `
        -p:BuildProjectReferences=false `
        -m:2 `
        -p:ValidateExecutableReferencesMatchSelfContained=false `
        -p:PublishSingleFile=true `
        -p:IncludeSourceRevisionInInformationalVersion=false `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -nologo -v quiet `
        -o $windowVerificationOutput
    if ($LASTEXITCODE -ne 0) {
        throw "独立窗口验证程序发布失败，退出码：$LASTEXITCODE"
    }
    Write-BuildSegmentTiming -Name 'WindowVerificationPublish'

    Complete-CountdownDotnetBackgroundProcess -Handle $sourceDllHandle
    if (-not (Test-Path -LiteralPath $sourceApplicationDll -PathType Leaf)) {
        throw "源码构建未生成 validate-only DLL：$sourceApplicationDll"
    }
    Write-BuildSegmentTiming -Name 'SourceDllBuild'

    Complete-CountdownDotnetBackgroundProcess -Handle $appPublishHandle
    Write-BuildSegmentTiming -Name 'ApplicationPublish'

    Complete-CountdownDotnetBackgroundProcess -Handle $verPublishHandle
    Write-BuildSegmentTiming -Name 'VerificationPublish'
}
finally {
    foreach ($handle in @($sourceDllHandle, $appPublishHandle, $verPublishHandle)) {
        if ($null -ne $handle -and $null -ne $handle.Process) {
            try { if (-not $handle.Process.HasExited) { $handle.Process.Kill($true) } } catch { }
            $handle.Process.Dispose()
        }
    }
}

if (-not (Test-Path -LiteralPath $application -PathType Leaf)) {
    throw "发布未生成应用程序：$application"
}
if (-not (Test-Path -LiteralPath $verification -PathType Leaf)) {
    throw "发布未生成验证程序：$verification"
}
if (-not (Test-Path -LiteralPath $windowVerification -PathType Leaf)) {
    throw "发布未生成独立窗口验证程序：$windowVerification"
}

$restoredAssetsPath = Join-Path $applicationProjectDirectory 'obj/project.assets.json'
$restoredAssets = Get-Content -LiteralPath $restoredAssetsPath -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
$thirdPartyLicenseFiles = @(Get-CountdownThirdPartyLicenseFiles -RepositoryRoot $PSScriptRoot -RestoredAssets $restoredAssets)
$expectedLicensePaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($license in $thirdPartyLicenseFiles) {
    $target = Join-Path $applicationOutput $license.RelativePath
    $targetDirectory = Split-Path -Parent $target
    if (-not (Test-Path -LiteralPath $targetDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null
    }
    Copy-Item -LiteralPath $license.Source -Destination $target -Force
    if ((Get-FastFileSha256 -LiteralPath $target) -ne $license.SHA256) {
        throw "发布许可证复制校验失败：$target"
    }
    [void]$expectedLicensePaths.Add([System.IO.Path]::GetRelativePath($applicationOutput, $target))
}
$publishedLicenseFiles = @(Get-ChildItem -LiteralPath (Join-Path $applicationOutput 'licenses') -File -Recurse)
foreach ($publishedLicense in $publishedLicenseFiles) {
    $relativePath = [System.IO.Path]::GetRelativePath($applicationOutput, $publishedLicense.FullName)
    if (-not $expectedLicensePaths.Contains($relativePath)) {
        throw "发布包含未声明许可证文件：$relativePath"
    }
}
if ($publishedLicenseFiles.Count -ne $thirdPartyLicenseFiles.Count) {
    throw "发布许可证数量无效：期望 $($thirdPartyLicenseFiles.Count)，实际 $($publishedLicenseFiles.Count)。"
}

foreach ($asset in $assetManifest) {
    $target = $asset.Target
    $targetDirectory = Split-Path -Parent $target
    if (-not (Test-Path -LiteralPath $targetDirectory -PathType Container)) {
        New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null
    }
    Copy-Item -LiteralPath $asset.Source -Destination $target -Force
}

$expectedAssetPaths = [System.Collections.Generic.HashSet[string]]::new(
    [System.StringComparer]::OrdinalIgnoreCase
)
foreach ($asset in $assetManifest) {
    [void] $expectedAssetPaths.Add($asset.RelativePath)
}

# 资产所在的程序目录子目录（assets、holiday-data）只能含契约声明的文件；app\ 根下的随包文件（图标）由下方逐个核对。
$directoryAssets = @($assetManifest | Where-Object { $_.RelativePath.Contains('\') })
$assetDirectoryNames = @($directoryAssets | ForEach-Object { $_.RelativePath.Split('\')[0] } | Sort-Object -Unique)
$publishedAssets = @(
    foreach ($assetDirectoryName in $assetDirectoryNames) {
        Get-ChildItem -LiteralPath (Join-Path $applicationOutput $assetDirectoryName) -File -Recurse
    }
)
if ($publishedAssets.Count -ne $directoryAssets.Count) {
    throw "发布资产数量无效：期望 $($directoryAssets.Count)，实际 $($publishedAssets.Count)。"
}

$payloadFullPaths = [string[]]@(
    [System.IO.Directory]::EnumerateFiles($applicationOutput, '*', [System.IO.SearchOption]::AllDirectories) |
        Where-Object { -not [System.String]::Equals([System.IO.Path]::GetFileName($_), 'published-payload.json', [System.StringComparison]::OrdinalIgnoreCase) }
)
$payloadFiles = @(
    Get-CountdownHashedEntries -BaseDirectory $applicationOutput -FullPaths $payloadFullPaths -Prefix 'app\' |
        ForEach-Object {
            [pscustomobject]@{
                path = $_.RelativePath
                sha256 = $_.Sha256
            }
        } |
        Sort-Object -Property path
)
$payloadHashByPath = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($payloadFile in $payloadFiles) {
    $payloadHashByPath[$payloadFile.path] = $payloadFile.sha256
}
$assetResults = foreach ($asset in $assetManifest) {
    $target = $asset.Target
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
        throw "发布缺少资产：$target"
    }
    $sourceHash = Get-FastFileSha256 -LiteralPath $asset.Source
    $payloadKey = 'app\' + $asset.RelativePath.Replace('/', '\')
    $targetHash = if ($payloadHashByPath.ContainsKey($payloadKey)) { $payloadHashByPath[$payloadKey] } else { Get-FastFileSha256 -LiteralPath $target }
    if ($sourceHash -ne $targetHash) {
        throw "发布资产校验失败：$target"
    }
    $targetItem = Get-Item -LiteralPath $target
    [pscustomobject]@{
        RelativePath = $asset.RelativePath
        Length = $targetItem.Length
        SHA256 = $targetHash
    }
}

foreach ($publishedAsset in $publishedAssets) {
    $relativePath = [System.IO.Path]::GetRelativePath(
        $applicationOutput,
        $publishedAsset.FullName
    )
    if (-not $expectedAssetPaths.Contains($relativePath)) {
        throw "发布包含未声明资产：$relativePath"
    }
}

$sourcesMetadata = Join-Path $applicationAssetsOutput 'floating-plush\SOURCES.md'
if (Test-Path -LiteralPath $sourcesMetadata) {
    throw "发布不得包含资产来源说明：$sourcesMetadata"
}
$payloadAggregateBuilder = [System.Text.StringBuilder]::new()
foreach ($payloadFile in $payloadFiles) {
    [void]$payloadAggregateBuilder.Append($payloadFile.path)
    [void]$payloadAggregateBuilder.Append([char]0)
    [void]$payloadAggregateBuilder.Append($payloadFile.sha256)
    [void]$payloadAggregateBuilder.Append([char]10)
}
$payloadAggregate = [BitConverter]::ToString(
    [System.Security.Cryptography.SHA256]::HashData(
        [System.Text.Encoding]::UTF8.GetBytes($payloadAggregateBuilder.ToString()))
).Replace('-', '')
$payloadDocument = [ordered]@{
    schemaVersion = 1
    # 载荷清单是已安装版本的唯一记录：提交标识供状态命令回答“装的是哪个提交”（#276）。
    commit = Get-CountdownBuildSourceCommit -RepositoryRoot $PSScriptRoot
    aggregateSha256 = $payloadAggregate
    files = @($payloadFiles | ForEach-Object { [ordered]@{ path = $_.path; sha256 = $_.sha256 } })
}
[System.IO.File]::WriteAllText(
    $payloadManifestPath,
    ($payloadDocument | ConvertTo-Json -Depth 6),
    $utf8NoBom)

# The validation runner is deliberately not an office payload. Its real WPF scenes
# read the same built assets as the candidate product, without compiling those
# assets or validation types back into the product assembly.
$windowVerificationContentRoots = @(
    $windowVerificationOutput,
    (Join-Path $PSScriptRoot 'src\MinminCountdown.WindowVerification\bin\Release\net10.0-windows\win-x64')
)
foreach ($contentRoot in $windowVerificationContentRoots) {
    if (-not (Test-Path -LiteralPath $contentRoot -PathType Container)) { continue }
    foreach ($contentDirectory in @('assets', 'holiday-data')) {
        Copy-Item -LiteralPath (Join-Path $applicationOutput $contentDirectory) `
            -Destination $contentRoot -Recurse -Force
    }
    Copy-Item -LiteralPath (Join-Path $applicationOutput 'countdown-icon.ico') `
        -Destination $contentRoot -Force
}

$applicationDllSha256 = if ($payloadHashByPath.ContainsKey('app\MinminCountdown.dll')) {
    $payloadHashByPath['app\MinminCountdown.dll']
}
else {
    Get-FastFileSha256 -LiteralPath $applicationDllPath
}
$cacheRecord = [ordered]@{
    SchemaVersion = 1
    InputFingerprint = $currentInputFingerprint
    ReadyToRun = $enableReadyToRun
    ApplicationDllSha256 = $applicationDllSha256
    SourceDllSha256 = Get-FastFileSha256 -LiteralPath $sourceApplicationDll
    VerificationExeSha256 = Get-FastFileSha256 -LiteralPath $verification
    WindowVerificationExeSha256 = Get-FastFileSha256 -LiteralPath $windowVerification
    SourceWindowVerificationDllSha256 = Get-FastFileSha256 -LiteralPath $sourceWindowVerificationDll
    PayloadAggregateSha256 = $payloadAggregate
    LicenseCount = $thirdPartyLicenseFiles.Count
}
[System.IO.File]::WriteAllText($buildCachePath, ($cacheRecord | ConvertTo-Json -Depth 4), $utf8NoBom)

Write-Output "PUBLISHED_PAYLOAD_COUNT=$($payloadFiles.Count)"
Write-Output "PUBLISHED_PAYLOAD_AGGREGATE=$payloadAggregate"
Write-Output "PUBLISHED_LICENSE_COUNT=$($thirdPartyLicenseFiles.Count)"
Write-BuildSegmentTiming -Name 'AssetValidationAndPayloadHash'

(Get-Item -LiteralPath $application, $verification, $windowVerification | Select-Object FullName, Length, LastWriteTime | Format-Table -AutoSize | Out-String).TrimEnd()
($assetResults | Format-Table -AutoSize | Out-String).TrimEnd()
# 仅所有构建与资产校验成功后写出，套件据此区分实际全量收尾和增量开发。
# 部署入口（#285）只送套件测过的那份构建输出：部署时程序目录的聚合哈希要等于这里记下的值。
$buildReceipt = [ordered]@{
    SchemaVersion = 1
    Mode = if ($Clean) { 'CleanR2R' } elseif ($Incremental) { 'Incremental' } else { 'R2RWithoutClean' }
    Clean = [bool]$Clean
    ReadyToRun = $enableReadyToRun
    ApplicationDllSha256 = $applicationDllSha256
    PayloadAggregateSha256 = $payloadAggregate
}
Write-Output ('COUNTDOWN_BUILD_RECEIPT=' + ($buildReceipt | ConvertTo-Json -Compress))
