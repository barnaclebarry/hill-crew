#Requires -Version 7.2
# Dot-source after Controls and CabinWalk. Measure-* never drives a game.
. "$PSScriptRoot/SwimTrial.ps1"
. "$PSScriptRoot/RiderLoadTrial.ps1"
. "$PSScriptRoot/MovingLoad.ps1"
. "$PSScriptRoot/BankLoad.ps1"
. "$PSScriptRoot/ExposureTrial.ps1"
. "$PSScriptRoot/ImpactTrial.ps1"
. "$PSScriptRoot/BedTrial.ps1"

function Test-TerrainNumber($Value) {
    return (($Value -is [int] -or $Value -is [long] -or $Value -is [float] -or $Value -is [double]) -and
        [double]::IsFinite($Value) -and [math]::Abs([double]$Value) -le [float]::MaxValue)
}
function Assert-TerrainPoint($Point) {
    foreach ($axis in 'x','y','z') {
        if (!(Test-TerrainNumber $Point.$axis)) { throw 'Missing finite terrain point.' }
    }
}
function Get-TerrainGap($A,$B) {
    $x=$A.x-$B.x; $y=$A.y-$B.y; $z=$A.z-$B.z
    [math]::Sqrt($x*$x+$y*$y+$z*$z)
}

# Two continuous process-local streams. Never substitute a hero's own
# position for the other process's observed and rendered person.
function Assert-TerrainPair([object[]]$Local,[object[]]$Peer,[ValidateSet('roof','swim')]$Name) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    if ($Local.Count -lt 12 -or $Peer.Count -lt 12 -or $Local.Count -gt 8000 -or $Peer.Count -gt 8000) {
        throw 'Invalid terrain track length.'
    }
    $who=$Local[0].me
    $driver=$Peer[0].me
    $first=$Local[0].$Name
    $run=$Local[0].run
    if ($run -isnot [string] -or $run -cnotmatch '^[0-9a-f]{32}$' -or $who -eq $driver -or
        $Local[0].pid -eq $Peer[0].pid -or $first.home -eq $first.truck) { throw 'Not two distinct paired clients and trucks.' }
    $visible=0
    foreach ($mine in $true,$false) {
        if ($mine) { $rows=$Local; $mode='Walking' } else { $rows=$Peer; $mode='Driving' }
        $prior=$null
        foreach ($r in $rows) {
            $sample=$r.$Name
            if (!$sample) { throw "Missing $Name observer." }
            foreach ($n in $r.pid,$r.atMs,$r.tick,$r.me,$sample.rider,$sample.driver,$sample.home,
                    $sample.truck,$sample.generation,$sample.frame) {
                if (($n -isnot [int] -and $n -isnot [long]) -or $n -le 0) { throw 'Invalid terrain identity or time.' }
            }
            if ($r.run -cne $run -or $r.pid -ne $rows[0].pid -or $r.me -ne $rows[0].me -or
                $r.mode -cne $mode -or $r.state -cne 'StateGame' -or $r.crew -isnot [bool] -or !$r.crew -or
                $r.both -isnot [bool] -or !$r.both -or $r.paused -isnot [bool] -or $r.paused -or
                $sample.local -isnot [bool] -or $sample.local -ne $mine -or
                $sample.rider -ne $who -or $sample.driver -ne $driver -or $sample.home -ne $first.home -or
                $sample.truck -ne $first.truck -or $sample.generation -ne $first.generation -or $r.people.Count -ne 2) {
                throw 'Terrain authority, walking mode, vehicle generation or pair changed.'
            }
            if ($prior -and ($sample.frame -le $prior.$Name.frame -or $r.tick -lt $prior.tick -or
                $r.atMs -le $prior.atMs -or $r.atMs-$prior.atMs -gt 1200)) { throw 'Stale or discontinuous terrain track.' }
            foreach ($id in $r.people.owner) {
                if ($id -isnot [int] -and $id -isnot [long]) { throw 'Malformed renderer owner.' }
            }
            $p=@($r.people | Where-Object owner -eq $who)
            $d=@($r.people | Where-Object owner -eq $driver)
            if ($p.Count -ne 1 -or $d.Count -ne 1 -or $p[0].seated -isnot [bool] -or $p[0].seated -or
                $d[0].seated -isnot [bool] -or !$d[0].seated) { throw 'Walking consumed a cabin seat.' }
            $person=$p[0]
            foreach ($k in 'mesh','drawnLayer','supported','visible','outsideFrame') {
                if ($person.$k -isnot [bool]) { throw "Invalid renderer evidence $k." }
            }
            Assert-TerrainPoint $person
            Assert-TerrainPoint $sample.root
            Assert-TerrainPoint $sample.hip
            if (!$person.mesh -or !$person.drawnLayer -or !$person.supported -or
                (Get-TerrainGap $person $sample.hip) -gt .04 -or (Get-TerrainGap $sample.hip $sample.root) -gt 1.7) {
                throw 'Missing supported avatar or stale peer root.'
            }
            if (!$mine -and $person.visible -and !$person.outsideFrame) { $visible++ }
            if ($mine) {
                Assert-TerrainPoint $r.motion
                if (!(Test-TerrainNumber $r.motion.time) -or ($prior -and $r.motion.time -le $prior.motion.time)) {
                    throw 'Paused or invalid local simulation clock.'
                }
                foreach ($id in $r.motion.owner,$r.motion.truck,$r.motion.frame) {
                    if ($id -isnot [int] -and $id -isnot [long]) { throw 'Malformed capsule identity.' }
                }
                if ($r.motion.owner -ne $who -or $r.motion.truck -ne $first.home -or
                    $r.motion.frame -ne $sample.frame -or !(Test-TerrainNumber $r.motion.poseError) -or
                    $r.motion.poseError -lt 0 -or $r.motion.poseError -gt .05 -or
                    (Get-TerrainGap $r.motion $sample.root) -gt .05 -or !(Test-TerrainNumber $sample.roll) -or
                    [math]::Abs($sample.roll) -gt 2) { throw 'No independent level view and capsule match.' }
            }
            $prior=$r
        }
        if ($prior.tick -le $rows[0].tick) { throw 'Simulation never advanced.' }
    }
    if ([math]::Abs($Local[0].atMs-$Peer[0].atMs) -gt 800 -or
        [math]::Abs($Local[-1].atMs-$Peer[-1].atMs) -gt 800) { throw 'Two tracks do not overlap.' }
    $visible
}

