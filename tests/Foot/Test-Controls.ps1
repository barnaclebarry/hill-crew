#Requires -Version 7.2
# Supervised route logic against disposable marker files and synthetic field
# samples. No launch, network, stock objects, timer delays or device access.
$ErrorActionPreference='Stop'
$proof="$PSScriptRoot/../../live/Local/Proof"
. "$proof/../Monitor.ps1"
. "$proof/Exercise.ps1"
. "$proof/Rescue.ps1"
. "$proof/Controls.ps1"

function Assert-Controls([bool]$Ok,[string]$Case) {
    if (!$Ok) { throw "Failed Controls check $Case." }
    $script:count++
}

function Initialize-ControlFixture($Driver='Host',$Fault='') {
    $walker=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $script:sim=@{
        driver=$Driver; walker=$walker; mode='Driving'; hood=$true; eye=$true; low=$false
        run=[guid]::NewGuid().ToString('N'); time=10000; tick=200; events=@(); saved=@(); fault=$Fault
        Host=@{owner=7;truck=301;generation=9}; Guest=@{owner=11;truck=522;generation=15}
    }
    $script:fixture=Join-Path $root $sim.run
    [void][IO.Directory]::CreateDirectory($fixture)
    foreach ($name in 'mode.txt','watch','live') { [IO.File]::WriteAllText("$fixture/$name",'Controls') }
}

function New-ControlBody([int]$Owner,[bool]$Seated,[double]$Z=100,[double]$Height=0) {
    @{owner=$Owner; x=12; y=8.925+$Height; z=$Z; seated=$Seated; carrying=$false; hiddenInSeat=$Seated
        crouched=$sim.low -and !$Seated; stance=[int]($sim.low -and !$Seated)
        mesh=$true; drawnLayer=$true; supported=$true; visible=$false; outsideFrame=$true}
}

function New-ControlFrame([string]$Role) {
    $actor=$sim[$Role]
    $mode=if ($Role -eq $sim.walker) { $sim.mode } else { 'Driving' }
    $truck=if ($mode -eq 'Riding') { $sim[$sim.driver] } else { $actor }
    $seat=if ($mode -eq 'Riding') { 1 } elseif ($mode -eq 'Driving') { 0 } else { -1 }
    $hood=$seat -ge 0 -and ($Role -eq $sim.driver -or $sim.hood)
    $native=if ($hood -and $seat -eq 0) { 'Hood' } else { 'Orbit' }
    $frame=@{
        run=$sim.run; me=$actor.owner; pid=6000+$actor.owner; tick=$sim.tick; atMs=$sim.time; samples=$sim.tick
        mode=$mode; current=$truck.truck; paused=$false; state='StateGame'; both=$true; crew=$true
        view=@{mode=$mode; seat=$seat; truck=$truck.truck; generation=$truck.generation; hood=$hood
            selected=$native; live=$native; first=$seat -eq -1 -and $sim.eye}
        tools=@{active=$false}; people=@(); cars=@()
        offer=@{kind='Exit';truck=$truck.truck;generation=$truck.generation;seat=$seat;prompt='E   get out'}
    }
    foreach ($side in 'Host','Guest') {
        $owner=$sim[$side]
        $frame.cars+=@{id=$owner.truck; owner=$owner.owner; x=$owner.owner; y=8; z=100; speed=0
            local=$side -eq $Role; cable=@{generation=$owner.generation}}
        $frame.people+=New-ControlBody $owner.owner ($side -eq $sim.driver -or $sim.mode -ne 'Walking')
    }
    if ($mode -eq 'Walking') {
        $height=if ($sim.low) { 1.27 } else { 1.82 }
        $frame.exitProbe=@{locked=$true;player=$actor.owner;ground=@{
            grounded=$true;crouched=$sim.low;height=$height;radius=.3;center=@{y=$height/2};position=@{x=12;y=8;z=100}}}
        $frame.motion=@{owner=$actor.owner;truck=$actor.truck;firstPerson=$sim.eye;grounded=$true;airborne=$false
            upperHidden=$sim.eye;upperVisible=!$sim.eye;gloveEnabled=$true;speed=0;carrying=$false;x=12;y=8;z=100
            input=@{x=0;z=0;sprint=$false;jump=$false}}
    }
    return $frame
}

function Get-FieldPair($Dir,$ToolUser) {
    $sim.time+=1000
    $sim.tick+=20
    return @{Host=New-ControlFrame Host;Guest=New-ControlFrame Guest}
}

