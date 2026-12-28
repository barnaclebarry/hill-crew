#Requires -Version 7.2
# Standalone portrait. Both humans use the existing E, foot and Aim controls.
# No regular swim recording, throttle, changes to the camera or save edits.
function Assert-SwimWitnessOptions($Options,[bool]$Development) {
    if (!$Development -or !$Options.Controls -or !$Options.SwimWitness -or $Options.Terrain -cne 'Swim' -or
        @($Options.Keys | Where-Object { $_ -cnotin 'Controls','Terrain','Driver','SwimWitness','Verbose','ErrorAction' }).Count) {
        throw 'Use -Controls -Terrain Swim -SwimWitness with one driver in a development checkout.'
    }
}
function Assert-WitnessArmed($Dir,$Driver) {
    if (![IO.File]::Exists("$Dir/live") -or [IO.File]::Exists("$Dir/stop") -or [IO.File]::Exists("$Dir/far-bank") -or
        [IO.File]::ReadAllText("$Dir/mode.txt") -cne 'Controls' -or [IO.File]::ReadAllText("$Dir/terrain") -cne 'Swim' -or
        [IO.File]::ReadAllText("$Dir/swim-witness") -cne $Driver -or
        ([DateTime]::UtcNow-[IO.File]::GetLastWriteTimeUtc("$Dir/watch")).TotalSeconds -gt 20) {
        throw 'The supervised two-walker shore view is not armed.'
    }
}

# Each actor has a separate measured aisle past the bumpers. Stop the swimmer
# on entering the first deep patch. Keep the observer on the preceding bank.
function Get-WitnessCourse($Row) {
    $survey=$Row.swim.survey
    $course=$survey.course
    if (!$survey.done -or !$survey.aisle -or !$course -or !$Row.swim.bound -or !$Row.swim.local -or
        $Row.swim.rider -ne $Row.me -or $Row.swim.home -ne $Row.view.truck -or !$Row.motion.grounded -or
        !(Test-TerrainNumber $course.surface)) { throw 'No local dry aisle and surveyed open water.' }
    $legs=@($course.via)+@(if ($course.path) { $course.path } elseif ($course.bend) { $course.bend })+@($course.point)
    if ($legs.Count -gt 21) { throw 'Too many bank turns.' }
    foreach ($p in $legs) {
        Assert-TerrainPoint $p
        if ((Get-FieldDistanceM $p $Row.motion) -gt 90) { throw 'Point outside the surveyed area.' }
    }
    [ordered]@{role=$Row.me;truck=$Row.view.truck;generation=$Row.view.generation;start=$Row.swim.root
        surface=$course.surface;legs=$legs}
}

function Get-WitnessStop($Actor,$Partner,[bool]$Observer) {
    if (!$Observer) { return ($Actor.swimmer.mode -ceq 'Swimming' -and !$Actor.motion.grounded) }
    if (!$Actor.motion.grounded -or $Actor.swimmer.mode -cnotin 'Dry','Wading' -or
        $Actor.swimmer.Immersion -gt 1.05 -or $Partner.swimmer.mode -cne 'Swimming') {
        throw 'The witness needs firm footing while the partner treads.'
    }
    $range=Get-FieldDistanceM $Actor.motion $Partner.motion
    if ($range -lt 1.4) { throw 'Too close for a clear approach.' }
    if ($range -gt 5 -and $Actor.swimmer.Immersion -ge .75) { throw 'Different water entries.' }
    return ($range -le 3.15 -or $Actor.swimmer.Immersion -ge .75)
}

