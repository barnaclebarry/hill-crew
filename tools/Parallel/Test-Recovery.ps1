#Requires -Version 7.2
# A reduced pair from two release-route observations. No user identifiers,
# private traces, credentials, game files, Steam process or network required.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Candidate.ps1"
. "$PSScriptRoot/Recovery.ps1"
$revision='a'*40
$hash='b'*64
$sample=@{
    status='PASS'; revision=$revision; plugin=$hash; loopback=$true; crew=$true; input=$true
    area='R1A1_Valley'; dynamicBodies=2; savesAndMods='unchanged'; cloudCacheChanges=0
    screenSettingsRestored=0; screenSettingsVerified=$true
    hands=@{samples=240;hook=68;drawing=2;neutral=79;pressedIn=13;pressedOut=8;release=1;squeezes=1;stowed=18
        reeling=11;payingOut=6;stalled=0;peakSagM=.218;peakRiseMm=0;maxRigMm=.05;maxContactMm=.05;maxPinMm=0}
    tow=@{
        status='PASS'; route='Hand'; driver='Host'; operator='Guest'
        source=12; sourceSocket=4; destination=13; destinationSocket=3
        release=$true; online='UNRUN'; pullM=.472745; payM=.587997; towardM=.417430
        peers=@{
            Host=@{pullM=.472745;payM=.587997;peak=24399.15;towardM=.417430;idleM=.00012;released=16}
            Guest=@{pullM=.472745;payM=.587997;peak=17370.47;towardM=.417435;idleM=.000004;released=15}
        }
    }
    # Distance endpoint reduced from 65.406 m. Return and truck motion are
    # synthesized independently, including the missing-drive failure below.
    traverse=@{
        status='PASS'; driver='Host'; walker='Guest'; targetM=65; furthestM=65.41; reachedM=65.41
        stepLatency=@{matched=122;sent=122;seen=122;spanMs=30862;medianMs=56;p95Ms=78;worstWindowMs=74;peakMs=114}
        farGapM=.002;farFloorGapM=0;farPeer='Visible'
        homewardM=63.18; maxPeerGapM=1.25; checks=290; driveAwayM=2.6; peerVisible=$true
        milestones=@(50,59,61); stationary='PASS'; returnReason='Ctrl+Home after arrival'
        motorBoundary='UNRUN'; scramble='UNRUN'; mantle='UNRUN'
    }
}
$cases=0
. "$PSScriptRoot/FieldCases.ps1"
foreach ($caseName in 'RollHand','RollQ') {
    $plan=Get-CrewFieldParameters $caseName Guest
    if (!$plan.Tow -or !$plan.RollTarget -or $plan.Driver -cne 'Guest' -or
        $plan.ContainsKey('Controls') -or $plan.ContainsKey('Hand') -ne ($caseName -ceq 'RollHand')) {
        throw 'Unsupervised or misdirected rollover plan.'
    }
    $caught=$false
    try {Get-CrewFieldParameters $caseName Host} catch { $caught=$true }
    if (!$caught) {throw 'Invalid source accepted for the roll.'}
    $example=$sample|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
    $example.seconds=129
    $example.steamBuild='27598189'
    $example.gameBuild='26.12.22_4754739'
    $example.exitCodes=@{Host=0;Guest=0}
    $example.tow.driver='Guest'
    $example.tow.operator='Host'
    $example.tow.route=if ($caseName -ceq 'RollHand') {'Hand'} else {'Walker'}
    $example.tow.roll=@{setup='One lab impulse';truck=13
        Host=@{tick=2703;up=-.061;socket=3;disabled=$false;finalUp=.986;cable=1;attachedSamples=121;uprightSamples=14}
        Guest=@{tick=2706;up=-.062;socket=3;disabled=$false;finalUp=.986;cable=1;attachedSamples=120;uprightSamples=15}}
    $null=Get-CrewFieldProof $caseName Guest $example $revision $hash
    $cases++
    foreach ($change in @(
        {$r.Host.up=.92},{$r.Guest.up=.62},{$r.Host.up='-.1'},{$r.Host.up=[double]::NaN},
        {$r.truck++},{$r.Guest.socket++},{$r.Host.disabled=@{}},{$r.Guest.tick=0},
        {$r.Host.cable=0},{$r.Guest.cable=2},{$r.Guest.finalUp=-.061},{$r.Host.finalUp=$false},
        {$r.Host.uprightSamples=4},{$r.Guest.attachedSamples='120'},
        {$r.setup='manual'},{$row.tow.peers.Guest.peak=0},{$row.exitCodes.Host=1}
    )) {
        $row=$example|ConvertTo-Json -Depth 15|ConvertFrom-Json -AsHashtable
        $r=$row.tow.roll
        & $change
        try { $null=Get-CrewFieldProof $caseName Guest $row $revision $hash }
        catch { $cases++; continue }
        throw "Accepted invalid rolled tow $change"
    }
}
foreach ($visibility in 'Visible','OutsideFrame','NotVisible') {
    $v=$sample|ConvertTo-Json -Depth 7|ConvertFrom-Json
    $v.traverse.farPeer=$visibility
    $v.traverse.peerVisible=$visibility -ceq 'Visible'
    $v.traverse.farGapM=.10
    $v.traverse.farFloorGapM=if ($v.traverse.peerVisible) { .28 } else { -.28 }
    $null=Get-CrewTraversalProof $v $revision $hash Host 65
    $cases++
}
foreach ($driver in 'Host','Guest') {
    $walker=if ($driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $sample.tow.driver=$sample.traverse.driver=$driver
    $sample.tow.operator=$sample.traverse.walker=$walker
    foreach ($kind in 'Hand','Walker','Traverse') {
        $walking=$kind -ceq 'Traverse'
        $sample.tow.route=$kind
        $common=@(
            { $v.revision='c'*40 },{ $v.plugin='d'*64 },{ $v.savesAndMods='changed' },
            { $v.cloudCacheChanges=1 },{ $v.screenSettingsVerified=$false },{ $v.loopback=$false }
        )
        $tow=@(
            { $v.hands.reeling=0 },{ $v.hands.payingOut=0 },{ $v.hands.pressedIn=4 },
            { $v.hands.squeezes=0 },{ $v.hands.squeezes=2 },{ $v.hands.stowed=0 },{ $v.hands.release=0 },{ $v.hands.maxPinMm=[double]::NaN },
            { $v.hands.samples=$true },{ $v.hands.maxRigMm=7 },{ $v.hands.neutral=0 },
            { $v.hands.PSObject.Properties.Remove('peakRiseMm') },{ $v.hands.peakRiseMm=$null },
            { $v.hands.peakRiseMm=-.001 },{ $v.hands.peakRiseMm=2.001 },{ $v.hands.peakRiseMm='0' },
            { $v.hands.peakRiseMm=$false },{ $v.hands.peakRiseMm=[double]::NaN },
            { $v.hands.peakRiseMm=[double]::PositiveInfinity },
            { $v.tow.route='Baseline' },{ $v.tow.driver=$walker },{ $v.tow.operator=$driver },
            { $v.tow.destination=$v.tow.source },{ $v.tow.sourceSocket=0 },{ $v.tow.destinationSocket=0 },
            { $v.tow.release=$false },{ $v.tow.peers.Guest.released=4 },{ $v.tow.peers.Host.idleM=.072 },
            { $v.tow.peers.Host.pullM=0 },{ $v.tow.peers.Guest.payM=0 },
            { $v.tow.peers.Guest.peak=0 },{ $v.tow.peers.Host.towardM=.02 },
            { $v.tow.peers.Guest.towardM=.36+.134 },{ $v.tow.peers.Host.peak=[double]::NaN },
            { $v.tow.peers.Guest.pullM=$true },{ $v.tow.online='PASS' }
        )
        if ($kind -ceq 'Hand') { $tow+={ $v.hands.hook=0 } }
        $travel=@(
            { $v.traverse.stepLatency=$null },{ $v.traverse.stepLatency.matched=21 },
            { $v.traverse.stepLatency.matched=85 },{ $v.traverse.stepLatency.matched=123 },
            { $v.traverse.stepLatency.spanMs=4900 },{ $v.traverse.stepLatency.sent='122' },
            { $v.traverse.stepLatency.peakMs=300; $v.traverse.stepLatency.worstWindowMs=251 },
            { $v.traverse.stepLatency.peakMs=500; $v.traverse.stepLatency.p95Ms=448 },
            { $v.traverse.farPeer='UNRUN' },{ $v.traverse.farPeer=$null },
            { $v.traverse.peerVisible='true' },{ $v.traverse.peerVisible=$false },
            { $v.traverse.farGapM=.101 },{ $v.traverse.farGapM=-.001 },
            { $v.traverse.farGapM=$null },{ $v.traverse.farGapM=[double]::NaN },
            { $v.traverse.farFloorGapM=.281 },{ $v.traverse.farFloorGapM=-.281 },
            { $v.traverse.farFloorGapM=$null },{ $v.traverse.farFloorGapM='0' },
            { $v.traverse.farFloorGapM=[double]::NaN },{ $v.traverse.farFloorGapM=$false },
            { $v.traverse.milestones=@(50,59) },{ $v.traverse.stationary='UNRUN' },
            { $v.traverse.reachedM=59.9 },{ $v.traverse.walker=$driver },
            { $v.traverse.returnReason='Unexpected Driving' },{ $v.traverse.driveAwayM=0 },
            { $v.traverse.homewardM=0 },{ $v.traverse.checks=0 },{ $v.traverse.driver=$walker },
            { $v.traverse.targetM=50 },{ $v.traverse.reachedM=[double]::PositiveInfinity }
        )
        $failures=$common+$(if ($walking) { $travel } else { $tow })
        $json=$sample|ConvertTo-Json -Depth 7 -Compress
        if ($kind -ceq 'Walker') {
            # A carried line is measured even when its hook is outside the frame.
            $v=$json|ConvertFrom-Json
            $v.hands.hook=0
            $v.hands.peakRiseMm=2
            $null=Get-CrewTowProof $v $revision $hash $driver $false
            $cases++
        }
        foreach ($i in -1..($failures.Count-1)) {
            $v=$json|ConvertFrom-Json
            if ($i -ge 0) { & $failures[$i] }
            $failure=$null
            try {
                $out=if ($walking) { Get-CrewTraversalProof $v $revision $hash $driver 65 }
                    else { Get-CrewTowProof $v $revision $hash $driver ($kind -ceq 'Hand') }
            } catch { $failure=$_.Exception.Message }
            if (($i -lt 0 -and ($failure -or !$out)) -or ($i -ge 0 -and !$failure)) {
                throw "Recovery regression $kind $driver case $i $failure"
            }
            $cases++
        }
    }
}
$leg=@{slackM=.42;outboundM=.34;freshM=.22;neutralSamples=32}
$motor=@{status='PASS';release='PASS';operator='Host';truck=12;cable=23;lastInsideM=59.82;firstOutsideM=60.31
    neutralBeforeReleaseMs=488;heldInsideMs=372;outsidePaySamples=7;owner=$leg;peer=$leg}
$climb=@{status='PASS';trial='Climb';driver='Host';walker='Guest';targetM=65;kind='Bank';slopeDeg=46
    riseM=1.6;accepted='PASS';rejected='PASS';rejectedRiseM=1.24;returned='PASS';truckTravelM=18
    truckClimb='BLOCKED';stuckSeconds=2.1
    axleOffsetM=.52;axleAlongM=2.5;truckPitchDeg=42.3;truckYawAlignment=.894
    hookClimb=@{status='PASS';pickup='PASS';cancel='PASS';maxSlopeDeg=46.4;riseM=1.6;maxLengthM=5.8;rangeM=10}}
foreach ($route in 'cutoff','climb') {
    if ($route -eq 'cutoff') {
        $sample.traverse.motorBoundary=$motor
        $faults=@({$r.status='UNRUN'},{$r.release='UNRUN'},{$r.operator='Guest'},{$r.heldInsideMs=0},{$r.outsidePaySamples=2},
            {$r.neutralBeforeReleaseMs=-10},{$r.lastInsideM=58},{$r.firstOutsideM=59},
            {$r.owner.outboundM=0},{$r.peer.neutralSamples=2},{$r.owner.freshM=[double]::NaN})
    } else {
        $sample.traverse=$climb
        $faults=@({$r.truckClimb='CRESTED'},{$r.accepted='UNRUN'},{$r.walker='Host'},{$r.riseM=.1},
            {$r.rejected='UNRUN'},{$r.returned='UNRUN'},{$r.stuckSeconds=.5},{$r.truckTravelM=0},
            {$r.rejectedRiseM=.9},{$r.slopeDeg=[double]::NaN},
            {$r.axleOffsetM=$null},{$r.axleOffsetM=1.36},{$r.axleAlongM=-.1},
            {$r.truckPitchDeg=[double]::NaN},{$r.truckPitchDeg=91},{$r.truckYawAlignment=.73},
            {$r.truckYawAlignment=1.1},{$r.truckYawAlignment=$null},
            {$r.hookClimb=$null},{$r.hookClimb.pickup='UNRUN'},{$r.hookClimb.cancel='UNRUN'},
            {$r.hookClimb.status='FAIL'},{$r.hookClimb.maxLengthM=0},{$r.hookClimb.rangeM=0},
            {$r.hookClimb.rangeM=12},{$r.hookClimb.maxLengthM=10.3},{$r.hookClimb.maxSlopeDeg=42},
            {$r.hookClimb.maxSlopeDeg=90},{$r.hookClimb.riseM=.2},{$r.hookClimb.riseM=[double]::NaN})
    }
    $json=$sample|ConvertTo-Json -Depth 8 -Compress
    foreach ($n in -1..($faults.Count-1)) {
        $v=$json|ConvertFrom-Json
        $r=if ($route -eq 'cutoff') { $v.traverse.motorBoundary } else { $v.traverse }
        if ($n -ge 0) { & $faults[$n] }
        $failure=$null
        try {
            if ($route -eq 'cutoff') { $null=Get-CrewTraversalProof $v $revision $hash Guest 65 -MotorRange }
            else { $null=Get-CrewClimbProof $v $revision $hash Host 65 }
        } catch { $failure=$_.Exception.Message }
        if (($n -lt 0) -eq [bool]$failure) { throw "Unexpected $route result $n $failure" }
        $cases++
    }
}
"PASS $cases paired recovery report checks."
