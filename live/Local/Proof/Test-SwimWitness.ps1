#Requires -Version 7.2
# Geometry only. No game, key requests or filesystem markers.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/SwimWitness.ps1"
$checks=0
function Reject-Portrait([scriptblock]$Case) {
    try { $null=& $Case } catch { $script:checks++; return }
    throw "Accepted invalid swim portrait $Case."
}
$opts=@{Controls=$true;Terrain='Swim';SwimWitness=$true}
Assert-SwimWitnessOptions $opts $true
Reject-Portrait {Assert-SwimWitnessOptions $opts $false}
foreach ($extra in 'FarBank','Trial','Portable','Trail','Navigation') {
    Reject-Portrait {Assert-SwimWitnessOptions ($opts+@{$extra=$true}) $true}
}
$zero=@{x=0;y=0;z=0}
$walk=@{me=1;motion=@{grounded=$true;x=0;z=0};view=@{truck=88};swimmer=@{mode='Dry';Immersion=0}
    swim=@{local=$true;bound=$true;home=88;rider=1;root=$zero;survey=@{done=$true;aisle=$true;
        course=@{via=$zero;surface=0;path=@(@{x=4;y=-.4;z=0});point=@{x=7;y=-1.35;z=0}}}}}
if ((Get-WitnessCourse $walk).legs.Count -ne 3) { throw 'Missing individual aisle.' }
$walk.swim.survey.course.point.x=130
Reject-Portrait {Get-WitnessCourse $walk}
$swim=@{motion=@{grounded=$false;x=5;z=0};swimmer=@{mode='Swimming'}}
if (!(Get-WitnessStop $swim $walk $false) -or (Get-WitnessStop $walk $swim $true)) { throw 'Wrong bank.' }
$walk.swimmer.mode='Wading'; $walk.swimmer.Immersion=.78
if (!(Get-WitnessStop $walk $swim $true)) { throw 'Missed wading stop.' }
$walk.motion.grounded=$false
Reject-Portrait {Get-WitnessStop $walk $swim $true}

foreach ($observer in 'Host','Guest') {
    $actor=if ($observer -eq 'Host') {'Guest'} else {'Host'}
    $o=if ($observer -eq 'Host') {2} else {1}
    $s=3-$o
    $face=@{X=0;Y=.19;Z=3}
    $skin=@{player=$s;mode='Swimming';treading=$true;SurfaceY=0;weight=1;head=$face;shadow=15}
    $parked=@{run='f'*32;cars=@(@{speed=0},@{speed=0})}
    $pair=@{
        $observer=$parked+@{pid=88;me=$o;motion=@{grounded=$true};view=@{frame=21;truck=45;generation=3}
            swimmer=@{player=$o;local=$true;mode='Wading';observer=@{X=0;Y=.91;Z=0}}
            partnerSwimmer=$skin+@{local=$false;mask=15}}
        $actor=$parked+@{pid=77;me=$s;motion=@{grounded=$false};view=@{frame=18;truck=52;generation=7}
            swimmer=$skin+@{local=$true;mask=14}}
    }
    $raw=@{before=$pair;after=$pair;
        sight=@{role=$observer;pid=88;run='f'*32;frame=85;ms=1500;observer=$o;swimmer=$s;truck=52;incarnation=7
            home=45;generation=3;origin=@{x=0;y=.91;z=0};head=@{x=0;y=.19;z=3};water=0;range=3.085
            mask=15;SurfaceY=0;facing=.91;clear=$true;width=1024;height=576;pixels=@{x=445;y=296;z=3.04}
            left=@{x=459;y=296;z=3.04};right=@{x=431;y=296;z=3.04}}
        aim=@{step='Aim';picture='sample.png';frames=32;role=$observer;truck=45;generation=3;aimError=.1
            durationMs=1220;lastMs=1500}
        frame=@{frame=85;ms=1500;mode='Walking';first=$true;clear=$true}
    } | ConvertTo-Json -Depth 10 -Compress
    function Test-Portrait([scriptblock]$Edit) {
        $p=$raw|ConvertFrom-Json -AsHashtable
        $a=$p.after[$observer]; $a.view.frame=93
        $v=$p.sight
        & $Edit
        Measure-SwimWitness $p.before $p.after $observer $actor $v $p.aim $p.frame
    }
    $report=Test-Portrait {}
    if ($report.headSpanPixels -ne 28 -or $report.observer -cne $observer -or $report.clearRays -ne 3) {
        throw 'Missed a valid paired portrait.'
    }
    $checks++
    foreach ($fault in {$v.pid++},{$v.run='e'*32},{$v.incarnation++},{$v.observer=$v.swimmer},{$v.role=$actor},
        {$a.view.generation++},{$p.after[$actor].view.truck++},{$p.after[$actor].me++},
        {$v.facing=-1},{$v.mask=14},{$v.clear=$false},{$v.clear='true'},{$v.water=.16},{$v.pixels.y=30},
        {$v.pixels.x=516},{$v.right.x=456},{$v.left.z=-2},{$v.SurfaceY=.4},{$v.range=[double]::NaN},
        {$v.head.y=.03},{$p.frame.first=$false},{$p.frame.ms++},{$p.frame.frame++},{$p.aim.truck++},
        {$a.view.frame=77},{$a.partnerSwimmer.treading=$false},{$a.partnerSwimmer.weight=.6},
        {$a.swimmer.observer.X=1},{$a.motion.grounded=$false},{$p.before[$actor].swimmer.head.X=4},
        {$p.after[$actor].swimmer.mode='Wading'},{$p.before[$actor].cars[0].speed=2}) {
        Reject-Portrait {Test-Portrait $fault}
    }
}
"PASS $checks synthetic two-walker swim portrait checks."
