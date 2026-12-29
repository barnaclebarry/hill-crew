#Requires -Version 7.2
# A seated driver's guarded input only. A valid approach is insufficient
# without the independent paired release, landing and jointed body checks.
function Measure-ImpactApproach($Start,$Rolling,$Stopped) {
    Set-StrictMode -Version Latest
    $a=$Start.Host.impact.approach
    $b=$Rolling.Host.impact.approach
    $c=$Stopped.Host.impact.approach
    foreach ($m in $a,$b,$c) {
        foreach ($key in 'ready','Started','Coasting','Braking','Stopped','Cut') {
            if ($m[$key] -isnot [bool]) {throw 'Missing brake route state.'}
        }
        if ($m.Cut -or $m.Braking -or !(Test-ImpactInteger $m.strip) -or $m.strip -ne 100 -or
            !(Test-ImpactInteger $m.Held)) { throw 'Interrupted or unsurveyed approach.' }
        $keys=$m.controls
        foreach ($value in $m.Peak,$m.Release,$m.Distance,$m.Approach,$m.Pedal,$m.Power,
            $keys.Power,$keys.Pedal,$keys.Steering) {
            if (!(Test-ImpactNumber $value)) {throw 'Invalid measured brake approach.'}
        }
        if ($keys.Neutral -isnot [bool] -or !$keys.Neutral -or $keys.Gas -isnot [bool] -or $keys.Gas -or
            $keys.Brake -isnot [bool] -or $keys.Brake -or [math]::Abs($keys.Steering) -ge .05 -or
            $keys.Power -lt 0 -or $keys.Power -gt .05 -or $keys.Pedal -lt 0 -or $keys.Pedal -gt .05) {
            throw 'Driver controls not neutral before or after a guarded key press.'
        }
    }
    foreach ($role in 'Guest','Host') {
        $s=$Start[$role]; $r=$Rolling[$role]; $e=$Stopped[$role]
        if ($r.run -cne $s.run -or $r.pid -ne $s.pid -or $r.me -ne $s.me -or
            $r.atMs -le $s.atMs -or $r.atMs -ge $e.atMs -or $r.tick -le $s.tick -or $r.tick -ge $e.tick -or
            !$r.crew -or !$r.both -or $r.paused -or !$r.impact.deck -or $r.impact.launches -or
            $r.impact.truck -ne $s.impact.truck -or $r.impact.generation -ne $s.impact.generation) {
            throw 'Changed rider or truck during the brake approach.'
        }
    }
    $rider=$Stopped.Guest.impact
    if ($rider.local -isnot [bool] -or !$rider.local -or $rider.trigger.cause -cne 'Brake' -or
        !(Test-ImpactNumber $rider.trigger.brake) -or $rider.trigger.brake -lt .45 -or $rider.trigger.brake -gt 1) {
        throw 'No independent rider brake at the physical release.'
    }
    if (!$a.ready -or $a.Started -or $a.Coasting -or $a.Stopped -or $a.Held -or $a.Peak -or
        $a.Power -or $a.Pedal -or $b.Power -le .05 -or $b.Power -gt 1 -or $b.Power -ne $c.Power -or
        $b.ready -or !$b.Started -or !$b.Coasting -or $b.Stopped -or $b.Approach -or $b.Pedal -or
        $b.Held -lt 1 -or $b.Held -gt 2250 -or $b.Distance -le 0 -or $b.Distance -gt 3 -or
        $b.Release -lt 3 -or $b.Release -gt $b.Peak+.01 -or $c.ready -or !$c.Started -or $c.Coasting -or
        !$c.Stopped -or $c.Release -ne $b.Release -or $c.Distance -ne $b.Distance -or $c.Held -ne $b.Held -or
        $c.Peak -lt $b.Peak -or $c.Peak -gt 4.25 -or $c.Approach -lt 3 -or $c.Approach -gt $c.Peak+.01 -or
        $c.Pedal -lt .45 -or $c.Pedal -gt 1) { throw 'Missing measured throttle, release or brake.' }
    [ordered]@{strip=$c.strip;heldMs=$c.Held;releaseM=$c.Distance;releaseMps=$c.Release
        approachMps=$c.Approach;peakMps=$c.Peak;throttle=$c.Power;pedal=$c.Pedal;remotePedal=$rider.trigger.brake}
}

