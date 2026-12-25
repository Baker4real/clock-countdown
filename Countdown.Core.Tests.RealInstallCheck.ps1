# Countdown.Core.Tests.ps1 的 RealInstallCheck 分段：可由 Installer 在单段运行时点源，也可由完整 Core 并发子进程独立执行。

$realInstallTempRoot = [System.IO.Path]::GetTempPath()
$realInstallOwnRoot = Join-Path $realInstallTempRoot ('clock-countdown-real-install-check-' + [guid]::NewGuid().ToString('N'))
$realInstallUtf8 = [System.Text.UTF8Encoding]::new($false)
try {
    # #294 review：真实安装探针的 Prepare 必须交付三个完整新格式包，DryRun 的三个 CheckOnly
    # 都经同一全包闭包门通过。这里不运行 Mode Run，不注册任务、不开窗口。
    $installerPrepareRun = Join-Path $realInstallOwnRoot ('minmin-288-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $installerPrepareOutput = Join-Path $realInstallOwnRoot ('real-install-check-output-' + [guid]::NewGuid().ToString('N'))
    $installerFaultApp = Join-Path $installerPrepareRun 'fault-app'
    [void] [System.IO.Directory]::CreateDirectory($installerPrepareRun)
    $realInstallAppSource = Join-Path $PSScriptRoot 'app'
    $realInstallAppFiles = [string[]]@([System.IO.Directory]::GetFiles($realInstallAppSource, '*', [System.IO.SearchOption]::AllDirectories))
    [void] [System.IO.Directory]::CreateDirectory($installerFaultApp)
    $realInstallDstFiles = [string[]]::new($realInstallAppFiles.Length)
    $realInstallCreatedDirs = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    for ($i = 0; $i -lt $realInstallAppFiles.Length; $i++) {
        $relPath = [System.IO.Path]::GetRelativePath($realInstallAppSource, $realInstallAppFiles[$i])
        $dstPath = [System.IO.Path]::Combine($installerFaultApp, $relPath)
        $realInstallDstFiles[$i] = $dstPath
        $parentDir = [System.IO.Path]::GetDirectoryName($dstPath)
        if (-not [string]::IsNullOrEmpty($parentDir) -and $realInstallCreatedDirs.Add($parentDir)) {
            [void] [System.IO.Directory]::CreateDirectory($parentDir)
        }
    }
    # 严禁对 app\ 建硬链接：若测试进程被中途终止，残留硬链接会导致 safe-tree-delete 拒绝清理 app\；改用 2 路 C# 并行真拷贝。
    if (-not ('CountdownInstallerFastIo' -as [type])) {
        $realInstallInstallerModule = Import-Module (Join-Path $PSScriptRoot 'Countdown.Installer.psm1') -Force -PassThru
        & $realInstallInstallerModule { Initialize-CountdownInstallerFastIo }
    }
    Assert-Equal $true ($null -ne ('CountdownInstallerFastIo' -as [type])) 'RealInstallCheck initializes parallel CountdownInstallerFastIo'
    [CountdownInstallerFastIo]::CopyFiles($realInstallAppFiles, $realInstallDstFiles)
    [System.IO.File]::AppendAllText((Join-Path $installerFaultApp 'holiday-data\README.md'), "`n# harmless package-closure fault injection`n", $realInstallUtf8)
    $installerRealInstallCheck = Join-Path $PSScriptRoot 'tools\Invoke-CountdownRealInstallCheck.ps1'
    $installerPrepareLock = 'Local\MinminCountdownRealInstallCheckTest-' + [guid]::NewGuid().ToString('N')
    & $installerRealInstallCheck -Mode Prepare -RunDirectory $installerPrepareRun -OutputDirectory $installerPrepareOutput `
        -PreviousApp (Join-Path $PSScriptRoot 'app') -CurrentApp (Join-Path $PSScriptRoot 'app') -FaultInjectedPublish $installerFaultApp | Out-Null
    & $installerRealInstallCheck -Mode DryRun -RunDirectory $installerPrepareRun -OutputDirectory $installerPrepareOutput -LockName $installerPrepareLock | Out-Null
    $installerPrepared = [System.IO.File]::ReadAllText((Join-Path $installerPrepareOutput 'prepare.json')) | ConvertFrom-Json -DateKind String
    $installerDryRun = [System.IO.File]::ReadAllText((Join-Path $installerPrepareOutput 'dryrun.json')) | ConvertFrom-Json -DateKind String
    Assert-Equal 3 @($installerPrepared.packages.PSObject.Properties).Count 'Real-install Prepare records all three package versions'
    foreach ($name in @('v1', 'v2', 'v3')) {
        $packageRoot = Join-Path $installerPrepareRun "packages\$name"
        Assert-Equal $true (Test-Path -LiteralPath (Join-Path $packageRoot 'Install-CountdownProgram.ps1') -PathType Leaf) "Prepare includes the package installer entry: $name"
        Assert-Equal $true (Test-Path -LiteralPath (Join-Path $packageRoot 'Countdown.Installer.psm1') -PathType Leaf) "Prepare includes the package installer module: $name"
        Assert-Equal $true (Test-Path -LiteralPath (Join-Path $packageRoot 'package-manifest.json') -PathType Leaf) "Prepare includes the generated package manifest: $name"
        $check = $installerDryRun.checkOnly.PSObject.Properties[$name].Value
        Assert-Equal 'True|preflight-not-rejected' "$([bool] $check.result.succeeded)|$(if ($check.result.failedStage -eq 'preflight') { 'preflight-rejected' } else { 'preflight-not-rejected' })" "Prepare to DryRun CheckOnly accepts the complete package: $name"
        Assert-Equal 0 ([int] $check.exitCode) "Prepare to DryRun CheckOnly exits zero: $name"
    }
}
finally {
    Remove-CountdownIsolatedTestTree -Path $realInstallOwnRoot -AllowedRoot $realInstallTempRoot
}
