#Requires -Version 7.2
# Supervised route logic against disposable marker files and synthetic field
# samples. No launch, network, stock objects, timer delays or device access.
$ErrorActionPreference='Stop'
$proof="$PSScriptRoot/../../live/Local/Proof"
. "$proof/../Monitor.ps1"
. "$proof/Exercise.ps1"
. "$proof/Rescue.ps1"
. "$proof/Controls.ps1"

function Assert-Controls([bool]$Ok,[string]$Case) {
    if (!$Ok) { throw "Failed Controls check $Case." }
    $script:count++
}

function Initialize-ControlFixture($Driver='Host',$Fault='') {
    $walker=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $script:sim=@{
        driver=$Driver; walker=$walker; mode='Driving'; hood=$true; eye=$true
        run=[guid]::NewGuid().ToString('N'); time=10000; tick=200; events=@(); saved=@(); fault=$Fault
        Host=@{owner=7;truck=301;generation=9}; Guest=@{owner=11;truck=522;generation=15}
    }
    $script:fixture=Join-Path $root $sim.run
    [void][IO.Directory]::CreateDirectory($fixture)
    foreach ($name in 'mode.txt','watch','live') { [IO.File]::WriteAllText("$fixture/$name",'Controls') }
}

function New-ControlBody([int]$Owner,[bool]$Seated,[double]$Z=100,[double]$Height=0) {
    @{owner=$Owner; x=12; y=8.925+$Height; z=$Z; seated=$Seated; carrying=$false
        mesh=$true; drawnLayer=$true; supported=$true; visible=$false; outsideFrame=$true}
}

function New-ControlFrame([string]$Role) {
    $actor=$sim[$Role]
    $mode=if ($Role -eq $sim.walker) { $sim.mode } else { 'Driving' }
    $truck=if ($mode -eq 'Riding') { $sim[$sim.driver] } else { $actor }
    $seat=if ($mode -eq 'Riding') { 1 } elseif ($mode -eq 'Driving') { 0 } else { -1 }
    $hood=$seat -ge 0 -and ($Role -eq $sim.driver -or $sim.hood)
    $native=if ($hood -and $seat -eq 0) { 'Hood' } else { 'Orbit' }
    $frame=@{
        run=$sim.run; me=$actor.owner; pid=6000+$actor.owner; tick=$sim.tick; atMs=$sim.time; samples=$sim.tick
        mode=$mode; current=$truck.truck; paused=$false; state='StateGame'; both=$true; crew=$true
        view=@{mode=$mode; seat=$seat; truck=$truck.truck; generation=$truck.generation; hood=$hood
            selected=$native; live=$native; first=$seat -eq -1 -and $sim.eye}
        tools=@{active=$false}; people=@(); cars=@()
        offer=@{kind='Exit';truck=$truck.truck;generation=$truck.generation;seat=$seat;prompt='E   get out'}
    }
    foreach ($side in 'Host','Guest') {
        $owner=$sim[$side]
        $frame.cars+=@{id=$owner.truck; owner=$owner.owner; x=$owner.owner; y=8; z=100; speed=0
            local=$side -eq $Role; cable=@{generation=$owner.generation}}
        $frame.people+=New-ControlBody $owner.owner ($side -eq $sim.driver -or $sim.mode -ne 'Walking')
    }
    if ($mode -eq 'Walking') {
        $frame.motion=@{owner=$actor.owner;truck=$actor.truck;firstPerson=$sim.eye;grounded=$true;airborne=$false
            upperHidden=$sim.eye;upperVisible=!$sim.eye;gloveEnabled=$true;speed=0;carrying=$false;x=12;y=8;z=100
            input=@{x=0;z=0;sprint=$false;jump=$false}}
    }
    return $frame
}

function Get-FieldPair($Dir,$ToolUser) {
    $sim.time+=1000
    $sim.tick+=20
    return @{Host=New-ControlFrame Host;Guest=New-ControlFrame Guest}
}

