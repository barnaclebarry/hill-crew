#Requires -Version 7.2
[CmdletBinding()]
param([switch] $Built)
$ErrorActionPreference = 'Stop'
if (!$Built) {
    & "$PSScriptRoot/../../Build.ps1" -Suite Runtime
}
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$dotnet = Join-Path (& "$root/tools/ToolPath.ps1") 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -CommandType Application).Source }
$project = "$root/tools/Equipment"
$vars = @{
    DOTNET_CLI_HOME = "$root/artifacts/cli"
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    NUGET_PACKAGES = "$root/artifacts/packages"
}
$prior = @{}
try {
    foreach ($key in $vars.Keys) {
        $prior[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $vars[$key], 'Process')
    }
    & $dotnet build "$project/Projection.csproj" --configfile "$root/NuGet.Config" -c Release --nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw "Equipment projection build failed" }
    & $dotnet "$project/bin/Release/net6.0/Projection.dll"
    if ($LASTEXITCODE) { throw "Equipment replay failed" }
}
finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key, $prior[$key], 'Process') }
}

# Score synthetic rows separately from the engine. These are refusals and
# thresholds for the observer, never evidence of a new field run.
. "$root/live/Local/Proof/HandsTrial.ps1"
$rows = foreach ($i in 1..7) {
    $h = [ordered]@{
        frame=$i; ms=100*$i; owner=5; eye=$true; phase='Idle'; tool='Remote'; raised=1
        glove=$true; drawn=$true; visible=$true; onScreen=$true
        wristMm=.01; handMm=.02; gripMm=0; thumbMm=.01; indexMm=.03
        keys=$true; inMm=0; outMm=0; releaseMm=0; latchMm=0; contactLatchMm=10; travelErrorMm=0
        contactInMm=10; contactOutMm=10; contactReleaseMm=10
        loose=$false; knots=0; lineDrawn=$false; socketMm=-1; swivelMm=-1; sag=$null; supports=$null
        truck=2; generation=1; cable=9; attached=$true; length=6; stalled=$false; slipping=$false
        motor='Neutral'; lamp='Ready'; button='Neutral'; operating=$false
    }
    switch ($i) {
        1 {
            $h.tool='Hook'; $h.phase='Hook'; $h.raised=0; $h.keys=$false; $h.loose=$true
            $h.knots=13; $h.lineDrawn=$true; $h.attached=$false; $h.cable=0
            $h.socketMm=.1; $h.swivelMm=.3; $h.riseMm=2; $h.sag=.25; $h.supports=2
        }
        2 { $h.phase='Drawing'; $h.raised=.63 }
        4 {
            $h.phase='Held'; $h.inMm=4; $h.contactInMm=.1; $h.operating=$true
            $h.button=$h.lamp=$h.motor='In'; $h.length=5.9
        }
        5 {
            $h.phase='Held'; $h.outMm=4; $h.contactOutMm=.3; $h.operating=$true
            $h.button=$h.lamp=$h.motor='Out'
        }
        6 {
            $h.phase='Held'; $h.releaseMm=4; $h.contactReleaseMm=.6; $h.latchMm=4; $h.contactLatchMm=.7
            $h.lamp='Release'; $h.cable=0; $h.attached=$false
        }
        7 {
            $h.tool='None'; $h.raised=0; $h.keys=$false; $h.drawn=$false
            $h.visible=$false; $h.cable=0; $h.attached=$false
        }
    }
    [pscustomobject]@{ mode='Walking'; paused=$false; crew=$true; both=$true; run='test'
        state='StateGame'; atMs=100*$i; me=5; pid=21; host=$true; hands=[pscustomobject]$h
        hook=@{truck=2; generation=1; carrying=($i -eq 1)}
        # A different truck may already be winching. Only truck 2 supplies this hook.
        cars=@(
            @{id=8; cable=@{generation=1}; stock=@{cable=@{attached=$true}}}
            @{id=2; cable=@{generation=1}; stock=@{cable=@{attached=$h.attached}}}
        ) }
}
$criteria = @{ Rows=$rows; RequireHook=$true; RequireIn=$true; RequireOut=$true
    RequireNeutral=$true; RequireMotor=$true; RequireRelease=$true }
