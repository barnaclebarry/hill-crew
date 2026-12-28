#Requires -Version 7.2
. "$PSScriptRoot/StepLatency.ps1"
. "$PSScriptRoot/LampWalk.ps1"
# Dot-source after Monitor, Exercise, Rescue and Controls. This is a supervised
# signed-in field fixture. A replay never emits any input or starts a game.

# A live diagnostic reader can briefly deny append on Windows. Only retry
# opening the stream. Retrying a write could duplicate a partial observation.
function Add-TraverseLog([string]$Path,[string]$Line) {
    for ($attempt=0; ; $attempt++) {
        try {
            $stream=[IO.File]::Open($Path,[IO.FileMode]::Append,[IO.FileAccess]::Write,[IO.FileShare]::Read)
            break
        } catch [IO.IOException] {
            if ($attempt -ge 8 -or ($_.Exception.GetBaseException().HResult -band 0xffff) -notin 32,33) { throw }
            [Threading.Thread]::Sleep(8)
        }
    }
    try {
        $data=[Text.Encoding]::UTF8.GetBytes($Line+[Environment]::NewLine)
        $stream.Write($data,0,$data.Length)
    } finally { $stream.Dispose() }
}

function New-TraverseScore($Pair,[ValidateSet('Host','Guest')][string]$Driver,[int]$DistanceM) {
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $v=$Pair[$walker]
    $parked=@($v.cars | Where-Object owner -eq $v.me)
    if ($parked.Count -ne 1 -or $v.mode -cne 'Walking' -or $Pair[$Driver].mode -cne 'Driving' -or
        $v.view.truck -ne $parked[0].id -or $parked[0].id -eq $Pair[$Driver].current -or
        !(Test-RescuePoint $v.motion) -or !(Test-RescuePoint $parked[0]) -or
        (Get-FieldDistanceM $v.motion $parked[0]) -gt 4) { throw 'No walking origin at the cabin.' }
    return @{
        initial=$Pair; home=$parked[0]; previous=$null; pause=$null; driveStart=$null; phase='Out'; moving=0; returning=0
        report=[ordered]@{
            status='UNRUN'; driver=$Driver; walker=$walker; targetM=$DistanceM
            furthestM=0.0; reachedM=0.0; homewardM=0.0; maxPeerGapM=0.0; peerVisible=$false
            checks=0; turns=0; detours=0; waits=0; lastWait=''; lastBlock=''; rejected=0
            farPeer='UNRUN'; farGapM=$null; farFloorGapM=$null
            uphillM=0.0; maxSlope=0.0; mantle='UNRUN'; scramble='UNRUN'; truckClimb='UNRUN'
            stationary='UNRUN'; driveAwayM=0; motorBoundary='UNRUN'; milestones=@()
            returnReason='None'; seconds=0
        }
    }
}

function Test-TraverseRest($T) {
    return ($T.grounded -eq $true -and $T.floor -eq $true -and $T.clear -eq $true -and
        $T.phase -cin 'Grounded','Scramble' -and $null -ne $T.gap -and [math]::Abs($T.gap) -le .28 -and
        $null -ne $T.water -and $T.water -ge 0 -and $T.water -le .42 -and $T.speed -ge 0 -and $T.speed -le .1 -and
        $T.right -eq 0 -and $T.ahead -eq 0 -and $T.sprint -eq $false -and $T.jump -eq $false)
}

function Add-TraverseSample($Score,$Pair) {
    $r=$Score.report
    $v=$Pair[$r.walker]
    $peer=$Pair[$r.driver]
    $t=$v.traversal
    $start=$Score.initial[$r.walker]
    $prev=$Score.previous
    foreach ($side in 'Host','Guest') {
        $s=$Pair[$side]
        $base=$Score.initial[$side]
        if ($s.run -cne $base.run -or $s.pid -ne $base.pid -or $s.me -ne $base.me -or $s.tick -lt $base.tick -or
            $s.atMs -lt $base.atMs -or $s.paused -ne $false -or $s.view.mode -cne $s.mode -or
            $s.cars.Count -ne 2 -or $s.people.Count -ne 2) { throw "Lost paired session on $side." }
        $parked=@($s.cars | Where-Object owner -eq $start.me)
        if ($parked.Count -ne 1 -or $parked[0].id -ne $Score.home.id -or
            $parked[0].cable.generation -ne $Score.home.cable.generation -or
            (Get-RescueDistance $parked[0] $Score.home) -gt .45) { throw 'Walking player lost the parked truck.' }
    }
    if ($v.mode -cne 'Walking') {
        $r.returnReason="Unexpected $($v.mode)"
        throw "Unexpected return to $($v.mode)."
    }
    if ($peer.mode -cne 'Driving' -or $peer.current -ne $Score.initial[$r.driver].current -or
        $v.view.first -ne $true -or $v.view.truck -ne $Score.home.id -or
        $null -eq $v.view.worldYaw -or ![double]::IsFinite($v.view.worldYaw)) { throw 'Camera or driver changed.' }
    if (!$t -and !$prev -and $v.atMs-$start.atMs -lt 4000) { return }
    if (!$t -or $t.owner -ne $start.me -or $t.goal -ne $r.targetM -or $t.truck -ne $Score.home.id -or
        !(Test-RescuePoint $t) -or $null -eq $t.poseError -or $t.poseError -gt .12 -or
        $t.frame -le 0 -or $t.speed -lt 0 -or $t.speed -gt 5.5) { throw 'No valid capsule and camera trace.' }
    foreach ($name in 'turns','detours','waits','lastWait','rejected','lastBlock','uphillM','maxSlope') { $r[$name]=$t[$name] }
    if ($t.stage -ceq 'Blocked' -or $t.issue) { throw "Traversal blocked, $($t.issue)." }
    if ($prev -and $prev.atMs -eq $v.atMs) { return }
    if ($prev) {
        $ms=$v.atMs-$prev.atMs
        $max=if ($t.stage -ceq 'Rest' -and $prev.traversal.stage -ceq 'Rest') { 4500 } else { 1600 }
        if ($t.frame -le $prev.traversal.frame -or $ms -le 0 -or $ms -gt $max -or
            (Get-FieldDistanceM $prev.traversal $t) -gt .65+6*$ms/1000) { throw 'Capsule continuity failed.' }
    }
    $local=Get-ControlHip $v $start.me
    $remote=Get-ControlHip $peer $start.me
    $gap=Get-RescueDistance $local $remote
    $lag=[math]::Abs($v.atMs-$peer.atMs)
    if ((Get-FieldDistanceM $local $t) -gt .32 -or $gap -gt 3+6*$lag/1000) { throw 'Peer diverged from the moving body.' }
    $distance=Get-FieldDistanceM $t $Score.home
    $r.checks++
    $r.furthestM=[math]::Max($distance,$r.furthestM)
    $r.maxPeerGapM=[math]::Max($gap,$r.maxPeerGapM)
    if ($remote.visible -eq $true) { $r.peerVisible=$true }
    foreach ($mark in 50,59,61,250,1000) {
        if ($distance -ge $mark -and $mark -notin $r.milestones -and $t.floor -eq $true -and $t.grounded -eq $true) {
            $r.milestones+=@($mark)
        }
    }
    if ($t.phase -ceq 'Mantle') { $r.mantle='OBSERVED' }
    if ($t.phase -ceq 'Scramble' -and $t.uphillM -gt .08) { $r.scramble='OBSERVED' }
    $moving=($t.ahead -ne 0 -or $t.right -ne 0) -and $t.speed -gt .3
    switch -CaseSensitive ($t.stage) {
        Out {
            if ($Score.phase -cne 'Out') { throw 'Repeated outbound phase.' }
            if ($moving -and $t.sprint -eq $true) { $Score.moving++ }
        }
        Rest {
            if ($Score.phase -cnotin 'Out','Rest' -or $Score.moving -lt 5) { throw 'Missing outbound control samples.' }
            $Score.phase='Rest'
            # A sprint can end one interpolation interval before the remote
            # hip settles. Require convergence before starting the dwell.
            if ((Test-TraverseRest $t) -and $gap -le .10 -and $distance -ge $r.targetM -and
                (Get-FieldDistanceM $remote $Score.home) -ge $r.targetM-.35) {
                if (!$Score.pause) {
                    $Score.pause=$Pair
                    $r.farGapM=[math]::Round($gap,3)
                    $r.farFloorGapM=[math]::Round($t.gap,3)
                    $r.farPeer=if ($remote.visible -eq $true) { 'Visible' }
                        elseif ($remote.outsideFrame -eq $true) { 'OutsideFrame' } else { 'NotVisible' }
                }
                $r.reachedM=$distance
            }
            if ($Score.pause -and (Get-RescueDistance $Score.pause[$r.walker].traversal $t) -gt .18) {
                throw 'Stationary walker displaced.'
            }
        }
        Home {
            if ($Score.phase -cnotin 'Rest','Home' -or $r.stationary -cne 'PASS') { throw 'Missing far hold.' }
            $Score.phase='Home'
            if ($moving) { $Score.returning++ }
        }
        Settle {
            if ($Score.phase -cne 'Home') { throw 'Missing walk back.' }
        }
        Done {
            if ($Score.phase -cne 'Home' -or $Score.returning -lt 5 -or $r.reachedM -lt $r.targetM -or
                ($r.targetM -notin $r.milestones -and $r.targetM -ne 65) -or
                ($r.targetM -ge 65 -and (59 -notin $r.milestones -or 61 -notin $r.milestones)) -or
                $gap -gt .4 -or !(Test-TraverseRest $t) -or
                (Get-FieldDistanceM $t $start.motion) -gt 1.8) { throw 'Missing supported arrival near the starting door.' }
            $r.homewardM=$r.reachedM-$distance
            $Score.phase='Done'
        }
        default { throw 'Unknown traversal phase.' }
    }
    $Score.previous=$v
}