function Test-TerrainContact($Roof) {
    if (!$Roof) { return $false }
    foreach ($k in 'resolved','measured','attached') {
        if ($Roof.$k -isnot [bool] -or !$Roof.$k) { return $false }
    }
    Assert-TerrainPoint $Roof.point
    Assert-TerrainPoint $Roof.world
    Assert-TerrainPoint $Roof.velocity
    return ((Test-TerrainNumber $Roof.gap) -and [math]::Abs($Roof.gap) -le .17 -and
        (Test-TerrainNumber $Roof.up) -and $Roof.up -ge .743 -and $Roof.up -le 1.001 -and
        (Get-TerrainGap $Roof.root $Roof.world) -le .18)
}

function Measure-CrewRoofTrial([object[]]$Local,[object[]]$Peer) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $visible=Assert-TerrainPair $Local $Peer roof
    $start=$Local[0].roof
    if (!(Test-TerrainContact $start) -or !(Test-TerrainNumber $start.survey.top) -or
        $start.root.y -lt $start.survey.top-.18 -or $start.speed -gt .18) { throw 'No initial stationary top-panel contact.' }
    $at=0; $moving=0; $paired=0; $low=$false; $high=$false; $back=0; $distance=0.0; $gap=0.0; $jump=$false
    $up=$false; $land=$false; $peak=0.0; $speed=0; $lastMotion=$start.motions
    $support=$start; $movingVisible=0; $drift=0.0
    foreach ($r in $Local) {
        $a=$r.roof
        Assert-TerrainPoint $a.center
        foreach ($k in 'motions','releases') {
            if (($a.$k -isnot [int] -and $a.$k -isnot [long]) -or $a.$k -lt 0) { throw 'Bad support event count.' }
        }
        if ($a.motions -lt $lastMotion -or !(Test-TerrainNumber $a.speed) -or $a.speed -lt 0 -or
            !(Test-TerrainNumber $a.ahead) -or [math]::Abs($a.ahead) -gt $a.speed+.02 -or
            $a.crouched -isnot [bool] -or $a.ground -isnot [bool] -or $r.motion.input.jump -isnot [bool] -or
            $r.motion.firstPerson -isnot [bool] -or !$r.motion.firstPerson) { throw 'Invalid deck readback.' }
        $lastMotion=$a.motions
        $up=$up -or $r.motion.input.jump
        if ($a.releases -ne $start.releases) {
            foreach ($id in $a.releasedTruck,$a.releasedGeneration) {
                if ($id -isnot [int] -and $id -isnot [long]) { throw 'Malformed release identity.' }
            }
            if ($a.releases -ne $start.releases+1 -or !$up -or $a.jump -isnot [bool] -or !$a.jump -or
                $a.releasedTruck -ne $start.truck -or $a.releasedGeneration -ne $start.generation) {
                throw 'Unexpected, repeated or stale deck release.'
            }
            Assert-TerrainPoint $a.inherited
            if (!$jump) {
                $speed=Get-TerrainGap $a.inherited @{x=0;y=0;z=0}
                if ((Get-TerrainGap $a.inherited $support.velocity) -gt 3) { throw 'Release velocity differs from last support.' }
                $jump=$true
            }
            if (!$a.ground -and !$a.attached) { $peak=[math]::Max($peak,$a.root.y-$support.root.y) }
            if ($peak -gt .30 -and $a.ground) { $land=$true }
            continue
        }
        if ($jump -or !$a.ground -or !(Test-TerrainContact $a)) { throw 'Lost the supporting truck before the jump.' }
        $support=$a
        $drift=[math]::Max($drift,(Get-TerrainGap $a.point $start.point))
        if ($a.crouched) { $low=$true } elseif ($low) { $high=$true }
        $distance=[math]::Max($distance,(Get-TerrainGap $a.center $start.center))
        if ($a.speed -lt .75) { continue }
        $moving++
        if ($a.ahead -lt -.60) { $back++ }
        while ($at+1 -lt $Peer.Count -and
            [math]::Abs($Peer[$at+1].atMs-$r.atMs) -lt [math]::Abs($Peer[$at].atMs-$r.atMs)) { $at++ }
        $b=$Peer[$at].roof
        if ([math]::Abs($Peer[$at].atMs-$r.atMs) -gt 240 -or !(Test-TerrainContact $b)) { continue }
        $gap=[math]::Max($gap,(Get-TerrainGap $a.point $b.point))
        $person=$Peer[$at].people | Where-Object owner -eq $start.rider
        if ($person.visible -and !$person.outsideFrame) { $movingVisible++ }
        $paired++
    }
    if ($moving -lt 5 -or $paired -lt [math]::Max(4,.75*$moving) -or $gap -gt .24 -or $distance -lt 2 -or
        $back -lt 3 -or $drift -gt .23 -or $movingVisible -lt 2 -or !$low -or !$high -or !$jump -or !$land -or $lastMotion-$start.motions -lt 4 -or $visible -eq 0) {
        throw 'Missing paired moving contact, reverse, stance, jump, landing or peer visibility.'
    }
    [ordered]@{status='PASS'; moving=$moving; paired=$paired; reverse=$back; distanceM=$distance
        contactGapM=$gap; stationaryDriftM=$drift; peerVisibleMoving=$movingVisible; jumpRiseM=$peak; releasedMps=$speed; peerVisibleFrames=$visible}
}

