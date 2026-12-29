#Requires -Version 7.2
# Synthetic tracks only. Never run Start.ps1, request a shot or move a vehicle.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/SprayTrial.ps1"
if (!('HillCrew.Local.SprayPulse' -as [type])) { Add-Type -Path "$PSScriptRoot/SprayPulse.cs" }
if (!('HillCrew.Local.SprayStage' -as [type])) { Add-Type -Path "$PSScriptRoot/SprayStage.cs" }
$checks=0
$good=@{Controls=$true;Exposure=$true;Spray=$true;Driver='Host';Terrain='Roof'}
Assert-SprayOptions $good $true
foreach ($change in 'Driver','Terrain','Exposure','Impact','RiderLoad','Release') {
    $config=$good.Clone()
    switch ($change) {
        Driver {$config.Driver='Guest'}
        Terrain {$config.Terrain='Swim'}
        Exposure {$config.Exposure=$false}
        Release {}
        default {$config[$change]=$true}
    }
    try {Assert-SprayOptions $config ($change -cne 'Release')}
    catch { $checks++; continue }
    throw "Invalid pilot settings passed $change."
}
# The parked transmission took 0.90 s to move. The original 1.55 s
# cutoff let go at 0.82 m, before the rear contact reached the observer.
# Finish the slow start without carrying throttle past that contact.
foreach ($exit in 'observer','speed','time','stale','distance') {
    $slow=[HillCrew.Local.SprayPulse]::new()
    if (!$slow.Allow(1000,$true,$true,0,0,0,1,0,0,0,0)) {throw 'No parked slow start.'}
    foreach ($t in 100,300,500,700,900) {
        if (!$slow.Allow((1000+$t),$false,$true,0,0,1,1,0,.015,.2,.2)) {throw 'Missing drive engagement.'}
    }
    foreach ($r in @(@(1086,.125,.72),@(1287,.334,1.25),@(1470,.621,1.73),@(1572,.815,1.97))) {
        if (!$slow.Allow((1000+$r[0]),$false,$true,0,0,1,1,0,$r[1],$r[2],$r[2])) {throw 'Early neutral on slow approach.'}
    }
    $args3=@(2660,$false,$true,0,0,1,1,0,1.26,2.18,2.18)
    switch ($exit) {
        speed {$args3[8]=.94;$args3[9]=$args3[10]=2.91}
        time {$args3[0]=2700;$args3[8]=1.05}
        stale {$args3[0]=2799}
        distance {$args3[8]=1.56}
    }
    if ($slow.Allow.Invoke($args3) -or $slow.Cut -ne ($exit -ceq 'stale') -or
        $slow.Released -eq $slow.Cut) {throw "Lost clean cutoff or abort at $exit."}
    $checks++
}
foreach ($change in 'ok','steer','reverse','stale','brake','double','sidestep','lost','speed') {
    $pulse=[HillCrew.Local.SprayPulse]::new()
    if (!$pulse.Allow(1200,$true,$true,0,0,0,1,0,0,0,0)) {throw 'Fresh stationary approach blocked.'}
    $args2=@(1300,$false,$true,0,0,1,1,0,.04,.7,.7)
    switch ($change) {
        steer {$args2[3]=.08}
        reverse {$args2[9]=-.4}
        stale {$args2[0]=1500}
        brake {$args2[4]=.3}
        double {$args2[1]=$true}
        sidestep {$args2[7]=.5}
        lost {$args2[2]=$false}
        speed {$args2[10]=4}
    }
    $result=$pulse.Allow.Invoke($args2)
    if ($change -ceq 'ok') {
        if (!$result -or $pulse.Allow(1500,$false,$true,0,0,1,1,0,.42,3,3) -or !$pulse.Released -or $pulse.Cut) {
            throw 'The short stroke did not finish at speed.'
        }
        foreach ($bad in @(@(3100,$true,$true,$true,$false,1,1),@(1700,$true,$true,$true,$true,1,1),
            @(1700,$true,$false,$true,$false,1,1),@(1700,$true,$true,$false,$false,1,1),
            @(1700,$true,$true,$true,$false,-.1,.1))) {
            if ($pulse.Park.Invoke($bad)) {throw 'Unsafe or late parking tap.'}
            $checks++
        }
        if (!$pulse.Park(1820,$false,$true,$true,$false,1,1) -or
            !$pulse.Park(1840,$true,$true,$true,$false,1,1) -or
            $pulse.Park(1860,$true,$true,$true,$false,1,1)) {throw 'Parking tap was not exclusive.'}
        $checks++
    } elseif ($result -or !$pulse.Cut -or $pulse.Allow(1510,$true,$true,0,0,0,1,0,0,0,0)) {
        throw "Unsafe pulse $change."
    }
    $checks++
}

