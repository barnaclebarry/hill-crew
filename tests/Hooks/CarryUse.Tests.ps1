#Requires -Version 7.2
# Synthetic paired observations. No view operation, field input or file exchange.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/Monitor.ps1"
. "$PSScriptRoot/../../live/Local/Proof/Exercise.ps1"
. "$PSScriptRoot/../../live/Local/Proof/Rescue.ps1"
. "$PSScriptRoot/../../live/Local/Proof/CarryUse.ps1"
. "$PSScriptRoot/../../live/Local/Proof/PickerTrial.ps1"

function Test-CarryAction($Driver,$Stage,$Fault,[switch]$Anchor) {
    $rider=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $ids=@{Host=3;Guest=4}
    $carrying=$Stage -ceq 'Clip'
    $route=@{driver=$Driver;walker=$rider;people=$ids;pids=@{Host=123;Guest=124};run='test';owner=$ids[$Driver]
        truck=10+$ids[$Driver];home=10+$ids[$rider];generation=7;socket=2
        origin=@{x=2;y=.8;z=3};end=@{x=10;y=1;z=5}}
    $route.standing=$Fault -notin 'stump','wrong-tree'
    if ($Anchor) {
        $route+=@{directUse=$true;anchor=91;item=17;basePoint=@{x=10;y=.06;z=5}
            requests=0;peerCharges=0;peerPlacements=0}
        $route.cursor=$route.basePoint
    }
    $want=if ($carrying) { $route.end } else { $route.origin }
    $sim=@{reads=0;aims=0;keys=@();ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()}
    function Invoke-ViewAim($Run,$Role,$World) {
        if ($Role -cne $rider -or $Run -cne 'test' -or $sim.reads -ne 1 -or
            ($World -join ',') -cne (@($want.x,$want.y,$want.z) -join ',')) { throw 'Wrong aim.' }
        $sim.aims++
        return @{step='Aim';role=$Role;mode='Walking';truck=$route.home;generation=5
            aimError=if ($Fault -eq 'aim') { .6 } else { .16 };trace='aim.ndjson';picture='aim.png'}
    }
    function Send-FieldAction($Dir,$Role,$Action) {
        $sim.keys+="$Dir-$Role-$Action"
        if ($Fault -eq 'release') { throw 'Missed key release.' }
    }
    function Wait-FieldFact($Dir,$Name,$Accept) {
        $sim.reads++
        $rows=@{}
        foreach ($role in 'Host','Guest') {
            $persons=foreach ($player in $ids.Values) {
                @{owner=$player;mesh=$true;drawnLayer=$true;supported=$true;seated=$player -eq $route.owner
                    carrying=$player -ne $route.owner -and $carrying;x=1;y=1;z=2}
            }
            $vehicle=@{id=$route.truck;owner=$route.owner;local=$role -eq $Driver;kinematic=$role -eq 'Guest'
                stock=@{cable=@{attached=$false}};cable=@{generation=7;attached=$false;id=0}}
            $rows[$role]=@{run='test';me=$ids[$role];server=$role -eq 'Host';pid=$route.pids[$role];rig=@{}
                people=$persons;cars=@($vehicle,@{id=$route.home;owner=$ids[$rider]});current=$route.truck
                mode='Driving';state='StateGame';tick=24+$sim.reads;atMs=$sim.ms+1000*$sim.reads}
        }
        $v=$rows[$rider]
        $v.mode='Walking'
        $v.paused=$false
        $v.tools=@{active=$false}
        $v.view=@{first=$true;truck=$route.home;generation=5}
        $v.hook=@{carrying=$carrying;truck=$route.truck;generation=7;socket=2;kind='Tree';objectId=0
            end=$route.end.Clone();hand=$want;ready=$sim.aims -eq 1}
        $slot=@{truck=$route.truck;owner=$route.owner;generation=7;index=2;position=$route.origin}
        $v.picker=@{hand=$want;stage='Closed';awaiting=$false;carrying=$carrying;sockets=@($slot)}
        $v.offer=$want.Clone()+@{truck=$route.truck;generation=7;socket=2;seat=0;objectId=0
            kind=if ($carrying) { 'Clip' } else { 'TakeHook' }; type=if ($carrying) { 'Tree' } else { 'None' }
            prompt=if ($carrying) { 'E   clip tree' } else { "E   take P$($route.owner) hook 2" }}
        # Reduced from the cabin approach. A ground point and a socket may
        # project to the same pixel. Only the solid focus ring can back E.
        $v.rings=@(
            @{style='Guide';depth=5.5;textured=$true}
            @{style='Aimed';textured=$true;depth=1.1;truck=$v.offer.truck;generation=7;socket=2
                objectId=0;kind=$v.offer.kind;type=$v.offer.type;world=$want.Clone()}
        )
        if ($Anchor) {
            foreach ($side in 'Host','Guest') {
                $rows[$side].cars[1].stock=@{portable=@{id=91;position=$route.basePoint.Clone()}}
            }
            $rows[$Driver].tools=@{charges=0;placements=0}
            $v.inventory=@{item=17;available=0;equipped=1}
            $v.tools+=@{charges=1;placements=1;chargedOwner=$ids[$rider];chargedItem=17
                placedItem=17;placedAt=$route.basePoint}
            $v.picker.requests=0
            if ($carrying -and $v.offer) {
                $v.rings[1].objectId=$v.offer.objectId=$v.hook.objectId=91
                $v.rings[1].type=$v.offer.type=$v.hook.kind='Portable'
                $v.offer.prompt='E   clip ground anchor'
            }
        }
        if ($Fault -in 'stump','wrong-stump') { $v.offer.prompt='E   clip stump' }
        if ($sim.reads -eq 1) { $v.offer=$null }
        if ($sim.reads -eq 1 -and $Fault -eq 'unheld') { $v.hook.carrying=$false }
        if ($sim.reads -eq 2 -and $Fault -eq 'first') { $v.offer.truck=$route.home }
        if ($sim.reads -eq 3) {
            switch ($Fault) {
                'spent-twice' { $v.tools.charges++ }
                'surprise-Q' { $v.picker.requests++ }
                'wrong-peer' { $rows[$Driver].tools.charges++ }
                'replaced' { $rows[$Driver].cars[1].stock.portable.id++ }
                'wrong-ring-id' { $v.rings[1].objectId++ }
                'wrong-hook' { $v.hook.objectId++ }
                'near-eyelet' {
                    $v.hook.end.y+=.015
                    $v.offer.y+=.015
                    $v.rings[1].world.y+=.015
                }
                'base' { $v.hook.end=$route.basePoint }
                'no-end' { $v.hook.end=$null }
                'picker-far' { $v.picker.hand=@{x=30;y=1;z=5} }
                'wrong-label' { $v.offer.prompt='E   clip anchor' }
                'ring-offscreen' { $v.rings[1].depth=-.1 }
                'ring-fallback'  { $v.rings[1].textured=$false }
                'ring-double'    { $v.rings+=@($v.rings[1]) }
                'ring-wrong'     { $v.rings[1].socket=3 }
                'ring-missing'   { $v.rings=@() }
                'ring-world'     { $v.rings[1].world.z+=.08 }
                'ring-not-ready' { $v.rings[1].style='Guide' }
                'stale'      { $rows[$Driver].tick-- }
                'timestamp'  { $v.atMs-=1000 }
                'run'        { $rows[$Driver].run='other' }
                'truck'      { $v.offer.truck=$route.home }
                'generation' { $v.offer.generation++ }
                'socket'     { $v.offer.socket++ }
                'type'       { $v.offer.type='Portable' }
                'object'     { $v.offer.objectId=22 }
                'door'       { $v.offer.kind='Board' }
                'prompt'     { $v.offer.prompt=$v.offer.prompt.Replace('   ',' ') }
                'gone'       { $v.offer=$null }
                'picker'     { $v.picker.stage='Sockets' }
                'camera'     { $v.view.generation++ }
                'reach'      { $v.picker.hand=$v.hook.hand=@{x=20;y=1;z=2} }
                'duplicate'  { $v.picker.sockets+=@($slot) }
                'motion'     { $v.offer.x+=.03 }
                'nearby'     { $v.offer.x+=.12; $v.hook.end.x+=.12 }
                'lost'       { $v.hook.carrying=$false }
                'preview'    { $v.hook.end.x+=.12 }
            }
        }
        if ($Fault -eq 'fallback' -and $v.offer) { $v.offer.prompt="E   take Truck $($route.truck) hook 2" }
        if (!(& $Accept $rows)) { throw "No matching observation for $Name." }
        return $rows
    }
    $failure=$null
    try { $report=Invoke-CarryUse -Dir test -Plan $route -Step $Stage }
    catch { $failure=$_ }
    $case="$Driver $Stage $Fault"
    if ($Fault -in 'ok','stump','motion','fallback','release') {
        if ($sim.aims -ne 1 -or $sim.reads -ne 3 -or ($sim.keys -join ',') -cne "test-$rider-use") {
            throw "Incorrect test input for $case ($failure)."
        }
        if ($Fault -eq 'release') {
            if (!$failure) { throw "Ignored failed input for $case." }
            return
        }
        if ($failure) { throw $failure }
        if ($carrying) {
            $point=if ($Anchor) { 'Portable' } elseif ($route.standing) { 'Standing' } else { 'Stump' }
            if ($report.point -cne $point -or $report.handM -ne 0 -or (Get-RescueDistance $want $report.end) -ne 0) {
                throw "Unproven physical endpoint for $case."
            }
        }
        $kind=if ($carrying) { 'Clip' } else { 'TakeHook' }
        if ($report.step -cne $Stage -or $report.kind -cne $kind -or $report.truck -ne $route.truck -or
            !$report.textured -or $report.generation -ne 7 -or $report.socket -ne 2 -or $report.aimError -ne .16 -or
            $report.firstTick -ne 26 -or $report.lastTick -ne 27 -or !$report.prompt -or !$report.picture) {
            throw "Incomplete report for $case."
        }
    } elseif (!$failure -or $sim.keys.Count -or ($Fault -eq 'unheld' -and $sim.aims)) { throw "Unsafe input for $case." }
}

