#Requires -Version 7.2
# After Wait-FieldFleet only. Use the same E, view, G, Music and W requests
# as the paired pilot. A convoy is a separate result with no rear-seat credit.
. "$PSScriptRoot/GarageSurvey.ps1"

function Test-FleetLane($Row,$Truck) {
    $car=$Row.cars.Where({$_.id -eq $Truck})
    if ($car.Count -ne 1) { return $false }
    foreach ($other in $Row.cars) {
        if ($other.id -eq $Truck) { continue }
        $p=Get-RideOffset $car[0] $other
        if ([math]::Abs($p.right) -lt 2.5 -and $p.ahead -gt -4.8 -and $p.ahead -lt 22) { return $false }
    }
    return $true
}

function New-FleetRide($Rows) {
    $roles=@('Host','Guest','Third','Fourth')
    if (!(Measure-FieldFleet $Rows $roles)) { throw 'Four parked owners and the complete vehicle roster are required.' }
    $p=@{roles=$roles; initial=$Rows; target=@{}; mounted=@{}; drivers=@('Host'); walkers=@('Guest','Third','Fourth')}
    foreach ($role in $roles) {
        $row=$Rows[$role]
        $p.mounted[$role]=@{driver=$role;seat=0}
        if ($row.cars.Where({$_.speed -lt 0 -or $_.speed -gt .12}).Count) { throw 'Fleet still moving.' }
    }
    $front=$Rows.Host.current
    $layout=$Rows.Host.capacity.cars.Where({$_.id -eq $front})[0]
    if ($layout['count'] -eq 4 -and $layout.measured -eq $true -and $layout.basis -cin 'seats','doors+glass') {
        $p.kind='four seats'
        # Stage the left passenger first, then the two on the right.
        $p.target.Guest=@{driver='Host';seat=2}
        $p.target.Third=@{driver='Host';seat=1}
        $p.target.Fourth=@{driver='Host';seat=3}
    } elseif ($layout['count'] -eq 2) {
        $p.kind='two pairs'
        # The three guests can arrive in any order. Pair each rear truck
        # with the truck in front of it, using the actual four views of
        # the cabin spawn. A late roster or a different formation cannot
        # authorize a drive. Test-FleetLane still runs for both drivers.
        $places=@{}
        foreach ($observer in $roles) {
            $fleet=$Rows[$observer].cars
            $lead=$fleet.Where({$_.id -eq $front})
            if ($lead.Count -ne 1) { return }
            $position=@{}
            foreach ($peer in $roles[1..3]) {
                $car=$fleet.Where({$_.id -eq $Rows[$peer].current -and $_.owner -eq $Rows[$peer].me})
                if ($car.Count -ne 1) { return }
                $offset=Get-RideOffset $lead[0] $car[0]
                $left=[math]::Abs($offset.right) -lt .8
                $right=[math]::Abs($offset.right-5) -lt .8
                $back=[math]::Abs($offset.ahead+7) -lt .9
                $place=if ($back -and $left) { 'rearLeft' }
                    elseif ($back -and $right) { 'rearRight' }
                    elseif ($right -and [math]::Abs($offset.ahead) -lt .9) { 'frontRight' }
                    else { return }
                if ($position.Contains($place) -or
                    ($places.Contains($place) -and $places[$place] -cne $peer)) { return }
                $position[$place]=$peer
            }
            $places=$position
        }
        $p.drivers+=@($places.frontRight)
        $p.walkers=@($places.rearLeft,$places.rearRight)
        $p.target[$places.rearLeft]=@{driver='Host';seat=1}
        $p.target[$places.rearRight]=@{driver=$places.frontRight;seat=1}
    } else { throw 'Inconclusive cabin. Cannot authorize boarding.' }
    $p.seating=[ordered]@{}
    foreach ($driver in $p.drivers) {
        $owner=$Rows[$driver]
        $reference=$Rows.Host.capacity.cars.Where({$_.id -eq $owner.current})[0]
        $complete=$true
        foreach ($role in $roles) {
            if (!(Test-FleetLane $Rows[$role] $owner.current)) { return }
            $car=$Rows[$role].cars.Where({$_.id -eq $owner.current})[0]
            $cabin=$Rows[$role].capacity.cars.Where({$_.id -eq $owner.current})
            if ($cabin.Count -ne 1 -or $cabin[0].driver -ne $owner.me -or
                $car.kinematic -isnot [bool] -or $car.kinematic -or $owner.view.generation -le 0 -or
                $car.cable.generation -ne $owner.view.generation) { throw "Inconsistent fleet cabin on $role." }
            Assert-CabinSlots $cabin[0] $reference $owner.current $owner.view.generation
            $complete=$complete -and $cabin[0].measured
        }
        $p.seating[$driver]=[ordered]@{views=$roles.Count;capacity=$reference['count'];basis=$reference.basis;
            scanComplete=$complete;rearVerified=$reference['count'] -eq 4}
        foreach ($leg in $p.target.Values) {
            if ($leg.driver -ceq $driver) { $leg.slot=$reference.slots.Where({$_.Seat -eq $leg.seat})[0] }
        }
    }
    return $p
}