if (![HillCrew.Local.SprayPulse]::Beside(.16,.15,.21,.18)) {throw 'Lost the clear side station.'}
foreach ($unsafe in @(@(.10,.2,.3,0),@(.2,.12,.3,0),@(.2,.3,.12,0),@(.2,.3,.4,.30),@(.2,[float]::NaN,.4,0))) {
    if ([HillCrew.Local.SprayPulse]::Beside.Invoke($unsafe)) {throw 'Unsafe shoulder position accepted.'}
    $checks++
}

# A .361 m capsule gap can still put the near glove inside the limit
# at 60 degrees. Turning the head and body may recover a candidate,
# but stale or insufficient measured clearance must still be rejected.
$gap=.13094847
if ([HillCrew.Local.SprayPulse]::Beside(.3607642,$gap,.4340315,0) -or
    (Get-SprayLook $gap) -ne 80 -or (Get-SprayLook .15074465) -ne 75 -or
    (Get-SprayLook .22) -ne 60 -or (Get-SprayLook .04) -ne 90 -or
    ![HillCrew.Local.SprayPulse]::Beside(.3607642,($gap+.517-.469),.4340315,0) -or
    [HillCrew.Local.SprayPulse]::Beside(.3607642,(.04+.517-.423),.4340315,0)) {
    throw 'Parked glove adjustment or mandatory physical clearance changed.'
}
$checks+=6
foreach ($invalid in $null,[double]::NaN,'0.18') {
    try { $null=Get-SprayLook $invalid } catch { $checks++;continue }
    throw 'Unmeasured glove pose selected.'
}

# During map load an apparently stationary peer can be in another scene.
# Include a brief false stop, a suspension bounce and a stale observation.
$stage=[HillCrew.Local.SprayStage]::new()
for ($n=1;$n -le 20;$n++) {
    if ($stage.PairReady($n*100,2053,1190,420,.99,0,.002)) {throw 'Staging scene accepted.'}
}
foreach ($n in 2100,2200,2300,2400,2500) {
    if ($stage.PairReady($n,5,.43,.02,.999,0,.01)) {throw 'Initial landing counted as settled.'}
}
if ($stage.PairReady(2600,5,.29,.02,.999,0,.13)) {throw 'Moving wheels accepted.'}
foreach ($n in 2700,2900,3100,3200,3400,3700,3900,4100) {
    $y=if ($n -le 3100) {.34} else {.285}
    if ($stage.PairReady($n,5,$y,.02,.999,0,.002)) {throw 'Rolling or stale body accepted.'}
}
if (!$stage.PairReady(4200,5,.285,.02,.999,0,.002) -or
    $stage.PairReady(4300,5,.285,.02,.999,.1,.002)) {throw 'Missing fresh pair or failed reset.'}
$checks+=4

