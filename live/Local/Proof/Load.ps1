#Requires -Version 7.2
# Offline predicates over the actual synchronized field views. Keep the server
# chassis, owner motor and both views of the selected cable independently bound.
function Test-CableReading($Car,$Plan) {
    $line=$Car.cable
    $stock=$Car.stock.cable
    return ($Car.id -eq $Plan.truck -and $Car.owner -eq $Plan.owner -and
        $line.attached -eq $true -and $line.generation -eq $Plan.generation -and $line.id -eq $Plan.cable -and
        $stock.attached -eq $true -and $stock.fixedPoint -eq $true -and $stock.state -ceq 'AttachedToStaticObject' -and
        $stock.length -gt 0 -and (Get-RescueDistance $stock.end $Plan.end) -le .2 -and
        (Get-RescueDistance $stock.socketLocal $Plan.local) -le .2)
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

function Read-LoadInterval([string]$Dir,$Plan,[string]$Role,$Before,$After) {
    $first=$Before[$Role].atMs
    $last=$After[$Role].atMs
    $previous=$null
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpectedly long field trace.' }
    # The game is still writing to this stream. Use a shared reader and stop
    # at the last fully flushed sample referenced by the atomic snapshot.
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if (!$line.Contains('"action":"field"') -or $line -notmatch '"atMs":(\d+)') { continue }
        if ([long]$Matches[1] -lt $first) { continue }
        $entry=$line | ConvertFrom-Json -AsHashtable -Depth 11
        $s=$entry.data
        if ($s.atMs -lt $first) { continue }
        $car=Get-RescueCar $s $Plan
        if ($Plan.focusedWalker -and !(Test-RescueFocusSample $s $Plan $Role $previous)) {
            throw "Foreground, gameplay input or background driver relay changed on $Role."
        }
        if ($s.atMs -gt $last -or $s.run -cne $Plan.run -or $s.run -cne $entry.run -or
            $s.me -ne $Plan.people[$Role] -or $s.pid -ne $Plan.pids[$Role] -or $s.pid -ne $entry.pid -or
            $entry.owner -ne $s.me -or $entry.tick -ne $s.tick -or !$s.crew -or !$s.running -or !$s.both -or
            $s.server -ne ($Role -ceq 'Host') -or $car.local -ne ($Role -ceq $Plan.driver) -or
            ($s.server -and $car.kinematic -ne $false) -or $s.state -cne 'StateGame' -or
            ($previous -and ($s.tick -le $previous.tick -or $s.atMs -le $previous.atMs -or
                $s.atMs-$previous.atMs -gt 450)) -or (!$previous -and $s.atMs -ne $first)) {
            throw "Missing or mismatched $Role cable samples."
        }
        if (!(Test-CableReading $car $Plan) -or ($Plan.anchor -and !(Test-AnchorRegistry $s $Plan)) -or
            $car.throttle -ne 0 -or $car.stock.release -ne $false -or
            ($car.operation.id -and ($car.operation.cable -ne $Plan.cable -or $car.operation.player -ne $Plan.people[$Plan.walker]))) {
            throw "Cable, operator, or engine changed on $Role."
        }
        $previous=$s
        $car
        if ($s.atMs -eq $last) { return }
    }
    throw "Missing final $Role field sample."
}

function Test-RescueFocusSample($View,$Plan,[string]$Role,$Previous) {
    if ($Role -eq $Plan.walker) {
        return ($View.focus -eq $true -and $View.paused -eq $false -and $View.mode -ceq 'Walking' -and
            $View.inputMap -ceq 'UIWithCameraZoomAndOrbit')
    }
    return ($View.focus -eq $false -and $View.paused -eq $true -and $View.relaying -eq $true -and
        $View.mode -ceq 'Driving' -and $View.inputMap -ceq 'No focus' -and $View.samples -gt 0 -and
        (!$Previous -or $View.samples -gt $Previous.samples))
}

