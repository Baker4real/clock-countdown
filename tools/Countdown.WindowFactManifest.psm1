#requires -Version 7.0
Set-StrictMode -Version Latest

function Assert-CountdownWindowFactManifest {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [AllowNull()] [object] $Manifest,
        [Parameter(Mandatory)] [ValidateRange(1, 10000)] [int] $ExpectedCount
    )

    if ($null -eq $Manifest) {
        throw 'WindowVerification --list-facts 清单为空。'
    }

    if ($null -eq $Manifest.PSObject.Properties['schemaVersion'] -or [int] $Manifest.schemaVersion -lt 1) {
        throw 'WindowVerification --list-facts 缺少有效的 schemaVersion。'
    }

    if ($null -eq $Manifest.PSObject.Properties['facts'] -or $null -eq $Manifest.facts) {
        throw 'WindowVerification --list-facts 缺少 facts 数组。'
    }

    $facts = @($Manifest.facts)
    if ($facts.Count -eq 0) {
        throw 'WindowVerification --list-facts 产出的 facts 为空，已失败闭锁。'
    }

    $declaredCount = if ($null -ne $Manifest.PSObject.Properties['factCount']) { [int] $Manifest.factCount } else { -1 }
    if ($declaredCount -ne $ExpectedCount -or $facts.Count -ne $ExpectedCount) {
        throw "WindowVerification --list-facts 事实数量与单一锚点不一致：declared=$declaredCount, actual=$($facts.Count), expected=$ExpectedCount。"
    }

    $defaultShardCount = if ($null -ne $Manifest.PSObject.Properties['defaultShardCount']) { [int] $Manifest.defaultShardCount } else { 0 }
    if ($defaultShardCount -lt 1) {
        throw "WindowVerification --list-facts 的 defaultShardCount 无效：$defaultShardCount。"
    }

    if ($null -eq $Manifest.PSObject.Properties['shards'] -or $null -eq $Manifest.shards) {
        throw 'WindowVerification --list-facts 缺少 shards 调度清单。'
    }
    $shards = @($Manifest.shards)
    if ($shards.Count -ne $defaultShardCount) {
        throw "WindowVerification --list-facts 的 shards 数量（$($shards.Count)）与 defaultShardCount（$defaultShardCount）不一致。"
    }

    $factMeanings = [ordered]@{}
    $splitFacts = [ordered]@{}
    $expectedUnitSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $expectedUnitList = [System.Collections.Generic.List[string]]::new()

    foreach ($fact in $facts) {
        $name = if ($null -ne $fact.PSObject.Properties['name']) { [string] $fact.name } else { '' }
        $meaning = if ($null -ne $fact.PSObject.Properties['meaning']) { [string] $fact.meaning } else { '' }
        if ([string]::IsNullOrWhiteSpace($name)) {
            throw 'WindowVerification --list-facts 包含空事实名称。'
        }
        if ([string]::IsNullOrWhiteSpace($meaning)) {
            throw "WindowVerification --list-facts 事实 '$name' 缺少中文含义说明。"
        }
        if ($factMeanings.Contains($name)) {
            throw "WindowVerification --list-facts 存在重复事实名称：$name。"
        }
        $factMeanings[$name] = $meaning

        $units = @()
        if ($null -ne $fact.PSObject.Properties['executionUnits'] -and $null -ne $fact.executionUnits) {
            $units = @($fact.executionUnits)
        }
        if ($units.Count -eq 0) {
            throw "WindowVerification --list-facts 事实 '$name' 缺少 executionUnits。"
        }

        $isSplit = [bool] ($null -ne $fact.PSObject.Properties['isSplit'] -and $fact.isSplit)
        if ($isSplit) {
            if ($units.Count -lt 2) {
                throw "WindowVerification --list-facts 拆分事实 '$name' 至少需要 2 个执行单元，实际=$($units.Count)。"
            }
            $splitUnitNames = [System.Collections.Generic.List[string]]::new()
            foreach ($unit in $units) {
                $unitName = [string] $unit.unitName
                if (-not $unitName.StartsWith("$name#", [System.StringComparison]::Ordinal)) {
                    throw "WindowVerification --list-facts 拆分单元 '$unitName' 必须以 '$name#' 为前缀。"
                }
                if (-not $expectedUnitSet.Add($unitName)) {
                    throw "WindowVerification --list-facts 存在重复执行单元：$unitName。"
                }
                $expectedUnitList.Add($unitName)
                $splitUnitNames.Add($unitName)
            }
            $splitFacts[$name] = @($splitUnitNames)
        }
        else {
            if ($units.Count -ne 1 -or ([string] $units[0].unitName) -cne $name) {
                throw "WindowVerification --list-facts 单条事实 '$name' 的 executionUnits 必须仅包含同名单元。"
            }
            if (-not $expectedUnitSet.Add($name)) {
                throw "WindowVerification --list-facts 存在重复执行单元：$name。"
            }
            $expectedUnitList.Add($name)
        }
    }

    $shardUnitSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    for ($i = 0; $i -lt $shards.Count; $i++) {
        $shard = $shards[$i]
        if ([int] $shard.shardIndex -ne $i) {
            throw "WindowVerification --list-facts 分片索引不连续：expected=$i, actual=$($shard.shardIndex)。"
        }
        $shardUnits = @()
        if ($null -ne $shard.PSObject.Properties['unitNames'] -and $null -ne $shard.unitNames) {
            $shardUnits = @($shard.unitNames)
        }
        foreach ($unitName in $shardUnits) {
            $u = [string] $unitName
            if (-not $shardUnitSet.Add($u)) {
                throw "WindowVerification --list-facts 分片调度存在重复单元：$u。"
            }
        }
    }

    $missingFromShards = @($expectedUnitList | Where-Object { -not $shardUnitSet.Contains($_) })
    $extraInShards = @($shardUnitSet | Where-Object { -not $expectedUnitSet.Contains($_) })
    if ($missingFromShards.Count -gt 0 -or $extraInShards.Count -gt 0) {
        throw "WindowVerification --list-facts 的 facts 与 shards 单元集合不一致：missing=[$($missingFromShards -join ', ')], extra=[$($extraInShards -join ', ')]。"
    }

    [pscustomobject]@{
        FactCount = $facts.Count
        DefaultShardCount = $defaultShardCount
        FactMeanings = $factMeanings
        SplitFacts = $splitFacts
        ExpectedUnitNames = @($expectedUnitList | Sort-Object)
        Manifest = $Manifest
    }
}