# FieldProof emits a compact record without the complete truck and view
# inventory. Use a 50 ms sampling interval and 100 ms of remote presentation lag.
function New-ControlTracks($Pair) {
    $walker=$Pair[$sim.walker]
    $driver=$Pair[$sim.driver]
    $local=@()
    $remote=@()
    $z=100.0
    for ($i=0;$i -lt 71;$i++) {
        $sprint=$i -in 18..26
        $jump=$i -in 36..61
        $forward=$sprint -or $i -in 5..11
        $speed=if ($sprint) { 5.4 } elseif ($forward) { 2.15 } else { 0 }
        $z+=$speed*.05
        $t=[math]::Max(0.0,($i-35)*.05)
        $lift=[math]::Max(0.0,(5.6*$t-9*$t*$t))
        $common=@{run=$walker.run;state='StateGame';tick=$walker.tick+$i+1;atMs=$walker.atMs+50*($i+1)
            crew=$true;both=$true;paused=$false}
        $m=@{owner=$walker.me;truck=$walker.motion.truck;x=12;z=$z;y=8+$lift;frame=300+3*$i;time=5+.05*$i
            speed=$speed;bodyYaw=0;viewYaw=0;cameraYaw=0;handError=0;poseError=0;carrying=$false
            firstPerson=$true;upperHidden=$true;upperVisible=$false;gloveEnabled=$true
            grounded=$lift -eq 0;airborne=$lift -gt 0;input=@{x=0;z=[int]$forward;sprint=$sprint;jump=$jump}}
        $hips=New-ControlBody $walker.me $false $z $lift
        $parked=New-ControlBody $driver.me $true
        $local+=$common+@{me=$walker.me;pid=$walker.pid;mode='Walking';motion=$m;people=@($hips,$parked)}
        $delay=$local[[math]::Max(0,$i-2)].people[0].Clone()
        $remote+=$common+@{me=$driver.me;pid=$driver.pid;mode='Driving';motion=$null;people=@($parked,$delay)}
    }
    return @{$sim.walker=$local;$sim.driver=$remote}
}

function Save-RescueCheckpoint($Dir,$Stage,$Pair) {
    $sim.saved+=$Stage
    if ($Stage -eq 'controls-error') { $sim.error=$Pair }
}
function Invoke-FieldSurvey($Dir) {
    $sim.events+='survey'
    $result=@{Host=$sim.Host.Clone();Guest=$sim.Guest.Clone()}
    if ($sim.fault -eq 'survey') { $result.Guest.owner++ }
    return $result
}
function Wait-FieldFact($Dir,$Name,$Accept) {
    $s=Get-FieldPair $Dir
    $v=$s[$sim.walker]
    switch ($sim.fault) {
        'generation' { $v.view.generation++ }
        'camera' { if (!$sim.hood) { $v.view.live='Hood' } }
        'exit' { $v.offer.seat=1 }
        'prompt' { $v.offer.prompt='E   take hook' }
        'oldDoor' { $v.offer.generation++ }
        'glove' { if ($v.motion) { $v.motion.gloveEnabled=$false } }
        'step' { if ($v.motion) { $v.motion.input.z=1 } }
        'hidden' { if (!$sim.eye) { $v.motion.Remove('upperVisible') } }
        'moved' { if ($v.motion) { $s.Host.cars[0].x+=2 } }
        'stale' { if ($Name -eq 'both drivers restored') { $s.Host.tick=1 } }
        'identity' { if ($Name -eq 'both drivers restored') { $s.Guest.pid++ } }
        'restore' { if ($sim.events[-1] -eq 'return') { $v.tools.active=$true } }
    }
    if (!(& $Accept $s)) { throw "Rejected $Name." }
    if ($Name -eq 'ready for the movement sample') {
        $sim.start=$s
        if ($sim.fault -eq 'race') { [IO.File]::WriteAllText("$fixture/Host.track",'sentinel') }
    }
    return $s
}

