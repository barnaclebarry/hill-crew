#Requires -Version 7.2
function Get-RescueDoor($Car,[double]$Right,[double]$Ahead=.25) {
    $f=$Car.stock.facing
    $r=$Car.stock.right
    if (!(Test-RescuePoint $Car) -or !(Test-RescuePoint $f) -or !(Test-RescuePoint $r)) {
        throw 'No current vehicle orientation.'
    }
    return @{x=$Car.x+$r.x*$Right+$f.x*$Ahead;y=$Car.y+.15;z=$Car.z+$r.z*$Right+$f.z*$Ahead}
}

function Test-BoardApproach($Pair,$Plan) {
    if (!(Test-RescueWalker $Pair $Plan $false) -or !(Test-FieldParked $Pair)) { return $false }
    foreach ($v in $Pair.Host,$Pair.Guest) {
        $car=Get-RescueCar $v $Plan
        $operator=Get-FieldPerson $v $Plan.people[$Plan.walker]
        $other=$v.cars | Where-Object id -eq $Plan.home
        if (!$other -or $other.owner -ne $operator.owner -or $car.cable.id -ne 0 -or $car.stock.cable.attached) { return $false }
        $near=Get-RescueDistance $operator (Get-RescueDoor $car 1.1)
        $far=Get-RescueDistance $operator (Get-RescueDoor $other -1.1)
        if ($near -gt 1.8 -or $far-$near -lt .3) { return $false }
    }
    return $true
}

function Test-RescueRide($Pair,$Plan) {
    if (!(Test-RescuePair $Pair $Plan)) { return $false }
    # Test-FieldActor uses the conventional driver / passenger order. Fusion
    # roles remain unchanged for the separate vehicle and run checks.
    return Test-FieldActor @{Host=$Pair[$Plan.driver];Guest=$Pair[$Plan.walker]} Riding
}

function Get-RideOffset($Car,$Point) {
    if (!(Test-RescuePoint $Point)) { throw 'Unknown object in the cabin survey.' }
    $dx=$Point.x-$Car.x
    $dz=$Point.z-$Car.z
    return @{right=$dx*$Car.stock.right.x+$dz*$Car.stock.right.z
        ahead=$dx*$Car.stock.facing.x+$dz*$Car.stock.facing.z}
}

function Test-FrontTree($Car,$End) {
    $p=Get-RideOffset $Car $End
    return ($p.right -gt 0 -and $p.right -lt 3 -and $p.ahead -gt 1 -and $p.ahead -lt 4)
}

function Test-BackRoute($Car,$Other,$Trees) {
    if (!$Trees.Count) { return $false }
    $parked=Get-RideOffset $Car $Other
    if ([math]::Abs($parked.right) -lt 3 -and $parked.ahead -lt 2) { return $false }
    foreach ($tree in $Trees) {
        $p=Get-RideOffset $Car $tree
        if ([math]::Abs($p.right) -lt 2 -and $p.ahead -lt 0 -and $p.ahead -gt -10) { return $false }
    }
    return $true
}

function Get-BoardPath($Pair,$Plan) {
    if (Test-BoardApproach $Pair $Plan) { return }
    $view=$Pair[$Plan.walker]
    $truck=Get-RescueCar $view $Plan
    # The close tree and a second trunk beyond it can trap the helper at
    # the passenger-side fender. Walk around the other side of this truck.
    if (Test-FrontTree $truck $Plan.end) {
        Get-RescueDoor $truck -2.4 3.4
        Get-RescueDoor $truck -2.35 -3.35
        Get-RescueDoor $truck 2.2 -3.35
        Get-RescueDoor $truck 2 .1
        return
    }
    $person=Get-FieldPerson $view $view.me
    $goal=Get-RescueDoor $truck 1.55 .6
    $front=($view.cars.z | Measure-Object -Maximum).Maximum+3.4
    @{x=$person.x;z=$front}
    @{x=$goal.x;z=$front}
    $goal
}