# No steering except during the separate two-driver approach. Reject a
# lost permit, late pulse, reverse, an adjacent body and excess steering.
foreach ($case in 'ok','stale','driver','other','heading','right','speed','brake','reverse','duplicate','invalid') {
    $stage=[HillCrew.Local.SprayStage]::new()
    if (!$stage.Advance(1000,$true,$true,0,0,0,0,0,0,0,0,2.1) -or !$stage.Right) {throw 'No guarded approach.'}
    $a=[object[]]@(1180,$false,$true,1,0,1,.02,.01,.04,.4,.42,1.96)
    switch ($case) {
        stale {$a[0]=1226}
        driver {$a[2]=$false}
        other {$a[11]=.40}
        heading {$a[6]=.45}
        right {$a[7]=1.8}
        speed {$a[10]=3.7}
        brake {$a[4]=.3}
        reverse {$a[9]=-.3}
        duplicate {$a[1]=$true}
        invalid {$a[6]=[float]::NaN}
    }
    $ok=$stage.Advance.Invoke($a)
    if ($case -ceq 'ok') {
        if (!$ok -or !$stage.Advance(1360,$false,$true,.9,0,1,.2,.22,.88,1.9,2,1.88) -or $stage.Right -or
            !$stage.Advance(1540,$false,$true,.5,0,1,.19,.26,1.12,2.1,2.14,1.76) -or $stage.Right -or
            $stage.Advance(1720,$false,$true,.05,0,1,.25,.38,1.65,2.75,2.85,1.68) -or
            !$stage.Released -or $stage.Cut -or $stage.Advance(2000,$true,$true,0,0,0,0,0,0,0,0,2)) {
            throw 'Non-monotone approach or duplicate steering attempt.'
        }
    } elseif ($ok -or !$stage.Cut -or $stage.Right -or $stage.Advance(2000,$true,$true,0,0,0,0,0,0,0,0,2)) {
        throw "Unsafe approach $case."
    }
    $checks++
}
$grid='-----'+'--GGG'*4+'-----'*2
foreach ($v in @(
    @{s=$grid;patch=7},@{s='G'*35;patch=0},@{s='----'+'G'*12+'-'*19;patch=-1},
    @{s='-'*15+'--GMD'*4;patch=17},@{s='-GG-G'*7;patch=-1},@{s='SNM--'*4+'-'*15;patch=0},
    @{s='G'*34+'?';patch=-1},@{s='G'*34;patch=-1},@{s='DG---'*3+'----G'*4;patch=-1})) {
    if ([HillCrew.Local.SprayStage]::Patch($v.s) -ne $v.patch) {throw "Wrong loose surface footprint in $($v.s)"}
    $checks++
}
$parked=@{safe=$true;rear='Grass';probes=180;loose=12;grid=$grid;patch=7;survey='clear';gap=2.2;minGap=2.19;turn=0;across=0;ahead=0;peak=0
    powered=$false;steered=$false;Started=$false;Released=$false;Cut=$false;neutral=$false
    gas=$false;throttle=0;steering=0;brake=0;loaded=4;minimum=4;coasting=0;coastMs=0;settledMs=0}
$aligned=@{safe=$true;rear='Gravel';probes=180;loose=12;grid=$grid;patch=7;survey='clear';gap=2.8;minGap=1.75;turn=.27;across=1.31;ahead=5.3;peak=2.9
    powered=$true;steered=$true;Started=$true;Released=$true;Cut=$false;neutral=$true
    gas=$false;throttle=0;steering=0;brake=0;loaded=4;minimum=3;coasting=3;coastMs=400;settledMs=500}
if (!(Test-SprayLane $parked $false) -or !(Test-SprayLane $aligned $true)) {throw 'Failed the empty approach.'}
foreach ($case in 'probes','loose','gap','turn','before','after','touch','steer','still','wire','cut','wet',
    'patch','wrap','disconnected','truncated','unknown','query','rearLight','residual','gas','duration','hidden','rest','fraction') {
    $a=$parked.Clone();$b=$aligned.Clone()
    switch ($case) {
        probes {$a.probes=179}
        loose {$a.loose=3}
        patch {$a.patch=6}
        wrap {$a.patch=8}
        disconnected {$a.grid='-GG-G'*7;$a.loose=21}
        truncated {$b.grid=$grid.Substring(0,34)}
        unknown {$b.grid='?'+$grid.Substring(1)}
        query {$a.survey='surface'}
        rearLight {$b.loaded=3}
        residual {$b.throttle=.01}
        gas {$b.gas=$true}
        duration {$b.coastMs=501}
        hidden {$b.minimum=4}
        rest {$b.settledMs=499}
        fraction {$b.coasting=.5}
        gap {$b.minGap=.42}
        turn {$b.turn=.5}
        before {$a.Started=$true}
        after {$b.Released=$false}
        touch {$b.rear='Grass'}
        steer {$b.steered=$false}
        still {$b.neutral=$false}
        wire {$b.turn=[double]::NaN}
        cut {$b.Cut=$true}
        wet {$b.rear='ShallowWater'}
    }
    if ((Test-SprayLane $a $false) -and (Test-SprayLane $b $true)) {throw "Invalid approach $case."}
    $checks++
}

