#Requires -Version 7.2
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
    if ($Row.case -cne 'GripMove') {throw 'Unexpected ride test.'}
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
}
