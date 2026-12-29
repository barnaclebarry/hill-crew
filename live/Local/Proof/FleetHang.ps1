#Requires -Version 7.2
# Three real trucks in a disposable supervised Controls session. Only the
# driver's empty, one-person, two-person and released truck is compared.
. "$PSScriptRoot/FleetHangMeasure.ps1"

function Confirm-HangRoute($Plan) {
    $dir=$Plan.dir
    if (![IO.File]::Exists("$dir/live") -or [IO.File]::Exists("$dir/stop") -or
        [IO.File]::Exists("$dir/grip-hang") -or [IO.File]::Exists("$dir/fleet-drive") -or
        [IO.File]::Exists("$dir/fleet-creep") -ne $Plan.creep -or ($Plan.creep -and [IO.File]::ReadAllText("$dir/fleet-creep") -cne 'Host') -or
        [IO.File]::Exists("$dir/fleet-third") -ne ($Plan.driver -ceq 'Third') -or
        ($Plan.driver -ceq 'Third' -and [IO.File]::ReadAllText("$dir/fleet-third") -cne 'Third') -or
        [IO.File]::ReadAllText("$dir/fleet-hang") -cne $Plan.kind -or [IO.File]::ReadAllText("$dir/fleet") -cne '3' -or
        [IO.File]::ReadAllText("$dir/load") -cne 'observe' -or [IO.File]::ReadAllText("$dir/mode.txt").Trim() -cne 'Controls' -or
        $Plan.timer.Elapsed.TotalSeconds -gt 175 -or ([datetime]::UtcNow-[IO.File]::GetLastWriteTimeUtc("$dir/watch")).TotalSeconds -gt 6) {
        throw 'Outside the supervised three-person hold.'
    }
    foreach ($role in $Plan.roles) {
        $child=$Plan.children[$role]
        if (!$child -or $child.HasExited -or $child.Id -ne $Plan.initial[$role].pid) {throw "Changed $role process."}
    }
    [IO.File]::SetLastWriteTimeUtc("$dir/watch",[datetime]::UtcNow)
}

function Test-HangParked($Plan,$Rows) {
    foreach ($role in $Plan.roles) {
        $v=$Rows[$role]
        $start=$Plan.initial[$role]
        $walk=$role -cin $Plan.walk
        if (!$v -or $v.run -cne $start.run -or $v.me -ne $start.me -or $v.pid -ne $start.pid -or
            $v.tick -le $start.tick -or $v.scene -cne $start.scene -or $v.area -cne $start.area -or $v.expected -ne 3 -or
            $v.state -cne 'StateGame' -or $v.paused -or !$v.crew -or !$v.both -or !$v.running -or !$v.inField -or
            $v.cars.Count -ne 3 -or $v.people.Count -ne 3 -or $v.current -ne $start.current -or
            $v.view.truck -ne $v.current -or $v.view.generation -ne $start.view.generation) { return $false }
        if ($walk) {
            if ($v.mode -cne 'Walking' -or !$v.view.first -or !$v.grip.local -or !$v.grip.keyboard -or
                $v.grip.rider -ne $v.me -or $v.motion.owner -ne $v.me -or $v.motion.carrying -or
                !(Test-RescuePoint $v.motion) -or $v.picker.stage -cne 'Closed') {return $false}
        } elseif ($v.mode -cne 'Driving' -or $v.view.seat -ne 0) {return $false}
        foreach ($owner in $Plan.roles) {
            $homeRow=$Plan.initial[$owner]
            $cars=$v.cars.Where({$_.id -eq $homeRow.current})
            $base=$homeRow.cars.Where({$_.id -eq $homeRow.current})[0]
            $car=$cars[0]
            $person=$v.people.Where({$_.owner -eq $homeRow.me})
            $limit=if ($Plan.moved -and $owner -ceq 'Host') {1.8} else {.25}
            if ($cars.Count -ne 1 -or $car.owner -ne $homeRow.me -or $car.local -ne ($role -ceq $owner) -or
                $car.cable.generation -ne $homeRow.view.generation -or $car.cable.id -ne 0 -or $car.cable.attached -or
                $person.Count -ne 1 -or $person[0].seated -ne ($owner -cnotin $Plan.walk) -or
                !(Test-TerrainNumber $car.speed) -or $car.speed -gt .2 -or !(Test-RescuePoint $car) -or
                !(Test-RescuePoint $car.stock.right) -or !(Test-RescuePoint $car.stock.facing) -or
                (Get-TerrainGap $car $base) -gt $limit) {return $false}
        }
    }
    return $true
}

