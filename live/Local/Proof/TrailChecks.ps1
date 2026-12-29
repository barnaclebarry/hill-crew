#Requires -Version 7.2
# Pairs of independent event streams. No Unity calls or commands.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ChallengeTrial.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/TrailDrive.ps1"
$script:passed=0
function Assert-Trail($Good,$Case) {
    if (!$Good) {throw "Failed $Case"}
    $script:passed++
}

function Test-PassengerSession($Dir,$Events,$Driver,$Rider) {
    $d=$Events[$Driver]
    $p=$Events[$Rider]
    $notice=$d[5].data.Clone()
    $notice.step='Finish'
    $notice.elapsedMs=3000
    $notice.index=9
    $source=$d[5].Clone();$source.data=$notice;$source.atMs=4000;$source.tick=400;$source.sequence=7
    $finish=$d[4].Clone();$finish.atMs=4000;$finish.tick=400;$finish.sequence=8;$finish.action='finish'
    $Events[$Driver]+=@($source,$finish)
    $p[1].data.session=@{count=2;home=16;generation=1;first=10;updates=1;peakGapMs=0;counted=$false}
    $p[2].data.session=@{count=2;home=16;generation=1;first=10;updates=3;peakGapMs=1000;counted=$false}
    $end=$p[2].Clone();$end.sequence=4;$end.atMs=4080;$end.tick=408
    $end.data=$p[2].data.Clone();$end.data.notice=$notice;$end.data.sequence=13
    $end.data.session=@{count=3;home=16;generation=1;first=10;updates=4;peakGapMs=1000;counted=$true
        player=3;seat=1;origin=10;checkpoint=12;finish=13}
    $Events[$Rider]+=$end
    $json=$Events|ConvertTo-Json -Depth 11 -Compress
    foreach ($edit in @({$null},{$r.count=2},{$r.count=4},{$r.counted='true'},{$r.counted=$false},{$r.player=2},
        {$r.home=19},{$r.generation=2},{$r.first=9},{$r.origin=11},{$r.checkpoint=13},{$r.finish=9},{$r.peakGapMs=3501},
        {$r.updates=3},{$p[2].data.seat=2},{$p[1].data.session.counted=$true},{$p[2].data.session.first=0},
        {$d[4].data.trail=85},{$d[4].data.initialized=$false},{$d[7].atMs=7000},{$p[3].data.session=$null})) {
        $fresh=$json|ConvertFrom-Json -AsHashtable
        $d=$fresh[$Driver];$p=$fresh[$Rider];$r=$p[-1].data.session
        & $edit
        foreach ($role in $Driver,$Rider) {
            $rows=[string[]]@($fresh[$role]|ForEach-Object {$_|ConvertTo-Json -Compress -Depth 10})
            [IO.File]::WriteAllLines("$Dir/$role.trail.ndjson",$rows)
        }
        $want=$edit.ToString() -eq '$null'
        try { $proof=Read-ChallengeTrial -Dir $Dir -Driver $Driver -Trail 84 -SessionFinish }
        catch { if ($want) { throw }; Assert-Trail $true $edit;continue }
        Assert-Trail ($want -and $proof.session.status -ceq 'PASS' -and $proof.session.after -eq 3 -and
            $proof.session.before -eq 2 -and $proof.credit -ceq 'UNVERIFIED') $edit
    }
    # Nine gates require seven independently observed interior checks.
    # Put two successive waypoints inside the correlation window to
    # demonstrate that the same callback cannot be credited twice.
    $driverRows=@($Events[$Driver][0..3])
    $riderRows=@($Events[$Rider][0..1])
    foreach ($i in 1..7) {
        $t=100+170*$i
        $native=$Events[$Driver][4].Clone()
        $native.atMs=$t*10;$native.tick=$t;$native.sequence=1+$driverRows.Count
        $driverRows+=$native
        $n=$Events[$Driver][5].Clone()
        $n.data=$n.data.Clone();$n.data.index=1+$i;$n.data.elapsedMs=$i*1700
        $n.atMs=$t*10;$n.tick=$t;$n.sequence=1+$driverRows.Count
        $driverRows+=$n
        $q=$Events[$Rider][2].Clone()
        $q.data=$q.data.Clone();$q.data.notice=$n.data
        $q.data.sequence=10+$i;$q.data.session=$q.data.session.Clone();$q.data.session.updates=2*$i+1
        $q.atMs=$t*10+80;$q.tick=$t+8;$q.sequence=1+$riderRows.Count
        $riderRows+=$q
    }
    $source.data.index=8;$source.data.elapsedMs=13600
    $source.atMs=14600;$source.tick=1460;$source.sequence=1+$driverRows.Count
    $finish.atMs=14600;$finish.tick=1460;$finish.sequence=2+$driverRows.Count
    $end.atMs=14680;$end.tick=1468;$end.sequence=1+$riderRows.Count
    $end.data.sequence=18;$end.data.session.checkpoint=17;$end.data.session.finish=18;$end.data.session.updates=16
    $driverRows+=$source,$finish
    $riderRows+=$end
    $expired=$end.Clone()
    $expired.data=$end.data.Clone()
    $expired.sequence++
    $expired.tick+=500
    $expired.atMs+=5000
    $expired.data.caption=$expired.data.member=$false
    $expired.data.sequence=$expired.data.notice=$null
    $expired.data.session=@{count=3;home=16;generation=1;counted=$false;banner=@{
        retained=$true;sequence=18;paints=223;ms=4860;maxGapMs=130}}
    Assert-Trail (Test-TrailRetention $end.data $expired.data) 'session count survives rendered notice'
    $json=$expired.data|ConvertTo-Json -Depth 9 -Compress
    foreach ($edit in @({$p.watching=$false},{$p.seat=2},{$p.caption=$true},{$p.truck++},{$p.generation++},
        {$p.notice=$end.data.notice},{$p.mode='Walking'},{$s.home++},{$s.generation++},{$s.count++},
        {$s.counted=$true},{$s.banner=$null},{$b.retained='true'},{$b.retained=$false},{$b.sequence=17},
        {$b.paints=19},{$b.paints='233'},{$b.ms=3499},{$b.ms=5001},{$b.maxGapMs=10},{$b.maxGapMs=501})) {
        $p=$json|ConvertFrom-Json -AsHashtable
        $s=$p.session
        $b=$s.banner
        & $edit
        Assert-Trail (!(Test-TrailRetention $end.data $p)) $edit
    }
    $riderRows+=$expired
    # Eight markers with an initial activation and six driven crossings.
    # The first real crossing is less than 2 s after that activation.
    # A timestamp match alone can credit the wrong marker.
    $copy=@{driver=$driverRows;rider=$riderRows}|ConvertTo-Json -Depth 12|ConvertFrom-Json -AsHashtable
    $signals=@($copy.driver|Where-Object action -ceq 'source')
    $callbacks=@($copy.driver|Where-Object action -ceq 'checkpoint')
    $notices=@($copy.rider|Where-Object { $_.action -ceq 'panel' -and $_.data.notice })
    foreach ($item in $signals+$callbacks) { $item.data.count=8 }
    foreach ($item in $notices) { $item.data.notice.count=8 }
    $copy.driver[-1].data.count=8
    $proof=Measure-PassengerFinish $signals $notices $callbacks[1..6] $copy.driver[-1] $copy.rider -FullCourse
    Assert-Trail ($proof.matchedCheckpoints -eq 6) 'first activation precedes six separately driven markers'
    foreach ($falseMatch in 0,1) {
        $callbacks[0].tick+=$falseMatch
        $denied=$false
        try { $null=Measure-PassengerFinish $signals $notices $callbacks[0,2,3,4,5,6] $copy.driver[-1] $copy.rider -FullCourse }
        catch { $denied=$_.Exception.Message -like '*independent stock checkpoint*' }
        Assert-Trail $denied 'an early callback must not replace a missed driven marker'
    }
    [IO.File]::WriteAllText("$Dir/trailfinish",$Driver)
    try {
        foreach ($remove in $false,$true) {
            if ($remove) {$driverRows[8].action='activate'}
            [IO.File]::WriteAllLines("$Dir/$Driver.trail.ndjson",[string[]]@($driverRows|ForEach-Object {$_|ConvertTo-Json -Compress -Depth 10}))
            [IO.File]::WriteAllLines("$Dir/$Rider.trail.ndjson",[string[]]@($riderRows|ForEach-Object {$_|ConvertTo-Json -Compress -Depth 10}))
            try { $proof=Read-ChallengeTrial -Dir $Dir -Driver $Driver -Trail 84 -SessionFinish }
            catch { if (!$remove -or $_.Exception.Message -notlike '*independent stock checkpoint*') { throw }
                Assert-Trail $true 'reject missing native checkpoint';continue }
            Assert-Trail (!$remove -and $proof.session.matchedCheckpoints -eq 7 -and
                $proof.session.banner.ms -eq 4860) 'distinct interior checkpoints and retained session count'
            $missing=$false
            [IO.File]::WriteAllLines("$Dir/$Rider.trail.ndjson",[string[]]@($riderRows[0..($riderRows.Count-2)]|
                ForEach-Object {$_|ConvertTo-Json -Compress -Depth 10}))
            try {$null=Read-ChallengeTrial -Dir $Dir -Driver $Driver -Trail 84 -SessionFinish}
            catch {$missing=$_.Exception.Message -like '*sustained passenger banner*'}
            Assert-Trail $missing 'missing banner is not a full receipt'
        }
    } finally { [IO.File]::Delete("$Dir/trailfinish") }
}
function Test-GateActivation($Events,$Driver,$Rider) {
    # Real gate order. The first heartbeat reports activation of the
    # destination before the driver moves to that checkpoint.
    $d=$Events[$Driver]
    $p=$Events[$Rider]
    $activate=$d[3].Clone();$activate.action='activate'
    $activate.data=$activate.data.Clone();$activate.data.active=$true;$activate.data.index0=1
    $d[5].tick=199;$d[5].atMs=1990;$d[5].data.elapsedMs=1012
    $p[2].tick=205;$p[2].atMs=2050;$p[2].data.notice.elapsedMs=1012
    $check=$d[4];$check.tick=1300;$check.atMs=13000
    $next=$d[5].Clone();$next.data=$next.data.Clone()
    $next.tick=1300;$next.atMs=13000;$next.data.index=3;$next.data.elapsedMs=12000
    $seen=$p[2].Clone();$seen.tick=1308;$seen.atMs=13080;$seen.sequence=4
    $seen.data=$seen.data.Clone();$seen.data.sequence=24;$seen.data.notice=$next.data.Clone()
    $Events[$Driver]=@($d[0],$d[2],$d[3],$activate,$d[1],$d[5],$check,$next)
    $Events[$Rider]+=$seen
    $i=0;foreach ($row in $Events[$Driver]) {$row.sequence=++$i}
    $proof=Measure-TrailCheckpoint $Events $Driver 84
    Assert-Trail ($proof.index -eq 3 -and $proof.elapsedMs -eq 12000) 'separate activation and physical checkpoint'
    $saved=$Events|ConvertTo-Json -Depth 12
    # Live ChallengeTrail rotated the trigger and fired OnReached again,
    # with no mission checkpoint call. Recreate the order without GIS data.
    $q=$saved|ConvertFrom-Json -AsHashtable
    $d=$q[$Driver]
    $a=$d[6]
    $a.action='activate';$a.tick=1220;$a.atMs=12200
    $a.data+=@{index0=2;active=$true;inside=$true;objectiveActive=$true;overlap=1}
    $hit=$a.Clone();$hit.sequence++;$hit.atMs++;$hit.action='reached';$hit.data=$a.data.Clone()
    $hit.data.crossing=@{leg=1;attempt=4;gap=5.34;previous=44.3;radius=5}
    $d[7].sequence++
    $q[$Driver]=@($d[0..6]) + @($hit,$d[7])
    $trace=$q|ConvertTo-Json -Depth 12
    $proof=Measure-TrailCheckpoint $q $Driver 84
    Assert-Trail ($proof.index -eq 3 -and $proof.elapsedMs -eq 12000) 'stock activation and driven trigger contact'
    foreach ($edit in @({$d[6].tick--},{$d[6].action='reset'},{$d[7].action='activate'},{$d[6].pid++},
        {$d[6].data.active=$false},{$d[7].data.initialized=$false},{$d[6].data.overlap=0},
        {$d[6].data.inside='true'},{$d[7].data.inside=$false},{$d[7].data.objectiveActive=$false},
        {$d[6].data.index0=1},{$d[7].data.index0=3},{$d[6].data.trail++},{$d[7].data.count++},
        {$d[7].data.crossing=$null},{$c.gap=8.01},{$c.gap='5'},{$c.gap=-1},{$c.radius=12},
        {$c.previous=7},{$c.attempt++},{$c.leg=2},{$d[6].tick=$d[7].tick=$d[5].tick},
        {$d[8].data.truck++},{$d[8].atMs=14202},{$d[8].data.index=4},{$p[3].data.member=$false})) {
        $q=$trace|ConvertFrom-Json -AsHashtable
        $d=$q[$Driver];$p=$q[$Rider];$c=$d[7].data.crossing
        & $edit
        $denied=$false
        try {$null=Measure-TrailCheckpoint $q $Driver 84} catch {$denied=$true}
        Assert-Trail $denied $edit
    }
    foreach ($edit in @({$d[3].data.active=$false},{$d[3].data.index0=2},{$d[3].data.count=12},
        {$d[3].tick++},{$d[4].tick++},{$d[5].data.generation++},{$p[2].data.member=$false},
        {$d[5].atMs=3010},{$d[6].atMs=10000},{$d[6].action='activate'},{$d[7].data.index=2},
        {$d[6].tick=$d[5].tick},{$d[7].data.index=4;$p[3].data.notice.index=4},
        {$d[7].action='reset'},{$p[3].data.notice.index=2},{$p[3].action='watch'})) {
        $q=$saved|ConvertFrom-Json -AsHashtable
        $d=$q[$Driver];$p=$q[$Rider]
        & $edit
        $denied=$false
        try {$null=Measure-TrailCheckpoint $q $Driver 84} catch {$denied=$true}
        Assert-Trail $denied $edit
    }
}
function Test-TrailRole($Driver,$Rider) {
    $run=[guid]::NewGuid().ToString('N')
    $dir=Join-Path ([IO.Path]::GetTempPath()) $run
    $null=[IO.Directory]::CreateDirectory($dir)
    $pair=@{}
    $events=@{}
    $pt=@{x=3;y=10;z=42}
    foreach ($role in 'Host','Guest') {
        $pilot=$role -ceq $Driver
        $id=if ($pilot) {2} else {3}
        $entry=@{trail=84;ready=$true;initialized=$true;enabled=$true;trigger=$true;live=$true;
            inside=$false;active=$false;count=9;radius=3;gate=$pt;route=@($pt);gap=43;right=3;forward=42}
        $pair[$role]=@{run=$run;pid=10+$id;me=$id;both=$true;crew=$true;area='R1A1_Valley';
            mode=if ($pilot){'Driving'}else{'Riding'};current=15;trail=@{truck=15;generation=1;seat=[int](!$pilot)
            watching=$true;survey=@{nearest=84;entries=@($entry)}}}
        $events[$role]=@()
        function Add-TrailRow($Tick,$Action,$Data) {
            $events[$role]+=@{run=$run;pid=10+$id;role=$role;me=$id;sequence=$events[$role].Count+1;
                atMs=$Tick*10;tick=$Tick;action=$Action;data=$Data}
        }
        Add-TrailRow 1 watch $null
        $start=@{truck=15;generation=1;trail=84;driver=2;attempt=4;index=1;count=9;elapsedMs=0;step='Start'}
        $next=$start.Clone();$next.index=2;$next.elapsedMs=2000;$next.step='Waypoint'
        if ($pilot) {
            $native=@{trail=84;initialized=$true;count=9}
            Add-TrailRow 100 reached $native
            Add-TrailRow 100 source $start
            Add-TrailRow 100 start $native
            Add-TrailRow 300 checkpoint $native
            Add-TrailRow 300 source $next
        } else {
            $live=@{member=$true;watching=$true;caption=$true;mode='Riding';seat=1;truck=15;
                generation=1;snapshot=$false;sequence=10;notice=$start}
            Add-TrailRow 108 panel $live
            $second=$live.Clone();$second.sequence=12;$second.notice=$next
            Add-TrailRow 308 panel $second
        }
    }
    $all=@{events=$events;pair=$pair}|ConvertTo-Json -Compress -Depth 12
    try {
        [IO.File]::WriteAllText("$dir/after.json",'{"armed":false}')
        [IO.File]::WriteAllText("$dir/mode.txt",'Controls')
        [IO.File]::WriteAllText("$dir/stop",'')
        foreach ($role in 'Host','Guest') {
            $rows=[string[]]@($events[$role]|ForEach-Object {$_|ConvertTo-Json -Compress -Depth 10})
            [IO.File]::WriteAllLines("$dir/$role.trail.ndjson",$rows)
        }
        $proof=Read-ChallengeTrial -Dir $dir -Driver $Driver -Trail 84 -Checkpoint
        Assert-Trail ($proof.status -ceq 'PASS' -and $proof.index -eq 2 -and $proof.credit -ceq 'UNVERIFIED') 'live checkpoint'
        Test-GateActivation ($all|ConvertFrom-Json -AsHashtable).events $Driver $Rider
        Test-PassengerSession $dir $events $Driver $Rider
        $course=Get-PairedTrailCourse $pair $Driver
        Assert-Trail ($course.trail -eq 84 -and $course.credit -ceq 'UNVERIFIED') 'matched real gates'
        $course.waypoints=@(0..8|ForEach-Object {@{x=3+58*$_;y=10;z=42}})
        foreach ($v in $pair.Values) {
            $v.trail.survey.entries[0].axis=1
            $v.trail.survey.entries[0].route=$course.waypoints
        }
        Assert-Trail (Test-TrailItinerary $pair $course) 'paired full geometry'
        foreach ($edit in @({$g.axis=0},{$g.route=$g.route[0..7]},{$g.route[4].x++},{$g.active=$true},
            {$g.inside=$true},{$g.route[8].z+=160})) {
            $change=$pair | ConvertTo-Json -Depth 11 | ConvertFrom-Json -AsHashtable
            $g=$change[$Rider].trail.survey.entries[0]
            & $edit
            Assert-Trail (!(Test-TrailItinerary $change $course)) $edit
        }
        foreach ($view in $pair.Values) { $view.state='StateGame';$view.paused=$false }
        $pair[$Driver].trail.pilot=@{released=$true;reason='';held=0;edges=88;
            course=@{start=$true;second=$true;checkpoint=$true;stage='Stopped';attempt=4;id=84;index=1;issue='';
                reached=$true;started=$true;firstMarker=4.25;firstIndex=2}}
        $pair[$Rider].trail=@{member=$true;watching=$true;seat=1;truck=15;generation=1;caption=$true;
            first=4;firstSequence=10;firstIndex=1;checkpoint=12;notice=$next;snapshot=$false}
        $players=@{};$players[$Driver]=2;$players[$Rider]=3
        Assert-Trail (Test-TrailReceipt $pair $course $players) 'paired drive'
        $saved=$pair|ConvertTo-Json -Depth 12
        $initial=@{}
        $initial[$Rider]=@{trail=@{session=@{count=0;home=16;generation=2}}}
        Assert-Trail (!(Test-TrailFinishReceipt $pair $course $players $initial)) 'checkpoint cannot finish a route'
        $complete=$saved|ConvertFrom-Json -AsHashtable
        $c=$complete[$Driver].trail.pilot.course
        $c.full=$true;$c.terminal=$true;$c.leg=8;$c.confirmed=7;$c.latest=9
        $r=$complete[$Rider].trail
        $r.checkpoint=21;$r.sequence=22;$r.notice.step='Finish';$r.notice.index=9
        $r.session=@{count=1;counted=$true;seat=1;player=3;home=16;generation=2;origin=10;first=10
            updates=84;checkpoint=21;finish=22;peakGapMs=1040}
        Assert-Trail (Test-TrailFinishReceipt $complete $course $players $initial) 'fresh whole-course finish'
        $whole=$complete|ConvertTo-Json -Depth 12
        Assert-Trail (!(Test-TrailFinishReceipt $complete $course $players $initial -Crawl)) 'no borrowed crawl'
        $measured=@{active=$false;authority=$true;driver=2;truck=15;generation=1;begun=1;completed=1
            samples=240;clear=240;minimumLoaded=3;peakRoll=24.73;peakPitch=12;peakSpeed=2.52;peakDrift=.43
            gas=43;input=32;failure='';rising=0;peakRise=0;blocked='';metres=59}
        $pass=$whole|ConvertFrom-Json -AsHashtable
        $pass[$Driver].trail.pilot.course.crawl=$measured
        Assert-Trail (Test-TrailFinishReceipt $pass $course $players $initial -Crawl) 'observed separately gated crawl'
        Assert-Trail (!(Test-TrailFinishReceipt $pass $course $players $initial)) 'cannot claim ordinary route'
        $measured.rising=6;$measured.peakRise=.25
        Assert-Trail (Test-TrailFinishReceipt $pass $course $players $initial -Crawl) 'verified dry ramp checks'
        foreach ($key in $measured.Keys) {
            $part=$measured.Clone()
            $part.Remove($key)
            Assert-Trail (!(Test-TrailCrawlReceipt $part $course $players)) "missing $key"
        }
        foreach ($edit in @({$b.active=$true},{$b.authority='true'},{$b.authority=$false},{$b.generation++},
            {$b.driver=3},{$b.truck++},{$b.clear--},{$b.begun=2},{$b.completed=0},{$b.begun=$b.completed=9},
            {$b.input=0},{$b.gas=241},{$b.input=44},{$b.minimumLoaded=2},{$b.peakRoll='1'},{$b.peakPitch=-1},
            {$b.peakRoll=0},{$b.peakRoll=25.01},{$b.peakPitch=25.1},{$b.peakSpeed=.1},{$b.peakSpeed=3.51},
            {$b.peakSpeed=[double]::NaN},{$b.peakDrift=1.21},{$b.failure='CrawlSource'},
            {$b.blocked='Grade'},{$b.rising=0},{$b.rising=721},{$b.peakRise=0},{$b.peakRise=.74},
            {$b.metres=0},{$b.metres=201})) {
            $b=$measured.Clone()
            & $edit
            Assert-Trail (!(Test-TrailCrawlReceipt $b $course $players)) $edit
        }
        foreach ($edit in @({$c.full=$false},{$c.terminal=$false},{$c.leg=7},{$c.confirmed=6},{$c.latest=8},
            {$c.issue='MissedGate'},{$c.stage='Survey'},{$c.attempt=6},{$r.notice.step='Waypoint'},
            {$r.sequence=21},{$s.counted='true'},{$s.count=0},{$s.count=2},{$s.home=15},{$s.player=2},
            {$s.seat=2},{$s.generation=1},{$s.first=7},{$s.origin=4},{$s.checkpoint=10},{$s.finish=12},
            {$s.updates=8},{$s.peakGapMs=3501},{$fresh[$Driver].trail.pilot.held=1})) {
            $fresh=$whole|ConvertFrom-Json -AsHashtable
            $c=$fresh[$Driver].trail.pilot.course
            $r=$fresh[$Rider].trail;$s=$r.session
            & $edit
            Assert-Trail (!(Test-TrailFinishReceipt $fresh $course $players $initial)) $edit
        }
        foreach ($edit in @({$pilot.released=$false},{$pilot.held=1},{$pilot.edges=0},{$pilot.reason='NoProgress'},
            {$pilot.course.issue='Unloaded'},{$pilot.course.start=$false},{$pilot.course.second=$false},
            {$pilot.course.reached='true'},{$pilot.course.reached=$false},{$pilot.course.started=$false},
            {$pilot.course.firstMarker=$null},{$pilot.course.firstMarker='4'},{$pilot.course.firstMarker=-1},
            {$pilot.course.firstMarker=6.01},{$pilot.course.firstIndex=1},{$pilot.course.firstIndex=3},
            {$pilot.course.checkpoint=$false},{$pilot.course.attempt=5},{$r.firstSequence=0},{$r.checkpoint=10},
            {$r.member=$false},{$r.snapshot=$true},{$r.notice.trail=87},{$r.notice.driver=3},{$r.notice.index=1},
            {$r.notice.generation=4},{$r.seat=2},{$fresh[$Driver].paused=$true},{$fresh[$Rider].mode='Walking'})) {
            $fresh=$saved|ConvertFrom-Json -AsHashtable
            $pilot=$fresh[$Driver].trail.pilot;$r=$fresh[$Rider].trail
            & $edit
            Assert-Trail (!(Test-TrailReceipt $fresh $course $players)) $edit
        }
        foreach ($edit in @({$d[3].action='reset'},{$d[1].action='inactive'},{$d[4].action='activate'},
            {$d[4].data.trail=85},{$d[2].data.driver=3},{$d[5].data.index=1},{$d[5].data.attempt=5},
            {$p[2].data.member=$false},{$p[1].data.snapshot=$true},{$p[2].data.caption=$false},
            {$p[1].data.mode='Walking'},{$p[1].data.seat=0},{$p[2].data.seat=2},{$p[2].data.sequence=10},
            {$p[1].data.notice.driver='2'},{$p[2].data.notice.index=3},{$p[2].me=4},{$p[1].atMs=8100})) {
            $q=$all|ConvertFrom-Json -AsHashtable
            $d=$q.events[$Driver];$p=$q.events[$Rider]
            & $edit
            $denied=$false
            try {$null=Measure-TrailCheckpoint $q.events $Driver 84} catch {$denied=$true}
            Assert-Trail $denied $edit
        }
        foreach ($edit in @({$g.radius=0},{$g.trigger=$false},{$g.active=$true},{$g.live=$false},
            {$g.trail=100},{$g.route[0].x=9},{$g.gate.y=12},{$g.count=0})) {
            $q=$all|ConvertFrom-Json -AsHashtable
            $g=$q.pair[$Rider].trail.survey.entries[0]
            & $edit
            $denied=$false
            try {$null=Get-PairedTrailCourse $q.pair $Driver} catch {$denied=$true}
            Assert-Trail $denied $edit
        }
    } finally {
        foreach ($name in 'after.json','mode.txt','stop','Host.trail.ndjson','Guest.trail.ndjson') {
            [IO.File]::Delete("$dir/$name")
        }
        [IO.Directory]::Delete($dir)
    }
}
function Test-TrailReadRace {
    . "$PSScriptRoot/../Monitor.ps1"
    $run=[guid]::NewGuid().ToString('N')
    $dir=Join-Path ([IO.Path]::GetTempPath()) $run
    $null=[IO.Directory]::CreateDirectory($dir)
    $course=@{driver='Host';other='Guest';truck=15;generation=1}
    $players=@{Host=2;Guest=3}
    $watch=@{waits=0;restoreAt=1}
    function Write-TestPair {
        foreach ($role in 'Host','Guest') {
            $driver=$role -eq 'Host'
            $row=@{run=$run;pid=1000+$players[$role];me=$players[$role];atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                tick=1+$watch.waits;host=$driver;server=$driver;gameMode=if ($driver){'Host'}else{'Client'}
                running=$true;spawned=$true;inField=$true;both=$true;crew=$true;motor=$true;samples=30;state='StateGame'
                area='R1A1_Valley';trucks=2;actors=2;hud=$true;mode=if ($driver){'Driving'}else{'Riding'}
                current=15;paused=$false;trail=@{seat=[int](!$driver);truck=15;generation=1;watching=$true}}
            [IO.File]::WriteAllText("$dir/$role.pid",[string]$row.pid)
            [IO.File]::WriteAllText("$dir/$role.json",($row|ConvertTo-Json -Depth 6 -Compress))
        }
    }
    # Release a real file lock or replace a missing snapshot at an exact retry.
    function Start-Sleep([int]$Milliseconds) {
        Assert-Trail ($Milliseconds -eq 10) 'bounded retry'
        $watch.waits++
        if ($watch.waits -eq $watch.restoreAt) {
            if ($watch.stream) {$watch.stream.Dispose()}
            Write-TestPair
            if ($watch.swap) {
                $changed=[IO.File]::ReadAllText("$dir/Host.json")|ConvertFrom-Json -AsHashtable
                $changed.trail.seat=1
                [IO.File]::WriteAllText("$dir/Host.json",($changed|ConvertTo-Json -Depth 6 -Compress))
            }
        }
    }
    try {
        Write-TestPair
        $watch.stream=[IO.File]::Open("$dir/Guest.json",'Open','Read','None')
        Assert-Trail (!(Get-FieldPair $dir) -and $watch.waits -eq 0) 'other routes do not retry'
        $p=Get-TrailPair $dir $course $players
        Assert-Trail ($watch.waits -eq 1 -and $p.Host.tick -eq 2 -and $p.Guest.tick -eq 2) 'discard stale first half'
        $watch.waits=0;$watch.restoreAt=2
        [IO.File]::Delete("$dir/Host.json")
        $p=Get-TrailPair $dir $course $players
        Assert-Trail ($watch.waits -eq 2 -and $p.Host.tick -eq 3 -and $p.Guest.tick -eq 3) 'last permitted retry'
        $watch.waits=0;$watch.restoreAt=1;$watch.swap=$true
        [IO.File]::Delete("$dir/Guest.json")
        $denied=$false
        try {$null=Get-TrailPair $dir $course $players} catch {$denied=$_.Exception.Message -ceq 'Lost paired seats on trail.'}
        Assert-Trail ($denied -and $watch.waits -eq 1) 'seat changed on first client during second client replacement'
        $watch.restoreAt=0
        foreach ($edit in @({$g.pid++},{$g.run='other'},{$g.paused=$true},{$g.trail.seat=0},{$g.trail.generation++},
            {$g.me=4},{$g.atMs-=1150},{$g.state='Paused'}, {[IO.File]::Delete("$dir/Guest.pid")},
            {$case.json='{bad'},{$case.missing=$true},{[IO.File]::WriteAllText("$dir/stop",'')})) {
            $watch.waits=0
            Write-TestPair
            $case=@{}
            $g=[IO.File]::ReadAllText("$dir/Guest.json")|ConvertFrom-Json -AsHashtable
            & $edit
            if ($case.missing) {[IO.File]::Delete("$dir/Guest.json")}
            else {[IO.File]::WriteAllText("$dir/Guest.json",($case.json ?? ($g|ConvertTo-Json -Depth 6 -Compress)))}
            $denied=$false
            try {$null=Get-TrailPair $dir $course $players} catch {$denied=$true}
            Assert-Trail ($denied -and $watch.waits -eq (2*[int]$case.missing)) $edit
        }
    } finally {
        if ($watch.stream) {$watch.stream.Dispose()}
        foreach ($name in 'stop','Host.pid','Guest.pid','Host.json','Guest.json') {[IO.File]::Delete("$dir/$name")}
        [IO.Directory]::Delete($dir)
    }
}
Test-TrailReadRace
Test-TrailRole Host Guest
Test-TrailRole Guest Host
if (!('HillCrew.Local.TrailRoadTests' -as [type])) {
    Add-Type -Path "$PSScriptRoot/TrailRoad.cs","$PSScriptRoot/TrailLegs.cs","$PSScriptRoot/TrailRoadTests.cs",
        "$PSScriptRoot/TrailAtlas.cs","$PSScriptRoot/TrailAtlasTests.cs",
        "$PSScriptRoot/TrailCrawl.cs","$PSScriptRoot/TrailForecast.cs","$PSScriptRoot/TrailSurfaces.cs","$PSScriptRoot/TrailCrawlTests.cs"
}
$script:passed+=[HillCrew.Local.TrailRoadTests]::Check()
$script:passed+=[HillCrew.Local.TrailAtlasTests]::Check()
$script:passed+=[HillCrew.Local.TrailCrawlTests]::Check()
"PASS $script:passed synthetic challenge survey, checkpoint and session-finish checks"
