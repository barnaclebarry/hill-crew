#Requires -Version 7.2
# -Controls only. Source Exercise.ps1, Rescue.ps1 and StockReference.ps1
# first. The predicates below take a walker view or a synchronized pair.
function Test-PickerTarget($Actual,$Expected) {
    return ($Actual.truck -eq $Expected.truck -and $Actual.generation -eq $Expected.generation -and
        $Actual.socket -eq $Expected.socket -and $Actual.kind -ceq $Expected.kind -and
        $Actual.objectId -eq $Expected.objectId -and (Test-RescuePoint $Actual.end) -and
        (Test-RescuePoint $Expected.end) -and (Get-RescueDistance $Actual.end $Expected.end) -le .002)
}

function Test-PickerCandidate($View,$Target,[switch]$AllowNear) {
    $p=$View.picker
    $s=$p.selected
    if ($View.mode -cne 'Walking' -or !$s -or !$Target -or $p.awaiting -ne $false -or
        $s.truck -le 0 -or $s.generation -le 0 -or $s.index -lt 1 -or $s.index -gt 128 -or
        $s.owner -le 0 -or $s.range -le 0 -or ![double]::IsFinite($s.range) -or
        $s.truck -ne $Target.truck -or $s.index -ne $Target.socket -or $s.generation -ne $Target.generation -or
        !(Test-RescuePoint $p.hand) -or !(Test-RescuePoint $s.local) -or !(Test-RescuePoint $s.position) -or
        !(Test-RescuePoint $Target.end) -or !(($Target.kind -ceq 'Tree' -and $Target.objectId -eq 0) -or
        ($Target.kind -ceq 'Portable' -and $Target.objectId -gt 0))) { return $false }
    $from=Get-RescueDistance $s.position $Target.end
    $hand=Get-RescueDistance $p.hand $Target.end
    $matches=@($p.targets | Where-Object {
        (Test-RescuePoint $_.end) -and (Get-RescueDistance $_.end $Target.end) -le .2
    })
    $car=@($View.cars | Where-Object { $_.owner -eq $s.owner -and $_.id -eq $s.truck })
    return ($matches.Count -eq 1 -and (Test-PickerTarget $matches[0] $Target) -and
        $from -gt 0 -and $from -le $s.range+.001 -and ($AllowNear -or $hand -gt 1.5) -and
        [math]::Abs($matches[0].distance-$from) -lt .01 -and [math]::Abs($matches[0].handDistance-$hand) -lt .01 -and
        $car.Count -eq 1 -and $car[0].speed -le .5 -and $car[0].cable.generation -eq $s.generation -and
        $car[0].cable.attached -eq $false -and $car[0].stock.cable.attached -eq $false)
}

function Test-PickerIdle($Before,$After) {
    if (!$Before.picker -or !$After.picker -or $Before.mode -cne 'Walking' -or $After.mode -cne 'Walking' -or
        $After.run -cne $Before.run -or $After.pid -ne $Before.pid -or $After.me -ne $Before.me -or
        $After.atMs -le $Before.atMs -or $After.picker.requests -ne $Before.picker.requests -or
        $After.picker.awaiting -ne $false -or $After.picker.selected -or
        $After.picker.carrying -ne $Before.picker.carrying -or
        $After.tools.charges -ne $Before.tools.charges -or $After.tools.placements -ne $Before.tools.placements -or
        $After.cars.Count -ne 2 -or $Before.cars.Count -ne 2) { return $false }
    foreach ($car in $Before.cars) {
        $next=@($After.cars | Where-Object { $_.owner -eq $car.owner -and $_.id -eq $car.id })
        if ($next.Count -ne 1 -or $next[0].cable.generation -ne $car.cable.generation -or
            $next[0].cable.id -ne $car.cable.id -or $next[0].cable.attached -ne $car.cable.attached -or
            $next[0].stock.cable.attached -ne $car.stock.cable.attached) { return $false }
    }
    return $true
}

