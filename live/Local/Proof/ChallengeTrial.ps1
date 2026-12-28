#Requires -Version 7.2
<#
Supervised challenge observation, one marker per closed run. Use the protected
lane's .trail recording option. Follow the in-game route to the challenge start,
drive the truck through the trigger and accept the game's own prompt if offered.
Never invoke the mission, move a checkpoint or set a completion flag from tests.

1. First record an unmodified solo driver. Note Reached, Started, active
   waypoint, checkpoint events, last waypoint and Completed or Abandoned.
   A recording of an unrelated activity cannot substitute for this drive.
2. Repeat on the same route with the passenger already aboard before the
   trigger. Stay aboard. Compare the occupied truck, trail ID, driver attempt,
   waypoint, elapsed observation time and one terminal notice on that client.
   Reverse roles on a fresh trip. Separately use the game's abandon and retry
   actions, and board after start to check spectator-only progress.
3. Dot-source this file. Read-ChallengeTrial -Dir <closed run> -Solo returns
   the numeric trail ID. Supply -Driver Host -Trail <id> on the paired run.
   Use -Outcome Abandon for a failed leg, -Restart after a native abandonment
   and second start. Repeated/crossed attempts are deliberately refused.
   For the narrower start and first checkpoint check, use -Checkpoint
   instead of a terminal outcome. This does not report a completed trail.
4. -SessionFinish also requires observed passenger continuity and exactly
   one session finish after the driver's real checkpoint and finish calls.
   On the full route, stay aboard through the five-second finish notice.
   The observer checks HUD label draws and the retained session count.
   This counter belongs to Hill Crew and resets on session change.
5. To test permanent credit separately, use two different eligible signed-in
   profiles and the same build. Record each profile's challenge status in
   game, ride the complete route, then exit through the game, reload each
   profile independently and revisit that objective and its completion count.
   Compare with the solo path and a leave/rejoin control. A read-only test
   profile, two windows on one account or a displayed notice cannot prove
   persistence. This reader never marks passenger credit verified.
#>
. "$PSScriptRoot/TrailProgress.ps1"