$result = Measure-HandsTrial @criteria
if ($result.samples -ne 7 -or !$result.stowed -or !$result.drawing -or $result.squeezes -ne 1 -or $result.maxContactMm -ne .7) {
    throw 'Valid contact sequence rejected.'
}
foreach ($mutation in @(0,'swivelMm',15), @(0,'riseMm',2.01), @(0,'riseMm',-1),
    @(0,'riseMm',[double]::NaN), @(0,'riseMm',$null), @(0,'riseMm','0'), @(1,'handMm',[double]::NaN), @(2,'visible',$false),
    @(3,'owner',8), @(3,'outMm',1), @(3,'motor','Out'), @(4,'frame',3), @(4,'loose',$true),
    @(4,'travelErrorMm',1), @(5,'contactReleaseMm',6), @(5,'contactLatchMm',6), @(5,'latchMm',1),
    @(5,'contactLatchMm',$null), @(6,'attached',$true)) {
    $sample = $rows[$mutation[0]].hands
    $key = $mutation[1]
    $saved = $sample.$key
    $sample.$key = $mutation[2]
    $blocked = $false
    try { $null = Measure-HandsTrial @criteria } catch { $blocked = $true }
    finally { $sample.$key = $saved }
    if (!$blocked) { throw "Accepted an invalid $key." }
}
'PASS hand evidence scoring and 19 invalid traces'
$gate=$rows[0] | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
$gate.hands.gateDrawn=$true
$gate.hands.gateDegrees=53.285
$gate.hands.gateTravel=1
$gate.hands.hingeMm=.5
if ((Measure-HandsTrial -Rows @($gate) -RequireGate).openGate -ne 1) { throw 'Open gate lost.' }
foreach ($mutation in @('gateDrawn',$false), @('gateDegrees',0), @('gateTravel',1.1), @('hingeMm',3)) {
    $field=$mutation[0]
    $prior=$gate.hands[$field]
    $gate.hands[$field]=$mutation[1]
    $blocked=$false
    try { $null=Measure-HandsTrial -Rows @($gate) } catch { $blocked=$true }
    finally { $gate.hands[$field]=$prior }
    if (!$blocked) { throw "Accepted invalid hook $field." }
}
$gate.hands.gateDegrees=0
$gate.hands.gateTravel=0
if ((Measure-HandsTrial -Rows @($gate)).openGate -ne 0) { throw 'Closed gate scored as open.' }
foreach ($row in $gate,$rows[0]) {
    $blocked=$false
    try { $null=Measure-HandsTrial -Rows @($row) -RequireGate } catch { $blocked=$true }
    if (!$blocked) { throw 'Missing or closed latch counted as open.' }
}
'PASS hinged hook and 6 rejected latch traces'
# A short pickup at the rear bumper folded over the vehicle, with both pins
# correct and no excess downward sag. Keep checking it even out of frame.
$fold=$rows[0] | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
$fold.hands.onScreen=$false
$fold.hands.riseMm=400
$refused=$false
try { $null=Measure-HandsTrial -Rows @($fold) } catch { $refused=$_.Exception.Message -like 'Invalid cable rise*' }
if (!$refused) { throw 'Accepted a line above the tailgate with two good pins.' }
$fold.hands.Remove('riseMm')
$refused=$false
try { $null=Measure-HandsTrial -Rows @($fold) } catch { $refused=$true }
if (!$refused) { throw 'Missing rope shape was credited.' }
$fold.hands.riseMm=0
if ((Measure-HandsTrial -Rows @($fold)).peakRiseMm -ne 0) { throw 'Flat line failed.' }
'PASS short upward fold, missing rise and settled pickup'
$trace = Join-Path $root 'artifacts/HandsTraceFixture'
$null = New-Item -ItemType Directory -Path $trace -Force
$rows | ForEach-Object {
    [ordered]@{ run=$_.run; pid=$_.pid; owner=$_.me; atMs=$_.atMs+1; action='field'; data=$_ } |
        ConvertTo-Json -Compress -Depth 6
} | Set-Content -LiteralPath "$trace/Host.rescue.ndjson"
$criteria.Rows = @(Read-HandsTrial -Dir $trace -Role Host -FromMs 100 -ToMs 700)
$repeat = Measure-HandsTrial @criteria
if ($repeat.samples -ne 7 -or $repeat.maxPinMm -ne .3 -or $repeat.peakRiseMm -ne 2) { throw 'Trace replay lost samples' }
$refused=$false
try { $null=Measure-HandsTrial @criteria -LegacyTrigger } catch { $refused=$true }
if (!$refused) { throw 'New release evidence was downgraded to a legacy rear trigger.' }
foreach ($entry in $criteria.Rows) {
    $entry.hands.Remove('riseMm')
    $entry.hands.Remove('latchMm')
    $entry.hands.Remove('contactLatchMm')
}
$refused=$false
try { $null=Measure-HandsTrial @criteria } catch { $refused=$true }
if (!$refused) { throw 'Old release evidence credited with a front paddle.' }
if ((Measure-HandsTrial @criteria -LegacyTrigger).squeezes -ne 0) { throw 'Legacy replay credited with a squeeze.' }
if (@(Read-HandsTrial -Dir $trace -Role Host -FromMs 300 -ToMs 500).Count -ne 3) { throw 'Wrong replay range' }
'PASS bounded equipment trace reader'

