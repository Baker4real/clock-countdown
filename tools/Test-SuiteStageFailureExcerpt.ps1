#requires -Version 7.0
# 失败阶段摘要：从 err 日志最后一个 PowerShell 错误块取行，同一文件里 UTF-8 与 936 混写时逐行解码，
# 没有错误块或阶段以 75（参考基线待重拍）退出时取末尾，超长行截断，主日志缺失时退到隔离启动器日志。
# 不开窗口，只在临时目录里读写。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteRun.psm1') -Force
$workRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('minmin-suite-excerpt-' + [guid]::NewGuid().ToString('N'))
[void] [System.IO.Directory]::CreateDirectory($workRoot)
$utf8 = [System.Text.UTF8Encoding]::new($false)
$gbk = [System.Text.Encoding]::GetEncoding(936)
$failures = [System.Collections.Generic.List[string]]::new()

function Write-LogBytes {
    param([string] $Name, [object[]] $Parts)
    $path = Join-Path $workRoot $Name
    $bytes = [System.Collections.Generic.List[byte]]::new()
    foreach ($part in $Parts) { $bytes.AddRange([byte[]] $part) }
    [System.IO.File]::WriteAllBytes($path, $bytes.ToArray())
    return $path
}

function New-Stage {
    param([string] $Stderr, [string] $LauncherStderr = $null)
    [pscustomobject]@{ Stage = 'Fake'; Stderr = $Stderr; LauncherStderr = $LauncherStderr }
}