function Set-TraverseDriveResult($Score,$Pair,[switch]$AllowSecondPulse) {
    $r=$Score.report
    if (!$Score.pause -or !$Score.driveStart -or $Score.phase -cne 'Rest') { throw 'Missing settled distance observation.' }
    $min=[double]::PositiveInfinity
    $second=$false
    foreach ($side in 'Host','Guest') {
        $start=$Score.driveStart[$side]
        $v=$Pair[$side]
        $who=$Score.initial[$r.walker].me
        $truck=$Score.initial[$r.driver].current
        $before=@($start.cars | Where-Object id -eq $truck)
        $after=@($v.cars | Where-Object id -eq $truck)
        $person=Get-ControlHip $start $who
        $now=Get-ControlHip $v $who
        if ($before.Count -ne 1 -or $after.Count -ne 1 -or !(Test-RescuePoint $before[0]) -or
            !(Test-RescuePoint $after[0]) -or (Get-RescueDistance $person $now) -gt .25) {
            throw 'Other truck did not move away independently.'
        }
        $separation=Get-FieldDistanceM $after[0] $now
        $baseline=Get-FieldDistanceM $before[0] $person
        if ($separation -le $baseline+.02) {
            # A perpendicular 5 m drive at 1 km adds only 1.25 cm. Allow one
            # more settled movement, never a pass or a fresh baseline.
            if (!$AllowSecondPulse -or $r.drivePulses -ne 1 -or $r.targetM -notin 250,1000 -or $separation -lt $baseline) {
                throw 'Other truck did not move away independently.'
            }
            $second=$true
        }
        $min=[math]::Min($min,(Get-FieldDistanceM $before[0] $after[0]))
    }
    if ($min -lt 1.5 -or !(Test-TraverseRest $Pair[$r.walker].traversal)) {
        throw 'Moving-truck displacement or stationary footing unconfirmed.'
    }
    if ($second) { return 'SecondPulse' }
    $r.driveAwayM=[math]::Round($min,2)
    $r.stationary='PASS'
}

# A separate, opt-in starting area on the same map. Only ordinary stock
# reverse inputs occur here. No walk score or distance baseline exists yet.
function Test-TraverseParked($Window,$Pair,$Initial,[string]$Walker,[long]$After) {
    foreach ($role in 'Host','Guest') {
        $s=$Pair[$role]
        $base=$Initial[$role]
        if (!$s -or $s.run -cne $base.run -or $s.pid -ne $base.pid -or $s.me -ne $base.me -or
            $s.current -ne $base.current -or $s.mode -cne 'Driving' -or $s.paused -ne $false -or
            $s.cars.Count -ne 2 -or $s.cars[0].owner -eq $s.cars[1].owner -or
            $s.cars[0].id -eq $s.cars[1].id -or $s.traversal) { throw 'Lost the original driving pair during parking.' }
        foreach ($c in $s.cars) {
            $original=@($base.cars | Where-Object owner -eq $c.owner)
            if ($original.Count -ne 1 -or $original[0].id -ne $c.id -or
                $original[0].cable.generation -ne $c.cable.generation -or !(Test-RescuePoint $c) -or
                ($c.owner -ne $Initial[$Walker].me -and (Get-RescueDistance $original[0] $c) -gt .25)) {
                throw 'Vehicle changed or spectator moved during parking.'
            }
            if (!(Test-RescuePoint @{x=$c.speed;y=$c.throttle;z=$c.steering}) -or
                $c.speed -lt 0 -or $c.speed -gt .06 -or $c.throttle -ne 0 -or
                [math]::Abs($c.steering) -ge .05 -or $c.stock.brake -ne 0) {
                $Window.Clear()
                return $false
            }
            if ($Window.first) {
                $prior=$Window.first[$role].cars | Where-Object id -eq $c.id
                if ((Get-RescueDistance $prior $c) -gt .05) { $Window.Clear(); return $false }
            }
        }
    }
    foreach ($c in $Pair.Host.cars) {
        $peer=@($Pair.Guest.cars | Where-Object id -eq $c.id)
        if ($peer.Count -ne 1 -or $peer[0].owner -ne $c.owner -or
            $peer[0].cable.generation -ne $c.cable.generation -or (Get-RescueDistance $c $peer[0]) -gt .10) {
            $Window.Clear()
            return $false
        }
    }
    if (!(Test-FieldActor $Pair Driving)) { $Window.Clear(); return $false }
    # Reuse the hill comparison's gap-aware 1.2 s neutral dwell.
    return Test-ClimbSettled $Window $Pair $Walker $Initial[$Walker].current $After
}

