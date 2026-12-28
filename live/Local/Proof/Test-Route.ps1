#Requires -Version 7.2
# Synthetic negative cases for the local-game route. Never open Steam or send a key.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/StockReference.ps1"
. "$PSScriptRoot/StockFixtures.ps1"
. "$PSScriptRoot/FieldLoadout.ps1"
$dir=Join-Path ([IO.Path]::GetTempPath()) ('crew-route-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
function New-TestSide([bool]$Server) {
    $people=foreach ($owner in 2,3) {
        @{owner=$owner;mesh=$true;visible=$false;hiddenInSeat=$true;drawnLayer=$true;supported=$true
          seated=$true;carrying=$false;x=5*($owner-2);y=1;z=0}
    }
    $cars=foreach ($owner in 2,3) { @{owner=$owner;id=$owner+500;x=5*($owner-2);y=0;z=0;speed=0} }
    $who=if ($Server){2}else{3}
    return @{
        run=Split-Path -Leaf $dir; tick=10
        pid=1000+$who; me=$who; host=$Server; server=$Server; gameMode=if ($Server){'Host'}else{'Client'}
        atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds();running=$true;spawned=$true;inField=$true
        area='R1A1_Valley';state='StateGame';both=$true;crew=$true;motor=$true;hud=$true;expiredWinchNotice=$false;samples=30
        mode='Driving';current=500+$who;actors=2;trucks=2;people=$people;cars=$cars
    }
}
function Save-TestSide([string]$Side,$Data) {
    [IO.File]::WriteAllText("$dir/$Side.json",($Data|ConvertTo-Json -Depth 5 -Compress))
}
function Assert-Route([bool]$Condition,[string]$Name) {
    if (!$Condition) { throw "Route check failed for $Name." }
    $script:count++
}
$count=0
try {
    # On the measured portable drop the guest observed the game release bit
    # once at +101 ms. The motor, operation and both cable readings were
    # already off. Keep the full subsequent one-second window strict.
    $drop=@{truck=4;owner=3;generation=12;anchor=9;driver='Host';walker='Host'}
    $off=@{id=4;owner=3;operation=@{id=0};cable=@{generation=12;id=0;attached=$false}
        stock=@{pull=$false;extend=$false;release=$true
            cable=@{attached=$false;state='Disabled';motion='Still'}}}
    Assert-Route (Test-PickerDropPulse $off $drop Guest 101 $false) 'remote input one sample behind an own-truck drop'
    Assert-Route (!(Test-ReleasedCar $off $drop)) 'never count a release pulse as neutral'
    foreach ($change in @(
        {$age=0},{$age=251},{$seen=$true},{$peer='Host'},{$plan.anchor=0},
        {$plan.walker='Guest'},{$plan.driver='Guest'},{$car.stock.release='true'},{$car.stock.release=$false},
        {$car.cable.id=1},{$car.cable.attached=$true},{$car.stock.cable.attached=$true},
        {$car.stock.cable.motion='Extending'},{$car.stock.cable.state='AttachedToMovableObject'},
        {$car.operation.id=12},{$car.stock.extend=$true},{$car.stock.pull=$true},{$car.owner=2},{$car.cable.generation++}
    )) {
        $car=$off|ConvertTo-Json -Depth 6 -Compress|ConvertFrom-Json -AsHashtable
        $plan=$drop.Clone(); $peer='Guest'; $seen=$false; $age=101
        . $change
        Assert-Route (!(Test-PickerDropPulse $car $plan $peer $age $seen)) "reject release input after $change"
    }
    $off.stock.release=$false
    Assert-Route (Test-ReleasedCar $off $drop) 'fully neutral after drop'
    Assert-Route (Test-FieldFocusKey "00:01 focus binding exit plain eKey`r`n00:02 check exit released" exit) 'focus exit uses plain E'
    Assert-Route (Test-FieldFocusKey '00:01 focus binding return leftCtrlKey homeKey' return) 'focus return uses Ctrl+Home'
    Assert-Route (Test-FieldFocusKey '00:01 focus binding focus-wheel plain qKey' focus-wheel) 'release centered Q in a real window'
    Assert-Route (!(Test-FieldFocusKey '00:01 focus binding focus-wheel leftCtrlKey qKey' focus-wheel)) 'wrong Q modifier'
    Assert-Route (!(Test-FieldFocusKey 'focus binding exit leftCtrlKey eKey' exit)) 'legacy exit in focus check'
    Assert-Route (!(Test-FieldFocusKey 'check exit released' exit)) 'missing focus binding'
    Assert-Route (!(Test-FieldFocusKey 'focus binding exit plain eKeyOther' exit)) 'wrong focus binding'
    [IO.File]::WriteAllText("$dir/Host.pid",'1002')
    [IO.File]::WriteAllText("$dir/Guest.pid",'1003')
    [IO.File]::WriteAllText("$dir/mode.txt",'Live')
    Assert-Route (!(Get-FieldSample $dir Host)) 'no sample yet'
    $solo=@{run=Split-Path -Leaf $dir; pid=1002; atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        mode='Single'; gameplayDisabled=$true; area='R1A1_Valley'; owner=2; truck=502; firstTick=11; tick=30}
    $game=@{Id=1002;HasExited=$false}
    [IO.File]::WriteAllText("$dir/watch",'active')
    [IO.File]::WriteAllText("$dir/Host.stock.ndjson",'{}')
    Save-TestSide Host.stock $solo
    $failed=$false
    try { $null=Wait-StockRun $dir $game } catch { $failed=$true }
    Assert-Route $failed 'stock trace cannot include second game'
    [IO.File]::Delete("$dir/Guest.pid")
    Assert-Route ((Wait-StockRun $dir $game).truck -eq 502) 'solo-only observation'
    foreach ($change in @({$solo.tick=11},{$solo.pid=1003},{$solo.run='other'},{$solo.mode='Host'},
            {$solo.gameplayDisabled=$false},{$solo.atMs-=30000},{$solo.owner=0},{$solo.truck=0})) {
        $solo=Get-Content -LiteralPath "$dir/Host.stock.json" -Raw | ConvertFrom-Json -AsHashtable
        $good=($solo | ConvertTo-Json -Compress -Depth 5)
        & $change
        Save-TestSide Host.stock $solo
        $failed=$false
        try { $null=Wait-StockRun $dir $game } catch { $failed=$true }
        Assert-Route $failed "reject mixed solo trace $change"
        [IO.File]::WriteAllText("$dir/Host.stock.json",$good)
    }
    [IO.File]::WriteAllText("$dir/Guest.pid",'1003')
    [IO.File]::WriteAllText("$dir/Host.json",'{')
    Assert-Route (!(Get-FieldSample $dir Host)) 'partial JSON'
    $view=New-TestSide $true
    $view.atMs-=20000
    Save-TestSide Host $view
    Assert-Route (!(Get-FieldSample $dir Host)) 'stale sample'
    $view=New-TestSide $true
    $view.pid++
    Save-TestSide Host $view
    Assert-Route (!(Get-FieldSample $dir Host)) 'wrong PID'
    $view=New-TestSide $true
    $view.run='different'
    Save-TestSide Host $view
    Assert-Route (!(Get-FieldSample $dir Host)) 'wrong trip'
    Save-TestSide Host (New-TestSide $true)
    $view=New-TestSide $false
    $view.gameMode='Host'
    Save-TestSide Guest $view
    Assert-Route (!(Get-FieldPair $dir)) 'two hosts'
    $view.gameMode='Client'
    $view.motor=$false
    Save-TestSide Guest $view
    Assert-Route (!(Get-FieldPair $dir)) 'missing input'
    Save-TestSide Guest (New-TestSide $false)
    $p=Get-FieldPair $dir
    Assert-Route (Test-FieldSpawn $p) 'two parked drivers'
    $ready=@{Host=New-TestSide $true; Guest=New-TestSide $false}
    foreach ($side in $ready.Host,$ready.Guest) {
        $side.inputMap='Driving'; $side.paused=$false; $side.focus=$false
        $side.view=@{truck=$side.current;generation=4}
        $side.offer=@{kind='Exit';truck=$side.current;generation=4}
    }
    Assert-Route (!(Get-FieldControlIssue $ready)) 'both scripted keyboards usable without OS focus'
    $ready.Guest.inputMap='Keyboard unavailable'
    $ready.Guest.paused=$true
    Assert-Route ((Test-FieldSpawn $ready) -and (Get-FieldControlIssue $ready) -ceq
        'Guest keyboard unavailable') 'motor and spawn do not prove a usable keyboard'
    $ready.Guest.inputMap='Driving'
    Assert-Route ((Get-FieldControlIssue $ready) -ceq 'Guest driving input inactive') 'paused client'
    $ready.Guest.paused=$false
    $ready.Host.offer.generation=3
    Assert-Route ((Get-FieldControlIssue $ready) -ceq 'Host exit prompt unavailable') 'stale prompt'
    $ready.Host.offer.generation=4
    Assert-Route (!(Get-FieldControlIssue $ready)) 'fresh pair after input recovery'
    Assert-Route (Test-FieldActor $p Driving) 'both drive'
    $survey=@{run=$p.Host.run;pid=$p.Host.pid;host=$true;atMs=$p.Host.atMs;tick=11
        driver=@{truck=502;owner=2;cable=@{attached=$false};sockets=@()}}
    Save-TestSide Host.survey $survey
    Assert-Route ((Get-DriverSurvey $dir $p.Host $p.Host.atMs).owner -eq 2) 'current driver survey'
    foreach ($change in @({$survey.tick=10},{$survey.pid=1003},{$survey.run='other'},{$survey.host=$false},
            {$survey.atMs--},{$survey.driver.truck=503},{$survey.driver.owner=3},{$survey.driver.cable=$null})) {
        $survey=Get-Content -LiteralPath "$dir/Host.survey.json" -Raw | ConvertFrom-Json -AsHashtable
        $good=($survey | ConvertTo-Json -Compress -Depth 5)
        & $change
        Save-TestSide Host.survey $survey
        $failed=$false
        try { $null=Get-DriverSurvey $dir $p.Host $p.Host.atMs } catch { $failed=$true }
        Assert-Route $failed "refuse mismatched survey $change"
        [IO.File]::WriteAllText("$dir/Host.survey.json",$good)
    }
    $denied=$false
    try { Send-FieldAction $dir Guest exit }
    catch { if ($_.Exception.Message -ne 'Game pair unavailable for automated input.') {throw}; $denied=$true }
    Assert-Route ($denied -and !(Test-Path -LiteralPath "$dir/Guest.request")) 'manual session rejects inputs'
    foreach ($mode in 'Rescue','RescueGround') {
        [IO.File]::WriteAllText("$dir/mode.txt",$mode)
        $action=if ($mode -eq 'Rescue') { 'probe-ground' } else { 'confirm-anchor' }
        $denied=$false
        try { Send-FieldAction $dir Guest $action } catch { $denied=$_.Exception.Message -ceq 'No such control in this exercise.' }
        Assert-Route ($denied -and !(Test-Path -LiteralPath "$dir/Guest.request")) "isolate $mode from $action"
    }
    [IO.File]::WriteAllText("$dir/mode.txt",'Live')
    $p.Guest.focus=$true; $p.Guest.paused=$false; $p.Guest.inputMap='Driving'
    $p.Host.focus=$false; $p.Host.paused=$true; $p.Host.inputMap='No focus'
    $p.Host.underlyingMap='Driving'; $p.Host.peerWindow=$true; $p.Host.toolsActive=$false
    $p.Host.maps=@('Driving'); $p.Host.drivingMapActive=$true
    $p.Host.relaying=$false
    Assert-Route (!(Test-FieldSelection $p Guest $false)) 'parked background driver must be able to relay a peer stroke'
    $p.Host.relaying=$true
    Assert-Route (Test-FieldSelection $p Guest $false) 'guest focused and host paused'
    foreach ($change in @{underlyingMap='Pause';peerWindow=$false;toolsActive=$true;relaying='false'}.GetEnumerator()) {
        $old=$p.Host[$change.Key]; $p.Host[$change.Key]=$change.Value
        Assert-Route (!(Test-FieldSelection $p Guest $false)) "invalid background state $($change.Key)"
        $p.Host[$change.Key]=$old
    }
    Assert-Route (!(Test-FieldFocus $p Host)) 'background controls'
    $p.Host.paused=$false
    Assert-Route (!(Test-FieldFocus $p Guest)) 'both active'
    $p.Host.paused=$true
    $p.Guest.inputMap='Pause'
    Assert-Route (!(Test-FieldFocus $p Guest)) 'a menu is open'
    $p.Guest.inputMap='Driving'
    $p.Host.underlyingMap='GameHasNoFocus'
    $p.Host.maps=@('GameHasNoFocus','Driving')
    Assert-Route (Test-FieldSelection $p Guest $false) 'verified stock blur layer over the driver after switching'
    $p.Host.maps=@('GameHasNoFocus','Pause','Driving')
    Assert-Route (!(Test-FieldSelection $p Guest $false)) 'paused driver still has a lower driving map'
    $p.Host.maps=@('Driving'); $p.Host.underlyingMap='Driving'
    $p.Host.cars[1].x=2000
    Assert-Route (!(Test-FieldSpawn $p)) 'intermediate guest spawn'
    $p.Host.cars[1].x=5
    $p.Guest.cars[1].speed=1
    Assert-Route (!(Test-FieldParked $p)) 'moving passenger truck'
    $p.Guest.cars[1].speed=0
    $before=Get-FieldPair $dir
    Assert-Route ((Test-FieldParked $p) -and (Test-FieldStill $before $p 3)) 'still on both clients'
    $p.Guest.cars[1].z=1
    Assert-Route (!(Test-FieldStill $before $p 3)) 'other truck moved'
    $p.Guest.cars[1].z=0
    foreach ($flag in 'mesh','drawnLayer','supported') {
        $p.Guest.people[1][$flag]=$false
        Assert-Route (!(Test-FieldRigs $p)) "missing $flag"
        $p.Guest.people[1][$flag]=$true
    }
    $p.Guest.people[1].owner=2
    Assert-Route (!(Test-FieldRigs $p)) 'duplicate driver'
    $p.Guest.people[1].owner=3
    $p.Guest.mode='Walking'
    foreach ($side in $p.Guest,$p.Host) {
        $side.people[1].seated=$false; $side.people[1].hiddenInSeat=$false; $side.people[1].visible=$true
    }
    Assert-Route (Test-FieldActor $p Walking) 'guest on foot'
    Assert-Route (Test-FieldSelection $p Guest $true) 'only the selected player exited'
    $p.Host.people[1].visible=$false
    Assert-Route (!(Test-FieldActor $p Walking)) 'invisible remote guest'
    $p.Host.people[1].outsideFrame=$true
    Assert-Route (Test-FieldActor $p Walking) 'hip genuinely outside hood frustum retains a valid mesh'
    $p.Host.people[1].supported=$false
    Assert-Route (!(Test-FieldActor $p Walking)) 'frustum cannot excuse a failed mesh'
    $p.Host.people[1].supported=$true
    $p.Host.people[1].outsideFrame=$false
    $p.Host.people[1].visible=$true
    $p.Host.people[1].carrying=$true
    Assert-Route (!(Test-FieldActor $p Walking $true)) 'hook only on one side'
    $p.Guest.people[1].carrying=$true
    Assert-Route (Test-FieldActor $p Walking $true) 'hook in both views'
    foreach ($side in $p.Guest,$p.Host) {
        $side.people[1].seated=$true; $side.people[1].carrying=$false; $side.people[1].x=0.8
        $side.people[1].visible=$false; $side.people[1].hiddenInSeat=$true
    }
    $p.Guest.mode='Riding'
    Assert-Route (!(Test-FieldActor $p Riding)) 'wrong truck'
    $p.Guest.current=502
    Assert-Route (Test-FieldActor $p Riding) 'passenger in different seat'
    $p.Host.people[0].seated=$false
    Assert-Route (!(Test-FieldActor $p Riding)) 'no driver'
    $p.Host.people[0].seated=$true
    $p.Guest.people[1].x=9
    Assert-Route (!(Test-FieldActor $p Riding)) 'passenger missing on client'
    $origin=@{x=0;y=0;z=0}
    Assert-Route ((Get-RescueStep $origin @{x=2;z=0} 0) -eq 'walk-right') 'walk right'
    Assert-Route ((Get-RescueStep $origin @{x=-2;z=0} 270) -eq 'walk-forward') 'rotate to exit camera'
    Assert-Route ((Get-RescueStep $origin @{x=-.4;z=0} 90) -eq 'step-back') 'fine approach'
    # Focused Guest at the cabin. At 1.75 m from the intended tree the
    # old 700 ms stride passed the first matching hook and lost support.
    $approach=@{x=.4375;z=-1.16}
    $trunk=@{x=1.3363;z=-1.1311}
    Assert-Route ((Get-RescueStep $origin $approach 127.77) -eq 'walk-forward') 'unladen stride unchanged'
    Assert-Route ((Get-RescueStep $origin $approach 127.77 $trunk) -eq 'step-forward') 'close tree short step'
    Assert-Route ((Get-RescueStep $origin $approach 127.77 @{x=2.49;z=0}) -eq 'step-forward') 'inside short step radius'
    Assert-Route ((Get-RescueStep $origin $approach 127.77 @{x=2.5;z=0}) -eq 'walk-forward') 'outside short step radius'
    Assert-Route (!(Test-RescuePoint @{x=2;y=[double]::NaN;z=5})) 'nonfinite socket'
    foreach ($driver in 'Host','Guest') {
        $pair=@{Host=New-TestSide $true; Guest=New-TestSide $false}
        $target=@{x=6;y=1;z=3}
        $tree=@{end=$target;clear=$true;inRange=$true;moving=$false;distance=6;ground=@{point=$target}}
        $slot=@{index=1;position=@{x=0;y=1;z=2};local=@{x=0;y=.45;z=2};trees=@($tree)}
        $world=@{owner=$pair[$driver].me;truck=$pair[$driver].current;treesLoaded=$true;disabled=$false;range=10
            facing=@{z=1};cable=@{attached=$false};sockets=@($slot)}
        foreach ($v in $pair.Values) {
            $v.rig=@{}
            foreach ($car in $v.cars) {
                $car.local=$v.me -eq $car.owner
                $car.kinematic=!$v.server
                $car.cable=@{generation=1;attached=$false;id=0}
                $car.stock=@{cable=@{attached=$false}}
            }
        }
        $survey=@{$driver=$world}
        $plan=New-RescuePlan $pair $driver $survey
        Assert-Route (Test-RescuePair $pair $plan) "$driver selected"
        $preview=@{hook=@{carrying=$true;ready=$true;truck=$plan.truck;generation=$plan.generation;socket=1
            kind='Tree';objectId=0;end=$target;hand=@{x=4.6;y=1;z=3}}}
        Assert-Route (Test-TargetInReach $preview $plan) 'settled matching hand preview'
        $preview.hook.hand.x=4.42
        Assert-Route (!(Test-TargetInReach $preview $plan)) 'hand out of reach despite feet near tree'
        $preview.hook.hand.x=5
        $preview.hook.objectId=2
        Assert-Route (!(Test-TargetInReach $preview $plan)) 'wrong object even if hand is near'
        $slot.trees+=@($tree)
        $failed=$false
        try { $null=New-RescuePlan $pair $driver $survey } catch { $failed=$true }
        Assert-Route $failed 'ambiguous tree'
        $walker=$plan.walker
        $pair[$walker].mode='Walking'
        $foreground=@{focus=$true;paused=$false;mode='Walking';inputMap='UIWithCameraZoomAndOrbit'
            nativeTopMap='UIWithCameraZoomAndOrbit';orbitMapActive=$true}
        $background=@{focus=$false;paused=$true;relaying=$true;mode='Driving';inputMap='No focus';samples=11}
        $prior=@{samples=10}
        Assert-Route (Test-RescueFocusSample $foreground $plan $walker $null) 'focused walking window'
        Assert-Route (Test-RescueFocusSample $background $plan $driver $prior) 'background driver receives fresh samples'
        foreach ($change in @({$sample.Remove('nativeTopMap')},{$sample.nativeTopMap='Driving'},
            {$sample.nativeTopMap=@('UIWithCameraZoomAndOrbit')},{$sample.Remove('orbitMapActive')},
            {$sample.orbitMapActive=$false},{$sample.orbitMapActive='True'},{$sample.orbitMapActive=1})) {
            $sample=$foreground.Clone()
            & $change
            Assert-Route (!(Test-RescueFocusSample $sample $plan $walker $null)) "$walker rejects native map proof $change"
        }
        # Before pickup, Walking briefly retained the Driving map on exit.
        # Between strides the focused walker paused and the driver lost relay
        # for one sample. Both recovered before anyone touched the hook.
        # Replay each interruption inside a loaded stroke. Recovery cannot
        # make the bad sample valid, even when input counts keep advancing.
        $staleMap=$foreground.Clone(); $staleMap.inputMap='Driving'
        $coveredMap=$foreground.Clone(); $coveredMap.nativeTopMap='GameHasNoFocus'
        $inactiveOrbit=$foreground.Clone(); $inactiveOrbit.orbitMapActive=$false
        $pausedWalker=$foreground.Clone(); $pausedWalker.paused=$true
        $lostRelay=$background.Clone(); $lostRelay.samples=12; $lostRelay.relaying=$false
        $restored=$background.Clone(); $restored.samples=13
        foreach ($stroke in @(
            @{role=$walker;fault='stale map';views=@($foreground,$staleMap,$foreground)}
            @{role=$walker;fault='covered orbit map';views=@($foreground,$coveredMap,$foreground)}
            @{role=$walker;fault='inactive orbit map';views=@($foreground,$inactiveOrbit,$foreground)}
            @{role=$walker;fault='pause';views=@($foreground,$pausedWalker,$foreground)}
            @{role=$driver;fault='lost relay';views=@($background,$lostRelay,$restored)}
        )) {
            $previous=$null
            $valid=foreach ($view in $stroke.views) {
                Test-RescueFocusSample $view $plan $stroke.role $previous
                $previous=$view
            }
            Assert-Route ($valid.Count -eq 3 -and $valid[0] -and !$valid[1] -and $valid[2]) `
                "$($stroke.role) loaded stroke rejects transient $($stroke.fault)"
        }
        foreach ($change in @({$sample.focus=$true},{$sample.relaying=$false},{$sample.inputMap='Driving'},
            {$sample.samples=10},{$sample.paused=$false},{$sample.mode='Riding'})) {
            $sample=$background.Clone()
            & $change
            Assert-Route (!(Test-RescueFocusSample $sample $plan $driver $prior)) "reject background proof $change"
        }
        $foreground.focus=$false
        Assert-Route (!(Test-RescueFocusSample $foreground $plan $walker $null)) 'walker lost foreground'
        $pair[$driver].rig=@{'rig-clip-direct'=$true;'rig-clip-tree'=$true}
        foreach ($v in $pair.Values) {
            $person=Get-FieldPerson $v $pair[$walker].me
            $person.seated=$false
            $car=Get-RescueCar $v $plan
            $car.cable=@{generation=1;attached=$true;id=15}
            $car.stock.cable=@{attached=$true;fixedPoint=$true;state='AttachedToStaticObject';length=6
                socketLocal=$slot.local;end=$target}
        }
        $plan.cable=15
        Assert-Route (Test-RescueClip $pair $plan) "$driver matching native endpoint"
        # A cancelled menu may be followed by focus loss before or during W.
        # Keep real obstructions distinct, even with a background test window.
        & {
            function Send-FieldAction($Dir,$Role,$Action) { ++$sim.moves }
            function Wait-FieldFact($Dir,$Name,$Accept) {
                $v=$sim.pair[$walker]
                $v.focus=$false; $v.inputMap='UIWithCameraZoomAndOrbit'; $v.paused=$false
                $v.atMs=0
                Assert-Route (!(& $Accept $sim.pair)) 'reject stale walk snapshot'
                if ($sim.moves) {
                    $v.atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                    Assert-Route (!(& $Accept $sim.pair)) 'keep the release settling interval'
                }
                $v.atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+500
                $v.paused=$null
                Assert-Route (!(& $Accept $sim.pair)) 'require explicit unpaused state'
                $v.paused=$true
                Assert-Route (!(& $Accept $sim.pair)) 'reject paused gameplay map'
                $v.paused=$sim.moves -eq $loseAt
                if ($v.paused) { $v.inputMap='GameHasNoFocus' }
                if (!(& $Accept $sim.pair)) { throw 'Expected a usable walking map.' }
                return $sim.pair
            }
            foreach ($loseAt in 0,1,-1) {
                $sim=@{pair=($pair | ConvertTo-Json -Depth 10 | ConvertFrom-Json -AsHashtable);moves=0}
                $reason=''
                try { $null=Move-RescueWalker $dir $plan @{x=0;z=20} .5 $false }
                catch { $reason=$_.Exception.Message }
                if ($loseAt -ge 0) {
                    Assert-Route ($sim.moves -eq $loseAt -and $reason -like '*focus loss*') 'focus loss cannot count as a blocked path'
                } else {
                    Assert-Route ($sim.moves -eq 2 -and $reason -like 'Walking route blocked*') 'keep the two-pulse obstruction limit'
                }
            }
        }
        # Replay the close front corner with only synthetic snapshots and
        # fixed short key strokes. No real observer or keyboard is called.
        & {
            $sim=@{pair=($pair | ConvertTo-Json -Depth 10 | ConvertFrom-Json -AsHashtable);moves=0}
            foreach ($v in $sim.pair.Values) {
                $v.yaw=0
                $car=Get-RescueCar $v $plan
                $car.x=0; $car.throttle=0; $car.operation=@{id=0}
                $car.stock.right=@{x=1;y=0;z=0}
                $car.stock.facing=@{x=0;y=0;z=1}
                $car.stock.pull=$car.stock.extend=$car.stock.release=$false
                $car.cable.length=6; $car.stock.cable.motion='Still'
                $person=Get-FieldPerson $v $plan.people[$walker]
                $person.x=1.33; $person.z=2.36
            }
            function Wait-FieldFact($Dir,$Name,$Probe) {
                if (!(& $Probe $sim.pair)) { throw "Synthetic observation rejected: $Name" }
                return $sim.pair
            }
            function Send-FieldAction($Dir,$Role,$Action) {
                if ($Role -cne $walker -or $Action -cne 'step-forward') { throw 'Unexpected clearance input' }
                $sim.moves++
                foreach ($v in $sim.pair.Values) {
                    $v.atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1000
                    if (!$sim.blocked) { (Get-FieldPerson $v $plan.people[$walker]).z+=.44 }
                }
            }
            $view=$sim.pair[$walker]
            $person=Get-FieldPerson $view $plan.people[$walker]
            $view.yaw=119
            $near=Get-TreeClearance $view $plan
            Assert-Route (!$near.clear -and $near.step -ceq 'step-left' -and $near.gap -lt .15) "$driver aimed tree clearance"
            $view.yaw=0
            $result=Move-ClearOfTreeCable $dir $plan
            Assert-Route ($sim.moves -eq 2 -and (Test-CableHold $result $plan)) "$driver clipped walker steps clear before reel"
            $null=Move-ClearOfTreeCable $dir $plan
            Assert-Route ($sim.moves -eq 2) "$driver already clear stays still"
            $person.x=5; $person.z=2.5
            $opposite=Get-TreeClearance $view $plan
            Assert-Route ($opposite.side -eq -1 -and $opposite.step -ceq 'step-back') "$driver opposite side stays off cable"
            $peer=Get-FieldPerson $sim.pair[$driver] $plan.people[$walker]
            $peer.x=5; $peer.z=2.95; $person.z=2.75
            $failed=$false
            try { $null=Move-ClearOfTreeCable $dir $plan } catch { $failed=$_.Exception.Message -like 'Walker crossed*' }
            Assert-Route ($failed -and $sim.moves -eq 2) "$driver conflicting cable sides block movement"
            $person.z=2.95; $sim.blocked=$true
            $failed=$false
            try { $null=Move-ClearOfTreeCable $dir $plan } catch { $failed=$_.Exception.Message -like 'Walker crossed*' }
            Assert-Route ($failed -and $sim.moves -eq 3) "$driver blocked clearance cannot continue to reel"
            $person.x=1.33; $person.z=2
            $failed=$false
            try { $null=Get-TreeClearance $view $plan } catch { $failed=$true }
            Assert-Route $failed "$driver reject a step into the bumper"
            $person.x=5; $person.z=2.95
            (Get-RescueCar $view $plan).cable.id++
            Assert-Route (!(Test-CableHold $sim.pair $plan)) "$driver reject changed cable during clearance"
        }
        $plant=$plan.Clone()
        $plant.item=77
        $plant.home=$pair[$walker].current
        $plant.cursor=@{x=2;y=1;z=2}
        foreach ($v in $pair.Values) {
            $v.tools=@{active=$false;charges=0;placements=0}
            $v.inventory=@{item=77;available=1;equipped=1}
            $v.inputMap='UIWithCameraZoomAndOrbit'; $v.paused=$false
            foreach ($c in $v.cars) { $c.stock.portable=@{id=0} }
        }
        Assert-Route (Test-PlacementMap $pair[$walker]) "$walker active walking input"
        Assert-Route (Test-PlacementStock $pair $plant $false) 'no charge or registered anchor after cancel'
        $observed=@{outcome='REFUSED';item=77;aimed=$true;submitted=$true;seen=3;controls=1
            point=@{x=1;y=0;z=0};reason='HasObstacleClearance'}
        Assert-Route (Test-GroundRefusal $observed $plant) 'fresh native refusal at measured point'
        foreach ($change in @({$row.item++},{$row.seen=2},{$row.controls=0},{$row.controls++},
            {$row.aimed=$false},{$row.submitted=$false},{$row.point=$null},{$row.reason='IsAnchorReachable'},
            {$row.reason='other'},{$row.outcome='UNRUN'})) {
            $row=$observed.Clone()
            & $change
            Assert-Route (!(Test-GroundRefusal $row $plant)) "reject missing refusal after $change"
        }
        $pair[$walker].tools=@{active=$false;charges=1;placements=1;chargedOwner=$pair[$walker].me
            chargedItem=77;placedItem=77;placedAt=@{x=2;y=1;z=2}}
        $pair[$walker].inventory.available=0
        foreach ($v in $pair.Values) {
            $a=Get-AnchorRegistry $v $plant
            $a.id=189; $a.position=@{x=2;y=1;z=2}
        }
        $plant.anchor=189
        Assert-Route (Test-PlacementStock $pair $plant $true) 'paid once with matching registry'
        $rear=@{index=2;local=@{x=0;y=.48;z=-1.87};position=@{x=0;y=1;z=6}}
        $world.sockets=@($slot,$rear)
        Set-AnchorPlan $plant $survey $pair
        Assert-Route ($plant.socket -eq 2 -and $plant.end.z -eq 2) 'unique rear socket and actual portable position'
        # Ordinary portable selection stores a local point about .943 m up a
        # kinematic body. The visible point and registry use world coordinates.
        $mountPlan=$plant.Clone()
        $mountPlan.end=@{x=2;y=1.943;z=2}
        $mountPlan.anchorLocal=@{x=0;y=.943;z=0}
        $mounted=@{attached=$true;state='AttachedToMovableObject';fixedPoint=$false;socketLocal=$plant.local
            end=$mountPlan.anchorLocal;length=8.75;mount=@{id=189;kinematic=$true;linear=0;angular=0
                world=$mountPlan.end;position=$plant.basePoint}}
        Assert-Route (Test-StockAttachment $mounted $mountPlan) 'stock body-local portable projection'
        foreach ($change in @({$copy.mount.id++},{$copy.mount.position.x++},{$copy.mount.world.x++},
            {$copy.mount.kinematic=$false},{$copy.mount.angular=1},{$copy.end.z++},{$copy.fixedPoint=$true},
            {$copy.state='AttachedToOtherPlayer'},{$copy.end=$copy.mount.world})) {
            $copy=$mounted|ConvertTo-Json -Depth 6|ConvertFrom-Json -AsHashtable
            & $change
            Assert-Route (!(Test-StockAttachment $copy $mountPlan)) "reject portable cable $change"
        }
        $pair[$walker].hook=@{carrying=$true;ready=$true;truck=$plan.truck;generation=$plan.generation;socket=2
            kind='Portable';objectId=189;end=@{x=2;y=1.6;z=2};hand=@{x=2;y=2;z=3}}
        Assert-Route (Test-TargetInReach $pair[$walker] $plant) 'portable hook at correct registered object'
        $pair[$walker].hook.objectId++
        Assert-Route (!(Test-TargetInReach $pair[$walker] $plant)) 'different portable at same point'
        $pair[$walker].hook.objectId--
        $pair[$walker].hook.kind='Tree'
        Assert-Route (!(Test-TargetInReach $pair[$walker] $plant)) 'tree is not the charged anchor'
        $pair[$walker].hook.kind='Portable'
        $anchor=Get-AnchorRegistry $pair[$walker] $plant
        $anchor.id++
        Assert-Route (!(Test-TargetInReach $pair[$walker] $plant)) 'replacement invalidates old preview'
        $anchor.id--
        $world.range=2
        $failed=$false
        try { Set-AnchorPlan $plant $survey $pair } catch { $failed=$true }
        Assert-Route $failed 'new anchor beyond range'
        $world.range=10
        $placement=$pair|ConvertTo-Json -Depth 10 -Compress
        foreach ($change in @({$w.tools.charges++},{$w.tools.placements=0},{$w.inventory.available=1},{$w.inventory.equipped=0},
            {$w.inventory.item++},{$w.tools.chargedItem++},{$w.tools.placedItem++},{$w.tools.chargedOwner++},
            {$w.tools.placedAt.z++},{$other.id++},{$other.position.y++},{$test[$driver].tools.charges++})) {
            $test=$placement | ConvertFrom-Json -AsHashtable -Depth 10
            $w=$test[$walker]
            $other=Get-AnchorRegistry $test[$driver] $plant
            & $change
            Assert-Route (!(Test-PlacementStock $test $plant $true)) "reject portable outcome after $change"
        }
        $w.paused=$true
        Assert-Route (!(Test-PlacementMap $w)) 'no shortcut while paused'
        $w.paused=$false; $w.inputMap='No focus'
        Assert-Route (!(Test-PlacementMap $w)) 'no shortcut outside the gameplay input map'
        $server=Get-RescueCar $pair.Host $plan
        $detached=@{id=$plan.truck;owner=$plan.owner;operation=@{id=0};cable=@{generation=1;id=0;attached=$false}
            stock=@{pull=$false;extend=$false;release=$false;cable=@{attached=$false;state='Disabled';motion='Still'}}}
        Assert-Route (Test-ReleasedCar $detached $plan) 'both cable representations clear'
        foreach ($change in @({$copy.cable.id=2},{$copy.stock.cable.attached=$true},{$copy.stock.cable.state='AttachedToStaticObject'},
            {$copy.cable.generation++},{$copy.stock.release=$true},{$copy.operation.id=7},{$copy.stock.cable.motion='Pulling'})) {
            $copy=$detached|ConvertTo-Json -Depth 5|ConvertFrom-Json -AsHashtable
            & $change
            Assert-Route (!(Test-ReleasedCar $copy $plan)) "reject transient release after $change"
        }
        $rows=foreach ($i in 0..11) {
            $row=$server|ConvertTo-Json -Depth 8 -Compress|ConvertFrom-Json -AsHashtable
            $row.atMs=1000+90*$i
            $row.tick=100+4*$i
            if ($i -ge 6) { $row.stopMs=1500; $row.stopTick=122 }
            $row.x=.04*[math]::Min($i,6)
            $row.throttle=0
            $row.stock.release=$false; $row.stock.pull=$false; $row.stock.extend=$false
            $row.operation=@{id=0}
            $c=$row.stock.cable
            $c.motion='Still'; $c.slipping=$false; $c.stalled=$false; $c.taut=$true; $c.tension=500; $c.normalized=.4
            $c.length=6-$row.x
            if ($i -gt 0 -and $i -lt 6) {
                $row.operation=@{id=1;cable=15;player=$pair[$walker].me}
                $c.motion='Pulling'
            }
            $row
        }
        $result=Measure-LoadedStroke $rows $plan Pulling .01
        Assert-Route ($result.activeSamples -eq 5 -and $result.towardAnchorM -gt .1) "$driver loaded server stroke"
        # Build 27598189, paired front-socket trial. One transient stock stall
        # was followed by actual shortening and renewed tension on the same hook.
        $rows[3].stock.cable.stalled=$true
        $recovered=Measure-LoadedStroke $rows $plan Pulling .01
        Assert-Route ($recovered.activeSamples -eq 4 -and $recovered.stalledSamples -eq 1) 'resumed loaded pull after stall'
        $rows[3].stock.cable.stalled=$false
        $rows[6].stock.cable.motion='Pulling'
        $rows[6].stock.cable.stalled=$true
        $rows[6].stock.cable.length=5.8
        $transit=Measure-LoadedStroke $rows $plan Pulling .01
        Assert-Route ($transit.activeSamples -eq 5 -and $transit.stalledSamples -eq 1 -and
            $transit.heldMs -ge 250) 'ignored delayed stall, then confirmed shorter loaded hold'
        $rows[6].stock.cable.motion='Still'
        $rows[6].stock.cable.stalled=$false
        $rows[6].stock.cable.length=5.76
        $file=[IO.File]::Open("$dir/Host.rescue.ndjson",'Create','Write','Read')
        $writer=[IO.StreamWriter]::new($file)
        try {
            $first=$pair.Host.atMs
            $last=$first
            foreach ($row in $rows) {
                $view=$pair.Host.Clone()
                $view.cars=@($row)
                $view.atMs=$last; $view.tick=$last
                $entry=@{action='field';run=$plan.run;owner=$view.me;pid=$view.pid;atMs=$last;tick=$last;data=$view}
                $writer.WriteLine(($entry | ConvertTo-Json -Compress -Depth 10))
                $last+=90
            }
            $writer.Write('{"unfinished":')
            $writer.Flush()
            $interval=@(Read-LoadInterval $dir $plan Host @{Host=@{atMs=$first}} @{Host=@{atMs=$last-90}})
            Assert-Route ($interval.Count -eq $rows.Count) 'read beside active game writer without reading partial tail'
        } finally { $writer.Dispose(); $file.Dispose() }
        # A client received a new operation 82 ms after a sample at the same
        # Fusion tick. Input advanced three times. No physics changed yet.
        $first=$pair.Guest.Clone()
        $first.cars=@($rows[0].Clone())
        $first.cars[0].local=$driver -eq 'Guest'
        $first.cars[0].kinematic=$true
        $first.tick=121; $first.atMs=1000; $first.samples=36
        $repeat=$first|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
        $repeat.samples+=3; $repeat.atMs+=82
        $repeat.cars[0].operation=$rows[1].operation
        $grant=@{Truck=@{NetworkId=$plan.truck;Generation=$plan.generation};Cable=$plan.cable;Grant=1;Operator=$pair[$walker].me}
        $events=@(
            @{action='field';run=$plan.run;owner=$first.me;pid=$first.pid;atMs=1000;tick=121;data=$first}
            @{action='control';run=$plan.run;owner=$first.me;pid=$first.pid;atMs=1020;tick=121;data=$grant}
            @{action='field';run=$plan.run;owner=$first.me;pid=$first.pid;atMs=1082;tick=121;data=$repeat}
        )
        $duplicate=$events|ConvertTo-Json -Compress -Depth 11
        function Read-GuestFixture($Entries) {
            $lines=$Entries | ForEach-Object { $_|ConvertTo-Json -Compress -Depth 10 }
            [IO.File]::WriteAllLines("$dir/Guest.rescue.ndjson",[string[]]$lines)
            Read-LoadInterval $dir $plan Guest @{Guest=@{atMs=1000}} @{Guest=@{atMs=$Entries[-1].data.atMs}}
        }
        $timeline=@(Read-GuestFixture $events)
        Assert-Route ($timeline.Count -eq 2 -and !$timeline[0].repeated -and $timeline[1].repeated -and
            !$timeline[0].operation.id -and $timeline[1].operation.id -eq 1) 'ordered guest messages, one physical tick'
        foreach ($change in @({$r.expiredWinchNotice=$true},{$r.Remove('expiredWinchNotice')},
            {$r.cars[0].x++},{$r.cars[0].stock.cable.length+=.01},{$r.samples=36},
            {$r.tick--; $bad[2].tick--},{$r.atMs=1501},{$r.atMs=999},{$bad[1].data.Grant++},{$bad[1].data.Cable++})) {
            $bad=$duplicate|ConvertFrom-Json -AsHashtable -Depth 11
            $r=$bad[2].data
            & $change
            $failed=$false
            try { $null=Read-GuestFixture $bad } catch { $failed=$true }
            Assert-Route $failed "conflicting guest tick after $change"
        }
        $good=$rows|ConvertTo-Json -Depth 8 -Compress
        # A client driver receives the release after the host. The earlier
        # confirmed input can remain visible while Fusion settles.
        $remote=$good|ConvertFrom-Json -Depth 8 -AsHashtable
        $remote[9].repeated=$true
        $failed=$false
        try { $null=Measure-Release $remote[0..9] Pulling } catch { $failed=$true }
        Assert-Route $failed 'a duplicate cannot lengthen the neutral hold'
        $remote[9].repeated=$false
        foreach ($v in $remote) {
            $v.atMs+=300
            if ($v.stopMs) { $v.stopMs+=300 }
        }
        $remote[6].stock.pull=$true
        $clientResult=Measure-LoadedStroke $rows $plan Pulling .01 $remote
        Assert-Route ($clientResult.transitMs -eq 300 -and $clientResult.driverSettleMs -eq 130) 'bound each release clock'
        $remote[9].stock.pull=$true
        $failed=$false
        try { $null=Measure-LoadedStroke $rows $plan Pulling .01 $remote } catch { $failed=$true }
        Assert-Route $failed 'owner input revived after neutral'
        foreach ($change in @({$rows[3].throttle=.1},{$rows[3].kinematic=$true},{$rows[3].stock.cable.slipping=$true},
            {$rows[5].stock.cable.stalled=$true; $rows[5].stock.cable.length=5.76},
            {$rows[3].stock.cable.stalled=$true; $rows[3].stock.cable.length=1},
            {$rows[6].stopMs=1000},{$rows[6].stopTick=90},{$rows[8].stock.pull=$true},{$rows[6].stock.extend=$true},
            {$rows[8].stock.cable.motion='Pulling'},{$rows[8].stock.cable.stalled=$true},
            {$rows[8].operation.id=1},{$rows[-1].atMs=$rows[6].atMs+200},
            {$rows | ForEach-Object {$_.stock.cable.stalled=$true}},
            {$rows[3].operation.id++},{$rows[2].operation.cable++},{$rows[1].operation.player=12},
            {$rows[3].stock.cable.motion='Extending'},{$rows[-1].stock.cable.length=6},{$rows[-1].x=0},
            {$rows[-1].x=-.4},{$rows[3].stock.cable.end.z++},{$rows[-1].operation.id=1},
            {$rows | ForEach-Object {$_.stock.cable.tension=0}},{$rows | ForEach-Object {$_.stock.cable.taut=$false}})) {
            $rows=$good|ConvertFrom-Json -Depth 8 -AsHashtable
            & $change
            $failed=$false
            try { $null=Measure-LoadedStroke $rows $plan Pulling .01 } catch { $failed=$true }
            Assert-Route $failed "reject loaded stroke after $change"
        }
        $rows=$good|ConvertFrom-Json -Depth 8 -AsHashtable
        foreach ($row in $rows) {
            if ($row.operation.id) { $row.stock.cable.motion='Extending' }
            $row.stock.cable.length=12-$row.stock.cable.length
            $row.stock.cable.taut=$false
        }
        Assert-Route ((Measure-LoadedStroke $rows $plan Extending .01).toM -gt 6) 'stock payout into slack'
        $json=$pair|ConvertTo-Json -Depth 9 -Compress
        $ride=$json|ConvertFrom-Json -Depth 9 -AsHashtable
        $plan.home=$ride[$walker].current
        foreach ($v in $ride.Values) {
            foreach ($vehicle in $v.cars) {
                $vehicle.stock.right=@{x=1;y=0;z=0}
                $vehicle.stock.facing=@{x=0;y=0;z=1}
                $vehicle.cable.id=0
                $vehicle.stock.cable.attached=$false
            }
            $rider=Get-FieldPerson $v $plan.people[$walker]
            $rider.x=(Get-RescueCar $v $plan).x+1.55
        }
        Assert-Route (Test-BoardApproach $ride $plan) "$driver passenger door reached"
        Assert-Route (@(Get-BoardPath $ride $plan).Count -eq 0) 'skip walking at passenger door'
        $rider.x+=2
        Assert-Route (!(Test-BoardApproach $ride $plan)) 'reject distant door in one view'
        $testPlan=$plan.Clone()
        $truck=Get-RescueCar $ride[$walker] $plan
        $testPlan.end=Get-RescueDoor $truck 1.58 2.49
        $path=@(Get-BoardPath $ride $testPlan)
        $parked=Get-RescueDoor $truck -5 0
        Assert-Route (Test-BackRoute $truck $parked @($testPlan.end)) 'back away from close tree'
        Assert-Route (!(Test-BackRoute $truck $parked @($testPlan.end,(Get-RescueDoor $truck 1 -4)))) 'tree blocks reverse'
        Assert-Route (!(Test-BackRoute $truck (Get-RescueDoor $truck 0 -5) @($testPlan.end))) 'parked truck blocks reverse'
        Assert-Route (!(Test-FrontTree $truck (Get-RescueDoor $truck 6 2))) 'open front aisle'
        Assert-Route ($path.Count -eq 4 -and $path[0].x -lt $truck.x-1.8 -and
            $path[1].z -lt $truck.z-3 -and $path[2].x -gt $truck.x+1.8) 'clear trunk via rear'
        $fender=Get-RescueDoor $truck -1.02 1.84
        Assert-Route ((Get-BoardStep $truck $fender $path[1] 160 0) -ceq 'step-right') 'steer away before fender'
        Assert-Route ((Get-BoardStep $truck $fender $path[1] 160 1) -ceq 'step-right') 'recover lateral clearance'
        Assert-Route ((Get-BoardStep $truck $fender $path[1] 160 2) -ceq 'step-back') 'back away after missed correction'
        Assert-Route ((Get-BoardStep $truck (Get-RescueDoor $truck -2.2 1.9) $path[1] 180 0) -ceq 'walk-forward') 'clear aisle'
        Assert-Route ((Get-BoardStep $truck (Get-RescueDoor $truck -2.2 1.9) $path[1] 150 0) -ceq 'step-forward') 'short step at angle'
        Assert-Route ((Get-BoardStep $truck (Get-RescueDoor $truck -.5 -2.4) $path[2] 90 0) -ceq 'step-right') 'clear rear'
        Assert-Route ((Get-BoardStep $truck (Get-RescueDoor $truck 1.3 -2) $path[3] 0 0) -ceq 'step-right') 'clear passenger fender'
        $truck.stock.right=@{x=0;y=0;z=-1}
        $truck.stock.facing=@{x=1;y=0;z=0}
        $testPlan.end=Get-RescueDoor $truck 1.58 2.49
        $path=@(Get-BoardPath $ride $testPlan)
        Assert-Route ($path.Count -eq 4 -and $path[0].z -gt $truck.z+1.8 -and
            $path[1].x -lt $truck.x-3 -and $path[2].z -lt $truck.z-1.8) 'approach rotates with truck'
        foreach ($v in $ride.Values) {
            $rider=Get-FieldPerson $v $plan.people[$walker]
            $rider.x=(Get-RescueCar $v $plan).x+.85
            $rider.seated=$true
        }
        $ride[$walker].mode='Riding'
        Assert-Route (!(Test-RescueRide $ride $plan)) 'rider in wrong truck'
        $ride[$walker].current=$plan.truck
        Assert-Route (Test-RescueRide $ride $plan) "$driver retains the wheel"
        foreach ($change in @({$v.run='another'},{$v.pid++},{$v.me++},{$car.id++},{$car.cable.generation++},
            {$v.rig.prompt=$false},{$car.cable.id++},{$car.stock.cable.end.x+=.3},
            {$car.stock.cable.socketLocal.y+=.3},{$car.stock.cable.fixedPoint=$false},{$car.stock.cable.attached=$false},
            {$car.stock.cable.state='Disabled'},{$car.kinematic=$true},{$pair[$driver].rig.Clear()})) {
            $pair=$json|ConvertFrom-Json -Depth 9 -AsHashtable
            $v=$pair.Host
            $car=Get-RescueCar $v $plan
            & $change
            Assert-Route (!(Test-RescueClip $pair $plan)) "reject $driver clip after $change"
        }
    }
    & "$PSScriptRoot/Test-SwimWitness.ps1"
    & "$PSScriptRoot/../../../tests/Foot/Test-TerrainVisuals.ps1"
    & "$PSScriptRoot/Test-TerrainPictures.ps1"
    & "$PSScriptRoot/Test-SprayTrial.ps1"
    & "$PSScriptRoot/Test-WeatherCase.ps1"
    Test-StockFixtures $dir
    . "$PSScriptRoot/RoofTrial.ps1"
    Test-CrewTerrainFixtures
    $count+=Test-RiderLoadFixtures
    $count+=Test-BankLoadFixtures
    & "$PSScriptRoot/Test-FleetHang.ps1"
    . "$PSScriptRoot/ImpactTrial.ps1"
    $count+=Test-ImpactTrialReplay
    . "$PSScriptRoot/GripTrial.ps1"
    Test-GripTrialFixtures
    & {
        $op='OpenRepairingUI'
        $a=@{local=$true;sent=$false;owner=3;vehicle=503;anchor=8;item=23;loaded=8;remaining=8;index=1;capacity=3;operation=$op}
        $b=$a.Clone()
        $b.local=$false
        $pair=@{Guest=@{kit=$a;me=3;current=503};Host=@{kit=$b;me=2;current=502}}
        Assert-Route (Test-FieldKit $pair Guest Host $op $false) 'unspent stock recognized'
        $prior=$a.Clone()
        $a.sent=$true
        $a.loaded=$a.remaining=23
        Assert-Route (!(Test-FieldKit $pair Guest Host $op $true $prior)) 'owner-only update'
        $b.loaded=$b.remaining=23
        Assert-Route (Test-FieldKit $pair Guest Host $op $true $prior) 'both native inventories replicated'
        foreach ($field in 'loaded','remaining','item','vehicle','owner','anchor','sent','local','operation','index','capacity') {
            $old=$b[$field]
            $b[$field]=if ($field -in 'sent','local') {$true} else {0}
            Assert-Route (!(Test-FieldKit $pair Guest Host $op $true $prior)) "mismatched peer $field"
            $b[$field]=$old
        }
        $a.anchor=$b.anchor=12
        Assert-Route (!(Test-FieldKit $pair Guest Host $op $true $prior)) 'earlier slot did not match'
    }
    "PASS $count local route and input isolation checks (synthetic)"
} finally {
    foreach ($name in 'Host.pid','Guest.pid','Host.json','Guest.json','Host.survey.json','Host.stock.json','Host.stock.ndjson',
            'watch','mode.txt','Guest.tmp','Guest.request','Host.rescue.ndjson','Guest.rescue.ndjson') {
        [IO.File]::Delete((Join-Path $dir $name))
    }
    [IO.Directory]::Delete($dir)
}
