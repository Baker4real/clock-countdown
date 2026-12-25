#requires -Version 7.0

[CmdletBinding()]
param(
    [string] $AssemblyPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'app/MinminCountdown.dll'),
    [string] $RunnerPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'window-verification/MinminCountdown.WindowVerification.exe')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8

Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteIsolation.psm1') -Force
if ([Environment]::GetEnvironmentVariable('MINMIN_SUITE_ALLOW_UNISOLATED') -eq '1') {
    throw '动效验证夹具拒绝非隔离绕过；必须经官方 ValidationHarness 隔离阶段执行。'
}
Assert-SuiteIsolatedDesktop
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw '弹出层验证反例必须由官方 ValidationHarness 阶段在 STA 隔离桌面中运行。'
}
if (-not (Test-Path -LiteralPath $AssemblyPath -PathType Leaf)) {
    throw "未找到被测应用程序集：$AssemblyPath"
}
if (-not (Test-Path -LiteralPath $RunnerPath -PathType Leaf)) {
    throw "未找到独立窗口验证程序：$RunnerPath。请先运行 IncrementalBuild。"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$resolvedAssembly = (Resolve-Path -LiteralPath $AssemblyPath).Path
$resolvedRunner = (Resolve-Path -LiteralPath $RunnerPath).Path

function Get-CandidateProductAssemblyMvid {
    param([Parameter(Mandatory)] [string] $Path)
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        $peReader = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            if (-not $peReader.HasMetadata) {
                throw "候选程序集不含 .NET 元数据：$Path"
            }
            $metadataReader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($peReader)
            $assemblyName = $metadataReader.GetString($metadataReader.GetAssemblyDefinition().Name)
            if ($assemblyName -cne 'MinminCountdown') {
                throw "候选程序集不是产品程序集 MinminCountdown（实际='$assemblyName'）：$Path"
            }
            return $metadataReader.GetGuid($metadataReader.GetModuleDefinition().Mvid).ToString('D')
        }
        finally {
            $peReader.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

$expectedAppMvid = Get-CandidateProductAssemblyMvid -Path $resolvedAssembly

function Invoke-WindowVerificationSubcommand {
    param(
        [Parameter(Mandatory)] [string] $ExecutablePath,
        [Parameter(Mandatory)] [string[]] $Arguments,
        [int] $TimeoutMilliseconds = 180000
    )

    $startInfo = [Diagnostics.ProcessStartInfo]::new($ExecutablePath)
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8
    $startInfo.StandardErrorEncoding = $utf8
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw "无法启动独立窗口验证子命令：$($Arguments -join ' ')"
        }

        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutMilliseconds)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "独立窗口验证子命令超过 $($TimeoutMilliseconds)ms 未退出：$($Arguments -join ' ')"
        }

        [pscustomobject]@{
            ExitCode = $process.ExitCode
            Stdout = $stdoutTask.GetAwaiter().GetResult()
            Stderr = $stderrTask.GetAwaiter().GetResult()
        }
    }
    finally {
        $process.Dispose()
    }
}

$failures = [Collections.Generic.List[string]]::new()
$contractReport = $null
try {
    $runResult = Invoke-WindowVerificationSubcommand -ExecutablePath $resolvedRunner -Arguments @('--popup-contract', '--expected-app-mvid', $expectedAppMvid)
    if (-not [string]::IsNullOrWhiteSpace($runResult.Stdout)) {
        try {
            $contractReport = $runResult.Stdout | ConvertFrom-Json -Depth 20 -ErrorAction Stop
        }
        catch {
            $failures.Add("弹层动效子命令输出无法解析为 JSON（exit=$($runResult.ExitCode)）：$($_.Exception.Message)")
        }
    }
    else {
        $failures.Add("弹层动效子命令未输出报告（exit=$($runResult.ExitCode)）：$($runResult.Stderr.Trim())")
    }

    if ($null -ne $contractReport) {
        if ([string]::IsNullOrWhiteSpace([string]$contractReport.ProductAssemblyMvid) -or
            -not [string]::Equals([string]$contractReport.ProductAssemblyMvid, $expectedAppMvid, [StringComparison]::OrdinalIgnoreCase)) {
            $failures.Add("弹层动效子命令报告的产品程序集 MVID 与候选程序集不一致（expected=$expectedAppMvid, actual=$($contractReport.ProductAssemblyMvid)）。")
        }
        foreach ($failure in @($contractReport.Failures)) {
            if (-not [string]::IsNullOrWhiteSpace([string] $failure)) {
                $failures.Add([string] $failure)
            }
        }
        if ($runResult.ExitCode -ne 0 -and @($contractReport.Failures).Count -eq 0) {
            $failures.Add("弹层动效子命令异常退出（exit=$($runResult.ExitCode)）：$($runResult.Stderr.Trim())")
        }
    }
}
catch {
    $failures.Add("弹层动效子命令执行失败：$($_.Exception.Message)")
}

$trayMenu = $null
try {
    & (Join-Path $PSScriptRoot 'Test-CountdownTrayMenu.ps1') -AssemblyPath $resolvedAssembly -RunnerPath $resolvedRunner |
        ForEach-Object { $trayMenu = $_ }
}
catch {
    $failures.Add($_.Exception.Message)
}
if ($null -eq $trayMenu) {
    $failures.Add('托盘菜单验证未返回可回读的报告。')
}

$validationEntryPointReport = $null
try {
    $validationEntryPointReport = & (Join-Path $PSScriptRoot 'Test-CountdownValidationEntryPoint.ps1') `
        -RunnerPath $resolvedRunner |
        Out-String |
        ConvertFrom-Json
    if (-not [bool] $validationEntryPointReport.Valid) {
        $failures.Add('窗口验证入口的快照/恢复异常边界未通过。')
    }
}
catch {
    $failures.Add("窗口验证入口负例：$($_.Exception.Message)")
}

[pscustomobject]@{
    Suite = 'PopupValidationContract'
    AssemblyPath = $resolvedAssembly
    AssemblySHA256 = (Get-FileHash -LiteralPath $resolvedAssembly -Algorithm SHA256).Hash
    AssemblyMvid = $expectedAppMvid
    RunnerPath = $resolvedRunner
    RunnerSHA256 = (Get-FileHash -LiteralPath $resolvedRunner -Algorithm SHA256).Hash
    RunnerProductAssemblyMvid = if ($null -ne $contractReport) { $contractReport.ProductAssemblyMvid } else { $null }
    HarnessSHA256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    Results = if ($null -ne $contractReport) { $contractReport.Results } else { @() }
    CaptureComposite = if ($null -ne $contractReport) { $contractReport.CaptureComposite } else { $null }
    ClosedPopupResults = if ($null -ne $contractReport) { $contractReport.ClosedPopupResults } else { @() }
    PopupCollectibility = if ($null -ne $contractReport) { $contractReport.PopupCollectibility } else { $null }
    FloatingNoteWorkspaceCollectibility = if ($null -ne $contractReport) { $contractReport.FloatingNoteWorkspaceCollectibility } else { $null }
    ToolTipCollectibility = if ($null -ne $contractReport) { $contractReport.ToolTipCollectibility } else { $null }
    Motion = if ($null -ne $contractReport) { $contractReport.Motion } else { $null }
    TrayMenu = $trayMenu
    ValidationEntryPoint = $validationEntryPointReport
    Failures = @($failures)
    Passed = $failures.Count -eq 0
} | ConvertTo-Json -Depth 12
if ($failures.Count -gt 0) {
    throw ($failures -join [Environment]::NewLine)
}