function Measure-LoadedStroke($Rows,$Plan,[string]$Direction,[double]$Drift) {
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
    foreach ($row in $Rows) {
        $c=$row.stock.cable
        if (!(Test-CableReading $row $Plan) -or $row.throttle -ne 0 -or $row.kinematic -ne $false -or
            $c.motion -cnotin 'Still',$Direction -or $c.stalled -isnot [bool] -or $c.slipping -ne $false) {
            throw 'Conflicting server input, body, endpoint, or motor state.'
        }
        if ($row.operation.id -gt 0) {
            if (($operation -and $operation -ne $row.operation.id) -or $row.operation.cable -ne $Plan.cable -or
                $row.operation.player -ne $Plan.people[$Plan.walker]) { throw 'Wrong operator or multiple operations.' }
            $operation=$row.operation.id
        }
        # The stock motor may briefly stall under load. Count no work while
        # stalled. Require a later taut, shorter sample in that same stroke.
        if ($c.stalled) {
            if (!$inward -or $c.motion -cne 'Pulling' -or $row.operation.id -le 0) {
                throw 'Stall outside an active pull.'
            }
            $stalled++
            $resumeBelow=$c.length
            continue
        }
        if ($c.motion -ceq $Direction -and $row.operation.id -gt 0 -and
            (!$inward -or ($c.taut -eq $true -and $c.tension -gt 0 -and $c.normalized -gt 0))) {
            if ($null -ne $resumeBelow -and $c.length -lt $resumeBelow) { $resumeBelow=$null }
            $loaded++
            $peak=[math]::Max($peak,[double]$c.tension)
        }
    }
    if (!$operation -or $null -ne $resumeBelow -or $loaded -lt 2 -or $start.operation.id -ne 0 -or $finish.operation.id -ne 0 -or
        $start.stock.cable.motion -cne 'Still' -or $finish.stock.cable.motion -cne 'Still' -or
        ($inward -and ($lengthChange -lt .02 -or $distance -lt [math]::Max(.1,$Drift+.05))) -or
        (!$inward -and $lengthChange -gt -.02)) { throw "Missing $Direction motion, load, release or displacement." }
    return [ordered]@{direction=$Direction; operation=$operation; activeSamples=$loaded; peakTension=$peak; stalledSamples=$stalled
        fromM=$start.stock.cable.length; toM=$finish.stock.cable.length; towardAnchorM=[math]::Round($distance,4)}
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
        Send-FieldAction $Dir $walker $step
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $after=Wait-FieldFact $Dir "$step and neutral hold" { param($s)
            $s.Host.atMs -gt $released+900 -and $s.Guest.atMs -gt $released+900 -and
                $s[$driver].rig[$marker] -and $s[$driver].rig['rig-remote-control'] -and
                $s[$driver].rig['rig-stop'] -and (Test-CableHold $s $Plan)
        } 12
        Save-RescueCheckpoint $Dir $step $after
        $server=@(Read-LoadInterval $Dir $Plan Host $before $after)
        $peer=@(Read-LoadInterval $Dir $Plan Guest $before $after)
        $summary[$step]=Measure-LoadedStroke $server $Plan $direction $drift
        if ([math]::Abs($summary[$step].toM-$peer[-1].stock.cable.length) -gt .05 -or
            !(Test-FieldStill $before $after $Plan.people[$walker])) { throw 'Peer cable or parked vehicle diverged.' }
        $before=$after
    }
    if ($summary.reel.operation -eq $summary.payout.operation) { throw 'Cable operation reused.' }
    Send-FieldAction $Dir $walker detach
    $detached=Wait-FieldFact $Dir 'released physical cable in both games' { param($s)
        if (!(Test-RescueWalker $s $Plan $false) -or !(Test-FieldParked $s) -or !$s[$driver].rig['rig-detach']) { return $false }
        foreach ($view in $s.Host,$s.Guest) {
            $car=Get-RescueCar $view $Plan
            if ($car.operation.id -ne 0 -or $car.cable.id -ne 0 -or $car.cable.attached -ne $false -or
                $car.stock.cable.attached -ne $false -or $car.stock.cable.motion -cne 'Still') { return $false }
        }
        return $true
    }
    Save-RescueCheckpoint $Dir 'detached' $detached
    $summary.detached=$true
    return $summary
}
