#Requires -Version 7.2
. "$PSScriptRoot/DriveBrake.ps1"

# In this Host/Client lab the server consumes the current frame even
# when a Guest supplies the driving input. Never pick a packet by value.
function Test-BrakePacket($Packet,[string]$Side,[bool]$DriverSide) {
    if ($Packet.local -isnot [bool] -or $Packet.local -ne $DriverSide -or
        $Packet.stateAuthority -isnot [bool] -or $Packet.stateAuthority -ne ($Side -ceq 'Host') -or
        $Packet.frameBrake -isnot [bool] -or $Packet.confirmedBrake -isnot [bool] -or
        $Packet.parking -isnot [bool] -or $Packet.inputTick -le 0) {return $false}
    if ($DriverSide -or $Packet.stateAuthority) {
        return $Packet.frameTick -eq $Packet.inputTick -and $Packet.frameBrake -eq $Packet.parking
    }
    return $Packet.confirmedTick -eq $Packet.inputTick -and $Packet.confirmedBrake -eq $Packet.parking
}
# The input and the displayed source are sampled separately from the bus.
# Match G to requests, and the displayed holder on each observer to its own
# accepted events. A short flash with continued renewals is not a held lever.
function Measure-PassengerSignal($Frames,$Series,[string]$Side,[ValidateSet('g','shown')]$Signal) {
    $down=$Series[0].atMs
    $up=$Series[-1].atMs
    $rows=@($Frames.Where({$_.brake.$Signal}))
    if ($rows.Count -lt 2) { throw "Missing $Side $Signal samples." }
    $start=$rows[0].atMs
    $end=$rows[-1].atMs
    $off=$Frames.Where({$_.atMs -gt $end},'First')[0]
    $span=$end-$start
    $first=$start-$down
    $last=$up-$end
    $clear=$off.atMs-$up
    $settled=$Frames[-1].atMs-$off.atMs
    # As for the parking bit, allow edge sampling skew, require progress
    # within one lease, and verify a stable release on later observations.
    if (!$off -or $span -lt 200 -or $first -lt -160 -or $first -gt 350 -or
        $last -lt -160 -or $last -gt 350 -or $clear -lt -160 -or $clear -gt 450 -or $settled -lt 250 -or
        $Frames.Where({$_.atMs -gt $down+160 -and $_.atMs -lt $up-160 -and !$_.brake.$Signal}).Count) {
        throw "Interrupted $Side $Signal. Observed $span ms, start lag $first ms, end lead $last ms, clear lag $clear ms, settled $settled ms."
    }
    [ordered]@{samples=$rows.Count;heldMs=$span;firstMs=$first;lastLeadMs=$last;clearMs=$clear;settledMs=$settled}
}