# Match the camera to its seat and all four observed avatar roots to the
# expected truck generation. A temporarily walking person occupies no slot.
function Test-FleetView($Plan,$Role,$Row,[switch]$Moving,[switch]$MusicMenu,[switch]$OpeningMusic) {
    $start=$Plan.initial[$Role]
    $assignment=$Plan.mounted[$Role]
    $mode=if ($assignment.seat -lt 0) {'Walking'} elseif ($assignment.seat) {'Riding'} else {'Driving'}
    $vehicle=$Plan.initial[$assignment.driver]
    $view=$Row.view
    $cap=$Row.capacity
    # The rider's real music menu pauses local driving controls. Keep the
    # full roster, camera, cabin, handbrake and stationary checks active.
    if ($OpeningMusic -and !$MusicMenu) { return $false }
    if ($MusicMenu) {
        if ($Moving -or $mode -cne 'Riding' -or $Row.state -cne 'StateMusicMenu' -or
            $Row.paused -isnot [bool] -or $Row.navigation.top -cne 'MusicMenu') { return $false }
        if ($OpeningMusic) {
            if ($Row.paused -or $Row.inputMap -cne 'UIWithCameraZoomAndOrbit') { return $false }
        } elseif (!$Row.paused -or $Row.inputMap -cne 'MusicMenu') { return $false }
    } elseif ($Row.state -cne 'StateGame' -or $Row.paused -ne $false) { return $false }
    if (!$Row -or $Row.pid -ne $start.pid -or $Row.run -cne $start.run -or $Row.me -ne $start.me -or
        $Row.host -ne $start.host -or $Row.scene -cne $start.scene -or
        $Row.area -cne $start.area -or $Row.expected -ne 4 -or
        !$Row.crew -or !$Row.motor -or !$Row.running -or !$Row.spawned -or !$Row.inField -or !$Row.both -or
        $Row.tick -lt $start.tick -or $Row.atMs -lt $start.atMs -or $Row.cars.Count -ne 4 -or
        $Row.people.Count -ne 4 -or $cap.cars.Count -ne 4 -or $cap.me -ne $Row.me -or
        $cap.mode -cne $mode -or $Row.mode -cne $mode -or $view.mode -cne $mode -or
        $cap.seat -ne $assignment.seat -or $view.seat -ne $assignment.seat -or
        $view.truck -ne $vehicle.current -or $view.generation -ne $vehicle.view.generation -or
        $view.frame -le 0 -or !(Test-RescuePoint $view.lens)) { return $false }
    if ($mode -eq 'Walking') {
        $m=$Row.motion
        if (!$view.first -or !(Test-RescuePoint $m) -or !$m.grounded -or $m.speed -gt .12 -or
            $m.carrying -or $m.owner -ne $Row.me -or $m.truck -ne $start.current -or
            $Row.picker.stage -cne 'Closed' -or ![double]::IsFinite($view.worldYaw)) { return $false }
    } else {
        $camera=if ($mode -eq 'Driving') {'Hood'} else {'Orbit'}
        $eye=$cap.cars.Where({$_.id -eq $view.truck})[0].camera
        # All four walking skins are disabled in a seat, including their
        # shadows. The separate passenger brake and lamp sleeves are allowed.
        $pose=$Row.riderPose
        if ($cap.current -ne $vehicle.current -or $Row.current -ne $vehicle.current -or
            $cap.generation -ne $view.generation -or !$view.hood -or $view.first -ne $false -or
            !$pose -or $pose.player -ne $Row.me -or $pose.frame -ne $view.frame -or !$pose.local -or
            !$pose.Seated -or $pose.first -ne $false -or $pose.mask -ne 0 -or $pose.shadow -ne 0 -or
            !$eye -or (Get-RescueDistance $view.lens @{x=$eye.X;y=$eye.Y;z=$eye.Z}) -gt .08 -or
            $view.live -cne $camera -or $view.selected -cne $camera) { return $false }
    }
    foreach ($owner in $Plan.roles) {
        $homeView=$Plan.initial[$owner]
        $cars=$Row.cars.Where({$_.id -eq $homeView.current})
        $caps=$cap.cars.Where({$_.id -eq $homeView.current})
        $a=$cars[0]
        $c=$caps[0]
        if ($owner -cin $Plan.drivers -and (!$c -or $a.kinematic -isnot [bool] -or $a.kinematic -or
            $c['count'] -ne $Plan.seating[$owner].capacity -or $c.slots.Count -ne $c['count'] -or
            $c.basis -cne $Plan.seating[$owner].basis)) { return $false }
        if ($cars.Count -ne 1 -or $caps.Count -ne 1 -or $a.owner -ne $homeView.me -or
            $a.local -ne ($homeView.me -eq $Row.me) -or $a.cable.generation -ne $homeView.view.generation -or
            $c.generation -ne $a.cable.generation -or $a.cable.id -ne 0 -or $a.cable.attached -ne $false -or
            !(Test-RescuePoint $a) -or !(Test-RescuePoint $a.stock.facing) -or !(Test-RescuePoint $a.stock.right) -or
            $null -eq $a.speed -or ![double]::IsFinite($a.speed) -or $a.speed -lt 0 -or
            (!$Moving -and $a.speed -gt .12)) { return $false }
        $occupants=0
        foreach ($seatRole in $Plan.roles) {
            $seat=$Plan.mounted[$seatRole]
            if ($seat.driver -cne $owner -or $seat.seat -lt 0) { continue }
            $person=$Plan.initial[$seatRole].me
            $slot=$c.slots.Where({$_.Seat -eq $seat.seat})
            $body=$Row.people.Where({$_.owner -eq $person})
            $tag=if ($seat.seat) {'Riding'} else {'Driving'}
            if ($slot.Count -ne 1 -or $slot[0].Truck.NetworkId -ne $a.id -or
                $slot[0].Truck.Generation -ne $c.generation -or $body.Count -ne 1 -or !$body[0].seated -or $body[0].carrying -or
                !$body[0].mesh -or !$body[0].hiddenInSeat -or $body[0].visible -ne $false -or
                !(Test-RescuePoint $body[0]) -or $c.driver -ne $homeView.me -or
                $c.occupants.Where({$_.player -eq $person -and $_.seat -eq $seat.seat -and $_.mode -ceq $tag}).Count -ne 1) {
                return $false
            }
            $pos=$slot[0].LocalPosition
            if ((Get-RescueDistance $body[0] (Get-CabinPoint $a $pos.X $pos.Y $pos.Z)) -gt .3) { return $false }
            $occupants++
        }
        if ($c.occupants.Count -ne $occupants) { return $false }
        if ($occupants -eq 4) {
            if ($Row.hud -ne $true -or $c.measured -ne $true -or $c.basis -cnotin 'seats','doors+glass' -or
                $c['count'] -ne 4 -or $c.slots.Count -ne 4) { return $false }
            $ids=@(0,0,0,0)
            foreach ($seatRole in $Plan.roles) { $ids[$Plan.mounted[$seatRole].seat]=$Plan.initial[$seatRole].me }
            $expected='Driver P{0}   /   Front P{1}   /   Rear left P{2}   /   Rear right P{3}' -f $ids
            if ($c.caption -cne $expected) { return $false }
        }
    }
    return $true
}

