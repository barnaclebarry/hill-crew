#Requires -Version 7.2
function Add-CrewRoofGrip($Row,$Hang) {
    Set-StrictMode -Version Latest
    if ($Hang.status -cne 'PASS' -or $Hang.driver -cne 'Host' -or $Hang.walker -cne 'Guest' -or
        $Hang.part -cne 'RoofEdge' -or $Hang.release -isnot [bool] -or !$Hang.release) {
        throw 'No paired roof-edge hold and release.'
    }
    $v=$Hang.visual
    foreach ($n in $Hang.truck,$Hang.generation,$Hang.paired,$Hang.heldMs,$Hang.riseM,$Hang.kg,
                    $Hang.downN,$Hang.momentNm,$Hang.tyreDeltaN,$Hang.unloadedTiresN,$Hang.loadedTiresN,$v.overlapMs,$v.localPhotos) {
        if (!(Test-CrewMeasure $n -Signed)) { throw 'Missing physical or visual roof measurement.' }
    }
    if ($Hang.truck -lt 1 -or $Hang.generation -lt 1 -or $Hang.paired -lt 10 -or $Hang.heldMs -lt 900 -or
        $Hang.riseM -lt .05 -or $Hang.riseM -gt .37 -or $Hang.kg -ne 80 -or
        [math]::Abs($Hang.downN-9.81*$Hang.kg) -gt 1 -or [math]::Abs($Hang.momentNm) -lt 1 -or
        $Hang.tyreDeltaN -le 0 -or $Hang.unloadedTiresN -le 0 -or
        [math]::Abs($Hang.loadedTiresN-$Hang.unloadedTiresN-$Hang.tyreDeltaN) -gt .05 -or
        $v.status -cne 'PASS' -or $v.overlapMs -lt 350 -or $v.localPhotos -ne 1) {
        throw 'Missing full rider weight or simultaneous rendered grip.'
    }
    foreach ($side in 'Host','Guest') {
        $a=$v.peers.$side
        foreach ($n in $a.frames,$a.spanMs,$a.visibleGloveFrames,$a.maxPalmMm,$a.maxFaceMm,$a.minBootLiftMm,$a.maxDriftMm) {
            if (!(Test-CrewMeasure $n)) { throw 'Missing visible roof measurement.' }
        }
        if ($a.frames -lt 4 -or $a.spanMs -lt 350 -or $a.maxPalmMm -gt 12 -or $a.maxFaceMm -gt 60 -or
            $a.minBootLiftMm -lt 100 -or $a.minBootLiftMm -gt 350 -or $a.maxDriftMm -gt 12 -or
            $a.visibleGloveFrames -gt $a.frames -or ($side -ceq 'Guest' -and $a.visibleGloveFrames -ne $a.frames)) {
            throw 'Missing measured palms, boot clearance or first-person view.'
        }
    }
    $Row.heldMs=$Hang.heldMs
    $Row.downN=$Hang.downN
    $Row.momentNm=$Hang.momentNm
    $Row.tyreDeltaN=$Hang.tyreDeltaN
    $Row.gloveFrames=$v.peers.Guest.frames
    $Row.minBootLiftMm=[math]::Min($v.peers.Guest.minBootLiftMm,$v.peers.Host.minBootLiftMm)
}

# Read only the closed case, after verifying its game and DLL in FieldCases.
function Assert-CrewBrakeWindow($Window,$Duration) {
    Set-StrictMode -Version Latest
    foreach ($k in 'samples','heldMs','firstMs','lastLeadMs','clearMs','settledMs') {
        if ($Window.$k -isnot [int] -and $Window.$k -isnot [long]) { throw "Invalid brake window $k." }
    }
    # The first/last active frames must span the reported hold. The first
    # clear observation follows the last one within the same sampling limit.
    if ($Window.samples -lt 2 -or $Window.heldMs -lt 200 -or
        $Window.heldMs -ne $Duration-$Window.firstMs-$Window.lastLeadMs -or
        $Window.heldMs -lt $Window.samples-1 -or $Window.heldMs -gt 350*($Window.samples-1) -or
        $Window.firstMs -lt -160 -or $Window.firstMs -gt 350 -or
        $Window.lastLeadMs -lt -160 -or $Window.lastLeadMs -gt 350 -or
        $Window.clearMs -lt -160 -or $Window.clearMs -gt 450 -or
        $Window.clearMs+$Window.lastLeadMs -notin 1..350 -or $Window.settledMs -lt 250) {
        throw 'Unsubstantiated brake hold or release.'
    }
}

