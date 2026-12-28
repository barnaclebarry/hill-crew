#Requires -Version 7.2
# Extra evidence for a second door hold, after the normal passenger trip.
# The rider stands on the ground. A moving door must leave their hands
# while Z is still down, without carrying the player's capsule away.
. "$PSScriptRoot/CabinWalk.ps1"
. "$PSScriptRoot/GripLoad.ps1"

function Measure-GripTravel($Start,$End,$Walker,$Driver,$Sides,$Overlap) {
    $vehicle=@{owner=$Start[$Driver].me;truck=$Start[$Driver].current}
    $generation=$Start[$Driver].view.generation
    $hand=$End[$Walker].grip
    $other=$End[$Driver].grip
    $press=$other.travel.driveAt
    $applied=$other.travel.throttleAt
    if ($hand.travel.heldAtRelease -isnot [bool] -or !$hand.travel.heldAtRelease -or
        $other.travel.heldAtRelease -isnot [bool] -or $other.travel.heldAtRelease -or
        !(Test-GripInteger $hand.travel.driveAt) -or $hand.travel.driveAt -ne 0 -or
        !(Test-GripInteger $hand.travel.throttleAt) -or $hand.travel.throttleAt -ne 0 -or
        $Start[$Walker].grip.releases -ne 1 -or !(Test-GripInteger $press) -or
        !(Test-GripInteger $applied) -or $applied -lt $press -or $applied -gt $other.end -or
        $applied -gt $hand.releaseAt+175 -or
        $press -lt [math]::Max($hand.begin,$other.begin) -or $press -ge $hand.releaseAt -or
        $press -ge $other.end -or $hand.releaseAt-$press -gt 2500) {
        throw 'No paired hold followed by W and a release with Z still held.'
    }
    foreach ($pair in $Start,$End) {
        $g=$pair[$Driver].grip
        if ($g.travel.driveDown -isnot [bool] -or $g.travel.driveDown -or $pair[$Driver].view.seat -ne 0) {
            throw 'Unexpected drive key or driver seat.'
        }
        if ((Get-RescueDistance (Get-RescueCar $pair.Host $vehicle) (Get-RescueCar $pair.Guest $vehicle)) -gt .25 -or
            (Get-RescueDistance $pair.Host.grip.feet $pair.Guest.grip.feet) -gt .20) {
            throw 'Different parked truck or standing grip position.'
        }
    }
    foreach ($side in $Walker,$Driver) {
        $a=Get-RescueCar $Start[$side] $vehicle
        $b=Get-RescueCar $End[$side] $vehicle
        foreach ($car in $a,$b) {
            if (!(Test-GripInteger $car.owner) -or !(Test-GripInteger $car.id) -or
                !(Test-GripInteger $car.cable.generation) -or $car.cable.generation -ne $generation -or
                $car.local -isnot [bool] -or $car.local -ne ($side -ceq $Driver) -or
                (($car.speed -isnot [double]) -and !(Test-GripInteger $car.speed)) -or
                ![double]::IsFinite($car.speed) -or $car.speed -lt 0 -or $car.speed -gt .12 -or
                !(Test-RescuePoint $car)) { throw "Invalid $side parked truck." }
        }
        $axis=$a.stock.facing
        $right=$a.stock.right
        $g=$End[$side].grip
        $t=$g.travel
        $localPoint=$g.last.point
        if (!(Test-RescuePoint $axis) -or [math]::Abs((Get-RescueDistance $axis @{x=0;y=0;z=0})-1) -gt .02 -or
            !(Test-RescuePoint $right) -or [math]::Abs((Get-RescueDistance $right @{x=0;y=0;z=0})-1) -gt .02 -or
            [math]::Abs($axis.x*$right.x+$axis.y*$right.y+$axis.z*$right.z) -gt .02 -or
            (Get-RescueDistance (Get-CabinPoint $a $localPoint.x $localPoint.y $localPoint.z) $g.anchor) -gt .15 -or
            !(Test-GripInteger $t.movedAt) -or $t.movedAt -lt $press -or $t.movedAt -gt $g.end -or
            $t.movedAt -gt $hand.releaseAt+175 -or (Get-RescueDistance $g.anchor $t.point) -gt .90 -or
            (Get-RescueDistance $t.feet $g.feet) -gt .12) { throw "Incomplete $side moving contact." }
        $carAdvance=$doorAdvance=0.0
        foreach ($n in 'x','y','z') {
            $carAdvance+=($b[$n]-$a[$n])*$axis[$n]
            $doorAdvance+=($t.point[$n]-$g.anchor[$n])*$axis[$n]
        }
        if ($carAdvance -lt 1 -or $doorAdvance -lt .035) {
            throw "No independently measured $side forward door motion during the grip."
        }
        $Sides[$side].truckM=$carAdvance
        $Sides[$side].doorHeldM=$doorAdvance
        $Sides[$side].feetM=Get-RescueDistance $t.feet $g.feet
    }
    if ([math]::Abs($hand.travel.movedAt-$other.travel.movedAt) -gt 250 -or
        (Get-RescueDistance $hand.travel.point $other.travel.point) -gt .32 -or
        (Get-RescueDistance $hand.travel.feet $other.travel.feet) -gt .20) {
        throw 'Moving door or resting truck observations disagree.'
    }
    return [ordered]@{status='PASS';scope='moving door, grounded rider';walker=$Walker;driver=$Driver
        truck=$vehicle.truck;generation=$generation;overlapMs=$Overlap;peers=$Sides;releasedWhileHeld=$true
        throttleAfterWms=$applied-$press;releaseAfterWms=$hand.releaseAt-$press;hanging='UNRUN'}
}

