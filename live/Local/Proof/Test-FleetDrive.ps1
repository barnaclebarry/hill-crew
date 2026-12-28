#Requires -Version 7.2
# Synthetic four-role rows only. No game, launcher, marker or input calls.
$ErrorActionPreference='Stop'
foreach ($name in 'Exercise','Rescue','ViewTrial','RadioTrial','CabinWalk','CabinGear','Ride','PassengerBrakeTrial','FleetTrial','FleetDrive') {
    . "$PSScriptRoot/$name.ps1"
}
$checks=0
function Assert-Convoy($Value,[string]$Message) {
    if (!$Value) { throw "Unexpected fleet result for $Message." }
    $script:checks++
}
function Reject-Convoy([scriptblock]$Check,[string]$Message) {
    $rejected=$false
    try { $null=& $Check } catch { $rejected=$true }
    Assert-Convoy $rejected $Message
}
function New-DriveFrame($Assignments,[int]$Count,[int]$Tick=0,[string]$Drive='',[string]$Button='') {
    $rows=@{}
    $moving=$Drive -and $Tick -gt 1 -and $Tick -lt 17
    $changed=$Button -eq 'Music' -and $Tick -ge 6
    $held=$Button -eq 'Brake' -and $Tick -in 4..11
    foreach ($role in $roles) {
        $id=$owners[$role]
        $a=$Assignments[$role]
        $current=700+$owners[$a.driver]
        $ride=$a.seat -gt 0
        $mode=if ($ride) {'Riding'} else {'Driving'}
        $cam=if ($ride) {'Orbit'} else {'Hood'}
        $driver=$owners[$a.driver]
        $eye=@{x=0;y=1.45;z=.75}
        if ($a.seat -ge 2) { $eye=@{x=1.35*(2*($a.seat%2)-1);y=1.49;z=-.75} }
        $show=$driver -eq 2 -and $held
        $powered=$moving -and $a.driver -ceq $Drive
        $edit=[int]($changed -and $driver -eq 2)
        $pick=[int]($edit -and $ride)
        $rows[$role]=$v=@{
            run='f'*32;pid=300+$id;atMs=10000000+100*$Tick;tick=100+$Tick;me=$id;host=$id -eq 4;server=$id -eq 4
            gameMode=if ($id -eq 4) {'Host'} else {'Client'}
            expected=4;state='StateGame';scene='Valley';area='R1A1_Valley';paused=$false
            running=$true;spawned=$true;inField=$true;crew=$true;motor=$true;both=$true
            mode=$mode;current=$current;cars=@();people=@();hud=$true
            view=@{frame=200+$Tick;seat=$a.seat;truck=$current;generation=1;live=$cam;selected=$cam;mode=$mode
                ms=25000+100*$Tick;lookYaw=0;lookPitch=0;bodyYaw=0;worldYaw=0;yaw=0;pitch=0;roll=0;eyeM=0
                near=.12;fov=68;speed=0;steering=0;slope=0;dx=0;dy=0;aimError=-1;anchor=@{x=0;y=1.45;z=.75}
                groundHit=$false;wall=$false;ground=@{x=0;y=0;z=0};w=$false;a=$false;s=$false;d=$false
                hood=$true;first=$false;clear=$true;lens=$eye}
            riderPose=@{player=$id;frame=200+$Tick;local=$true;Seated=$true;first=$false;mask=0;shadow=0}
            capacity=@{me=$id;seat=$a.seat;current=$current;generation=1;mode=$mode;cars=@()}
            offer=@{kind='Exit';prompt='E   get out';truck=$current;generation=1;seat=$a.seat}
            brake=@{me=$id;local=!$ride;truck=$current;generation=1;seat=$a.seat;driver=$driver;inputTick=200+$Tick
                stateAuthority=$role -ceq 'Host';frameTick=200+$Tick;frameBrake=$show
                confirmedTick=$(if ($role -ceq 'Host'){0}else{200+$Tick});confirmedBrake=$role -cne 'Host' -and $show
                speed=2L*[long]$powered;throttle=[long]$powered;gas=($powered -and !$ride)
                pedal=0L;steering=0L;stock=$false;stockAgeMs=5;stockTick=100+$Tick;binding=$true
                prompt=$ride;shown=$show;accepted=@(if($show){1});parking=$show;g=$show -and $ride;brake='Disengaged'}
            navigation=@{stage='Closed';open=$false;orbit=$ride;driving=!$ride;top='Input'
                wheel=@{fault=$false;opened=$pick;closed=$pick;frames=4;native=4;mode=$mode;neutral=!$pick
                    selected='Music';painted='Music';enabled=@('Music','Map')
                    order=@('Winch','Tools','Ignition','Music','Map','Camera','Photo','Compendium')}}
            cabin=@{truck=@{NetworkId=$current;Generation=1};sequence=10+$edit;published=2+$pick
                confirmed=1+$edit;refused=0;station=@{Album=1;Track=4+$edit;Playing=$true}}
            radio=@{sequenceSeen=10+$edit;receipts=3+$edit;menus=$pick;changes=$pick;performed=[bool]$pick
                returned=[bool]$pick;cancelled=[bool]$pick;binding='upArrowKey';busy=$false;player=1
                truck=$current;incarnation=1;album=1;track=4+$edit;playing=$true;snapshot=$false;restart=$false
                deck=@{album=1;track=4+$edit;playing=$true;index=3+$edit;count=6}}
        }
        $v.view.w=$v.brake.gas
        foreach ($owner in $roles) {
            $who=$owners[$owner]
            $go=$moving -and $owner -eq $Drive
            $truck=700+$who
            $truckSize=if ($who -eq 4) { $Count } else {2}
            $x=5*[int]($who -lt 3)
            $z=7*[int]($who%2 -eq 0)
            if ($owner -ceq $Drive) { $z+=.2*[math]::Min(15,$Tick) }
            $v.cars+=@{owner=$who;id=$truck;kinematic=$false;local=$who -eq $id;speed=2*[int]$go
                throttle=[int]($go -and $role -cne 'Host');x=$x;y=1;z=$z;cable=@{id=0;generation=1;attached=$false}
                stock=@{facing=@{x=0;y=0;z=1};right=@{x=1;y=0;z=0}}}
            $c=@{id=$truck;generation=1;driver=$who;count=$truckSize;measured=$truckSize -eq 4
                basis=if($truckSize -eq 4){'seats'}else{'front'}
                slots=@();occupants=@();camera=if ($truck -eq $current) {@{X=$eye.x;Y=$eye.y;Z=$eye.z}}}
            foreach ($index in 0..($truckSize-1)) {
                $side=2*($index%2)-1
                $depth=.25-[int]($index -gt 1)
                $c.slots+=@{Truck=@{NetworkId=$truck;Generation=1};Seat=$index
                    LocalDoor=@{X=1.1*$side;Y=.15;Z=$depth};LocalPosition=@{X=.43*$side;Y=.84;Z=$depth}
                    LocalView=@{X=.43*$side;Y=1.49;Z=$depth}}
                foreach ($actor in $roles) {
                    $m=$Assignments[$actor]
                    if ($m.driver -cne $owner -or $m.seat -ne $index) { continue }
                    $c.occupants+=@{player=$owners[$actor];seat=$index;mode=if($index){'Riding'}else{'Driving'}}
                    $v.people+=@{owner=$owners[$actor];seated=$true;carrying=$false;mesh=$true;hiddenInSeat=$true
                        visible=$false;x=$x+.43*$side;y=1.84;z=$z+$depth}
                }
            }
            $c.landmarks=@(if ($truckSize -eq 4) {
                foreach ($slot in $c.slots) { @{kind='Seat';point=$slot.LocalPosition.Clone()} }
            })
            if ($c.occupants.Count -eq 4) { $c.caption='Driver P4   /   Front P2   /   Rear left P3   /   Rear right P1' }
            $v.capacity.cars+=$c
        }
    }
    return $rows
}
function New-DriveRecords($Plan,$Size,$Drive='',$Button='') {
    $r=@{}
    foreach ($role in $roles) { $r[$role]=@{frames=@();events=@(@{action='stock'})} }
    foreach ($i in 0..18) {
        $frame=New-DriveFrame $Plan.mounted $Size $i $Drive $Button
        if ($Button -eq 'Music' -and $i -in 2..8) {
            # The native selector temporarily pauses just the passenger.
            $menu=$frame.Fourth
            $menu.state='StateMusicMenu'
            $menu.paused=$true
            $menu.inputMap=$menu.navigation.top='MusicMenu'
            $menu.navigation.wheel.opened=$menu.navigation.wheel.closed=1
            $menu.navigation.wheel.neutral=$false
            $menu.radio.busy=$true
            $menu.radio.menus=1
            $menu.radio.cancelled=$menu.radio.returned=$false
        }
        foreach ($role in $roles) { $r[$role].frames+=$frame[$role] }
    }
    if ($Button -eq 'Brake') {
        foreach ($side in 'Fourth','Third') {
            foreach ($j in 1..9) {
                foreach ($action in 'request','accepted') {
                    if ($side -eq 'Third' -and $action -eq 'request') { continue }
                    $r[$side].events+=@{action=$action;run='f'*32;role=$side;pid=300+$owners[$side]
                        atMs=10000200+100*$j+20*[int]($action -eq 'accepted')
                        data=@{player=1;seat=1;truck=702;generation=1;serial=[long]$j;held=$j -lt 9}}
                }
            }
        }
    }
    return $r
}

