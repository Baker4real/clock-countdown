#requires -Version 7.0
<#
.SYNOPSIS
    在不可见 Win32 桌面（CreateDesktopW）中启动一个 BelowNormal 优先级进程，
    标准输出/错误重定向到文件，等待退出并以唯一一行整数输出退出码。
    用于官方验证套件的窗口隔离：窗口在专用桌面对象中渲染，
    不出现在用户当前桌面，也不参与前台焦点竞争。
    隔离桌面无人可点：本 job 内进程弹出崩溃对话框（标题含 has stopped working / 已停止工作）时，
    以退出码 126 结束该进程，并把对话框标题与正文写进 StderrPath，不让已崩溃的进程挂到超时。
.OUTPUTS
    唯一一行整数：子进程退出码。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $FilePath,
    [string[]] $ArgumentList = @(),
    [Parameter(Mandatory)] [string] $WorkingDirectory,
    [Parameter(Mandatory)] [string] $StdoutPath,
    [Parameter(Mandatory)] [string] $StderrPath,
    [string] $DesktopName = 'MinminSuiteIso',
    [ValidateRange(1, 86400)] [int] $TimeoutSeconds = 1800,
    [string] $ProcessIdentityPath,
    [int] $OwnerProcessId = 0,
    [string] $OwnerStartedAtUtc
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module -Name (Join-Path $PSScriptRoot 'Countdown.NativeHelpers.psm1') -Force

$code = Start-CountdownIsolatedProcess `
    -FilePath $FilePath `
    -ArgumentList $ArgumentList `
    -WorkingDirectory $WorkingDirectory `
    -StdoutPath $StdoutPath `
    -StderrPath $StderrPath `
    -DesktopName $DesktopName `
    -TimeoutSeconds $TimeoutSeconds `
    -ProcessIdentityPath $ProcessIdentityPath `
    -OwnerProcessId $OwnerProcessId `
    -OwnerStartedAtUtc $OwnerStartedAtUtc `
    -DiagnosticPrefix 'Start-IsolatedSuiteProcess' `
    -Wait
Write-Output $code
