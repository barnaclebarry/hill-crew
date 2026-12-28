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

# Read-only proposal from a dedicated, stopped stock trial. No report is loaded
# by the mod. Review the trajectory and pin any accepted cap in source separately.
function Read-StockKick([string]$Path,[string]$Run,[switch]$KickMethod) {
    $file=Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($file.Length -le 0 -or $file.Length -gt 8MB) { throw 'Missing or oversized stock kick trace.' }
    $rows=@(Get-Content -LiteralPath $Path | ForEach-Object { ConvertFrom-Json -InputObject $_ -AsHashtable -ErrorAction Stop })
    Measure-StockKick $rows $Run -KickMethod:$KickMethod
}

function Measure-StockKick([object[]]$Rows,[string]$Run,[switch]$KickMethod) {
    if ($Run -cnotmatch '^[0-9a-f]{32}$' -or $Rows.Count -lt 40 -or $Rows.Count -gt 2400) { throw 'Invalid stock kick trace.' }
    function Test-KickNumber($n) { ($n -is [int] -or $n -is [long] -or $n -is [double]) -and [double]::IsFinite($n) }
    function Get-KickMagnitude($v) { [Math]::Sqrt($v.x*$v.x+$v.y*$v.y+$v.z*$v.z) }
    $base=$Rows[0]
    $edge=$down=$bit=$invoked=-1
    $prev=$null
    foreach ($s in $Rows) {
        if (($s.calls -isnot [int] -and $s.calls -isnot [long]) -or $s.calls -notin 0,1 -or
            (!$prev -and $s.calls) -or ($prev -and $s.calls -lt $prev.calls) -or (!$KickMethod -and $s.calls)) {
            throw 'Mixed or repeated method and keyboard measurements.'
        }
        if ($KickMethod) {
            if ($s.held -or $s.bit -or $s.confirmed -ne $false -or $s.performed -ne $false) {
                throw 'A driving action contaminated the isolated method.'
            }
            if ($prev -and !$prev.calls -and $s.calls) { $invoked=$s.sequence-1 }
        }
        foreach ($key in 'owner','truck','sequence','tick','support') {
            if (($s[$key] -isnot [int] -and $s[$key] -isnot [long]) -or $s[$key] -lt 0 -or $s[$key] -gt [uint32]::MaxValue) {
                throw "Invalid stock $key."
            }
        }
        foreach ($key in 'time','step','last','up','meanUp','mass','strength','scale','cooldown','maxSpeed','throttle','steering') {
            if (!(Test-KickNumber $s[$key])) { throw "Non-numeric $key in stock kick trace." }
        }
        foreach ($vec in 'linear','angular','position','forward','right','roof') {
            foreach ($axis in 'x','y','z') {
                if (!(Test-KickNumber $s[$vec][$axis])) { throw "Missing stock $vec.$axis." }
            }
        }
        foreach ($flag in 'driving','dynamicBody','authority','held','bit','cable') {
            if ($s[$flag] -isnot [bool]) { throw "Non-boolean stock $flag." }
        }
        foreach ($fixed in 'owner','truck','step','mass','strength','scale','cooldown','maxSpeed') {
            if ($s[$fixed] -ne $base[$fixed] -or $s[$fixed] -le 0) { throw "Stock profile changed at $fixed." }
        }
        if ($s.run -cne $Run -or !$s.authority -or !$s.dynamicBody -or !$s.driving -or $s.cable -or
            $s.step -gt .05 -or [Math]::Abs($s.throttle) -gt .01 -or [Math]::Abs($s.steering) -gt .01) {
            throw 'Not a neutral owner-only control.'
        }
        if ($null -ne $prev) {
            if ($s.sequence -ne $prev.sequence+1 -or $s.tick -lt $prev.tick -or
                [Math]::Abs($s.time-$prev.time-$s.step) -gt .0001) { throw 'Discontinuous physics samples.' }
            if ($s.held -and !$prev.held) {
                if ($down -ge 0) { throw 'Repeated stock press.' }
                $down=$s.sequence-1
            }
            if ($s.bit -and !$prev.bit) {
                if ($bit -ge 0) { throw 'Repeated CarKick bit.' }
                $bit=$s.sequence-1
            }
            if ($s.last -ne $prev.last) {
                if ($edge -ge 0 -or $s.last -le $prev.last) { throw 'Repeated or invalid native kick.' }
                $edge=$s.sequence-1
            }
        } elseif ($s.sequence -ne 1 -or $s.held -or $s.bit) { throw 'Start released.' }
        $prev=$s
    }
    if ($edge -lt 0 -or $prev.held -or $prev.bit -or $Rows[$edge].time-$base.time -lt .6 -or
        $prev.time-$Rows[$edge].time -lt 1.2) { throw 'Missing isolated stock reaction.' }
    if ($KickMethod) {
        if ($invoked -lt 0 -or $prev.calls -ne 1 -or [Math]::Abs($invoked-$edge) -gt 1) {
            throw 'No single matching CarKicker call.'
        }
    } elseif ($down -lt 0 -or $bit -lt 0 -or
        [Math]::Abs($Rows[$edge].time-$Rows[$down].time) -gt .3 -or
        [Math]::Abs($Rows[$edge].time-$Rows[$bit].time) -gt .3) { throw 'Missing isolated stock input or reaction.' }
    $rest=0.0
    $peak=0.0
    $sample=$null
    $travel=0.0
    $rotation=0.0
    for ($i=1;$i -lt $Rows.Count;$i++) {
        $r=$Rows[$i]
        $v=$r.linear
        $p=$Rows[$i-1].linear
        $dv=@{x=($v.x-$p.x);y=($v.y-$p.y);z=($v.z-$p.z)}
        $speed=Get-KickMagnitude $v
        $change=Get-KickMagnitude $dv
        $spin=Get-KickMagnitude $r.angular
        $fromEdge=$r.time-$Rows[$edge].time
        if (($fromEdge -ge -.6 -and $i -lt $edge-2) -or $prev.time-$r.time -le .6) {
            if ($speed -gt .1 -or $spin -gt .1 -or $r.support -lt 3 -or $r.up -lt .97 -or
                $r.meanUp -lt .98 -or $r.meanUp -lt $r.up-.00001 -or $r.meanUp -gt 1.00001 -or $r.roof.y -lt .98) {
                throw 'Expected a supported, stationary control on a gentle slope before and after PushCar.'
            }
            $rest=[Math]::Max($rest,$change)
        }
        if ([Math]::Abs($i-$edge) -le 2 -and $change -gt $peak) {
            $peak=$change
            $sample=$dv
        }
        if ($fromEdge -ge 0) {
            $rotation=[Math]::Max($rotation,$spin)
            $a=$r.position
            $b=$Rows[$edge-3].position
            $travel=[Math]::Max($travel,(Get-KickMagnitude @{x=($a.x-$b.x);y=($a.y-$b.y);z=($a.z-$b.z)}))
        }
    }
    if (!$sample -or $peak -le 3*$rest -or $travel -le 0 -or ![double]::IsFinite($peak+$travel)) {
        throw 'Stock velocity change is indistinguishable from background motion.'
    }
    $source=if($KickMethod){'CarKicker.Kick'}else{'Driving.PushCar'}
    [ordered]@{status='MEASURED';source=$source;reviewRequired=$true;samples=$Rows.Count;edge=$edge+1;
        mass=$base.mass;strength=$base.strength;scale=$base.scale;cooldown=$base.cooldown;maxSpeed=$base.maxSpeed;
        delta=$sample;peakMps=$peak;noiseMps=$rest;maxImpulseNs=$base.mass*($peak-$rest);
        maxTravelM=$travel;maxSpinRadS=$rotation}
}

