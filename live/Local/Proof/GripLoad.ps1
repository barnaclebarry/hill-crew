#Requires -Version 7.2
# A grounded door brace shares weight with the ground. This never earns
# the full-weight or suspended rider checks from the roof/bank trials.
function Test-GripLoadMarker($Dir) {
    return ([IO.File]::Exists("$Dir/grip") -and [IO.File]::Exists("$Dir/live") -and
        [IO.File]::Exists("$Dir/watch") -and ![IO.File]::Exists("$Dir/stop") -and
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -ceq 'Controls' -and
        [IO.File]::ReadAllText("$Dir/load") -ceq 'observe' -and
        [IO.File]::ReadAllText("$Dir/grip-move") -ceq 'Host')
}

function Set-GripStance($Dir,$Plan,$Pair,$Walker,$Driver) {
    if ($Walker -cne 'Guest' -or $Driver -cne 'Host' -or !(Test-GripLoadMarker $Dir)) {
        throw 'Grip pressure requires the dedicated Host drive.'
    }
    # At .384 and .471 m the measured rig center was behind the boots.
    # Step back under ordinary controls while retaining the same offer.
    $prior=0
    for ($n=0;$n -le 8;$n++) {
        $v=$Pair.Guest
        $g=$v.grip
        if (!$g.resolved -or !(Test-GripDoor $g.offer $Plan.truck $Plan.generation) -or
            $g.down -or $g.grip -or $g.releases -ne 1 -or !(Test-ControlWalker $Pair Guest) -or
            !(Test-FieldParked $Pair) -or !(Test-CabinOffer $Pair $Plan)) {throw 'Lost stationary door.'}
        $d=Get-FieldDistanceM $g.feet $g.point
        $angle=[math]::Atan2($g.point.x-$g.feet.x,$g.point.z-$g.feet.z)*180/[math]::PI
        if ($d -lt .25 -or $d -gt .641 -or $d-$prior -lt .015 -or
            (Get-ViewDelta $v.view.worldYaw $angle) -gt 12) { throw 'No safe measured stance adjustment.' }
        if ($d -ge .535) {
            foreach ($side in $Driver,$Walker) {
                $r=$Pair[$side].riderLoad
                if (!$r -or $r.errors -or $r.owner -ne ($side -ceq $Driver) -or
                    $r.truck -ne $Plan.truck -or $r.generation -ne $Plan.generation -or
                    $r.riders.Count -ne 1 -or $r.riders[0].result -or $r.riders[0].attached) {
                    throw 'No unloaded driver and walker baseline.'
                }
            }
            return $Pair
        }
        if ($n -eq 8) {break}
        $prior=$d
        Send-FieldAction $Dir Guest grip-space
        $Pair=Wait-CabinReading $Dir $Plan $Pair -Offer
    }
    throw 'Bounded grip stance missed.'
}

function Test-GripPressure($Owner,$Peer,$Before) {
    $d=$Owner.riderLoad; $p=$Peer.riderLoad
    if (!$d -or !$p -or !$d.owner -or $p.owner -or $d.kinematic -or $p.added -or $p.removed -or
        $p.errors -or $d.errors -or $d.added -le $Before.Host.riderLoad.added -or
        $d.riders.Count -ne 1 -or $p.riders.Count -ne 1 -or $p.riders[0].result -or
        !$Peer.grip.down -or !$Peer.motion.grounded -or [math]::Abs($Owner.atMs-$Peer.atMs) -gt 165) {return $false}
    foreach ($row in $Owner,$Peer) {
        $r=$row.riderLoad; $g=$row.grip; $a=$r.riders[0]
        if ($r.truck -ne $Before.Host.current -or $r.generation -ne $Before.Host.view.generation -or
            $a.player -ne $Before.Guest.me -or !$a.attached -or $a.feet -or !$a.grip -or $a.hanging -or
            !$g.resolved -or $g.hanging -or !$g.grip -or !(Test-GripDoor $g.grip $r.truck $r.generation) -or
            !(Test-TerrainNumber $g.palmError) -or $g.palmError -gt .06 -or $g.palmError -lt 0) {return $false}
    }
    $load=$d.riders[0].result
    return ($load -and $load.fraction -gt 0 -and $load.fraction -lt 1 -and $load.force -gt 0 -and
        (Get-TerrainGap $Owner.grip.point $Peer.grip.point) -lt .24 -and
        (Get-TerrainGap $Owner.grip.point $load.contact) -lt .09)
}

