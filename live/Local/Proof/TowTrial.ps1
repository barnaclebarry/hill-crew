#Requires -Version 7.2
# Paired, disposable field check. Source Monitor, Exercise and Rescue first.
# A successful trace needs active load, travel, stable hold and real detachment
# on both peers. The selected far slot must stay on the moving target body.
function Read-TowTrace([string]$Dir,[string]$Role,$Start,$End) {
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpected field trace size.' }
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if (!$line.Contains('"action":"field"')) { continue }
        $event=$line | ConvertFrom-Json -AsHashtable -Depth 13
        $v=$event.data
        if ($v.atMs -lt $Start.atMs) { continue }
        if ($v.atMs -gt $End.atMs) { break }
        if ($event.run -cne $Start.run -or $event.pid -ne $Start.pid -or $v.run -cne $event.run -or
            $v.pid -ne $event.pid -or $v.me -ne $Start.me -or $v.tick -ne $event.tick -or
            $v.server -ne $Start.server -or !$v.crew -or !$v.both -or $v.cars.Count -ne 2) {
            throw "Changed $Role session during tow check."
        }
        $v
    }
}

# A side recovery measured 46.7 mm between the rigidbody and the
# interpolated truck. Compare each endpoint in three consistent frames.
# Never widen the physical tolerance to compensate for interpolation.
function Test-TowMount($Slot,$Local,$Physics,$Display,$Car,$Instance) {
    ($Slot.id -is [int] -or $Slot.id -is [long]) -and $Slot.id -ne 0 -and
        $Slot.id -eq $Instance -and $Slot.markerId -eq $Car.id -and
        $Slot.markerOwner -eq $Car.owner -and $Slot.sameBody -is [bool] -and $Slot.sameBody -and
        $Slot.collider -is [bool] -and $Slot.collider -and
        (Get-RescueDistance $Slot.mount $Local) -le .04 -and
        (Get-RescueDistance $Slot.bodyPoint $Physics) -le .04 -and
        (Get-RescueDistance $Slot.position $Display) -le .04
}

function Measure-TowTrial($Rows,$Plan) {
    $connected=$false
    $released=0
    $held=@{idle=@();pull=@();pay=@()}
    $peak=0.0
    $drift=0.0
    $stage='idle'
    $pull=$pay=0
    foreach ($v in $Rows) {
        $source=@($v.cars | Where-Object id -eq $Plan.source)
        $dest=@($v.cars | Where-Object id -eq $Plan.destination)
        $a=$source[0]; $b=$dest[0]
        if ($source.Count -ne 1 -or $dest.Count -ne 1 -or $a.owner -ne $Plan.owner -or $b.owner -ne $Plan.remote -or
            $a.cable.generation -ne $Plan.aGen -or $b.cable.generation -ne $Plan.bGen -or
            $b.stock.cable.attached -ne $false -or $v.expiredWinchNotice -ne $false) { throw 'Incorrect tow pair.' }
        $c=$a.stock.cable
        $t=$a.stock.tow
        if (!$c.attached) {
            if (!$connected) {continue}
            if ($c.state -cne 'Disabled' -or $a.stock.pull -or $a.stock.extend -or $t.farAttached -or $a.cable.attached) {
                if ($released) {throw 'Unexpected motor activity after release.'}
                continue
            }
            if (!$released) {$releaseAt=$v.atMs}
            $released++
            continue
        }
        if (!$connected) { $sourceLocal=$c.socketLocal; $targetLocal=$c.end }
        $left=@($t.slots|Where-Object index -eq $Plan.sourceSocket)
        $right=@($b.stock.tow.slots|Where-Object index -eq $Plan.destinationSocket)
        if (!$connected) {
            $nearInstance=$left[0].id
            $farInstance=$right[0].id
            $connected=$true
        }
        if ($released -or $c.state -cne 'AttachedToOtherPlayer' -or $c.fixedPoint -ne $false -or
            $c.mount.id -ne $Plan.destination -or $t.player -ne $Plan.remote -or $t.farId -ne $Plan.destination -or $t.farPlayer -ne $t.player -or
            $left.Count -ne 1 -or $right.Count -ne 1 -or $c.length -le 0 -or ![double]::IsFinite($c.length) -or
            (Get-RescueDistance $sourceLocal $c.socketLocal) -ne 0 -or
            (Get-RescueDistance $targetLocal $c.end) -ne 0 -or
            !(Test-TowMount $left[0] $c.socketLocal $t.origin $t.nearView $a $nearInstance) -or
            !(Test-TowMount $right[0] $c.end $t.end $t.farView $b $farInstance)) { throw "Native tow endpoints differ at tick $($v.tick)." }
        if ($a.throttle -ne 0 -or $b.throttle -ne 0) {throw 'Unexpected driving input.'}
        $peak=[math]::Max([double]$c.tension,$peak)
        if ($c.motion -ceq 'Pulling') {
            if ($stage -ceq 'pay') {throw 'Motor reversed during payout.'}
            $pull++
            $stage='pull'
            $held.pull=@()
        } elseif ($c.motion -ceq 'Extending') {
            $pay++
            $stage='pay'
            $held.pay=@()
        } elseif ($c.motion -ceq 'Still' -and !$a.stock.pull -and !$a.stock.extend) {
            $held[$stage]+=@{at=$v.atMs;length=$c.length;distance=$t.distance}
        }
    }
    if (!$connected -or $released -lt 5 -or $Rows[-1].atMs-$releaseAt -lt 850 -or $pull -lt 2 -or $pay -lt 2) {
        throw 'Missing loaded motions or sustained release.'
    }
    foreach ($phase in 'idle','pull','pay') {
        $h=$held[$phase]
        if ($h.Count -lt 3 -or $h[-1].at-$h[0].at -lt 250 -or [math]::Abs($h[0].length-$h[-1].length) -gt .02) {
            throw "Missing stable $phase interval."
        }
    }
    $drift=[math]::Abs($held.idle[0].distance-$held.idle[-1].distance)
    $reel=$held.idle[-1].length-$held.pull[-1].length
    $payOut=$held.pay[-1].length-$held.pull[-1].length
    $motion=$held.idle[-1].distance-$held.pull[-1].distance
    if ($reel -le .02 -or $payOut -le .02 -or $drift -gt .05 -or $peak -le 0 -or
        $motion -lt .1 -or $motion -lt 2*$drift) {throw 'Unproven native tension, length or movement.'}
    return [ordered]@{pullM=$reel;payM=$payOut;peak=$peak;towardM=$motion;idleM=$drift;released=$released}
}