function Set-TerrainHeading($Dir,$Walker,$At,[double]$X,[double]$Z) {
    Assert-TerrainPoint $At
    $null=Invoke-ViewAim -Run $Dir -Role $Walker -World @(($At.x+4*$X),($At.y+1.55),($At.z+4*$Z))
}
# A vault from the road can slide along a bumper without gaining a panel.
# Only a verified ground return or a genuine held edge can request an S tap.
function Test-TerrainWall($Before,$Current) {
    if (!$Before.ground -or $Before.measured -or $Before.attached -or $Current.measured -or $Current.attached -or
        $Current.truck -ne $Before.truck -or $Current.generation -ne $Before.generation -or
        $Current.rider -ne $Before.rider -or !$Current.local) { return $false }
    Assert-TerrainPoint $Before.root
    Assert-TerrainPoint $Current.root
    $rise=$Current.root.y-$Before.root.y
    if ((Get-TerrainGap $Before.root $Current.root) -gt 1.5) { return $false }
    if ($Current.ground) { return [math]::Abs($rise) -lt .18 }
    $Current.caught -is [bool] -and $Current.caught -and $rise -gt 0 -and $rise -lt 1.34
}
function Wait-TerrainStep($Dir,$Walker,$Driver,$Prior,$ObserverKey,[bool]$GroundVault=$false) {
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+100
    Wait-FieldFact $Dir 'fresh paired terrain readback' { param($s)
        $w=$s[$Walker]; $d=$s[$Driver]
        $w.atMs -ge $after -and $d.atMs -ge $after -and $w.mode -ceq 'Walking' -and $d.mode -ceq 'Driving' -and
            $w.tick -gt $Prior[$Walker].tick -and $d.tick -gt $Prior[$Driver].tick -and
            $w.$ObserverKey.rider -eq $w.me -and $d.$ObserverKey.rider -eq $w.me -and $w.$ObserverKey.driver -eq $d.me -and
            $w.$ObserverKey.truck -eq $d.current -and $d.$ObserverKey.truck -eq $d.current -and $w.motion.firstPerson -and
            $w.motion.speed -lt .1 -and !$w.motion.input.jump -and !$w.motion.input.x -and !$w.motion.input.z -and
            ($ObserverKey -ne 'roof' -or $w.$ObserverKey.ground -or
             ($GroundVault -and (Test-TerrainWall $Prior[$Walker].roof $w.roof))) -and (Test-FieldParked $s)
    }
}

function Get-TerrainAscent($Roof,[int]$Stuck) {
    $guide=$Roof.guide
    if (!$guide -or !$Roof.ground -or $Stuck -lt 0 -or $Stuck -gt 3 -or
        !(Test-TerrainNumber $guide.distance) -or $guide.distance -gt 4 -or $guide.distance -lt .04 -or
        $guide.via -cnotin 'step','mantle','jump','align' -or
        ($guide.action -cne 'roof-vault' -and
         $guide.action -cne $(if ($guide.via -ceq 'step') {'step-forward'} elseif ($guide.via -ceq 'align') {'roof-align'} else {'vault'}))) {
        throw 'No supported next step toward an upper panel.'
    }
    $dir=$guide.direction
    Assert-TerrainPoint $dir
    if ([math]::Abs($dir.y) -gt .001 -or [math]::Abs(1-$dir.x*$dir.x-$dir.z*$dir.z) -gt .002) {
        throw 'Invalid ascent direction.'
    }
    if ($guide.action -ceq 'roof-vault') {
        if ($guide.via -cne 'mantle' -or !$Roof.local -or $Roof.measured -or $Roof.attached -or
            $Roof.survey.route.diagonal -isnot [bool] -or !$Roof.survey.route.diagonal -or
            $guide.distance -lt .55 -or $guide.distance -gt 1.2 -or $guide.canVault -isnot [bool]) {
            throw 'Unverified diagonal hood climb.'
        }
        return @{key='roof-vault';x=$dir.x;z=$dir.z;method='mantle'}
    }
    if ($guide.via -ceq 'align') {
        $s=$Roof.survey.route.start
        Assert-TerrainPoint $s
        Assert-TerrainPoint $Roof.root
        if (!$Roof.local -or $Roof.attached -or $Roof.measured -or $Stuck -ge 2 -or
            $Roof.survey.route.diagonal -isnot [bool] -or !$Roof.survey.route.diagonal -or
            $guide.distance -lt .055 -or $guide.distance -gt .78 -or
            [math]::Abs($s.x-$Roof.root.x-$dir.x*$guide.distance) -gt .005 -or
            [math]::Abs($s.z-$Roof.root.z-$dir.z*$guide.distance) -gt .005) { throw 'Unverified hood adjustment.' }
        return @{key='roof-align';x=$dir.x;z=$dir.z;method='align'}
    }
    # One small reset for a close missed jump. Do not back off an elevated
    # panel or use any suggested name as an unrestricted command.
    $key=if ($Stuck -eq 2 -and !$Roof.measured) {'step-back'}
        elseif ($Stuck -gt 0 -or $guide.action -ceq 'vault') {'vault'} else {'step-forward'}
    @{key=$key;x=$dir.x;z=$dir.z;method=$guide.via}
}

# Short diagonal alignment taps move about 11 cm each. Count them
# separately so a measured hood landing still has room to reach the roof.
function Use-RoofAttempt($Budget,[string]$Key) {
    if ($Key -ceq 'roof-align') {
        if ($Budget.align -ge 8) {return $false}
        $Budget.align++
    } else {
        if ($Budget.climb -ge 10) {return $false}
        $Budget.climb++
    }
    return $true
}