function Add-CrewRideCase($Row,$Cabin,[string]$Driver,[string]$Passenger) {
    Set-StrictMode -Version Latest
    if ($Cabin.ride.truck -ne $Cabin.truck -or $Cabin.ride.mode -cne 'Riding' -or $Cabin.ride.seat -ne 1) {
        throw 'The rider did not occupy the passenger seat.'
    }
    if ($Row.case -ceq 'BrakeDrive') {
        $g=$Cabin.brake
        if ($g.status -cne 'PASS' -or $g.key -cne 'G' -or $g.scope -cne 'rolling' -or
            ($g.requestMs -isnot [int] -and $g.requestMs -isnot [long]) -or
            ($g.renewals -isnot [int] -and $g.renewals -isnot [long]) -or
            $g.truck -ne $Cabin.truck -or $g.seat -ne 1 -or $g.generation -lt 1 -or
            $g.renewals -lt 2 -or $g.requestMs -lt 600 -or $g.requestMs -gt 1400) {
            throw 'Missing moving passenger handbrake.'
        }
        foreach ($side in $Driver,$Passenger) {
            $a=$g.motion.$side
            $b=$g.peers.$side
            foreach ($k in 'acceptedDownMs','acceptedUpMs','heldMs','samples','clearMs') {
                if ($b.$k -isnot [long] -and $b.$k -isnot [int]) { throw "Invalid $side brake $k." }
            }
            if ($b.acceptedDownMs -lt -20 -or $b.acceptedUpMs -lt -20 -or $b.acceptedUpMs -gt 450 -or
                $b.acceptedDownMs -ge $g.requestMs+$b.acceptedUpMs) { throw 'Invalid brake acknowledgments.' }
            $display=$b.displayWindow
            Assert-CrewBrakeWindow $display ($g.requestMs+$b.acceptedUpMs-$b.acceptedDownMs)
            $start=[math]::Max(0L,($b.acceptedDownMs+$display.firstMs))
            $end=[math]::Min([long]$g.requestMs,($g.requestMs+$b.acceptedUpMs-$display.lastLeadMs))
            if ($b.samples -gt $display.samples -or $b.heldMs -gt $end-$start) {
                throw 'Parking and the accepted source were not visible together.'
            }
            if ($side -ceq $Passenger) { Assert-CrewBrakeWindow $b.keyWindow $g.requestMs }
            elseif ($b.PSObject.Properties['keyWindow']) { throw 'Driver reported a passenger key.' }
            foreach ($k in 'distanceM','peakMps','dropMps','coastMps','exitMps','gasFrames','physicalSamples') {
                if (!(Test-CrewMeasure $a.$k)) {throw "Invalid rolling measure $k."}
            }
            if ($a.peakMps -lt 1.25 -or $a.peakMps -gt 8 -or $a.coastMps -lt 1 -or $a.coastMps -gt $a.peakMps -or
                $a.exitMps -gt .12 -or $a.dropMps -lt .4 -or $a.dropMps -gt $a.coastMps -or
                $a.distanceM -lt 1 -or $a.distanceM -gt 12 -or $a.gasFrames -lt 2 -or
                ($side -ceq $Driver -and $a.physicalSamples -lt 2) -or $b.heldMs -lt 200 -or
                $b.samples -lt 2 -or !(Test-CrewMeasure $b.clearMs -Signed) -or $b.clearMs -gt 450 -or $b.clearMs -lt -160) {
                throw 'No verified free coast, slowdown or release.'
            }
        }
        $d=$g.motion.$Driver
        foreach ($key in 'poweredFrames','stockSamples','rollingSamples') {
            if (($d.$key -isnot [int] -and $d.$key -isnot [long]) -or $d.$key -lt 1) {
                throw "Missing driver input evidence $key."
            }
        }
        if ($d.poweredFrames -gt $d.gasFrames -or $d.stockSamples -lt 2 -or $d.stockSamples -ge 1024 -or
            $d.rollingSamples -gt $d.physicalSamples -or $d.physicalEnd -cnotin 'Clear','ParkedAuto' -or
            !(Test-CrewMeasure $d.rollingDropMps) -or $d.rollingDropMps -lt .4 -or $d.rollingDropMps -gt 8) {
            throw 'No physical handbrake application under motion and subsequent slowdown.'
        }
        if ([Math]::Abs($d.distanceM-$g.motion.$Passenger.distanceM) -gt .25 -or
            [Math]::Abs($d.peakMps-$g.motion.$Passenger.peakMps) -gt .6) { throw 'Unequal vehicle motion.' }
        $Row.coastMps=$d.coastMps
        $Row.dropMps=$d.dropMps
        $Row.physicalSamples=$d.physicalSamples
        $Row.poweredFrames=$d.poweredFrames
        $Row.stockSamples=$d.stockSamples
        $Row.rollingSamples=$d.rollingSamples
        $Row.rollingDropMps=$d.rollingDropMps
        $Row.distanceM=$d.distanceM
        $Row.gObservedMs=$g.peers.$Passenger.keyWindow.heldMs
        $Row.driverDisplayMs=$g.peers.$Driver.displayWindow.heldMs
        $Row.passengerDisplayMs=$g.peers.$Passenger.displayWindow.heldMs
        return
    }
    if ($Row.case -cnotin 'GripMove','GripLoad') {throw 'Unexpected ride test.'}
    $f=$Cabin.ride.panel.grip
    $m=$Cabin.gripMove
    if ($f.scope -cne 'parked passenger door' -or $f.key -cne 'Z' -or $f.released -isnot [bool] -or !$f.released -or
        $f.generation -ne $m.generation -or $m.scope -cne 'moving door, grounded rider' -or
        $m.releasedWhileHeld -isnot [bool] -or !$m.releasedWhileHeld -or $m.hanging -cne 'UNRUN' -or
        $m.releaseAfterWms -le 0 -or $m.releaseAfterWms -gt 2500) { throw 'Missing distinct parked and rolling Z holds.' }
    foreach ($phase in $f,$m) {
        if ($phase.status -cne 'PASS' -or $phase.truck -ne $Cabin.truck -or $phase.generation -lt 1 -or
            $phase.driver -cne $Driver -or $phase.walker -cne $Passenger -or $phase.overlapMs -lt 200) {
            throw 'Wrong grip target or simultaneous hold.'
        }
        foreach ($side in $Driver,$Passenger) {
            $o=$phase.peers.$side
            if ($o.samples -lt 3 -or $o.heldMs -lt 250 -or
                !(Test-CrewMeasure $o.maxPalmErrorM) -or $o.maxPalmErrorM -gt .06) { throw 'No confirmed palm placement.' }
        }
    }
    foreach ($side in $Driver,$Passenger) {
        $p=$m.peers.$side
        if (!(Test-CrewMeasure $p.doorHeldM) -or $p.doorHeldM -lt .035 -or !(Test-CrewMeasure $p.truckM) -or
            $p.truckM -lt 1 -or !(Test-CrewMeasure $p.feetM) -or $p.feetM -gt .12) { throw 'No moving-door contact.' }
    }
    $Row.overlapMs=$m.overlapMs
    $Row.doorHeldM=$m.peers.$Passenger.doorHeldM
    $Row.truckM=$m.peers.$Passenger.truckM
    $Row.releaseAfterWms=$m.releaseAfterWms
    if ($Row.case -ceq 'GripLoad') {
        $w=$m.weight
        foreach ($n in $w.samples,$w.moving,$w.driver,$w.rider) {
            if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 1) { throw 'Missing door sample count or actor.' }
        }
        foreach ($n in $w.pressureN,$w.fraction,$w.torqueNm,$w.unloadedTiresN,$w.bracedTiresN,
                        $w.unloadedRightMinusLeftN,$w.bracedRightMinusLeftN) {
            if (!(Test-CrewMeasure $n -Signed)) { throw 'Missing door force reading.' }
        }
        if ($Driver -cne 'Host' -or $w.status -cne 'PASS' -or $w.scope -cne 'grounded grip only' -or
            $w.truck -ne $Cabin.truck -or $w.driver -eq $w.rider -or $w.hanging -cne 'UNRUN' -or
            $w.samples -lt 6 -or $w.moving -gt $w.samples-4 -or $w.released -isnot [bool] -or !$w.released -or
            $w.fraction -le 0 -or $w.fraction -ge 1 -or $w.pressureN -le 0 -or $w.torqueNm -ge 0 -or
            $w.unloadedTiresN -le 0 -or $w.bracedTiresN -le 0 -or
            [math]::Abs($w.unloadedRightMinusLeftN) -gt $w.unloadedTiresN -or
            [math]::Abs($w.bracedRightMinusLeftN) -gt $w.bracedTiresN) {
            throw 'Missing partial load and release on the driver vehicle.'
        }
        $Row.loaded=$w.samples
        $Row.moving=$w.moving
        $Row.fraction=$w.fraction
        $Row.pressureN=$w.pressureN
        $Row.torqueNm=$w.torqueNm
        $Row.tireDeltaN=$w.bracedTiresN-$w.unloadedTiresN
    }
}
