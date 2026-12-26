#Requires -Version 7.2
# Reviewed reduction of ordinary solo observations on build 27598189.
# Coordinates are relative to the truck. All IDs are synthetic.
function New-EquipmentFixture {
    $point=@{x=0;y=0;z=8}
    function New-InventorySample($Phase,[int]$Count=1) {
        $portable=if ($Count) { @{id=0} } else { @{id=42;position=$point} }
        return @{action='tools';data=@{phase=$Phase;inventory=@{anchorItem=7;available=$Count;equipped=1};portable=$portable}}
    }
    New-InventorySample 'before'
    foreach ($attempt in 0,1,2) {
        @{action='PerformToolsMenuAction'}
        New-InventorySample 'tool menu' ([int]($attempt -lt 2))
        if ($attempt -eq 2) { break }
        @{action='PerformOperation';data=@{player=3;item=7;op='OpenPortableWinchAnchorUI'}}
        @{action='OpenPlacement';data=@{item=7}}
        @{action='CalculatePlacementValidity';data=@{item=7}}
        if ($attempt -eq 1) {
            @{action='PlaceObjectIfValidPoint';data=@{item=7;hit=$true;inside=$true;candidate=$point}}
            @{action='AskForItemConsumption';data=@{item=7;player=3}}
            @{action='PerformObjectPlacement';data=@{item=7;position=$point}}
        }
        @{action='ClosePlacement';data=@{item=7}}
        if ($attempt -eq 0) { New-InventorySample 'cancel' }
        else { New-InventorySample 'first attempt' 0 }
    }
}

function New-CableFixture([bool]$Portable) {
    $origin=@{x=0;y=0;z=0}
    $socket=@{index=if ($Portable){2}else{4};at=$origin;local=$origin}
    $end=@{x=0;y=if ($Portable){.943}else{0};z=8}
    $target=@{moving=$Portable;collider=$Portable;end=$end}
    $point=@{registered=42;target=$target;body=@{kinematic=$true}}
    function New-Measurement($Phase,$Motion,[double]$Length,[double]$Z) {
        $active=$Phase -notin 'before','detached'
        $cable=@{attached=$active;fixedPoint=!$Portable;state=if ($Portable){'AttachedToMovableObject'}else{'AttachedToStaticObject'}
            socketLocal=$origin;end=$end;length=$Length;motion=$Motion;stalled=$false;slipping=$false
            taut=$Motion -eq 'Pulling';tension=15000;normalized=.6}
        if ($Portable) {
            $cable.end=@{x=0;y=.943;z=0}
            $cable.mount=@{id=42;position=@{x=0;y=0;z=8};kinematic=$true;linear=0;angular=0;world=$end}
        }
        return @{action='sample';data=@{step=$Phase;position=@{x=0;y=0;z=$Z};dynamicBody=$true;throttle=0
            registry=@{id=42};cable=$cable}}
    }
    New-Measurement 'before' Still 0 0
    @{action='PerformWinchAction'}
    @{action='SelectCarWinchPoint';data=$socket}
    @{action='GatherPotentialAnchorPoints';data=@{filter=$false;socket=$socket}}
    @{action='GetCloseTrees';data=@{filter='Winchable';minDot='-Infinity';from=$origin;radius=10;vertical=20}}
    @{action='IsAnchorInRange';data=@{accepted=$true}}
    @{action='UpdatePotentialAnchorPoints';data=@{socket=$socket;filter=$false;count=4;nearPlacement=@($point)}}
    @{action='SelectWorldWinchPoint';data=@{target=$target;socket=$socket}}
    @{action='AttachToAnchorPoint';data=@{target=$target;local=$origin}}
    @{action='DetachOwnWinch';data=@{attached=$false}}
    foreach ($i in 1,2) { New-Measurement 'attached control' Still 8 0 }
    foreach ($i in 1,2) { New-Measurement 'stock reel' Pulling (8-.2*$i) (.12*$i) }
    foreach ($i in 1,2) { New-Measurement 'stock hold' Still 7.6 .24 }
    foreach ($i in 1,2) { New-Measurement 'stock payout' Extending (7.6+.2*$i) .24 }
    foreach ($i in 1,2) { New-Measurement 'stock hold after payout' Still 8 .24 }
    @{action='DetachOwnWinch';data=@{attached=$true}}
    New-Measurement 'detached' Still 8 .24
}

