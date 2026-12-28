#Requires -Version 7.2
# Synthetic results only. This test never calls either candidate task.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$revision = 'a'*40
$hash = 'b'*64
$build = @{sourceRevision=$revision; pluginSHA256=$hash; targetSteamBuild='27598189'; offlineAssertions=456}
function New-Suite([string]$Name,[int]$Count) {
    $trial = @{Status='PASS'; Events=$Count; Passed=@(1..$Count | ForEach-Object {"check-$_"})
               Missing=@(); Failed=@(); Problem=''}
    @{Suite=$Name; Status='PASS'; Problem=''; Trials=@($trial)}
}
$lab = @{
    state='PASS'; reason='complete'; build='27598189'; signedIn='UNRUN'; twoPC='UNRUN'
    files=@{'HillCrew.dll'=$hash.ToUpperInvariant()}
    evidence=@((New-Suite Boot 3),(New-Suite Engine 34))
}
$result = Get-CrewCandidateResult $revision $build $lab $hash
if ($result.status -cne 'PASS' -or $result.engine -ne 34 -or $result.boot -ne 3 -or
    $result.signedIn -cne 'UNRUN' -or $result.twoPC -cne 'UNRUN') { throw 'Expected a bounded engine pass.' }

$cases = @(
    { $candidate.sourceRevision = 'd'*40 }
    { $candidate.offlineAssertions = 0 }
    { $candidate.pluginSHA256 = 'c'*64 }
    { $fixture = 'd'*64 }
    { $report.files.'HillCrew.dll' = 'e'*64 }
    { $report.files.Remove('HillCrew.dll') }
    { $report.state = 'UNRUN' }
    { $report.reason = 'timeout' }
    { $report.evidence = @($report.evidence[0]) }
    { $report.evidence[1].Suite = 'Boot' }
    { $report.evidence[1] = New-Suite Engine 26 }
    { $report.evidence[0].Trials[0].Passed = @('only-one') }
    { $report.evidence[1].Trials[0].Passed = @('duplicate') * 34 }
    { $report.evidence[1].Trials[0].Missing = @('engine-complete') }
    { $report.evidence[1].Trials[0].Failed = @('engine-ready') }
    { $report.evidence[0].Trials[0].Events = 2 }
    { $report.evidence[1].Status = 'FAIL' }
)
foreach ($case in $cases) {
    $candidate = $build.Clone()
    $report = $lab | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
    $fixture = $hash
    . $case
    $refused = $false
    try { Get-CrewCandidateResult $revision $candidate $report $fixture | Out-Null }
    catch { $refused = $true }
    if (!$refused) { throw "Unexpected candidate acceptance for $case" }
}
# Two complete engines and a reciprocal pair are mandatory in the default local gate.
. (Join-Path $PSScriptRoot '../../live/Duo/Evidence.ps1')
$shared = @{
    state='PASS'; reason='complete'; suite='Duo'; players=2; build='27598189'
    signedIn='UNRUN'; twoPC='UNRUN'; online='UNRUN'; stockCable='UNRUN'
    files=@{'HillCrew.dll'=$hash.ToUpperInvariant(); 'HillCrew.DuoTests.dll'=('E'*64)}
    evidence=@()
}
foreach ($player in 1,2) {
    foreach ($fixtureReport in @((New-Suite Boot 3),(New-Suite Engine 34))) {
        $fixtureReport.Player=$player
        $shared.evidence+=$fixtureReport
    }
}
$pair=New-Suite Duo $duoChecks.Count
$pair.Trials+=(New-Suite Duo $duoChecks.Count).Trials
$pair.Trials[0].Role='host'
$pair.Trials[1].Role='guest'
foreach ($trial in $pair.Trials) { $trial.Passed=@($duoChecks.Keys) }
$pair.PluginSHA256=$hash.ToUpperInvariant()
$pair.Steps=980
$pair.Packets=537
$pair.Poses=234
$pair.Dropped=101
$shared.evidence+=$pair
$result=Get-CrewCandidateResult $revision $build $shared $hash -Duo
if ($result.players -ne 2 -or $result.duoChecks -ne 120 -or $result.packets -ne 537 -or
    $result.engine -ne 68 -or $result.duo -cne 'PASS' -or $result.online -cne 'UNRUN') {
    throw 'Invalid two-player summary.'
}
$mutations = @(
    { $view.evidence[0].Player=2 }
    { $view.evidence[3].Status='UNRUN' }
    { $view.evidence[4].Problem='transcript-mismatch' }
    { $view.evidence[4].Status='FAIL' }
    { $view.evidence[4].Trials[1].Role='host' }
    { $view.evidence[4].Trials[0].Passed[5]='other' }
    { $view.evidence[4].Trials[1].Passed[0]='other' }
    { $view.evidence[4].Steps=979 }
    { $view.evidence[4].Packets=0 }
    { $view.evidence[4].Poses=0 }
    { $view.evidence[4].Dropped=0 }
    { $view.evidence[4].PluginSHA256='c'*64 }
    { $view.evidence=$view.evidence[0..3] }
    { $view.players=1 }
    { $view.files.Remove('HillCrew.DuoTests.dll') }
    { $view.suite='Engine' }
    { $view.stockCable='PASS' }
    { $view.online='PASS' }
)
foreach ($case in $mutations) {
    $view=$shared | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
    . $case
    $refused=$false
    try { Get-CrewCandidateResult $revision $build $view $hash -Duo | Out-Null }
    catch { $refused=$true }
    if (!$refused) { throw "Unexpected Duo acceptance for $case" }
}
$fieldData=@{
    status='PASS'; revision=$revision; plugin=$hash; loopback=$true; area='R1A1_Valley'
    dynamicBodies=2; crew=$true; input=$true; savesAndMods='unchanged'; cloudCacheChanges=0; screenSettingsRestored=8; screenSettingsVerified=$true
    route=@{ status='PASS'; area='R1A1_Valley'; dynamicBodies=2; directBoarding=$true; passengerCannotDrive=$true
        hookPickupCancel=$true; returnHome=$true; online='UNRUN'; loadedWinch='UNRUN'; walkM=1.5; maxGapM=0.01
        rideM=@{Host=4.8;Guest=4.8};guestDriveM=@{Host=3;Guest=3} }
}
Assert-CrewFieldResult $fieldData $revision $hash
$untouched=$fieldData.Clone()
$untouched.screenSettingsRestored=0
Assert-CrewFieldResult $untouched $revision $hash
Assert-CrewFieldResult ($untouched | ConvertTo-Json -Depth 6 | ConvertFrom-Json) $revision $hash
$badRuns=@(
    { $field.Remove('route') }
    { $field.status='CONNECTED' }
    { $field.status='RECORDED' }
    { $field.plugin='c'*64 }
    { $field.revision='d'*40 }
    { $field.loopback=$false }
    { $field.crew=$false }
    { $field.savesAndMods='changed' }
    { $field.cloudCacheChanges=1 }
    { $field.screenSettingsRestored=-1 }
    { $field.screenSettingsRestored='1' }
    { $field.screenSettingsRestored=$true }
    { $field.screenSettingsRestored=0; $field.Remove('screenSettingsVerified') }
    { $field.screenSettingsVerified=$false }
    { $field.screenSettingsVerified='true' }
    { $field.route.area='Other' }
    { $field.route.walkM=.99 }
    { $field.route.rideM.Guest=0 }
    { $field.route.guestDriveM.Host=0 }
    { $field.route.passengerCannotDrive=$false }
    { $field.route.hookPickupCancel='false' }
    { $field.route.loadedWinch='PASS' }
    { $field.route.online='PASS' }
)
foreach ($case in $badRuns) {
    $field=$fieldData | ConvertTo-Json -Depth 5 | ConvertFrom-Json -AsHashtable
    . $case
    $refused=$false
    try { Assert-CrewFieldResult $field $revision $hash } catch { $refused=$true }
    if (!$refused) { throw "Unexpected field acceptance for $case" }
}
# Match the signed-in run schema without a game or a personal account. A
# connected pair or a moving slack cable must never get credit for recovery.
$valid = $fieldData | ConvertTo-Json -Depth 5 | ConvertFrom-Json -AsHashtable
$valid.Remove('route')
$valid.rescue = @{
    driver='Host'; operator='Guest'; truck=7; cable=1; socket=1; tree='PASS'; online='UNRUN'
    passengerDrive=@{rideM=@{Host=3.0;Guest=3.1}; maxGapM=.01; returned=$true}
    loadedWinch=@{controlDriftM=.001; detached=$true; releaseSamples=@{Host=12; Guest=13}
        reel=@{direction='Pulling';operation=1;activeSamples=9;heldMs=600;transitMs=0;driverSettleMs=140;settleMs=140;settleTicks=7
            peakTension=12000;fromM=7.59;toM=7.24;towardAnchorM=.2}
        payout=@{direction='Extending';operation=2;activeSamples=6;heldMs=600;transitMs=0;driverSettleMs=120;settleMs=120;settleTicks=6
            peakTension=0;fromM=7.24;toM=7.9;towardAnchorM=0}}
}
Assert-CrewRescueResult $valid $revision $hash Host Drive
$anchor = $valid | ConvertTo-Json -Depth 6 | ConvertFrom-Json -AsHashtable
$anchor.rescue.driver='Guest'
$anchor.rescue.operator='Host'
$anchor.rescue.tree='UNRUN'
$anchor.rescue.passengerDrive='UNRUN'
$anchor.rescue.socket=2
$anchor.rescue.loadedWinch.reel.transitMs=382
$anchor.rescue.loadedWinch.reel.settleMs=482
$anchor.rescue.loadedWinch.reel.settleTicks=28
$anchor.rescue.portable=@{owner=3; item=17; anchor=80; place='PASS'; clip='PASS'; cancel='PASS'; repeat='unavailable'}
Assert-CrewRescueResult $anchor $revision $hash Guest Anchor
$badRescues=@(
    { $r.cable='missing' }
    { $r.truck=3.25 }
    { $r.socket=$true }
    { $r.directUse=@{} }
    { $r.operator='Host' }
    { $r.driver='Guest' }
    { $r.online='PASS' }
    { $r.socket=0 }
    { $r.cable=0 }
    { $r.tree='UNRUN' }
    { $r.passengerDrive.returned=$false }
    { $r.passengerDrive.rideM.Guest=.4 }
    { $r.loadedWinch.detached='false' }
    { $r.loadedWinch.releaseSamples.Guest=1 }
    { $r.loadedWinch.releaseSamples.Host=4 }
    { $r.loadedWinch.Remove('releaseSamples') }
    { $r.loadedWinch.reel.heldMs=249 }
    { $r.loadedWinch.reel.transitMs=200 }
    { $r.loadedWinch.reel.settleTicks=26 }
    { $r.loadedWinch.payout.settleMs=401 }
    { $r.loadedWinch.payout.driverSettleMs=[double]::NaN }
    { $r.loadedWinch.reel.peakTension=0 }
    { $r.loadedWinch.reel.towardAnchorM=.01 }
    { $r.loadedWinch.reel.toM=7.58 }
    { $r.loadedWinch.reel.fromM=[double]::NaN }
    { $r.loadedWinch.payout.activeSamples=1 }
    { $r.loadedWinch.payout.direction='Pulling' }
    { $r.loadedWinch.payout.operation=1 }
    { $r.loadedWinch.payout.fromM=7.5 }
    { $r.loadedWinch.payout.toM=7.25 }
    { $r.loadedWinch.controlDriftM=.1 }
)
$badAnchors=@(
    { $r.portable.anchor='80' }
    { $r.portable.owner=1.5 }
    { $r.portable.cancel=$true }
    { $r.directUse=@{clip=@{objectId=81}} }
    { $r.loadedWinch.reel.transitMs=801 }
    { $r.loadedWinch.reel.settleMs=783 }
    { $r.loadedWinch.reel.settleTicks=46 }
    { $r.loadedWinch.reel.driverSettleMs=401 }
    { $r.portable.anchor=0 }
    { $r.portable.cancel='UNRUN' }
    { $r.portable.place='UNRUN' }
    { $r.portable.clip='UNRUN' }
    { $r.portable.repeat='available' }
    { $r.passengerDrive='PASS' }
    { $r.Remove('portable') }
)
foreach ($until in 'Drive','Anchor') {
    $sample,$driver,$errors = if ($until -eq 'Drive') { $valid,'Host',$badRescues } else { $anchor,'Guest',$badAnchors }
    foreach ($case in $errors) {
        $field = $sample | ConvertTo-Json -Depth 6 | ConvertFrom-Json -AsHashtable
        $r = $field.rescue
        . $case
        $refused=$false
        try { Assert-CrewRescueResult $field $revision $hash $driver $until } catch { $refused=$true }
        if (!$refused) { throw "Unexpected $until acceptance for $case" }
    }
}
# Reuse the same loaded-pull evidence. An aimed carry also needs two ordered
# observations of the exact physical hook and tree on the walking client.
$aimed=$valid | ConvertTo-Json -Depth 7 | ConvertFrom-Json -AsHashtable
$aimed.hands=@{samples=240;hook=68;drawing=2;neutral=79;pressedIn=13;pressedOut=8;release=1;squeezes=1;stowed=18
        reeling=11;payingOut=6;stalled=0;peakSagM=.218;peakRiseMm=0;maxRigMm=.05;maxContactMm=.05;maxPinMm=0}