# Quantify which reference points are in range. An enabled state or a cursor
# alone establishes neither a successful placement nor a repair.
function Get-VehicleSeparation($A,$B) {
    $d=0.0
    foreach ($axis in 'x','y','z') {
        foreach ($v in $A,$B) {
            if ($null -eq $v -or !($v[$axis] -is [double] -or $v[$axis] -is [long] -or $v[$axis] -is [int]) -or
                ![double]::IsFinite($v[$axis])) { throw 'Missing measured world point.' }
        }
        $delta=[double]$A[$axis]-$B[$axis]
        $d+=$delta*$delta
    }
    [Math]::Sqrt($d)
}

function Measure-RepairReach($Pair,[ValidateSet('Host','Guest')][string]$Actor) {
    $other=if ($Actor -ceq 'Host') { 'Guest' } else { 'Host' }
    $a=$Pair[$Actor].vehicleAction
    $b=$Pair[$other].vehicleAction
    if ($null -eq $a -or $null -eq $b -or $a.actor.player -ne $a.owner -or
        $a.tool -cne 'Repair' -or !($a.repairRange -gt 0) -or ![double]::IsFinite($a.repairRange) -or
        $a.canRepair -isnot [bool]) { throw 'Missing native repair state or walker.' }
    $match=@($a.buttons | Where-Object { $_.target -eq $b.owner -and $_.truck -eq $b.truck })
    $enabled=if ($match.Count -eq 1 -and $match[0].active -is [bool] -and $match[0].enabled -is [bool]) {
        $match[0].active -and $match[0].enabled
    }
    $homeGap=Get-VehicleSeparation $a.car $b.car
    $walk=Get-VehicleSeparation $a.actor.feet $b.car
    [ordered]@{range=$a.repairRange;homeToTargetM=$homeGap;walkerToTargetM=$walk;
        homeOutside=($homeGap -gt $a.repairRange);walkerInside=($walk -le $a.repairRange);
        stockButtons=$match.Count;stockEnabled=$enabled;shortcut=$a.canRepair}
}

