#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/PairedShoveTrial.ps1"

function New-TeamPanel($Driver,$After) {
    $pair=@{}
    $truck=if ($Driver -ceq 'Host') {1209} else {1216}
    $tick=if ($After) {80} else {20}
    foreach ($role in 'Host','Guest') {
        $hostSide=$role -ceq 'Host'
        $me=if ($hostSide) {3} else {2}
        $x=if ($hostSide) {-.55} else {.55}
        $homeTruck=if ($hostSide) {1209} else {1216}
        $offer=@{truck=$truck;generation=7;point=@{x=$x;y=.95;z=2};direction=@{x=0;y=0;z=-1}}
        $pair[$role]=@{run='a'*32;pid=(12+$me);me=$me;tick=$tick;atMs=$tick*33;mode='Walking'
            motion=@{owner=$me;grounded=$true;firstPerson=$true;x=$x;y=0;z=2.64}
            cars=@(@{speed=0},@{speed=0})
            pairedShove=@{driver=$Driver;truck=$truck;generation=7;authority=$hostSide;dynamicBody=$hostSide;mass=1600;
                conflict=$false;plotted=$true;offer=$offer;both=4;braces=@()}
            vehicleAction=@{owner=$me;truck=$homeTruck;generation=7;canPush=$true;pushes=@()}}
    }
    if (!$After) {return $pair}
    $i=0
    foreach ($actor in 'Host','Guest') {
        $v=$pair[$actor]
        $n=$i+33
        $t=10+.02*$i
        $h=$v.pairedShove.offer
        foreach ($side in 'Host','Guest') {
            $pair[$side].pairedShove.braces+=@{player=$v.me;sequence=$n;point=$h.point;direction=$h.direction;
                truck=$truck;generation=7;presses=6;releases=1;firstTick=35+$i;lastTick=56;pressed=1000+$i*20;
                released=1700;samples=5;peak=.99;weight=0}
        }
        $pair.Host.vehicleAction.pushes+=@{Player=$v.me;Sequence=$n;Truck=@{NetworkId=$truck;Generation=7};
            Tick=36+$i;NextTick=38+$i;Step=$t;NextStep=$t+.04;ImpulseNs=144;WindowNs=144*($i+1);
            Support=@{Wheels=4;Loaded=4;MeanUp=1;Mass=1600;Compression=.4;Load=4200;Speed=.01}
            Direction=@{X=0;Y=0;Z=-1};Contact=@{X=$h.point.x;Y=.95;Z=2}
            Before=@{Linear=@{X=0;Y=0;Z=0};Position=@{X=0;Y=0;Z=0}}
            After=@{Linear=@{X=0;Y=0;Z=-.11};Position=@{X=0;Y=0;Z=-.02}}}
        $i++
    }
    $pair
}

$count=0
foreach ($driver in 'Host','Guest') {
    $b=New-TeamPanel $driver $false
    $a=New-TeamPanel $driver $true
    $ok=Measure-PairedShove $b $a $driver
    if ($ok.contributions.Count -ne 2 -or $ok.impulseNs -ne 288 -or $ok.overlapMs -ne 680) {throw 'Missing both contributors.'}
    $count++
    foreach($change in @(
        {$a.Guest.pid++},{$a.Guest.me++},{$a.Host.run='b'*32},{$a.Guest.vehicleAction.generation++},
        {$a.Guest.pairedShove.conflict=$true},{$a.Host.pairedShove.both=0},{$a.Guest.mode='Driving'},
        {$a.Guest.vehicleAction.pushes=@($r)},{$a.Guest.pairedShove.authority=$true},
        {$b.Host.vehicleAction.canPush=$false},{$b.Host.motion.grounded=$false},
        {$b.Host.pairedShove.offer.direction.z=1},{$b.Host.pairedShove.offer.point.x=.55},
        {$b.Host.pairedShove.offer.generation++},{$b.Guest.motion.z=4},{$b.Host.pairedShove.braces=@($q)},
        {$q.peak=0},{$q.samples=0},{$q.firstTick=$q.lastTick},{$q.releases=2},{$q.sequence++},{$q.weight=1},
        {$q.pressed=1690},{$q.player=2},{$q.truck++},{$r.Step++;$r.NextStep++},{$r.NextTick=$r.Tick},
        {$r.Tick=2},{$r.Tick=58},{$r.Support.Wheels=9},{$r.Support.Loaded=1},{$r.Support.Speed=.35},
        {$r.ImpulseNs=145},{$r.WindowNs=144},{$r.Player=3},{$r.Truck.NetworkId++},{$r.Direction.Z=1},
        {$r.Contact.X=-.55},{$r.After.Linear.Z=.1},{$r.Sequence++},{$r.NextStep=60},{$r.After.Position.Z=2}
    )) {
        $a=New-TeamPanel $driver $true
        $b=New-TeamPanel $driver $false
        $q=$a.Guest.pairedShove.braces[0]
        $r=$a.Host.vehicleAction.pushes[1]
        & $change
        $caught=$false
        try {$null=Measure-PairedShove $b $a $driver} catch {$caught=$true}
        if (!$caught) {throw "Accepted $change"}
        $count++
    }
}
"PASS $count paired shove observations and negatives"
