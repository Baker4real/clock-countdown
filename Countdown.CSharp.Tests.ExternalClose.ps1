#requires -Version 7.0
# #295 外部关闭：完整 CSharp 与 ExternalCloseOnly/CI 共用同一组真实 EXE 场景和断言。
function Invoke-ExternalCloseProgramLaunch {
    param(
        [Parameter(Mandatory)] [string] $Application,
        [Parameter(Mandatory)] [string] $InstallRoot,
        [switch] $CancelOnManager
    )

    if (-not ('CountdownFastRefusingProxy' -as [type])) {
        $proxySource = @'
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public sealed class CountdownFastRefusingProxy : IDisposable
{
    private static readonly byte[] ResponseBytes = Encoding.ASCII.GetBytes(
        "HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();

    public int Port { get; }

    public CountdownFastRefusingProxy()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(16);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() =>
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        stream.ReadTimeout = 200;
                        var buffer = new byte[1024];
                        _ = stream.Read(buffer, 0, buffer.Length);
                        stream.Write(ResponseBytes, 0, ResponseBytes.Length);
                        stream.Flush();
                        try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                    }
                    catch { }
                }
            });
        }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}
'@
        $cacheDir = Join-Path ([System.IO.Path]::GetTempPath()) 'minmin-addtype-cache'
        $hash = [Convert]::ToHexString(
            [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($proxySource))).Substring(0, 16)
        $cachedDll = Join-Path $cacheDir "CountdownFastRefusingProxy-$hash.dll"
        try {
            if (-not [System.IO.File]::Exists($cachedDll)) {
                [void][System.IO.Directory]::CreateDirectory($cacheDir)
                $tempDll = Join-Path $cacheDir ("CountdownFastRefusingProxy-$hash-" + [guid]::NewGuid().ToString('N') + '.tmp.dll')
                Add-Type -TypeDefinition $proxySource -Language CSharp -OutputAssembly $tempDll
                try { [System.IO.File]::Move($tempDll, $cachedDll, $true) }
                catch {
                    try { [System.IO.File]::Copy($tempDll, $cachedDll, $true) } catch { }
                    try { [System.IO.File]::Delete($tempDll) } catch { }
                }
            }
            if (-not ('CountdownFastRefusingProxy' -as [type]) -and [System.IO.File]::Exists($cachedDll)) {
                [void][System.Reflection.Assembly]::LoadFrom($cachedDll)
            }
        }
        catch { }
        if (-not ('CountdownFastRefusingProxy' -as [type])) {
            Add-Type -TypeDefinition $proxySource -Language CSharp
        }
    }

    $refusingProxy = [CountdownFastRefusingProxy]::new()
    $process = $null
    $secondProcess = $null
    try {
        $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Application)
        $startInfo.WorkingDirectory = $InstallRoot
        $startInfo.UseShellExecute = $false
        $startInfo.CreateNoWindow = $true
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $startInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
        $startInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
        foreach ($argument in @('--exit-after-ready-for-test', '--exit-after-ready-seconds', '300')) {
            $startInfo.ArgumentList.Add($argument)
        }
        if ($CancelOnManager) {
            foreach ($argument in @(
                    '--instance-activation-test-state', 'MainVisible',
                    '--settings-file', (Join-Path $InstallRoot 'settings.json'),
                    '--diagnostic-log-path', (Join-Path $InstallRoot 'logs\application.jsonl'))) {
                $startInfo.ArgumentList.Add($argument)
            }
        }
        foreach ($proxyVariable in @('HTTPS_PROXY', 'HTTP_PROXY', 'ALL_PROXY')) {
            $startInfo.Environment[$proxyVariable] = "http://127.0.0.1:$($refusingProxy.Port)"
        }
        [void] $startInfo.Environment.Remove('NO_PROXY')
        $process = [System.Diagnostics.Process]::Start($startInfo)
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()

        # 首帧就绪后按标题找悬浮窗；隔离桌面上不要求 Win32 可见枚举。
        $receiptPath = Join-Path $InstallRoot 'runtime-status.json'
        $readyDeadline = [DateTimeOffset]::UtcNow.AddSeconds(90)
        $receipt = $null
        $floating = $null
        while ($null -eq $floating -and -not $process.HasExited -and [DateTimeOffset]::UtcNow -lt $readyDeadline) {
            $receipt = Read-CountdownRuntimeReceipt -Path $receiptPath
            if ($null -ne $receipt -and [string] $receipt.stage -eq 'window-ready' -and [int] $receipt.processId -eq $process.Id) {
                $floating = @(
                    Get-ProcessTopLevelWindows -ProcessId $process.Id |
                        Where-Object Title -eq '敏敏子悬浮窗'
                ) | Select-Object -First 1
            }
            if ($null -eq $floating) { Start-Sleep -Milliseconds 50 }
        }

        $owner = $null
        $ownerVisible = $null
        $posted = $false
        if ($null -ne $floating) {
            $ownerHandle = [MinminCountdownActivationWindowProbe]::GetWindow([IntPtr]::new([long] $floating.Handle), 4)
            $owner = @(
                Get-ProcessTopLevelWindows -ProcessId $process.Id |
                    Where-Object Handle -eq $ownerHandle.ToInt64()
            ) | Select-Object -First 1
            if ($null -ne $owner) {
                $ownerVisible = [MinminCountdownActivationWindowProbe]::IsWindowVisible($ownerHandle)
                $posted = [MinminCountdownActivationWindowProbe]::PostMessage($ownerHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
            }
        }

        $confirmation = $null
        $cancelPosted = $false
        $replacement = $null
        $secondInstanceExited = $false
        $secondInstanceExitCode = $null
        $primaryAliveAfterActivation = $false
        if ($posted -and $CancelOnManager) {
            $confirmationDeadline = [DateTimeOffset]::UtcNow.AddSeconds(20)
            while ($null -eq $confirmation -and -not $process.HasExited -and [DateTimeOffset]::UtcNow -lt $confirmationDeadline) {
                $confirmation = @(
                    Get-ProcessTopLevelWindows -ProcessId $process.Id |
                        Where-Object Title -eq '退出敏敏子倒计时'
                ) | Select-Object -First 1
                if ($null -eq $confirmation) { Start-Sleep -Milliseconds 50 }
            }
            if ($null -ne $confirmation) {
                $cancelPosted = [MinminCountdownActivationWindowProbe]::PostMessage(
                    [IntPtr]::new([long] $confirmation.Handle), 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
            }

            if ($cancelPosted) {
                $replacementDeadline = [DateTimeOffset]::UtcNow.AddSeconds(20)
                while ($null -eq $replacement -and -not $process.HasExited -and [DateTimeOffset]::UtcNow -lt $replacementDeadline) {
                    $replacement = @(
                        Get-ProcessTopLevelWindows -ProcessId $process.Id |
                            Where-Object { $_.Title -eq '敏敏子悬浮窗' -and $_.Handle -ne $floating.Handle }
                    ) | Select-Object -First 1
                    if ($null -eq $replacement) { Start-Sleep -Milliseconds 50 }
                }

                # 不带参数的第二实例与快捷方式走同一条单实例激活路径。
                $secondStart = [System.Diagnostics.ProcessStartInfo]::new($Application)
                $secondStart.WorkingDirectory = $InstallRoot
                $secondStart.UseShellExecute = $false
                $secondStart.CreateNoWindow = $true
                foreach ($proxyVariable in @('HTTPS_PROXY', 'HTTP_PROXY', 'ALL_PROXY')) {
                    $secondStart.Environment[$proxyVariable] = "http://127.0.0.1:$($refusingProxy.Port)"
                }
                [void] $secondStart.Environment.Remove('NO_PROXY')
                $secondProcess = [System.Diagnostics.Process]::Start($secondStart)
                $secondInstanceExited = $secondProcess.WaitForExit(30000)
                if ($secondInstanceExited) { $secondInstanceExitCode = $secondProcess.ExitCode }
                $process.Refresh()
                $primaryAliveAfterActivation = -not $process.HasExited
            }
        }
        elseif ($posted) {
            [void] $process.WaitForExit(30000)
        }
        $exitedOnItsOwn = $process.HasExited
        if (-not $exitedOnItsOwn) {
            $process.Kill()
            [void] $process.WaitForExit(5000)
        }
        [void] $stdoutTask.GetAwaiter().GetResult()
        [pscustomobject]@{
            ProcessId = $process.Id
            FloatingFound = $null -ne $floating
            OwnerFound = $null -ne $owner
            OwnerTitle = if ($null -ne $owner) { [string] $owner.Title } else { $null }
            OwnerVisible = $ownerVisible
            Posted = $posted
            ExitedAfterClose = $posted -and -not $CancelOnManager -and $exitedOnItsOwn
            ExitCode = if ($exitedOnItsOwn) { $process.ExitCode } else { $null }
            ConfirmationFound = $null -ne $confirmation
            CancelPosted = $cancelPosted
            ReplacementFound = $null -ne $replacement
            SecondInstanceProcessId = if ($null -ne $secondProcess) { $secondProcess.Id } else { $null }
            SecondInstanceExited = $secondInstanceExited
            SecondInstanceExitCode = $secondInstanceExitCode
            PrimaryAliveAfterActivation = $primaryAliveAfterActivation
            Receipt = $receipt
            Stderr = $stderrTask.GetAwaiter().GetResult()
        }
    }
    finally {
        foreach ($externalProcess in @($secondProcess, $process)) {
            if ($null -ne $externalProcess) {
                if (-not $externalProcess.HasExited) {
                    $externalProcess.Kill()
                    [void] $externalProcess.WaitForExit(5000)
                }
                $externalProcess.Dispose()
            }
        }
        $refusingProxy.Dispose()
    }
}

