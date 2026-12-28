#Requires -Version 7.2
# No launcher, file drop or game needed. Simulate the measured 5.4 m/s cabin
# sprint, ~100 ms observations, 850 ms T and 1350 ms R key durations.
$ErrorActionPreference='Stop'
$proof=Join-Path $PSScriptRoot '../../live/Local/Proof'
. "$proof/Rescue.ps1"
. "$proof/TowTrial.ps1"

function New-MotorReplay {
    $p=@{walker='Host';owner=3;truck=10;generation=8;cable=1;run='mock';pids=@{Host=11}
        anchor=0;local=@{x=0;y=.44;z=2.13};end=@{x=7;y=.6;z=2.13}}
    $rows=foreach ($at in 0..130) {
        $ms=$at*100
        $stage='Out'
        $distance=56+($ms-3000)*.0054
        if ($ms -ge 4700) { $stage='Rest'; $distance=65.3 }
        if ($ms -ge 7500) { $stage='Home'; $distance=62.6-($ms-8000)*.0054 }
        $id=0; $move='Still'
        $length=7.59
        if ($ms -ge 100 -and $ms -lt 1000) {
            $id=3; $move='Extending'; $length+=.00068*($ms-100)
        } elseif ($ms -ge 1000) { $length+=.612 }
        if ($ms -ge 3000 -and $ms -lt 3800) {
            $id=4; $move='Pulling'; $length-=.00035*($ms-3000)
        } elseif ($ms -ge 3800) { $length-=.28 }
        if ($ms -ge 10100 -and $ms -lt 11500) {
            $id=5; $move='Pulling'; $length-=.00035*($ms-10100)
        } elseif ($ms -ge 11500) { $length-=.49 }
        @{atMs=$ms;range=$distance;stage=$stage;operation=@{id=$id}
            stock=@{pull=$false;extend=$false;cable=@{motion=$move;length=$length}}}
    }
    $events=foreach ($edge in @('PayOut',100,950),@('ReelIn',3000,4350),@('PayOut',5300,6150),
        @('ReelIn',8000,9350),@('ReelIn',10100,11450)) {
        @{action='key';atMs=$edge[1];data=@{key=$edge[0];Held=$true}}
        @{action='key';atMs=$edge[2];data=@{key=$edge[0];Held=$false}}
    }
    foreach ($g in @(110,3),@(960,0),@(3010,4),@(3800,0),@(10110,5),@(11460,0)) {
        $events+=@{action='control';atMs=$g[0];data=@{
            Truck=@{NetworkId=10;Generation=8};Cable=1;Operator=if($g[1]){3}else{0};Grant=$g[1]
        }}
    }
    return @{plan=$p;owner=$rows;peer=$rows | ConvertTo-Json -Depth 8 -Compress | ConvertFrom-Json -AsHashtable
        events=$events}
}

$case=New-MotorReplay
$r=Measure-MotorRange @case
if ($r.status -cne 'PASS' -or $r.lastInsideM -ge 60 -or $r.firstOutsideM -le 60 -or
    $r.neutralBeforeReleaseMs -ne 550 -or $r.heldInsideMs -lt 600 -or $r.peer.freshM -lt .3) {
    throw 'Incomplete positive motor replay.'
}
# At the far stop the walker let go of W on the outbound R release
# frame. A separate next-frame R-up is valid. A local release message alone
# or the R-up 8182 ms later during shutdown must never pass the crossing.
$edge=New-MotorReplay
$edge.events[3].atMs=$edge.events[2].atMs+1365
if ((Measure-MotorRange @edge).neutralBeforeReleaseMs -ne 565) {
    throw 'Missing observed R-up after the far stop.'
}
$checks=0
# Guest's lastConfirmedInput still reported pull 202 ms after cutoff,
# although the drum was already still. The next sample cleared it 97 ms
# later. Host stayed clear. Repeat with only the input bit sticking.
$lag=New-MotorReplay
$cut=$lag.events[13].atMs
$lag.peer[40].atMs=$cut+202
$lag.peer[41].atMs=$cut+299
$lag.peer[43].atMs=$cut+451
$lag.peer[40].stock.pull=$true
$settled=Measure-MotorRange @lag
if ($settled.status -cne 'PASS' -or $settled.peer.neutralSamples -ne 58) {
    throw 'Guest input did not settle before the neutral window.'
}
foreach ($i in 41..43) { $lag.peer[$i].stock.pull=$true }
try { $null=Measure-MotorRange @lag; throw 'Accepted a stale Guest pull after 450 ms.' }
catch {
    if ($_.Exception.Message -cne 'Stroke or drum motion before a fresh press.') { throw }
    $checks++
}
foreach ($change in @(
    {$case.events=@($case.events | Where-Object { $_ -ne $case.events[3] })},
    {$case.events[3].atMs=$case.events[2].atMs+8182},
    {$case.events[3].data.Held=$true},
    {$case.events[4].data.key='ReelIn'},
    {$case.events[12].data.Cable=2},
    {$case.events[12].data.Truck.Generation=9},
    {$case.events[13].atMs=4349},
    {$case.events[13].atMs=3470},
    {$case.events[13].atMs=4080},
    {$case.events[14].data.Grant=4},
    {$case.events+=$case.events[12]},
    {$case.owner[36].stock.cable.motion='Still';$case.owner[37].stock.cable.motion='Still'},
    {$case.owner[38].range=63.2},
    {$case.owner[55].range=59},
    {$case.owner[55].stock.cable.length-=.18},
    {$case.owner[69].stock.extend=$true},
    {$case.peer[80].operation.id=8},
    {$case.owner[81].range=59.9},
    {$case.owner[89].stock.cable.motion='Pulling'},
    {$case.owner[93].range=60.1},
    {$case.events[8].atMs=9351},
    {$case.owner[101].range=61},
    {foreach ($i in 101..114) { $case.peer[$i].stock.cable.motion='Still' }},
    {foreach ($i in 30..37) { $case.owner[$i].stock.cable.length=8.202 }}
)) {
    $case=New-MotorReplay
    & $change
    try { $null=Measure-MotorRange @case } catch { $checks++; continue }
    throw "Motor replay accepted an invalid case $change"
}