function New-WindowRecords($Plan) {
    $data=New-DriveRecords $Plan 4
    foreach ($role in 'Guest','Fourth') {
        $side=if ($role -eq 'Guest') {-1} else {1}
        foreach ($row in $data[$role].frames) {
            $v=$row.view
            $v.lookYaw=$v.yaw=$side*134
            $v.lookPitch=$v.pitch=83
            $v.groundHit=$true
            $v.ground=@{x=$side*1.5;y=0;z=-.9}
        }
    }
    return $data
}

$roles=@('Host','Guest','Third','Fourth')
$owners=@{Host=4;Guest=3;Third=2;Fourth=1}
foreach ($pair in @(@(849,900,$false),@(900,849,$false),@(850,850,$true),@(0,350,$false))) {
    $clocks=@{Guest=@{atMs=8000+$pair[0]};Host=@{atMs=8000+$pair[1]}}
    Assert-Convoy ((Test-ConvoyBrakeTail $clocks Guest Host 8000) -eq $pair[2]) 'wait for both release tails'
}
$initial=@{}
foreach ($r in $roles) { $initial[$r]=@{driver=$r;seat=0} }
# Replay all join orders at the stock four-truck spawn. Player names and
# vehicle ownership are fixed. Only the measured parking places change.
foreach ($right in $roles[1..3]) {
    foreach ($left in $roles[1..3].Where({$_ -cne $right})) {
        $tail=$roles[1..3].Where({$_ -cne $right -and $_ -cne $left})[0]
        $shuffle=New-DriveFrame $initial 2
        foreach ($view in $shuffle.Values) {
            foreach ($car in $view.cars) {
                $car.x=5*[int]($car.owner -in $owners[$right],$owners[$tail])
                $car.z=7*[int]($car.owner -in $owners.Host,$owners[$right])
            }
        }
        $result=New-FleetRide $shuffle
        Assert-Convoy ($result.drivers[1] -ceq $right -and $result.walkers[0] -ceq $left -and
            $result.walkers[1] -ceq $tail -and $result.target[$tail].driver -ceq $right -and
            $result.target[$left].driver -ceq 'Host') "rear pair behind Host and $right"
        foreach ($view in $shuffle.Values) { $view.cars.Where({$_.owner -eq $owners[$left]})[0].x=.65 }
        $shuffle.Fourth.cars.Where({$_.owner -eq $owners[$left]})[0].x=1
        Assert-Convoy (!(New-FleetRide $shuffle)) 'conflicting spawn row on just one observer'
        foreach ($view in $shuffle.Values) { $view.cars.Where({$_.owner -eq $owners[$left]})[0].x=5 }
        Assert-Convoy (!(New-FleetRide $shuffle)) 'two walkers in one place'
    }
}
foreach ($size in 4,2) {
    $start=New-DriveFrame $initial $size
    $p=New-FleetRide $start
    Assert-Convoy ($p.seating.Host.capacity -eq $size -and $p.seating.Host.views -eq 4 -and
        $p.seating.Host.rearVerified -eq ($size -eq 4)) 'all observers agree on capacity'
    foreach ($damage in @(
        { $v.cars[0].kinematic=$true },
        { $v.cars[0].cable.generation++ },
        { $v.capacity.cars[0].slots[0].Truck.Generation++ },
        { $v.capacity.cars[0].slots[0].LocalPosition.X-=.1 },
        { $v.capacity.cars[0].slots[0].Seat=2 },
        { $v.capacity.cars[0].slots[1].LocalView.X=[double]::NaN },
        { $v.capacity.cars[0]['count']=6-$size }
    )) {
        $test=New-DriveFrame $initial $size
        $v=$test.Fourth
        & $damage
        Reject-Convoy {New-FleetRide $test} "$damage"
    }
    if ($size -eq 2) {
        Assert-Convoy ($p.kind -ceq 'two pairs' -and $p.seating.Third.capacity -eq 2 -and
            $p.seating.Third.basis -ceq 'front' -and !$p.seating.Third.rearVerified) 'standard seats only'
        $test=New-DriveFrame $initial 2
        $test.Guest.capacity.cars[2].slots[0].Truck.NetworkId++
        Reject-Convoy {New-FleetRide $test} 'second driver on stale truck'
        $test=New-DriveFrame $initial 2
        $test.Guest.capacity.cars[0]=(New-DriveFrame $initial 4).Guest.capacity.cars[0]
        Reject-Convoy {New-FleetRide $test} 'peer sees four instead of two'
    }
    $p.parked=$start
    Assert-Convoy ((Test-FleetParked $p $start) -and $p.walkers.Count -eq (2+[int]($size -eq 4))) 'safe lane and drivers'
    Assert-Convoy (!(Test-FleetDoor $p Host $start.Host)) 'retained driver'
    foreach ($r in $p.walkers) {
        Assert-Convoy (Test-FleetDoor $p $r $start[$r]) 'normal E exit'
        $leg=$p.target[$r]
        $p.mounted[$r]=@{driver=$r;seat=-1}
        $owner=$owners[$leg.driver]
        $car=$start[$r].cars.Where({$_.owner -eq $owner})[0]
        $door=$leg.slot.LocalDoor
        $prompt=switch ($leg.seat) {1 {"ride with P$owner"} 2 {"take P$owner rear left seat"} 3 {"take P$owner rear right seat"}}
        $offer=Get-CabinPoint $car $door.X 1 $door.Z
        $offer+=@{truck=$car.id;kind='Board';generation=1;seat=$leg.seat;type='None';socket=0;prompt="E   $prompt"}
        $row=@{cars=$start[$r].cars;mode='Walking';offer=$offer;motion=Get-CabinPoint $car $door.X 0 $door.Z}
        Assert-Convoy (Test-FleetDoor $p $r $row) 'correct measured door'
        $offer.seat=0
        Assert-Convoy (!(Test-FleetDoor $p $r $row)) 'stale label and different seat'
        $p.mounted[$r]=$leg
    }
    $rows=New-DriveFrame $p.mounted $size
    Assert-Convoy (Test-FleetParked $p $rows) 'four confirmed seats'
    if ($size -eq 4) {
        $data=New-WindowRecords $p
        $hold=Measure-FleetWindows $p $data
        Assert-Convoy ($hold.overlapMs -eq 1800 -and $hold.views.Count -eq 4 -and
            $hold.views.Guest.yaw -eq -134 -and $hold.views.Fourth.yaw -eq 134 -and
            $hold.views.Host.seat -eq 0 -and $hold.views.Third.seat -eq 1) 'independent front and rear views'
        foreach ($fault in @(
            {$data.Third.frames[3].view.yaw=134},{$data.Host.frames[8].view.pitch=83},
            {$data.Guest.frames[2].view.groundHit=$false},{$data.Fourth.frames[4].view.ground.x=-1.5},
            {$data.Fourth.frames[12].view.yaw=-134},{$data.Guest.frames[15].view.steering=.03},
            {$data.Third.frames[6].capacity.cars[0].caption='Driver P4   /   Front P2   /   Rear left P1   /   Rear right P3'},
            {$data.Fourth.frames[5].riderPose.mask=8},{$data.Guest.frames[2].view.clear=$false},
            {$data.Third.frames[4].hud=$false},{$data.Fourth.frames[3].capacity.cars[0].slots[3].LocalDoor.Z+=.5},
            {$data.Host.frames[14].capacity.cars[0].measured=$false},
            {foreach ($row in $data.Guest.frames) { $row.view.ms+=2000;$row.atMs+=2000 }}
        )) {
            & $fault
            Reject-Convoy {Measure-FleetWindows $p $data} "invalid simultaneous windows $fault"
            $data=New-WindowRecords $p
        }
    } else { Reject-Convoy {Measure-FleetWindows $p $data} 'two pairs not a rear inspection' }
    foreach ($driver in $p.drivers) {
        $records=New-DriveRecords $p $size $driver
        $proof=Measure-FleetRun $p $records $driver
        Assert-Convoy ($proof.views[$driver].powered -eq 15 -and
            $proof.views[$proof.passengers[0]].powered -eq 15) 'driver current input and independent replicated throttle'
        Assert-Convoy ($proof.status -eq 'PASS' -and $proof.views.Count -eq 4 -and
            $proof.passengers.Count -eq $(if ($size -eq 4) {3} else {1})) 'moving ride'
        if ($size -eq 4) {
            # Both telemetry paths read the same real camera. Move both, so
            # these failures cannot be caught by merely comparing one to the other.
            foreach ($fault in @(
                {$lens.x=0;$lens.y=1.45;$lens.z=.75},
                {$lens.x=1.35},{$lens.x=-1.1},{$lens.y=1.3},{$lens.z=.75},{$v.view.clear=$false}
            )) {
                foreach ($v in $records.Guest.frames) {
                    $lens=$v.view.lens
                    & $fault
                    $v.capacity.cars[0].camera=@{X=$lens.x;Y=$lens.y;Z=$lens.z}
                }
                Reject-Convoy {Measure-FleetRun $p $records $driver} "incorrect rear camera $fault"
                $records.Guest=(New-DriveRecords $p $size $driver).Guest
            }
            # Wider tires need a larger offset. The camera collides with a
            # wall on the first few right-side samples and later reaches the window.
            foreach ($v in $records.Fourth.frames) {
                $lens=$v.view.lens
                $lens.x=1.64
                if ($v.tick -lt 106) { $lens.x=.5;$lens.z=.75 }
                $v.capacity.cars[0].camera=@{X=$lens.x;Y=$lens.y;Z=$lens.z}
            }
            $wide=Measure-FleetRun $p $records $driver
            Assert-Convoy ($wide.views.Guest.rearWindowFrames -eq 19 -and $wide.views.Fourth.rearWindowFrames -eq 13 -and
                $wide.views.Third.rearWindowFrames -eq 0) 'independent rear cameras with a temporary wall'
        }
        foreach ($fault in @(
            {$v.pid++},{$v.paused=$true},{$v.me=9},{$v.crew=$false},{$v.view.seat++},{$v.capacity.seat++},
            {$v.riderPose.frame--},{$v.riderPose.player++},{$v.riderPose.local=$false},{$v.riderPose.Seated=$false},
            {$v.riderPose.first=$true},{$v.riderPose.mask=2},{$v.riderPose.shadow=2},{$v.riderPose.mask=$null},
            {$v.people[1].mesh=$false},{$v.people[1].visible=$true},{$v.people[1].hiddenInSeat=$false},
            {$v.capacity.cars[0].occupants[0].seat++},{$v.cars[0].cable.generation++},{$v.view.live='Off'},
            {$v.capacity.cars[0].slots[0].Truck.Generation++},{$v.cars[0].kinematic=$true},
            {$v.people[0].x++},{$v.people[1].seated=$false},{$v.people=$v.people[0..2]},
            {$v.cars[1].z++},{$v.cars[3].speed=1},{$v.view.lens.y++},{$v.atMs+=501}
        )) {
            $v=$records.Host.frames[1]
            & $fault
            Reject-Convoy {Measure-FleetRun $p $records $driver} "$fault"
            $records.Host.frames[1]=(New-DriveFrame $p.mounted $size 1 $driver).Host
        }
        $rider=$proof.passengers[0]
        foreach ($edit in @(
            {$f.brake.local=$false},{$f.brake.truck++},{$f.brake.inputTick++},
            {$f.brake.generation++},{$f.brake.gas=$false},{$f.view.w=$false},
            {$f.brake.throttle='1'},{$f.brake.throttle=0L},
            {$f.brake.frameTick=$f.brake.inputTick=90},{$passenger.brake.confirmedTick++},
            {$passenger.brake.throttle=0L},{$passenger.brake.gas=$true}
        )) {
            $fake=New-DriveRecords $p $size $driver
            foreach ($i in 2..16) {
                $f=$fake[$driver].frames[$i]
                $passenger=$fake[$rider].frames[$i]
                & $edit
            }
            Reject-Convoy {Measure-FleetRun $p $fake $driver} "unverified $driver packet or raw W $edit"
        }
        foreach ($f in $records[$driver].frames) { $f.brake.throttle=0L;$f.cars | ForEach-Object {$_.throttle=0} }
        Reject-Convoy {Measure-FleetRun $p $records $driver} 'coasting only'
    }
    if ($size -eq 4) {
        $start.Guest.capacity.cars[0].measured=$false
        Reject-Convoy {New-FleetRide $start} 'rear seat evidence absent on peer'
        continue
    }
    $g=New-DriveRecords $p $size '' Brake
    $music=New-DriveRecords $p $size '' Music
    $confirmed=@{}
    foreach ($role in $roles) { $confirmed[$role]=$music[$role].frames[11] }
    Assert-Convoy ((Measure-FleetIsolation $p $g Fourth Third -Brake).renewals -eq 7) 'passenger G isolated'
    # One measured release had the handbrake and current packet clear at
    # +414 ms. The remote confirmation was still on at +439 and off at
    # +487. The confirmed packet remains mandatory for that observer.
    $late=New-DriveRecords $p $size '' Brake
    $rows=$late.Fourth.frames
    $offsets=100,220,414,439,487,660,790
    for ($i=0;$i -lt $rows.Count;$i++) {
        $r=$rows[$i]
        if ($i -ge 12) {
            $r.atMs=10001100+$offsets[$i-12]
            $r.brake.parking=$r.brake.confirmedBrake=($i -lt 16)
            $r.brake.frameBrake=($i -lt 14)
            $r.brake.inputTick=$r.brake.confirmedTick=if ($i -lt 16) {4122} else {4127}
        }
        $r.brake.physicalHandbrake=[long]$r.brake.frameBrake
    }
    $edge=Get-ConvoyBrakeTiming $late Fourth Third
    Assert-Convoy ($edge.Fourth.physical.firstOffMs -eq 414 -and $edge.Fourth.frame.firstOffMs -eq 414 -and
        $edge.Fourth.confirmed.lastOnMs -eq 439 -and $edge.Fourth.confirmed.firstOffMs -eq 487 -and
        $edge.Fourth.confirmed.lastOnTick -eq 4122 -and $edge.Fourth.confirmed.firstOffTick -eq 4127 -and
        $null -eq $edge.Third.physical) 'current, physical and confirmed edges are independent'
    Reject-Convoy {Test-PassengerBrakeTrace $late Fourth Third -Fleet} 'late confirmation despite timely physical release'
    $rows[16].atMs=10001550
    Assert-Convoy ((Test-PassengerBrakeTrace $late Fourth Third -Fleet).peers.Fourth.clearMs -eq 450) 'same sequence within deadline'
    $rows[17].brake.physicalHandbrake=1L
    Assert-Convoy ($null -eq (Get-ConvoyBrakeTiming $late Fourth Third).Fourth.physical) 'no release timing after reapply'
    # At 43 fps the regular samples skipped a frame between +404 and
    # +455 ms. A physical clear at +314 earns no confirmation by itself.
    $gap=New-DriveRecords $p $size '' Brake
    $rows=$gap.Fourth.frames
    $offsets=268,314,356,404,455,660,790
    for ($i=12;$i -lt $rows.Count;$i++) {
        $r=$rows[$i]
        $r.atMs=10001100+$offsets[$i-12]
        $r.brake.physicalHandbrake=[long]($i -eq 12)
        $r.brake.frameBrake=($i -eq 12)
        $r.brake.frameTick=if ($i -eq 12) {4246} elseif ($i -lt 16) {4252} else {4259}
        $r.brake.parking=$r.brake.confirmedBrake=($i -lt 16)
        $r.brake.inputTick=$r.brake.confirmedTick=if ($i -eq 12) {4240} elseif ($i -lt 16) {4246} else {4252}
    }
    Reject-Convoy {Measure-FleetIsolation $p $gap Fourth Third -Brake} 'no interpolation across an unmeasured frame'
    # Only an additional full, timely, fresh observation may fill that gap.
    $extra=$rows[16]|ConvertTo-Json -Depth 15 -Compress|ConvertFrom-Json -AsHashtable
    $extra.atMs=10001530
    $gap.Fourth.frames=@($rows[0..15]) + @($extra) + @($rows[16..18])
    Assert-Convoy ((Measure-FleetIsolation $p $gap Fourth Third -Brake).peers.Fourth.clearMs -eq 430) 'observed early confirmation'
    $extra.brake.inputTick=$extra.brake.confirmedTick=4246
    Reject-Convoy {Measure-FleetIsolation $p $gap Fourth Third -Brake} 'old confirmation tick cannot earn release'
    $extra.brake.inputTick=$extra.brake.confirmedTick=4252
    $extra.brake.parking=$extra.brake.confirmedBrake=$true
    Reject-Convoy {Measure-FleetIsolation $p $gap Fourth Third -Brake} 'new tick still held does not earn release'
    $proof=Measure-FleetIsolation $p $music Fourth Third -Confirmed $confirmed
    Assert-Convoy ($proof.nativeReadbacks -eq 2 -and $proof.menuFrames -eq 7 -and $proof.heldMs -eq 700) 'Music isolated'
    Reject-Convoy {Test-PassengerBrakeTrace $g Fourth Third} 'pair scope preserved'
    $g.Host.events+=@{action='accepted'}
    Reject-Convoy {Measure-FleetIsolation $p $g Fourth Third -Brake} 'leaked G'
    # The stack changed 90 ms before the control map on a measured peer.
    foreach ($case in 'settled','stuck','late','edit','wrong') {
        $edge=New-DriveRecords $p $size '' Music
        $pass=$edge.Fourth.frames
        $pass[2].paused=$false
        $pass[1].inputMap=$pass[2].inputMap='UIWithCameraZoomAndOrbit'
        switch ($case) {
            'stuck' { $pass[3].paused=$false;$pass[3].inputMap=$pass[2].inputMap }
            'late' { $pass[3].atMs+=80 }
            'edit' { $pass[2].cabin.sequence++ }
            'wrong' { $pass[2].inputMap='Driving' }
        }
        if ($case -eq 'settled') {
            $proof=Measure-FleetIsolation $p $edge Fourth Third -Confirmed $confirmed
            Assert-Convoy ($proof.menuFrames -eq 6) 'opening stack earns no menu credit'
        } else { Reject-Convoy {Measure-FleetIsolation $p $edge Fourth Third -Confirmed $confirmed} $case }
    }
    # First Music stack observation had an unclosed but fully painted
    # radial. A real close and pause followed 99 ms later.
    foreach ($case in 'next','noClose','noRestore','extra','unpainted','fault','paused','late','wrongMap') {
        $edge=New-DriveRecords $p $size '' Music
        $pass=$edge.Fourth.frames
        $pass[2].paused=$false
        $pass[1].inputMap=$pass[2].inputMap='UIWithCameraZoomAndOrbit'
        $w=$pass[2].navigation.wheel
        $w.closed=0
        $w.frames=$w.native=7
        $w.restored=$false
        $nextWheel=$pass[3].navigation.wheel
        $nextWheel.restored=$true
        $nextWheel.frames=$nextWheel.native=7
        $pass[3].atMs=$pass[2].atMs+99
        switch ($case) {
            'noClose' { $nextWheel.closed=0 }
            'noRestore' { $nextWheel.restored=$false }
            'extra' { $nextWheel.opened++ }
            'unpainted' { $w.painted='Neutral' }
            'fault' { $w.fault=$true }
            'paused' { $pass[2].paused=$true;$pass[2].inputMap='MusicMenu' }
            'late' { $pass[3].atMs=$pass[2].atMs+176 }
            'wrongMap' { $pass[3].inputMap='UIWithCameraZoomAndOrbit' }
        }
        if ($case -eq 'next') {
            Assert-Convoy (!(Test-CabinWheel $pass[2] $pass[0] Music)) 'open radial earns no closed selection'
            $proof=Measure-FleetIsolation $p $edge Fourth Third -Confirmed $confirmed
            Assert-Convoy ($proof.menuFrames -eq 6) 'ignore the stack-only opening'
        } else { Reject-Convoy {Measure-FleetIsolation $p $edge Fourth Third -Confirmed $confirmed} $case }
    }
    $music.Fourth.frames[6].radio=@{error='WheelFailure'}
    $proof=Measure-FleetIsolation $p $music Fourth Third -Confirmed $confirmed
    Assert-Convoy ($proof.menuFrames -eq 6) 'split read receives no credit'
    foreach ($i in 5,7) {
        $music.Fourth.frames[$i].radio=@{error='WheelFailure';partial=@{album=1;track=5;index=3;count=6;playing=$true}}
    }
    $proof=Measure-FleetIsolation $p $music Fourth Third -Confirmed $confirmed
    Assert-Convoy ($proof.menuFrames -eq 4 -and $proof.nativeReadbacks -eq 2 -and $proof.heldMs -eq 700) 'three split rows earn no credit'
    Reject-Convoy {Measure-FleetIsolation $p $music Fourth Third} 'no independent confirmation'
    foreach ($damage in @(
        { $m.Guest.frames[8].radio.receipts++ },
        { $m.Third.frames[-1].radio.deck.index++ },
        { $m.Third.frames[7].paused=$true },
        { $m.Guest.frames[6].state='StateMusicMenu' },
        { $m.Fourth.frames[5].navigation.top='Driving' },
        { $m.Fourth.frames[3].inputMap='GameHasNoFocus' },
        { $m.Fourth.frames[4].paused=$false },
        { $m.Fourth.frames[5].brake.g=$true },
        { $m.Fourth.frames[6].radio.busy=$false },
        { $m.Fourth.frames[4].view.live='Hood' },
        { $m.Fourth.frames[3].state='StateGame';$m.Fourth.frames[3].paused=$false },
        { $m.Fourth.frames[2..8]|ForEach-Object { $_.state='StateGame';$_.paused=$false } },
        { $m.Fourth.frames[2..8]|ForEach-Object { $_.radio=@{error='WheelFailure'} } },
        { $m.Fourth.frames[2].navigation.wheel.painted='Map' },
        { $m.Fourth.frames[11].atMs++ },
        { $m.Third.frames[15].cabin.sequence++;$m.Third.frames[15].radio.sequenceSeen++ },
        { $m.Fourth.frames[13].radio.deck.track++ },
        { foreach ($r in 'Fourth','Third') {
            $row=$m[$r].frames[-1]
            $row.radio.deck.index++; $row.radio.deck.track++; $row.radio.track++; $row.cabin.station.Track++
        } }
    )) {
        $m=New-DriveRecords $p $size '' Music
        & $damage
        Reject-Convoy {Measure-FleetIsolation $p $m Fourth Third -Confirmed $confirmed} "$damage"
    }
}

