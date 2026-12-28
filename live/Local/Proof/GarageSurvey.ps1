#Requires -Version 7.2
# Read-GarageSurvey inspects one named, stopped -Controls -Garage survey,
# bed or owned:<id> run. Measure-GarageSurvey also checks snapshots before
# the optional bed exercise. No selection, input or field-test credit.
# . ./live/Local/Proof/GarageSurvey.ps1
# Read-GarageSurvey -Directory $run

# Shared with the fleet preflight. A complete transform scan can still
# yield the standard two-seat layout without any landmark evidence.
function Test-CabinPoint3($Point) {
    foreach ($k in 'X','Y','Z') {
        $n=$Point.$k
        if ($n -isnot [ValueType] -or $n -is [bool] -or ![double]::IsFinite($n)) { return $false }
    }
    return $true
}

function Assert-CabinLandmark($Slot,$Evidence,$Basis) {
    $target=if ($Basis -ceq 'seats') {$Slot.LocalPosition} else {$Slot.LocalDoor}
    foreach ($e in $Evidence) {
        $p=if ($e.local) {$e.local} else {$e.point}
        if (!(Test-CabinPoint3 $p) -or [math]::Abs($p.X-$target.X) -gt .001 -or
            [math]::Abs($p.Z-$target.Z) -gt .001) {continue}
        if ($Basis -ceq 'seats') {
            if ($e.kind -ceq 'Seat' -and [math]::Abs($p.Y-$target.Y) -le .001) {return}
        } elseif ($Basis -ceq 'doors+glass' -and $e.kind -ceq 'Door') {
            foreach ($glass in $Evidence) {
                $q=if ($glass.local) {$glass.local} else {$glass.point}
                if ($glass.kind -ceq 'Window' -and (Test-CabinPoint3 $q) -and $q.Y -gt $p.Y+.12 -and
                    [math]::Abs($p.Z-$q.Z) -lt .28 -and [math]::Abs($p.X-$q.X) -lt .25) {return}
            }
        }
    }
    throw 'Seat without a physical landmark.'
}

function Assert-CabinSlots($Cabin,$Reference,$Id,$Generation) {
    $n=$Cabin['count']
    if ($n -notin 2,4 -or $n -ne $Reference['count'] -or $Cabin.slots.Length -ne $n -or
        $Cabin.id -ne $Id -or $Cabin.generation -ne $Generation -or $Cabin.measured -isnot [bool] -or
        $Cabin.basis -cne $Reference.basis -or $Cabin.basis -cnotin 'front','seats','doors+glass' -or
        ($n -eq 4 -and (!$Cabin.measured -or $Cabin.basis -ceq 'front'))) { throw 'Unverified cabin capacity.' }
    foreach ($i in 0..($n-1)) {
        $found=$Cabin.slots.Where({$_.Seat -eq $i})
        $ref=$Reference.slots.Where({$_.Seat -eq $i})
        $slot=$found[0]
        if ($found.Count -ne 1 -or $ref.Count -ne 1 -or $slot.Truck.NetworkId -ne $Id -or
            $slot.Truck.Generation -ne $Generation) { throw 'Missing seat or stale slot.' }
        if ($n -eq 4) { Assert-CabinLandmark $slot $Cabin.landmarks $Cabin.basis }
        foreach ($point in 'LocalDoor','LocalPosition','LocalView') {
            $p=$slot[$point]
            if (!(Test-CabinPoint3 $p) -or $p.X*(2*($i%2)-1) -le 0) { throw 'Invalid seat geometry.' }
            foreach ($axis in 'X','Y','Z') {
                if ([math]::Abs($p[$axis]-$ref[0][$point][$axis]) -gt .04) {throw 'Cabin geometry differs.'}
            }
            if ($i -ge 2) {
                $ahead=$Cabin.slots.Where({$_.Seat -eq $i-2})[0]
                $gap=$ahead[$point].Z-$p.Z
                # Same row spacing range as CabinLayout.Resolve, allowing float roundoff.
                if ($gap -lt .68-1e-5 -or $gap -gt 1.55+1e-5) { throw 'Unverified rear row spacing.' }
            }
        }
    }
}

