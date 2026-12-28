#Requires -Version 7.2
. "$PSScriptRoot/TrailProgress.ps1"

function Test-TrailSeats($Pair,$Course,$Players) {
    $driver=$Course.driver
    $rider=$Course.other
    if ($driver -cnotin 'Host','Guest' -or $rider -cnotin 'Host','Guest' -or $driver -ceq $rider -or
        $Pair[$driver].mode -cne 'Driving' -or $Pair[$rider].mode -cne 'Riding' -or
        $Pair[$driver].trail.seat -ne 0 -or $Pair[$rider].trail.seat -ne 1) { return $false }
    foreach ($role in $driver,$rider) {
        $v=$Pair[$role]
        if (!$v -or $v.me -ne $Players[$role] -or $v.paused -isnot [bool] -or $v.paused -or
            $v.current -ne $Course.truck -or $v.trail.truck -ne $Course.truck -or
            $v.trail.generation -ne $Course.generation -or $v.trail.watching -isnot [bool] -or !$v.trail.watching -or
            $v.state -cne 'StateGame' -or $v.crew -isnot [bool] -or !$v.crew) { return $false }
    }
    return $true
}

function Get-TrailPair($Dir,$Course,$Players) {
    if ([IO.File]::Exists("$Dir/stop")) {throw 'Trail drive stopped.'}
    $pair=Get-FieldPair $Dir -RetryReadRace
    $ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    if ([IO.File]::Exists("$Dir/stop")) {throw 'Trail drive stopped.'}
    if (!$pair) {throw 'Missing or invalid paired snapshots on trail.'}
    if (!(Test-TrailSeats $pair $Course $Players)) {throw 'Lost paired seats on trail.'}
    if ([math]::Abs($ms-$pair.Host.atMs) -gt 1000 -or [math]::Abs($ms-$pair.Guest.atMs) -gt 1000) {
        throw 'Lost fresh paired snapshots on trail.'
    }
    $pair
}

function Test-TrailReceipt($Pair,$Course,$Players) {
    if (!(Test-TrailSeats $Pair $Course $Players)) {return $false}
    $p=$Pair[$Course.driver].trail.pilot
    $c=$p.course
    $r=$Pair[$Course.other].trail
    foreach ($flag in $p.released,$c.start,$c.second,$c.checkpoint,$r.caption,$r.member,$c.reached,$c.started) {
        if ($flag -isnot [bool] -or !$flag) {return $false}
    }
    if ($p.reason -cne '' -or $c.issue -cne '' -or $p.held -ne 0 -or !(Test-TrailUInt $p.edges) -or
        $c.stage -cne 'Stopped' -or !(Test-TrailUInt $c.attempt) -or $c.id -ne $Course.trail -or
        !(Test-TrailNumber $c.firstMarker) -or $c.firstMarker -lt 0 -or $c.firstMarker -gt $Course.radius+3 -or
        !(Test-TrailUInt $c.firstIndex) -or $c.firstIndex -le $c.index -or $c.firstIndex -gt 3 -or
        !(Test-TrailUInt $r.notice.index) -or $r.notice.index -lt $c.firstIndex -or
        !(Test-TrailUInt $r.firstSequence) -or !(Test-TrailUInt $r.checkpoint) -or
        $r.checkpoint -le $r.firstSequence -or $r.first -ne $c.attempt -or
        $r.firstIndex -ne $c.index -or $r.notice.trail -ne $c.id -or $r.notice.attempt -ne $c.attempt -or
        $r.notice.truck -ne $Course.truck -or $r.notice.generation -ne $Course.generation -or
        $r.notice.driver -ne $Players[$Course.driver] -or $r.notice.index -le $c.index -or
        $r.notice.count -ne $Course.count -or $r.snapshot -isnot [bool] -or $r.snapshot) { return $false }
    return $true
}

function Test-TrailItinerary($Pair,$Course) {
    if (!(Test-TrailUInt $Course.count) -or $Course.count -lt 3 -or $Course.count -gt 48 -or
        $Course.waypoints.Count -ne $Course.count -or $Course.radius -lt 1 -or $Course.radius -gt 8) {
        return $false
    }
    foreach ($role in $Course.driver,$Course.other) {
        $entries=@($Pair[$role].trail.survey.entries | Where-Object trail -eq $Course.trail)
        if ($entries.Count -ne 1 -or $entries[0].route.Count -ne $Course.count -or $entries[0].axis -ne 1 -or
            $entries[0].inside -ne $false -or $entries[0].active -ne $false) { return $false }
        $leg=$entries[0].route
        for ($i=0;$i -lt $Course.count;$i++) {
            if ((Get-TrailGap $leg[$i] $Course.waypoints[$i]) -gt .25) { return $false }
            if (!$i) { continue }
            $d=Get-FieldDistanceM $leg[$i] $leg[$i-1]
            if ($d -lt 12 -or $d -gt 150) { return $false }
        }
    }
    return $true
}

