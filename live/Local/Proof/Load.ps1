#Requires -Version 7.2
# Offline predicates over the actual synchronized field views. Keep the server
# chassis, owner motor and both views of the selected cable independently bound.
function Test-StockAttachment($Stock,$Plan) {
    if ($Stock.attached -ne $true -or $Stock.length -le 0 -or
        (Get-RescueDistance $Stock.socketLocal $Plan.local) -gt .2) { return $false }
    if (!$Plan.anchor) {
        return ($Stock.fixedPoint -eq $true -and $Stock.state -ceq 'AttachedToStaticObject' -and
            (Get-RescueDistance $Stock.end $Plan.end) -le .2)
    }
    # Stock portable winches store a body-local point, not the world point
    # used for a tree. Require the original network body and both projections.
    $body=$Stock.mount
    return ($Stock.fixedPoint -eq $false -and $Stock.state -ceq 'AttachedToMovableObject' -and
        $body.id -eq $Plan.anchor -and $body.kinematic -eq $true -and $body.linear -eq 0 -and $body.angular -eq 0 -and
        (Test-RescuePoint $Stock.end) -and (!$Plan.anchorLocal -or (Get-RescueDistance $Stock.end $Plan.anchorLocal) -le .01) -and
        (Get-RescueDistance $body.position $Plan.basePoint) -le .2 -and
        (Get-RescueDistance $body.world $Plan.end) -le .2)
}

function Test-CableReading($Car,$Plan) {
    $line=$Car.cable
    $stock=$Car.stock.cable
    return ($Car.id -eq $Plan.truck -and $Car.owner -eq $Plan.owner -and
        $line.attached -eq $true -and $line.generation -eq $Plan.generation -and $line.id -eq $Plan.cable -and
        (Test-StockAttachment $stock $Plan))
}

function Test-CableHold($Pair,$Plan) {
    if (!(Test-RescueClip $Pair $Plan) -or !(Test-FieldParked $Pair)) { return $false }
    $a=Get-RescueCar $Pair.Host $Plan
    $b=Get-RescueCar $Pair.Guest $Plan
    foreach ($car in $a,$b) {
        if ($car.operation.id -ne 0 -or $car.throttle -ne 0 -or $car.stock.cable.motion -cne 'Still' -or
            $car.stock.pull -ne $false -or $car.stock.extend -ne $false -or $car.stock.release -ne $false -or
            [math]::Abs($car.cable.length-$car.stock.cable.length) -gt .05) { return $false }
    }
    return ((Get-RescueDistance $a $b) -le .2 -and [math]::Abs($a.stock.cable.length-$b.stock.cable.length) -le .05)
}

function Test-ReleasedCar($Car,$Plan,[switch]$ReleaseInput) {
    return ($Car.id -eq $Plan.truck -and $Car.owner -eq $Plan.owner -and $Car.operation.id -eq 0 -and
        $Car.cable.generation -eq $Plan.generation -and $Car.cable.id -eq 0 -and $Car.cable.attached -eq $false -and
        $Car.stock.cable.attached -eq $false -and $Car.stock.cable.state -ceq 'Disabled' -and
        $Car.stock.cable.motion -ceq 'Still' -and $Car.stock.pull -eq $false -and
        $Car.stock.extend -eq $false -and $Car.stock.release -is [bool] -and
        $Car.stock.release -eq $ReleaseInput.IsPresent)
}

# During an own-truck portable drop the remote input bit can arrive one
# frame after the remote cable has already disappeared. This check applies
# only before the uninterrupted neutral interval, never inside it.
function Test-PickerDropPulse($Car,$Plan,$Role,$AgeMs,$Seen) {
    return ($Role -ceq 'Guest' -and $Plan.driver -ceq 'Host' -and $Plan.walker -ceq 'Host' -and
        $Plan.anchor -gt 0 -and !$Seen -and $AgeMs -gt 0 -and $AgeMs -le 250 -and
        (Test-ReleasedCar $Car $Plan -ReleaseInput))
}

