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
        $connected=$true
        $left=@($t.slots|Where-Object index -eq $Plan.sourceSocket)
        $right=@($b.stock.tow.slots|Where-Object index -eq $Plan.destinationSocket)
        if ($released -or $c.state -cne 'AttachedToOtherPlayer' -or $c.fixedPoint -ne $false -or
            $c.mount.id -ne $Plan.destination -or $t.player -ne $Plan.remote -or $t.farId -ne $Plan.destination -or $t.farPlayer -ne $t.player -or
            $left.Count -ne 1 -or $right.Count -ne 1 -or $c.length -le 0 -or ![double]::IsFinite($c.length) -or
            (Get-RescueDistance $sourceLocal $c.socketLocal) -ne 0 -or
            (Get-RescueDistance $targetLocal $c.end) -ne 0 -or
            (Get-RescueDistance $left[0].local $c.socketLocal) -gt .04 -or
            (Get-RescueDistance $right[0].local $c.end) -gt .04 -or
            (Get-RescueDistance $left[0].position $t.origin) -gt .04 -or
            (Get-RescueDistance $right[0].position $t.end) -gt .04) { throw "Native tow endpoints differ at tick $($v.tick)." }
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
    $pairs=foreach ($s in $a.stock.tow.slots) {
        foreach ($t in $b.stock.tow.slots) {
            if (!$s.sameBody -or !$t.sameBody -or $s.markerId -ne $a.id -or $t.markerId -ne $b.id -or
                $s.markerOwner -ne $a.owner -or $t.markerOwner -ne $b.owner) { continue }
            @{from=$s;to=$t;distance=Get-RescueDistance $s.position $t.position}
        }
    }
    $pairs=@($pairs | Sort-Object { $_.distance })
    $best=$pairs[0]
    if ($pairs.Count -lt 2 -or $best.distance -lt 3 -or $best.distance -gt 5 -or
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
    Send-FieldAction $Dir $walker menu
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

function Invoke-TowTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,[switch]$Baseline,[switch]$Hand) {
    if ($Baseline -and $Hand) {throw 'Pick a single Tow route.'}
    $mode=if ($Baseline) { 'Baseline' } elseif ($Hand) { 'Hand' } else { 'Walker' }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/tow.txt").Trim() -cne $mode) { throw 'Requires dedicated Tow field run.' }
    $other=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $start=Wait-FieldFact $Dir 'parked trucks and available tow sockets' {param($s)
        (Test-FieldParked $s) -and (Test-FieldSpawn $s) -and
            @($s.Host.cars|Where-Object {$_.stock.tow.slots.Count -gt 0 -and !$_.stock.cable.attached}).Count -eq 2
    }
    $a=$start[$Driver].cars | Where-Object local
    $b=$start[$other].cars | Where-Object local
    $plan=@{source=$a.id;destination=$b.id;owner=$a.owner;remote=$b.owner;aGen=$a.cable.generation;bGen=$b.cable.generation}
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
        peers=$samples;online='UNRUN'}
}