function Invoke-GripMove([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -ceq $Driver -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop") -or ![IO.File]::Exists("$Dir/grip") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/grip-move").Trim() -cne $Driver) { throw 'Moving grip is not armed.' }
    $pair=Wait-FieldFact $Dir 'passenger back on foot after a parked grip' {param($s)
        $s[$Walker].grip.releases -eq 1 -and (Test-ControlWalker $s $Walker) -and
            $null -ne (New-CabinPlan $s $Walker $Driver $false)
    }
    $plan=New-CabinPlan $pair $Walker $Driver $false
    $null=Move-CabinWalker $Dir $plan $pair
    $p=$plan.aim
    $null=Invoke-ViewAim -Run $Dir -Role $Walker -World @($p.x,$p.y,$p.z)
    $before=(Get-GripDoorStart $Dir $Walker $Driver).pair
    $loaded=[IO.File]::Exists("$Dir/load")
    if ($loaded) { $before=Set-GripStance $Dir $plan $before $Walker $Driver }
    Save-RescueCheckpoint $Dir 'grip-move-start' $before
    if (!$loaded) { return Invoke-GripDrive $Dir $Walker $Driver $before $plan }

    $opened=@()
    try {
        foreach ($role in $Walker,$Driver) {
            if ([IO.File]::Exists("$Dir/$role.motion.ndjson")) { throw 'Refusing mixed grip traces.' }
            $path="$Dir/$role.track"
            $file=[IO.File]::Open($path,'CreateNew','Write')
            $opened+=$path
            $file.Dispose()
        }
        Start-Sleep -Milliseconds 870
        $result=Invoke-GripDrive $Dir $Walker $Driver $before $plan
        Start-Sleep -Milliseconds 350
    } finally { foreach ($path in $opened) { [IO.File]::Delete($path) } }
    $result.weight=Read-GripLoad $Dir $Walker $Driver
    return $result
}