function Test-ReleasedPair($Pair,$Plan) {
    if (!(Test-RescueWalker $Pair $Plan $false) -or !(Test-FieldParked $Pair) -or !$Pair[$Plan.driver].rig['rig-detach']) {
        return $false
    }
    foreach ($v in $Pair.Host,$Pair.Guest) {
        if (!(Test-ReleasedCar (Get-RescueCar $v $Plan) $Plan)) { return $false }
    }
    return $true
}

function Test-GuestRepeat($Previous,$View,$Plan,$Control) {
    if ($View.server -ne $false -or $Previous.samples -le 0 -or $View.samples -le $Previous.samples -or
        $View.atMs -le $Previous.atMs -or
        $View.atMs-$Previous.atMs -gt 450 -or $View.tick -ne $Previous.tick) { return $false }
    $a=Get-RescueCar $Previous $Plan
    $b=Get-RescueCar $View $Plan
    if (!$a -or !$b -or $a.Count -ne $b.Count) { return $false }
    # A client may receive a control message between observations of the
    # same Fusion tick. Every physical field must still agree exactly.
    foreach ($key in $a.Keys) {
        if ($key -ceq 'operation') { continue }
        if (!$b.Contains($key) -or ($a[$key]|ConvertTo-Json -Depth 8 -Compress) -cne
            ($b[$key]|ConvertTo-Json -Depth 8 -Compress)) { return $false }
    }
    $left=$a.operation
    $right=$b.operation
    if ($null -eq $left.id -or $null -eq $right.id) { return $false }
    if ($left.id -eq $right.id) { return ($left.cable -eq $right.cable -and $left.player -eq $right.player) }
    return ($Control -and $Control.atMs -ge $Previous.atMs -and $Control.atMs -le $View.atMs -and
        $Control.tick -eq $View.tick -and $Control.data.Grant -eq $right.id -and
        $Control.data.Operator -eq $right.player -and ($left.id -eq 0 -or $right.id -eq 0))
}