# The rear crossing is allowed to go light only after both native
# actions have stopped. Never authorize driver input with a light wheel.
foreach ($case in 'four','coast','underPower','front','few','raw','gas','turn','brake','stopped','risk','long','glitch','twice','late') {
    $s=[HillCrew.Local.SprayStage]::new()
    if (!$s.Observe(1000,$true,4,$true,$false,$false,0,0,0,0) -or
        !$s.Advance(1000,$true,$true,0,0,0,0,0,0,0,0,3.25)) {throw 'No parked approach.'}
    [void]$s.Observe(1150,$true,4,$true,$true,$true,.7,0,1,.75)
    [void]$s.Observe(1180,$true,3+([int]($case -ne 'underPower')),($case -ne 'underPower'),$true,$true,.7,0,1,.75)
    if (!$s.Advance(1180,$false,$true,.7,0,1,.15,.2,.4,.7,.75,2.8) -or
        $s.Advance(1300,$false,$true,.7,0,1,.225,.3,1.62,2,2.1,2.3) -or !$s.Released -or
        !$s.Powered -or !$s.Steered) {throw 'Approach did not release.'}
    [void]$s.Observe(1350,$true,4,$true,$true,$false,0,0,0,2)
    [void]$s.Observe(1500,$true,4,$true,$false,$false,0,0,0,1.5)
    $envOK=$true;$n=3;$rear=$false;$gas=$false;$turn=0;$brake=0;$power=0;$speed=1
    switch ($case) {
        four {$n=4;$rear=$true}
        front {$rear=$true}
        few {$n=2}
        raw {$gas=$true}
        gas {$power=.02}
        turn {$turn=.10}
        brake {$brake=.02}
        stopped {$speed=.10}
        risk {$envOK=$false}
    }
    foreach ($at in 1600,1700,1800) {
        if ($case -eq 'twice' -and $at -eq 1700) {
            [void]$s.Observe($at,$true,4,$true,$false,$false,0,0,0,1)
        } elseif ($s.Observe($at,$envOK,$n,$rear,$false,$gas,$turn,$brake,$power,$speed) -and $case -ne 'four') {
            throw "Allowed driving on the light wheel in $case."
        }
    }
    if ($case -eq 'long') {[void]$s.Observe(1950,$true,3,$false,$false,$false,0,0,0,.25)}
    if ($case -eq 'glitch') {[void]$s.Observe(1940,$true,-1,$false,$false,$false,0,0,0,.25)}
    if ($case -notin 'long','late','glitch') {[void]$s.Observe(1900,$true,4,$true,$false,$false,0,0,0,.3)}
    foreach ($at in 2050,2150,2250,2350,2450,2550) {
        $valid=$s.Observe($at,$true,4,$true,$false,$false,0,0,0,.04)
    }
    if ($valid -ne ($case -in 'coast','four') -or $s.SettledMs -ne (500-100*[int]($case -eq 'late')) -or
        ($case -eq 'coast' -and ($s.MinLoaded -ne 3 -or $s.CoastFrames -ne 3 -or $s.CoastMs -ne 400))) {
        throw "Coast decision incorrect for $case."
    }
    $checks++
}

