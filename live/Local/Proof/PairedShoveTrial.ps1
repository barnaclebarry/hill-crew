#Requires -Version 7.2
. "$PSScriptRoot/PushTrial.ps1"
. "$PSScriptRoot/PairedShoveScore.ps1"

function Wait-PairedWalkers($Dir,$Previous) {
    Wait-FieldFact $Dir 'two stationary walkers at the unloaded truck' {param($row)
        if (!(Test-FieldParked $row)) {return $false}
        foreach ($side in 'Host','Guest') {
            $v=$row[$side]
            if ($v.atMs -lt $Previous[$side].atMs+200 -or !(Test-ControlWalker $row $side) -or
                !(Test-FieldStill $Previous $row $v.me) -or !$v.pairedShove.plotted -or $v.pairedShove.conflict) {
                return $false
            }
        }
        return $true
    }
}

function Move-PairedPusher($Dir,$Pair,$Role,$Target) {
    $v=$Pair[$Role].pairedShove
    $steps=0
    foreach ($leg in 'turn','corner','stand') {
        $goal=$Target[$leg]
        # A 190 ms tap can cover .48 m on the final turn. A quarter
        # metre keeps the .64 m goal inside the real .30-.90 m reach.
        $tolerance=if ($leg -ceq 'stand') {.25} else {.33}
        $stuck=0
        while (($left=Get-FieldDistanceM $Pair[$Role].motion $goal) -gt $tolerance) {
            if (++$steps -gt 25) {throw "No $Role walking approach to $leg."}
            $m=$Pair[$Role].motion
            $dx=($goal.x-$m.x)/$left
            $dz=($goal.z-$m.z)/$left
            $yaw=[math]::Atan2($dx,$dz)*180/[math]::PI
            if ((Get-ViewDelta $Pair[$Role].view.worldYaw $yaw) -gt 7) {
                $null=Invoke-ViewAim -Run $Dir -Role $Role -World @(($m.x+4*$dx),($m.y+1.55),($m.z+4*$dz))
            }
            $key=if ($left -gt 1.6) {'walk-forward'} elseif ($left -gt .82) {'stride'} else {'step-forward'}
            Send-FieldAction $Dir $Role $key
            $Pair=Wait-PairedWalkers $Dir $Pair
            if ((Get-FieldDistanceM $m $Pair[$Role].motion) -lt .065) {$stuck++} else {$stuck=0}
            if ($stuck -ge 2) {throw "$Role blocked before $leg."}
        }
    }
    $aim=$Target.aim
    foreach ($adjust in 0,.17,-.14) {
        $null=Invoke-ViewAim -Run $Dir -Role $Role -World @($aim.x,($aim.y+$adjust),$aim.z)
        $Pair=Wait-PairedWalkers $Dir $Pair
        $offer=$Pair[$Role].pairedShove.offer
        if ($Pair[$Role].vehicleAction.canPush -and $offer.truck -eq $v.truck -and
            $offer.generation -eq $v.generation -and (Get-FieldDistanceM $offer.point $aim) -lt .35) {
            return $Pair
        }
    }
    throw "No $Role H offer at the real panel."
}

# Send the two fixed 'push' requests together. Each client still uses its
# ordinary local input guard, H press, release and event log.
function Send-PairedPress($Dir,$Before,$Driver) {
    $logs=@{}
    $now=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/pair-shove").Trim() -cne $Driver -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop") -or !(Test-PairedPanel $Before $Driver)) {
        throw 'Missing an armed two-person push.'
    }
    foreach ($role in 'Host','Guest') {
        if ([math]::Abs($now-$Before[$role].atMs) -gt 850 -or [IO.File]::Exists("$Dir/$role.request")) {
            throw 'Stale or busy panel controls.'
        }
        $logs[$role]=[IO.FileInfo]::new("$Dir/$role.log").Length
        [IO.File]::WriteAllText("$Dir/$role.panel","push")
    }
    foreach ($role in 'Guest','Host') {
        if ([IO.File]::Exists("$Dir/stop")) {throw 'Paired H cancelled.'}
        [IO.File]::Move("$Dir/$role.panel","$Dir/$role.request")
    }
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt 6) {
        if ([IO.File]::Exists("$Dir/stop")) {throw 'Stopped during paired H.'}
        [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
        Start-Sleep -Milliseconds 125
        $acks=0
        foreach ($role in 'Host','Guest') {
            $stream=[IO.File]::Open("$Dir/$role.log",'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
            try {
                $stream.Position=$logs[$role]
                $reader=[IO.StreamReader]::new($stream)
                try {$lines=$reader.ReadToEnd()} finally {$reader.Dispose()}
            } finally {$stream.Dispose()}
            if ($lines -match 'check .*missed|check .*cancelled|check rejected') {throw "Missed $role push."}
            if ($lines -match 'check push released') {$acks++}
        }
        if ($acks -eq 2) {return}
    }
    throw 'Missing two distinct H releases.'
}

function Invoke-PairedShove([string]$Dir,[ValidateSet('Host','Guest')]$Driver) {
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/pair-shove").Trim() -cne $Driver -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop")) {throw 'Requires supervised Controls -PairShove.'}
    $other=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $null=Invoke-ControlExit $Dir $Driver
    $start=Invoke-ControlExit $Dir $other
    $pair=Wait-PairedWalkers $Dir $start
    Save-RescueCheckpoint $Dir 'pair-shove-plan' $pair
    $end=$null
    foreach ($candidate in 'front','rear') {
        $a=$pair.Host.pairedShove[$candidate]
        $b=$pair.Guest.pairedShove[$candidate]
        if (!$a -or !$b) {continue}
        foreach ($point in $a,$b) {
            foreach ($key in 'turn','corner','stand','aim','normal') {
                if (!(Test-RescuePoint $point[$key])) {throw 'Incomplete parked panel survey.'}
            }
        }
        if ((Get-FieldDistanceM $a.stand $b.stand) -ge .9 -and (Get-FieldDistanceM $a.aim $b.aim) -ge .9) {
            $end=$candidate
            break
        }
    }
    if (!$end) {throw 'No pair of measured standable patches on one panel.'}
    foreach ($role in $Driver,$other) {
        $pair=Move-PairedPusher $Dir $pair $role $pair[$role].pairedShove[$end]
    }
    $before=Wait-PairedWalkers $Dir $pair
    Save-RescueCheckpoint $Dir 'pair-shove-before' $before
    Send-PairedPress $Dir $before $Driver
    $after=Wait-FieldFact $Dir 'overlapping braces followed by both releases' {param($s)
        foreach ($role in 'Host','Guest') {
            $b=$s[$role].pairedShove.braces
            if ($s[$role].atMs -lt $before[$role].atMs+1400 -or $b.Count -ne 2 -or
                @($b|Where-Object {$_.releases -ne 1 -or $_.weight -gt .01}).Count) {return $false}
        }
        Test-FieldParked $s
    }
    Save-RescueCheckpoint $Dir 'pair-shove-after' $after
    $proof=Measure-PairedShove $before $after $Driver
    $proof.panel=$end
    return $proof
}
