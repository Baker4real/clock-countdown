#requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$inspect = Join-Path $PSScriptRoot 'Get-CountdownSuiteEvidence.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ('suite-inspection-' + [guid]::NewGuid().ToString('N'))
$id = '20260101T000000000-12345678'
$path = Join-Path $root "$id-run.json"
$summary = Join-Path $root "$id-summary.json"

function Assert-Inspection([bool] $Condition, [string] $Reason) {
    if (-not $Condition) { throw $Reason }
}

function Inspect-Run {
    $run | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $path -Encoding utf8NoBOM
    $before = (Get-FileHash -LiteralPath $path).Hash
    $result = & $inspect -RunPath $path | ConvertFrom-Json
    Assert-Inspection ((Get-FileHash -LiteralPath $path).Hash -eq $before) '查询改写了运行记录'
    return $result
}

[void][IO.Directory]::CreateDirectory($root)
try {
    $stage = @{ Stage='CSharp'; Status='Running'; ExitCode=$null; FinishedAtUtc=$null; Failure=$null }
    $run = @{
        SchemaVersion=1; RunId=$id; Status='Running'; Stages=@($stage); FinishedAtUtc=$null
        StatePath=$path; SummaryPath=$summary; ExitCode=$null; Failure=$null
        Owner=@{ProcessId=$PID; StartedAtUtc=(Get-Process -Id $PID).StartTime.ToUniversalTime().ToString('o')}
    }
    [IO.File]::WriteAllText($summary, '[]')
    $active = Inspect-Run
    Assert-Inspection ($active.Status -ceq 'Running' -and $null -eq $active.Source -and $null -eq $active.ExitCode) '已有摘要的初始化阶段应保持 Running'
    $run.Owner.StartedAtUtc = '2000-01-01T00:00:00Z'
    $stale = Inspect-Run
    Assert-Inspection ($stale.Status -ceq 'Interrupted' -and $stale.Stages[0].Status -ceq 'Interrupted' -and
        $null -eq $stale.FinishedAtUtc -and [IO.File]::ReadAllText($summary) -ceq '[]') '失效身份应仅在内存中识别，不能伪造结束时间或改写摘要'

    $run.Source = @{Commit='a' * 40; CommitAtEnd='b' * 40; CleanAtStart=$true; CleanAtEnd=$false}
    $run.FinishedAtUtc = '2026-01-01T01:00:00Z'
    $run.Status = $stage.Status = 'Failed'
    $run.ExitCode = 1
    $stage.ExitCode = 75
    $stage.Failure = 'baseline pending'
    $stage.Stderr = Join-Path $root 'wrong.err.log'
    [IO.File]::WriteAllText($stage.Stderr, 'other run')
    $withoutLogs = Inspect-Run
    Assert-Inspection ($withoutLogs.Stages[0].Logs.Count -eq 0 -and $withoutLogs.Stages[0].Errors.Count -eq 0 -and
        $withoutLogs.Stages[0].Failure -ceq 'baseline pending') '缺日志时只能保留回执里的失败原因'
    [IO.File]::WriteAllText((Join-Path $root "$id-CSharp.err.log"), 'source mismatch')
    $failed = Inspect-Run
    Assert-Inspection ($failed.Status -ceq 'Failed' -and $failed.Stages[0].ExitCode -eq 75 -and
        $failed.Stages[0].Errors[0] -ceq 'source mismatch' -and $failed.Source.CleanAtEnd -eq $false -and
        $failed.Source.CommitAtEnd -cne $failed.Source.Commit) '退出码 75、实际相邻日志与源码变化须保留'
    $run.Status = $stage.Status = 'Completed'
    $stage.Failure = $null
    $run.ExitCode = $stage.ExitCode = 0
    $success = Inspect-Run
    Assert-Inspection ($success.Status -ceq 'Completed' -and $success.Stages[0].Errors.Count -eq 0) '成功阶段不应展示旧错误'
    $run.RunId = 'another'
    $rejected = $false
    try { $null = Inspect-Run } catch { $rejected = $_.Exception.Message -match 'RunId' }
    Assert-Inspection $rejected '运行编号不一致未拒绝'

    foreach ($name in 'spring','winter') {
        [void][IO.Directory]::CreateDirectory((Join-Path $root $name))
        [IO.File]::WriteAllText((Join-Path $root "$name/view.png"), 'fixture')
    }
    [IO.File]::WriteAllText((Join-Path $root 'winter/failure-layout.txt'), 'fixture')
    $index = & $inspect -CaptureDirectory $root | ConvertFrom-Json
    Assert-Inspection ($index.ImageCount -eq 2 -and ($index.Images -join ',') -ceq 'spring/view.png,winter/view.png' -and
        $index.Failures[0] -ceq 'winter/failure-layout.txt') '子目录同名图片被覆盖或未找到失败记录'
    [IO.File]::WriteAllText((Join-Path $root 'winter/view.png'), 'changed')
    $changed = & $inspect -CaptureDirectory $root -Limit 1 | ConvertFrom-Json
    Assert-Inspection ($changed.Fingerprint -cne $index.Fingerprint -and $changed.Images.Count -eq 1 -and
        $changed.ImageCount -eq 2) '限制输出时漏验末张图片'
    [IO.File]::Delete((Join-Path $root 'winter/view.png'))
    $missing = & $inspect -CaptureDirectory $root | ConvertFrom-Json
    Assert-Inspection ($missing.ImageCount -eq 1 -and $missing.Fingerprint -cne $changed.Fingerprint) '缺图未改变指纹'
    Write-Output 'suite-inspection: PASS'
}
finally {
    [IO.Directory]::Delete($root, $true)
}