function Test-PickerAttached($Pair,[ValidateSet('Host','Guest')]$Walker,$Before,$Target,[switch]$AllowNear) {
    $view=$Pair[$Walker]
    if (!(Test-PickerCandidate $Before $Target -AllowNear:$AllowNear) -or $view.mode -cne 'Walking' -or
        $view.me -ne $Before.me -or $view.pid -ne $Before.pid -or $view.atMs -le $Before.atMs -or
        $view.picker.requests -ne $Before.picker.requests+1 -or $view.picker.awaiting -ne $false -or
        $view.picker.selected -or $view.picker.carrying -or !(Test-PickerTarget $view.picker.last $Target) -or
        $view.tools.charges -ne $Before.tools.charges -or $view.tools.placements -ne $Before.tools.placements) {
        return $false
    }
    $s=$Before.picker.selected
    $plan=@{truck=$s.truck;owner=$s.owner;generation=$s.generation;local=$s.local;end=$Target.end;anchor=$Target.objectId}
    if ($plan.anchor) {
        $placed=@($Before.cars | Where-Object { $_.stock.portable.id -eq $plan.anchor })
        if ($placed.Count -ne 1 -or !(Test-RescuePoint $placed[0].stock.portable.position)) { return $false }
        $plan.basePoint=$placed[0].stock.portable.position
    }
    $id=0
    foreach ($role in 'Host','Guest') {
        $sample=$Pair[$role]
        $car=Get-RescueCar $sample $plan
        if (!$sample.crew -or $sample.run -cne $Before.run -or $sample.server -ne ($role -eq 'Host') -or
            !$car -or $car.local -ne ($sample.me -eq $s.owner) -or $car.cable.generation -ne $s.generation -or
            $car.cable.id -le 0 -or ($id -and $id -ne $car.cable.id) -or $car.cable.attached -ne $true -or
            !(Test-StockAttachment $car.stock.cable $plan)) { return $false }
        $id=$car.cable.id
        $others=@($sample.cars | Where-Object id -ne $s.truck)
        if ($others.Count -ne 1 -or $others[0].stock.cable.attached -ne $false -or
            $others[0].cable.attached -ne $false) { return $false }
    }
    return $true
}

# -Controls only. The user of Tools owns the item, even when the chosen
# cable is on the other player's truck. Require both registries and exactly
# one item in the disposable cabin loadout before attempting a placement.
function Test-PickerEquipment($Pair,$Plan,[bool]$Spent) {
    $view=$Pair[$Plan.walker]
    $inventory=$view.inventory
    $tool=$view.tools
    $count=[int]$Spent
    if ($view.mode -cne 'Walking' -or $view.me -ne $Plan.people[$Plan.walker] -or
        $inventory.item -ne $Plan.item -or $inventory.available -ne 1-$count -or $inventory.equipped -ne 1 -or
        $tool.charges -ne $count -or $tool.placements -ne $count -or !(Test-FieldParked $Pair)) { return $false }
    foreach ($side in 'Host','Guest') {
        $sample=$Pair[$side]
        if ($sample.run -cne $Plan.run -or $sample.pid -ne $Plan.pids[$side] -or
            ($side -ne $Plan.walker -and ($sample.tools.charges -ne $Plan.peerCharges -or
                $sample.tools.placements -ne $Plan.peerPlacements))) { return $false }
        $entry=Get-AnchorRegistry $sample $Plan
        if (!$entry -or (!$Spent -and $entry.id -ne 0) -or ($Spent -and
            ($entry.id -le 0 -or ($Plan.anchor -and $entry.id -ne $Plan.anchor) -or
            !(Test-RescuePoint $entry.position) -or !(Test-RescuePoint $tool.placedAt) -or
            (Get-RescueDistance $entry.position $tool.placedAt) -gt .2))) { return $false }
    }
    return (!$Spent -or ($tool.chargedOwner -eq $view.me -and $tool.chargedItem -eq $Plan.item -and
        $tool.placedItem -eq $Plan.item -and (Get-RescueDistance $tool.placedAt $Plan.cursor) -le .2 -and
        (Get-AnchorRegistry $Pair.Host $Plan).id -eq (Get-AnchorRegistry $Pair.Guest $Plan).id))
}

