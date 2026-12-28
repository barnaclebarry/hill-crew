#Requires -Version 7.2
# Strictly observational. A streamed start circle is only a candidate.
# An entered trail or mirrored checkpoint never confers a profile reward.
function Test-TrailUInt($Value,[bool]$Zero=$false) {
    (($Value -is [int] -or $Value -is [long]) -and $Value -le [uint32]::MaxValue -and
        ($Value -gt 0 -or ($Zero -and $Value -eq 0)))
}
function Test-TrailNumber($Value) {
    (($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [float]) -and [double]::IsFinite($Value))
}

# The session counter must survive expiry of the five-second notification.
# Each paint is a distinct crew update whose matching GUI label returned.
function Test-TrailRetention($Finish,$After) {
    $s=$After.session
    $b=$s.banner
    $Finish.notice.step -ceq 'Finish' -and $Finish.session.counted -is [bool] -and $Finish.session.counted -and
        $After.mode -ceq 'Riding' -and $After.watching -is [bool] -and $After.watching -and
        $After.truck -eq $Finish.truck -and $After.generation -eq $Finish.generation -and $After.seat -eq $Finish.seat -and
        $null -eq $After.notice -and $After.caption -is [bool] -and !$After.caption -and
        $s.counted -is [bool] -and !$s.counted -and (Test-TrailUInt $s.count) -and $s.count -eq $Finish.session.count -and
        $s.home -eq $Finish.session.home -and $s.generation -eq $Finish.session.generation -and
        $b.retained -is [bool] -and $b.retained -and (Test-TrailUInt $b.sequence) -and $b.sequence -eq $Finish.sequence -and
        (Test-TrailUInt $b.paints) -and $b.paints -ge 20 -and (Test-TrailUInt $b.ms) -and $b.ms -ge 3500 -and
        $b.ms -le 5000 -and (Test-TrailUInt $b.maxGapMs) -and $b.maxGapMs -le 500 -and
        ($b.paints-1)*$b.maxGapMs -ge $b.ms
}
function Get-TrailGap($A,$B) {
    foreach ($p in $A,$B) {
        foreach ($axis in 'x','y','z') {
            if (!(Test-TrailNumber $p.$axis)) {throw 'Invalid trail point.'}
        }
    }
    [math]::Sqrt(($A.x-$B.x)*($A.x-$B.x)+($A.y-$B.y)*($A.y-$B.y)+($A.z-$B.z)*($A.z-$B.z))
}

function Get-PairedTrailCourse($Pair,[ValidateSet('Host','Guest')][string]$Driver) {
    $other=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $a=$Pair[$Driver];$b=$Pair[$other]
    $id=$a.trail.survey.nearest
    if (!(Test-TrailUInt $id) -or $a.run -cnotmatch '^[a-f0-9]{32}$' -or $a.run -cne $b.run -or
        $a.pid -eq $b.pid -or $a.me -eq $b.me -or $a.mode -cne 'Driving' -or $a.trail.seat -ne 0 -or
        $a.current -ne $a.trail.truck -or !(Test-TrailUInt $a.current) -or !(Test-TrailUInt $a.trail.generation)) {
        throw 'Missing an initialized driver and paired trail survey.'
    }
    $targets=@{}
    foreach ($side in $Driver,$other) {
        $v=$Pair[$side]
        $rows=@($v.trail.survey.entries | Where-Object trail -EQ $id)
        if ($rows.Count -ne 1 -or $v.trail.watching -ne $true -or !$v.both -or !$v.crew -or
            $v.area -cne 'R1A1_Valley' -or !(Test-TrailUInt $v.me)) {throw 'Missing a matched trail in both games.'}
        $target=$rows[0]
        foreach ($field in 'initialized','enabled','trigger','live','ready') {
            if ($target.$field -isnot [bool] -or !$target.$field) {throw 'A start gate is not active.'}
        }
        if (!(Test-TrailUInt $target.trail) -or !(Test-TrailUInt $target.count) -or $target.count -gt 4096 -or
            !(Test-TrailNumber $target.radius) -or !($target.radius -gt 0) -or $target.route.Count -lt 1 -or
            $target.active -isnot [bool] -or $target.active -or $target.inside -isnot [bool] -or $target.inside) {
            throw 'Invalid start geometry, count or existing activity.'
        }
        $targets[$side]=$target
    }
    $goal=$targets[$Driver]
    $peer=$targets[$other]
    if ($peer.count -ne $goal.count -or [math]::Abs($peer.radius-$goal.radius) -gt .05 -or
        (Get-TrailGap $goal.gate $peer.gate) -gt .25 -or (Get-TrailGap $goal.route[0] $peer.route[0]) -gt .25) {
        throw 'Different stock challenge geometry on the two clients.'
    }
    [ordered]@{driver=$Driver;other=$other;trail=$id;truck=$a.current;generation=$a.trail.generation
        gate=$goal.gate;radius=$goal.radius;count=$goal.count;waypoints=$goal.route;
        gap=$goal.gap;forward=$goal.forward;right=$goal.right;line=$a.trail.survey.line;credit='UNVERIFIED'}
}