function Read-ChallengeTrial {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Dir,
        [ValidateSet('Host','Guest')][string]$Driver='Host',
        [uint32]$Trail,
        [ValidateSet('Finish','Abandon')][string]$Outcome='Finish',
        [switch]$Solo,[switch]$Restart,[switch]$Checkpoint,[switch]$SessionFinish
    )
    if ($SessionFinish -and ($Solo -or $Checkpoint -or $Outcome -cne 'Finish')) {
        throw 'Session finishes require paired terminal observations.'
    }
    $id=Split-Path -Leaf $Dir
    if ($id -cnotmatch '^[a-f0-9]{32}$' -or ![IO.File]::Exists("$Dir/stop") -or
        ![IO.File]::Exists("$Dir/after.json")) { throw 'Use a named closed field run.' }
    $after=Get-Content -LiteralPath "$Dir/after.json" -Raw | ConvertFrom-Json
    $mode=[IO.File]::ReadAllText("$Dir/mode.txt").Trim()
    if ($after.armed -isnot [bool] -or $after.armed -or
        ($Solo -and ($Driver -cne 'Host' -or $mode -cne 'Stock')) -or
        (!$Solo -and (!$Trail -or $mode -cnotin 'Controls','Live'))) { throw 'Missing disarmed challenge route or reference ID.' }
    $rider=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $events=@{}
    $processes=@()
    foreach ($side in @($Driver; if (!$Solo) { $rider })) {
        $seq=0
        $previous=0
        $rows=@(foreach ($line in [IO.File]::ReadAllLines("$Dir/$side.trail.ndjson")) {
            $row=ConvertFrom-Json -InputObject $line -ErrorAction Stop
            if (!$seq) { $process=$row.pid }
            if ($row.run -cne $id -or $row.role -cne $side -or $row.pid -isnot [long] -or
                $row.pid -le 0 -or $row.pid -ne $process -or $row.sequence -isnot [long] -or
                $row.sequence -ne (++$seq) -or $seq -ge 512 -or $row.atMs -isnot [long] -or
                $row.atMs -lt $previous -or $row.action -cnotin 'watch','panel','source','reached','reset',
                'activate','checkpoint','start','finish','objective','abandon') { throw "Incomplete $side trail recording." }
            $previous=$row.atMs
            $row
        })
        if (!$seq -or $rows[0].action -cne 'watch' -or $process -in $processes) { throw "Missing independent $side observer." }
        $events[$side]=$rows
        $processes+=$process
    }
    if ($Checkpoint) {
        if ($Solo -or $Restart -or $PSBoundParameters.ContainsKey('Outcome')) {
            throw 'The paired checkpoint reader is separate from terminal and retry checks.'
        }
        return Measure-TrailCheckpoint $events $Driver $Trail
    }
    $stock=@($events[$Driver] | Where-Object action -CIn 'start','abandon','finish')
    $want=if ($Restart) { "start,abandon,start,$($Outcome.ToLowerInvariant())" } else { "start,$($Outcome.ToLowerInvariant())" }
    if (($stock.action -join ',') -cne $want) { throw 'No exact stock outcome for this attempt.' }
    if (!$Trail) { $Trail=$stock[-2].data.trail }
    if (!$Trail -or @($stock | Where-Object { $_.data.trail -isnot [long] -or $_.data.trail -ne $Trail -or
        $_.me -ne $stock[-1].me -or $_.data.initialized -isnot [bool] -or !$_.data.initialized }).Count -or
        !@($events[$Driver] | Where-Object { $_.action -ceq 'reached' -and $_.data.trail -eq $Trail }).Count) {
        throw 'Missing truck trigger or native identity.'
    }
    $checks=@($events[$Driver] | Where-Object { $_.action -ceq 'checkpoint' -and $_.data.trail -eq $Trail -and
        $_.sequence -gt $stock[-2].sequence -and $_.sequence -lt $stock[-1].sequence })
    if ($Outcome -ceq 'Finish' -and !$checks.Count) { throw 'No native checkpoint on the completed leg.' }
    $result=[ordered]@{trail=$Trail; outcome=$Outcome; checkpoints=$checks.Count; passengerNotices=0; credit='UNVERIFIED'}
    if ($Solo) { return [pscustomobject]$result }
    $source=@($events[$Driver] | Where-Object action -CEQ 'source')
    $start=if ($Restart) { 'Restart' } else { 'Start' }
    $steps=@($source | Where-Object { $_.data.step -cne 'Waypoint' })
    if (($steps.data.step -join ',') -cne $(if ($Restart) { "Start,Abandon,Restart,$Outcome" } else { "Start,$Outcome" }) -or
        $steps[-2].data.step -cne $start -or ($Restart -and $steps[-2].data.attempt -eq $steps[0].data.attempt)) {
        throw 'Driver did not relay this exact stock attempt.'
    }
    $attempt=$steps[-2].data.attempt
    $source=@($source | Where-Object { $_.data.attempt -eq $attempt })
    $panels=@($events[$rider] | Where-Object { $_.action -ceq 'panel' -and $_.data.notice.attempt -eq $attempt -and
        $_.data.notice.step -cne 'Progress' })
    if ($panels.Count -ne $source.Count -or ($Outcome -ceq 'Finish' -and $source.Count -lt 3)) {
        throw 'Missing or repeated passenger notification.'
    }
    $first=$source[0].data
    $prior=0
    foreach ($i in 0..($source.Count-1)) {
        $a=$source[$i].data
        $p=$panels[$i].data
        foreach ($key in 'trail','driver','truck','generation','attempt','index','count','elapsedMs') {
            if ($a.$key -isnot [long] -or $p.notice.$key -isnot [long] -or $a.$key -ne $p.notice.$key) {
                throw "Passenger notice differs on $key."
            }
        }
        if ($a.trail -ne $Trail -or $a.attempt -le 0 -or $a.driver -le 0 -or $a.driver -ne $stock[-1].me -or
            $a.driver -ne $source[$i].me -or $a.truck -le 0 -or $a.truck -ne $first.truck -or
            $a.generation -le 0 -or $a.generation -ne $first.generation -or $a.count -ne $stock[-2].data.count -or
            $a.index -lt 0 -or $a.index -gt $a.count -or $a.elapsedMs -lt 0 -or
            ($i -and ($a.index -lt $source[$i-1].data.index -or $a.elapsedMs -lt $source[$i-1].data.elapsedMs)) -or
            $a.step -cne $p.notice.step -or $panels[$i].me -le 0 -or $panels[$i].me -eq $a.driver -or
            $panels[$i].me -ne $panels[0].me -or $p.seat -le 0 -or $p.mode -cne 'Riding' -or
            $p.sequence -isnot [long] -or $p.sequence -le $prior -or $p.truck -ne $a.truck -or
            $p.generation -ne $a.generation -or $p.snapshot -isnot [bool] -or $p.snapshot) {
            throw 'Wrong seated passenger, stale data or changed driver attempt.'
        }
        foreach ($key in 'watching','member','caption') {
            if ($p.$key -isnot [bool] -or !$p.$key) { throw "Missing passenger $key." }
        }
        $prior=$p.sequence
    }
    $result.passengerNotices=$panels.Count
    $result.elapsedMs=$source[-1].data.elapsedMs
    if ($SessionFinish) {
        $complete=[IO.File]::Exists("$Dir/trailfinish")
        if ($complete -and [IO.File]::ReadAllText("$Dir/trailfinish") -cne $Driver) {
            throw 'Completed route belongs to another driver.'
        }
        $result.session=Measure-PassengerFinish $source $panels $checks $stock[-1] $events[$rider] -FullCourse:$complete
    }
    [pscustomobject]$result
}