function Read-LoadInterval([string]$Dir,$Plan,[string]$Role,$Before,$After,[switch]$Detached,[switch]$PickerTransition) {
    $pulseSeen=$false
    if ($PickerTransition -and !$Detached) { throw 'Only inspect a released picker transition.' }
    $first=$Before[$Role].atMs
    $last=$After[$Role].atMs
    $previous=$null
    $fresh=$null
    $control=$null
    $retired=$null
    $ownGuest=$Plan.walker -ceq 'Guest' -and $Plan.driver -ceq 'Guest'
    if ($ownGuest) { $motor=[Collections.Generic.List[object]]::new() }
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpectedly long field trace.' }
    # The game is still writing to this stream. Use a shared reader and stop
    # at the last fully flushed sample referenced by the atomic snapshot.
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if (!$line.Contains('"action":"field"') -and !$line.Contains('"action":"control"') -and
            (!$ownGuest -or (!$line.Contains('"action":"key"') -and !$line.Contains('"action":"decision"')))) { continue }
        # Only prefilter an outer timestamp. A nested field can have its own
        # timestamp and object member order is not guaranteed.
        if ($line -match '^\{[^{}]*"atMs":(\d+)' -and [long]$Matches[1] -lt $first) { continue }
        $entry=$line | ConvertFrom-Json -AsHashtable -Depth 11
        if ($entry.atMs -lt $first) { continue }
        $s=$entry.data
        if ($ownGuest -and $entry.action -cin 'control','key','decision') {
            if ($entry.pid -ne $Plan.pids[$Role] -or $entry.run -cne $Plan.run -or $entry.owner -ne $Plan.people[$Role]) {
                throw "Wrong $Role motor event source."
            }
            $motor.Add($entry)
            if ($entry.action -cne 'control') { continue }
        }
        if ($entry.action -ceq 'control') {
            if ($s.Truck.NetworkId -eq $Plan.truck -and $s.Truck.Generation -eq $Plan.generation -and
                $s.Cable -eq $Plan.cable -and $entry.pid -eq $Plan.pids[$Role] -and $entry.run -ceq $Plan.run) {
                $control=$entry
                # A Guest operating its own motor stops locally before the host
                # echoes the retirement. Never restart the local release clock.
                if ($s.Grant -eq 0 -and $s.Operator -eq 0 -and !($ownGuest -and $Role -eq 'Guest' -and $retired)) {
                    $retired=$entry
                }
            }
            continue
        }
        if ($s.atMs -lt $first) { continue }
        $car=Get-RescueCar $s $Plan
        if ($s.expiredWinchNotice -isnot [bool] -or $s.expiredWinchNotice) {
            throw "Missing or incorrect $Role winch status on the HUD."
        }
        if ($Plan.focusedWalker -and !(Test-RescueFocusSample $s $Plan $Role $previous)) {
            throw "Foreground, gameplay input or background driver relay changed on $Role."
        }
        if ($s.atMs -gt $last -or $s.run -cne $Plan.run -or $s.run -cne $entry.run -or
            $s.me -ne $Plan.people[$Role] -or $s.pid -ne $Plan.pids[$Role] -or $s.pid -ne $entry.pid -or
            $entry.owner -ne $s.me -or $entry.tick -ne $s.tick -or !$s.crew -or !$s.running -or !$s.both -or
            $s.server -ne ($Role -ceq 'Host') -or $car.local -ne ($Role -ceq $Plan.driver) -or
            ($s.server -and $car.kinematic -ne $false) -or $s.state -cne 'StateGame' -or
            ($previous -and ($s.tick -lt $previous.tick -or $s.atMs -le $previous.atMs -or
                $s.atMs-$fresh.atMs -gt 450)) -or (!$previous -and $s.atMs -ne $first)) {
            throw "Missing or mismatched $Role cable samples."
        }
        $pulse=$PickerTransition -and (Test-PickerDropPulse $car $Plan $Role ($s.atMs-$first) $pulseSeen)
        if ($pulse) { $pulseSeen=$true }
        $valid=if ($Detached) { Test-ReleasedCar $car $Plan -ReleaseInput:$pulse } else { Test-CableReading $car $Plan }
        if (!$valid -or ($Plan.anchor -and !(Test-AnchorRegistry $s $Plan)) -or
            $car.throttle -ne 0 -or $car.stock.release -ne $pulse -or $car.stock.cable.slipping -ne $false -or
            ($car.operation.id -and ($car.operation.cable -ne $Plan.cable -or $car.operation.player -ne $Plan.people[$Plan.walker]))) {
            throw "Cable, operator, or engine changed on $Role."
        }
        $repeat=$previous -and $s.tick -eq $previous.tick
        if ($repeat -and ($Role -cne 'Guest' -or !(Test-GuestRepeat $previous $s $Plan $control))) {
            throw "Conflicting repeated $Role cable tick."
        }
        if (!$repeat) { $fresh=$s }
        $control=$null
        $previous=$s
        $car=$car.Clone()
        $car.repeated=$repeat
        $car.atMs=$s.atMs
        $car.tick=$s.tick
        $car.stopMs=$retired.atMs
        $car.stopTick=$retired.tick
        if ($ownGuest -and $s.atMs -eq $last) { $car.motor=$motor.ToArray() }
        $car
        if ($s.atMs -eq $last) { return }
    }
    throw "Missing final $Role field sample."
}

function Test-RescueFocusSample($View,$Plan,[string]$Role,$Previous) {
    if ($Role -eq $Plan.walker) {
        return ($View.focus -eq $true -and $View.paused -eq $false -and $View.mode -ceq 'Walking' -and
            $View.inputMap -ceq 'UIWithCameraZoomAndOrbit' -and
            $View.nativeTopMap -is [string] -and $View.nativeTopMap -ceq 'UIWithCameraZoomAndOrbit' -and
            $View.orbitMapActive -is [bool] -and $View.orbitMapActive)
    }
    return ($View.focus -eq $false -and $View.paused -eq $true -and $View.relaying -eq $true -and
        $View.mode -ceq 'Driving' -and $View.inputMap -ceq 'No focus' -and $View.samples -gt 0 -and
        (!$Previous -or $View.samples -gt $Previous.samples))
}

