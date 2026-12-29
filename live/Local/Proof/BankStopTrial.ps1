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

function Test-BankParkRequest($Pair) {
    if (!$Pair -or $Pair.Host.mode -cne 'Driving' -or $Pair.Guest.mode -cne 'Walking' -or
        $Pair.Host.paused -or $Pair.Guest.paused -or !$Pair.Host.both -or !$Pair.Guest.both) {return $false}
    $a=$Pair.Host.impact;$b=$Pair.Guest.impact;$gate=$a.bank.hold;$hit=$b.trigger
    $a.authority -and !$b.authority -and $a.truck -eq $Pair.Host.current -and $b.truck -eq $a.truck -and
        $a.generation -and $a.generation -eq $b.generation -and $a.driver -eq $Pair.Host.me -and
        $b.rider -eq $Pair.Guest.me -and $a.active -and $b.active -and $a.launches -eq 1 -and
        $b.launches -eq 1 -and $a.id -and $a.id -eq $b.id -and !$a.loaded -and !$b.loaded -and
        $a.cause -ceq $b.cause -and $hit.cause -ceq $b.cause -and
        (($b.cause -ceq 'Brake' -and $hit.brake -ge .45 -and $hit.delta -ge 1.6 -and $hit.deceleration -ge 13) -or
         ($b.cause -ceq 'Impact' -and $hit.hard -and $hit.delta -ge 1.8)) -and
        $a.bank.cut -and $gate.mayPark -and $gate.neutral -and !$gate.ParkRequested -and
        !$gate.Failed -and !$gate.key -and !$gate.latch -and $gate.lever -lt .05
}

function Test-BankHeld($p) {
    if (!$p) {return $false}
    foreach ($v in $p.mayPark,$p.neutral,$p.key,$p.latch,$p.ParkRequested,$p.KeySeen,$p.Latched,$p.Failed) {
        if ($v -isnot [bool]) {return $false}
    }
    $p.ParkRequested -and $p.KeySeen -and $p.Latched -and $p.neutral -and !$p.mayPark -and
        !$p.Failed -and !$p.key -and $p.latch -and (Test-ImpactNumber $p.lever) -and
        $p.lever -ge .5 -and $p.lever -le 1 -and (Test-ImpactInteger $p.HeldMs) -and $p.HeldMs -ge 500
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
    if (!(Test-BankHeld $b.hold)) {throw 'Missing stock parking brake and continuous on-course rest.'}
    # Report the actual trigger. A qualifying brake is never credited as
    # an Impact without a fresh native hard impact and measured delta.
    $result=Measure-ImpactTrial $Start $End Guest Host $hit.cause
    $result.bank=[ordered]@{pulses=$Pulses;peakMps=$b.peak;faceM=$b.face;launchM=$launch;stopM=$b.south;
        deltaMps=$hit.trigger.delta;deceleration=$hit.trigger.deceleration;nativeHard=$hit.trigger.hard
        heldMs=$b.hold.HeldMs}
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
                    # A measured late reverse release leaves the driver neutral while
                    # sliding within the bank strip. A brake may never cause the fall.
                    $course.Observe(6900,$false,$true,$false,$false,0,23.44,.01,1.82)
                    if ($course.Park(6900,$true,$true,23.44,.01,1.82)) {throw 'Early park.'}
                    $course.Observe(6960,$true,$true,$false,$false,0,23.51,.16,1.73)
                    if (!$course.Park(6960,$false,$true,23.51,.16,1.73) -or
                        $course.Park(6960,$true,$false,23.51,.16,1.73) -or
                        $course.Park(6960,$true,$true,23.51,.71,1.73) -or
                        $course.Park(6960,$true,$true,23.51,.16,2.1) -or
                        $course.Park(7186,$true,$true,23.51,.16,1.73)) {throw 'Missing or unsafe park permit.'}
                    $course.Observe(7200,$true,$true,$false,$false,0,23.63,.51,.69)
                    if (!$course.Park(7200,$true,$true,23.63,.51,.69) -or
                        $course.Park(7201,$true,$true,23.63,.51,.69)) {throw 'Not a single press.'}
                    $course.Observe(7250,$true,$true,$true,$false,0,23.63,.54,.62)
                    $course.Observe(7300,$true,$true,$true,$true,1,23.63,.57,.53)
                    foreach ($t in 7400,7500,7600,7700,7800,7900) {
                        $course.Observe($t,$true,$true,$false,$true,1,23.63,.67,.05)
                    }
                    if (!$course.KeySeen -or !$course.Latched -or $course.Failed -or $course.HeldMs -ne 500) {
                        throw 'No latched physical hold.'
                    }
                    $course.Observe(8000,$true,$true,$false,$true,1,23.47,.73,.33)
                    if (!$course.Failed -or $course.HeldMs) {throw 'Ignored roll back out of lane.'}
                    $count+=5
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
    $End.Host.impact.bank.hold=@{neutral=$true;key=$false;latch=$true;lever=1;ParkRequested=$true;KeySeen=$true
        Latched=$true;Failed=$false;HeldMs=500;mayPark=$false}
    $during=$End|ConvertTo-Json -Depth 12 -Compress|ConvertFrom-Json -AsHashtable
    $during.Host.impact.active=$during.Guest.impact.active=$true
    $during.Host.impact.bank.hold=@{neutral=$true;key=$false;latch=$false;lever=0;ParkRequested=$false
        Failed=$false;mayPark=$true}
    if (!(Test-BankParkRequest $during)) {throw 'Missed a verified physical release.'}
    $during.Guest.impact.trigger.delta=1.59
    if (Test-BankParkRequest $during) {throw 'Parking key anticipated the launch.'}
    $during.Guest.impact.trigger.delta=3
    $during.Host.impact.loaded=$true
    if (Test-BankParkRequest $during) {throw 'Parking with a loaded roof.'}
    $count+=3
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
        {$case.end.Host.impact.bank.offset=1.916}
        {$case.end.Host.impact.bank.hold.latch=$false}
        {$case.end.Host.impact.bank.hold.KeySeen=$false}
        {$case.end.Host.impact.bank.hold.lever=.49}
        {$case.end.Host.impact.bank.hold.HeldMs=499}
        {$case.end.Host.impact.bank.hold.Failed=$true}
        {$case.end.Host.impact.bank.hold.key=$true}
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
