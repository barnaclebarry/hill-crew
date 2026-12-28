#Requires -Version 7.2
# Synthetic scoring checks only. Does not start the game, queue controls, read
# a local profile or certify a real field walk.
$ErrorActionPreference='Stop'
$local=Join-Path $PSScriptRoot '../../live/Local'
. "$local/Monitor.ps1"
. "$local/Proof/Exercise.ps1"
. "$local/Proof/Rescue.ps1"
. "$local/Proof/Controls.ps1"
. "$local/Proof/TraverseTrial.ps1"

function New-TraversalPair($Driver,[int]$Frame,[int]$Distance,[string]$Stage,[int]$Drive=0) {
    $driverOwner=if ($Driver -ceq 'Host') { 1 } else { 2 }
    $who=3-$driverOwner
    $moving=$Stage -cin 'Out','Home'
    $pair=@{}
    foreach ($role in 'Host','Guest') {
        $me=if ($role -ceq 'Host') { 1 } else { 2 }
        $mode=if ($me -eq $who) { 'Walking' } else { 'Driving' }
        $body=@{
            x=0; y=0; z=$Distance; frame=$Frame; speed=5*[int]$moving; owner=$who; truck=123; goal=65
            right=0; ahead=[int]$moving; jump=$false; sprint=$moving; grounded=$true; floor=$true
            clear=$true; gap=.04; water=0; issue=''; phase='Grounded'; stage=$Stage; poseError=.005
            turns=2; detours=0; waits=0; lastWait=''; lastBlock='Water'; rejected=1; uphillM=0; maxSlope=0
        }
        $pair[$role]=@{
            run='trace'; pid=288+$me; me=$me; tick=$Frame; atMs=4000+200*$Frame; mode=$mode; paused=$false
            current=124; view=@{mode=$mode; truck=123; first=$true; worldYaw=0}; motion=$body; traversal=$body
            people=@(
                @{owner=$who; x=0; y=.91; z=$Distance; visible=$true; seated=$false; carrying=$false
                  mesh=$true; supported=$true; drawnLayer=$true}
                @{owner=$driverOwner; x=4; y=1; z=-$Drive; seated=$true}
            )
            cars=@(
                @{owner=$who; id=123; x=0; y=0; z=0; cable=@{generation=1}}
                @{owner=$driverOwner; id=124; x=4; y=0; z=-$Drive; cable=@{generation=1}}
            )
        }
    }
    return $pair
}

# The physical truck appeared parked 638 ms after a stall, rolled backward
# at 1.29 m/s, then came to rest at about 5 seconds on both clients.
function New-RollbackPair([int]$At,[double]$Speed=0) {
    $pair=New-TraversalPair Host 1 0 Home
    $pair.Guest.mode='Driving'
    $pair.Guest.current=123
    foreach ($v in $pair.Values) {
        $v.atMs=10000+$At
        $v.cars[0].speed=0
        $v.cars[1].speed=$Speed
        $v.cars[1].throttle=0
        $v.cars[1].steering=0
    }
    return $pair
}