function Test-FleetParked($Plan,$Rows,[string]$MovingDriver='') {
    foreach ($role in $Plan.roles) {
        $row=$Rows[$role]
        if (!(Test-FleetView $Plan $role $row)) { return $false }
        foreach ($owner in $Plan.roles) {
            $id=$Plan.initial[$owner].me
            $car=$row.cars.Where({$_.owner -eq $id})[0]
            $peer=$Rows.Host.cars.Where({$_.owner -eq $id})[0]
            $prior=$Plan.parked[$role].cars.Where({$_.owner -eq $id})[0]
            if ((Get-RescueDistance $car $peer) -gt .4 -or
                ($MovingDriver -cne $owner -and (Get-RescueDistance $car $prior) -gt .25)) { return $false }
            if ($Plan.mounted[$owner].seat -eq -1) {
                $body=$row.people.Where({$_.owner -eq $id})
                $walk=$Rows[$owner].people.Where({$_.owner -eq $id})
                if ($body.Count -ne 1 -or $walk.Count -ne 1 -or $body[0].seated -ne $false -or
                    $body[0].carrying -or (Get-RescueDistance $body[0] $walk[0]) -gt .3 -or
                    (Get-FieldDistanceM $Rows[$owner].motion $body[0]) -gt .35) { return $false }
            }
        }
    }
    return $true
}

function Test-FleetDoor($Plan,$Walker,$Row) {
    $o=$Row.offer
    if ($Row.mode -ceq 'Driving') {
        return ($Walker -cin $Plan.walkers -and !$Plan.mounted[$Walker].seat -and $o.kind -ceq 'Exit' -and
            $o.prompt -cmatch '^E\s+get out$' -and $o.truck -eq $Row.current -and $o.generation -eq $Row.view.generation)
    }
    if ($Row.mode -cne 'Walking' -or $Plan.mounted[$Walker].seat -ne -1) { return $false }
    $leg=$Plan.target[$Walker]
    $source=$Plan.initial[$leg.driver]
    $car=$Row.cars.Where({$_.id -eq $source.current})[0]
    $door=$leg.slot.LocalDoor
    $name="(?:P$($source.me)|Truck $($source.current))"
    $prompt=switch ($leg.seat) {
        1 { "ride with $name" }
        2 { "take $name rear left seat" }
        3 { "take $name rear right seat" }
    }
    return ($o.kind -ceq 'Board' -and $o.truck -eq $source.current -and $o.generation -eq $source.view.generation -and
        $o.seat -eq $leg.seat -and $o.type -ceq 'None' -and $o.socket -eq 0 -and $o.prompt -cmatch "^E\s+$prompt$" -and
        (Test-RescuePoint $o) -and (Get-RescueDistance $o (Get-CabinPoint $car $door.X ($door.Y+.85) $door.Z)) -le .20 -and
        (Get-RescueDistance $Row.motion (Get-CabinPoint $car $door.X $door.Y $door.Z)) -le 2)
}

function Confirm-FleetControl($Plan) {
    $dir=$Plan.dir
    foreach ($key in 'watch','live','fleet-drive','radio','brake','fleet','mode.txt') {
        if (![IO.File]::Exists("$dir/$key")) { throw "Missing four-player marker $key." }
    }
    if ([IO.File]::Exists("$dir/stop") -or [IO.File]::ReadAllText("$dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$dir/fleet").Trim() -cne '4' -or [IO.File]::ReadAllText("$dir/fleet-drive").Trim() -cne 'Host' -or
        $Plan.timer.Elapsed.TotalSeconds -gt 180 -or ([DateTime]::UtcNow-[IO.File]::GetLastWriteTimeUtc("$dir/watch")).TotalSeconds -gt 20) {
        throw 'Outside the supervised four-player drive window.'
    }
    foreach ($role in $Plan.roles) {
        $child=$Plan.children[$role]
        if (!$child -or $child.HasExited -or $child.Id -ne $Plan.initial[$role].pid) { throw "$role closed or changed." }
    }
    [IO.File]::SetLastWriteTimeUtc("$dir/watch",[DateTime]::UtcNow)
}

function Wait-FleetParked($Plan,[string]$Phase,[scriptblock]$Check={ $true },[string]$Moved='') {
    $due=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+120
    $limit=if ($Moved) {20} else {8}
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $limit) {
        Start-Sleep -Milliseconds 145
        Confirm-FleetControl $Plan
        $rows=@{}
        foreach ($role in $Plan.roles) {
            $v=Get-FieldSample $Plan.dir $role
            if ($v -and $v.atMs -ge $due -and $v.tick -gt $Plan.initial[$role].tick) { $rows[$role]=$v }
        }
        if ($rows.Count -eq 4 -and (Test-FleetParked $Plan $rows $Moved) -and (& $Check $rows)) { return $rows }
    }
    $last=foreach ($role in $Plan.roles) {
        $v=$rows[$role]
        "$role $($v.mode)/$($v.view.seat) $($v.offer.prompt)"
    }
    throw "Fleet stalled at $Phase. $($last -join ' | ')"
}