function Get-PickerRearSurvey($Plan,$Start) {
    $view=$Start[$Plan.walker]
    $car=Get-RescueCar $view $Plan
    $source=@($view.cars | Where-Object local)
    $slots=@($view.picker.sockets | Where-Object {
        $_.truck -eq $Plan.truck -and $_.generation -eq $Plan.generation -and $_.owner -eq $Plan.owner -and
        [math]::Abs($_.local.x) -lt .5 -and $_.local.z -lt -1
    })
    if ($slots.Count -ne 1 -or $source.Count -ne 1 -or $source[0].id -ne $Plan.home -or
        $car.cable.generation -ne $Plan.generation -or !(Test-RescuePoint $car.stock.facing) -or
        $car.stock.facing.z -lt .9 -or $slots[0].range -le 0) { throw 'Missing rear Q placement geometry.' }
    $survey=@{}
    $survey[$Plan.walker]=@{truck=$Plan.home;position=$source[0]}
    $survey[$Plan.driver]=@{truck=$car.id;owner=$car.owner;position=$car;facing=$car.stock.facing
        sockets=$slots;range=$slots[0].range;cable=$car.stock.cable}
    return $survey
}

function Invoke-PickerEquipment([string]$Dir,$Plan,$Start) {
    $walker=$Plan.walker
    $Plan.item=$Start[$walker].inventory.item
    if ($Plan.item -le 0 -or !(Test-PickerEquipment $Start $Plan $false)) {
        throw 'Q Tools requires one equipped and available portable anchor and an empty personal registry.'
    }
    $survey=Get-PickerRearSurvey $Plan $Start
    Move-RearView $Dir $Plan $survey $Start
    foreach ($step in 'cancel','place','repeat') {
        $repeat=$step -eq 'repeat'
        Send-FieldAction $Dir $walker tools
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $tools=Wait-FieldFact $Dir 'Q Tools on the walking operator' { param($s)
            $v=$s[$walker]
            $v.atMs -gt $released+800 -and $v.state -ceq 'StateSelectTool' -and $v.tools.active -and
                $v.tools.screen -ceq 'Tools' -and (Test-PickerEquipment $s $Plan $repeat)
        } -ToolUser $walker
        Save-RescueCheckpoint $Dir "$($Plan.tag)-tools-$step" $tools
        if ($tools[$walker].selectable -ne (-not $repeat)) { throw 'The native Tools choice disagrees with stock.' }
        if (!$repeat) {
            Send-FieldAction $Dir $walker choose-anchor
            $preview=Wait-FieldFact $Dir 'the equipped item in a native preview' { param($s)
                $v=$s[$walker]
                $v.state -ceq 'StatePortableWinchAnchorPositioning' -and $v.tools.screen -ceq 'Anchor' -and
                    $v.tools.active -and $v.tools.item -eq $Plan.item -and $v.atMs -gt $tools[$walker].atMs+1200 -and
                    (Test-PickerEquipment $s $Plan $false)
            } -ToolUser $walker
            if ($step -eq 'place') {
                Save-RescueCheckpoint $Dir "$($Plan.tag)-preview-default" $preview
                $preview=Invoke-RearAim $Dir $Plan $survey -Picker
            }
            Save-RescueCheckpoint $Dir "$($Plan.tag)-preview-$step" $preview
        }
        if ($step -eq 'place') {
            $Plan.cursor=$preview[$walker].tools.cursor
            if (!(Test-RescuePoint $Plan.cursor)) { throw 'Stock preview has no placement hit.' }
            Send-FieldAction $Dir $walker use
        } else { Send-FieldAction $Dir $walker cancel-tools }
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $result=Wait-FieldFact $Dir "walking after portable $step with correct stock and registry" { param($s)
            $s[$walker].atMs -gt $released+900 -and !$s[$walker].tools.active -and
                (Test-PickerEquipment $s $Plan ($step -ne 'cancel'))
        }
        Save-RescueCheckpoint $Dir "$($Plan.tag)-$step" $result
        if ($step -eq 'place') {
            $entry=Get-AnchorRegistry $result.Host $Plan
            $Plan.anchor=$entry.id
            $Plan.basePoint=$entry.position
        }
    }
    return $result
}

function Wait-PickerPage([string]$Dir,$Plan,[string]$Stage) {
    $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    return Wait-FieldFact $Dir "Q picker $Stage" { param($s)
        $view=$s[$Plan.walker]
        $view.atMs -gt $released+125 -and $view.mode -ceq 'Walking' -and $view.run -ceq $Plan.run -and
            $view.pid -eq $Plan.pids[$Plan.walker] -and $view.picker.stage -ceq $Stage -and
            $view.picker.awaiting -eq $false -and $view.picker.requests -eq $Plan.requests -and
            !$view.picker.carrying -and (Test-FieldParked $s)
    }
}