function Assert-GripForce($r,$load) {
    foreach ($n in $load.fraction,$load.force,$load.moment,$load.lateral,$load.error,$load.kg,$r.g) {
        if (!(Test-TerrainNumber $n)) { throw 'Missing finite door reaction.' }
    }
    foreach ($point in $load.contact,$load.applied,$load.massCenter,$r.center,$r.front) { Assert-TerrainPoint $point }
    $moment=$load.force*(($load.applied.z-$r.center.z)*$r.front.x-($load.applied.x-$r.center.x)*$r.front.z)
    if ($load.kg -ne 80 -or $load.fraction -le 0 -or $load.fraction -ge 1 -or $load.force -le 0 -or
        [math]::Abs($load.force-$load.kg*$r.g*$load.fraction) -gt .025 -or
        $load.lateral -lt .4 -or $load.moment -ge 0 -or [math]::Abs($moment-$load.moment) -gt .12 -or
        (Get-TerrainGap $load.contact $load.applied) -gt .002 -or
        (Get-TerrainGap $load.massCenter $load.contact) -gt 2 -or $load.error -lt 0 -or $load.error -gt .25) {
        throw 'Unproven partial force or moment at the handle.'
    }
}

function Read-GripLoad($Dir,$Walker,$Driver) {
    if ($Walker -cne 'Guest' -or $Driver -cne 'Host' -or !(Test-GripLoadMarker $Dir)) {throw 'Wrong grip-load roles.'}
    $tracks=@{}
    foreach ($side in $Walker,$Driver) {
        $file="$Dir/$side.motion.ndjson"
        if ([IO.FileInfo]::new($file).Length -gt 12MB) {throw 'Unbounded grip trace.'}
        $tracks[$side]=@(Get-Content -LiteralPath $file | ForEach-Object {$_ | ConvertFrom-Json -AsHashtable -Depth 16})
    }
    $before=Get-Content -Raw "$Dir/grip-move-start.json" | ConvertFrom-Json -AsHashtable
    $after=Get-Content -Raw "$Dir/grip-move-stopped.json" | ConvertFrom-Json -AsHashtable
    $result=Measure-GripLoad $tracks $before $after
    Save-RescueCheckpoint $Dir 'grip-load' $result
    return $result
}

# Shared process identity, sequence and owner/peer exclusion checks.
# The two grips have distinct force, motion and support models.
function Assert-GripSeries($Tracks,$Before,$Release,[switch]$Hanging) {
    $h=$Before.Host
    $rider=$Before.Guest.me
    foreach ($side in 'Guest','Host') {
        $owner=$side -ceq 'Host'
        $first=$Before[$side]; $last=$first; $base=$first.riderLoad
        if ($Tracks[$side].Count -lt 20 -or $Tracks[$side].Count -gt 520 -or
            $first.run -cne $h.run -or $first.mode -cne $(if ($owner) {'Driving'} else {'Walking'}) -or
            $base.riders.Count -ne 1 -or $base.riders[0].result -or $base.riders[0].attached) {throw 'No empty baseline.'}
        foreach ($v in $Tracks[$side]) {
            $l=$last.riderLoad; $r=$v.riderLoad; $g=$v.grip
            foreach ($i in $v.pid,$v.me,$v.atMs,$v.tick,$r.frame,$r.driver,$r.truck,$r.generation,$g.rider) {
                Assert-RiderInteger $i
            }
            foreach ($i in $r.errors,$r.added,$r.removed) { Assert-RiderInteger $i 0 }
            foreach ($flag in $v.paused,$v.crew,$v.both,$g.local,$g.hanging,$g.down,$r.owner,$r.kinematic) {
                if ($flag -isnot [bool]) {throw 'Malformed grip flags.'}
            }
            foreach ($n in $r.step,$r.speed,$r.forward,$r.kg,$r.g) {
                if (!(Test-TerrainNumber $n)) {throw 'Missing grip time, gravity, mass or speed.'}
            }
            if ($v.run -cne $h.run -or $v.me -ne $first.me -or $v.pid -ne $first.pid -or
                !$v.both -or !$v.crew -or $v.paused -or $v.state -cne 'StateGame' -or $v.mode -cne $first.mode -or
                $v.atMs -le $last.atMs -or $v.atMs-$last.atMs -gt 550 -or $v.tick -lt $last.tick -or
                $r.step -lt $l.step -or $r.frame -le $l.frame -or $r.step -lt 0 -or $r.owner -ne $owner -or
                $r.driver -ne $h.me -or $r.truck -ne $h.current -or $r.generation -ne $h.view.generation -or
                $r.riders.Count -ne 1 -or $r.errors -or $r.added -lt $l.added -or $r.removed -lt $l.removed -or
                ($r.step -eq $l.step -and $r.added -ne $l.added) -or
                $r.kg -ne $base.kg -or $r.g -ne $base.g -or $r.g -le 0 -or $r.kg -le 0 -or
                $r.speed -lt 0 -or [math]::Abs($r.forward) -gt $r.speed+.01 -or
                $g.local -eq $owner -or (!$Hanging -and $g.hanging) -or $g.rider -ne $rider -or $g.frame -ne $r.frame) {
                throw 'Grip role, continuity or fixed-step observation changed.'
            }
            $a=$r.riders[0]
            Assert-RiderInteger $a.player
            foreach ($flag in $a.attached,$a.feet,$a.grip,$a.hanging) {
                if ($flag -isnot [bool]) {throw 'Unknown support mode.'}
            }
            if ($a.player -ne $rider -or $a.feet -or (!$Hanging -and $a.hanging) -or
                ($owner -and $r.kinematic) -or (!$owner -and ($r.added -or $r.removed -or $a.result -or $r.wheels.Count))) {
                throw 'Duplicated authority or unsupported rider.'
            }
            if ($a.result -and $v.atMs -ge $release+350) {throw 'Lingering force after the paired release.'}
            if ($a.result -and $a.attached) {
                if ($Hanging) { Assert-HangForce $r $a }
                else { Assert-GripForce $r $a.result }
            }
            $last=$v
        }
        $end=$last.riderLoad
        if ($end.riders[0].result -or $end.riders[0].attached -or $last.grip.grip -or $last.grip.down -or
            $last.atMs -lt $release+250 -or $end.speed -gt .12 -or
            ($owner -and $end.removed -le $base.removed)) {throw 'Grip force did not retire.'}
    }
}