function Measure-TraverseParking($Initial,$Before,$After,[string]$Walker) {
    $id=$Initial[$Walker].current
    $south=[double]::PositiveInfinity
    foreach ($role in 'Host','Guest') {
        $origin=$Initial[$role].cars | Where-Object id -eq $id
        $previous=$Before[$role].cars | Where-Object id -eq $id
        $truck=$After[$role].cars | Where-Object id -eq $id
        if (!$truck -or !$previous -or !$origin -or !(Test-RescuePoint $truck.stock.facing) -or
            $truck.stock.facing.z -lt .93 -or [math]::Abs($truck.x-$origin.x) -gt 10 -or
            $previous.z-$truck.z -lt 1.5 -or $origin.z-$truck.z -gt 50) {
            throw 'No supported southbound parking advance.'
        }
        $south=[math]::Min($south,$origin.z-$truck.z)
    }
    return $south
}

function Invoke-TraverseParking([string]$Dir,[string]$Walker,[switch]$AtBank) {
    if ($AtBank -and $Walker -cne 'Host') { throw 'Only the Host can park at the bank.' }
    $initial=Wait-FieldFact $Dir 'original parked drivers' { param($s)
        (Test-FieldSpawn $s) -and (Test-FieldParked $s) -and !(Get-FieldControlIssue $s)
    }
    Save-RescueCheckpoint $Dir 'traverse-park-origin' $initial
    $pair=$initial
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    $limit=if ($AtBank) { 5 } else { 7 }
    for ($i=1;$i -le $limit -and $elapsed.Elapsed.TotalSeconds -lt 65;$i++) {
        $before=$pair
        $afterMs=[math]::Max([long]$before.Host.atMs,[long]$before.Guest.atMs)+2000
        Send-FieldAction $Dir $Walker reverse
        $window=@{}
        $pair=Wait-FieldFact $Dir 'two settled trucks after reverse' { param($s)
            Test-TraverseParked $window $s $initial $Walker $afterMs
        } 15
        Save-RescueCheckpoint $Dir "traverse-park-$i" $pair
        $south=Measure-TraverseParking $initial $before $pair $Walker
        $cabin=$initial.Guest.cars | Where-Object owner -eq $initial.Guest.me
        if ($AtBank) {
            # A sixth pulse ran into the bank. Check the measured fifth stop
            # against both the Host origin and the stationary Guest's row.
            if ($i -lt 5) { continue }
            foreach ($role in 'Host','Guest') {
                $truck=$pair[$role].cars | Where-Object id -eq $initial.Host.current
                $origin=$initial[$role].cars | Where-Object id -eq $initial.Host.current
                if ($origin.z-$truck.z -lt 22 -or $origin.z-$truck.z -gt 25 -or
                    $cabin.x-$truck.x -lt 3.2 -or $cabin.x-$truck.x -gt 6.8 -or
                    $cabin.z-$truck.z -lt 22.2 -or $cabin.z-$truck.z -gt 25.8) {
                    throw 'Fifth stop outside the surveyed bank.'
                }
            }
        } elseif ($south -lt 32) {
            continue
        }
        $report=[ordered]@{pulses=$i;southM=[math]::Round($south,2);settledMs=$window.last-$window.since}
        if ($AtBank) { $report.atBank=$true }
        return @{pair=$pair;cabin=$cabin;report=$report}
    }
    throw 'Could not park south of the cabin within the setup budget.'
}

