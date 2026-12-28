#Requires -Version 7.2
# Offline fixture. Vary one thing at a time across three independent observers.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/GripTrial.ps1"
. "$PSScriptRoot/GripHang.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/ViewTrial.ps1"
. "$PSScriptRoot/FleetHang.ps1"
& {
    foreach ($i in .123,-.123,.226,-.226) {
        $sign=Get-StackSide @{stock=@{right=@{y=$i}}}
        if ($i*$sign -le 0) {throw 'Stack directed toward the ground.'}
    }
    foreach ($i in 0,.031,-.312,([double]::NaN),$null) {
        $failed=$false
        try {$null=Get-StackSide @{stock=@{right=@{y=$i}}}}catch {$failed=$true}
        if (!$failed) {throw 'No usable uphill side.'}
    }
    'PASS four bank orientations and five withheld high grips'
}

& {
    if (!('HillCrew.Local.GripPulse' -as [type])) {Add-Type -Path "$PSScriptRoot/GripPulse.cs"}
    # At 95 mm from the mark, a loaded rig was still for 34–55 ms.
    # Start on the first renewed rest. Never press on the stale snapshot.
    $gate='HillCrew.Local.GripPulse' -as [type]
    foreach ($at in 0,15,31,44) {
        $decision=$gate::Read($at,$true,$at -eq 44)
        if ($decision.ToString() -cne $(if ($at -eq 44) {'Press'} else {'Wait'})) {
            throw 'Missed fresh second-rider permit.'
        }
    }
    foreach ($ready in $true,$false) {
        foreach ($age in -1,420,421,3000,([double]::NaN),([double]::PositiveInfinity)) {
            if ($gate::Read($age,$true,$ready).ToString() -cne 'Reject') {throw 'Stale grip pilot.'}
        }
        if ($gate::Read(80,$false,$ready).ToString() -cne 'Reject') {throw 'Lost rider.'}
    }
    'PASS loaded grip timing and 14 rejected pulses'
}

& {
    $plan=@{truck=103;generation=5;side=@{Third=1}}
    $point=@{x=1;y=2;z=3}
    $frame=@{mode='Walking';grip=@{down=$false;attempts=0;overhead=@{truck=103;generation=5
        site=@{side=1;standing=$point};trim=$true}};view=@{worldYaw=-90.0}
        motion=@{x=1.074;y=2;z=3;speed=0;grounded=$true}}
    if (!(Test-HangTrim $plan Third $frame $point 270 .074)) {throw 'Lost a measured approach.'}
    $json=$frame|ConvertTo-Json -Depth 10
    foreach ($bad in @(
        {$t.trim=$false},{$t.site.side=-1},{$t.generation++},{$t.truck--},{$t.site.standing.y+=.015},
        {$r.view.worldYaw+=7},{$r.motion.x+=.015},{$r.motion.speed=.05},{$r.motion.grounded=$false},
        {$r.grip.attempts++},{$r.grip.down=$true},{$r.mode='Driving'}
    )) {
        $r=$json|ConvertFrom-Json -AsHashtable; $t=$r.grip.overhead
        & $bad
        if (Test-HangTrim $plan Third $r $point 270 .074) {throw "Accepted a changed approach $bad"}
    }
    'PASS measured final grip trim and 12 rejected permits'
}


& {
    foreach ($lift in .09,.20,.35145,.3873,.405,.456,.4749,.49) {
        $g=@{resolved=$true;overhead=@{ready=$true};offer=@{part='RoofEdge'}
            feet=@{x=1.34;y=0;z=0};point=@{x=1;y=1.77+$lift;z=0};normal=@{x=1;y=0;z=0}}
        Assert-RoofTakeoff $g
    }
    $source=$g|ConvertTo-Json -Depth 5
    foreach ($bad in @({$s.point.y=2.27},{$s.point.y=1.85},{$s.normal.x=0},{$s.overhead.ready=$false},
        {$s.resolved=$false},{$s.feet=$null},{$s.offer.part='RoofRack'})) {
        $s=$source|ConvertFrom-Json -AsHashtable
        & $bad
        $failed=$false
        try {Assert-RoofTakeoff $s} catch {$failed=$true}
        if (!$failed) {throw "Impossible takeoff $bad"}
    }
    'PASS measured takeoff from the higher and lower bays and seven rejected starts'
}

