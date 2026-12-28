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
"PASS $checks local fleet checks"