function Start-Sleep([int]$Milliseconds) {
    if ($Milliseconds -notin 320,480 -or ![IO.File]::Exists("$fixture/Host.track") -or
        ![IO.File]::Exists("$fixture/Guest.track")) { throw 'Unexpected timer or capture state.' }
}
function Send-FieldAction($Dir,$Role,$Action) {
    if ($Dir -ne $fixture -or $Role -ne $sim.walker) { throw 'Wrong scripted input recipient.' }
    $sim.events+=$Action
    switch ($Action) {
        'view' {
            if ($sim.mode -eq 'Walking') { $sim.eye=!$sim.eye } else { $sim.hood=!$sim.hood }
        }
        'return' { $sim.mode='Driving'; $sim.hood=$true }
        'use' { $sim.mode='Walking'; $sim.eye=$true }
        'stride' { if ($sim.fault -eq 'interrupted') { throw 'Synthetic interruption.' } }
        'jump' {
            $tracks=New-ControlTracks $sim.start
            foreach ($side in 'Host','Guest') {
                if (![IO.File]::Exists("$Dir/$side.track")) { throw 'Missing live capture marker.' }
                if ($sim.fault -eq 'lost' -and $side -eq 'Guest') { continue }
                $lines=@($tracks[$side] | ForEach-Object { $_ | ConvertTo-Json -Depth 6 -Compress })
                [IO.File]::WriteAllLines("$Dir/$side.motion.ndjson",[string[]]$lines)
            }
            $sim.time+=3600
            $sim.tick+=80
        }
    }
}
function Invoke-ViewCheck($Run,$Role,$Step) {
    $sim.events+="view-$Step"
    return @{step=$Step; role=$Role}
}
function Start-ViewCheck($Run,$Role,$Step) {
    $sim.events+="start-$Step"
    return @{role=$Role;step=$Step}
}
function Finish-ViewCheck($Request) {
    $sim.events+="finish-$($Request.step)"
    return $Request
}
function Invoke-ViewTrial($Run,$Driver,$Scene) {
    $sim.events+='sight'
    $checks=@(1..8 | ForEach-Object { $sim[$Driver].Clone() })
    if ($sim.fault -eq 'sight') { $checks[0].truck++ }
    return @{driver=$Driver;scene=$Scene;checks=$checks}
}
function Invoke-CabinPassenger($Dir,$Walker,$Driver) {
    $own=$Walker -eq $Driver
    $sim.mode=if ($own) { 'Driving' } else { 'Riding' }
    $sim.events+=$sim.mode
    $seat=[int](!$own)
    if (($own -and $sim.fault -eq 'board') -or (!$own -and $sim.fault -eq 'ride')) { $seat=1-$seat }
    return @{mode=$sim.mode;seat=$seat;truck=$sim[$Driver].truck}
}
function Invoke-CabinHook($Dir,$Walker,$Driver) {
    $sim.events+='hook'
    return @{mode='Walking';truck=$sim[$Driver].truck;pickupCancelled=$sim.fault -ne 'hook'}
}
function Invoke-PickerRoute($Dir,$Walker,$Driver,[switch]$Portable) {
    $sim.events+='picker'
    return @{status='PASS';operator=$Walker;driver=$Driver;truck=$sim[$Driver].truck
        kind=if ($Portable) { 'Portable' } else { 'Tree' };loadedWinch=@{detached=$sim.fault -ne 'picker'}}
}