# Exercise the non-blocking scheduling seam with a write-only mock collector.
# This runspace does not import the game's input functions.
$ps=[PowerShell]::Create()
$case=New-MotorReplay
$m=@{worker=$ps;plan=$case.plan;dir='mock';phase='Out'}
try {
    $null=$ps.AddScript({
        $global:commands=[Collections.Generic.List[string]]::new()
        function global:Send-FieldAction($Dir,$Role,$Action) {
            if ($Dir -ne 'mock' -or $Role -cne 'Host') { throw 'Wrong input device.' }
            $global:commands.Add($Action)
        }
    }.ToString()).Invoke()
    $ps.Commands.Clear()
    $car=@{owner=3;id=10;x=0;y=0;z=0;cable=@{generation=8;id=1;attached=$true}
        stock=@{cable=@{attached=$true;fixedPoint=$true;state='AttachedToStaticObject';length=8
            socketLocal=$case.plan.local;end=$case.plan.end}}}
    $v=@{mode='Walking';run='mock';pid=11;cars=@($car)}
    # 54 m horizontally and 15 m up puts the first sample above 55.7 m
    # in 3D. The stationary sample must be taken before the return.
    foreach ($step in @('Out',54,15),@('Out',58,0),@('Rest',65,0),@('Home',63,0),@('Home',50,0)) {
        $v.traversal=@{truck=10;owner=3;goal=65;stage=$step[0];x=$step[1];y=$step[2];z=0;speed=0}
        Update-MotorRange $m @{Host=$v}
        if ($m.active -and !$m.active.AsyncWaitHandle.WaitOne(3000)) { throw 'Input mock timeout.' }
        Update-MotorRange $m @{Host=$v}
    }
    $keys=$ps.AddScript('$global:commands -join ","').Invoke()
    if ($m.phase -cne 'Done' -or [string]$keys[0] -cne 'reel,pay,reel,reel') {throw "Wrong key sequence $keys."}
} finally { Stop-MotorRange $m }
if ($m.worker) {throw 'Motor observer did not release its worker.'}
try { $null=Start-MotorRange "$PSScriptRoot/missing-session" Host Guest }
catch { $guard=$true }
if (!$guard) {throw 'Unsupervised motor command accepted.'}
# Join each native sample to the matching local position without using a live file.
& {
    $mock=New-MotorReplay
    $p=$mock.plan
    foreach ($row in $mock.owner) {
        $row.x=$row.y=$row.z=0
        $row.tick=$row.atMs/20
    }
    $car=@{owner=3;id=10;cable=@{generation=8;id=1;attached=$true}
        stock=@{cable=@{attached=$true;fixedPoint=$true;state='AttachedToStaticObject';length=8
            socketLocal=$p.local;end=$p.end}}}
    $end=@{Host=@{mode='Walking';run='mock';cars=@($car);traversal=@{stage='Done'}};Guest=@{}}
    $motor=@{phase='Done';dir='mock';first=$end;plan=$p}
    function Read-LoadInterval($Dir,$Plan,$Role,$From,$To,[switch]$Detached) {
        if ($Detached) {return 1..10}
        if ($Role -eq 'Host') {return $mock.owner}
        return $mock.peer
    }
    function Read-PickerActions {return $mock.events}
    function Read-TowTrace {
        foreach ($row in $mock.owner) {
            @{tick=$row.tick;atMs=$row.atMs;mode='Walking';paused=$false;picker=@{carrying=$false}
                traversal=@{owner=3;truck=10;goal=65;stage=$row.stage;x=$row.range;y=0;z=0}}
        }
    }
    function Send-FieldAction($Dir,$Role,$Action) {
        if ($Dir -ne 'mock' -or $Role -cne 'Host' -or $Action -ne 'drop') {throw 'Wrong release client.'}
    }
    function Wait-FieldFact {return $end}
    function Save-RescueCheckpoint {}
    $report=Complete-MotorRange $motor $end
    if ($report.status -ne 'PASS' -or $report.release -ne 'PASS') {throw 'Missing joint release proof.'}
}
Write-Host "PASS motor range replay, $checks refusals, 3D crossing, fresh press, paired release, bounded private worker."
