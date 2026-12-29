#Requires -Version 7.2
# The only driven actions are the ordinary Guest E, camera, walk and Z.
# Neither survey modifies a truck, capsule, contact, gravity or mount.
. "$PSScriptRoot/GripPresentation.ps1"

function Test-GripHangMarker($Dir) {
    return ([IO.File]::Exists("$Dir/grip-hang") -and [IO.File]::Exists("$Dir/live") -and
        [IO.File]::Exists("$Dir/watch") -and ![IO.File]::Exists("$Dir/stop") -and
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -ceq 'Controls' -and
        [IO.File]::ReadAllText("$Dir/load") -ceq 'observe' -and
        [IO.File]::ReadAllText("$Dir/grip-hang") -ceq 'Host')
}

function Get-GripAim($Feet,$Point,[switch]$High) {
    $d=Get-FieldDistanceM $Feet $Point
    if ($d -lt .025 -or $d -gt 2) {throw 'No measured approach bearing.'}
    # Aim beyond the target to avoid feedback from the first-person lens
    # offset. Keep the elevated hold in the frame throughout the short hop.
    $height=if ($High) {3.05} else {1.55}
    @(($Feet.x+2*($Point.x-$Feet.x)/$d),($Feet.y+$height),($Feet.z+2*($Point.z-$Feet.z)/$d))
}

function Move-GripLaunch($Dir,$Plan,$Pair,$Site) {
    $car=Get-RescueCar $Pair.Guest $Plan
    $offset=Get-RideOffset $car $Site.standing
    if ($Site.side -notin -1,1 -or $Site.side*$offset.right -lt .85 -or
        [math]::Abs($offset.right) -gt 1.6 -or [math]::Abs($offset.ahead) -gt 1.9) {
        throw 'No verified side approach to the high contact.'
    }
    # Stage in the side aisle, crossing only in front of both parked cars.
    $Plan.side=$Site.side
    $Plan.goal=Get-CabinPoint $car (1.95*$Plan.side) 0 $offset.ahead
    $Pair=Move-CabinWalker $Dir $Plan $Pair
    $gap=Get-FieldDistanceM $Pair.Guest.motion $Site.standing
    for ($i=0;$i -lt 14 -and $gap -gt .047;$i++) {
        $feet=$Pair.Guest.motion
        $aim=Get-GripAim $feet $Site.standing
        $heading=[math]::Atan2($aim[0]-$feet.x,$aim[2]-$feet.z)*180/[math]::PI
        if ((Get-ViewDelta $Pair.Guest.view.worldYaw $heading) -gt 5) {
            $null=Invoke-ViewAim -Run $Dir -Role Guest -World $aim
            $Pair=Wait-CabinReading $Dir $Plan $Pair
        }
        if ((Get-ViewDelta $Pair.Guest.view.worldYaw $heading) -gt 6 -or
            $Pair.Guest.grip.overhead.truck -ne $Plan.truck -or $Pair.Guest.grip.overhead.generation -ne $Plan.generation) {
            throw 'Approach truck or heading changed.'
        }
        if ($gap -gt .46) { $key='step-forward' }
        elseif ($Pair.Guest.grip.overhead.trim) { $key='grip-nudge' }
        else {throw 'Unverified stance adjustment.'}
        Send-FieldAction $Dir Guest $key
        $Pair=Wait-CabinReading $Dir $Plan $Pair
        $next=Get-FieldDistanceM $Pair.Guest.motion $Site.standing
        if ($next -ge $gap-.008 -and $next -gt .06) {throw 'Blocked grip approach.'}
        $gap=$next
    }
    if ($gap -gt .06) {throw 'Did not reach the verified launch spot.'}
    $null=Invoke-ViewAim -Run $Dir -Role Guest -World (Get-GripAim $Pair.Guest.motion $Site.point -High)
    Wait-FieldFact $Dir 'high hold offered from dry standing' {param($s)
        $g=$s.Guest.grip
        (Test-CabinPair $s $Plan) -and $g.overhead.ready -and $g.offer.truck -eq $Plan.truck -and
            $g.offer.generation -eq $Plan.generation -and $g.offer.part -ceq $Site.part -and
            !$g.hanging -and !$g.grip -and !$g.down -and !$g.releases -and !$g.attempts
    }
}

