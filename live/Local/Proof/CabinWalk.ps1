#Requires -Version 7.2
# Supervised Controls route. Source Monitor, Exercise, Rescue and ViewTrial first.
# Use the current pair's controls and poses. Never position a camera or a player.
function Get-CabinPoint($Car,[double]$Right,[double]$Up,[double]$Ahead) {
    # SeatLayout.Standard uses vehicle-local axes. Include pitch and roll even
    # at the cabin. Up is the cross product of forward and right.
    $r=$Car.stock.right
    $f=$Car.stock.facing
    return @{
        x=$Car.x+$r.x*$Right+($f.y*$r.z-$f.z*$r.y)*$Up+$f.x*$Ahead
        y=$Car.y+$r.y*$Right+($f.z*$r.x-$f.x*$r.z)*$Up+$f.y*$Ahead
        z=$Car.z+$r.z*$Right+($f.x*$r.y-$f.y*$r.x)*$Up+$f.z*$Ahead
    }
}

function Test-CabinPair($Pair,$Plan,[string]$Mode='Walking',[bool]$Held=$false) {
    if (!(Test-FieldRigs $Pair) -or !(Test-FieldParked $Pair)) { return $false }
    $start=$Plan.start
    $actor=$Pair[$Plan.walker]
    $peer=$Pair[$Plan.peer]
    if ($actor.mode -cne $Mode -or $peer.mode -cne 'Driving' -or $peer.view.seat -ne 0 -or
        $peer.current -ne $start[$Plan.peer].current -or $peer.view.truck -ne $peer.current) { return $false }
    foreach ($role in 'Host','Guest') {
        $v=$Pair[$role]
        if ($v.run -cne $start.Host.run -or $v.pid -ne $start[$role].pid -or $v.me -ne $start[$role].me -or
            $v.view.mode -cne $v.mode -or $v.paused -ne $false) { return $false }
        foreach ($base in $start[$Plan.walker].cars) {
            $cars=@($v.cars | Where-Object { $_.id -eq $base.id -and $_.owner -eq $base.owner })
            if ($cars.Count -ne 1) { return $false }
            $car=$cars[0]
            if ($car.local -ne ($v.me -eq $car.owner) -or $car.speed -lt 0 -or $car.cable.generation -lt 1 -or
                $car.cable.generation -ne $base.cable.generation -or $car.cable.id -ne 0 -or
                $car.cable.attached -ne $false -or $car.stock.cable.attached -ne $false -or
                !(Test-RescuePoint $car) -or !(Test-RescuePoint $car.stock.facing) -or
                !(Test-RescuePoint $car.stock.right) -or (Get-RescueDistance $car $base) -gt .25 -or
                (Get-RescueDistance $car.stock.facing $base.stock.facing) -gt .07 -or
                (Get-RescueDistance $car.stock.right $base.stock.right) -gt .07) { return $false }
            if ($v.view.truck -eq $car.id -and $v.view.generation -ne $car.cable.generation) { return $false }
        }
        $driver=$v.cars | Where-Object owner -eq $peer.me
        $other=Get-FieldPerson $v $peer.me
        $person=Get-FieldPerson $v $actor.me
        if ($driver.id -ne $peer.current -or $other.seated -ne $true -or $other.carrying -ne $false -or
            $person.seated -ne ($Mode -ne 'Walking') -or $person.carrying -ne $Held -or
            (Get-RescueDistance $other (Get-CabinPoint $driver -.43 .84 .25)) -gt .3) { return $false }
        if ($Mode -ne 'Walking') {
            $car=Get-RescueCar $v $Plan
            $seat=Get-CabinPoint $car ($Plan.side*.43) .84 .25
            if ((Get-RescueDistance $person $seat) -gt .3) { return $false }
        }
    }
    $here=Get-FieldPerson $actor $actor.me
    $there=Get-FieldPerson $peer $actor.me
    if ((Get-RescueDistance $here $there) -gt .3) { return $false }
    if ($Mode -ne 'Walking') {
        return ($actor.current -eq $Plan.truck -and $actor.view.seat -eq $Plan.seat -and
            $actor.view.truck -eq $Plan.truck -and $actor.view.generation -eq $Plan.generation)
    }
    # While walking, ViewTrial refers to Home even after a passenger exit.
    $m=$actor.motion
    $p=$actor.picker
    $hook=$actor.hook
    $own=$actor.cars | Where-Object owner -eq $actor.me
    return ($actor.view.truck -eq $own.id -and $actor.view.seat -eq -1 -and $actor.view.first -eq $true -and
        $null -ne $actor.view.worldYaw -and [double]::IsFinite($actor.view.worldYaw) -and
        (Test-RescuePoint $m) -and $m.owner -eq $actor.me -and $m.truck -eq $own.id -and
        $m.firstPerson -eq $true -and $m.grounded -eq $true -and $m.carrying -eq $Held -and
        $m.speed -ge 0 -and $m.speed -le .12 -and $m.input.x -eq 0 -and $m.input.z -eq 0 -and
        $m.input.sprint -eq $false -and $m.input.jump -eq $false -and (Get-FieldDistanceM $m $here) -lt .1 -and
        $p.stage -ceq 'Closed' -and !$p.selected -and $p.awaiting -eq $false -and $p.carrying -eq $Held -and
        $hook.carrying -eq $Held -and (!$Held -or ($hook.truck -eq $Plan.truck -and
        $hook.generation -eq $Plan.generation -and $hook.socket -eq $Plan.socket)))
}