function Get-CountdownWindowFactManifest {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string] $RunnerPath,
        [Parameter(Mandatory)] [ValidateRange(1, 10000)] [int] $ExpectedCount,
        [int] $TimeoutMilliseconds = 30000
    )

    if (-not (Test-Path -LiteralPath $RunnerPath -PathType Leaf)) {
        throw "未找到窗口验证 runner：$RunnerPath"
    }

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($RunnerPath)
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = $utf8NoBom
    $startInfo.StandardErrorEncoding = $utf8NoBom
    [void] $startInfo.ArgumentList.Add('--list-facts')

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw "无法启动 $RunnerPath --list-facts。"
        }
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutMilliseconds)) {
            try { $process.Kill($true) } catch { }
            [void] $process.WaitForExit(5000)
            throw "$RunnerPath --list-facts 超过 ${TimeoutMilliseconds}ms 未退出。"
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            throw "$RunnerPath --list-facts 失败（exit=$($process.ExitCode)）：$($stderr.Trim())"
        }
        if ([string]::IsNullOrWhiteSpace($stdout)) {
            throw "$RunnerPath --list-facts 未输出任何 JSON 清单。"
        }
        $manifest = $stdout | ConvertFrom-Json -Depth 10
        return Assert-CountdownWindowFactManifest -Manifest $manifest -ExpectedCount $ExpectedCount
    }
    finally {
        $process.Dispose()
    }
}

function Merge-CountdownWindowShardResults {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [object] $Catalog,
        [Parameter(Mandatory)] [System.Collections.IDictionary] $RawShardFacts
    )

    if ($null -eq $Catalog -or $null -eq $Catalog.Manifest) {
        throw '合并窗口验证分片结果时缺少已校验的事实目录。'
    }

    $allowedUnits = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($unitName in @($Catalog.ExpectedUnitNames)) {
        [void] $allowedUnits.Add([string] $unitName)
    }

    $unexpectedKeys = @($RawShardFacts.Keys | Where-Object { -not $allowedUnits.Contains([string] $_) } | Sort-Object)
    if ($unexpectedKeys.Count -gt 0) {
        throw "窗口验证分片不得产出未注册事实：$($unexpectedKeys -join ', ')"
    }

    $merged = [ordered]@{}
    $missingUnits = [System.Collections.Generic.List[string]]::new()
    foreach ($fact in @($Catalog.Manifest.facts)) {
        $factName = [string] $fact.name
        $units = @($fact.executionUnits)
        $factMissing = [System.Collections.Generic.List[string]]::new()
        $allPassed = $true
        foreach ($unit in $units) {
            $unitName = [string] $unit.unitName
            if (-not $RawShardFacts.Contains($unitName)) {
                $factMissing.Add($unitName)
                $missingUnits.Add($unitName)
                $allPassed = $false
            }
            elseif (-not [bool] $RawShardFacts[$unitName]) {
                $allPassed = $false
            }
        }
        if ($factMissing.Count -eq 0) {
            $merged[$factName] = $allPassed
        }
    }

    if ($missingUnits.Count -gt 0) {
        throw "窗口验证分片缺少声明的事实执行单元：$($missingUnits -join ', ')"
    }

    if ($merged.Count -ne [int] $Catalog.FactCount) {
        throw "合并后的窗口验证事实数（$($merged.Count)）与清单锚点（$($Catalog.FactCount)）不一致。"
    }

    [pscustomobject]@{
        MergedFacts = $merged
        ExpectedUnitNames = @($Catalog.ExpectedUnitNames)
    }
}

Export-ModuleMember -Function `
    Assert-CountdownWindowFactManifest,
    Get-CountdownWindowFactManifest,
    Merge-CountdownWindowShardResults
