#Requires -Version 7.2
# Fast regression of the selector and closed-run gate. The map, roof and
# shove, wheel and swim figures are reduced from signed-in observations on Steam 27598189.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Candidate.ps1"
. "$PSScriptRoot/FieldCases.ps1"
. "$PSScriptRoot/../../live/Local/Proof/TrailOptions.ps1"
$revision='a'*40
$hash='b'*64
$checks=0
function Reject-FieldCase([scriptblock]$Action) {
    $rejected=$false
    try { $null=& $Action } catch { $rejected=$true }
    if (!$rejected) { throw "Unexpected signed field proof for $Action" }
    $script:checks++
}
$trailFlags=@{ Controls=$true; Trial='Cabin'; Trail=$true; TrailDrive=$true; TrailFinish=$true }
Assert-TrailFinishOptions $trailFlags $true
$checks++
foreach ($pilot in 'Host','Guest') {
    $crawlFlags=$trailFlags+@{Driver=$pilot; TrailCrawl=$true}
    Assert-TrailFinishOptions $crawlFlags $true
    $checks++
    Reject-FieldCase { Assert-TrailFinishOptions $crawlFlags $false }
    foreach ($flag in $trailFlags.Keys) {
        $missing=$crawlFlags.Clone()
        $missing.Remove($flag)
        Reject-FieldCase { Assert-TrailFinishOptions $missing $true }
    }
    foreach ($flag in 'MapDrive','Radio','Repair','Terrain','Debug') {
        $extra=$crawlFlags.Clone()
        $extra[$flag]=$true
        Reject-FieldCase { Assert-TrailFinishOptions $extra $true }
    }
    $crawlFlags.Driver='Third'
    Reject-FieldCase { Assert-TrailFinishOptions $crawlFlags $true }
}
$plan=& "$PSScriptRoot/../Test-FieldCases.ps1" -Case Map,Zoom,LitWalk,Wheel,Shove,GripMove,BrakeDrive,Roof,Swim,Trail,TrailFinish | ConvertFrom-Json -AsHashtable
if ($plan.Count -ne 22 -or !$plan.'TrailFinish-Host'.TrailFinish -or $plan.'Trail-Guest'.Contains('TrailFinish') -or !$plan.'GripMove-Guest'.GripMove -or !$plan.'GripMove-Host'.Grip -or
    !$plan.'BrakeDrive-Guest'.BrakeDrive -or !$plan.'BrakeDrive-Host'.Brake -or !$plan.'LitWalk-Host'.LitWalk -or !$plan.'LitWalk-Guest'.Traverse -or
    $plan.'LitWalk-Guest'.Contains('Controls') -or !$plan.'Wheel-Guest'.WheelScreens -or !$plan.'Zoom-Host'.ZoomMap -or !$plan.'Map-Guest'.MapDrive -or !$plan.'Shove-Host'.PairShove -or
    !$plan.'Trail-Guest'.TrailDrive -or $plan.'Roof-Host'.Terrain -cne 'Roof' -or
    $plan.'Swim-Guest'.Terrain -cne 'Swim') { throw 'Dry run returned the wrong flags.' }
