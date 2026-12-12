#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'File')]
param(
    [Parameter(Mandatory, ParameterSetName = 'File')] [string] $TicketsFile,
    [Parameter(Mandatory, ParameterSetName = 'Text')] [string] $Text,
    [Parameter(Mandatory)] [ValidateRange(1, 2147483647)] [int] $Parent,
    [Parameter(Mandatory)] [ValidateRange(1, 9999)] [int] $StoryCount,
    [Parameter(Mandatory)] [ValidateRange(1, 9999)] [int] $ScreenCount,
    [Parameter(Mandatory)] [ValidatePattern('^\d{1,2}-\d{1,2}$')] [string] $DeliveryTickets,
    [Parameter(Mandatory)] [ValidateRange(1, 99)] [int] $DesignGate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'File') {
    $Text = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $TicketsFile).Path)
}
$parts = [regex]::Split($Text.Replace("`r`n", "`n"), '(?m)^=== (\d{2}) ===$')
$count = [int](($parts.Count - 1) / 2)
$first, $last = [int[]]($DeliveryTickets -split '-')
if ($parts[0].Trim() -or $first -le $DesignGate -or $last -lt $first -or $last -ge $count) {
    throw 'Expected a design gate, a nonempty delivery interval, then final verification.'
}

$failures = [Collections.Generic.List[string]]::new()
$stories = [Collections.Generic.HashSet[int]]::new()
$screens = [Collections.Generic.HashSet[int]]::new()
$ancestors = @{}
$edges = 0

function Add-References($Ticket, $Reference, $Maximum, $Covered, $IsDelivery) {
    foreach ($item in $Reference -split '、') {
        $bounds = [int[]]($item -split ' *至 *')
        if ($bounds[0] -lt 1 -or $bounds[0] -gt $bounds[-1] -or $bounds[-1] -gt $Maximum) {
            $failures.Add("$Ticket invalid range: $item (1..$Maximum)")
        } elseif ($IsDelivery) {
            $Covered.UnionWith([int[]]($bounds[0]..$bounds[-1]))
        }
    }
}

# Read only the Parent mapping. A review mentioning every screen must not mask missing work.
$span = '[0-9]{1,4}(?: *至 *[0-9]{1,4})?'
$refs = "$span(?:、$span)*"
$mapping = "(?m)^## Parent\n\n?#[ ]?$Parent · 故事 ($refs) · 稿 ($refs)(?: +[^0-9、至\s].*)? *$"
for ($n = 1; $n -le $count; $n++) {
    $id = $parts[2 * $n - 1]
    if ([int]$id -ne $n) { throw "Non-contiguous ticket: $id" }
    $header, $body = $parts[2 * $n] -split '(?m)^---$', 2
    $blockers = [regex]::Matches($header, '(?im)^blocked-by: *(.*)$')
    $parents = [regex]::Matches($header, '(?im)^parent: *(.*)$')
    $ancestors[$n] = [Collections.Generic.HashSet[int]]::new()
    if (!$body -or $blockers.Count -ne 1 -or $parents.Count -gt 1 -or
        ($parents.Count -and $parents[0].Groups[1].Value.Trim() -ne "#$Parent")) {
        $failures.Add("$id invalid header")
        continue
    }
    $dependencies = $blockers[0].Groups[1].Value.Trim()
    if ($dependencies) {
        $seen = [Collections.Generic.HashSet[string]]::new()
        foreach ($token in $dependencies -split ' *, *') {
            if (!$seen.Add($token)) {
                $failures.Add("$id repeated dependency: $token")
                continue
            }
            if ($token -match '^#[1-9][0-9]*$' -and $token -ne "#$Parent") { continue }
            if ($token -notmatch '^[0-9]{2}$' -or [int]$token -lt 1 -or [int]$token -ge $n) {
                $failures.Add("$id invalid dependency: $token")
                continue
            }
            $edges++
            [void]$ancestors[$n].Add([int]$token)
            $ancestors[$n].UnionWith($ancestors[[int]$token])
        }
    }
    if ($n -gt $DesignGate -and !$ancestors[$n].Contains($DesignGate)) {
        $failures.Add("$id bypasses design gate $DesignGate")
    }
    $matchesFound = [regex]::Matches($body, $mapping)
    if ($matchesFound.Count -ne 1) {
        $failures.Add("$id invalid Parent story/screen mapping")
        continue
    }
    $owner = $n -ge $first -and $n -le $last
    Add-References $id $matchesFound[0].Groups[1].Value $StoryCount $stories $owner
    Add-References $id $matchesFound[0].Groups[2].Value $ScreenCount $screens $owner
}
foreach ($n in 1..($count - 1)) {
    if ($n -lt $DesignGate -and !$ancestors[$DesignGate].Contains($n)) {
        $failures.Add('design gate misses {0:00}' -f $n)
    }
    if (!$ancestors[$count].Contains($n)) { $failures.Add('final ticket misses {0:00}' -f $n) }
}
$missingStories = @(1..$StoryCount | Where-Object { !$stories.Contains($_) })
$missingScreens = @(1..$ScreenCount | Where-Object { !$screens.Contains($_) })
if ($missingStories.Count) { $failures.Add("missing stories: $($missingStories -join ', ')") }
if ($missingScreens.Count) { $failures.Add("missing screens: $($missingScreens -join ', ')") }
$result = [pscustomobject]@{
    Valid = $failures.Count -eq 0
    Tickets = $count
    InternalEdges = $edges
    CoveredStories = $stories.Count
    CoveredScreens = $screens.Count
    Failures = $failures.ToArray()
}
if ($PSCmdlet.ParameterSetName -eq 'Text') { return $result }
$result | ConvertTo-Json -Compress
if (!$result.Valid) { exit 1 }
