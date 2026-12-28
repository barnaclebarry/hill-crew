#Requires -Version 7.2
<#
Compare the two FieldProof snapshots at rest, preferably on a flat part of the map.
Save a first pair, move one truck at least two horizontal metres, stop, and supply
both before files plus -Driver for a movement check. This compares displacement
across the two receivers. It cannot establish which key was held or cable force.
Use -Recorded for frozen files. That mode never reports a fresh live pass.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostPath,
    [Parameter(Mandatory)][string]$GuestPath,
    [string]$BeforeHostPath,
    [string]$BeforeGuestPath,
    [ValidateSet('Host','Guest')][string]$Driver,
    [string]$ExpectedArea,
    [int]$HostProcessId,
    [int]$GuestProcessId,
    [switch]$RequireCrew,
    [switch]$RequireMotor,
    [switch]$Recorded
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$movement = $BeforeHostPath -or $BeforeGuestPath -or $Driver
if ($movement -and !($BeforeHostPath -and $BeforeGuestPath -and $Driver)) {
    throw 'Movement comparison needs both before snapshots and the driver.'
}

function Read-FieldView([string]$Path, [bool]$Server, [int]$ExpectedProcess) {
    $stream=$reader=$null
    try {
        # Match Get-FieldSample. Use the same handle for length and contents
        # because the two games replace their snapshots while we compare.
        $file = Get-Item -LiteralPath $Path
        $stream=[IO.File]::Open($file.FullName,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -gt 131072) { throw 'Too long.' }
        if ($stream.Length -gt 16384) {
            $mode=Get-Item -LiteralPath (Join-Path $file.DirectoryName 'mode.txt') -ErrorAction Stop
            if ($mode.Length -gt 64 -or [IO.File]::ReadAllText($mode.FullName).Trim() -cne 'Controls') {
                throw 'Unexpected survey.'
            }
        }
        $reader=[IO.StreamReader]::new($stream)
        $s=$reader.ReadToEnd() | ConvertFrom-Json -AsHashtable -Depth 8
    } catch { throw 'Cannot read a complete field snapshot.' }
    finally {
        if ($reader) { $reader.Dispose() }
        if ($stream) { $stream.Dispose() }
    }
    if ($s -isnot [Collections.IDictionary]) { throw 'Expected a field snapshot.' }
    foreach ($key in 'host','server','running','spawned','inField','both','crew','motor') {
        if ($s[$key] -isnot [bool]) { throw "Invalid field flag $key." }
    }
    foreach ($key in 'pid','atMs','tick','me','samples') {
        $minimum = if ($key -ceq 'samples') { 0 } else { 1 }
        if ($s[$key] -isnot [long] -or $s[$key] -lt $minimum) { throw "Invalid counter $key." }
    }
    $gameMode = if ($Server) { 'Host' } else { 'Client' }
    if ($s.host -ne $Server -or $s.server -ne $Server -or $s.gameMode -cne $gameMode) { throw 'Unexpected Fusion role.' }
    if ($ExpectedProcess -and $s.pid -ne $ExpectedProcess) { throw 'Unexpected game process.' }
    if (!$s.running -or !$s.spawned -or !$s.inField -or !$s.both -or $s.state -cne 'StateGame') {
        throw 'Both trucks must be in gameplay.'
    }
    foreach ($key in 'scene','area') {
        if ($s[$key] -isnot [string] -or $s[$key] -cnotmatch '^[\p{L}\p{Nd}_. ()-]{1,96}$' -or !$s[$key].Trim()) {
            throw 'Expected game scene and area identifiers.'
        }
    }
    if ($ExpectedArea -and $s.area -cne $ExpectedArea) { throw 'Unexpected area.' }
    if ($s.cars -isnot [array] -or $s.cars.Count -ne 2) { throw 'Expected two trucks.' }
    foreach ($car in $s.cars) {
        if ($car.owner -isnot [long] -or $car.owner -le 0 -or $car.id -isnot [long] -or
            $car.id -le 0 -or $car.id -gt [uint32]::MaxValue -or $car.local -isnot [bool] -or
            $car.local -ne ($car.owner -eq $s.me) -or $car.kinematic -isnot [bool]) {
            throw 'Invalid truck identity or input authority.'
        }
        foreach ($key in 'x','y','z','speed','throttle','steering') {
            $number = $car[$key]
            if (($number -isnot [long] -and $number -isnot [double]) -or ![double]::IsFinite($number) -or
                [math]::Abs([double]$number) -gt [float]::MaxValue -or ($key -eq 'speed' -and $number -lt 0)) {
                throw 'Invalid truck pose.'
            }
        }
    }
    if ($s.cars[0].id -eq $s.cars[1].id -or $s.cars[0].local -eq $s.cars[1].local) {
        throw 'Need one local and one remote truck with unique IDs.'
    }
    if (($RequireCrew -or $RequireMotor) -and (!$s.crew -or $s.mode -cnotin 'Driving','Riding','Walking')) {
        throw 'Hill Crew handshake missing.'
    }
    if ($RequireMotor -and (!$s.motor -or $s.samples -le 0)) { throw 'Local input binding missing.' }
    return $s
}

