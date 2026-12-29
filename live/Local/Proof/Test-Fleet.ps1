#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/FleetTrial.ps1"
$checks=0
function Assert-Fleet($Value,[string]$What) {
    if (!$Value) {throw "Unexpected fleet decision on $What"}
    $script:checks++
}
function New-Readings([string[]]$roles,[int]$tick) {
    $rows=@{}
    foreach ($role in $roles) {
        $me=4-[array]::IndexOf($roles,$role)
        $a=$role -ceq 'Host'
        $rows[$role]=@{run=('f'*32);pid=100+$me;host=$a;server=$a;expected=$roles.Count;
            gameMode=if ($a) {'Host'} else {'Client'};current=320+$me;me=$me;atMs=100000L+20*$tick;tick=$tick;
            state='StateGame';scene='Emerald';area='R1A1_Valley';mode='Driving';motor=$true;
            running=$true;spawned=$true;inField=$true;both=$true;crew=$true;paused=$false;
            cars=@(foreach ($k in 1..$roles.Count) {
                @{id=325-$k;owner=5-$k;x=$k*3+.02*$me;y=2;z=-9;local=(5-$k -eq $me);kinematic=!$a}
            })
            people=@(foreach ($k in 1..$roles.Count) { @{owner=5-$k;seated=$true} })}
    }
    return $rows
}
foreach ($n in 3,4) {
    $names=@('Host','Guest','Third','Fourth')[0..($n-1)]
    $before=New-Readings $names 150
    $after=New-Readings $names 160
    $report=Measure-FieldFleet $after $names $before
    Assert-Fleet ($report.count -eq $n -and $report.seatedViews -eq $n*$n) "$n real players"
    Assert-Fleet (!(Measure-FieldFleet $after $names $after)) "same game tick"
    foreach ($side in $names) {
        foreach ($bad in @(
            { $s.crew=$false }, { $s.motor=$false }, { $s.me=5 }, { $s.current++ }, { $s.tick=100 },
            { $s.server=!$s.server }, { $s.mode='Riding' }, { $s.scene='missing' }, { $s.pid=12 },
            { $s.run='b'*32 }, { $s.atMs+=3000 }, { $s.cars[0].x+=1 }, { $s.cars[1].z=[double]::NaN },
            { $s.cars[0].local=!$s.cars[0].local }, { $s.people[0].owner=3 }, { $s.people[2].seated=$false },
            { $s.cars[0].id++ }, { $s.cars[1].owner=4 }, { $s.expected++ }
        )) {
            $rows=New-Readings $names 160
            $s=$rows[$side]
            & $bad
            Assert-Fleet (!(Measure-FieldFleet $rows $names $before)) "$side $bad"
        }
    }
    $after.Host.cars[1].kinematic=$true
    Assert-Fleet (!(Measure-FieldFleet $after $names)) 'no authoritative dynamics'
}
. "$PSScriptRoot/FleetWeather.ps1"
& {
    $roles=@('Host','Guest','Third','Fourth')
    $plan=@{roles=$roles;initial=(New-Readings $roles 100);outside=@()}
    $rows=New-Readings $roles 115
    $now=102340L
    foreach ($r in $roles) {
        $v=$rows[$r]
        $v.view=$plan.initial[$r].view=@{truck=$v.current;seat=0;generation=8}
        $v.offer=@{truck=$v.current;generation=8;prompt='E get out';kind='Exit'}
        foreach ($c in $v.cars) {$c.speed=.01; $c.cable=@{id=0;generation=8;attached=$false}}
        Assert-Fleet (Test-WeatherExit $v) 'exit from known truck'
        foreach ($bad in @({$o.kind='Board'},{$o.generation++},{$o.truck++},{$o.prompt='E repair'})) {
            $o=$v.offer.Clone()
            & $bad
            $copy=$v.Clone(); $copy.offer=$o
            Assert-Fleet (!(Test-WeatherExit $copy)) "bad exit $bad"
        }
    }
    Assert-Fleet (Test-WeatherViews $plan $rows $now) 'four in their own trucks'
    foreach ($r in $roles) {
        $plan.outside+=$r
        $v=$rows[$r];$v.mode='Walking'
        foreach ($s in $roles) {
            $a=$rows[$s].people.Where({$_.owner -eq $v.me})[0]
            $a.seated=$false; $a.hiddenInSeat=$false; $a.mesh=$true
            $a.coating=@{}
            foreach ($part in 'Boots','Hands','Coat','Skin') {
                $a.coating[$part]=@{Mud=$a.owner;Sand=0;Snow=0;Wetness=0}
            }
        }
        Assert-Fleet (Test-WeatherViews $plan $rows $now) "after normal exit $r"
    }
    $good=Compare-WeatherViews $plan $rows
    Assert-Fleet ($good.channels -eq 256 -and !$good.different -and $good.nonzeroOwnerChannels -eq 16) 'all surfaces'
    $json=$rows|ConvertTo-Json -Depth 20
    foreach ($r in $roles) {
        foreach ($bad in @(
            {$v.paused=$true},{$v.crew=$false},{$v.expected--},{$v.tick=99},{$v.atMs=$now+1},
            {$v.atMs-=901},{$v.pid++},{$v.view.generation++},{$v.cars[0].speed=.2},{$v.cars[0].x+=.26},
            {$v.cars[1].cable.attached=$true},{$v.people[2].seated=$true},{$v.people[0].mesh=$false},
            {$v.people[0].coating=$null},{$v.people[2].owner=3},{$v.cars[0].owner=3},{$v.mode='Driving'}
        )) {
            $test=$json|ConvertFrom-Json -AsHashtable; $v=$test[$r]
            & $bad
            Assert-Fleet (!(Test-WeatherViews $plan $test $now)) "bad walking reader $r $bad"
        }
        $test=$json|ConvertFrom-Json -AsHashtable
        $test[$r].people[0].coating.Boots.Snow=1
        $delta=Compare-WeatherViews $plan $test
        Assert-Fleet ($delta.different -eq $(if ($r -ceq 'Host') {3} else {1})) 'misreported snow'
        foreach ($bogus in -1,256,3.5,'0',$null) {
            $test[$r].people[3].coating.Hands.Mud=$bogus
            $failed=$false
            try {$null=Compare-WeatherViews $plan $test} catch {$failed=$true}
            Assert-Fleet $failed 'invalid hand color'
        }
    }
}
"PASS $checks local fleet checks"