# The installed challenge advances its own moving trigger. Its postfixed
# OnReached follows ActivateWaypoint in the same tick, while the truck is
# still inside the prior marker. Use one evidence source per drive. Never
# fill a missed trigger with a generic event, UI update or the starting gate.
function Get-TrailCheckpoints($Rows,$Start,$EndSequence) {
    $during=@($Rows | Where-Object { $_.sequence -gt $Start.sequence -and $_.sequence -lt $EndSequence })
    $contacts=@($during | Where-Object { $null -ne $_.data.crossing })
    if (!$contacts.Count) {
        return $during | Where-Object { $_.action -ceq 'checkpoint' -and $_.data.trail -eq $Start.data.trail }
    }
    $leg=0
    foreach ($row in $contacts) {
        $leg++
        $body=$row.data.crossing
        $a=$Rows[$row.sequence-2]
        $prior=$during | Where-Object { $_.action -ceq 'source' -and $_.sequence -lt $a.sequence } | Select-Object -Last 1
        $after=$during | Where-Object { $_.action -ceq 'source' -and $_.sequence -gt $row.sequence } | Select-Object -First 1
        if ($row.action -cne 'reached' -or $a.action -cne 'activate' -or $a.sequence+1 -ne $row.sequence -or
            $a.tick -ne $row.tick -or $a.tick -le $Start.tick -or $row.atMs -lt $a.atMs -or
            !(Test-TrailUInt $body.leg) -or $body.leg -ne $leg -or $leg -ge $Start.data.count-1 -or
            !(Test-TrailUInt $body.attempt) -or !(Test-TrailNumber $body.radius) -or
            $body.radius -lt 1 -or $body.radius -gt 8 -or !(Test-TrailNumber $body.gap) -or
            $body.gap -lt 0 -or $body.gap -gt $body.radius+3 -or !(Test-TrailNumber $body.previous) -or
            $body.previous -le $body.radius+3 -or !$prior -or !$after -or $prior.tick -ge $row.tick -or
            $after.tick -lt $row.tick -or $after.atMs -lt $row.atMs -or $after.atMs-$row.atMs -gt 2000 -or
            $prior.data.index -ne $leg+1 -or $after.data.index -ne $leg+2) {
            throw 'Missing independent activation, physical contact or advancing target.'
        }
        foreach ($event in $a,$row) {
            $t=$event.data
            if ($event.me -ne $Start.me -or $event.pid -ne $Start.pid -or $t.trail -ne $Start.data.trail -or
                $t.count -ne $Start.data.count -or !(Test-TrailUInt $t.index0) -or $t.index0 -ne $leg+1 -or
                !(Test-TrailUInt $t.overlap) -or $t.initialized -isnot [bool] -or !$t.initialized -or
                $t.active -isnot [bool] -or !$t.active -or $t.inside -isnot [bool] -or !$t.inside -or
                $t.objectiveActive -isnot [bool] -or !$t.objectiveActive) {throw 'Invalid stock trail trigger.'}
        }
        foreach ($signal in $prior,$after) {
            $n=$signal.data
            if ($n.step -cne 'Waypoint' -or $n.attempt -ne $body.attempt -or $n.trail -ne $Start.data.trail -or
                $n.count -ne $Start.data.count -or $n.driver -ne $Start.me -or $n.truck -ne $prior.data.truck -or
                $n.generation -ne $prior.data.generation) {throw 'Changed vehicle or attempt at physical checkpoint.'}
        }
    }
    $contacts
}