# Captured failure shapes from the Guest controls run. Preserve the 103/96 ms
# seat transition and the one-millisecond gap between key-up and field sampling.
function New-HandsEvent($Time,$Kind,$Data) {
    [ordered]@{run='test'; pid=21; owner=5; atMs=$Time; action=$Kind; data=$Data}
}
function Copy-HandsRow($Row) { $Row | ConvertTo-Json -Depth 7 | ConvertFrom-Json -AsHashtable }
function Test-HandsRefusal($Samples,[string]$Reason) {
    try { $null=Measure-HandsTrial -Rows $Samples } catch { return }
    throw "Accepted invalid transition: $Reason"
}
# The native winch can confirm a clip while the mod still reports a loose
# hook. Preserve the stale mod readback and change only the game's flag.
$overlap=Copy-HandsRow $rows[0]
$overlap.cars[1].stock.cable.attached=$true
Test-HandsRefusal @($overlap) 'native attachment before the cable report'
$overlap.hands.onScreen=$false
Test-HandsRefusal @($overlap) 'offscreen overlap'
foreach ($change in @(
    { $sample.cars[1].stock.cable.attached=0 },
    { $sample.cars[1].stock.cable.attached=$null },
    { $sample.cars[1].cable.generation=9 },
    { $sample.cars[1].id=9 },
    { $sample.cars[0].id=2 },
    { $sample.hook.truck=8 },
    { $sample.hook.generation=9 },
    { $sample.hook.carrying=$false },
    { $sample.hands.tool='None' }
)) {
    $sample=Copy-HandsRow $rows[0]
    & $change
    Test-HandsRefusal @($sample) $change
}
'PASS independent source winch handoff and concurrent cable checks'
$driver = Copy-HandsRow $rows[0]
$driver.mode='Driving'; $driver.current=2; $driver.view=@{generation=1}
$driver.people=@(@{owner=5; mesh=$true; seated=$true})
$gap = Copy-HandsRow $rows[0]
$gap.atMs=203; $gap.hands=$null; $gap.motion=$null
$gap.hook=@{carrying=$false}; $gap.people=@(@{owner=8;mesh=$true;seated=$true})
$arrive = Copy-HandsRow $rows[6]
$arrive.atMs=299; $arrive.hands.ms=299; $arrive.motion=@{frame=7}
$arrive.people=@(@{owner=5; mesh=$true; seated=$false})
$held = Copy-HandsRow $rows[3]
$held.hands.frame=13
$edge = Copy-HandsRow $held
$edge.atMs=488; $edge.hands.ms=488; $edge.hands.frame=18; $edge.hands.button='Neutral'; $edge.hands.operating=$false
$idle = Copy-HandsRow $rows[2]
$idle.atMs=586; $idle.hands.ms=586; $idle.hands.frame=24
@(
    New-HandsEvent 66 key @{key='Exit'; Held=$true}
    New-HandsEvent 100 field $driver
    New-HandsEvent 203 field $gap
    New-HandsEvent 232 decision @{Sender=5; Accepted=$true; action='Exit'; truck=2; generation=1}
    New-HandsEvent 299 field $arrive
    New-HandsEvent 400 field $held
    New-HandsEvent 487 key @{key='ReelIn'; Held=$false}
    New-HandsEvent 488 control @{Truck=@{NetworkId=2;Generation=1}; Cable=9; Grant=0; Operator=0}
    New-HandsEvent 488 field $edge
    New-HandsEvent 586 field $idle
) | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 9 } | Set-Content "$trace/Host.rescue.ndjson"
$ordered=@(Read-HandsTrial -Dir $trace -Role Host)
$replay=Measure-HandsTrial -Rows $ordered
if ($replay.seatTransitions -ne 1 -or $replay.buttonLifts -ne 1 -or $replay.samples -ne 4 -or $replay.pressedIn -ne 1) {
    throw 'Unaccounted transition or neutral counted as powered contact.'
}
foreach ($change in @(
    { $ordered[0].handEvents[1].data.Sender=8 },
    { $ordered[0].handEvents[1].data.Accepted=$false },
    { $ordered[0].motion=@{frame=6} },
    { $ordered[0].hook.carrying=$true },
    { $ordered[1].atMs=500 },
    { $ordered[3].handEvents[-1].data.Cable=19 },
    { $ordered[3].handEvents[-2].atMs=407 },
    { $ordered[3].hands.contactInMm=6 },
    { $ordered[4].hands.inMm=4 }
)) {
    $ordered=@(Read-HandsTrial -Dir $trace -Role Host)
    & $change
    Test-HandsRefusal $ordered $change
}
# Real Guest exit. Pose changed at t, the next sample had hands at
# t+84, then a matching Exit decision arrived at t+142.
$guestLog=Get-Content "$trace/Host.rescue.ndjson" | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable }
foreach ($e in $guestLog) {
    if ($e.action -eq 'field') { $e.data.host=$false }
    if ($e.atMs -eq 299) { $e.atMs=$e.data.atMs=$e.data.hands.ms=287 }
    if ($e.atMs -eq 232) { $e.atMs=345 }
}
$guestLog | Sort-Object atMs | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 9 } | Set-Content "$trace/Guest.rescue.ndjson"
$delayed=@(Read-HandsTrial -Dir $trace -Role Guest)
$edgeReplay=Measure-HandsTrial -Rows $delayed
if ($edgeReplay.seatTransitions -ne 1 -or $edgeReplay.samples -ne 4) { throw 'Lost Guest seat transition.' }
foreach ($change in @(
    { $delayed[0].handEvents[1].atMs=388 },
    { $delayed[0].handEvents[1].data.truck=7 },
    { $delayed[0].handEvents[1].data.generation=2 },
    { $delayed[0].handEvents[1].data.Accepted=$false },
    { $delayed[0].handEvents+=@($delayed[0].handEvents[1]) },
    { $delayed[0].host=$true },
    { $delayed[1].hands=$null },
    { $delayed[1].motion.frame=8 }
)) {
    $delayed=@(Read-HandsTrial -Dir $trace -Role Guest)
    & $change
    Test-HandsRefusal $delayed $change
}
'PASS observed delayed Guest exit and 8 invalid transitions rejected'
$orphan=Copy-HandsRow $rows[0]
$orphan.hands.loose=$false; $orphan.hands.knots=0; $orphan.hands.lineDrawn=$false
Test-HandsRefusal @($orphan) 'cancelled hook displayed without rope'
'PASS corroborated Exit and stop edges, 10 malformed transitions rejected'