# Reverse is a real, separate driving action. Repeated or unsettled views
# cannot move the parking baseline or start the walking score.
function New-ParkingPair([int]$At,[double]$South,[switch]$AtBank) {
    $p=New-RollbackPair $At
    foreach ($s in $p.Values) {
        $s.traversal=$null
        $s.view.truck=$s.current
        $s.view.generation=1
        $s.offer=@{kind='Exit';truck=$s.current;generation=1}
        $s.inputMap='Driving'
        foreach ($c in $s.cars) {
            $c.stock=@{brake=0;facing=@{x=0;y=0;z=1}}
            $c.steering=$c.throttle=0
            if ($AtBank) {
                if ($c.id -eq 124) { $c.x=-4.47; $c.z=-.142-$South }
            } elseif ($c.id -eq 123) { $c.z=-$South }
        }
        foreach ($a in $s.people) {
            $a.mesh=$a.supported=$a.drawnLayer=$a.hiddenInSeat=$a.seated=$true
            $a.visible=$false
            $a.carrying=$false
            if ($AtBank) {
                if ($a.owner -eq 1) { $a.x=-4.47; $a.z=-.142-$South }
            } elseif ($a.owner -eq 2) { $a.z=-$South }
        }
    }
    return $p
}
& {
    $state=@{reverses=0;time=0;logged=0;walker='Guest'}
    function Wait-FieldFact($Dir,$Name,$Accept,$Timeout) {
        for ($i=0;$i -lt 35;$i++) {
            $state.time+=200
            $s=if ($state.walker -eq 'Guest') { New-ParkingPair $state.time (7.13*$state.reverses) }
               else { New-ParkingPair $state.time $state.south[$state.reverses] -AtBank }
            if (& $Accept $s) { return $s }
        }
        throw "Synthetic timeout $Name."
    }
    function Send-FieldAction($Dir,$Role,$Action) {
        if ($Role -ne $state.walker -or $Action -ne 'reverse') { throw 'Unexpected input during parking.' }
        $state.reverses++
    }
    function Save-RescueCheckpoint($Dir,$Name,$Pair) { $state.logged++ }
    $parking=Invoke-TraverseParking 'fixture' Guest
    if ($state.reverses -ne 5 -or $state.logged -ne 6 -or $parking.report.southM -ne 35.65 -or
        $parking.report.settledMs -lt 1200 -or $parking.cabin.z -ne 0) { throw 'Incorrect measured parking.' }
    # Replay the five measured southward displacements. The sixth stock
    # reverse moved only 2 cm and must never be requested for this route.
    foreach ($end in 23.383,21,26) {
        $state=@{reverses=0;time=0;logged=0;walker='Host';south=@(0,8.45,13.67,17.76,20.906,$end)}
        try {
            $parking=Invoke-TraverseParking 'fixture' Host -AtBank
            if ($end -ne 23.383 -or !$parking.report.atBank -or $parking.report.southM -ne 23.38 -or
                $parking.report.settledMs -lt 1200 -or $parking.cabin.z -ne 0) { throw 'Incorrect measured bank stop.' }
        } catch {
            if ($end -eq 23.383 -or $_.Exception.Message -notmatch 'southbound parking|outside the surveyed bank') { throw }
        }
        if ($state.reverses -ne 5 -or $state.logged -ne 6) { throw 'Wrong number of bank stops.' }
    }
}
foreach ($bad in @(@{Driver='Host'},@{DistanceM=250},@{Climb=$true},@{ParkFirst=$true})) {
    $options=@{Driver='Guest';DistanceM=1000;ParkAtBank=$true}
    foreach ($key in $bad.Keys) { $options[$key]=$bad[$key] }
    try { Invoke-CrewTraverseTrial 'fixture' @options; throw 'Accepted an invalid bank option.' }
    catch { if ($_.Exception.Message -notmatch 'Bank parking requires') { throw } }
}
$initial=New-ParkingPair 0 0
foreach ($fault in 'push','brake','shift','turn','gap','split','invalid') {
    $window=@{}
    foreach ($at in 500,900,1300,1700) {
        $pair=New-ParkingPair $at 34
        if ($fault -eq 'split') { $pair.Host.cars[0].z+=.14 }
        if ($at -eq 1300) {
            switch ($fault) {
                push  { $pair.Guest.cars[0].speed=.08 }
                brake { $pair.Guest.cars[0].stock.brake=1 }
                shift { $pair.Host.cars[0].z+=.08 }
                turn  { $pair.Host.cars[0].steering=.09 }
                invalid { $pair.Guest.cars[0].speed=[double]::NaN }
            }
            if ($fault -eq 'gap') { continue }
        }
        if (Test-TraverseParked $window $pair $initial Guest 10000) { throw "False parking dwell on $fault." }
    }
}
foreach ($fault in 'wrong','stuck','long','lateral','other','replaced') {
    $pair=New-ParkingPair 500 35
    switch ($fault) {
        wrong { $pair.Host.cars[0].z=35 }
        stuck { $pair.Guest.cars[0].z=-1 }
        long { $pair.Host.cars[0].z=-51 }
        lateral { $pair.Guest.cars[0].x=11 }
        other { $pair.Host.cars[1].z=-2 }
        replaced { $pair.Host.cars[0].cable.generation=2 }
    }
    try {
        $null=Test-TraverseParked @{} $pair $initial Guest 10000
        $null=Measure-TraverseParking $initial $initial $pair Guest
        throw "False parking arrival on $fault."
    } catch { if ($_.Exception.Message -notmatch 'southbound parking|spectator moved') { throw } }
}
try { Invoke-CrewTraverseTrial 'fixture' Host -DistanceM 250 -ParkFirst; throw 'Accepted a short parking walk.' }
catch { if ($_.Exception.Message -notmatch 'separate kilometre') { throw } }
# A point 1,000 m south of the cabin is only 965 m from this parked truck.
$start=New-TraversalPair Host 0 -34 Out
$short=New-TraversalPair Host 2000 -1000 Rest
foreach ($pair in $start,$short) {
    foreach ($v in $pair.Values) { $v.cars[0].z=-35; $v.traversal.goal=1000 }
}
$score=New-TraverseScore $start Host 1000
if ($score.report.checks -or $score.report.furthestM) { throw 'Credited setup travel.' }
$score.moving=5
Add-TraverseSample $score $short
if ($score.pause -or $score.report.furthestM -ne 965 -or $score.report.reachedM) { throw 'Counted the setup drive.' }
Write-Output 'PASS bounded pre-exit parking, paired rest and rejection cases.'
$window=@{}
foreach ($case in @(@(454,.21),@(638,.11),@(737,.08),@(987,.41),@(1519,1.29),@(4967,0))) {
    if (Test-ClimbSettled $window (New-RollbackPair @case) Host 124 10000) { throw 'Accepted a rolling truck.' }
}
foreach ($ms in 5167,5367,5567,5767,5967,6167) {
    $ready=Test-ClimbSettled $window (New-RollbackPair $ms) Host 124 10000
    if ($ready -ne ($ms -eq 6167)) { throw 'Missing the continuous rest interval.' }
}
foreach ($fault in 'gap','motion','peer','throttle','steer') {
    $window=@{}
    foreach ($ms in 500,900,1300,1700) {
        $pair=New-RollbackPair $ms
        if ($ms -eq 1300) {
            if ($fault -eq 'gap') { continue }
            switch ($fault) {
                motion { $pair.Host.cars[1].x+=.3 }
                peer { $pair.Guest.cars[1].speed=.17 }
                throttle { $pair.Guest.cars[1].throttle=1 }
                steer { $pair.Guest.cars[1].steering=.35 }
            }
        }
        if (Test-ClimbSettled $window $pair Host 124 10000) { throw "False rest on $fault." }
    }
}
Write-Output 'PASS neutral coast, rollback and continuous rest before the second E exit.'

