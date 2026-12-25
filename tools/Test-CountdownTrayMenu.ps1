#requires -Version 7.0

[CmdletBinding()]
param(
    [string] $AssemblyPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'app/MinminCountdown.dll'),
    [string] $RunnerPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'window-verification/MinminCountdown.WindowVerification.exe'),
    [string] $EvidenceDirectory,
    [switch] $Json
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8

Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteIsolation.psm1') -Force
$desktopName = Get-SuiteThreadDesktopName
# This probe never accepts the foreground override used by other suite callers.
if (-not (Test-SuiteIsolatedDesktopName -DesktopName $desktopName)) {
    throw "托盘菜单验证只允许官方 ValidationHarness 隔离桌面；当前桌面='$desktopName'。"
}
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw '托盘菜单验证必须由官方 ValidationHarness 阶段在 STA 隔离桌面中运行。'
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
if ([string]::IsNullOrWhiteSpace($EvidenceDirectory)) {
    $captureName = 'tray-menu-{0}-{1}' -f [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'), [Guid]::NewGuid().ToString('N')
    $EvidenceDirectory = Join-Path $repoRoot "logs/ui-captures/$captureName"
}
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
if (-not [string]::Equals([IO.Path]::GetPathRoot($EvidenceDirectory), 'D:\', [StringComparison]::OrdinalIgnoreCase)) {
    throw '托盘菜单证据必须写入真实 D 盘路径。'
}
if (Test-Path -LiteralPath $EvidenceDirectory) {
    throw "证据目录已存在，拒绝覆盖：$EvidenceDirectory"
}
[void] [IO.Directory]::CreateDirectory($EvidenceDirectory)

function Invoke-TrayMenuRunner {
    param(
        [Parameter(Mandatory)] [string] $ExecutablePath,
        [Parameter(Mandatory)] [string] $TargetEvidenceDirectory,
        [Parameter(Mandatory)] [string] $ExpectedAppMvid,
        [int] $TimeoutMilliseconds = 60000
    )

    $startInfo = [Diagnostics.ProcessStartInfo]::new($ExecutablePath)
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8
    $startInfo.StandardErrorEncoding = $utf8
    foreach ($argument in @('--tray-menu', '--evidence-directory', $TargetEvidenceDirectory, '--expected-app-mvid', $ExpectedAppMvid)) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw '无法启动托盘菜单验证子命令。'
        }

        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutMilliseconds)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "托盘菜单验证子命令超过 $($TimeoutMilliseconds)ms 未退出。"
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

$runnerResult = Invoke-TrayMenuRunner -ExecutablePath $resolvedRunner -TargetEvidenceDirectory $EvidenceDirectory -ExpectedAppMvid $expectedAppMvid
if ([string]::IsNullOrWhiteSpace($runnerResult.Stdout)) {
    throw "托盘菜单验证子命令未输出 JSON 报告（exit=$($runnerResult.ExitCode)）：$($runnerResult.Stderr.Trim())"
}
$measured = $runnerResult.Stdout | ConvertFrom-Json -Depth 12 -ErrorAction Stop
if ([string]::IsNullOrWhiteSpace([string]$measured.ProductAssemblyMvid) -or
    -not [string]::Equals([string]$measured.ProductAssemblyMvid, $expectedAppMvid, [StringComparison]::OrdinalIgnoreCase)) {
    throw "托盘菜单验证子命令报告的产品程序集 MVID 与候选程序集不一致（expected=$expectedAppMvid, actual=$($measured.ProductAssemblyMvid)）。"
}

$reportPath = Join-Path $EvidenceDirectory 'tray-menu-report.json'
$report = [pscustomobject]@{
    Suite = 'CountdownTrayMenu'
    DesktopName = $desktopName
    ApartmentState = [string] [Threading.Thread]::CurrentThread.ApartmentState
    AssemblyPath = $resolvedAssembly
    AssemblySHA256 = (Get-FileHash -LiteralPath $resolvedAssembly -Algorithm SHA256).Hash
    AssemblyMvid = $expectedAppMvid
    RunnerPath = $resolvedRunner
    RunnerSHA256 = (Get-FileHash -LiteralPath $resolvedRunner -Algorithm SHA256).Hash
    RunnerProductAssemblyMvid = $measured.ProductAssemblyMvid
    SourceSHA256 = (Get-FileHash -LiteralPath (Join-Path $repoRoot 'src/MinminCountdown/TrayIconHost.cs') -Algorithm SHA256).Hash
    EvidenceDirectory = $EvidenceDirectory
    ReportPath = $reportPath
    ShellRegistrationPerformed = $measured.ShellRegistrationPerformed
    ShellDoubleClickValidated = $measured.ShellDoubleClickValidated
    ControllerBehaviorValidated = $measured.ControllerBehaviorValidated
    SettingsAccessPerformed = $measured.SettingsAccessPerformed
    CaptureScope = $measured.CaptureScope
    Factory = $measured.Factory
    InputPath = $measured.InputPath
    HighlightInputPath = $measured.HighlightInputPath
    KeyboardHighlightReached = $measured.KeyboardHighlightReached
    SharedContextMenuStyleApplied = $measured.SharedContextMenuStyleApplied
    SharedMenuItemStyleApplied = $measured.SharedMenuItemStyleApplied
    DisabledDayUsesSharedOpacity = $measured.DisabledDayUsesSharedOpacity
    WarmOverlayMaterialApplied = $measured.WarmOverlayMaterialApplied
    MenuItemsTransparentAndZeroBorder = $measured.MenuItemsTransparentAndZeroBorder
    SharedSeparatorGeometryApplied = $measured.SharedSeparatorGeometryApplied
    ExitDangerContrast = $measured.ExitDangerContrast
    RoundedTrayMenuRestored = $measured.RoundedTrayMenuRestored
    SourceActivation = $measured.SourceActivation
    KeyboardFocusSteps = @($measured.KeyboardFocusSteps)
    Captures = @($measured.Captures)
    Actions = @($measured.Actions)
    Failures = @($measured.Failures)
    Passed = ([bool] $measured.Passed) -and ($runnerResult.ExitCode -eq 0)
}
$reportJson = $report | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText($reportPath, $reportJson + [Environment]::NewLine, $utf8)
if ($Json) { $reportJson } else { $report }
if (-not $report.Passed) {
    throw "托盘菜单验证未通过；已保留全部结果和原帧：$reportPath"
}