# FieldProof emits a compact record without the complete truck and view
# inventory. Use a 50 ms sampling interval and 100 ms of remote presentation lag.
function New-ControlTracks($Pair) {
    $walker=$Pair[$sim.walker]
    $driver=$Pair[$sim.driver]
    $local=@()
    $remote=@()
    $z=100.0
    for ($i=0;$i -lt 71;$i++) {
        $sprint=$i -in 18..26
        $jump=$i -in 36..61
        $forward=$sprint -or $i -in 5..11
        $speed=if ($sprint) { 5.4 } elseif ($forward) { 2.15 } else { 0 }
        $z+=$speed*.05
        $t=[math]::Max(0.0,($i-35)*.05)
        $lift=[math]::Max(0.0,(5.6*$t-9*$t*$t))
        $common=@{run=$walker.run;state='StateGame';tick=$walker.tick+$i+1;atMs=$walker.atMs+50*($i+1)
            crew=$true;both=$true;paused=$false}
        $m=@{owner=$walker.me;truck=$walker.motion.truck;x=12;z=$z;y=8+$lift;frame=300+3*$i;time=5+.05*$i
            speed=$speed;bodyYaw=0;viewYaw=0;cameraYaw=0;handError=0;poseError=0;carrying=$false
            firstPerson=$true;upperHidden=$true;upperVisible=$false;gloveEnabled=$true
            grounded=$lift -eq 0;airborne=$lift -gt 0;input=@{x=0;z=[int]$forward;sprint=$sprint;jump=$jump}}
        $hips=New-ControlBody $walker.me $false $z $lift
        $parked=New-ControlBody $driver.me $true
        $stage=if ($lift -gt 0) { 'Air' } elseif ($sprint) { 'Sprint' } elseif ($forward) { 'Walk' } else { 'Idle' }
        $leg=if ($i%2) { 1 } else { -1 }
        $skin=@{player=$walker.me;frame=$m.frame;stage=$stage;healthy=$true;mask=14;first=$true
            shadowMask=15;shadowsOnly=1;seated=$false
            vertices=17300;faces=24288;joints=55;driftMm=.1;gloveMm=5.4;bootMm=.3
            strideMm=195*$leg;sleeveMm=-105*$leg;bakeFrame=@{Idle=300;Walk=315;Sprint=354;Air=408}[$stage]}
        $local+=$common+@{me=$walker.me;pid=$walker.pid;mode='Walking';motion=$m;character=$skin;people=@($hips,$parked)}
        $delay=$local[[math]::Max(0,$i-2)].people[0].Clone()
        $remote+=$common+@{me=$driver.me;pid=$driver.pid;mode='Driving';motion=$null;people=@($parked,$delay)}
    }
    return @{$sim.walker=$local;$sim.driver=$remote}
}

