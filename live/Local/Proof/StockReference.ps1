#Requires -Version 7.2
# Build 27598189, disposable Emerald Lake start. These checks use the public
# game outcomes recorded by the test mod. No replay is a fresh game result.
function Assert-PortableActions($Events,[int]$Owner,[long]$Item,$Position) {
    $expected=@('PerformToolsMenuAction','PerformOperation','OpenPlacement','CalculatePlacementValidity','ClosePlacement',
        'PerformToolsMenuAction','PerformOperation','OpenPlacement','CalculatePlacementValidity','PlaceObjectIfValidPoint',
        'AskForItemConsumption','PerformObjectPlacement','ClosePlacement','PerformToolsMenuAction')
    $index=0
    foreach ($event in $Events) {
        $name=$event.action
        if ($name -cnotin $expected) { continue }
        $data=$event.data
        if ($name -cne 'PerformToolsMenuAction' -and $data.item -ne $Item) { throw "Different portable item at $name." }
        if ($name -ceq 'CalculatePlacementValidity' -and $index -gt 0 -and $expected[$index-1] -ceq $name) { continue }
        if ($index -ge $expected.Count -or $name -cne $expected[$index]) {
            throw "Portable action $name out of order at step $index."
        }
        if (($name -cin 'PerformOperation','AskForItemConsumption' -and $data.player -ne $Owner) -or
            ($name -ceq 'PerformOperation' -and $data.op -cne 'OpenPortableWinchAnchorUI')) {
            throw 'Different portable owner or operation.'
        }
        if ($name -ceq 'PlaceObjectIfValidPoint' -and ($data.inside -ne $true -or $data.hit -ne $true -or
            (Get-RescueDistance $data.candidate $Position) -gt .2)) { throw 'Placement candidate disagrees with registry.' }
        if ($name -ceq 'PerformObjectPlacement' -and (Get-RescueDistance $data.position $Position) -gt .2) {
            throw 'Stock placement and registered object differ.'
        }
        $index++
    }
    if ($index -ne $expected.Count) { throw "Missing portable action $($expected[$index])." }
}

function Assert-StockEquipment($Events,[int]$Owner) {
    $tools=@($Events | Where-Object action -CEQ 'tools' | ForEach-Object { $_.data })
    $phases=@('before','tool menu','cancel','tool menu','first attempt','tool menu')
    if ($tools.Count -eq 7) { $phases+='after portable release' }
    if ($tools.Count -ne $phases.Count) { throw 'Incomplete stock inventory sequence.' }
    $stock=$tools[4].portable
    $item=$tools[0].inventory.anchorItem
    if ($item -le 0 -or $stock.id -le 0 -or !(Test-RescuePoint $stock.position)) { throw 'Missing registered stock item.' }
    for ($i=0;$i -lt $tools.Count;$i++) {
        $sample=$tools[$i]
        $expected=if ($i -lt 4) { 1 } else { 0 }
        if ($sample.phase -cne $phases[$i] -or $sample.inventory.anchorItem -ne $item -or
            $sample.inventory.available -ne $expected -or $sample.inventory.equipped -ne 1 -or
            ($i -lt 4 -and $sample.portable.id -ne 0) -or ($i -ge 4 -and ($sample.portable.id -ne $stock.id -or
            (Get-RescueDistance $sample.portable.position $stock.position) -gt .2))) {
            throw "Unexpected stock inventory or registry at $($phases[$i])."
        }
    }
    Assert-PortableActions $Events $Owner $item $stock.position
    return $stock
}