function Measure-PlacementReach($Event) {
    $d=$Event.data
    $height=$Event.action -ceq 'PlacementHeight'
    if ((!$height -and $Event.action -cne 'PlacementDistance') -or $d.accepted -isnot [bool] -or
        $d.actor.player -ne $Event.owner -or $d.item -le 0) { throw 'Missing native placement check.' }
    $source=Get-VehicleSeparation $d.source $d.point
    $feet=Get-VehicleSeparation $d.actor.feet $d.point
    $limit=$d.distance
    if ($height) {
        $source=[Math]::Abs([double]$d.source.y-$d.point.y)
        $feet=[Math]::Abs([double]$d.actor.feet.y-$d.point.y)
        $limit=$d.height
    }
    if (!($limit -gt 0) -or ![double]::IsFinite($limit)) { throw 'Unknown native placement limit.' }
    [ordered]@{check=$Event.action;item=$d.item;limit=$limit;sourceM=$source;walkerM=$feet;
        sourceOutside=($source -gt $limit);walkerInside=($feet -le $limit);stockAccepted=$d.accepted}
}

# Supply two paired snapshots around ONE attempt with the repair menu
# already open, plus complete role-keyed StockTrace events for the session.
function Measure-PairedRepair($Before,$After,[ValidateSet('Host','Guest')][string]$Actor,$Events) {
    function Test-Count($n) {
        ($n -is [int] -or $n -is [long]) -and $n -ge 0 -and $n -le [uint32]::MaxValue
    }
    function Test-Reading($n) {
        ($n -is [double] -or $n -is [int] -or $n -is [long]) -and [double]::IsFinite($n) -and $n -ge 0
    }
    function Get-Slots($list) {
        if ($list -isnot [array]) { throw 'No inventory sample.' }
        $slots=@{}
        foreach ($entry in $list) {
            $key=[string]$entry.id
            if (!(Test-Count $entry.id) -or $entry.id -le 0 -or $slots.Contains($key) -or
                !(Test-Count $entry.available) -or !(Test-Count $entry.equipped) -or
                $entry.available -gt $entry.equipped) { throw 'Invalid inventory.' }
            $slots[$key]=$entry
        }
        return $slots
    }
    $other=if ($Actor -ceq 'Host') { 'Guest' } else { 'Host' }
    $a=$Before[$Actor].vehicleAction
    $b=$Before[$other].vehicleAction
    $end=$After[$Actor].vehicleAction
    $target=$After[$other].vehicleAction
    $r=$end.receipt
    $reach=Measure-RepairReach $Before $Actor
    if (!$reach.stockEnabled -or !$reach.shortcut -or !(Test-Count $a.actor.player) -or
        !(Test-Reading $a.repairRange) -or !(Test-Count $a.quantity) -or $Before[$Actor].mode -cne 'Walking' -or
        $Before[$Actor].state -cne 'StateCarRepair' -or $After[$Actor].mode -cne 'Walking' -or
        $Before.Host.pid -eq $Before.Guest.pid -or $a.owner -eq $b.owner -or $a.truck -eq $b.truck -or
        $Before.Host.run -cnotmatch '^[0-9a-f]{32}$') { throw 'No distinct walker and enabled target.' }
    foreach ($id in $a.item,$r.item,$r.actor,$r.home,$r.target,$r.homeGeneration,$r.targetGeneration,$r.attempt,$r.sequence) {
        if (!(Test-Count $id) -or $id -le 0) { throw 'Incomplete repair receipt.' }
    }
    if ($r.status -cne 'Applied' -or $a.item -ne $r.item -or $r.actor -ne $a.owner -or
        $a.truck -ne $r.home -or $b.truck -ne $r.target -or $a.generation -ne $r.homeGeneration -or
        $b.generation -ne $r.targetGeneration -or ($a.receipt -and $a.receipt.attempt -ge $r.attempt) -or
        !(Test-Reading $r.damage) -or !(Test-Count $r.quantity) -or
        (Get-VehicleSeparation $a.actor.eye $r.eye) -gt .1 -or
        (Get-VehicleSeparation $r.eye $r.contact) -gt $reach.range -or
        (Get-VehicleSeparation $a.actor.feet $r.contact) -gt 3.5 -or
        (Get-VehicleSeparation $r.contact $b.car) -gt 6) { throw 'Repair scope or origin changed.' }
    $stock=@()
    foreach ($side in 'Host','Guest') {
        $start=$Before[$side]
        $finish=$After[$side]
        $v=$start.vehicleAction
        $w=$finish.vehicleAction
        foreach ($sample in $start,$finish) {
            $car=$sample.vehicleAction
            foreach ($id in $sample.me,$sample.pid,$car.owner,$car.truck,$car.generation) {
                if (!(Test-Count $id) -or $id -le 0) { throw 'Unknown role or vehicle.' }
            }
            if ($sample.run -cne $Before.Host.run -or $sample.pid -ne $start.pid -or
                $sample.crew -isnot [bool] -or !$sample.crew -or $sample.both -isnot [bool] -or !$sample.both -or
                $sample.me -ne $car.owner -or $car.owner -ne $v.owner -or $car.truck -ne $v.truck -or
                $car.generation -ne $v.generation -or !(Test-Reading $car.damage) -or
                ($sample.atMs -isnot [long] -and $sample.atMs -isnot [int])) { throw 'Changed paired scene.' }
        }
        if ($finish.atMs -le $start.atMs) { throw 'Missing ordered paired observations.' }
        $beforeItems=Get-Slots $v.inventory
        $afterItems=Get-Slots $w.inventory
        $kit=$beforeItems[[string]$r.item]
        if ($side -ceq $Actor -and (!$kit -or $kit.available -le 0 -or $kit.available -ne $a.quantity -or
            $kit.available-1 -ne $r.quantity -or
            $v.damage -ne $w.damage)) { throw 'Wrong payer or repaired the actor.' }
        if ($beforeItems.Count -ne $afterItems.Count) { throw 'Inventory slot set changed.' }
        foreach ($key in $beforeItems.Keys) {
            $delta=[int]($side -ceq $Actor -and $key -ceq [string]$r.item)
            if (!$afterItems.Contains($key) -or $beforeItems[$key].equipped -ne $afterItems[$key].equipped -or
                $beforeItems[$key].available-$afterItems[$key].available -ne $delta) {
                throw 'Expected one exclusive kit decrement.'
            }
        }
        $sequence=0
        $lastStamp=0
        foreach ($row in $Events[$side]) {
            $sequence++
            if (!(Test-Count $row.pid) -or !(Test-Count $row.sequence) -or
                ($row.atMs -isnot [int] -and $row.atMs -isnot [long]) -or $row.atMs -lt $lastStamp -or
                $row.run -cne $start.run -or $row.pid -ne $start.pid -or $row.sequence -ne $sequence -or
                $row.action -cin 'vehicle probe unavailable','observer fault') { throw 'Broken stock action trace.' }
            $lastStamp=$row.atMs
            if ($row.atMs -lt $start.atMs -or $row.atMs -gt $finish.atMs) { continue }
            if (!(Test-Count $row.owner) -or !(Test-Count $row.truck) -or
                $row.owner -ne $v.owner -or $row.truck -ne $v.truck) { throw 'Stock action owner changed.' }
            $stock+=$row
        }
        if (!$sequence) { throw 'Missing side of stock trace.' }
    }
    if ($target.damage -ge $b.damage -or [Math]::Abs($r.damage-$target.damage) -gt .001) { throw 'Missing shared target health change.' }
    # A stock repair need not call the standalone inventory and request
    # wrappers. Accept that path only with a positive native application on
    # authority plus a matching HealedByOther notification in each window.
    # Never complete a partial request trace with this alternate evidence.
    $requests=@($stock | Where-Object { $_.action -cin 'AskForItemConsumption','RepairRequested' })
    $direct=$requests.Count -eq 0
    $required=if ($direct) {'RepairButton'} else {'RepairButton','AskForItemConsumption','RepairRequested'}
    foreach ($name in $required) {
        $single=@($stock | Where-Object action -CEQ $name)
        if ($single.Count -ne 1 -or $single[0].owner -ne $a.owner) { throw "Missing or repeated $name." }
        $d=$single[0].data
        if ($name -ceq 'RepairButton') {
            $click=$single[0].sequence
            $press=$single[0]
            if (!(Test-Count $d.truck) -or !(Test-Count $d.item) -or !(Test-Count $d.target)) {
                throw 'Missing native repair identity.'
            }
        } elseif ($single[0].sequence -le $click) { throw 'Charge or request predates the button.' }
        if ($name -ceq 'AskForItemConsumption' -and (!(Test-Count $d.item) -or !(Test-Count $d.player))) {
            throw 'Missing native charge identity.'
        }
        if (($name -ceq 'RepairButton' -and ($d.item -ne $r.item -or $d.target -ne $b.owner -or $d.truck -ne $b.truck)) -or
            ($name -ceq 'AskForItemConsumption' -and ($d.item -ne $r.item -or $d.player -ne $a.owner))) {
            throw 'Wrong native button or charged player.'
        }
    }
    $seen=@{}
    foreach ($event in $stock | Where-Object { $_.action -cin 'RepairRequested','RepairApplied','RepairChanged' }) {
        $d=$event.data
        if (!(Test-Count $d.actor) -or !(Test-Count $d.target) -or $d.reason -cne 'HealedByOther' -or $d.actor -ne $a.owner -or $d.target -ne $b.owner -or
            ($event.action -cne 'RepairRequested' -and (!(Test-Count $d.truck) -or $d.truck -ne $b.truck))) { throw 'Unrelated health action.' }
        $key="$($event.action)-$($event.owner)"
        if ($seen.Contains($key)) { throw 'Repeated native health transaction.' }
        $seen[$key]=$true
    }
    if (!$seen.Contains("RepairChanged-$($b.owner)")) { throw 'Missing native target health notification.' }
    if ($direct) {
        $applied=@($stock | Where-Object action -CEQ 'RepairApplied')
        $changed=@($stock | Where-Object action -CEQ 'RepairChanged')
        if ($applied.Count -ne 1 -or $applied[0].owner -ne $Before.Host.me -or $changed.Count -ne 2 -or
            $applied[0].atMs -lt $press.atMs -or ($Actor -ceq 'Host' -and $applied[0].sequence -le $click) -or
            !(Test-Reading $applied[0].data.amount) -or $applied[0].data.amount+.001 -lt $b.damage-$target.damage -or
            !(Test-Reading $press.data.range) -or $press.data.range -ne $reach.range) {
            throw 'Missing a single authoritative application after the repair button.'
        }
        foreach ($side in 'Host','Guest') {
            $note=@($changed | Where-Object owner -eq $Before[$side].me)
            if ($note.Count -ne 1 -or $note[0].atMs -lt $applied[0].atMs -or
                ($side -ceq 'Host' -and $note[0].sequence -le $applied[0].sequence) -or
                !(Test-Reading $note[0].data.damage) -or [Math]::Abs($note[0].data.damage-$target.damage) -gt .001) {
                throw 'Missing the ordered, measured paired repair notifications.'
            }
            foreach ($sample in $Before[$side],$After[$side]) {
                if ($sample.vehicleAction.authority -isnot [bool] -or $sample.vehicleAction.authority -ne ($side -ceq 'Host') -or
                    $sample.server -isnot [bool] -or $sample.server -ne ($side -ceq 'Host') -or
                    !(Test-Count $sample.tools.charges) -or $sample.tools.charges -ne 0) {
                    throw 'Unknown repair authority or an unobserved separate charge.'
                }
            }
        }
    }
    [ordered]@{status='PASS';actor=$a.owner;target=$b.owner;truck=$b.truck;item=$r.item;
        path=if ($direct) {'AppliedAndReplicated'} else {'RequestedAndCharged'}
        charged=1;damageBefore=$b.damage;damageAfter=$target.damage;reach=$reach}
}
