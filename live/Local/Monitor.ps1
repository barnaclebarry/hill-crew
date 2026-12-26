#Requires -Version 7.2
# Read a whole sample from one version of the atomically replaced file.
function Get-FieldSample([string]$Directory,[ValidateSet('Host','Guest')][string]$Role) {
    $path=Join-Path $Directory "$Role.json"
    if (![IO.File]::Exists($path)) { return }
    $stream=$reader=$null
    try {
        $stream=[IO.File]::Open($path,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -gt 16384) { return }
        $reader=[IO.StreamReader]::new($stream)
        $row=$reader.ReadToEnd() | ConvertFrom-Json -AsHashtable -Depth 6
        if ($row -isnot [Collections.IDictionary] -or $row.atMs -isnot [long] -or $row.pid -isnot [long] -or
            $row.pid -lt 1 -or $row.host -isnot [bool] -or $row.host -ne ($Role -eq 'Host')) { return }
        $age=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$row.atMs
        if ($age -lt -1000 -or $age -gt 5000 -or $row.pid -ne [int][IO.File]::ReadAllText("$Directory/$Role.pid")) { return }
        return $row
    } catch [IO.IOException], [ArgumentException], [FormatException], [System.Management.Automation.PSInvalidCastException] { return }
    finally { if ($reader){$reader.Dispose()};if ($stream){$stream.Dispose()} }
}

function Get-FieldPair([string]$Directory) {
    $a=Get-FieldSample $Directory Host
    $b=Get-FieldSample $Directory Guest
    if (!$a -or !$b -or [math]::Abs($a.atMs-$b.atMs) -gt 1500 -or
        !$a.server -or $b.server -or $a.gameMode -cne 'Host' -or $b.gameMode -cne 'Client' -or
        $a.me -eq $b.me -or $a.pid -eq $b.pid) { return }
    foreach ($view in $a,$b) {
        if (!$view.running -or !$view.spawned -or !$view.inField -or $view.me -le 0 -or
            !$view.both -or !$view.crew -or !$view.motor -or $view.samples -lt 1 -or
            $view.state -cne 'StateGame' -or $view.area -cne 'R1A1_Valley' -or
            $view.trucks -ne 2 -or $view.actors -ne 2 -or !$view.hud) { return }
    }
    return @{Host=$a;Guest=$b}
}

function Test-FieldRigs($Pair) {
    if (!$Pair) { return $false }
    foreach ($view in $Pair.Host,$Pair.Guest) {
        if ($view.people.Count -ne 2) { return $false }
        foreach ($owner in $Pair.Host.me,$Pair.Guest.me) {
            $person=@($view.people | Where-Object owner -eq $owner)
            if ($person.Count -ne 1 -or !$person[0].mesh -or !$person[0].supported -or !$person[0].drawnLayer) { return $false }
        }
    }
    return $true
}

# The client briefly appears at its previous location before the cabin spawn.
# Require adjacent, independent trucks only at startup. Players can then separate.
function Test-FieldSpawn($Pair) {
    if (!(Test-FieldRigs $Pair)) { return $false }
    foreach ($view in $Pair.Host,$Pair.Guest) {
        if ($view.mode -cne 'Driving' -or $view.cars.Count -ne 2 -or
            $view.people.Where({!$_.visible -or !$_.seated}).Count) { return $false }
        $a,$b=$view.cars
        if ($a.owner -eq $b.owner -or $a.id -eq $b.id -or $a.speed -gt 0.5 -or $b.speed -gt 0.5) { return $false }
        $dx=$a.x-$b.x; $dz=$a.z-$b.z
        $d2=$dx*$dx+$dz*$dz
        if ($d2 -lt 4 -or $d2 -gt 144 -or [math]::Abs($a.y-$b.y) -gt 3) { return $false }
        $mine=@($view.cars | Where-Object owner -eq $view.me)
        if ($mine.Count -ne 1 -or $mine[0].id -ne $view.current) { return $false }
    }
    return $true
}

function Confirm-FieldSocket([string]$Directory) {
    $port=[int][IO.File]::ReadAllText("$Directory/port.txt")
    $owner=[int][IO.File]::ReadAllText("$Directory/Host.pid")
    if ($port -le 0 -or $port -gt 65535) { throw 'Invalid local port.' }
    $endpoints=@(Get-NetUDPEndpoint -LocalPort $port -ErrorAction Stop)
    if ($endpoints.Count -ne 1 -or $endpoints[0].OwningProcess -ne $owner -or
        ![Net.IPAddress]::Parse($endpoints[0].LocalAddress).MapToIPv4().Equals([Net.IPAddress]::Loopback)) {
        throw 'Could not confirm the private host socket on 127.0.0.1.'
    }
}

function Compare-FieldRun([string]$Directory,[string]$Driver) {
    $argsMap=@{
        HostPath="$Directory/Host.json"; GuestPath="$Directory/Guest.json"
        HostProcessId=[int][IO.File]::ReadAllText("$Directory/Host.pid")
        GuestProcessId=[int][IO.File]::ReadAllText("$Directory/Guest.pid")
        ExpectedArea='R1A1_Valley'; RequireCrew=$true; RequireMotor=$true
    }
    if ($Driver) {
        $argsMap.Driver=$Driver
        $argsMap.BeforeHostPath="$Directory/Host-before-$Driver.json"
        $argsMap.BeforeGuestPath="$Directory/Guest-before-$Driver.json"
    }
    $report=& "$PSScriptRoot/Proof/Compare.ps1" @argsMap | ConvertFrom-Json
    if ($report.status -cne 'PASS' -or $report.serverDynamicBodies -ne 2) { throw 'Two dynamic vehicles were not confirmed.' }
    return $report
}