# Reproduce FieldCheck's wall-clock deadlines and the 44 ms FieldMod poll on
# two independently paced update loops. Key changes queue for the next update.
function New-PolledControlTracks($Pair,[int]$Hz,[int]$PeerHz,[double]$Scale,[bool]$BeforeMotor) {
    $owner=$Pair[$sim.walker]
    $driver=$Pair[$sim.driver]
    $parked=New-ControlBody $driver.me $true
    $holds=395,465,1350
    $command=$frame=$until=0
    $request=320
    $state='poll'
    $held=$shift=$previousJump=$false
    $stop=8000
    $time=40.0
    $elapsed=$height=$velocity=0.0
    $x=12.0; $z=100.0
    $previous=@{x=$x;z=$z;lift=0.0;speed=0.0}
    $yaw=37.0
    $rad=$yaw*[math]::PI/180
    $local=@(); $remote=@(); $packets=@()
    $capture=74; $transmit=22
    while ($elapsed -lt $stop) {
        $frame++
        $ms=(1000.0/$Hz)*(1+.05*[math]::Sin($frame*2.3))
        $elapsed+=$ms
        $now=[long]$elapsed
        if ($now -ge $stop) { break }
        $dt=$Scale*$ms/1000
        $time+=$dt
        $forward=$held -and $command -lt 2
        $jump=$held -and $command -eq 2
        $speed=if (!$forward) { 0 } elseif ($shift) { 5.4 } else { 2.15 }
        if ($jump -and !$previousJump) { $velocity=5.6 }
        $previousJump=$jump
        # The motor integrates several substeps per render update. Unity
        # positions are singles, while timeAsDouble is a scaled simulation clock.
        $n=[math]::Ceiling(60*$dt)
        $h=$dt/$n
        for ($i=0;$i -lt $n;$i++) {
            $x=[single]($x+$speed*$h*[math]::Sin($rad))
            $z=[single]($z+$speed*$h*[math]::Cos($rad))
            $height=[math]::Max(0.0,($height+$h*($velocity-9*$h)))
            $velocity=if ($height -eq 0) { 0.0 } else { $velocity-18*$h }
        }
        if ($now -ge $transmit) {
            $packets+=@{at=$now+28; x=$x; y=8.925+$height; z=$z}
            $transmit=$now+100
        }
        $pose=@{x=$x;z=$z;lift=$height;speed=$speed}
        if ($now -ge $capture) {
            $capture=$now+44
            # Both mods observe OnUpdate. The physical device can already
            # have changed when the previous completed pose is sampled.
            $shown=if ($BeforeMotor) { $previous } else { $pose }
            $hip=New-ControlBody $owner.me $false $shown.z $shown.lift
            $hip.x=$shown.x
            if ($shown.speed) { $hip.y-=.018 }
            $local+=@{run=$owner.run;pid=$owner.pid;me=$owner.me;tick=$owner.tick+[int]($now/20)
                atMs=$owner.atMs+$now+[int](2*[math]::Cos($frame));state='StateGame';mode='Walking'
                both=$true;crew=$true;paused=$false
                people=@($hip,$parked)
                motion=@{frame=300+$frame;time=$time;owner=$owner.me;truck=$owner.motion.truck;x=$shown.x;z=$shown.z
                    y=[single](8+$shown.lift);speed=$shown.speed;grounded=$shown.lift -eq 0;airborne=$shown.lift -gt 0;carrying=$false
                    bodyYaw=$yaw;viewYaw=$yaw;cameraYaw=$yaw+.08*[math]::Sin($frame);firstPerson=$true
                    upperHidden=$true;upperVisible=$false;gloveEnabled=$true;handError=.001;poseError=.001
                    input=@{x=0;z=[int]$forward;sprint=$shift;jump=$jump}}}
        }
        $previous=$pose
        if ($now -lt $until) { continue }
        switch ($state) {
            'poll' {
                $until=$now+150
                if ($now -ge $request) { $shift=$command -eq 1; $until=$now+100; $state='ready' }
            }
            'ready' { $held=$true; $until=$now+$holds[$command]; $state='down' }
            'down' {
                $held=$false
                if ($shift) { $until=$now+80; $state='modifier' } else { $state='finished' }
            }
            'modifier' { $shift=$false; $state='finished' }
        }
        if ($state -eq 'finished') {
            $command++
            $request+=120*[math]::Ceiling(($now-$request)/120.0)
            $until=$now+400
            $state='poll'
            if ($command -eq 3) { $stop=$request+480; $until=$stop }
        }
    }
    # 100 ms pose send and presentation intervals. Observe on the peer's
    # own frame and wall clock, without assuming a matching sample index.
    $pos=New-ControlBody $owner.me $false
    $from=$to=$pos
    $capture=31; $received=$index=0
    for ($ms=12.0;$ms -lt $stop;$ms+=1000.0/$PeerHz) {
        $now=[long]$ms
        $t=[math]::Min(1.0,(($now-$received)/100.0))
        $pos=New-ControlBody $owner.me $false
        foreach ($axis in 'x','y','z') { $pos[$axis]=$from[$axis]+$t*($to[$axis]-$from[$axis]) }
        if ($index -lt $packets.Count -and $now -ge $packets[$index].at) {
            $from=$pos; $to=$packets[$index]; $received=$now; $index++
        }
        if ($now -lt $capture) { continue }
        $capture=$now+44
        $remote+=@{run=$driver.run;pid=$driver.pid;me=$driver.me;tick=$driver.tick+[int]($now/20)
            atMs=$driver.atMs+$now;state='StateGame';mode='Driving';both=$true;crew=$true;paused=$false
            people=@($parked,$pos);motion=$null}
    }
    # Exercise the same type conversion as the compact field NDJSON reader.
    return (@{local=$local;remote=$remote} | ConvertTo-Json -Compress -Depth 8 | ConvertFrom-Json -AsHashtable)
}