function Assert-TraversalRejection($Score,$Pair,[string]$Expected,[switch]$Drive) {
    try {
        if ($Drive) { Set-TraverseDriveResult $Score $Pair }
        else { Add-TraverseSample $Score $Pair }
    } catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        return
    }
    throw "Accepted invalid $Expected observation."
}

foreach ($driver in 'Host','Guest') {
    $start=New-TraversalPair $driver 0 1 'Out'
    $score=New-TraverseScore $start $driver 65
    $walker=$score.report.walker
    for ($i=1;$i -lt 65;$i++) {
        Add-TraverseSample $score (New-TraversalPair $driver $i ($i+1) 'Out')
    }
    # Real cabin run. The capsule had stopped while the observer was still
    # interpolating its final 27 cm. Do not use this as the departure baseline.
    $lag=New-TraversalPair $driver 65 66 'Rest'
    $lag[$driver].people[0].z=65.73
    Add-TraverseSample $score $lag
    if ($score.pause) { throw 'Started dwell on a moving peer.' }
    $far=New-TraversalPair $driver 66 66 'Rest'
    Add-TraverseSample $score $far
    $score.driveStart=$far
    Assert-TraversalRejection $score $far 'did not move away' -Drive
    $moved=New-TraversalPair $driver 67 66 'Rest' 8
    $moved[$driver].people[0].z=66.26
    Assert-TraversalRejection $score $moved 'did not move away' -Drive
    $moving=New-TraversalPair $driver 67 66 'Rest' 5
    Add-TraverseSample $score $moving
    Set-TraverseDriveResult $score $moving
    for ($i=68;$i -le 130;$i++) {
        Add-TraverseSample $score (New-TraversalPair $driver $i (133-$i) 'Home' 5)
    }
    $bad=New-TraversalPair $driver 131 2 'Done' 5
    $bad[$walker].traversal.floor=$false
    Assert-TraversalRejection $score $bad 'supported arrival'
    $done=New-TraversalPair $driver 132 2 'Done' 5
    Add-TraverseSample $score $done
    if ($score.phase -cne 'Done' -or $score.report.stationary -cne 'PASS' -or
        $score.report.farPeer -cne 'Visible' -or $score.report.farGapM -ne 0 -or $score.report.farFloorGapM -ne .04 -or
        $score.report.homewardM -lt 60 -or $score.report.reachedM -lt 65 -or
        $score.report.motorBoundary -cne 'UNRUN' -or $score.report.truckClimb -cne 'UNRUN' -or
        ($score.report.milestones -join ',') -cne '50,59,61') { throw 'Incomplete synthetic return.' }
    $score=New-TraverseScore $start $driver 65
    Add-TraverseSample $score (New-TraversalPair $driver 1 2 'Out')
    $bad=New-TraversalPair $driver 2 60 'Out'
    Assert-TraversalRejection $score $bad 'continuity'
    $bad=New-TraversalPair $driver 2 3 'Out'
    $bad[$driver].people[0].z=30
    Assert-TraversalRejection $score $bad 'Peer diverged'
    $bad=New-TraversalPair $driver 2 3 'Out'
    $bad[$walker].traversal.stage='Blocked'
    Assert-TraversalRejection $score $bad 'Traversal blocked'
    $bad=New-TraversalPair $driver 2 3 'Out'
    $bad[$walker].view.first=$false
    Assert-TraversalRejection $score $bad 'Camera'
    $bad=New-TraversalPair $driver 2 3 'Out'
    $bad[$walker].mode=$bad[$walker].view.mode='Driving'
    Assert-TraversalRejection $score $bad 'Unexpected return'
}
Write-Output 'PASS traversal scoring, both roles, simulated 65 m round trip, measured arrival lag and 16 negative cases.'

