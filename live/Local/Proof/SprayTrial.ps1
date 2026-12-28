#Requires -Version 7.2
# Separate opt-in trip. No engine/weather writes, reverse or retries.
function Assert-SprayOptions($Bound,[bool]$Development) {
    $extra=@($Bound.Keys|Where-Object {$_ -cnotin 'Controls','Driver','Terrain','Exposure','Spray','Verbose','ErrorAction'})
    if (!$Development -or $extra.Count -or !$Bound['Controls'] -or !$Bound['Exposure'] -or !$Bound['Spray'] -or
        $Bound['Driver'] -cne 'Host' -or $Bound['Terrain'] -cne 'Roof') {
        throw 'Use -Controls -Terrain Roof -Driver Host -Exposure -Spray alone in a development checkout.'
    }
}

function Test-SprayLane($p,[bool]$Finished) {
    if (!$p) {return $false}
    foreach ($flag in $p.safe,$p.gas,$p.powered,$p.steered,$p.Started,$p.Released,$p.Cut,$p.neutral) {
        if ($flag -isnot [bool]) {return $false}
    }
    foreach ($number in $p.gap,$p.minGap,$p.turn,$p.across,$p.ahead,$p.peak,$p.probes,$p.loose,$p.throttle,$p.brake,$p.steering) {
        if (!(Test-TerrainNumber $number)) {return $false}
    }
    foreach ($count in $p.loaded,$p.minimum,$p.coasting,$p.coastMs,$p.settledMs) {
        if ($count -isnot [int] -and $count -isnot [long] -or $count -lt 0) {return $false}
    }
    if ($p.loaded -ne 4 -or $p.minimum -notin 3,4 -or $p.gas -or $p.throttle -ne 0 -or
        $p.brake -ne 0 -or [math]::Abs($p.steering) -ge .05 -or
        ($p.coasting -gt 0) -ne ($p.minimum -eq 3) -or ($p.coastMs -gt 0) -ne ($p.coasting -gt 0) -or
        $p.coastMs -gt 500 -or (!$Finished -and ($p.settledMs -ne 0 -or $p.coasting -ne 0)) -or
        ($Finished -and $p.settledMs -lt 500)) {return $false}
    if (!$p.safe -or $p.probes -ne 180 -or $p.minGap -le .42 -or $p.gap -lt $p.minGap -or $p.Cut -or
        $p.Started -ne $Finished -or $p.Released -ne $Finished -or $p.neutral -ne $Finished -or
        $p.powered -ne $Finished -or $p.steered -ne $Finished) {return $false}
    $loose=$p.rear -cin 'Dirt','Gravel','Sand','DeepSand','Mud','DeepMud','Snow','ShallowSnow'
    if (!$Finished -and $loose) {return $true}
    # Recheck the actual 5-column surface observations without credit
    # for disconnected samples, a row wrap or a missing ground query.
    if ($p.grid -isnot [string] -or $p.grid -cnotmatch '\A[DGMSN-]{35}\z' -or
        $p.survey -cne 'clear' -or $p.loose -ne ($p.grid -replace '-','').Length -or
        !(Test-TerrainNumber $p.patch) -or $p.patch -notin 0,1,2,5,6,7,10,11,12,15,16,17) {return $false}
    foreach ($advance in 0,5,10,15) {
        if ($p.grid.Substring($p.patch+$advance,3).Contains('-')) {return $false}
    }
    if (!$Finished) {return ($p.rear -ceq 'Grass' -and [math]::Abs($p.across) -lt .10 -and
        [math]::Abs($p.ahead) -lt .1 -and [math]::Abs($p.turn) -lt .035 -and $p.peak -eq 0)}
    $loose -and $p.peak -gt .4 -and $p.peak -le 3.6 -and $p.ahead -gt 1 -and $p.ahead -lt 8.6 -and
        $p.turn -gt .04 -and $p.turn -le .43 -and $p.across -gt .20 -and $p.across -lt 4.1
}