# Keep the stationary bit check distinct from the opt-in flat rolling trial.
function Test-PassengerBrakeTrace($Records,[string]$Walker,[string]$Driver,[switch]$Fleet,[switch]$Moving) {
    if ($Moving -and $Fleet) { throw 'Rolling requires exactly two clients.' }
    $roles=@('Host','Guest')
    if ($Fleet) {
        $roles+=@('Third','Fourth')
        foreach ($role in $roles) {
            $first=$Records[$role].frames[0]
            if ($first.expected -ne 4 -or $first.me -ne (4-[array]::IndexOf($roles,$role))) {
                throw 'Missing four-player brake roster.'
            }
        }
    }
    if ($Walker -ceq $Driver -or $Walker -cnotin $roles -or $Driver -cnotin $roles) {
        throw 'Two different brake roles are required.'
    }
    $a=$Records[$Walker].frames[0]
    $b=$Records[$Driver].frames[0]
    if ($a.run -cnotmatch '^[0-9a-f]{32}$' -or $a.run -cne $b.run -or
        $a.pid -le 0 -or $b.pid -le 0 -or $a.pid -eq $b.pid -or
        $a.me -le 0 -or $b.me -le 0 -or $a.me -eq $b.me -or $b.current -le 0 -or
        $b.brake.generation -le 0 -or $a.brake.seat -notin 1,2,3) { throw 'Invalid brake pair.' }
    $seat=$a.brake.seat
    $held=@{}
    $source=$null
    $driverNotice=$null
    foreach ($side in $Walker,$Driver) {
        $first=$Records[$side].frames[0]
        $last=$Records[$side].frames[-1]
        $driverSide=$side -ceq $Driver
        $events=$Records[$side].events
        $request=@($events | Where-Object action -CEQ 'request')
        $ack=@($events | Where-Object action -CEQ 'accepted')
        if ($driverSide -and $request.Count) { throw 'Driver issued a passenger request.' }
        if (!$driverSide) { $source=$request }
        foreach ($kind in 'request','accepted') {
            if ($driverSide -and $kind -ceq 'request') { continue }
            $series=if ($kind -ceq 'request') { $request } else { $ack }
            if (@($series).Count -lt 4) { throw "Missing $side $kind renewals." }
            $previous=$null
            foreach ($event in $series) {
                $h=$event.data
                if ($event.pid -ne $first.pid -or $event.run -cne $a.run -or $event.role -cne $side -or
                    $event.atMs -lt $first.atMs -or $event.atMs -gt $last.atMs -or
                    $h.truck -ne $b.current -or $h.generation -ne $b.brake.generation -or
                    $h.player -ne $a.me -or $h.seat -ne $seat -or $h.serial -isnot [long] -or $h.serial -le 0 -or
                    $h.held -isnot [bool] -or ($previous -and (!$previous.data.held -or
                    $h.serial -le $previous.data.serial -or $event.atMs -lt $previous.atMs -or
                    $event.atMs-$previous.atMs -ge 350))) { throw "Wrong, stale or interrupted $side $kind." }
                $previous=$event
            }
            if ($previous.data.held) { throw "Missing $side $kind release." }
        }
        if ($driverSide) { $driverNotice=$ack }
        $press=$source[0].atMs
        $release=$source[-1].atMs
        if ($release-$press -lt 600 -or $release-$press -gt 1400 -or
            $ack[0].atMs -lt $press-20 -or $ack[-1].atMs -lt $release-20 -or
            $ack[-1].atMs-$release -gt 450) { throw 'Invalid G hold or release timing.' }

        $on=@()
        $keys=0
        $keyUp=$noticeOff=$false
        $seen=$off=$null
        $previous=$null
        foreach ($s in $Records[$side].frames) {
            $v=$s.brake
            foreach ($key in 'local','parking','g','binding','prompt','shown') {
                if ($v.$key -isnot [bool]) { throw "Missing $side brake flag $key." }
            }
            foreach ($key in 'speed','throttle','pedal','steering') {
                if (($v.$key -isnot [long] -and $v.$key -isnot [double]) -or
                    ![double]::IsFinite($v.$key)) { throw "Missing $side brake metric $key." }
            }
            if ($s.run -cne $a.run -or $s.pid -ne $first.pid -or $s.me -ne $first.me -or
                $s.state -cne 'StateGame' -or $s.host -isnot [bool] -or $s.host -ne ($side -ceq 'Host') -or
                $s.crew -isnot [bool] -or !$s.crew -or $s.paused -isnot [bool] -or $s.paused -or
                $s.motor -isnot [bool] -or !$s.motor -or $s.mode -cne $(if ($driverSide) {'Driving'}else{'Riding'}) -or
                $s.current -ne $b.current -or $v.me -ne $s.me -or $v.truck -ne $b.current -or
                $v.generation -ne $b.brake.generation -or $v.driver -ne $b.me -or $v.local -ne $driverSide -or
                $v.seat -ne $(if ($driverSide) {0}else{$seat}) -or $v.prompt -eq $driverSide -or !$v.binding -or
                $v.speed -lt 0 -or (!$Moving -and ($v.speed -gt .12 -or [math]::Abs($v.throttle) -gt .01)) -or
                [math]::Abs($v.pedal) -gt .01 -or !(Test-BrakePacket $v $side $driverSide) -or
                $v.accepted -isnot [array] -or $v.accepted.Count -gt 1 -or
                $v.shown -ne ($v.accepted.Count -eq 1) -or ($v.shown -and $v.accepted[0] -ne $a.me) -or
                ($previous -and ($s.atMs -le $previous.atMs -or $s.atMs-$previous.atMs -gt 350 -or
                $v.inputTick -lt $previous.brake.inputTick))) { throw "Unstable $side brake observation." }
            if ($driverSide -and ($v.g -or $v.stock -isnot [bool] -or $v.stock -or
                $v.stockAgeMs -lt 0 -or $v.stockAgeMs -gt 300 -or $v.stockTick -le 0 -or
                $v.brake -cnotin 'Disengaged','AutoHandbrake')) { throw 'Independent driver brake or missing stock observation.' }
            if ($v.g) {
                if ($keyUp -or $s.atMs -lt $press-160 -or $s.atMs -gt $release+160) { throw 'Extra passenger press.' }
                $keys++
            } elseif ($keys) { $keyUp=$true }
            if ($v.shown -and $noticeOff) { throw 'Passenger brake source reappeared during one hold.' }
            if (!$v.shown -and $previous -and $previous.brake.shown) {$noticeOff=$true}
            if ($v.shown -and $v.parking -and $s.atMs -ge $press -and $s.atMs -le $release) { $on+=$s }
            if ($v.parking) {
                if ($off -or $s.atMs -lt $press-20 -or $s.atMs -gt $release+450) { throw 'Unrelated or sticking parking bit.' }
                $seen=$s
            } elseif ($seen) {
                if ($s.atMs -lt $release-160) { throw 'Stock brake dropped during sustained hold.' }
                if (!$off) { $off=$s }
            }
            $previous=$s
        }
        if ($first.brake.g -or $first.brake.parking -or $first.brake.shown -or
            $last.brake.parking -or $last.brake.shown -or $last.brake.g -or !$off -or
            $off.atMs-$release -gt 450 -or $last.atMs-$off.atMs -lt 250 -or
            $on.Count -lt 2 -or $on[-1].atMs-$on[0].atMs -lt 200 -or
            $on[-1].brake.inputTick -le $on[0].brake.inputTick -or $off.brake.inputTick -le $seen.brake.inputTick -or
            (!$driverSide -and $keys -lt 2)) {
            throw "Incomplete $side stock rise, hold or release. Held $($on.Count) samples. G $keys. Off at $($off.atMs-$release) ms. Tail $($last.atMs-$off.atMs) ms."
        }
        $held[$side]=[ordered]@{samples=$on.Count;heldMs=$on[-1].atMs-$on[0].atMs;clearMs=$off.atMs-$release
            acceptedDownMs=$ack[0].atMs-$press;acceptedUpMs=$ack[-1].atMs-$release
            displayWindow=Measure-PassengerSignal $Records[$side].frames $ack $side shown}
        if (!$driverSide) {
            $held[$side].keyWindow=Measure-PassengerSignal $Records[$side].frames $source $side g
        }
    }
    $passengerNotice=@($Records[$Walker].events | Where-Object action -CEQ 'accepted')
    if (($driverNotice.data.serial -join ',') -cne ($passengerNotice.data.serial -join ',')) { throw 'Peers disagree on brake sequence.' }
    $proof=[ordered]@{status='PASS';scope='parked';key='G';seat=$seat;truck=$b.current;generation=$b.brake.generation;
        requestMs=$release-$press; renewals=$source.Count-2; peers=$held}
    if ($Moving) {
        $proof.motion=Measure-CrewBrakeRoll $Records $Walker $Driver $press $release
        $proof.scope='rolling'
    }
    return $proof
}

