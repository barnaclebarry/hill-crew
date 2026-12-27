#Requires -Version 7.2
# Same-build reporting for signed-in 0.5 routes. These readers can also be
# used on saved reports. They never drive a player or credit a different DLL.
function Test-CrewMeasure($Value) {
    return $Value -is [ValueType] -and $Value -isnot [bool] -and [double]::IsFinite($Value) -and $Value -ge 0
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

function Get-CrewTraversalProof($Field,$Revision,$FixtureHash,[ValidateSet('Host','Guest')]$Driver,
        [ValidateSet(50,65,250,1000)][int]$DistanceM) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $r=$Field.traverse
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    foreach ($k in 'reachedM','furthestM','homewardM','maxPeerGapM','checks','driveAwayM') {
        if (!(Test-CrewMeasure $r.$k)) { throw "Invalid walking sample $k." }
    }
    if ($r.status -cne 'PASS' -or $r.driver -cne $Driver -or $r.walker -cne $walker -or
        $r.targetM -ne $DistanceM -or $r.reachedM -lt $DistanceM -or $r.furthestM -lt $r.reachedM -or
        $r.homewardM -lt $DistanceM-6 -or $r.driveAwayM -lt 1.5 -or $r.checks -lt 10 -or
        $r.stationary -cne 'PASS' -or $r.returnReason -cne 'Ctrl+Home after arrival') {
        throw 'Missing supported walk, stationary hold or manual return.'
    }
    foreach ($mark in 50,59,61,250,1000) {
        if ($mark -le $DistanceM -and $mark -notin $r.milestones) { throw "Missing ground at $mark m." }
    }
    return [ordered]@{reachedM=$r.reachedM; homewardM=$r.homewardM; driveAwayM=$r.driveAwayM
        maxPeerGapM=$r.maxPeerGapM; checks=$r.checks; peerVisible=$r.peerVisible; milestones=$r.milestones
        returnReason=$r.returnReason; motorBoundary=$r.motorBoundary; scramble=$r.scramble; mantle=$r.mantle}
}
