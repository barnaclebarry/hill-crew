#Requires -Version 7.2
. "$PSScriptRoot/Recovery.ps1"
. "$PSScriptRoot/RideCases.ps1"
. "$PSScriptRoot/ImpactCases.ps1"
# Bind each named trip to its own native evidence. A generic PASS, a survey,
# or a parked map is insufficient even if it came from the right DLL.
function Get-CrewFieldParameters([string]$Case,[string]$Driver) {
    if ($Driver -cnotin 'Host','Guest') { throw 'Unknown driver.' }
    $flags=@{Controls=$true;Driver=$Driver}
    switch -CaseSensitive ($Case) {
        { $_ -cin 'RollHand','RollQ' } {
            if ($Driver -cne 'Guest') { throw 'Use Guest as the source and Host as the rolled truck.' }
            $tow=@{Tow=$true;Driver='Guest';RollTarget=$true}
            if ($Case -ceq 'RollHand') { $tow.Hand=$true }
            return $tow
        }
        'TreeReuse' { $flags.Trial='Picker'; $flags.Standing=$true; $flags.RepeatTree=$true }
        'Map'   { $flags.Trial='Cabin'; $flags.Navigation=$true; $flags.MapDrive=$true }
        'Zoom'  { $flags.Trial='Cabin'; $flags.Navigation=$true; $flags.MapDrive=$true; $flags.ZoomMap=$true }
        'LitWalk' { return @{Traverse=$true;Driver=$Driver;DistanceM=65;LitWalk=$true} }
        'LoadedRoof' { $flags.Terrain='Roof'; $flags.RiderLoad=$true; $flags.Exposure=$true }
        'WetSwim'    { $flags.Terrain='Swim'; $flags.Exposure=$true }
        'Impact'     { $flags.Terrain='Roof'; $flags.Impact=$true }
        'BankStop'   {
            if ($Driver -cne 'Host') {throw 'Specify -Driver Host for the south bank route.'}
            $flags.Terrain='Roof'; $flags.Impact=$true; $flags.BankStop=$true
        }
        'GripHang' {
            if ($Driver -cne 'Host') { throw 'Use -Driver Host for the measured roof edge.' }
            $flags.Trial='Cabin'; $flags.GripHang=$true
        }
        { $_ -cin 'GripMove','GripLoad' } {
            $flags.Trial='Cabin'; $flags.Grip=$true; $flags.GripMove=$true
            if ($Case -ceq 'GripLoad') {
                if ($Driver -cne 'Host') { throw 'Use -Driver Host for the measured right door.' }
                $flags.RiderLoad=$true
            }
        }
        'BrakeDrive' { $flags.Trial='Cabin'; $flags.Brake=$true; $flags.BrakeDrive=$true }
        'Wheel' { $flags.Trial='Cabin'; $flags.WheelScreens=$true }
        'Shove' { $flags.PairShove=$true }
        'Roof'  { $flags.Terrain='Roof' }
        'Swim'  { $flags.Terrain='Swim' }
        { $_ -cin 'Trail','TrailFinish' } {
            $flags.Trial='Cabin'; $flags.Trail=$true; $flags.TrailDrive=$true
            if ($Case -ceq 'TrailFinish') { $flags.TrailFinish=$true }
        }
        default { throw 'Unknown signed-in scenario.' }
    }
    return $flags
}