function Invoke-CrewTraverseTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,
        [ValidateSet(50,65,250,1000)][int]$DistanceM=50,[switch]$Climb,[switch]$MotorRange,[switch]$HookClimb,
        [switch]$ParkFirst,[switch]$ParkAtBank) {
    if ($HookClimb -and !$Climb) { throw 'Hook climb requires a completed climb and truck comparison.' }
    if ($MotorRange -and ($DistanceM -ne 65 -or $Climb)) { throw 'Test the operator range on a separate 65 m walk.' }
    if ($ParkFirst -and ($DistanceM -ne 1000 -or $Climb)) { throw 'Parking requires a separate kilometre walk.' }
    if ($ParkAtBank -and ($ParkFirst -or $Driver -cne 'Guest' -or $Climb -or $DistanceM -ne 1000)) {
        throw 'Bank parking requires a separate kilometre walk with Guest driving.'
    }
    $prepark=$ParkFirst -or $ParkAtBank
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $file="$Dir/$walker.traverse"
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/traverse").Trim() -cne $Driver -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop") -or [IO.File]::Exists($file) -or [IO.File]::Exists("$file.resume") -or
        [IO.File]::Exists("$file.park") -or ($prepark -and
            ([IO.File]::Exists("$Dir/traverse-park-origin.json") -or [IO.File]::Exists("$Dir/traverse-start.json")))) {
        throw 'A fresh supervised traversal is required.'
    }
    if ($Climb) { return Invoke-CrewClimbTrial $Dir $Driver $DistanceM -HookClimb:$HookClimb }
    $score=$pair=$motor=$parking=$null
    $lit=([IO.File]::Exists("$Dir/lit-walk"))
    if ($lit -and ($MotorRange -or $prepark -or $DistanceM -ne 65 -or
        [IO.File]::ReadAllText("$Dir/lit-walk") -cne $Driver)) {throw 'Incorrect flashlight traversal.'}
    $beamWatch=$null
    $time=[Diagnostics.Stopwatch]::StartNew()
    $stage='exit'
    try {
        if ($prepark) {
            $stage='parking'
            $parking=Invoke-TraverseParking $Dir $walker -AtBank:$ParkAtBank
            $stage='exit'
        }
        $start=Invoke-ControlExit $Dir $walker
        if ($parking) {
            foreach ($side in 'Host','Guest') {
                $old=$parking.pair[$side]
                $new=$start[$side]
                $prior=$old.cars | Where-Object id -eq $old.current
                $same=@($new.cars | Where-Object id -eq $old.current)
                if ($new.atMs -le $old.atMs -or $new.pid -ne $old.pid -or $new.me -ne $old.me -or
                    $new.run -cne $old.run -or $same.Count -ne 1 -or $same[0].owner -ne $old.me -or
                    $same[0].cable.generation -ne $prior.cable.generation -or
                    (Get-RescueDistance $same[0] $prior) -gt .05 -or !(Test-FieldStill $parking.pair $start $old.me)) {
                    throw 'Parking position or client changed before the walking start.'
                }
            }
        }
        if ($MotorRange) {
            $motor=Start-MotorRange $Dir $walker $Driver
            $start=$motor.initial
        }
        if ($lit) {
            $stage='raising the walking flashlight'
            $off=Wait-FieldFact $Dir 'two unlit lamps before running' {param($s)
                $s[$walker].mode -ceq 'Walking' -and $s[$walker].lamp.active -eq $false -and
                    $s[$Driver].partnerLamp.active -eq $false -and $s[$Driver].partnerLamp.player -eq $s[$walker].me
            }
            Send-FieldAction $Dir $walker light
            $start=Wait-FieldFact $Dir 'light in hand and seen by driver' {param($s)
                Test-CrewLampPair $s $off $walker $Driver Walking $true
            }
            $beamWatch=New-LampWalk $start $walker $Driver
        }
        $score=New-TraverseScore $start $Driver $DistanceM
        $r=$score.report
        Save-RescueCheckpoint $Dir 'traverse-start' $start
        if ($parking) {
            $r.parking=$parking.report
            # The original row only locates the valley. New-TraverseScore
            # and the local walking controller both use the parked truck.
            $hint=[string]::Format([cultureinfo]::InvariantCulture,'{0} {1}',$parking.cabin.x,$parking.cabin.z)
            if ($ParkAtBank) { $hint+=' bank' }
            [IO.File]::WriteAllText("$file.park",$hint)
        }
        [IO.File]::WriteAllText("$file.tmp","$DistanceM")
        [IO.File]::Move("$file.tmp",$file)
        $stage='walk'
        $seen=$time.Elapsed.TotalSeconds
        $drove=$false
        $latency=New-FieldStepWatch $start $walker
        $path="$Dir/traverse.ndjson"
        $budget=if ($DistanceM -eq 1000) { 850 } else { 95+$DistanceM*.65 }
        while ($time.Elapsed.TotalSeconds -lt $budget) {
            if ([IO.File]::Exists("$Dir/stop")) { throw 'Traversal stopped.' }
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            $pair=Get-FieldPair $Dir
            if ($pair) {
                $v=$pair[$walker]
                Add-FieldStep $latency Host $pair.Host
                Add-FieldStep $latency Guest $pair.Guest
                if ($score.previous.atMs -ne $v.atMs) {
                    $line=@{ms=$v.atMs; mode=$v.mode; peer=(Get-FieldPerson $pair[$Driver] $v.me); body=$v.traversal}
                    Add-TraverseLog $path ($line | ConvertTo-Json -Compress -Depth 4)
                    Add-TraverseSample $score $pair
                    if ($lit -and $v.traversal) {
                        Add-LampWalk $beamWatch $pair (Get-FieldDistanceM $v.traversal $score.home)
                    }
                    if ($motor) { Update-MotorRange $motor $pair }
                    $seen=$time.Elapsed.TotalSeconds
                }
                if ($score.pause -and !$drove -and $v.atMs-$score.pause[$walker].atMs -gt 600) {
                    $stage='stationary'
                    $score.driveStart=$pair
                    Save-RescueCheckpoint $Dir 'traverse-far' $score.driveStart
                    $car=$pair[$Driver].cars | Where-Object id -eq $pair[$Driver].current
                    $f=$car.stock.facing
                    if (!(Test-RescuePoint $f) -or !(Test-FieldParked $pair)) { throw 'No parked driver facing.' }
                    $dot=($v.traversal.x-$car.x)*$f.x+($v.traversal.z-$car.z)*$f.z
                    $action=if ($dot -gt 0) { 'reverse' } else { 'drive' }
                    Send-FieldAction $Dir $Driver $action
                    $drove=$true
                    $r.drivePulses=1
                    $sent=$time.Elapsed.TotalSeconds
                } elseif ($drove -and $r.stationary -cne 'PASS' -and $time.Elapsed.TotalSeconds-$sent -gt .65 -and
                        (Test-FieldParked $pair)) {
                    if ((Set-TraverseDriveResult $score $pair -AllowSecondPulse) -ceq 'SecondPulse') {
                        Save-RescueCheckpoint $Dir 'traverse-short-gain' $pair
                        Send-FieldAction $Dir $Driver $action
                        $r.drivePulses=2
                        $sent=$time.Elapsed.TotalSeconds
                    } else {
                        Save-RescueCheckpoint $Dir 'traverse-still' $pair
                        [IO.File]::WriteAllText("$file.resume","return on foot")
                        $stage='walk back'
                    }
                }
                if ($score.phase -ceq 'Done') { break }
            }
            if ($time.Elapsed.TotalSeconds-$seen -gt 5) { throw 'Lost paired traversal telemetry.' }
            Start-Sleep -Milliseconds 85
        }
        if ($score.phase -cne 'Done') { throw 'Distance route did not complete in time.' }
        Save-RescueCheckpoint $Dir 'traverse-home' $pair
        if ($motor) { $r.motorBoundary=Complete-MotorRange $motor $pair }
        if ($lit) {
            $stage='stowing flashlight after the sprint'
            Send-FieldAction $Dir $walker light
            $stowed=Wait-FieldFact $Dir 'walking light off on both sides' {param($s)
                Test-CrewLampPair $s $start $walker $Driver Walking $false
            }
            Save-RescueCheckpoint $Dir 'traverse-stowed' $stowed
            $r.litWalk=Measure-LampWalk $beamWatch $stowed
        }
        $stage='deliberate recovery'
        Reset-ControlDriver $Dir $walker $score.home.id
        $r.returnReason='Ctrl+Home after arrival'
        $stage='footstep delivery'
        $r.stepLatency=Measure-FieldStepDelay $latency
        $r.delivery=[ordered]@{}
        foreach ($side in 'Host','Guest') {
            $r.delivery[$side]=[ordered]@{
                batchesSent=$pair[$side].batchesSent-$start[$side].batchesSent
                groupedReceived=$pair[$side].groupedReceived-$start[$side].groupedReceived
            }
        }
        foreach ($name in 'furthestM','reachedM','homewardM','maxPeerGapM','uphillM','maxSlope') {
            $r[$name]=[math]::Round($r[$name],2)
        }
        $r.seconds=[int]$time.Elapsed.TotalSeconds
        $r.status='PASS'
        return $r
    } catch {
        Save-RescueCheckpoint $Dir 'traverse-error' @{stage=$stage;issue=$_.Exception.Message;summary=$score.report;pair=$pair}
        throw
    } finally {
        if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
        if ($parking -and [IO.File]::Exists("$file.park")) { [IO.File]::Delete("$file.park") }
        if ($motor) { Stop-MotorRange $motor }
    }
}

# Project the two actual grounded front contact patches onto the walker's
# measured line. The chassis origin can slide to one side while both front
# tyres are still braced against the bank. No inferred wheelbase or width.
function Get-ClimbAxle($Course,$Car,$Sample) {
    if ($Sample.stage -cne 'Truck' -or $Sample.truck -ne $Car.id -or $Sample.frame -le 0) { return }
    $front=@($Sample.patches | Where-Object {
        (Test-RescuePoint $_.local) -and $_.local.z -gt 0 -and (Test-RescuePoint $_.point) -and
        (Test-RescuePoint $_.normal) -and $_.normal.y -gt 0 -and (Get-RescueDistance $_.point $Car) -lt 5
    })
    if ($front.Count -ne 2 -or $front[0].local.x*$front[1].local.x -ge 0) { return }
    $a=$Course.axis
    $distance=Get-FieldDistanceM $Course.start $Course.top
    $along=$cross=$normalLong=$normalUp=0.0
    $touch=$false
    foreach ($patch in $front) {
        $x=$patch.point.x-$Course.start.x
        $z=$patch.point.z-$Course.start.z
        $d=$x*$a.x+$z*$a.z
        $side=$x*$a.z-$z*$a.x
        $along+=$d*.5
        $cross+=$side*.5
        $normalLong+=$patch.normal.x*$a.x+$patch.normal.z*$a.z
        $normalUp+=$patch.normal.y
        if ($d -ge 0 -and $d -lt $distance -and [math]::Abs($side) -lt 1.35 -and
            $patch.point.y -ge $Course.start.y-.2 -and $patch.point.y -lt $Course.top.y+.18) { $touch=$true }
    }
    return [ordered]@{along=$along;side=[math]::Abs($cross);frame=$Sample.frame
        signedSide=$cross;grade=[math]::Atan2(-$normalLong,$normalUp)*180/[math]::PI
        matched=($touch -and $along -ge 0 -and $along -lt $distance -and [math]::Abs($cross) -lt 1.35)}
}

