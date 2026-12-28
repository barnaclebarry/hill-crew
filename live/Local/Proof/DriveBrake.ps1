#Requires -Version 7.2
# A second, dedicated route. Braking is scored against actual native input,
# physical response, and the remote position stream. No velocity is written.
function Measure-CrewBrakeSource($Record,[long]$Press,[long]$Release) {
    # The driver's pre-filter observer reports every parking edge and emits
    # a sample every 500 ms, even when the input bit stays clear. Check the
    # journal as well as the slower field rows so a brief press cannot hide.
    $first=$Record.frames[0]
    $last=$Record.frames[-1]
    $prior=$first.atMs
    $tick=$count=0
    $power=$during=$false
    foreach ($event in $Record.events) {
        if ($event.action -cne 'stock') { continue }
        $v=$event.data
        if ($event.pid -ne $first.pid -or $event.run -cne $first.run -or
            $event.role -cne $(if ($first.host) {'Host'} else {'Guest'}) -or
            $event.atMs -lt $prior -or $event.atMs -gt $last.atMs -or $event.atMs-$prior -gt 850 -or
            $v.owner -ne $first.me -or $v.truck -ne $first.current -or $v.tick -le $tick -or
            $v.parking -isnot [bool] -or $v.parking -or $v.brake -cnotin 'Disengaged','AutoHandbrake') {
            throw 'Foreign, stale or independently braked driver input.'
        }
        foreach ($n in $v.throttle,$v.pedal,$v.steering) {
            if (($n -isnot [double] -and $n -isnot [long]) -or ![double]::IsFinite($n)) {
                throw 'Missing pre-filter pedal or steering value.'
            }
        }
        if ([math]::Abs($v.pedal) -gt .01 -or [math]::Abs($v.steering) -gt .05 -or
            [math]::Abs($v.throttle) -gt 1.01 -or ($event.atMs -ge $Press -and [math]::Abs($v.throttle) -gt .01)) {
            throw 'Unexpected pre-filter pedal or steering input.'
        }
        if ($v.throttle -gt .25) { $power=$true }
        if ($event.atMs -ge $Press -and $event.atMs -le $Release) { $during=$true }
        $prior=$event.atMs
        $tick=$v.tick
        $count++
    }
    if (!$power -or !$during -or $last.atMs-$prior -gt 850) { throw 'Missing driver input across launch and G.' }
    return $count
}