function Test-ControlCadence {
    Initialize-ControlFixture
    $sim.mode='Walking'
    $sim.time=1787100000000L
    $start=Get-FieldPair $fixture
    foreach ($case in @(@(15,20,1,$false),@(20,15,1,$false),@(30,60,1,$false),@(60,15,1,$false),
        @(120,20,1,$false),@(15,20,.6,$false),@(60,30,1.2,$false),
        @(15,20,1,$true),@(20,15,1,$true),@(60,20,1,$true))) {
        $data=New-PolledControlTracks $start $case[0] $case[1] $case[2] $case[3]
        $motion=Measure-CrewMotionTrial -Rows $data.local
        $peer=Measure-PeerMotion $start Guest $data.local $data.remote
        Assert-Controls ($motion.heldMs -ge 1250 -and $motion.heldMs -le 1500 -and
            $motion.flightMs -ge 480 -and $motion.flightMs -le 730 -and $motion.jumpHeightM -ge .8 -and
            $motion.sprintM -gt $motion.walkM -and $peer.riseM -gt .6 -and $peer.travelM -gt 1.5) "field cadence $case"
    }
}

function Save-RescueCheckpoint($Dir,$Stage,$Pair) {
    $sim.saved+=$Stage
    if ($Stage -eq 'controls-error') { $sim.error=$Pair }
}
function Invoke-FieldSurvey($Dir) {
    $sim.events+='survey'
    $result=@{Host=$sim.Host.Clone();Guest=$sim.Guest.Clone()}
    if ($sim.fault -eq 'survey') { $result.Guest.owner++ }
    return $result
}
function Wait-FieldFact($Dir,$Name,$Accept) {
    $s=Get-FieldPair $Dir
    $v=$s[$sim.walker]
    switch ($sim.fault) {
        'generation' { $v.view.generation++ }
        'camera' { if (!$sim.hood) { $v.view.live='Hood' } }
        'exit' { $v.offer.seat=1 }
        'prompt' { $v.offer.prompt='E   take hook' }
        'oldDoor' { $v.offer.generation++ }
        'glove' { if ($v.motion) { $v.motion.gloveEnabled=$false } }
        'capsule' { if ($sim.low) { $v.exitProbe.ground.height=1.82 } }
        'offset' { if ($sim.low) { $v.exitProbe.ground.center.y=.91 } }
        'shiftedFeet' { if ($sim.low) { $v.exitProbe.ground.position.y+=.17 } }
        'noPeer' { if ($sim.low) { (Get-FieldPerson $s[$sim.driver] $v.me).crouched=$false } }
        'halfRise' { if ($sim.low) { (Get-FieldPerson $s[$sim.driver] $v.me).stance=.55 } }
        'step' { if ($v.motion) { $v.motion.input.z=1 } }
        'hidden' { if (!$sim.eye) { $v.motion.Remove('upperVisible') } }
        'moved' { if ($v.motion) { $s.Host.cars[0].x+=2 } }
        'stale' { if ($Name -eq 'both drivers restored') { $s.Host.tick=1 } }
        'identity' { if ($Name -eq 'both drivers restored') { $s.Guest.pid++ } }
        'restore' { if ($sim.events[-1] -eq 'return') { $v.tools.active=$true } }
    }
    if (!(& $Accept $s)) { throw "Rejected $Name." }
    if ($Name -eq 'ready for the movement sample') {
        $sim.start=$s
        if ($sim.fault -eq 'race') { [IO.File]::WriteAllText("$fixture/Host.track",'sentinel') }
    }
    return $s
}