function Get-ClimbDriveSample($Course,$Car,$Confirmed=$Car,[double]$YawRate=0,$Axle=$null,[bool]$Rolling=$false) {
    $a=$Course.axis
    $f=$Car.stock.facing
    if (!(Test-RescuePoint $Course.start) -or !(Test-RescuePoint $Course.top) -or
        !(Test-RescuePoint $a) -or !(Test-RescuePoint $f) -or !(Test-RescuePoint $Car) -or
        $null -eq $Car.speed -or $null -eq $Confirmed.throttle) { throw 'Missing climb reference or driver telemetry.' }
    $x=$Car.x-$Course.start.x
    $z=$Car.z-$Course.start.z
    $along=$x*$a.x+$z*$a.z
    $lateral=$x*$a.z-$z*$a.x
    $side=[math]::Abs($lateral)
    $length=Get-FieldDistanceM $Course.start $Course.top
    # Pitch is not yaw. At a measured 42.29 degrees of pitch even a perfectly
    # aligned vehicle has less than .74 horizontal forward magnitude.
    $horizontal=[math]::Sqrt($f.x*$f.x+$f.z*$f.z)
    $heading=if ($horizontal -gt .2) { ($f.x*$a.x+$f.z*$a.z)/$horizontal } else { 0 }
    $tx=$Course.top.x-$Car.x
    $tz=$Course.top.z-$Car.z
    $guided=$Course.truckGuide -and $along -lt -4
    if ($guided) {
        $distance=[math]::Clamp($Course.truckLength+$along+3.8+.20*$Car.speed,0.0,$Course.truckLength)
        $index=$distance*($Course.truckGuide.Count-1)/$Course.truckLength
        $i=[int][math]::Floor($index)
        $j=[math]::Min($i+1,$Course.truckGuide.Count-1)
        $shift=$Course.truckGuide[$i]+($Course.truckGuide[$j]-$Course.truckGuide[$i])*($index-$i)
        $tx=$Course.start.x+($distance-$Course.truckLength)*$a.x+$shift*$a.z-$Car.x
        $tz=$Course.start.z+($distance-$Course.truckLength)*$a.z-$shift*$a.x-$Car.z
    } elseif ($along -gt -1.55 -and $side -lt 1.15) {
        # Once over the toe, track the bank heading. Chasing the centre
        # from a 0.5 m offset held full lock through the loaded front
        # suspension and swung the real truck 80 degrees across the hill.
        $tx=$a.x
        $tz=$a.z
    }
    $angle=[math]::Atan2($tx*$f.z-$tz*$f.x,$tx*$f.x+$tz*$f.z)
    $approach=$along -ge -6 -and $along -lt -1.8
    $limit=if ($approach) { 3.1 } elseif ([math]::Abs($angle) -gt .55) { 3.5 } elseif ($guided) { 4.3 } else { 6 }
    # A turn takes several samples to unwind. Anticipate continued rotation
    # and keep steering when coasting instead of drifting across the approach.
    $lead=if ($along -gt -2.5) { .48 } else { .36 }
    $turn=$angle-$lead*$YawRate
    # Steering grew for up to .37 s after release in the last two bends.
    # Unwind a fast turn early without reversing it or changing the pedals.
    if ($guided -and $along -ge -16 -and $along -lt -6 -and $turn*$YawRate -gt 0 -and
        [math]::Abs($YawRate) -gt (.20+.02*($along+16)) -and
        [math]::Abs($turn) -lt (.09+.35*[math]::Abs($YawRate))) { $turn=0 }
    $onLine=$Axle -and $Axle.matched
    $coast=$Car.speed -gt $limit -and ($guided -or $approach -or $along -lt -4)
    # The guided lookahead can reach the outside of a bend just as speed
    # falls below 4.3 m/s. Hold a coast through the first peak waypoint
    # instead of adding a short throttle burst. Steering stays independent.
    if ($guided -and $along -lt -6 -and $Car.speed -gt 3.8) {
        $peak=[int][math]::Round($index)
        $g=$Course.truckGuide
        if ($Rolling -and $peak -gt 0 -and $peak+1 -lt $g.Count -and
            [math]::Abs($g[$peak]) -gt [math]::Abs($g[$peak-1]) -and
            [math]::Abs($g[$peak]) -ge [math]::Abs($g[$peak+1])) { $coast=$true }
        # Two equal outer points hid the return bend until the nose had
        # already drifted out. If still pointed outward and rotating under
        # .09 rad/s, lead steering by one measured lateral sample at the
        # second point. Preserve aim telemetry and pedals.
        if ($peak -ge 2 -and $peak+1 -lt $g.Count -and $heading -gt 0 -and [math]::Abs($YawRate) -lt .09 -and
            [math]::Abs($g[$peak]-$g[$peak-1]) -lt .001 -and ($f.x*$a.z-$f.z*$a.x)*$g[$peak] -gt 0 -and
            [math]::Abs($g[$peak]) -gt [math]::Abs($g[$peak-2]) -and
            [math]::Abs($g[$peak]) -gt [math]::Abs($g[$peak+1])) {
            $delta=$g[$peak+1]-$shift
            $u=$tx+$delta*$a.z
            $v=$tz-$delta*$a.x
            $turn=[math]::Atan2($u*$f.z-$v*$f.x,$u*$f.x+$v*$f.z)-$lead*$YawRate
        }
    }
    $straight=$along -gt -1.55 -and $side -lt 1.15 -and $heading -gt .98 -and [math]::Abs($YawRate) -lt .6
    $command=if ($straight) { 'ahead' }
        elseif ($turn -gt .09) { if ($coast) {'rollRight'} else {'right'} }
        elseif ($turn -lt -.09) { if ($coast) {'rollLeft'} else {'left'} }
        elseif ($coast) { 'coast' } else { 'ahead' }
    # A stopped comparison truck can be aimed at the crest but settled
    # just outside the walked line. Correct only from measured contact.
    if ($command -ceq 'ahead' -and $Axle -and !$onLine -and [math]::Abs($Axle.signedSide) -ge 1.35 -and
        $Axle.along -ge 0 -and $Axle.along -lt $length -and $Axle.grade -gt 0 -and
        $Confirmed.throttle -gt .55 -and $Car.speed -ge 0 -and $Car.speed -lt .05 -and
        $heading -gt .84 -and [math]::Abs($YawRate) -lt .035) {
        $command=if ($Axle.signedSide -gt 0) { 'left' } else { 'right' }
    }
    return [ordered]@{
        command=$command; along=$along; side=$side; heading=$heading; y=$Car.y
        throttle=$Confirmed.throttle; speed=$Car.speed; angle=$angle; rate=$YawRate
        signedSide=$lateral; steering=$Confirmed.steering
        axle=$Axle; pitch=[math]::Atan2($f.y,$horizontal)*180/[math]::PI
        yaw=[math]::Atan2($f.x*$a.z-$f.z*$a.x,$f.x*$a.x+$f.z*$a.z)*180/[math]::PI
        entered=($along -gt -3.15 -and $along -lt .5 -and $side -lt 1.35 -and $heading -gt .74 -and $Car.speed -gt .4)
        crossed=($along -ge $length+.20 -and $side -lt 2 -and $Car.y -ge $Course.top.y-.3)
        stopped=($along -gt -3.15 -and $along -lt $length -and $onLine -and $heading -gt .74 -and
            $Confirmed.throttle -gt .55 -and $Car.speed -ge 0 -and $Car.speed -lt .40 -and $Car.y -lt $Course.top.y+.18)
    }
}