function Measure-GarageSurvey($Garage,$Rows,[string]$Run) {
    $ErrorActionPreference='Stop'
    if (!('HillCrew.Local.FleetRequest' -as [type])) {
        Add-Type -LiteralPath "$PSScriptRoot/../Map/FleetChoice.cs"
    }
    function Integer($v) { ($v -is [int] -or $v -is [long]) -and $v -ge 0 -and $v -le [uint32]::MaxValue }
    function Number($v) { $v -is [ValueType] -and $v -isnot [bool] -and [double]::IsFinite($v) }
    function Flag($v,$expect) { $v -is [bool] -and $v -eq $expect }
    function Point($v) { (Number $v.X) -and (Number $v.Y) -and (Number $v.Z) }
    $g=$Garage
    $t=$g.truck
    $request=[HillCrew.Local.FleetRequest]::Parse($g.marker)
    if ($Run -cnotmatch '^[0-9a-f]{32}$' -or $Rows.Count -notin 2,3,4 -or
        $g.choices -isnot [array] -or $g.choices.Length -lt 1 -or $g.choices.Length -gt 128 -or !(Flag $g.depart $true) -or
        !(Flag $t.matched $true)) { throw 'Invalid garage evidence.' }
    foreach ($n in $g.initial,$g.current,$t.id,$t.generation,$t.frame,$t.vehicle) {
        if (!(Integer $n) -or !$n) { throw 'Missing garage or spawned truck identity.' }
    }
    $options=[HillCrew.Local.FleetOption[]]@(foreach ($c in $g.choices) {
        if (!(Integer $c.Item) -or !(Integer $c['Count'])) { throw 'Malformed catalog row.' }
        foreach ($key in 'Bed','Listed','Owned','InUse','Spare','ForSale','Entitled','Eligible') {
            if ($c[$key] -isnot [bool]) { throw 'Missing stock inventory flag.' }
        }
        $entry=[HillCrew.Local.FleetOption]::new($c.Item,$c.Bed,$c['Count'],$c.Listed,$c.Owned,
            $c.InUse,$c.Spare,$c.ForSale,$c.Entitled)
        if ($entry.Eligible -ne $c.Eligible) { throw 'Inconsistent owned vehicle eligibility.' }
        $entry
    })
    $survey=[HillCrew.Local.FleetRequest]::Parse('survey')
    $wanted=$request.Pick($g.initial,$options)
    $swap=($wanted -ne 0 -and $wanted -ne $g.initial)
    $phase=if ($request.Survey) {'observed'} elseif (!$wanted) {'no eligible alternative'} else {'assigned'}
    if (!$survey.Pick($g.initial,$options) -or !(Integer $g.desired) -or $wanted -ne $g.desired -or
        $g.phase -cne $phase -or $g.current -ne $t.vehicle -or
        $g.current -ne $(if ($swap) {$wanted} else {$g.initial})) {throw 'Garage request and actual vehicle disagree.'}
    foreach ($key in 'opening','focused','submitted','closing') {
        if (!(Flag $g[$key] $swap)) { throw 'Incomplete or unexpected stock garage submission.' }
    }
    if (($swap -and (!(Flag $g.button.spare $true) -or !(Flag $g.button.sale $false) -or
        !(Flag $g.button.used $false))) -or (!$swap -and $null -ne $g.button)) {throw 'Unexpected garage control.'}
    $vehicle=$options.Where({$_.Item -eq $g.current})[0]
    $bed=$t.bed
    if (!(Flag $bed.hasBed $vehicle.Bed) -or $bed.error -or !(Integer $bed.candidates) -or
        $bed.points -isnot [array] -or $bed.points.Length -gt 15 -or (!$vehicle.Bed -and $bed.points.Length)) {
        throw 'Unverified vehicle bed flag or floor survey.'
    }
    $pads=0
    foreach ($p in $bed.points) {
        if ($p.support -isnot [bool] -or $p.bed -isnot [bool] -or !(Point $p.point) -or !(Point $p.normal) -or
            ($p.bed -and (!$p.support -or $p.normal.y -lt .94 -or $p.normal.y -gt 1.001))) {
            throw 'Invalid truck floor evidence.'
        }
        if ($p.bed) {$pads++}
    }
    if ($pads -ne $bed.candidates) { throw 'Unsubstantiated bed contact count.' }

    $basis=$t.cabin.refreshed.basis
    $count=$t.cabin.refreshed['count']
    $complete=$true
    foreach ($layout in $t.cabin.cached,$t.cabin.refreshed) {
        if ($layout.complete -isnot [bool] -or $layout.basis -cne $basis -or
            $basis -cnotin 'front','seats','doors+glass' -or !(Integer $layout['count']) -or
            $layout['count'] -ne $count -or $count -notin 2,4) {throw 'Cabin scan changed or unavailable.'}
        $complete=$complete -and $layout.complete
    }
    $seen=@{}
    $players=@{}
    $front=$null
    $roles=@('Host','Guest','Third','Fourth')[0..($Rows.Count-1)]
    foreach ($role in $roles) {
        $s=$Rows[$role]
        $hostView=$role -ceq 'Host'
        if ($s.run -cne $Run -or !(Integer $s.pid) -or !$s.pid -or $seen.ContainsKey($s.pid) -or
            !(Integer $s.me) -or !$s.me -or $players.ContainsKey($s.me) -or
            $s.expected -ne $Rows.Count -or $s.mode -cne 'Driving' -or $s.state -cne 'StateGame' -or
            !(Flag $s.host $hostView) -or !(Flag $s.crew $true) -or !(Flag $s.both $true) -or
            !(Flag $s.running $true) -or !(Flag $s.inField $true) -or !(Flag $s.spawned $true) -or
            $s.capacity.seat -ne 0 -or $s.capacity.mode -cne 'Driving' -or
            $s.capacity.current -ne $s.current -or $s.me -ne $s.capacity.me -or
            ($s.current -eq $t.id) -ne $hostView) {throw "Missing parked roster on $role."}
        $seen[$s.pid]=$true
        $players[$s.me]=$true
        $stock=$s.cars.Where({$_.id -eq $t.id})
        $cab=$s.capacity.cars.Where({$_.id -eq $t.id})
        $v=$cab[0]
        if ($stock.Count -ne 1 -or $cab.Count -ne 1 -or $stock[0].owner -ne $Rows.Host.me -or
            !(Flag $stock[0].local $hostView) -or !(Flag $stock[0].kinematic $false) -or
            !(Number $stock[0].speed) -or $stock[0].speed -lt 0 -or $stock[0].speed -gt .12 -or
            $stock[0].cable.generation -ne $t.generation -or $v.generation -ne $t.generation -or
            $v.driver -ne $Rows.Host.me -or $v['count'] -ne $count -or $v.basis -cne $basis -or
            $v.measured -isnot [bool] -or $v.slots.Length -ne $count) {throw "Stale garage truck or cabin on $role."}
        $complete=$complete -and $v.measured
        if ($hostView) {$front=$v}
        Assert-CabinSlots $v $front $t.id $t.generation
        if ($hostView -and $count -eq 4) {
            foreach ($slot in $v.slots) {
                Assert-CabinLandmark $slot $t.cabin.cached.points $basis
                Assert-CabinLandmark $slot $t.cabin.refreshed.points $basis
            }
        }
    }
    if ($count -eq 4 -and (!$complete -or $basis -ceq 'front')) { throw 'Unmeasured rear row.' }
    $owned=$options.Where({$_.Count -gt 0 -and $_.Listed -and $_.Owned})
    $beds=$options.Where({$_.Bed})
    [ordered]@{
        status='OBSERVED'; peers=$Rows.Count; catalog=$options.Length; owned=$owned.Count
        eligibleSpares=$options.Where({$_.Eligible}).Count; bedModels=$beds.Count
        ownedBeds=$owned.Where({$_.Bed}).Count; eligibleBedSpares=$beds.Where({$_.Eligible}).Count
        bedOfferedForSale=$beds.Where({$_.ForSale}).Count; requested=$g.marker; selection=$g.phase
        swapped=$swap; equippedBed=$vehicle.Bed; supportedBedContacts=$pads
        scanComplete=$complete; basis=$basis; slots=$count
        rearRow=if (!$complete) {'INCOMPLETE'} elseif ($count -eq 4) {'MEASURED'} else {'NO VERIFIED ROW'}
        bedRide='UNRUN'; cabinRide='UNRUN'
    }
}

