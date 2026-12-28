#Requires -Version 7.2
# In-memory role, sky, upload and visibility fixtures. No processes or game inputs.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/WeatherCase.ps1"
$checks=0
function Expect-WeatherFailure([scriptblock]$Test) {
    try { $null=& $Test }
    catch { $script:checks++; return }
    throw "Unexpected weather credit for $Test"
}

foreach ($request in 'Auto','Rain','Spray') {
    $opt=@{Controls=$true;WeatherCase=$request}
    Assert-WeatherOptions $opt $true
    Expect-WeatherFailure {Assert-WeatherOptions $opt $false}
    foreach ($key in 'Terrain','Spray','Trial','Driver','Fleet','Exposure','Impact') {
        $bad=$opt.Clone();$bad[$key]='Guest'
        Expect-WeatherFailure {Assert-WeatherOptions $bad $true}
    }
}

function New-TestWear($id,$local,$tick,$wet,$seated) {
    $layers=@{}
    foreach ($part in 'Boots','Coat','Hands','Skin') {
        $layers[$part]=@{Wetness=$wet;Mud=0;Sand=0;Snow=0}
    }
    $sky=@{Rain=$true;Sand=$false;Dust=$false;Snow=$false}
    $witness=@{visible=15;bound=15;framed=$true;rainSight=$true;steps=0;sprays=0;sequence=0;confirmed=$true
        step=0;driftMm=.2;accepted=$tick;ground=@{left=@{material='Grass'};right=$null;detectorBound=$true}}
    $model=@{updates=$tick;ink=[long](1987654321+$id*1000+$wet);surface=$layers}
    @{player=$id;frame=$tick;local=$local;Seated=$seated;Water=0;drawn=15;shadow=15;falling=$false;eye=$false
        layers=$layers;model=$model;sky=$sky;witness=$witness;sent=$tick;hits=0;touches=0;emitted=0
        weatherCase=@{frame=$tick;choice='Auto';selected=if ($seated) {$null} else {'Rain'};native=$sky
            grid='DGMSN'+'T'*76}}
}

function New-TestCabin($id,$tick) {
    @{me=$id;pid=400+$id;run='c'*32;atMs=2000+180*$tick;tick=$tick;current=4000+$id;view=@{generation=10+$id}
        exposure=New-TestWear $id $true $tick 0 $true
        partnerExposure=New-TestWear (5-$id) $false $tick 0 $true}
}
function New-TestRow($person,$rider,$tick) {
    $local=$person -eq $rider
    $wet=($tick-10)*20
    $w=New-TestWear $rider $local $tick $wet $false
    $row=New-TestCabin $person $tick
    $row.mode=if ($local) {'Walking'} else {'Driving'}
    if ($local) {$row.exposure=$w} else {
        $row.partnerExposure=$w;$row.exposure.weatherCase.selected='Rain'
    }
    $driver=5-$rider
    $row.roof=@{frame=$tick;local=$local;rider=$rider;home=4000+$rider;driver=$driver;truck=4000+$driver
        generation=10+$driver;root=@{x=.4;y=1.5;z=2};speed=.01;stride=0;attached=$false;ground=$local}
    $row.state='StateGame';$row.both=$true;$row.crew=$true;$row.paused=$false;$row.terrainPhoto=$null
    if ($tick -in 13,21) {
        $prefix=if ($local) {'Local'} else {'Peer'}
        $stage=if ($tick -eq 13) {'Damp'} else {'Wet'}
        $row.terrainPhoto=@{local=$local;eye=$false;frame=$tick;rider=$rider;requested=$true;ink=$w.model.ink
            stage="$prefix$stage";coatWet=$wet}
    }
    $row
}
$early=@{Host=New-TestCabin 3 1;Guest=New-TestCabin 2 1}
$late=@{Host=New-TestCabin 3 8;Guest=New-TestCabin 2 8}
foreach ($request in 'Auto','Rain','Spray') {
    foreach ($conditions in 'Rain','Dry','Snow','Sand','Dust','Mixed','Missing','Mismatch','Changing','Split') {
        foreach ($batch in $early,$late) {
            foreach ($role in 'Host','Guest') {
                $s=$batch[$role]
                $s.exposure.weatherCase.choice=$request
                $rain=$conditions -in 'Rain','Mixed' -or ($conditions -ceq 'Split' -and $role -ceq 'Guest') -or
                    ($conditions -ceq 'Changing' -and $s.tick -eq 1)
                $s.exposure.sky=$s.partnerExposure.sky=@{Rain=$rain;Snow=$conditions -in 'Snow','Mixed'
                    Dust=$conditions -ceq 'Dust';Sand=$conditions -ceq 'Sand'}
                $s.exposure.weatherCase.native=switch ($conditions) {
                    Missing {$null}
                    Mismatch {@{Rain=$true;Snow=$false;Sand=$false;Dust=$false}}
                    default {$s.exposure.sky}
                }
            }
        }
        $out=Get-WeatherChoice $request $early $late
        $route=if ($conditions -ceq 'Dry' -and $request -cne 'Rain') {'Spray'}
            elseif ($conditions -ceq 'Rain' -and $request -cne 'Spray') {'Rain'} else {'None'}
        if ($out.status -cne 'UNRUN' -or $out.selected -cne $route -or $out.parkedGround.Grass -ne 76 -or
            $out.parkedGround.Mud -ne 1 -or ($route -ceq 'None') -ne [bool]$out.reason) {
            throw "Wrong $request decision under $conditions."
        }
        $checks++
    }
}
Expect-WeatherFailure {Get-WeatherChoice Spray $late $late}