function Test-ControlReports {
    $walk='view-Driver','view','view','use','view-Eye','stride','sprint','jump','view','view-Follow',
        'start-Walking','step-forward','step-back','step-left','step-right','finish-Walking','view','return'
    $cabin='use','Driving','use','hook','Riding','view','view','sight','use','return'
    foreach ($driver in 'Guest','Host') {
        foreach ($trial in 'Full','Walk','Cabin','Picker') {
            Initialize-ControlFixture $driver
            $own=$trial -eq 'Picker'
            $portable=$driver -eq 'Guest'
            $r=Invoke-FieldControls $fixture $driver $trial -Own:$own -Portable:$portable
            $expected=@('survey')
            $name="$trial with $driver driving"
            Assert-Controls ($r.status -ceq 'PASS' -and $r.online -ceq 'UNRUN' -and $r.driver -eq $driver -and
                $r.walker -eq $sim.walker -and $r.truck -eq $sim[$driver].truck -and
                $r.home -eq $sim[$sim.walker].truck) $name
            if ($trial -in 'Full','Walk') {
                $expected+=$walk
                Assert-Controls ($r.walk.status -eq 'PASS' -and $r.walk.actor -eq $sim.walker -and
                    $r.walk.observer -eq $driver -and $r.walk.motion.samples -eq 71 -and
                    [math]::Abs($r.walk.motion.peer.travelM-3.1825) -lt .001 -and $r.walk.motion.peer.riseM -eq .87 -and
                    $r.walk.motion.jumpHeightM -eq .87 -and $r.walk.turns.step -eq 'Walking' -and
                    'controls-walk' -in $sim.saved) "$name motion"
            } else { Assert-Controls (!$r.Contains('walk')) "$name skips walking" }
            if ($trial -in 'Full','Cabin') {
                $expected+=$cabin
                Assert-Controls ($r.board.truck -eq $r.home -and $r.ride.truck -eq $r.truck -and
                    $r.hook.pickupCancelled -and $r.sight.scene -eq 'Parked' -and
                    'controls-seats' -in $sim.saved) "$name boarding"
            } else { Assert-Controls (!$r.Contains('ride')) "$name skips boarding" }
            if ($trial -in 'Full','Picker') {
                $expected+='use','picker','return'
                $owner=if ($own) { $sim.walker } else { $driver }
                Assert-Controls ($r.winch.driver -eq $owner -and $r.winch.operator -eq $sim.walker -and
                    ($r.winch.kind -eq 'Portable') -eq $portable -and 'controls-winch' -in $sim.saved) "$name picker"
            } else { Assert-Controls (!$r.Contains('winch')) "$name skips picker" }
            Assert-Controls (($expected -join ',') -ceq ($sim.events -join ',') -and
                ![IO.File]::Exists("$fixture/Host.track") -and ![IO.File]::Exists("$fixture/Guest.track")) "$name order"
        }
    }
}

function Test-ControlRefusals {
    foreach ($marker in 'mode.txt','live','watch','stop','other') {
        Initialize-ControlFixture
        if ($marker -eq 'stop') { [IO.File]::WriteAllText("$fixture/stop",'stop') }
        elseif ($marker -eq 'other') { [IO.File]::WriteAllText("$fixture/mode.txt",'Exercise') }
        else { [IO.File]::Delete("$fixture/$marker") }
        $failed=$false
        try { $null=Invoke-FieldControls $fixture Host }
        catch { $failed=$_.Exception.Message -match 'active supervised' }
        Assert-Controls ($failed -and !$sim.events.Count) "requires supervision for $marker"
    }
    foreach ($bad in 'survey','generation','camera','exit','prompt','oldDoor','glove','step','hidden','moved',
        'stale','identity','restore','interrupted','lost','existing','busy','race','board','hook','ride','sight','picker') {
        Initialize-ControlFixture Host $bad
        $trial=if ($bad -eq 'picker') { 'Picker' }
            elseif ($bad -in 'board','hook','ride','sight','stale','identity','restore') { 'Cabin' } else { 'Walk' }
        if ($bad -eq 'existing') { [IO.File]::WriteAllText("$fixture/Guest.motion.ndjson",'sentinel') }
        if ($bad -eq 'busy') { [IO.File]::WriteAllText("$fixture/Host.track",'sentinel') }
        $reason=''
        try { $null=Invoke-FieldControls $fixture Host $trial } catch { $reason=$_.Exception.Message }
        Assert-Controls ($reason -match '^Controls stopped at ' -and $sim.saved[-1] -eq 'controls-error' -and
            $sim.error.result.status -ceq 'UNRUN' -and $sim.error.stage -and
            ![IO.File]::Exists("$fixture/Guest.track") -and [IO.File]::Exists("$fixture/Host.track") -eq ($bad -in 'busy','race')) "reject $bad"
        if ($bad -in 'busy','race') { Assert-Controls ([IO.File]::ReadAllText("$fixture/Host.track") -eq 'sentinel') $bad }
        if ($bad -eq 'existing') { Assert-Controls ([IO.File]::ReadAllText("$fixture/Guest.motion.ndjson") -eq 'sentinel') $bad }
        if ($bad -in 'exit','prompt','oldDoor') { Assert-Controls ('use' -notin $sim.events) "$bad never pressed E" }
    }
}