function Test-BrakeClearPair($Pair,$Walker,$Driver,[switch]$ParkedByDriver) {
    if (!(Test-FieldParked $Pair) -or !(Test-ControlMount $Pair[$Driver] Driving $true) -or
        !(Test-ControlMount $Pair[$Walker] Riding $true) -or $Pair[$Walker].current -ne $Pair[$Driver].current) { return $false }
    foreach ($side in $Walker,$Driver) {
        $s=$Pair[$side]
        $b=$s.brake
        if (!$s.crew -or !$s.motor -or !$b -or $b.issue -or !$b.binding -or $b.g -isnot [bool] -or $b.g -or
            !(Test-BrakePacket $b $side ($side -ceq $Driver)) -or
            $b.parking -ne $ParkedByDriver.IsPresent -or $b.shown -or $b.accepted.Count -or
            $b.parkKey -isnot [bool] -or $b.parkKey -or $b.gas -or [math]::Abs($b.throttle) -gt .01 -or
            [math]::Abs($b.steering) -gt .05 -or [math]::Abs($b.pedal) -gt .01 -or
            $b.driver -ne $Pair[$Driver].me -or $b.truck -ne $Pair[$Driver].current -or
            $b.generation -ne $Pair[$Driver].view.generation -or $b.generation -ne $s.view.generation -or
            $b.prompt -ne ($side -ceq $Walker)) {return $false}
    }
    $d=$Pair[$Driver].brake
    if ($d.stock -isnot [bool] -or $d.stock -ne $ParkedByDriver.IsPresent -or $d.stockAgeMs -lt 0 -or
        $d.stockAgeMs -gt 300 -or $d.stockTick -le 0) { return $false }
    if ($ParkedByDriver) {return $d.brake -cin 'Engaged','ExternallyEngaged' -and $d.physicalHandbrake -ge .5}
    return $d.brake -cin 'Disengaged','AutoHandbrake'
}