$course=@{start=@{x=1;y=2;z=3}; top=@{x=1;y=3;z=4}; axis=@{x=0;y=0;z=1}}
$truck=@{x=1;y=2;z=1; speed=.03; throttle=1; stock=@{facing=@{x=0;y=0;z=1}}}
$axle=@{matched=$true;side=0;along=.25;frame=1}
$climb=Get-ClimbDriveSample $course $truck $truck 0 $axle
if (!$climb.stopped -or $climb.crossed -or $climb.command -cne 'ahead') { throw 'Missed loaded truck at the lip.' }
foreach ($case in 'OffLine','Rolling','Coasting','Distant','Crossed','Missed') {
    $bad=$truck.Clone()
    switch ($case) {
        OffLine { $bad.x=3 }
        Rolling { $bad.speed=.82 }
        Coasting { $bad.throttle=0 }
        Distant { $bad.z=-6 }
        Crossed { $bad.z=4.5; $bad.y=3 }
        Missed { $bad.stock=@{facing=@{x=1;y=0;z=0}} }
    }
    $fixture=if ($case -eq 'OffLine') { @{matched=$false} } else { $axle }
    $obs=Get-ClimbDriveSample $course $bad $bad 0 $fixture
    if ($obs.stopped -or $obs.crossed -ne ($case -eq 'Crossed')) { throw "Incorrect truck claim for $case." }
}
Write-Output 'PASS simulated same-slope truck comparison and six negative controls.'

# A host's local lastConfirmedInput was neutral even during real acceleration.
$local=$truck.Clone()
$local.throttle=0
if (!(Get-ClimbDriveSample $course $local $truck 0 $axle).stopped -or
    (Get-ClimbDriveSample $course $truck $local 0 $axle).stopped) { throw 'Scored stale driver throttle.' }
$local.z=-25
$local.stock=@{facing=@{x=-.18;y=0;z=.984}}
if ((Get-ClimbDriveSample $course $local $truck .49).command -cne 'ahead') { throw 'Steering overshoot.' }
$local.speed=7
if ((Get-ClimbDriveSample $course $local $truck 0).command -cne 'rollRight') { throw 'Lost steering on coast.' }
Write-Output 'PASS replicated driver throttle, steering lead and coast steering.'

# Driver orientation and vehicle origin relative to the cabin bank from
# the field run. The two contact patches below are simulated observations.
$bank=@{start=@{x=0;y=0;z=0}; top=@{x=0;y=4.39;z=4.92}; axis=@{x=0;y=0;z=1}}
$tilted=@{id=42; x=1.5006;y=1.20;z=1.821;speed=.001;throttle=1
    stock=@{facing=@{x=-.332;y=.6728876;z=.66117}}}
$leftTyre=@{local=@{x=-.80;y=.35;z=1.4};point=@{x=.28;y=2.24;z=2.52};normal=@{x=0;y=.73;z=-.68}}
$rightTyre=@{local=@{x=.80;y=.35;z=1.4};point=@{x=1.76;y=2.84;z=3.05};normal=@{x=0;y=.73;z=-.68}}
$stamp=@{stage='Truck';frame=12;truck=42;patches=@($leftTyre,$rightTyre)}
$contact=Get-ClimbAxle $bank $tilted $stamp
$onBank=Get-ClimbDriveSample $bank $tilted $tilted 0 $contact
if (!$onBank.stopped -or $onBank.entered -or !$contact.matched -or
    [math]::Abs($onBank.yaw+26.65) -gt .1 -or [math]::Abs($contact.grade-42.97) -gt .1 -or
    [math]::Abs($onBank.heading-.894) -gt .002 -or [math]::Abs($onBank.pitch-42.29) -gt .1 -or
    (Get-ClimbDriveSample $bank $tilted).stopped) { throw 'Confused slope pitch, yaw or missing tyre contact.' }
$descending=$stamp.Clone()
$descending.patches=@($leftTyre.Clone(),$rightTyre.Clone())
foreach ($w in $descending.patches) { $w.normal=@{x=0;y=.73;z=.68} }
if ((Get-ClimbAxle $bank $tilted $descending).grade -ge 0) { throw 'Lost the sign of a downhill tyre normal.' }
foreach ($fault in 'one','rear','wrong','far','side') {
    $bad=$stamp.Clone()
    $patch=$leftTyre.Clone()
    $bad.patches=@($patch,$rightTyre)
    switch ($fault) {
        one { $bad.patches=@($rightTyre) }
        rear { $patch.local=@{x=-.80;y=.35;z=-1.4} }
        wrong { $bad.truck=43 }
        far { $patch.point=@{x=0;y=0;z=41} }
        side { $patch.point=@{x=1.41;y=2.24;z=2.52} }
    }
    if ((Get-ClimbAxle $bank $tilted $bad).matched) { throw "Accepted bad front contact $fault." }
}
Write-Output 'PASS a 42.29 degree pitched truck, horizontal yaw projection and five invalid contact samples.'

