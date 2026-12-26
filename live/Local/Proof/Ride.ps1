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

function Get-BoardPath($Pair,$Plan) {
    if (Test-BoardApproach $Pair $Plan) { return }
    $view=$Pair[$Plan.walker]
    $truck=Get-RescueCar $view $Plan
    $dx=$Plan.end.x-$truck.x
    $dz=$Plan.end.z-$truck.z
    $right=$dx*$truck.stock.right.x+$dz*$truck.stock.right.z
    $ahead=$dx*$truck.stock.facing.x+$dz*$truck.stock.facing.z
    # The close tree and a second trunk beyond it can trap the helper at
    # the passenger-side fender. Walk around the other side of this truck.
    if ($right -gt 0 -and $right -lt 3 -and $ahead -gt 1 -and $ahead -lt 4) {
        Get-RescueDoor $truck -1.95 3.3
        Get-RescueDoor $truck -2.05 -3.15
        Get-RescueDoor $truck 1.85 -3.15
        Get-RescueDoor $truck 1.75 .1
        return
    }
    $person=Get-FieldPerson $view $view.me
    $goal=Get-RescueDoor $truck 1.55 .6
    $front=($view.cars.z | Measure-Object -Maximum).Maximum+3.4
    @{x=$person.x;z=$front}
    @{x=$goal.x;z=$front}
    $goal
}

function Invoke-RescueDrive([string]$Dir,$Plan) {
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
    $drive=Invoke-FieldDrive $Dir $driver
    $after=Wait-FieldFact $Dir 'same passenger after driving' { param($s)
        (Test-FieldParked $s) -and (Test-RescueRide $s $Plan)
    }
    foreach ($role in 'Host','Guest') {
        $id=$Plan.people[$walker]
        $from=Get-FieldPerson $seated[$role] $id
        $to=Get-FieldPerson $after[$role] $id
        if ((Get-FieldDistanceM $from $to) -lt 2) { throw 'Passenger did not travel with the recovered truck.' }
    }
    Save-RescueCheckpoint $Dir 'driven' $after
    Send-FieldAction $Dir $walker exit
    $null=Wait-FieldFact $Dir 'safe exit after driving' { param($s) Test-RescueWalker $s $Plan $false }
    Send-FieldAction $Dir $walker return
    $back=Wait-FieldFact $Dir 'operator back at the original truck' { param($s)
        (Test-RescuePair $s $Plan) -and (Test-FieldActor $s Driving) -and $s[$walker].current -eq $Plan.home
    }
    Save-RescueCheckpoint $Dir 'returned' $back
    return [ordered]@{rideM=$drive.metres; maxGapM=$drive.maxGapM; returned=$true}
}