function Get-StockCablePlan($Events,$Placed,[bool]$Portable) {
    $expected=@('PerformWinchAction','SelectCarWinchPoint','GatherPotentialAnchorPoints','GetCloseTrees',
        'IsAnchorInRange','UpdatePotentialAnchorPoints','SelectWorldWinchPoint','AttachToAnchorPoint','DetachOwnWinch','DetachOwnWinch')
    $actions=@($Events | Where-Object { $_.action -cin $expected })
    if (($actions.action -join ',') -cne ($expected -join ',')) { throw 'Unexpected ordinary winch selection order.' }
    $socket=$actions[1].data
    $trees=$actions[3].data
    $update=$actions[5].data
    $chosen=$actions[6].data
    $attach=$actions[7].data
    if ($socket.index -lt 1 -or $socket.index -ne $chosen.socket.index -or $update.socket.index -ne $socket.index -or
        $actions[2].data.socket.index -ne $socket.index -or $actions[2].data.filter -ne $false -or
        $trees.filter -cne 'Winchable' -or $trees.minDot -cne '-Infinity' -or
        $trees.radius -ne 10 -or $trees.vertical -ne 20 -or $actions[4].data.accepted -ne $true -or
        $update.filter -ne $false -or $update.count -lt 1 -or
        (Get-RescueDistance $socket.at $trees.from) -gt .2 -or (Get-RescueDistance $socket.local $attach.local) -gt .2 -or
        (Get-RescueDistance $chosen.target.end $attach.target.end) -gt .2 -or
        $chosen.target.moving -ne $Portable -or $attach.target.moving -ne $Portable -or
        $chosen.target.collider -ne $Portable -or $attach.target.collider -ne $Portable -or
        $actions[8].data.attached -ne $false -or $actions[9].data.attached -ne $true) {
        throw 'Ordinary winch selected a different socket, filter or world point.'
    }
    $plan=@{local=$socket.local;end=$chosen.target.end;socket=$socket.index}
    if ($Portable) {
        $candidates=@($update.nearPlacement | Where-Object { $_.registered -eq $Placed.id })
        if ($candidates.Count -ne 1 -or $candidates[0].body.kinematic -ne $true -or
            (Get-RescueDistance $candidates[0].target.end $plan.end) -gt .2) { throw 'Selected another portable object.' }
        $plan.anchor=$Placed.id
        $plan.basePoint=$Placed.position
    }
    return $plan
}

function Measure-StockMotion($Events,$Plan) {
    $samples=@($Events | Where-Object action -CEQ 'sample' | ForEach-Object { $_.data })
    $control=@($samples | Where-Object { $_.step -cin 'attached control','portable control' })
    $hold=@($samples | Where-Object step -CEQ 'stock hold')
    $paid=@($samples | Where-Object step -CEQ 'stock hold after payout')
    if ($control.Count -lt 2 -or $hold.Count -lt 2 -or $paid.Count -lt 2 -or
        $samples[0].cable.attached -ne $false -or $samples[-1].cable.attached -ne $false) {
        throw 'Missing stock control, hold or detach.'
    }
    if ($Plan.anchor) { $Plan.anchorLocal=$control[0].cable.end }
    $pull=0; $extend=0; $peak=0.0; $stall=0; $attached=$false; $released=$false
    foreach ($s in $samples) {
        $c=$s.cable
        if ($c.attached -eq $false) {
            if ($attached) { $released=$true }
            continue
        }
        if ($released -or !(Test-StockAttachment $c $Plan) -or $s.throttle -ne 0 -or $s.dynamicBody -ne $true -or
            $c.slipping -ne $false -or $c.stalled -isnot [bool] -or ($Plan.anchor -and $s.registry.id -ne $Plan.anchor)) {
            throw 'Conflicting stock body, engine, endpoint or object.'
        }
        $attached=$true
        if ($c.stalled) {
            if ($c.motion -cne 'Pulling') { throw 'Stock stall outside a pull.' }
            $stall++
            continue
        }
        if ($c.motion -ceq 'Pulling' -and $c.taut -and $c.tension -gt 0 -and $c.normalized -gt 0) {
            $pull++
            $peak=[math]::Max($peak,[double]$c.tension)
        }
        if ($c.motion -ceq 'Extending') { $extend++ }
    }
    $closer=(Get-RescueDistance $control[-1].position $Plan.end)-(Get-RescueDistance $hold[-1].position $Plan.end)
    if ($pull -lt 2 -or $extend -lt 2 -or !$released -or $closer -lt .1 -or
        (Get-RescueDistance $control[0].position $control[-1].position) -gt .05 -or
        $control[-1].cable.length-$hold[-1].cable.length -lt .02 -or $paid[-1].cable.length-$hold[-1].cable.length -lt .02 -or
        $control[-1].cable.motion -cne 'Still' -or $hold[-1].cable.motion -cne 'Still' -or $paid[-1].cable.motion -cne 'Still') {
        throw 'No controlled loaded pull, payout or neutral hold.'
    }
    return [ordered]@{socket=$Plan.socket; towardAnchorM=[math]::Round($closer,4); tautSamples=$pull; stalledSamples=$stall
        peakTension=$peak; beforeM=$control[-1].cable.length; pulledM=$hold[-1].cable.length; paidM=$paid[-1].cable.length}
}

