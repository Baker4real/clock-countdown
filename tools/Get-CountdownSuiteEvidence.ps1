#requires -Version 7.0
<# 只读查询明确指定的运行记录或实拍目录。输出为诊断 JSON，退出码只表示查询是否成功。 #>
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Run')] [string] $RunPath,
    [Parameter(Mandatory, ParameterSetName='Captures')] [string] $CaptureDirectory,
    [Parameter(ParameterSetName='Captures')] [ValidateRange(1, 1000)] [int] $Limit = 20
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSCmdlet.ParameterSetName -eq 'Captures') {
    $directory = Get-Item -LiteralPath $CaptureDirectory
    if (-not $directory.PSIsContainer) { throw 'CaptureDirectory 必须是实拍目录。' }
    $images = [Collections.Generic.List[string]]::new()
    $failures = [Collections.Generic.List[string]]::new()
    foreach ($file in Get-ChildItem -LiteralPath $directory.FullName -File -Recurse -Force) {
        $name = [IO.Path]::GetRelativePath($directory.FullName, $file.FullName).Replace('\', '/')
        if ($file.Extension -eq '.png') { $images.Add($name) }
        elseif ($file.Name -like 'failure*.txt') { $failures.Add($name) }
    }
    $images.Sort([StringComparer]::Ordinal)
    $failures.Sort([StringComparer]::Ordinal)
    # 相对路径参与摘要，改名、同名图移入另一层或截断展示列表都不会混淆内容。
    $manifest = [Text.StringBuilder]::new()
    foreach ($name in $images) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $directory.FullName $name) -Algorithm SHA256).Hash
        [void]$manifest.Append("$hash $name`n")
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($manifest.ToString())
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $fingerprint = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
    [pscustomobject]@{
        ImageCount = $images.Count; Images = @($images | Select-Object -First $Limit)
        FailureCount = $failures.Count; Failures = @($failures | Select-Object -First $Limit)
        Fingerprint = $fingerprint
    } | ConvertTo-Json -Compress
    return
}

Import-Module (Join-Path $PSScriptRoot 'Countdown.SuiteRun.psm1')
$file = Get-Item -LiteralPath $RunPath
$run = Read-SuiteRun -Path $file.FullName -ReadOnly
if ($run.RunId -cnotmatch '^\d{8}T\d{9}-[0-9a-f]{8}$' -or $file.Name -cne "$($run.RunId)-run.json") {
    throw 'RunId 与指定的运行记录文件名不匹配。'
}
$stages = foreach ($stage in $run.Stages) {
    if ($stage.Stage -notmatch '^[A-Za-z0-9]+$') { throw '阶段名称无效。' }
    # 归档可能搬过目录。只读同目录、同一运行号的日志，避免混入原工作区的内容。
    $stem = Join-Path $file.DirectoryName "$($run.RunId)-$($stage.Stage)"
    $local = [pscustomobject]@{
        Stage=$stage.Stage; ExitCode=$stage.ExitCode
        Stdout="$stem.out.log"; Stderr="$stem.err.log"; LauncherStderr="$stem.iso.err.log"
    }
    $excerpt = if ($stage.Status -in 'Failed', 'TimedOut') { Get-SuiteStageFailureExcerpt -Stage $local -MaxLines 6 }
    [pscustomobject]@{
        Stage=$stage.Stage; Status=$stage.Status; ExitCode=$stage.ExitCode; Failure=$stage.Failure
        Logs=@(foreach ($path in $local.Stdout, $local.Stderr, $local.LauncherStderr) {
            if ([IO.File]::Exists($path)) { [IO.Path]::GetFileName($path) }
        })
        Errors=@(if ($null -ne $excerpt) { $excerpt.Lines })
    }
}
[pscustomobject]@{
    RunId=$run.RunId; Status=$run.Status; ExitCode=$run.ExitCode; FinishedAtUtc=$run.FinishedAtUtc
    Source=$(if ($null -ne $run.PSObject.Properties['Source']) { $run.Source })
    Failure=$run.Failure; Stages=@($stages)
} | ConvertTo-Json -Depth 6 -Compress