# Actual cabin stall translated to local metres. The chassis was outside
# the strip. The nearer front tyre and the loaded axle centre were inside.
$skew=@{start=$bank.start;top=@{x=-4.0969;y=4.3928;z=2.7243};axis=@{x=-.832703;y=0;z=.55372}}
$nose=@{id=42;x=-.7723;y=1.2682;z=2.3239;speed=.0321;throttle=1
    stock=@{facing=@{x=-.73247;y=.676673;z=.074846}}}
$feet=$stamp.Clone()
$feet.patches=@(
    @{local=$leftTyre.local;point=@{x=-2.0363;y=2.0562;z=1.705};normal=@{x=.704979;y=.70873;z=-.026579}}
    @{local=$rightTyre.local;point=@{x=-1.8909;y=2.0257;z=3.2079};normal=@{x=.66666;y=.740689;z=-.083333}}
)
$landed=Get-ClimbAxle $skew $nose $feet
$stop=Get-ClimbDriveSample $skew $nose $nose .101 $landed
if (!$stop.stopped -or $stop.side -lt 1.5 -or [math]::Abs($landed.signedSide-.9582) -gt .001 -or
    [math]::Abs($landed.along-2.9953) -gt .001 -or [math]::Abs($landed.grade-39.69) -gt .01 -or
    [math]::Abs($stop.yaw+27.79) -gt .01) { throw 'Misread the angled front tyre contacts.' }
# The second run came within 11 mm of the 1.35 m edge. Cross it in
# one-centimetre increments while the nearer tyre stays on the bank.
foreach ($shift in .39,.01) {
    foreach ($p in $feet.patches) { $p.point.x+=$shift*$skew.axis.z; $p.point.z-=$shift*$skew.axis.x }
    if ((Get-ClimbAxle $skew $nose $feet).matched -ne ($shift -eq .39)) { throw 'Rounded the strip boundary.' }
}
Write-Output 'PASS actual oblique tyre projection and a one-centimetre boundary crossing.'

# A measured full-throttle stall ended 3.39 cm outside the strip with
# the crest inside the steering deadband. Replay in bank-relative metres.
foreach ($sign in 1,-1) {
    $stalled=@{x=$sign*1.947019;y=1.00325;z=1.709309;speed=.000083;throttle=1
        stock=@{facing=@{x=$sign*(-.354978);y=.632261;z=.688649}}}
    $miss=@{matched=$false;signedSide=$sign*1.383873;side=1.383873;along=2.823078;grade=38.026}
    $sample=Get-ClimbDriveSample $bank $stalled $stalled 0 $miss
    $toward=if ($sign -gt 0) { 'left' } else { 'right' }
    if ($sample.command -cne $toward -or $sample.stopped) { throw 'Failed to steer into the strip.' }
    $inside=$miss.Clone()
    $inside.matched=$true; $inside.side=1.34; $inside.signedSide=$sign*1.34
    $good=Get-ClimbDriveSample $bank $stalled $stalled 0 $inside
    $idle=Get-ClimbDriveSample $bank $stalled @{throttle=0} 0 $miss
    if ($good.command -cne 'ahead' -or !$good.stopped -or $idle.command -cne 'ahead' -or $idle.stopped) {
        throw 'Changed a valid stall or steered without confirmed throttle.'
    }
}
Write-Output 'PASS measured and mirrored misses, aligned stalls and neutral observer input.'

# Actual approach, projected into a bank-relative reference frame. Saturated
# steering here went on to unload a front wheel and slide across the face.
$edge=$tilted.Clone()
$edge.x=.30
$edge.z=-3.34
$edge.speed=3.62
$edge.stock=@{facing=@{x=-.30;y=.09;z=.9496}}
$braking=Get-ClimbDriveSample $bank $edge $edge .55
if ($braking.command -notin 'coast','rollLeft','rollRight') { throw 'Did not coast on final approach.' }
$edge.x=.84
$edge.z=.80
$edge.speed=3.52
$edge.stock=@{facing=@{x=.105;y=.64;z=.7612}}
if ((Get-ClimbDriveSample $bank $edge $edge .02).command -cne 'ahead') { throw 'Held lock up the bank.' }
$edge.x=1.48
if ((Get-ClimbDriveSample $bank $edge $edge .02).command -cne 'left') { throw 'Failed to correct a lateral miss.' }
Write-Output 'PASS measured bank approach, straight ascent and lateral correction.'