function Test-GroundFixture {
    # A rejected stock candidate clears to zero, leaving the actual cursor
    # hit intact. No input is justified by that zero point in isolation.
    $point=@{x=1;y=0;z=2}
    $report=@{item=7;outcome='REFUSED';reason='HasObstacleClearance';controls=1;seen=3
        point=$point;aimed=$true;submitted=$true}
    $hit=@{item=7;hit=$true;inside=$true;cursor=$point;candidate=@{x=0;y=0;z=0}}
    $baseline=@(
        @{action='PerformToolsMenuAction'}
        @{action='PerformOperation';data=@{op='OpenPortableWinchAnchorUI';player=3;item=7}}
        @{action='OpenPlacement';data=@{item=7}}
        @{action='pointer'}
        foreach ($i in 1..3) {
            @{action='HasObstacleClearance';data=@{ok=$false;point=$point}}
            @{action='CalculatePlacementValidity';data=$hit}
        }
        @{action='refusal control';data=@{item=7;point=$point;seen=3;reason='HasObstacleClearance'
            controls=0;aimed=$true;submitted=$false}}
        @{action='PlaceObjectIfValidPoint';data=$hit}
        @{action='HasObstacleClearance';data=@{ok=$false;point=$point}}
        @{action='CalculatePlacementValidity';data=$hit}
        @{action='ground result';data=$report}
        @{action='ClosePlacement';data=@{item=7}}
    )
    $seq=0
    foreach ($row in $baseline) { $row.sequence=++$seq }
    Assert-GroundActions $baseline 3 7 $report
    Assert-Route ($seq -eq 16) 'stock obstacle refusal timeline'
    $fixture=$baseline|ConvertTo-Json -Depth 9 -Compress
    foreach ($change in @({$call[1].data.player++},{$call[4].data.ok=$true},{$call[4].data.point.x++},
        {$call[5].data.hit=$false},{$call[7].data.cursor.z++},{$call[7].data.candidate.z++},
        {$call[9].data.inside=$false},{$call[10].data.seen=2},{$call[11].data.cursor.z++},
        {$call[11].data.candidate.x++},{$call[12].data.ok=$true},{$call[13].data.cursor.x++},
        {$call[14].data.controls=0},{$call[14].data.item++},{$call[14].data.seen++},{$call[15].action='OpenPlacement'},
        {$call[8].action='AskForItemConsumption'},{$call[8].action='PerformObjectPlacement'})) {
        $call=$fixture|ConvertFrom-Json -Depth 9 -AsHashtable
        & $change
        $failed=$false
        try { Assert-GroundActions $call 3 7 $report } catch { $failed=$true }
        Assert-Route $failed "reject refusal after $change"
    }
}

function Test-StockFixtures([string]$Dir) {
    Test-GroundFixture
    $tools=@(New-EquipmentFixture)
    $placed=Assert-StockEquipment $tools 3
    Assert-Route ($placed.id -eq 42) 'stock placement, cancellation and unavailable repeat'
    $fixture=$tools|ConvertTo-Json -Depth 9 -Compress
    foreach ($change in @({$call[3].data.player++},{$call[7].data.inventory.available=0},
        {$call[13].data.hit=$false},{$call[14].data.item++},{$call[14].data.player++},
        {$call[15].data.position.z++},{$call[17].data.inventory.available=1},{$call[-1].data.portable.id++},
        {$call[14],$call[15]=$call[15],$call[14]},{$call[6]=$call[14]})) {
        $call=$fixture|ConvertFrom-Json -Depth 9 -AsHashtable
        & $change
        $failed=$false
        try { $null=Assert-StockEquipment $call 3 } catch { $failed=$true }
        Assert-Route $failed "stock placement rejects $change"
    }
    foreach ($portable in $false,$true) {
        $events=@(New-CableFixture $portable)
        $plan=Get-StockCablePlan $events $placed $portable
        $summary=Measure-StockMotion $events $plan
        Assert-Route ($summary.tautSamples -eq 2 -and $summary.towardAnchorM -gt .2) 'stock loaded pull'
        $rows=$tools+$events+@(@{action='finished';data=@{issue=''}})
        $result=@{mode='Single';area='R1A1_Valley';run=Split-Path -Leaf $Dir;pid=1003;truck=503;owner=3
            completeTrace=$true;firstTick=10;tick=10+$rows.Count;gameplayDisabled=$true}
        $sequence=0
        $trace=foreach ($row in $rows) {
            $sequence++
            @{run=$result.run;pid=1003;truck=503;owner=3;sequence=$sequence;tick=10+$sequence
                action=$row.action;data=$row.data} | ConvertTo-Json -Compress -Depth 10
        }
        [IO.File]::WriteAllLines("$Dir/Host.stock.ndjson",[string[]]$trace)
        $summary=Get-StockReference $Dir $result $portable
        Assert-Route ($summary.repeat -ceq 'unavailable' -and $summary.replacement -ceq 'UNRUN') 'ordinary reference'
        foreach ($change in @({$id.owner++},{$id.run='other'},{$id.pid++},{$id.truck++},
            {$id.tick++},{$id.gameplayDisabled=$false},{$id.completeTrace=$false})) {
            $id=$result.Clone()
            & $change
            $failed=$false
            try { $null=Get-StockReference $Dir $id $portable } catch { $failed=$true }
            Assert-Route $failed "stock reference rejects $change"
        }
        $fixture=$events|ConvertTo-Json -Depth 9 -Compress
        foreach ($change in @({$call[3].data.filter=$true},{$call[4].data.filter='Other'},
            {$call[4].data.radius=12},{$call[5].data.accepted=$false},{$call[7].data.target.collider=!$portable},
            {$call[12].data.cable.stalled=$true},{$call[14].data.cable.stalled=$true},
            {$call[7].data.target.end.x++},{$call[8].data.local.y++},{$call[9].data.attached=$true},
            {$call[12].data.throttle=.1},{$call[12].data.cable.taut=$false},{$call[13].data.cable.slipping=$true},
            {$call[15].data.position.z=0},{$call[19].data.cable.length=7.6},{$call[-1].data.cable.attached=$true})) {
            $call=$fixture|ConvertFrom-Json -Depth 9 -AsHashtable
            & $change
            $failed=$false
            try {
                $plan=Get-StockCablePlan $call $placed $portable
                $null=Measure-StockMotion $call $plan
            } catch { $failed=$true }
            Assert-Route $failed "stock winch rejects $change"
        }
    }
}