function New-HangFrame([int]$me,[int]$i,[int]$thirdSide,[switch]$Moving,[switch]$ThirdDriver) {
    $driver=if ($ThirdDriver) {2} else {4}
    $second=if ($ThirdDriver) {4} else {2}
    $truck=100+$driver
    $isDriver=$me -eq $driver
    $authority=$me -eq 4
    $row=@{run='1'*32;pid=5100+$me;me=$me;atMs=9900L+100*$i;tick=$i+10;state='StateGame'
        mode=if ($isDriver) {'Driving'} else {'Walking'}
        crew=$true;both=$true;paused=$false;view=@{generation=15;truck=100+$me;seat=if($isDriver){0}else{-1}};current=100+$me}
    $body=$row.riderLoad=@{driver=$driver;frame=200+$i;step=(20+$i*.1);truck=$truck;generation=15;owner=$authority
        steering=@{local=$isDriver;direct=$authority -or $isDriver}
        errors=0;kinematic=$false;kg=1600;g=9.81;roll=0;heading=0;speed=.005;center=@{x=0;y=.9;z=0}
        front=@{x=0;y=0;z=1};right=@{x=1;y=0;z=0};riders=@();added=0;removed=0;wheels=@()}
    $bias=0; $weight=0
    $travel=0.
    if ($Moving) {
        $travel=.05*[math]::Clamp($i-60,0,10)
        $body.position=@{x=0.;y=0.;z=$travel}
        $body.center.z=$travel
        $body.forward=if ($i -gt 60 -and $i -le 70) {.5} else {0.}
        $body.speed=$body.forward
        if ($isDriver) {
            $key=$i -ge 60 -and $i -lt 67
            $body.steering=@{local=$true;direct=$true;tick=$i+10;frameTick=$i+10;creep=@{key=$key;action=$key
                pressed=$i -ge 60;ready=$i -lt 60;supported=$i -ge 40 -and $i -lt 138;strip=100;pads=22;along=$travel
                peak=.5;lateral=0.;throttle=[double]$key;brake=0.}}
            $body.turn=0.
        }
    }
    foreach ($id in 3,$second) {
        $start=if ($id -eq 3) {15} else {40}
        $stop=if ($id -eq 3) {112} else {83}
        if ($Moving) {$stop+=55}
        $x=if ($id -eq 3) {1} else {$thirdSide}
        $z=if ($id -eq 3) {1} else {-1}
        $edge=@{truck=$truck;generation=15;point=@{x=$x;y=1.97;z=$z};part='RoofEdge';normal=@{x=$x;y=0;z=0}}
        $held=$i -ge $start -and $i -lt $stop
        $down=$i -ge $start-2 -and $i -lt $stop
        $feet=@{x=$x*1.34;y=if ($held) {.2} elseif ($down) {.08} else {0};z=$z+$travel}
        $actor=@{player=$id;attached=$held;hanging=$held;grip=$held;feet=$false;hold=$null;result=$null}
        if ($id -eq $me) {
            $row.grip=@{rider=$me;local=$true;keyboard=$true;down=$down;hanging=$held;resolved=$true;feet=$feet
                point=@{x=$x;y=1.97;z=$z+$travel};normal=@{x=$x;y=0;z=0}
                travel=@{heldAtRelease=$false};attempts=[int]($i -ge $start);releases=[int]($i -ge $stop)
                releaseAt=if ($i -ge $stop) {9900L+100*$stop} else {0}
                releasedBy=$me;released=$edge;last=$edge;offer=$edge;grip=if ($held) {$edge}
                overhead=@{ready=!$down;loaded=$i -gt 25;site=@{side=$x}}}
            $row.motion=@{owner=$id;grounded=(!$down -or $i -eq $start-2)}
        }
        if ($held) {
            $actor.hold=@{feet=$feet;grip=$edge;point=@{x=$x;y=1.97;z=$z+$travel};palmError=.001
                normal=@{x=$x;y=0;z=0}}
            $weight+=784.8
            $bias+=500*$x
        }
        if ($authority) {
            $body.added+=5*[math]::Min([math]::Max(0,$i-$start+1),$stop-$start)
            if ($i -ge $stop) {$body.removed++}
            if ($held) {
                $applied=@{x=$x*1.2;y=.9;z=$z+$travel}
                $actor.result=@{player=$id;applications=($i-$start+1)*5;fraction=1;force=784.8;kg=80;error=0
                    lateral=$x*1.2;moment=-941.76*$x;contact=$actor.hold.point;massCenter=$applied;applied=$applied}
            }
        }
        $body.riders+=$actor
    }
    if ($authority) {
        foreach ($s in -1,1) {
            foreach ($z in -1,1) {
                $n=3900.+($weight+$s*$bias)/4
                $body.wheels+=@{x=$s*.75;z=$z;vertical=$n;wheelLoad=$n;compression=.17;travel=.55;grounded=$true
                    normal=@{x=0;y=1;z=0};bank=0.}
            }
        }
    }
    return $row
}

