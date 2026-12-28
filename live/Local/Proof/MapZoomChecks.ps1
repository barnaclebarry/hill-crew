#Requires -Version 7.2
# Synthetic observations only. No field files, processes, devices or desktop.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/Controls.ps1"
. "$PSScriptRoot/MapZoomTrial.ps1"
$passed=0
function Assert-MapZoom($Value,$Reason) {
    if (!$Value) {throw "Zoom replay failed at $Reason."}
    $script:passed++
}

function Test-MapZoomRoute($Driver) {
    $walker=if ($Driver -ceq 'Host') {'Guest'}else{'Host'}
    $people=@{Host=3;Guest=2}
    $trace=@{}
    $start=@{}
    $end=@{}
    foreach ($role in $Driver,$walker) {
        $riding=$role -ceq $walker
        $mode=if ($riding) {'Riding'}else{'Driving'}
        $active=if ($riding) {'Orbit'}else{'Hood'}
        $top=if ($riding) {'UIWithCameraZoomAndOrbit'}else{'Driving'}
        $trace[$role]=@(foreach ($i in 0..19) {
            $step=if ($riding) {[int][math]::Floor($i/4)}else{0}
            $clear=$step-[int]($step -gt 0 -and $i%4 -eq 0)
            $z=@{issued=$step;pressed=$step;reset=$clear;sign=(0,1,-1,-1,1)[$step];frames=5+5*$i
                 impulse=(0,120,-120,-120,120)[$step]
                 atPress=if($step){20*$step+3}else{0};atReset=if($clear){20*$clear+7}else{0}}
            $n=@{open=$riding;top=$top;orbit=$riding;driving=$true;modal=$false;stage='Closed';zoom=$z
                requests=[int]$riding;throttlePressed=$false;frameThrottle=0;wheel=@{opened=1;closed=1};inset=$null}
            if ($riding) {
                $size=1/(4,8,4,2,4)[$step]
                $grid=$Driver -ceq 'Host'
                $mask=if ($grid){$size}else{.997*$size}
                # The 2x window clamps to the west border, unlike 4x or 8x.
                $n.inset=@{truck=11;generation=7;inFrame=$true;texture=$true;fog=$true;size=$size;height=$size
                    source=if ($grid){'native-grid'}else{'native-view'};units=if($grid){1024}else{0}
                    u=.235;v=.392;x=[math]::Max(0.,.235-$size/2);y=.392-$size/2;span=4000
                    crop=0;terrainCrop=0;fogCrop=0;terrainW=$size;terrainH=$size;fogW=$mask;fogH=$mask
                    paints=5+$i*3;ageMs=34;errorM=.001;errorUv=.000001;aligned=.99999}
            }
            $car=@{id=11;owner=$people[$Driver];local=!$riding;speed=.001;throttle=0;x=1;z=3;cable=@{generation=7}}
            $park=@{id=12;owner=$people[$walker];local=$riding;speed=.001;throttle=0;x=3;z=6}
            @{run='a'*32;pid=10+$people[$role];me=$people[$role];state='StateGame';mode=$mode;tick=10+$i
                current=11;atMs=1400+100*$i;crew=$true;both=$true;paused=$false;cars=@($car,$park);navigation=$n
                view=@{mode=$mode;truck=11;generation=7;seat=[int]$riding;first=$false;hood=$true;selected=$active;live=$active}}
        })
        $start[$role]=$trace[$role][0]
        $end[$role]=$trace[$role][-1]
    }
    $token=New-MapInterval $start $end $Driver $walker
    Assert-MapInterval $token $start $end ('a'*32) $Driver $walker
    Assert-MapZoom ($token.status -ceq 'CAPTURED') 'the live interval has no pass credit'
    foreach ($change in @(
        {$interval.Guest.stop--},{$interval.Host.start++},{$interval.Host.pid++},{$interval.Guest.owner++},
        {$interval.run='c'*32},{$interval.truck++},{$interval.status='PASS'},{$interval.driver=$walker}
    )) {
        $interval=New-MapInterval $start $end $Driver $walker
        & $change
        $rejected=$false
        try { Assert-MapInterval $interval $start $end ('a'*32) $Driver $walker } catch {$rejected=$true}
        Assert-MapZoom $rejected 'changed zoom interval'
    }
    $served=Measure-MapZoom $trace[$walker] $start $end $walker $Driver
    $driven=Measure-MapZoom $trace[$Driver] $start $end $Driver $Driver
    Assert-MapZoom ($served.scrolls -eq 4 -and $served.resets -eq 4 -and ($served.levels -join ',') -ceq '4,8,4,2,4' -and
        $driven.driving -and $driven.scrolls -eq 0) "$Driver restored 4x"
    $peak=@{Host=$trace.Host[6];Guest=$trace.Guest[6]}
    $edge=@{Host=$trace.Host[4];Guest=$trace.Guest[4]}
    Assert-MapZoom (Test-MapZoomStep $peak $walker $Driver $start 1 $start 2020) 'select fresh 8x'
    Assert-MapZoom (!(Test-MapZoomStep $peak $walker $Driver $start 1 $start 2401)) 'ignore stale pair'
    Assert-MapZoom (!(Test-MapZoomStep $peak $walker $Driver $start 1 $peak 2020)) 'require another repaint'
    Assert-MapZoom (!(Test-MapZoomStep $peak $walker $Driver $start 2 $start 2020)) 'ignore the previous level'
    Assert-MapZoom (!(Test-MapZoomStep $edge $walker $Driver $start 1 $start 1820)) 'wait for natural scroll reset'
    foreach ($role in $walker,$Driver) {
        $baseline=$trace[$role]|ConvertTo-Json -Depth 9 -Compress
        $changes=@(
            {$z.fault='stale'},{$z.issued=9},{$z.atPress=2},{$z.sign='1'},{$z.frames=30},{$z.impulse=-4},
            {$v.pid++},{$v.me++},{$v.tick--},{$v.current++},{$v.view.seat++},{$v.view.generation++},
            {$v.cars[1].speed=.18},{$v.cars[0].throttle=1},{$v.cars[0].x+=1},{$v.paused=$true},
            {$n.open=!$n.open},{$n.modal=$true},{$n.requests++},{$n.wheel.opened++},{$n.top='GameHasNoFocus'})
        if ($role -ceq $walker) {
            $changes+=@(
                {$z.sign=-1},{$z.reset=0},{$z.pressed=2},{$z.atReset=$z.atPress},{$n.orbit=$false},
                {$m.size=.25},{$m.height=.25},{$m.x+=.05},{$m.u+=.03},{$m.source='other'},{$m.fog=$false},
                {$m.errorUv=.003},{$m.errorM=.3},{$m.terrainCrop=.02},{$m.fogCrop=.02},{$m.crop=.4},
                {$m.fogW=.25},{$m.terrainH=.25},{$m.aligned=.9},{$m.ageMs=310},{$m.paints=2},
                {$m.span=[double]::NaN},{$m.v='0.392'},{$rows[7].navigation.inset.paints=$rows[5].navigation.inset.paints+1})
        } else {
            $changes+=@({$n.inset=@{}},{$n.driving=$false},{$n.frameThrottle=.9},{$n.throttlePressed=$true},
                {$z.issued=1;$z.sign=1})
        }
        foreach ($change in $changes) {
            $rows=$baseline | ConvertFrom-Json -AsHashtable
            $v=$rows[6];$n=$v.navigation;$m=$n.inset;$z=$n.zoom
            & $change
            $rejected=$false
            try { $null=Measure-MapZoom $rows $start $end $role $Driver }
            catch {$rejected=$true}
            Assert-MapZoom $rejected "$role $change"
        }
    }
}
Test-MapZoomRoute Host
Test-MapZoomRoute Guest
"PASS $passed parked zoom checks"