function Read-EquipmentTrace([string]$File,$Result) {
    if ((Get-Item -LiteralPath $File).Length -gt 32MB) { throw 'Unexpected equipment trace size.' }
    $lastTick=$Result.firstTick
    $sequence=0
    Get-Content -LiteralPath $File | ForEach-Object {
        $row=$_|ConvertFrom-Json -AsHashtable -Depth 12
        $sequence++
        if ($row.run -cne $Result.run -or $row.pid -ne $Result.pid -or $row.owner -ne $Result.owner -or
            $row.truck -ne $Result.truck -or $row.sequence -ne $sequence -or $row.tick -lt $lastTick -or
            $row.tick -gt $Result.tick -or $row.action -cin 'error','unavailable','observer fault') {
            throw "Incomplete equipment observation at step $sequence."
        }
        $lastTick=$row.tick
        $row
    }
}

function Get-StockReference([string]$Dir,$Result,[bool]$Portable,[string]$WalkingDir) {
    if ($Result.completeTrace -ne $true -or $Result.issue -or $Result.mode -cne 'Single' -or $Result.gameplayDisabled -ne $true -or
        $Result.area -cne 'R1A1_Valley' -or $Result.owner -le 0 -or $Result.truck -le 0 -or $Result.firstTick -ge $Result.tick -or
        $Result.run -cne (Split-Path -Leaf $Dir)) { throw 'Stock baseline not available.' }
    $events=@(Read-EquipmentTrace "$Dir/Host.stock.ndjson" $Result)
    if ($events[-1].action -cne 'finished' -or $events[-1].data.issue -or $events[-1].tick -ne $Result.tick) {
        throw 'Missing final stock sample.'
    }
    $placed=Assert-StockEquipment $events $Result.owner
    $plan=Get-StockCablePlan $events $placed $Portable
    $observed=Measure-StockMotion $events $plan
    $observed.target=if ($Portable) { 'Portable' } else { 'Tree' }
    $observed.cancel='no cost'
    $observed.confirm='one item and one object'
    $observed.repeat='unavailable'
    $observed.replacement='UNRUN'
    $observed.rejectedTerrain='UNRUN'
    if ($WalkingDir) {
        $first=$events | Where-Object action -CEQ 'tools' | Select-Object -First 1
        Assert-WalkingEquipment $WalkingDir $first.data.inventory.anchorItem
        $observed.walkingTools='matched'
    }
    return $observed
}

function Assert-WalkingEquipment([string]$Dir,[long]$Item) {
    $plan=Get-Content -LiteralPath "$Dir/plan.json" -Raw | ConvertFrom-Json -AsHashtable
    $role=$plan.walker
    if ($role -cnotin 'Host','Guest' -or $plan.driver -ceq $role -or $plan.run -cne (Split-Path -Leaf $Dir) -or
        $plan.pids[$role] -ne [int](Get-Content -LiteralPath "$Dir/$role.pid" -Raw)) { throw 'Unknown walking user.' }
    $plan.item=$Item
    $placed=Get-Content -LiteralPath "$Dir/placed.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 12
    $plan.cursor=$placed[$role].tools.placedAt
    $plan.anchor=(Get-AnchorRegistry $placed.Host $plan).id
    foreach ($phase in 'cancelled','placed','exhausted') {
        $pair=Get-Content -LiteralPath "$Dir/$phase.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 12
        if (!(Test-PlacementStock $pair $plan ($phase -ne 'cancelled')) -or !(Test-PlacementMap $pair[$role])) {
            throw "Unexpected paired inventory, object or UI at $phase."
        }
    }
    $identity=@{run=$plan.run;pid=$plan.pids[$role];owner=$plan.people[$role];truck=$plan.home;firstTick=0;tick=[int]::MaxValue}
    $actions=@(Read-EquipmentTrace "$Dir/$role.rescue.ndjson" $identity)
    Assert-PortableActions $actions $plan.people[$role] $Item $plan.cursor
}
