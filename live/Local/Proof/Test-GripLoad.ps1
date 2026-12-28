#Requires -Version 7.2
# Independent from actual door access and native tire measurements.
function Test-GripLoadFixtures {
    $run='a'*32
    $door=@{truck=101;generation=2;part='Door';point=@{x=1;y=1;z=.25};normal=@{x=1;y=0;z=0}}
    function New-Seat($Side,$n) {
        $owner=$Side -ceq 'Host'
        $held=$n -ge 7 -and $n -lt 24
        $active=$owner -and $held
        $drive=$n -ge 14 -and $n -le 24
        $forward=if ($n -ge 21 -and $drive) {.25} else {0}
        $point=@{x=1;y=1;z=.25}
        $rider=@{player=3;attached=$held;feet=$false;grip=$held;hanging=$false;result=$null}
        if ($active) {
            $rider.result=@{force=78.48;kg=80;fraction=.10;moment=-78.48;lateral=1;error=0
                contact=$point;applied=$point;massCenter=@{x=1.48;y=.9;z=.25}}
        }
        $wheels=@(if ($owner) {
            foreach ($x in -1,1) {foreach ($z in -1,1) {
                @{x=$x;z=$z;grounded=$true;compression=.35;travel=.1;vertical=3200;bank=0
                  wheelLoad=3200+39.24*[int]($active -and $x -eq 1)}
            }}
        })
        $ms=1000+50*$n
        return @{me=2+[int](!$owner);pid=10+[int]$owner;run=$run;atMs=$ms;tick=$n+11;current=101;view=@{generation=2}
            state='StateGame';mode=if ($owner) {'Driving'} else {'Walking'}
            both=$true;crew=$true;paused=$false;motion=@{grounded=!$owner}
            grip=@{frame=200+$n;local=!$owner;rider=3;grip=if ($held) {$door};resolved=$held;point=$point
                palmError=0;down=$held -and !$owner;hanging=$false;travel=@{driveDown=$drive -and $owner}}
            riderLoad=@{owner=$owner;kg=1200;g=9.81;driver=2;truck=101;generation=2;kinematic=!$owner
                frame=200+$n;step=$n*.05;speed=$forward;forward=$forward;wheels=$wheels;errors=0
                added=if ($owner) {[math]::Clamp([int]($n-6),0,17)} else {0}
                removed=[int]($owner -and $n -ge 24);riders=@($rider)
                center=@{x=0;y=0;z=0};front=@{x=0;y=0;z=1}}}
    }
    $start=@{Host=New-Seat Host 0;Guest=New-Seat Guest 0}
    $end=@{Host=@{grip=@{travel=@{driveAt=1700};high=@{matched=0}}};Guest=@{grip=@{releaseAt=2200;releases=2;high=@{matched=0}}}}
    $rows=@{}
    foreach ($role in 'Host','Guest') {$rows[$role]=@(1..32|ForEach-Object {New-Seat $role $_})}
    $m=Measure-GripLoad $rows $start $end
    if ($m.status -cne 'PASS' -or $m.moving -ne 3 -or [math]::Abs($m.pressureN-78.48) -gt .01 -or
        [math]::Abs($m.bracedTiresN-$m.unloadedTiresN-78.48) -gt .1 -or $m.hanging -cne 'UNRUN') {
        throw 'Wrong grounded door receipt.'
    }
    $checks=1
    $copy=$rows|ConvertTo-Json -Compress -Depth 14
    foreach ($case in @(
        {$t.Host[15].riderLoad.errors=1},{$t.Guest[8].riderLoad.added=1},
        {$t.Host[8].riderLoad.riders[0].result.force=784.8},
        {$t.Host[8].riderLoad.riders[0].result.applied.x+=.15},
        {$t.Host[8].riderLoad.riders[0].result.moment=78.48},
        {$t.Host[8].riderLoad.riders[0].result.fraction=1},
        {$t.Host[9].riderLoad.riders[0].feet=$true},{$t.Host[9].riderLoad.riders[0].hanging=$true},
        {$t.Guest[9].riderLoad.owner=$true},{$t.Host[9].riderLoad.riders[0].player=2},
        {$t.Guest[12].grip.rider='3'},{$t.Host[12].riderLoad.generation=3},
        {$t.Host[12].riderLoad.wheels[0].grounded=$false},
        {$t.Host[8].riderLoad.step=$t.Host[7].riderLoad.step},
        {$t.Host[30].riderLoad.riders[0].result=$t.Host[8].riderLoad.riders[0].result},
        {$t.Guest[1].run='f'*32},{$t.Host[10].tick=1},{$t.Host[11].riderLoad.added=0},
        {$t.Host[11].atMs=$t.Host[10].atMs},{$t.Guest[11].paused=$true},
        {$t.Guest[31].grip.down=$true},{$t.Host[31].riderLoad.riders[0].attached=$true},
        {foreach ($r in $t.Host) {$r.riderLoad.forward=0}},
        {foreach ($r in $t.Host) {$r.riderLoad.removed=0}},
        {foreach ($r in $t.Guest) {$r.grip.down=$false}},
        {foreach ($r in $t.Guest) {$r.motion.grounded=$false}}
    )) {
        $t=$copy | ConvertFrom-Json -AsHashtable
        & $case
        try { $null=Measure-GripLoad $t $start $end } catch { $checks++;continue }
        throw "Grounded grip improperly accepted $case."
    }
    "PASS $checks grounded door force cases, synthetic only."
}