function Test-PeerRefusals {
    Initialize-ControlFixture Host
    $sim.mode='Walking'
    $start=Get-FieldPair $fixture
    $json=New-ControlTracks $start | ConvertTo-Json -Compress -Depth 9
    # Lower capture cadence and a repeated Fusion tick must still show
    # movement, several rising and falling remote samples and a landing.
    $tracks=$json | ConvertFrom-Json -AsHashtable
    $half=@(for ($i=0;$i -le 70;$i+=2) { $tracks.Host[$i] })
    $half[5].tick=$half[4].tick
    $result=Measure-PeerMotion $start Guest $tracks.Guest $half
    Assert-Controls ($result.samples -eq 36 -and $result.riseM -ge .8) '100 ms peer cadence'
    $invalid=[ordered]@{
        missing={ $remote=$remote[0..12] }
        differentRun={ $remote[17].run='old' }
        wrongPlayer={ $remote[8].me++ }
        replacedEndpoint={ $local[-1].pid++ }
        changedActor={ $local[44].motion.owner++ }
        differentTruck={ $local[0].motion.truck++ }
        detachedBody={ $local[-1].people[0].y+=.5 }
        paused={ $remote[44].paused=$true }
        wrongType={ $remote[44].paused='false' }
        invalidTick={ $remote[52].tick='253' }
        crew={ $remote[35].crew=$false }
        lostMode={ $remote[19].mode='Walking' }
        wrongScene={ $remote[33].state='StateMainMenu' }
        duplicate={ $remote[15].people+=@($remote[15].people[1]) }
        seated={ $remote[15].people[1].seated=$true }
        holding={ $remote[24].people[1].carrying=$true }
        absentMesh={ $remote[24].people[1].Remove('mesh') }
        invalidCoordinate={ $remote[25].people[1].x=[double]::NaN }
        rollback={ $remote[14].tick-=8 }
        duplicateTime={ $remote[14].atMs=$remote[13].atMs }
        gap={ foreach ($i in 14..70) { $remote[$i].atMs+=270 } }
        shiftedCapture={ foreach ($r in $remote) { $r.atMs+=350 } }
        teleport={ foreach ($i in 0..30) { $remote[$i].people[1].z=100 } }
        noJump={ foreach ($r in $remote) { $r.people[1].y=8.925 } }
        spike={ foreach ($r in $remote) { $r.people[1].y=8.925 }; $remote[44].people[1].y+=.8 }
        late={ foreach ($i in 30..70) { $remote[$i].people[1].y+=.4 } }
        sideways={ $remote[46].people[1].x+=1 }
        lostLanding={ $remote[-1].people[1].x+=.5 }
    }
    foreach ($case in $invalid.Keys) {
        $tracks=$json | ConvertFrom-Json -AsHashtable
        $local=$tracks.Guest
        $remote=$tracks.Host
        . $invalid[$case]
        $failed=$false
        try { $null=Measure-PeerMotion $start Guest $local $remote }
        catch { $failed=$true }
        Assert-Controls $failed "reject peer motion $case"
    }
}

$count=0
$base=[IO.Path]::GetFullPath("$PSScriptRoot/../../artifacts")
$root=Join-Path $base ('controls-fixture-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
try {
    Test-ControlReports
    Test-ControlRefusals
    Test-PeerRefusals
    "PASS $count synthetic supervised Controls checks."
} finally {
    $path=Get-Item -LiteralPath $root
    if ($path.Parent.FullName -eq $base -and $path.Name -match '^controls-fixture-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $path.FullName -Recurse -Force
    }
}