try {
    # 1) UTF-8 前文 + 两个 936 错误块：取最后一块，从块头一行起，中文按 936 还原。
    $concise = {
        param([int] $Line, [string] $Message)
        "Exception: D:\repo\Countdown.CSharp.Tests.ps1:$Line`r`nLine |`r`n$Line |          throw `$detail`r`n     |          ~~~~~~~~~~~~~~`r`n     | $Message`r`n"
    }
    $mixed = Write-LogBytes 'mixed.err.log' @(
        $utf8.GetBytes("REMINDER_BATCH_RETRY_COMMITS: 1`n预热完成（UTF-8）`n"),
        $gbk.GetBytes((& $concise 100 '第一处失败')),
        $utf8.GetBytes("中间输出（UTF-8）`n"),
        $gbk.GetBytes((& $concise 4218 '独立窗口验证 --validate-only 失败，退出码：1。')))
    $excerpt = Get-SuiteStageFailureExcerpt -Stage (New-Stage $mixed)
    if ($null -eq $excerpt) { $failures.Add('有错误块的日志应返回摘要') }
    else {
        if ($excerpt.Lines[0] -ne 'Exception: D:\repo\Countdown.CSharp.Tests.ps1:4218') { $failures.Add("摘要应从最后一个错误块的块头开始，实际首行：$($excerpt.Lines[0])") }
        if (-not ($excerpt.Lines -match '独立窗口验证 --validate-only 失败')) { $failures.Add("936 写的中文消息应还原：$($excerpt.Lines -join ' / ')") }
        if ($excerpt.Lines -match '第一处失败') { $failures.Add('摘要不应回到更早的错误块') }
        if ($excerpt.Path -ne $mixed) { $failures.Add("摘要应来自主 err 日志：$($excerpt.Path)") }
    }

    # 2) 没有错误块：取末尾 MaxLines 行；超长行截断。
    $tailLines = @(1..20 | ForEach-Object { "第 $_ 行" }) + ('x' * 500)
    $tail = Write-LogBytes 'tail.err.log' @($utf8.GetBytes(($tailLines -join "`n") + "`n"))
    $excerpt = Get-SuiteStageFailureExcerpt -Stage (New-Stage $tail) -MaxLines 5 -MaxLineLength 300
    if ($null -eq $excerpt -or $excerpt.Lines.Count -ne 5) { $failures.Add('没有错误块时应取末尾 5 行') }
    else {
        if ($excerpt.Lines[0] -ne '第 17 行') { $failures.Add("末尾摘要首行应为第 17 行，实际：$($excerpt.Lines[0])") }
        if ($excerpt.Lines[4].Length -ne 301 -or -not $excerpt.Lines[4].EndsWith('…')) { $failures.Add("超长行应截到 300 字符并加省略号，实际长度 $($excerpt.Lines[4].Length)") }
    }

    # 3) 主日志为空、隔离启动器日志有内容：退到启动器日志；两个都没有时返回空。
    $empty = Write-LogBytes 'empty.err.log' @($utf8.GetBytes("`r`n`r`n"))
    $launcher = Write-LogBytes 'launcher.iso.err.log' @($utf8.GetBytes("Start-IsolatedSuiteProcess: 隔离桌面创建失败`n"))
    $excerpt = Get-SuiteStageFailureExcerpt -Stage (New-Stage $empty $launcher)
    if ($null -eq $excerpt -or $excerpt.Path -ne $launcher -or $excerpt.Lines[0] -ne 'Start-IsolatedSuiteProcess: 隔离桌面创建失败') { $failures.Add('主日志为空时应取隔离启动器日志') }
    if ($null -ne (Get-SuiteStageFailureExcerpt -Stage (New-Stage (Join-Path $workRoot 'missing.err.log')))) { $failures.Add('没有日志时应返回空') }

    # Tooling 的预期负例会写 stderr，最终失败检查以 stdout 的完整 JSON 为准。
    $toolingOutput = Write-LogBytes 'tooling.out.log' @($utf8.GetBytes('{"Valid":false,"Checks":[{"Name":"diagnostic-negative-control","Status":"processed","Detail":"expected crash verified"},{"Name":"docs:local-links","Status":"failed","Detail":"README.md -> missing.json"}],"Failures":["docs:local-links: missing.json"]}'))
    $toolingStage = [pscustomobject]@{Stage='Tooling';ExitCode=1;Stdout=$toolingOutput;Stderr=$mixed;LauncherStderr=$null}
    $excerpt = Get-SuiteStageFailureExcerpt -Stage $toolingStage
    if ($null -eq $excerpt -or $excerpt.Path -ne $toolingOutput -or $excerpt.Lines[0] -notmatch '^docs:local-links:') {
        $failures.Add('Tooling 摘要必须优先显示最终 failed check，不能把负例的预期崩溃当作根因')
    }

    if ($null -eq $excerpt.Diagnostics -or $excerpt.Diagnostics.Path -ne $mixed) { $failures.Add('结构化失败摘要应保留原始stderr补充证据') }
    $truncated = Write-LogBytes 'truncated.out.log' @($utf8.GetBytes('{"Valid":false,"Checks":['))
    $toolingStage.Stdout = $truncated
    $fallback = Get-SuiteStageFailureExcerpt -Stage $toolingStage
    if ($null -eq $fallback -or $fallback.Path -ne $mixed) { $failures.Add('无完整Tooling JSON时应回退stderr') }
    $nonTooling = [pscustomobject]@{Stage='Core';ExitCode=1;Stdout=$toolingOutput;Stderr=$mixed;LauncherStderr=$null}
    if ((Get-SuiteStageFailureExcerpt -Stage $nonTooling).Path -ne $mixed) { $failures.Add('不得猜测其他阶段stdout的JSON合同') }

    # 只报告最终失败的场景。嵌套重试和注入卡顿是证据，不各算一次失败。
    $harnessReport = @{
        Suite = 'PopupValidationContract'; Passed = $false; Failures = @('动效未通过')
        Motion = @{
            Passed = $false; NegativeControls = @(@{ Passed = $false; Scenario = 'injected' })
            Results = @(
                @{ Scenario = 'recovered'; Enabled = $true; Passed = $true; StarvedAttempts = @(@{ Passed = $false }) }
                @{
                    Scenario = 'popup-flipped'; Enabled = $true; Passed = $false; Failures = @('缺少真实样本', '后续错误')
                    SamplingWindows = @(
                        @{ Phase = 'opening'; FrameCount = 11; Matched = $true; ElapsedMilliseconds = 137 }
                        @{ Phase = 'flipped-popup-close'; FrameCount = 7; Matched = $false; ElapsedMilliseconds = 322.78 }
                    )
                    Stall = @{ Phase = 'flipped-popup-close'; GapMilliseconds = 210.73 }
                    StarvedAttempts = @(@{ Passed = $false; Scenario = 'old-attempt' }, @{ Passed = $false })
                }
            )
        }
    }
    $harnessLog = Write-LogBytes 'harness.out.log' @($utf8.GetBytes(($harnessReport | ConvertTo-Json -Depth 10)))
    $harness = [pscustomobject]@{ Stage = 'ValidationHarness'; Stdout = $harnessLog; Stderr = $mixed; ExitCode = 1 }
    $excerpt = Get-SuiteStageFailureExcerpt -Stage $harness
    if ($excerpt.Path -ne $harnessLog -or $excerpt.Diagnostics.Path -ne $mixed -or
        $excerpt.Lines[0] -notmatch 'popup-flipped.*Enabled=True.*flipped-popup-close.*frames=7.*elapsedMs=322.78.*gapMs=210.73.*retries=2.*缺少真实样本' -or
        $excerpt.Lines -match 'injected|old-attempt|recovered|opening|后续错误') {
        $failures.Add('ValidationHarness 应从最终失败场景提取关闭采样、重试和首条错误，并保留 stderr 诊断')
    }

    $limited = Get-SuiteStageFailureExcerpt -Stage $harness -MaxLines 1 -MaxLineLength 40
    if ($limited.Lines.Count -ne 1 -or $limited.Lines[0].Length -ne 41 -or !$limited.Lines[0].EndsWith('…')) {
        $failures.Add('动效摘要未遵守行数或长度限制')
    }
    $harnessReport.Motion.Results = @(@{
        Scenario = 'workspace-entry'; Passed = $false; Enabled = $false; Failures = @("未恢复`n资源")
        SamplingWindows = @(); StarvedAttempts = @(); Stall = $null
    })
    $harnessReport.Failures += '托盘菜单失败'
    [IO.File]::WriteAllText($harnessLog, ($harnessReport | ConvertTo-Json -Depth 10), $utf8)
    $excerpt = Get-SuiteStageFailureExcerpt -Stage $harness
    if ($excerpt.Lines[0] -ne 'workspace-entry Enabled=False retries=0 未恢复 资源' -or $excerpt.Lines -notcontains '托盘菜单失败') {
        $failures.Add('无卡顿数据时仍需报告真实失败和其他顶层错误')
    }
    $harnessReport.Motion = @{ Passed = $true; Results = @() }
    $harnessReport.Failures = @('菜单未关闭')
    [IO.File]::WriteAllText($harnessLog, ($harnessReport | ConvertTo-Json -Depth 10), $utf8)
    if ((Get-SuiteStageFailureExcerpt -Stage $harness).Lines[0] -ne '菜单未关闭') { $failures.Add('非动效失败应显示顶层错误') }
    foreach ($badReport in @(
        '{"Suite":"PopupValidationContract",',
        '{"Suite":"Other","Passed":false,"Failures":["wrong"],"Motion":{"Passed":true,"Results":[]}}',
        '{"Suite":"PopupValidationContract","Passed":true,"Failures":["wrong"],"Motion":{"Passed":true,"Results":[]}}',
        '{"Suite":"PopupValidationContract","Passed":false,"Failures":["wrong"]}',
        '{"Suite":"PopupValidationContract","Passed":false,"Failures":["wrong"],"Motion":{"Passed":false,"Results":[{"Passed":"false"}]}}'
    )) {
        [IO.File]::WriteAllText($harnessLog, $badReport, $utf8)
        if ((Get-SuiteStageFailureExcerpt -Stage $harness).Path -ne $mixed) { $failures.Add("无有效失败报告时应回退 stderr：$badReport") }
    }

    # 4) 以 75 退出（参考基线待重拍）：延后清单写在末尾，取末尾，不回到更早的错误块。
    $pending = Write-LogBytes 'pending.err.log' @(
        $gbk.GetBytes((& $concise 512 '子进程预期失败的回显')),
        $utf8.GetBytes("[test-segment] name=Report seconds=1.000`n参考基线待重拍：CSharp 其余断言已全部通过；以下 1 项因视觉源码、EXE 或实拍与现役基线不一致而延后：`n  - CrossInterfaceReferenceBaselinesCurrent`n按 README「本机验证」重拍基线后重跑本阶段；延后不改变本阶段和整轮的失败结论。`n"))
    $excerpt = Get-SuiteStageFailureExcerpt -Stage ([pscustomobject]@{ Stage = 'CSharp'; ExitCode = 75; Stderr = $pending; LauncherStderr = $null }) -MaxLines 3
    if ($null -eq $excerpt -or $excerpt.Lines.Count -ne 3 -or -not $excerpt.Lines[0].StartsWith('参考基线待重拍：CSharp ') -or
        ($excerpt.Lines -match '子进程预期失败')) {
        $failures.Add("退出码 75 的摘要应是末尾的延后清单：$(if ($null -ne $excerpt) { $excerpt.Lines -join ' / ' })")
    }
}
finally {
    foreach ($file in [System.IO.Directory]::GetFiles($workRoot)) { [System.IO.File]::Delete($file) }
    [System.IO.Directory]::Delete($workRoot)
}

if ($failures.Count -gt 0) {
    throw "suite-stage-failure-excerpt 失败：$($failures -join '；')"
}
Write-Output 'suite-stage-failure-excerpt: PASS（Tooling 与动效最终失败、混合编码、截断与日志回退、75 延后清单）'
