#requires -Version 7.0

[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $DotnetPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module -Name (Join-Path $PSScriptRoot 'tools\Countdown.SuiteIsolation.psm1') -Force
Import-Module -Name (Join-Path $PSScriptRoot 'tools\Countdown.BuildPreflight.psm1') -Force
Assert-SuiteIsolatedDesktop

if ([string]::IsNullOrWhiteSpace($DotnetPath)) {
    $DotnetPath = (Resolve-CountdownBuildDotnet -RepositoryRoot $PSScriptRoot).Path
}
if (-not (Test-Path -LiteralPath $DotnetPath -PathType Leaf)) {
    throw "未找到受管 dotnet：$DotnetPath"
}

$sourceOutputDir = Join-Path $PSScriptRoot "src\MinminCountdown.WindowVerification\bin\$Configuration\net10.0-windows\win-x64"
$applicationDll = Join-Path $sourceOutputDir 'MinminCountdown.WindowVerification.dll'
$productDll = Join-Path $sourceOutputDir 'MinminCountdown.dll'
if (-not (Test-Path -LiteralPath $applicationDll -PathType Leaf)) {
    throw "未找到源码窗口验证 DLL：$applicationDll。请先构建 MinminCountdown.WindowVerification.csproj。"
}
if (-not (Test-Path -LiteralPath $productDll -PathType Leaf)) {
    throw "未找到源码产品 DLL：$productDll。请先构建 MinminCountdown.WindowVerification.csproj。"
}

$expectedRunnerPath = [System.IO.Path]::GetFullPath($applicationDll)
$expectedProductPath = [System.IO.Path]::GetFullPath($productDll)
$expectedRunnerSha256 = (Get-FileHash -LiteralPath $expectedRunnerPath -Algorithm SHA256).Hash
$expectedProductSha256 = (Get-FileHash -LiteralPath $expectedProductPath -Algorithm SHA256).Hash

$temporaryRoot = Join-Path ([System.IO.Path]::GetTempPath()) 'clock-countdown-source-validation'
[System.IO.Directory]::CreateDirectory($temporaryRoot) | Out-Null
$runId = [guid]::NewGuid().ToString('N')
$settingsPath = Join-Path $temporaryRoot "$runId.settings.json"
$diagnosticPath = Join-Path $temporaryRoot "$runId.application.jsonl"
$rootSettingsPath = Join-Path $PSScriptRoot 'settings.json'

function Get-RootSettingsSnapshot {
    if (-not (Test-Path -LiteralPath $rootSettingsPath -PathType Leaf)) {
        return $null
    }

    $item = Get-Item -LiteralPath $rootSettingsPath
    [pscustomobject]@{
        Length = $item.Length
        LastWriteTimeUtc = $item.LastWriteTimeUtc
        Sha256 = (Get-FileHash -LiteralPath $rootSettingsPath -Algorithm SHA256).Hash
    }
}

function Assert-RootSettingsUnchanged {
    param([AllowNull()] [object] $Before)

    $after = Get-RootSettingsSnapshot
    if (($null -eq $Before) -ne ($null -eq $after) -or
        ($null -ne $Before -and (
            $Before.Length -ne $after.Length -or
            $Before.LastWriteTimeUtc -ne $after.LastWriteTimeUtc -or
            $Before.Sha256 -ne $after.Sha256))) {
        throw '源码空设置冒烟改变了权威根 settings.json，验证已闭锁。'
    }
}

$rootSettingsBefore = Get-RootSettingsSnapshot
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
try {
    # 轻量级源码空设置冒烟：验证源码树构建出的真实二进制身份（路径 + SHA-256）、
    # 首次空设置路径双窗（管理窗口 + 悬浮窗）正常创建与关闭且零未处理异常，以及权威根 settings.json 逐字节未变。
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($DotnetPath)
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8NoBom
    $startInfo.StandardErrorEncoding = $utf8NoBom
    foreach ($arg in @($expectedRunnerPath, '--source-smoke', '--settings-file', $settingsPath, '--diagnostic-log-path', $diagnosticPath)) {
        [void] $startInfo.ArgumentList.Add($arg)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw '无法启动源码空设置冒烟进程。'
        }
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(120000)) {
            try { $process.Kill($true) } catch { }
            [void] $process.WaitForExit(5000)
            throw '源码空设置冒烟超过 120 秒未退出。'
        }
        $validationOutput = $stdoutTask.GetAwaiter().GetResult()
        $validationStderr = $stderrTask.GetAwaiter().GetResult()
        $validationExitCode = $process.ExitCode
    }
    finally {
        $process.Dispose()
    }

    if ($validationExitCode -ne 0) {
        throw "源码空设置冒烟失败（exit=$validationExitCode）：$($validationOutput.Trim()) $($validationStderr.Trim())"
    }

    $report = $validationOutput | ConvertFrom-Json
    if (-not [bool] $report.Valid) {
        throw '源码空设置冒烟报告 Valid 不为真。'
    }
    if ([string] $report.Mode -cne 'SourceSmoke') {
        throw "源码空设置冒烟 Mode 不匹配：$($report.Mode)"
    }
    if ([System.IO.Path]::GetFullPath([string] $report.RunnerAssemblyPath) -ine $expectedRunnerPath -or
        [string] $report.RunnerAssemblySha256 -ine $expectedRunnerSha256) {
        throw "源码窗口验证程序集身份不匹配：actual=($($report.RunnerAssemblyPath), $($report.RunnerAssemblySha256)), expected=($expectedRunnerPath, $expectedRunnerSha256)"
    }
    if ([System.IO.Path]::GetFullPath([string] $report.ProductAssemblyPath) -ine $expectedProductPath -or
        [string] $report.ProductAssemblySha256 -ine $expectedProductSha256) {
        throw "源码产品程序集身份不匹配：actual=($($report.ProductAssemblyPath), $($report.ProductAssemblySha256)), expected=($expectedProductPath, $expectedProductSha256)"
    }
    if (-not [bool] $report.MainWindowCreatedAndClosed -or -not [bool] $report.FloatingWindowCreatedAndClosed) {
        throw '源码空设置冒烟未完成双窗创建与关闭。'
    }
    if (-not [bool] $report.EmptySettingsConserved -or (Test-Path -LiteralPath $settingsPath -PathType Leaf)) {
        throw '源码空设置冒烟意外写出了临时设置文件。'
    }
    if ([int] $report.LoadedCountdowns -ne 0 -or [int] $report.LoadedNotes -ne 0 -or [int] $report.LoadedTags -ne 0) {
        throw "源码空设置冒烟未加载干净的空设置（counts=$($report.LoadedCountdowns)/$($report.LoadedNotes)/$($report.LoadedTags)）。"
    }
    if (-not [bool] $report.WindowIconLoaded) {
        throw '源码空设置冒烟未加载窗口图标。'
    }

    if (-not (Test-Path -LiteralPath $diagnosticPath -PathType Leaf)) {
        throw "源码空设置冒烟未写出诊断日志：$diagnosticPath"
    }
    $diagnosticEntries = @(Get-Content -LiteralPath $diagnosticPath -Encoding UTF8 | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_ | ConvertFrom-Json })
    $diagnosticEvents = @($diagnosticEntries | ForEach-Object { [string] $_.event })
    if ($diagnosticEvents -notcontains 'SourceSmokeCompleted' -or $diagnosticEvents -notcontains 'ValidationResourcesReleased') {
        throw "源码空设置冒烟诊断日志缺少关键生命周期事件：$($diagnosticEvents -join ',')"
    }
    if ($diagnosticEvents -contains 'FatalUnhandledException') {
        throw '源码空设置冒烟诊断日志包含 FatalUnhandledException。'
    }

    $validationOutput.Trim()
}
finally {
    foreach ($path in @(
            $settingsPath,
            "$settingsPath.tmp",
            "$settingsPath.backup1",
            "$settingsPath.backup2",
            "$settingsPath.backup2.tmp",
            "$settingsPath.backup2.rollback",
            $diagnosticPath,
            "$diagnosticPath.1",
            "$diagnosticPath.2",
            "$diagnosticPath.3"
        )) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            Remove-Item -LiteralPath $path -Force
        }
    }
    if (Test-Path -LiteralPath "$settingsPath.tmp" -PathType Container) {
        [System.IO.Directory]::Delete("$settingsPath.tmp", $false)
    }
    Assert-RootSettingsUnchanged -Before $rootSettingsBefore
}