function Get-FieldDistance([double]$X, [double]$Z, [double]$Y = 0) {
    [math]::Sqrt($X * $X + $Y * $Y + $Z * $Z)
}

function Read-FieldPair([string]$ServerFile, [string]$ClientFile) {
    $a = Read-FieldView $ServerFile $true $HostProcessId
    $b = Read-FieldView $ClientFile $false $GuestProcessId
    if ($a.pid -eq $b.pid -or $a.me -eq $b.me) { throw 'Duplicate process or Fusion player.' }
    if ($a.area -cne $b.area -or $a.scene -cne $b.scene) { throw 'Mismatched scene or area.' }
    if ([math]::Abs($a.atMs - $b.atMs) -gt 1500) { throw 'Snapshots are too far apart.' }
    $gap = 0.0
    foreach ($view in $a,$b) {
        $other = if ($view.server) { $b } else { $a }
        $mine = $view.cars.Where({$_.local})[0]
        $seen = $other.cars.Where({!$_.local})[0]
        if ($mine.owner -ne $seen.owner -or $mine.id -ne $seen.id) { throw 'Trucks or owners disagree.' }
        $distance = Get-FieldDistance ($mine.x - $seen.x) ($mine.z - $seen.z) ($mine.y - $seen.y)
        if ($distance -gt 1.5) { throw 'Truck positions disagree. Stop and let both views settle.' }
        $gap = [math]::Max($gap, $distance)
    }
    return @{ Host=$a; Guest=$b; Gap=$gap }
}

$after = Read-FieldPair $HostPath $GuestPath
if (!$Recorded) {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    foreach ($view in $after.Host,$after.Guest) {
        if ($view.atMs -gt $now + 1000 -or $now - $view.atMs -gt 5000) { throw 'Stale field sample.' }
    }
}

$metres = @{}
if ($movement) {
    $before = Read-FieldPair $BeforeHostPath $BeforeGuestPath
    $owner = $after[$Driver].me
    $deltas = @{}
    foreach ($side in 'Host','Guest') {
        $prev = $before[$side]
        $next = $after[$side]
        if ($prev.pid -ne $next.pid -or $prev.me -ne $next.me -or $prev.area -cne $next.area -or
            $prev.scene -cne $next.scene -or $prev.tick -ge $next.tick -or $prev.atMs -ge $next.atMs) {
            throw 'Motion needs advancing samples from the same pair.'
        }
        if ($RequireMotor -and $side -eq $Driver -and $prev.samples -ge $next.samples) {
            throw 'No new input samples on the chosen driver.'
        }
        foreach ($car in $prev.cars) {
            if ($next.cars.Where({$_.owner -eq $car.owner})[0].id -ne $car.id) { throw 'Truck changed during the trial.' }
        }
        $start = $prev.cars.Where({$_.owner -eq $owner})[0]
        $end = $next.cars.Where({$_.owner -eq $owner})[0]
        $dx = $end.x - $start.x
        $dz = $end.z - $start.z
        $distance = Get-FieldDistance $dx $dz
        if ($distance -lt 2) { throw 'Move the selected truck at least two horizontal metres in both views.' }
        $metres[$side] = [math]::Round($distance, 2)
        $deltas[$side] = @{ x=$dx; z=$dz }
    }
    $delta = Get-FieldDistance ($deltas.Host.x - $deltas.Guest.x) ($deltas.Host.z - $deltas.Guest.z)
    if ($delta -gt 1.5) { throw 'Displacement disagrees between views.' }
}

$a = $after.Host
$b = $after.Guest
[ordered]@{
    status = if ($Recorded) { 'RECORDED' } else { 'PASS' }
    area = $a.area
    scene = $a.scene
    maxGapM = [math]::Round($after.Gap,3)
    # A client proxy may intentionally be kinematic. Count real dynamic bodies on the server separately.
    serverDynamicBodies = $a.cars.Where({!$_.kinematic}).Count
    crew = $a.crew -and $b.crew
    motor = $a.motor -and $b.motor -and $a.samples -gt 0 -and $b.samples -gt 0
    motion = if ($movement) { $Driver } else { 'UNRUN' }
    metres = $metres
} | ConvertTo-Json -Compress