function Measure-TrailCheckpoint($Events,[ValidateSet('Host','Guest')][string]$Driver,[uint32]$Trail) {
    $rider=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $native=$Events[$Driver]
    $both=$Events[$rider]
    $start=@($native | Where-Object action -CEQ 'start')
    if ($start.Count -ne 1) {throw 'Missing one native start.'}
    $checks=@(Get-TrailCheckpoints $native $start[0] ([int]::MaxValue))
    $source=@($native | Where-Object action -CEQ 'source')
    $reached=@($native | Where-Object { $_.action -ceq 'reached' -and $_.data.trail -eq $Trail })
    if (!$Trail -or $start.Count -ne 1 -or !$checks.Count -or !$reached.Count -or $source.Count -lt 2 -or
        $source[0].data.step -cne 'Start' -or $source[1].data.step -cne 'Waypoint' -or
        $checks[0].sequence -le $start[0].sequence -or $reached[0].sequence -ge $checks[0].sequence -or
        @($native | Where-Object { $_.action -cin 'abandon','finish' -and $_.sequence -lt $checks[0].sequence }).Count) {
        throw 'Missing a genuine start followed by a stock checkpoint.'
    }
    $first=$source[0].data
    $mark=1
    # The game can activate the next target in the starting tick. The
    # 1 Hz observer then reports its new index while still parked at the
    # start. Match that pair too, but require a later driven checkpoint.
    $gate=@($native | Where-Object { $_.action -ceq 'activate' -and
        $_.tick -eq $start[0].tick -and $_.data.trail -eq $Trail })
    if ($gate.Count -and $first.index -eq 1 -and $source[1].data.index -eq 2 -and
        $source[1].sequence -lt $checks[0].sequence) {
        $a=$gate[0]
        if ($gate.Count -ne 1 -or $a.me -ne $first.driver -or $a.data.count -ne $first.count -or
            $a.data.initialized -isnot [bool] -or !$a.data.initialized -or
            $a.data.active -isnot [bool] -or !$a.data.active -or !(Test-TrailUInt $a.data.index0) -or
            $a.data.index0 -ne 1 -or $a.sequence -le $start[0].sequence -or
            $a.sequence -ge $reached[0].sequence -or $reached[0].tick -ne $a.tick -or
            $source[1].tick -le $a.tick -or $source[1].atMs -lt $a.atMs -or $source[1].atMs-$a.atMs -gt 2000 -or
            $source[1].data.elapsedMs -le $first.elapsedMs -or $source.Count -lt 3 -or
            $checks[0].tick -le $source[1].tick -or $source[2].data.index -ne 3 -or
            $source[2].data.step -cne 'Waypoint') {throw 'Missing distinct stock activation and driven checkpoint.'}
        $mark=2
    }
    $next=$source[$mark].data
    foreach ($n in $start[0],$checks[0],$reached[0]) {
        if ($n.me -ne $first.driver -or !(Test-TrailUInt $n.data.trail) -or $n.data.trail -ne $Trail -or
            $n.data.initialized -isnot [bool] -or !$n.data.initialized -or $n.data.count -ne $first.count) {
            throw 'Changed driver, trail or waypoint count.'
        }
    }
    $prior=$source[$mark-1]
    if ($first.trail -ne $Trail -or $next.index -le $prior.data.index -or $next.index -gt $first.count -or
        $next.elapsedMs -lt $prior.data.elapsedMs -or $source[$mark].tick -le $prior.tick -or
        [math]::Abs($checks[0].atMs-$source[$mark].atMs) -gt 2000) {throw 'Stale or uncorrelated checkpoint.'}
    $matching=@($both | Where-Object { $_.action -ceq 'panel' -and $_.data.notice.attempt -eq $first.attempt -and
        $_.data.notice.step -cin 'Start','Waypoint' })
    if ($matching.Count -le $mark) {throw 'Missing paired notices.'}
    $last=0
    foreach ($i in 0..$mark) {
        $s=$source[$i]; $m=$matching[$i]; $p=$m.data
        foreach ($k in 'driver','trail','truck','generation','attempt','index','count','elapsedMs') {
            $zero=$k -cin 'index','elapsedMs'
            if (!(Test-TrailUInt $s.data.$k $zero) -or !(Test-TrailUInt $p.notice.$k $zero) -or
                $s.data.$k -ne $p.notice.$k -or (!$zero -and $s.data.$k -ne $first.$k)) {
                throw "Changed checkpoint identity or value $k."
            }
        }
        if ($p.notice.step -cne $s.data.step -or $p.truck -ne $first.truck -or $p.generation -ne $first.generation -or
            $p.mode -cne 'Riding' -or !(Test-TrailUInt $p.seat) -or $p.seat -ne $matching[0].data.seat -or
            !(Test-TrailUInt $p.sequence) -or $p.sequence -le $last -or $p.snapshot -isnot [bool] -or $p.snapshot -or
            !(Test-TrailUInt $m.me) -or $m.me -ne $matching[0].me -or $m.me -eq $s.me -or $s.me -ne $first.driver -or
            $s.pid -eq $m.pid -or $m.atMs -lt $s.atMs -or $m.atMs-$s.atMs -gt 2500) {
            throw 'Missing live paired start and checkpoint on the original seats.'
        }
        foreach ($key in 'member','watching','caption') {
            if ($p.$key -isnot [bool] -or !$p.$key) {throw 'Spectator or missing passenger HUD.'}
        }
        $last=$p.sequence
    }
    [ordered]@{status='PASS';scope='start and first checkpoint';trail=$Trail;driver=$first.driver;truck=$first.truck;
        rider=$matching[0].me;index=$next.index;count=$first.count;elapsedMs=$next.elapsedMs;credit='UNVERIFIED'}
}
