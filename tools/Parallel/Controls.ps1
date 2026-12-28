#Requires -Version 7.2
# Verify one fresh, fully closed run and return only the measured outcomes.
# The raw input, screenshots, paths and private identities stay on the test PC.
function Get-CrewControlProof($Field,[string]$Revision,[string]$FixtureHash,
        [ValidateSet('Host','Guest')][string]$Driver,[ValidateSet('Full','Picker')][string]$Trial,[switch]$RequireStance) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $walker=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $c=$Field.controls
    $portable=$Trial -ceq 'Picker'
    Assert-CrewEquipment $Field.hands (!$portable)
    $owner=if ($portable) { $walker } else { $Driver }
    $truck=if ($portable) { $c.home } else { $c.truck }
    $kind=if ($portable) { 'Portable' } else { 'Tree' }
    $placement=if ($portable) { 'PASS' } else { 'UNRUN' }
    function Require-ControlMeasures([object[]]$Values) {
        foreach ($v in $Values) {
            if ($v -isnot [ValueType] -or $v -is [bool] -or ![double]::IsFinite($v)) {
                throw 'Missing or invalid control measurement.'
            }
        }
    }
    Require-ControlMeasures @($c.home,$c.truck,$Field.seconds)
    if ($c.status -cne 'PASS' -or $c.trial -cne $Trial -or $c.driver -cne $Driver -or $c.walker -cne $walker -or
        $c.online -cne 'UNRUN' -or $c.home -le 0 -or $c.truck -le 0 -or $c.truck -eq $c.home -or $Field.seconds -le 0) {
        throw 'Wrong driver assignment or incomplete controls route.'
    }
    $w=$c.winch
    Require-ControlMeasures @($w.truck,$w.cable,$w.socket,$w.objectId,$w.sequence,$w.distanceM,$w.handM)
    if ($w.status -cne 'PASS' -or $w.operator -cne $walker -or $w.driver -cne $owner -or
        $w.truck -ne $truck -or $w.kind -cne $kind -or $w.online -cne 'UNRUN' -or $w.cancel -cne 'PASS' -or
        $w.placement -cne $placement -or $w.distanceM -le 0 -or $w.handM -le 1.5 -or $w.sequence -le 0 -or
        $w.cable -le 0 -or $w.socket -le 0 -or $w.objectId -lt 0 -or ($w.objectId -gt 0) -ne $portable) {
        throw 'Missing Q cancellation, native selection or attachment outside hand reach.'
    }
    $load=$w.loadedWinch
    $pull=$load.reel
    $pay=$load.pay
    Require-ControlMeasures @($load.releaseSamples.Host,$load.releaseSamples.Guest,$load.controlDriftM,$pull.peakTension,$pull.towardAnchorM)
    # A guest operating its own truck stops locally first. A later host
    # confirmation must refer to the same request without restarting the clock.
    $localGuest=$portable -and $owner -ceq 'Guest'
    foreach ($stroke in $pull,$pay) {
        Require-ControlMeasures @($stroke.operation,$stroke.fromM,$stroke.toM,$stroke.activeSamples,
            $stroke.heldMs,$stroke.transitMs,$stroke.driverSettleMs,$stroke.settleMs,$stroke.settleTicks)
        if ($stroke.operation -le 0 -or $stroke.fromM -le 0 -or $stroke.toM -le 0 -or $stroke.activeSamples -lt 2 -or
            $stroke.heldMs -lt 250 -or $stroke.transitMs -notin (0..800) -or $stroke.driverSettleMs -notin (0..400) -or
            $stroke.settleMs -lt 0 -or $stroke.settleMs -gt 400+$stroke.transitMs -or $stroke.settleTicks -lt 0 -or
            $stroke.settleTicks -gt 25+[math]::Ceiling($stroke.transitMs/20)) { throw 'Missing active stroke or late release.' }
        if ($localGuest) {
            foreach ($n in $stroke.keyToHostMs,$stroke.transitMs,$stroke.confirmationMs,$stroke.stopSequence,
                     $stroke.driverSettleMs,$stroke.settleMs,$stroke.settleTicks) {
                if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0) { throw 'Invalid local stop evidence.' }
            }
            if ($stroke.stopSequence -eq 0 -or $stroke.keyToHostMs -gt 400 -or $stroke.transitMs -gt 400 -or
                $stroke.confirmationMs -lt $stroke.keyToHostMs+$stroke.transitMs -or $stroke.confirmationMs -gt 800 -or
                $stroke.settleMs -gt 400 -or $stroke.settleTicks -gt 25) { throw 'Late or unconfirmed local stop.' }
        }
    }
    if ($localGuest -and $pay.stopSequence -le $pull.stopSequence) { throw 'Reused or stale release.' }
    if ($load.detached -isnot [bool] -or !$load.detached -or $load.releaseSamples.Host -lt 5 -or $load.releaseSamples.Guest -lt 5 -or
        $load.controlDriftM -lt 0 -or $load.controlDriftM -gt .05 -or $pull.operation -eq $pay.operation -or
        $pull.direction -cne 'Pulling' -or $pay.direction -cne 'Extending' -or $pull.peakTension -le 0 -or
        $pull.towardAnchorM -lt [math]::Max(.1,$load.controlDriftM+.05) -or $pull.fromM-$pull.toM -lt .02 -or
        $pay.toM-$pay.fromM -lt .02 -or [math]::Abs($pull.toM-$pay.fromM) -gt .05) {
        throw 'Cable movement, loaded pull or sustained release missing.'
    }
    $summary=[ordered]@{seconds=$Field.seconds;operator=$walker;winch=$owner;point=$kind
        handM=[math]::Round($w.handM,2);pullM=[math]::Round($pull.fromM-$pull.toM,3)
        payM=[math]::Round($pay.toM-$pay.fromM,3);driverStopMs=[math]::Max($pull.driverSettleMs,$pay.driverSettleMs)}
    if ($portable) { return $summary }

    $m=$c.walk.motion
    if ($RequireStance) {
        $stance=$c.walk.stance
        Require-ControlMeasures @($stance.lowM,$stance.upM)
        if ($stance.status -cne 'PASS' -or $stance.peer -cne $Driver -or
            [math]::Abs($stance.lowM-1.27) -gt .005 -or [math]::Abs($stance.upM-1.82) -gt .005) {
            throw 'Missing confirmation of controller height and peer crouch.'
        }
    }
    Require-ControlMeasures @($m.walkM,$m.sprintM,$m.jumpHeightM,$m.heldMs,$m.airborneSamples,$m.flightMs,
        $m.samples,$m.yawDriftDeg,$m.peer.samples,$m.peer.travelM,$m.peer.riseM,$c.walk.turns.travel)
    if ($c.walk.status -cne 'PASS' -or $c.walk.actor -cne $walker -or $c.walk.observer -cne $Driver -or
        $m.samples -lt 18 -or $m.peer.samples -lt 18 -or $m.peer.travelM -lt 1.5 -or $m.peer.riseM -lt .5 -or
        $m.peer.riseM -gt 1.2 -or $m.walkM -lt .18 -or $m.sprintM -lt .55 -or $m.jumpHeightM -lt .7 -or
        $m.jumpHeightM -gt 1.02 -or $m.heldMs -lt 900 -or $m.airborneSamples -lt 5 -or $m.flightMs -lt 440 -or
        $m.flightMs -gt 820 -or $m.yawDriftDeg -lt 0 -or $m.yawDriftDeg -gt 2 -or
        $c.walk.turns.travel -lt .35 -or $c.walk.turns.durationMs -lt 5000) { throw 'Missing rendered movement proof.' }

    $skin=$m.character
    Require-ControlMeasures @($skin.samples,$skin.vertices,$skin.faces,$skin.skinBakes,$skin.strideMm,
        $skin.wristMm,$skin.maxGloveMm,$skin.maxBootMm,$skin.maxDriftMm)
    if ($skin.samples -ne $m.samples -or $skin.skinBakes -ne 4 -or $skin.strideMm -lt 180 -or
        $skin.wristMm -lt 70 -or $skin.maxBootMm -gt 5 -or $skin.maxGloveMm -gt 10 -or
        $skin.maxDriftMm -gt 3 -or $skin.vertices -le 8000 -or $skin.vertices -ge 22000 -or
        $skin.faces -le 12000 -or $skin.faces -ge 30000) { throw 'Missing or inconsistent character measurements.' }
    $summary.character=$skin
    $captures=[Collections.Generic.HashSet[string]]::new()
    function Confirm-ControlFrame($Frame,$Role,$Step,$TruckId,$Seat) {
        Require-ControlMeasures @($Frame.frames,$Frame.durationMs,$Frame.firstMs,$Frame.lastMs,$Frame.maxYawDrift,
            $Frame.truck,$Frame.generation,$Frame.seat,$Frame.yaw,$Frame.pitch)
        $mode=if ($Seat -eq 0) { 'Driving' } elseif ($Seat -eq 1) { 'Riding' } else { 'Walking' }
        if ($Frame.step -cne $Step -or $Frame.role -cne $Role -or $Frame.scene -cne 'Parked' -or $Frame.mode -cne $mode -or
            $Frame.truck -ne $TruckId -or $Frame.seat -ne $Seat -or $Frame.generation -le 0 -or $Frame.frames -lt 4 -or
            $Frame.durationMs -lt 750 -or $Frame.lastMs-$Frame.firstMs -ne $Frame.durationMs -or
            $Frame.picture -cnotmatch ('^'+$Role+'\.view\.[0-9a-f]{32}\.png$') -or !$captures.Add($Frame.picture) -or
            ($Step -cin 'Eye','Follow','Walking' -and ($Frame.maxYawDrift -lt 0 -or $Frame.maxYawDrift -gt 2))) {
            throw "Missing or mismatched rendered $Role $Step."
        }
    }
    Confirm-ControlFrame $c.hood $walker Driver $c.home 0
    Confirm-ControlFrame $c.walk.eye $walker Eye $c.home -1
    Confirm-ControlFrame $c.walk.follow $walker Follow $c.home -1
    Confirm-ControlFrame $c.walk.turns $walker Walking $c.home -1
    foreach ($which in 'board','hook','ride') {
        $a=$c.$which
        $expected=if ($which -eq 'board') { $c.home } else { $c.truck }
        $target=if ($which -eq 'board') { $walker } else { $Driver }
        $next=if ($which -eq 'board') { 'Driving' } elseif ($which -eq 'ride') { 'Riding' } else { 'Walking' }
        Require-ControlMeasures @($a.truck,$a.aim.aimError,$a.socket,$a.seat,$a.generation)
        if ($a.driver -cne $target -or $a.walker -cne $walker -or $a.mode -cne $next -or $a.truck -ne $expected -or
            $a.prompt -cnotmatch '^E +\S' -or $a.aim.aimError -lt 0 -or $a.aim.aimError -gt .5 -or
            $a.seat -ne [int]($which -eq 'ride') -or ($a.socket -gt 0) -ne ($which -eq 'hook') -or
            $a.pickupCancelled -isnot [bool] -or $a.pickupCancelled -ne ($which -eq 'hook')) { throw 'Incorrect aimed E action.' }
        Confirm-ControlFrame $a.aim $walker Aim $c.home -1
    }
    $proof=$c.sight
    if ($proof.scene -cne 'Parked' -or $proof.driver -cne $Driver -or $proof.checks.Count -ne 8 -or
        $c.hook.generation -ne $c.ride.generation -or $c.hood.generation -ne $c.board.generation) {
        throw 'Incomplete independent views.'
    }
    foreach ($role in $Driver,$walker) {
        $seat=[int]($role -ceq $walker)
        $sign=2*$seat-1
        foreach ($step in 'Side','Ground','Return','Forward') {
            $frame=@($proof.checks | Where-Object { $_.step -ceq $step -and $_.role -ceq $role })
            if ($frame.Count -ne 1 -or $frame[0].generation -ne $c.ride.generation) { throw 'Changed seat identity.' }
            Confirm-ControlFrame $frame[0] $role $step $c.truck $seat
            $f=$frame[0]
            if (($step -ceq 'Side' -and ($sign*$f.yaw -lt 158 -or [Math]::Abs($f.pitch) -gt 12)) -or
                ($step -ceq 'Ground' -and ($sign*$f.yaw -lt 115 -or $f.pitch -lt 79 -or $f.ground -isnot [bool] -or !$f.ground)) -or
                ($step -cin 'Return','Forward' -and ([Math]::Abs($f.yaw) -gt 8 -or [Math]::Abs($f.pitch) -gt 18))) {
                throw 'Missing side, ground or restored sightline.'
            }
        }
    }
    $summary.jumpM=$m.jumpHeightM
    $summary.peerRiseM=$m.peer.riseM
    $summary.driftDeg=[math]::Round($c.walk.turns.maxYawDrift,2)
    $summary.frames=$captures.Count
    return $summary
}
