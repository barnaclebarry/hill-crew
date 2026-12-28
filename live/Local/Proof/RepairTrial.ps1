#Requires -Version 7.2
# Developer-only, two disposable field windows. The regular kit and Tools
# cases never request damage. Every stage uses fresh paired snapshots.
. "$PSScriptRoot/Placement.ps1"

function Test-RepairPark($Pair,[string]$Actor,[string]$Driver,$Kit,[bool]$Applied) {
    if (!(Test-FieldParked $Pair) -or !(Test-FieldKit $Pair $Actor $Driver 'OpenRepairingUI' $true $Kit)) {
        return $false
    }
    $target=$Pair[$Driver].vehicleAction
    $payer=$Pair[$Actor].vehicleAction
    if (!$target -or !$payer -or $target.owner -ne $Pair[$Driver].me -or $payer.owner -ne $Kit.owner -or
        $target.truck -ne $Pair[$Driver].current -or $payer.truck -ne $Kit.vehicle -or $target.truck -eq $payer.truck -or
        $null -eq $payer.damage -or $payer.damage -ne 0 -or $null -eq $target.damage -or
        !($target.maxDamage -gt 0) -or ![double]::IsFinite($target.maxDamage)) {return $false}
    foreach ($id in $payer.owner,$payer.truck,$payer.generation,$target.owner,$target.truck,$target.generation,$Kit.item) {
        if (($id -isnot [int] -and $id -isnot [long]) -or $id -le 0 -or $id -gt [uint32]::MaxValue) {return $false}
    }
    foreach ($side in 'Host','Guest') {
        $v=$Pair[$side]
        $r=$v.kit.repair
        if ($v.mode -cne 'Driving' -or $v.state -cne 'StateGame' -or !$r -or $r.still -isnot [bool] -or !$r.still -or
            $r.authority -isnot [bool] -or $r.authority -ne ($side -ceq 'Host') -or
            $r.sent -isnot [bool] -or $r.sent -ne ($Applied -and $side -ceq 'Host') -or
            $r.driver -ne $target.owner -or $r.other -ne $target.truck -or $r.max -ne $target.maxDamage -or
            $null -eq $r.damage -or $r.damage -ne $target.damage -or !($r.amount -gt 0) -or
            ![double]::IsFinite($r.amount) -or [math]::Abs($r.amount-.2*$target.maxDamage) -gt .001) { return $false }
    }
    if (!$Applied) {return $target.damage -eq 0}
    return ($target.damage -gt 0 -and $target.damage -le $Pair.Host.kit.repair.amount+.001)
}

function Set-FieldRepairDamage([string]$Dir,[string]$Actor,[string]$Driver,$Kit) {
    $run=Split-Path -Leaf $Dir
    if ($run -cnotmatch '^[a-f0-9]{32}$' -or $Actor -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or
        $Actor -ceq $Driver -or [IO.File]::ReadAllText("$Dir/repair") -cne "$run|$Actor" -or
        [IO.File]::ReadAllText("$Dir/mode.txt") -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/kit") -cne "$Actor|Repair" -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/repair-ready") -or [IO.File]::Exists("$Dir/repair-applied")) {
        throw 'A fresh supervised repair pair with an unused kit is required.'
    }
    $first=Wait-FieldFact $Dir 'two undamaged parked trucks with the same repair kit' {param($s)
        Test-RepairPark $s $Actor $Driver $Kit $false
    }
    $before=Wait-FieldFact $Dir 'unchanged parked vehicles before the controlled damage' {param($s)
        (Test-RepairPark $s $Actor $Driver $Kit $false) -and
            $s.Host.atMs -gt $first.Host.atMs+500 -and $s.Guest.atMs -gt $first.Guest.atMs+500 -and
            (Test-FieldStill $first $s $first.Host.me) -and (Test-FieldStill $first $s $first.Guest.me)
    }
    Save-RescueCheckpoint $Dir 'repair-parked' $before
    $target=$before[$Driver].vehicleAction
    $key="$run|$($Kit.owner)|$($Kit.vehicle)|$($Kit.item)|$($target.owner)|$($target.truck)"
    [IO.File]::WriteAllText("$Dir/repair.tmp",$key)
    [IO.File]::Move("$Dir/repair.tmp","$Dir/repair-ready")
    $after=Wait-FieldFact $Dir 'one authoritative bounded damage event replicated to both parked clients' {param($s)
        (Test-RepairPark $s $Actor $Driver $Kit $true) -and (Test-FieldRepairArm $Dir $Actor) -and
            $s.Host.atMs -gt $before.Host.atMs -and $s.Guest.atMs -gt $before.Guest.atMs -and
            (Test-FieldStill $before $s $before.Host.me) -and (Test-FieldStill $before $s $before.Guest.me)
    }
    Save-RescueCheckpoint $Dir 'repair-damage' $after
    return [ordered]@{owner=$target.owner;truck=$target.truck;max=$target.maxDamage;
        applied=$after.Host.kit.repair.amount;observed=$after[$Driver].vehicleAction.damage}
}