function Invoke-GripHang($Dir,$Driver) {
    $walker='Guest'
    if ($Driver -cne 'Host' -or !(Test-GripHangMarker $Dir)) {throw 'No dedicated supervised high hold.'}
    $survey=Invoke-FieldSurvey $Dir
    $null=Invoke-ControlExit $Dir $walker
    $pair=Wait-FieldFact $Dir 'paired high grip survey' {param($s)
        $s.Guest.grip.overhead.done -and $s.Host.grip.overhead.done -and
            $null -ne (New-CabinPlan $s $walker $Driver $false)
    }
    Save-RescueCheckpoint $Dir 'grip-hang-survey' $pair
    $plan=New-CabinPlan $pair $walker $Driver $false
    $site=$pair.Guest.grip.overhead.site
    if (!$site -or $plan.truck -ne $survey.Host.truck -or $plan.owner -ne $survey.Host.owner -or
        $pair.Guest.grip.overhead.truck -ne $plan.truck -or
        $pair.Guest.grip.overhead.generation -ne $plan.generation) { throw 'No real reachable handhold.' }
    $before=Move-GripLaunch $Dir $plan $pair $site
    Save-RescueCheckpoint $Dir 'grip-hang-ready' $before
    $opened=@()
    try {
        foreach ($side in $walker,$Driver) {
            if ([IO.File]::Exists("$Dir/$side.motion.ndjson")) { throw 'Refusing mixed hanging evidence.' }
            $path="$Dir/$side.track"
            $file=[IO.File]::Open($path,'CreateNew','Write')
            $opened+=$path
            $file.Dispose()
        }
        Start-Sleep -Milliseconds 900
        Send-FieldAction $Dir $walker grip
        $after=Wait-FieldFact $Dir 'both hands off, wheels settled and boots on dry ground' {param($s)
            (Test-CabinPair $s $plan) -and $s.Guest.grip.releases -eq 1 -and !$s.Guest.grip.grip -and
                !$s.Guest.grip.down -and !$s.Host.grip.grip -and !$s.Host.riderLoad.riders[0].result -and
                $s.Host.atMs -gt $s.Guest.grip.releaseAt+550
        }
        Save-RescueCheckpoint $Dir 'grip-hang-landed' $after
    } finally { foreach ($path in $opened) { [IO.File]::Delete($path) } }
    $tracks=@{}
    foreach ($side in $walker,$Driver) {
        $file="$Dir/$side.motion.ndjson"
        if ([IO.FileInfo]::new($file).Length -gt 12MB) {throw 'Unbounded hanging interval.'}
        $tracks[$side]=@(Get-Content -LiteralPath $file | ForEach-Object {$_ | ConvertFrom-Json -AsHashtable -Depth 16})
    }
    $result=Measure-GripHang $tracks $before $after
    $result.visual=Measure-GripPresentation $walker $Driver $tracks $Dir
    if ($result.visual.status -cne 'PASS') {throw 'Missing visual confirmation.'}
    Save-RescueCheckpoint $Dir 'grip-hang' $result
    Reset-ControlDriver $Dir $walker $survey.Guest.truck
    return $result
}

function Assert-HangForce($r,$a) {
    $w=$a.result
    foreach ($n in $w.fraction,$w.force,$w.moment,$w.lateral,$w.error,$w.kg,$r.g) {
        if (!(Test-TerrainNumber $n)) { throw 'Missing finite hanging reaction.' }
    }
    foreach ($p in $w.contact,$w.applied,$w.massCenter,$r.center,$r.front) {Assert-TerrainPoint $p}
    $moment=$w.force*(($w.applied.z-$r.center.z)*$r.front.x-($w.applied.x-$r.center.x)*$r.front.z)
    if (!$a.hanging -or !$a.grip -or $a.feet -or $w.kg -ne 80 -or $w.fraction -ne 1 -or
        [math]::Abs($w.force-$w.kg*$r.g) -gt .025 -or $w.force -le 0 -or
        [math]::Abs($w.lateral) -lt .4 -or $w.lateral*$w.moment -ge 0 -or
        [math]::Abs($moment-$w.moment) -gt .12 -or (Get-TerrainGap $w.massCenter $w.applied) -gt .002 -or
        (Get-TerrainGap $w.massCenter $w.contact) -gt 2 -or $w.error -lt 0 -or $w.error -gt .25) {
        throw 'Missing single full-weight resultant through suspended rider mass.'
    }
}

function Assert-RoofHold($Contact,$Truck,$Generation,$Local) {
    if (!$Contact -or $Contact.part -cne 'RoofEdge' -or !(Test-GripInteger $Contact.truck) -or
        $Contact.truck -ne $Truck -or !(Test-GripInteger $Contact.generation) -or
        $Contact.generation -ne $Generation) { throw 'Changed roof identity.' }
    Assert-TerrainPoint $Contact.point
    Assert-TerrainPoint $Contact.normal
    if ((Get-TerrainGap $Contact.point $Local) -gt .1 -or $Contact.point.y -lt 1.35 -or
        [math]::Abs($Contact.normal.y) -gt .4 -or
        [math]::Abs((Get-TerrainGap $Contact.normal @{x=0;y=0;z=0})-1) -gt .02) {
        throw 'Changed roof edge or face.'
    }
}