function Invoke-ExternalCloseProcessTests {
    param(
        [Parameter(Mandatory)] [string] $Application,
        [Parameter(Mandatory)] [string] $TestRoot
    )

    $externalCloseInstallRoot = Join-Path $TestRoot 'external-close\install-root'
    $externalCloseProgramDirectory = Join-Path $externalCloseInstallRoot 'app'
    $externalCloseApplication = Join-Path $externalCloseProgramDirectory 'MinminCountdown.exe'
    $externalCancelInstallRoot = Join-Path $TestRoot 'external-close-cancel\install-root'
    $externalCancelProgramDirectory = Join-Path $externalCancelInstallRoot 'app'
    $externalCancelApplication = Join-Path $externalCancelProgramDirectory 'MinminCountdown.exe'
    New-Item -ItemType Directory -Path $externalCloseInstallRoot, $externalCancelInstallRoot | Out-Null
    Copy-CountdownApplicationPayload -SourceHost $Application -DestinationHost $externalCloseApplication
    try {
    $externalClose = Invoke-ExternalCloseProgramLaunch `
        -Application $externalCloseApplication `
        -InstallRoot $externalCloseInstallRoot
    $externalCloseEvents = @(
        (Read-SharedTestEvidenceText -Path (Join-Path $externalCloseInstallRoot 'logs\application.jsonl')) -split "`r?`n" |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { $_ | ConvertFrom-Json } |
            Where-Object { [int] $_.processId -eq $externalClose.ProcessId } |
            ForEach-Object { [string] $_.event })
    $externalCloseDetail = "exit=$($externalClose.ExitCode)；events=$($externalCloseEvents -join ',')；owner=$($externalClose.OwnerTitle) visible=$($externalClose.OwnerVisible)；stderr=$($externalClose.Stderr)"
    Assert-Equal $true $externalClose.FloatingFound "外部关闭：悬浮窗首帧就绪；$externalCloseDetail"
    Assert-Equal 5 ([int] $externalClose.Receipt.schemaVersion) '外部关闭：首帧运行状态回执使用 tokenless schema v5'
    $externalCloseReceiptFields = @($externalClose.Receipt.PSObject.Properties.Name | Sort-Object -CaseSensitive)
    Assert-Equal 'calendarState,processId,readyAtUtc,schemaVersion,sessionId,stage,timeZoneId' ($externalCloseReceiptFields -join ',') `
        '外部关闭：首帧回执不含启动令牌或 adapter 路径'
    Assert-Equal $true $externalClose.OwnerFound "外部关闭：悬浮窗归本进程的一个顶层所有者窗口；$externalCloseDetail"
    Assert-Equal $false ([bool] $externalClose.OwnerVisible) "外部关闭：悬浮窗的所有者是 ShowInTaskbar=False 带来的不可见窗口；$externalCloseDetail"
    Assert-Equal $true $externalClose.Posted "外部关闭：向悬浮窗的所有者投递 WM_CLOSE；$externalCloseDetail"
    Assert-Equal $true $externalClose.ExitedAfterClose "外部关闭：所有者收到 WM_CLOSE 后应用在期限内自行结束；$externalCloseDetail"
    Assert-Equal 0 $externalClose.ExitCode "外部关闭：应用正常结束，退出码 0；$externalCloseDetail"
    Assert-Equal 0 @($externalCloseEvents | Where-Object { $_ -eq 'FatalUnhandledException' }).Count "外部关闭：不记 FatalUnhandledException；$externalCloseDetail"
    Assert-Equal 0 @($externalCloseEvents | Where-Object { $_ -eq 'ExitConfirmationOffered' }).Count "外部关闭：不弹退出确认；$externalCloseDetail"
    Assert-Equal 1 @($externalCloseEvents | Where-Object { $_ -eq 'ExitConfirmationSkippedExternalClose' }).Count "外部关闭：诊断日志记一条外部关闭、跳过确认事件；$externalCloseDetail"
    Assert-Equal 1 @($externalCloseEvents | Where-Object { $_ -eq 'ProcessExited' }).Count "外部关闭：走完正常关停；$externalCloseDetail"

    Copy-CountdownApplicationPayload -SourceHost $Application -DestinationHost $externalCancelApplication
    try {
    $externalCancel = Invoke-ExternalCloseProgramLaunch `
        -Application $externalCancelApplication `
        -InstallRoot $externalCancelInstallRoot `
        -CancelOnManager
    $externalCancelEntries = @(
        (Read-SharedTestEvidenceText -Path (Join-Path $externalCancelInstallRoot 'logs\application.jsonl')) -split "`r?`n" |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { $_ | ConvertFrom-Json } |
            Where-Object { [int] $_.processId -eq $externalCancel.ProcessId })
    $externalCancelEvents = @($externalCancelEntries | ForEach-Object { [string] $_.event })
    $externalCancelDetail = "secondExit=$($externalCancel.SecondInstanceExitCode)；events=$($externalCancelEvents -join ',')；stderr=$($externalCancel.Stderr)"
    Assert-Equal $true $externalCancel.FloatingFound "外部关闭后取消：悬浮窗首帧就绪；$externalCancelDetail"
    Assert-Equal $true $externalCancel.Posted "外部关闭后取消：向悬浮窗所有者投递 WM_CLOSE；$externalCancelDetail"
    Assert-Equal $true $externalCancel.ConfirmationFound "外部关闭后取消：管理窗口上弹出退出确认；$externalCancelDetail"
    Assert-Equal $true $externalCancel.CancelPosted "外部关闭后取消：WM_CLOSE 取消退出确认；$externalCancelDetail"
    Assert-Equal $true $externalCancel.ReplacementFound "外部关闭后取消：应用创建新的悬浮窗，而不是留下已关闭实例；$externalCancelDetail"
    Assert-Equal $true $externalCancel.SecondInstanceExited "外部关闭后取消：第二个实例在期限内结束；$externalCancelDetail"
    Assert-Equal 0 $externalCancel.SecondInstanceExitCode "外部关闭后取消：第二个实例收到激活确认后正常退出；$externalCancelDetail"
    Assert-Equal $true $externalCancel.PrimaryAliveAfterActivation "外部关闭后取消：激活之后主实例仍运行；$externalCancelDetail"
    Assert-Equal 1 @($externalCancelEvents | Where-Object { $_ -eq 'ExitConfirmationOffered' }).Count "外部关闭后取消：记录一次退出确认；$externalCancelDetail"
    Assert-Equal 1 @($externalCancelEvents | Where-Object { $_ -eq 'ExitConfirmationCancelled' }).Count "外部关闭后取消：记录取消；$externalCancelDetail"
    Assert-Equal 1 @($externalCancelEvents | Where-Object { $_ -eq 'FloatingWindowRecreatedAfterExternalClose' }).Count "外部关闭后取消：记录悬浮窗重建；$externalCancelDetail"
    Assert-Equal 0 @($externalCancelEvents | Where-Object { $_ -eq 'ExitConfirmationSkippedExternalClose' }).Count "外部关闭后取消：管理窗口可用时不走无窗口外部关闭；$externalCancelDetail"
    Assert-Equal 0 @($externalCancelEvents | Where-Object { $_ -eq 'FatalUnhandledException' }).Count "外部关闭后取消与激活：不记 FatalUnhandledException；$externalCancelDetail"
    $externalCancelActivation = @($externalCancelEntries | Where-Object { $_.event -eq 'InstanceActivationHandled' })
    Assert-Equal 1 $externalCancelActivation.Count "外部关闭后取消：主实例处理一次激活；$externalCancelDetail"
    Assert-Equal 'Activated|VisibleNormal|1|True|True' `
        "$($externalCancelActivation[0].activationResult)|$($externalCancelActivation[0].activationStateAfter)|$($externalCancelActivation[0].interactiveFloatingWindowCount)|$($externalCancelActivation[0].mainWindowVisibleAfter)|$($externalCancelActivation[0].managerStatePreserved)" `
        "外部关闭后取消：激活恢复唯一悬浮窗并保留可见管理窗口的状态；$externalCancelDetail"
    }
    finally {
        Remove-CountdownApplicationPayload -DestinationHost $externalCancelApplication
    }
    }
    finally {
        Remove-CountdownApplicationPayload -DestinationHost $externalCloseApplication
    }
    Write-TestSegmentTiming -Name 'ExternalClose'
}