function Move-SwimWitness($Dir,$Role,$Other,$Plan,$Pair,[bool]$Observer,[switch]$Sidestep) {
    $driver=if ($Observer) {$Role} else {$Other}
    if ((Get-TerrainGap $Pair[$Role].motion $Plan.start) -gt .45) {
        throw "$Role did not return to the surveyed departure."
    }
    $steps=0
    foreach ($point in $Plan.legs) {
        while ($true) {
            $v=$Pair[$Role]
            if ($v.me -ne $Plan.role -or $v.view.truck -ne $Plan.truck -or $v.view.generation -ne $Plan.generation -or
                $v.swimmer.player -ne $v.me -or !$v.swimmer.local -or $v.mode -cne 'Walking' -or
                !$v.motion.firstPerson -or !$v.view.first -or !(Test-FieldParked $Pair)) {
                throw "Changed $Role walker, viewpoint or parked trucks."
            }
            if ((Get-WitnessStop $v $Pair[$Other] $Observer) -and !$Sidestep) { return $Pair }
            $at=$v.motion
            $remaining=Get-FieldDistanceM $at $point
            if ($Sidestep -and $remaining -le .22) { return $Pair }
            if ($Sidestep -and ($steps -ge 12 -or $remaining -gt 2.25 -or !$Pair[$Other].swimmer.treading)) {
                throw 'Lost the measured side approach.'
            }
            if (!$Sidestep -and $remaining -le .32) { break }
            if (++$steps -gt 80) { throw 'Shore approach exceeded the step budget.' }
            Assert-WitnessArmed $Dir $driver
            $dx=($point.x-$at.x)/$remaining
            $dz=($point.z-$at.z)/$remaining
            $yaw=[math]::Atan2($dx,$dz)*180/[math]::PI
            if ((Get-ViewDelta $v.view.worldYaw $yaw) -gt 6) { Set-TerrainHeading $Dir $Role $at $dx $dz }
            $small=$Sidestep -or ($Observer -and ($v.swimmer.Immersion -gt .48 -or (Get-FieldDistanceM $at $Pair[$Other].motion) -lt 4))
            $key=if ($small) { 'step-forward' }
                elseif ($point -ne $Plan.legs[0] -and $v.swimmer.mode -ceq 'Dry' -and $remaining -gt 3) { 'sprint' }
                elseif ($remaining -gt 1.5) { 'walk-forward' } elseif ($remaining -gt .83) { 'stride' } else { 'step-forward' }
            Send-FieldAction $Dir $Role $key
            $due=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+100
            $Pair=Wait-FieldFact $Dir "next $Role shore step" {param($s)
                $m=$s[$Role].motion
                $s[$Role].atMs -ge $due -and $s[$Other].atMs -ge $due -and $s[$Role].tick -gt $v.tick -and
                    $m.firstPerson -and $m.speed -lt .1 -and !$m.input.z -and !$m.input.x -and
                    !$m.input.sprint -and !$m.input.jump -and (Test-FieldParked $s)
            }
            if ((Get-FieldDistanceM $Pair[$Role].motion $at) -lt .06) { throw "Blocked $Role shore approach." }
            if ($Sidestep -and (Get-FieldDistanceM $Pair[$Role].motion $point) -ge $remaining) {
                throw 'Observer moved away from the measured spot.'
            }
        }
    }
    throw 'No usable swimmer and observer separation along these surveyed paths.'
}

function Get-WitnessPoint($P) {
    $q=@{x=$P.X;y=$P.Y;z=$P.Z}
    Assert-TerrainPoint $q
    return $q
}