function Send-FleetKey($Plan,$Rows,[string]$Role,[string]$Action) {
    Confirm-FleetControl $Plan
    $dir=$Plan.dir
    $v=$Rows[$Role]
    if ($Role -cnotin $Plan.roles -or !(Test-FleetParked $Plan $Rows) -or
        [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$v.atMs -gt 1400) { throw 'No fresh fleet reading.' }
    $allowed=switch -Regex -CaseSensitive ($Action) {
        '^use$' { Test-FleetDoor $Plan $Role $v }
        '^(walk|step)-(left|right|forward|back)$' { $Role -cin $Plan.walkers -and $v.mode -ceq 'Walking' }
        '^(brake|radio-wheel)$' { $Plan.kind -eq 'two pairs' -and $Role -cin $Plan.walkers -and $v.mode -ceq 'Riding' }
        '^drive$' { $Role -cin $Plan.drivers -and $v.mode -ceq 'Driving' -and (Test-FleetLane $v $v.current) -and
            !$Plan.walkers.Where({$Plan.mounted[$_].seat -lt 1}).Count }
        default { $false }
    }
    if (!$allowed) { throw "Invalid $Role $Action during fleet drive." }
    $log="$dir/$Role.log"
    $before=[IO.FileInfo]::new($log).Length
    $pending="$dir/$Role.fleet-pending"
    [IO.File]::WriteAllText($pending,$Action)
    [IO.File]::Move($pending,"$dir/$Role.request")
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt 6) {
        Start-Sleep -Milliseconds 120
        Confirm-FleetControl $Plan
        $stream=[IO.File]::Open($log,'Open','Read','ReadWrite')
        try {
            $stream.Position=$before
            $reader=[IO.StreamReader]::new($stream)
            try { $lines=$reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        if ($lines -match 'check .*missed|check .*cancelled|check rejected') { break }
        if ($lines -match "check $Action released") { return }
    }
    throw "Missing $Role $Action release."
}

function Join-FleetTruck($Plan,$Rows,$Walker) {
    $leg=$Plan.target[$Walker]
    Send-FleetKey $Plan $Rows $Walker use
    $Plan.mounted[$Walker]=@{driver=$Walker;seat=-1}
    $rows=Wait-FleetParked $Plan "$Walker exit"
    $driver=$rows[$leg.driver]
    $car=$rows[$Walker].cars.Where({$_.id -eq $driver.current})[0]
    $door=$leg.slot.LocalDoor
    $side=[math]::Sign($door.X)
    $goal=Get-CabinPoint $car ($door.X+.85*$side) 0 $door.Z
    $route=@{start=$rows;walker=$Walker;owner=$driver.me;truck=$driver.current;side=$side;socket=0;goal=$goal}
    $path=@(Get-CabinPath $route)
    if (!$path.Count) { $path=@($goal) }
    $f=$car.stock.facing
    $yaw=[math]::Atan2($f.x,$f.z)*180/[math]::PI
    if ((Get-ViewDelta $rows[$Walker].view.worldYaw $yaw) -gt 3) {
        Confirm-FleetControl $Plan
        $v=$rows[$Walker].motion
        $null=Invoke-ViewAim -Run $Plan.dir -Role $Walker -World @(($v.x+4*$f.x),($v.y+1.55),($v.z+4*$f.z))
        $rows=Wait-FleetParked $Plan "$Walker row alignment"
    }
    $steps=0
    $metres=0.0
    foreach ($point in $path) {
        $stuck=0
        while ((Get-FieldDistanceM $rows[$Walker].motion $point) -gt .36) {
            $before=$rows[$Walker].motion
            $heading=$rows[$Walker].view.worldYaw
            if ($steps -ge 28 -or (Get-ViewDelta $heading $yaw) -gt 4) { throw "$Walker approach did not converge." }
            $action=Get-RescueStep $before $point $heading
            Send-FleetKey $Plan $rows $Walker $action
            $rows=Wait-FleetParked $Plan "$Walker $action"
            $delta=Get-FieldDistanceM $before $rows[$Walker].motion
            if ($delta -lt .08) { $stuck++ } else { $stuck=0 }
            if ($stuck -ge 2) { throw "$Walker blocked while walking to seat $($leg.seat)." }
            $steps++
            $metres+=$delta
        }
    }
    $aim=Get-CabinPoint $car $door.X ($door.Y+.85) $door.Z
    Confirm-FleetControl $Plan
    $look=Invoke-ViewAim -Run $Plan.dir -Role $Walker -World @($aim.x,$aim.y,$aim.z)
    $rows=Wait-FleetParked $Plan "$Walker door" { param($s) Test-FleetDoor $Plan $Walker $s[$Walker] }
    $prompt=$rows[$Walker].offer.prompt
    Send-FleetKey $Plan $rows $Walker use
    $Plan.mounted[$Walker]=$leg
    $rows=Wait-FleetParked $Plan "$Walker seated"
    $Plan.visits[$Walker]=[ordered]@{truck=$driver.current;driver=$leg.driver;seat=$leg.seat;prompt=$prompt
        steps=$steps;walkM=[math]::Round($metres,2);views=4;doorPicture=$look.picture}
    return $rows
}

# Tail only this gesture. Keep enough overlap for the last parked sample.
function Get-FleetOffsets($Plan) {
    $offsets=@{}
    foreach ($role in $Plan.roles) {
        $file=[IO.FileInfo]::new("$($Plan.dir)/$role.rescue.ndjson")
        $offsets[$role]=[math]::Max(0L,$file.Length-262144L)
    }
    return $offsets
}

function Read-FleetTrace($Plan,$Start,$End,$Offsets,[switch]$Brake) {
    $records=@{}
    foreach ($role in $Plan.roles) {
        $a=$Start[$role]
        $b=$End[$role]
        $frames=[Collections.Generic.List[object]]::new()
        $events=[Collections.Generic.List[object]]::new()
        $stream=[IO.File]::Open("$($Plan.dir)/$role.rescue.ndjson",'Open','Read','ReadWrite')
        try {
            if ($stream.Length-$Offsets[$role] -gt 32MB) { throw 'Fleet trace exceeded window.' }
            $stream.Position=$Offsets[$role]
            $reader=[IO.StreamReader]::new($stream)
            if ($stream.Position) { $null=$reader.ReadLine() }
            while (($line=$reader.ReadLine()) -ne $null) {
                if (!$line.Contains('"action":"field"')) { continue }
                $e=ConvertFrom-Json $line -AsHashtable -Depth 24
                $r=$e.data
                if ($r.atMs -lt $a.atMs) { continue }
                if ($e.action -cne 'field' -or $e.run -cne $a.run -or $e.pid -ne $a.pid -or $e.owner -ne $a.me -or
                    $r.run -cne $a.run -or $r.pid -ne $a.pid -or $r.me -ne $a.me) { throw "Invalid $role source." }
                $frames.Add($r)
                if ($r.atMs -ge $b.atMs) { break }
            }
        } finally { $stream.Dispose() }
        if ($frames.Count -lt 3 -or $frames[0].atMs -ne $a.atMs -or $frames[-1].atMs -ne $b.atMs -or
            $frames[0].tick -ne $a.tick -or $frames[-1].tick -ne $b.tick) { throw "Incomplete $role samples." }
        if ($Brake) {
            foreach ($line in (Get-Content -LiteralPath "$($Plan.dir)/$role.brake.ndjson" -ReadCount 0)) {
                $e=ConvertFrom-Json $line -AsHashtable
                if ($e.run -cne $a.run -or $e.pid -ne $a.pid -or $e.role -cne $role -or
                    $e.action -cin 'fault','unsupported','truncated') { throw "Invalid $role brake source." }
                if ($e.atMs -ge $a.atMs -and $e.atMs -le $b.atMs) { $events.Add($e) }
            }
        }
        $records[$role]=@{frames=$frames.ToArray();events=$events.ToArray()}
    }
    return $records
}

# The host's last-confirmed echo can stay empty even under throttle. The
# existing brake observer reads this cabin's current packet on the input
# owner and the confirmed packet on the riding peer. Require both, never
# substitute whichever value happens to indicate motion.
function Get-FleetDriveTick($Frame,$Car,$Role,$Driver) {
    $b=$Frame.brake
    $local=$Role -ceq $Driver
    if (!(Test-BrakePacket $b $Role $local) -or $b.me -ne $Frame.me -or
        $b.truck -ne $Car.id -or $b.generation -ne $Car.cable.generation -or
        $b.seat -ne $Frame.view.seat -or $b.driver -ne $Car.owner -or
        $b.gas -isnot [bool] -or $Frame.view.w -isnot [bool] -or
        ($b.inputTick -isnot [int] -and $b.inputTick -isnot [long]) -or
        ($b.throttle -isnot [long] -and $b.throttle -isnot [double]) -or
        ($b.speed -isnot [long] -and $b.speed -isnot [double]) -or
        ![double]::IsFinite($b.throttle) -or $b.speed -ne $Car.speed -or
        (!$local -and ($b.gas -or $Frame.view.w -or $b.throttle -ne $Car.throttle))) {
        throw "Unmatched $Role throttle or driver during $Driver drive."
    }
    if ($Car.speed -gt .5 -and $b.throttle -gt .2 -and (!$local -or ($b.gas -and $Frame.view.w))) {return $b.inputTick}
    0
}

function Measure-FleetRun($Plan,$Records,[string]$Driver) {
    if ($Driver -cnotin $Plan.drivers -or $Plan.walkers.Where({$Plan.mounted[$_].seat -ne $Plan.target[$_].seat -or
        $Plan.mounted[$_].driver -cne $Plan.target[$_].driver}).Count) { throw 'Unexpected driver or incomplete fleet.' }
    $id=$Plan.initial[$Driver].current
    $riders=@($Plan.walkers.Where({$Plan.target[$_].driver -ceq $Driver}))
    $views=[ordered]@{}
    foreach ($role in $Plan.roles) {
        $frames=$Records[$role].frames
        $first=$frames[0]
        $last=$frames[-1]
        $lastFrame=$null
        $leg=$Plan.mounted[$role]
        $atWindow=0
        $moving=$powered=0
        $cabin=$leg.driver -ceq $Driver
        $lastPowered=0L
        $peak=0.0
        $startCar=$first.cars.Where({$_.id -eq $id})[0]
        foreach ($s in $frames) {
            if (!(Test-FleetView $Plan $role $s -Moving) -or ($lastFrame -and
                ($s.atMs -le $lastFrame.atMs -or $s.atMs-$lastFrame.atMs -gt 500 -or $s.tick -lt $lastFrame.tick))) {
                throw "Invalid $role seat, camera or sample continuity during $Driver drive."
            }
            $lastFrame=$s
            if ($leg.seat -ge 2 -and (Test-RearWindow $s.view $Plan.target[$role].slot Forward)) { $atWindow++ }
            foreach ($car in $s.cars) {
                if ($car.id -eq $id) {
                    if ($car.speed -gt .5) { $moving++ }
                    if ($cabin) {
                        $packet=Get-FleetDriveTick $s $car $role $Driver
                        if ($packet -gt $lastPowered) { $lastPowered=$packet; $powered++ }
                    } elseif ($car.throttle -gt .2 -and $car.speed -gt .5) { $powered++ }
                    $peak=[math]::Max($peak,[double]$car.speed)
                } else {
                    $parked=$first.cars.Where({$_.id -eq $car.id})[0]
                    if ($car.speed -gt .12 -or (Get-RescueDistance $car $parked) -gt .25) {
                        throw "An uncommanded truck moved in $role."
                    }
                }
            }
        }
        $endCar=$last.cars.Where({$_.id -eq $id})[0]
        if ($leg.seat -ge 2 -and !$atWindow) {
            throw "No unobstructed rear window sample for $role in seat $($leg.seat) during $Driver drive."
        }
        $distance=Get-FieldDistanceM $startCar $endCar
        if ($moving -lt 2 -or ($cabin -and $powered -lt 2) -or $distance -lt 2 -or
            $startCar.speed -gt .12 -or $endCar.speed -gt .12 -or $last.atMs-$first.atMs -lt 1750) {
            throw "Missing $role displacement, throttle, motion or stop."
        }
        $min=$distance
        foreach ($rider in $riders) {
            $who=$Plan.initial[$rider].me
            $metres=Get-FieldDistanceM (Get-FieldPerson $first $who) (Get-FieldPerson $last $who)
            if ($metres -lt 2) { throw "$role did not see $rider travel." }
            $min=[math]::Min($min,[double]$metres)
        }
        $views[$role]=[ordered]@{samples=$frames.Count;moving=$moving;powered=$powered;peakMps=[math]::Round($peak,2)
            rearWindowFrames=$atWindow;travelM=[math]::Round($distance,2);minTravelM=[math]::Round($min,2)}
    }
    [ordered]@{status='PASS';truck=$id;driver=$Driver;passengers=$riders;views=$views}
}

function Test-FleetCabins($Rows,$Walker,$Driver,$Before) {
    foreach ($role in $Walker,$Driver) {
        $v=$Rows[$role]
        $n=$v.navigation
        if (!$v.brake -or $v.brake.issue -or !$v.brake.binding -or $v.brake.g -ne $false -or
            $v.brake.shown -ne $false -or $v.brake.parking -ne $false -or $v.brake.accepted.Count -or
            $v.brake.truck -ne $Rows[$Driver].current -or $v.brake.generation -ne $v.view.generation -or
            !$n -or $n.error -or !$n.top -or $n.open -ne $false -or $n.stage -cne 'Closed' -or
            $n.wheel.fault -ne $false -or $n.wheel.opened -ne $n.wheel.closed -or
            ($role -eq $Walker -and !$n.orbit) -or ($role -eq $Driver -and !$n.driving)) { return $false }
    }
    return ((Test-CrewStation $Rows $Walker $Driver) -and (Test-StationReceipt $Rows $Walker $Driver $Before))
}

function Measure-FleetIsolation($Plan,$Records,$Walker,$Driver,[switch]$Brake,$Confirmed) {
    if ($Plan.kind -cne 'two pairs' -or $Plan.target[$Walker].driver -cne $Driver) { throw 'Convoy required.' }
    $menuFrames=0
    $menuClosed=$false
    foreach ($role in $Plan.roles) {
        $before=$Records[$role].frames[0]
        $other=$role -cnotin $Walker,$Driver
        $previous=$null
        $openingAt=$null
        $closeDue=$false
        foreach ($s in $Records[$role].frames) {
            $music=!$Brake -and $role -ceq $Walker -and $s.state -ceq 'StateMusicMenu'
            # The game can push the menu onto the stack one frame before
            # switching the input map. One observed transition took 90 ms.
            # It earns no menu credit and must be immediately followed by
            # a paused MusicMenu frame with the new map and a good read.
            $opening=$music -and !$s.paused -and !$menuFrames -and $previous -and
                $previous.state -ceq 'StateGame' -and $previous.inputMap -ceq $s.inputMap -and
                !$s.radio.error -and $s.radio.changes -eq $before.radio.changes -and
                $s.cabin.sequence -eq $before.cabin.sequence
            if ($null -ne $openingAt -and (!$music -or !$s.paused -or $s.radio.error -or
                $s.atMs-$openingAt -gt 175)) { throw 'Music menu input map did not settle.' }
            # The same transition may precede the radial's close callback.
            # In the signed convoy its seventh painted frame still showed
            # 1 open / 0 close. Require restoration and the matching close
            # on the very next observation (99 ms in that trip).
            $wheel=$s.navigation.wheel
            if ($closeDue -and ($wheel.restored -isnot [bool] -or !$wheel.restored -or
                $wheel.fault -ne $false -or !(Test-CabinWheel $s $before Music))) {
                throw 'Radial did not close on entry to Music.'
            }
            $closeDue=$opening -and $wheel.closed -eq $before.navigation.wheel.closed
            $openingAt=if ($opening) { $s.atMs } else { $null }
            if (!(Test-FleetView $Plan $role $s -MusicMenu:$music -OpeningMusic:$opening) -or ($previous -and
                ($s.atMs -le $previous.atMs -or $s.atMs-$previous.atMs -gt 350))) { throw "$role cabin interrupted." }
            $previous=$s
            if ($music) {
                # A split deck read can mask the busy flag for a frame. It
                # cannot count as a real menu observation or a confirmation.
                $selection=if ($closeDue) {
                    $wheel.restored -is [bool] -and !$wheel.restored -and $wheel.fault -eq $false -and
                        (Test-CabinPaint $s $before Music)
                } else { Test-CabinWheel $s $before Music }
                if ($menuClosed -or !$selection -or
                    ($s.radio.error -cne 'WheelFailure' -and
                    ($s.radio.error -or $s.radio.busy -isnot [bool] -or !$s.radio.busy))) {
                    throw 'Unexpected passenger menu or second selection.'
                }
                if (!$opening -and !$s.radio.error) { $menuFrames++ }
            } elseif ($role -ceq $Walker -and $menuFrames) { $menuClosed=$true }
            if (!$Brake -and ($s.brake.g -ne $false -or $s.brake.shown -ne $false -or
                $s.brake.parking -ne $false -or $s.brake.accepted.Count)) { throw "Brake activity during music on $role." }
            if (!$other) { continue }
            if ($s.brake.parking -ne $false -or $s.brake.shown -ne $false -or $s.brake.g -ne $false -or
                $s.brake.accepted.Count -or $s.brake.truck -ne $before.current -or $s.brake.generation -ne $before.view.generation -or
                !$before.radio.deck -or !$s.radio.deck -or $s.radio.error -or $s.radio.busy -or
                $s.radio.receipts -ne $before.radio.receipts -or $s.cabin.sequence -ne $before.cabin.sequence -or
                $s.radio.changes -ne $before.radio.changes -or $s.navigation.wheel.opened -ne $before.navigation.wheel.opened) {
                throw "Unrelated $role cabin changed."
            }
            foreach ($key in 'album','track','index','count','playing') {
                if ($null -eq $s.radio.deck.$key -or $s.radio.deck.$key -ne $before.radio.deck.$key) {
                    throw "Unrelated radio changed for $role."
                }
            }
        }
        if ($other -and $Brake -and (!$Records[$role].events.Count -or
            $Records[$role].events.Where({$_.action -cin 'request','accepted'}).Count)) {
            throw "Missing independent stock record or leaked passenger brake for $role."
        }
    }
    if ($Brake) { return Test-PassengerBrakeTrace $Records $Walker $Driver -Fleet }
    $a=@{}; $b=@{}
    foreach ($role in $Plan.roles) { $a[$role]=$Records[$role].frames[0]; $b[$role]=$Records[$role].frames[-1] }
    if (!$menuFrames -or !$menuClosed -or !$Confirmed -or !(Test-FleetCabins $a $Walker $Driver) -or
        !(Test-FleetCabins $Confirmed $Walker $Driver $a) -or !(Test-FleetCabins $b $Walker $Driver $a) -or
        !(Test-StationRetained $Confirmed $b $Walker $Driver)) { throw 'Missing native radio edit or retention.' }
    # Bind the independent confirmation to both raw streams. Check each
    # later sample against the peer's latched receipt, even between polls.
    $held=[long]::MaxValue
    foreach ($role in $Walker,$Driver) {
        $read=@{$Walker=$Confirmed[$Walker];$Driver=$Confirmed[$Driver]}
        $mark=$Confirmed[$role]
        $seen=$false
        foreach ($s in $Records[$role].frames) {
            if ($s.atMs -lt $mark.atMs) { continue }
            if (!$seen -and ($s.atMs -ne $mark.atMs -or $s.tick -ne $mark.tick)) { throw "Missing $role confirmation." }
            $seen=$true
            $read[$role]=$s
            if (!(Test-FleetCabins $read $Walker $Driver $a)) { throw "Unstable $role radio after confirmation." }
        }
        if (!$seen) { throw "No retained station for $role." }
        $held=[math]::Min($held,[long]($b[$role].atMs-$mark.atMs))
    }
    [ordered]@{status='PASS';selector='Music';nativeReadbacks=2;sequence=$b[$Driver].cabin.sequence;
        menuFrames=$menuFrames;heldMs=$held;peersUnchanged=2}
}

# The two separate photographs may settle at different times. Check the
# overlapping hold in the ordinary four-process field rows as well.
function Measure-FleetWindows($Plan,$Records) {
    if ($Plan.kind -cne 'four seats') { throw 'No rear inspection in the convoy.' }
    $from=0L
    $until=[long]::MaxValue
    $views=[ordered]@{}
    foreach ($role in $Plan.roles) {
        $frames=$Records[$role].frames
        $last=$null
        foreach ($row in $frames) {
            if (!(Test-FleetView $Plan $role $row) -or $row.current -ne $Plan.initial.Host.current -or
                ($last -and ($row.atMs -le $last.atMs -or $row.atMs-$last.atMs -gt 500 -or $row.tick -lt $last.tick))) {
                throw "Incomplete $role view or occupants during the parked ground inspection."
            }
            if ($row.view.seat -ge 2) {
                $car=$row.capacity.cars.Where({$_.id -eq $row.current})[0]
                $here=$car.slots.Where({$_.Seat -eq $row.view.seat})[0]
                if (!(Test-RearWindow $row.view $here Ground)) { throw "Rear window changed on $role." }
            }
            $last=$row
        }
        $rear=$role -in 'Guest','Fourth'
        $slot=if ($rear) { $Plan.target[$role].slot }
        $step=if ($rear) { 'Ground' } else { 'Forward' }
        $rows=@(foreach ($r in $frames) { $r.view })
        $v=Test-ViewSamples $rows $step Parked $slot "$role.rescue.ndjson" -Settled
        $from=[math]::Max($from,[long]$v.firstMs)
        $until=[math]::Min($until,[long]$v.lastMs)
        $views[$role]=$v
    }
    if ($until-$from -lt 200) { throw 'Missing simultaneous views from both rows.' }
    [ordered]@{overlapMs=$until-$from;views=$views}
}

function Invoke-FleetWindows($Plan) {
    if ($Plan.kind -cne 'four seats') { throw 'Four measured seats required.' }
    $rows=Wait-FleetParked $Plan 'rear window preflight'
    foreach ($role in 'Guest','Fourth') {
        if (!(Test-RearWindow $rows[$role].view $Plan.target[$role].slot Forward)) {
            throw "Cannot inspect an obstructed or displaced rear window on $role."
        }
    }
    $result=[ordered]@{}
    foreach ($step in 'Side','Ground','Return') {
        Confirm-FleetControl $Plan
        $pending=foreach ($role in 'Guest','Fourth') {
            Start-ViewCheck -Run $Plan.dir -Role $role -Step $step -RearSlot $Plan.target[$role].slot
        }
        $result[$step]=@(foreach ($request in $pending) { Finish-ViewCheck $request })
        if ($step -ceq 'Ground') {
            $offsets=Get-FleetOffsets $Plan
            $a=Wait-FleetParked $Plan 'both rear passengers looking down'
            $b=Wait-FleetParked $Plan 'independent ground views' {param($s)
                foreach ($r in $Plan.roles) {
                    if ($s[$r].view.ms-$a[$r].view.ms -lt 900) { return $false }
                }
                return $true
            }
            $result.hold=Measure-FleetWindows $Plan (Read-FleetTrace $Plan $a $b $offsets)
        }
    }
    return $result
}

# A preflight view can be hundreds of milliseconds old when G is pressed.
# Record both streams through at least 450 ms for the confirmed echo and
# 250 ms of release, plus one slow frame, after the real key-up.
function Test-ConvoyBrakeTail($Rows,$Walker,$Driver,[long]$Released) {
    return ($Released -gt 0 -and $Rows[$Walker].atMs-$Released -ge 850 -and
        $Rows[$Driver].atMs-$Released -ge 850)
}

# Passive diagnostics relative to the passenger's release request. Preserve
# the last on and first off observations, never interpolate or substitute a
# faster physical or current-frame value in the confirmed packet check.
function Get-ConvoyBrakeEdge($Frames,[long]$Up,$Signal,$Clock) {
    $on=$off=$null
    foreach ($row in $Frames) {
        $v=$row.brake.$Signal
        $tick=if ($Clock) { $row.brake.$Clock } else { $row.tick }
        if ($tick -le 0) {return $null}
        if ($Signal -ceq 'physicalHandbrake') {
            if (($v -isnot [long] -and $v -isnot [double]) -or ![double]::IsFinite($v) -or $v -lt 0 -or $v -gt 1) {
                return $null
            }
            $v=$v -gt 0
        } elseif ($v -isnot [bool]) {return $null}
        if ($v) {
            if ($off) {return $null}
            $on=@{ms=$row.atMs-$Up;tick=$tick}
        } elseif ($on -and !$off) {
            $off=@{ms=$row.atMs-$Up;tick=$tick}
        }
    }
    if ($on -and $off) {
        [ordered]@{lastOnMs=$on.ms;firstOffMs=$off.ms;lastOnTick=$on.tick;firstOffTick=$off.tick}
    }
}

function Get-ConvoyBrakeTiming($Records,$Walker,$Driver) {
    $up=@($Records[$Walker].events.Where({$_.action -ceq 'request' -and $_.data.held -is [bool] -and !$_.data.held}))
    if ($up.Count -ne 1) {return $null}
    $ms=$up[0].atMs
    $result=[ordered]@{}
    foreach ($role in $Walker,$Driver) {
        $rows=$Records[$role].frames
        $result[$role]=[ordered]@{
            physical=Get-ConvoyBrakeEdge $rows $ms physicalHandbrake $null
            frame=Get-ConvoyBrakeEdge $rows $ms frameBrake frameTick
            confirmed=Get-ConvoyBrakeEdge $rows $ms confirmedBrake confirmedTick
        }
    }
    return $result
}

function Invoke-FleetDrive([string]$Dir,$Children) {
    $rows=@{}
    foreach ($role in 'Host','Guest','Third','Fourth') { $rows[$role]=Get-FieldSample $Dir $role }
    $plan=New-FleetRide $rows
    if (!$plan) { return [ordered]@{status='UNAVAILABLE';reason='No clear departure lane'} }
    $plan.parked=$rows
    $plan.dir=$Dir
    $plan.children=$Children
    $plan.timer=[Diagnostics.Stopwatch]::StartNew()
    $plan.visits=[ordered]@{}
    $result=[ordered]@{status='PENDING';kind=$plan.kind;fourSeat=$(if ($plan.kind -eq 'four seats') {'PENDING'} else {'UNAVAILABLE'})
        seating=$plan.seating;board=$plan.visits;rides=[ordered]@{};cabins=[ordered]@{}}
    $report="$Dir/fleet-ride.json"
    try {
        Confirm-FleetControl $plan
        $rows=Wait-FleetParked $plan 'four parked drivers'
        foreach ($walker in $plan.walkers) {
            $rows=Join-FleetTruck $plan $rows $walker
            Write-Host "Confirmed $walker seat $($plan.target[$walker].seat) in four games."
        }
        if ($plan.kind -ceq 'four seats') { $result.windows=Invoke-FleetWindows $plan }
        foreach ($driver in $plan.drivers) {
            $offsets=Get-FleetOffsets $plan
            $start=Wait-FleetParked $plan "$driver preparing W"
            Send-FleetKey $plan $start $driver drive
            $end=Wait-FleetParked $plan "$driver drive and stop" { param($s)
                $s[$driver].atMs-$start[$driver].atMs -ge 1950
            } $driver
            $records=Read-FleetTrace $plan $start $end $offsets
            $result.rides[$driver]=Measure-FleetRun $plan $records $driver
            $plan.parked=$end
            Write-Host "Confirmed $driver motion and stop in four games."
        }
        if ($plan.kind -ceq 'four seats') { $result.fourSeat='PASS' }
        else {
            foreach ($walker in $plan.walkers) {
                $driver=$plan.target[$walker].driver
                $result.cabins[$walker]=[ordered]@{}
                foreach ($action in 'brake','radio-wheel') {
                    $braking=$action -ceq 'brake'
                    $changed=$null
                    $offsets=Get-FleetOffsets $plan
                    $a=Wait-FleetParked $plan "$walker before $action" { param($s)
                        Test-FleetCabins $s $walker $driver
                    }
                    Send-FleetKey $plan $a $walker $action
                    $releasedAt=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                    $b=Wait-FleetParked $plan "$walker after $action" { param($s)
                        if ($s[$walker].atMs-$a[$walker].atMs -lt 1750) { return $false }
                        if ($braking) {
                            if (!(Test-ConvoyBrakeTail $s $walker $driver $releasedAt)) {return $false}
                            return Test-FleetCabins $s $walker $driver
                        }
                        Test-FleetCabins $s $walker $driver $a
                    }
                    if (!$braking) {
                        $changed=$b
                        $b=Wait-FleetParked $plan "$walker settled radio" { param($s)
                            (Test-FleetCabins $s $walker $driver $a) -and (Test-StationRetained $changed $s $walker $driver)
                        }
                    }
                    $records=Read-FleetTrace $plan $a $b $offsets -Brake:$braking
                    if ($braking) {
                        $result.cabins[$walker].releaseTiming=Get-ConvoyBrakeTiming $records $walker $driver
                    }
                    $result.cabins[$walker][$action]=Measure-FleetIsolation $plan $records $walker $driver -Brake:$braking -Confirmed $changed
                    Write-Host "Confirmed $walker $action on $driver only."
                }
            }
        }
        $result.status='PASS'
    } catch {
        $result.status='FAILED'
        $result.issue=$_.Exception.Message
        throw
    } finally {
        [IO.File]::WriteAllText($report,($result | ConvertTo-Json -Depth 10 -Compress))
    }
    return $result
}