$aimed.rescue.directUse=@{
    pickup=@{step='Pickup';owner=1;kind='TakeHook';type='None';prompt='E   take P1 hook 1';truck=7;socket=1
        generation=2; objectId=0; firstTick=71; lastTick=74; aimError=.35; textured=$true
        picture=('Guest.view.'+('a'*32)+'.png'); trace=('Guest.view.'+('a'*32)+'.ndjson')}
    clip=@{step='Clip';owner=1;kind='Clip';type='Tree';prompt='E   clip tree'; point='Standing'; handM=.981;truck=7;socket=1
        generation=2; objectId=0; firstTick=120; lastTick=128; aimError=.02; textured=$true
        picture=('Guest.view.'+('b'*32)+'.png'); trace=('Guest.view.'+('b'*32)+'.ndjson')}
}
Assert-CrewRescueResult $aimed $revision $hash Host Drive -DirectUse
$badUses=@(
    { $p.generation=$c.generation=2.5 }
    { $c.firstTick=120.4 }
    { $p.objectId=$false }
    { $p.textured=$false }
    { $c.textured=$false }
    { $p.textured=1 }
    { $c.textured='true' }
    { $p.Remove('textured') }
    { $c.Remove('textured') }
    { $c.point='Stump' }
    { $c.handM=1.501 }
    { $c.handM=[double]::NaN }
    { $field.hands.hook=0 }
    { $field.hands.Remove('peakRiseMm') }
    { $field.hands.neutral=0 }
    { $r.Remove('directUse') }
    { $p.kind='Clip' }
    { $c.type='Portable' }
    { $c.objectId=873 }
    { $c.firstTick=$p.lastTick }
    { $p.lastTick=$p.firstTick }
    { $p.generation++ }
    { $p.truck++ }
    { $c.socket++ }
    { $p.aimError=[double]::NaN }
    { $c.aimError=.51 }
    { $p.aimError=$null }
    { $p.prompt='Ctrl+G' }
    { $p.prompt='E   take P1 hook 2' }
    { $p.prompt='E   take Truck 8 hook 1' }
    { $p.prompt='E   take P2 hook 1' }
    { $p.prompt='E   take something hook 1' }
    { $c.owner=2 }
    { $c.prompt='E   take P1 hook 1' }
    { $c.picture=$p.picture; $c.trace=$p.trace }
    { $c.trace=$p.trace }
    { $p.picture=$p.picture.Replace('Guest','Host'); $p.trace=$p.trace.Replace('Guest','Host') }
)
foreach ($case in $badUses) {
    $field=$aimed | ConvertTo-Json -Depth 7 | ConvertFrom-Json -AsHashtable
    $r=$field.rescue; $p=$r.directUse.pickup; $c=$r.directUse.clip
    . $case
    $refused=$false
    try { Assert-CrewRescueResult $field $revision $hash Host Drive -DirectUse } catch { $refused=$true }
    if (!$refused) { throw "Unexpected aimed carry acceptance for $case" }
}
# A direct peer carry must hit the placed network body, not just any
# reachable gold offer. Keep the legacy Anchor and the two tree cases distinct.
$carried=$aimed | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
$carried.rescue.tree='UNRUN'
$carried.rescue.passengerDrive='UNRUN'
$carried.rescue.portable=@{owner=3; item=17; anchor=80; place='PASS'; clip='PASS'; cancel='PASS'
    repeat='unavailable'; preview='cancelled'; reuse='PASS'; sequence=14}