function Set-RoofApproach($Plan,$Route,[bool]$Bed) {
    # The front corner is physical on every roof route, even when this
    # trip will not measure suspension loads. Keep the stock goal.
    $Plan.goal=$Route.start
    $Plan.mantleAisle=!$Bed
}

function Enter-TerrainRoof($Dir,$Walker,$Driver,$Pair,[switch]$Bed) {
    $plot=$Pair[$Walker].roof.survey
    if (!$plot.route -or !(Test-TerrainNumber $plot.top)) { throw 'No verified route onto this truck from the ground.' }
    $route=$plot.route
    Assert-TerrainPoint $route.start
    Assert-TerrainPoint $route.direction
    # Reuse the measured aisle approach, without touching the winch.
    $plan=New-CabinPlan $Pair $Walker $Driver $true
    if (!$plan) { throw 'No clear front approach for the selected truck.' }
    Set-RoofApproach $plan $route ([bool]$Bed)
    $Pair=Move-CabinWalker $Dir $plan $Pair
    $from=$Pair[$Walker].roof
    if (!$from.ground -or $from.attached -or $from.measured) { throw 'Require a genuine ground approach.' }
    $stuck=0
    $actions=@()
    $resets=0
    $budget=@{align=0;climb=0}
    for ($i=0;$i -lt 18;$i++) {
        $before=$Pair[$Walker].roof
        $go=Get-TerrainAscent $before $stuck
        if (!(Use-RoofAttempt $budget $go.key)) {break}
        $heading=[math]::Atan2($go.x,$go.z)*180/[math]::PI
        if ($go.key -ceq 'roof-vault' -or (Get-ViewDelta $Pair[$Walker].view.worldYaw $heading) -gt 2) {
            Set-TerrainHeading $Dir $Walker $before.root $go.x $go.z
        }
        if ($go.key -ceq 'roof-vault') {
            $prior=$Pair[$Walker].tick
            $Pair=Wait-FieldFact $Dir 'two hood contacts at the exact camera heading' {param($s)
                $r=$s[$Walker].roof
                $s[$Walker].tick -gt $prior -and $r.local -and $r.ground -and !$r.measured -and !$r.attached -and
                    $r.truck -eq $before.truck -and $r.generation -eq $before.generation -and
                    $r.guide -and $r.guide.action -ceq 'roof-vault' -and $r.guide.canVault -and
                    (Get-TerrainGap $r.root $before.root) -lt .02 -and (Test-FieldParked $s)
            }
        }
        Send-FieldAction $Dir $Walker $go.key
        $vault=$go.key -cin 'vault','roof-vault' -and !$before.measured -and !$before.attached
        $Pair=Wait-TerrainStep $Dir $Walker $Driver $Pair roof $vault
        if ($vault -and (Test-TerrainWall $before $Pair[$Walker].roof)) {
            Save-RescueCheckpoint $Dir "terrain-wall-$i" $Pair
            if (++$resets -gt 2) { throw 'No supported rise after two measured road resets.' }
            $actions+=@{key=$go.key;probe=$go.method;height=$Pair[$Walker].roof.root.y;panel=$false}
            Send-FieldAction $Dir $Walker step-back
            $Pair=Wait-TerrainStep $Dir $Walker $Driver $Pair roof
            $go=@{key='step-back';method='road reset'}
        }
        Save-RescueCheckpoint $Dir "terrain-roof-$i" $Pair
        $a=$Pair[$Walker].roof
        $actions+=@{key=$go.key;probe=$go.method;height=$a.root.y;panel=$a.measured}
        if ((Test-TerrainContact $a) -and $a.root.y -ge $plot.top-.18 -and $a.root.y-$from.root.y -gt .32 -and
            (!$Bed -or $Pair[$Walker].bed.bed)) {
            $null=Wait-FieldFact $Dir 'peer positioned on the same upper panel' { param($s)
                (Test-TerrainContact $s[$Driver].roof) -and (Test-TerrainContact $s[$Walker].roof) -and
                (Get-TerrainGap $s[$Driver].roof.point $s[$Walker].roof.point) -lt .18 -and (Test-FieldParked $s) -and
                (!$Bed -or ($s[$Walker].bed.available -and $s[$Walker].bed.bed -and $s[$Driver].bed.bed))
            }
            Send-FieldAction $Dir $Driver view
            $null=Wait-FieldFact $Dir 'exterior observer looking at the supported person' { param($s)
                $p=Get-FieldPerson $s[$Driver] $s[$Walker].me
                (Test-ControlMount $s[$Driver] Driving $false) -and (Test-TerrainContact $s[$Driver].roof) -and
                    $p.visible -and !$p.outsideFrame -and $p.drawnLayer -and $p.supported
            }
            return @{riseM=$a.root.y-$from.root.y;start=$from.root;end=$a.root;steps=$actions}
        }
        if ((Get-TerrainGap $a.root $before.root) -lt .07) { $stuck++ } else { $stuck=0 }
    }
    throw 'The fresh walking inputs could not reach a verified upper panel.'
}

function Invoke-TerrainRide($Dir,$Walker,$Driver) {
    foreach ($low in $true,$false) {
        Send-FieldAction $Dir $Walker crouch
        $null=Wait-FieldFact $Dir 'both clients agree on roof posture' { param($s)
            (Test-TerrainContact $s[$Walker].roof) -and (Test-TerrainContact $s[$Driver].roof) -and
                $s[$Walker].roof.crouched -eq $low -and $s[$Driver].roof.crouched -eq $low -and (Test-FieldParked $s)
        }
    }
    Send-FieldAction $Dir $Driver reverse
    $now=Get-FieldPair $Dir
    if (!$now -or !(Test-TerrainContact $now[$Walker].roof)) { throw 'Lost roof contact during reverse.' }
    Send-FieldAction $Dir $Walker jump
    $null=Wait-FieldFact $Dir 'landing after deliberate release' { param($s)
        $s[$Walker].roof.jump -and $s[$Walker].roof.ground -and !$s[$Walker].motion.input.jump -and
            $s[$Walker].motion.speed -lt .1 -and (Test-FieldParked $s)
    } 20
}

