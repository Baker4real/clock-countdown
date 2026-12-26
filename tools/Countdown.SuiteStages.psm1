#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-CountdownRequiredSuiteStage {
    <#
    .SYNOPSIS
        返回低影响套件当前全部必过阶段；启动器、运行记录与办公室部署门共用这一份名单。
    #>
    [CmdletBinding()]
    param()

    [string[]] @('Build', 'Core', 'CSharp', 'SourceValidation', 'InstallValidate')
}

function Resolve-CountdownSuiteMaxParallel {
    <#
    .SYNOPSIS
        解析低影响套件并行度：含 ValidationHarness（90–160ms 动效采样）默认串行（1）；
        标准 5 阶段 Closeout 在 Build 门禁后默认 2 路双通道并发（WPF 通道 SourceValidation→CSharp 与非 WPF 通道 Core→InstallValidate，
        消除高负载下的多余进程竞争，同时非 WPF 通道完全隐藏在 WPF 窗口内）；显式传 -MaxParallel 时保留调用方取值。
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [ValidateRange(1, 5)] [int] $RequestedMaxParallel,
        [Parameter(Mandatory)] [bool] $MaxParallelBound,
        [Parameter(Mandatory)] [bool] $Closeout,
        [string[]] $Stage = @()
    )

    if ($MaxParallelBound) { return $RequestedMaxParallel }
    if ('ValidationHarness' -in $Stage) { return 1 }
    if ($Closeout) { return 2 }
    return $RequestedMaxParallel
}

