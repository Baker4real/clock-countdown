# Countdown.Core.Tests.ps1 的 Validation 分段：入口按开关点源执行，共用入口的参数、断言函数与已建立的状态，不单独运行。

$validationTempRoot = [System.IO.Path]::GetTempPath()
$validationTestRoot = Join-Path $validationTempRoot ('clock-countdown-validation-helpers-' + [guid]::NewGuid().ToString('N'))
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$originalDeferralEnv = [Environment]::GetEnvironmentVariable('MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG', [EnvironmentVariableTarget]::Process)
try {
    [void] [System.IO.Directory]::CreateDirectory($validationTestRoot)

    $validationModule = Get-Module -Name 'Countdown.Validation'
    Assert-Equal $true ($null -ne $validationModule) 'Countdown.Validation module is imported'
    $exportedValidationCommands = @($validationModule.ExportedCommands.Keys | Sort-Object)
    Assert-Equal 'Assert-CountdownApplicationValidationReport,Complete-CountdownReferenceBaselineDeferral,Enable-CountdownReferenceBaselineDeferral,Get-CountdownVisualBaseline' `
        ($exportedValidationCommands -join ',') 'Countdown.Validation exports only the four live validation helpers'

    # Get-CountdownVisualBaseline 功能断言：真实仓库解析、合成源码解析、缺文件与缺版本常量失败路径。
    $liveVisualBaseline = Get-CountdownVisualBaseline -RepositoryRoot $PSScriptRoot
    Assert-Equal $true ($liveVisualBaseline.Version -match '^[0-9]{4}-[0-9]{2}-[0-9]{2}-v[0-9]+$') 'Get-CountdownVisualBaseline parses live baseline version format'
    Assert-Equal "assets/ui-references/main-window/864x1000/$($liveVisualBaseline.Version)" $liveVisualBaseline.Main.RelativeDirectory 'Get-CountdownVisualBaseline derives live main baseline relative directory'
    Assert-Equal "assets/ui-references/floating-window/520x390/$($liveVisualBaseline.Version)" $liveVisualBaseline.Floating.RelativeDirectory 'Get-CountdownVisualBaseline derives live floating baseline relative directory'
    Assert-Equal $true (Test-Path -LiteralPath $liveVisualBaseline.Main.ManifestPath -PathType Leaf) 'Get-CountdownVisualBaseline points to existing live main manifest'
    Assert-Equal $true (Test-Path -LiteralPath $liveVisualBaseline.Floating.ManifestPath -PathType Leaf) 'Get-CountdownVisualBaseline points to existing live floating manifest'

    $synthBaselineRepo = Join-Path $validationTestRoot 'synth-visual-baseline'
    $synthSourceDir = Join-Path $synthBaselineRepo 'src\MinminCountdown.WindowVerification'
    [void] [System.IO.Directory]::CreateDirectory($synthSourceDir)
    $synthSourcePath = Join-Path $synthSourceDir 'VisualReferenceBaseline.cs'
    [System.IO.File]::WriteAllText($synthSourcePath, 'internal static class VisualReferenceBaseline { public const string Version = "2099-01-02-v42"; }', $utf8NoBom)
    $synthBaseline = Get-CountdownVisualBaseline -RepositoryRoot $synthBaselineRepo
    Assert-Equal '2099-01-02-v42' $synthBaseline.Version 'Get-CountdownVisualBaseline parses synthetic Version constant'
    Assert-Equal 'assets/ui-references/main-window/864x1000/2099-01-02-v42' $synthBaseline.Main.RelativeDirectory 'Get-CountdownVisualBaseline builds synthetic main relative directory'
    Assert-Equal (Join-Path $synthBaselineRepo 'assets\ui-references\floating-window\520x390\2099-01-02-v42\manifest.json') $synthBaseline.Floating.ManifestPath 'Get-CountdownVisualBaseline builds synthetic floating manifest path'

    $missingBaselineRepo = Join-Path $validationTestRoot 'missing-visual-baseline'
    [void] [System.IO.Directory]::CreateDirectory($missingBaselineRepo)
    $missingBaselineThrew = $false
    try { Get-CountdownVisualBaseline -RepositoryRoot $missingBaselineRepo | Out-Null } catch { $missingBaselineThrew = $true }
    Assert-Equal $true $missingBaselineThrew 'Get-CountdownVisualBaseline fails when VisualReferenceBaseline.cs is missing'

    [System.IO.File]::WriteAllText($synthSourcePath, 'internal static class VisualReferenceBaseline { public const string Version = "invalid-version"; }', $utf8NoBom)
    $invalidBaselineError = $null
    try { Get-CountdownVisualBaseline -RepositoryRoot $synthBaselineRepo | Out-Null } catch { $invalidBaselineError = $_.Exception.Message }
    Assert-Equal $true ($null -ne $invalidBaselineError -and $invalidBaselineError.Contains('找不到视觉基线版本常量')) 'Get-CountdownVisualBaseline rejects invalid Version constant format'

    $validationApplicationReport = [ordered]@{
        Valid = $true
        ValidationReportContractBehavior = $true
        FloatingWindowPresent = $true
    }
    foreach ($baselineName in @('Main', 'Floating')) {
        $validationApplicationReport["${baselineName}ReferenceBaselineRequested"] = $false
        $validationApplicationReport["${baselineName}ReferenceBaselineManifestAvailable"] = $false
        $validationApplicationReport["${baselineName}ReferenceBaselineValidated"] = $false
        $validationApplicationReport["${baselineName}ReferenceBaselineCaptures"] = @()
    }
    $validationApplicationReport['UnknownFutureField'] = [ordered]@{
        Preserved = 'future-compatible'
    }
    $validationApplicationJson = $validationApplicationReport | ConvertTo-Json -Compress

    function Copy-CountdownApplicationValidationReportFixture {
        $validationApplicationJson | ConvertFrom-Json
    }

    function Get-CountdownApplicationValidationReportFailure {
        param(
            [Parameter(Mandatory)] [object] $Report,
            [Parameter(Mandatory)] [bool] $MainManifestRequired,
            [Parameter(Mandatory)] [bool] $FloatingManifestRequired
        )

        try {
            Assert-CountdownApplicationValidationReport `
                -Report $Report `
                -MainManifestRequired $MainManifestRequired `
                -FloatingManifestRequired $FloatingManifestRequired | Out-Null
            return $null
        }
        catch {
            return $_.Exception.Message
        }
    }

    $packageValidationReport = Copy-CountdownApplicationValidationReportFixture
    $assertedPackageValidationReport = Assert-CountdownApplicationValidationReport `
        -Report $packageValidationReport `
        -MainManifestRequired $false `
        -FloatingManifestRequired $false
    Assert-Equal `
        'future-compatible' `
        ([string] $assertedPackageValidationReport.UnknownFutureField.Preserved) `
        'Application validation report interface accepts and preserves unknown fields'

    $missingContractReport = Copy-CountdownApplicationValidationReportFixture
    $missingContractReport.PSObject.Properties.Remove('ValidationReportContractBehavior')
    Assert-Equal `
        '应用 validate-only 报告缺少布尔字段：ValidationReportContractBehavior' `
        (Get-CountdownApplicationValidationReportFailure `
            -Report $missingContractReport `
            -MainManifestRequired $false `
            -FloatingManifestRequired $false) `
        'Application validation report interface rejects a missing contract behavior field'

    $sourceTreeValidationReport = Copy-CountdownApplicationValidationReportFixture
    foreach ($baselineName in @('Main', 'Floating')) {
        $sourceTreeValidationReport."${baselineName}ReferenceBaselineRequested" = $true
        $sourceTreeValidationReport."${baselineName}ReferenceBaselineManifestAvailable" = $true
        $sourceTreeValidationReport."${baselineName}ReferenceBaselineValidated" = $true
    }
    $sourceTreeValidationReport.MainReferenceBaselineCaptures = @(
        1..9 | ForEach-Object { [pscustomobject]@{ CaptureId = "main-$_" } }
    )
    $sourceTreeValidationReport.FloatingReferenceBaselineCaptures = @(
        1..5 | ForEach-Object { [pscustomobject]@{ CaptureId = "floating-$_" } }
    )
    Assert-Equal `
        $true `
        ($null -ne (Assert-CountdownApplicationValidationReport `
                -Report $sourceTreeValidationReport `
                -MainManifestRequired $true `
                -FloatingManifestRequired $true)) `
        'Application validation report interface accepts complete source-tree baselines'

    $partialManifestReport = $sourceTreeValidationReport | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $partialManifestReport.FloatingReferenceBaselineManifestAvailable = $false
    Assert-Equal `
        '主窗口与悬浮窗视觉 manifest 模式不一致。' `
        (Get-CountdownApplicationValidationReportFailure `
            -Report $partialManifestReport `
            -MainManifestRequired $true `
            -FloatingManifestRequired $true) `
        'Application validation report interface rejects a single available manifest'

    $unrequestedValidatedReport = $sourceTreeValidationReport | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $unrequestedValidatedReport.MainReferenceBaselineRequested = $false
    Assert-Equal `
        '应用 validate-only 的主窗口参考基线状态组合无效：Requested=False; ManifestAvailable=True; Validated=True' `
        (Get-CountdownApplicationValidationReportFailure `
            -Report $unrequestedValidatedReport `
            -MainManifestRequired $true `
            -FloatingManifestRequired $true) `
        'Application validation report interface rejects validated output that was not requested'

    $missingSourceCaptureReport = $sourceTreeValidationReport | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $missingSourceCaptureReport.FloatingReferenceBaselineCaptures = @()
    Assert-Equal `
        '应用 validate-only 的悬浮窗参考基线必须包含 5 个 captures，实际为 0。' `
        (Get-CountdownApplicationValidationReportFailure `
            -Report $missingSourceCaptureReport `
            -MainManifestRequired $true `
            -FloatingManifestRequired $true) `
        'Application validation report interface requires source-tree captures'

    $fabricatedPackageCaptureReport = Copy-CountdownApplicationValidationReportFixture
    $fabricatedPackageCaptureReport.FloatingReferenceBaselineCaptures = @(
        [pscustomobject]@{ CaptureId = 'fabricated' }
    )
    Assert-Equal `
        '不携带参考资产的发布包伪造了悬浮窗参考基线 captures。' `
        (Get-CountdownApplicationValidationReportFailure `
            -Report $fabricatedPackageCaptureReport `
            -MainManifestRequired $false `
            -FloatingManifestRequired $false) `
        'Application validation report interface rejects package captures'

    # 参考基线延后助手（空记录正常返回并清理环境变量与文件；非空记录去重输出 stderr 并以 75 退出）。
    $emptyDeferralLog = Join-Path $validationTestRoot 'deferral-empty.log'
    Enable-CountdownReferenceBaselineDeferral -Path $emptyDeferralLog
    Assert-Equal $true (Test-Path -LiteralPath $emptyDeferralLog -PathType Leaf) 'Enable-CountdownReferenceBaselineDeferral creates the deferral log file'
    Assert-Equal $emptyDeferralLog ([Environment]::GetEnvironmentVariable('MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG', [EnvironmentVariableTarget]::Process)) 'Enable-CountdownReferenceBaselineDeferral sets the process deferral environment variable'
    Complete-CountdownReferenceBaselineDeferral -Path $emptyDeferralLog -Suite 'ValidationTest'
    Assert-Equal $false (Test-Path -LiteralPath $emptyDeferralLog) 'Complete-CountdownReferenceBaselineDeferral removes the empty deferral log file'
    Assert-Equal $true ([string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG', [EnvironmentVariableTarget]::Process))) 'Complete-CountdownReferenceBaselineDeferral clears the process deferral environment variable'

    $pendingDeferralLog = Join-Path $validationTestRoot 'deferral-pending.log'
    $pendingDriverPath = Join-Path $validationTestRoot 'deferral-driver.ps1'
    $validationModulePath = Join-Path $PSScriptRoot 'Countdown.Validation.psm1'
    $pendingDriverSource = @"
Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new(`$false)
Import-Module '$($validationModulePath.Replace("'", "''"))' -Force
`$path = '$($pendingDeferralLog.Replace("'", "''"))'
Enable-CountdownReferenceBaselineDeferral -Path `$path
[System.IO.File]::WriteAllText(`$path, "MainReferenceBaseline:SourceHashesMatch`n`nMainReferenceBaseline:SourceHashesMatch`nFloatingReferenceBaseline:ExecutableHashMatches`n", [System.Text.UTF8Encoding]::new(`$false))
Complete-CountdownReferenceBaselineDeferral -Path `$path -Suite 'CSharpSynthetic'
"@
    [System.IO.File]::WriteAllText($pendingDriverPath, $pendingDriverSource, $utf8NoBom)
    $validationPwsh = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $psi = [System.Diagnostics.ProcessStartInfo]::new($validationPwsh)
    $psi.WorkingDirectory = $PSScriptRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8NoBom
    $psi.StandardErrorEncoding = $utf8NoBom
    foreach ($arg in @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $pendingDriverPath)) {
        [void] $psi.ArgumentList.Add($arg)
    }
    $proc = [System.Diagnostics.Process]::new()
    $proc.StartInfo = $psi
    try {
        if (-not $proc.Start()) { throw '无法启动参考基线延后自检子进程。' }
        $deferralOutTask = $proc.StandardOutput.ReadToEndAsync()
        $deferralErrTask = $proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $deferralExitCode = [int] $proc.ExitCode
        $deferralStdout = $deferralOutTask.GetAwaiter().GetResult()
        $deferralStderr = $deferralErrTask.GetAwaiter().GetResult()
    }
    finally {
        $proc.Dispose()
    }
    Assert-Equal 75 $deferralExitCode 'Complete-CountdownReferenceBaselineDeferral exits with 75 when deferred items exist'
    Assert-Equal '' $deferralStdout.Trim() 'Complete-CountdownReferenceBaselineDeferral writes no stdout noise'
    Assert-Equal $true ($deferralStderr.Contains('CSharpSynthetic') -and $deferralStderr.Contains('以下 2 项') -and $deferralStderr.Contains('MainReferenceBaseline:SourceHashesMatch') -and $deferralStderr.Contains('FloatingReferenceBaseline:ExecutableHashMatches')) 'Complete-CountdownReferenceBaselineDeferral deduplicates and reports deferred items on stderr'
    Assert-Equal $false (Test-Path -LiteralPath $pendingDeferralLog) 'Complete-CountdownReferenceBaselineDeferral deletes the deferral log before exiting 75'
}
finally {
    [Environment]::SetEnvironmentVariable(
        'MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG',
        $(if ($null -eq $originalDeferralEnv) { [NullString]::Value } else { $originalDeferralEnv }),
        [EnvironmentVariableTarget]::Process)
    Remove-CountdownIsolatedTestTree -Path $validationTestRoot -AllowedRoot $validationTempRoot
}
