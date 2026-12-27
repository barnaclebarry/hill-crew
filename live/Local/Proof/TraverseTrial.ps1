#Requires -Version 7.2
# Dot-source after Monitor, Exercise, Rescue and Controls. This is a supervised
# signed-in field fixture. A replay never emits any input or starts a game.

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
            checks=0; turns=0; waits=0; lastWait=''; lastBlock=''; rejected=0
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
    foreach ($name in 'turns','waits','lastWait','rejected','lastBlock','uphillM','maxSlope') { $r[$name]=$t[$name] }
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
                if (!$Score.pause) { $Score.pause=$Pair }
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

function Set-TraverseDriveResult($Score,$Pair) {
    $r=$Score.report
    if (!$Score.pause -or !$Score.driveStart -or $Score.phase -cne 'Rest') { throw 'Missing settled distance observation.' }
    $min=[double]::PositiveInfinity
    foreach ($side in 'Host','Guest') {
        $start=$Score.driveStart[$side]
        $v=$Pair[$side]
        $who=$Score.initial[$r.walker].me
        $truck=$Score.initial[$r.driver].current
        $before=@($start.cars | Where-Object id -eq $truck)
        $after=@($v.cars | Where-Object id -eq $truck)
        $person=Get-ControlHip $start $who
        $now=Get-ControlHip $v $who
        if ($before.Count -ne 1 -or $after.Count -ne 1 -or (Get-RescueDistance $person $now) -gt .25 -or
            (Get-FieldDistanceM $after[0] $now) -le (Get-FieldDistanceM $before[0] $person)+.02) {
            throw 'Other truck did not move away independently.'
        }
        $min=[math]::Min($min,(Get-FieldDistanceM $before[0] $after[0]))
    }
    if ($min -lt 1.5 -or !(Test-TraverseRest $Pair[$r.walker].traversal)) {
        throw 'Moving-truck displacement or stationary footing unconfirmed.'
    }
    $r.driveAwayM=[math]::Round($min,2)
    $r.stationary='PASS'
}

function Invoke-CrewTraverseTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,
        [ValidateSet(50,65,250,1000)][int]$DistanceM=50,[switch]$Climb,[switch]$MotorRange) {
    if ($MotorRange -and ($DistanceM -ne 65 -or $Climb)) { throw 'Test the operator range on a separate 65 m walk.' }
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $file="$Dir/$walker.traverse"
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/traverse").Trim() -cne $Driver -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop") -or [IO.File]::Exists($file) -or [IO.File]::Exists("$file.resume")) {
        throw 'A fresh supervised traversal is required.'
    }
    if ($Climb) { return Invoke-CrewClimbTrial $Dir $Driver $DistanceM }
    $score=$pair=$motor=$null
    $time=[Diagnostics.Stopwatch]::StartNew()
    $stage='exit'
    try {
        $start=Invoke-ControlExit $Dir $walker
        if ($MotorRange) {
            $motor=Start-MotorRange $Dir $walker $Driver
            $start=$motor.initial
        }
        $score=New-TraverseScore $start $Driver $DistanceM
        $r=$score.report
        Save-RescueCheckpoint $Dir 'traverse-start' $start
        [IO.File]::WriteAllText("$file.tmp","$DistanceM")
        [IO.File]::Move("$file.tmp",$file)
        $stage='walk'
        $seen=$time.Elapsed.TotalSeconds
        $drove=$false
        $path="$Dir/traverse.ndjson"
        while ($time.Elapsed.TotalSeconds -lt [math]::Min(730,95+$DistanceM*.65)) {
            if ([IO.File]::Exists("$Dir/stop")) { throw 'Traversal stopped.' }
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            $pair=Get-FieldPair $Dir
            if ($pair) {
                $v=$pair[$walker]
                if ($score.previous.atMs -ne $v.atMs) {
                    $line=@{ms=$v.atMs; mode=$v.mode; peer=(Get-FieldPerson $pair[$Driver] $v.me); body=$v.traversal}
                    [IO.File]::AppendAllText($path,($line | ConvertTo-Json -Compress -Depth 4)+[Environment]::NewLine)
                    Add-TraverseSample $score $pair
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
                    $sent=$time.Elapsed.TotalSeconds
                } elseif ($drove -and $r.stationary -cne 'PASS' -and $time.Elapsed.TotalSeconds-$sent -gt .65 -and
                        (Test-FieldParked $pair)) {
                    Set-TraverseDriveResult $score $pair
                    Save-RescueCheckpoint $Dir 'traverse-still' $pair
                    [IO.File]::WriteAllText("$file.resume","return on foot")
                    $stage='walk back'
                }
                if ($score.phase -ceq 'Done') { break }
            }
            if ($time.Elapsed.TotalSeconds-$seen -gt 5) { throw 'Lost paired traversal telemetry.' }
            Start-Sleep -Milliseconds 85
        }
        if ($score.phase -cne 'Done') { throw 'Distance route did not complete in time.' }
        Save-RescueCheckpoint $Dir 'traverse-home' $pair
        if ($motor) { $r.motorBoundary=Complete-MotorRange $motor $pair }
        $stage='deliberate recovery'
        Reset-ControlDriver $Dir $walker $score.home.id
        $r.returnReason='Ctrl+Home after arrival'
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
        if ($motor) { Stop-MotorRange $motor }
    }
}