function Get-CrewFieldProof([string]$Case,[string]$Driver,$Report,[string]$Revision,[string]$Hash) {
    Set-StrictMode -Version Latest
    $null=Get-CrewFieldParameters $Case $Driver
    if ($Revision -cnotmatch '\A[a-f0-9]{40}\z' -or $Hash -notmatch '\A[a-f0-9]{64}\z' -or
        $Report.steamBuild -cne '27598189' -or $Report.gameBuild -cnotmatch '\A[A-Za-z0-9_.+-]{1,64}\z' -or
        $Report.seconds -lt 1) { throw 'Missing field build metadata.' }
    Assert-CrewPair $Report $Revision $Hash
    $exits=$Report.exitCodes
    $keys=if($exits -is [Collections.IDictionary]) { $exits.Keys } else { $exits.PSObject.Properties.Name }
    if (@($keys).Count -ne 2 -or 'Host' -cnotin $keys -or 'Guest' -cnotin $keys) {throw 'Incomplete pair shutdown.'}
    foreach ($side in 'Host','Guest') {
        if (($exits.$side -isnot [int] -and $exits.$side -isnot [long]) -or $exits.$side -ne 0) {
            throw 'Abnormal exit in the signed trip.'
        }
    }
    $other=if ($Driver -ceq 'Host') {'Guest'}else{'Host'}
    $row=[ordered]@{case=$Case;driver=$Driver;seconds=$Report.seconds}
    # Older captures are still useful offline. Never copy a path or arbitrary text into a receipt.
    if ('runId' -cin $Report.PSObject.Properties.Name -or ($Report -is [Collections.IDictionary] -and $Report.Contains('runId'))) {
        if ($Report.runId -isnot [string] -or $Report.runId -cnotmatch '\A[a-f0-9]{32}\z') { throw 'Invalid private trip ID.' }
        $row.runId=$Report.runId
    }
    if ($Case -cin 'RollHand','RollQ') {
        $tow=Get-CrewTowProof $Report $Revision $Hash $Driver ($Case -ceq 'RollHand')
        $proof=$Report.tow.roll
        if ($proof.setup -cne 'One lab impulse' -or $proof.truck -ne $Report.tow.destination) {
            throw 'Missing separate rollover setup.'
        }
        foreach ($side in 'Host','Guest') {
            $v=$proof.$side
            foreach ($number in $v.tick,$v.socket,$v.cable,$v.attachedSamples,$v.uprightSamples) {
                if (($number -isnot [int] -and $number -isnot [long]) -or $number -lt 1) {
                    throw "Invalid $side rollover measurement."
                }
            }
            if ($v.cable -ne $proof.Host.cable -or $v.attachedSamples -lt 5 -or $v.uprightSamples -lt 5 -or
                $v.socket -ne $tow.destinationSocket -or $v.disabled -isnot [bool] -or
                !(Test-CrewMeasure $v.finalUp) -or $v.finalUp -lt .8 -or $v.finalUp -gt 1.001 -or
                !(Test-CrewMeasure $v.up -Signed) -or $v.up -lt -1.001 -or $v.up -gt .32) {
                throw "Missing $side rollover at first actual attachment."
            }
        }
        $row.socket=$tow.destinationSocket
        $row.rollUp=[math]::Round($proof.Host.up,3)
        $row.finalUp=[math]::Round($proof.Host.finalUp,3)
        $row.cable=$proof.Host.cable
        $row.peak=$tow.peak
        $row.towardM=$tow.towardM
        return $row
    }
    if ($Case -ceq 'TreeReuse') {
        . "$PSScriptRoot/../../live/Local/Proof/Rescue.ps1"
        . "$PSScriptRoot/../../live/Local/Proof/PickerTrial.ps1"
        . "$PSScriptRoot/../../live/Local/Proof/RepeatTree.ps1"
        $c=$Report.controls
        $u=$Report.reuse
        if ($c.status -cne 'PASS' -or $c.trial -cne 'Picker' -or $c.driver -cne $Driver -or $c.walker -cne $other -or
            $c.truck -ne $c.winch.truck -or $u.status -cne 'PASS' -or $u.kind -cne 'Standing' -or
            $u.first -cne $other -or $u.second -cne $Driver) {throw 'Wrong truck or tree operators.'}
        Assert-CrewEquipment $Report.hands $false
        Assert-CrewEquipment $u.hands $false
        $pair=@($c.winch,$u.next)|ConvertTo-Json -Depth 10 -Compress|ConvertFrom-Json -AsHashtable
        $proof=Measure-RepeatTree $pair[0] $pair[1] $Driver
        foreach ($key in 'truck','generation','socket','kind','gapM') {
            if ($proof[$key] -cne $u.$key) {throw "Different reused tree $key."}
        }
        $row.peakFirst=$proof.loads[0]
        $row.peakSecond=$proof.loads[1]
        $row.gapM=$proof.gapM
        return $row
    }
    if ($Case -ceq 'LitWalk') {
        $walk=Get-CrewTraversalProof $Report $Revision $Hash $Driver 65
        $b=$Report.traverse.litWalk
        if ($b.status -cne 'PASS' -or $b.driver -cne $Driver -or $b.walker -cne $other -or
            $b.pairedSwitches -ne 2 -or $b.paired -lt 80 -or $b.far -lt 2 -or $b.outward -lt 20 -or
            $b.back -lt 20 -or $b.aligned -lt $b.paired*.8 -or $b.aligned -gt $b.paired -or
            !(Test-CrewMeasure $b.maxHipDistanceM) -or $b.maxHipDistanceM -gt 1.65) {
            throw 'Incomplete illuminated sprint.'
        }
        $row.p95Ms=$walk.stepLatency.p95Ms
        $row.matched=$walk.stepLatency.matched
        $row.reachedM=$walk.reachedM
        $row.aligned=$b.aligned
        $row.paired=$b.paired
        return $row
    }
    if ($Case -ceq 'Shove') {
        $p=$Report.pairShove
        if ($p.status -cne 'PASS' -or $p.driver -cne $Driver -or $p.impulses -ne 2 -or
            $p.observers -ne 2 -or $p.contributions.Count -ne 2 -or $p.overlapMs -le 0 -or
            $p.impulseNs -le 0 -or $p.projectedMps -lt .001) { throw 'Missing simultaneous push receipts.' }
        $row.impulseNs=$p.impulseNs
        $row.overlapMs=$p.overlapMs
        return $row
    }
    if ($Case -ceq 'GripHang') {
        Add-CrewRoofGrip $row $Report.gripHang
        return $row
    }
    if ($Case -cin 'LoadedRoof','WetSwim','Impact','BankStop') {
        Add-CrewImpactCase $row $Report.terrain $Driver $other
        return $row
    }
    if ($Case -cin 'Roof','Swim') {
        $t=$Report.terrain
        $m=$t.movement
        if ($t.status -cne 'PASS' -or $t.trial -cne $Case -or $t.driver -cne $Driver -or $t.walker -cne $other -or
            $m.status -cne 'PASS' -or $m.paired -lt 1) { throw 'Missing paired terrain motion.' }
        $row.paired=$m.paired
        if ($Case -ceq 'Roof') {
            if ($m.distanceM -le 0 -or $m.peerVisibleMoving -lt 1 -or $m.jumpRiseM -le 0 -or
                $m.releasedMps -le 0) { throw 'Missing roof ride and release.' }
            $row.distanceM=$m.distanceM
            $row.jumpRiseM=$m.jumpRiseM
        } else {
            if ($m.swimReachM -lt .65 -or $m.pairedDeep -lt 2 -or $m.treadSeconds -lt 30) { throw 'Missing deep swim.' }
            $row.swimReachM=$m.swimReachM
            $row.treadSeconds=$m.treadSeconds
        }
        return $row
    }
    $c=$Report.controls
    if ($c.status -cne 'PASS' -or $c.trial -cne 'Cabin' -or $c.driver -cne $Driver -or
        $c.walker -cne $other -or $c.truck -le 0) { throw 'Missing paired cabin.' }
    if ($Case -cin 'Map','Zoom') {
        $m=$c.mapDrive
        if ($m.status -cne 'PASS' -or $m.driver -cne $Driver -or $m.passenger -cne $other -or
            $m.truck -ne $c.truck -or $m.$Driver.presses -ne 1 -or $m.$Driver.released -isnot [bool] -or
            !$m.$Driver.released -or $m.$other.mapM -lt 2 -or $m.$other.movingRepaints -lt 3) { throw 'Missing map updates.' }
        $row.mapM=$m.$other.mapM
        $row.movingRepaints=$m.$other.movingRepaints
        if ($Case -ceq 'Zoom') {
            $z=$c.navigation.zoom
            if ($z.status -cne 'PASS' -or $z.driver -cne $Driver -or $z.passenger -cne $other -or
                $z.truck -ne $c.truck -or $z.parked -isnot [bool] -or !$z.parked -or
                $z.$Driver.scrolls -ne 0 -or $z.$other.scrolls -ne 4 -or $z.$other.resets -ne 4 -or
                ($z.$other.levels -join ',') -cne '4,8,4,2,4') { throw 'Missing parked passenger zoom steps.' }
            $row.parkedZoom=$z.$other.levels
        }
    } elseif ($Case -cin 'GripMove','GripLoad','BrakeDrive') {
        Add-CrewRideCase $row $c $Driver $other
    } elseif ($Case -ceq 'Wheel') {
        . "$PSScriptRoot/../../live/Local/Proof/WheelImages.ps1"
        . "$PSScriptRoot/../../live/Local/Proof/WheelPhoto.ps1"
        $w=$c.wheelScreens
        $s=$w.steps
        if ($w.status -cne 'PASS' -or $w.driver -cne $Driver -or $w.walker -cne $other -or
            $w.driverChecks -lt 6 -or $s.Count -ne 6 -or
            ($s.action -join ',') -cne 'Camera,Camera,Map,Map,Compendium,Photo') { throw 'Incomplete walking wheel sequence.' }
        Assert-WheelImages $w.visual
        Assert-WheelPhoto $w.photo $s[5].modal
        if ($s[0].neutralMs -lt 220 -or $s[0].highlightMs -lt 150 -or $s[0].neutralMs+$s[0].highlightMs -gt 4800 -or
            $s[0].frames -lt 4) { throw 'Missing sustained Q centre and selection.' }
        foreach ($i in 0..5) {
            foreach ($n in $s[$i].frames,$s[$i].neutralMs,$s[$i].highlightMs) {
                if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0) { throw 'Invalid Q frame or duration.' }
            }
            if ($i -and ($s[$i].neutralMs -or $s[$i].highlightMs)) { throw 'Expected a quick Q action after the first.' }
            if ($s[$i].first -isnot [bool] -or $s[$i].first -ne ($i -ne 0) -or $s[$i].frames -lt 2 -or
                $s[$i].shutter -isnot [bool] -or $s[$i].shutter) {throw 'Missing Q release or view change.'}
            if ($i -ge 4 -and ($s[$i].observations -lt 2 -or $s[$i].exitKey -cne 'escapeKey')) {
                throw 'Missing a safe wheel screen exit.'
            }
        }
        if ($s[2].inset -isnot [bool] -or !$s[2].inset -or $s[2].paints -lt 1 -or $s[3].inset -isnot [bool] -or
            $s[3].inset -or $s[4].modal -cne 'StateCompendiumMenu' -or
            $s[5].modal -cnotin 'StatePhotoModeMenu','StatePolaroidModeMenu' -or
            !(Test-CrewMeasure $s[5].originM) -or $s[5].originM -gt .25 -or
            !(Test-CrewMeasure $s[5].angle) -or $s[5].angle -gt 2) { throw 'Unconfirmed wheel action or Photo origin.' }
        $row.driverChecks=$w.driverChecks
        $row.visibleActions=$w.visual.available.Count
        $row.cameraGoldPixels=$w.visual.pixels.Camera.toGold
        $row.photo=$s[5].modal
        $row.photoFrames=$w.photo.frames
        $row.maxPhotoM=$w.photo.maxOriginM
        $row.maxPhotoDegrees=$w.photo.maxAngle
        $row.originM=$s[5].originM
        $row.angle=$s[5].angle
    } elseif ($Case -cin 'Trail','TrailFinish') {
        $t=$c.trailDrive
        if ($t.status -cne 'PASS' -or $t.driver -cne $Driver -or $t.walker -cne $other -or $t.truck -ne $c.truck -or
            $t.trail -le 0 -or !$t.sequence -or $t.credit -cne 'UNVERIFIED') { throw 'Missing passenger trail checkpoint.' }
        if ($Case -ceq 'TrailFinish') {
            $finish=$Report.trailFinish
            $session=$finish.session
            if ($t.scope -cne 'full trail and passenger session finish' -or $finish.trail -ne $t.trail -or
                $finish.outcome -cne 'Finish' -or $finish.credit -cne 'UNVERIFIED' -or
                $session.status -cne 'PASS' -or $session.scope -cne 'Hill Crew session only' -or
                $t.session.counted -isnot [bool] -or !$t.session.counted) { throw 'Missing native finish and matching rider.' }
            foreach ($v in $session.before,$session.after,$session.matchedCheckpoints,$finish.passengerNotices,
                $finish.checkpoints,$t.session.finish,$t.session.count,$t.sequence,$session.player,$session.seat) {
                if (($v -isnot [int] -and $v -isnot [long]) -or $v -lt 0) { throw 'Invalid passenger count.' }
            }
            if ($session.before+1 -ne $session.after -or $session.after -ne $t.session.count -or
                $session.player -lt 1 -or $session.seat -lt 1 -or $session.seat -gt 3 -or
                $t.session.finish -ne $t.sequence -or $session.matchedCheckpoints -lt 1 -or
                $session.matchedCheckpoints -gt $finish.checkpoints -or $finish.passengerNotices -lt 3) {
                throw 'Audience or session score differs across the two recordings.'
            }
            foreach ($b in $t.banner,$session.banner) {
                foreach ($v in $b.sequence,$b.paints,$b.ms,$b.maxGapMs) {
                    if ($v -isnot [int] -and $v -isnot [long]) { throw 'Invalid banner count.' }
                }
                if ($b.retained -isnot [bool] -or !$b.retained -or $b.sequence -ne $t.sequence -or
                    $b.paints -lt 20 -or $b.ms -lt 3500 -or $b.ms -gt 5000 -or $b.maxGapMs -gt 500 -or
                    ($b.paints-1)*$b.maxGapMs -lt $b.ms) { throw 'Lost the finish message or the session count.' }
            }
            $row.rideCount=$session.after
            $row.checkpoints=$session.matchedCheckpoints
            $row.paints=$session.banner.paints
        }
        $row.trail=$t.trail
        $row.credit=$t.credit
    } else { throw 'Unhandled signed-in scenario.' }
    return $row
}