function Measure-Release($Rows,[string]$Direction,[long]$TransitMs=0) {
    $hold=$null
    $latest=$null
    $retirement=$null
    foreach ($row in $Rows) {
        if (!$row.repeated) { $latest=$row }
        if (!$row.stopMs) {
            if ($retirement) { throw 'Lost the control retirement.' }
            continue
        }
        if (!$retirement) { $retirement=$row }
        if ($row.stopMs -ne $retirement.stopMs -or $row.stopMs -gt $row.atMs -or !$row.stopTick -or
            $row.stopTick -gt $row.tick -or $row.operation.id -ne 0 -or $row.stock.pull -isnot [bool] -or
            $row.stock.extend -isnot [bool] -or $row.stock.release -ne $false -or
            ($row.stock.pull -and $Direction -cne 'Pulling') -or ($row.stock.extend -and $Direction -cne 'Extending')) {
            throw 'Changed retirement or contradictory driver input.'
        }
        $c=$row.stock.cable
        $neutral=!$row.stock.pull -and !$row.stock.extend -and $c.motion -ceq 'Still' -and !$c.stalled
        if ($hold) {
            if (!$neutral -or [math]::Abs($c.length-$hold.stock.cable.length) -gt .02) {
                throw 'Motion resumed after neutral.'
            }
        } elseif ($row.atMs-$row.stopMs -gt 400+$TransitMs -or
            $row.tick-$row.stopTick -gt 25+[math]::Ceiling($TransitMs/20)) {
            # 400 ms receiver deadline at 50 Hz plus one sampled callback tick window.
            throw 'Motor did not settle within the release deadline.'
        } elseif ($neutral -and !$row.repeated) { $hold=$row }
    }
    if (!$hold -or $latest.atMs-$hold.atMs -lt 250 -or $latest.tick -le $hold.tick) {
        throw 'No stable neutral interval after release.'
    }
    return $hold
}