function SprayRow([bool]$Mine,[int]$N) {
    $active=$N -ge 5
    $age=[int]$active
    $root=@{x=1.45;y=0;z=0}
    $hip=@{x=1.45;y=.5;z=0}
    $people=@(($hip+@{owner=2;mesh=$true;visible=$true;drawnLayer=$true;supported=$true;seated=$false;outsideFrame=$false}),
        @{owner=3;seated=$true})
    $rolling=$N -ge 3 -and $N -le 8
    $powered=$N -ge 3 -and $N -le 7
    $distance=[math]::Clamp(($N-3)*.15,0, .75)
    $body=@{local=$Mine;frame=$N;driver=3;rider=2;truck=1209;generation=2;home=1216;ground=$Mine;attached=$false;crouched=$true
        root=$root;hip=$hip;roll=0;center=@{x=0;y=.3;z=$distance};speed=[int]$rolling;ahead=[int]$rolling}
    $pilot=@{wheel=3;steering=0;brake=0;heading=@{x=0;y=0;z=1};safe=$true;clear=$true;material='Sand';grounded=4;loadN=3200
        contact=@{x=.76;y=0;z=-1.25+$distance};station=@{x=1.45;y=.3;z=0};strip=100;rim=7*[int]$rolling
        throttle=[int]$powered;gas=$powered;Started=($N -ge 3);Released=($N -ge 8);Cut=$false
        reverse=$false;key=($N -eq 9);latch=($N -ge 10);ParkRequested=($N -ge 9);handbrake=[int]($N -ge 10)
        margin=.29;outer=.86;handGap=.20;bootGap=.42;closing=0}
    $ink=@{Mud=0;Snow=0;Wetness=0;Sand=0}
    $levels=@{Boots=$ink.Clone();Hands=$ink;Coat=$ink;Skin=$ink}
    $levels.Boots.Sand=52*$age
    $witness=@{sample=$N;accepted=$age;confirmed=$active;framed=$true;visible=15;bound=15;driftMm=.3
        steps=2;step=1;kind='Sand';sequence=$age;driver=3;truck=1209;generation=2;wheel=3;spray='Sand'
        ground=@{detectorBound=$true;left=@{material='Gravel'};right=$null}}
    $wear=@{local=$Mine;player=2;Seated=$false;Water=0;frame=$N;drawn=15;shadow=15;eye=$false
        sent=$age;emitted=$age;hits=$age;touches=0;witness=$witness;layers=$levels
        model=@{ink=5+$age;updates=1+$age;surface=$levels};sky=@{Snow=$false;Rain=$false;Sand=$false;Dust=$false}}
    $id=if ($Mine) {2} else {3}
    $row=@{run='b'*32;state='StateGame';me=$id;tick=$N;pid=(400+$id);atMs=4000+150*$N
        both=$true;crew=$true;paused=$false;roof=$body;people=$people}
    if ($N -eq 5) {
        $read=@{at=4710;truck=1209;generation=2;driver=3;wheel=3;kind='Sand';strength=.5;velocity=@{x=3.30;y=.24;z=4.98}
            origin=@{x=.76;y=.035;z=-.95};sequence=0;source=$null;target=$null}
        $echo=$read.Clone(); $echo.at=4730; $echo.sequence=1
        $read.source=@{type='Composed';contact=$pilot.contact;rim=7;seed=829;age=.02}
        if ($Mine) {
            $echo.target=@{area=0;sight='Clear';point=@{x=1.31;y=.075;z=-.12};covered=$false;before=$ink;after=$levels.Boots;rigGap=.01}
            $witness.plumes=@{lost=0;events=@($echo)}
        } else { $witness.plumes=@{lost=0;events=@($read,$echo)} }
    }
    if ($Mine) {
        $row.mode='Walking'
        $row.exposure=$wear
        $row.motion=$root+@{owner=2;truck=1216;frame=$N;time=.15*$N;speed=0;poseError=0;input=@{x=0;z=0;jump=$false;sprint=$false}}
    } else {
        $row.mode='Driving'
        $row.partnerExposure=$wear
        $body.spray=$pilot
    }
    return $row
}
$base=@{a=@(foreach ($n in 1..14) {SprayRow $true $n});b=@(foreach ($n in 1..14) {SprayRow $false $n})}|
    ConvertTo-Json -Depth 14 -Compress