function Test-TrailCrawlReceipt($Reading,$Course,$Players) {
    if ($Reading.active -isnot [bool] -or $Reading.active -or $Reading.authority -isnot [bool] -or
        !$Reading.authority -or $Reading.failure -isnot [string] -or $Reading.failure -cne '') {return $false}
    foreach ($key in 'driver','truck','generation','begun','completed','samples','clear','minimumLoaded','gas','input','metres') {
        if (!(Test-TrailUInt $Reading.$key)) {return $false}
    }
    foreach ($key in 'peakRoll','peakPitch','peakSpeed','peakDrift','peakRise') {
        if (!(Test-TrailNumber $Reading.$key) -or $Reading.$key -lt 0) {return $false}
    }
    if ($Reading.blocked -isnot [string] -or $Reading.blocked -cne '' -or
        !(Test-TrailUInt $Reading.rising $true) -or $Reading.rising -gt 3*$Reading.samples -or
        $Reading.peakRise -gt .727 -or (($Reading.rising -gt 0) -ne ($Reading.peakRise -gt 0))) {return $false}
    $Reading.driver -eq $Players[$Course.driver] -and $Reading.truck -eq $Course.truck -and
        $Reading.generation -eq $Course.generation -and $Reading.completed -eq $Reading.begun -and
        $Reading.begun -lt $Course.count -and $Reading.metres -le 200*$Reading.completed -and
        $Reading.minimumLoaded -in (3..24) -and
        $Reading.samples -ge 10*$Reading.completed -and $Reading.clear -eq $Reading.samples -and
        $Reading.gas -le $Reading.samples -and $Reading.input -le $Reading.gas -and
        $Reading.peakRoll -gt 0 -and $Reading.peakRoll -le 25 -and $Reading.peakPitch -le 25 -and
        $Reading.peakSpeed -gt .1 -and $Reading.peakSpeed -le 3.5 -and $Reading.peakDrift -le 1.2
}

function Test-TrailFinishReceipt($Pair,$Course,$Players,$Initial,[switch]$Crawl) {
    if (!(Test-TrailReceipt $Pair $Course $Players)) {return $false}
    $p=$Pair[$Course.driver].trail.pilot.course
    if ($Crawl) {
        if (!(Test-TrailCrawlReceipt $p.crawl $Course $Players)) {return $false}
    } elseif ($null -ne $p.crawl) {return $false}
    $r=$Pair[$Course.other].trail
    $s=$r.session
    $a=$Initial[$Course.other].trail.session
    if ($p.full -isnot [bool] -or !$p.full -or $p.terminal -isnot [bool] -or !$p.terminal -or
        !(Test-TrailUInt $p.leg) -or $p.leg -ne $Course.count-1 -or !(Test-TrailUInt $p.confirmed) -or
        $p.confirmed -ne $Course.count-2 -or !(Test-TrailUInt $p.latest) -or $p.latest -ne $r.notice.index -or
        $p.latest -lt $Course.count-1 -or $r.notice.step -cne 'Finish' -or !(Test-TrailUInt $r.notice.elapsedMs) -or
        $s.counted -isnot [bool] -or !$s.counted -or !(Test-TrailUInt $a.count $true) -or
        !(Test-TrailUInt $s.count) -or $s.count -ne $a.count+1 -or $s.player -ne $Players[$Course.other] -or
        $s.seat -ne $r.seat -or !(Test-TrailUInt $s.home) -or $s.home -ne $a.home -or
        !(Test-TrailUInt $s.generation) -or $s.generation -ne $a.generation -or $s.home -eq $Course.truck -or
        $s.first -ne $r.firstSequence -or $s.origin -ne $s.first -or $s.checkpoint -ne $r.checkpoint -or
        !(Test-TrailUInt $s.finish) -or $s.finish -ne $r.sequence -or $s.finish -le $r.checkpoint -or
        !(Test-TrailUInt $s.peakGapMs $true) -or $s.peakGapMs -gt 3500 -or
        !(Test-TrailUInt $s.updates) -or $s.updates -lt $Course.count) {return $false}
    return $true
}