# NetworkModule.LocalIntent retires the guest's own stroke at key-up.
# Both peers must then record the host's matching Stop for that exact grant.
function Measure-GuestStop($HostRows,$GuestRows,$Plan,[string]$Direction) {
    $expected=if ($Direction -ceq 'Pulling') { 'ReelIn' } else { 'PayOut' }
    $who=$Plan.people.Guest
    $grant=0
    $startSequence=$stopSequence=0
    foreach ($side in 'Host','Guest') {
        $guest=$side -eq 'Guest'
        $rows=if ($guest) { $GuestRows } else { $HostRows }
        $events=$rows[-1].motor
        $control=@($events | Where-Object action -ceq 'control')
        $keys=@($events | Where-Object action -ceq 'key')
        $decisions=@($events | Where-Object { $_.action -ceq 'decision' -and
            ($_.data.Accepted -or $_.data.action -cin 'ReelIn','PayOut','Stop') })
        if ($control.Count -ne 2+[int]$guest -or $decisions.Count -lt 2 -or
            $control[0].data.Grant -le 0 -or $control[0].data.Operator -ne $who -or
            ($grant -and $control[0].data.Grant -ne $grant) -or $keys.Count -ne 2*[int]$guest) {
            throw "Missing or conflicting $side stroke."
        }
        $grant=$control[0].data.Grant
        foreach ($event in $control) {
            $c=$event.data
            if ($c.Truck.NetworkId -ne $Plan.truck -or $c.Truck.Generation -ne $Plan.generation -or
                $c.Cable -ne $Plan.cable -or ($event -ne $control[0] -and ($c.Grant -ne 0 -or $c.Operator -ne 0))) {
                throw "Changed $side control identity."
            }
        }
        $sequence=0
        for ($i=0; $i -lt $decisions.Count; $i++) {
            $d=$decisions[$i].data
            $action=if ($i -eq $decisions.Count-1) { 'Stop' } else { $expected }
            if ($d.Accepted -isnot [bool] -or !$d.Accepted -or $d.action -cne $action -or $d.Sender -ne $who -or
                $d.truck -ne $Plan.truck -or $d.generation -ne $Plan.generation -or $d.Cable -ne $Plan.cable -or
                $d.Sequence -le $sequence -or $d.Ref -ne $(if ($i) { $grant } else { 0 })) {
                throw "Wrong $side winch decision."
            }
            $sequence=$d.Sequence
        }
        $active=@($rows | Where-Object { $_.operation.id })
        if (!$active.Count -or $control[0].atMs -gt $active[0].atMs -or
            $decisions[-1].atMs -lt $control[-1].atMs -or $decisions[-1].atMs -gt $rows[-1].atMs -or
            ($guest -and ($startSequence -ne $decisions[0].data.Sequence -or $stopSequence -ne $sequence))) {
            throw "Unconfirmed $side stop."
        }
        foreach ($row in $active) {
            if ($row.operation.id -ne $grant -or $row.stopMs -or $row.stock.cable.motion -cnotin 'Still',$Direction -or
                ($row.stock.pull -and $expected -cne 'ReelIn') -or ($row.stock.extend -and $expected -cne 'PayOut')) {
                throw "Conflicting $side winch operation."
            }
        }
        if (!$guest) {
            $startSequence=$decisions[0].data.Sequence
            $stopSequence=$sequence
            $server=$control[1].atMs
            $accepted=$decisions[-1].atMs
            continue
        }
        $up=$keys[1].atMs
        $local=$control[1].atMs
        $echo=$control[2].atMs
        $confirmed=$decisions[-1].atMs
        if ($keys[0].data.key -cne $expected -or $keys[1].data.key -cne $expected -or
            $keys[0].data.Held -isnot [bool] -or $keys[1].data.Held -isnot [bool] -or
            !$keys[0].data.Held -or $keys[1].data.Held -or
            $keys[0].atMs -gt $control[0].atMs -or $control[0].atMs -ge $up -or
            $up -gt $local -or $local -gt $server -or $server-$up -gt 400 -or
            $server -gt $echo -or $echo-$server -gt 400 -or $accepted -gt $confirmed -or
            $confirmed-$up -gt 800) { throw 'Missing or late confirmation of guest release.' }
    }
    return @{keyUp=$up;keyToHostMs=$server-$up;transitMs=$echo-$server;confirmationMs=$confirmed-$up;stopSequence=$stopSequence}
}

