# Called by PickerTrial.Tests.ps1. Relative offsets reproduce the two stock
# cabin defaults, one too far and one obstructed across the rear bumper.
function Test-PlacementAimScript([string]$Driver) {
    . "$PSScriptRoot/../../live/Local/Monitor.ps1"
    $walk=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $sign=if ($Driver -ceq 'Host') { 1 } else { -1 }
    $people=@{Host=1;Guest=2}
    $plan=@{driver=$Driver;walker=$walk;people=$people;pids=@{Host=201;Guest=202};run='picker'
        owner=$people[$Driver];truck=10+$people[$Driver];generation=1;home=10+$people[$walk];item=77}
    $socket=@{index=2;local=@{x=0;y=.48;z=-1.87};position=@{x=0;y=.5;z=0}}
    $survey=@{}
    $survey[$Driver]=@{sockets=@($socket);truck=$plan.truck;owner=$plan.owner;facing=@{x=0;y=0;z=1}
        range=10;disabled=$false;cable=@{attached=$false}}
    $survey[$walk]=@{position=@{x=5*$sign;y=0;z=2};truck=10+$people[$walk]}
    $original=if ($sign -eq 1) { @{x=-4.628;y=0;z=-.55} } else { @{x=-14.776;y=0;z=-.922} }
    $wanted=@{x=1.25*$sign;y=0;z=-5}
    $pair=@{Host=New-PickerView $true $false;Guest=New-PickerView $false $false}
    foreach ($v in $pair.Values) {
        $v.people=@(foreach ($n in 1,2) {
            @{owner=$n;seated=$n -eq $plan.owner;carrying=$false;mesh=$true;supported=$true;drawnLayer=$true;x=1;y=0;z=2}
        })
        $v.rig=@{}
        $v.current=10+$v.me
        $v.tick=1
        foreach ($car in $v.cars) { $car.kinematic=$false }
    }
    $pair[$Driver].mode='Driving'
    $walker=$pair[$walk]
    $walker.state='StatePortableWinchAnchorPositioning'
    $walker.inventory=@{item=77;available=1;equipped=1}
    $walker.tools=@{screen='Anchor';active=$true;charges=0;placements=0;item=77;cursor=$original}
    Assert-Picker (!(Test-RearPreview $pair $plan $survey)) "$Driver original unsafe preview"
    $sim=@{keys=@();reads=0}
    function Send-FieldAction($Dir,$Role,$Action) {
        if ($Role -cne $walk -or $Action -cne 'aim-rear') { throw 'Wrong rear aim action.' }
        $sim.keys+=$Action
        $walker.tools.cursor=$wanted
        $walker.atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1000
    }
    function Wait-FieldFact($Dir,$Name,$Accept,$Timeout=8,$ToolUser='') {
        $sim.reads++
        if ($ToolUser -cne $walk) { throw 'Wrong tool operator.' }
        $row=$pair|ConvertTo-Json -Depth 12 -Compress|ConvertFrom-Json -AsHashtable
        if ($sim.reads -eq 2) {
            Assert-Picker (!(& $Accept $row)) 'duplicate preview'
            $row[$walk].atMs+=200
            Assert-Picker (!(& $Accept $row)) 'stale tick'
            $row[$walk].tick+=10
            $row[$walk].tools.cursor.z+=.1
            Assert-Picker (!(& $Accept $row)) 'moving cursor'
            $row[$walk].tools.cursor.z=-5
        }
        if (!(& $Accept $row)) { throw "Synthetic rear aim failed at $Name" }
        return $row
    }
    $stable=Invoke-RearAim synthetic $plan $survey
    Assert-Picker ($sim.keys.Count -eq 1 -and $sim.reads -eq 2 -and $stable[$walk].tools.cursor.z -eq -5) "$Driver single local aim"
    foreach ($change in @(
        { $w.tools.cursor.x*=-1 }, { $w.tools.cursor.z=-.5 }, { $w.tools.cursor.x=0 },
        { $w.tools.cursor.z=-10 }, { $w.tools.cursor.y=[double]::NaN }, { $w.tools.cursor=$null },
        { $w.inventory.available=0 }, { $w.tools.item++ }, { $w.tools.active=$false },
        { $s[$Driver].sockets+=$socket }, { $s[$Driver].truck++ }, { $s[$Driver].range=4 },
        { $s[$Driver].facing.z=-1 }, { $s[$walk].truck++ }
    )) {
        $row=$stable|ConvertTo-Json -Depth 12|ConvertFrom-Json -AsHashtable
        $w=$row[$walk]
        $s=$survey|ConvertTo-Json -Depth 10|ConvertFrom-Json -AsHashtable
        Assert-Picker (Test-RearPreview $row $plan $s) 'unmodified rear candidate'
        & $change
        Assert-Picker (!(Test-RearPreview $row $plan $s)) "$Driver reject rear placement after $change"
    }
}
foreach ($driver in 'Host','Guest') { Test-PlacementAimScript $driver }