function Test-CountdownSuiteEntryPreflight {
    <#
    .SYNOPSIS
        低影响套件启动前的毫秒级前置门禁：拦截工作树 UTF-8 BOM 漂移与过期的 app/published-payload.json 提交号，
        避免在 5–10 分钟的长阶段尾声才暴露机械错误。
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $RepositoryRoot,
        [Parameter(Mandatory)] [string[]] $Stage
    )

    $failures = [System.Collections.Generic.List[string]]::new()
    $gitMarker = Join-Path $RepositoryRoot '.git'
    if (-not (Test-Path -LiteralPath $gitMarker)) {
        return [pscustomobject]@{ Valid = $true; Failures = @() }
    }

    $bomScript = Join-Path $RepositoryRoot 'tools\Test-CountdownUtf8BomDrift.ps1'
    if (Test-Path -LiteralPath $bomScript -PathType Leaf) {
        $pwshExe = (Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
        $priorPref = $PSNativeCommandUseErrorActionPreference
        $PSNativeCommandUseErrorActionPreference = $false
        try {
            [void] (& git -C $RepositoryRoot rev-parse --verify --quiet 'refs/remotes/origin/main^{commit}' 2>$null)
            $hasOriginMain = ($LASTEXITCODE -eq 0)
            $bomArgs = @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $bomScript, '-RepositoryRoot', $RepositoryRoot, '-Json')
            if (-not $hasOriginMain) { $bomArgs += @('-BaseCommit', 'HEAD') }
            $bomRaw = @(& $pwshExe @bomArgs 2>&1 | ForEach-Object { "$_" })
            $bomExit = $LASTEXITCODE
        }
        finally {
            $PSNativeCommandUseErrorActionPreference = $priorPref
        }
        $bomReport = try { ($bomRaw -join "`n") | ConvertFrom-Json -Depth 8 -ErrorAction Stop } catch { $null }
        if ($bomExit -ne 0 -or $null -eq $bomReport -or -not [bool] $bomReport.Valid) {
            $detail = if ($null -ne $bomReport -and $bomReport.Failures) {
                @($bomReport.Failures) -join '; '
            }
            else {
                ($bomRaw -join ' ').Trim()
            }
            $failures.Add("UTF-8 BOM 漂移（常见于编辑工具向无 BOM 文件补写 EF BB BF）：$detail")
        }
    }

    $windowVerificationDir = Join-Path $RepositoryRoot 'src\MinminCountdown.WindowVerification'
    if (Test-Path -LiteralPath $windowVerificationDir -PathType Container) {
        $lookupPattern = [regex]'Required<[^>]+>\(\s*[A-Za-z_][\w\.]*\s*,\s*"|\.FindName\(\s*"'
        $lookupCeilings = [ordered]@{
            'ValidationReport' = 334
            'ValidationExercises' = 204
        }
        $verificationFiles = @(Get-ChildItem -LiteralPath $windowVerificationDir -Filter '*.cs' -File)
        foreach ($entry in $lookupCeilings.GetEnumerator()) {
            $count = 0
            foreach ($part in $verificationFiles | Where-Object { $_.Name -eq "$($entry.Key).cs" -or $_.Name -like "$($entry.Key).*.cs" }) {
                $count += $lookupPattern.Matches([System.IO.File]::ReadAllText($part.FullName)).Count
            }
            if ($count -gt [int]$entry.Value) {
                $failures.Add("$($entry.Key) 按名取控件 $count 处，超过上限 $($entry.Value)：新探针请写进对应窗口的 *Scenario*.cs 分部文件")
            }
        }
    }

    $needsBuiltPayload = ('Core' -in $Stage -or 'InstallValidate' -in $Stage) -and
        ('Build' -notin $Stage -and 'IncrementalBuild' -notin $Stage)
    if ($needsBuiltPayload) {
        $payloadPath = Join-Path $RepositoryRoot 'app\published-payload.json'
        if (Test-Path -LiteralPath $payloadPath -PathType Leaf) {
            $priorPref = $PSNativeCommandUseErrorActionPreference
            $PSNativeCommandUseErrorActionPreference = $false
            try {
                $headOut = @(& git -C $RepositoryRoot rev-parse --verify HEAD 2>$null)
                $headExit = $LASTEXITCODE
            }
            finally {
                $PSNativeCommandUseErrorActionPreference = $priorPref
            }
            if ($headExit -eq 0 -and $headOut.Count -eq 1) {
                $head = ([string] $headOut[0]).Trim()
                $payload = try {
                    [System.IO.File]::ReadAllText($payloadPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop
                }
                catch {
                    $null
                }
                $recorded = if ($null -ne $payload -and $payload.PSObject.Properties['commit']) { [string] $payload.commit } else { '' }
                if (-not ($recorded -match "^$([regex]::Escape($head))(-dirty)?$")) {
                    $failures.Add("app/published-payload.json 记录提交 '$recorded' 与当前 HEAD '$head' 不一致（常见于并行提交或构建后追加提交）；请先运行 -Stage IncrementalBuild 或 -Stage Build 对齐载荷清单")
                }
            }
        }
    }

    [pscustomobject]@{
        Valid = ($failures.Count -eq 0)
        Failures = @($failures)
    }
}

function Test-CountdownSuiteRequiresLoadPreflight {
    <#
    .SYNOPSIS
        判断本轮待运行阶段是否需要 CPU/GPU 后台负载预检。
        纯无头阶段（Build、IncrementalBuild、Core、InstallValidate、Tooling）不开 WPF 窗口也不做 300ms 渲染帧采样，
        免受前台游戏等 GPU 负载误杀；任何包含窗口、渲染帧或空闲处理器采样的阶段仍执行后台负载预检。
    #>
    [CmdletBinding()]
    param(
        [string[]] $Stage = @()
    )

    $headlessStages = @('Build', 'IncrementalBuild', 'Core', 'InstallValidate', 'Tooling')
    return @($Stage | Where-Object { $_ -notin $headlessStages }).Count -gt 0
}

Export-ModuleMember -Function Get-CountdownRequiredSuiteStage, Resolve-CountdownSuiteMaxParallel, Test-CountdownSuiteEntryPreflight, Test-CountdownSuiteRequiresLoadPreflight
