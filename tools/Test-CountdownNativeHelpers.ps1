#requires -Version 7.0
# 仓内统一原生辅助模块（tools/Countdown.NativeHelpers.psm1）的行为与无锁加载契约测试。
# 覆盖：无锁内存字节缓存加载（加载后可立即删除磁盘 DLL）、并发编译无残留、无锁程序集加载、
# 并行 SHA-256（含已知测试向量、相对路径前缀与 AllowMissing）、拒绝联网代理、桌面探针与隔离进程同步/异步/超时/强杀。
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$modulePath = Join-Path $PSScriptRoot 'Countdown.NativeHelpers.psm1'
$failures = [System.Collections.Generic.List[string]]::new()
$assertions = 0

function Assert-NativeHelper {
    param(
        [Parameter(Mandatory)] [bool] $Condition,
        [Parameter(Mandatory)] [string] $Message
    )
    $script:assertions++
    if (-not $Condition) {
        $script:failures.Add($Message)
    }
}

if (-not (Test-Path -LiteralPath $modulePath -PathType Leaf)) {
    throw "缺少待测模块：$modulePath"
}

Import-Module -Name $modulePath -Force

$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('minmin-native-helpers-test-' + [guid]::NewGuid().ToString('N'))
[void] [System.IO.Directory]::CreateDirectory($testRoot)
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$pwshPath = (Get-Process -Id $PID).Path