# Non-game numbers. A valid shape can propose a cap for manual review only.
function Test-StockKickReader {
    . "$PSScriptRoot/../../live/Local/Proof/Placement.ps1"
    $run='7'*32
    $rows=@(for ($i=0;$i -lt 55;$i++) {
        $z=if ($i -in 18..24) { ($i-17)*.01 } elseif ($i -ge 25) { .07 } else { 0.0 }
        @{run=$run;owner=1;truck=11;sequence=$i+1;time=$i*.04;tick=$i;step=.04;driving=$true
          calls=0;held=($i -in 16..19);bit=($i -eq 17);last=.72*[int]($i -ge 18)
          mass=1000;authority=$true;dynamicBody=$true;throttle=0;steering=0;cable=$false
          strength=1;scale=1;cooldown=1;maxSpeed=1;support=4;up=.97691554;meanUp=.984
          linear=@{x=0;y=0;z=.25*[int]($i -in 18..24)};angular=@{x=0;y=0;z=0};position=@{x=0;y=0;z=$z}
          forward=@{x=0;y=0;z=1};right=@{x=1;y=0;z=0};roof=@{x=0;y=1;z=0}}
    })
    $out=Measure-StockKick $rows $run
    Assert-Picker ($out.maxImpulseNs -eq 250 -and $out.edge -eq 19 -and $out.reviewRequired) 'measure single stock kick'
    $method=$rows | ConvertTo-Json -Depth 5 -Compress | ConvertFrom-Json -AsHashtable
    foreach ($r in $method) {
        $r.held=$r.bit=$r.confirmed=$r.performed=$false
        $r.calls=[int]($r.sequence -ge 19)
    }
    $direct=Measure-StockKick $method $run -KickMethod
    Assert-Picker ($direct.source -ceq 'CarKicker.Kick' -and $direct.maxImpulseNs -eq 250) 'label a separate native method trial'
    foreach ($change in @(
        {$copy[11].calls=1}, {$copy[21].calls=2}, {$copy[13].held=$true}, {$copy[19].performed=$true},
        {$copy[16].bit=$true}, {$copy[25].confirmed=$true}, {foreach ($r in $copy) {$r.calls=0}}
    )) {
        $copy=$method | ConvertTo-Json -Depth 5 -Compress | ConvertFrom-Json -AsHashtable
        & $change
        $failed=$false
        try { $null=Measure-StockKick $copy $run -KickMethod } catch { $failed=$true }
        Assert-Picker $failed "refuse unsupported method measurement $change"
    }
    foreach ($change in @(
        { $copy[17].bit=$false }, { $copy[38].held=$true }, { $copy[21].last=2 },
        { $copy[19].dynamicBody=$false }, { $copy[19].authority='false' }, { $copy[4].up=.7 },
        { $copy[4].meanUp=.979 }, { $copy[4].meanUp=1.02 }, { $copy[5].roof.y=.979 },
        { $copy[40].owner=1.0 }, { $copy[40].mass++ }, { $copy[40].truck++ }, { $copy[40].time++ }, { $copy[40].run='x' },
        { $copy[40].linear.x=[double]::NaN }, { $copy[53].linear.z=2 }, { $copy[20].throttle=.4 },
        { $copy[17].cable=$true }, { foreach ($row in $copy) { $row.linear.z=0 } }
    )) {
        $copy=$rows | ConvertTo-Json -Depth 5 -Compress | ConvertFrom-Json -AsHashtable
        & $change
        $failed=$false
        try { $null=Measure-StockKick $copy $run } catch { $failed=$true }
        Assert-Picker $failed "reject changed stock observation $change"
    }
}
Test-StockKickReader

