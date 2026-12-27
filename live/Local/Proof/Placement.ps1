#Requires -Version 7.2
# The UI user owns the inventory and the registry entry even if another
# driver owns the cable. Never infer a successful placement from a cursor hit.
function Get-AnchorRegistry($View,$Plan) {
    $owner=$Plan.people[$Plan.walker]
    $rows=@($View.cars | Where-Object owner -eq $owner)
    if ($rows.Count -eq 1 -and $rows[0].id -eq $Plan.home) { return $rows[0].stock.portable }
}

function Test-PlacementStock($Pair,$Plan,[bool]$Placed) {
    if (!(Test-RescueWalker $Pair $Plan $false) -or !(Test-FieldParked $Pair)) { return $false }
    $user=$Pair[$Plan.walker]
    $info=$user.tools
    $owner=$user.me
    $id=$Plan.item
    $count=[int]$Placed
    if ($id -le 0 -or $user.inventory.item -ne $id -or $user.inventory.available -ne 1-$count -or
        $user.inventory.equipped -ne 1 -or $info.charges -ne $count -or $info.placements -ne $count -or
        $Pair[$Plan.driver].tools.placements -ne 0 -or $Pair[$Plan.driver].tools.charges -ne 0) { return $false }
    $a=Get-AnchorRegistry $Pair.Host $Plan
    $b=Get-AnchorRegistry $Pair.Guest $Plan
    if (!$Placed) { return ($a.id -eq 0 -and $b.id -eq 0) }
    return ($info.chargedOwner -eq $owner -and $info.chargedItem -eq $id -and $info.placedItem -eq $id -and
        $a.id -gt 0 -and $b.id -eq $a.id -and (!$Plan.anchor -or $Plan.anchor -eq $a.id) -and
        (Get-RescueDistance $info.placedAt $Plan.cursor) -le .2 -and
        (Get-RescueDistance $info.placedAt $a.position) -le .2 -and
        (Get-RescueDistance $info.placedAt $b.position) -le .2)
}

function Test-PlacementMap($View) {
    return ($View.mode -ceq 'Walking' -and $View.state -ceq 'StateGame' -and !$View.tools.active -and
        !$View.paused -and $View.inputMap -cin 'Driving','UIWithCameraZoomAndOrbit')
}

function Test-AnchorRegistry($View,$Plan) {
    $row=Get-AnchorRegistry $View $Plan
    return ($Plan.anchor -gt 0 -and $row.id -eq $Plan.anchor -and
        (Get-RescueDistance $row.position $Plan.basePoint) -le .2)
}

function Set-AnchorPlan($Plan,$Survey,$Pair) {
    $stock=$Survey[$Plan.driver]
    $registered=Get-AnchorRegistry $Pair.Host $Plan
    if (!(Test-PlacementStock $Pair $Plan $true) -or $stock.owner -ne $Plan.owner -or $stock.truck -ne $Plan.truck -or
        $stock.disabled -or $stock.cable.attached -or $stock.range -le 0 -or $stock.facing.z -lt .9) {
        throw 'The placed anchor or owner winch is unavailable.'
    }
    $rear=@($stock.sockets | Where-Object { $_.local.z -lt -1 -and [math]::Abs($_.local.x) -lt .5 })
    if ($rear.Count -ne 1 -or $registered.position.z -ge $rear[0].position.z -or
        (Get-FieldDistanceM $rear[0].position $registered.position) -gt $stock.range) {
        throw 'No unique rear socket in reach of this placement.'
    }
    $Plan.local=$rear[0].local
    $Plan.origin=$rear[0].position
    $Plan.socket=$rear[0].index
    $Plan.basePoint=$registered.position
    # Route to the object, then bind the exact stock attachment point from
    # the matching object ID. Its hook is above the terrain placement point.
    $Plan.end=$Plan.basePoint
    $Plan.approach=@{x=$Plan.end.x;y=$Plan.end.y;z=$Plan.end.z+.78}
}

function Test-GroundRefusal($Report,$Plan) {
    return ($Report.outcome -ceq 'REFUSED' -and $Report.item -eq $Plan.item -and $Report.aimed -and $Report.submitted -and
        $Report.seen -ge 3 -and $Report.controls -eq 1 -and (Test-RescuePoint $Report.point) -and
        $Report.reason -ceq 'HasObstacleClearance')
}