function Invoke-PassengerBrakeTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -ceq $Driver -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        ![IO.File]::Exists("$Dir/brake") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') {
        throw 'An active supervised passenger brake trial is required.'
    }
    # At the cabin the driver can spawn with an external parking latch.
    # Tap the bound control only if both windows independently see that latch.
    # Keep this setup outside the rolling and stationary measurement windows.
    $ready=Wait-FieldFact $Dir 'same parked seats and native brake state' {param($s)
        (Test-BrakeClearPair $s $Walker $Driver) -or (Test-BrakeClearPair $s $Walker $Driver -ParkedByDriver)
    }
    if (Test-BrakeClearPair $ready $Walker $Driver -ParkedByDriver) {
        Save-RescueCheckpoint $Dir 'brake-latched' $ready
        Send-FieldAction $Dir $Driver unpark
    }
    $start=Wait-FieldFact $Dir 'parked pair, stock driver brake clear' {param($s)
        $s[$Driver].atMs -gt $ready[$Driver].atMs+400 -and $s[$Walker].atMs -gt $ready[$Walker].atMs+400 -and
            (Test-BrakeClearPair $s $Walker $Driver)
    }
    foreach ($side in $Walker,$Driver) {
        if (!(Test-FieldStill $ready $start $ready[$side].me)) { throw 'Truck moved during parking setup.' }
    }
    $moving=[IO.File]::Exists("$Dir/brake-drive")
    $since=$start
    if ($moving) { $since=Start-CrewBrakeRoll $Dir $Walker $Driver $start }
    else { Save-RescueCheckpoint $Dir 'brake-start' $start }
    Send-FieldAction $Dir $Walker brake
    $end=Wait-FieldFact $Dir 'both clients clear after G' {param($s)
        $s[$Driver].atMs -ge $since[$Driver].atMs+1750 -and $s[$Walker].atMs -ge $since[$Walker].atMs+1750 -and
            (Test-BrakeClearPair $s $Walker $Driver)
    }
    # Preserve both exact boundaries privately if the independent read fails.
    Save-RescueCheckpoint $Dir 'brake-end' $end
    $records=@{}
    foreach ($side in $Walker,$Driver) {
        if ((!$moving -or $side -ceq $Walker) -and !(Test-FieldStill $start $end $start[$side].me)) {throw 'A vehicle moved during the parked trial.'}
        $from=$start[$side].atMs
        $to=$end[$side].atMs
        $events=@(foreach ($line in (Get-Content -LiteralPath "$Dir/$side.brake.ndjson" -ReadCount 0)) {
            if ($line -match '^\{[^{}]*"atMs":(\d+)' -and [long]$Matches[1] -gt $to) {break}
            $r=ConvertFrom-Json $line -AsHashtable -ErrorAction Stop
            if ($r.action -cin 'fault','unsupported','truncated') { throw 'Brake observer failed.' }
            if ($r.atMs -ge $from -and $r.atMs -le $to) { $r }
        })
        $frames=@(foreach ($line in (Get-Content -LiteralPath "$Dir/$side.rescue.ndjson" -ReadCount 0)) {
            if (!$line.Contains('"action":"field"')) {continue}
            if ($line -match '^\{[^{}]*"atMs":(\d+)' -and [long]$Matches[1] -lt $from) {continue}
            $r=ConvertFrom-Json $line -AsHashtable -ErrorAction Stop
            if ($r.action -cne 'field' -or $r.data.atMs -lt $from) {continue}
            if ($r.data.atMs -gt $to) {break}
            if ($r.owner -ne $start[$side].me -or $r.pid -ne $start[$side].pid -or $r.run -cne $start[$side].run) {
                throw 'Unexpected field trace owner.'
            }
            $r.data
            if ($r.data.atMs -eq $to) {break}
        })
        if (!$frames.Count -or $frames[0].atMs -ne $from -or $frames[-1].atMs -ne $to) {throw 'Brake trace endpoints missing.'}
        $records[$side]=@{events=$events;frames=$frames}
    }
    Test-PassengerBrakeTrace $records $Walker $Driver -Moving:$moving
}