function Get-PickerChoice($View,$Plan) {
    $p=$View.picker
    $chosen=$p.chosenPoint
    if (!$chosen -or $p.stage -cne 'Points' -or !(Test-RescuePoint $chosen.end) -or
        $p.selected.owner -ne $Plan.owner -or $p.selected.truck -ne $Plan.truck -or
        $p.selected.generation -ne $Plan.generation -or $p.selected.index -ne $Plan.socket) { return }
    $matching=@($p.targets | Where-Object {
        $_.kind -ceq $chosen.kind -and $_.objectId -eq $chosen.objectId -and $_.objectId -eq $Plan.anchor -and
        (!$Plan.standing -or ($_.kind -ceq 'Tree' -and $_.stump -is [bool] -and !$_.stump)) -and
        (Get-RescueDistance $_.end $chosen.end) -le .002 -and (Test-PickerCandidate $View $_)
    })
    if ($matching.Count -eq 1) { return $matching[0] }
}

# Drive the actual chooser with Q, Tab and E. Never call SelectSocket or
# SelectTarget from the exercise. Cycle at most once over the displayed choices.
function Select-PickerPoint([string]$Dir,$Plan) {
    $walker=$Plan.walker
    Send-FieldAction $Dir $walker winch-menu
    $page=Wait-PickerPage $Dir $Plan Sockets
    $limit=$page[$walker].picker.sockets.Count
    for ($i=0;$i -le $limit;$i++) {
        $current=$page[$walker].picker.chosenSocket
        if ($current.truck -eq $Plan.truck -and $current.generation -eq $Plan.generation -and
            $current.index -eq $Plan.socket) { break }
        if ($i -eq $limit) { throw 'Q never highlighted the selected truck and socket.' }
        Send-FieldAction $Dir $walker next
        $page=Wait-PickerPage $Dir $Plan Sockets
    }
    Save-RescueCheckpoint $Dir "$($Plan.tag)-socket" $page
    Send-FieldAction $Dir $walker use
    $page=Wait-PickerPage $Dir $Plan Points
    $limit=$page[$walker].picker.targets.Count
    for ($i=0;$i -le $limit;$i++) {
        $view=$page[$walker]
        $target=Get-PickerChoice $view $Plan
        if ($target) { return $page }
        if ($i -eq $limit -or !@($view.picker.targets | Where-Object {
            $_.objectId -eq $Plan.anchor -and (!$Plan.standing -or
                ($_.kind -ceq 'Tree' -and $_.stump -is [bool] -and !$_.stump)) -and (Test-PickerCandidate $view $_)
        }).Count) { throw 'No unambiguous eligible point beyond hand reach for this socket.' }
        Send-FieldAction $Dir $walker next
        $page=Wait-PickerPage $Dir $Plan Points
    }
}

function Read-PickerActions([string]$Dir,$Plan,[string]$Role,$Start,$Finish) {
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpectedly long picker trace.' }
    $first=$Start[$Role].atMs
    $last=$Finish[$Role].atMs
    $truck=($Start[$Role].cars | Where-Object local).id
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if ($line.Contains('"action":"field"') -or $line -notmatch '^\{[^{}]*"atMs":(\d+)') { continue }
        if ([long]$Matches[1] -lt $first -or [long]$Matches[1] -gt $last) { continue }
        $row=$line | ConvertFrom-Json -AsHashtable -Depth 12
        if ($row.run -cne $Plan.run -or $row.pid -ne $Plan.pids[$Role] -or
            $row.owner -ne $Plan.people[$Role] -or $row.truck -ne $truck -or
            $row.action -cin 'observer fault','error','unavailable','PerformWinchAction','RequestWinchPointSelection') {
            throw "Unexpected stock UI or trace identity on $Role."
        }
        $row
    }
}