function Start-Sleep([int]$Milliseconds) {
    if ($Milliseconds -notin 320,480 -or ![IO.File]::Exists("$fixture/Host.track") -or
        ![IO.File]::Exists("$fixture/Guest.track")) { throw 'Unexpected timer or capture state.' }
}
function Send-FieldAction($Dir,$Role,$Action) {
    if ($Dir -ne $fixture -or $Role -ne $sim.walker) { throw 'Wrong scripted input recipient.' }
    $sim.events+=$Action
    switch ($Action) {
        'view' {
            if ($sim.mode -eq 'Walking') { $sim.eye=!$sim.eye } else { $sim.hood=!$sim.hood }
        }
        'return' { $sim.mode='Driving'; $sim.hood=$true }
        'use' { $sim.mode='Walking'; $sim.eye=$true }
        'crouch' { $sim.low=!$sim.low }
        'stride' { if ($sim.fault -eq 'interrupted') { throw 'Synthetic interruption.' } }
        'jump' {
            $tracks=New-ControlTracks $sim.start
            foreach ($side in 'Host','Guest') {
                if (![IO.File]::Exists("$Dir/$side.track")) { throw 'Missing live capture marker.' }
                if ($sim.fault -eq 'lost' -and $side -eq 'Guest') { continue }
                $lines=@($tracks[$side] | ForEach-Object { $_ | ConvertTo-Json -Depth 6 -Compress })
                [IO.File]::WriteAllLines("$Dir/$side.motion.ndjson",[string[]]$lines)
            }
            $sim.time+=3600
            $sim.tick+=80
        }
    }
}
function Invoke-ViewCheck($Run,$Role,$Step) {
    $sim.events+="view-$Step"
    return @{step=$Step; role=$Role}
}
function Start-ViewCheck($Run,$Role,$Step) {
    $sim.events+="start-$Step"
    return @{role=$Role;step=$Step}
}
function Finish-ViewCheck($Request) {
    $sim.events+="finish-$($Request.step)"
    return $Request
}
function Invoke-ViewTrial($Run,$Driver,$Scene) {
    $sim.events+='sight'
    $checks=@(1..8 | ForEach-Object { $sim[$Driver].Clone() })
    if ($sim.fault -eq 'sight') { $checks[0].truck++ }
    return @{driver=$Driver;scene=$Scene;checks=$checks}
}
function Invoke-CabinPassenger($Dir,$Walker,$Driver) {
    $own=$Walker -eq $Driver
    $sim.mode=if ($own) { 'Driving' } else { 'Riding' }
    $sim.events+=$sim.mode
    $seat=[int](!$own)
    if (($own -and $sim.fault -eq 'board') -or (!$own -and $sim.fault -eq 'ride')) { $seat=1-$seat }
    return @{mode=$sim.mode;seat=$seat;truck=$sim[$Driver].truck}
}
function Invoke-CabinHook($Dir,$Walker,$Driver) {
    $sim.events+='hook'
    return @{mode='Walking';truck=$sim[$Driver].truck;pickupCancelled=$sim.fault -ne 'hook'}
}
function Invoke-PickerRoute($Dir,$Walker,$Driver,[switch]$Portable,[switch]$Standing) {
    $sim.events+='picker'
    return @{status='PASS';operator=$Walker;driver=$Driver;truck=$sim[$Driver].truck
        kind=if ($Portable) { 'Portable' } else { 'Tree' };loadedWinch=@{detached=$sim.fault -ne 'picker'}}
}

function Test-ControlReports {
    $walk='view-Driver','view','view','use','view-Eye','crouch','crouch','stride','sprint','jump','view','view-Follow',
        'start-Walking','step-forward','step-back','step-left','step-right','finish-Walking','view','return'
    $cabin='use','Driving','use','hook','Riding','view','view','sight','use','return'
    foreach ($driver in 'Guest','Host') {
        foreach ($trial in 'Full','Walk','Cabin','Picker') {
            Initialize-ControlFixture $driver
            $own=$trial -eq 'Picker'
            $portable=$driver -eq 'Guest'
            $r=Invoke-FieldControls $fixture $driver $trial -Own:$own -Portable:$portable
            $expected=@('survey')
            $name="$trial with $driver driving"
            Assert-Controls ($r.status -ceq 'PASS' -and $r.online -ceq 'UNRUN' -and $r.driver -eq $driver -and
                $r.walker -eq $sim.walker -and $r.truck -eq $sim[$driver].truck -and
                $r.home -eq $sim[$sim.walker].truck) $name
            if ($trial -in 'Full','Walk') {
                $expected+=$walk
                Assert-Controls ($r.walk.status -eq 'PASS' -and $r.walk.actor -eq $sim.walker -and
                    $r.walk.observer -eq $driver -and $r.walk.motion.samples -eq 71 -and $r.walk.motion.character.skinBakes -eq 4 -and
                    [math]::Abs($r.walk.motion.peer.travelM-3.1825) -lt .001 -and $r.walk.motion.peer.riseM -eq .87 -and
                    $r.walk.motion.jumpHeightM -eq .87 -and $r.walk.turns.step -eq 'Walking' -and
                    'controls-walk' -in $sim.saved) "$name motion"
            } else { Assert-Controls (!$r.Contains('walk')) "$name skips walking" }
            if ($trial -in 'Full','Cabin') {
                $expected+=$cabin
                Assert-Controls ($r.board.truck -eq $r.home -and $r.ride.truck -eq $r.truck -and
                    $r.hook.pickupCancelled -and $r.sight.scene -eq 'Parked' -and
                    'controls-seats' -in $sim.saved) "$name boarding"
            } else { Assert-Controls (!$r.Contains('ride')) "$name skips boarding" }
            if ($trial -in 'Full','Picker') {
                $expected+='use','picker','return'
                $owner=if ($own) { $sim.walker } else { $driver }
                Assert-Controls ($r.winch.driver -eq $owner -and $r.winch.operator -eq $sim.walker -and
                    ($r.winch.kind -eq 'Portable') -eq $portable -and 'controls-winch' -in $sim.saved) "$name picker"
            } else { Assert-Controls (!$r.Contains('winch')) "$name skips picker" }
            Assert-Controls (($expected -join ',') -ceq ($sim.events -join ',') -and
                ![IO.File]::Exists("$fixture/Host.track") -and ![IO.File]::Exists("$fixture/Guest.track")) "$name order"
        }
    }
}