# The previous .37 m ceiling described the shorter lip at the first
# cabin. Cross-check the offered lip and the actual starting floor against
# RoofHang.Reachable instead. Every later frame still has to follow the
# moving world-space roof point, panel normal and hand placement.
function Assert-RoofTakeoff($Start) {
    foreach ($p in $Start.point,$Start.feet,$Start.normal) {Assert-TerrainPoint $p}
    $n=$Start.normal
    if (!$Start.resolved -or !$Start.overhead.ready -or $Start.offer.part -cne 'RoofEdge' -or
        [math]::Abs($n.y) -ge .65 -or [math]::Abs($n.x*$n.x+$n.y*$n.y+$n.z*$n.z-1) -gt .02) {
        throw 'Unresolved or unmeasured takeoff face.'
    }
    $drop=(Get-RoofHangSize $n.y).drop
    $rise=$Start.point.y-$Start.feet.y-$drop
    if ($rise -lt .09-1e-6 -or $rise -gt .49+1e-6) {throw 'Offered lip is beyond the physical roof hop.'}
}

# Check the body-relative contact above separately. A rolled truck's world
# face, measured by this observer, determines the hanging capsule's offset.
function Assert-RoofHangGeometry($Hold) {
    Assert-TerrainPoint $Hold.point
    Assert-TerrainPoint $Hold.feet
    Assert-TerrainPoint $Hold.normal
    $n=$Hold.normal
    $horizontal=[math]::Sqrt($n.x*$n.x+$n.z*$n.z)
    if ([math]::Abs($n.y) -ge .65 -or [math]::Abs($horizontal*$horizontal+$n.y*$n.y-1) -gt .02) {
        throw 'Invalid measured roof face.'
    }
    $size=Get-RoofHangSize $n.y
    $out=$size.out
    $height=$size.drop
    $dx=$Hold.feet.x-$Hold.point.x-$n.x*$out/$horizontal
    $dz=$Hold.feet.z-$Hold.point.z-$n.z*$out/$horizontal
    if ($dx*$dx+$dz*$dz -gt .055*.055 -or [math]::Abs($Hold.point.y-$Hold.feet.y-$height) -gt .055) {
        throw 'Feet do not follow the measured roof face.'
    }
}