function Test-ImpactApproach {
    if (!('HillCrew.Local.ImpactPulse' -as [type])) { Add-Type -LiteralPath "$PSScriptRoot/ImpactPulse.cs" }
    $count=0
    # Observed stock coast. The first motion row was 0.128 m beyond the
    # W release. After 300 ms it still had >3 m/s, but the old 400+100 ms
    # scheduling and key delay on top of neutral confirmation was too slow.
    foreach ($case in 'timely','old-delay','early','missing','expired','lost-rider') {
        $pulse=[HillCrew.Local.ImpactPulse]::new()
        for ($t=0;$t -le 2187;$t+=100) {
            $s=[math]::Max(0.,($t-567)/1620.)
            if (!$pulse.Allow((1000+$t),($t -eq 0),$false,$true,(2.57857*$s*$s),0,1,
                (3.21612*$s),(3.1826*$s),0)) {throw 'Throttle simulation cut.'}
        }
        if ($pulse.Allow(3187,$false,$false,$true,2.57857,0,1,3.21612,3.1826,0) -or
            !$pulse.Coasting -or $pulse.Cut -or $pulse.AwaitingBrake(3287)) {
            throw 'Brake available without throttle release.'
        }
        if ($case -ceq 'early') { $pulse.ThrottleUp(3266) }
        elseif ($case -cne 'missing') { $pulse.ThrottleUp(3287) }
        $now=3527
        $metres=3.7243; $speed=3.19753; $forward=3.1948
        if ($case -ceq 'old-delay') {
            $now=3777; $metres=4.5481; $speed=2.81358; $forward=2.7926
        } elseif ($case -ceq 'expired') { $now=4088 }
        if ($pulse.AwaitingBrake($now) -ne ($case -cin 'timely','old-delay','lost-rider')) {
            throw "Incorrect confirmed neutral window $case."
        }
        $ok=$pulse.Allow($now,$true,$true,($case -cne 'lost-rider'),$metres,0,1,$speed,$forward,0)
        if ($ok -ne ($case -ceq 'timely') -or $pulse.Cut -eq $ok -or $pulse.AwaitingBrake($now)) {
            throw "Invalid guarded brake edge $case."
        }
        $count++
    }
    # The stocked downhill start pitched through 10.414 degrees while
    # tracking straight within 23 mm. A 0.98344 raw dot cut a valid drive.
    $elevation=[math]::Sin(-10.414*[math]::PI/180)
    foreach ($case in 'downhill','uphill','off-axis','roll','steep','invalid','backward') {
        $along=.98344; $pitch=$elevation; $up=.974
        switch ($case) {
            'uphill' {$pitch=-$pitch}
            'off-axis' {$along=.98*[math]::Sqrt(1-$pitch*$pitch)}
            'roll' {$up=.88}
            'steep' {$pitch=-.49; $along=[math]::Sqrt(1-$pitch*$pitch); $up=$along}
            'invalid' {$pitch=[float]::NaN}
            'backward' {$along=-$along}
        }
        $cos=[HillCrew.Local.ImpactPulse]::Heading($along,$pitch,$up)
        $pulse=[HillCrew.Local.ImpactPulse]::new()
        $allowed=$pulse.Allow(1000,$true,$false,$true,0,0,$cos,0,0,0)
        if ($case -cin 'downhill','uphill') {
            if (!$allowed -or [math]::Abs($cos-.99991) -gt .00002) {throw "Lost straight $case approach."}
        } elseif ($allowed -or !$pulse.Cut) {throw "Invalid heading survived $case."}
        $count++
    }
    # 0.8 s to engage, then the low-gear acceleration recorded on the cabin
    # straight. Continue beyond the original pulse as a software case only.
    foreach ($case in 'normal','missing','long','stale','distance','speed','angle','slip','reverse',
        'duplicate','throttle','slow','delay','pedal','change','late','repress') {
        $pulse=[HillCrew.Local.ImpactPulse]::new()
        if (!$pulse.Allow(1000,$true,$false,$true,0,0,1,0,0,0)) {throw 'Suppressed initial W.'}
        $time=1000
        do {
            $time+=50
            $t=[math]::Max(0.,($time-1800)*.001)
            $z=1.55*$t*$t; $v=3.1*$t
            $x=0; $cos=1; $pedal=0; $fresh=$true; $press=$false
            switch ($case) {
                'missing' {$fresh=$false}
                'stale' {$time+=230}
                'distance' {$z=3.1}
                'long' {$z=$v=0}
                'speed' {$v=4.3}
                'angle' {$cos=.98}
                'slip' {$x=.5}
                'reverse' {$v=-.3}
                'duplicate' {$press=$true}
                'throttle' {$pedal=1}
            }
        } while ($time -lt 3400 -and $pulse.Allow($time,$press,$false,$fresh,$z,$x,$cos,[math]::Abs($v),$v,$pedal))
        if ($case -cin 'normal','slow','delay','pedal','change','late','repress') {
            if ($pulse.Cut -or !$pulse.Coasting -or $pulse.Release -lt 3.6 -or
                $pulse.Held -ne 2000) {throw 'Incorrect measured throttle release.'}
            $pulse.ThrottleUp($time+80)
            $time+=200
            $z+=.72
            $speed=3.4
            if ($case -ceq 'slow') {$speed=2.9}
            if ($case -ceq 'delay') {$time+=800}
            if ($pulse.Allow($time,$true,$true,$true,$z,0,1,$speed,$speed,0)) {
                $fresh=$case -cne 'change'
                $pedal=if ($case -ceq 'pedal') {.08} else {.9}
                for ($i=1;$i -le 22;$i++) {
                    $v=if ($case -ceq 'late') {1} else {[math]::Max(.1,3.4-.9*$i)}
                    $z+=$v*.1
                    if (!$pulse.Allow(($time+100*$i),$false,$true,$fresh,$z,0,1,$v,$v,$pedal)) { break }
                }
            }
        }
        if ($case -cin 'normal','repress') {
            if (!$pulse.Stopped -or $pulse.Cut -or $pulse.Braking -or
                $pulse.Allow(3600,$true,($case -ceq 'repress'),$true,0,0,1,0,0,0)) { throw 'Unbounded input sequence.' }
        } elseif (!$pulse.Cut -or $pulse.Stopped) { throw "Accepted unsafe approach $case." }
        $count++
    }
    # Host's lastConfirmedInput was flat at zero even when the other
    # client saw a full pedal. Replay the measured W, neutral and S order,
    # including a frame of latency. No pass on either source by itself.
    foreach ($case in 'applied','old-gas','no-W','no-throttle','late-W','late-throttle','no-S',
        'no-pedal','split','steer','combined','nonfinite') {
        $pulse=[HillCrew.Local.ImpactPulse]::new()
        $none=[HillCrew.Local.ImpactDriveInput]::new($false,$false,0,0,0)
        $init=if ($case -ceq 'old-gas') {[HillCrew.Local.ImpactDriveInput]::new($false,$false,1,0,0)}else{$none}
        $held=$pulse.Driver(1000,$true,$false,$true,0,0,1,0,0,$init)
        for ($i=1;$held -and $i -le 22;$i++) {
            $t=[math]::Max(0.,($i-6)/16.)
            $drive=[HillCrew.Local.ImpactDriveInput]::new(($case -cne 'no-W'),[bool]($case -ceq 'combined'),
                [int]($i -gt 1 -and $case -cne 'no-throttle'),0,0)
            $held=$pulse.Driver((1000+100*$i),$false,$false,$true,(2.55*$t*$t),0,1,(3.2*$t),(3.17*$t),$drive)
        }
        if ($pulse.Coasting) {
            $pulse.ThrottleUp(3280)
            $neutral=[HillCrew.Local.ImpactDriveInput]::new(($case -ceq 'late-W'),$false,
                [int]($case -ceq 'late-throttle'),0,0)
            $held=$pulse.Driver(3400,$true,$true,$true,3.19,0,1,3.28,3.26,$neutral)
            $metres=3.19
            for ($i=1;$held -and $i -le 6;$i++) {
                $v=3.27-.49*$i
                $metres+=$v*.1
                $pedal=if ($case -ceq 'nonfinite') {[float]::NaN} else {[int]($case -cne 'no-pedal' -and $i -gt 1)}
                $brake=[HillCrew.Local.ImpactDriveInput]::new($false,
                    ($case -cne 'no-S' -and ($case -cne 'split' -or $i -eq 1)),$false,$pedal,
                    (.06*[int]($case -ceq 'steer')))
                $held=$pulse.Driver((3400+100*$i),$false,$true,$true,$metres,0,1,$v,$v,$brake)
            }
        }
        if ($pulse.Stopped -ne ($case -ceq 'applied') -or $pulse.Cut -eq $pulse.Stopped -or
            ($pulse.Stopped -and ($pulse.Power -ne 1 -or $pulse.Pedal -ne 1))) {
            throw "Unverified native control correlation $case."
        }
        $count++
    }
    $sequence=@(foreach ($i in 0..2) {
        $a=@{ready=$i -eq 0;strip=100;Started=$i -gt 0;Coasting=$i -eq 1;Braking=$false;Stopped=$i -eq 2
            Cut=$false;Peak=3.72*[int]($i -gt 0);Release=3.67*[int]($i -gt 0);Distance=2.24*[int]($i -gt 0)
            controls=@{Gas=$false;Brake=$false;Power=0;Pedal=0;Steering=0;Neutral=$true}
            Held=2000*[int]($i -gt 0);Power=[int]($i -gt 0);Approach=3.4*[int]($i -eq 2);Pedal=.90*[int]($i -eq 2)}
        $p=@{}
        foreach ($role in 'Host','Guest') {
            $p[$role]=@{run='b'*32;me=1+[int]($role -eq 'Host');pid=20+[int]($role -eq 'Host')
                atMs=1000+2500*$i;tick=60+130*$i;crew=$true;both=$true;paused=$false
                impact=@{approach=$a;deck=$true;launches=[int]($i -eq 2);truck=52;generation=6
                    local=$role -ceq 'Guest';trigger=@{cause='Brake';brake=1}}}
        }
        $p
    })
    $ok=Measure-ImpactApproach $sequence[0] $sequence[1] $sequence[2]
    if ($ok.approachMps -ne 3.4 -or $ok.releaseM -ne 2.24 -or $ok.throttle -ne 1 -or
        $ok.pedal -ne .9 -or $ok.remotePedal -ne 1) {throw 'Lost measured approach.'}
    $json=$sequence|ConvertTo-Json -Depth 10 -Compress
    $count++
    foreach ($edit in @(
        {$bad[0].Host.impact.approach.strip=99}
        {$bad[0].Host.impact.approach.controls.Gas=$true}
        {$bad[1].Host.impact.approach.controls.Power=1}
        {$bad[1].Host.impact.approach.controls.Neutral=$false}
        {$bad[1].Host.impact.approach.Power=0}
        {$bad[2].Host.impact.approach.controls.Pedal=1}
        {$bad[2].Host.impact.approach.controls.Steering=.2}
        {$bad[2].Host.impact.approach.Power=.5}
        {$bad[2].Guest.impact.local=$false}
        {$bad[2].Guest.impact.trigger.cause='Impact'}
        {$bad[2].Guest.impact.trigger.brake=.44}
        {$bad[2].Guest.impact.trigger.brake=$null}
        {$bad[1].Host.impact.approach.Held=2300}
        {$bad[1].Host.impact.approach.Coasting=$false}
        {$bad[1].Host.impact.approach.Release=2.9}
        {$bad[1].Guest.tick=$bad[0].Guest.tick}
        {$bad[1].Guest.impact.truck++}
        {$bad[1].Guest.impact.deck=$false}
        {$bad[2].Host.impact.approach.Stopped=$false}
        {$bad[2].Host.impact.approach.Peak=4.3}
        {$bad[2].Host.impact.approach.Approach=2.9}
        {$bad[2].Host.impact.approach.Cut=$true}
        {$bad[2].Host.impact.approach.Pedal=.3}
    )){
        $bad=$json|ConvertFrom-Json -AsHashtable
        & $edit
        $rejected=$false
        try { $null=Measure-ImpactApproach $bad[0] $bad[1] $bad[2] } catch { $rejected=$true }
        if (!$rejected) { throw "Accepted unconfirmed approach $edit." }
        $count++
    }
    return $count
}