# Measured approaches in bank-relative metres. The two missed runs kept
# adding lock through a fast turn. The slower corrections passed in play.
$bend=$bank.Clone()
$bend.truckLength=37.44
$bend.truckGuide=@(0)*22+@(2.8)*10+@(2.24,1.68,1.12,.56,0,0,0)
foreach ($row in @(
    @(-14.596,2.2154,4.528,-.12850,-.01935,.99152, .25445,'coast'),
    @( -7.420,3.2243,3.648,-.06572, .00628,.99782,-.58298,'ahead'),
    @( -8.400,2.6683,4.631,-.05052, .01782,.99856,-.27491,'rollLeft'),
    @(-12.592,2.9486,4.031,-.16271,-.07221,.98403, .07399,'right')
)) {
    $z,$x,$speed,$fx,$fy,$fz,$rate,$expected=$row
    $cab=@{x=$x;y=0;z=$z;speed=$speed;throttle=1;stock=@{facing=@{x=$fx;y=$fy;z=$fz}}}
    $sample=Get-ClimbDriveSample $bend $cab $cab $rate
    if ($sample.command -cne $expected -or $sample.stopped) { throw "Unexpected steering at $z m." }
}
Write-Output 'PASS four measured bends preserve pedal choice and release excess steering.'

# Relative samples from the short re-acceleration before an outside bend.
# Keep the same steering in either direction. Only an existing coast may
# carry through the peak, and the 3.8 m/s floor must hand back throttle.
foreach ($sign in 1,-1) {
    $arc=$bend.Clone()
    $arc.truckGuide=@(0)*39
    foreach ($k in 13..19) { $arc.truckGuide[$k]=$sign*.56*($k-12) }
    $arc.truckGuide[20]=$sign*3.92
    $arc.truckGuide[21]=$sign*3.36
    $arc.truckGuide[22]=$sign*2.8
    $rolling=$false
    $turn=if ($sign -gt 0) { 'right' } else { 'left' }
    $roll=if ($sign -gt 0) { 'rollRight' } else { 'rollLeft' }
    foreach ($sample in @(
        @(-24.206,1.101,4.411,29.523,-.149,'coast','coast'),
        @(-23.802,1.301,4.279,27.736,-.245,'ahead','coast'),
        @(-23.401,1.485,4.185,26.225,-.257,$turn,$roll),
        @(-23.094,1.627,4.133,25.827,-.144,'ahead','coast')
    )) {
        $z,$x,$speed,$yaw,$rate,$raw,$expected=$sample
        $r=$sign*$yaw*[math]::PI/180
        $car=@{x=$x*$sign;y=0;z=$z;speed=$speed;throttle=0;steering=0
            stock=@{facing=@{x=[math]::Sin($r);y=0;z=[math]::Cos($r)}}}
        $normal=Get-ClimbDriveSample $arc $car $car ($sign*$rate)
        $step=Get-ClimbDriveSample $arc $car $car ($sign*$rate) -Rolling $rolling
        if ($normal.command -cne $raw -or $step.command -cne $expected -or $step.entered -or $step.stopped) {
            throw "Unexpected bend input at $z m ($sign): $($normal.command) / $($step.command)."
        }
        $rolling=$step.command -cin 'coast','rollLeft','rollRight'
    }
    foreach ($test in @(@(-23.10,3.8),@(-22.15,4.2),@(-5.0,3.0))) {
        $car.z,$car.speed=$test
        if ((Get-ClimbDriveSample $arc $car -Rolling $true).command -cin 'coast','rollLeft','rollRight') {
            throw 'Held coast below speed floor, past the shoulder or on approach.'
        }
    }
    # Two distinct misses. In one, the steering stayed neutral while the
    # nose pointed out. In the other it wound farther out under coast.
    # Keep the observed pedal in each case and mirror the entire bend.
    $inward=if ($sign -gt 0) {'left'} else {'right'}
    foreach ($row in @(
        @(-22.653,1.799,4.018,27.098,-.040,$true,$inward),
        @(-22.300,1.988,4.017,27.166,-.006,$false,$inward),
        @(-22.725,1.909,4.558,14.562,-.194,$true,$roll),
        @(-22.287,2.028,4.501,14.693,-.053,$true,'coast'),
        @(-22.645,1.799,4.024,26.321,-.019,$true,$inward),
        @(-22.653,1.799,3.800,27.098,-.040,$true,'ahead')
    )) {
        $z,$x,$speed,$yaw,$rate,$rolling,$expected=$row
        $r=$sign*$yaw*[math]::PI/180
        $car=@{x=$x*$sign;y=0;z=$z;speed=$speed;throttle=0;steering=0
            stock=@{facing=@{x=[math]::Sin($r);y=0;z=[math]::Cos($r)}}}
        $step=Get-ClimbDriveSample $arc $car $car ($sign*$rate) -Rolling $rolling
        if ($step.command -cne $expected -or $step.stopped -or $step.entered -or $step.crossed) {
            throw "Incorrect approach at the second peak ($sign, $z m) $($step.command)."
        }
    }
    $car.speed=4.018
    $arc.truckGuide[21]=$sign*3.92
    if ((Get-ClimbDriveSample $arc $car $car ($sign*-.040) -Rolling $true).command -cne 'ahead') {
        throw 'Turned early without a measured return bend.'
    }
}
Write-Output 'PASS mirrored guide peaks, low-speed restart and unrestricted bank approach.'

