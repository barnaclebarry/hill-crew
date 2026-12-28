#Requires -Version 7.2
# Set up a fixed accident on the disposable host. Only the subsequent
# recovery counts towards the ordinary physical carry and tow assertions.
function Test-RollPose($Pair,$Initial,[bool]$Tipped) {
    if (!(Test-FieldParked $Pair) -or !(Test-FieldSpawn $Pair)) { return $false }
    $heights=@()
    foreach ($role in 'Host','Guest') {
        $v=$Pair[$role]
        $old=$Initial[$role]
        if ($v.run -cne $old.run -or $v.pid -ne $old.pid -or $v.me -ne $old.me -or
            $v.current -ne $old.current -or $v.server -ne ($role -ceq 'Host') -or $v.state -cne 'StateGame') {return $false}
        foreach ($driver in 'Host','Guest') {
            $car=@($v.cars|Where-Object owner -eq $Initial[$driver].me)
            $prev=@($old.cars|Where-Object owner -eq $Initial[$driver].me)
            if ($car.Count -ne 1 -or $prev.Count -ne 1 -or $car[0].id -ne $Initial[$driver].current -or
                $prev[0].id -ne $car[0].id -or $prev[0].cable.generation -ne $car[0].cable.generation -or
                $car[0].throttle -ne 0 -or $car[0].cable.attached -or $car[0].stock.cable.attached) {return $false}
            $tow=$car[0].stock.tow
            foreach ($n in $tow.up,$tow.spin) {
                if ($n -isnot [ValueType] -or $n -is [bool] -or ![double]::IsFinite($n)) {return $false}
            }
            if ($tow.spin -lt 0 -or $tow.spin -gt .12 -or [math]::Abs($tow.up) -gt 1.001) {return $false}
            if ($Tipped -and $driver -ceq 'Host') {
                if ($tow.up -gt .32) {return $false}
                $heights+=$tow.up
            } elseif ($tow.up -lt .97) {return $false}
        }
    }
    return !$Tipped -or ($heights.Count -eq 2 -and [math]::Abs($heights[0]-$heights[1]) -le .04)
}

function Invoke-RollSetup([string]$Dir,$Initial) {
    if (!(Test-RollPose $Initial $Initial $false) -or
        [IO.File]::ReadAllText("$Dir/roll-target") -cne "$($Initial.Host.run)|Host" -or
        [IO.File]::Exists("$Dir/Host.roll") -or [IO.File]::Exists("$Dir/roll-applied")) {
        throw 'Require one new upright two-driver field run.'
    }
    Save-RescueCheckpoint $Dir roll-before $Initial
    $when=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    [IO.File]::WriteAllText("$Dir/Host.roll.new","$($Initial.Host.run)|$($Initial.Host.current)|$($Initial.Host.pid)")
    [IO.File]::Move("$Dir/Host.roll.new","$Dir/Host.roll")
    $down=Wait-FieldFact $Dir 'one controlled upset and a stationary overturned Host on both peers' {param($s)
        $s.Host.atMs -gt $when+3000 -and $s.Guest.atMs -gt $when+3000 -and
            [IO.File]::Exists("$Dir/roll-applied") -and (Test-RollPose $s $Initial $true)
    } 16
    $check=Wait-FieldFact $Dir 'sustained physical roll before the tow' {param($s)
        $s.Host.atMs -gt $down.Host.atMs+1500 -and $s.Guest.atMs -gt $down.Guest.atMs+1500 -and
            (Test-RollPose $s $Initial $true) -and (Test-FieldStill $down $s $Initial.Host.me) -and
            (Test-FieldStill $Initial $s $Initial.Guest.me)
    }
    Save-RescueCheckpoint $Dir roll-settled $check
    $check
}

function Get-FirstRollClip($Rows,$Plan) {
    foreach ($v in $Rows) {
        $a=$v.cars|Where-Object id -eq $Plan.source
        if (!$a.stock.cable.attached) {continue}
        $b=$v.cars|Where-Object id -eq $Plan.destination
        $mount=@($b.stock.tow.slots | Where-Object index -eq $Plan.destinationSocket)
        if ($b.stock.tow.up -isnot [ValueType] -or $b.stock.tow.up -is [bool] -or ![double]::IsFinite($b.stock.tow.up) -or
            $b.stock.tow.up -gt .32 -or $b.stock.tow.up -lt -1.001 -or $b.cable.generation -ne $Plan.bGen -or
            $mount.Count -ne 1 -or !$mount[0].sameBody -or !$mount[0].collider -or
            $mount[0].markerId -ne $b.id -or $mount[0].markerOwner -ne $b.owner -or
            (Get-RescueDistance $mount[0].local $a.stock.cable.end) -gt .04) { throw 'No original rolled-truck collider at attachment.' }
        return [ordered]@{tick=$v.tick;up=$b.stock.tow.up;socket=$mount[0].index;disabled=$b.stock.tow.disabled}
    }
    throw 'Missing first physical roll clip.'
}

function Get-RollOutcome($Rows,$Plan) {
    $proof=Get-FirstRollClip $Rows $Plan
    $line=$samples=$upright=0
    foreach ($v in $Rows) {
        if ($v.tick -lt $proof.tick) {continue}
        $source=$v.cars|Where-Object id -eq $Plan.source
        $truck=$v.cars|Where-Object id -eq $Plan.destination
        if ($source.stock.cable.attached) {
            $id=$source.cable.id
            if ($id -isnot [int] -and $id -isnot [long]) {throw 'No cable readback.'}
            if (!$line -and $id -eq 0 -and $source.stock.cable.motion -ceq 'Still') { continue }
            if ($line -eq 0) { $line=$id }
            if ($line -le 0 -or $line -ne $id) {throw 'Cable changed during recovery.'}
            $samples++
        } elseif ($line -and $source.stock.cable.state -ceq 'Disabled') {
            $up=$truck.stock.tow.up
            if ($up -isnot [ValueType] -or $up -is [bool] -or ![double]::IsFinite($up) -or
                $up -lt .8 -or $up -gt 1.001 -or $truck.cable.generation -ne $Plan.bGen) {
                throw 'Rolled vehicle did not stay upright after release.'
            }
            $upright++
            $proof.finalUp=$up
        }
    }
    if ($samples -lt 5 -or $upright -lt 5) {throw 'Insufficient cable or upright readbacks.'}
    $proof.cable=$line
    $proof.attachedSamples=$samples
    $proof.uprightSamples=$upright
    $proof
}