# Score the independently projected face at the end of an ordinary, settled
# camera request, bracketed by two actual player observations on both clients.
function Measure-SwimWitness($Before,$After,$Driver,$Walker,$Sight,$Aim,$Frame,[switch]$AllowStep) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $o=$Before[$Driver]
    $s=$Before[$Walker]
    if ($Driver -ceq $Walker -or $o.run -cne $s.run -or $o.me -eq $s.me -or $o.pid -eq $s.pid -or
        $Sight.run -cne $o.run -or $Sight.pid -ne $o.pid -or $Sight.role -cne $Driver -or
        $Sight.observer -ne $o.me -or $Sight.swimmer -ne $s.me -or $Sight.home -ne $o.view.truck -or
        $Sight.generation -ne $o.view.generation -or $Sight.truck -ne $s.view.truck -or
        $Sight.incarnation -ne $s.view.generation -or $Sight.truck -eq $Sight.home -or
        $Aim.role -cne $Driver -or $Aim.truck -ne $Sight.home -or $Aim.generation -ne $Sight.generation -or
        $Aim.step -cne 'Aim' -or $Aim.durationMs -lt 750 -or $Aim.aimError -gt .5 -or
        $Frame.frame -ne $Sight.frame -or $Frame.ms -ne $Sight.ms -or $Aim.lastMs -ne $Sight.ms -or
        $Frame.mode -cne 'Walking' -or !$Frame.first -or !$Frame.clear -or
        $o.view.frame -ge $Sight.frame -or $After[$Driver].view.frame -le $Sight.frame) {
        throw 'Wrong observer, partner, vehicle or camera frame.'
    }
    foreach ($p in $Sight.origin,$Sight.head,$Sight.left,$Sight.right,$Sight.pixels) { Assert-TerrainPoint $p }
    foreach ($value in $Sight.width,$Sight.height,$Sight.water,$Sight.SurfaceY,$Sight.range,$Sight.facing) {
        if (!(Test-TerrainNumber $value)) { throw 'Missing lens or water measurement.' }
    }
    $span=[math]::Abs($Sight.left.x-$Sight.right.x)
    if ($Sight.mask -ne 15 -or $Sight.clear -isnot [bool] -or $Sight.facing -lt .7 -or
        $Sight.range -lt 1.4 -or $Sight.range -gt 5.5 -or $Sight.head.y-$Sight.water -lt .08 -or
        $Sight.origin.y-$Sight.water -lt .4 -or [math]::Abs($Sight.SurfaceY-$Sight.water) -gt .1 -or
        [math]::Abs((Get-TerrainGap $Sight.head $Sight.origin)-$Sight.range) -gt .01 -or
        (Get-TerrainGap $Sight.origin (Get-WitnessPoint $After[$Driver].swimmer.observer)) -gt .05 -or $span -lt 20 -or $span -gt .25*$Sight.width) {
        throw 'Swimmer too small, submerged or facing away.'
    }
    foreach ($p in $Sight.pixels,$Sight.left,$Sight.right) {
        if ($p.z -lt 1 -or $p.x -lt .2*$Sight.width -or $p.x -gt .8*$Sight.width -or
            $p.y -lt .37*$Sight.height -or $p.y -gt .63*$Sight.height -or
            [math]::Abs($p.x-.5*$Sight.width) -lt .04*$Sight.height) {
            throw 'Swimmer outside the clear band beside the reticle.'
        }
    }
    foreach ($pair in $Before,$After) {
        $local=$pair[$Walker].swimmer
        $peer=$pair[$Driver].partnerSwimmer
        $witness=$pair[$Driver].swimmer
        if (!(Test-FieldParked $pair) -or $pair[$Driver].pid -ne $o.pid -or $pair[$Walker].pid -ne $s.pid -or
            $pair[$Driver].run -cne $o.run -or $pair[$Walker].run -cne $o.run -or
            $pair[$Driver].me -ne $o.me -or $pair[$Walker].me -ne $s.me -or
            $pair[$Driver].view.truck -ne $Sight.home -or $pair[$Driver].view.generation -ne $Sight.generation -or
            $pair[$Walker].view.truck -ne $Sight.truck -or $pair[$Walker].view.generation -ne $Sight.incarnation -or
            !$pair[$Driver].motion.grounded -or $pair[$Walker].motion.grounded -or
            $witness.player -ne $o.me -or !$witness.local -or $witness.mode -cnotin 'Dry','Wading' -or
            !$local.local -or $peer.local -or $peer.mask -ne 15 -or $local.mask -ne 14) {
            throw 'Changed actors or lost standing observation.'
        }
        foreach ($model in $local,$peer) {
            if ($model.player -ne $s.me -or $model.mode -cne 'Swimming' -or !$model.treading -or
                $model.shadow -ne 15 -or $model.weight -lt .995 -or
                [math]::Abs($model.SurfaceY-$Sight.water) -gt .10 -or
                (Get-TerrainGap (Get-WitnessPoint $model.head) $Sight.head) -gt .25) {
                throw 'Unpaired waterline or head position.'
            }
        }
    }
    if (!$Sight.clear) {
        if (!$AllowStep -or !$Sight.step) { throw 'Occluded swimmer without a safe alternate view.' }
        $step=$Sight.step
        Assert-TerrainPoint $step.start
        Assert-TerrainPoint $step.target
        $length=Get-FieldDistanceM $step.start $step.target
        $range=Get-FieldDistanceM $step.target $Sight.head
        if (!(Test-TerrainNumber $step.samples) -or $step.samples -lt 3 -or $step.samples -gt 11 -or
            [math]::Abs($length-.22*($step.samples-1)) -gt .01 -or $range -lt 1.4 -or $range -gt 4.8 -or
            $Sight.water-$step.target.y -gt 1 -or [math]::Abs($step.start.y-$step.target.y) -gt $length+.01 -or
            (Get-TerrainGap $step.start $After[$Driver].motion) -gt .05) { throw 'Invalid observer sidestep.' }
        return [ordered]@{status='Occluded';role=$Sight.observer;truck=$Sight.home;generation=$Sight.generation
            start=$step.start;legs=@($step.target);picture=$Aim.picture}
    }
    [ordered]@{status='PASS';observer=$Driver;swimmer=$Walker;picture=$Aim.picture;frames=$Aim.frames
        headSpanPixels=[math]::Round($span,1);rangeM=[math]::Round($Sight.range,2)
        headAboveWaterM=[math]::Round($Sight.head.y-$Sight.water,3);clearRays=3}
}

function Test-WitnessReleased($Pair,[long]$Due) {
    foreach ($role in 'Host','Guest') {
        $view=$Pair[$role].view
        if ($Pair[$role].atMs -lt $Due -or $view.shoreReleased -isnot [bool] -or !$view.shoreReleased -or
            $view.w -or $view.a -or $view.s -or $view.d) { return $false }
    }
    return $true
}