# Quitting a client can clear the live link before the host stops publishing.
# Freeze a bounded, validated view while all requested drivers are parked.
# Re-evaluate these fields after closing. Do not infer any seat from the
# catalog or from a late, partially disconnected *Role*.json.
function New-GarageRoster($Garage,$Rows,[string]$Run) {
    $null=Measure-GarageSurvey $Garage $Rows $Run
    $copy=[ordered]@{}
    foreach ($role in @('Host','Guest','Third','Fourth')[0..($Rows.Count-1)]) {
        $row=$Rows[$role]
        $cars=@(foreach ($car in $row.cars) {
            if ($car.id -eq $Garage.truck.id) {
                [ordered]@{id=$car.id;owner=$car.owner;local=$car.local;kinematic=$car.kinematic
                    speed=$car.speed;cable=@{generation=$car.cable.generation}}
            }
        })
        $capacity=$row.capacity
        $copy[$role]=[ordered]@{
            run=$row.run;pid=$row.pid;me=$row.me;expected=$row.expected;mode=$row.mode;state=$row.state
            host=$row.host;crew=$row.crew;both=$row.both;running=$row.running;inField=$row.inField
            spawned=$row.spawned;current=$row.current;cars=$cars
            capacity=[ordered]@{current=$capacity.current;me=$capacity.me;seat=$capacity.seat
                mode=$capacity.mode;cars=@($capacity.cars.Where({$_.id -eq $Garage.truck.id}))}
        }
    }
    $null=Measure-GarageSurvey $Garage $copy $Run
    return $copy
}