# Compare the observed stock slots on both trucks. The starter trucks are side
# by side. Walk behind the rear bumper first if exiting on the outside.
function Set-TowGeometry($Plan,$Start) {
    $a=$Start[$Plan.walker].cars | Where-Object id -eq $Plan.source
    $b=$Start[$Plan.walker].cars | Where-Object id -eq $Plan.destination
    # On a side roll the two side sockets can be almost equidistant.
    # Guide the test operator to the high one using the measured world
    # positions. The ordinary picker must still offer and paint it.
    $sideRoll=$Plan.Contains('roll') -and $Plan.roll -and [math]::Abs($b.stock.tow.up) -lt .4
    $pairs=foreach ($s in $a.stock.tow.slots) {
        foreach ($t in $b.stock.tow.slots) {
            if (!$s.sameBody -or !$t.sameBody -or $s.markerId -ne $a.id -or $t.markerId -ne $b.id -or
                $s.markerOwner -ne $a.owner -or $t.markerOwner -ne $b.owner) { continue }
            if ($sideRoll -and (!$s.collider -or !$t.collider -or $t.position.y -lt $b.y+.45)) { continue }
            @{from=$s;to=$t;distance=Get-RescueDistance $s.position $t.position}
        }
    }
    $pairs=@($pairs | Sort-Object { $_.distance })
    $best=$pairs[0]
    $limit=if ($Plan.Contains('roll') -and $Plan.roll) {8.5} else {5}
    if ($pairs.Count -lt 2 -or $best.distance -lt 3 -or $best.distance -gt $limit -or
        $pairs[1].distance-$best.distance -lt .2) { throw 'No unique side-by-side tow route.' }
    $Plan.sourceSocket=$Plan.socket=$best.from.index
    $Plan.destinationSocket=$best.to.index
    $Plan.origin=$best.from.position
    $Plan.end=$best.to.position
    $Plan.destinationLocal=$best.to.local
    $Plan.ahead=$a.stock.facing
}

function Get-TowWayPoint($Plan,[double]$Fraction,[double]$Behind=0) {
    $a=$Plan.origin
    $b=$Plan.end
    return @{x=$a.x+($b.x-$a.x)*$Fraction-$Plan.ahead.x*$Behind
        z=$a.z+($b.z-$a.z)*$Fraction-$Plan.ahead.z*$Behind}
}

function Test-TowDestination($Point,$Plan) {
    return ($Point.destination -eq $Plan.destination -and $Point.destinationGeneration -eq $Plan.bGen -and
        $Point.destinationSocket -eq $Plan.destinationSocket -and (Test-RescuePoint $Point.destinationLocal) -and
        (Get-RescueDistance $Point.destinationLocal $Plan.destinationLocal) -le .01)
}

function Test-TowRing($View,$Plan,[bool]$Clip,[string]$Style) {
    $paint=@($View.rings | Where-Object {
        $_.style -ceq $Style -and $_.textured -eq $true -and $_.depth -gt 0 -and
        $_.truck -eq $Plan.source -and $_.generation -eq $Plan.aGen -and $_.socket -eq $Plan.socket -and
        ((!$Clip -and $_.kind -ceq 'TakeHook' -and $_.type -ceq 'None') -or
         ($Clip -and $_.kind -ceq 'Clip' -and $_.type -ceq 'Vehicle' -and
          $_.destination -eq $Plan.destination -and $_.destinationGeneration -eq $Plan.bGen -and
          $_.destinationSocket -eq $Plan.destinationSocket))
    })
    return $paint.Count -eq 1
}