function Test-ControlRefusals {
    foreach ($marker in 'mode.txt','live','watch','stop','other') {
        Initialize-ControlFixture
        if ($marker -eq 'stop') { [IO.File]::WriteAllText("$fixture/stop",'stop') }
        elseif ($marker -eq 'other') { [IO.File]::WriteAllText("$fixture/mode.txt",'Exercise') }
        else { [IO.File]::Delete("$fixture/$marker") }
        $failed=$false
        try { $null=Invoke-FieldControls $fixture Host }
        catch { $failed=$_.Exception.Message -match 'active supervised' }
        Assert-Controls ($failed -and !$sim.events.Count) "requires supervision for $marker"
    }
    foreach ($bad in 'survey','generation','camera','exit','prompt','oldDoor','glove','step','hidden','moved',
        'capsule','offset','shiftedFeet','noPeer','halfRise',
        'stale','identity','restore','interrupted','lost','existing','busy','race','board','hook','ride','sight','picker') {
        Initialize-ControlFixture Host $bad
        $trial=if ($bad -eq 'picker') { 'Picker' }
            elseif ($bad -in 'board','hook','ride','sight','stale','identity','restore') { 'Cabin' } else { 'Walk' }
        if ($bad -eq 'existing') { [IO.File]::WriteAllText("$fixture/Guest.motion.ndjson",'sentinel') }
        if ($bad -eq 'busy') { [IO.File]::WriteAllText("$fixture/Host.track",'sentinel') }
        $reason=''
        try { $null=Invoke-FieldControls $fixture Host $trial } catch { $reason=$_.Exception.Message }
        Assert-Controls ($reason -match '^Controls stopped at ' -and $sim.saved[-1] -eq 'controls-error' -and
            $sim.error.result.status -ceq 'UNRUN' -and $sim.error.stage -and
            ![IO.File]::Exists("$fixture/Guest.track") -and [IO.File]::Exists("$fixture/Host.track") -eq ($bad -in 'busy','race')) "reject $bad"
        if ($bad -in 'busy','race') { Assert-Controls ([IO.File]::ReadAllText("$fixture/Host.track") -eq 'sentinel') $bad }
        if ($bad -eq 'existing') { Assert-Controls ([IO.File]::ReadAllText("$fixture/Guest.motion.ndjson") -eq 'sentinel') $bad }
        if ($bad -in 'exit','prompt','oldDoor') { Assert-Controls ('use' -notin $sim.events) "$bad never pressed E" }
    }
}

