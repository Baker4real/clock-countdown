#requires -Version 7.0

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-CountdownApplicationValidationReport {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object] $Report,
        [Parameter(Mandatory)] [bool] $MainManifestRequired,
        [Parameter(Mandatory)] [bool] $FloatingManifestRequired
    )

    $validProperty = $Report.PSObject.Properties['Valid']
    if ($null -eq $validProperty -or
        $validProperty.Value -isnot [bool] -or
        -not [bool] $validProperty.Value) {
        throw '应用 validate-only 报告未通过。'
    }

    $contractProperty = $Report.PSObject.Properties['ValidationReportContractBehavior']
    if ($null -eq $contractProperty -or $contractProperty.Value -isnot [bool]) {
        throw '应用 validate-only 报告缺少布尔字段：ValidationReportContractBehavior'
    }
    if (-not [bool] $contractProperty.Value) {
        throw '应用 validate-only 报告契约未通过：ValidationReportContractBehavior'
    }

    # 行为字段与动态卡片样本由应用 Seal 按声明的验证事实把关，Valid 为真即已全部通过；这里只核对随输入变化的参考基线状态。
    if ($MainManifestRequired -ne $FloatingManifestRequired) {
        throw '主窗口与悬浮窗视觉 manifest 模式不一致。'
    }

    $baselines = @(
        [pscustomobject]@{ Name = 'Main'; Label = '主窗口'; Required = $MainManifestRequired; CaptureCount = 9 }
        [pscustomobject]@{ Name = 'Floating'; Label = '悬浮窗'; Required = $FloatingManifestRequired; CaptureCount = 5 }
    )
    $baselineStates = [ordered]@{}
    foreach ($baseline in $baselines) {
        $state = [ordered]@{}
        foreach ($stateName in @('Requested', 'ManifestAvailable', 'Validated')) {
            $fieldName = "$($baseline.Name)ReferenceBaseline$stateName"
            $field = $Report.PSObject.Properties[$fieldName]
            if ($null -eq $field -or $field.Value -isnot [bool]) {
                throw "应用 validate-only 的$($baseline.Label)参考基线状态错误：$fieldName"
            }
            $state[$stateName] = [bool] $field.Value
        }
        $baselineStates[$baseline.Name] = [pscustomobject] $state
    }

    if ($baselineStates.Main.ManifestAvailable -ne $baselineStates.Floating.ManifestAvailable) {
        throw '主窗口与悬浮窗视觉 manifest 模式不一致。'
    }

    foreach ($baseline in $baselines) {
        $state = $baselineStates[$baseline.Name]
        if ($state.Requested -ne $baseline.Required -or
            $state.ManifestAvailable -ne $baseline.Required -or
            $state.Validated -ne $baseline.Required) {
            throw "应用 validate-only 的$($baseline.Label)参考基线状态组合无效：Requested=$($state.Requested); ManifestAvailable=$($state.ManifestAvailable); Validated=$($state.Validated)"
        }

        $captureFieldName = "$($baseline.Name)ReferenceBaselineCaptures"
        $captureField = $Report.PSObject.Properties[$captureFieldName]
        if ($null -eq $captureField) {
            throw "应用 validate-only 报告缺少 captures 字段：$captureFieldName"
        }
        $actualCaptureCount = @($captureField.Value).Count
        if ($baseline.Required) {
            if ($actualCaptureCount -ne $baseline.CaptureCount) {
                throw "应用 validate-only 的$($baseline.Label)参考基线必须包含 $($baseline.CaptureCount) 个 captures，实际为 $actualCaptureCount。"
            }
        }
        elseif ($actualCaptureCount -ne 0) {
            throw "不携带参考资产的发布包伪造了$($baseline.Label)参考基线 captures。"
        }
    }

    $Report
}

function Get-CountdownVisualBaseline {
    # 视觉基线版本只在 VisualReferenceBaseline.cs 声明一次；脚本由此取版本与两块 manifest 的位置。
    param([Parameter(Mandatory)] [string] $RepositoryRoot)

    $sourcePath = Join-Path $RepositoryRoot 'src\MinminCountdown.WindowVerification\VisualReferenceBaseline.cs'
    $match = [regex]::Match(
        [IO.File]::ReadAllText($sourcePath),
        'public const string Version = "(?<version>[0-9]{4}-[0-9]{2}-[0-9]{2}-v[0-9]+)";')
    if (-not $match.Success) {
        throw "找不到视觉基线版本常量：$sourcePath"
    }

    $version = $match.Groups['version'].Value
    $surfaces = foreach ($relativeRoot in @('main-window/864x1000', 'floating-window/520x390')) {
        $relativeDirectory = "assets/ui-references/$relativeRoot/$version"
        [pscustomobject]@{
            RelativeDirectory = $relativeDirectory
            ManifestPath = Join-Path $RepositoryRoot ("$relativeDirectory/manifest.json".Replace('/', '\'))
        }
    }
    [pscustomobject]@{
        Version = $version
        Main = $surfaces[0]
        Floating = $surfaces[1]
    }
}

function Enable-CountdownReferenceBaselineDeferral {
    # 源码树模式下改了视觉源码而尚未重拍时，参考基线必然过期。开启后应用把过期项写进这份记录、照常输出报告，
    # 窗口套件得以跑完其余断言；收尾时 Complete-CountdownReferenceBaselineDeferral 据记录以失败退出。
    [CmdletBinding()]
    param([Parameter(Mandatory)] [string] $Path)

    [System.IO.File]::WriteAllText($Path, '', [System.Text.UTF8Encoding]::new($false))
    [Environment]::SetEnvironmentVariable(
        'MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG',
        $Path,
        [EnvironmentVariableTarget]::Process)
}

function Complete-CountdownReferenceBaselineDeferral {
    # 套件跑完全部断言后调用。记录里有延后项就写到 stderr 并以 75 退出：低影响启动器据此继续调度其余阶段，
    # 整轮仍判失败（75 与 tools/Countdown.SuiteRun.psm1 的 $ReferenceBaselinePendingExitCode 一致）。stdout 只留套件 JSON。
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $Path,
        [Parameter(Mandatory)] [string] $Suite
    )

    $entries = @([System.IO.File]::ReadAllLines($Path, [System.Text.UTF8Encoding]::new($false)) |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Select-Object -Unique)
    [Environment]::SetEnvironmentVariable(
        'MINMIN_COUNTDOWN_REFERENCE_BASELINE_DEFERRAL_LOG',
        [NullString]::Value,
        [EnvironmentVariableTarget]::Process)
    [System.IO.File]::Delete($Path)
    if ($entries.Count -eq 0) { return }

    [Console]::Error.WriteLine("参考基线待重拍：$Suite 其余断言已全部通过；以下 $($entries.Count) 项因视觉源码、EXE 或实拍与现役基线不一致而延后：")
    foreach ($entry in $entries) { [Console]::Error.WriteLine("  - $entry") }
    [Console]::Error.WriteLine('改了视觉源码就按 README「本机验证」重拍基线后重跑本阶段；没改却失配时先按 DESIGN.md 视觉基线节核对显示缩放（CSharp err 日志的 MONITOR_DPI_PROBE before=），不为过门禁重拍。延后不改变本阶段和整轮的失败结论。')
    exit 75
}

Export-ModuleMember -Function Assert-CountdownApplicationValidationReport, Get-CountdownVisualBaseline,
    Enable-CountdownReferenceBaselineDeferral, Complete-CountdownReferenceBaselineDeferral