function New-CabinPlan($Pair,$Walker,$Driver,[bool]$Hook) {
    $peer=if ($Walker -eq 'Host') { 'Guest' } else { 'Host' }
    $v=$Pair[$Walker]
    $cars=@($v.cars | Where-Object owner -eq $Pair[$Driver].me)
    if ($cars.Count -ne 1 -or $cars[0].id -le 0) { return }
    $car=$cars[0]
    $seat=[int]($Driver -ne $Walker)
    $plan=@{
        start=$Pair; walker=$Walker; peer=$peer; driver=$Driver; owner=$car.owner
        truck=$car.id; generation=$car.cable.generation; seat=$seat; side=2*$seat-1
        kind='Board'; socket=0; steps=0; metres=0.0
    }
    if (!(Test-CabinPair $Pair $plan)) { return }
    if ($Hook) {
        # Reuse the surveyed front approach from Rescue. Resolve the index
        # from this truck's physical winch slots, even when the menu is closed.
        $slots=@($v.picker.sockets | Where-Object {
            $_.truck -eq $car.id -and $_.generation -eq $plan.generation -and $_.owner -eq $car.owner -and
            $_.index -gt 0 -and (Test-RescuePoint $_.position) -and (Test-RescuePoint $_.local) -and
            $_.local.z -gt 1 -and [math]::Abs($_.local.x) -le .5
        } | Sort-Object { $_.local.z } -Descending)
        if (!$slots.Count) { return }
        $plan.kind='TakeHook'
        $plan.seat=0
        $plan.socket=$slots[0].index
        $plan.aim=$slots[0].position
        $f=$car.stock.facing
        $plan.goal=@{x=$plan.aim.x+.85*$f.x; y=$plan.aim.y; z=$plan.aim.z+.85*$f.z}
    }
    else {
        # Reach uses the sill. The painted handle is .85 m above it.
        $plan.aim=Get-CabinPoint $car (1.1*$plan.side) 1 .25
        $plan.goal=Get-CabinPoint $car (1.95*$plan.side) 0 .25
    }
    return $plan
}

function Test-CabinOffer($Pair,$Plan) {
    $v=$Pair[$Plan.walker]
    $o=$v.offer
    if (!$o -or $o.kind -cne $Plan.kind -or $o.truck -ne $Plan.truck -or $o.generation -ne $Plan.generation -or
        $o.socket -ne $Plan.socket -or $o.seat -ne $Plan.seat -or $o.type -cne 'None' -or $o.objectId -ne 0 -or
        $o.prompt -cnotmatch '^E\s+\S' -or !(Test-RescuePoint $o) -or (Get-RescueDistance $o $Plan.aim) -gt .2) {
        return $false
    }
    $label="(?:P$($Plan.owner)|Truck $($Plan.truck))"
    if ($Plan.socket) {
        $slot=@($v.picker.sockets | Where-Object { $_.truck -eq $Plan.truck -and $_.index -eq $Plan.socket })
        return ($o.prompt -cmatch "^E\s+take $label hook $($Plan.socket)$" -and $slot.Count -eq 1 -and
            $slot[0].owner -eq $Plan.owner -and $slot[0].generation -eq $Plan.generation -and
            (Get-RescueDistance $slot[0].position $o) -le .2 -and (Get-RescueDistance $v.picker.hand $slot[0].position) -le 1.5)
    }
    $car=Get-RescueCar $v $Plan
    $sill=Get-CabinPoint $car ($Plan.side*1.1) .15 .25
    $action=if ($Plan.seat) { "^E\s+ride with $label$" } else { '^E\s+drive$' }
    return ($o.prompt -cmatch $action -and (Get-RescueDistance $v.motion $sill) -le 2)
}