# Reduced cabin survey. The unobstructed stump is farther from the socket
# than the tree. A raw linecast stops on the trunk's own terrain surface.
$stump=@{standing=$false;clear=$true;inRange=$true;distance=7.59;moving=$false
    end=@{x=7.58;y=.3;z=.24};ground=@{point=@{x=6.68;y=-.5;z=.21}}}
$tree=@{standing=$true;clear=$false;inRange=$true;distance=6.17;moving=$false;hitGap=.14
    contact=@{isTerrain=$true};end=@{x=5.02;y=.12;z=3.59};ground=@{point=@{x=4.29;y=-.62;z=3.06}}}
$front=@{index=1;position=@{x=0;y=0;z=0};local=@{x=0;z=2};trees=@($stump,$tree)}
$survey=@{Host=@{sockets=@($front);facing=@{z=1};truck=4;owner=3;range=10;treesLoaded=$true}}
$pair=@{Host=@{me=3;current=4;cars=@(@{id=4;cable=@{generation=4;id=0;attached=$false}})};Guest=@{me=2}}
$ordinary=New-RescuePlan $pair Host $survey -DirectUse
$standing=New-RescuePlan $pair Host $survey -DirectUse -Standing
if ($ordinary.standing -or !$standing.standing -or (Get-RescueDistance $ordinary.end $stump.end) -ne 0 -or
    (Get-RescueDistance $standing.end $tree.end) -ne 0 -or (Get-FieldDistanceM $standing.approach $tree.end) -gt 1.3) {
    throw 'Wrong surveyed cabin approach.'
}
foreach ($fault in @{inRange=$false},@{standing=$false},@{moving=$true},@{hitGap=1},@{contact=@{isTerrain=$false}}) {
    $invalid=$tree.Clone()
    foreach ($key in $fault.Keys) { $invalid[$key]=$fault[$key] }
    $front.trees=@($stump,$invalid)
    try { $null=New-RescuePlan $pair Host $survey -DirectUse -Standing }
    catch { if ($_.Exception.Message -like 'No reachable winchable tree*') { continue }; throw }
    throw 'Selected an invalid standing tree or substituted a stump.'
}

