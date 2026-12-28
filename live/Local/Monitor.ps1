#Requires -Version 7.2
# Read a whole sample from one version of the atomically replaced file.
function Get-FieldSample([string]$Directory,[ValidateSet('Host','Guest','Third','Fourth')][string]$Role,[switch]$ReportReadRace) {
    $path=Join-Path $Directory "$Role.json"
    if (!$ReportReadRace -and ![IO.File]::Exists($path)) { return }
    $stream=$reader=$null
    $reading=$true
    try {
        $stream=[IO.File]::Open($path,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $reading=$false
        # Controls can include native point candidates. Bound even a supervised survey.
        if ($stream.Length -gt 131072 -or ($stream.Length -gt 16384 -and
            (![IO.File]::Exists("$Directory/mode.txt") -or [IO.File]::ReadAllText("$Directory/mode.txt").Trim() -cne 'Controls'))) { return }
        $reading=$true
        $reader=[IO.StreamReader]::new($stream)
        $json=$reader.ReadToEnd()
        $reading=$false
        $row=$json | ConvertFrom-Json -AsHashtable -Depth 8
        if ($row -isnot [Collections.IDictionary] -or $row.atMs -isnot [long] -or $row.pid -isnot [long] -or
            $row.pid -lt 1 -or $row.host -isnot [bool] -or $row.host -ne ($Role -eq 'Host') -or
            $row.run -cne (Split-Path -Leaf $Directory)) { return }
        $age=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$row.atMs
        if ($age -lt -1000 -or $age -gt 5000 -or $row.pid -ne [int][IO.File]::ReadAllText("$Directory/$Role.pid")) { return }
        return $row
    } catch [IO.IOException] {
        # Snapshot open/read only. A missing PID or mode file, malformed
        # JSON, stale timestamp or wrong identity must still stop the trial.
        if ($reading -and $ReportReadRace -and
            ($_.Exception.GetBaseException().HResult -band 65535) -in 2,32,33) { throw }
        return
    } catch [ArgumentException], [FormatException], [System.Management.Automation.PSInvalidCastException] { return }
    finally { if ($reader){$reader.Dispose()};if ($stream){$stream.Dispose()} }
}

function Test-FieldRepairArm([string]$Directory,[string]$Role) {
    $run=Split-Path -Leaf $Directory
    if ($Role -cnotin 'Host','Guest' -or $run -cnotmatch '^[a-f0-9]{32}$' -or
        [IO.File]::Exists("$Directory/stop")) { return $false }
    foreach ($key in 'watch','live','mode.txt','kit','repair','repair-ready','repair-applied') {
        if (![IO.File]::Exists("$Directory/$key")) { return $false }
    }
    $age=([DateTime]::UtcNow-[IO.File]::GetLastWriteTimeUtc("$Directory/watch")).TotalSeconds
    return ($age -ge 0 -and $age -le 6 -and
        [IO.File]::ReadAllText("$Directory/mode.txt") -ceq 'Controls' -and
        [IO.File]::ReadAllText("$Directory/kit") -ceq "$Role|Repair" -and
        [IO.File]::ReadAllText("$Directory/repair") -ceq "$run|$Role")
}

function Get-FieldPair([string]$Directory,[string]$ToolUser='',[switch]$RetryReadRace) {
    # A long trail drive can coincide with a Windows file replacement.
    # Discard both copies and read a whole current pair on every attempt.
    for ($attempt=1;$attempt -le 3;$attempt++) {
        try {
            $a=Get-FieldSample $Directory Host -ReportReadRace:$RetryReadRace
            if (!$a) { return }
            $b=Get-FieldSample $Directory Guest -ReportReadRace:$RetryReadRace
            break
        } catch [IO.IOException] {
            if (!$RetryReadRace -or $attempt -eq 3 -or [IO.File]::Exists("$Directory/stop")) { return }
            Start-Sleep -Milliseconds 10
        }
    }
    if (!$a -or !$b -or [math]::Abs($a.atMs-$b.atMs) -gt 1500 -or
        !$a.server -or $b.server -or $a.gameMode -cne 'Host' -or $b.gameMode -cne 'Client' -or
        $a.me -eq $b.me -or $a.pid -eq $b.pid) { return }
    foreach ($view in $a,$b) {
        $tools=$ToolUser -cin 'Host','Guest' -and $view.server -eq ($ToolUser -ceq 'Host') -and
            $view.mode -ceq 'Walking' -and ($view.state -cin 'StateSelectTool','StatePortableWinchAnchorPositioning' -or
                ($view.state -ceq 'StateCarRepair' -and (Test-FieldRepairArm $Directory $ToolUser)))
        if (!$view.running -or !$view.spawned -or !$view.inField -or $view.me -le 0 -or
            !$view.both -or !$view.crew -or !$view.motor -or $view.samples -lt 1 -or
            (!$tools -and $view.state -cne 'StateGame') -or $view.area -cne 'R1A1_Valley' -or
            $view.trucks -ne 2 -or $view.actors -ne 2 -or !$view.hud) { return }
    }
    return @{Host=$a;Guest=$b}
}

function Test-FieldRendered($Person) {
    if ($Person.seated) {
        return $Person.hiddenInSeat -eq $true -and $Person.visible -eq $false -and
            $Person.mesh -and $Person.supported -and $Person.drawnLayer
    }
    if ($Person.visible -eq $true) { return $true }
    # Local hips are hidden by the frustum in the normal hood and eye views.
    # The engine still has to report an enabled, supported mesh on the right layer.
    return $Person.Contains('outsideFrame') -and $Person.outsideFrame -is [bool] -and $Person.outsideFrame -and
        $Person.mesh -and $Person.supported -and $Person.drawnLayer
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

# Bind this one-shot survey to the current pair and the launcher request that
# followed spawn. An inventory value of null means unresolved, never zero uses.
function Get-DriverSurvey([string]$Directory,$View,[long]$Requested) {
    $role=if ($View.server) { 'Host' } else { 'Guest' }
    $file="$Directory/$role.survey.json"
    if (![IO.File]::Exists($file)) { return }
    if ([IO.FileInfo]::new($file).Length -gt 1048576) { throw 'Stock survey exceeds the local limit.' }
    $sample=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -AsHashtable -Depth 10
    $now=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    if ($sample.run -cne (Split-Path -Leaf $Directory) -or $sample.run -cne $View.run -or
        $sample.pid -isnot [long] -or $sample.pid -ne $View.pid -or $sample.host -isnot [bool] -or
        $sample.host -ne $View.server -or $sample.atMs -isnot [long] -or $sample.atMs -lt $Requested -or
        $sample.atMs -gt $now -or $now-$sample.atMs -gt 8000 -or $sample.tick -isnot [long] -or
        $sample.tick -le $View.tick) { throw "$role survey does not belong to this live run." }
    $driver=$sample.driver
    if (!$driver -or $driver.truck -ne $View.current -or $driver.owner -ne $View.me -or
        $driver.cable.attached -isnot [bool] -or $driver.sockets -isnot [array]) {
        throw "$role stock winch unavailable or wrong truck."
    }
    return $driver
}

# The client briefly appears at its previous location before the cabin spawn.
# Require adjacent, independent trucks only at startup. Players can then separate.
function Test-FieldSpawn($Pair) {
    if (!(Test-FieldRigs $Pair)) { return $false }
    foreach ($view in $Pair.Host,$Pair.Guest) {
        if ($view.mode -cne 'Driving' -or $view.cars.Count -ne 2 -or
            $view.people.Where({!(Test-FieldRendered $_) -or !$_.seated}).Count) { return $false }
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

# MotorBound alone says nothing about Unity's keyboard. Only the scripted
# Controls trial expects both clients to accept gameplay input simultaneously.
function Get-FieldControlIssue($Pair) {
    foreach ($role in 'Host','Guest') {
        $side=$Pair[$role]
        if ($side.inputMap -ceq 'Keyboard unavailable') { return "$role keyboard unavailable" }
        if ($side.inputMap -cne 'Driving' -or $side.paused -isnot [bool] -or $side.paused) {
            return "$role driving input inactive"
        }
        if ($side.offer.kind -cne 'Exit' -or $side.offer.truck -ne $side.current -or
            $side.view.truck -ne $side.current -or $side.view.generation -le 0 -or
            $side.offer.generation -ne $side.view.generation) { return "$role exit prompt unavailable" }
    }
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

function Wait-StockRun([string]$Directory,$Game) {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt 240) {
        if ($Game.HasExited -or [IO.File]::Exists("$Directory/stop")) { throw 'Stock exercise closed before completion.' }
        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
        if ([IO.File]::Exists("$Directory/Host.stock.json")) {
            $result=Get-Content -LiteralPath "$Directory/Host.stock.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 4
            $age=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$result.atMs
            if ($result.run -cne (Split-Path -Leaf $Directory) -or $result.pid -ne $Game.Id -or $age -lt 0 -or $age -gt 5000 -or
                $result.mode -cne 'Single' -or $result.gameplayDisabled -isnot [bool] -or !$result.gameplayDisabled -or
                $result.area -cne 'R1A1_Valley' -or [IO.File]::Exists("$Directory/Guest.pid") -or
                ![IO.File]::Exists("$Directory/Host.stock.ndjson")) { throw 'Invalid solo observation.' }
            if (!$result.issue -and ($result.truck -lt 1 -or $result.owner -lt 1 -or $result.tick -le $result.firstTick)) {
                throw 'No active solo truck.'
            }
            return $result
        }
        Start-Sleep -Milliseconds 250
    }
    throw 'Stock exercise timed out.'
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
