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
        $age=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$row.atMs
        if ($age -lt -1000 -or $age -gt 5000 -or $row.pid -ne [int][IO.File]::ReadAllText("$Directory/$Role.pid")) { return }
        return $row
    } catch [IO.IOException] { return }
    finally { if ($reader){$reader.Dispose()};if ($stream){$stream.Dispose()} }
}

function Get-FieldPair([string]$Directory) {
    $a=Get-FieldSample $Directory Host
    $b=Get-FieldSample $Directory Guest
    if (!$a -or !$b -or [math]::Abs($a.atMs-$b.atMs) -gt 1500 -or
        !$a.server -or $b.server -or $a.me -eq $b.me -or $a.pid -eq $b.pid) { return }
    foreach ($view in $a,$b) {
        if (!$view.both -or !$view.crew -or !$view.motor -or $view.samples -lt 1 -or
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