function Assert-PickerActions($Events,$Plan,[string]$Role,[switch]$Carried) {
    $decisions=@($Events | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'Clip' })
    $issued=@($Events | Where-Object action -CEQ 'AttachToAnchorPoint')
    $portable=$Plan.anchor -gt 0
    if ($Carried) {
        $takes=@($Events | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'TakeHook' })
        # Check for both decisions before comparing their sequence numbers.
        if (!$portable -or !$Plan.directUse) { throw "E pickup on $Role failed the direct portable route check." }
        if (!$takes.Count) { throw "E pickup on $Role has no take decision." }
        if ($takes.Count -gt 1) { throw "E pickup on $Role has duplicate take decisions." }
        if (!$decisions.Count) { throw "E pickup on $Role has no clip decision." }
        if ($decisions.Count -gt 1) { throw "E pickup on $Role has duplicate clip decisions." }
        $take=$takes[0].data
        if ($take.Accepted -ne $true) { throw "E pickup on $Role was not accepted." }
        if ($take.Sequence -le 0 -or $take.Sequence -ge $decisions[0].data.Sequence) {
            throw "E pickup on $Role must precede the clip."
        }
        if ($take.Ref -ne 0) { throw "E pickup on $Role has a manual selection reference." }
        if ($take.Sender -ne $Plan.people[$Plan.walker]) { throw "E pickup on $Role has the wrong walker." }
        if ($take.truck -ne $Plan.truck -or $take.generation -ne $Plan.generation) {
            throw "E pickup on $Role has the wrong source truck or generation."
        }
        if ($take.socket -ne $Plan.socket) { throw "E pickup on $Role has the wrong socket." }
        if ($take.kind -cne 'None' -or $take.ObjectId -ne 0) { throw "E pickup on $Role has a destination." }
        if (!(Test-RescuePoint $take.end)) { throw "E pickup on $Role has no valid endpoint." }
        if ((Get-RescueDistance $take.end $Plan.origin) -gt .2) { throw "E pickup on $Role missed the source point." }
    }
    $decision=$decisions[0].data
    $kind=if ($portable) { 'Portable' } else { 'Tree' }
    if ($decisions.Count -ne 1 -or $decision.Accepted -ne $true -or $decision.Sender -ne $Plan.people[$Plan.walker] -or
        $decision.Sequence -le 0 -or $decision.Ref -ne [int](!$Carried) -or $decision.Cable -ne 0 -or
        $decision.truck -ne $Plan.truck -or $decision.generation -ne $Plan.generation -or
        $decision.socket -ne $Plan.socket -or $decision.kind -cne $kind -or $decision.ObjectId -ne $Plan.anchor -or
        (Get-RescueDistance $decision.end $Plan.end) -gt .002 -or $issued.Count -ne [int]($Role -eq $Plan.driver)) {
        throw "Missing, duplicate or mismatched clip action on $Role."
    }
    if ($issued.Count) {
        $call=$issued[0].data
        if ($call.target.moving -ne $portable -or $call.target.collider -ne $portable -or
            (Get-RescueDistance $call.local $Plan.local) -gt .2 -or
            (Get-RescueDistance $call.target.end $Plan.end) -gt .2) { throw 'Native attachment changed endpoints.' }
    }
    if ($portable -and $Role -eq $Plan.walker) {
        Assert-PortableActions $Events $Plan.people[$Role] $Plan.item $Plan.basePoint
    } elseif (@($Events | Where-Object action -CIn 'PerformToolsMenuAction','PerformObjectPlacement','AskForItemConsumption').Count) {
        throw "Unexpected equipment action on $Role."
    }
    return $decision.Sequence
}

function Test-PickerHold($Pair,$Plan,$Before,$Target) {
    if (!(Test-PickerAttached $Pair $Plan.walker $Before $Target) -or !(Test-FieldParked $Pair)) { return $false }
    foreach ($side in 'Host','Guest') {
        $car=Get-RescueCar $Pair[$side] $Plan
        if (!(Test-CableReading $car $Plan) -or ($Plan.anchor -and !(Test-AnchorRegistry $Pair[$side] $Plan)) -or
            $car.operation.id -ne 0 -or $car.throttle -ne 0 -or
            $car.stock.cable.motion -cne 'Still' -or $car.stock.pull -ne $false -or
            $car.stock.extend -ne $false -or $car.stock.release -ne $false -or
            [math]::Abs($car.cable.length-$car.stock.cable.length) -gt .05) { return $false }
    }
    $hostCar=Get-RescueCar $Pair.Host $Plan
    $guestCar=Get-RescueCar $Pair.Guest $Plan
    return ((Get-RescueDistance $hostCar $guestCar) -le .2 -and
        [math]::Abs($hostCar.stock.cable.length-$guestCar.stock.cable.length) -le .05)
}

