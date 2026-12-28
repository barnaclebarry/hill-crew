#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/PushTrial.ps1"
# Synthetic samples exercise acceptance only. They cannot calibrate a force.
function New-PanelPair([string]$Walker,[bool]$After) {
    $pair=@{}
    foreach ($role in 'Host','Guest') {
        $id=if ($role -ceq 'Host'){3}else{2}
        $walking=$role -ceq $Walker
        $pair[$role]=@{
            run='a'*32; me=$id; pid=$id+1000;mode=$(if($walking){'Walking'}else{'Driving'})
            atMs=10000+1500*[int]$After;tick=30+50*[int]$After
            motion=@{x=0;y=0;z=0}
            vehicleAction=@{owner=$id;truck=$id+50;generation=1;canPush=$walking;pushes=@()}
            shove=@{sequence=0;presses=0}
        }
    }
    if (!$After) {return $pair}
    $driver=if ($Walker -ceq 'Host'){'Guest'}else{'Host'}
    $actor=$pair[$Walker].me
    $truck=$pair[$driver].vehicleAction.truck
    foreach ($role in 'Host','Guest') {
        $pair[$role].shove=@{player=$actor;sequence=23;truck=$truck;generation=1;conflicting=$false;
            presses=4;releases=1;samples=3;peak=.72;weight=0
            surface=@{truck=$truck;generation=1;authority=$role -ceq 'Host';dynamicBody=$true;mass=1600;wheels=4;speed=.001}}
    }
    $v=@{X=0;Y=0;Z=0}
    $pair.Host.vehicleAction.pushes=@(@{
        Player=$actor;Sequence=23;Truck=@{NetworkId=$truck;Generation=1};Tick=54;Step=18.34
        Contact=@{X=.6;Y=.9;Z=0};Direction=@{X=1;Y=0;Z=0};ImpulseNs=141.12;WindowNs=141.12;NextStep=18.40;NextTick=56
        Support=@{Mass=1600;Speed=.001;MeanUp=.98;Compression=.44;Load=15200;Loaded=4;Wheels=4}
        Before=@{Linear=$v;Angular=$v;Position=$v}
        After=@{Linear=@{X=.01;Y=.001;Z=0};Angular=@{X=0;Y=0;Z=.12};Position=@{X=.0002;Y=0;Z=0}}
    })
    $pair
}
$count=0
foreach ($walker in 'Host','Guest') {
    $driver=if ($walker -ceq 'Host'){'Guest'}else{'Host'}
    $before=New-PanelPair $walker $false
    $after=New-PanelPair $walker $true
    $report=Measure-PanelTrial $before $after $walker $driver
    if ($report.impulses -ne 1 -or $report.observers -ne 2 -or $report.speedChangeMps -ne .01) { throw 'Panel response lost.' }
    $count++
    foreach($case in @(
        {$a[$driver].pid++}, {$a[$driver].run='b'*32}, {$b[$walker].vehicleAction.canPush=$false},
        {$a[$walker].tick=$b[$walker].tick}, {$a[$driver].vehicleAction.generation++},
        {$a[$walker].shove.presses=0}, {$a[$driver].shove.releases=0}, {$a[$walker].shove.conflicting=$true},
        {$a.Guest.shove.sequence++}, {$a.Host.shove.weight=.9}, {$a.Guest.shove.samples=0}, {$a.Host.shove.peak=0},
        {$a.Host.shove.player=123}, {$a.Guest.shove.generation++}, {$a.Guest.shove.truck++},
        {$a.Guest.vehicleAction.pushes=@($r)}, {$a.Host.vehicleAction.pushes=@()},
        {$a.Guest.shove.surface.authority=$true},{$a.Host.shove.surface.dynamicBody=$false},
        {$r.Support.Loaded=1},{$r.Support.MeanUp=1.1},{$r.Support.Load=0},{$r.Support.Compression=-.1},
        {$r.Support.Speed=.35},{$r.Support.Mass=600},{$r.NextStep=$r.Step},{$r.NextStep=19},{$r.WindowNs++},{$r.NextTick=54},{$r.NextTick=55},
        {$r.ImpulseNs=145;$r.WindowNs=145},{$r.Support.Loaded=2},{$r.Support.MeanUp=[double]::NaN},
        {$r.Sequence++}, {$r.Truck.NetworkId++}, {$r.Tick=0}, {$r.ImpulseNs=[double]::NaN},
        {$r.After=$null}, {$r.After.Linear.X=0}, {$r.After.Linear.X=-.2}, {$r.After.Position.X=1},
        {$r.Direction.X=-1}, {$r.Direction.Y=.25}, {$r.Contact.Y=3}, {$r.Contact.X=.15}, {$r.Contact.Z=$null}
    )) {
        $a=New-PanelPair $walker $true
        $b=New-PanelPair $walker $false
        $r=$a.Host.vehicleAction.pushes[0]
        & $case
        $failed=$false
        try { $null=Measure-PanelTrial $b $a $walker $driver } catch { $failed=$true }
        if (!$failed) {throw "Accepted incomplete paired shove $case."}
        $count++
    }
}
"PASS $count paired panel checks (synthetic)"