$checked=0
foreach ($driver in 'Host','Guest') {
    foreach ($step in 'Pickup','Clip') {
        $cases=@('ok','release','stale','timestamp','aim','run','truck','generation','socket','type',
            'object','door','prompt','gone','picker','reach','first','camera',
            'ring-offscreen','ring-fallback','ring-double','ring-missing','ring-wrong','ring-world','ring-not-ready')
        $cases+=if ($step -eq 'Pickup') { 'motion','duplicate','fallback' }
                else { 'nearby','preview','lost','unheld','stump','wrong-tree','wrong-stump' }
        foreach ($case in $cases) { Test-CarryAction $driver $step $case; $checked++ }
    }
}
Write-Host "PASS $checked synthetic E pickup and tree clip checks."
$portableCases=0
foreach ($driver in 'Host','Guest') {
    foreach ($step in 'Pickup','Clip') {
        $cases=@('ok','spent-twice','wrong-peer','replaced','surprise-Q','reach','ring-wrong','ring-missing',
            'ring-fallback','ring-double','wrong-ring-id','wrong-label','gone','stale','truck','socket','camera')
        if ($step -eq 'Clip') { $cases+='wrong-hook','near-eyelet','base','no-end','picker-far','lost' }
        foreach ($case in $cases) { Test-CarryAction $driver $step $case -Anchor; $portableCases++ }
    }
}
Write-Host "PASS $portableCases synthetic E pickup and portable eyelet checks."