# A radial can close before the stock Tools screen pauses input. Only the
# empty hand at the corroborated boundary lies outside gameplay.
$menu = foreach ($i in 0..2) {
    $v=Copy-HandsRow $rows[6]
    $v.current=2; $v.atMs=@(1000,1091,1185)[$i]; $v.paused=$i -eq 2
    $v.inputMap=if ($v.paused) { 'UIWithCameraZoomOrbitAndMouse' } else { 'UIWithCameraZoomAndOrbit' }
    if ($i) { $v.state='StateSelectTool' }
    $v.tools=@{active=$i -gt 0; screen=$null}
    if ($v.paused) { $v.tools.screen='Tools' }
    $v.picker=@{stage=@('Radial','Closed','Closed')[$i]; carrying=$false}
    $v.hands.frame=35+4*$i; $v.hands.ms=$v.atMs; $v.hands.lamp='Off'
    $v.hands.truck=$v.hands.generation=$v.hands.length=0
    $v.motion=@{frame=$v.hands.frame;owner=5;truck=2;carrying=$false}
    $v.view=@{frame=$v.hands.frame;truck=2;generation=1}
    $v
}
$plant=@(
    New-HandsEvent 1076 PerformToolsMenuAction $null
    New-HandsEvent 1091 key @{key='Plant';Held=$true}
    New-HandsEvent 1091 key @{key='Plant';Held=$false}
)
foreach ($i in 0..2) { $plant[$i].truck=2; $plant[$i].tick=60; $plant[$i].sequence=20+$i }
@(
    New-HandsEvent 1000 field $menu[0]
    $plant
    New-HandsEvent 1091 field $menu[1]
    New-HandsEvent 1185 field $menu[2]
) | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 9 } | Set-Content "$trace/Host.rescue.ndjson"
$observed=@(Read-HandsTrial -Dir $trace -Role Host)
$proof=Measure-HandsTrial -Rows $observed
if ($proof.toolsTransitions -ne 1 -or $proof.samples -ne 1 -or $proof.neutral -or $proof.stowed) {
    throw 'Tools transition counted as gameplay.'
}
Test-HandsRefusal @($observed[0],$observed[1]) 'missing pause'
Test-HandsRefusal @($observed[1],$observed[2]) 'missing radial'
$cases=@(
    { $p.picker.stage='Closed' }, { $p.run='other' }, { $p.tools.active=$true },
    { $p.atMs=834 }, { $p.hands.frame=$x.hands.frame }, { $x.hands.ms=999 },
    { $x.state='StateInventory' }, { $x.tools.active=$false }, { $x.tools.screen='Tools' },
    { $x.hands.tool='Remote' }, { $x.hands.operating=$true }, { $x.hands.inMm=2 },
    { $x.motion.frame=40 }, { $x.hook.carrying=$true }, { $x.hands.travelErrorMm=.5 },
    { $n.tools.screen='Inventory' }, { $n.paused=$false }, { $n.inputMap=$p.inputMap },
    { $n.pid=77 }, { $n.hands.owner=8 }, { $n.view.generation=2 }, { $n.view.frame=2 },
    { $n.hands.loose=$true }, { $n.motion.carrying=$true }, { $n.hands.ms=990 },
    { $e[0].action='other' }, { $e[0].atMs=1050 }, { $e[1].atMs=1092 },
    { $e[1].owner=7 }, { $e[1].pid=99 }, { $e[1].data.key='Exit' },
    { $e[2].data.Held=$true }, { $e[2].sequence=20 }, { $e[2].tick=63 },
    { $e[2].truck=8 }, { $x.handEvents=@($e[0],$e[1]) }, { $x.handEvents+=@($e[2]) }
)
foreach ($change in $cases) {
    $p,$x,$n=foreach ($obs in $observed) { Copy-HandsRow $obs }
    $e=$x.handEvents
    & $change
    Test-HandsRefusal @($p,$x,$n) $change
}
"PASS stock Tools opening and $($cases.Count+2) invalid transitions"