function Measure-LoadedStroke($Rows,$Plan,[string]$Direction,[double]$Drift,$DriverRows=$null) {
    if ($Rows.Count -lt 5) { throw 'Too few observed cable samples.' }
    $start=$Rows[0]
    $finish=$Rows[-1]
    $inward=$Direction -ceq 'Pulling'
    $lengthChange=$start.stock.cable.length-$finish.stock.cable.length
    $distance=(Get-RescueDistance $start $Plan.end)-(Get-RescueDistance $finish $Plan.end)
    $peak=0.0
    $loaded=0
    $stalled=0
    $resumeBelow=$null
    $operation=0
    $transit=0
    $guestStop=$null
    if ($Plan.walker -ceq 'Guest' -and $Plan.driver -ceq 'Guest') {
        $guestStop=Measure-GuestStop $Rows $DriverRows $Plan $Direction
        $driverHold=Measure-Release $DriverRows $Direction
        if ($driverHold.atMs-$guestStop.keyUp -gt 400) { throw 'Guest motor continued after key release.' }
    } elseif ($DriverRows) {
        # When the client drives, the host operator and the driver receive
        # neutral on different ticks. Bound receiver response from its own
        # retirement and allow only the observed transit on the host.
        $driverHold=Measure-Release $DriverRows $Direction
        $serverStop=$Rows | Where-Object stopMs -gt 0 | Select-Object -First 1
        $transit=$driverHold.stopMs-$serverStop.stopMs
        if ($transit -lt 0 -or $transit -gt 800) { throw 'Release did not reach the driver within two motor deadlines.' }
    }
    $hold=Measure-Release $Rows $Direction $transit
    $released=$false
    foreach ($row in $Rows) {
        $c=$row.stock.cable
        if (!(Test-CableReading $row $Plan) -or $row.throttle -ne 0 -or $row.kinematic -ne $false -or
            $c.motion -cnotin 'Still',$Direction -or $c.stalled -isnot [bool] -or $c.slipping -ne $false) {
            throw 'Conflicting server input, body, endpoint, or motor state.'
        }
        if ($operation -and $row.operation.id -eq 0) {
            $released=$true
            if (!$row.stopMs) { throw 'No matching operation retirement.' }
        }
        if ($row.operation.id -gt 0) {
            if ($released -or $row.stopMs) { throw 'Retired operation restarted.' }
            if (($operation -and $operation -ne $row.operation.id) -or $row.operation.cable -ne $Plan.cable -or
                $row.operation.player -ne $Plan.people[$Plan.walker]) { throw 'Wrong operator or multiple operations.' }
            $operation=$row.operation.id
        }
        # A stock stall may outlast the release by a few frames. Exclude it
        # from productive samples and require renewed load at a shorter length.
        if ($c.stalled) {
            if (!$inward -or $c.motion -cne 'Pulling' -or !$operation) {
                throw 'Stall outside an active pull.'
            }
            $stalled++
            if ($null -eq $resumeBelow -or $c.length -lt $resumeBelow) { $resumeBelow=$c.length }
            continue
        }
        $taut=$c.taut -eq $true -and $c.tension -gt 0 -and $c.normalized -gt 0
        if ($null -ne $resumeBelow -and $taut -and $c.length -lt $resumeBelow) { $resumeBelow=$null }
        if (!$row.repeated -and $c.motion -ceq $Direction -and $row.operation.id -gt 0 -and (!$inward -or $taut)) {
            $loaded++
            $peak=[math]::Max($peak,[double]$c.tension)
        }
    }
    if (!$operation -or $null -ne $resumeBelow -or $loaded -lt 2 -or $start.operation.id -ne 0 -or $finish.operation.id -ne 0 -or
        $start.stock.cable.motion -cne 'Still' -or $finish.stock.cable.motion -cne 'Still' -or
        ($inward -and ($lengthChange -lt .02 -or $distance -lt [math]::Max(.1,$Drift+.05))) -or
        (!$inward -and $lengthChange -gt -.02)) { throw "Missing $Direction motion, load, release or displacement." }
    $result=[ordered]@{direction=$Direction; operation=$operation; activeSamples=$loaded; peakTension=$peak; stalledSamples=$stalled
        transitMs=$transit; driverSettleMs=if ($DriverRows) { $driverHold.atMs-$driverHold.stopMs } else { $hold.atMs-$hold.stopMs }
        settleMs=$hold.atMs-$hold.stopMs; settleTicks=$hold.tick-$hold.stopTick; heldMs=$finish.atMs-$hold.atMs
        fromM=$start.stock.cable.length; toM=$finish.stock.cable.length; towardAnchorM=[math]::Round($distance,4)}
    if ($guestStop) {
        foreach ($key in 'keyToHostMs','transitMs','confirmationMs','stopSequence') { $result[$key]=$guestStop[$key] }
    }
    return $result
}

