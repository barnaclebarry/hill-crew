#Requires -Version 7.2
$ErrorActionPreference='Stop'
# Synthetic traces exercise both driver choices. Only -Controls -Navigation
# -MapDrive operates the two signed-in clients and captures actual repaints.
. "$PSScriptRoot/../../live/Local/Proof/Exercise.ps1"
. "$PSScriptRoot/../../live/Local/Proof/Rescue.ps1"
. "$PSScriptRoot/../../live/Local/Proof/Controls.ps1"
$assertions=0
function Assert-MapMotion([bool]$Pass,[string]$Case) {
    if (!$Pass) {throw "Moving passenger map failed at $Case"}
    $script:assertions++
}

function Test-MapDriveRoute([string]$Driver) {
    $passenger=if ($Driver -eq 'Guest') { 'Host' } else { 'Guest' }
    $owner=@{Host=1;Guest=2}
    $trace=@{}
    $start=@{}
    $finish=@{}
    foreach ($role in $Driver,$passenger) {
        $riding=$role -eq $passenger
        $mode=if ($riding) { 'Riding' } else { 'Driving' }
        $native=if ($riding) { 'Orbit' } else { 'Hood' }
        $trace[$role]=@(foreach ($i in 0..6) {
            $car=@{id=11;local=!$riding;owner=$owner[$Driver];x=.5*$i;y=2;z=1;throttle=[int]($i -in 1..4);cable=@{generation=7}}
            $park=@{id=12;local=$riding;owner=$owner[$passenger];x=6;y=3;z=-2}
            $nav=@{open=$riding;top=$mode;orbit=$riding;requests=[int]$riding;driving=!$riding;modal=$false;stage='Closed'
                throttlePressed=($i -in 1..4);frameThrottle=$car.throttle;wheel=@{opened=1;closed=1};inset=$null}
            # Stock Host can have a zero lastConfirmedInput on its own truck.
            if ($role -ceq 'Host' -and !$riding) {$car.throttle=0}
            if ($riding) {
                $nav.inset=@{truck=11;generation=7;texture=$true;fog=$true;inFrame=$true;size=.25;source='native-grid'
                    errorM=.001;errorUv=.000001;aligned=.99999;crop=0;paints=8+$i;ageMs=25;x=.375+$car.x/4000;y=.375
                    u=.5+$car.x/4000;v=.5;span=4000}
            }
            @{mode=$mode;state='StateGame';current=11;tick=90+$i;atMs=1000+100*$i;crew=$true;both=$true
                run='drive';pid=200+$owner[$role];me=$owner[$role];paused=$false;cars=@($car,$park);navigation=$nav
                view=@{truck=11;generation=7;mode=$mode;first=$false;hood=$true;seat=[int]$riding;selected=$native;live=$native}}
        })
        $start[$role]=$trace[$role][0]
        $finish[$role]=$trace[$role][-1]
    }
    $actual=Measure-MapDrive $trace[$Driver] $start $finish $Driver $Driver
    $shown=Measure-MapDrive $trace[$passenger] $start $finish $passenger $Driver
    Assert-MapMotion ($actual.throttle -eq 4 -and $actual.presses -eq 1 -and $actual.released -and
        $actual.lastConfirmed -eq $(if($Driver -ceq 'Host'){0}else{4}) -and $shown.movingRepaints -eq 6 -and
        [math]::Abs($shown.mapM-3) -lt .001) "map follows $Driver without driver UI"
    $baseline=$trace | ConvertTo-Json -Compress -Depth 10
    foreach ($change in @(
        { $map.fog=$false }, { $map.ageMs=301 }, { $map.aligned=.95 }, { $map.truck=12 },
        { $map.span=0 }, { $map.v='0.5' }, { $map.u=[double]::NaN }, { $map.crop=.04 },
        { $mid.view.seat=0 }, { $mid.navigation.modal=$true }, { $mid.navigation.orbit=$false },
        { $mid.cars[1].z++ }, { $mid.cars[0].owner++ }, { $mid.atMs+=310 }, { $mid.crew=$false },
        { $mid.navigation.requests++ }, { $mid.navigation.open=$false }, { $mid.view.generation++ },
        { foreach ($v in $p) { $v.navigation.inset.u=.5 } },
        { foreach ($v in $p) { $v.navigation.inset.paints=8 } },
        { foreach ($v in $d) { $v.navigation.frameThrottle=0 } },
        { foreach ($v in $d) { $v.navigation.throttlePressed=$false } },
        { $d[2].navigation.throttlePressed=$false }, { $d[2].navigation.throttlePressed='false' },
        { $d[0].navigation.frameThrottle=.7 }, { $d[-1].navigation.frameThrottle=.4 },
        { $d[3].navigation.frameThrottle=[double]::NaN }, { $d[3].navigation.frameThrottle=$null },
        { $d[3].cars[0].throttle=$null }, { $d[-1].navigation.throttlePressed=$true },
        { $d[1].navigation.open=$true }, { $d[2].navigation.driving=$false }
    )) {
        $copy=$baseline | ConvertFrom-Json -AsHashtable
        $d=$copy[$Driver]; $p=$copy[$passenger]; $mid=$p[3]; $map=$mid.navigation.inset
        & $change
        $rejected=$false
        try {
            $null=Measure-MapDrive $d $start $finish $Driver $Driver
            $null=Measure-MapDrive $p $start $finish $passenger $Driver
        } catch { $rejected=$true }
        Assert-MapMotion $rejected "reject false $Driver map proof $change"
    }
}
Test-MapDriveRoute Guest
Test-MapDriveRoute Host
"PASS $assertions moving inset observations"