function Enter-SprayLane($Dir,$Start) {
    $before=Wait-FieldFact $Dir 'paired parked spray lane readback' { param($s)
        $s.Host.sprayLane -and (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and
            (Test-ControlMount $s.Guest Driving $true) -and (Test-FieldStill $Start $s $s.Guest.me)
    }
    Save-RescueCheckpoint $Dir 'spray-lane' $before
    $lane=$before.Host.sprayLane
    if (!(Test-SprayLane $lane $false)) {
        throw "No verified approach from $($lane.rear) at $($lane.survey). Clear samples $($lane.probes)/180, loose $($lane.loose)/35 [$($lane.grid)], gap $($lane.gap) m."
    }
    if ($lane.rear -cne 'Grass') {return @{status='ALREADY PARKED';rear=$lane.rear}}
    Send-FieldAction $Dir Host spray-align
    $parked=Wait-FieldFact $Dir 'neutral steering and park before either driver exits' { param($s)
        $p=$s.Host.sprayLane
        $p.Released -and $p.neutral -and (Test-FieldParked $s) -and
            (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
    } 17
    Save-RescueCheckpoint $Dir 'spray-parked' $parked
    $p=$parked.Host.sprayLane
    if (!(Test-SprayLane $p $true) -or $p.grid -cne $lane.grid -or $p.patch -ne $lane.patch -or
        !(Test-FieldStill $before $parked $before.Guest.me)) {
        throw "Rear wheel ended on $($p.rear). Travel $($p.ahead) m with lateral offset $($p.across) m. Safe=$($p.safe), throttle=$($p.powered), turn=$($p.steered), loaded=$($p.loaded) min=$($p.minimum), coast $($p.coastMs) ms, parked $($p.settledMs) ms. No observer drive."
    }
    return @{status='PARKED';rear=$p.rear;forwardM=$p.ahead;rightM=$p.across;minimumGapM=$p.minGap;peakMps=$p.peak
        powered=$p.powered;steered=$p.steered;minimumLoaded=$p.minimum;coastMs=$p.coastMs;parkedMs=$p.settledMs}
}

function Enter-SprayStation($Dir,$Pair) {
    $pilot=$Pair.Host.roof.spray
    if (!$pilot -or $pilot.grounded -ne 4 -or $pilot.wheel -notin 0..7 -or
        !(Test-TerrainNumber $pilot.loadN) -or $pilot.loadN -le 0 -or
        $pilot.material -cnotin 'Dirt','Gravel','Sand','DeepSand','Mud','DeepMud','Snow','ShallowSnow') {
        throw "No verified loose rear contact. Observed $($pilot.material)."
    }
    $car=$Pair.Host.cars|Where-Object local
    $heading=$pilot.heading
    Assert-TerrainPoint $pilot.station
    Assert-TerrainPoint $heading
    $yaw=[math]::Atan2($heading.x,$heading.z)*180/[math]::PI
    $start=$Pair
    Set-TerrainHeading $Dir Guest $Pair.Guest.motion $heading.x $heading.z
    $Pair=Wait-TerrainStep $Dir Guest Host $Pair roof
    $goals=@((Get-CabinPoint $car 2 0 -2.55),$pilot.station)
    $moves=0
    foreach ($goal in $goals) {
        while ((Get-FieldDistanceM $Pair.Guest.motion $goal) -gt .36) {
            $w=$Pair.Guest
            $offset=Get-RideOffset $car $w.motion
            if (++$moves -gt 16 -or $offset.right -lt .6 -or $offset.right -gt 5.25 -or
                $offset.ahead -lt -8.6 -or $offset.ahead -gt 1.4 -or
                (Get-ViewDelta $w.view.worldYaw $yaw) -gt 4 -or
                !(Test-FieldStill $start $Pair $Pair.Host.me) -or !(Test-FieldStill $start $Pair $w.me)) {
                throw 'Cannot reach the rear observation point through the parked aisle.'
            }
            $step=Get-RescueStep $w.motion $goal $w.view.worldYaw
            Send-FieldAction $Dir Guest $step
            $Pair=Wait-TerrainStep $Dir Guest Host $Pair roof
        }
    }
    Send-FieldAction $Dir Host view
    $ready=Wait-FieldFact $Dir 'walker visible behind the stationary rear wheel' {param($s)
        $p=$s.Host.roof.spray
        $p.safe -and $p.clear -and !$p.Started -and !$p.Cut -and (Test-ControlMount $s.Host Driving $false) -and
            (Test-ControlWalker $s Guest) -and (Test-FieldParked $s) -and
            (Get-TerrainGap $s.Guest.roof.root $s.Host.roof.root) -le .15
    }
    Save-RescueCheckpoint $Dir 'spray-before' $ready
}

function Invoke-SprayPulse($Dir) {
    $now=Get-FieldPair $Dir
    if (!$now -or !(Test-FieldParked $now) -or !(Test-ControlWalker $now Guest) -or
        !(Test-ControlMount $now.Host Driving $false) -or !$now.Host.roof.spray.safe -or
        !$now.Host.roof.spray.clear -or $now.Host.roof.spray.Started) {throw 'Rear point no longer clear.'}
    Send-FieldAction $Dir Host drive
    $stopped=Wait-FieldFact $Dir 'straight drive released with stationary observer' {param($s)
        $p=$s.Host.roof.spray
        $p.Started -and $p.Released -and !$p.Cut -and !$p.gas -and $p.throttle -eq 0 -and
            (Test-FieldParked $s) -and (Test-ControlWalker $s Guest)
    } 18
    Save-RescueCheckpoint $Dir 'spray-stopped' $stopped
}

# Score a real forward drive separately from the passive emitter rollup.
function Measure-SprayPilot([object[]]$Local,[object[]]$Peer,$Exposure) {
    Set-StrictMode -Version Latest
    $visible=Assert-TerrainPair $Local $Peer roof
    $initial=$Peer[0].roof
    $last=$Peer[-1].roof
    $origin=$initial.center
    $wheel=$initial.spray.wheel
    $station=$Local[0].roof.root
    $f=$initial.spray.heading
    Assert-TerrainPoint $f
    Assert-RiderInteger $wheel 0
    if ($wheel -gt 7 -or [math]::Abs($f.y) -gt .001 -or [math]::Abs(1-$f.x*$f.x-$f.z*$f.z) -gt .002 -or
        $initial.spray.Started -or !$initial.spray.clear -or $initial.speed -gt .12 -or
        (Get-FieldDistanceM $station $initial.spray.station) -gt .43 -or
        ($station.x-$origin.x)*$f.x+($station.z-$origin.z)*$f.z -ge -2.1) {throw 'Invalid start behind truck.'}
    $peak=0.0; $lateral=0.0; $travel=0.0; $powered=0; $phase=0
    foreach ($row in $Peer) {
        $b=$row.roof; $p=$b.spray
        foreach ($n in $b.speed,$b.ahead,$p.steering,$p.throttle,$p.brake,$p.rim,$p.loadN) {
            if (!(Test-TerrainNumber $n)) {throw 'Missing physical driver reading.'}
        }
        foreach ($flag in $p.Started,$p.Released,$p.Cut,$p.safe,$p.clear,$p.gas) {
            if ($flag -isnot [bool]) {throw 'Missing spray pilot flag.'}
        }
        Assert-TerrainPoint $b.center
        Assert-TerrainPoint $p.contact
        $x=$b.center.x-$origin.x; $z=$b.center.z-$origin.z
        $next=$x*$f.x+$z*$f.z
        $state=[int]$p.Started+[int]$p.Released
        $lateral=[math]::Max($lateral,[math]::Abs($x*$f.z-$z*$f.x))
        if ($p.Cut -or !$p.safe -or $p.wheel -ne $wheel -or $p.grounded -ne 4 -or $p.loadN -le 0 -or
            $p.material -cnotin 'Dirt','Gravel','Sand','DeepSand','Mud','DeepMud','Snow','ShallowSnow' -or
            $state -lt $phase -or $state -gt $phase+1 -or ($p.Started -and $p.strip -ne 100) -or
            ($p.Released -and !$p.Started) -or $p.throttle -lt 0 -or $p.throttle -gt 1 -or $p.rim -lt 0 -or
            [math]::Abs($p.steering) -ge .05 -or $p.brake -gt .05 -or $b.speed -lt 0 -or $b.speed -gt 3.6 -or
            $b.ahead -lt -.12 -or $next -lt $travel-.08 -or $lateral -gt .55 -or $next -gt 8.5 -or
            (Get-TerrainGap $station $b.root) -gt .22) {throw 'Lost the grounded straight drive or stationary observer.'}
        $peak=[math]::Max($peak,[double]$b.speed)
        $phase=$state
        $travel=$next
        if ($p.Started -and $p.gas -and $p.throttle -ge .5 -and $b.ahead -gt .4 -and $p.rim -ge .65) { $powered++ }
    }
    foreach ($a in $Local) {
        if (!$a.roof.ground -or $a.roof.attached -or $a.exposure.Water -ne 0 -or $a.motion.input.x -or
            $a.motion.input.z -or $a.motion.input.jump -or $a.motion.input.sprint -or $a.motion.speed -gt .12 -or
            $a.exposure.witness.steps -ne $Local[0].exposure.witness.steps -or
            (Get-TerrainGap $a.roof.root $station) -gt .16) { throw 'Walker moved during the spray trial.' }
    }
    $p=$Exposure.spray
    if ($phase -ne 2 -or $travel -lt .35 -or $powered -lt 2 -or $visible -lt 2 -or
        $last.spray.gas -or $last.spray.throttle -ne 0 -or $last.speed -gt .12 -or $Local[-1].roof.speed -gt .12 -or
        (Get-TerrainGap $last.center $Local[-1].roof.center) -gt .24 -or
        $Exposure.status -cne 'PASS' -or $Exposure.tireChanges -or $Exposure.sky.Count -or $Exposure.skyReads -lt 1 -or
        $Exposure.hits -lt 1 -or $p.lost -or !$p.driven -or $p.driven.wheel -ne $wheel -or
        !$p.driven.framed -or !$p.driven.sight -or $p.driven.distanceM -le .50) {
        throw "No isolated wheel impact on both visible palettes. Native $($p.native), paired $($p.paired), blocked $($p.covered), changed $($p.changed), mirrored $($p.uploaded)."
    }
    [ordered]@{status='PASS';forwardM=$travel;lateralM=$lateral;peakMps=$peak;poweredFrames=$powered
        native=$p.native;paired=$p.paired;contact=$p.driven;imageReview='UNRUN'}
}