function Wait-CabinReading($Dir,$Plan,$Prior,[string]$Mode='Walking',[switch]$Held,[switch]$Offer) {
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+120
    $phase=if ($Offer) { "E $($Plan.kind)" } elseif ($Held) { 'carried hook' } else { $Mode }
    Wait-FieldFact $Dir "$($Plan.walker) $phase for truck $($Plan.truck) in both games" { param($s)
        foreach ($role in 'Host','Guest') {
            if ($s[$role].atMs -lt $after -or $s[$role].atMs -lt $Prior[$role].atMs+100 -or
                $s[$role].tick -le $Prior[$role].tick) { return $false }
        }
        (Test-CabinPair $s $Plan $Mode ([bool]$Held)) -and (!$Offer -or (Test-CabinOffer $s $Plan))
    }
}

function Get-CabinPath($Plan) {
    $v=$Plan.start[$Plan.walker]
    $car=Get-RescueCar $v $Plan
    $from=Get-RideOffset $car $v.motion
    $to=Get-RideOffset $car $Plan.goal
    if (!$Plan.socket -and $from.right*$Plan.side -gt 1.35 -and
        (Get-RescueDistance $v.motion (Get-CabinPoint $car (1.1*$Plan.side) .15 .25)) -lt 1.75) { return }
    # Cross the parked row only in front of both bumpers. If the walker
    # already occupies the desired aisle, walk straight to the sill.
    $cross=$Plan.socket -gt 0
    $front=3.4
    foreach ($truck in $v.cars) {
        $other=Get-RideOffset $car $truck
        $front=[math]::Max($front,$other.ahead+3.4)
        # ExitSolver can choose the rear if both side exits are obstructed.
        if ([math]::Abs($from.right-$other.right) -lt 1.25 -and $from.ahead -lt $other.ahead-2) {
            $from.right=$other.right+$(if ($to.right -lt $other.right) { -1.85 } else { 1.85 })
            Get-CabinPoint $car $from.right 0 $from.ahead
        }
        # A cancelled hook can leave the walker immediately in front of a
        # bumper. Move across to the side aisle before taking a step back.
        if ([math]::Abs($from.right-$other.right) -lt 1.25 -or
            ($from.right-$other.right)*($to.right-$other.right) -lt 0) { $cross=$true }
    }
    if ($cross) {
        if ($from.ahead -lt $front-.35) { Get-CabinPoint $car $from.right 0 $front }
        $turn=$to.right
        if ($Plan.Contains('mantleAisle') -and $Plan.mantleAisle -and [math]::Abs($turn) -gt 1.25) {
            # A walker accepting the inner edge of the .36 m waypoint can
            # reverse into the front corner. Spend half this allowance on
            # clearance before turning, without changing the mantle point.
            $turn+=.18*[math]::Sign($turn)
        }
        Get-CabinPoint $car $turn 0 $front
    }
    $Plan.goal
}

function Move-CabinWalker($Dir,$Plan,$Pair) {
    $walker=$Plan.walker
    $path=@(Get-CabinPath $Plan)
    if (!$path.Count) { return $Pair }
    $car=Get-RescueCar $Pair[$walker] $Plan
    $f=$car.stock.facing
    $yaw=[math]::Atan2($f.x,$f.z)*180/[math]::PI
    # The previous exercise may have looked down at a socket. Realign the
    # player's view with the parked row before walking along a fender.
    if ((Get-ViewDelta $Pair[$walker].view.worldYaw $yaw) -gt 3) {
        $p=$Pair[$walker].motion
        $null=Invoke-ViewAim -Run $Dir -Role $walker -World @(($p.x+4*$f.x),($p.y+1.55),($p.z+4*$f.z))
        $Pair=Wait-CabinReading $Dir $Plan $Pair
    }
    foreach ($goal in $path) {
        $stuck=0
        while ((Get-FieldDistanceM $Pair[$walker].motion $goal) -gt .36) {
            if ($Plan.steps -ge 22) { throw 'Cabin approach did not converge.' }
            $before=$Pair[$walker].motion
            $heading=$Pair[$walker].view.worldYaw
            if ((Get-ViewDelta $heading $yaw) -gt 4) { throw 'Walking view drifted away from the parked row.' }
            $action=Get-RescueStep $before $goal $heading
            Send-FieldAction $Dir $walker $action
            $Pair=Wait-CabinReading $Dir $Plan $Pair
            $delta=Get-FieldDistanceM $before $Pair[$walker].motion
            if ($delta -lt .08) { $stuck++ } else { $stuck=0 }
            if ($stuck -ge 2) { throw "Cabin approach blocked at $action." }
            $Plan.steps++
            $Plan.metres+=$delta
        }
    }
    return $Pair
}