function Measure-GripLoad($Tracks,$Before,$After) {
    Set-StrictMode -Version Latest
    $h=$Before.Host
    $rider=$Before.Guest.me
    $opened=$After.Host.grip.travel.driveAt
    $release=$After.Guest.grip.releaseAt
    if ($h.run -cnotmatch '^[a-f0-9]{32}$' -or $h.pid -eq $Before.Guest.pid -or $h.me -eq $rider -or
        $opened -le $h.atMs -or $release -le $opened -or $After.Guest.grip.releases -ne 2) {throw 'Wrong grip trip.'}
    Assert-GripSeries $Tracks $Before $release
    $zero=@(); $loaded=@(); $moving=0; $cursor=0; $used=-1; $shape=$null
    $lastStep=-1; $added=$h.riderLoad.added
    foreach ($v in $Tracks.Host) {
        $r=$v.riderLoad
        if ($r.step -le $lastStep) {continue}
        while ($cursor+1 -lt $Tracks.Guest.Count -and
            [math]::Abs($Tracks.Guest[$cursor+1].atMs-$v.atMs) -lt
            [math]::Abs($Tracks.Guest[$cursor].atMs-$v.atMs)) {$cursor++}
        $peer=$Tracks.Guest[$cursor]
        if ($cursor -le $used -or [math]::Abs($v.atMs-$peer.atMs) -gt 120) {continue}
        $f=$r.riders[0].result
        $empty=!$f -and !$v.grip.grip -and !$peer.grip.down -and $r.added -eq $h.riderLoad.added -and
            $r.speed -lt .10 -and $v.atMs -lt $opened
        if (!$empty -and (!$f -or $r.added -le $added -or $v.atMs -gt $release -or
            !(Test-GripPressure $v $peer $Before))) {continue}
        $wheel=Get-RiderWheelTotals $r.wheels
        if (!$shape) { $shape=$wheel.shape }
        if ($wheel.shape -cne $shape -or $wheel.lifted) {throw 'Changed contact patches.'}
        $lastStep=$r.step; $used=$cursor
        $frame=@{ms=$v.atMs;tires=$wheel.sum;bias=$wheel.bias}
        if ($empty) { $zero+=$frame;continue }
        $frame.force=$f.force; $frame.fraction=$f.fraction; $frame.moment=$f.moment
        $frame.forward=$r.forward
        $loaded+=$frame
        $added=$r.added
        if ($v.atMs -ge $opened -and $v.grip.travel.driveDown -and $r.forward -ge .10) { $moving++ }
    }
    if ($zero.Count -lt 4 -or $zero[-1].ms-$zero[0].ms -lt 250 -or $loaded.Count -lt 6 -or
        $loaded[-1].ms-$loaded[0].ms -lt 450 -or $loaded[0].ms -ge $opened -or !$moving) {
        throw 'No paired empty, held and moving force readings.'
    }
    $parked=@($loaded|Where-Object { [math]::Abs($_.forward) -lt .08 })
    if ($parked.Count -lt 4) {throw 'No parked tyre comparison.'}
    function Mean($Rows,$Field) { ($Rows | ForEach-Object { $_[$Field] } | Measure-Object -Average).Average }
    [ordered]@{status='PASS';scope='grounded grip only';truck=$h.current;driver=$h.me;rider=$rider
        samples=$loaded.Count;moving=$moving;pressureN=Mean $loaded force;fraction=Mean $loaded fraction
        torqueNm=Mean $loaded moment;unloadedTiresN=Mean $zero tires;bracedTiresN=Mean $parked tires
        unloadedRightMinusLeftN=Mean $zero bias;bracedRightMinusLeftN=Mean $parked bias
        released=$true;hanging='UNRUN';high=$After.Guest.grip.high;driverHigh=$After.Host.grip.high}
}
