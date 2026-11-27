#requires -Version 7.0

[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string] $ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function Get-BitmapPixels {
    param(
        [Parameter(Mandatory)] [string] $Path,
        [Parameter(Mandatory)] [int] $ExpectedWidth,
        [Parameter(Mandatory)] [int] $ExpectedHeight
    )

    $bitmap = [System.Drawing.Bitmap]::new($Path)
    $bits = $null
    try {
        if ($bitmap.Width -ne $ExpectedWidth -or $bitmap.Height -ne $ExpectedHeight -or
            $bitmap.PixelFormat -ne [System.Drawing.Imaging.PixelFormat]::Format32bppArgb) {
            throw "Unexpected bitmap contract: $Path"
        }

        $rectangle = [System.Drawing.Rectangle]::new(0, 0, $bitmap.Width, $bitmap.Height)
        $bits = $bitmap.LockBits(
            $rectangle,
            [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
            [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $rowBytes = $bitmap.Width * 4
        $raw = [byte[]]::new($rowBytes * $bitmap.Height)
        for ($y = 0; $y -lt $bitmap.Height; $y++) {
            [System.Runtime.InteropServices.Marshal]::Copy(
                [IntPtr]::Add($bits.Scan0, $y * $bits.Stride),
                $raw,
                $y * $rowBytes,
                $rowBytes)
        }
        return ,$raw
    }
    finally {
        if ($null -ne $bits) {
            $bitmap.UnlockBits($bits)
        }
        $bitmap.Dispose()
    }
}

function Copy-PixelBytes {
    param([Parameter(Mandatory)] [byte[]] $Pixels)
    $copy = [byte[]]::new($Pixels.Length)
    [System.Array]::Copy($Pixels, $copy, $Pixels.Length)
    return ,$copy
}

function Test-ShellSlotPurity {
    param([Parameter(Mandatory)] [byte[]] $Pixels)

    # Issue #359: both baked slots, including the x=380..445 right remnant, are warm canvas.
    for ($y = 135; $y -le 147; $y++) {
        for ($x = 68; $x -le 445; $x++) {
            $offset = (($y * 520) + $x) * 4
            if ($Pixels[$offset] -ne 235 -or $Pixels[$offset + 1] -ne 243 -or
                $Pixels[$offset + 2] -ne 253 -or $Pixels[$offset + 3] -ne 255) {
                return $false
            }
        }
    }
    return $true
}

function Test-HeaderSmudgePurity {
    param([Parameter(Mandatory)] [byte[]] $Pixels)

    # Independent endpoints from the issue: #FFF6DF -> #FDECC8 over the repaired band.
    for ($y = 8; $y -le 55; $y++) {
        $amount = ($y - 4) / 51.0
        $expectedBlue = [int] [Math]::Round(223 + ((200 - 223) * $amount))
        $expectedGreen = [int] [Math]::Round(246 + ((236 - 246) * $amount))
        $expectedRed = [int] [Math]::Round(255 + ((253 - 255) * $amount))
        for ($x = 12; $x -le 72; $x++) {
            $offset = (($y * 422) + $x) * 4
            if ([Math]::Abs($Pixels[$offset] - $expectedBlue) -gt 1 -or
                [Math]::Abs($Pixels[$offset + 1] - $expectedGreen) -gt 1 -or
                [Math]::Abs($Pixels[$offset + 2] - $expectedRed) -gt 1 -or
                $Pixels[$offset + 3] -ne 255) {
                return $false
            }
        }
    }
    return $true
}

function Test-DecorationEdgePurity {
    param(
        [Parameter(Mandatory)] [byte[]] $Pixels,
        [Parameter(Mandatory)] [hashtable] $Scene
    )

    foreach ($range in @(
        @([int] $Scene.TopBandStart, [int] $Scene.TopBandEnd),
        @([int] $Scene.BottomBandStart, 1349))) {
        for ($y = $range[0]; $y -le $range[1]; $y++) {
            foreach ($x in @(0, 1, 1163, 1164)) {
                $offset = (($y * 1165) + $x) * 4
                if ($Pixels[$offset] -lt 225 -or $Pixels[$offset + 1] -lt 225 -or
                    $Pixels[$offset + 2] -lt 225 -or $Pixels[$offset + 3] -ne 255) {
                    return $false
                }
            }
            $left = (($y * 1165) * 4)
            $leftNext = $left + 4
            $right = (($y * 1165) + 1163) * 4
            $rightNext = $right + 4
            for ($channel = 0; $channel -lt 4; $channel++) {
                if ($Pixels[$left + $channel] -ne $Pixels[$leftNext + $channel] -or
                    $Pixels[$right + $channel] -ne $Pixels[$rightNext + $channel]) {
                    return $false
                }
            }
        }
    }
    return $true
}

function Test-DecorationEarTips {
    param(
        [Parameter(Mandatory)] [byte[]] $Pixels,
        [Parameter(Mandatory)] [hashtable] $Scene
    )

    foreach ($region in $Scene.EarTipRegions) {
        $inkPixels = 0
        for ($y = [int] $region[1]; $y -le [int] $region[3]; $y++) {
            for ($x = [int] $region[0]; $x -le [int] $region[2]; $x++) {
                $offset = (($y * 1165) + $x) * 4
                $background = (($y * 1165) + 600) * 4
                $distance = 0
                for ($channel = 0; $channel -lt 3; $channel++) {
                    $distance += [Math]::Abs($Pixels[$offset + $channel] - $Pixels[$background + $channel])
                }
                if ($distance -ge 6) {
                    if ($Pixels[$offset + 3] -ne 255) { return $false }
                    $inkPixels++
                }
            }
        }
        # Each independently repaired ear must contribute a small matte cluster, not
        # merely one anti-aliased speck. The original cut-off rows have zero such pixels.
        if ($inkPixels -lt 8) { return $false }
    }
    return $true
}

function Measure-BoundaryDistance {
    param(
        [Parameter(Mandatory)] [byte[]] $Pixels,
        [Parameter(Mandatory)] [int] $Y,
        [Parameter(Mandatory)] [int] $ReferenceY
    )

    $distance = 0.0
    $count = 0
    for ($x = 32; $x -le 1132; $x += 4) {
        $offset = (($Y * 1165) + $x) * 4
        $reference = (($ReferenceY * 1165) + $x) * 4
        for ($channel = 0; $channel -lt 3; $channel++) {
            $distance += [Math]::Abs($Pixels[$offset + $channel] - $Pixels[$reference + $channel])
        }
        $count += 3
    }
    return $distance / $count
}

function Test-DecorationFeather {
    param(
        [Parameter(Mandatory)] [byte[]] $Pixels,
        [Parameter(Mandatory)] [hashtable] $Scene
    )

    # The first/last rows of each 16 DIP transition must be visually indistinguishable
    # from the adjacent canvas; the bottom outer edge must not retain a dark cut line.
    $topStart = [int] $Scene.TopBandStart
    $topEnd = [int] $Scene.TopBandEnd
    $bottomStart = [int] $Scene.BottomBandStart
    return (
        (Measure-BoundaryDistance -Pixels $Pixels -Y $topStart -ReferenceY ($topStart - 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y ($topStart + 1) -ReferenceY ($topStart - 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y $topEnd -ReferenceY ($topEnd + 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y ($topEnd - 1) -ReferenceY ($topEnd + 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y $bottomStart -ReferenceY ($bottomStart - 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y ($bottomStart + 1) -ReferenceY ($bottomStart - 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y 1348 -ReferenceY ($bottomStart - 1)) -le 4 -and
        (Measure-BoundaryDistance -Pixels $Pixels -Y 1349 -ReferenceY ($bottomStart - 1)) -le 4)
}

$shellPath = Join-Path $ProjectRoot 'assets\floating-plush\component-day-outer-shell.png'
$headerPath = Join-Path $ProjectRoot 'assets\floating-plush\component-day-header-blank.png'
$shellPixels = Get-BitmapPixels -Path $shellPath -ExpectedWidth 520 -ExpectedHeight 390
$headerPixels = Get-BitmapPixels -Path $headerPath -ExpectedWidth 422 -ExpectedHeight 63
$shellGate = Test-ShellSlotPurity -Pixels $shellPixels
$headerGate = Test-HeaderSmudgePurity -Pixels $headerPixels
$shellNegative = Copy-PixelBytes -Pixels $shellPixels
$shellNegative[((135 * 520 + 68) * 4)] = $shellNegative[((135 * 520 + 68) * 4)] -bxor 1
$headerNegative = Copy-PixelBytes -Pixels $headerPixels
$headerNegative[((20 * 422 + 20) * 4) + 2] = 0

$definition = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'MainDecorationSceneBands.psd1')
$sceneEarRegions = @{
    countdown = @(
        @(100, 1079, 190, 1104), @(180, 1079, 275, 1104),
        @(835, 1079, 915, 1104), @(960, 1079, 1025, 1104))
    notes = @(
        @(55, 860, 200, 899), @(190, 860, 305, 899),
        @(820, 860, 915, 899), @(975, 860, 1075, 899))
}
$sceneMeasurements = foreach ($sceneName in @('countdown', 'notes')) {
    $scene = $definition.Scenes[$sceneName].Clone()
    $scene.EarTipRegions = $sceneEarRegions[$sceneName]
    $path = Join-Path $ProjectRoot "assets\main-decorations\main-$sceneName-scene-day.png"
    $pixels = Get-BitmapPixels -Path $path -ExpectedWidth 1165 -ExpectedHeight 1350
    $edgeGate = Test-DecorationEdgePurity -Pixels $pixels -Scene $scene
    $earGate = Test-DecorationEarTips -Pixels $pixels -Scene $scene
    $featherGate = Test-DecorationFeather -Pixels $pixels -Scene $scene

    $edgeNegative = Copy-PixelBytes -Pixels $pixels
    $edgeNegative[([int] $scene.TopBandStart * 1165 * 4) + 1] = 0
    $earNegative = Copy-PixelBytes -Pixels $pixels
    $firstRegion = $scene.EarTipRegions[0]
    for ($y = [int] $firstRegion[1]; $y -le [int] $firstRegion[3]; $y++) {
        for ($x = [int] $firstRegion[0]; $x -le [int] $firstRegion[2]; $x++) {
            $earOffset = (($y * 1165 + $x) * 4)
            $earBackground = (($y * 1165 + 600) * 4)
            for ($channel = 0; $channel -lt 3; $channel++) {
                $earNegative[$earOffset + $channel] = $earNegative[$earBackground + $channel]
            }
        }
    }
    $featherNegative = Copy-PixelBytes -Pixels $pixels
    $topStart = [int] $scene.TopBandStart
    for ($x = 32; $x -le 1132; $x += 4) {
        $offset = (($topStart * 1165) + $x) * 4
        $featherNegative[$offset + 1] = 0
    }

    [pscustomobject]@{
        stateId = "$sceneName-day"
        edgePurityGate = $edgeGate
        earTipGate = $earGate
        feather16Gate = $featherGate
        edgePurityGateIsolation = -not (Test-DecorationEdgePurity -Pixels $edgeNegative -Scene $scene)
        earTipGateIsolation = -not (Test-DecorationEarTips -Pixels $earNegative -Scene $scene)
        feather16GateIsolation = -not (Test-DecorationFeather -Pixels $featherNegative -Scene $scene)
    }
}

$failures = [System.Collections.Generic.List[string]]::new()
if (-not $shellGate) { $failures.Add('外壳原白槽坐标带不是题定 #FDF3EB。') }
if (-not $headerGate) { $failures.Add('标题栏原暗斑区不符合暖奶黄柔光带。') }
foreach ($measurement in $sceneMeasurements) {
    if (-not $measurement.edgePurityGate) { $failures.Add("$($measurement.stateId) 左右极边仍有残线。") }
    if (-not $measurement.earTipGate) { $failures.Add("$($measurement.stateId) 原切线上方缺少补齐耳尖像素。") }
    if (-not $measurement.feather16Gate) { $failures.Add("$($measurement.stateId) 分带 16px 羽化边界不达标。") }
    if (-not $measurement.edgePurityGateIsolation) { $failures.Add("$($measurement.stateId) 极边负控制失效。") }
    if (-not $measurement.earTipGateIsolation) { $failures.Add("$($measurement.stateId) 耳尖负控制失效。") }
    if (-not $measurement.feather16GateIsolation) { $failures.Add("$($measurement.stateId) 羽化负控制失效。") }
}
if (-not (Test-ShellSlotPurity -Pixels $shellNegative)) {
    $shellIsolation = $true
}
else {
    $shellIsolation = $false
    $failures.Add('外壳白槽负控制失效。')
}
if (-not (Test-HeaderSmudgePurity -Pixels $headerNegative)) {
    $headerIsolation = $true
}
else {
    $headerIsolation = $false
    $failures.Add('标题暗斑负控制失效。')
}

[pscustomobject]@{
    Valid = $failures.Count -eq 0
    FloatingShellSlotPurityGate = $shellGate
    FloatingHeaderSmudgePurityGate = $headerGate
    FloatingShellSlotPurityGateIsolation = $shellIsolation
    FloatingHeaderSmudgePurityGateIsolation = $headerIsolation
    Measurements = @($sceneMeasurements)
    Failures = @($failures)
} | ConvertTo-Json -Depth 6

if ($failures.Count -ne 0) {
    throw ($failures -join '；')
}
