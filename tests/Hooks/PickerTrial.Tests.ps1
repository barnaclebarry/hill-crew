#Requires -Version 7.2
# Synthetic route checks. Only the separate signed-in field run proves a real cable.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/Proof/Exercise.ps1"
. "$PSScriptRoot/../../live/Local/Proof/Rescue.ps1"
. "$PSScriptRoot/../../live/Local/Proof/StockReference.ps1"
. "$PSScriptRoot/../../live/Local/Proof/StockFixtures.ps1"
. "$PSScriptRoot/../../live/Local/Proof/PickerTrial.ps1"
function Assert-Picker([bool]$Pass,[string]$Case) {
    if (!$Pass) { throw "Picker trial failed at $Case" }
    $script:assertions++
}
function New-PickerView([bool]$HostSide,[bool]$Attached) {
    $number=if ($HostSide) { 1 } else { 2 }
    $stock=@{attached=$Attached;fixedPoint=$true;state='AttachedToStaticObject';end=$end;socketLocal=$origin;length=8}
    $stockB=@{attached=$false}
    $cable=@{generation=1;attached=$Attached;id=[int]$Attached}
    $car=@{owner=1;id=11;speed=0;local=$HostSide;cable=$cable;stock=@{cable=$stock;portable=@{id=0}}}
    $carB=@{owner=2;id=12;speed=0;local=!$HostSide;cable=@{generation=1;attached=$false;id=0};stock=@{cable=$stockB;portable=@{id=0}}}
    $picker=@{hand=$origin;carrying=$false;awaiting=$false;requests=[int]$Attached;targets=@($target);last=$target}
    return @{me=$number;pid=200+$number;run='picker';atMs=1200;mode='Walking';server=$HostSide;crew=$true;
        cars=@($car,$carB);tools=@{charges=0;placements=0};picker=$picker}
}
$assertions=0
$origin=@{x=0;y=1;z=0}
$end=@{x=8;y=1;z=0}
$target=@{truck=11;generation=1;socket=2;kind='Tree';objectId=0;end=$end;distance=8;handDistance=8}
$socket=@{truck=11;generation=1;index=2;position=$origin;local=$origin;owner=1;range=10}
foreach ($role in 'Host','Guest') {
    $before=New-PickerView ($role -eq 'Host') $false
    $before.atMs=1000
    $before.picker.selected=$socket
    $after=New-PickerView ($role -eq 'Host') $false
    Assert-Picker (Test-PickerIdle $before $after) 'cancel before confirm'
    $after.picker.requests=1
    Assert-Picker (!(Test-PickerIdle $before $after)) 'cancel must not issue an intent'
    Assert-Picker (Test-PickerCandidate $before $target) 'stock point beyond hand reach'
    $before.picker.targets=@()
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'removed while shown'
    $before.picker.targets=@($target,$target)
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'ambiguous'
    $before.picker.targets=@($target)
    $socket.range=7
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'past cable limit'
    $socket.range=10
    $before.picker.hand=@{x=7;y=1;z=0}
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'cannot prove beyond hand reach'
    $before.picker.hand=$origin
    $pair=@{Host=New-PickerView $true $true;Guest=New-PickerView $false $true}
    Assert-Picker (Test-PickerAttached $pair $role $before $target) 'matching ownership and stock readback'
    foreach ($change in @(
        { $pair[$role].picker.requests=2 }, { $pair.Guest.cars[0].cable.id=2 },
        { $pair.Host.cars[0].stock.cable.end=$origin }, { $pair.Guest.cars[0].cable.generation=2 },
        { $pair.Host.cars[0].stock.cable.attached=$false }, { $pair.Guest.cars[1].stock.cable.attached=$true },
        { $pair[$role].tools.charges=1 }, { $pair[$role].picker.last=$target.Clone(); $pair[$role].picker.last.socket=1 }
    )) {
        $pair=@{Host=New-PickerView $true $true;Guest=New-PickerView $false $true}
        & $change
        Assert-Picker (!(Test-PickerAttached $pair $role $before $target)) "reject inconsistent pair $change"
    }
}