function Select-TowMenu([string]$Dir,$Plan) {
    $walker=$Plan.walker
    Send-FieldAction $Dir $walker winch-menu
    foreach ($stage in 'Sockets','Points') {
        $page=Wait-PickerPage $Dir $Plan $stage
        $count=if ($stage -ceq 'Sockets') {$page[$walker].picker.sockets.Count} else {$page[$walker].picker.targets.Count}
        for ($i=0;$i -le $count;$i++) {
            $p=$page[$walker].picker
            if ($stage -ceq 'Sockets') {
                $s=$p.chosenSocket
                if ($s.truck -eq $Plan.source -and $s.generation -eq $Plan.aGen -and $s.index -eq $Plan.socket) { break }
            } else {
                $options=@($p.targets | Where-Object { $_.kind -ceq 'Vehicle' -and (Test-TowDestination $_ $Plan) })
                if ($options.Count -ne 1 -or $options[0].handDistance -le 1.5) { throw 'Missing unique ranged Q destination.' }
                if ($p.chosenPoint.kind -ceq 'Vehicle' -and (Test-TowDestination $p.chosenPoint $Plan)) {
                    if (!(Test-TowRing $page[$walker] $Plan $true Aimed)) { throw 'Q destination circle not painted.' }
                    break
                }
            }
            if ($i -eq $count) { throw "Tow selection exhausted $stage." }
            Send-FieldAction $Dir $walker next
            $page=Wait-PickerPage $Dir $Plan $stage
        }
        Save-RescueCheckpoint $Dir "tow-$stage" $page
        Send-FieldAction $Dir $walker use
    }
}

function Confirm-TowOffer([string]$Dir,$Plan,[ValidateSet('Pickup','Guide','Clip')]$Step) {
    $walker=$Plan.walker
    $clip=$Step -cne 'Pickup'
    $goal=if ($clip) { $Plan.end } else { $Plan.origin }
    $aim=Invoke-ViewAim -Run $Dir -Role $walker -World @($goal.x,$goal.y,$goal.z)
    if ($aim.mode -cne 'Walking' -or $aim.role -cne $walker -or $aim.truck -ne $Plan.home -or
        $null -eq $aim.aimError -or $aim.aimError -gt .5) { throw "Tow $Step aim failed." }
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+120
    $pair=Wait-FieldFact $Dir "painted $Step circle" { param($s)
        $v=$s[$walker]
        if ($v.atMs -lt $after -or !(Test-RescueWalker $s $Plan $clip) -or !$v.view.first -or
            $v.picker.stage -cne 'Closed' -or $v.picker.awaiting) {return $false}
        $o=$v.offer
        $gap=Get-RescueDistance $v.picker.hand $goal
        if ($Step -ceq 'Guide') {
            return ($gap -gt 1.5 -and !(Test-TowDestination $o $Plan) -and (Test-TowRing $v $Plan $true Guide))
        }
        if ($gap -gt 1.5 -or $o.truck -ne $Plan.truck -or $o.generation -ne $Plan.generation -or
            $o.socket -ne $Plan.socket -or $o.prompt -cnotmatch '^E +' -or (Get-RescueDistance $o $goal) -gt .2 -or
            !(Test-TowRing $v $Plan $clip Aimed)) {return $false}
        if (!$clip) {return ($o.kind -ceq 'TakeHook' -and $o.type -ceq 'None')}
        return ($o.kind -ceq 'Clip' -and $o.type -ceq 'Vehicle' -and (Test-TowDestination $o $Plan))
    }
    Save-RescueCheckpoint $Dir "tow-$Step" $pair
    if ($Step -cne 'Guide') { Send-FieldAction $Dir $walker use }
}

function Test-TowHold($Pair,$Plan) {
    if (!(Test-RescueWalker $Pair $Plan $false) -or !(Test-FieldParked $Pair)) {return $false}
    $id=0
    foreach ($role in 'Host','Guest') {
        $car=Get-RescueCar $Pair[$role] $Plan
        $c=$car.stock.cable
        if (!$car.cable.attached -or $car.cable.id -le 0 -or ($id -and $id -ne $car.cable.id) -or
            ($Plan.cable -and $Plan.cable -ne $car.cable.id) -or $car.operation.id -ne 0 -or
            $car.stock.pull -or $car.stock.extend -or $car.stock.release -or $c.motion -cne 'Still' -or
            $c.state -cne 'AttachedToOtherPlayer' -or !$c.attached -or $c.mount.id -ne $Plan.destination -or
            $car.stock.tow.player -ne $Plan.remote -or !$car.stock.tow.farAttached -or
            [math]::Abs($c.length-$car.cable.length) -gt .05) {return $false}
        $id=$car.cable.id
    }
    return $true
}

