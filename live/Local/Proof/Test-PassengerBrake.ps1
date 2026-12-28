#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Controls.ps1"
# Synthetic observations only. Every case below calls the same score as the
# opt-in private route. The offline suite never calls a field input helper.
function New-BrakeFixture($Walker,$Driver) {
    $records=@{}
    $id='0123456789abcdef0123456789abcdef'
    foreach ($side in $Walker,$Driver) {
        $local=$side -ceq $Driver
        $process=if ($local) { 302 } else { 301 }
        $me=if ($local) { 2 } else { 1 }
        $events=@(foreach ($seq in 1..9) {
            foreach ($action in 'request','accepted') {
                if ($local -and $action -ceq 'request') { continue }
                $offset=if ($action -ceq 'request') { 0 } else { 20 }
                @{atMs=10000200+100*$seq+$offset;run=$id;role=$side;pid=$process;action=$action
                  data=@{player=1;truck=777;generation=1;seat=1;serial=$seq+$offset;held=$seq -lt 9}}
            }
        })
        $frames=@(foreach ($n in 0..18) {
            $shown=$n -ge 4 -and $n -le 11
            $parking=$n -ge 4 -and $n -le 12
            $authority=$side -ceq 'Host'
            @{atMs=10000000+100*$n;host=$side -ceq 'Host';me=$me;pid=$process;run=$id;current=777;
              mode=$(if ($local){'Driving'}else{'Riding'});crew=$true;paused=$false;state='StateGame';motor=$true
              brake=@{local=$local;me=$me;driver=2;truck=777;generation=1;inputTick=100+$n;seat=$(if ($local){0}else{1});
                stateAuthority=$authority;frameBrake=$parking;frameTick=100+$n;
                confirmedTick=$(if ($authority){0}else{100+$n});confirmedBrake=!$authority -and $parking;
                parking=$parking;speed=.005;throttle=0;pedal=0;steering=0;stock=$false;
                brake='Disengaged';stockAgeMs=15;stockTick=99+$n;accepted=@(if($shown){1});shown=$shown;
                g=(!$local -and $n -ge 3 -and $n -lt 11);binding=$true;prompt=!$local}}
        })
        $records[$side]=@{events=$events;frames=$frames}
    }
    $records | ConvertTo-Json -Depth 9 -Compress | ConvertFrom-Json -AsHashtable
}

function New-RollFixture($Walker,$Driver) {
    $records=New-BrakeFixture $Walker $Driver
    foreach ($role in $Driver,$Walker) {
        $local=$role -ceq $Driver
        $old=$records[$role].frames
        $z=0.0
        $records[$role].frames=@(foreach ($n in -12..18) {
            $s=$old[[Math]::Max(0,$n)]|ConvertTo-Json -Depth 7 -Compress|ConvertFrom-Json -AsHashtable
            $s.atMs=10000000+100*$n
            $v=$s.brake
            $v.inputTick=100+$n
            $v.frameTick=$v.inputTick
            if (!$v.stateAuthority) { $v.confirmedTick=$v.inputTick }
            $v.physicalHandbrake=[int]$v.parking
            $v.physicalPedal=0
            $v.parkKey=$false
            $v.gas=$local -and $n -gt -12 -and $n -lt 0
            $v.throttle=[int]($n -gt -12 -and $n -le 0)
            $v.speed=if($n -le 0){($n+12)*.24}elseif($n -le 3){2.88-.1*$n}else{[math]::Max(0.0,2.58-.45*($n-3))}
            $z+=.1*$v.speed
            $s.cars=@(@{id=777;owner=2;local=$local;kinematic=$false;speed=$v.speed;x=0;y=0;z=$z},
                @{id=888;owner=1;local=!$local;kinematic=$false;speed=0;x=3;y=0;z=0})
            $s
        })
        if ($local) {
            $records[$role].events+=@(foreach ($step in 1,6,11,16,21,26) {
                $s=$records[$role].frames[$step]
                @{action='stock';pid=$s.pid;role=$role;run=$s.run;atMs=$s.atMs
                    data=@{owner=$s.me;truck=$s.current;tick=$s.brake.frameTick;parking=$false;
                        brake='Disengaged';throttle=$s.brake.throttle;pedal=0;steering=0}}
            })
            $records[$role].events=@($records[$role].events | Sort-Object atMs)
        }
    }
    $records|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
}