function Invoke-LoadedWinch([string]$Dir,$Plan) {
    $driver=$Plan.driver
    $walker=$Plan.walker
    $control=Wait-FieldFact $Dir 'stationary attached control' { param($s) Test-CableHold $s $Plan }
    $before=Wait-FieldFact $Dir 'still before pull' { param($s)
        $s.Host.atMs -gt $control.Host.atMs+1250 -and (Test-CableHold $s $Plan)
    }
    Save-RescueCheckpoint $Dir 'control' $before
    $drift=0.0
    foreach ($role in 'Host','Guest') {
        $rows=@(Read-LoadInterval $Dir $Plan $role $control $before)
        foreach ($row in $rows) {
            if ($row.operation.id -ne 0 -or $row.stock.cable.motion -cne 'Still' -or
                [math]::Abs($row.stock.cable.length-$rows[0].stock.cable.length) -gt .02) {
                throw 'Motor moved during control.'
            }
            $drift=[math]::Max($drift,(Get-RescueDistance $row $rows[0]))
        }
    }
    if ($drift -gt .05) { throw 'Parked vehicle drift exceeded 5 cm.' }
    $summary=[ordered]@{ controlDriftM=$drift }
    foreach ($step in 'reel','payout') {
        $direction=if ($step -eq 'reel') { 'Pulling' } else { 'Extending' }
        $marker=if ($step -eq 'reel') { 'rig-reel-in' } else { 'rig-pay-out' }
        $action=if ($Plan.directUse -and $step -eq 'payout') { 'pay' } else { $step }
        Send-FieldAction $Dir $walker $action
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $after=Wait-FieldFact $Dir "$step and neutral hold" { param($s)
            $s.Host.atMs -gt $released+900 -and $s.Guest.atMs -gt $released+900 -and
                $s[$driver].rig[$marker] -and $s[$driver].rig['rig-remote-control'] -and
                $s[$driver].rig['rig-stop'] -and (Test-CableHold $s $Plan)
        } 12
        Save-RescueCheckpoint $Dir $step $after
        $server=@(Read-LoadInterval $Dir $Plan Host $before $after)
        $peer=@(Read-LoadInterval $Dir $Plan Guest $before $after)
        $ownerSamples=if ($driver -eq 'Guest') { $peer }
        $summary[$step]=Measure-LoadedStroke $server $Plan $direction $drift $ownerSamples
        $peerIds=@($peer | Where-Object { $_.operation.id -gt 0 } | ForEach-Object { $_.operation.id } | Sort-Object -Unique)
        if ($peerIds.Count -ne 1 -or $peerIds[0] -ne $summary[$step].operation) { throw 'Peer operation identity diverged.' }
        if ([math]::Abs($summary[$step].toM-$peer[-1].stock.cable.length) -gt .05 -or
            !(Test-FieldStill $before $after $Plan.people[$walker])) { throw 'Peer cable or parked vehicle diverged.' }
        $before=$after
    }
    if ($summary.reel.operation -eq $summary.payout.operation) { throw 'Cable operation reused.' }
    if ($Plan.directUse) { Send-FieldAction $Dir $walker drop }
    else { Send-FieldAction $Dir $walker detach }
    $firstClear=Wait-FieldFact $Dir 'released physical cable in both games' { param($s) Test-ReleasedPair $s $Plan }
    # A client can predict release for a single tick while the authoritative
    # vehicle stays attached. Inspect every sample through network settling.
    $detached=Wait-FieldFact $Dir 'sustained physical release in both games' { param($s)
        $s.Host.atMs-$firstClear.Host.atMs -ge 1000 -and $s.Guest.atMs-$firstClear.Guest.atMs -ge 1000 -and
            (Test-ReleasedPair $s $Plan)
    }
    $summary.releaseSamples=[ordered]@{}
    foreach ($role in 'Host','Guest') {
        $clear=@(Read-LoadInterval $Dir $Plan $role $firstClear $detached -Detached | Where-Object { !$_.repeated })
        if ($clear.Count -lt 5 -or $clear[-1].tick-$clear[0].tick -lt 25 -or $clear[-1].atMs-$clear[0].atMs -lt 1000) {
            throw "Stale $role detach."
        }
        $summary.releaseSamples[$role]=$clear.Count
    }
    Save-RescueCheckpoint $Dir 'detached' $detached
    $summary.detached=$true
    return $summary
}