function Invoke-WalkingTow([string]$Dir,$Start,$Plan,[bool]$Hand) {
    $walker=$Plan.walker
    $driver=$Plan.driver
    Set-TowGeometry $Plan $Start
    $null=Wait-FieldFact $Dir 'home exit' {param($s)
        $s[$walker].offer.kind -ceq 'Exit' -and $s[$walker].offer.truck -eq $Plan.home
    }
    Send-FieldAction $Dir $walker use
    $pair=Wait-FieldFact $Dir 'walker and two free winches' {param($s)
        (Test-PickerStart $s $walker $driver) -and (Test-RescueWalker $s $Plan $false) -and $s[$walker].view.first
    }
    $Plan.requests=$pair[$walker].picker.requests
    $person=Get-FieldPerson $pair[$walker] $Plan.remote
    $rear=Get-TowWayPoint $Plan .5 3.45
    $outside=(Get-FieldDistanceM $person $Plan.origin) -gt (Get-FieldDistanceM $Plan.origin $Plan.end)
    if ($outside) {
        $back=@{x=$person.x-3.45*$Plan.ahead.x;z=$person.z-3.45*$Plan.ahead.z}
        $null=Move-RescueWalker $Dir $Plan $back .62 $false
    }
    if ($outside -or !$Hand) { $null=Move-RescueWalker $Dir $Plan $rear .6 $false }
    if ($Hand) {
        $null=Move-RescueWalker $Dir $Plan (Get-TowWayPoint $Plan .26 .1) .38 $false
        # Keep the walking player in first person. The parked driver watches
        # from the stock exterior camera so we can inspect the other end.
        Send-FieldAction $Dir $driver view
        $null=Wait-FieldFact $Dir 'driver watching the recovery in Orbit' {param($s)
            (Test-ControlMount $s[$driver] Driving $false) -and (Test-FieldParked $s) -and
                (Test-RescueWalker $s $Plan $false) -and $s[$walker].view.first
        }
        Confirm-TowOffer $Dir $Plan Pickup
        $null=Wait-FieldFact $Dir 'carried tow hook on both peers' {param($s) Test-RescueWalker $s $Plan $true}
        Confirm-TowOffer $Dir $Plan Guide
        $null=Move-RescueWalker $Dir $Plan (Get-TowWayPoint $Plan .74 .1) .38 $true
        Confirm-TowOffer $Dir $Plan Clip
    } else {
        $t=$Plan.end
        $null=Invoke-ViewAim -Run $Dir -Role $walker -World @($t.x,$t.y,$t.z)
        Select-TowMenu $Dir $Plan
    }
    $connected=Wait-FieldFact $Dir 'two matching moving endpoints' {param($s) Test-TowHold $s $Plan}
    $Plan.cable=(Get-RescueCar $connected.Host $Plan).cable.id
    if ($Hand) { $null=Move-RescueWalker $Dir $Plan $rear .6 $false }
    foreach ($key in 'idle','reel','pay') {
        if ($key -ne 'idle') { Send-FieldAction $Dir $walker $key }
        $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1100
        $held=Wait-FieldFact $Dir "same truck cable stationary after $key" {param($s)
            $s.Host.atMs -ge $after -and $s.Guest.atMs -ge $after -and (Test-TowHold $s $Plan)
        } 12
        Save-RescueCheckpoint $Dir "tow-$key" $held
    }
    Send-FieldAction $Dir $walker drop
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1300
    $null=Wait-FieldFact $Dir 'stable released tow' {param($s)
        $s.Host.atMs -ge $after -and $s.Guest.atMs -ge $after -and
            $s[$driver].rig['rig-detach'] -and $s[$driver].rig['rig-remote-control'] -and
            $s[$walker].picker.requests -eq ($Plan.requests+[int](!$Hand)) -and
            (Test-RescueWalker $s $Plan $false) -and (Test-FieldParked $s)
    }
}

function Assert-TowActions($Events,$Plan,[string]$Role,[bool]$Hand) {
    $clips=@($Events | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'Clip' })
    $calls=@($Events | Where-Object action -CEQ 'AttachToAnchorPoint')
    $d=$clips[0].data
    if ($clips.Count -ne 1 -or !$d.Accepted -or $d.Sender -ne $Plan.remote -or $d.Sequence -le 0 -or
        $d.Ref -ne [int](!$Hand) -or $d.kind -cne 'Vehicle' -or $d.socket -ne $Plan.socket -or
        $d.truck -ne $Plan.truck -or $d.generation -ne $Plan.generation -or !(Test-TowDestination $d $Plan) -or
        $calls.Count -ne [int]($Role -ceq $Plan.driver)) {throw "Wrong tow decision or stock call count on $Role."}
    return $d.Sequence
}