function Add-ClimbCommand([string]$Path,[ValidateSet('start','left','right','ahead','coast','rollLeft','rollRight','stop')][string]$Command) {
    $codes=@{start='0';left='L';right='R';ahead='W';coast='0';rollLeft='A';rollRight='D';stop='X'}
    $mode=if ($Command -eq 'start') { [IO.FileMode]::CreateNew } else { [IO.FileMode]::Open }
    $file=[IO.FileStream]::new($Path,$mode,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    try {
        $file.Position=$file.Length
        $file.WriteByte([byte][char]$codes[$Command])
    } finally { $file.Dispose() }
}

# A truck can pass through zero speed as it starts rolling back off the bank.
# Both clients must see continuous rest before the other player tries E.
function Test-ClimbSettled($Window,$Pair,[string]$Driver,[uint32]$Truck,[long]$After) {
    $peer=if ($Driver -ceq 'Host') { $Pair.Guest } else { $Pair.Host }
    $remote=@($peer.cars | Where-Object id -eq $Truck)
    $now=[math]::Min([long]$Pair.Host.atMs,[long]$Pair.Guest.atMs)
    if ($now -le $After+450 -or $remote.Count -ne 1 -or $remote[0].throttle -ne 0 -or
        $null -eq $remote[0].steering -or [math]::Abs($remote[0].steering) -ge .05 -or
        $Pair.Host.mode -cne 'Driving' -or $Pair.Guest.mode -cne 'Driving' -or
        $Pair[$Driver].current -ne $Truck -or !(Test-FieldParked $Pair)) {
        $Window.Clear()
        return $false
    }
    if (!$Window.first -or $now-$Window.last -gt 500 -or $now -lt $Window.last -or
        !(Test-FieldStill $Window.first $Pair $Pair.Host.me) -or !(Test-FieldStill $Window.first $Pair $Pair.Guest.me)) {
        $Window.first=$Pair
        $Window.since=[math]::Max([long]$Pair.Host.atMs,[long]$Pair.Guest.atMs)
    }
    $Window.last=$now
    return $now-$Window.since -ge 1200
}

function Invoke-ClimbTruck([string]$Dir,$Initial,$Course,$Report) {
    $role=$Report.driver
    $id=$Initial[$role].current
    $base=$Initial[$role].cars | Where-Object id -eq $id
    $path="$Dir/$role.traverse.drive"
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $since=$last=$rate=$early=0
    $rolling=$false
    $previous=$null
    $entered=$false
    $lastContact=0
    Add-ClimbCommand $path start
    try {
        while ($timer.Elapsed.TotalSeconds -lt 52) {
            if ([IO.File]::Exists("$Dir/stop")) { throw 'Climb comparison interrupted.' }
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            $pair=Get-FieldPair $Dir
            if (!$pair -or $pair.Host.mode -cne 'Driving' -or $pair.Guest.mode -cne 'Driving' -or
                $pair[$role].current -ne $id -or $pair[$role].me -ne $Initial[$role].me -or
                $pair[$role].paused -ne $false -or $pair[$Report.walker].paused -ne $false -or
                !(Test-FieldStill $Initial $pair $Initial[$Report.walker].me)) { throw 'Unstable comparison pair.' }
            $v=$pair[$role]
            $car=@($v.cars | Where-Object id -eq $id)
            $real=@($pair.Host.cars | Where-Object id -eq $id)
            $copy=@($pair.Guest.cars | Where-Object id -eq $id)
            if ($car.Count -ne 1 -or $real.Count -ne 1 -or $copy.Count -ne 1 -or
                $real[0].kinematic -ne $false) { throw 'No physical comparison vehicle.' }
            # Fusion's lastConfirmedInput was neutral for the local host
            # during acceleration. Its peer received the confirmed controls.
            $remote=if ($role -ceq 'Host') { $copy[0] } else { $real[0] }
            if ($remote.owner -ne $v.me -or $remote.local -ne $false) { throw 'Lost driver input observer.' }
            $face=$car[0].stock.facing
            if ($v.atMs -gt $last) {
                if ($previous -and $v.atMs-$last -le 420) {
                    $yaw=[math]::Atan2($face.x*$previous.z-$face.z*$previous.x,$face.x*$previous.x+$face.z*$previous.z)
                    $rate=.35*$rate+.65*$yaw*1000/($v.atMs-$last)
                } else { $rate=0 }
                $previous=$face
            }
            $axle=Get-ClimbAxle $Course $car[0] $v.traversal
            $step=Get-ClimbDriveSample $Course $car[0] $remote $rate $axle $rolling
            if ($step.crossed) {
                $Report.truckClimb='CRESTED'
                throw 'The comparison truck also crested this slope.'
            }
            if ($step.along -gt 3+(Get-FieldDistanceM $Course.start $Course.top)) {
                throw 'The comparison truck missed the observed slope.'
            }
            if ($v.atMs -gt $last) {
                $rolling=$step.command -cin 'coast','rollLeft','rollRight'
                $step.atMs=$v.atMs
                Add-TraverseLog "$Dir/climb-drive.ndjson" ($step|ConvertTo-Json -Compress)
                if ($step.entered) { $entered=$true }
                if ($step.along -lt -3.15) { $entered=$false }
                $confirmed=$entered -and $axle.matched -and $axle.frame -gt $lastContact -and
                    $step.stopped -and (Get-RescueDistance $real[0] $copy[0]) -le .55
                if ($axle) { $lastContact=$axle.frame }
                if ($step.along -lt -3.15 -and $step.throttle -gt .55 -and $step.speed -lt .2) {
                    if (!$early) { $early=$v.atMs }
                    if ($v.atMs-$early -ge 3500) {
                        $Report.truckClimb='APPROACH_BLOCKED'
                        Save-RescueCheckpoint $Dir 'climb-early' $pair
                        throw 'The comparison truck stopped before reaching the walked bank.'
                    }
                } else { $early=0 }
                if ($v.atMs-$last -gt 450 -or !$confirmed) { $since=0 }
                if ($confirmed -and !$since) { $since=$v.atMs }
                $last=$v.atMs
                $Report.truckTravelM=[math]::Round((Get-FieldDistanceM $base $car[0]),2)
                $Report.stuckSeconds=if ($since) { ($last-$since)/1000.0 } else { 0 }
                if ($Report.stuckSeconds -ge 2 -and $Report.truckTravelM -gt 3) {
                    $Report.truckClimb='BLOCKED'
                    $Report.axleOffsetM=[math]::Round($axle.side,2)
                    $Report.axleAlongM=[math]::Round($axle.along,2)
                    $Report.truckPitchDeg=[math]::Round($step.pitch,1)
                    $Report.truckYawAlignment=[math]::Round($step.heading,3)
                    $Report.truckYawDeg=[math]::Round($step.yaw,2)
                    $Report.tyreGradeDeg=[math]::Round($axle.grade,2)
                    Save-RescueCheckpoint $Dir 'climb-truck' $pair
                    break
                }
            }
            Add-ClimbCommand $path $step.command
            Start-Sleep -Milliseconds 72
        }
    } finally {
        if ([IO.File]::Exists($path)) { Add-ClimbCommand $path stop }
    }
    if ($Report.truckClimb -cne 'BLOCKED') { throw 'No sustained truck stall on the walked line.' }
    $window=@{}
    $rest=Wait-FieldFact $Dir 'both trucks settled after the bank' { param($s)
        Test-ClimbSettled $window $s $role $id $last
    } -Timeout 16
    Save-RescueCheckpoint $Dir 'climb-parked' $rest
}

function Get-ClimbPickup($View,$Driver,$Feet) {
    $slots=@($View.picker.sockets | Where-Object {
        $_.owner -eq $Driver.me -and $_.truck -eq $Driver.current -and
        $_.index -eq $Feet.course.sourceSocket -and $_.generation -gt 0 -and
        $_.range -gt 0 -and (Test-RescuePoint $_.position) -and
        (Get-FieldDistanceM $_.position $Feet) -le 1.4
    })
    if ($slots.Count -ne 1) { throw 'No unique reachable source at the surveyed bank.' }
    return $slots[0]
}

function Get-ClimbHookLength($View,$Plan) {
    $h=$View.hook
    $slots=@($View.picker.sockets | Where-Object {
        $_.truck -eq $Plan.truck -and $_.generation -eq $Plan.generation -and $_.owner -eq $Plan.owner -and
        $_.index -eq $Plan.socket
    })
    if ($slots.Count -ne 1 -or $h.carrying -ne $true -or $View.picker.carrying -ne $true -or
        $h.truck -ne $Plan.truck -or $h.socket -ne $Plan.socket -or $h.generation -ne $Plan.generation -or
        $slots[0].range -ne $Plan.range -or $Plan.range -le 0 -or
        (Get-RescueDistance $slots[0].position $Plan.origin) -gt .28) { throw 'Lost the parked hook source.' }
    $length=Get-RescueDistance $slots[0].position $h.hand
    if ($length -gt $Plan.range -or $length -gt 10) { throw 'Carried ascent exceeded the source cable range.' }
    return $length
}

function Invoke-ClimbHook([string]$Dir,$Report,$Proof) {
    $walker=$Report.walker
    $driver=$Report.driver
    $file="$Dir/$walker.traverse"
    $start=Invoke-ControlExit $Dir $walker
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $proof.home=$start[$walker].view.truck
    $previous=0
    $plan=$null
    $seen=0
    $ascending=$false
    [IO.File]::WriteAllText("$file.hook","repeat after the comparison")
    while ($timer.Elapsed.TotalSeconds -lt 135) {
        if ([IO.File]::Exists("$Dir/stop")) { throw 'Hook climb interrupted.' }
        [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
        $pair=Get-FieldPair $Dir
        if ($pair -and (!(Test-FieldParked $pair) -or $pair[$walker].mode -cne 'Walking' -or
            $pair[$walker].view.first -ne $true -or $pair[$driver].current -ne $start[$driver].current -or
            $pair[$driver].mode -cne 'Driving' -or $pair[$walker].me -ne $start[$walker].me -or
            $pair[$walker].pid -ne $start[$walker].pid)) { throw 'Lost the parked hook climb pair.' }
        $v=if ($pair) { $pair[$walker] }
        $t=$v.traversal
        if (!$t.hookPass -or $v.atMs -le $previous) {
            if ($timer.Elapsed.TotalSeconds-$seen -gt 5) { throw 'Lost hook climb telemetry.' }
            Start-Sleep -Milliseconds 80
            continue
        }
        $seen=$timer.Elapsed.TotalSeconds
        $previous=$v.atMs
        Add-TraverseLog "$Dir/climb-hook.ndjson" ($t|ConvertTo-Json -Compress -Depth 6)
        if ($t.issue) { throw "Hook climb interrupted, $($t.issue)." }
        if ($t.stage -ceq 'Survey' -and !$t.course.ready) { continue }
        if (!(Test-RescuePoint $t) -or $t.owner -ne $v.me -or $t.truck -ne $Proof.home -or
            $t.poseError -gt .12 -or !$t.course.found) { throw 'Hook climb missing a supported approach.' }
        if ($t.stage -ceq 'Align' -and !$plan) {
            $socket=Get-ClimbPickup $v $pair[$driver] $t
            $plan=@{
                run=$v.run; people=@{Host=$pair.Host.me;Guest=$pair.Guest.me}
                pids=@{Host=$pair.Host.pid;Guest=$pair.Guest.pid}; driver=$driver; walker=$walker
                owner=$socket.owner; truck=$socket.truck; socket=$socket.index; generation=$socket.generation
                home=$Proof.home; range=$socket.range; origin=$socket.position
            }
            $take=Invoke-CarryUse -Dir $Dir -Plan $plan -Step Pickup
            if ($take.kind -cne 'TakeHook' -or !$take.textured) { throw 'No E pickup at the bank.' }
            $held=Wait-FieldFact $Dir 'replicated E pickup on the slope' { param($s)
                (Test-RescueWalker $s $plan $true) -and $s[$walker].traversal.carrying -eq $true
            }
            $Proof.pickup='PASS'
            $Proof.maxLengthM=Get-ClimbHookLength $held[$walker] $plan
            $Proof.rangeM=$plan.range
            Save-RescueCheckpoint $Dir 'climb-hook-start' $held
            $c=$t.course
            $null=Invoke-ViewAim $Dir $walker @(($c.top.x+$c.axis.x),($c.top.y+.8),($c.top.z+$c.axis.z))
            [IO.File]::WriteAllText("$file.ascend","ascend with the hook")
            $seen=$timer.Elapsed.TotalSeconds
        } elseif ($plan) {
            $length=Get-ClimbHookLength $v $plan
            $Proof.maxLengthM=[math]::Max($Proof.maxLengthM,$length)
            if (!$t.carrying -or $v.motion.carrying -ne $true) { throw 'Lost physical carry before crest.' }
            if ($t.stage -ceq 'Climb' -and $t.ahead -eq 1 -and $t.phase -ceq 'Scramble' -and
                $t.slope -gt 42 -and $t.speed -gt .1 -and $t.y -gt $t.course.start.y) {
                $ascending=$true
                $Proof.maxSlopeDeg=[math]::Max($Proof.maxSlopeDeg,$t.slope)
            }
            if ($t.stage -ceq 'Done') {
                if (!$ascending -or !$t.braced -or !(Test-TraverseRest $t) -or $t.elevation -lt .30 -or
                    (Get-FieldDistanceM $t $t.course.top) -gt .75 -or !(Test-RescueWalker $pair $plan $true)) {
                    throw 'No supported, replicated hook ascent.'
                }
                $Proof.riseM=[math]::Round($t.elevation,2)
                $Proof.maxSlopeDeg=[math]::Round($Proof.maxSlopeDeg,1)
                $Proof.maxLengthM=[math]::Round($Proof.maxLengthM,2)
                Save-RescueCheckpoint $Dir 'climb-hook-crest' $pair
                Send-FieldAction $Dir $walker drop
                $null=Wait-FieldFact $Dir 'X cancel on the crest' { param($s)
                    (Test-RescueWalker $s $plan $false) -and $s[$walker].hook.carrying -eq $false -and
                    (Get-RescueCar $s[$walker] $plan).stock.cable.attached -eq $false
                }
                Reset-ControlDriver $Dir $walker $Proof.home
                $Proof.cancel='PASS'
                $Proof.status='PASS'
                return
            }
        }
        Start-Sleep -Milliseconds 80
    }
    throw 'Carried ascent timed out.'
}

function Invoke-CrewClimbTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,[int]$DistanceM,[switch]$HookClimb) {
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $file="$Dir/$walker.traverse"
    $r=[ordered]@{status='UNRUN';driver=$Driver;walker=$walker;targetM=$DistanceM;trial='Climb'
        kind=''; slopeDeg=0; riseM=0; accepted='UNRUN'; rejected='UNRUN'; truckClimb='UNRUN'
        truckTravelM=0; stuckSeconds=0; returned='UNRUN'; elapsedS=0}
    $pair=$course=$null
    $aligned=$ascending=$descending=$walking=$false
    $last=0
    $timer=[Diagnostics.Stopwatch]::StartNew()
    try {
        $start=Invoke-ControlExit $Dir $walker
        $score=New-TraverseScore $start $Driver $DistanceM
        [IO.File]::WriteAllText("$Dir/traverse-climb",$Driver)
        [IO.File]::WriteAllText("$file.tmp","$DistanceM")
        [IO.File]::Move("$file.tmp",$file)
        $seen=$timer.Elapsed.TotalSeconds
        while ($timer.Elapsed.TotalSeconds -lt 195) {
            if ([IO.File]::Exists("$Dir/stop")) { throw 'Climbing trial interrupted.' }
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            $pair=Get-FieldPair $Dir
            if (!$pair) {
                if ($timer.Elapsed.TotalSeconds-$seen -gt 2) { throw 'Lost paired controls on the bank.' }
                Start-Sleep -Milliseconds 65
                continue
            }
            $seen=$timer.Elapsed.TotalSeconds
            $v=$pair[$walker]
            $t=$v.traversal
            if ($v.mode -cne 'Walking' -or $v.view.first -ne $true -or $v.paused -ne $false -or
                $pair[$Driver].mode -cne 'Driving' -or !(Test-FieldParked $pair) -or
                $v.me -ne $start[$walker].me -or $v.pid -ne $start[$walker].pid) { throw 'Unexpected recovery during climb.' }
            if (!$t -and $timer.Elapsed.TotalSeconds -gt 10) { throw 'Missing climb telemetry.' }
            if ($t -and $v.atMs -gt $last) {
                if (!(Test-RescuePoint $t) -or $t.owner -ne $v.me -or $t.truck -ne $score.home.id -or
                    $t.poseError -gt .12 -or !$t.course) { throw 'No valid climb capsule.' }
                $local=Get-ControlHip $v $v.me
                $peer=Get-ControlHip $pair[$Driver] $v.me
                if ((Get-RescueDistance $local $peer) -gt 3) { throw 'The peer lost the climbing walker.' }
                $last=$v.atMs
                Add-TraverseLog "$Dir/climb.ndjson" ($t|ConvertTo-Json -Compress -Depth 6)
                if (!$course -and $t.course.ready) {
                    $course=$t.course
                    Save-RescueCheckpoint $Dir 'climb-survey' $course
                    if (!$course.found) { throw 'No supported route found in the loaded cabin terrain.' }
                    $r.kind=$course.kind
                    $r.slopeDeg=[math]::Round($course.slope,1)
                    # A refused real, measured rock probe is distinct from a
                    # physical vehicle attempt or a walk into a synthetic wall.
                    if ($course.blocked -gt 0 -and $course.wallRise -gt 1.1) {
                        $r.rejected='PASS'
                        $r.rejectedRiseM=[math]::Round($course.wallRise,2)
                    }
                }
                if ($t.issue) { throw "Climb interrupted, $($t.issue)." }
                if ($t.stage -ceq 'Align' -and !$aligned) {
                    $aim=@(($course.top.x+$course.axis.x),($course.top.y+.8),($course.top.z+$course.axis.z))
                    $null=Invoke-ViewAim $Dir $walker $aim
                    [IO.File]::WriteAllText("$file.resume","climb")
                    $aligned=$true
                }
                if ($t.stage -ceq 'Approach' -and $t.speed -gt .2 -and ($t.ahead -ne 0 -or $t.right -ne 0)) { $walking=$true }
                if ($t.stage -ceq 'Climb' -and $t.ahead -gt 0 -and
                    (($course.kind -ceq 'Bank' -and $t.phase -ceq 'Scramble' -and $t.slope -gt 42) -or
                    ($course.kind -ceq 'Ledge' -and $t.phase -ceq 'Mantle' -and $t.progress -gt .02))) { $ascending=$true }
                if ($t.stage -ceq 'Crest' -and $r.accepted -ne 'PASS' -and $ascending -and $walking -and $aligned -and
                    $t.braced -eq $true -and (Test-TraverseRest $t) -and $t.elevation -gt .30 -and
                    (Get-FieldDistanceM $t $course.top) -lt .75 -and (Get-RescueDistance $local $peer) -lt .35) {
                    $r.accepted='PASS'
                    $r.riseM=[math]::Round($t.elevation,2)
                    Save-RescueCheckpoint $Dir 'climb-crest' $pair
                }
                if ($t.stage -ceq 'Descend' -and $t.ahead -lt 0) { $descending=$true }
                if ($t.stage -ceq 'Done') {
                    if ($r.accepted -cne 'PASS' -or !$descending -or !(Test-TraverseRest $t) -or
                        (Get-FieldDistanceM $t $start[$walker].motion) -gt 1.8 -or
                        (Get-RescueDistance $local $peer) -gt .35) { throw 'Incomplete ascent, descent or walk home.' }
                    $r.returned='PASS'
                    Save-RescueCheckpoint $Dir 'climb-home' $pair
                    break
                }
            }
            Start-Sleep -Milliseconds 80
        }
        if ($r.returned -cne 'PASS') { throw 'Climb route timed out.' }
        Reset-ControlDriver $Dir $walker $score.home.id
        $initial=Wait-FieldFact $Dir 'two parked drivers for climb comparison' { param($s)
            $s.Host.mode -ceq 'Driving' -and $s.Guest.mode -ceq 'Driving' -and (Test-FieldParked $s)
        }
        Invoke-ClimbTruck $Dir $initial $course $r
        if ($r.rejected -cne 'PASS') { throw 'No naturally high wall was probed.' }
        if ($HookClimb) {
            # Preserve the completed empty-handed comparison independently.
            # A failed optional repeat still fails the requested full run.
            $primary=[ordered]@{}
            foreach ($name in $r.Keys) { $primary[$name]=$r[$name] }
            $primary.status='PASS'
            $primary.elapsedS=[int]$timer.Elapsed.TotalSeconds
            Save-RescueCheckpoint $Dir 'climb-unladen' $primary
            $r.hookClimb=[ordered]@{status='UNRUN';pickup='UNRUN';cancel='UNRUN';maxSlopeDeg=0.0}
            Invoke-ClimbHook $Dir $r $r.hookClimb
        }
        $r.elapsedS=[int]$timer.Elapsed.TotalSeconds
        $r.status='PASS'
        return $r
    } catch {
        $issue=$_.Exception.Message
        try { $fresh=Get-FieldPair $Dir; if ($fresh) { $pair=$fresh } } catch {}
        Save-RescueCheckpoint $Dir 'climb-error' @{issue=$issue;summary=$r;course=$course;pair=$pair}
        throw
    } finally {
        if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
    }
}