function Wait-GarageRoster([string]$Directory,$Garage,$Children) {
    $run=Split-Path -Leaf $Directory
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $why='No complete parked sample.'
    while ($timer.Elapsed.TotalSeconds -lt 9) {
        if ([IO.File]::Exists("$Directory/stop") -or ![IO.File]::Exists("$Directory/watch")) {
            throw 'Garage roster stopped.'
        }
        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
        $rows=@{}
        foreach ($role in $Children.Keys) {
            if ($Children[$role].HasExited) {throw 'A driver left before the garage observation.'}
            $s=Get-FieldSample $Directory $role
            if ($s -and $s.pid -eq $Children[$role].Id) { $rows[$role]=$s }
        }
        if ($rows.Count -eq $Children.Count) {
            try {return New-GarageRoster $Garage $rows $run}
            catch {$why=$_.Exception.Message}
        }
        Start-Sleep -Milliseconds 160
    }
    throw "Garage roster could not be verified. $why"
}

function Read-GarageSurvey([Parameter(Mandatory)][string]$Directory) {
    $ErrorActionPreference='Stop'
    $id=Split-Path -Leaf $Directory
    if ($id -cnotmatch '^[0-9a-f]{32}$' -or !(Test-Path -LiteralPath "$Directory/stop" -PathType Leaf)) {
        throw 'A named stopped garage survey is required.'
    }
    $after=Get-Content -LiteralPath "$Directory/after.json" -Raw | ConvertFrom-Json -AsHashtable
    if ($after.armed -isnot [bool] -or $after.armed -or $after.screenSettingsVerified -isnot [bool] -or
        !$after.screenSettingsVerified) {
        throw 'The survey is still armed or cleanup is incomplete.'
    }
    foreach ($key in 'originalProfileFilesChanged','metadataChanged','newProfileFiles','modChanges','configChanges','cloudCacheChanges') {
        if ($after[$key] -ne 0) {throw 'Unexpected changes after garage survey.'}
    }
    $v=Get-Content -LiteralPath "$Directory/verdict.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 60
    $g=Get-Content -LiteralPath "$Directory/Host.garage.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 60
    if ($v.status -cne 'OBSERVED' -or $v.savesAndMods -cne 'unchanged' -or $v.loopback -isnot [bool] -or !$v.loopback -or
        (Get-Content -LiteralPath "$Directory/mode.txt" -Raw).Trim() -cne 'Controls' -or
        (Get-Content -LiteralPath "$Directory/garage" -Raw).Trim() -cne $g.marker -or
        (Get-Content -LiteralPath "$Directory/revision.txt" -Raw).Trim() -cne $v.revision -or
        ($g|ConvertTo-Json -Depth 60 -Compress) -cne ($v.garage|ConvertTo-Json -Depth 60 -Compress)) {
        throw 'Mismatched garage survey and verdict.'
    }
    $n=if ($v.fleet) {$v.fleet['count']} else {2}
    if ($n -notin 2,3,4) { throw 'Invalid crew size.' }
    $rows=$v.garageRoster
    if ($rows -isnot [Collections.IDictionary] -or $rows.Count -ne $n -or $after.disposableChanges -ne 0) {
        throw 'Missing pre-close roster or changed disposable slot.'
    }
    foreach ($role in @('Host','Guest','Third','Fourth')[0..($n-1)]) {
        if ($v.exitCodes[$role] -ne 0 -or $rows[$role].pid -ne [int][IO.File]::ReadAllText("$Directory/$role.pid")) {
            throw 'Mismatched survey process.'
        }
    }
    Measure-GarageSurvey $g $rows $id
}