function Invoke-TowTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,[switch]$Baseline,[switch]$Hand,[switch]$RollTarget) {
    if ($Baseline -and $Hand) {throw 'Pick a single Tow route.'}
    $mode=if ($Baseline) { 'Baseline' } elseif ($Hand) { 'Hand' } else { 'Walker' }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/tow.txt").Trim() -cne $mode) { throw 'Requires dedicated Tow field run.' }
    $other=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $start=Wait-FieldFact $Dir 'parked trucks and available tow sockets' {param($s)
        (Test-FieldParked $s) -and (Test-FieldSpawn $s) -and
            @($s.Host.cars|Where-Object {$_.stock.tow.slots.Count -gt 0 -and !$_.stock.cable.attached}).Count -eq 2
    }
    if ($RollTarget) {
        if ($Baseline -or $Driver -cne 'Guest') { throw 'Stage only a supervised Host roll.' }
        $start=Invoke-RollSetup $Dir $start
    }
    $a=$start[$Driver].cars | Where-Object local
    $b=$start[$other].cars | Where-Object local
    $plan=@{source=$a.id;destination=$b.id;owner=$a.owner;remote=$b.owner;aGen=$a.cable.generation;bGen=$b.cable.generation;roll=[bool]$RollTarget}
    $rollEvidence=if ($RollTarget) { [ordered]@{setup='One lab impulse';truck=$b.id} } else {'UNRUN'}
    if ($Baseline) {
        $request="$Dir/$Driver.tow"
        [IO.File]::WriteAllText("$request.tmp",'stock')
        [IO.File]::Move("$request.tmp",$request)
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $last=$null
        do {
            if ([IO.File]::Exists("$Dir/stop")) {throw 'Tow exercise stopped.'}
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            Start-Sleep -Milliseconds 155
            if (![IO.File]::Exists("$request.ndjson")) {continue}
            $last=Get-Content -LiteralPath "$request.ndjson" -Tail 1 | ConvertFrom-Json -AsHashtable -Depth 12
            if ($last.label -ceq 'result') {break}
        } while ($watch.Elapsed.TotalSeconds -lt 45)
        if (!$last -or $last.label -cne 'result' -or $last.pid -ne $start[$Driver].pid -or $last.data.error -cne '') {
            throw "Stock tow incomplete after $($last.step). $($last.data.error)"
        }
        $plan.sourceSocket=$last.data.sourceIndex
        $plan.destinationSocket=$last.data.targetIndex
    } else {
        $plan+=@{driver=$Driver;walker=$other;run=$start.Host.run;truck=$a.id;generation=$a.cable.generation
            anchor=0;home=$b.id;cable=0;focusedWalker=$false;people=@{Host=$start.Host.me;Guest=$start.Guest.me}
            pids=@{Host=$start.Host.pid;Guest=$start.Guest.pid}}
        Invoke-WalkingTow $Dir $start $plan ([bool]$Hand)
    }
    $stop=Wait-FieldFact $Dir 'two released trucks' {param($s)
        @($s.Host.cars|Where-Object {$_.stock.cable.attached -or $_.stock.tow.farAttached}).Count -eq 0
    }
    $samples=@{}
    $sequence=0
    foreach ($role in 'Host','Guest') {
        $rows=@(Read-TowTrace $Dir $role $start[$role] $stop[$role])
        $samples[$role]=Measure-TowTrial $rows $plan
        if ($RollTarget) { $rollEvidence[$role]=Get-FirstRollClip $rows $plan }
        if (!$Baseline) {
            $events=@(Read-PickerActions $Dir $plan $role $start $stop)
            $check=Assert-TowActions $events $plan $role ([bool]$Hand)
            if ($sequence -and $sequence -ne $check) { throw 'Peers received different tow actions.' }
            $sequence=$check
        }
    }
    foreach ($metric in 'pullM','payM','towardM') {
        if ([math]::Abs($samples.Host[$metric]-$samples.Guest[$metric]) -gt .075) {throw "Peers disagree on $metric."}
    }
    return [ordered]@{status='PASS';route=$mode;driver=$Driver;operator=if($Baseline){$Driver}else{$other}
        source=$a.id;sourceSocket=$plan.sourceSocket;destination=$b.id;destinationSocket=$plan.destinationSocket
        release=$true;pullM=$samples.Host.pullM;payM=$samples.Host.payM;peak=$samples.Host.peak;towardM=$samples.Host.towardM
        peers=$samples;online='UNRUN';roll=$rollEvidence}
}