function Move-RearView([string]$Dir,$Plan,$Survey,$Before) {
    $role=$Plan.walker
    $rear=@($Survey[$Plan.driver].sockets | Where-Object { $_.local.z -lt -1 -and [math]::Abs($_.local.x) -lt .5 })
    if ($rear.Count -ne 1 -or !(Test-RescuePoint $rear[0].position)) { throw 'Missing unique rear socket before placement.' }
    $from=$rear[0].position
    $feet=Get-FieldPerson $Before[$role] $Plan.people[$role]
    if (!(Test-RescuePoint $feet)) { throw 'Missing walking operator before placement.' }
    # The walking camera looks forward at this cabin. Leave the door aisle
    # first, then approach the rear from the operator's side. The placement
    # UI still owns its projection, cursor, validity and submit binding.
    $route=$Plan.Clone()
    if ($role -ceq $Plan.driver) {
        # Move-RescueWalker checks that the other player remains seated.
        # The pickup plan still points to the operator's own parked truck.
        $route.driver=if ($role -ceq 'Host') { 'Guest' } else { 'Host' }
        $peer=@($Before[$route.driver].cars | Where-Object local)
        if ($peer.Count -ne 1) { throw 'Ambiguous seated driver before placement.' }
        $route.owner=$peer[0].owner
        $route.truck=$peer[0].id
        $route.generation=$peer[0].cable.generation
    }
    $side=if ($role -ceq $Plan.driver) { -1 } else { [math]::Sign($Survey[$role].position.x-$from.x) }
    $z=$from.z-8
    $null=Move-RescueWalker $Dir $route @{x=$feet.x;z=$z} .55 $false
    $view=Move-RescueWalker $Dir $route @{x=$from.x+$side*2.75;z=$z} .55 $false
    Save-RescueCheckpoint $Dir 'rear-view' $view
}

function Test-RearPreview($Pair,$Plan,$Survey,[switch]$Picker) {
    $v=$Pair[$Plan.walker]
    $cursor=$v.tools.cursor
    $stock=$Survey[$Plan.driver]
    $source=$Survey[$Plan.walker]
    if ($v.state -cne 'StatePortableWinchAnchorPositioning' -or !$v.tools.active -or
        $v.tools.screen -cne 'Anchor' -or $v.tools.item -ne $Plan.item -or !(Test-RescuePoint $cursor) -or
        $stock.owner -ne $Plan.owner -or $stock.truck -ne $Plan.truck -or $source.truck -ne $Plan.home -or
        $stock.disabled -or $stock.cable.attached -or $stock.facing.z -lt .9 -or
        !(Test-RescuePoint $stock.facing) -or !(Test-RescuePoint $source.position)) { return $false }
    if ($Picker) {
        $car=Get-RescueCar $v $Plan
        if (!(Test-PickerEquipment $Pair $Plan $false) -or $car.cable.generation -ne $Plan.generation -or
            $car.cable.attached -ne $false -or $car.stock.cable.attached -ne $false) { return $false }
    } elseif (!(Test-PlacementStock $Pair $Plan $false)) { return $false }
    $rear=@($stock.sockets | Where-Object { $_.local.z -lt -1 -and [math]::Abs($_.local.x) -lt .5 })
    if ($rear.Count -ne 1 -or !(Test-RescuePoint $rear[0].position)) { return $false }
    $from=$rear[0].position
    $f=$stock.facing
    $x=$cursor.x-$from.x
    $z=$cursor.z-$from.z
    $behind=-($x*$f.x+$z*$f.z)
    $sign=if ($Plan.driver -ceq $Plan.walker) { -1 }
        else { [math]::Sign(($source.position.x-$from.x)*$f.z-($source.position.z-$from.z)*$f.x) }
    $across=($x*$f.z-$z*$f.x)*$sign
    return ($behind -ge 3.75 -and $behind -le 6.25 -and $across -ge .5 -and $across -le 2 -and
        (Get-RescueDistance $from $cursor) -lt $stock.range)
}

function Invoke-RearAim([string]$Dir,$Plan,$Survey,[switch]$Picker) {
    $role=$Plan.walker
    $aim=if ($Picker -and $Plan.driver -ceq $role) { 'aim-own' } else { 'aim-rear' }
    Send-FieldAction $Dir $role $aim
    $sent=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $first=Wait-FieldFact $Dir 'stock cursor behind the selected truck' { param($s)
        $s[$role].atMs -gt $sent -and (Test-RearPreview $s $Plan $Survey -Picker:$Picker)
    } -ToolUser $role
    return Wait-FieldFact $Dir 'stable stock cursor on the operator side of the rear cable' { param($s)
        $s[$role].atMs -ge $first[$role].atMs+150 -and $s[$role].tick -gt $first[$role].tick -and
            (Test-RearPreview $s $Plan $Survey -Picker:$Picker) -and
            (Get-RescueDistance $s[$role].tools.cursor $first[$role].tools.cursor) -le .05
    } -ToolUser $role
}