function Test-PickerDetached($Pair,$Plan) {
    if (!(Test-FieldParked $Pair) -or !$Pair[$Plan.driver].rig['rig-detach'] -or
        $Pair[$Plan.walker].picker.requests -ne $Plan.requests+1) { return $false }
    foreach ($side in 'Host','Guest') {
        if (!(Test-ReleasedCar (Get-RescueCar $Pair[$side] $Plan) $Plan)) { return $false }
    }
    return $true
}

# Reuse the loaded-rescue evidence reader and physics thresholds. Its original
# carry and remote-only prerequisites do not apply to a manual or own-truck clip.
function Invoke-PickerStroke([string]$Dir,$Plan,$Before,$Target) {
    $walker=$Plan.walker
    $driver=$Plan.driver
    $control=Wait-FieldFact $Dir 'Q cable stationary' { param($s) Test-PickerHold $s $Plan $Before $Target }
    $prior=Wait-FieldFact $Dir 'Q cable at rest before R' { param($s)
        $s.Host.atMs -gt $control.Host.atMs+1250 -and (Test-PickerHold $s $Plan $Before $Target)
    }
    $drift=0.0
    foreach ($side in 'Host','Guest') {
        $rows=@(Read-LoadInterval $Dir $Plan $side $control $prior)
        foreach ($row in $rows) {
            if ($row.operation.id -ne 0 -or $row.stock.cable.motion -cne 'Still' -or
                [math]::Abs($row.stock.cable.length-$rows[0].stock.cable.length) -gt .02) { throw 'Motion before R.' }
            $drift=[math]::Max($drift,(Get-RescueDistance $row $rows[0]))
        }
    }
    if ($drift -gt .05) { throw 'Parked truck drift exceeded 5 cm.' }
    $result=[ordered]@{controlDriftM=$drift}
    $parked=($prior.Host.cars | Where-Object id -ne $Plan.truck).owner
    foreach ($step in 'reel','pay') {
        $direction=if ($step -eq 'reel') { 'Pulling' } else { 'Extending' }
        $marker=if ($step -eq 'reel') { 'rig-reel-in' } else { 'rig-pay-out' }
        Send-FieldAction $Dir $walker $step
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $after=Wait-FieldFact $Dir "$step followed by neutral" { param($s)
            $s.Host.atMs -gt $released+900 -and $s.Guest.atMs -gt $released+900 -and
                $s[$driver].rig[$marker] -and ($driver -eq $walker -or $s[$driver].rig['rig-remote-control']) -and
                $s[$driver].rig['rig-stop'] -and (Test-PickerHold $s $Plan $Before $Target)
        } 12
        Save-RescueCheckpoint $Dir "$($Plan.tag)-$step" $after
        $server=@(Read-LoadInterval $Dir $Plan Host $prior $after)
        $guest=@(Read-LoadInterval $Dir $Plan Guest $prior $after)
        $ownerSamples=if ($driver -eq 'Guest') { $guest }
        $result[$step]=Measure-LoadedStroke $server $Plan $direction $drift $ownerSamples
        $ids=@($guest | Where-Object { $_.operation.id -gt 0 } | ForEach-Object { $_.operation.id } | Sort-Object -Unique)
        if ($ids.Count -ne 1 -or $ids[0] -ne $result[$step].operation -or
            [math]::Abs($result[$step].toM-$guest[-1].stock.cable.length) -gt .05 -or
            !(Test-FieldStill $prior $after $parked)) { throw 'Operation, length or idle truck changed.' }
        $prior=$after
    }
    if ($result.reel.operation -eq $result.pay.operation) { throw 'R and T reused one operation.' }
    if ($driver -eq 'Guest' -and $walker -eq 'Guest' -and $result.pay.stopSequence -le $result.reel.stopSequence) {
        throw 'T did not retire after R.'
    }
    # Exercise the same unmodified X key that a walking player uses.
    Send-FieldAction $Dir $walker drop
    $clear=Wait-FieldFact $Dir 'Q cable release' { param($s) Test-PickerDetached $s $Plan }
    $done=Wait-FieldFact $Dir 'sustained Q cable release' { param($s)
        $s.Host.atMs-$clear.Host.atMs -ge 1000 -and $s.Guest.atMs-$clear.Guest.atMs -ge 1000 -and
            (Test-PickerDetached $s $Plan)
    }
    $result.releaseSamples=[ordered]@{}
    foreach ($side in 'Host','Guest') {
        $rows=@(Read-LoadInterval $Dir $Plan $side $clear $done -Detached | Where-Object { !$_.repeated })
        if ($rows.Count -lt 5 -or $rows[-1].tick-$rows[0].tick -lt 25 -or $rows[-1].atMs-$rows[0].atMs -lt 1000) {
            throw "Incomplete $side release."
        }
        $result.releaseSamples[$side]=$rows.Count
    }
    Save-RescueCheckpoint $Dir "$($Plan.tag)-detached" $done
    $result.detached=$true
    return $result
}