# Optional -Traverse -MotorRange. Q attaches only the walker's own parked
# truck. Keep the ordinary driving peer completely free for its drive-away.
function Start-MotorRange([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -eq $Driver -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop") -or [IO.File]::Exists("$Dir/$Walker.traverse") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/traverse").Trim() -cne $Driver) { throw 'Requires a fresh supervised traversal.' }
    $hold=Invoke-PickerRoute $Dir $Walker $Walker -HoldOnly
    $p=$hold.plan
    $first=$hold.settled
    $car=Get-RescueCar $first[$Walker] $p
    if ($p.driver -ne $Walker -or $p.walker -ne $Walker -or $p.owner -ne $first[$Walker].me -or
        $p.home -ne $p.truck -or !$car.local -or $first[$Driver].mode -cne 'Driving' -or
        $first[$Driver].current -eq $p.truck -or $p.cable -le 0 -or !(Test-CableReading $car $p)) {
        throw 'Q must select the walking operator''s own cable.'
    }
    # Let out slack before the crossing. The 1.35 s R hold then turns the
    # drum without hauling the stationary truck away from the cabin.
    Send-FieldAction $Dir $Walker pay
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+500
    $initial=Wait-FieldFact $Dir 'slack on the parked cable' {param($s)
        if (!(Test-FieldParked $s) -or $s[$Walker].mode -cne 'Walking' -or
            $s[$Walker].picker.carrying -or $s[$Walker].picker.awaiting) {return $false}
        foreach ($role in 'Host','Guest') {
            $a=Get-RescueCar $s[$role] $p
            if ($s[$role].atMs -lt $after -or !(Test-CableReading $a $p) -or $a.operation.id -ne 0 -or
                $a.stock.cable.motion -cne 'Still' -or $a.stock.cable.length-$car.stock.cable.length -lt .3) {return $false}
        }
        return $true
    }
    # Send-FieldAction waits for key-up. Keep that wait off the traversal's
    # sampling loop. The worker can run only the supervised, paired R/T helper.
    $ps=[PowerShell]::Create()
    try {
        $null=$ps.AddScript({
            param($proof)
            $ErrorActionPreference='Stop'
            . "$proof/../Monitor.ps1"
            . "$proof/Exercise.ps1"
        }.ToString()).AddArgument($PSScriptRoot).Invoke()
        if ($ps.HadErrors) {throw 'Unable to load supervised R/T input.'}
        $ps.Commands.Clear()
        return @{initial=$initial; first=$first; plan=$p; dir=$Dir; worker=$ps; active=$null; phase='Out'}
    } catch { $ps.Dispose(); throw }
}

function Stop-MotorRange($Motor) {
    if (!$Motor.worker) {return}
    try {
        # The test input itself has a bounded release, including on abort.
        if ($Motor.active) { $null=$Motor.worker.EndInvoke($Motor.active) }
    } catch {
        # A failed action is already a failed route. Preserve the initiating
        # failure and let the traversal finally block remove its command file.
        Write-Warning "Interrupted motor key. $($_.Exception.Message)"
    } finally { $Motor.worker.Dispose(); $Motor.worker=$null; $Motor.active=$null }
}

function Update-MotorRange($Motor,$Pair) {
    $ps=$Motor.worker
    if ($Motor.active) {
        if (!$Motor.active.IsCompleted) {return}
        $null=$ps.EndInvoke($Motor.active)
        $Motor.active=$null
        if ($ps.HadErrors) {throw "Motor key failed. $($ps.Streams.Error[0])"}
        $ps.Commands.Clear()
    }
    $p=$Motor.plan
    $v=$Pair[$p.walker]
    $t=$v.traversal
    if (!$t) {return}
    $car=Get-RescueCar $v $p
    if ($v.run -cne $p.run -or $v.pid -ne $p.pids[$p.walker] -or $v.mode -cne 'Walking' -or
        $t.goal -ne 65 -or $t.owner -ne $p.owner -or $t.truck -ne $p.truck -or !(Test-CableReading $car $p)) {
        throw 'Changed motor traversal, truck or stock anchor.'
    }
    # This is the 3D pose used for winch reach. Traverse distance is horizontal.
    # At 5.4 m/s, allow for a frame, the input poll and the 100 ms pose interval.
    $range=Get-RescueDistance $t $car
    $key=$null
    switch ($Motor.phase) {
        Out {
            if ($t.stage -ceq 'Out' -and $range -ge 55.7 -and $range -lt 58.8) {
                $key='reel'; $Motor.phase='Outside'
            }
        }
        Outside {
            if ($t.stage -ceq 'Rest' -and $range -ge 64 -and $t.speed -le .1) {
                $key='pay'; $Motor.phase='Home'
            }
        }
        Home {
            if ($t.stage -ceq 'Home' -and $range -le 63.8 -and $range -gt 61.2) {
                $key='reel'; $Motor.phase='Fresh'
            }
        }
        Fresh {
            if ($t.stage -ceq 'Home' -and $range -le 51 -and $range -gt 45) {
                $key='reel'; $Motor.phase='Done'
            }
        }
    }
    if (!$key) {return}
    $null=$ps.AddCommand('Send-FieldAction').AddParameter('Dir',$Motor.dir).AddParameter('Role',$p.walker).AddParameter('Action',$key)
    $Motor.active=$ps.BeginInvoke()
}