try {
    # --- 1. Import-CountdownCachedCSharpType：无管道污染、无锁内存加载、跨进程缓存命中与并发竞态 ---
    $cacheDir = Join-Path $testRoot 'addtype-cache'
    $uniqueSuffix = [guid]::NewGuid().ToString('N').Substring(0, 12)
    $typeName = "MinminNativeCacheProbe_$uniqueSuffix"
    $probeSource = @"
public static class $typeName
{
    public static int Add(int a, int b) => a + b;
}
"@
    $silentOutput = @(Import-CountdownCachedCSharpType -TypeNames @($typeName) -CacheName 'NativeCacheProbe' -Source $probeSource -CacheDirectory $cacheDir)
    Assert-NativeHelper ($silentOutput.Count -eq 0) 'Import-CountdownCachedCSharpType 默认不向管道泄漏输出'
    Assert-NativeHelper ($null -ne ($typeName -as [type])) '缓存编译后目标类型已加载'
    Assert-NativeHelper (([type]$typeName)::Add(19, 23) -eq 42) '缓存加载的类型可正常调用'

    $cacheDlls = @(Get-ChildItem -LiteralPath $cacheDir -Filter 'NativeCacheProbe-*.dll' -File | Where-Object { $_.Name -notlike '*.tmp.dll' })
    $leftoverTmps = @(Get-ChildItem -LiteralPath $cacheDir -Filter '*.tmp.dll' -File)
    Assert-NativeHelper ($cacheDlls.Count -eq 1) "缓存目录恰好产出 1 份内容哈希 DLL（实际 $($cacheDlls.Count)）"
    Assert-NativeHelper ($leftoverTmps.Count -eq 0) "缓存编译不残留 .tmp.dll（实际 $($leftoverTmps.Count)）"

    # 跨进程缓存命中 + 无锁验证（必须在子进程加载同一 DLL 后立即在子进程内成功删除该 DLL！）
    $childCacheScript = Join-Path $testRoot 'child-cache-hit.ps1'
    @'
param(
    [Parameter(Mandatory)] [string] $ModulePath,
    [Parameter(Mandatory)] [string] $CacheDir,
    [Parameter(Mandatory)] [string] $TypeName,
    [Parameter(Mandatory)] [string] $SourcePath
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name $ModulePath -Force
$src = [System.IO.File]::ReadAllText($SourcePath)
$info = Import-CountdownCachedCSharpType -TypeNames @($TypeName) -CacheName 'NativeCacheProbe' -Source $src -CacheDirectory $CacheDir -PassThru
$sum = ([type]$TypeName)::Add(7, 8)
$deletedAfterLoad = $false
try {
    [System.IO.File]::Delete($info.CachePath)
    $deletedAfterLoad = -not [System.IO.File]::Exists($info.CachePath)
}
catch {
    $deletedAfterLoad = $false
}
$secondInfo = Import-CountdownCachedCSharpType -TypeNames @($TypeName) -CacheName 'NativeCacheProbe' -Source $src -CacheDirectory $CacheDir -PassThru
[pscustomobject]@{
    LoadedFromCache = [bool] $info.LoadedFromCache
    Compiled = [bool] $info.Compiled
    AlreadyLoadedSecond = [bool] $secondInfo.AlreadyLoaded
    Sum = $sum
    DeletedAfterLoad = $deletedAfterLoad
} | ConvertTo-Json -Compress
'@ | Set-Content -LiteralPath $childCacheScript -Encoding utf8NoBOM
    $probeSourcePath = Join-Path $testRoot 'probe.cs'
    [System.IO.File]::WriteAllText($probeSourcePath, $probeSource, $utf8NoBom)

    $childJson = (@(& $pwshPath -NoLogo -NoProfile -NonInteractive -File $childCacheScript `
                -ModulePath $modulePath -CacheDir $cacheDir -TypeName $typeName -SourcePath $probeSourcePath) -join "`n").Trim()
    Assert-NativeHelper ($LASTEXITCODE -eq 0) "跨进程缓存命中子进程退出码 0（实际 $LASTEXITCODE）"
    $childResult = $childJson | ConvertFrom-Json
    Assert-NativeHelper ([bool] $childResult.LoadedFromCache) '子进程直接命中磁盘缓存而非重新编译'
    Assert-NativeHelper (-not [bool] $childResult.Compiled) '缓存命中时 Compiled 为 false'
    Assert-NativeHelper ([bool] $childResult.AlreadyLoadedSecond) '二次调用走已加载快路径'
    Assert-NativeHelper ([int] $childResult.Sum -eq 15) '缓存命中类型方法调用返回正确结果'
    Assert-NativeHelper ([bool] $childResult.DeletedAfterLoad) '无锁内存字节加载：加载后同进程可立即删除磁盘缓存 DLL'

    # 并发竞态测试：两个子进程同时对冷缓存目录编译同一内容哈希类型，均须成功且零 .tmp.dll 残留
    $raceCacheDir = Join-Path $testRoot 'race-cache'
    $raceType = "MinminNativeRaceProbe_$uniqueSuffix"
    $raceSourcePath = Join-Path $testRoot 'race.cs'
    [System.IO.File]::WriteAllText($raceSourcePath, @"
using System;
using System.Reflection;
using System.Threading.Tasks;
public static class $raceType
{
    public static int Value() => 99;
    public static bool ProbeBackgroundResolve() =>
        Task.Run(() =>
        {
            try { Assembly.Load("NonExistentSatelliteProbe.resources, Version=1.0.0.0, Culture=zh-CN"); } catch { }
            try { Assembly.Load("NonExistentSiblingProbe, Version=1.0.0.0"); } catch { }
            return true;
        }).GetAwaiter().GetResult();
}
"@, $utf8NoBom)
    $raceWorkerScript = Join-Path $testRoot 'race-worker.ps1'
    @'
param(
    [Parameter(Mandatory)] [string] $ModulePath,
    [Parameter(Mandatory)] [string] $CacheDir,
    [Parameter(Mandatory)] [string] $TypeName,
    [Parameter(Mandatory)] [string] $SourcePath,
    [Parameter(Mandatory)] [string] $BarrierPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name $ModulePath -Force
$src = [System.IO.File]::ReadAllText($SourcePath)
while (-not [System.IO.File]::Exists($BarrierPath)) { Start-Sleep -Milliseconds 5 }
Import-CountdownCachedCSharpType -TypeNames @($TypeName) -CacheName 'NativeRaceProbe' -Source $src -CacheDirectory $CacheDir
Write-Output ([type]$TypeName)::Value()
'@ | Set-Content -LiteralPath $raceWorkerScript -Encoding utf8NoBOM
    $raceBarrier = Join-Path $testRoot 'race.go'
    $raceProcs = @()
    try {
        for ($r = 0; $r -lt 2; $r++) {
            $psi = [System.Diagnostics.ProcessStartInfo]::new($pwshPath)
            $psi.UseShellExecute = $false
            $psi.CreateNoWindow = $true
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.StandardOutputEncoding = $utf8NoBom
            $psi.StandardErrorEncoding = $utf8NoBom
            foreach ($a in @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $raceWorkerScript,
                    '-ModulePath', $modulePath, '-CacheDir', $raceCacheDir, '-TypeName', $raceType,
                    '-SourcePath', $raceSourcePath, '-BarrierPath', $raceBarrier)) {
                [void] $psi.ArgumentList.Add($a)
            }
            $p = [System.Diagnostics.Process]::Start($psi)
            $raceProcs += [pscustomobject]@{
                Proc = $p
                OutTask = $p.StandardOutput.ReadToEndAsync()
                ErrTask = $p.StandardError.ReadToEndAsync()
            }
        }
        Start-Sleep -Milliseconds 200
        [System.IO.File]::WriteAllText($raceBarrier, 'go', $utf8NoBom)
        foreach ($rp in $raceProcs) {
            $ok = $rp.Proc.WaitForExit(30000)
            $stdout = $rp.OutTask.GetAwaiter().GetResult().Trim()
            $stderr = $rp.ErrTask.GetAwaiter().GetResult().Trim()
            Assert-NativeHelper ($ok -and $rp.Proc.ExitCode -eq 0 -and $stdout -eq '99') "并发缓存编译子进程成功（ok=$ok exit=$($rp.Proc.ExitCode) out='$stdout' err='$stderr'）"
        }
    }
    finally {
        foreach ($rp in $raceProcs) {
            if (-not $rp.Proc.HasExited) { try { $rp.Proc.Kill($true) } catch { } }
            $rp.Proc.Dispose()
        }
    }
    $raceTmps = @(Get-ChildItem -LiteralPath $raceCacheDir -Filter '*.tmp.dll' -File -ErrorAction SilentlyContinue)
    $raceDlls = @(Get-ChildItem -LiteralPath $raceCacheDir -Filter 'NativeRaceProbe-*.dll' -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike '*.tmp.dll' })
    Assert-NativeHelper ($raceDlls.Count -eq 1 -and $raceTmps.Count -eq 0) "并发竞态后保留唯一缓存 DLL 且零 .tmp.dll 残留（dlls=$($raceDlls.Count) tmps=$($raceTmps.Count)）"

    # --- 2. Import-CountdownAssemblyFromMemory：无锁加载现有磁盘 DLL ---
    $memDllSource = Join-Path $testRoot 'mem-load-copy.dll'
    [System.IO.File]::Copy($raceDlls[0].FullName, $memDllSource, $true)
    $memLoadScript = Join-Path $testRoot 'mem-load-child.ps1'
    @'
param(
    [Parameter(Mandatory)] [string] $ModulePath,
    [Parameter(Mandatory)] [string] $DllPath,
    [Parameter(Mandatory)] [string] $TypeName
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name $ModulePath -Force
$asm = Import-CountdownAssemblyFromMemory -Path $DllPath -ResolveSiblings
$val = $asm.GetType($TypeName, $true).GetMethod('Value').Invoke($null, @())
[System.IO.File]::Delete($DllPath)
# 后台 ThreadPool 线程触发未命中程序集/资源查找时不得因 PowerShell TLS 触发递归 StackOverflow
$bgCompleted = [bool] $asm.GetType($TypeName, $true).GetMethod('ProbeBackgroundResolve').Invoke($null, @())
[pscustomobject]@{
    Value = [int] $val
    Deleted = -not [System.IO.File]::Exists($DllPath)
    BackgroundThreadSafe = $bgCompleted
} | ConvertTo-Json -Compress
'@ | Set-Content -LiteralPath $memLoadScript -Encoding utf8NoBOM
    $memJson = (@(& $pwshPath -NoLogo -NoProfile -NonInteractive -File $memLoadScript `
                -ModulePath $modulePath -DllPath $memDllSource -TypeName $raceType) -join "`n").Trim()
    Assert-NativeHelper ($LASTEXITCODE -eq 0) "Import-CountdownAssemblyFromMemory 子进程退出码 0（实际 $LASTEXITCODE）"
    $memResult = $memJson | ConvertFrom-Json
    Assert-NativeHelper ([int] $memResult.Value -eq 99 -and [bool] $memResult.Deleted -and [bool] $memResult.BackgroundThreadSafe) 'Import-CountdownAssemblyFromMemory 无锁加载、允许立即删原 DLL 且后台线程解析零栈溢出'

    # --- 3. Get-CountdownFileSha256 & Get-CountdownFilesSha256 ---
    $hashDir = Join-Path $testRoot 'hash-files'
    $subDir = Join-Path $hashDir 'nested'
    [void] [System.IO.Directory]::CreateDirectory($subDir)
    $emptyFile = Join-Path $hashDir 'empty.bin'
    $abcFile = Join-Path $subDir 'abc.txt'
    [System.IO.File]::WriteAllBytes($emptyFile, [byte[]]@())
    [System.IO.File]::WriteAllBytes($abcFile, [System.Text.Encoding]::ASCII.GetBytes('abc'))

    # 已知标准 SHA-256 向量（独立真源）
    $expectedEmptySha = 'E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855'
    $expectedAbcSha = 'BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD'
    Assert-NativeHelper ((Get-CountdownFileSha256 -LiteralPath $emptyFile) -ceq $expectedEmptySha) '单文件 SHA-256 命中空文件标准向量'
    Assert-NativeHelper ((Get-CountdownFileSha256 -LiteralPath $abcFile) -ceq $expectedAbcSha) '单文件 SHA-256 命中 abc 标准向量'

    # 30 个文件走 Parallel.For 路径（阈值 >= 24）
    $batchPaths = [System.Collections.Generic.List[string]]::new()
    $batchPaths.Add($emptyFile)
    $batchPaths.Add($abcFile)
    for ($i = 0; $i -lt 28; $i++) {
        $f = Join-Path $subDir ("item-$i.txt")
        [System.IO.File]::WriteAllText($f, "payload-$i", $utf8NoBom)
        $batchPaths.Add($f)
    }
    $batchEntries = @(Get-CountdownFilesSha256 -Paths $batchPaths.ToArray() -BaseDirectory $hashDir -Prefix 'app\' -MaxDegreeOfParallelism 4)
    Assert-NativeHelper ($batchEntries.Count -eq 30) "并行批量 SHA-256 返回全部 30 项（实际 $($batchEntries.Count)）"
    Assert-NativeHelper ($batchEntries[0].RelativePath -ceq 'app\empty.bin' -and $batchEntries[0].Sha256 -ceq $expectedEmptySha) '批量 SHA-256 第 0 项顺序、相对路径前缀与哈希正确'
    Assert-NativeHelper ($batchEntries[1].RelativePath -ceq 'app\nested\abc.txt' -and $batchEntries[1].Sha256 -ceq $expectedAbcSha) '批量 SHA-256 第 1 项子目录反斜杠相对路径与哈希正确'

    $missingPath = Join-Path $hashDir 'does-not-exist.bin'
    $allowMissingEntries = @(Get-CountdownFilesSha256 -Paths @($abcFile, $missingPath) -AllowMissing)
    Assert-NativeHelper ($allowMissingEntries.Count -eq 2 -and $allowMissingEntries[0].Sha256 -ceq $expectedAbcSha -and $null -eq $allowMissingEntries[1].Sha256) 'AllowMissing 对缺失文件返回 null 且保留已有文件哈希'

    $missingThrew = $false
    try {
        $null = @(Get-CountdownFilesSha256 -Paths @($missingPath))
    }
    catch {
        $missingThrew = $true
    }
    Assert-NativeHelper $missingThrew '未传 AllowMissing 时缺失文件立即抛错'
    Assert-NativeHelper (@(Get-CountdownFilesSha256 -Paths @()).Count -eq 0) '空路径集合返回空结果'

    # --- 4. New-CountdownRefusingProxy ---
    $proxy = New-CountdownRefusingProxy
    try {
        Assert-NativeHelper ($proxy.Port -gt 0 -and $proxy.ProxyUri -ceq "http://127.0.0.1:$($proxy.Port)") "拒绝代理分配有效回环端口与 URI（$($proxy.ProxyUri)）"
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $tcp = [System.Net.Sockets.TcpClient]::new()
        try {
            $tcp.Connect([System.Net.IPAddress]::Loopback, $proxy.Port)
            $stream = $tcp.GetStream()
            $stream.ReadTimeout = 2000
            $req = [System.Text.Encoding]::ASCII.GetBytes("GET http://example.invalid/ HTTP/1.1`r`nHost: example.invalid`r`n`r`n")
            $stream.Write($req, 0, $req.Length)
            $stream.Flush()
            $buf = [byte[]]::new(256)
            $read = $stream.Read($buf, 0, $buf.Length)
            $responseText = [System.Text.Encoding]::ASCII.GetString($buf, 0, $read)
            $sw.Stop()
            Assert-NativeHelper ($responseText.StartsWith('HTTP/1.1 502 Bad Gateway', [StringComparison]::Ordinal) -and $sw.ElapsedMilliseconds -lt 2000) "拒绝代理毫秒级返回 HTTP 502（耗时 $($sw.ElapsedMilliseconds)ms）"
        }
        finally {
            $tcp.Dispose()
        }
    }
    finally {
        $proxy.Dispose()
    }

    # --- 5. Get-CountdownCurrentDesktopName & Test-CountdownIsIsolatedDesktop ---
    $desktopName = Get-CountdownCurrentDesktopName
    Assert-NativeHelper (-not [string]::IsNullOrWhiteSpace($desktopName)) "Get-CountdownCurrentDesktopName 返回非空桌面名（$desktopName）"
    Assert-NativeHelper (Test-CountdownIsIsolatedDesktop -DesktopName 'MinminSuiteIso') '缺省隔离桌面名通过校验'
    Assert-NativeHelper (Test-CountdownIsIsolatedDesktop -DesktopName 'MinminSuiteIso-NativeTest') '带阶段后缀隔离桌面名通过校验'
    Assert-NativeHelper (-not (Test-CountdownIsIsolatedDesktop -DesktopName 'Default')) 'Default 桌面名被判为非隔离'

    # 二次模块导入防驱逐：先导 NativeHelpers 再导 SuiteIsolation，调用方作用域仍保留 NativeHelpers 命令
    Import-Module -Name (Join-Path $PSScriptRoot 'Countdown.SuiteIsolation.psm1') -Force
    Assert-NativeHelper ($null -ne (Get-Command -Name 'Import-CountdownCachedCSharpType' -ErrorAction SilentlyContinue)) '导入 Countdown.SuiteIsolation.psm1 后调用方仍可见 Import-CountdownCachedCSharpType'
    Assert-NativeHelper ((Get-SuiteThreadDesktopName) -ceq $desktopName) 'SuiteIsolation 经统一模块返回一致的当前线程桌面名'

    # --- 6. Start-CountdownIsolatedProcess：同步 -Wait（桌面名、环境变量、身份文件、退出码）、异步句柄、超时 124 与 Kill ---
    $syncOut = Join-Path $testRoot 'sync.out.log'
    $syncErr = Join-Path $testRoot 'sync.err.log'
    $syncIdentity = Join-Path $testRoot 'sync.identity.json'
    $syncChildScript = Join-Path $testRoot 'sync-child.ps1'
    @'
param([Parameter(Mandatory)] [string] $ModulePath)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module -Name $ModulePath -Force
$d = Get-CountdownCurrentDesktopName
Write-Output ("DESKTOP=$d;CUSTOM=$($env:MINMIN_NATIVE_TEST_ENV);REMOVED=$($null -eq $env:MINMIN_NATIVE_REMOVE_ME)")
[Console]::Error.WriteLine('STDERR_OK')
exit 42
'@ | Set-Content -LiteralPath $syncChildScript -Encoding utf8NoBOM

    $prevRemoveEnv = $env:MINMIN_NATIVE_REMOVE_ME
    $env:MINMIN_NATIVE_REMOVE_ME = 'should-be-removed'
    try {
        $syncExit = Start-CountdownIsolatedProcess `
            -FilePath $pwshPath `
            -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $syncChildScript, '-ModulePath', $modulePath) `
            -WorkingDirectory $testRoot `
            -StdoutPath $syncOut `
            -StderrPath $syncErr `
            -DesktopName 'MinminSuiteIso-NativeHelpersSync' `
            -EnvironmentVariables @{ MINMIN_NATIVE_TEST_ENV = 'hello-world'; MINMIN_NATIVE_REMOVE_ME = $null } `
            -ProcessIdentityPath $syncIdentity `
            -TimeoutSeconds 60 `
            -Wait
    }
    finally {
        if ($null -eq $prevRemoveEnv) { Remove-Item Env:MINMIN_NATIVE_REMOVE_ME -ErrorAction SilentlyContinue }
        else { $env:MINMIN_NATIVE_REMOVE_ME = $prevRemoveEnv }
    }
    $syncStdoutText = ([System.IO.File]::ReadAllText($syncOut, $utf8NoBom)).Trim()
    $syncStderrText = ([System.IO.File]::ReadAllText($syncErr, $utf8NoBom)).Trim()
    $syncIdentityJson = if ([System.IO.File]::Exists($syncIdentity)) { [System.IO.File]::ReadAllText($syncIdentity, $utf8NoBom) | ConvertFrom-Json } else { $null }
    Assert-NativeHelper ($syncExit -eq 42) "同步隔离启动保留非零退出码 42（实际 $syncExit）"
    Assert-NativeHelper ($syncStdoutText -ceq 'DESKTOP=MinminSuiteIso-NativeHelpersSync;CUSTOM=hello-world;REMOVED=True') "同步隔离启动隔离桌面、环境变量覆盖与清除正确（实际 '$syncStdoutText'）"
    Assert-NativeHelper ($syncStderrText -ceq 'STDERR_OK') "同步隔离启动捕获 stderr（实际 '$syncStderrText'）"
    Assert-NativeHelper ($null -ne $syncIdentityJson -and [int] $syncIdentityJson.ProcessId -gt 0 -and -not [string]::IsNullOrWhiteSpace([string] $syncIdentityJson.StartedAtUtc)) '同步隔离启动写出进程身份 JSON'

    # 异步句柄 + Kill($true) + Dispose
    $asyncOut = Join-Path $testRoot 'async.out.log'
    $asyncErr = Join-Path $testRoot 'async.err.log'
    $asyncHandle = Start-CountdownIsolatedProcess `
        -FilePath $pwshPath `
        -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 60') `
        -WorkingDirectory $testRoot `
        -StdoutPath $asyncOut `
        -StderrPath $asyncErr `
        -DesktopName 'MinminSuiteIso-NativeHelpersAsync' `
        -TimeoutSeconds 60
    try {
        Assert-NativeHelper ($asyncHandle.ProcessId -gt 0 -and -not $asyncHandle.HasExited) '异步隔离启动立即返回运行中句柄'
        $asyncHandle.Kill($true)
        $killedExited = $asyncHandle.WaitForExit(5000)
        Assert-NativeHelper ($killedExited -and $asyncHandle.HasExited) '异步句柄 Kill($true) 立即结束隔离作业树'
    }
    finally {
        $asyncHandle.Dispose()
    }

    # 超时退出码 124
    $timeoutOut = Join-Path $testRoot 'timeout.out.log'
    $timeoutErr = Join-Path $testRoot 'timeout.err.log'
    $timeoutWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $timeoutExit = Start-CountdownIsolatedProcess `
        -FilePath $pwshPath `
        -ArgumentList @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 30') `
        -WorkingDirectory $testRoot `
        -StdoutPath $timeoutOut `
        -StderrPath $timeoutErr `
        -DesktopName 'MinminSuiteIso-NativeHelpersTimeout' `
        -TimeoutSeconds 1 `
        -Wait
    $timeoutWatch.Stop()
    Assert-NativeHelper ($timeoutExit -eq 124 -and $timeoutWatch.Elapsed.TotalSeconds -lt 15) "隔离进程超时返回退出码 124（实际 $timeoutExit，耗时 $([Math]::Round($timeoutWatch.Elapsed.TotalSeconds, 1))s）"
}
finally {
    if (Test-Path -LiteralPath $testRoot -PathType Container) {
        try { [System.IO.Directory]::Delete($testRoot, $true) } catch { }
    }
}

$report = [pscustomobject]@{
    Valid = ($failures.Count -eq 0)
    Assertions = $assertions
    Failures = @($failures)
}
$report | ConvertTo-Json -Depth 5 -Compress
if ($failures.Count -gt 0) {
    exit 1
}
exit 0