function Measure-GripHang($Tracks,$Before,$After) {
    Set-StrictMode -Version Latest
    $h=$Before.Host; $g=$Before.Guest
    $offer=$g.grip.offer
    $release=$After.Guest.grip.releaseAt
    $truck=$h.current; $generation=$h.view.generation
    foreach ($id in $h.pid,$g.pid,$g.me,$h.me,$truck,$generation,$release) {Assert-RiderInteger $id}
    if ($h.run -cnotmatch '^[a-f0-9]{32}$' -or $h.pid -eq $g.pid -or $h.me -eq $g.me -or
        $release -le $g.atMs -or !$g.motion.grounded -or !$After.Guest.motion.grounded -or
        !$g.grip.overhead.ready -or !$g.grip.resolved -or $g.grip.down -or $g.grip.hanging -or
        $After.Guest.grip.releases -ne 1 -or $After.Guest.grip.travel.heldAtRelease -or
        $After.Guest.grip.releasedBy -ne $g.me -or $After.Host.riderLoad.removed -ne $h.riderLoad.removed+1) {
        throw 'No unique parked high grip and key-up.'
    }
    $localPoint=$offer.point
    Assert-RoofHold $offer $truck $generation $localPoint
    Assert-RoofHold $After.Guest.grip.released $truck $generation $localPoint
    Assert-GripSeries $Tracks $Before $release -Hanging
    foreach ($role in 'Guest','Host') {
        $b=$Before[$role]; $end=$After[$role]
        if ($b.grip.attempts -or $end.grip.attempts -ne 1 -or $end.run -cne $h.run -or
            $end.pid -ne $b.pid -or $end.me -ne $b.me -or $end.mode -cne $b.mode -or $end.grip.grip -or
            $end.grip.down -or $end.grip.hanging -or $end.atMs -lt $release+350 -or
            $end.riderLoad.truck -ne $truck -or $end.riderLoad.generation -ne $generation -or
            $end.riderLoad.errors -or $end.riderLoad.riders[0].result -or $end.riderLoad.riders[0].attached) {
            throw 'Missing matched dismount.'
        }
        Assert-RoofHold $end.grip.last $truck $generation $localPoint
        Assert-TerrainPoint $end.grip.feet
        if ((Get-TerrainGap $end.grip.feet $g.grip.feet) -gt .18) {throw 'Did not land at the takeoff.'}
    }
    Assert-RoofTakeoff $g.grip
    $startY=$g.grip.feet.y
    $hop=$false
    foreach ($v in $Tracks.Guest) {
        Assert-TerrainPoint $v.grip.feet
        if ($v.grip.hanging) {break}
        if ($v.grip.down -and $v.motion.grounded -eq $false -and $v.grip.feet.y-$startY -gt .018 -and
            !$v.grip.grip -and !$v.riderLoad.riders[0].attached) { $hop=$true }
    }
    if (!$hop) {throw 'No physical unsupported rise before acquisition.'}
    $cursor=0; $used=-1; $lastStep=-1; $shape=$null
    $added=$h.riderLoad.added
    $zero=@(); $loaded=@()
    foreach ($v in $Tracks.Host) {
        $r=$v.riderLoad
        if ($r.step -le $lastStep) {continue}
        while ($cursor+1 -lt $Tracks.Guest.Count -and
            [math]::Abs($Tracks.Guest[$cursor+1].atMs-$v.atMs) -lt
            [math]::Abs($Tracks.Guest[$cursor].atMs-$v.atMs)) {$cursor++}
        $p=$Tracks.Guest[$cursor]
        if ($cursor -le $used -or [math]::Abs($v.atMs-$p.atMs) -gt 120) {continue}
        $a=$r.riders[0]; $other=$p.riderLoad.riders[0]
        $empty=!$a.result -and !$a.attached -and !$other.attached -and !$v.grip.grip -and !$p.grip.down -and
            $p.motion.grounded -and $r.added -eq $h.riderLoad.added -and $r.speed -lt .1
        if (!$empty) {
            if (!$a.result -or !$a.attached -or !$other.attached -or !$other.hanging -or !$other.grip -or
                !$p.grip.down -or $p.motion.grounded -ne $false -or $v.atMs -ge $release -or
                $r.added -le $added -or !$v.grip.hanging -or !$p.grip.hanging -or
                !$v.grip.resolved -or !$p.grip.resolved -or
                $null -eq $v.grip.palmError -or $null -eq $p.grip.palmError) {continue}
            foreach ($row in $v,$p) {
                Assert-RoofHold $row.grip.grip $truck $generation $localPoint
                Assert-RoofHangGeometry $row.grip
                if (!(Test-TerrainNumber $row.grip.palmError) -or $row.grip.palmError -lt 0 -or
                    $row.grip.palmError -gt .06 -or $row.riderLoad.speed -gt .2) {
                    throw 'Suspended hands or feet left the grip.'
                }
            }
            if ((Get-TerrainGap $a.result.contact $v.grip.point) -gt .09 -or
                (Get-TerrainGap $v.grip.feet $p.grip.feet) -gt .16 -or
                (Get-TerrainGap $v.grip.point $p.grip.point) -gt .16) { throw 'Peer or weight drifted.' }
        }
        $wheel=Get-RiderWheelTotals $r.wheels
        if (!$shape) { $shape=$wheel.shape }
        if ($wheel.shape -cne $shape -or $wheel.lifted) {throw 'Unknown wheel contact.'}
        $lastStep=$r.step; $used=$cursor
        $frame=@{ms=$v.atMs;tires=$wheel.sum;bias=$wheel.bias}
        if ($empty) { $zero+=$frame; continue }
        $frame.down=$a.result.force; $frame.moment=$a.result.moment
        $frame.lift=$p.grip.feet.y-$startY
        if ($frame.lift -lt .05 -or $frame.lift -gt .49 -or
            ($loaded.Count -and $frame.ms-$loaded[-1].ms -gt 325)) {throw 'Lost continuous suspended stance.'}
        $loaded+=$frame; $added=$r.added
    }
    if ($zero.Count -lt 4 -or $zero[-1].ms-$zero[0].ms -lt 250 -or $loaded.Count -lt 10 -or
        $loaded[-1].ms-$loaded[0].ms -lt 900) { throw 'Short paired hang or empty baseline.' }
    function Average($Frames,$Name) { ($Frames | ForEach-Object {$_[$Name]} | Measure-Object -Average).Average }
    $delta=(Average $loaded tires)-(Average $zero tires)
    if ($delta -le 0) {throw 'Truck showed no positive wheel-load response.'}
    [ordered]@{status='PASS';part='RoofEdge';driver='Host';walker='Guest';truck=$truck;generation=$generation
        paired=$loaded.Count;heldMs=$loaded[-1].ms-$loaded[0].ms;riseM=Average $loaded lift
        kg=80;downN=Average $loaded down;momentNm=Average $loaded moment;release=$true
        unloadedTiresN=Average $zero tires;loadedTiresN=Average $loaded tires;tyreDeltaN=$delta
        beforeRightMinusLeftN=Average $zero bias;hungRightMinusLeftN=Average $loaded bias}
}