# Pure replay over actual key edges, movement samples, grants and native
# readback. A key-up, local distance estimate or a rejected request alone
# cannot establish that an active motor stopped at the boundary.
function Measure-MotorRange($Owner,$Peer,$Events,$Plan) {
    $keys=@($Events | Where-Object { $_.action -ceq 'key' -and $_.data.key -cin 'ReelIn','PayOut' })
    $controls=@($Events | Where-Object action -ceq 'control')
    $grants=@($controls | Where-Object { $_.data.Grant -gt 0 })
    if ($keys.Count -ne 10 -or $grants.Count -ne 3 -or
        @($grants | ForEach-Object { $_.data.Grant } | Sort-Object -Unique).Count -ne 3) {
        throw 'Missing motor edges or unexpected restart.'
    }
    foreach ($e in $controls) {
        $d=$e.data
        if ($d.Truck.NetworkId -ne $Plan.truck -or $d.Truck.Generation -ne $Plan.generation -or
            $d.Cable -ne $Plan.cable -or $d.Operator -ne $(if ($d.Grant) {$Plan.owner} else {0})) {
            throw 'Wrong controller, truck or cable.'
        }
    }
    $expected='PayOut','ReelIn','PayOut','ReelIn','ReelIn'
    for ($i=0;$i -lt $keys.Count;$i++) {
        $edge=$keys[$i]
        if ($edge.data.key -cne $expected[$i -shr 1] -or $edge.data.Held -isnot [bool] -or
            $edge.data.Held -ne ($i%2 -eq 0) -or ($i -and $edge.atMs -le $keys[$i-1].atMs)) {
            throw 'Unpaired R/T edge.'
        }
        if ($i%2) {
            $ms=$edge.atMs-$keys[$i-1].atMs
            $target=if ($edge.data.key -ceq 'ReelIn') {1350} else {850}
            if ($ms -lt $target-100 -or $ms -gt $target+350) {throw 'Unverified R/T hold duration.'}
        }
    }
    $out=$grants[1]
    $retired=@($controls | Where-Object {
        $_.atMs -gt $out.atMs -and $_.atMs -lt $keys[3].atMs -and $_.data.Grant -eq 0
    })
    if (!$retired.Count -or $keys[3].atMs-$retired[0].atMs -lt 150) {throw 'Motor retired only on key-up.'}
    $cut=$retired[0].atMs
    $active=@($Owner | Where-Object { $_.atMs -ge $keys[2].atMs -and $_.atMs -lt $keys[3].atMs })
    $before=@($active | Where-Object { $_.stage -ceq 'Out' -and $_.range -le 60 })
    $after=@($active | Where-Object { $_.stage -ceq 'Out' -and $_.range -gt 60 })
    $last=$before[-1]
    $first=$after[0]
    # Bracket the transition with adjacent physical samples. Allow the next
    # network pose to reach the host and its neutral grant to come back.
    if ($before.Count -lt 2 -or $after.Count -lt 2 -or $last.range -lt 58.8 -or $first.range -gt 61.2 -or
        $first.atMs -le $last.atMs -or $first.atMs-$last.atMs -gt 220 -or
        $cut -lt $last.atMs-40 -or $cut -gt $first.atMs+260 -or
        !@($before | Where-Object { $_.range -ge 58.8 -and $_.operation.id -eq $out.data.Grant -and
            $_.stock.cable.motion -ceq 'Pulling' }).Count -or
        !@($after | Where-Object { $_.atMs -gt $cut -and $_.operation.id -eq 0 -and
            $_.stock.cable.motion -ceq 'Still' }).Count) { throw 'Held R cutoff does not bracket 60 metres.' }

    $outside=@($Owner | Where-Object { $_.atMs -gt $keys[4].atMs -and $_.atMs -lt $keys[5].atMs })
    $back=@($Owner | Where-Object { $_.atMs -gt $keys[6].atMs -and $_.atMs -lt $keys[7].atMs })
    if ($outside.Count -lt 3 -or @($outside | Where-Object { $_.stage -cne 'Rest' -or $_.range -lt 64 }).Count -or
        $back.Count -lt 5 -or $back[0].range -le 60 -or $back[-1].range -ge 59 -or
        @($back | Where-Object stage -cne 'Home').Count -or $keys[8].atMs-$keys[7].atMs -lt 120) {
        throw 'No held T outside or R carried back over the boundary.'
    }
    $heldInside=@($back | Where-Object { $_.range -lt 60 })
    if ($heldInside.Count -lt 3 -or $heldInside[-1].atMs-$heldInside[0].atMs -lt 180) {
        throw 'No supported interval inside before releasing R.'
    }
    $strokes=@()
    foreach ($rows in $Owner,$Peer) {
        $neutral=@($rows | Where-Object { $_.atMs -ge $cut+450 -and $_.atMs -lt $keys[8].atMs })
        if ($neutral.Count -lt 10 -or $neutral[0].atMs -gt $cut+800 -or
            $keys[8].atMs-$neutral[-1].atMs -gt 350) { throw 'Missing independent neutral samples.' }
        foreach ($row in $neutral) {
            if ($row.operation.id -ne 0 -or $row.stock.pull -or $row.stock.extend -or
                $row.stock.cable.motion -cne 'Still' -or
                [math]::Abs($row.stock.cable.length-$neutral[0].stock.cable.length) -gt .02) {
                throw 'Stroke or drum motion before a fresh press.'
            }
        }
        $travel=@()
        foreach ($j in 0,1,2) {
            $k=@(0,2,8)[$j]
            $from=$keys[$k].atMs
            $until=$keys[$k+1].atMs
            $grant=$grants[$j]
            $direction=if (!$j) {'Extending'} else {'Pulling'}
            $run=@($rows | Where-Object {
                $_.atMs -ge $from -and $_.atMs -lt $until -and $_.operation.id -eq $grant.data.Grant -and
                $_.stock.cable.motion -ceq $direction
            })
            if ($grant.atMs -lt $from -or $grant.atMs -ge $until -or $run.Count -lt 2 -or
                ($j -eq 2 -and !$strokes.Count -and ($run[0].stage -cne 'Home' -or
                    $run[0].range -le 0 -or $run[0].range -ge 55))) {
                throw 'Missing independent native R/T movement.'
            }
            $delta=$run[-1].stock.cable.length-$run[0].stock.cable.length
            if ($j) {$delta=-$delta}
            if ($delta -lt .015) {throw 'The drum did not move in the requested direction.'}
            $travel+=[math]::Round($delta,3)
        }
        $strokes+=@{slackM=$travel[0];outboundM=$travel[1];freshM=$travel[2];neutralSamples=$neutral.Count}
    }
    return [ordered]@{status='PASS';operator=$Plan.walker;truck=$Plan.truck;cable=$Plan.cable
        lastInsideM=[math]::Round($last.range,3);firstOutsideM=[math]::Round($first.range,3)
        neutralBeforeReleaseMs=$keys[3].atMs-$cut;heldInsideMs=$heldInside[-1].atMs-$heldInside[0].atMs
        outsidePaySamples=$outside.Count;owner=$strokes[0];peer=$strokes[1]}
}

