#Requires -Version 7.2
# The signed-in trial uses one ordinary H press against an unloaded, parked
# panel. Separate synchronized animation evidence from a *single* physics step.
function Test-ShoveNumber($Value) {
    ($Value -is [long] -or $Value -is [int] -or $Value -is [double]) -and [double]::IsFinite($Value)
}
function Get-ShoveVector($Value) {
    $v=@{x=$Value.X; y=$Value.Y; z=$Value.Z}
    if (!(Test-RescuePoint $v)) { throw 'Incomplete shove vector.' }
    $v
}
function Measure-PanelTrial($Before,$After,[string]$Walker,[string]$Driver) {
    $actor=$Before[$Walker].me
    $target=$Before[$Driver].vehicleAction
    $sequence=$After[$Walker].shove.sequence
    if ($Walker -ceq $Driver -or $Walker -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or
        !$actor -or $actor -eq $Before[$Driver].me -or $Before[$Walker].vehicleAction.canPush -ne $true -or
        !$sequence -or $target.truck -le 0 -or $target.generation -le 0 -or $Before.Host.run -cnotmatch '^[0-9a-f]{32}$') {
        throw 'No available parked truck and independent walker.'
    }
    $receipts=@()
    $physics=$null
    foreach ($role in 'Host','Guest') {
        $a=$Before[$role]; $z=$After[$role]; $s=$z.shove
        if ($a.run -cne $Before.Host.run -or $a.pid -le 0 -or $a.run -cne $z.run -or $a.me -ne $z.me -or
            $a.pid -ne $z.pid -or $z.atMs -lt $a.atMs+500 -or $z.tick -le $a.tick -or
            $a.mode -cne $z.mode -or $a.mode -cne $(if($role -ceq $Walker){'Walking'}else{'Driving'}) -or
            $a.vehicleAction.owner -ne $a.me -or $z.vehicleAction.owner -ne $z.me -or
            $a.vehicleAction.truck -ne $z.vehicleAction.truck -or $a.vehicleAction.generation -ne $z.vehicleAction.generation -or
            $a.vehicleAction.pushes -isnot [array] -or $a.vehicleAction.pushes.Count -ne 0 -or
            $z.vehicleAction.pushes -isnot [array] -or $a.shove.presses -ne 0 -or $a.shove.sequence -ne 0) {
            throw "Changed session, target or stale shove at $role."
        }
        if ($s.player -ne $actor -or $s.sequence -ne $sequence -or $s.truck -ne $target.truck -or
            $s.generation -ne $target.generation -or $s.conflicting -ne $false -or $s.presses -lt 1 -or
            $s.releases -ne 1 -or $s.samples -lt 1 -or !(Test-ShoveNumber $s.peak) -or $s.peak -le .05 -or
            $s.peak -gt 1 -or !(Test-ShoveNumber $s.weight) -or $s.weight -lt 0 -or $s.weight -gt .01) {
            throw "The $role client did not observe the same brace and release."
        }
        if ($s.surface.truck -ne $target.truck -or $s.surface.generation -ne $target.generation -or
            $s.surface.authority -isnot [bool] -or $s.surface.authority -ne ($z.vehicleAction.pushes.Count -eq 1)) {
            throw 'Only the state authority may apply the shove.'
        }
        if ($s.surface.authority) {$physics=$s.surface}
        $receipts+=@($z.vehicleAction.pushes)
    }
    if ($receipts.Count -ne 1) { throw 'Expected one rigid-body impulse across both clients.' }
    $r=$receipts[0]
    if ($r.Player -ne $actor -or $r.Sequence -ne $sequence -or $r.Truck.NetworkId -ne $target.truck -or
        $r.Truck.Generation -ne $target.generation -or $r.Tick -le 0 -or !(Test-ShoveNumber $r.Step) -or
        $r.Step -le 0 -or !(Test-ShoveNumber $r.ImpulseNs) -or $r.ImpulseNs -le 0) { throw 'Wrong physics receipt.' }
    $ground=$r.Support
    foreach ($value in $r.NextStep,$r.WindowNs,$ground.Wheels,$ground.Loaded,$ground.Load,$ground.MeanUp,
        $ground.Compression,$ground.Mass,$ground.Speed,$physics.mass,$physics.speed) {
        if (!(Test-ShoveNumber $value)) {throw 'Missing owner support measurement.'}
    }
    if ($physics.dynamicBody -ne $true -or $physics.mass -ne $ground.Mass -or $physics.wheels -ne $ground.Wheels -or
        $ground.Wheels -lt 2 -or $ground.Wheels -gt 24 -or $ground.Loaded -lt 2 -or $ground.Loaded -gt $ground.Wheels -or
        $ground.MeanUp -lt .5 -or $ground.MeanUp -gt 1 -or $ground.Compression -lt 0 -or $ground.Load -le 0 -or
        $ground.Mass -le 0 -or $ground.Speed -lt 0 -or $ground.Speed -ge .35 -or
        ($r.NextTick -isnot [int] -and $r.NextTick -isnot [long]) -or $r.NextTick-$r.Tick -lt 2 -or
        $r.NextStep -le $r.Step -or $r.NextStep-$r.Step -gt .10001 -or $r.WindowNs -ne $r.ImpulseNs) {
        throw 'Expected one supported contact and fresh response.'
    }
    $delta=[math]::Min(.09,(.35-$ground.Speed)*.5)
    $cap=[math]::Min(144.0,$ground.Mass*$delta)*$ground.MeanUp*$ground.Loaded/$ground.Wheels
    if ([math]::Abs($r.ImpulseNs-$cap) -gt .001) {throw 'Unexpected Hill Crew assist impulse.'}
    $dir=Get-ShoveVector $r.Direction
    $point=Get-ShoveVector $r.Contact
    $zero=@{x=0;y=0;z=0}
    $start=Get-ShoveVector $r.Before.Linear
    $end=Get-ShoveVector $r.After.Linear
    $spin=Get-RescueDistance (Get-ShoveVector $r.Before.Angular) (Get-ShoveVector $r.After.Angular)
    $stepM=Get-RescueDistance (Get-ShoveVector $r.Before.Position) (Get-ShoveVector $r.After.Position)
    $motion=$Before[$Walker].motion
    $toward=($point.x-$motion.x)*$dir.x+($point.z-$motion.z)*$dir.z
    $speed=($end.x-$start.x)*$dir.x+($end.z-$start.z)*$dir.z
    if ([math]::Abs((Get-RescueDistance $dir $zero)-1) -gt .01 -or [math]::Abs($dir.y) -gt .01 -or
        !(Test-RescuePoint $motion) -or $toward -lt .25 -or $toward -gt 1 -or
        (Get-RescueDistance $motion $point) -gt 1.95 -or $speed -lt .001 -or $stepM -gt .25) {
        throw 'No forward, local, measurable panel response.'
    }
    [ordered]@{status='PASS';actor=$Walker;target=$Driver;truck=$target.truck;sequence=$sequence;
        source='HillCrew panel';stockKick=$false;massKg=$ground.Mass;loaded=$ground.Loaded;wheelCount=$ground.Wheels;
        meanUp=$ground.MeanUp;compression=$ground.Compression;wheelLoad=$ground.Load;responseS=$r.NextStep-$r.Step;
        responseTicks=$r.NextTick-$r.Tick;
        impulseNs=$r.ImpulseNs;speedChangeMps=$speed;changeRadPerSec=$spin;stepM=$stepM;impulses=1;observers=2}
}
function Invoke-PanelTrial([string]$Dir,$Plan) {
    $walker=$Plan.walker; $driver=$Plan.driver
    if ($walker -eq $driver -or $Plan.seat -ne 1 -or ![IO.File]::Exists("$Dir/shove") -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'Use a supervised passenger trial.' }
    $pair=Wait-CabinReading $Dir $Plan $Plan.start -Offer
    for ($i=0;!$pair[$walker].vehicleAction.canPush -and $i -lt 3;$i++) {
        $m=$pair[$walker].motion
        $yaw=[math]::Atan2($Plan.aim.x-$m.x,$Plan.aim.z-$m.z)*180/[math]::PI
        if ((Get-FieldDistanceM $m $Plan.aim) -lt .35 -or (Get-ViewDelta $pair[$walker].view.worldYaw $yaw) -gt 12) { break }
        Send-FieldAction $Dir $walker step-forward
        $pair=Wait-CabinReading $Dir $Plan $pair -Offer
        if ((Get-FieldDistanceM $m $pair[$walker].motion) -lt .03) { break }
    }
    $before=Wait-CabinReading $Dir $Plan $pair -Offer
    Save-RescueCheckpoint $Dir 'shove-before' $before
    if (!$before[$walker].vehicleAction.canPush) { throw 'No measured side panel offer.' }
    Send-FieldAction $Dir $walker push
    $after=Wait-FieldFact $Dir 'one push followed by a released brace on both clients' {param($row)
        foreach($key in 'Host','Guest') {
            if ($row[$key].shove.releases -ne 1 -or $row[$key].shove.weight -gt .01 -or
                $row[$key].atMs -lt $before[$key].atMs+1300) {return $false}
        }
        Test-FieldParked $row
    }
    Save-RescueCheckpoint $Dir 'shove-after' $after
    Measure-PanelTrial $before $after $walker $driver
}