function Invoke-ExternalCloseOnlyTests {
    param([Parameter(Mandatory)] [string] $RepositoryRoot)

    $application = Join-Path $RepositoryRoot 'app\MinminCountdown.exe'
    if (-not (Test-Path -LiteralPath $application -PathType Leaf)) { throw "未找到待验证的 C# 应用宿主：$application" }
    $tempGroupRoot = [System.IO.Path]::GetFullPath((Join-Path ([System.IO.Path]::GetTempPath()) 'clock-countdown-external-close'))
    $testRoot = [System.IO.Path]::GetFullPath((Join-Path $tempGroupRoot ([guid]::NewGuid().ToString('N'))))
    if (-not $testRoot.StartsWith($tempGroupRoot.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) { throw '拒绝在隔离临时测试根外创建 ExternalClose 数据。' }
    New-Item -ItemType Directory -Path $testRoot | Out-Null
    $originalError = $null
    try {
        Invoke-ExternalCloseProcessTests -Application $application -TestRoot $testRoot
        [pscustomobject]@{ Passed = $script:assertions; Failed = 0; ExternalCloseOnly = $true; ProcessScenarios = 2 }
    }
    catch { $originalError = $_; throw }
    finally {
        if (Test-Path -LiteralPath $testRoot -PathType Container) {
            try {
                Remove-CountdownIsolatedCSharpTestTree -Path $testRoot -AllowedRoot $tempGroupRoot
            }
            catch {
                if ($null -eq $originalError) { throw }
                [Console]::Error.WriteLine("WARNING: 测试已失败，清理失败不覆盖原始错误：$($_.Exception.Message)")
            }
        }
    }
}