function Invoke-CrewTerrainTrial([string]$Dir,[ValidateSet('Host','Guest')]$Driver,
    [ValidateSet('Survey','Swim','Roof','Bed')]$Terrain,[switch]$FarBank,[switch]$Spray) {
    $ErrorActionPreference='Stop'
    if ([IO.File]::Exists("$Dir/far-bank") -ne [bool]$FarBank -or
        ($FarBank -and ($Terrain -cne 'Swim' -or [IO.File]::ReadAllText("$Dir/far-bank") -cne $Driver))) {
        throw 'Expected the dedicated swim extension and matching driver.'
    }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/terrain").Trim() -cne $Terrain -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop")) {
        throw 'Requires the selected supervised terrain trial.'
    }
    $walker=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $bank=Get-BankLoadCase $Dir $Driver $Terrain
    $impact=[IO.File]::Exists("$Dir/impact")
    if ($impact -and ($Terrain -cne 'Roof' -or ![IO.File]::Exists("$Dir/load") -or
        [IO.File]::ReadAllText("$Dir/impact") -cne 'brake')) { throw 'Missing the supervised load and brake selection.' }
    $report=[ordered]@{status='UNRUN';trial=$Terrain;walker=$walker;driver=$Driver;movement='UNRUN'}
    if ([IO.File]::Exists("$Dir/spray") -ne [bool]$Spray) {throw 'Wrong spray selection.'}
    if ($Spray) {
        if ($Driver -cne 'Host' -or $Terrain -cne 'Roof' -or $impact -or $bank -or
            [IO.File]::Exists("$Dir/load") -or [IO.File]::ReadAllText("$Dir/spray") -cne 'Host' -or
            [IO.File]::ReadAllText("$Dir/exposure") -cne 'observe') {throw 'Wrong spray configuration.'}
        $report.trial='Spray'
    }
    $stage='initial conditions'
    try {
        $start=Wait-FieldFact $Dir 'parked original drivers' { param($s)
            (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
        }
        $report.home=$start[$walker].current
        $report.truck=$start[$Driver].current
        if ($Spray) {
            $stage='park on verified loose ground with both drivers seated'
            $report.approach=Enter-SprayLane $Dir $start
        }
        $bed=$Terrain -ceq 'Bed'
        if ($bed) {
            $stage='owned pickup and supported bed floor'
            Assert-BedStart $Dir $Driver $start
        }
        $stage='exit and survey'
        $null=Invoke-ControlExit $Dir $walker
        $surveySeconds=if ($FarBank) {35} else {14}
        $initial=Wait-FieldFact $Dir 'bounded terrain survey with a replicated actor' { param($s)
            (Test-FieldParked $s) -and (Test-ControlWalker $s $walker) -and
                ($Terrain -ceq 'Swim' -or ($s[$walker].roof.survey -and $s[$Driver].roof.rider -eq $s[$walker].me)) -and
                ($Terrain -cin 'Roof','Bed' -or ($s[$walker].swim.survey.done -and $s[$Driver].swim.rider -eq $s[$walker].me))
        } $surveySeconds
        Save-RescueCheckpoint $Dir 'terrain-survey' $initial
        if ($Terrain -ne 'Swim') { $report.deck=$initial[$walker].roof.survey }
        if ($Terrain -notin 'Roof','Bed') {
            $report.water=$initial[$walker].swim.survey
            if (!$initial[$walker].swim.bound -or !$initial[$Driver].swim.bound) { throw 'Water registry unavailable.' }
        }
        if ($Terrain -ne 'Survey') {
            if ($Spray) {
                $stage='clear dry stance beside the right wheel path'
                Enter-SprayStation $Dir $initial
            } elseif ($Terrain -cin 'Roof','Bed') {
                $stage='approach and mantle'
                $weigh=[IO.File]::Exists("$Dir/load")
                if ($weigh) { $empty=Read-RiderLoadWindow $Dir $walker $Driver $false }
                if ($bank -ceq 'Empty') {
                    $null=Measure-RiderLoadWindow $empty Empty
                    $loaded=$empty
                } else {
                    $report.ascent=Enter-TerrainRoof $Dir $walker $Driver $initial -Bed:$bed
                    if ($bank) { $report.stance=Set-BankLoadStance $Dir $bank }
                }
                if ($weigh -and $bank -cne 'Empty') {
                    $stage='exterior load and wheel reaction'
                    $loaded=Read-RiderLoadWindow $Dir $walker $Driver $true
                    $report.riderLoad=Test-RiderLoadRoute $empty $loaded
                }
            }
            $compare=$Terrain -ceq 'Swim' -and [IO.File]::Exists("$Dir/exposure")
            if ($compare) {
                $stage='exterior before swimming'
                $heading=$initial[$walker].view.worldYaw
                $initial=Show-ExposureWear $Dir $walker $Driver Before $heading
                Assert-WetSwimStart $initial $walker $Driver
            }
            if ($FarBank) {
                $stage='opposite bank survey'
                $null=Get-FarBank $report.water
            }
            $stage='paired recording'
            $tracks=@{}
            $opened=@()
            try {
                foreach ($role in $walker,$Driver) {
                    $path="$Dir/$role.track"
                    if ([IO.File]::Exists("$Dir/$role.motion.ndjson")) { throw 'Refuse to mix terrain recordings.' }
                    $stream=[IO.File]::Open($path,'CreateNew','Write')
                    $opened+=$path
                    $stream.Dispose()
                }
                Start-Sleep -Milliseconds 430
                if ($Spray) {
                    $stage='straight pass beside a stationary walker and verified parking brake'
                    Invoke-SprayPulse $Dir
                } elseif ($bank) {
                    $stage='single monitored reverse and settled four-wheel stop'
                    $report.bankStop=Invoke-BankLoadDrive $Dir $bank $loaded
                }
                elseif ($impact) {
                    $stage='stock deceleration and rider release'
                    $report.impact=Invoke-CrewImpactTrial $Dir $walker $Driver
                }
                elseif ($Terrain -ceq 'Roof') { Invoke-TerrainRide $Dir $walker $Driver }
                elseif ($bed) { Invoke-TerrainBed $Dir $walker $Driver }
                else { $report.route=Invoke-TerrainSwim $Dir $walker $Driver $initial -FarBank:$FarBank }
                Start-Sleep -Milliseconds 440
            } finally {
                foreach ($path in $opened) { [IO.File]::Delete($path) }
            }
            if ($compare) {
                $stage='exterior after swimming'
                $null=Show-ExposureWear $Dir $walker $Driver After $heading
            }
            $stage='paired measurements'
            $field=if ($bed) {'roof'} else {$Terrain.ToLowerInvariant()}
            foreach ($role in $walker,$Driver) {
                $path="$Dir/$role.motion.ndjson"
                if (![IO.File]::Exists($path) -or [IO.FileInfo]::new($path).Length -gt 64MB) { throw 'Invalid terrain recording.' }
                $tracks[$role]=@(Get-Content -LiteralPath $path | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable -Depth 12 })
                $first=$tracks[$role][0]
                if ($first.run -cne $start[$role].run -or $first.pid -ne $start[$role].pid -or
                    $first.me -ne $start[$role].me -or $first.atMs -le $start[$role].atMs -or
                    $first.$field.home -ne $report.home -or $first.$field.truck -ne $report.truck -or
                    $first.$field.generation -ne $start[$Driver].view.generation) { throw 'Wrong terrain recording.' }
            }
            if ($Spray) {
                $stage='paired wheel plume and accepted garment change'
                $report.exposure=Measure-CrewExposure $tracks.Guest $tracks.Host Roof
                $report.movement=Measure-SprayPilot $tracks.Guest $tracks.Host $report.exposure
                Send-FieldAction $Dir Host view
            } elseif ($bank) {
                $stage='measured cross-slope load and stopped contact'
                $report.movement=(Measure-BankLoadPass $tracks $bank).result
                if ($bank -cne 'Empty') { Send-FieldAction $Dir $Driver view }
            }
            elseif ($bed) { $report.movement=Measure-CrewBedTrial $tracks[$walker] $tracks[$Driver] }
            elseif ($Terrain -ceq 'Roof') {
                if ($weigh) {
                    $stage='moving owner load and release'
                    $report.movingLoad=Measure-LoadedMotion $tracks $walker $Driver $loaded
                }
                if ($impact) {
                    $stage='jointed release and recovery'
                    $report.joints=Measure-CrewJointPair $tracks $walker $Driver
                    if ($report.impact.authority -cne $report.movingLoad.authority -or
                        $report.joints[$walker].id -ne $report.impact.id) {throw 'Mismatched rider impact evidence.'}
                    $report.movement=[ordered]@{status='PASS';cause=$report.impact.cause;fall=$report.impact.id;
                        samples=$report.movingLoad.samples;travelM=$report.movingLoad.travelM}
                } else { $report.movement=Measure-CrewRoofTrial $tracks[$walker] $tracks[$Driver] }
                Send-FieldAction $Dir $Driver view
            } elseif ($FarBank) {
                $report.movement=Measure-FarBank $tracks[$walker] $tracks[$Driver] $report.water $report.route.pause
                $report.route.crossed=$report.movement.status -ceq 'PASS'
            } else { $report.movement=Measure-CrewSwimTrial $tracks[$walker] $tracks[$Driver] }
            if (!$Spray -and [IO.File]::Exists("$Dir/exposure")) {
                $stage='paired exterior materials'
                $report.exposure=Measure-CrewExposure $tracks[$walker] $tracks[$Driver] $Terrain
            }
        }
        $stage='restore original drivers'
        Reset-ControlDriver $Dir $walker $report.home
        $end=Wait-FieldFact $Dir 'both restored drivers' { param($s)
            (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
        }
        foreach ($role in $walker,$Driver) {
            $a=$start[$role]; $b=$end[$role]
            if ($b.pid -ne $a.pid -or $b.me -ne $a.me -or $b.run -cne $a.run -or $b.tick -le $a.tick -or
                $b.current -ne $a.current -or $b.view.generation -ne $a.view.generation) { throw 'Driver identity changed.' }
        }
        if (!(Test-FieldStill $start $end $start[$walker].me)) { throw 'The parked home truck moved.' }
        $report.status='PASS'
        Save-RescueCheckpoint $Dir 'terrain-result' $report
        return $report
    } catch {
        Save-RescueCheckpoint $Dir 'terrain-error' @{stage=$stage;result=$report;pair=(Get-FieldPair $Dir)}
        throw "Terrain stopped at $stage. $($_.Exception.Message)"
    }
}

