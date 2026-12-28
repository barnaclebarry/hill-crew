#Requires -Version 7.2
# Synthetic phase and identity checks. No game evidence is produced.
. "$PSScriptRoot/GripHang.ps1"

function Test-GripHangFixtures {
    $edge=@{truck=101;generation=2;part='RoofEdge';point=@{x=1;y=1.97;z=-1};normal=@{x=1;y=0;z=0}}
    function New-HangRow($Side,$n) {
        $owner=$Side -ceq 'Host'
        $held=$n -ge 12 -and $n -lt 42
        $down=!$owner -and $n -ge 9 -and $n -lt 42
        $after=$n -ge 42
        $active=$owner -and $held
        $feet=@{x=1.34;z=-1;y=if ($held) {.2} elseif ($down) {.08} else {0}}
        $rider=@{player=3;attached=$held;feet=$false;grip=$held;hanging=$held;result=$null}
        if ($active) {
            $rider.result=@{force=784.8;kg=80;fraction=1;moment=-941.76;lateral=1.2;error=0
                contact=$edge.point;massCenter=@{x=1.2;y=.9;z=-1};applied=@{x=1.2;y=.9;z=-1}}
        }
        $wheels=@(if ($owner) {
            foreach ($x in -1,1) {foreach ($z in -1,1) {
                @{x=$x;z=$z;grounded=$true;compression=.35;travel=.1;vertical=3200;bank=0
                  wheelLoad=3200+392.4*[int]($active -and $x -eq 1)}
            }}
        })
        return @{me=2+[int](!$owner);pid=10+[int]$owner;run='a'*32;atMs=1000+50*$n;tick=$n+11
            current=101;view=@{generation=2};state='StateGame';mode=if ($owner) {'Driving'} else {'Walking'}
            both=$true;crew=$true;paused=$false;motion=@{grounded=!$owner -and !$down}
            grip=@{frame=200+$n;local=!$owner;rider=3;grip=if ($held) {$edge};resolved=$true;point=$edge.point
                normal=@{x=1;y=0;z=0};palmError=0;down=$down;hanging=$held;feet=$feet;travel=@{heldAtRelease=$false};offer=$edge
                attempts=[int]($held -or $after);releases=[int]($after -and !$owner);releaseAt=3100
                overhead=@{ready=!$owner};releasedBy=3;released=$edge;last=$edge}
            riderLoad=@{owner=$owner;kg=1200;g=9.81;driver=2;truck=101;generation=2;kinematic=!$owner
                frame=200+$n;step=$n*.05;speed=0;forward=0;wheels=$wheels;errors=0
                added=if ($owner) {[math]::Clamp([int]($n-11),0,30)} else {0}
                removed=[int]($owner -and $after);riders=@($rider)
                center=@{x=0;y=0;z=0};front=@{x=0;y=0;z=1}}}
    }
    $before=@{Host=New-HangRow Host 0;Guest=New-HangRow Guest 0}
    $after=@{Host=New-HangRow Host 54;Guest=New-HangRow Guest 54}
    $rows=@{}
    foreach ($role in 'Host','Guest') {$rows[$role]=@(1..52 | ForEach-Object {New-HangRow $role $_})}
    $m=Measure-GripHang $rows $before $after
    if ($m.status -cne 'PASS' -or $m.part -cne 'RoofEdge' -or $m.paired -ne 30 -or $m.heldMs -ne 1450 -or
        [math]::Abs($m.downN-784.8) -gt .01 -or [math]::Abs($m.momentNm+941.76) -gt .01 -or
        [math]::Abs($m.tyreDeltaN-784.8) -gt .1 -or !$m.release) {throw 'Wrong roof receipt.'}
    $aim=Get-GripAim $before.Guest.grip.feet $edge.point -High
    if ([math]::Abs($aim[0]+.66) -gt .001 -or $aim[1] -ne 3.05) {throw 'Wrong high reach bearing.'}
    $checks=2
    $copy=@{series=$rows;after=$after} | ConvertTo-Json -Compress -Depth 16
    # The truck rolls, but its local edge normal doesn't change. At 10.16°
    # the predicted standoff is 588 mm and hand height is 1,712 mm.
    $uphill=($copy | ConvertFrom-Json -AsHashtable).series
    foreach ($series in $uphill.Values) {
        foreach ($sample in $series.Where({$_.grip.hanging})) {
            $sample.grip.normal=@{x=.984306;y=.17647;z=0}
            $sample.grip.feet=@{x=1.605641;y=.259924;z=-1}
        }
    }
    if ((Measure-GripHang $uphill $before $after).paired -ne 30) {throw 'Missed rolled roof.'}
    $checks++
    foreach ($pose in @(
        @{normal=@{x=0;y=-.17647;z=-.984306};feet=@{x=1;y=.2;z=-1.34}},
        @{normal=@{x=0;y=.28637;z=.95812};feet=@{x=1;y=.293;z=-.26}},
        @{normal=@{x=-.97414;y=.22596;z=0};feet=@{x=.32;y=.26;z=-1}},
        @{normal=@{x=-.596992;y=.10;z=.79599};feet=@{x=.707353;y=.222671;z=-.609805}}
    )) {
        $pose.point=$edge.point
        Assert-RoofHangGeometry $pose
        $checks++
    }
    foreach ($case in @(
        {foreach ($series in $t.Values) {$series[20].grip.feet.x=1.587713}},
        {$t.Guest[20].grip.feet.y+=.056},{$t.Host[20].grip.feet.z+=.056},
        {$t.Guest[20].grip.normal.x=-1},{$t.Host[20].grip.normal=$null},
        {$t.Guest[20].grip.normal.y='0'},{$t.Host[20].grip.normal.y=[double]::NaN},
        {$t.Guest[20].grip.normal.x=.8},{$t.Guest[20].grip.normal=@{x=.984306;y=.17647;z=0}},
        {$t.Host[20].grip.normal=@{x=0;y=.4;z=.916515};$t.Host[20].grip.feet=@{x=1;y=.293;z=-.26}},
        {$t.Guest[15].riderLoad.added=1},{$t.Host[20].riderLoad.errors=1},
        {$t.Host[15].grip.grip.part='Door'},{$t.Host[16].grip.grip.generation=3},
        {$t.Guest[18].grip.grip.truck='101'},{$t.Host[23].riderLoad.riders[0].result.fraction=.1},
        {$t.Host[12].riderLoad.riders[0].result.force*=2},{$t.Host[21].riderLoad.riders[0].feet=$true},
        {$t.Host[17].grip.palmError=.22},{$t.Host[25].grip.feet.x+=.2},
        {$t.Host[21].riderLoad.riders[0].result.applied.x+=.15},{$t.Host[20].riderLoad.riders[0].result.moment=941.76},
        {$t.Guest[8..10] | ForEach-Object { $_.motion.grounded=$true }},
        {$t.Guest[15..36] | ForEach-Object { $_.grip.down=$false }},
        {$t.Host[11..40] | ForEach-Object { $_.riderLoad.wheels[2].wheelLoad=0 }},
        {$e.Guest.grip.travel.heldAtRelease=$true},{$e.Guest.grip.releases=2},
        {$e.Guest.grip.feet.y=.3},{$e.Host.riderLoad.removed=0},{$e.Host.riderLoad.riders[0].attached=$true}
    )) {
        $data=$copy | ConvertFrom-Json -AsHashtable
        $t=$data.series; $e=$data.after
        & $case
        try { $null=Measure-GripHang $t $before $e } catch { $checks++; continue }
        throw "Accepted invalid suspended load: $case"
    }
    "Roof hold and driver load PASS ($checks synthetic checks)"
}

Test-GripHangFixtures
& "$PSScriptRoot/Test-GripPresentation.ps1"
