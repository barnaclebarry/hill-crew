#Requires -Version 7.2
# A separate supervised variant. The host grants at most four bounded
# stock reverse presses. The in-game guard can release one early.
function Assert-BankOrigin($Start) {
    Set-StrictMode -Version Latest
    $m=$Start.Host.impact
    $b=$m.bank
    if ($Start.Host.mode -cne 'Driving' -or $Start.Guest.mode -cne 'Walking' -or
        !$m.authority -or !$m.loaded -or !$m.deck -or !$Start.Guest.impact.deck -or
        $b.ready -isnot [bool] -or !$b.ready -or $b.cut -isnot [bool] -or $b.cut -or
        !(Test-ImpactInteger $b.pulses) -or $b.pulses -ne 0 -or !(Test-ImpactInteger $b.floor) -or
        $b.floor -ne 57 -or !(Test-ImpactNumber $b.face) -or $b.face -lt 23.6 -or $b.face -gt 27.1 -or
        !(Test-ImpactNumber $b.south) -or [math]::Abs($b.south) -gt .10 -or
        !(Test-ImpactNumber $b.offset) -or [math]::Abs($b.offset) -gt .10) {
        throw 'No clear surveyed Host lane or fixed stop at the measured south bank.'
    }
}

function Invoke-BankStop($Dir,$Start) {
    Assert-BankOrigin $Start
    $previous=$Start
    for ($i=1;$i -le 4;$i++) {
        if ([IO.File]::ReadAllText("$Dir/bank-stop") -cne 'south' -or
            ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
            [IO.File]::Exists("$Dir/stop")) {throw 'Inactive south course.'}
        Send-FieldAction $Dir Host reverse
        $pair=Wait-FieldFact $Dir 'bank pulse snapshot' {param($s)
            $s.Host.impact.bank.pulses -eq $i -and $s.Host.atMs -gt $previous.Host.atMs -and
                $s.Guest.atMs -gt $previous.Guest.atMs
        } 2
        foreach ($who in 'Host','Guest') {
            $v=$pair[$who]; $a=$Start[$who]
            if ($v.pid -ne $a.pid -or $v.run -cne $a.run -or $v.me -ne $a.me -or $v.mode -cne $a.mode -or
                !$v.crew -or !$v.both -or $v.paused -or $v.tick -le $previous[$who].tick -or
                $v.impact.truck -ne $a.impact.truck -or $v.impact.generation -ne $a.impact.generation) {
                throw 'Lost the paired bank session.'
            }
        }
        $b=$pair.Host.impact.bank
        if ($b.cut -or $pair.Host.impact.launches -or $pair.Guest.impact.launches -or $b.south -ge 21.5) {
            return $i
        }
        if (!$b.ready -or !$pair.Host.impact.loaded -or !$pair.Guest.impact.deck -or
            $b.south-$previous.Host.impact.bank.south -lt .5) {throw 'Bank approach stopped early.'}
        $previous=$pair
    }
    return 4
}

function Measure-BankStop($Start,$End,$Pulses) {
    Set-StrictMode -Version Latest
    Assert-BankOrigin $Start
    $b=$End.Host.impact.bank
    $hit=$End.Guest.impact
    $launch=$Start.Guest.roof.world.z-$hit.contact.z
    foreach ($n in $b.south,$b.face,$b.offset,$b.peak,$hit.speedAtRelease.z,$launch) {
        if (!(Test-ImpactNumber $n)) {throw 'Invalid measured bank stop.'}
    }
    if ($hit.cause -cnotin 'Impact','Brake' -or $hit.speedAtRelease.z -gt -3 -or
        $launch -lt 21.75 -or $launch -gt 24.15 -or $b.south -lt 22.6 -or $b.south -gt 24.65 -or
        $b.face -ne $Start.Host.impact.bank.face -or $b.floor -ne 57 -or [math]::Abs($b.offset) -gt .70 -or
        $b.peak -lt 3 -or $b.peak -gt 6.5 -or !(Test-ImpactInteger $b.pulses) -or $b.pulses -ne $Pulses -or
        $Pulses -lt 1 -or $Pulses -gt 4 -or $b.cut -isnot [bool] -or !$b.cut) {
        throw 'No verified on-course physical stop and release.'
    }
    # Report the actual trigger. A qualifying brake is never credited as
    # an Impact without a fresh native hard impact and measured delta.
    $result=Measure-ImpactTrial $Start $End Guest Host $hit.cause
    $result.bank=[ordered]@{pulses=$Pulses;peakMps=$b.peak;faceM=$b.face;launchM=$launch;stopM=$b.south;
        deltaMps=$hit.trigger.delta;deceleration=$hit.trigger.deceleration;nativeHard=$hit.trigger.hard}
    return $result
}