$eye=$carried.rescue.directUse.clip
$eye.prompt='E   clip ground anchor'
$eye.point='Portable'
$eye.type='Portable'
$eye.objectId=80
$eye.end=@{x=5.5;y=1.0;z=-6.75}
$badCarries=@(
    { $r.portable.preview=$true }
    { $r.portable.reuse=$true }
    { $r.portable.sequence=0 }
    { $r.portable.sequence='14' }
    { $p.objectId=80 }
    { $c.objectId=0 }
    { $c.objectId=81 }
    { $c.objectId='80' }
    { $c.type='Tree' }
    { $c.point='Standing' }
    { $c.prompt='E   clip tree' }
    { $c.Remove('end') }
    { $c.end.z=[double]::NaN }
    { $c.end.x=$false }
    { $c.handM=1.501 }
    { $c.textured=$false }
    { $c.firstTick=$p.lastTick }
    { $r.portable.owner=$p.owner }
    { $r.portable.anchor=$r.truck; $c.objectId=$r.truck }
    { $r.portable.anchor=81 }
    { $r.portable.item='17' }
    { $r.portable.cancel='UNRUN' }
    { $r.portable.preview='UNRUN' }
    { $r.portable.place='UNRUN' }
    { $r.portable.repeat='available' }
    { $r.portable.reuse='UNRUN' }
    { $r.loadedWinch.detached=$false }
    { $r.loadedWinch.reel.peakTension=0 }
    { $field.hands.hook=0 }
)
$carryChecks=0
foreach ($driver in 'Host','Guest') {
    $walker=if ($driver -eq 'Host') { 'Guest' } else { 'Host' }
    $example=$carried | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
    $example.rescue.driver=$driver
    $example.rescue.operator=$walker
    foreach ($mark in $example.rescue.directUse.pickup,$example.rescue.directUse.clip) {
        $mark.picture=$mark.picture.Replace('Guest',$walker)
        $mark.trace=$mark.trace.Replace('Guest',$walker)
    }
    Assert-CrewRescueResult $example $revision $hash $driver Anchor -DirectUse
    $carryChecks++
    foreach ($case in $badCarries) {
        $field=$example | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
        $r=$field.rescue; $p=$r.directUse.pickup; $c=$r.directUse.clip
        . $case
        $refused=$false
        try { Assert-CrewRescueResult $field $revision $hash $driver Anchor -DirectUse } catch { $refused=$true }
        if (!$refused) { throw "Unexpected $driver portable carry acceptance for $case" }
        $carryChecks++
    }
}
. "$PSScriptRoot/Controls.ps1"
function New-ControlCapture([string]$Role,[string]$Step,[int]$Truck,[int]$Seat) {
    $side=2*$Seat-1
    $ms=if($Step -eq 'Walking'){5250} else {950}
    return @{step=$Step;role=$Role;scene='Parked';truck=$Truck;generation=2;seat=$Seat
        mode=if($Seat -eq -1){'Walking'}elseif($Seat){'Riding'}else{'Driving'}
        durationMs=$ms;firstMs=4567;lastMs=4567+$ms;frames=60;travel=.42;maxYawDrift=.5;aimError=.24
        ground=$Step -eq 'Ground';picture="$Role.view.$([Guid]::NewGuid().ToString('N')).png"
        yaw=if ($Step -in 'Ground','Side'){172*$side}else{0}
        pitch=if ($Step -eq 'Ground'){84}else{0}}
}
$controlChecks=0
foreach ($driver in 'Host','Guest') {
    $walker=if ($driver -eq 'Host') { 'Guest' } else { 'Host' }
    foreach ($trial in 'Full','Picker') {
        $full=$trial -ceq 'Full'
        $source=$valid | ConvertTo-Json -Depth 9 | ConvertFrom-Json -AsHashtable
        $load=$source.rescue.loadedWinch
        $load.pay=$load.payout
        $load.Remove('payout')
        $source.Remove('rescue')
        $source.seconds=110
        $source.hands=$aimed.hands
        $source.controls=@{status='PASS';driver=$driver;walker=$walker;trial=$trial;home=8;truck=7;online='UNRUN'
            winch=@{status='PASS';operator=$walker;driver=if($full){$driver}else{$walker}
                truck=if ($full){7}else{8};kind=if($full){'Tree'}else{'Portable'};objectId=if($full){0}else{32}
                sequence=17;cable=23;socket=1;cancel='PASS';distanceM=6;handM=5.8;online='UNRUN'
                placement=if ($full){'UNRUN'}else{'PASS'};loadedWinch=$load}}
        $wrong=@(
            { $field.hands.stowed=0 }, { $field.hands.release=0 }, { $field.hands.maxContactMm=7 }
            { $field.hands.peakRiseMm=2.001 }
            { $field.status='OBSERVED' }, { $field.savesAndMods='changed' }, { $field.revision='a'*39 }
            { $c.trial='Walk' }, { $c.driver=$walker }, { $c.winch.online='PASS' }, { $c.winch.cancel='UNRUN' }
            { $c.winch.sequence=0 }, { $c.winch.handM=1.5 }, { $c.winch.operator=$driver }
            { $c.winch.socket=0 }, { $c.winch.driver='Other' }, { $c.winch.truck=99 }
            { $c.winch.loadedWinch.pay.operation=1 }, { $c.winch.loadedWinch.releaseSamples.Guest=0 }
            { $c.winch.loadedWinch.reel.peakTension=0 }, { $c.winch.loadedWinch.pay.heldMs='600' }
            { $c.winch.loadedWinch.controlDriftM=.17 }, { $c.winch.loadedWinch.detached=$false }
        )
        if ($full) {
            $c=$source.controls
            $c.hood=New-ControlCapture $walker Driver 8 0
            $c.walk=@{actor=$walker;observer=$driver;status='PASS';motion=@{
                walkM=.8;sprintM=1.85;jumpHeightM=.86;airborneSamples=9;flightMs=663;heldMs=1320;yawDriftDeg=.3
                samples=87;peer=@{samples=78;riseM=.77;travelM=2.6}
                character=@{samples=87;vertices=17300;faces=24288;skinBakes=4;strideMm=1372;wristMm=555
                    maxGloveMm=5.3;maxBootMm=.16;maxDriftMm=0}}
                stance=@{status='PASS';peer=$driver;lowM=1.27;upM=1.82}
                eye=New-ControlCapture $walker Eye 8 -1
                follow=New-ControlCapture $walker Follow 8 -1
                turns=New-ControlCapture $walker Walking 8 -1}
            foreach ($which in 'board','hook','ride') {
                $c[$which]=@{driver=if($which -eq 'board'){$walker}else{$driver};walker=$walker;generation=2
                    prompt="E   $which";aim=New-ControlCapture $walker Aim 8 -1
                    truck=if($which -eq 'board'){8}else{7};seat=[int]($which -eq 'ride')
                    mode=if($which -eq 'board'){'Driving'}elseif($which -eq 'hook'){'Walking'}else{'Riding'}
                    socket=[int]($which -eq 'hook');pickupCancelled=$which -eq 'hook'}
            }
            $c.sight=@{scene='Parked';driver=$driver;checks=@()}
            foreach ($role in $driver,$walker) {
                foreach ($step in 'Forward','Side','Ground','Return') {
                    $c.sight.checks+=New-ControlCapture $role $step 7 ([int]($role -ceq $walker))
                }
            }
            $wrong+=@(
                { $c.walk.motion.character.skinBakes=3 }, { $c.walk.motion.character.maxGloveMm=12 }
                { $c.walk.motion.character.samples=86 }, { $c.walk.motion.character.wristMm=35 }
                { $c.walk.stance.lowM=1.82 }, { $c.walk.stance.peer=$walker }, { $c.walk.stance.status='UNRUN' },
                { $c.walk.motion.samples=2 }, { $c.walk.motion.jumpHeightM=0 }, { $c.walk.turns.maxYawDrift=22 }
                { $c.walk.follow.picture=$c.walk.eye.picture }, { $c.walk.actor=$driver }
                { $c.walk.motion.peer.riseM=0 }, { $c.hood.truck=$c.truck }, { $c.hook.aim.aimError=2 }
                { $c.sight.checks[2].ground=$false }, { $c.sight.checks[6].yaw=-152 }
                { $c.sight.checks[3].pitch=56 }, { $c.ride.generation=7 }, { $c.ride.mode='Driving' }
                { $c.hook.pickupCancelled=$false }, { $c.sight.checks[2].role=$walker }
            )
        } else {
            $wrong+=@({ $c.winch.objectId=0 },{ $c.winch.placement='UNRUN' },{ $c.winch.kind='Tree' })
            if ($walker -ceq 'Guest') {
                $load.reel += @{keyToHostMs=210;confirmationMs=349;stopSequence=13}
                $load.reel.transitMs=105
                $load.pay += @{keyToHostMs=135;confirmationMs=278;stopSequence=16}
                $load.pay.transitMs=108
                $wrong+=@(
                    { $c.winch.loadedWinch.reel.Remove('confirmationMs') }
                    { $c.winch.loadedWinch.reel.stopSequence=0 }
                    { $c.winch.loadedWinch.pay.stopSequence=13 }
                    { $c.winch.loadedWinch.pay.stopSequence=11 }
                    { $c.winch.loadedWinch.pay.keyToHostMs='135' }
                    { $c.winch.loadedWinch.pay.keyToHostMs=-1 }
                    { $c.winch.loadedWinch.pay.confirmationMs=242 }
                    { $c.winch.loadedWinch.reel.confirmationMs=801 }
                    { $c.winch.loadedWinch.reel.confirmationMs=700; $c.winch.loadedWinch.reel.keyToHostMs=401 }
                    { $c.winch.loadedWinch.reel.confirmationMs=700; $c.winch.loadedWinch.reel.transitMs=401 }
                    { $c.winch.loadedWinch.reel.settleMs=401 }
                    { $c.winch.loadedWinch.pay.settleTicks=26 }
                )
            }
        }
        $good=$source | ConvertTo-Json -Depth 10 -Compress
        $proof=Get-CrewControlProof ($good|ConvertFrom-Json) $revision $hash $driver $trial -RequireStance
        if ($proof.operator -cne $walker -or ($full -and $proof.frames -ne 15)) { throw 'Control summary mismatch.' }
        $controlChecks++
        foreach ($case in $wrong) {
            $field=$good | ConvertFrom-Json -AsHashtable
            $c=$field.controls
            . $case
            $refused=$false
            try { $null=Get-CrewControlProof $field $revision $hash $driver $trial -RequireStance } catch { $refused=$true }
            if (!$refused) { throw "Invalid $driver $trial control evidence accepted for $case" }
            $controlChecks++
        }
    }
}
"PASS $($controlChecks+$cases.Count+$mutations.Count+$badRuns.Count+$badRescues.Count+$badAnchors.Count+$badUses.Count+$carryChecks+6) synthetic candidate checks"