function Test-PickerStart($Pair,[string]$Walker,[string]$Peer) {
    $view=$Pair[$Walker]
    if (!(Test-FieldParked $Pair) -or $view.mode -cne 'Walking' -or $Pair[$Peer].mode -cne 'Driving' -or
        $view.picker.stage -cne 'Closed' -or $view.picker.carrying -ne $false -or
        $view.picker.awaiting -ne $false -or $view.picker.selected -or $null -eq $view.picker.requests -or
        $Pair.Host.run -cne $Pair.Guest.run -or $Pair.Host.me -eq $Pair.Guest.me) { return $false }
    foreach ($side in 'Host','Guest') {
        $sample=$Pair[$side]
        if (!$sample.crew -or $sample.server -ne ($side -eq 'Host') -or $sample.tools.active -or
            $sample.state -cne 'StateGame' -or @($sample.cars | Where-Object local).Count -ne 1) { return $false }
        foreach ($car in $sample.cars) {
            if ($car.local -ne ($sample.me -eq $car.owner) -or $car.cable.generation -le 0 -or
                $car.cable.id -ne 0 -or $car.cable.attached -ne $false -or $car.stock.cable.attached -ne $false -or
                $car.operation.id -ne 0 -or $car.throttle -ne 0) { return $false }
        }
    }
    return $true
}