function Complete-MotorRange($Motor,$Pair) {
    $dir=$Motor.dir
    $p=$Motor.plan
    $walker=$p.walker
    $other=if ($walker -ceq 'Host') {'Guest'} else {'Host'}
    if ($Motor.phase -cne 'Done' -or $Motor.active -or $Pair[$walker].traversal.stage -cne 'Done' -or
        $Pair[$walker].mode -cne 'Walking' -or $Pair[$walker].run -cne $p.run -or
        !(Test-CableReading (Get-RescueCar $Pair[$walker] $p) $p)) {throw 'Incomplete motor traversal.'}
    Send-FieldAction $dir $walker drop
    $clear=Wait-FieldFact $dir 'detached original parked cable' {param($s) Test-PickerDetached $s $p}
    $done=Wait-FieldFact $dir 'neutral after X' {param($s)
        $s.Host.atMs-$clear.Host.atMs -ge 950 -and $s.Guest.atMs-$clear.Guest.atMs -ge 950 -and
            (Test-PickerDetached $s $p)
    }
    foreach ($role in 'Host','Guest') {
        $release=@(Read-LoadInterval $dir $p $role $clear $done -Detached)
        if ($release.Count -lt 5) {throw 'Missing paired release interval.'}
    }

    $owner=@(Read-LoadInterval $dir $p $walker $Motor.first $Pair)
    $peer=@(Read-LoadInterval $dir $p $other $Motor.first $Pair)
    $actions=@(Read-PickerActions $dir $p $walker $Motor.first $Pair)
    $i=0
    Read-TowTrace $dir $walker $Motor.first[$walker] $Pair[$walker] | ForEach-Object {
        $row=$owner[$i++]
        if (!$row -or $_.tick -ne $row.tick -or $_.atMs -ne $row.atMs -or $_.mode -cne 'Walking' -or
            $_.paused -or $_.picker.carrying) { throw 'Lost walking motor observer.' }
        $t=$_.traversal
        if ($t) {
            if ($t.owner -ne $p.owner -or $t.truck -ne $p.truck -or $t.goal -ne 65 -or $t.issue) {
                throw 'Unrelated traversal in motor replay.'
            }
            $row.range=Get-RescueDistance $t $row
            $row.stage=$t.stage
        }
    }
    if ($i -ne $owner.Count) {throw 'Incomplete motor/position trace.'}
    $report=Measure-MotorRange $owner $peer $actions $p
    $report.release='PASS'
    Save-RescueCheckpoint $dir 'traverse-motor' $report
    return $report
}