function Get-BoardStep($Car,$Person,$Goal,[double]$Yaw,[int]$Stuck) {
    # The walking camera follows turns. A long key after a short strafe can
    # head back into a fender. Regain lateral clearance before continuing.
    $at=Get-RideOffset $Car $Person
    $to=Get-RideOffset $Car $Goal
    $outward=$null
    if ($to.right -lt -1.7 -and $at.right -gt -1.7) {
        $outward=Get-RescueDoor $Car -2.65 $at.ahead
    }
    elseif ($to.right -gt 1.5 -and $to.ahead -lt -2 -and $at.ahead -gt -2.65) {
        $outward=Get-RescueDoor $Car $at.right -3.6
    }
    elseif ($to.right -gt 1.5 -and $to.ahead -gt -2 -and $at.right -lt 1.7) {
        $outward=Get-RescueDoor $Car 2.65 $at.ahead
    }
    if ($Stuck -gt 0 -and (!$outward -or $Stuck -gt 1)) {
        # Back away from the obstruction once, then recompute from the new
        # heading. Stop on repeated non-movement instead of forcing the route.
        $outward=@{x=2*$Person.x-$Goal.x;z=2*$Person.z-$Goal.z}
    }
    if ($outward) { return (Get-RescueStep $Person $outward $Yaw).Replace('walk-','step-') }
    $action=Get-RescueStep $Person $Goal $Yaw
    if ($action -eq 'walk-forward') {
        $angle=[math]::PI*$Yaw/180
        $dx=$Goal.x-$Person.x
        $dz=$Goal.z-$Person.z
        $along=$dx*[math]::Sin($angle)+$dz*[math]::Cos($angle)
        # Keep long strides for headings within about twenty degrees.
        if ($along -ge .94*(Get-FieldDistanceM $Person $Goal)) { return $action }
    }
    return $action.Replace('walk-','step-')
}

function Invoke-RescueDrive([string]$Dir,$Plan,$Survey) {
    $driver=$Plan.driver
    $walker=$Plan.walker
    $detached=Wait-FieldFact $Dir 'walking helper after detach' { param($s)
        (Test-RescueWalker $s $Plan $false) -and (Test-FieldParked $s)
    }
    foreach ($point in Get-BoardPath $detached $Plan) {
        $pair=Move-RescueWalker $Dir $Plan $point .45 $false -Board
        if (Test-BoardApproach $pair $Plan) { break }
    }
    $door=Wait-FieldFact $Dir 'empty passenger door on the recovered truck' { param($s) Test-BoardApproach $s $Plan }
    Save-RescueCheckpoint $Dir 'door' $door
    Send-FieldAction $Dir $walker board
    $seated=Wait-FieldFact $Dir 'direct boarding of the recovered vehicle' { param($s) Test-RescueRide $s $Plan }
    Save-RescueCheckpoint $Dir 'passenger' $seated
    $truck=Get-RescueCar $seated.Host $Plan
    $reverse=Test-FrontTree $truck $Plan.end
    $other=$seated.Host.cars | Where-Object id -eq $Plan.home
    if ($reverse -and !(Test-BackRoute $truck $other $Survey[$driver].nearest)) {
        throw 'No clear rear corridor in the surveyed cabin start.'
    }
    $drive=Invoke-FieldDrive $Dir $driver -Reverse:$reverse
    $after=Wait-FieldFact $Dir 'same passenger after driving' { param($s)
        (Test-FieldParked $s) -and (Test-RescueRide $s $Plan)
    }
    foreach ($role in 'Host','Guest') {
        $id=$Plan.people[$walker]
        $from=Get-FieldPerson $seated[$role] $id
        $to=Get-FieldPerson $after[$role] $id
        if ((Get-FieldDistanceM $from $to) -lt 2) { throw 'Passenger did not travel with the recovered truck.' }
        if ($reverse -and (Get-RideOffset (Get-RescueCar $seated[$role] $Plan) (Get-RescueCar $after[$role] $Plan)).ahead -ge 0) {
            throw 'No reverse motion in both views.'
        }
    }
    Save-RescueCheckpoint $Dir 'driven' $after
    Send-FieldAction $Dir $walker exit
    $null=Wait-FieldFact $Dir 'safe exit after driving' { param($s) Test-RescueWalker $s $Plan $false }
    Send-FieldAction $Dir $walker return
    $back=Wait-FieldFact $Dir 'operator back at the original truck' { param($s)
        (Test-RescuePair $s $Plan) -and (Test-FieldActor $s Driving) -and $s[$walker].current -eq $Plan.home
    }
    Save-RescueCheckpoint $Dir 'returned' $back
    return [ordered]@{rideM=$drive.metres; maxGapM=$drive.maxGapM; returned=$true; reverse=$reverse}
}