# Synthetic frame pairs exercise only the acceptance logic. Neither the
# fixture nor the readers open a game or create markers.
function Test-CrewTerrainFixtures {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $checks=0
    # Observed front approach. Three trim taps, a miss against the
    # bumper, four more trims, a real vault and a step reached the hood.
    $budget=@{align=0;climb=0}
    foreach ($key in (@('roof-align')*3+@('vault')+@('roof-align')*4+@('roof-vault','step-forward'))) {
        if (!(Use-RoofAttempt $budget $key)) {throw 'Stopped on the hood.'}
    }
    if ($budget.align -ne 7 -or $budget.climb -ne 3 -or !(Use-RoofAttempt $budget 'roof-align') -or
        (Use-RoofAttempt $budget 'roof-align')) {throw 'Unbounded diagonal approach.'}
    foreach ($i in 1..7) {
        if (!(Use-RoofAttempt $budget 'step-forward')) {throw 'Lost a roof step.'}
    }
    if ((Use-RoofAttempt $budget 'vault') -or (Use-RoofAttempt $budget 'step-forward')) {
        throw 'Allowed an eleventh climb attempt.'
    }
    $checks+=4
    # Regress a missed vault and a stationary catch at the same bumper.
    $road=@{local=$true;ground=$true;measured=$false;attached=$false;caught=$false;truck=5;generation=6;rider=7;root=@{x=0;y=0;z=0}}
    $slide=$road.Clone()
    $slide.root=@{x=.284;y=-.040;z=-.384}
    $catch=$road.Clone()
    $catch.root=@{x=0;y=.847;z=.252}
    $catch.ground=$false
    $catch.caught=$true
    if (!(Test-TerrainWall $road $slide) -or !(Test-TerrainWall $road $catch)) { throw 'Unrecognized missed roof approach.' }
    $checks+=2
    foreach ($field in 'caught','attached','measured','generation','local') {
        $bad=$catch.Clone()
        $bad[$field]=if ($field -eq 'generation') {7} else {!$bad[$field]}
        if (Test-TerrainWall $road $bad) { throw "Unsafe roof recovery on $field." }
        $checks++
    }
    $trim=$road.Clone()
    $trim.survey=@{route=@{diagonal=$true;start=@{x=.1;y=0;z=0}}}
    $trim.guide=@{distance=.1;via='align';action='roof-align';direction=@{x=1;y=0;z=0}}
    if ((Get-TerrainAscent $trim 0).key -cne 'roof-align') { throw 'Missing measured front adjustment.' }
    $checks++
    foreach ($fault in @({$v.measured=$true},{$v.attached=$true},{$v.local=$false},{$v.root=@{x=.2;y=0;z=0}},
        {$v.guide.distance=.8},{$v.guide.action='drive'},{$v.survey=@{route=@{diagonal=$false;start=$trim.survey.route.start}}})) {
        $v=$trim.Clone();$v.guide=$trim.guide.Clone()
        & $fault
        $checks++
        try { $null=Get-TerrainAscent $v 0 } catch {continue}
        throw "Unverified hood adjustment: $fault"
    }
    # The second parked truck accepted a 1.27 m diagonal landing at rest,
    # then both passenger attempts walked beyond it before Space arrived.
    $edge=$trim.Clone()
    $edge.guide=@{distance=.81389;via='mantle';action='roof-vault';canVault=$false;
        direction=@{x=.49655554;y=0;z=-.8680049}}
    if ((Get-TerrainAscent $edge 0).key -cne 'roof-vault') { throw 'Need one simultaneous W + Space edge.' }
    $checks++
    foreach ($fault in @({$v.measured=$true},{$v.attached=$true},{$v.local=$false},{$v.guide.via='jump'},
        {$v.guide.distance=1.4},{$v.guide.canVault=1},{$v.survey=@{route=@{diagonal=$false}}})) {
        $v=$edge.Clone();$v.guide=$edge.guide.Clone()
        & $fault
        $checks++
        try { $null=Get-TerrainAscent $v 0 } catch {continue}
        throw "Unverified diagonal chord: $fault"
    }
    $probe=@{ground=$true;measured=$false;guide=@{distance=.87;via='mantle';action='vault';direction=@{x=1;y=0;z=0}}}
    if ((Get-TerrainAscent $probe 0).key -cne 'vault' -or (Get-TerrainAscent $probe 2).key -cne 'step-back') {
        throw 'A measured hood approach must use normal keys.'
    }
    $probe.measured=$true
    if ((Get-TerrainAscent $probe 2).key -ceq 'step-back') { throw 'Do not back off a measured hood.' }
    $checks+=3
    foreach ($bad in @({$probe.guide.direction.x=.8},{$probe.ground=$false},{$probe.guide.action='drive'})) {
        $probe.ground=$true;$probe.guide.direction.x=1
        & $bad
        $rejected=$false
        try { $null=Get-TerrainAscent $probe 0 } catch { $rejected=$true }
        if (!$rejected) { throw 'Accepted a malformed roof guide.' }
        $checks++
    }
    function New-Frame([bool]$Own,[int]$Rider,[int]$Index,[bool]$Water) {
        $zero=@{x=0.0;y=0.0;z=0.0}
        $driver=3-$Rider
        $me=if ($Own) { $Rider } else { $driver }
        $mode=if ($Own) { 'Walking' } else { 'Driving' }
        $moving=$Index -in 4..11
        $jump=$Index -in 12..15
        $swimming=$Water -and $Index -in 4..53
        $wade=$Water -and $Index -in 2,3,54,55
        $swimStep=$swimming -and ($Index -le 9 -or $Index -ge 50)
        $y=if (!$Water) { if ($jump) { 2.6 } else { 2.0 } }
            elseif ($swimming) { -1.35 } elseif ($wade) { -.8 } else { 0.0 }
        $z=if ($Water) { [math]::Min(9,$Index)+[math]::Max(0,$Index-49) }
            else { -[math]::Clamp(($Index-3)*.40,0.0,3.2) }
        $p=@{x=0.0;y=$y;z=$z}
        $hip=@{x=0.0;y=$y+.8;z=$z}
        $person=@{owner=$Rider;seated=$false;x=0.0;y=$y+.8;z=$z;mesh=$true;drawnLayer=$true
            supported=$true;visible=$true;outsideFrame=$false}
        $ms=if ($Water) { 800 } else { 100 }
        $r=@{run='a' * 32;pid=800+$me;tick=10+$Index;me=$me;atMs=1000+$ms*$Index
            both=$true;crew=$true;paused=$false;mode=$mode;state='StateGame'
            people=@($person,@{owner=$driver;seated=$true})}
        if ($Own) {
            $r.motion=@{owner=$Rider;truck=21;frame=10+$Index;time=1.0+$Index*$ms*.001
                x=0.0;y=$y;z=$z;firstPerson=!($Water -and $Index -in 14,15)
                input=@{jump=(!$Water -and $jump);x=0;z=[int]$swimStep};poseError=0}
        }
        $s=@{rider=$Rider;local=$Own;driver=$driver;home=21;truck=22;generation=1
            root=$p;frame=10+$Index;hip=$hip;roll=0.0}
        if (!$Water) {
            $s+=@{survey=@{top=2.0};resolved=!$jump;attached=!$jump;measured=!$jump;point=$zero;world=$p
                center=@{x=0.0;y=0.0;z=$z};gap=0.0;up=1.0;ground=!$jump;crouched=($Index -in 1,2)
                velocity=@{x=0.0;y=0.0;z=-4.0};speed=4*[int]$moving;ahead=-4*[int]$moving
                releases=[int]($Index -ge 12);motions=$Index;jump=($Index -ge 12)
                releasedTruck=22;releasedGeneration=1;inherited=@{x=0.0;y=0.0;z=-4.0}}
            $r.roof=$s
        } else {
            $state=if ($swimming) { 'Swimming' } elseif ($wade) { 'Wading' } else { 'Dry' }
            $s+=@{state=$state;ground=!$swimming;attached=$false;bound=$true;speed=1.25*[int]$swimStep
                stroke=($Index%5)/5.0;crouched=$false;clear=$true;bottom=!$swimming
                measured=($wade -or $swimming);water=0.0;claimed=0.0;lens=$y+1.55;bed=$y
                direction=@{x=0.0;y=0.0;z=[int]$swimStep}}
            $r.swim=$s
        }
        $r
    }
    foreach ($rider in 1,2) {
        foreach ($water in $false,$true) {
            $count=if ($water) { 57 } else { 18 }
            $local=@(0..$count | ForEach-Object { New-Frame $true $rider $_ $water })
            $peer=@(0..$count | ForEach-Object { New-Frame $false $rider $_ $water })
            # Exercise the live reader's case-sensitive JSON shape too.
            $local=($local | ConvertTo-Json -Compress -Depth 12) | ConvertFrom-Json -AsHashtable -Depth 12
            $peer=($peer | ConvertTo-Json -Compress -Depth 12) | ConvertFrom-Json -AsHashtable -Depth 12
            function Measure-Fixture {
                if ($water) { Measure-CrewSwimTrial $local $peer } else { Measure-CrewRoofTrial $local $peer }
            }
            $result=Measure-Fixture
            if ($result.status -cne 'PASS') { throw 'Valid synthetic terrain pair rejected.' }
            $checks++
            $cases=@(
                { $peer[6].me=[string]$peer[6].me },
                { $peer[6].people[0].owner=[string]$rider },
                { $local[6].motion.truck=[string]21 },
                { $local[6].paused=$true },
                { $peer[6].people[0].mesh=$false },
                { $local[6].mode='Riding' },
                { $peer[6].atMs=$peer[5].atMs }
            )
            if ($water) {
                # A bed .359 m below the boots was still visible in a 1.709 m
                # water column. Count it separately from no-bottom evidence.
                $local[6].swim.bottom=$true
                $local[6].swim.bed=-1.709
                $wet=Measure-Fixture
                if ($wet.aboveBedFrames -ne 1 -or $wet.noBottomFrames -ne $result.noBottomFrames-1 -or
                    $wet.pairedDeep -ne $result.pairedDeep-1) { throw 'A shallow water ray was credited as open water.' }
                $checks++
                $local[6]=New-Frame $true $rider 6 $true
                $cases+=@(
                    { $local[6].swim.bottom=$true; $local[6].swim.bed=1.0 },
                    { $local[6].swim.lens=-.1 },
                    { $peer[6].swim.water=.30 },
                    { $local[6].swim.stroke=[double]::NaN },
                    { $local[6].swim.state='Wading' },
                    { $local[6].swim.direction.z=0 },
                    { $local[25].swim.speed=.2 },
                    { $local[6].swim.root.z=1500 },
                    { $local[6].motion.input.x='0' }
                )
            } else {
                $cases+=@(
                    { $local[6].roof.measured=$false },
                    { $local[6].roof.point.x=.241 },
                    { $peer[6].roof.point.x=.241 },
                    { $local[6].roof.generation=2 },
                    { $local[6].roof.roll=5 },
                    { $local[12].roof.releases=2 },
                    { $local[12].roof.releasedTruck=31 }
                )
            }
            foreach ($corrupt in $cases) {
                & $corrupt
                $rejected=$false
                try { $null=Measure-Fixture } catch { $rejected=$true }
                if (!$rejected) { throw "Terrain false positive for $corrupt" }
                $checks++
                foreach ($row in 6,12,25) {
                    if ($row -ge $local.Count) { continue }
                    $local[$row]=New-Frame $true $rider $row $water
                    $peer[$row]=New-Frame $false $rider $row $water
                }
            }
        }
    }
    $checks+=Test-CrewExposureFixtures
    . "$PSScriptRoot/Test-FarBank.ps1"
    foreach ($role in 1,2) {$checks+=Test-FarBankFixtures $role}
    Write-Host "Terrain acceptance PASS ($checks role-swapped synthetic cases)"
    Test-CrewBedFixtures
}