$count=0
foreach ($x in -0.78,0.78) {
    # A short roof can have high holds at -1.40 and -0.18 without one
    # beyond +0.50. The measured pair must still clear 90 cm after loading.
    $front=@{x=$x;y=1.92;z=-.18}
    $rear=@{x=$x;y=1.92;z=-1.40}
    Assert-StackSpacing $front $rear
    $count++
    foreach ($bad in $null,$front,@{x=$x;y=1.92;z=-1.079},@{x=$x;y=1.92;z=1.2},
        @{x=-$x;y=1.92;z=-1.40},@{x=$x;y=1.92;z=[double]::NaN}) {
        $rejected=$false
        try { Assert-StackSpacing $front $bad } catch { $rejected=$true }
        if (!$rejected) { throw 'Accepted missing, overlapping or reversed high holds.' }
        $count++
    }
}
foreach ($side in -1,1) {
    $stack=$side -eq 1
    $before=@{};$after=@{};$tracks=@{}
    $me=4
    foreach ($role in 'Host','Guest','Third') {
        $before[$role]=New-HangFrame $me 0 $side
        $after[$role]=New-HangFrame $me 129 $side
        $tracks[$role]=@(foreach ($index in 1..128) {New-HangFrame $me $index $side})
        $me--
    }
    $second=$tracks.Third[35]
    $result=Measure-FleetHang $tracks $before $after $second -Stack:$stack
    if ($result.status -cne 'PASS' -or ($result.trial -ceq 'Additive') -ne $stack -or $result.independentReleases -ne 2 -or
        [math]::Abs($result.addedN-784.8) -gt .01 -or $result.both.force -lt 1569.5) {throw 'Incorrect three-person measurement.'}
    $count++
    if ($stack) {
        # Both climbers on the uphill panel, seen from all three clients.
        foreach ($series in $tracks.Values) {
            foreach ($sample in $series) {
                foreach ($rider in $sample.riderLoad.riders.Where({$_.hold})) {
                    $rider.hold.normal=@{x=.984306;y=.17647;z=0}
                    $rider.hold.feet.x=1.605641
                    $rider.hold.feet.y=.259924
                }
            }
        }
        $result=Measure-FleetHang $tracks $before $after $second -Stack
        if ($result.status -cne 'PASS' -or $result.trial -cne 'Additive') {throw 'Lost uphill riders.'}
        $count++
        continue
    }
    foreach ($bad in @(
        @($tracks.Host[58].riderLoad.riders[1].hold,'normal',@{x=-.984306;y=.17647;z=0}),
        @($tracks.Guest[58].riderLoad.riders[1].hold.feet,'x',-1.396),
        @($tracks.Third[58].riderLoad.riders[0].hold,'normal',$null),
        @($tracks.Host[58].riderLoad.riders[1].result,'applications',$tracks.Host[57].riderLoad.riders[1].result.applications),
        @($tracks.Host[63].riderLoad.riders[0].result,'player',2),
        @($tracks.Guest[66].riderLoad.riders[1],'hanging',$false),
        @($tracks.Third[57].riderLoad.riders[0].hold,'palmError',.14),
        @($tracks.Host[52].riderLoad.riders[1].result,'moment',-941.76),
        @($tracks.Guest[56].grip,'down',$false),
        @($tracks.Host[49].riderLoad.wheels[0],'grounded',$false),
        @($tracks.Third[68],'me',3),
        @($tracks.Host[53].riderLoad,'owner',$false),
        @($tracks.Third[54].motion,'grounded',$true),
        @($tracks.Third[38].motion,'grounded',$true),
        @($after.Third.grip.travel,'heldAtRelease',$true),
        @($after.Guest.grip,'releaseAt',$after.Third.grip.releaseAt),
        @($after.Host.riderLoad,'removed',1),
        @($second.grip.overhead,'loaded',$false)
    )) {
        $data,$prop,$value=$bad
        $save=$data[$prop]
        $data[$prop]=$value
        $rejected=$false
        try {$null=Measure-FleetHang $tracks $before $after $second} catch { $rejected=$true }
        finally {$data[$prop]=$save}
        if (!$rejected) {throw "Accepted displaced $prop."}
        $count++
    }
}
$me=4
foreach ($role in 'Host','Guest','Third') {
    $before[$role]=New-HangFrame $me 0 -1 -Moving
    $after[$role]=New-HangFrame $me 184 -1 -Moving
    $tracks[$role]=@(foreach ($i in 1..183) {New-HangFrame $me $i -1 -Moving})
    $me--
}
$result=Measure-FleetHang $tracks $before $after $tracks.Third[35] -Creep
if ($result.drive.status -cne 'PASS' -or $result.drive.packets -ne 7 -or $result.drive.metres.Third -ne .5) {
    throw 'Missing measured travel.'
}
$count++
$edges=@{Third=@{hung=13900;up=23700}}
foreach ($bad in @(
    @($tracks.Host[60].riderLoad.steering.creep,'strip',99),
    @($tracks.Host[60].riderLoad.steering.creep,'pads',21),
    @($tracks.Host[72].riderLoad.steering.creep,'key',$true),
    @($tracks.Host[61].riderLoad.steering.creep,'supported',$false),
    @($tracks.Host[59].riderLoad.steering,'tick',0),
    @($tracks.Guest[135].riderLoad.position,'z',0.),
    @($tracks.Third[135].riderLoad.riders[0].hold.feet,'z',1.)
)) {
    $data,$prop,$value=$bad; $save=$data[$prop]
    $data[$prop]=$value
    $rejected=$false
    try {$null=Measure-HangCreep $tracks $edges} catch { $rejected=$true }
    finally {$data[$prop]=$save}
    if (!$rejected) {throw "Accepted wrong moving $prop."}
    $count++
}
$me=4
foreach ($role in 'Host','Guest','Third') {
    $before[$role]=New-HangFrame $me 0 -1 -ThirdDriver
    $after[$role]=New-HangFrame $me 129 -1 -ThirdDriver
    $tracks[$role]=@(foreach ($i in 1..128) {New-HangFrame $me $i -1 -ThirdDriver})
    $me--
}
$result=Measure-FleetHang $tracks $before $after $tracks.Host[35] -ThirdDriver
# A diagnostic replay may improve the scorer, never the original signed result.
& {
    $id='1'*32; $rev='f'*40
    $base=Join-Path ([IO.Path]::GetTempPath()) ('crew-high-'+[guid]::NewGuid().ToString('N'))
    $dir=Join-Path $base $id
    $null=[IO.Directory]::CreateDirectory($dir)
    $read="$PSScriptRoot/../../../tools/Read-FleetHang.ps1"
    $record=@{armed=$false;screenSettingsVerified=$true;originalProfileFilesChanged=0;newProfileFiles=0
        metadataChanged=0;disposableChanges=0;configChanges=0;modChanges=0;cloudCacheChanges=0}
    $files=@{stop='';'revision.txt'=$rev;'mode.txt'='Controls';fleet='3';load='observe';'fleet-hang'='Parked'
        'fleet-third'='Third';'after.json'=($record|ConvertTo-Json);'exits.json'='{"Host":0,"Guest":0,"Third":0}'
        'fleet-hang-ready.json'=($before|ConvertTo-Json -Depth 16 -Compress)
        'fleet-hang-landed.json'=($after|ConvertTo-Json -Depth 16 -Compress)
        'fleet-hang-second.json'=($tracks.Host[35]|ConvertTo-Json -Depth 16 -Compress)
        'fleet-hang.json'='{"status":"STOP"}'}
    try {
        foreach ($r in 'Host','Guest','Third') {
            $files["$r.motion.ndjson"]=($tracks[$r]|ForEach-Object {$_ |ConvertTo-Json -Compress -Depth 16}) -join "`n"
        }
        foreach ($name in $files.Keys) {[IO.File]::WriteAllText("$dir/$name",$files[$name])}
        $replay=& $read -Run $id -Revision $rev -Root $base | ConvertFrom-Json -AsHashtable
        if ($replay.original -cne 'STOP' -or $replay.measurement.status -cne 'PASS' -or
            $replay.measurement.independentReleases -ne 2) {throw 'Replay lost original status.'}
        foreach ($name in $files.Keys) {
            if ([IO.File]::ReadAllText("$dir/$name") -cne $files[$name]) {throw 'Replay changed evidence.'}
        }
        foreach ($bad in @(
            @('revision.txt','a'*40),@('after.json','{"armed":true}'),@('exits.json','{"Host":0,"Guest":0,"Third":1}'),
            @('fleet-third','Host'),@('fleet-hang','Stack'),@('fleet-hang.json','{"status":"Unexpected"}'),
            @('Guest.motion.ndjson',$files['Host.motion.ndjson'])
        )) {
            $name=$bad[0]
            [IO.File]::WriteAllText("$dir/$name",$bad[1])
            $failed=$false
            try {$null=& $read -Run $id -Revision $rev -Root $base} catch {$failed=$true}
            finally {[IO.File]::WriteAllText("$dir/$name",$files[$name])}
            if (!$failed) {throw "Replayed bad $name"}
        }
    } finally {
        foreach ($name in $files.Keys) {[IO.File]::Delete("$dir/$name")}
        [IO.Directory]::Delete($dir)
        [IO.Directory]::Delete($base)
    }
    'PASS read-only hold replay and seven rejected inputs'
}
if ($result.driver -cne 'Third' -or $result.authority -cne 'Host' -or $result.secondRole -cne 'Host' -or
    $result.both.Host -le 0 -or $result.both.Guest -ge 0 -or $result.both.Third -ne 0) {throw 'Lost input or state authority.'}
$count++
foreach ($bad in @(
    @($tracks.Host[56].riderLoad.steering,'local',$true),
    @($tracks.Third[56].riderLoad,'owner',$true),
    @($tracks.Host[61].riderLoad,'driver',4),
    @($tracks.Host[58].riderLoad.riders[1].result,'applications',$tracks.Host[57].riderLoad.riders[1].result.applications),
    @($after.Third.view,'seat',1),
    @($before.Host.view,'seat',0)
)) {
    $data,$prop,$value=$bad; $save=$data[$prop]
    $data[$prop]=$value
    $rejected=$false
    try {$null=Measure-FleetHang $tracks $before $after $tracks.Host[35] -ThirdDriver} catch { $rejected=$true }
    finally {$data[$prop]=$save}
    if (!$rejected) {throw "Accepted wrong authority $prop."}
    $count++
}
Write-Output "$count fleet hang observations and rejections."
