#Requires -Version 7.2
# Synthetic route checks. Only the separate signed-in field run proves a real cable.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/Monitor.ps1"
. "$PSScriptRoot/../../live/Local/Proof/CarryUse.ps1"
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
    $plan=@{owner=1;truck=11;generation=1;socket=2;anchor=0;standing=$true}
    $before.picker.stage='Points'
    $before.picker.chosenPoint=$target
    Assert-Picker (!(Get-PickerChoice $before $plan)) 'missing native stump flag is not proof'
    $target.stump=$true
    Assert-Picker (!(Get-PickerChoice $before $plan)) 'no credit for a stump on a standing tree route'
    $target.stump=$false
    Assert-Picker ($null -ne (Get-PickerChoice $before $plan)) 'positive standing tree evidence'
    $plan.repeatAt=$target.Clone()
    Assert-Picker ($null -ne (Get-PickerChoice $before $plan)) 'same tree offered to the other walker'
    $plan.repeatAt.end=@{x=8.1;y=1;z=0}
    Assert-Picker (!(Get-PickerChoice $before $plan)) 'another point cannot satisfy a repeated pickup'
    $plan.Remove('repeatAt')
    $target.Remove('stump')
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
function Test-PickerScript([string]$Operator,[string]$Vehicle,[bool]$Place,[switch]$Carried) {
    $folder=[IO.Path]::GetFullPath("$PSScriptRoot/../../artifacts/synthetic-picker/$Operator-$Vehicle-$Place")
    $null=[IO.Directory]::CreateDirectory($folder)
    [IO.File]::WriteAllText("$folder/mode.txt",'Controls')
    foreach ($side in 'Host','Guest') { [IO.File]::WriteAllText("$folder/$side.rescue.ndjson",'') }
    $people=@{Host=3;Guest=4}
    $vehicleId=10+$people[$Vehicle]
    $point=@{x=0;y=0;z=8}
    $base=@{x=0;y=0;z=0}
    $aim=if ($Operator -ceq $Vehicle) { 'aim-own' } else { 'aim-rear' }
    $sideSign=if ($Operator -ceq $Vehicle -or $Operator -ceq 'Host') { -1 } else { 1 }
    if ($Place) { $base=@{x=-1.25*$sideSign;y=0;z=13} }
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
        attached=$false;spent=0;correct=$false;step='';keys=@();length=8;z=0;checkpoints=@();moves=0;aimed=$false}
    function Move-RescueWalker($Dir,$Plan,$Goal,$Radius,$Holding) {
        if ($Plan.walker -ne $Operator -or $Plan.walker -eq $Plan.driver -or $Holding -or $Goal.z -ne 5) {
            throw 'Invalid setup for the walking view.'
        }
        $sim.moves++
        return $sim.pair
    }
    function Write-PickerFixture($Side,$Action,$Data,[int]$Offset=0) {
        $who=$people[$Side]
        $row=[ordered]@{run='synthetic';pid=200+$who;tick=[long](($sim.ms+$Offset)/20);owner=$who;truck=10+$who
            atMs=$sim.ms+$Offset;action=$Action;data=$Data}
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
            { $_ -cin 'aim-own','aim-rear' } {
                if ($_ -cne $aim -or $sim.moves -ne 2 -or $sim.screen -cne 'Anchor') { throw 'Wrong rear preview.' }
                $sim.aimed=$true
            }
            'cancel-tools' { $sim.screen='None' }
            'winch-menu' {
                if ($sim.stage -ne 'Closed') { throw 'Winch selection outside the wheel.' }
                $sim.stage='Sockets'
                $sim.correct=$false
            }
            menu {
                if ($sim.stage -eq 'Closed') { throw 'A neutral Q tap cannot enter the picker.' }
                $sim.stage='Closed'
                $sim.correct=$false
            }
            next { $sim.correct=!$sim.correct }
            use {
                if ($sim.screen -eq 'Anchor') {
                    if (!$sim.aimed) { throw 'Submitted the unaimed preview.' }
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
            reel { $sim.before=$sim.pair }
            pay { }
            drop { $sim.attached=$false }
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
            crew=$true;running=$true;both=$true;expiredWinchNotice=$false;mode=if ($operating) { 'Walking' } else { 'Driving' }
            state=switch ($screen) { Tools { 'StateSelectTool' } Anchor { 'StatePortableWinchAnchorPositioning' }
                default { 'StateGame' } };cars=@();picker=$picker;selectable=!$used
            people=@(@{owner=$people[$Operator];x=0;y=0;z=15})
            inventory=@{item=7;available=1-$used;equipped=1}
            tools=@{active=$screen -ne 'None';screen=$screen;charges=$used;placements=$used;item=7
                cursor=if ($sim.aimed) { $point } else { @{x=-12;y=0;z=12} }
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
            $view.cars+=@{owner=$truckOwner;id=10+$truckOwner;speed=0;local=$truckOwner -eq $id
                x=if (!$chosen) { 5*$sideSign } else { 0 };y=0
                z=if ($chosen) { $sim.z } else { 0 };throttle=0;kinematic=$false
                operation=@{id=$driverOp;player=$people[$Operator];cable=1}
                cable=@{generation=1;id=[int]$busy;attached=$busy;length=$c.length}
                stock=@{facing=@{x=0;y=0;z=1};pull=$driverOp -eq 31;extend=$driverOp -eq 32;release=$false;cable=$c;portable=$reg}}
        }
        if ($Carried) {
            $view.current=$vehicleId
            $view.people=foreach ($who in $people.Values) {
                @{owner=$who;x=0;y=0;z=15;seated=$who -eq $people[$Vehicle];carrying=$false
                    mesh=$true;supported=$true;drawnLayer=$true}
            }
        }
        return $view
    }
    function Wait-FieldFact($Dir,$Name,$Accept,$Timeout=8,$ToolUser='') {
        if (($sim.screen -ne 'None') -ne ($ToolUser -ceq $Operator)) { throw 'Unexpected synthetic tool user.' }
        $transition=$Name -ceq 'Q cable release packet settled'
        $intervals=if ($transition) {101,100,99} else {300,300,300,300,300,300}
        foreach ($n in 1..$intervals.Count) {
            $sim.ms+=$intervals[$n-1]
            $grant=0
            if ($n -le 2 -and $sim.step -eq 'reel') { $grant=31; $sim.length-=.2; $sim.z+=.12 }
            if ($n -le 2 -and $sim.step -eq 'pay') { $grant=32; $sim.length+=.2 }
            $sim.pair=@{Host=New-RouteView Host $grant;Guest=New-RouteView Guest $grant}
            if (!$sim.issued) { continue }
            if ($transition -and $n -eq 1) {
                # One remote network input came through at +101 ms, after
                # the stock cable was already disabled on both machines.
                ($sim.pair.Guest.cars | Where-Object id -eq $vehicleId).stock.release=$true
            }
            foreach ($part in 'Host','Guest') {
                if ($Operator -eq 'Guest' -and $Vehicle -eq 'Guest' -and $sim.step -in 'reel','pay') {
                    # The guest retires its own motor locally at key-up, then
                    # sees the host's retirement and accepted Stop. Relative
                    # times reproduce the first observed portable stroke.
                    $in=$sim.step -eq 'reel'
                    $button=if ($in) { 'ReelIn' } else { 'PayOut' }
                    $op=if ($in) { 31 } else { 32 }
                    $sequence=if ($in) { 9 } else { 11 }
                    $ctrl=@{Truck=@{NetworkId=$vehicleId;Generation=1};Cable=1;Grant=0;Operator=0}
                    $reply=@{action='Stop';Accepted=$true;Sender=$people.Guest;Sequence=$sequence+1;Ref=$op
                        Cable=1;truck=$vehicleId;generation=1}
                    if ($n -eq 1) {
                        if ($part -eq 'Guest') { Write-PickerFixture Guest key @{key=$button;Held=$true} -40 }
                        $ctrl.Grant=$op; $ctrl.Operator=$people.Guest
                        $reply.action=$button; $reply.Sequence=$sequence; $reply.Ref=0
                        Write-PickerFixture $part control $ctrl
                        Write-PickerFixture $part decision $reply
                    } elseif ($n -eq 3 -and $part -eq 'Host') {
                        Write-PickerFixture Host control $ctrl
                        Write-PickerFixture Host decision $reply
                    } elseif ($n -eq 3) {
                        Write-PickerFixture Guest key @{key=$button;Held=$false} -210
                        Write-PickerFixture Guest control $ctrl -208
                    } elseif ($n -eq 4 -and $part -eq 'Guest') {
                        Write-PickerFixture Guest control $ctrl -195
                        Write-PickerFixture Guest decision $reply -161
                    }
                } elseif ($n -eq 3 -and $sim.step -in 'reel','pay') {
                    Write-PickerFixture $part control @{Truck=@{NetworkId=$vehicleId;Generation=1};Cable=1;Grant=0;Operator=0}
                }
                Write-PickerFixture $part field $sim.pair[$part]
            }
        }
        if ($sim.step -eq 'reel') { $sim.after=$sim.pair }
        $sim.step=''
        if (!(& $Accept $sim.pair)) { throw "Synthetic state did not match $Name." }
        return $sim.pair
    }
    if ($Carried) {
        # The preview is cancelled before pickup. Observe one real placement
        # sequence in the replay and no Q clip, then a carried E clip.
        $first=Wait-FieldFact $folder initial { $true }
        $survey=@{}
        $survey[$Vehicle]=@{owner=$people[$Vehicle];truck=$vehicleId;sockets=@($slot);range=10;facing=@{z=1}}
        $plan=New-RescuePlan $first $Vehicle $survey -Portable -DirectUse
        $plan.directUse=$true
        $plan.home=10+$people[$Operator]
        $report=Start-CarryAnchor $folder $plan $survey $first
        Assert-Picker (($sim.keys -join ',') -ceq
            'tools,choose-anchor,cancel-tools,tools,choose-anchor,aim-rear,use,tools,cancel-tools,winch-menu,next,use,next,menu' -and
            $sim.issued -eq 0 -and $sim.spent -eq 1 -and $report.preview -ceq 'cancelled' -and
            $plan.anchor -eq 42 -and (Get-RescueDistance $plan.end $choice.end) -eq 0 -and
            (Get-RescueDistance $plan.end $plan.basePoint) -gt .2) 'bind the registered eyelet, not its base'
        $take=@{action='TakeHook';Accepted=$true;Sender=$people[$Operator];Sequence=7;Ref=0;Cable=0
            truck=$vehicleId;generation=1;socket=2;ObjectId=0;kind='None';end=$base}
        $clip=$take.Clone()
        $clip.action='Clip'; $clip.Sequence=8; $clip.ObjectId=42; $clip.kind='Portable'; $clip.end=$choice.end
        foreach ($role in 'Host','Guest') {
            Write-PickerFixture $role decision $take
            Write-PickerFixture $role decision $clip
        }
        Write-PickerFixture $Vehicle AttachToAnchorPoint $native
        Assert-Picker ((Complete-CarryAnchor $folder $plan $first) -eq 8) 'same E decision and charge on release'
        # The reader must keep both decisions in the same millisecond and
        # ignore an identical pickup just beyond the observation window.
        Write-PickerFixture $Vehicle decision $take 1
        $captured=@(Read-PickerActions $folder $plan $Vehicle $first $sim.pair)
        $later=@{}
        $later[$Vehicle]=@{atMs=$sim.ms+1}
        $withRepeat=@(Read-PickerActions $folder $plan $Vehicle $first $later)
        $serialized=$plan | ConvertTo-Json -Depth 12 -Compress
        $restored=$serialized | ConvertFrom-Json -AsHashtable -Depth 12
        Assert-Picker ((Assert-PickerActions $captured $restored $Vehicle -Carried) -eq 8) 'round-tripped carried plan'
        $checks=[ordered]@{
            'failed the direct portable route check.'={ $changed.directUse=$false }
            'has no take decision.'={ $records=@($targetClip) }
            'has duplicate take decisions.'={ $records=$withRepeat }
            'has no clip decision.'={ $records=@($source) }
            'has duplicate clip decisions.'={ $records+=@($targetClip) }
            'was not accepted.'={ $source.data.Accepted=$false }
            'must precede the clip.'={ $source.data.Sequence=8 }
            'has a manual selection reference.'={ $source.data.Ref=1 }
            'has the wrong walker.'={ $source.data.Sender++ }
            'has the wrong source truck or generation.'={ $source.data.generation++ }
            'has the wrong socket.'={ $source.data.socket++ }
            'has a destination.'={ $source.data.ObjectId=42 }
            'has no valid endpoint.'={ $source.data.end=$null }
            'missed the source point.'={ $source.data.end.x+=.25 }
        }
        foreach ($why in $checks.Keys) {
            $changed=$serialized | ConvertFrom-Json -AsHashtable -Depth 12
            $records=@($captured | ConvertTo-Json -Depth 12 -Compress | ConvertFrom-Json -AsHashtable -Depth 12)
            $source=$records | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'TakeHook' }
            $targetClip=$records | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'Clip' }
            . $checks[$why]
            $problem=''
            try { $null=Assert-PickerActions $records $changed $Vehicle -Carried } catch { $problem=$_.Exception.Message }
            Assert-Picker ($problem -ceq "E pickup on $Vehicle $why") 'specific pickup failure without private data'
        }
        foreach ($change in @('spent','replaced','manual','extra')) {
            switch ($change) {
                spent { $sim.pair[$Operator].tools.charges++ }
                replaced { (Get-AnchorRegistry $sim.pair[$Vehicle] $plan).id++ }
                manual { $sim.pair[$Operator].picker.requests++ }
                extra { Write-PickerFixture $Vehicle AttachToAnchorPoint $native }
            }
            $refused=$false
            try { $null=Complete-CarryAnchor $folder $plan $first } catch { $refused=$true }
            Assert-Picker $refused "reject $change after carried attachment"
            $sim.pair=@{Host=New-RouteView Host 0;Guest=New-RouteView Guest 0}
        }
        return
    }
    $report=Invoke-PickerRoute -Dir $folder -Walker $Operator -Driver $Vehicle -Portable:$Place
    $expected=if ($Place) { "tools,choose-anchor,cancel-tools,tools,choose-anchor,$aim,use,tools,cancel-tools," } else { '' }
    $expected+='winch-menu,next,use,next,menu,winch-menu,next,use,next,use,reel,pay,drop'
    Assert-Picker (($sim.keys -join ',') -ceq $expected) 'exact scripted key sequence'
    Assert-Picker ($report.status -ceq 'PASS' -and $report.sequence -eq 8 -and $report.truck -eq $vehicleId -and
        $report.loadedWinch.detached -and $report.loadedWinch.reel.activeSamples -eq 2 -and
        $report.loadedWinch.pay.activeSamples -eq 2 -and $sim.issued -eq 1 -and $sim.spent -eq [int]$Place) 'scripted outcome'
    $routePlan=Get-Content -Raw -LiteralPath "$folder/picker-$Operator-$Vehicle-$($choice.kind)-plan.json" |
        ConvertFrom-Json -AsHashtable
    $first=@{}
    if ($Operator -ceq 'Host' -and $Vehicle -ceq 'Host' -and $routePlan.anchor) {
        Assert-Picker ($report.loadedWinch.observerReleasePulses -eq 1 -and
            $report.loadedWinch.releaseSamples.Guest -ge 5) 'count release edge separately from neutral interval'
    }
    $first[$Vehicle]=@{atMs=0;cars=$sim.pair[$Vehicle].cars}
    $trace=@(Read-PickerActions $folder $routePlan $Vehicle $first $sim.pair)
    $record=$trace | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'Clip' }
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
    if ($Operator -eq 'Guest' -and $Vehicle -eq 'Guest') {
        Assert-Picker ($report.loadedWinch.pay.stopSequence -gt $report.loadedWinch.reel.stopSequence) 'ordered R and T receipts'
        foreach ($stroke in $report.loadedWinch.reel,$report.loadedWinch.pay) {
            Assert-Picker ($stroke.driverSettleMs -eq 208 -and $stroke.keyToHostMs -eq 210 -and
                $stroke.transitMs -eq 105 -and $stroke.confirmationMs -eq 349) 'first retirement remains the release clock'
        }
        $rows=@{}
        foreach ($part in 'Host','Guest') {
            $rows[$part]=@(Read-LoadInterval $folder $routePlan $part $sim.before $sim.after)
        }
        $replayed=Measure-LoadedStroke $rows.Host $routePlan Pulling 0 $rows.Guest
        Assert-Picker ($replayed.stopSequence -eq 10 -and $replayed.activeSamples -eq 2) 'same operation on both peers'
        $snapshot=$rows | ConvertTo-Json -Depth 16 -Compress
        foreach ($case in @(
            { $g[1].data.Grant++ }, { $h[0].data.Operator++ }, { $g[4].data.Cable++ },
            { $g[5].data.Truck.Generation++ }, { $g[5].data.Grant=31 }, { $g[3].data.Held=$true },
            { $g[0].data.key='PayOut' }, { $g[2].data.action='PayOut' }, { $h[1].data.action='PayOut' },
            { $g[2].data.Sequence-- }, { $h[2].data.Operator=1 }, { $h[3].data.Sender++ },
            { $g[6].data.Ref++ }, { $g[6].data.Sequence++ }, { $g[6].data.Accepted=$false },
            { $g[6].atMs+=452 }, { $g[5].atMs+=300 }, { $g[3].atMs-=200 },
            { $r.Guest[-1].motor=$g[0..5] }, { $r.Guest[-1].motor=$g[0,1,2,3,4,6] },
            { $r.Guest[-1].motor+=$g[5] }, { $r.Guest[2].operation.id++ },
            { $r.Guest[4].stock.pull=$true }, { $r.Guest[3].stock.pull=$true }
        )) {
            $r=$snapshot | ConvertFrom-Json -AsHashtable -Depth 16
            $g=$r.Guest[-1].motor; $h=$r.Host[-1].motor
            & $case
            $rejected=$false
            try { $null=Measure-LoadedStroke $r.Host $routePlan Pulling 0 $r.Guest } catch { $rejected=$true }
            Assert-Picker $rejected "reject inconsistent Guest retirement $case"
        }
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
        if ($operator -ne $vehicle) { Test-PickerScript $operator $vehicle $true -Carried }
    }
}
. "$PSScriptRoot/PlacementAim.Tests.ps1"
"PASS $assertions synthetic picker observations"