function New-Survey([ValidateSet('front','seats','doors+glass')]$Basis) {
    $rear=$Basis -cne 'front'
    $n=if ($rear) {4} else {2}
    $rows=New-DriveFrame $initial $n
    foreach ($row in $rows.Values) {
        $v=$row.capacity.cars[0]
        $v.basis=$Basis
        $v.landmarks=@(foreach ($slot in $v.slots) {
            if ($Basis -ceq 'seats') { @{kind='Seat';point=$slot.LocalPosition.Clone()} }
            if ($Basis -ceq 'doors+glass') {
                @{kind='Door';point=$slot.LocalDoor.Clone()}
                $glass=$slot.LocalDoor.Clone()
                $glass.Y+=.6
                @{kind='Window';point=$glass}
            }
        })
    }
    $scan=@{count=$n;complete=$rear;basis=$Basis;points=@($v.landmarks|ForEach-Object {@{kind=$_.kind;local=$_.point}})}
    $bed=@{hasBed=$rear;candidates=[int]$rear;points=@(if ($rear) {
        @{bed=$true;support=$true;point=@{x=0;y=.75;z=-1};normal=@{x=0;y=1;z=0}}
    })}
    $truck=@{matched=$true;frame=101;id=704;generation=1;vehicle=10+[int]$rear;bed=$bed
        cabin=@{cached=$scan;refreshed=$scan.Clone()}}
    $catalog=@(
        @{Item=10;Bed=$false;Count=1;Owned=$true;Listed=$true;Entitled=$true
            Eligible=$false;InUse=$true;Spare=$false;ForSale=$false}
        @{Item=11;Bed=$true;Count=[int]$rear;Owned=$rear;Listed=$rear;Entitled=$true
            Eligible=$rear;InUse=$false;Spare=$rear;ForSale=$false}
    )
    $g=@{initial=10;marker='bed';phase=if ($rear) {'assigned'} else {'no eligible alternative'}
        desired=11*[int]$rear;current=$truck.vehicle;choices=$catalog;truck=$truck;depart=$true
        opening=$rear;focused=$rear;submitted=$rear;closing=$rear
        button=if ($rear) {@{spare=$true;sale=$false;used=$false}}}
    @{g=$g;rows=$rows}
}
foreach ($basis in 'seats','doors+glass','front') {
    $demo=New-Survey $basis
    $s=Measure-GarageSurvey $demo.g $demo.rows ('f'*32)
    Assert-Convoy ($s.bedRide -ceq 'UNRUN' -and $s.cabinRide -ceq 'UNRUN') 'no ride credit from garage'
    $park=New-FleetRide $demo.rows
    Assert-Convoy ($park.seating.Host.basis -ceq $basis -and
        $park.seating.Host.rearVerified -eq ($basis -cne 'front')) 'same fleet and garage evidence'
    if ($basis -ceq 'front') {
        Assert-Convoy (!$s.swapped -and $s.rearRow -ceq 'INCOMPLETE' -and !$s.ownedBeds -and
            !$s.supportedBedContacts -and !$s.eligibleBedSpares -and $s.bedModels -eq 1) 'catalog is not ownership'
        $demo.g.marker='survey'
        $demo.g.desired=10
        $demo.g.phase='observed'
        Assert-Convoy (!(Measure-GarageSurvey $demo.g $demo.rows ('f'*32)).swapped) 'survey only'
    } else {
        Assert-Convoy ($s.swapped -and $s.supportedBedContacts -eq 1 -and $s.eligibleBedSpares -eq 1 -and
            $s.rearRow -ceq 'MEASURED' -and $s.basis -ceq $basis) 'matching spawned geometry'
        $demo.g.marker='owned:11'
        Assert-Convoy ((Measure-GarageSurvey $demo.g $demo.rows ('f'*32)).swapped) 'exact spare'
        $demo.rows.Remove('Fourth')
        $demo.rows.Remove('Third')
        foreach ($v in $demo.rows.Values) {$v.expected=2}
        $demo.g.truck.bed.points=@()
        $demo.g.truck.bed.candidates=0
        $s=Measure-GarageSurvey $demo.g $demo.rows ('f'*32)
        Assert-Convoy ($s.peers -eq 2 -and $s.equippedBed -and !$s.supportedBedContacts -and
            $s.bedRide -ceq 'UNRUN') 'bed flag without usable floor'
    }
}
foreach ($basis in 'seats','doors+glass') {
    $demo=New-Survey $basis
    $cab=$demo.rows.Fourth.capacity.cars[0]
    $cab.landmarks=$cab.landmarks[0..($cab.landmarks.Count-2)]
    Reject-Convoy {New-FleetRide $demo.rows} 'last native seat or window absent'
}
foreach ($delta in .55,-.60) {
    $test=New-DriveFrame $initial 4
    foreach ($v in $test.Values) {
        $cab=$v.capacity.cars[0]
        foreach ($i in 2,3) {
            foreach ($point in 'LocalDoor','LocalPosition','LocalView') { $cab.slots[$i][$point].Z+=$delta }
            $cab.landmarks[$i].point.Z+=$delta
        }
    }
    Reject-Convoy {New-FleetRide $test} 'identical but physically invalid rear spacing'
}
foreach ($edit in {$g.submitted=$false},{$g.button.sale=$true},{$g.button.spare='true'},{$g.current=10},
    {$g.choices[1].Entitled=$false},{$g.choices[1].Item=10},{$g.choices[1].Eligible='true'},
    {$g.truck.vehicle=10},{$g.truck.bed.hasBed=$false},{$g.truck.bed.points[0].support=$false},
    {$g.truck.bed.candidates=2},{$g.truck.cabin.refreshed.complete=$false},{$g.truck.cabin.cached.points=@()},
    {$v.pid=304},{$v.run='a'*32},{$v.cars[0].cable.generation++},{$v.cars[0].kinematic=$true},
    {$c.measured=$false},{$c.slots[3].Truck.Generation++},{$c.slots[3].LocalView.Z+=.1},
    {$c.landmarks=$c.landmarks[0..6]},{$c.landmarks[0].point.Z-=.4},{$c.slots[3].LocalView.X=[double]::NaN}) {
    $demo=New-Survey 'doors+glass'
    $g=$demo.g
    $v=$demo.rows.Third
    $c=$v.capacity.cars[0]
    & $edit
    Reject-Convoy {Measure-GarageSurvey $g $demo.rows ('f'*32)} 'invalid stock garage or unsupported capacity'
}
# Exit tears down the current link. Only the pre-close roster is evidence.
foreach ($basis in 'front','seats','doors+glass') {
    $demo=New-Survey $basis
    $roster=New-GarageRoster $demo.g $demo.rows ('f'*32)
    $saved=@{garageRoster=$roster}|ConvertTo-Json -Compress -Depth 12 -WarningAction Stop|ConvertFrom-Json -AsHashtable -Depth 14
    $demo.rows.Host.crew=$false
    $demo.rows.Host.capacity=$null
    Reject-Convoy { New-GarageRoster $demo.g $demo.rows ('f'*32) } 'disconnected driver'
    $copy=$saved.garageRoster
    $verify=Measure-GarageSurvey $demo.g $copy ('f'*32)
    Assert-Convoy ($verify.peers -eq 4 -and $verify.basis -ceq $basis -and $verify.cabinRide -ceq 'UNRUN') 'parked observation survives shutdown'
    Assert-Convoy ($copy.Guest.cars.Length -eq 1 -and $copy.Guest.capacity.cars.Length -eq 1 -and !$copy.Host.radio) 'garage is restricted to the observed truck'
    $copy.Guest.capacity.cars[0].generation++
    Reject-Convoy {Measure-GarageSurvey $demo.g $copy ('f'*32)} 'stale pre-close generation'
}
"PASS fleet drive, $checks synthetic cases."