# Build 27598189, Controls Full with Host driving, 27 Dec 2026. The movement
# checkpoint passed before a later seated camera check stopped the route.
# Keep only the input window, decimated to preserve edges, apex and landing.
# Columns are guest input, wall ms, Unity ms, forward mm, height mm, then
# host wall ms and observed forward/height mm. Wall times share the guest's origin.
# Positions are relative to each actor's first sample. The approach ends
# 243 mm below the start. Measure the jump from that floor on each side.
function Test-CabinMotionWindow {
    $window=@(
        @('rest',   545, 542,     0,     0, 539,   0,   0),
        @('walk',   596, 592, 107.5,   7.6, 589,   0,   0),
        @('walk',   794, 792, 537.5,  37.8, 773, 168,   7),
        @('walk',   828, 826, 609.2,  40.7, 823, 251,   4),
        @('walk',   925, 926, 824.2,  47.8, 923, 466,   3),
        @('rest',   977, 976, 897.4,  50.2, 973, 549,  17),
        @('rest',  1177,1177, 897.4,  50.2,1173, 897,  45),
        @('shift', 1377,1377, 897.4,  50.2,1373, 897,  50),
        @('shift', 1479,1477, 897.4,  50.2,1473, 897,  50),
        @('sprint',1527,1527,1167.4,  59.1,1523, 897,  50),
        @('sprint',1565,1560,1347.4,  65.0,1574, 897,  50),
        @('sprint',1760,1760,2428.0, -68.0,1758,1539,  30),
        @('sprint',1796,1794,2608.0,-103.5,1808,1823,   8),
        @('sprint',1954,1944,3418.1,-243.1,1959,2522,-124),
        @('shift', 2017,2015,3418.1,-243.1,2008,2822,-158),
        @('rest',  2068,2065,3418.1,-243.1,2058,3181,-217),
        @('rest',  2248,2248,3418.1,-243.1,2259,3418,-255),
        @('rest',  2455,2448,3418.1,-243.1,2459,3418,-243),
        @('rest',  2551,2548,3418.1,-243.1,2559,3418,-243),
        @('jump',  2598,2598,3418.1, -66.5,2608,3418,-243),
        @('jump',  2699,2699,3418.1, 343.9,2708,3418,-125),
        @('jump',  2802,2799,3418.1, 573.8,2810,3418, 143),
        @('jump',  2899,2899,3418.1, 623.5,2910,3418, 473),
        @('jump',  2999,2999,3418.1, 493.1,3010,3418, 594),
        @('jump',  3051,3049,3418.1, 360.4,3060,3418, 614),
        @('jump',  3149,3149,3418.1, -41.6,3143,3418, 512),
        @('jump',  3202,3199,3418.1,-243.1,3193,3418, 373),
        @('jump',  3304,3303,3418.1,-243.1,3294,3418,  39),
        @('jump',  3439,3437,3418.1,-243.1,3427,3418,-243),
        @('jump',  3636,3637,3418.1,-243.1,3610,3418,-243),
        @('jump',  3819,3820,3418.1,-243.1,3812,3418,-243),
        @('jump',  3920,3920,3418.1,-243.1,3912,3418,-243),
        @('rest',  3971,3971,3418.1,-243.1,3962,3418,-243),
        @('rest',  4155,4154,3418.1,-243.1,4146,3418,-243)
    )
    # Hardware identities, poses and the role reversal are synthetic.
    foreach ($driver in 'Host','Guest') {
        Initialize-ControlFixture $driver
        $sim.mode='Walking'
        $walker=$sim.walker
        $start=Get-FieldPair $fixture
        $local=@(); $remote=@()
        foreach ($sample in $window) {
            $key,$ms,$scaled,$z,$y,$peerMs,$peerZ,$peerY=$sample
            $a=New-ControlFrame $walker
            $b=New-ControlFrame $driver
            $a.atMs+=$ms; $b.atMs+=$peerMs
            $a.tick+=[int]($ms/20); $b.tick+=[int]($peerMs/20)
            $m=$a.motion
            $m.time=$scaled/1000; $m.frame=[int](60*$m.time)
            $m.bodyYaw=$m.viewYaw=$m.cameraYaw=$m.handError=$m.poseError=0
            $m.speed=if ($key -eq 'walk') { 2.15 } elseif ($key -eq 'sprint') { 5.4 } else { 0 }
            $m.input=@{x=0; z=[int]($m.speed -gt 0); sprint=$key -in 'shift','sprint'; jump=$key -eq 'jump'}
            $m.z+=$z/1000; $m.y+=$y/1000
            $m.airborne=$ms -ge 2598 -and $ms -lt 3202
            $m.grounded=!$m.airborne
            $hip=Get-FieldPerson $a $a.me
            $hip.z=$m.z; $hip.y=$m.y+.925
            $hip=Get-FieldPerson $b $a.me
            $hip.z+=$peerZ/1000; $hip.y+=$peerY/1000
            $local+=$a; $remote+=$b
        }
        $motion=Measure-CrewMotionTrial -Rows $local
        $peer=Measure-PeerMotion $start $walker $local $remote
        Assert-Controls ($motion.walkM -eq .717 -and $motion.sprintM -eq 2.251 -and
            $motion.flightMs -eq 601 -and $motion.heldMs -eq 1373 -and $motion.jumpHeightM -eq .867 -and
            $peer.travelM -eq 3.418 -and $peer.riseM -eq .857) "$driver cabin motion window"

        # Preserve the entire approach and the held key, removing one arc at a time.
        $who=$start[$walker].me
        $ground=(Get-FieldPerson $remote[-1] $who).y
        foreach ($row in $remote) {
            if ($row.atMs -ge $start[$driver].atMs+2598) { (Get-FieldPerson $row $who).y=$ground }
        }
        $reason=$null
        try { $null=Measure-PeerMotion $start $walker $local $remote } catch { $reason=$_.Exception.Message }
        Assert-Controls ($reason -like 'The other player did not replicate*') "$driver rejects a grounded peer"
        foreach ($row in $local) {
            if ($row.motion.airborne) {
                $row.motion.y=$local[-1].motion.y
                (Get-FieldPerson $row $who).y=$row.motion.y+.925
            }
        }
        $reason=$null
        try { $null=Measure-CrewMotionTrial -Rows $local } catch { $reason=$_.Exception.Message }
        Assert-Controls ($reason -like 'Missing complete jump*') "$driver rejects airborne flags without lift"
    }
}