foreach ($actor in 2,3) {
    $walker=if ($actor -eq 3) {'Host'} else {'Guest'}
    $driver=if ($actor -eq 2) {'Host'} else {'Guest'}
    $snapshot=@{before=@{Host=New-TestCabin 3 8;Guest=New-TestCabin 2 8}
        local=@(foreach ($t in 11..22) {New-TestRow $actor $actor $t})
        peer=@(foreach ($t in 11..22) {New-TestRow (5-$actor) $actor $t})}|ConvertTo-Json -Depth 14 -Compress
    $s=$snapshot|ConvertFrom-Json -AsHashtable
    $ok=Measure-RainWalk $s.before $walker $driver $s.local $s.peer
    if ($ok.uploads -ne 12 -or $ok.lastWet -ne 240 -or $ok.clearTogether -ne 12 -or
        $ok.shots.LocalDamp -ne 60 -or $ok.shots.PeerWet -ne 220) {throw 'Wrong two-client rain accounting.'}
    $checks++
    foreach ($corrupt in @(
        {$s.before[$walker].exposure.layers.Boots.Wetness=82}
        {$s.before[$driver].partnerExposure.model.ink++}
        {$s.peer[4].pid++}
        {$s.peer[0].roof.generation++}
        {$s.peer[4].partnerExposure.model.ink++}
        {$s.peer[1].exposure.weatherCase.native.Rain=$false}
        {$s.local[1].roof.root.z+=1}
        {$s.local[1].roof.speed=3}
        {$s.local[3].exposure.witness.steps=1}
        {$s.local[3].exposure.witness.sprays=1}
        {$s.local[3].exposure.touches=1}
        {$s.peer[3].partnerExposure.Water=1}
        {$s.local[3].exposure.layers.Hands.Snow=1}
        {$s.local[3].exposure.layers.Skin.Wetness++}
        {$s.local[3].exposure.witness.ground.detectorBound=$false}
        {$s.local[2].terrainPhoto.requested=$false}
        {$s.local[2].terrainPhoto.frame++}
        {$s.peer[2].terrainPhoto.rider++}
        {$s.local[2].exposure.witness.rainSight=$false}
        {$s.local[10].terrainPhoto=$null}
        {foreach ($r in $s.peer) {$r.partnerExposure.witness.confirmed=$false}}
        {foreach ($r in $s.peer) {$r.partnerExposure.witness.accepted=1}}
        {foreach ($r in $s.local) {$r.exposure.model.updates=7}}
    )) {
        $s=$snapshot|ConvertFrom-Json -AsHashtable
        & $corrupt
        Expect-WeatherFailure {Measure-RainWalk $s.before $walker $driver $s.local $s.peer}
    }
}
"PASS $checks paired stock weather decisions, sky, dry baseline, sight and uploads (synthetic)"