function Test-RepairInput($Pair,[string]$Actor,[string]$Action) {
    $other=if ($Actor -ceq 'Host') {'Guest'} else {'Host'}
    $v=$Pair[$Actor]
    $k=$v.kit
    $a=$v.vehicleAction
    $t=$Pair[$other].vehicleAction
    if (!(Test-FieldParked $Pair) -or !$k -or !$a -or !$t -or $v.mode -cne 'Walking' -or
        $Pair[$other].mode -cne 'Driving' -or $k.operation -cne 'OpenRepairingUI' -or !$k.local -or !$k.sent -or
        $k.owner -ne $v.me -or $k.vehicle -ne $a.truck -or $a.owner -ne $v.me -or !$k.item -or
        $k.item -ne $k.loaded -or $k.item -ne $k.remaining -or !$v.tools.active -or
        $t.owner -ne $Pair[$other].me -or $k.repair.driver -ne $t.owner -or $k.repair.other -ne $t.truck -or
        !$k.repair.still -or !($t.damage -gt 0) -or $k.repair.damage -ne $t.damage -or
        $t.damage -gt $k.repair.amount+.001 -or $a.damage -ne 0 -or $a.receipt -or
        $v.tools.charges -ne 0 -or $Pair[$other].tools.charges -ne 0) {return $false}
    if ($Action -ceq 'choose-repair') {
        return ($v.state -ceq 'StateSelectTool' -and $v.tools.screen -ceq 'Tools' -and $a.repairSelectable -eq $true)
    }
    if ($Action -cne 'repair-use' -or $v.state -cne 'StateCarRepair' -or $v.tools.screen -cne 'Repair' -or
        $v.tools.item -ne $k.item -or $a.tool -cne 'Repair' -or $a.item -ne $k.item -or $a.quantity -ne 1 -or
        !$a.actor -or !$a.canRepair) {return $false}
    $reach=Measure-RepairReach $Pair $Actor
    return ($reach.stockEnabled -and $reach.shortcut)
}

# Include every event from sequence one to the exact flushed snapshot,
# never a half-written suffix or a synthetic continuation past this pair.
function Read-RepairEvents([string]$Dir,[string]$Role,$End) {
    $path="$Dir/$Role.rescue.ndjson"
    $stream=[IO.File]::Open($path,'Open','Read','ReadWrite')
    try {
        if ($stream.Length -gt 64MB) {throw 'Unexpected repair trace size.'}
        $reader=[IO.StreamReader]::new($stream)
        try {
            while ($null -ne ($line=$reader.ReadLine())) {
                $row=$line | ConvertFrom-Json -AsHashtable -Depth 14
                if ($row.action -cin 'error','unavailable','observer fault','vehicle probe unavailable') {
                    throw 'Incomplete stock repair observer.'
                }
                $last=$row.action -ceq 'field' -and $row.data.atMs -eq $End.atMs -and
                    $row.data.pid -eq $End.pid -and $row.data.run -ceq $End.run -and $row.data.tick -eq $End.tick
                if ($row.action -ceq 'field') { $row.data=$null }
                $row
                if ($last) {return}
            }
            throw 'Missing flushed stock trace endpoint.'
        } finally {$reader.Dispose()}
    } finally {$stream.Dispose()}
}