Reject-FieldCase { & "$PSScriptRoot/../Test-FieldCases.ps1" -Case Roof,Roof }
Reject-FieldCase { Get-CrewFieldParameters 'Survey' Host }
Reject-FieldCase { Get-CrewFieldParameters 'Map' Third }
foreach ($driver in 'Host','Guest') {
    $other=if ($driver -ceq 'Host') {'Guest'}else{'Host'}
    $base=@{status='PASS';revision=$revision;plugin=$hash;area='R1A1_Valley';dynamicBodies=2;steamBuild='27598189';runId=('f'*32)
        gameBuild='26.12.22_4754739';seconds=115;savesAndMods='unchanged';cloudCacheChanges=0
        screenSettingsRestored=0;screenSettingsVerified=$true;loopback=$true;crew=$true;input=$true
        exitCodes=@{Host=0;Guest=0}}
    foreach ($case in 'Map','Zoom','LitWalk','Wheel','Shove','GripMove','BrakeDrive','Roof','Swim','Trail','TrailFinish') {
        $s=$base.Clone()
        $c=@{status='PASS';trial='Cabin';truck=1210;driver=$driver;walker=$other}
        $extra=switch ($case) {
            { $_ -cin 'Map','Zoom' } {
                $s.controls=$c
                $c.mapDrive=@{status='PASS';driver=$driver;passenger=$other;truck=1210
                    $driver=@{presses=1;released=$true};$other=@{mapM=5.572;movingRepaints=33}}
                { $b.controls.mapDrive.$other.movingRepaints=0 }
                { $b.controls.mapDrive.$driver.released='true' }
                { $b.controls.mapDrive.truck++ }
                if ($case -ceq 'Zoom') {
                    $c.navigation=@{zoom=@{status='PASS';driver=$driver;passenger=$other;truck=1210;parked=$true
                        $driver=@{scrolls=0};$other=@{scrolls=4;resets=4;levels=@(4,8,4,2,4)}}}
                    { $b.controls.navigation.zoom.$driver.scrolls=1 }
                    { $b.controls.navigation.zoom.$other.resets=3 }
                    { $b.controls.navigation.zoom.$other.levels[3]=4 }
                }
            }
            LitWalk {
                $s.traverse=@{status='PASS';driver=$driver;walker=$other;targetM=65;reachedM=65.4;furthestM=65.4
                    homewardM=63.2;driveAwayM=7.2;maxPeerGapM=1.7;checks=298;peerVisible=$true;milestones=@(50,59,61)
                    farPeer='Visible';farGapM=.07;farFloorGapM=0;returnReason='Ctrl+Home after arrival';stationary='PASS'
                    motorBoundary='UNRUN';scramble='UNRUN';mantle='UNRUN'
                    stepLatency=@{matched=122;sent=122;seen=122;spanMs=30862;medianMs=56;p95Ms=78;worstWindowMs=74;peakMs=114}
                    litWalk=@{status='PASS';driver=$driver;walker=$other;pairedSwitches=2;paired=264;far=33
                        outward=90;back=95;aligned=250;maxHipDistanceM=.71}}
                { $b.traverse.stepLatency.p95Ms=478 }
                { $b.traverse.litWalk.back=0 }
                { $b.traverse.litWalk.aligned=180 }
                { $b.traverse.litWalk.maxHipDistanceM=5 }
                { $b.traverse.litWalk.pairedSwitches=1 }
            }
            BrakeDrive {
                $s.controls=$c
                $c.ride=@{seat=1;mode='Riding';truck=1210}
                $m=@{distanceM=3.3;peakMps=2.4;coastMps=2.1;dropMps=1.8;exitMps=.02;gasFrames=15;physicalSamples=7}
                $owner=$m+@{poweredFrames=12;stockSamples=8;rollingSamples=6;rollingDropMps=1.55;physicalEnd='Clear'}
                $window=@{samples=8;heldMs=700;firstMs=80;lastLeadMs=20;clearMs=80;settledMs=600}
                $h=@{samples=5;heldMs=504;clearMs=60;acceptedDownMs=20;acceptedUpMs=20;displayWindow=$window}
                $key=@{samples=7;heldMs=650;firstMs=30;lastLeadMs=120;clearMs=60;settledMs=640}
                $c.brake=@{status='PASS';scope='rolling';key='G';truck=1210;generation=11;seat=1;renewals=5;requestMs=800
                    motion=@{$driver=$owner;$other=$m};peers=@{$driver=$h;$other=($h+@{keyWindow=$key})}}
                { $b.controls.brake.scope='parked' }
                { $b.controls.brake.requestMs='800' }
                { $b.controls.brake.renewals=$false }
                { $b.controls.brake.peers.$other.PSObject.Properties.Remove('keyWindow') }
                { $b.controls.brake.peers.$driver.PSObject.Properties.Remove('displayWindow') }
                { $b.controls.brake.peers.$driver | Add-Member -NotePropertyName keyWindow -NotePropertyValue $key }
                { $b.controls.brake.peers.$other.keyWindow.lastLeadMs=351 }
                { $b.controls.brake.peers.$other.keyWindow.samples='7' }
                { $b.controls.brake.peers.$other.keyWindow.firstMs=31 }
                { $b.controls.brake.peers.$other.keyWindow.clearMs=-120 }
                { $b.controls.brake.peers.$other.keyWindow.clearMs=231 }
                { $b.controls.brake.peers.$other.keyWindow.settledMs=249 }
                { $b.controls.brake.peers.$other.displayWindow.heldMs=100 }
                { $b.controls.brake.peers.$other.displayWindow.samples=2 }
                { $b.controls.brake.peers.$driver.displayWindow.samples=4 }
                { $b.controls.brake.peers.$driver.acceptedDownMs=0 }
                { $b.controls.brake.peers.$other.acceptedUpMs='20' }
                { $b.controls.brake.peers.$driver.acceptedUpMs=451 }
                { $b.controls.brake.peers.$driver.heldMs=701 }
                { $b.controls.ride.mode='Walking' }
                { $b.controls.brake.motion.$driver.physicalSamples=0 }
                { $b.controls.brake.motion.$driver.poweredFrames=0 }
                { $b.controls.brake.motion.$driver.poweredFrames=16 }
                { $b.controls.brake.motion.$driver.stockSamples=1 }
                { $b.controls.brake.motion.$driver.stockSamples='8' }
                { $b.controls.brake.motion.$driver.stockSamples=1024 }
                { $b.controls.brake.motion.$driver.rollingSamples=0 }
                { $b.controls.brake.motion.$driver.rollingSamples=8 }
                { $b.controls.brake.motion.$driver.rollingDropMps=.39 }
                { $b.controls.brake.motion.$driver.rollingDropMps=9 }
                { $b.controls.brake.motion.$driver.physicalEnd='Held' }
                { $b.controls.brake.motion.$driver.PSObject.Properties.Remove('rollingDropMps') }
                { $b.controls.brake.motion.$other.distanceM=4.3 }
                { $b.controls.brake.motion.$driver.exitMps=1 }
                { $b.controls.brake.motion.$driver.coastMps=0 }
                { $b.controls.brake.motion.$other.dropMps=.1 }
                { $b.controls.brake.peers.$other.clearMs=492 }
            }
            GripMove {
                $s.controls=$c
                $p=@{samples=11;heldMs=579;maxPalmErrorM=.004}
                $f=@{status='PASS';walker=$other;driver=$driver;truck=1210;generation=11;overlapMs=521;key='Z'
                    scope='parked passenger door';peers=@{$driver=$p;$other=$p};released=$true}
                $c.ride=@{seat=1;mode='Riding';truck=1210;panel=@{grip=$f}}
                $m=$p.Clone()
                $m.truckM=4.8;$m.feetM=.01;$m.doorHeldM=.05
                $c.gripMove=@{status='PASS';walker=$other;driver=$driver;truck=1210;generation=11;overlapMs=441
                    scope='moving door, grounded rider';peers=@{$driver=$m;$other=$m};releasedWhileHeld=$true;releaseAfterWms=320;hanging='UNRUN'}
                { $b.controls.ride.panel.grip.released=$false }
                { $b.controls.ride.panel.grip.key='F' }
                { $b.controls.gripMove.PSObject.Properties.Remove('releasedWhileHeld') }
                { $b.controls.ride.panel.grip.generation=9 }
                { $b.controls.gripMove.truck=1211 }
                { $b.controls.gripMove.releasedWhileHeld='true' }
                { $b.controls.gripMove.peers.$driver.doorHeldM=.01 }
                { $b.controls.gripMove.peers.$other.maxPalmErrorM=.7 }
                { $b.controls.gripMove.peers.$other.feetM=.9 }
                { $b.controls.gripMove.releaseAfterWms=3001 }
                { $b.controls.gripMove.hanging='PASS' }
            }
            Wheel {
                $s.controls=$c
                $c.wheelScreens=@{status='PASS';walker=$other;driver=$driver;driverChecks=37;steps=@(
                    @{action='Camera';frames=5;first=$false;shutter=$false},
                    @{action='Camera';frames=5;first=$true;shutter=$false},
                    @{action='Map';frames=5;first=$true;inset=$true;paints=2;shutter=$false},
                    @{action='Map';frames=5;first=$true;inset=$false;shutter=$false},
                    @{action='Compendium';frames=7;first=$true;modal='StateCompendiumMenu';observations=2;exitKey='escapeKey';shutter=$false},
                    @{action='Photo';frames=5;first=$true;modal='StatePolaroidModeMenu';observations=2;exitKey='escapeKey';originM=0;angle=0;shutter=$false})}
                $enabled='Camera','Music','Winch','Tools','Photo','Compendium','Map'
                $p=@{}
                foreach ($name in $enabled) { $p[$name]=@{area=484;light=192;edges=44;white=192;gold=0;toGold=0} }
                $p.Ignition=@{area=484;light=0;edges=0;white=0;gold=0;toGold=0}
                $p.Camera.white=0
                $p.Camera.gold=$p.Camera.toGold=192
                $c.wheelScreens.visual=@{status='PASS';from=24;to=33;selected='Camera';available=$enabled;pixels=$p}
                $c.wheelScreens.photo=@{status='PASS';pass='end';state='StatePolaroidModeMenu';frames=21;after=6
                    renders=21;active=20;spanMs=332;focusMs=348;maxOriginM=.02;maxAngle=.44;maxAim=.48}
                foreach ($step in $c.wheelScreens.steps) { $step.neutralMs=0; $step.highlightMs=0 }
                $c.wheelScreens.steps[0].neutralMs=230
                $c.wheelScreens.steps[0].highlightMs=165
                { $b.controls.wheelScreens.visual=$null }
                { $b.controls.wheelScreens.photo.maxAngle=39.8 }
                { $b.controls.wheelScreens.photo.maxOriginM=2.59 }
                { $b.controls.wheelScreens.photo.active=0 }
                { $b.controls.wheelScreens.photo.renders=1 }
                { $b.controls.wheelScreens.photo.maxAim=20 }
                { $b.controls.wheelScreens.photo.pass='render' }
                { $b.controls.wheelScreens.photo.state='StateGame' }
                { $b.controls.wheelScreens.photo.spanMs=100 }
                { $b.controls.wheelScreens.photo.after=0 }
                { $b.controls.wheelScreens.visual.from=33 }
                { $b.controls.wheelScreens.visual.to='33' }
                { $b.controls.wheelScreens.visual.selected='Map' }
                { $b.controls.wheelScreens.visual.available+='Ignition' }
                { $b.controls.wheelScreens.visual.pixels.Map.edges=0 }
                { $b.controls.wheelScreens.visual.pixels.Compendium.white=0 }
                { $b.controls.wheelScreens.visual.pixels.Camera.toGold=4 }
                { $b.controls.wheelScreens.visual.pixels.Camera.gold=0 }
                { $b.controls.wheelScreens.visual.pixels.Winch.gold=$b.controls.wheelScreens.visual.pixels.Winch.toGold=192 }
                { $b.controls.wheelScreens.visual.pixels.Tools.light='192' }
                { $b.controls.wheelScreens.steps[0].neutralMs=219 }
                { $b.controls.wheelScreens.steps[0].highlightMs=149 }
                { $b.controls.wheelScreens.steps[1].highlightMs=150 }
                { $b.controls.wheelScreens.steps[0].frames=2 }
                { $b.controls.wheelScreens.steps[0].first=$true }
                { $b.controls.wheelScreens.steps[1].frames=0 }
                { $b.controls.wheelScreens.steps[2].paints=0 }
                { $b.controls.wheelScreens.steps[3].inset=$true }
                { $b.controls.wheelScreens.steps[4].modal='StatePhotoModeMenu' }
                { $b.controls.wheelScreens.steps[5].originM=.27 }
                { $b.controls.wheelScreens.steps[5].angle=3 }
                { $b.controls.wheelScreens.steps[5].exitKey='returnKey' }
                { $b.controls.wheelScreens.steps[5].shutter=$true }
                { $b.controls.wheelScreens.driverChecks=0 }
            }
            Shove {
                $s.pairShove=@{status='PASS';driver=$driver;impulses=2;observers=2;contributions=@(2,3)
                    overlapMs=204;impulseNs=283.6396;projectedMps=.164}
                { $b.pairShove.impulses=1 }
                { $b.pairShove.overlapMs=0 }
                { $b.pairShove.contributions=@(2) }
            }
            Roof {
                $s.terrain=$c; $c.trial='Roof'
                $c.movement=@{status='PASS';paired=24;distanceM=2.314;peerVisibleMoving=24;jumpRiseM=.677;releasedMps=3.58}
                { $b.terrain.movement.paired=0 }
                { $b.terrain.movement.jumpRiseM=0 }
                { $b.terrain.trial='Survey' }
            }
            Swim {
                $s.terrain=$c; $c.trial='Swim'
                $c.movement=@{status='PASS';paired=1481;swimReachM=16.351;pairedDeep=115;treadSeconds=32.876}
                { $b.terrain.movement.treadSeconds=29 }
                { $b.terrain.movement.pairedDeep=1 }
                { $b.terrain.movement.swimReachM=0 }
            }
            { $_ -cin 'Trail','TrailFinish' } {
                $s.controls=$c
                $c.trailDrive=@{status='PASS';driver=$driver;walker=$other;truck=1210;trail=1239687479;sequence=1;credit='UNVERIFIED'}
                if ($case -ceq 'TrailFinish') {
                    $d=$c.trailDrive
                    $d.scope='full trail and passenger session finish'
                    $d.session=@{counted=$true;finish=18;count=3}
                    $d.sequence=18
                    $d.banner=@{retained=$true;sequence=18;paints=223;ms=4860;maxGapMs=130}
                    $s.trailFinish=@{trail=$d.trail;credit='UNVERIFIED';outcome='Finish';checkpoints=7;passengerNotices=9
                        session=@{status='PASS';scope='Hill Crew session only';before=2;after=3;matchedCheckpoints=7
                            player=3;seat=1;banner=$d.banner}}
                    { $b.trailFinish.session.before='2' }
                    { $b.trailFinish.session.after=4 }
                    { $b.trailFinish.session.banner.retained=$false }
                    { $b.trailFinish.session.banner.paints=19 }
                    { $b.trailFinish.session.matchedCheckpoints=0 }
                    { $b.controls.trailDrive.banner.sequence=19 }
                    { $b.controls.trailDrive.banner.ms=3499 }
                    { $b.controls.trailDrive.session.finish=17 }
                    { $b.trailFinish.outcome='Abandon' }
                    { $b.trailFinish.credit='PASS' }
                    { $b.trailFinish.trail++ }
                    { $b.trailFinish=$null }
                }
                { $b.controls.trailDrive.sequence=0 }
                { $b.controls.trailDrive.credit='PASS' }
                { $b.controls.trailDrive.walker=$driver }
            }
        }
        $json=$s|ConvertTo-Json -Depth 10 -Compress
        $result=Get-CrewFieldProof $case $driver ($json|ConvertFrom-Json) $revision $hash
        if ($result.driver -cne $driver -or $result.case -cne $case -or $result.runId -cne ('f'*32)) {throw 'Wrong receipt.'}
        if ($case -ceq 'BrakeDrive' -and ($result.gObservedMs -ne 650 -or $result.driverDisplayMs -ne 700 -or
            $result.passengerDisplayMs -ne 700)) { throw 'Missing brake observations.' }
        $checks++
        Reject-FieldCase { Get-CrewFieldProof $case $other ($json|ConvertFrom-Json) $revision $hash }
        foreach ($edit in (@($extra)+@(
            { $b.runId='../outside' },{ $b.runId=1 },{ $b.exitCodes.Host=1 },{ $b.exitCodes.Guest='0' },{ $b.exitCodes=$null },
            { $b.status='OBSERVED' },{ $b.cloudCacheChanges=1 },{ $b.gameBuild='' },
            { $b.plugin='c'*64 },{ $b.revision='d'*40 },{ $b.input=$false },{ $b.screenSettingsVerified=$false }
        ))) {
            $b=$json|ConvertFrom-Json
            & $edit
            Reject-FieldCase { Get-CrewFieldProof $case $driver $b $revision $hash }
        }
    }
}
"PASS $checks field case and cleanup checks"