function Invoke-PortableTrial([string]$Dir,$Plan,$Survey,[switch]$InvalidGround,[switch]$Rear) {
    if ($Rear -and $InvalidGround) { throw 'The refusal trial cannot aim for a valid rear placement.' }
    $walker=$Plan.walker
    $Plan.home=$Survey[$walker].truck
    $Plan.item=$Survey[$walker].inventory.anchorItem
    if ($Rear) {
        $walking=Wait-FieldFact $Dir 'ready to approach the rear aisle' { param($s) Test-PlacementStock $s $Plan $false }
        Move-RearView $Dir $Plan $Survey $walking
    }
    $summary=[ordered]@{owner=$Plan.people[$walker]; item=$Plan.item;cancel='UNRUN'; place='UNRUN'
        repeat='UNRUN'; replacement='UNRUN'; rejectedTerrain='UNRUN'}
    foreach ($attempt in 'cancel','place','repeat') {
        $repeat=$attempt -eq 'repeat'
        $before=Wait-FieldFact $Dir 'walking gameplay input and stock inventory' { param($s)
            (Test-PlacementMap $s[$walker]) -and (Test-PlacementStock $s $Plan $repeat)
        }
        Save-RescueCheckpoint $Dir "before-$attempt" $before
        Send-FieldAction $Dir $walker plant
        $tools=Wait-FieldFact $Dir 'native tools on the walking player' { param($s)
            $v=$s[$walker]
            $v.state -ceq 'StateSelectTool' -and $v.tools.active -and $v.tools.screen -ceq 'Tools' -and
                $v.atMs -gt $before[$walker].atMs+1100 -and (Test-PlacementStock $s $Plan $repeat)
        } -ToolUser $walker
        Save-RescueCheckpoint $Dir "tools-$attempt" $tools
        if ($repeat) {
            if ($tools[$walker].selectable -ne $false) { throw 'Stock repeat is selectable despite the empty item count.' }
            Send-FieldAction $Dir $walker cancel-tools
            $closed=Wait-FieldFact $Dir 'unused repeat closed without a second cost' { param($s)
                (Test-PlacementMap $s[$walker]) -and (Test-PlacementStock $s $Plan $true)
            }
            Save-RescueCheckpoint $Dir 'exhausted' $closed
            $summary.repeat='unavailable'
            return $summary
        }
        if (!$tools[$walker].selectable) { throw 'The equipped portable item was unavailable in the stock menu.' }
        Send-FieldAction $Dir $walker choose-anchor
        $preview=Wait-FieldFact $Dir 'native portable placement' { param($s)
            $v=$s[$walker]
            $v.state -ceq 'StatePortableWinchAnchorPositioning' -and $v.tools.active -and
                $v.tools.screen -ceq 'Anchor' -and $v.tools.item -eq $Plan.item -and
                $v.atMs -gt $tools[$walker].atMs+1200 -and (Test-PlacementStock $s $Plan $false)
        } -ToolUser $walker
        if ($Rear -and $attempt -eq 'place') {
            Save-RescueCheckpoint $Dir 'preview-default' $preview
            $preview=Invoke-RearAim $Dir $Plan $Survey
        }
        Save-RescueCheckpoint $Dir "preview-$attempt" $preview
        if ($attempt -eq 'cancel') {
            if ($InvalidGround) {
                Send-FieldAction $Dir $walker probe-ground
                $done=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                $preview=Wait-FieldFact $Dir 'preview after stock ground check without a cost' { param($s)
                    $v=$s[$walker]
                    $v.atMs -gt $done+300 -and $v.state -ceq 'StatePortableWinchAnchorPositioning' -and
                        $v.tools.active -and $v.tools.item -eq $Plan.item -and (Test-PlacementStock $s $Plan $false)
                } -ToolUser $walker
                Save-RescueCheckpoint $Dir 'ground' $preview
            }
            Send-FieldAction $Dir $walker cancel-tools
            $cancel=Wait-FieldFact $Dir 'cancellation with no cost and no registered anchor' { param($s)
                $s[$walker].atMs -gt $preview[$walker].atMs+1000 -and (Test-PlacementMap $s[$walker]) -and
                    (Test-PlacementStock $s $Plan $false)
            }
            Save-RescueCheckpoint $Dir 'cancelled' $cancel
            $summary.cancel='PASS'
            if ($InvalidGround) {
                $report=$preview[$walker].tools.ground
                if (Test-GroundRefusal $report $Plan) {
                    $summary.rejectedTerrain='PASS'
                    $summary.reason=$report.reason
                }
                elseif ($report.outcome -cne 'UNRUN' -or $report.controls -ne 0 -or $report.submitted) {
                    throw 'Incomplete evidence for a stock refusal.'
                }
                return $summary
            }
            continue
        }
        $Plan.cursor=$preview[$walker].tools.cursor
        Send-FieldAction $Dir $walker confirm-anchor
        $result=Wait-FieldFact $Dir 'one cost and one matching world anchor' { param($s)
            $v=$s[$walker]
            $v.atMs -gt $preview[$walker].atMs+2000 -and (
                ((Test-PlacementMap $v) -and (Test-PlacementStock $s $Plan $true)) -or
                ($v.state -ceq 'StatePortableWinchAnchorPositioning' -and $v.tools.active -and
                    (Test-PlacementStock $s $Plan $false)))
        } -ToolUser $walker
        if ($result[$walker].tools.active) {
            Save-RescueCheckpoint $Dir 'refused' $result
            Send-FieldAction $Dir $walker cancel-tools
            throw 'Stock confirmation left preview open without consuming an item or creating an anchor.'
        }
        $Plan.anchor=(Get-AnchorRegistry $result.Host $Plan).id
        $summary.anchor=$Plan.anchor
        $summary.place='PASS'
        Save-RescueCheckpoint $Dir 'placed' $result
    }
}