function Measure-RepairSelection($Events,$Actor,$Before) {
    $v=$Before[$Actor]
    $sequence=@($Events[$Actor] | Where-Object { $_.action -cin 'PerformOperation','PerformToolsMenuAction' })
    if ($sequence.Count -ne 2 -or $sequence[0].action -cne 'PerformToolsMenuAction' -or
        $sequence[1].action -cne 'PerformOperation' -or $sequence[1].data.op -cne 'OpenRepairingUI' -or
        $sequence[1].data.player -ne $v.me -or $sequence[1].data.item -ne $v.vehicleAction.item -or
        $sequence[1].atMs -gt $v.atMs) { throw 'Missing a unique native repair choice through Q Tools.' }
    foreach ($row in $sequence) {
        if ($row.owner -ne $v.me -or $row.truck -ne $v.vehicleAction.truck) {throw 'Changed inventory owner.'}
    }
}

function Invoke-RepairTrial([string]$Dir,[string]$Walker,[string]$Driver,$Start) {
    $item=$Start[$Walker].kit.item
    if (!(Test-FieldRepairArm $Dir $Walker) -or !$item -or $Start[$Walker].kit.owner -ne $Start[$Walker].me -or
        $Start[$Walker].kit.repair.other -ne $Start[$Driver].current -or !$Start[$Walker].kit.repair.still -or
        $Start[$Walker].mode -cne 'Walking' -or !(Test-FieldParked $Start)) {throw 'Lost the pair before Q Tools.'}
    Send-FieldAction $Dir $Walker tools
    $open=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $menu=Wait-FieldFact $Dir 'the exact stock repair kit in walking Q Tools' {param($s)
        $s[$Walker].atMs -gt $open+800 -and (Test-RepairInput $s $Walker 'choose-repair')
    } -ToolUser $Walker
    Save-RescueCheckpoint $Dir 'repair-tools' $menu
    Send-FieldAction $Dir $Walker choose-repair
    $before=Wait-FieldFact $Dir 'one enabled stock repair target and a reachable walking E' {param($s)
        $s[$Walker].atMs -gt $menu[$Walker].atMs+850 -and (Test-RepairInput $s $Walker 'repair-use')
    } -ToolUser $Walker
    Save-RescueCheckpoint $Dir 'repair-before' $before
    Send-FieldAction $Dir $Walker repair-use
    $after=Wait-FieldFact $Dir 'one applied native repair, charge and target change on the paired trucks' {param($s)
        $a=$s[$Walker]; $b=$s[$Driver]
        $a.atMs -gt $before[$Walker].atMs+850 -and $b.atMs -gt $before[$Driver].atMs+850 -and
            $a.mode -ceq 'Walking' -and $a.state -ceq 'StateGame' -and $a.vehicleAction.receipt.status -ceq 'Applied' -and
            $a.vehicleAction.receipt.item -eq $item -and $a.vehicleAction.receipt.quantity -eq 0 -and
            @($a.vehicleAction.inventory | Where-Object { $_.id -eq $item -and $_.available -eq 0 -and $_.equipped -eq 1 }).Count -eq 1 -and
            ($a.tools.charges -eq 0 -or ($a.tools.charges -eq 1 -and $a.tools.chargedItem -eq $item -and $a.tools.chargedOwner -eq $a.me)) -and
            $b.tools.charges -eq 0 -and $b.vehicleAction.damage -lt $before[$Driver].vehicleAction.damage -and
            (Test-FieldParked $s) -and (Test-FieldStill $before $s $a.me) -and (Test-FieldStill $before $s $b.me)
    } 12 -ToolUser $Walker
    Save-RescueCheckpoint $Dir 'repair-after' $after
    $events=@{}
    foreach ($role in 'Host','Guest') {
        $events[$role]=@(Read-RepairEvents $Dir $role $after[$role])
    }
    Measure-RepairSelection $events $Walker $before
    return Measure-PairedRepair $before $after $Walker $events
}