function Invoke-CabinUse($Dir,$Walker,$Driver,[bool]$Hook) {
    $initial=Wait-FieldFact $Dir "parked pair with $Walker on foot in eye view" { param($s)
        $null -ne (New-CabinPlan $s $Walker $Driver $Hook)
    }
    $plan=New-CabinPlan $initial $Walker $Driver $Hook
    $ready=Wait-CabinReading $Dir $plan $initial
    $approach=Move-CabinWalker $Dir $plan $ready
    $p=$plan.aim
    $aim=Invoke-ViewAim -Run $Dir -Role $Walker -World @($p.x,$p.y,$p.z)
    # The first sample can precede the view release. Require a second live
    # sample after the prompt refresh interval before the only E press.
    $shown=Wait-CabinReading $Dir $plan $approach -Offer
    $stable=Wait-CabinReading $Dir $plan $shown -Offer
    $offer=$stable[$Walker].offer
    if ($offer.prompt -cne $shown[$Walker].offer.prompt -or
        (Get-RescueDistance $offer $shown[$Walker].offer) -gt .2) { throw 'Cabin prompt changed before use.' }
    $panel=[ordered]@{}
    if (!$Hook -and $plan.seat -eq 1 -and $Walker -ne $Driver) {
        if ([IO.File]::Exists("$Dir/repair")) {
            $panel.repair=Invoke-RepairTrial -Dir $Dir -Walker $Walker -Driver $Driver -Start $stable
        }
        if ([IO.File]::Exists("$Dir/ignition")) {
            $panel.ignition=Invoke-IgnitionTrial -Dir $Dir -Walker $Walker -Driver $Driver
        }
        if ([IO.File]::Exists("$Dir/grip")) {
            $panel.grip=Invoke-GripTrial -Dir $Dir -Walker $Walker -Driver $Driver
        }
        if ([IO.File]::Exists("$Dir/shove")) {
            $panel.shove=Invoke-PanelTrial -Dir $Dir -Plan $plan
        }
        if ($panel.Count) {
            $shown=Wait-CabinReading $Dir $plan $stable -Offer
            $stable=Wait-CabinReading $Dir $plan $shown -Offer
            if ($offer.prompt -cne $stable[$Walker].offer.prompt -or
                $offer.prompt -cne $shown[$Walker].offer.prompt) { throw 'Cabin offer lost during panel checks.' }
        }
    }
    Send-FieldAction $Dir $Walker use
    if ($Hook) {
        $held=Wait-CabinReading $Dir $plan $stable -Held
        $held=Wait-CabinReading $Dir $plan $held -Held
        Send-FieldAction $Dir $Walker drop
        $end=Wait-CabinReading $Dir $plan $held
    }
    else {
        $mode=if ($plan.seat) { 'Riding' } else { 'Driving' }
        $end=Wait-CabinReading $Dir $plan $stable $mode
    }
    $end=Wait-CabinReading $Dir $plan $end $end[$Walker].mode
    return [ordered]@{
        walker=$Walker; driver=$Driver; truck=$plan.truck; generation=$plan.generation; seat=$plan.seat
        socket=$plan.socket; steps=$plan.steps; walkM=[math]::Round($plan.metres,2); prompt=$offer.prompt
        aim=$aim; mode=$end[$Walker].mode; pickupCancelled=$Hook; panel=$panel
    }
}

function Invoke-CabinPassenger([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    Invoke-CabinUse $Dir $Walker $Driver $false
}

function Invoke-CabinHook([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    Invoke-CabinUse $Dir $Walker $Driver $true
}
