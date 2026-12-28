#Requires -Version 7.2
# Same-build reporting for signed-in 0.5 routes. These readers can also be
# used on saved reports. They never drive a player or credit a different DLL.
function Test-CrewMeasure($Value,[switch]$Signed) {
    return $Value -is [ValueType] -and $Value -isnot [bool] -and [double]::IsFinite($Value) -and ($Signed -or $Value -ge 0)
}

function Get-CrewTowProof($Field,$Revision,$FixtureHash,[ValidateSet('Host','Guest')]$Driver,[bool]$Hand) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    Assert-CrewEquipment $Field.hands $Hand
    $t=$Field.tow
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $route=if ($Hand) { 'Hand' } else { 'Walker' }
    if ($t.status -cne 'PASS' -or $t.route -cne $route -or $t.driver -cne $Driver -or
        $t.operator -cne $walker -or $t.release -isnot [bool] -or !$t.release -or $t.online -cne 'UNRUN' -or
        $t.source -eq $t.destination) { throw 'Missing paired tow or wrong roles.' }
    foreach ($id in $t.source,$t.destination,$t.sourceSocket,$t.destinationSocket) {
        if ($id -isnot [int] -and $id -isnot [long] -or $id -lt 1) { throw 'Missing truck or original slot.' }
    }
    foreach ($side in 'Host','Guest') {
        $p=$t.peers.$side
        foreach ($k in 'pullM','payM','peak','towardM','idleM','released') {
            if (!(Test-CrewMeasure $p.$k)) { throw "Invalid $side $k." }
        }
        if ($p.released -lt 5 -or $p.pullM -le .02 -or $p.payM -le .02 -or $p.peak -le 0 -or
            $p.idleM -gt .05 -or $p.towardM -lt .1 -or $p.towardM -lt 2*$p.idleM) {
            throw "Unverified loaded movement or sustained release on $side."
        }
    }
    foreach ($k in 'pullM','payM','towardM') {
        if ($t.$k -ne $t.peers.Host.$k -or [math]::Abs($t.peers.Host.$k-$t.peers.Guest.$k) -gt .075) {
            throw "Inconsistent two-truck readback for $k."
        }
    }
    return [ordered]@{sourceSocket=$t.sourceSocket; destinationSocket=$t.destinationSocket
        pullM=[math]::Round($t.pullM,3); payM=[math]::Round($t.payM,3)
        towardM=[math]::Round($t.towardM,3); idleM=[math]::Round($t.peers.Host.idleM,4)
        peak=[math]::Round($t.peers.Host.peak,1); released=[math]::Min($t.peers.Host.released,$t.peers.Guest.released)}
}

function Get-CrewClimbProof($Field,$Revision,$FixtureHash,[ValidateSet('Host','Guest')]$Driver,[int]$RadiusM) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $r=$Field.traverse
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    foreach ($k in 'slopeDeg','riseM','truckTravelM','stuckSeconds','rejectedRiseM','axleOffsetM','axleAlongM','truckYawAlignment') {
        if (!(Test-CrewMeasure $r.$k)) { throw "Invalid climbing sample $k." }
    }
    if ($r.status -cne 'PASS' -or $r.driver -cne $Driver -or $r.walker -cne $walker -or
        $r.targetM -ne $RadiusM -or $r.trial -cne 'Climb' -or $r.kind -cnotin 'Bank','Ledge' -or
        $r.accepted -cne 'PASS' -or $r.rejected -cne 'PASS' -or $r.rejectedRiseM -lt 1.1 -or
        $r.riseM -lt .30 -or $r.returned -cne 'PASS' -or $r.truckClimb -cne 'BLOCKED' -or
        $r.truckTravelM -lt 3 -or $r.stuckSeconds -lt 2 -or
        $r.axleOffsetM -gt 1.35 -or $r.truckYawAlignment -lt .74 -or $r.truckYawAlignment -gt 1 -or
        !(Test-CrewMeasure $r.truckPitchDeg -Signed) -or [Math]::Abs([double]$r.truckPitchDeg) -gt 90) {
        throw 'Missing matched ascent and descent, high obstacle refusal or in-game truck stall.'
    }
    $hook=$r.hookClimb
    foreach ($k in 'riseM','maxSlopeDeg','maxLengthM','rangeM') {
        if (!(Test-CrewMeasure $hook.$k)) { throw "Invalid carried climb sample $k." }
    }
    if ($hook.status -cne 'PASS' -or $hook.pickup -cne 'PASS' -or $hook.cancel -cne 'PASS' -or
        $hook.maxSlopeDeg -le 42 -or $hook.maxSlopeDeg -gt 52.1 -or $hook.riseM -lt .30 -or
        $hook.maxLengthM -le 0 -or $hook.maxLengthM -gt $hook.rangeM -or $hook.rangeM -gt 10) {
        throw 'Missing carried ascent, original cable limit, pickup or release.'
    }
    return $r
}