function Invoke-GripDrive($Dir,$Walker,$Driver,$before,$plan) {
    # Both games keep their own supervised key edge and release checks.
    # Run one bounded Z hold while the driver performs the standard W pulse.
    $ps=[PowerShell]::Create()
    $work=$null
    try {
        $null=$ps.AddScript({
            param($proof)
            $ErrorActionPreference='Stop'
            . "$proof/../Monitor.ps1"
            . "$proof/Exercise.ps1"
        }.ToString()).AddArgument($PSScriptRoot).Invoke()
        if ($ps.HadErrors) { throw 'Cannot load supervised Z handler.' }
        $ps.Commands.Clear()
        $null=$ps.AddCommand('Send-FieldAction').AddParameter('Dir',$Dir).AddParameter('Role',$Walker).AddParameter('Action','grip')
        $work=$ps.BeginInvoke()
        $held=Wait-FieldFact $Dir 'both riders showing full palm contact before driving' {param($s)
            if ($work.IsCompleted -or !$s[$Walker].grip.down -or $s[$Driver].grip.travel.driveDown -or
                !(Test-CabinPair $s $plan) -or !(Test-ControlWalker $s $Walker)) { return $false }
            foreach ($side in $Walker,$Driver) {
                $g=$s[$side].grip
                if ($g.attempts -ne $before[$side].grip.attempts+1 -or
                    !(Test-GripDoor $g.grip $plan.truck $plan.generation) -or $g.samples -lt 2 -or
                    !$g.resolved -or $null -eq $g.palmError -or $g.palmError -gt .06 -or
                    $g.begin -le $before[$side].atMs -or $s[$side].atMs-$g.end -gt 140) { return $false }
            }
            return $true
        } 2
        if ($work.IsCompleted -or [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$held[$Walker].grip.begin -gt 750 -or
            [IO.File]::ReadAllText("$Dir/grip-move").Trim() -cne $Driver) { throw 'Grip changed before drive.' }
        if ([IO.File]::Exists("$Dir/load") -and (!(Test-GripLoadMarker $Dir) -or
            !(Test-GripPressure $held[$Driver] $held[$Walker] $before))) {
            Save-RescueCheckpoint $Dir 'grip-pressure-blocked' $held
            throw 'No matched stationary door reaction before drive.'
        }
        Send-FieldAction $Dir $Driver drive
        $null=$ps.EndInvoke($work)
        $work=$null
        if ($ps.HadErrors) { throw "Grip hold failed. $($ps.Streams.Error[0])" }
    } finally {
        if ($null -ne $work -and !$work.IsCompleted) {
            try { $null=$ps.EndInvoke($work) } catch { Write-Warning 'Z release interrupted.' }
        }
        $ps.Dispose()
    }
    $after=Wait-FieldFact $Dir 'door moved, both keys up and both trucks at rest' {param($s)
        $s[$Walker].grip.releases -eq 2 -and !$s[$Walker].grip.down -and !$s[$Driver].grip.travel.driveDown -and
        !$s[$Walker].grip.grip -and !$s[$Driver].grip.grip -and (Test-ControlWalker $s $Walker) -and
        (Test-FieldParked $s) -and (Test-ControlMount $s[$Driver] Driving $true)
    }
    Save-RescueCheckpoint $Dir 'grip-move-held' $held
    Save-RescueCheckpoint $Dir 'grip-move-stopped' $after
    if (!(Test-FieldStill $before $after $before[$Walker].me)) { throw 'Walker home moved during Z.' }
    return Measure-GripTrial $before $after $Walker $Driver -Moving
}

function Test-GripMoveFixtures($Start,$Finish,$Walker,$Driver) {
    $a=$Start  | ConvertTo-Json -Depth 10 -Compress | ConvertFrom-Json -AsHashtable
    $b=$Finish | ConvertTo-Json -Depth 10 -Compress | ConvertFrom-Json -AsHashtable
    foreach ($side in $Walker,$Driver) {
        $car=@{id=101;owner=2;local=($side -ceq $Driver);x=2.92;y=.1;z=6.15;speed=0
            cable=@{generation=2};stock=@{facing=@{x=0;y=0;z=1};right=@{x=1;y=0;z=0}}}
        $a[$side].cars=@($car)
        $a[$side].grip.travel=@{driveDown=$false}
        $car=$car.Clone()
        $car.z+=2.1
        $b[$side].cars=@($car)
        $b[$side].grip.travel=@{point=@{x=3.95;y=1.1;z=6.58};feet=$b[$side].grip.feet
            heldAtRelease=($side -ceq $Walker);movedAt=1995;driveDown=$false
            driveAt=if ($side -ceq $Driver) {1540} else {0}
            throttleAt=if ($side -ceq $Driver) {1610} else {0}}
    }
    $a[$Walker].grip.releases=1
    $b[$Walker].grip.releases=2
    $b[$Walker].offer=$null
    $initial=$a|ConvertTo-Json -Depth 10 -Compress
    $json=$b|ConvertTo-Json -Depth 10 -Compress
    $proof=Measure-GripTrial $a $b $Walker $Driver -Moving
    if ($proof.status -cne 'PASS' -or !$proof.releasedWhileHeld -or $proof.peers[$Walker].doorHeldM -lt .17 -or
        $proof.throttleAfterWms -ne 70) {
        throw 'Valid moving door proof rejected.'
    }
    $count=1
    # The local grip point remains fixed while the whole scene turns.
    $a=$initial|ConvertFrom-Json -AsHashtable
    $b=$json|ConvertFrom-Json -AsHashtable
    foreach ($side in $Walker,$Driver) {
        foreach ($point in $a[$side].cars[0],$b[$side].cars[0],$a[$side].grip.feet,$b[$side].grip.feet,
            $b[$side].grip.travel.feet,$b[$side].grip.travel.point,$b[$side].grip.anchor) {
            $point.x,$point.z=$point.z,(-$point.x)
        }
        foreach ($car in $a[$side].cars[0],$b[$side].cars[0]) {
            $car.stock.right=@{x=0;y=0;z=-1}
            $car.stock.facing=@{x=1;y=0;z=0}
        }
    }
    $a[$Walker].grip.point=$b[$Walker].grip.anchor
    $proof=Measure-GripTrial $a $b $Walker $Driver -Moving
    if ($proof.peers[$Walker].doorHeldM -lt .17) {throw 'Door evidence did not rotate with the vehicle.'}
    $count++
    # Replay the measured starter's 1.01 degree pitch and 9.95 degree
    # cross-slope, then reverse both slopes. Rotate the original world
    # observations independently of Get-CabinPoint and preserve local grips.
    foreach ($sign in 1,-1) {
        $a=$initial|ConvertFrom-Json -AsHashtable
        $b=$json|ConvertFrom-Json -AsHashtable
        $right=[Numerics.Vector3]::new(.984737,(.17283835*$sign),.02049438)
        $front=[Numerics.Vector3]::new(-.0239117,(.017712682*$sign),.99955714)
        $up=[Numerics.Vector3]::Cross($front,$right)
        foreach ($side in $Walker,$Driver) {
            foreach ($point in $a[$side].cars[0],$b[$side].cars[0],$a[$side].grip.feet,$b[$side].grip.feet,
                $b[$side].grip.travel.feet,$b[$side].grip.travel.point,$b[$side].grip.anchor) {
                $v=$right*[float]$point.x+$up*[float]$point.y+$front*[float]$point.z
                $point.x,$point.y,$point.z=[double]$v.X,[double]$v.Y,[double]$v.Z
            }
            foreach ($car in $a[$side].cars[0],$b[$side].cars[0]) {
                $car.stock.right=@{x=[double]$right.X;y=[double]$right.Y;z=[double]$right.Z}
                $car.stock.facing=@{x=[double]$front.X;y=[double]$front.Y;z=[double]$front.Z}
            }
        }
        $a[$Walker].grip.point=$b[$Walker].grip.anchor
        $proof=Measure-GripTrial $a $b $Walker $Driver -Moving
        foreach ($side in $Walker,$Driver) {
            $motion=$proof.peers[$side]
            if ([math]::Abs($motion.doorHeldM-.18) -gt .00001 -or
                [math]::Abs($motion.truckM-2.1) -gt .00001 -or $motion.feetM -ne 0) {
                throw 'Pitch or roll changed the measured door or standing position.'
            }
        }
        $count++
        # Agreement between peers cannot replace the 120 mm foot-root
        # limit at the farthest measured grip.
        foreach ($axis in 'y','z') {
            $bad=$b|ConvertTo-Json -Depth 10 -Compress|ConvertFrom-Json -AsHashtable
            foreach ($side in $Walker,$Driver) { $bad[$side].grip.travel.feet[$axis]+=.121 }
            $rejected=$false
            try { $null=Measure-GripTrial $a $bad $Walker $Driver -Moving } catch { $rejected=$true }
            if (!$rejected) { throw "Accepted shared $axis foot motion on a moving slope." }
            $count++
        }
    }
    foreach ($failure in @(
        { $b[$Walker].grip.travel.driveAt=1540 },
        { $b[$Walker].grip.travel.throttleAt=1610 },
        { $b[$Driver].grip.travel.heldAtRelease=$true },
        { $b[$Driver].grip.travel.throttleAt='1610' },
        { $b[$Driver].grip.travel.throttleAt=0 },
        { $b[$Driver].grip.travel.throttleAt=2060 },
        { $a[$Driver].cars[0].stock.right.z=.15 },
        { $a[$Driver].cars[0].stock.right.x=.01 },
        { $a[$Driver].cars[0].z-=4 },
        { $a[$Driver].cars[0].z-=4; $a[$Walker].cars[0].z-=4 },
        { $a[$Driver].grip.feet.x+=4; $b[$Driver].grip.feet.x+=4; $b[$Driver].grip.travel.feet.x+=4 },
        { $b[$Driver].grip.travel.feet.z+=.11; $b[$Walker].grip.travel.feet.z-=.11 },
        { $b[$Walker].grip.travel.heldAtRelease=$false },
        { $b[$Walker].grip.travel.heldAtRelease='true' },
        { $b[$Walker].grip.travel.movedAt=1600 },
        { $b[$Walker].grip.travel.point.z-=.18 },
        { $b[$Driver].grip.travel.point.z-=.4 },
        { $b[$Driver].grip.travel.point.x+=.4 },
        { $b[$Driver].grip.travel.feet.x+=.2 },
        { $b[$Driver].grip.travel.movedAt=2500 },
        { $b[$Driver].grip.travel.driveAt=2070 },
        { $b[$Driver].grip.travel.driveAt='1540' },
        { $b[$Driver].grip.travel.driveDown=$true },
        { $b[$Driver].grip.travel.point.z=[double]::NaN },
        { $b[$Driver].cars[0].speed=.13 },
        { $b[$Driver].cars[0].id='101' },
        { $b[$Walker].cars[0].cable.generation++ },
        { $b[$Walker].cars[0].z-=2 },
        { $b[$Driver].cars[0].z-=.4 },
        { $b[$Walker].grip.releases-- },
        { $b[$Driver].grip.error=.3 }
    )) {
        $a=$initial|ConvertFrom-Json -AsHashtable
        $b=$json|ConvertFrom-Json -AsHashtable
        & $failure
        $rejected=$false
        try { $null=Measure-GripTrial $a $b $Walker $Driver -Moving } catch { $rejected=$true }
        if (!$rejected) { throw "Moving grip accepted $failure." }
        $count++
    }
    return $count
}