function Invoke-SwimWitness([string]$Dir,[ValidateSet('Host','Guest')]$Driver) {
    $walker=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    Assert-WitnessArmed $Dir $Driver
    $start=Wait-FieldFact $Dir 'parked drivers for shore view' {param($s)
        (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
    }
    # A survey requires exactly one walker. Sample each local aisle before
    # bringing both people out. Never infer the observer's path from a peer.
    $plans=@{}
    foreach ($role in $Driver,$walker) {
        $null=Invoke-ControlExit $Dir $role
        $pair=Wait-FieldFact $Dir "$role local shore survey" {param($s)
            $s[$role].swim.survey.done -and $s[$role].swim.local -and
                (Test-ControlWalker $s $role) -and (Test-FieldParked $s)
        } 18
        $plans[$role]=Get-WitnessCourse $pair[$role]
        if ($role -ceq $Driver) { Reset-ControlDriver $Dir $Driver $start[$Driver].current }
    }
    Save-RescueCheckpoint $Dir 'shore-paths' $plans
    if ([math]::Abs($plans[$Driver].surface-$plans[$walker].surface) -gt .1) { throw 'Different water levels.' }
    $null=Move-SwimWitness $Dir $walker $Driver $plans[$walker] $pair $false
    $null=Wait-FieldFact $Dir 'first deep entry on both sides' {param($s)
        $s[$walker].swim.state -ceq 'Swimming' -and $s[$Driver].swim.state -ceq 'Swimming' -and
            $s[$walker].swim.measured -and $s[$Driver].swim.measured -and $s[$Driver].partnerSwimmer.treading
    }
    $pair=Invoke-ControlExit $Dir $Driver
    $pair=Move-SwimWitness $Dir $Driver $walker $plans[$Driver] $pair $true
    $attempt=0
    while ($true) {
        Assert-WitnessArmed $Dir $Driver
        $eye=Get-WitnessPoint $pair[$Driver].swimmer.observer
        $null=Invoke-ViewAim -Run $Dir -Role $walker -World @($eye.x,$eye.y,$eye.z)
        $since=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $before=Wait-FieldFact $Dir 'swimmer facing the shore' {param($s)
            $s[$Driver].atMs -gt $since+350 -and $s[$walker].atMs -gt $since+350 -and
                $s[$Driver].partnerSwimmer.treading -and (Test-ControlWalker $s $Driver)
        }
        Save-RescueCheckpoint $Dir 'shore-before' $before
        $head=Get-WitnessPoint $before[$Driver].partnerSwimmer.head
        $range=Get-FieldDistanceM $eye $head
        if ($range -lt 1.4 -or $range -gt 5.2) { throw 'No close view from firm footing.' }
        # A half-metre offset keeps the centre reticle off the face and hands.
        $x=$head.x+.5*($head.z-$eye.z)/$range
        $z=$head.z-.5*($head.x-$eye.x)/$range
        Assert-WitnessArmed $Dir $Driver
        $aim=Invoke-ViewAim -Run $Dir -Role $Driver -World @($x,($head.y-.08),$z)
        $frame=Get-Content -LiteralPath "$Dir/$($aim.trace)" -Tail 1 | ConvertFrom-Json -AsHashtable
        $after=Wait-FieldFact $Dir 'observer after the shore photograph' {param($s)
            $s[$Driver].view.frame -gt $frame.frame -and $s[$walker].view.ms -gt $frame.ms -and
                (Test-ControlWalker $s $Driver)
        }
        Save-RescueCheckpoint $Dir 'shore-after' $after
        $sight=Get-Content -Raw -LiteralPath ([IO.Path]::ChangeExtension("$Dir/$($aim.picture)",'sight.json')) |
            ConvertFrom-Json -AsHashtable
        $report=Measure-SwimWitness $before $after $Driver $walker $sight $aim $frame -AllowStep:($attempt -lt 3)
        if ($report.status -ceq 'PASS') { break }
        if ($report.status -cne 'Occluded') { throw 'Unknown witness result.' }
        $attempt++
        Save-RescueCheckpoint $Dir "shore-blocked-$attempt" $report
        $pair=Move-SwimWitness $Dir $Driver $walker $report $after $true -Sidestep
    }
    $report.repositions=$attempt
    foreach ($role in $Driver,$walker) { Reset-ControlDriver $Dir $role $start[$role].current }
    $due=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+100
    $end=Wait-FieldFact $Dir 'restored parked hoods' {param($s)
        (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true) -and
            (Test-FieldParked $s) -and (Test-WitnessReleased $s $due)
    }
    foreach ($role in $Driver,$walker) {
        if ($start[$role].pid -ne $end[$role].pid -or $start[$role].me -ne $end[$role].me -or
            $start[$role].current -ne $end[$role].current -or $start[$role].view.generation -ne $end[$role].view.generation -or
            !(Test-FieldStill $start $end $start[$role].me)) { throw 'A parked truck changed.' }
    }
    Save-RescueCheckpoint $Dir 'shore-neutral' $end
    $report.restored=$true
    $report.neutral=$true
    return $report
}