# At the first real approach obstruction, the truck was within 21 cm of
# the line with full throttle and zero speed, but 22 m short of the bank.
$blocked=$truck.Clone()
$blocked.x=1.20
$blocked.z=$course.start.z-22.03
$route=$course.Clone()
$route.truckLength=36.18
$route.truckGuide=@(0,1,2,2.8,2,0)
$right=Get-ClimbDriveSample $route $blocked
$route.truckGuide=@(0,-1,-2,-2.8,-2,0)
$left=Get-ClimbDriveSample $route $blocked
if ($right.stopped -or $left.stopped -or $right.command -cne 'right' -or $left.command -cne 'left' -or
    (Get-ClimbDriveSample $route $truck).command -cne 'ahead') { throw 'Confused approach with the bank.' }
Write-Output 'PASS early tree obstruction, both detours and final re-alignment at the bank.'

# Mirror Unity's long-lived reader while the supervisor refreshes the drive
# transcript. Replacing this file caused intermittent access-denied errors.
$journal=Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
$reader=$null
try {
    Add-ClimbCommand $journal start
    $rejected=$false
    try { Add-ClimbCommand $journal start } catch { $rejected=$true }
    if (!$rejected) { throw 'Accepted an existing drive transcript.' }
    $reader=[IO.FileStream]::new($journal,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
    foreach ($i in 1..25) {
        foreach ($direction in 'left','ahead','rollRight','coast','rollLeft','right') {
            Add-ClimbCommand $journal $direction
        }
    }
    Add-ClimbCommand $journal stop
    $rows=[IO.File]::ReadAllText($journal)
    if ($rows -cne ('0'+('LWD0AR'*25)+'X')) { throw 'Dropped a truck control command.' }
} finally {
    if ($reader) { $reader.Dispose() }
    [IO.File]::Delete($journal)
}
Write-Output 'PASS 151 drive appends with the Unity reader open.'

$path=Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
try {
    Add-TraverseLog $path 'a'
    $reader=[IO.File]::Open($path,'Open','Read','ReadWrite')
    try { Add-TraverseLog $path 'b' } finally { $reader.Dispose() }
    if ($IsWindows) {
        $reader=[IO.File]::OpenRead($path)
        $denied=$false
        try { Add-TraverseLog $path 'bad' } catch [IO.IOException] { $denied=$true }
        finally { $reader.Dispose() }
        if (!$denied) { throw 'Locked journal was ignored.' }
    }
    Add-TraverseLog $path 'c'
    if (([IO.File]::ReadAllLines($path) -join '|') -cne 'a|b|c') { throw 'Duplicate or missing observations.' }
} finally { [IO.File]::Delete($path) }
Write-Output 'PASS reader sharing, bounded journal access and exact sample count.'

$socket=@{truck=12; generation=4; owner=2; index=3; range=10; position=@{x=0;y=1;z=0}}
$driverView=@{me=2;current=12}
$feet=@{x=.98;y=0;z=.1;course=@{sourceSocket=3}}
$closer=$socket.Clone()
$closer.index=4
$closer.position=@{x=.9;y=.5;z=0}
$canSee=@{picker=@{sockets=@($closer,$socket)}}
if ((Get-ClimbPickup $canSee $driverView $feet).index -ne 3) { throw 'Changed side before E pickup.' }
foreach ($invalid in @(@($closer),@($socket,$socket),@($socket.Clone()))) {
    if ($invalid.Count -eq 1 -and $invalid[0].index -eq 3) { $invalid[0].generation=0 }
    $canSee.picker.sockets=$invalid
    try { $null=Get-ClimbPickup $canSee $driverView $feet }
    catch { if ($_.Exception.Message -match 'unique reachable source') { continue }; throw }
    throw 'Accepted an invalid source at the bank.'
}
Write-Output 'PASS exact surveyed source selection and three invalid side socket cases.'
$plan=@{truck=12; generation=4; owner=2; socket=3; range=10; origin=@{x=0;y=1;z=0}}
$hook=@{truck=12; generation=4; socket=3; carrying=$true; hand=@{x=6;y=1;z=8}}
$view=@{hook=$hook; picker=@{carrying=$true; sockets=@($socket)}}
if ((Get-ClimbHookLength $view $plan) -ne 10) { throw 'Lost the exact native rope limit.' }
foreach ($case in 'Long','Offset','Mismatched','Dropped','WrongRange') {
    $bad=@{hook=$hook.Clone(); picker=@{carrying=$true; sockets=@($socket.Clone())}}
    switch ($case) {
        Long { $bad.hook.hand=@{x=6;y=1.50;z=8} }
        Offset { $bad.picker.sockets[0].position=@{x=.7;y=1;z=0} }
        Mismatched { $bad.hook.socket=4 }
        Dropped { $bad.hook.carrying=$false }
        WrongRange { $bad.picker.sockets[0].range=12 }
    }
    try { $null=Get-ClimbHookLength $bad $plan }
    catch {
        if ($_.Exception.Message -notmatch 'source') { throw }
        continue
    }
    throw "Accepted invalid hook climb $case."
}
Write-Output 'PASS physical hand distance at 10 m and five invalid carried ascents.'

# Perpendicular travel at one kilometre. Five metres adds only 1.25 cm.
# Keep the original observation for both peers until ten metres adds 5 cm.
foreach ($driver in 'Host','Guest') {
    $origin=New-TraversalPair $driver 0 1 Out
    $long=New-TraverseScore $origin $driver 1000
    $long.phase='Rest'
    $long.pause=$long.driveStart=New-TraversalPair $driver 1 0 Rest
    $one=New-TraversalPair $driver 2 0 Rest 5
    $two=New-TraversalPair $driver 3 0 Rest 10
    foreach ($pair in $long.driveStart,$one,$two) {
        foreach ($view in $pair.Host,$pair.Guest) {
            $view.people[0].x=1004
            $view.traversal.x=1004
            $view.traversal.goal=1000
        }
    }
    $long.report.drivePulses=1
    Assert-TraversalRejection $long $one 'did not move away' -Drive
    if ((Set-TraverseDriveResult $long $one -AllowSecondPulse) -cne 'SecondPulse' -or
        $long.report.stationary -cne 'UNRUN') { throw 'Accepted a short perpendicular departure.' }
    $long.report.drivePulses=2
    try { Set-TraverseDriveResult $long $one -AllowSecondPulse; throw 'Allowed three pulses.' }
    catch { if ($_.Exception.Message -notlike '*did not move away*') { throw } }
    Set-TraverseDriveResult $long $two -AllowSecondPulse
    if ($long.report.stationary -cne 'PASS' -or $long.report.driveAwayM -ne 10) {
        throw 'Departure was not measured from the original reading.'
    }
}
Write-Output 'PASS one bounded repeat for perpendicular departure on both drivers.'

# A real 250 m attempt stopped at a broad obstacle after 235 m, with the
# walker grounded and still visible. Never promote that to a distance pass.
$origin=New-TraversalPair Host 0 1 Out
$attempt=New-TraverseScore $origin Host 250
$boundary=New-TraversalPair Host 234 235 Out
$boundary.Guest.traversal.goal=250
$boundary.Guest.traversal.lastBlock='Wall'
$boundary.Guest.traversal.rejected=589
$boundary.Guest.traversal.issue='NoProgress:Wall:'
$boundary.Guest.traversal.stage='Blocked'
Assert-TraversalRejection $attempt $boundary 'NoProgress'
if ($attempt.report.lastBlock -cne 'Wall' -or $attempt.report.waits -ne 0 -or $attempt.report.status -ceq 'PASS') {
    throw 'Obstacle was mistaken for a missing ground or a complete walk.'
}
Write-Output 'PASS grounded obstruction at 235 m fails a 250 m goal.'

# Sanitized bearing and height from the cabin's first 46.4 degree bank. The
# aiming frame is the second truck, never the walker's camera.
$incline=@{start=@{x=-32.93;y=1.83;z=21.89}; top=@{x=-35.28;y=4.36;z=23.45}
    axis=@{x=-.8327;y=0;z=.5537}}
$truck=@{x=0;y=0;z=0; speed=.07; throttle=1; stock=@{facing=@{x=-.02;y=0;z=.9998}}}
$aim=Get-ClimbDriveSample $incline $truck
if ($aim.command -cne 'left' -or $aim.stopped) { throw 'The actual bank is left of the parked truck.' }
$truck.x=-31.26
$truck.z=20.78
$truck.y=1.1
$truck.stock.facing=$incline.axis
$aim=Get-ClimbDriveSample $incline $truck $truck 0 $axle
if ($aim.command -cne 'ahead' -or !$aim.stopped -or $aim.side -gt .05) { throw 'Lost the measured ascent line.' }
Write-Output 'PASS steering toward the measured 46.4 degree cabin bank and a synthetic stop on its axis.'