foreach ($case in 'ok','airborne','unloaded','side','driver','otherWheel','roll','fog','blocked','lost','turn',
    'reverse','wet','step','touch','closer','moved','untracked','wrongType','oldSeed','speed','stale','behind','noAction','notReleased','noGas',
    'obstructed','skyPeer','rearKey','larger','coast','delayed','unloadedRear','bodyGap','palm','boot','approach','jammed','brakeOnly','uncrouch','keyMiss','earlyPark','nolatch') {
    $r=$base|ConvertFrom-Json -AsHashtable
    $driver=$r.b[4].roof.spray
    $plume=$r.b[4].partnerExposure.witness.plumes
    switch ($case) {
        obstructed {$r.a[4].exposure.witness.plumes.events[0].target.sight='Emitter'}
        skyPeer {$r.b[4].partnerExposure.sky.Dust=$true}
        rearKey {$r.b[5].roof.spray.reverse=$true}
        larger {
            foreach ($row in $r.a[4..13]+$r.b[4..13]) {
                $v=if($row.me -eq 2){$row.exposure}else{$row.partnerExposure}
                $v.layers.Boots.Sand=53; $v.model.surface.Boots.Sand=53
            }
        }
        coast { foreach ($b in $r.b[4..7]) { $b.roof.spray.Released=$true;$b.roof.spray.gas=$false;$b.roof.spray.throttle=0 } }
        delayed {
            foreach ($b in $r.b[4..7]) { $b.roof.spray.Released=$true;$b.roof.spray.gas=$false;$b.roof.spray.throttle=0 }
            $plume.events[0].at-=700
        }
        unloadedRear {$driver.grounded=3}
        bodyGap {$driver.margin=.1}
        palm {$driver.handGap=.12}
        boot {$driver.bootGap=.08}
        approach {$driver.closing=.4}
        jammed {$r.b[-1].roof.spray.key=$true}
        brakeOnly {$r.b[-1].roof.spray.handbrake=0}
        uncrouch {$r.a[2].roof.crouched=$false}
        keyMiss {$r.b[8].roof.spray.key=$false}
        earlyPark {$driver.ParkRequested=$true}
        nolatch {$r.b[11].roof.spray.latch=$false}
        noAction {foreach ($q in $r.b) {$q.roof.spray.gas=$false}}
        notReleased {$r.b[-1].roof.spray.gas=$true}
        noGas {$driver.gas=$false}
        airborne {$r.a[3].roof.ground=$false}
        unloaded {$driver.loadN=0}
        side {$r.b[4].roof.center.x=.7}
        driver {$r.b[4].me=2}
        otherWheel {$driver.wheel=1}
        roll {$r.b[4].roof.ahead=-.2}
        fog {foreach ($q in $r.b) { $q.roof.spray.clear=$false }}
        blocked {foreach ($q in $r.b[4..13]) { $q.roof.spray.clear=$false }}
        lost {$plume.lost=1}
        turn {$driver.steering=.25}
        reverse {$driver.throttle=-.5}
        wet {$r.a[4].exposure.sky.Rain=$true}
        step {$r.a[4].exposure.witness.steps++}
        touch {$r.a[-1].exposure.touches++}
        closer {$driver.contact.y+=.35}
        moved {$r.a[2].motion.input.z=1}
        untracked {$driver.strip=99}
        wrongType {$driver.material='Mud'}
        oldSeed {$plume.events[0].source.age=.3}
        speed {$r.b[-1].roof.speed=.14}
        stale {$r.b[4].atMs=$r.b[3].atMs}
        behind {$r.b[0].roof.center.z=-1}
    }
    try {
        $exposure=Measure-CrewExposure $r.a $r.b Roof
        $pass=Measure-SprayPilot $r.a $r.b $exposure
    } catch {
        if ($case -cin 'ok','coast') {throw}
        $checks++; continue
    }
    if ($case -cnotin 'ok','coast' -or $pass.status -cne 'PASS' -or $pass.contact.delta -ne 52 -or
        $pass.contact.phase -cne $(if($case -ceq 'coast'){'Coast'}else{'Powered'}) -or
        $pass.parkMs -ne 600 -or $pass.contact.part -cne 'Boots') {
        throw "Wrong active spray coverage $case."
    }
    $checks++
}
# Reproduce a 4.6 cm bounce immediately after the brake latched.
# Every physical guard is still required through the quiet interval.
$braking=@{a=@(foreach ($n in 1..18) {SprayRow $true $n});b=@(foreach ($n in 1..18) {SprayRow $false $n})}|
    ConvertTo-Json -Depth 14 -Compress
foreach ($case in 'short','repeat','long','after','fast','reverse','pedal','released','gap','unloaded','early','far') {
    $r=$braking|ConvertFrom-Json -AsHashtable
    foreach ($row in $r.a[10..17]+$r.b[10..17]) { $row.roof.center.z=.704 }
    $bounce=$r.b[10].roof
    $bounce.speed=.36;$bounce.ahead=-.354
    switch ($case) {
        repeat {$r.b[12].roof.ahead=-.21}
        long {$r.b[11].roof.ahead=-.18;$r.b[12].roof.ahead=-.21}
        after {$bounce.ahead=0;$r.b[13].roof.ahead=-.21}
        fast {$bounce.ahead=-.41;$bounce.speed=.41}
        reverse {$bounce.spray.reverse=$true}
        pedal {$bounce.spray.brake=.03}
        released {$bounce.spray.handbrake=.1}
        gap {$bounce.spray.handGap=.10}
        unloaded {$bounce.spray.grounded=3}
        early {$r.b[8].roof.ahead=-.21}
        far {$r.b[11].roof.center.z=.66}
    }
    try {
        $exposure=Measure-CrewExposure $r.a $r.b Roof
        $pass=Measure-SprayPilot $r.a $r.b $exposure
    } catch {
        if ($case -ceq 'short') {throw}
        $checks++;continue
    }
    if ($case -cne 'short' -or $pass.parkMs -ne 900 -or [math]::Abs($pass.reboundM-.046) -gt .0001) {
        throw "Wrong stock brake decision $case."
    }
    $checks++
}
"PASS $checks supervised spray pilot and replay checks (synthetic)"