function Measure-CrewBrakeRoll($Records,[string]$Walker,[string]$Driver,[long]$Press,[long]$Release) {
    $result=[ordered]@{}
    $edges=@{}
    $start=$Records[$Driver].frames[0]
    $other=$Records[$Walker].frames[0]
    $stock=Measure-CrewBrakeSource $Records[$Driver] $Press $Release
    foreach ($role in $Driver,$Walker) {
        $frames=$Records[$role].frames
        $local=$role -ceq $Driver
        $moving=$false
        $launchFrames=0
        $pressed=$false
        $presses=$fuel=$applied=$coasting=0
        $powered=$rolling=0
        $applicationSpeed=$rollingDrop=0.0
        $peak=$startSpeed=$drop=$endSpeed=0.0
        $first=$spare=$null
        $lastThrottle=$lastApply=0L
        $released=$null
        foreach ($s in $frames) {
            $v=$s.brake
            $row=@($s.cars|Where-Object id -eq $start.current)
            $idle=@($s.cars|Where-Object id -ne $start.current)
            if ($row.Count -ne 1 -or $idle.Count -ne 1 -or $row[0].owner -ne $start.me -or
                $idle[0].owner -ne $other.me -or $row[0].kinematic -ne $false -or
                $row[0].local -ne $local -or $v.gas -isnot [bool] -or (!$local -and $v.gas) -or
                $v.parkKey -isnot [bool] -or $v.parkKey -or
                !(Test-BrakePacket $v $role $local)) {
                throw "$role lost native driver, traveller or input identity."
            }
            foreach ($x in $v.physicalHandbrake,$v.physicalPedal,$row[0].speed,$row[0].x,$row[0].y,$row[0].z,
                $idle[0].x,$idle[0].y,$idle[0].z) {
                if (($x -isnot [double] -and $x -isnot [long]) -or ![double]::IsFinite($x)) {
                    throw 'Incomplete physical brake trace.'
                }
            }
            $car=$row[0]
            if (!$first) { $first=$car; $spare=$idle[0] }
            if ($v.speed -gt .12 -or $car.speed -gt .12 -or (Get-FieldDistanceM $first $car) -gt .05) { $moving=$true }
            # At launch the stock drivetrain can apply the full service brake
            # before the first wheel motion. A passenger sees the same effect
            # even if its confirmed throttle arrives a tick later. Require a
            # simultaneous raw throttle on the driver with no brake command.
            if ($v.physicalPedal -gt .05) {
                $at=$s.atMs
                $evidence=@($Records[$Driver].frames|Where-Object {
                    # The passenger's selected native packet can be one field
                    # sample behind the driver's current packet. The same
                    # Fusion tick is stronger evidence than two wall clocks.
                    $lag=$at-$_.atMs
                    $confirmed=!$local -and $lag -ge 0 -and $lag -le 300 -and
                        $v.inputTick -eq $_.brake.frameTick -and $v.throttle -eq $_.brake.throttle
                    ([math]::Abs($lag) -le 140 -or $confirmed) -and $_.brake.throttle -gt .25 -and
                    $_.brake.speed -le .12 -and $_.brake.pedal -eq 0 -and !$_.brake.parking -and
                    !$_.brake.shown -and $_.brake.physicalPedal -ge .95
                })
                if ($moving -or $at -ge $Press-800 -or !$evidence.Count -or $v.pedal -ne 0 -or
                    $v.physicalPedal -lt .95 -or $v.physicalPedal -gt 1 -or $v.parking -or $v.shown -or
                    ($local -and $v.throttle -le .25)) {throw 'Unexplained service brake before or during the coast.'}
                $launchFrames++
            }
            if ($idle[0].id -ne $spare.id -or (Get-FieldDistanceM $spare $idle[0]) -gt .25 -or
                $v.physicalHandbrake -lt 0 -or $v.physicalHandbrake -gt 1 -or
                [math]::Abs($v.speed-$car.speed) -gt .15 -or $v.speed -gt 8 -or
                [math]::Abs($v.steering) -gt .05 -or $v.physicalPedal -lt 0 -or [math]::Abs($v.throttle) -gt 1.01 -or
                ($s.atMs -ge $Press+120 -and ([math]::Abs($v.throttle) -gt .01 -or $v.gas))) {
                throw 'Unexpected vehicle, pedal or steering change during the coast.'
            }
            # The input bit and the physical lever have separate observations.
            # The stock automatic parking policy may hold a stationary truck.
            if ($local -and $s.atMs -ge $Release+450) {
                if ($v.parking -or $v.shown -or ($v.physicalHandbrake -gt .05 -and
                    ($v.brake -cne 'AutoHandbrake' -or $v.speed -gt .12))) {
                    throw 'Passenger brake remained applied after key-up.'
                }
                $released=if ($v.physicalHandbrake -gt .05) {'ParkedAuto'} else {'Clear'}
            }
            if ($v.gas -and !$pressed) { $presses++ }
            if ($v.gas -and $v.throttle -gt .25 -and $s.atMs -lt $Press) { $powered++ }
            $pressed=$v.gas
            if ($v.throttle -gt .25) { $fuel++; $lastThrottle=$s.atMs }
            if ($s.atMs -lt $Press) {
                if ($local -and $v.speed -ge 1 -and $v.physicalHandbrake -gt .05) {
                    throw 'Driver had a physical brake before G.'
                }
                $peak=[math]::Max($peak,$v.speed)
                if ($v.speed -ge 1 -and [math]::Abs($v.throttle) -lt .01 -and !$v.gas -and
                    $s.atMs -gt $Press-450 -and $v.physicalHandbrake -lt .05) {
                    $coasting++
                    $startSpeed=$v.speed
                }
            }
            if ($s.atMs -ge $Press -and $s.atMs -le $Release -and $v.shown -and $v.parking) {
                if ($local -and $v.physicalHandbrake -ge .5) {
                    $applied++
                    $lastApply=$s.atMs
                    # A parked AutoHandbrake observation alone cannot prove
                    # that the passenger braked the moving truck.
                    if ($v.speed -gt .12) {
                        if (!$rolling) { $applicationSpeed=$v.speed }
                        $rolling++
                    }
                    $rollingDrop=[math]::Max($rollingDrop,$applicationSpeed-$v.speed)
                }
                $drop=[math]::Max($drop,$startSpeed-$v.speed)
            }
        }
        $distance=Get-FieldDistanceM $first $car
        $endSpeed=$car.speed
        if ($local -and ($presses -ne 1 -or !$powered -or !$rolling -or $rollingDrop -lt .4 -or
            $applied -lt 2 -or $lastApply -le $lastThrottle -or !$released) -or
            $pressed -or $first.speed -gt .12 -or $endSpeed -gt .12 -or $peak -lt 1.25 -or
            $coasting -lt 1 -or $fuel -lt 2 -or $lastThrottle -gt $Press -or $drop -lt .4 -or
            $distance -lt 1 -or $distance -gt 12) {
            throw "$role missing a free coast, physical brake or slowdown. Peak $peak, coast $startSpeed, input $fuel, brake $applied, drop $drop."
        }
        $edges[$role]=@($first,$car,$spare,$idle[0])
        $result[$role]=[ordered]@{distanceM=$distance;peakMps=$peak;coastMps=$startSpeed;dropMps=$drop;
            exitMps=$endSpeed;gasFrames=$fuel;launchFrames=$launchFrames;physicalSamples=$applied;physicalEnd=$released}
        if ($local) {
            $result[$role].poweredFrames=$powered
            $result[$role].stockSamples=$stock
            $result[$role].rollingSamples=$rolling
            $result[$role].rollingDropMps=$rollingDrop
        }
    }
    # Equal lengths can describe two different trajectories. Compare the
    # actual stationary endpoints of both trucks in all three dimensions.
    for ($i=0;$i -lt 4;$i++) {
        $one=$edges[$Walker][$i]
        $two=$edges[$Driver][$i]
        $horizontal=Get-FieldDistanceM $one $two
        $vertical=$one.y-$two.y
        if ($one.id -ne $two.id -or $horizontal*$horizontal+$vertical*$vertical -gt .25*.25) {
            throw 'The two clients disagree on a parked brake endpoint.'
        }
    }
    if ([math]::Abs($result[$Walker].distanceM-$result[$Driver].distanceM) -gt .25 -or
        [math]::Abs($result[$Walker].peakMps-$result[$Driver].peakMps) -gt .6) {
        throw 'The two clients did not agree on the drive.'
    }
    return $result
}