function Test-PeerRefusals {
    Initialize-ControlFixture Host
    $sim.mode='Walking'
    $start=Get-FieldPair $fixture
    $json=New-ControlTracks $start | ConvertTo-Json -Compress -Depth 9
    # Lower capture cadence and a repeated Fusion tick must still show
    # movement, several rising and falling remote samples and a landing.
    $tracks=$json | ConvertFrom-Json -AsHashtable
    $half=@(for ($i=0;$i -le 70;$i+=2) { $tracks.Host[$i] })
    $half[5].tick=$half[4].tick
    $result=Measure-PeerMotion $start Guest $tracks.Guest $half
    Assert-Controls ($result.samples -eq 36 -and $result.riseM -ge .8) '100 ms peer cadence'
    $invalid=[ordered]@{
        missing={ $remote=$remote[0..12] }
        differentRun={ $remote[17].run='old' }
        wrongPlayer={ $remote[8].me++ }
        replacedEndpoint={ $local[-1].pid++ }
        changedActor={ $local[44].motion.owner++ }
        differentTruck={ $local[0].motion.truck++ }
        detachedBody={ $local[-1].people[0].y+=.5 }
        paused={ $remote[44].paused=$true }
        wrongType={ $remote[44].paused='false' }
        invalidTick={ $remote[52].tick='253' }
        crew={ $remote[35].crew=$false }
        lostMode={ $remote[19].mode='Walking' }
        wrongScene={ $remote[33].state='StateMainMenu' }
        duplicate={ $remote[15].people+=@($remote[15].people[1]) }
        seated={ $remote[15].people[1].seated=$true }
        holding={ $remote[24].people[1].carrying=$true }
        absentMesh={ $remote[24].people[1].Remove('mesh') }
        invalidCoordinate={ $remote[25].people[1].x=[double]::NaN }
        rollback={ $remote[14].tick-=8 }
        duplicateTime={ $remote[14].atMs=$remote[13].atMs }
        gap={ foreach ($i in 14..70) { $remote[$i].atMs+=270 } }
        shiftedCapture={ foreach ($r in $remote) { $r.atMs+=350 } }
        teleport={ foreach ($i in 0..30) { $remote[$i].people[1].z=100 } }
        noJump={ foreach ($r in $remote) { $r.people[1].y=8.925 } }
        spike={ foreach ($r in $remote) { $r.people[1].y=8.925 }; $remote[44].people[1].y+=.8 }
        late={ foreach ($i in 30..70) { $remote[$i].people[1].y+=.4 } }
        sideways={ $remote[46].people[1].x+=1 }
        lostLanding={ $remote[-1].people[1].x+=.5 }
    }
    foreach ($case in $invalid.Keys) {
        $tracks=$json | ConvertFrom-Json -AsHashtable
        $local=$tracks.Guest
        $remote=$tracks.Host
        . $invalid[$case]
        $failed=$false
        try { $null=Measure-PeerMotion $start Guest $local $remote }
        catch { $failed=$true }
        Assert-Controls $failed "reject peer motion $case"
    }
}

$count=0
$base=[IO.Path]::GetFullPath("$PSScriptRoot/../../artifacts")
$root=Join-Path $base ('controls-fixture-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
try {
    Test-ControlReports
    Test-ControlRefusals
    Test-PeerRefusals
    Test-ControlCadence
    Test-CabinMotionWindow
    "PASS $count synthetic supervised Controls checks."
} finally {
    $path=Get-Item -LiteralPath $root
    if ($path.Parent.FullName -eq $base -and $path.Name -match '^controls-fixture-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $path.FullName -Recurse -Force
    }
}
