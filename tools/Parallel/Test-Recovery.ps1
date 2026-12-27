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
    hands=@{samples=240;hook=68;drawing=2;neutral=79;pressedIn=13;pressedOut=8;release=1;stowed=18
        reeling=11;payingOut=6;stalled=0;peakSagM=.218;maxRigMm=.05;maxContactMm=.05;maxPinMm=0}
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
        homewardM=63.18; maxPeerGapM=1.25; checks=290; driveAwayM=2.6; peerVisible=$true
        milestones=@(50,59,61); stationary='PASS'; returnReason='Ctrl+Home after arrival'
        motorBoundary='UNRUN'; scramble='UNRUN'; mantle='UNRUN'
    }
}
$cases=0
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
            { $v.hands.stowed=0 },{ $v.hands.release=0 },{ $v.hands.maxPinMm=[double]::NaN },
            { $v.hands.samples=$true },{ $v.hands.maxRigMm=7 },{ $v.hands.neutral=0 },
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
            { $v.traverse.milestones=@(50,59) },{ $v.traverse.stationary='UNRUN' },
            { $v.traverse.reachedM=59.9 },{ $v.traverse.walker=$driver },
            { $v.traverse.returnReason='Unexpected Driving' },{ $v.traverse.driveAwayM=0 },
            { $v.traverse.homewardM=0 },{ $v.traverse.checks=0 },{ $v.traverse.driver=$walker },
            { $v.traverse.targetM=50 },{ $v.traverse.reachedM=[double]::PositiveInfinity }
        )
        $failures=$common+$(if ($walking) { $travel } else { $tow })
        $json=$sample|ConvertTo-Json -Depth 7 -Compress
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
"PASS $cases paired recovery report checks."