# Begin after exit near two stationary starter trucks. Driver always denotes
# the selected truck's input owner, including the operator's own parked truck.
function Invoke-PickerRoute([string]$Dir,[ValidateSet('Host','Guest')][string]$Walker,
        [ValidateSet('Host','Guest')][string]$Driver,[switch]$Portable,[switch]$HoldOnly,[switch]$Standing) {
    if ($Standing -and ($Portable -or $HoldOnly)) { throw 'Choose exactly one field target.' }
    if ($HoldOnly -and ($Portable -or $Driver -cne $Walker -or ![IO.File]::Exists("$Dir/traverse"))) {
        throw 'A held test cable requires a traversal run and the walking player''s own truck.'
    }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'Requires a Controls run.' }
    $peer=if ($Walker -eq 'Host') { 'Guest' } else { 'Host' }
    $kind=if ($Portable) { 'Portable' } else { 'Tree' }
    $tag="picker-$Walker-$Driver-$kind"
    $stage='parked trucks'
    try {
        $start=Wait-FieldFact $Dir 'walking with two free winches' { param($s) Test-PickerStart $s $Walker $peer }
        $owner=$start[$Driver].me
        $selected=@($start[$Walker].cars | Where-Object owner -eq $owner)
        $personal=@($start[$Walker].cars | Where-Object local)
        if ($selected.Count -ne 1 -or $personal.Count -ne 1) { throw 'Ambiguous truck identity.' }
        $plan=@{tag=$tag;standing=[bool]$Standing;run=$start.Host.run;driver=$Driver;walker=$Walker;owner=$owner;truck=$selected[0].id
            generation=$selected[0].cable.generation;cable=0;home=$personal[0].id;anchor=0
            requests=$start[$Walker].picker.requests;people=@{Host=$start.Host.me;Guest=$start.Guest.me}
            pids=@{Host=$start.Host.pid;Guest=$start.Guest.pid};focusedWalker=$false
            peerCharges=$start[$peer].tools.charges;peerPlacements=$start[$peer].tools.placements}
        Save-RescueCheckpoint $Dir "$tag-start" $start
        $open=$start
        if ($Portable) {
            $stage='Q Tools, cancel, E placement and empty stock'
            $open=Invoke-PickerEquipment $Dir $plan $start
        }
        $stage='starter socket'
        $sockets=@($open[$Walker].picker.sockets | Where-Object {
            $_.truck -eq $plan.truck -and $_.generation -eq $plan.generation -and $_.owner -eq $plan.owner -and
            [math]::Abs($_.local.x) -lt .5 -and (($Portable -and $_.local.z -lt -1) -or
                (!$Portable -and $_.local.z -gt 1))
        })
        if ($sockets.Count -ne 1) { throw 'Missing or ambiguous starter socket on the chosen truck.' }
        $plan.socket=$sockets[0].index
        $stage='Q cancel'
        $preview=Select-PickerPoint $Dir $plan
        Save-RescueCheckpoint $Dir "$tag-preview" $preview
        Send-FieldAction $Dir $Walker menu
        $closed=Wait-PickerPage $Dir $plan Closed
        if (!(Test-PickerIdle $preview[$Walker] $closed[$Walker])) { throw 'Q cancel changed stock or a cable.' }
        Save-RescueCheckpoint $Dir "$tag-cancelled" $closed
        $stage='Q reopen and E confirm'
        $display=Select-PickerPoint $Dir $plan
        $before=$display[$Walker]
        $target=Get-PickerChoice $before $plan
        if (!$target) { throw 'Missing selected point.' }
        $plan.end=$target.end
        $plan.local=$before.picker.selected.local
        $plan.origin=$before.picker.selected.position
        Save-RescueCheckpoint $Dir "$tag-before" $display
        Send-FieldAction $Dir $Walker use
        $attached=Wait-FieldFact $Dir 'one manual request and both native endpoints' { param($s)
            Test-PickerAttached $s $Walker $before $target
        }
        $car=Get-RescueCar $attached.Host $plan
        $plan.cable=$car.cable.id
        if ($Portable) { $plan.anchorLocal=$car.stock.cable.end }
        $settled=Wait-FieldFact $Dir 'stable clip after releasing E' { param($s)
            $s.Host.atMs -gt $attached.Host.atMs+800 -and $s.Guest.atMs -gt $attached.Guest.atMs+800 -and
                (Test-PickerHold $s $plan $before $target)
        }
        Save-RescueCheckpoint $Dir "$tag-attached" $settled
        [IO.File]::WriteAllText("$Dir/$tag-plan.json",($plan | ConvertTo-Json -Depth 6 -Compress))
        $stage='stock call and matching decisions'
        foreach ($side in 'Host','Guest') {
            $events=@(Read-PickerActions $Dir $plan $side $start $settled)
            $sequence=Assert-PickerActions $events $plan $side
            if ($side -eq 'Host') { $issued=$sequence }
            elseif ($sequence -ne $issued) { throw 'Clip decision sequence disagrees.' }
        }
        if ($HoldOnly) { return @{plan=$plan;settled=$settled} }
        $stage='R pull, T extend, release and detach'
        $stroke=Invoke-PickerStroke $Dir $plan $before $target
        return [ordered]@{status='PASS';operator=$Walker;driver=$Driver;truck=$plan.truck;cable=$plan.cable
            socket=$plan.socket;kind=$kind;objectId=$plan.anchor;distanceM=$target.distance;handM=$target.handDistance
            point=if ($Portable) { 'Portable' } elseif ($target.stump -isnot [bool]) { 'Unknown' }
                elseif ($target.stump) { 'Stump' } else { 'Standing' }
            cancel='PASS';placement=if ($Portable) { 'PASS' } else { 'UNRUN' }
            sequence=$issued;loadedWinch=$stroke;online='UNRUN'}
    } catch {
        $errorText=$_.Exception.Message
        $failure=@{stage=$stage;failure=$errorText;pair=(Get-FieldPair $Dir $Walker)}
        [IO.File]::WriteAllText("$Dir/$tag-divergence.json",($failure | ConvertTo-Json -Depth 10 -Compress))
        throw "Q picker stopped at $stage. $errorText"
    }
}