function Start-CrewBrakeRoll([string]$Dir,[string]$Walker,[string]$Driver,$Start) {
    if ([IO.File]::ReadAllText("$Dir/brake-drive") -cne $Driver -or [IO.File]::Exists("$Dir/brake-start.json") -or
        !(Test-BrakeClearPair $Start $Walker $Driver)) { throw 'Need a fresh stationary passenger drive.' }
    Save-RescueCheckpoint $Dir 'brake-start' $Start
    Send-FieldAction $Dir $Driver drive
    $coast=Wait-FieldFact $Dir 'both seated and rolling without throttle' { param($s)
        foreach ($side in $Driver,$Walker) {
            $v=$s[$side]
            if ($v.run -cne $Start[$side].run -or $v.me -ne $Start[$side].me -or $v.pid -ne $Start[$side].pid -or
                $v.mode -cne $Start[$side].mode -or $v.current -ne $Start[$side].current -or
                $v.view.generation -ne $Start[$side].view.generation -or $v.atMs -lt $Start[$side].atMs+1650 -or
                $v.state -cne 'StateGame' -or !$v.crew -or $v.paused -or !$v.brake -or $v.brake.shown -or
                $v.brake.g -or $v.brake.parking -or $v.brake.gas -or [math]::Abs($v.brake.throttle) -gt .01 -or
                $v.brake.speed -lt 1.3 -or $v.brake.speed -gt 6 -or $v.brake.physicalHandbrake -gt .05) { return $false }
        }
        return $true
    } 3
    Save-RescueCheckpoint $Dir 'brake-coast' $coast
    return $coast
}