function Wait-HangStage($Plan,$Phase,[scriptblock]$Check={ $true },[int]$Milliseconds=6200) {
    $Plan.phase=$Phase
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $fresh=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+100
    while ($clock.ElapsedMilliseconds -lt $Milliseconds) {
        Start-Sleep -Milliseconds 100
        Confirm-HangRoute $Plan
        $rows=@{}
        foreach ($r in $Plan.roles) {
            $v=Get-FieldSample $Plan.dir $r
            if ($v -and $v.atMs -ge $fresh -and [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$v.atMs -lt 600) {$rows[$r]=$v}
        }
        if ($rows.Count -eq 3 -and (Test-HangParked $Plan $rows) -and (& $Check $rows)) {return $rows}
    }
    throw "Lost the three-person hold at $Phase."
}

function Test-HangOffer($Plan,$Row) {
    $g=$Row.grip
    return ($g.overhead.ready -and $g.resolved -and $g.offer.part -ceq 'RoofEdge' -and
        $g.offer.truck -eq $Plan.truck -and $g.offer.generation -eq $Plan.generation -and !$g.grip -and
        !$g.attempts -and !$g.releases -and !$g.hanging -and !$g.down -and $Row.motion.grounded)
}

function Send-HangKey($Plan,$Rows,$Role,[ValidateSet('use','walk-forward','step-forward','grip-nudge','grip')]$Action) {
    Confirm-HangRoute $Plan
    $dir=$Plan.dir
    $row=$Rows[$Role]
    if ($Role -cnotin $Plan.riders -or $Role -ceq $Plan.driver -or !(Test-HangParked $Plan $Rows) -or
        [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$row.atMs -gt 650) {throw 'Stale or changed grip route.'}
    if ($Action -eq 'use') {
        if ($row.mode -cne 'Driving' -or $row.offer.kind -cne 'Exit' -or $row.offer.truck -ne $row.current -or
            $row.offer.generation -ne $row.view.generation -or $row.offer.prompt -cnotmatch '^E\s+get out$') {
            throw 'Unavailable normal exit.'
        }
    } elseif ($row.mode -cne 'Walking' -or !$row.motion.grounded -or $row.grip.down -or $row.grip.attempts -or
        ($Action -eq 'grip' -and !(Test-HangOffer $Plan $row)) -or
        ($Action -eq 'grip-nudge' -and !$row.grip.overhead.trim)) {throw "Ineligible $Action for $Role."}
    $path="$dir/$Role.log"
    $start=[IO.FileInfo]::new($path).Length
    [IO.File]::WriteAllText("$dir/$Role.hang-input",$Action)
    [IO.File]::Move("$dir/$Role.hang-input","$dir/$Role.request")
    # Grips overlap. Read both Z releases and the real contact end separately.
    if ($Action -eq 'grip') { $Plan.edges[$Role]=$start; return }
    if ($Action -eq 'use') { $Plan.walk+=$Role }
    for ($j=0;$j -lt 36;$j++) {
        Start-Sleep -Milliseconds 120
        Confirm-HangRoute $Plan
        if (Test-HangKey "$dir/$Role.log" $start $Action) {return}
    }
    throw "Missing $Role $Action release."
}

function Test-HangKey($Path,$Offset,$Action) {
    $stream=[IO.File]::Open($Path,'Open','Read','ReadWrite')
    try {
        if ($stream.Length-$Offset -gt 128KB -or $stream.Length -lt $Offset) { throw 'Invalid grip input trace.' }
        $stream.Position=$Offset
        $reader=[IO.StreamReader]::new($stream)
        try { $lines=$reader.ReadToEnd() } finally {$reader.Dispose()}
    } finally { $stream.Dispose() }
    if ($lines -match 'check .*missed|check .*cancelled|check rejected|changed high grip') {throw "Cancelled $Action."}
    return ([regex]::Matches($lines,"check $Action released").Count -eq 1)
}

function Get-StackSide($Body) {
    $up=$Body.stock.right.y
    if (!(Test-TerrainNumber $up) -or [math]::Abs($up) -lt .04 -or [math]::Abs($up) -gt .30) {
        throw 'No clear, reachable uphill side.'
    }
    if ($up -gt 0) {return 1}
    return -1
}

function Assert-StackSpacing($Front,$Rear) {
    Assert-TerrainPoint $Front
    Assert-TerrainPoint $Rear
    if ($Front.z-$Rear.z -lt .90 -or $Front.x*$Rear.x -le 0 -or
        [math]::Abs($Front.x) -lt .4 -or [math]::Abs($Rear.x) -lt .4) {
        throw 'Missing separate high holds on the same side.'
    }
}

function Get-HangApproach($Car,$Feet,$Site) {
    $from=Get-RideOffset $Car $Feet
    $goal=Get-RideOffset $Car $Site.standing
    if ($Site.side -notin -1,1 -or $goal.right*$Site.side -lt .85 -or
        [math]::Abs($goal.right) -gt 1.6 -or [math]::Abs($goal.ahead) -gt 1.9) {throw 'Unreachable high hold.'}
    # Cross between rows of parked trucks if the helper started one row back.
    # Approach along the requested side before trimming the last half metre.
    $lane=1.95*$Site.side
    if ($from.ahead -lt -3.2) {
        Get-CabinPoint $Car $from.right 0 -3.45
        Get-CabinPoint $Car $lane 0 -3.45
    } elseif ($from.right*$Site.side -lt 1.3 -or [math]::Abs($from.right) -gt 5.8) {
        Get-CabinPoint $Car $from.right 0 3.45
        Get-CabinPoint $Car $lane 0 3.45
    }
    Get-CabinPoint $Car $lane 0 $goal.ahead
}

function Test-HangTrim($Plan,$Walker,$Row,$Point,[double]$Yaw,[double]$Gap) {
    $t=$Row.grip.overhead
    if (!$t -or !$t.trim -or !$t.site -or $t.truck -ne $Plan.truck -or
        $t.generation -ne $Plan.generation -or $t.site.side -ne $Plan.side[$Walker] -or
        $Row.mode -cne 'Walking' -or $Row.grip.down -or $Row.grip.attempts -or
        !$Row.motion.grounded -or !(Test-TerrainNumber $Row.motion.speed) -or
        $Row.motion.speed -lt 0 -or $Row.motion.speed -ge .05 -or
        !(Test-TerrainNumber $Row.view.worldYaw) -or (Get-ViewDelta $Row.view.worldYaw $Yaw) -gt 6) {return $false}
    Assert-TerrainPoint $t.site.standing
    Assert-TerrainPoint $Row.motion
    $left=Get-FieldDistanceM $Row.motion $Point
    return ((Get-TerrainGap $t.site.standing $Point) -lt .01 -and $left -gt .06 -and $left -le .46 -and
        [math]::Abs($left-$Gap) -lt .01)
}

function Move-HangWalker($Plan,$Rows,$Walker,[switch]$Recheck) {
    $v=$Rows[$Walker]; $spot=$v.grip.overhead.site
    $car=$v.cars.Where({$_.id -eq $Plan.truck})[0]
    if (!$spot -or $spot.side -ne $Plan.side[$Walker] -or $v.grip.overhead.truck -ne $Plan.truck -or
        $v.grip.overhead.generation -ne $Plan.generation) { throw "No reachable $Walker high hold." }
    $goals=@(Get-HangApproach $car $v.motion $spot)+@($spot.standing)
    if ($Recheck -and (Get-FieldDistanceM $v.motion $spot.standing) -le .46) { $goals=@($spot.standing) }
    $steps=0
    foreach ($point in $goals) {
        $trim=$point -eq $goals[-1]
        $limit=if ($trim) {.06} else {.31}
        $gap=Get-FieldDistanceM $v.motion $point
        while ($gap -gt $limit) {
            if (++$steps -gt 35 -or $gap -gt 12) {throw "Unbounded $Walker approach."}
            $m=$v.motion
            $aim=@(($m.x+2*($point.x-$m.x)/$gap),($m.y+1.55),($m.z+2*($point.z-$m.z)/$gap))
            $yaw=[math]::Atan2($aim[0]-$m.x,$aim[2]-$m.z)*180/[math]::PI
            if ((Get-ViewDelta $v.view.worldYaw $yaw) -gt 5) {
                $null=Invoke-ViewAim -Run $Plan.dir -Role $Walker -World $aim
                $Rows=Wait-HangStage $Plan "$Walker approach bearing"
                $v=$Rows[$Walker]
            }
            if ((Get-ViewDelta $v.view.worldYaw $yaw) -gt 6) {throw 'Changed grip bearing.'}
            $key=if ($gap -gt 1.58) {'walk-forward'} elseif (!$trim -or $gap -gt .46) {'step-forward'} else {'grip-nudge'}
            # A held rider can temporarily rock the target through the angular
            # speed limit. Wait for a fresh permit at this exact standing mark.
            if ($key -ceq 'grip-nudge' -and !(Test-HangTrim $Plan $Walker $v $point $yaw $gap)) {
                $Rows=Wait-HangStage $Plan "$Walker settled approach" {
                    param($s) Test-HangTrim $Plan $Walker $s[$Walker] $point $yaw $gap
                } 1450
            }
            Send-HangKey $Plan $Rows $Walker $key
            $Rows=Wait-HangStage $Plan "$Walker $key" {param($s) $s[$Walker].motion.speed -lt .05 -and $s[$Walker].motion.grounded}
            $v=$Rows[$Walker]
            $next=Get-FieldDistanceM $v.motion $point
            if ($next -gt $limit -and $next -ge $gap-.008) {throw "No progress on $Walker approach."}
            $gap=$next
        }
    }
    $null=Invoke-ViewAim -Run $Plan.dir -Role $Walker -World (Get-GripAim $v.motion $spot.point -High)
    Wait-HangStage $Plan "$Walker high offer" {param($s) Test-HangOffer $Plan $s[$Walker]}
}

function Invoke-HangCreep($Plan) {
    $dir=$Plan.dir
    # Allow both actors to settle before asking for the Host's sole pulse.
    Start-Sleep -Milliseconds 1700
    $rows=Wait-HangStage $Plan 'loaded forward lane' {param($s)
        $c=$s.Host.riderLoad.steering.creep
        $s.Guest.grip.hanging -and $s.Guest.grip.down -and $s.Third.grip.hanging -and $s.Third.grip.down -and
            $c.ready -and $c.supported -and $c.strip -eq 100 -and $c.pads -eq 22 -and !$c.key -and !$c.pressed -and
            $s.Host.riderLoad.speed -lt .1
    } 1400
    Confirm-HangRoute $Plan
    if (!$Plan.creep -or $Plan.moved -or $rows.Host.mode -cne 'Driving') {throw 'Not a fresh driver attempt.'}
    $offset=[IO.FileInfo]::new("$dir/Host.log").Length
    [IO.File]::WriteAllText("$dir/Host.hang-input",'hang-creep')
    [IO.File]::Move("$dir/Host.hang-input","$dir/Host.request")
    $Plan.moved=$true
    $null=Wait-HangStage $Plan 'native coast and stop' {param($s)
        $r=$s.Host.riderLoad; $c=$r.steering.creep
        $s.Guest.grip.hanging -and $s.Third.grip.hanging -and $c.pressed -and !$c.key -and !$c.action -and
            $c.throttle -lt .02 -and $r.speed -lt .1 -and $c.along -ge .22 -and
            (Test-HangKey "$dir/Host.log" $offset hang-creep)
    } 4800
}

function Invoke-FleetHang($Dir,$Children,[switch]$Stack,[switch]$Creep,[switch]$ThirdDriver) {
    $roles='Host','Guest','Third'
    if ($ThirdDriver -and ($Stack -or $Creep)) {throw 'The alternate is a parked opposing pair only.'}
    $driver=if ($ThirdDriver) {'Third'} else {'Host'}
    $partner=if ($ThirdDriver) {'Host'} else {'Third'}
    $start=@{}
    foreach ($role in $roles) { $start[$role]=Get-FieldSample $Dir $role }
    if (!(Measure-FieldFleet $start $roles)) {throw 'No measured three-truck fleet.'}
    $plan=@{dir=$Dir;initial=$start;children=$Children;roles=$roles;timer=[Diagnostics.Stopwatch]::StartNew()
        phase='initial';edges=@{};walk=@();side=@{};truck=$start[$driver].current;generation=$start[$driver].view.generation
        driver=$driver;riders=@('Guest',$partner)}
    $plan.kind=if ($Stack) {'Stack'} else {'Parked'}
    $plan.creep=$Creep.IsPresent; $plan.moved=$false
    $opened=@()
    try {
        $rows=Wait-HangStage $plan 'parked exits'
        foreach ($role in $plan.riders) {
            Send-HangKey $plan $rows $role use
            $rows=Wait-HangStage $plan "$role on foot" {param($s) $s[$role].motion.grounded}
        }
        $body=$rows.Host.cars.Where({$_.id -eq $plan.truck})[0]
        $g=Get-RideOffset $body $rows.Guest.motion
        $t=Get-RideOffset $body $rows[$partner].motion
        $plan.side.Guest=if ($g.right -gt $t.right) {1} else {-1}
        $plan.side[$partner]=-$plan.side.Guest
        if ($Stack) {
            # The two downhill grips dropped both riders onto the ground
            # when the loaded body rolled to 16.8 degrees. Pick the uphill
            # edge for the counterweight exercise. Never suppress a landing.
            $plan.side.Guest=$plan.side[$partner]=Get-StackSide $body
        }
        foreach ($role in $plan.riders) {
            [IO.File]::WriteAllText("$Dir/$role.hang-side","$($plan.side[$role])")
        }
        $rows=Wait-HangStage $plan 'both surveys' {param($s) $s.Guest.grip.overhead.done -and $s[$partner].grip.overhead.done}
        [IO.File]::WriteAllText("$Dir/fleet-hang-survey.json",($rows|ConvertTo-Json -Depth 16 -Compress))
        if ($Stack) { Assert-StackSpacing $rows.Guest.grip.overhead.site.local $rows.Third.grip.overhead.site.local }
        foreach ($role in $plan.riders) {$rows=Move-HangWalker $plan $rows $role}
        $before=Wait-HangStage $plan 'both offers' {param($s) (Test-HangOffer $plan $s.Guest) -and (Test-HangOffer $plan $s[$partner])}
        if ($Stack) { Assert-StackSpacing $before.Guest.grip.offer.point $before.Third.grip.offer.point }
        [IO.File]::WriteAllText("$Dir/fleet-hang-ready.json",($before|ConvertTo-Json -Depth 16 -Compress))
        foreach ($role in $roles) {
            $path="$Dir/$role.track"
            if ([IO.File]::Exists("$Dir/$role.motion.ndjson")) {throw 'Refuse mixed hang recordings.'}
            [IO.File]::Open($path,'CreateNew','Write').Dispose()
            $opened+=$path
        }
        Start-Sleep -Milliseconds 1200
        $rows=Wait-HangStage $plan 'empty truck' {param($s) (Test-HangOffer $plan $s.Guest) -and !$s.Host.riderLoad.added}
        Send-HangKey $plan $rows Guest grip
        $rows=Wait-HangStage $plan 'first hang' {param($s) $s.Guest.grip.hanging -and $s.Host.riderLoad.added -and $s.Guest.grip.down} 2300
        Start-Sleep -Milliseconds 1550
        [IO.File]::WriteAllText("$Dir/$partner.hang-loaded","probe")
        $rows=Wait-HangStage $plan 'loaded survey' {param($s)
            $s.Guest.grip.hanging -and $s.Guest.grip.down -and $s[$partner].grip.overhead.done -and $s[$partner].grip.overhead.loaded
        }
        [IO.File]::WriteAllText("$Dir/fleet-hang-loaded.json",($rows|ConvertTo-Json -Depth 16 -Compress))
        if ($Stack) { Assert-StackSpacing $rows.Guest.grip.grip.point $rows.Third.grip.overhead.site.local }
        $rows=Move-HangWalker $plan $rows $partner -Recheck
        if (!$rows.Guest.grip.hanging -or !$rows.Guest.grip.down) {throw 'First hold lost before second.'}
        $second=$rows[$partner]
        if ($Stack) { Assert-StackSpacing $rows.Guest.grip.grip.point $second.grip.offer.point }
        [IO.File]::WriteAllText("$Dir/fleet-hang-second.json",($second|ConvertTo-Json -Depth 16 -Compress))
        Send-HangKey $plan $rows $partner grip
        $rows=Wait-HangStage $plan 'both hanging' {param($s) $s[$partner].grip.hanging -and $s.Guest.grip.hanging} 2200
        if ($Creep) { Invoke-HangCreep $plan }
        $rows=Wait-HangStage $plan 'second landed' {param($s)
            $s.Guest.grip.hanging -and $s.Guest.grip.down -and $s[$partner].grip.releases -eq 1 -and
                $s[$partner].motion.grounded -and $s.Host.riderLoad.removed -eq 1 -and $s.Host.atMs -gt $s[$partner].grip.releaseAt+1850
        } 11000
        [IO.File]::WriteAllText("$Dir/Guest.hang-up","release")
        $after=Wait-HangStage $plan 'both landed' {param($s)
            $s.Guest.grip.releases -eq 1 -and $s[$partner].grip.releases -eq 1 -and $s.Host.riderLoad.removed -eq 2 -and
                $s.Guest.motion.grounded -and $s[$partner].motion.grounded -and $s.Host.atMs -gt $s.Guest.grip.releaseAt+1250
        } 12000
        [IO.File]::WriteAllText("$Dir/fleet-hang-landed.json",($after|ConvertTo-Json -Depth 16 -Compress))
        foreach ($role in $plan.riders) {
            if (!(Test-HangKey "$Dir/$role.log" $plan.edges[$role] grip)) {throw "Missing $role Z release."}
        }
        foreach ($path in $opened) {[IO.File]::Delete($path)}
        $opened=@()
        $plan.phase='compare'
        $tracks=@{}
        foreach ($role in $roles) {
            $file="$Dir/$role.motion.ndjson"
            if ([IO.FileInfo]::new($file).Length -gt 20MB) {throw 'Unbounded fleet hang trace.'}
            $tracks[$role]=@(Get-Content -LiteralPath $file | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable -Depth 16 })
        }
        $answer=Measure-FleetHang $tracks $before $after $second -Stack:$Stack -Creep:$Creep -ThirdDriver:$ThirdDriver
        [IO.File]::WriteAllText("$Dir/fleet-hang.json",($answer|ConvertTo-Json -Depth 9 -Compress))
        return $answer
    } catch {
        [IO.File]::WriteAllText("$Dir/fleet-hang.json",(@{status='STOP';phase=$plan.phase;reason=$_.Exception.Message}|ConvertTo-Json))
        throw
    } finally {
        foreach ($path in $opened) { [IO.File]::Delete($path) }
    }
}