function Test-PairedRepairReader([string]$Actor) {
    . "$PSScriptRoot/../../live/Local/Proof/Placement.ps1"
    $side=if ($Actor -ceq 'Host') { 'Guest' } else { 'Host' }
    $run='b'*32
    $before=@{}
    $trace=@{}
    foreach ($role in 'Host','Guest') {
        $n=if ($role -ceq 'Host') { 1 } else { 2 }
        $mine=$role -ceq $Actor
        $car=@{owner=$n;truck=10+$n;generation=4;damage=30;car=@{x=12*[int]$mine;y=0;z=2};
            inventory=@(@{id=7;equipped=2;available=2},@{id=9;equipped=1;available=1})}
        $before[$role]=@{run=$run;me=$n;pid=30+$n;crew=$true;both=$true;state='StateGame';atMs=100;
            mode='Driving';vehicleAction=$car}
    }
    $walker=$before[$Actor]
    $a=$walker.vehicleAction
    $b=$before[$side].vehicleAction
    $walker.state='StateCarRepair'
    $walker.mode='Walking'
    $a.actor=@{player=$a.owner;feet=@{x=0;y=0;z=0};eye=@{x=0;y=1.06;z=0};crouch=$true}
    $a.tool='Repair'
    $a.canRepair=$true
    $a.repairRange=5
    $a.quantity=2
    $a.item=7
    $a.buttons=@(@{target=$b.owner;truck=$b.truck;active=$true;enabled=$true})
    $after=$before | ConvertTo-Json -Depth 10 -Compress | ConvertFrom-Json -AsHashtable
    $after[$Actor].atMs=$after[$side].atMs=300
    $after[$side].vehicleAction.damage=4
    $after[$Actor].vehicleAction.inventory[0].available=1
    $after[$Actor].vehicleAction.receipt=@{
        actor=$a.owner;home=$a.truck;homeGeneration=4;target=$b.truck;targetGeneration=4;attempt=1;sequence=5;
        status='Applied';quantity=1;item=7;damage=4;eye=$a.actor.eye;contact=@{x=0;y=1;z=1}}
    function New-RepairFrame($Role,$Name,$Number,$Data) {
        $view=$before[$Role]
        @{run=$run;pid=$view.pid;owner=$view.me;truck=$view.vehicleAction.truck;sequence=$Number;
          atMs=130+10*$Number;action=$Name;data=$Data}
    }
    $healthy=@{actor=$a.owner;target=$b.owner;truck=$b.truck;reason='HealedByOther';amount=26}
    $trace[$Actor]=@(
        New-RepairFrame $Actor RepairButton 1 @{target=$b.owner;truck=$b.truck;item=7}
        New-RepairFrame $Actor RepairRequested 2 $healthy
        New-RepairFrame $Actor AskForItemConsumption 3 @{item=7;player=$a.owner}
    )
    $trace[$side]=@(
        New-RepairFrame $side RepairApplied 1 $healthy
        New-RepairFrame $side RepairChanged 2 $healthy
    )
    $score=Measure-PairedRepair $before $after $Actor $trace
    Assert-Picker ($score.charged -eq 1 -and $score.actor -eq $a.owner -and $score.damageAfter -eq 4 -and
        $score.reach.homeOutside -and $score.reach.walkerInside) "exclusive paired repair $Actor"
    $a.buttons[0].enabled=$false
    $reach=Measure-RepairReach $before $Actor
    Assert-Picker (!$reach.stockEnabled -and $reach.homeOutside) "disabled far-home repair remains observable $Actor"
    $a.buttons[0].enabled=$true
    $placement=@{action='PlacementDistance';owner=$a.owner;data=@{source=$a.car;actor=$a.actor;
        point=@{x=0;y=0;z=1};accepted=$false;item=8;distance=5}}
    $observed=Measure-PlacementReach $placement
    Assert-Picker (!$observed.stockAccepted -and $observed.sourceOutside -and $observed.walkerInside) "placement distance $Actor"
    $bundle=@{start=$before;finish=$after;events=$trace} | ConvertTo-Json -Compress -Depth 12
    foreach ($change in @(
        { $last.receipt.damage=30 }, { $last.receipt.actor=$b.owner }, { $last.receipt.attempt=0 },
        { $last.receipt.targetGeneration++ }, { $last.receipt.eye.y=1.55 }, { $last.receipt.status='Uncertain' },
        { $last.receipt.contact.z=6 }, { $last.receipt.quantity=2 }, { $last.damage-- },
        { $last.inventory[0].available=2 }, { $last.inventory[0].equipped++ }, { $last.inventory[1].available-- },
        { $other.inventory[0].available-- }, { $other.inventory[1].id=7 }, { $other.inventory=$null },
        { $other.damage=30 }, { $other.truck++ }, { $other.owner='2' }, { $other.damage=[double]::NaN },
        { $t.start[$Actor].vehicleAction.buttons[0].enabled=$false }, { $t.finish[$side].crew=$false },
        { $t.events[$Actor][0].data.target=$a.owner }, { $t.events[$Actor][2].data.player=$b.owner },
        { $t.events[$Actor]+=New-RepairFrame $Actor AskForItemConsumption 4 @{item=7;player=$a.owner} },
        { $t.events[$side][0].data.reason='HealedByPOI' }, { $t.events[$side][1].owner=$a.owner },
        { $t.events[$side][1].data.actor=$b.owner }, { $t.events[$side][1].action='unrelated' },
        { $t.events[$side][1].data.actor=[string]$a.owner }, { $t.start[$Actor].vehicleAction.quantity++ },
        { $t.events[$side][0].owner=[string]$b.owner }, { $t.events[$side][0].atMs=299 },
        { $t.events[$side]+=New-RepairFrame $side RepairApplied 3 $healthy },
        { $t.events[$side]=@() }, { $t.events[$side][0].run='other' }, { $t.events[$side][1].sequence++ }
    )) {
        $t=$bundle | ConvertFrom-Json -AsHashtable
        $last=$t.finish[$Actor].vehicleAction
        $other=$t.finish[$side].vehicleAction
        & $change
        $failed=$false
        try { $null=Measure-PairedRepair $t.start $t.finish $Actor $t.events } catch { $failed=$true }
        Assert-Picker $failed "reject $Actor repair after $change"
    }
}
foreach ($role in 'Host','Guest') { Test-PairedRepairReader $role }