function Assert-CrewMotorBoundary($Drive,$Walker) {
    Set-StrictMode -Version Latest
    foreach ($k in 'truck','cable','lastInsideM','firstOutsideM','neutralBeforeReleaseMs','heldInsideMs','outsidePaySamples') {
        if (!(Test-CrewMeasure $Drive.$k)) { throw "Invalid motor sample $k." }
    }
    if ($Drive.status -cne 'PASS' -or $Drive.release -cne 'PASS' -or $Drive.operator -cne $Walker -or $Drive.truck -le 0 -or $Drive.cable -le 0 -or
        $Drive.lastInsideM -gt 60 -or $Drive.lastInsideM -lt 58.8 -or $Drive.firstOutsideM -lt 60 -or
        $Drive.firstOutsideM -gt 61.2 -or $Drive.neutralBeforeReleaseMs -le 0 -or
        $Drive.heldInsideMs -lt 180 -or $Drive.outsidePaySamples -lt 3) { throw 'Missing 60 m motor cutoff or rearm.' }
    foreach ($p in $Drive.owner,$Drive.peer) {
        foreach ($key in 'slackM','outboundM','freshM','neutralSamples') {
            if (!(Test-CrewMeasure $p.$key) -or $p.$key -lt .015) { throw 'Missing motor travel.' }
        }
        if ($p.neutralSamples -lt 10) { throw 'Missing sustained stop across motor range.' }
    }
}

function Get-CrewTraversalProof($Field,$Revision,$FixtureHash,[ValidateSet('Host','Guest')]$Driver,
        [ValidateSet(50,65,250,1000)][int]$DistanceM,[switch]$MotorRange) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $r=$Field.traverse
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    foreach ($k in 'reachedM','furthestM','homewardM','maxPeerGapM','checks','driveAwayM','farGapM') {
        if (!(Test-CrewMeasure $r.$k)) { throw "Invalid walking sample $k." }
    }
    $clock=$r.stepLatency
    foreach ($k in 'matched','sent','seen','spanMs','medianMs','p95Ms','worstWindowMs','peakMs') {
        if (($clock.$k -isnot [long] -and $clock.$k -isnot [int]) -or $clock.$k -lt 0) {
            throw "Invalid footstep measurement $k."
        }
    }
    if ($clock.matched -lt 24 -or $clock.matched -gt [math]::Min($clock.sent,$clock.seen) -or
        $clock.matched -lt .70*[math]::Max($clock.sent,$clock.seen) -or $clock.spanMs -lt 5000 -or
        $clock.p95Ms -lt $clock.medianMs -or $clock.peakMs -lt $clock.p95Ms -or
        $clock.peakMs -lt $clock.worstWindowMs -or $clock.p95Ms -gt 250 -or $clock.worstWindowMs -gt 250) {
        throw 'Unverified or delayed footstep playback.'
    }
    # Match the settled pair in Add-TraverseSample. The floor offset is signed.
    # A replicated walker may be outside the observing player's camera.
    if ($r.farGapM -gt .10 -or !(Test-CrewMeasure $r.farFloorGapM -Signed) -or
        [math]::Abs([double]$r.farFloorGapM) -gt .28 -or $r.peerVisible -isnot [bool] -or
        $r.farPeer -isnot [string] -or $r.farPeer -cnotin 'Visible','OutsideFrame','NotVisible' -or
        ($r.farPeer -ceq 'Visible' -and !$r.peerVisible)) {
        throw 'Missing or inconsistent peer and floor observations at the far stop.'
    }
    if ($r.status -cne 'PASS' -or $r.driver -cne $Driver -or $r.walker -cne $walker -or
        $r.targetM -ne $DistanceM -or $r.reachedM -lt $DistanceM -or $r.furthestM -lt $r.reachedM -or
        $r.homewardM -lt $DistanceM-6 -or $r.driveAwayM -lt 1.5 -or $r.checks -lt 10 -or
        $r.stationary -cne 'PASS' -or $r.returnReason -cne 'Ctrl+Home after arrival') {
        throw 'Missing supported walk, stationary hold or manual return.'
    }
    if ($MotorRange) {
        if ($DistanceM -ne 65) { throw 'Expected a supervised 65 m motor exercise.' }
        Assert-CrewMotorBoundary $r.motorBoundary $walker
    }
    foreach ($mark in 50,59,61,250,1000) {
        if ($mark -le $DistanceM -and $mark -notin $r.milestones) { throw "Missing ground at $mark m." }
    }
    return [ordered]@{reachedM=$r.reachedM; homewardM=$r.homewardM; driveAwayM=$r.driveAwayM
        maxPeerGapM=$r.maxPeerGapM; checks=$r.checks; peerVisible=$r.peerVisible; milestones=$r.milestones
        stepLatency=$clock; farPeer=$r.farPeer; farGapM=$r.farGapM; farFloorGapM=$r.farFloorGapM
        returnReason=$r.returnReason; motorBoundary=$r.motorBoundary; scramble=$r.scramble; mantle=$r.mantle}
}
