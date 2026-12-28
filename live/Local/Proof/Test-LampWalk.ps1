#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/Controls.ps1"
. "$PSScriptRoot/LampWalk.ps1"

# Rounded flashlight pose from a paired on-foot readback. The clocks,
# movement timeline, transfer and adverse cases below are synthetic.
function New-BeamPair([string]$Walker,[string]$Driver,[int]$N) {
    $pair=@{}
    $actor=if ($Walker -ceq 'Host') {3} else {2}
    $stage=if ($N -le 45) {'Out'} elseif ($N -le 55) {'Rest'} else {'Home'}
    foreach ($role in $Walker,$Driver) {
        $local=$role -ceq $Walker
        $me=if ($local) {$actor} else {5-$actor}
        $row=@{me=$me;pid=423+$me;run='test';atMs=12000000+100*$N;current=1210+$me
            paused=$false;crew=$true;mode=$(if($local){'Walking'}else{'Driving'})
            traversal=@{stage=$stage;speed=5;sprint=$stage -ne 'Rest'}
            people=@(@{x=0;y=0;z=$N;owner=$actor;seated=$false;carrying=$false;mesh=$true;drawnLayer=$true;supported=$true})}
        $key=if($local){'lamp'}else{'partnerLamp'}
        $row[$key]=@{player=$actor;ms=61400+100*$N;clicks=1;active=$true;on=$true;range=18
            intensity=2;raised=1;emitter=$true;window=$false;jacket=$false;shadows='Hard'
            origin=@{X=-.187;Y=.508;Z=$N+.508};direction=@{X=-.03094;Y=0;Z=.99952}}
        $pair[$role]=$row
    }
    return $pair
}

$count=0
foreach ($w in 'Host','Guest') {
    $d=if($w -ceq 'Host'){'Guest'}else{'Host'}
    $start=New-BeamPair $w $d 0
    $t=New-LampWalk $start $w $d
    foreach ($n in 1..100) {
        $s=New-BeamPair $w $d $n
        $distance=[math]::Min(65.0,1.5*[math]::Min($n,101-$n))
        Add-LampWalk $t $s $distance
        Add-LampWalk $t $s $distance
    }
    $after=New-BeamPair $w $d 101
    foreach ($l in $after[$w].lamp,$after[$d].partnerLamp) { $l.active=$l.on=$false; $l.clicks=2 }
    $ok=Measure-LampWalk $t $after
    if ($ok.paired -ne 100 -or $ok.aligned -ne 100 -or $ok.far -ne 10 -or $ok.outward -ne 45 -or $ok.back -ne 45) {
        throw 'Missing paired walking light.'
    }
    $count++
    foreach ($mutate in @(
        {$r[$d].partnerLamp.on=$false}, {$r[$d].partnerLamp.clicks=2}, {$r[$w].lamp.player=42},
        {$r[$w].lamp.window=$true}, {$r[$w].lamp.jacket=$true}, {$r[$d].partnerLamp.raised=.7},
        {$r[$d].partnerLamp.origin.X=6}, {$r[$d].partnerLamp.direction.Z=.2},
        {$r[$w].lamp.shadows='None'}, {$r[$d].partnerLamp.intensity=0}, {$r[$d].pid=0},
        {$r[$w].atMs=0}, {$r[$d].partnerLamp.Remove('emitter')}, {$r[$w].people[0].seated=$true}
    )) {
        $r=New-BeamPair $w $d 102
        $null=& $mutate
        $rejected=$false
        try {Add-LampWalk ($t.Clone()) $r 65} catch {$rejected=$true}
        if (!$rejected) { throw "Accepted invalid light reading $mutate" }
        $count++
    }
    foreach ($key in 'count','aligned','far','furthest','outward','back','clicks') {
        $q=$t.Clone()
        if ($key -ceq 'clicks') { $after[$d].partnerLamp.clicks=1 } else { $q[$key]=0 }
        $rejected=$false
        try {$null=Measure-LampWalk $q $after} catch {$rejected=$true}
        if (!$rejected) { throw "Accepted incomplete light route $key" }
        $count++
    }
}
"PASS $count paired walking light checks."
