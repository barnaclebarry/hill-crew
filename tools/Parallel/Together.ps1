#Requires -Version 7.2
# Replay each end-to-end assertion when an exact candidate continues.
function Get-CrewWorkProof($Field,[string]$Revision,[string]$Hash,
        [ValidateSet('Host','Guest')][string]$Driver,[switch]$Repair) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $Hash
    $walker=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $c=$Field.controls
    if ($c.status -cne 'PASS' -or $c.driver -cne $Driver -or $c.walker -cne $walker -or $c.truck -le 0 -or
        $c.ride.truck -ne $c.truck -or $c.ride.seat -ne 1 -or $c.ride.mode -cne 'Riding' -or
        $c.ride.walker -cne $walker -or $c.ride.driver -cne $Driver) { throw 'Unconfirmed passenger.' }
    $panel=$c.ride.panel
    if ($Repair) {
        $r=$panel.repair
        $f=$Field.fixture
        if ($c.trial -cne 'Cabin' -or $f.kind -cne 'Repair' -or $f.subject -cne $walker -or
            $f.scope -cne 'disposable' -or $f.after.vehicle -eq $c.truck -or $f.after.owner -ne $r.actor -or
            $f.target.truck -ne $c.truck -or $f.target.owner -ne $r.target -or $r.actor -eq $r.target -or
            $r.status -cne 'PASS' -or $r.truck -ne $c.truck -or $r.item -le 0 -or
            $r.item -ne $f.after.item -or $r.item -ne $f.after.remaining -or $r.charged -ne 1 -or
            $r.path -cnotin 'RequestedAndCharged','AppliedAndReplicated' -or
            $r.damageBefore -le 0 -or $r.damageBefore -ne $f.target.observed -or
            $r.damageAfter -lt 0 -or $r.damageAfter -ge $r.damageBefore -or
            $r.reach.stockButtons -ne 1 -or !$r.reach.stockEnabled -or !$r.reach.shortcut) {
            throw 'A paid native repair of the other vehicle was not proved.'
        }
        return [ordered]@{payer=$walker;target=$Driver;item=$r.item;charged=1;repaired=$r.damageBefore-$r.damageAfter}
    }
    $w=$c.walk.motion
    $m=$c.navigation
    $r=$c.radio
    $p=$panel.shove
    $i=$panel.ignition
    if ($c.trial -cne 'Full' -or $w.sounds.status -cne 'PASS' -or !$w.sounds.ground -or
        $w.sounds.localSteps -lt 1 -or $w.sounds.peerSteps -lt 1 -or
        $c.doorIn -le 0 -or $c.doorOut -le 0 -or $c.doorOut -eq $c.doorIn -or
        $w.light.mode -cne 'Walking' -or $c.light.mode -cne 'Riding') {throw 'Missing light or sound checks.'}
    foreach ($lamp in $w.light,$c.light) {
        if ($lamp.status -cne 'PASS' -or $lamp.pairedSwitches -ne 2 -or $lamp.range -le 0) {throw 'Missing paired lamp.'}
    }
    foreach ($part in $m,$r,$p,$i) {
        if ($part.status -cne 'PASS' -or $part.truck -ne $c.truck) { throw 'Crossed truck observations.' }
    }
    if ($p.actor -cne $walker -or $p.target -cne $Driver -or $p.impulses -ne 1 -or $p.observers -ne 2 -or
        $p.impulseNs -le 0 -or $p.responseTicks -lt 1 -or $p.speedChangeMps -le 0 -or
        $i.source -cne 'walker-Q' -or $i.operator -cne $walker -or $i.driver -cne $Driver -or $i.ownerPresses -ne 2 -or
        $i.homePresses -ne 0 -or !$i.restored) {throw 'Wrong shove or ignition command.'}
    if ($i.scope -cne 'authority-and-both-huds' -or $i.peerAgreement -isnot [bool] -or
        $i.generation -ne $c.ride.generation -or @($i.observed).Count -ne 2) { throw 'Missing ignition authority observations.' }
    $serial=0
    for ($idx=0;$idx -lt 2;$idx++) {
        $row=$i.observed[$idx]
        $on=[bool]$idx
        if ($row.hostStarted -isnot [bool] -or $row.hostStarted -ne $on -or $row.hostMotor -isnot [bool] -or
            $row.hostMotor -ne $on -or $null -eq $row.hostRpm -or ![double]::IsFinite($row.hostRpm) -or
            ($on -and $row.hostRpm -le 0) -or (!$on -and $row.hostRpm -ne 0) -or
            $row.strictPair -isnot [bool] -or $row.guestStarted -isnot [bool] -or $row.guestMotor -isnot [bool]) {
            throw 'Missing physical engine response or native comparison.'
        }
        foreach ($state in $row.hostDisplay,$row.guestDisplay) {
            if (!$state -or $state.Started -isnot [bool] -or $state.Started -ne $on -or
                $state.Starting -isnot [bool] -or $state.Starting -or $state.Truck.NetworkId -ne $c.truck -or
                $state.Truck.Generation -ne $i.generation -or $state.Serial -le $serial -or
                $state.Serial -ne $row.hostDisplay.Serial) { throw 'Stale or inconsistent Q ignition status.' }
        }
        $serial=$row.hostDisplay.Serial
    }
    if ($i.peerAgreement -ne ($i.observed[0].strictPair -and $i.observed[1].strictPair)) {
        throw 'Native client agreement was reported inconsistently.'
    }
    foreach ($part in $m,$r) {
        if ($part.driver -cne $Driver -or $part.passenger -cne $walker -or $part.generation -ne $c.ride.generation) {
            throw 'Seat or vehicle lifetime changed.'
        }
    }
    if (!$m.fog -or !$m.closed -or $m.paints -lt 2 -or $m.neutralFrames -lt 1 -or $m.aligned -lt .999 -or
        $m.errorM -gt .15 -or $m.crop -gt .00001 -or $r.passengerEdit -cne 'PASS' -or !$r.shared -or
        $r.nativeReadbacks -ne 2 -or $r.additionalEdits -ne 0 -or $r.selector -cne 'Music') {
        throw 'Missing passenger navigation or music proof.'
    }
    return [ordered]@{driver=$Driver;passenger=$walker;shoveNs=$p.impulseNs;steps=$w.sounds.localSteps;
        ground=$w.sounds.ground;lamps=2;mapPaints=$m.paints;enginePresses=2;nativeEngineAgreement=$i.peerAgreement;decks=$r.nativeReadbacks}
}