function Invoke-TrailDrive([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    $id=Split-Path -Leaf $Dir
    if ($id -cnotmatch '^[a-f0-9]{32}$' -or $Walker -ceq $Driver -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/traildrive").Trim() -cne $Driver -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        ![IO.File]::Exists("$Dir/trail") -or ![IO.File]::Exists("$Dir/live")) {throw 'Missing paired trail drive markers.'}
    $initial=Wait-FieldFact $Dir 'parked, seated pair watching the same stock trail' {param($s)
        $s[$Driver].mode -ceq 'Driving' -and $s[$Walker].mode -ceq 'Riding' -and
        $s[$Driver].trail.survey.ready -and $s[$Walker].trail.survey.ready -and (Test-FieldParked $s)
    } 12
    $course=Get-PairedTrailCourse $initial $Driver
    $players=@{Host=$initial.Host.me;Guest=$initial.Guest.me}
    if (!(Test-TrailSeats $initial $course $players) -or $course.count -lt 2 -or
        $course.gap -lt 10 -or $course.gap -gt 540 -or $course.forward -lt .58*$course.gap) {
        throw 'No eligible paired approach in bounds.'
    }
    $full=[IO.File]::Exists("$Dir/trailfinish")
    $crawl=[IO.File]::Exists("$Dir/trailcrawl")
    if ($crawl -and (!$full -or [IO.File]::ReadAllText("$Dir/trailcrawl") -cne $Driver)) {
        throw 'Low-speed course requires the explicit full drive and matching driver.'
    }
    if ($full -and ([IO.File]::ReadAllText("$Dir/trailfinish") -cne $Driver -or
        !(Test-TrailItinerary $initial $course) -or !(Test-TrailUInt $initial[$Walker].trail.session.count $true))) {
        throw 'Missing both matching full routes and a passenger baseline.'
    }
    $limit=if ($full) {480} else {200}
    $path="$Dir/$Driver.traildrive"
    if ([IO.File]::Exists($path) -or [IO.File]::Exists("$path.closed")) {throw 'One drive per session.'}
    $scope=if ($crawl) {'finish|crawl|'} elseif ($full) {'finish|'} else {''}
    $token="$id|$Driver|$($players[$Driver])|$($players[$Walker])|$($course.truck)|$($course.generation)|$scope$($course.trail)"
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $quiet=0
    $finished=$null
    [IO.File]::WriteAllText("$path.open",$token)
    [IO.File]::Move("$path.open",$path)
    try {
        while ($timer.Elapsed.TotalSeconds -lt $limit) {
            $s=Get-TrailPair $Dir $course $players
            $ms=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            $p=$s[$Driver].trail.pilot
            if ($p.reason) {throw "Trail drive stopped at $($p.course.stage) with $($p.reason) and $($p.course.remaining) m left."}
            if ($crawl -and $p.course.crawl) {
                $m=$p.course.crawl.metres
                if (!(Test-TrailUInt $m $true) -or $m -gt 200*($course.count-1)) {throw 'Unmeasured crawl distance.'}
                $limit=480+.4*[Math]::Min(600,[int]$m)
            }
            if ($full -and !$finished -and (Test-TrailFinishReceipt $s $course $players $initial -Crawl:$crawl)) {
                $finished=$s[$Walker]
            }
            if ($finished) {
                $v=$s[$Walker]
                if ($v.pid -ne $finished.pid -or $v.run -cne $finished.run -or $v.atMs-$finished.atMs -gt 6500 -or
                    $p.released -ne $true -or $p.held -ne 0 -or $p.course.stage -cne 'Stopped' -or
                    $v.trail.session.count -ne $finished.trail.session.count -or
                    ($v.trail.notice -and $v.trail.sequence -ne $finished.trail.sequence)) {
                    throw 'Changed passenger finish or missing sustained session banner.'
                }
                if ($crawl -and !(Test-TrailCrawlReceipt $p.course.crawl $course $players)) {
                    throw 'Missing low-speed vehicle observations after stop.'
                }
                if (Test-TrailRetention $finished.trail $v.trail) {
                    return [ordered]@{status='PASS';scope='full trail and passenger session finish';credit='UNVERIFIED'
                        driver=$Driver;walker=$Walker;trail=$course.trail;truck=$course.truck;generation=$course.generation
                        elapsed=$timer.Elapsed.TotalSeconds;pilot=$p;sequence=$finished.trail.sequence
                        session=$finished.trail.session;banner=$v.trail.session.banner}
                }
            }
            if (!$full -and (Test-TrailReceipt $s $course $players)) {
                return [ordered]@{status='PASS';scope='paired gate and first checkpoint';credit='UNVERIFIED';
                    driver=$Driver;walker=$Walker;trail=$course.trail;truck=$course.truck;generation=$course.generation;
                    elapsed=$timer.Elapsed.TotalSeconds;pilot=$p;sequence=$s[$Walker].trail.checkpoint}
            }
            if ($p.released -and !$finished) {
                if (!$quiet) { $quiet=$ms }
                if ($ms-$quiet -gt 3500) {throw 'Missing the expected live passenger evidence after release.'}
            }
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            [IO.File]::SetLastWriteTimeUtc($path,[DateTime]::UtcNow)
            Start-Sleep -Milliseconds 70
        }
        throw 'Trail drive timed out before the required paired result.'
    } finally {
        if ([IO.File]::Exists($path)) {[IO.File]::Move($path,"$path.closed")}
    }
}
