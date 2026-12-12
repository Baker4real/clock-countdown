#requires -Version 7.0
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$checker = Join-Path $PSScriptRoot 'Test-CountdownTicketCoverage.ps1'
$sample = @"
=== 01 ===
title: 01 设计验收
blocked-by:
---
## Parent
#100 · 故事 1 至 3 · 稿 01 至 03
=== 02 ===
title: 02 浏览
blocked-by: 01
---
## Parent
#100 · 故事 1、2 · 稿 01 至 02
=== 03 ===
title: 03 修改
blocked-by: 02, #99
---
## Parent
#100 · 故事 3 · 稿 03
=== 04 ===
title: 04 全量复验
blocked-by: 03
---
## Parent
#100 · 故事 1 至 3 · 稿 01 至 03 跨窗对照
"@

$checks = [Collections.Generic.List[string]]::new()
function Assert-Coverage([string] $Name, [string] $Text, [string] $Failure = '') {
    $report = & $checker -Text $Text -Parent 100 -StoryCount 3 -ScreenCount 3 -DeliveryTickets '02-03' -DesignGate 1
    if ($Failure) {
        if ($report.Valid -or ($report.Failures -join '; ') -notmatch $Failure) { throw "$Name expected $Failure" }
    } elseif (!$report.Valid -or $report.Tickets -ne 4 -or $report.InternalEdges -ne 3) {
        throw "$Name failed: $($report.Failures -join '; ')"
    }
    $checks.Add($Name)
}

Assert-Coverage 'valid' ($sample.Replace("`r`n", "`n").Replace("`n", "`r`n"))
Assert-Coverage 'review cannot own a screen' ($sample.Replace('故事 3 · 稿 03', '故事 3 · 稿 02')) 'missing screens: 3'
Assert-Coverage 'design cannot own a story' ($sample.Replace('故事 3 ·', '故事 1 ·')) 'missing stories: 3'
Assert-Coverage 'bypassed gate' ($sample.Replace('02, #99', '#99')) '03.*gate'
Assert-Coverage 'orphan' ($sample.Replace('02, #99', '01, #99')) 'final.*02'
Assert-Coverage 'forward dependency' ($sample.Replace('02, #99', '04')) '03.*dependency'
Assert-Coverage 'wrong parent' ($sample.Replace('#100 · 故事 3', '#101 · 故事 3')) '03.*mapping'
Assert-Coverage 'reversed interval' ($sample.Replace('01 至 02', '02 至 01')) '02.*range'
Assert-Coverage 'out of range' ($sample.Replace('稿 03', '稿 04')) '03.*range'
Assert-Coverage 'malformed reference' ($sample.Replace('稿 03', '稿 03、x')) '03.*mapping'
Assert-Coverage 'duplicate header' ($sample.Replace('02, #99', "02`nblocked-by: 01")) '03.*header'
Assert-Coverage 'parent override' ($sample.Replace('02, #99', "02`nPARENT: #101")) '03.*header'
Assert-Coverage 'duplicate edge' ($sample.Replace('02, #99', '02, 02')) '03.*dependency'

# A design task linked only to final review must still block the design gate.
$skipped = $sample.Replace('blocked-by: 01', 'blocked-by:').Replace('blocked-by: 03', 'blocked-by: 01, 03')
$report = & $checker -Text $skipped -Parent 100 -StoryCount 3 -ScreenCount 3 -DeliveryTickets '03-03' -DesignGate 2
if (($report.Failures -join '; ') -notmatch 'gate misses 01') { throw 'Design task bypassed design review' }
$checks.Add('design coverage')
[pscustomobject]@{ Valid = $true; Checks = $checks.ToArray() } | ConvertTo-Json -Compress