# Replay the full chooser and placement route with synthetic roles. Shadow
# every field input and observation function here. Keep the production readers
# for the stock call order, decisions, cable motion and stable detach.
function Test-PickerScript([string]$Operator,[string]$Vehicle,[bool]$Place) {
    $folder=[IO.Path]::GetFullPath("$PSScriptRoot/../../artifacts/synthetic-picker/$Operator-$Vehicle-$Place")
    $null=[IO.Directory]::CreateDirectory($folder)
    [IO.File]::WriteAllText("$folder/mode.txt",'Controls')
    foreach ($side in 'Host','Guest') { [IO.File]::WriteAllText("$folder/$side.rescue.ndjson",'') }
    $people=@{Host=3;Guest=4}
    $vehicleId=10+$people[$Vehicle]
    $point=@{x=0;y=0;z=8}
    $base=@{x=0;y=0;z=0}
    $local=@{x=0;y=0;z=if ($Place) { -2 } else { 2 }}
    $slot=@{truck=$vehicleId;generation=1;index=2;owner=$people[$Vehicle];position=$base;local=$local;range=10}
    $badSlot=$slot.Clone()
    $badSlot.index=1
    $badSlot.local=@{x=1;y=0;z=0}
    $fixture=@(New-CableFixture $Place)
    $native=($fixture | Where-Object action -CEQ 'AttachToAnchorPoint').data
    $native.local=$local
    $nativeEnd=$native.target.end
    $distance=Get-RescueDistance $base $nativeEnd
    $choice=@{truck=$vehicleId;generation=1;socket=2;kind=if ($Place) { 'Portable' } else { 'Tree' }
        objectId=if ($Place) { 42 } else { 0 };end=$nativeEnd;distance=$distance;handDistance=$distance}
    $badPoint=$choice.Clone()
    $badPoint.end=@{x=0;y=0;z=.5}
    $badPoint.handDistance=.5
    $badPoint.distance=.5
    $badPoint.kind='Tree'
    $badPoint.objectId=0
    $sample=($fixture | Where-Object { $_.data.step -eq 'attached control' })[0].data.cable
    $sim=@{ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds();stage='Closed';screen='None';issued=0
        attached=$false;spent=0;correct=$false;step='';keys=@();length=8;z=0;checkpoints=@()}
    function Write-PickerFixture($Side,$Action,$Data) {
        $who=$people[$Side]
        $row=[ordered]@{run='synthetic';pid=200+$who;tick=[long]($sim.ms/20);owner=$who;truck=10+$who
            atMs=$sim.ms;action=$Action;data=$Data}
        [IO.File]::AppendAllText("$folder/$Side.rescue.ndjson",($row | ConvertTo-Json -Depth 12 -Compress)+[Environment]::NewLine)
    }
    function Save-RescueCheckpoint($Dir,$Stage,$Pair) { $sim.checkpoints+=$Stage }
    function Get-FieldPair($Dir,$ToolUser) { return $sim.pair }
    function Send-FieldAction($Dir,$Role,$Action) {
        if ($Dir -ne $folder -or $Role -cne $Operator) { throw 'Wrong synthetic operator.' }
        $sim.keys+=$Action
        $sim.step=$Action
        $sim.ms+=1
        switch ($Action) {
            tools { $sim.screen='Tools' }
            'choose-anchor' { $sim.screen='Anchor' }
            'cancel-tools' { $sim.screen='None' }
            menu {
                $sim.stage=if ($sim.stage -eq 'Closed') { 'Sockets' } else { 'Closed' }
                $sim.correct=$false
            }
            next { $sim.correct=!$sim.correct }
            use {
                if ($sim.screen -eq 'Anchor') {
                    $sim.screen='None'
                    $sim.spent++
                    foreach ($row in (New-EquipmentFixture)) {
                        if ($row.data.player) { $row.data.player=$people[$Operator] }
                        Write-PickerFixture $Operator $row.action $row.data
                    }
                } elseif (!$sim.correct) { throw 'Wrong synthetic selection.' }
                elseif ($sim.stage -eq 'Sockets') { $sim.stage='Points'; $sim.correct=$false }
                elseif ($sim.stage -eq 'Points') {
                    $sim.stage='Closed'
                    $sim.issued++
                    $sim.attached=$true
                    $receipt=@{action='Clip';Accepted=$true;Sender=$people[$Operator];Sequence=8;Ref=1;Cable=0
                        truck=$choice.truck;generation=$choice.generation;socket=$choice.socket;ObjectId=$choice.objectId
                        kind=$choice.kind;end=$choice.end}
                    foreach ($who in 'Host','Guest') { Write-PickerFixture $who decision $receipt }
                    Write-PickerFixture $Vehicle AttachToAnchorPoint $native
                } else { throw 'No synthetic preview.' }
            }
            reel { }
            pay { }
            detach { $sim.attached=$false }
            default { throw "Unexpected synthetic action $Action." }
        }
    }
    function New-RouteView($Side,[int]$Op) {
        $id=$people[$Side]
        $operating=$Side -eq $Operator
        $stage=if ($operating) { $sim.stage } else { 'Closed' }
        $screen=if ($operating) { $sim.screen } else { 'None' }
        $picker=@{hand=$base;stage=$stage;awaiting=$false;carrying=$false;requests=$sim.issued;last=$choice
            sockets=@($badSlot,$slot);targets=@($badPoint,$choice)}
        if ($stage -eq 'Points') {
            $picker.selected=$slot
            $picker.chosenPoint=if ($sim.correct) { $choice } else { $badPoint }
        } elseif ($stage -eq 'Sockets') { $picker.chosenSocket=if ($sim.correct) { $slot } else { $badSlot } }
        $used=if ($operating) { $sim.spent } else { 0 }
        $view=@{run='synthetic';pid=200+$id;tick=[long]($sim.ms/20);me=$id;atMs=$sim.ms;server=$Side -eq 'Host'
            crew=$true;running=$true;both=$true;mode=if ($operating) { 'Walking' } else { 'Driving' }
            state=switch ($screen) { Tools { 'StateSelectTool' } Anchor { 'StatePortableWinchAnchorPositioning' }
                default { 'StateGame' } };cars=@();picker=$picker;selectable=!$used
            inventory=@{item=7;available=1-$used;equipped=1}
            tools=@{active=$screen -ne 'None';screen=$screen;charges=$used;placements=$used;item=7;cursor=$point
                chargedOwner=$id;chargedItem=7;placedItem=7;placedAt=$point}
            rig=@{'rig-reel-in'=$true;'rig-pay-out'=$true;'rig-remote-control'=$true;'rig-stop'=$true;'rig-detach'=$true}}
        foreach ($driverSide in 'Host','Guest') {
            $truckOwner=$people[$driverSide]
            $chosen=$driverSide -eq $Vehicle
            $busy=$chosen -and $sim.attached
            $driverOp=if ($chosen) { $Op } else { 0 }
            $c=$sample.Clone()
            $c.attached=$busy
            $c.socketLocal=$local
            $c.motion=switch ($driverOp) { 31 { 'Pulling' } 32 { 'Extending' } default { 'Still' } }
            $c.taut=$driverOp -eq 31
            $c.length=$sim.length
            if (!$busy) { $c.state='Disabled' }
            $reg=if ($sim.spent -and $driverSide -eq $Operator) { @{id=42;position=$point} } else { @{id=0} }
            $view.cars+=@{owner=$truckOwner;id=10+$truckOwner;speed=0;local=$truckOwner -eq $id;x=0;y=0
                z=if ($chosen) { $sim.z } else { 0 };throttle=0;kinematic=$false
                operation=@{id=$driverOp;player=$people[$Operator];cable=1}
                cable=@{generation=1;id=[int]$busy;attached=$busy;length=$c.length}
                stock=@{pull=$driverOp -eq 31;extend=$driverOp -eq 32;release=$false;cable=$c;portable=$reg}}
        }
        return $view
    }
    function Wait-FieldFact($Dir,$Name,$Accept,$Timeout=8,$ToolUser='') {
        if (($sim.screen -ne 'None') -ne ($ToolUser -ceq $Operator)) { throw 'Unexpected synthetic tool user.' }
        foreach ($n in 1..6) {
            $sim.ms+=300
            $grant=0
            if ($n -le 2 -and $sim.step -eq 'reel') { $grant=31; $sim.length-=.2; $sim.z+=.12 }
            if ($n -le 2 -and $sim.step -eq 'pay') { $grant=32; $sim.length+=.2 }
            $sim.pair=@{Host=New-RouteView Host $grant;Guest=New-RouteView Guest $grant}
            if (!$sim.issued) { continue }
            foreach ($part in 'Host','Guest') {
                if ($n -eq 3 -and $sim.step -in 'reel','pay') {
                    Write-PickerFixture $part control @{Truck=@{NetworkId=$vehicleId;Generation=1};Cable=1;Grant=0;Operator=0}
                }
                Write-PickerFixture $part field $sim.pair[$part]
            }
        }
        $sim.step=''
        if (!(& $Accept $sim.pair)) { throw "Synthetic state did not match $Name." }
        return $sim.pair
    }
    $report=Invoke-PickerRoute -Dir $folder -Walker $Operator -Driver $Vehicle -Portable:$Place
    $expected=if ($Place) { 'tools,choose-anchor,cancel-tools,tools,choose-anchor,use,tools,cancel-tools,' } else { '' }
    $expected+='menu,next,use,next,menu,menu,next,use,next,use,reel,pay,detach'
    Assert-Picker (($sim.keys -join ',') -ceq $expected) 'exact scripted key sequence'
    Assert-Picker ($report.status -ceq 'PASS' -and $report.sequence -eq 8 -and $report.truck -eq $vehicleId -and
        $report.loadedWinch.detached -and $report.loadedWinch.reel.activeSamples -eq 2 -and
        $report.loadedWinch.pay.activeSamples -eq 2 -and $sim.issued -eq 1 -and $sim.spent -eq [int]$Place) 'scripted outcome'
    $routePlan=Get-Content -Raw -LiteralPath "$folder/picker-$Operator-$Vehicle-$($choice.kind)-plan.json" |
        ConvertFrom-Json -AsHashtable
    $first=@{}
    $first[$Vehicle]=@{atMs=0;cars=$sim.pair[$Vehicle].cars}
    $trace=@(Read-PickerActions $folder $routePlan $Vehicle $first $sim.pair)
    $record=$trace | Where-Object action -CEQ 'decision'
    foreach ($mutation in @(
        { $changed+=$record }, { $record.data.Ref=0 }, { $record.data.Accepted=$false },
        { $record.data.ObjectId=49 }, { $record.data.Sender=77 }, { $record.data.socket=1 },
        { $changed+=($trace | Where-Object action -CEQ 'AttachToAnchorPoint') }
    )) {
        $changed=$trace.Clone()
        $saved=$record.data
        $record.data=$saved.Clone()
        . $mutation
        $rejected=$false
        try { $null=Assert-PickerActions $changed $routePlan $Vehicle } catch { $rejected=$true }
        $record.data=$saved
        Assert-Picker $rejected "reject different or duplicate call $mutation"
    }
    if ($Place) {
        Assert-Picker (Test-PickerEquipment $sim.pair $routePlan $true) 'spent item and registered anchor'
        $sim.pair[$Operator].inventory.available=1
        Assert-Picker (!(Test-PickerEquipment $sim.pair $routePlan $true)) 'missing stock charge'
        $sim.pair[$Operator].inventory.available=0
        ($sim.pair.Guest.cars | Where-Object owner -eq $people[$Operator]).stock.portable.id=44
        Assert-Picker (!(Test-PickerEquipment $sim.pair $routePlan $true)) 'replacement with the same position'
    }
}
foreach ($operator in 'Host','Guest') {
    foreach ($vehicle in 'Host','Guest') {
        foreach ($place in $true,$false) { Test-PickerScript $operator $vehicle $place }
    }
}
"PASS $assertions synthetic picker observations"
