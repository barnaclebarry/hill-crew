#Requires -Version 7.2
# These reports distinguish measured roof forces, a fall and a visible
# material update. A wet surface alone proves neither spray nor snow.
function Add-CrewImpactCase($Row,$Terrain,$Driver,$Walker) {
    Set-StrictMode -Version Latest
    $case=$Row.case
    $swim=$case -ceq 'WetSwim'
    $fall=$case -cin 'Impact','BankStop'
    $trial=if ($swim) {'Swim'} else {'Roof'}
    $m=$Terrain.movement
    if ($Terrain.trial -cne $trial -or $Terrain.status -cne 'PASS' -or $m.status -cne 'PASS' -or
        $Terrain.truck -le 0 -or $Terrain.driver -cne $Driver -or $Terrain.walker -cne $Walker) {
        throw 'Unexpected terrain or participants.'
    }
    if ($case -cin 'LoadedRoof','WetSwim') {
        $e=$Terrain.exposure
        if ($e.status -cne 'PASS' -or $e.paired -lt 4 -or $e.player -lt 1 -or
            !(Test-CrewMeasure $e.worstDriftMm) -or $e.worstDriftMm -gt 3 -or
            $e.imageReview -cne 'UNRUN' -or $m.paired -lt 1 -or $e.sprayEmissions -lt $e.pairedSprays) {
            throw 'Missing paired exposure readings.'
        }
        $Row.materialPairs=$e.paired
        $Row.worstDriftMm=$e.worstDriftMm
        $Row.materialChanges=$e.changed
        $Row.pairedSprays=$e.pairedSprays
        if ($swim) {
            if ($e.wetSwimming -lt 3 -or $m.swimReachM -lt .65 -or $m.pairedDeep -lt 2 -or $m.treadSeconds -lt 30) {
                throw 'No measured wet swim.'
            }
            $Row.wetSwimming=$e.wetSwimming
            $Row.treadSeconds=$m.treadSeconds
            return
        }
        if ($m.jumpRiseM -le 0 -or $m.releasedMps -le 0 -or $m.peerVisibleMoving -le 0) {throw 'No loaded roof jump.'}
    } elseif (!$fall) { throw 'Unknown rider load case.' }
    $r=$Terrain.riderLoad
    $a=$Terrain.movingLoad
    if ($r.status -cne 'PASS' -or $r.comparison -cne 'Roof' -or $r.one.samples -lt 1 -or
        $r.bank -cne 'UNRUN' -or $r.two -cne 'UNRUN' -or !(Test-CrewMeasure $r.one.forceN) -or $r.one.forceN -le 0 -or
        $a.status -cne 'PASS' -or $a.authority -cnotin $Walker,$Driver -or
        $a.rider -le 0 -or $a.truck -ne $Terrain.truck -or $a.generation -lt 1 -or $a.releaseCount -ne 1 -or
        $a.samples -lt 6 -or $a.loadedMs -lt 750 -or $a.travelM -lt .5 -or $a.peakMps -lt 1 -or
        $a.peakMomentNm -lt 1 -or $a.ownerApplications -lt 1 -or !(Test-CrewMeasure $a.maxMomentErrorNm) -or
        $a.maxMomentErrorNm -gt .25 -or !(Test-CrewMeasure $a.forceN) -or $a.forceN -le 0) {
        throw 'No paired static, moving and unloaded force evidence.'
    }
    $Row.owner=$a.authority
    $Row.forceN=$a.forceN
    $Row.peakMomentNm=$a.peakMomentNm
    $Row.maxMomentErrorNm=$a.maxMomentErrorNm
    $Row.travelM=$a.travelM
    if (!$fall) {return}
    $impact=$Terrain.impact
    if ($impact.authority -cne $a.authority -or $impact.id -le 0 -or $impact.id -ne $m.fall -or
        $impact.cause -cne $m.cause -or $impact.steps -lt 1 -or $m.samples -ne $a.samples -or
        $m.travelM -ne $a.travelM -or $impact.cause -cnotin 'Brake','Impact') {throw 'Unverified fall or release.'}
    # A bank stop can legitimately have a Brake trigger. Do not credit
    # the same flight as an independent straight-road brake in replay.
    $fields=if ($impact -is [Collections.IDictionary]) { $impact.Keys } else { $impact.PSObject.Properties.Name }
    $straightHost=$case -ceq 'Impact' -and $Driver -ceq 'Host'
    if (($fields -contains 'bank') -ne ($case -ceq 'BankStop') -or
        ($fields -contains 'approach') -ne $straightHost) { throw 'Wrong course for the observed release.' }
    if ($case -ceq 'BankStop') {
        foreach ($value in $impact.bank.peakMps,$impact.bank.deltaMps,$impact.bank.faceM,
            $impact.bank.launchM,$impact.bank.stopM) {
            if (!(Test-CrewMeasure $value)) { throw 'Invalid bank geometry or speed.' }
        }
        if ($impact.bank.pulses -isnot [int] -and $impact.bank.pulses -isnot [long] -or
            $impact.bank.heldMs -isnot [int] -and $impact.bank.heldMs -isnot [long] -or
            $impact.bank.pulses -lt 1 -or $impact.bank.pulses -gt 4 -or $impact.bank.heldMs -lt 500 -or
            $impact.bank.faceM -lt 23.6 -or $impact.bank.faceM -gt 27.1 -or
            $impact.bank.launchM -lt 21.75 -or $impact.bank.launchM -gt 24.15 -or
            $impact.bank.stopM -lt 22.6 -or $impact.bank.stopM -gt 24.65 -or
            !(Test-CrewMeasure $impact.bank.deceleration -Signed) -or
            $impact.bank.peakMps -lt 3 -or $impact.bank.peakMps -gt 6.5 -or
            $impact.bank.nativeHard -isnot [bool] -or
            ($impact.cause -ceq 'Impact' -and (!$impact.bank.nativeHard -or $impact.bank.deltaMps -lt 1.8)) -or
            ($impact.cause -ceq 'Brake' -and ($impact.bank.deceleration -lt 13 -or $impact.bank.deltaMps -lt 1.6))) {
            throw 'Missing native bank stop.'
        }
        $Row.deltaMps=$impact.bank.deltaMps
    } elseif ($impact.cause -cne 'Brake') {throw 'Expected a measured brake fall.'}
    if ($straightHost) {
        $p=$impact.approach
        foreach ($value in $p.strip,$p.heldMs,$p.releaseM,$p.releaseMps,$p.peakMps,$p.approachMps,
            $p.throttle,$p.pedal,$p.remotePedal) {
            if (!(Test-CrewMeasure $value)) { throw 'Invalid straight brake observation.' }
        }
        if ($p.strip -ne 100 -or $p.heldMs -lt 1 -or $p.heldMs -gt 2250 -or
            $p.releaseM -le 0 -or $p.releaseM -gt 3 -or $p.peakMps -gt 4.25 -or
            $p.releaseMps -lt 3 -or $p.releaseMps -gt $p.peakMps+.01 -or
            $p.approachMps -lt 3 -or $p.approachMps -gt $p.peakMps+.01 -or
            $p.throttle -le .05 -or $p.throttle -gt 1 -or $p.pedal -lt .45 -or $p.pedal -gt 1 -or
            $p.remotePedal -lt .45 -or $p.remotePedal -gt 1) { throw 'Unconfirmed driver or rider brake.' }
        $Row.approachMps=$p.approachMps
        $Row.pedal=$p.pedal
        $Row.remotePedal=$p.remotePedal
    }
    foreach ($role in $Driver,$Walker) {
        $peer=$impact.peers.$role
        foreach ($value in $peer.flightMs,$peer.updates,$peer.frames) {
            if ($value -isnot [int] -and $value -isnot [long]) { throw 'Missing fall history.' }
        }
        if ($peer.flightMs -le 0 -or $peer.updates -lt 2 -or $peer.frames -lt 2 -or $peer.frames -gt 8 -or
            ($role -ceq $Walker -and !$impact.swimming -and $peer.flightMs -lt 350)) {
            throw 'Incomplete paired fall history.'
        }
        $j=$Terrain.joints.$role
        if ($j.id -ne $impact.id -or $j.frames -lt 2 -or !(Test-CrewMeasure $j.worstLinkMm) -or $j.worstLinkMm -gt 35 -or
            !(Test-CrewMeasure $j.worstDriftMm) -or $j.worstDriftMm -gt 3 -or
            ($role -ceq $Walker -and (!(Test-CrewMeasure $j.worstRiderRoll) -or $j.worstRiderRoll -gt .35)) -or
            $j.rising -lt 1 -or $j.settled -lt 2 -or $j.restored -isnot [bool] -or !$j.restored -or
            !(Test-CrewMeasure $j.framed) -or $j.framed -gt $j.frames -or ($role -ceq $Walker -and !$j.framed) -or
            $impact.swimming -isnot [bool] -or $j.swimming -isnot [bool] -or $impact.swimming -ne $j.swimming -or
            ($j.swimming -and $null -ne $j.nearestSoleM) -or
            (!$j.swimming -and (!(Test-CrewMeasure $j.nearestSoleM) -or $j.nearestSoleM -gt .09))) {
            throw 'No two-sided jointed recovery.'
        }
    }
    $Row.cause=$impact.cause
    $Row.frames=$Terrain.joints.$Walker.frames
    $Row.getUpFrames=$Terrain.joints.$Walker.rising
    $Row.framed=$Terrain.joints.$Walker.framed
    $Row.driverFramed=$Terrain.joints.$Driver.framed
    $Row.nearestSoleM=$Terrain.joints.$Walker.nearestSoleM
    $Row.worstRiderRoll=$Terrain.joints.$Walker.worstRiderRoll
}