function Measure-PassengerFinish($Source,$Panels,$Checks,$Finish,$RiderEvents,[switch]$FullCourse) {
    # Called only after the closed-run reader has paired every driver
    # notification to the passenger and checked the exact native attempts.
    $first=$Panels[0].data
    $last=$Panels[-1].data
    $before=$first.session
    $r=$last.session
    $driver=$Source[0].data
    $me=$Panels[0].me
    if ($first.notice.step -cnotin 'Start','Restart' -or $driver.elapsedMs -ne 0 -or
        $last.notice.step -cne 'Finish' -or $last.notice.elapsedMs -le 0 -or $last.notice.index -le $driver.index -or
        $Finish.me -ne $driver.driver -or $Finish.data.trail -ne $driver.trail -or
        $Finish.data.count -ne $driver.count -or [math]::Abs($Finish.atMs-$Source[-1].atMs) -gt 2000 -or
        !(Test-TrailUInt $first.seat) -or $first.seat -gt 3 -or !(Test-TrailUInt $before.home) -or
        $before.home -eq $driver.truck -or !(Test-TrailUInt $before.generation) -or
        !(Test-TrailUInt $before.count $true) -or $r.player -ne $me -or $r.seat -ne $first.seat -or
        !(Test-TrailUInt $r.origin) -or $r.origin -ne $first.sequence -or
        !(Test-TrailUInt $r.checkpoint) -or $r.checkpoint -ne $Panels[-2].data.sequence -or
        !(Test-TrailUInt $r.finish) -or $r.finish -ne $last.sequence -or
        $Panels[-2].data.notice.step -cne 'Waypoint' -or $r.updates -lt $Panels.Count) {
        throw 'Unmatched session-only terminal identity.'
    }
    $matched=$lastCheck=0
    # Each interior leg needs its own checkpoint. If activating the
    # first target at the start also generated a notice, that earlier
    # update must never compensate for a missing crossing on the drive.
    $firstDriven=1
    if ($FullCourse -and $Source.Count -gt $driver.count) {
        $firstDriven+=$Source.Count-$driver.count
    }
    $updates=$gap=0
    foreach ($i in 0..($Panels.Count-1)) {
        $p=$Panels[$i].data
        $s=$p.session
        $n=$Source[$i]
        $done=$i -eq $Panels.Count-1
        if ($p.seat -ne $first.seat -or $s.home -ne $before.home -or $s.generation -ne $before.generation -or
            $s.first -ne $first.sequence -or $s.counted -isnot [bool] -or $s.counted -ne $done -or
            !(Test-TrailUInt $s.count $true) -or $s.count -ne $before.count+[int]$done -or
            !(Test-TrailUInt $s.updates) -or $s.updates -le $updates -or !(Test-TrailUInt $s.peakGapMs $true) -or
            $s.peakGapMs -lt $gap -or $s.peakGapMs -gt 3500 -or [math]::Abs($Panels[$i].atMs-$n.atMs) -gt 2000) {
            throw 'Interrupted passenger session or duplicate finish.'
        }
        $updates=$s.updates;$gap=$s.peakGapMs
        if ($i -ge $firstDriven -and !$done -and $n.data.step -ceq 'Waypoint' -and $n.data.index -gt $Source[$i-1].data.index) {
            # The native callback can precede the active-index update. A
            # given checkpoint can substantiate only one later activation.
            $check=$Checks | Where-Object { $_.sequence -gt $lastCheck -and
                (!$FullCourse -or ($_.tick -gt $Source[$i-1].tick -and $_.atMs -gt $Source[$i-1].atMs)) -and
                $_.me -eq $driver.driver -and $_.data.trail -eq $driver.trail -and
                $_.data.initialized -is [bool] -and $_.data.initialized -and $_.data.count -eq $driver.count -and
                [math]::Abs($_.atMs-$n.atMs) -le 2000 } | Select-Object -First 1
            if ($check) { $matched++; $lastCheck=$check.sequence }
        }
    }
    if ($FullCourse -and ($driver.count -lt 3 -or $matched -lt $driver.count-2 -or
        $last.notice.index -lt $driver.count-1)) { throw 'Missing an independent stock checkpoint for a leg.' }
    if (!$matched -or @($RiderEvents | Where-Object {
        $_.sequence -ge $Panels[0].sequence -and $_.sequence -le $Panels[-1].sequence -and
        ($_.action -ceq 'source' -or ($_.action -ceq 'panel' -and
            ($_.me -ne $me -or $_.data.seat -ne $first.seat -or $_.data.mode -cne 'Riding' -or
             $_.data.member -ne $true -or $_.data.notice.attempt -ne $driver.attempt)))
    }).Count) { throw 'No uninterrupted, independent ride through a native checkpoint.' }
    $result=[ordered]@{status='PASS';scope='Hill Crew session only';seat=$first.seat;player=$me
        before=$before.count;after=$r.count;updates=$updates;maxGapMs=$gap;matchedCheckpoints=$matched}
    if ($FullCourse) {
        $expiry=$RiderEvents | Where-Object { $_.action -ceq 'panel' -and $_.sequence -gt $Panels[-1].sequence } |
            Select-Object -First 1
        if (!$expiry -or $expiry.me -ne $me -or $expiry.tick -le $Panels[-1].tick -or
            $expiry.atMs-$Panels[-1].atMs -lt 3500 -or $expiry.atMs-$Panels[-1].atMs -gt 6500 -or
            !(Test-TrailRetention $last $expiry.data)) {throw 'Missing sustained passenger banner or retained count.'}
        $result.banner=$expiry.data.session.banner
    }
    return $result
}