function New-ParkingPair($Walker,$Driver) {
    $source=New-BrakeFixture $Walker $Driver
    $p=@{}
    foreach ($role in $Walker,$Driver) {
        $s=$source[$role].frames[0]
        $s.cars=@(@{id=777;owner=2;speed=.01;cable=@{generation=1}},@{id=778;owner=1;speed=0})
        $native=if ($role -ceq $Driver) {'Hood'} else {'Orbit'}
        $s.view=@{truck=777;generation=1;mode=$s.mode;hood=$true;first=$false;seat=$s.brake.seat;selected=$native;live=$native}
        $s.brake.parkKey=$false
        $s.brake.gas=$false
        $s.brake.parking=$true
        $s.brake.frameBrake=$true
        $s.brake.confirmedBrake=!$s.brake.stateAuthority
        $s.brake.physicalHandbrake=1
        $p[$role]=$s
    }
    $p[$Driver].brake.stock=$true
    $p[$Driver].brake.brake='ExternallyEngaged'
    return $p
}

$count=0
foreach ($driver in 'Host','Guest') {
    $walker=if ($driver -ceq 'Host') {'Guest'} else {'Host'}
    $latched=New-ParkingPair $walker $driver
    # Guest driving, Host riding on the real server. Both physical brake
    # readings and current inputs held while the server had no confirmation.
    if ($driver -ceq 'Guest') {
        $server=$latched.Host.brake
        $server.inputTick=$server.frameTick=3833
        if ($server.confirmedTick -ne 0 -or $server.confirmedBrake -or !$server.frameBrake) {
            throw 'Need a genuinely empty confirmation on the observing server.'
        }
    }
    if (!(Test-BrakeClearPair $latched $walker $driver -ParkedByDriver) -or
        (Test-BrakeClearPair $latched $walker $driver)) {throw 'Parked latch confused with free coast.'}
    $count++
    foreach ($damage in @(
        { $d.stock=$null }, { $d.stockAgeMs=301 }, { $d.stockTick=0 },
        { $d.gas=$true }, { $d.parkKey=$true }, { $w.g=$true }, { $w.parking=$false },
        { $w.stateAuthority=!$w.stateAuthority }, { $w.Remove('stateAuthority') },
        { $d.frameBrake=$false }, { $d.frameTick=0 },
        { if ($w.stateAuthority) {$w.frameTick=0} else {$w.confirmedTick=0} },
        { if ($w.stateAuthority) {$w.frameBrake=$false} else {$w.confirmedBrake=$false} },
        { $d.accepted=@(1) }, { $d.brake='Disengaged' }, { $d.physicalHandbrake=0 },
        { $p[$walker].view.seat=0 }, { $p[$driver].cars[0].speed=.14 }
    )) {
        $p=New-ParkingPair $walker $driver
        $d=$p[$driver].brake
        $w=$p[$walker].brake
        & $damage
        if (Test-BrakeClearPair $p $walker $driver -ParkedByDriver) {throw "Bad release allowed $damage"}
        $count++
    }
}
foreach($driver in 'Guest','Host') {
    $walker=if ($driver -ceq 'Guest') { 'Host' } else { 'Guest' }
    $proof=Test-PassengerBrakeTrace (New-BrakeFixture $walker $driver) $walker $driver
    if ($proof.requestMs -ne 800 -or $proof.renewals -ne 7 -or $proof.peers[$driver].clearMs -ne 200 -or
        $proof.scope -cne 'parked') { throw 'Expected one measured G pulse.' }
    $count++
    foreach ($moving in $false,$true) {
        $pair=if ($moving) {New-RollFixture $walker $driver} else {New-BrakeFixture $walker $driver}
        $observed=Test-PassengerBrakeTrace $pair $walker $driver -Moving:$moving
        $k=$observed.peers[$walker].keyWindow
        if ($k.samples -ne 8 -or $k.heldMs -ne 700 -or $k.firstMs -ne 0 -or $k.lastLeadMs -ne 100 -or
            $k.clearMs -ne 0 -or $k.settledMs -ne 700 -or $observed.peers[$driver].Contains('keyWindow')) {
            throw 'Missing independent G timeline.'
        }
        $count++
        foreach ($role in $driver,$walker) {
            $p=$observed.peers[$role]
            $t=$p.displayWindow
            if ($t.samples -ne 8 -or $t.heldMs -ne 700 -or $t.firstMs -ne 80 -or $t.lastLeadMs -ne 20 -or
                $t.clearMs -ne 80 -or $t.settledMs -ne 600 -or $p.acceptedDownMs -ne 20 -or $p.acceptedUpMs -ne 20) {
                throw "Missing $role displayed brake timeline."
            }
            $count++
        }
        foreach ($mutation in @(
            # Each damaged signal is still one unbroken interval. The stock
            # parking bit and all ordinary renewals continue for the full hold.
            {$w[5..10] | ForEach-Object { $_.brake.g=$false }},
            {$w[3..6] | ForEach-Object { $_.brake.g=$false }},
            {$w[7..11] | ForEach-Object { $_.brake.shown=$false; $_.brake.accepted=@() }},
            {$d[7..11] | ForEach-Object { $_.brake.shown=$false; $_.brake.accepted=@() }},
            {$d[4..7] | ForEach-Object { $_.brake.shown=$false; $_.brake.accepted=@() }},
            {$w[1..3] | ForEach-Object { $_.brake.shown=$true; $_.brake.accepted=@(1) }},
            {$d[12..15] | ForEach-Object { $_.brake.shown=$true; $_.brake.accepted=@(1) }}
        )) {
            $records=$pair|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
            $w=$records[$walker].frames[-19..-1]
            $d=$records[$driver].frames[-19..-1]
            & $mutation
            $denied=$false
            try { $null=Test-PassengerBrakeTrace $records $walker $driver -Moving:$moving }
            catch { if ($_.Exception.Message -notmatch '^Interrupted (Host|Guest) (shown|g)\.') {throw}; $denied=$true }
            if (!$denied) { throw "Unmatched observed lever accepted $moving $driver $mutation" }
            $count++
        }
        # Each edge can also land between observations.
        $key=$pair[$walker].frames[-19..-1]
        $key[3].brake.g=$false
        $key[11].brake.g=$true
        $late=Test-PassengerBrakeTrace $pair $walker $driver -Moving:$moving
        if ($late.peers[$walker].keyWindow.firstMs -ne 100 -or
            $late.peers[$walker].keyWindow.clearMs -ne 100) { throw 'Lost sampled G edge.' }
        $count++
    }
    foreach($mutation in @(
        {$w.frames[6].brake.prompt=$false},
        {$w.frames[6].brake.seat=2},
        {$v=$w.frames[6].brake; $v.stateAuthority=!$v.stateAuthority},
        {$v=$w.frames[6].brake; if ($v.stateAuthority) {$v.frameBrake=$false} else {$v.confirmedBrake=$false}},
        {$v=$w.frames[6].brake; if ($v.stateAuthority) {$v.frameTick++} else {$v.confirmedTick++}},
        {$w.frames[5].brake.parking=$false},
        {$w.frames[5].brake.g='true'},
        {$w.frames[6].brake.g=$false},
        {$w.frames[12].brake.g=$true},
        {$w.frames[6].brake.shown=$false;$w.frames[6].brake.accepted=@()},
        {$d.frames[7].brake.shown=$false;$d.frames[7].brake.accepted=@()},
        {$w.frames|ForEach-Object {$_.brake.g=$false}},
        {$w.frames[4].brake.accepted=@(2)},
        {$w.frames[4].brake.generation=2},
        {$w.frames[4].paused=$true},
        {$w.events[0].data.serial=10},
        {$w.events[0].data.player=2},
        {$w.events[2].data.held=$false},
        {$w.events[-2].data.held=$true},
        {$d.frames[8].brake.g=$true},
        {$d.frames[8].brake.stock=$true},
        {$d.frames[8].brake.brake='Engaged'},
        {$d.frames[8].brake.stockAgeMs=601},
        {$d.frames[8].brake.pedal=.8},
        {$d.frames[8].brake.speed=.3},
        {$d.frames[8].brake.inputTick=10},
        {$d.frames[8].run='other'},
        {$d.frames[8].brake.Remove('parking')},
        {$d.frames[16].brake.parking=$true},
        {$d.frames|ForEach-Object {$_.brake.parking=$false}},
        {$d.events[-1].data.serial=59},
        {$d.events[-1].data.held=$true},
        {$d.events[2].atMs+=500},
        {$d.events[1].data.seat=3}
    )) {
        $records=New-BrakeFixture $walker $driver
        $w=$records[$walker]
        $d=$records[$driver]
        $null=& $mutation
        $denied=$false
        try { $null=Test-PassengerBrakeTrace $records $walker $driver } catch { $denied=$true }
        if (!$denied) {throw "Invalid brake accepted ($driver) $mutation"}
        $count++
    }
    $rolling=New-RollFixture $walker $driver
    $motion=Test-PassengerBrakeTrace $rolling $walker $driver -Moving
    if ($motion.scope -cne 'rolling' -or $motion.motion[$driver].physicalSamples -ne 8 -or
        $motion.motion[$driver].poweredFrames -ne 11 -or $motion.motion[$driver].stockSamples -ne 6 -or
        $motion.motion[$driver].rollingSamples -ne 5 -or $motion.motion[$driver].rollingDropMps -lt 2 -or
        $motion.motion[$driver].physicalEnd -cne 'Clear' -or
        $motion.motion[$walker].dropMps -lt 2 -or $motion.motion[$driver].distanceM -lt 2) {
        throw 'Expected one rolling G pulse and a physical stop.'
    }
    $count++
    # A real stock start held the stationary service brakes with W down.
    # Require corroboration from the owner and end the exception at motion.
    $launch=New-RollFixture $walker $driver
    foreach ($side in $driver,$walker) {
        foreach ($i in 1..4) {
            $f=$launch[$side].frames[$i]
            $f.brake.speed=$f.cars[0].speed=.002
            $f.cars[0].z=.001
            $f.brake.physicalPedal=1L
        }
    }
    $launch[$walker].frames[1].brake.throttle=0L
    $read=Test-PassengerBrakeTrace $launch $walker $driver -Moving
    if ($read.motion[$driver].launchFrames -ne 4 -or $read.motion[$walker].launchFrames -ne 4) {
        throw 'Missing stationary drivetrain observations.'
    }
    $count++
    # At tick 3361 both cars saw the stationary hold. The guest
    # confirmed it 144 ms after the driver's last full brake sample.
    $offset=$launch|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
    $late=$offset[$walker].frames[4]
    $offset[$driver].frames[4].atMs-=72
    $late.atMs+=72
    $read=Test-PassengerBrakeTrace $offset $walker $driver -Moving
    if ($read.motion[$walker].launchFrames -ne 4) {throw 'Lost matching stationary input tick.'}
    $count++
    foreach ($mutation in @(
        {$f.brake.inputTick++; $f.brake.confirmedTick++; $f.brake.frameTick++},
        {$f.brake.throttle=.5},{$f.brake.physicalPedal=.5},{$f.brake.speed=.2},
        {$f.atMs+=200},{$f.brake.parking=$true}
    )) {
        $r=$offset|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
        $f=$r[$walker].frames[4]
        & $mutation
        $deny=$false
        try { $null=Test-PassengerBrakeTrace $r $walker $driver -Moving } catch { $deny=$true }
        if (!$deny) {throw "Unmatched or stale launch accepted ($driver) $mutation"}
        $count++
    }
    foreach ($mutate in @(
        {$d.frames[1].brake.throttle=0L},
        {$d.frames[3].brake.physicalPedal=.6},
        {$w.frames[3].brake.physicalPedal=1.1},
        {$w.frames[3].brake.speed=.13},
        {$w.frames[4].cars[0].z=.10},
        {$d.frames[1..4]|ForEach-Object{$_.brake.physicalPedal=0L}},
        {$d.frames[13].brake.physicalPedal=1L},
        {$d.frames[24].brake.physicalPedal=1L}
    )) {
        $r=$launch|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
        $w=$r[$walker]
        $d=$r[$driver]
        & $mutate
        $deny=$false
        try { $null=Test-PassengerBrakeTrace $r $walker $driver -Moving } catch { $deny=$true }
        if (!$deny) { throw "Accepted unrelated service braking $mutate" }
        $count++
    }
    # After G the stock automatic brake may still hold the parked truck.
    $automatic=New-RollFixture $walker $driver
    foreach ($s in $automatic[$driver].frames[25..30]) {
        $s.brake.brake='AutoHandbrake'
        $s.brake.physicalHandbrake=1.0
    }
    $motion=Test-PassengerBrakeTrace $automatic $walker $driver -Moving
    if ($motion.motion[$driver].physicalEnd -cne 'ParkedAuto') {throw 'Lost the stock automatic brake.'}
    $count++
    foreach($mutation in @(
        { $d.frames | ForEach-Object { if ($_.brake.speed -gt .12) { $_.brake.physicalHandbrake=0L }
            elseif ($_.brake.parking) { $_.brake.brake='AutoHandbrake' } } },
        { $d.frames[16..19] | ForEach-Object { $_.brake.physicalHandbrake=0L } },
        { $d.frames[16].brake.parkKey=$true },
        { $d.frames[19].brake.Remove('parkKey') },
        { $d.frames|ForEach-Object {$_.brake.gas=$false}; $d.frames[0].brake.gas=$true },
        { $d.frames|ForEach-Object {$_.brake.gas=$false}; $d.frames[14].brake.gas=$true },
        { $stock[3].data.parking=$true },
        { $stock[3].data.pedal=.2 },
        { $stock[3].data.steering=.3 },
        { $stock[3].data.throttle=.4 },
        { $stock[1].data.owner++ },
        { $stock[1].data.truck++ },
        { $stock[1].pid++ },
        { $stock[1].role=$walker },
        { $stock[1].data.tick=$stock[0].data.tick },
        { $stock | ForEach-Object { $_.data.throttle=0L } },
        { $d.events=@($d.events | Where-Object atMs -ne $stock[2].atMs) },
        { $d.events=@($d.events | Where-Object action -ne 'stock') },
        {$d.frames[25..30]|ForEach-Object {$_.brake.physicalHandbrake=1.0}},
        {$d.frames[8].brake.physicalHandbrake=1.0},
        {$d.frames[28].brake.physicalHandbrake=1.0;$d.frames[28].brake.brake='AutoHandbrake'
            $d.frames[28].brake.speed=$d.frames[28].cars[0].speed=.2},
        {$d.frames[8].brake.physicalHandbrake=-.01},
        {$w.frames[17].brake.physicalHandbrake=1.01},
        {$w.frames|ForEach-Object {$_.cars[0].z=-$_.cars[0].z}},
        {$w.frames|ForEach-Object {$_.cars[0].y+=.26}},
        {$w.frames|ForEach-Object {$_.cars[1].x+=.26}},
        {$w.frames|ForEach-Object {$_.cars[1].id++}},
        {$w.frames[0].cars[0].x+=.3},
        {$d.frames|ForEach-Object {$_.brake.physicalHandbrake=0}},
        {$d.frames|ForEach-Object {$_.brake.gas=$false}},
        {$d.frames[6].brake.gas=$false},
        {$w.frames[9].brake.gas=$true},
        {$v=$w.frames[8].brake; if ($v.stateAuthority) {$v.frameTick=0} else {$v.confirmedTick=0}},
        {$d.frames[17].brake.frameBrake=$false},
        {$w.frames[19].brake.physicalHandbrake='1'},
        {$w.frames[10].brake.physicalPedal=.5},
        {$d.frames[19].brake.pedal=.7},
        {$d.frames[17].brake.throttle=.8},
        {$w.frames[21].brake.steering=.9},
        {$w.frames[12].cars[0].kinematic=$true},
        {$w.frames[11].cars[1].x+=2},
        {$w.frames[9].cars[0].owner=1},
        {$d.frames[20].cars[0].speed=4},
        {$w.frames[-1].cars[0].z+=1},
        {$d.frames[-1].brake.speed=$d.frames[-1].cars[0].speed=1},
        {$w.frames|ForEach-Object {$_.cars[0].z=0}},
        {$d.frames[13..14]|ForEach-Object {$_.brake.physicalHandbrake=1}},
        {$w.frames[16..23]|ForEach-Object {$_.brake.speed=$_.cars[0].speed=2.6}}
    )) {
        $records=$rolling|ConvertTo-Json -Depth 9 -Compress|ConvertFrom-Json -AsHashtable
        $w=$records[$walker]
        $d=$records[$driver]
        $stock=@($d.events | Where-Object action -CEQ 'stock')
        $null=& $mutation
        $denied=$false
        try { $null=Test-PassengerBrakeTrace $records $walker $driver -Moving } catch { $denied=$true }
        if (!$denied) {throw "Invalid rolling brake accepted ($driver) $mutation"}
        $count++
    }
}
"PASS $count offline passenger brake checks."