# Independent software fixtures. No markers, input or in-game physics.
function Test-BankStopFixtures($Start,$End) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    if (!('HillCrew.Local.BankStopCourse' -as [type])) {
        Add-Type -LiteralPath "$PSScriptRoot/BankStopCourse.cs"
    }
    function Probe([long]$Time,[float]$South,[float]$Speed,[bool]$Deck=$true,[float]$Offset=0) {
        $x=-1059.582+.02*$South+$Offset
        $y=162.076+[HillCrew.Local.BankStopCourse]::Rise($South)
        $course.Sample($Time,$Deck,$x,$y,(-433.44-$South),-.024,.999,$Speed,$Speed)
    }
    $count=0
    foreach ($break in 'none','offset','stale','missing','jump','speed','wrong-spawn','extra') {
        $course=[HillCrew.Local.BankStopCourse]::new()
        if ($break -eq 'wrong-spawn') {
            if ((Probe 1000 0 0 $true .2) -or $course.Allow(1000,$true)) {throw 'Armed from another start.'}
        } else {
            if (!(Probe 1000 0 0) -or !$course.Allow(1000,$true)) {throw 'Valid start blocked.'}
            switch ($break) {
                'offset' { $null=Probe 1100 .15 3 $true .8 }
                'stale' { $null=$course.Allow(1226,$false) }
                'missing' { $null=Probe 1100 0 0 $false }
                'jump' { $null=Probe 1100 4 2 }
                'speed' { $null=Probe 1100 .44 6.6 }
                'extra' { foreach ($k in 1..4) { $null=$course.Allow(1000+$k,$true) } }
                'none' {
                    foreach ($k in 1..58) {
                        $t=1000+100*$k
                        if (!(Probe $t ($k*.40) 4) -or !$course.Allow($t,($k -in 20,40))) {
                            throw "Unexpected release at $k."
                        }
                    }
                    $null=Probe 6900 23.4 .62
                }
            }
        }
        if (!$course.Cut -or $course.Allow(7000,$true)) {throw "Unbounded bank pilot: $break"}
        $count++
    }
    $Start.Host.impact.bank=@{floor=57;face=25.7;south=0;offset=0;ready=$true;cut=$false;pulses=0}
    $Start.Guest.roof=@{world=@{z=25}}
    $End.Host.impact.bank=@{floor=57;face=25.7;south=23.4;peak=4.5;offset=.1;cut=$true;pulses=3}
    foreach ($side in 'Host','Guest') {
        $End[$side].impact.speedAtRelease.z=-4.2
        $Start[$side].impact.grip=$false
        $End[$side].impact.trigger.grip=$false
        $End[$side].impact.grips=0
    }
    $confirmed=Measure-BankStop $Start $End 3
    if ($confirmed.cause -cne 'Brake' -or $confirmed.bank.nativeHard) {throw 'Wrong brake classification.'}
    foreach ($side in 'Host','Guest') {
        $End[$side].impact.cause='Impact'
        $End[$side].impact.trigger.cause='Impact'
        $End[$side].impact.trigger.hard=$true
    }
    $confirmed=Measure-BankStop $Start $End 3
    if ($confirmed.cause -cne 'Impact' -or !$confirmed.bank.nativeHard) {throw 'Missing hard impact.'}
    $copy=@{start=$Start;end=$End}|ConvertTo-Json -Depth 12 -Compress
    foreach ($script in @(
        {$case.start.Host.impact.bank.floor=56}
        {$case.start.Host.impact.bank.face=0}
        {$case.end.Host.impact.bank.south=20}
        {$case.end.Host.impact.bank.pulses=5}
        {$case.end.Host.impact.bank.cut=$false}
        {$case.end.Guest.impact.speedAtRelease.z=2}
        {$case.end.Guest.impact.contact.z=14}
        {$case.end.Guest.impact.trigger.hard=$false}
        {$case.end.Guest.impact.supported=$false}
        {$case.end.Host.impact.offs=0}
    )) {
        $case=$copy|ConvertFrom-Json -AsHashtable
        & $script
        $refused=$false
        try { $null=Measure-BankStop $case.start $case.end 3 } catch { $refused=$true }
        if (!$refused) { throw "Accepted unsafe or unconfirmed bank stop $script" }
        $count++
    }
    return $count+2
}
