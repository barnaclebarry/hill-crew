#Requires -Version 7.2
# One marked Host reverse from the original cross slope per clean session.
# These standing comparisons do not certify the separate hanging tests.
function Get-BankLoadCase($Dir,$Driver,$Terrain) {
    if (![IO.File]::Exists("$Dir/bank-load")) { return }
    $kind=[IO.File]::ReadAllText("$Dir/bank-load")
    if ($Driver -cne 'Host' -or $Terrain -cne 'Roof' -or
        $kind -cnotin 'Empty','Center','Uphill','Downhill' -or
        [IO.File]::ReadAllText("$Dir/load") -cne 'observe' -or
        [IO.File]::Exists("$Dir/impact") -or [IO.File]::Exists("$Dir/exposure") -or
        [IO.File]::Exists("$Dir/bank-stop")) {throw 'Wrong cross-slope route.'}
    $kind
}

function Set-BankLoadStance($Dir,$Kind) {
    Send-FieldAction $Dir Guest crouch
    $s=Wait-FieldFact $Dir 'measured roof for short steps' {param($p)
        $p.Guest.roof.crouched -and $p.Host.roof.crouched -and (Test-FieldParked $p) -and $p.Guest.bankLoad.guide
    }
    for ($i=0;$i -le 6;$i++) {
        $roof=$s.Guest.roof
        $g=$s.Guest.bankLoad.guide
        if (!$g -or !$g.safe -or $s.Guest.bankLoad.test -cne $Kind -or !$roof.crouched -or
            !(Test-TerrainContact $roof)) { throw 'Missing supported crouch step.' }
        $aim=if ($g.reached) {$g.along} else {$g.direction}
        Assert-TerrainPoint $aim
        if ($aim.y -ne 0 -or [math]::Abs(1-$aim.x*$aim.x-$aim.z*$aim.z) -gt .002) {throw 'Invalid stance heading.'}
        Set-TerrainHeading $Dir Guest $roof.root $aim.x $aim.z
        if ($g.reached) {
            Send-FieldAction $Dir Guest crouch
            $final=Wait-FieldFact $Dir 'paired standing rider at the measured position' {param($p)
                (Test-FieldParked $p) -and !$p.Guest.roof.crouched -and !$p.Host.roof.crouched -and
                (Test-TerrainContact $p.Guest.roof) -and (Test-TerrainContact $p.Host.roof) -and
                (Get-TerrainGap $p.Guest.roof.point $p.Host.roof.point) -lt .18
            }
            return @{steps=$i;local=$final.Guest.roof.point;target=$g.target}
        }
        if ($i -eq 6) {break}
        Send-FieldAction $Dir Guest step-forward
        $s=Wait-TerrainStep $Dir Guest Host $s roof
        Save-RescueCheckpoint $Dir "bank-step-$i" $s
    }
    throw 'Could not reach the selected standing spot.'
}

function Test-BankPosition($Body,$Kind) {
    if ($Kind -ceq 'Empty') {return}
    $a=$Body.riders[0]
    $m=$a.result
    if (!$a.feet -or $a.grip -or $a.hanging -or !$m -or
        ($Kind -ceq 'Center' -and [math]::Abs($m.lateral) -gt .20) -or
        ($Kind -ceq 'Uphill' -and ($m.lateral -lt .40 -or $m.moment -ge 0)) -or
        ($Kind -ceq 'Downhill' -and ($m.lateral -gt -.40 -or $m.moment -le 0))) {
        throw "Not a standing $Kind load on the positive bank."
    }
}

function Invoke-BankLoadDrive($Dir,$Kind,$Loaded) {
    $initial=$Loaded[-1].views[1]
    $body=$initial.riderLoad
    if (!$body.owner -or $initial.bankLoad.test -cne $Kind -or !$initial.bankLoad.ready -or
        $initial.bankLoad.pressed -or $initial.bankLoad.strip -ne 18 -or
        (Get-RiderWheelTotals $body.wheels).bank -lt 4) {throw 'No fresh clear cabin slope and owner.'}
    Test-BankPosition $body $Kind
    Send-FieldAction $Dir Host reverse
    $settled=Read-RiderLoadWindow $Dir Guest Host ($Kind -cne 'Empty')
    $after=$settled[-1].views[1]
    $support=if ($Kind -ceq 'Empty') {'Empty'} else {'Roof'}
    $null=Measure-RiderLoadWindow $settled $support
    if (!$after.bankLoad.pressed -or !$after.bankLoad.cut -or $after.bankLoad.test -cne $Kind -or
        $after.bankLoad.peak -lt 1 -or $after.atMs -le $initial.atMs -or
        $after.riderLoad.removed -ne $body.removed -or !$after.riderLoad.owner -or
        $after.riderLoad.generation -ne $body.generation -or $after.riderLoad.truck -ne $body.truck -or
        (Get-TerrainGap $body.position $after.riderLoad.position) -lt .5) {throw 'No valid single pulse and full stop.'}
    @{peakMps=$after.bankLoad.peak;stopMps=$after.riderLoad.speed;frames=$settled.Count;strip=$after.bankLoad.strip}
}

# Use the first continuous above-threshold interval. Each authority frame
# pairs to a distinct nearest-time witness. Never bridge an interruption.
function Get-BankMotionRows($Tracks,$Kind) {
    $local=$Tracks.Guest; $owner=$Tracks.Host
    $at=0; $last=-1; $started=$false; $finished=$false; $seen=0
    $rows=[Collections.Generic.List[object]]::new()
    foreach ($side in 'Guest','Host') {
        $base=$Tracks[$side][0]; $bearing=$Kind -cne 'Empty'
        if ($base.riderLoad.speed -gt .10 -or $Tracks[$side][-1].riderLoad.speed -gt .10) {throw 'Missing parked endpoints.'}
        foreach ($s in $Tracks[$side]) {
            $r=$s.riderLoad
            if (!$r -or $r.errors -or $r.truck -ne $s.roof.truck -or $r.driver -ne $owner[0].me -or
                $r.generation -ne $s.roof.generation -or $r.removed -ne $base.riderLoad.removed -or
                $r.owner -ne ($side -ceq 'Host') -or $r.riders.Count -ne 1 -or
                $r.riders[0].player -ne $local[0].me -or $r.riders[0].attached -ne $bearing -or
                $s.roof.attached -ne $bearing -or $s.roof.releases -ne $base.roof.releases -or
                ($bearing -and ($s.roof.crouched -or !(Test-TerrainContact $s.roof) -or
                    $s.roof.point.y -lt 1.70 -or (Get-TerrainGap $base.roof.point $s.roof.point) -gt .24)) -or
                (!$bearing -and ($r.added -or $r.removed -or $r.riders[0].result))) {
                throw 'Lost roof stance, rider, vehicle or authority.'
            }
            if ($r.owner) { Test-BankPosition $r $Kind }
        }
    }
    foreach ($h in $owner) {
        $r=$h.riderLoad
        if ($r.speed -lt .6) {
            if ($started) {$finished=$true}
            continue
        }
        if ($finished -or $r.forward -gt -.5 -or $r.speed -gt 2.5) {throw 'Unexpected driving input or second pulse.'}
        $started=$true
        $seen++
        while ($at+1 -lt $local.Count -and
            [math]::Abs($local[$at+1].atMs-$h.atMs) -lt [math]::Abs($local[$at].atMs-$h.atMs)) { $at++ }
        $w=$local[$at]
        if ($last -eq $at -or [math]::Abs($w.atMs-$h.atMs) -gt 180) {continue}
        if (($rows.Count -and ($h.atMs-$rows[-1].views[1].atMs -gt 250 -or $w.atMs-$rows[-1].views[0].atMs -gt 250)) -or
            ($Kind -cne 'Empty' -and (Get-TerrainGap $h.roof.point $w.roof.point) -gt .24)) {
            throw 'Interrupted load or different footing on peer.'
        }
        $rows.Add(@{views=@($w,$h)})
        $last=$at
    }
    if (!$finished -or $rows.Count -lt 6 -or $rows.Count -lt .75*$seen -or
        $rows[-1].views[1].atMs-$rows[0].views[1].atMs -lt 750) {throw 'Missing paired sustained moving interval.'}
    $rows[0].observations=$seen
    $rows.ToArray()
}

function Measure-BankLoadPass($Tracks,[ValidateSet('Empty','Center','Uphill','Downhill')]$Kind) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $visible=Assert-TerrainPair $Tracks.Guest $Tracks.Host roof
    if ($Kind -cne 'Empty' -and !$visible) {throw 'No driver view of the standing rider.'}
    $rows=@(Get-BankMotionRows $Tracks $Kind)
    $contact=if ($Kind -ceq 'Empty') {'Empty'} else {'Roof'}
    $pass=Measure-RiderLoadWindow $rows $contact -Moving -Bank -Observations $rows[0].observations
    $start=$rows[0].views[1].atMs
    $end=0; $sum=0.; $bias=0.; $turn=0.; $force=0.; $bank=0.; $roll=0.; $maxError=0.; $peak=0.
    # Use the same onset and first 750 ms on every pass, including every
    # intermediate patch. Subsequent coasting still needs both contacts.
    while ($rows[$end].views[1].atMs-$start -lt 750 -or $pass.frames[$end].repeat) {$end++}
    $stations=@()
    for ($i=0;$i -le $end;$i++) {
        $f=$pass.frames[$i]; $r=$f.body; $w=$f.wheel
        if ($w.bank -lt 4 -or $w.lifted -or [math]::Abs($r.turn) -gt .05) {throw 'Missing supported positive cross-slope.'}
        if (!$f.repeat) {
            $stations+=$i
            $sum+=$w.sum; $bias+=$w.bias; $bank+=$w.bank; $roll+=$r.roll
            $peak=[math]::Max($peak,[double]$r.speed)
        }
        if ($Kind -ceq 'Empty') {continue}
        $m=$r.riders[0].result
        # The common bank reader checks each contact, axis and moment.
        $p=$m.applied; $c=$r.center; $axis=$r.front
        $torque=(($p.z-$c.z)*$axis.x-($p.x-$c.x)*$axis.z)*$m.force
        $errorNm=[math]::Abs($m.moment-$torque)
        if ((Get-TerrainGap $m.contact $rows[$i].views[1].roof.world) -gt .30) {throw 'Invalid supported contact.'}
        $maxError=[math]::Max($maxError,$errorNm)
        if (!$f.repeat) { $turn+=$torque; $force+=$m.force }
    }
    $length=Get-TerrainGap $pass.frames[0].body.position $pass.frames[$end].body.position
    if ($length -lt .50 -or $peak -lt 1 -or $stations.Count -lt 6) {throw 'No measured moving cross-slope segment.'}
    $count=$stations.Count
    $summary=[ordered]@{status='PASS';case=$Kind;run=$pass.first.run;samples=$count;travelM=$length;peakMps=$peak
        durationMs=$rows[$end].views[1].atMs-$start;bankDeg=$bank/$count;rollDeg=$roll/$count
        forceN=$force/$count;momentNm=$turn/$count;maxMomentErrorNm=$maxError
        wheelLoad=$sum/$count;rightMinusLeft=$bias/$count;observed=$visible}
    # Compare fixed time stations from the first 0.6 m/s sample. Require
    # distinct observations, then verify position, speed and slope too.
    $n=0; $prior=-1
    $frames=@(foreach ($t in 0,150,300,450,600,750) {
        while ($n+1 -lt $count -and [math]::Abs($rows[$stations[$n+1]].views[1].atMs-$start-$t) -lt
            [math]::Abs($rows[$stations[$n]].views[1].atMs-$start-$t)) { $n++ }
        if ($t -eq 750) {$n=$count-1}
        if ($prior -eq $n -or [math]::Abs($rows[$stations[$n]].views[1].atMs-$start-$t) -gt 120) {
            throw 'No independent reading at a required time station.'
        }
        $prior=$n
        $pass.frames[$stations[$n]]
    })
    @{result=$summary;frames=$frames}
}

function Compare-BankLoadPasses($Cases) {
    Set-StrictMode -Version Latest
    $seen=@{}
    $deltas=[ordered]@{}
    foreach ($kind in 'Empty','Center','Uphill','Downhill') {
        $case=$Cases[$kind]
        $id=$case.result.run
        if ($case.result.case -cne $kind -or $case.result.status -cne 'PASS' -or $seen[$id]) {
            throw 'Missing or repeated bank trial.'
        }
        $seen[$id]=$true
        if ($kind -cne 'Empty') { $deltas[$kind]=Compare-RiderPass $Cases.Empty $case -Moving }
    }
    $c=$deltas.Center; $up=$deltas.Uphill; $down=$deltas.Downhill
    if ($up.deltaRightMinusLeft -le $c.deltaRightMinusLeft -or $down.deltaRightMinusLeft -ge $c.deltaRightMinusLeft -or
        $up.deltaRollDeg -ge $c.deltaRollDeg -or $down.deltaRollDeg -le $c.deltaRollDeg -or
        $up.momentNm -ge $c.momentNm -or $down.momentNm -le $c.momentNm) {
        throw 'No opposing measured roll, moment and wheel-load shifts.'
    }
    [ordered]@{status='PASS';comparison='Standing';empty=$Cases.Empty.result;deltas=$deltas}
}

# A terrain receipt is written before the clients close. It is not an exit
# record, even when display cleanup later succeeded after a timeout.
function Get-BankLoadReceipt($Dir,[string]$Revision,[string]$Plugin) {
    Set-StrictMode -Version Latest
    . "$PSScriptRoot/../FieldFiles.ps1"
    . "$PSScriptRoot/../../../tools/Parallel/Candidate.ps1"
    if (![IO.File]::Exists("$Dir/stop") -or [IO.File]::Exists("$Dir/close-timeout.json") -or
        [IO.File]::Exists("$Dir/invalid-close.txt")) {
        throw 'Excluded bank run.'
    }
    $after=[IO.File]::ReadAllText("$Dir/after.json")|ConvertFrom-Json -AsHashtable
    if ($after.armed -isnot [bool] -or $after.armed -or $after.screenSettingsVerified -isnot [bool] -or
        !$after.screenSettingsVerified) {throw 'Unverified bank cleanup.'}
    foreach ($key in 'originalProfileFilesChanged','metadataChanged','newProfileFiles','disposableChanges',
        'modChanges','configChanges','cloudCacheChanges') {
        if ($after[$key] -isnot [long] -or $after[$key] -ne 0) { throw 'Missing or changed bank inventory.' }
    }
    Assert-FieldExit ([IO.File]::ReadAllText("$Dir/exits.json")|ConvertFrom-Json -AsHashtable) -Pair
    $v=[IO.File]::ReadAllText("$Dir/verdict.json")|ConvertFrom-Json
    Assert-FieldExit ($v.exitCodes|ConvertTo-Json -Compress|ConvertFrom-Json -AsHashtable) -Pair
    $result=[IO.File]::ReadAllText("$Dir/terrain-result.json")|ConvertFrom-Json
    if ($v.plugin -isnot [string] -or $v.plugin -cnotmatch '\A[0-9A-Fa-f]{64}\z' -or
        $v.revision -isnot [string] -or $v.runId -isnot [string] -or $v.runId -cne $result.movement.run -or
        $v.runId -cne (Split-Path -Leaf ([IO.Path]::TrimEndingDirectorySeparator($Dir))) -or
        $v.steamBuild -cne '27598189' -or $v.screenSettingsRestored -ne $after.resolutionRestored -or
        ($v.terrain|ConvertTo-Json -Depth 40 -Compress) -cne ($result|ConvertTo-Json -Depth 40 -Compress)) {
        throw 'Wrong bank completion receipt.'
    }
    if (!$Plugin) { $Plugin=$v.plugin }
    Assert-CrewPair $v $Revision $Plugin
    @{plugin=$Plugin;result=$result}
}

# Offline, only after four stopped runs from the same revision. Recompute
# directly from bounded paired streams, never from the reported means.
function Compare-CrewBankLoad([string]$Empty,[string]$Center,[string]$Uphill,[string]$Downhill) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $cases=@{}
    $plugin=''
    foreach ($kind in 'Empty','Center','Uphill','Downhill') {
        $dir=Get-Variable -Name $kind -ValueOnly
        if (!$dir -or ![IO.File]::Exists("$dir/stop")) {throw 'The trial must be closed.'}
        $revision=[IO.File]::ReadAllText("$dir/revision.txt").Trim()
        if ($kind -ceq 'Empty') { $pin=$revision }
        $receipt=Get-BankLoadReceipt $dir $pin $plugin
        $result=$receipt.result
        $plugin=$receipt.plugin
        if ($revision -cnotmatch '^[a-f0-9]{40}$' -or $revision -cne $pin -or
            [IO.File]::ReadAllText("$dir/mode.txt") -cne 'Controls' -or [IO.File]::ReadAllText("$dir/terrain") -cne 'Roof' -or
            (Get-BankLoadCase $dir Host Roof) -cne $kind -or $result.status -cne 'PASS' -or
            $result.bankStop.strip -ne 18 -or $result.bankStop.peakMps -lt 1 -or $result.bankStop.frames -lt 7 -or
            $result.bankStop.stopMps -gt .10 -or
            $result.driver -cne 'Host' -or $result.walker -cne 'Guest' -or $result.trial -cne 'Roof' -or
            $result.movement.case -cne $kind -or $result.movement.status -cne 'PASS') {throw 'Incompatible terrain receipt.'}
        $tracks=@{}
        foreach ($role in 'Guest','Host') {
            $path="$dir/$role.motion.ndjson"
            if ([IO.FileInfo]::new($path).Length -gt 64MB) {throw 'Unbounded bank recording.'}
            $tracks[$role]=@(Get-Content -LiteralPath $path | ForEach-Object {$_|ConvertFrom-Json -AsHashtable -Depth 12})
        }
        $cases[$kind]=Measure-BankLoadPass $tracks $kind
        if ($cases[$kind].result.run -cne $result.movement.run -or
            $cases[$kind].result.run -cne (Split-Path -Leaf ([IO.Path]::TrimEndingDirectorySeparator($dir))) -or
            $tracks.Host[0].roof.truck -ne $result.truck -or $tracks.Guest[0].roof.home -ne $result.home) {
            throw 'Mismatched terrain recording.'
        }
    }
    Compare-BankLoadPasses $cases
}

# Synthetic motion, load receipts and key-gate regression only.
function Test-BankLoadFixtures {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    . "$PSScriptRoot/Exercise.ps1"
    . "$PSScriptRoot/Rescue.ps1"
    . "$PSScriptRoot/CabinWalk.ps1"
    if (!('HillCrew.Local.BankLoadPilot' -as [type])) {
        Add-Type -LiteralPath "$PSScriptRoot/BankLoadPilot.cs"
    }
    $tests=0
    # Signed cabin, front-corner approaches in the truck's horizontal frame.
    # Center and Downhill turned early, reaching a wall at lateral 1.21 m.
    # Uphill made a 0.434 m short step before reversing. Mirror both sides.
    foreach ($sign in -1,1) {
        $car=@{x=0;y=0;z=0;id=8;owner=1;stock=@{
            right=@{x=.985;y=.173;z=-.003};facing=@{x=0;y=.018;z=.99984}}}
        $survey=@{cars=@($car,@{x=-5*$sign;y=0;z=.02;owner=2;id=9});motion=@{x=-3.37*$sign;y=0;z=.17}}
        $goal=@{x=1.55*$sign;y=0;z=1.38}
        $plan=@{start=@{Guest=$survey};walker='Guest';owner=1;truck=8;socket=1;goal=$goal}
        $ordinary=@(Get-CabinPath $plan)
        Set-RoofApproach $plan @{start=$goal} $false
        $path=@(Get-CabinPath $plan)
        if ($path.Count -ne 3 -or $path[-1] -ne $goal -or $ordinary[-1] -ne $goal) {
            throw 'Wrong measured bank approach.'
        }
        foreach ($pose in @(@(1.237,3.202),@(1.213,3.253),@(1.174,3.142))) {
            $before=@{x=$pose[0]*$sign;z=$pose[1]}
            $after=@{x=$before.x+.434*$sign;z=$before.z}
            $step=if ($sign -lt 0) {'step-left'} else {'step-right'}
            if (((Get-FieldDistanceM $before $ordinary[-2]) -le .36) -ne ($pose[0] -ne 1.174) -or
                (Get-FieldDistanceM $before $path[-2]) -le .36 -or
                (Get-RescueStep $before $path[-2] 0) -cne $step -or
                (Get-FieldDistanceM $after $path[-2]) -gt .36 -or
                (Get-RescueStep $after $path[-1] 0) -cne 'walk-back') {
                throw 'Did not clear the bank corner before reversing.'
            }
            $tests++
        }
    }
    # Replay the ordinary bank stop in the measured world heading,
    # translated to the target truck's origin. Reversing at this point
    # stalled against the fender twice. Mirror the same turn as well.
    foreach ($mirror in -1,1) {
        $car=@{x=0;y=0;z=0;id=8;owner=1;stock=@{
            right=@{x=.9847382;y=.17282966*$mirror;z=.02051047*$mirror}
            facing=@{x=-.02392714*$mirror;y=.017708689;z=.99955684}}}
        $survey=@{cars=@($car,@{x=4.9951*$mirror;y=.285;z=.1416;owner=2;id=9})
            motion=@{x=3.3676*$mirror;y=.15;z=.25082}}
        $goal=@{x=-1.5826*$mirror;y=-.26842;z=1.34253}
        $plan=@{start=@{Guest=$survey};walker='Guest';owner=1;truck=8;socket=1;goal=$goal}
        $ordinary=@(Get-CabinPath $plan)
        Set-RoofApproach $plan @{start=$goal} $false
        $path=@(Get-CabinPath $plan)
        $before=@{x=-1.3228*$mirror;z=3.14871}
        $after=@{x=-1.75659*$mirror;z=3.13528}
        $yaw=-1.7737122*$mirror
        $step=if ($mirror -eq 1) {'step-left'} else {'step-right'}
        if ((Get-FieldDistanceM $before $ordinary[-2]) -gt .36 -or
            (Get-FieldDistanceM $before $path[-2]) -le .36 -or
            (Get-RescueStep $before $path[-2] $yaw) -cne $step -or
            (Get-FieldDistanceM $after $path[-2]) -gt .36 -or
            (Get-RescueStep $after $path[-1] $yaw) -cne 'walk-back' -or $goal -ne $path[-1]) {
            throw 'Ordinary roof run reversed into the front corner.'
        }
        $tests++
    }
    foreach ($case in 'wrong','stale','lost','start','drift','jump','speed','hold','nan') {
        $pilot=[HillCrew.Local.BankLoadPilot]::new()
        $pilot.Sample(1000,$true,0,0,0,-.024,.999,0,0)
        if ($case -ceq 'wrong') {
            $pilot.Sample(1010,$true,.24,0,0,-.024,.999,0,0)
            if ($pilot.Allow(1015,$true)) {throw 'Unexpected start.'}
        } else {
            if (!$pilot.Allow(1001,$true)) {throw 'No initial monitored reverse.'}
            $now=1110
            switch ($case) {
                stale {$now=1240}
                lost {$pilot.Sample(1100,$false,0,0,0,-.024,.999,0,0)}
                start {$null=$pilot.Allow(1010,$true)}
                drift {$pilot.Sample(1100,$true,.02,.2,0,-.024,.999,.2,.2)}
                jump {$pilot.Sample(1100,$true,.4,0,0,-.024,.999,.1,.1)}
                nan {$pilot.Sample(1100,$true,0,0,0,-.024,.999,[float]::NaN,0)}
                hold {
                    foreach ($i in 1..18) { $pilot.Sample(1000+100*$i,$true,0,0,0,-.024,.999,0,0) }
                    $now=2851
                }
                speed {
                    foreach ($i in 1..12) {
                        $speed=[math]::Min(1.02,[math]::Max(0.0,($i-8)*.26))
                        $pilot.Sample(1000+100*$i,$true,$speed*$speed*.19,0,0,-.024,.999,$speed,$speed)
                        if (!$pilot.Allow((1000+100*$i),$false)) { throw 'Suppressed normal cabin reverse.' }
                    }
                    $pilot.Sample(2250,$true,.26,0,0,-.024,.999,1.15,1.15)
                    $now=2260
                }
            }
            if ($pilot.Allow($now,$false)) {throw "Unbounded reverse $case."}
        }
        if (!$pilot.Cut -or $pilot.Allow(3000,$true)) {throw "Resumed $case."}
        $tests++
    }

    function New-BankTrack($Kind) {
        $id=@{Empty='a';Center='b';Uphill='c';Downhill='d'}[$Kind]*32
        $on=$Kind -cne 'Empty'
        $arm=@{Empty=0.0;Center=0.0;Uphill=.56;Downhill=-.58}[$Kind]
        $rad=[math]::PI/180.
        $roll=(9.0-$arm)*$rad
        $lever=($arm-2*[math]::Sin($roll))/[math]::Cos($roll)
        $tracks=@{}
        foreach ($role in 'Guest','Host') {
            $auth=$role -ceq 'Host'; $me=if ($auth) {1} else {2}
            $mode=if ($auth) {'Driving'} else {'Walking'}
            $tracks[$role]=@(foreach ($i in 1..20) {
                $speed=if ($i -in 4..14) {1.1} else {0}
                $z=-.11*[math]::Clamp($i-3,0,11)
                $center=@{x=0.;y=1.;z=$z}
                $feet=if ($on) {@{x=$arm;y=2.;z=$z}} else {@{x=3.3;y=0.;z=0.}}
                $person=@{owner=2;seated=$false;x=$feet.x;y=$feet.y+.8;z=$feet.z;mesh=$true;drawnLayer=$true
                    supported=$true;visible=$true;outsideFrame=$false}
                $actor=@{player=2;attached=$on;feet=$on;grip=$false;hanging=$false;result=$null}
                if ($auth -and $on) {
                    $p=@{x=$lever;y=3.;z=$z}
                    $actor.result=@{player=2;applications=$i;kg=80.;force=784.8;fraction=1.;lateral=$arm;moment=-784.8*$lever
                        error=.02;contact=$feet;massCenter=$p;applied=$p}
                }
                $wheels=@(if ($auth) {
                    foreach ($x in -1,1) {
                        foreach ($side in -1,1) {
                            $change=if ($on) {196+$x*$arm*100} else {0}
                            @{x=$x;z=$side;bank=9.;compression=.32+$change*.0001;travel=.35;grounded=$true
                                normal=@{x=-[math]::Sin(9*$rad);y=[math]::Cos(9*$rad);z=0.}
                                wheelLoad=3500+$change;vertical=3500+$change}
                        }
                    }
                })
                $body=@{frame=$i;step=$i*.1;owner=$auth;kinematic=!$auth;truck=22;generation=3;driver=1
                    speed=$speed;forward=-$speed;heading=0;turn=.0;roll=9.0-$arm;g=9.81;kg=1400
                    steering=@{local=$auth;direct=$auth;tick=100+$i;frameTick=100+$i;frame=0.
                        confirmed=0.;confirmedTick=$(if ($auth){0}else{100+$i})}
                    center=$center;front=@{x=0.;y=0.;z=1.};right=@{x=[math]::Cos($roll);y=[math]::Sin($roll);z=0.};position=$center
                    wheels=$wheels;added=$i*[int]($auth -and $on);errors=0;riders=@($actor);removed=0}
                $roof=@{frame=$i;local=!$auth;home=21;truck=22;rider=2;driver=1;generation=3;releases=0
                    roll=0.;root=$feet;hip=$person;point=@{x=$arm;y=1.9;z=0.};world=$feet;attached=$on;resolved=$on
                    gap=0.;up=1.;measured=$on;crouched=$false;velocity=@{x=0.;y=0.;z=-$speed}}
                @{run=$id;pid=20+$me;me=$me;atMs=1000+100*$i;tick=100+$i;mode=$mode
                    state='StateGame';crew=$true;both=$true;paused=$false;riderLoad=$body;roof=$roof
                    people=@($person,@{owner=1;seated=$true});motion=@{owner=2;truck=21;frame=$i;time=$i*.1
                    x=$feet.x;y=$feet.y;z=$feet.z;poseError=.0}}
            })
        }
        $tracks
    }
    $cases=@{}
    foreach ($kind in 'Empty','Center','Uphill','Downhill') {
        $tracks=New-BankTrack $kind
        $cases[$kind]=Measure-BankLoadPass $tracks $kind
    }
    $result=Compare-BankLoadPasses $cases
    if ($result.deltas.Uphill.deltaRollDeg -ge 0 -or $result.deltas.Downhill.deltaRollDeg -le 0 -or
        $result.deltas.Center.samples -ne 6) { throw 'Incorrect signed bank comparison.' }
    $tests++
    function Reject($Edit,[scriptblock]$Check) {
        $refused=$false
        try { $null=& $Check } catch { $refused=$true }
        if (!$refused) {throw "Bank case accepted $Edit."}
    }
    $id=[guid]::NewGuid().ToString('N')
    $folder=Join-Path ([IO.Path]::GetTempPath()) $id
    [void][IO.Directory]::CreateDirectory($folder)
    try {
        $pin='a'*40; $hash='c'*64
        $clean=@{armed=$false;originalProfileFilesChanged=0;metadataChanged=0;newProfileFiles=0;disposableChanges=0
            configChanges=0;modChanges=0;cloudCacheChanges=0;resolutionRestored=2;screenSettingsVerified=$true}
        $v=@{status='PASS';revision=$pin;plugin=$hash;loopback=$true;area='R1A1_Valley';crew=$true;input=$true
            dynamicBodies=2;exitCodes=@{Host=0;Guest=0};savesAndMods='unchanged';cloudCacheChanges=0
            screenSettingsRestored=2;screenSettingsVerified=$true;steamBuild='27598189';runId=$id
            terrain=@{status='PASS';movement=@{run=$id;case='Center'}}}
        $files=@{'stop'='stop';'after.json'=($clean|ConvertTo-Json -Compress)
            'exits.json'=($v.exitCodes|ConvertTo-Json -Compress);'verdict.json'=($v|ConvertTo-Json -Depth 6 -Compress)
            'terrain-result.json'=($v.terrain|ConvertTo-Json -Compress)}
        foreach ($k in $files.Keys) { [IO.File]::WriteAllText("$folder/$k",$files[$k]) }
        if ((Get-BankLoadReceipt $folder $pin '').plugin -cne $hash) { throw 'Lost valid close.' }
        $tests++
        # Reuse the physical input fixtures for a complete four-session
        # replay. The reader must never rely on the printed roll means.
        $replay=Join-Path $PSScriptRoot '../../../tools/Read-BankLoad.ps1'
        $argsBank=@{Root=$folder;Revision=$pin;Plugin=$hash}
        $made=[Collections.Generic.List[string]]::new()
        $folders=[Collections.Generic.List[string]]::new()
        try {
            foreach ($case in 'Empty','Center','Uphill','Downhill') {
                $track=New-BankTrack $case
                $key=$track.Host[0].run
                $path=Join-Path $folder $key
                [void][IO.Directory]::CreateDirectory($path)
                $folders.Add($path)
                $argsBank[$case]=$key
                $verdict=$v.Clone()
                $verdict.runId=$key
                $verdict.gameBuild='fixture'
                $verdict.terrain=@{status='PASS';truck=22;home=21;trial='Roof';driver='Host';walker='Guest'
                    bankStop=@{strip=18;peakMps=1.1;frames=9;stopMps=0};movement=$cases[$case].result}
                $set=$files.Clone()
                $set['verdict.json']=$verdict|ConvertTo-Json -Depth 10 -Compress
                $set['terrain-result.json']=$verdict.terrain|ConvertTo-Json -Depth 10 -Compress
                $set['revision.txt']=$pin; $set['mode.txt']='Controls'
                $set.terrain='Roof'; $set.load='observe'; $set['bank-load']=$case
                foreach ($role in 'Host','Guest') {
                    $set["$role.motion.ndjson"]=($track[$role]|ForEach-Object {$_|ConvertTo-Json -Depth 12 -Compress}) -join "`n"
                }
                foreach ($name in $set.Keys) {
                    $target=Join-Path $path $name
                    $made.Add($target)
                    [IO.File]::WriteAllText($target,$set[$name])
                }
            }
            $report=& $replay @argsBank
            if ($report.status -cne 'REPLAY' -or $report.passes -ne 4 -or $report.game -cne 'fixture' -or
                $report.centerToUphillDeg -ge 0 -or $report.deltas.Downhill.deltaRollDeg -le 0 -or
                ($report|ConvertTo-Json -Depth 10 -Compress) -match '[a-f0-9]{32}') {throw 'Bad bank replay projection.'}
            $tests++
            foreach ($change in @(
                {$bad.Uphill=$bad.Center},
                {$bad.Uphill,$bad.Downhill=$bad.Downhill,$bad.Uphill},
                {$bad.Plugin='9'*64},
                {$bad.Revision='7'*40}
            )) {
                $bad=$argsBank.Clone()
                & $change
                Reject $change {& $replay @bad}
                $tests++
            }
            $centerVerdict="$folder/$($argsBank.Center)/verdict.json"
            $original=[IO.File]::ReadAllText($centerVerdict)
            [IO.File]::WriteAllText($centerVerdict,$original.Replace('"fixture"','"next-build"'))
            Reject 'different game version' {& $replay @argsBank}
            $tests++
            [IO.File]::WriteAllText($centerVerdict,$original)
            [IO.File]::WriteAllText("$folder/$($argsBank.Center)/Host.motion.ndjson",'{}')
            Reject 'edited body stream' {& $replay @argsBank}
            $tests++
        } finally {
            foreach ($name in $made) {[IO.File]::Delete($name)}
            foreach ($path in $folders) {[IO.Directory]::Delete($path)}
        }
        $clean.disposableChanges=1
        $v.exitCodes.Guest=1
        $bad=@{'close-timeout.json'='{}';'invalid-close.txt'='timeout';'exits.json'='{"Host":0,"Guest":"0"}'
            'after.json'=($clean|ConvertTo-Json -Compress);'verdict.json'=($v|ConvertTo-Json -Depth 6 -Compress)
            'terrain-result.json'=$files['terrain-result.json'].Replace('Center','Uphill')}
        foreach ($k in $bad.Keys) {
            [IO.File]::WriteAllText("$folder/$k",$bad[$k])
            Reject $k {Get-BankLoadReceipt $folder $pin $hash}
            [IO.File]::Delete("$folder/$k")
            if ($files.Contains($k)) {[IO.File]::WriteAllText("$folder/$k",$files[$k])}
            $tests++
        }
        Reject 'other DLL' {Get-BankLoadReceipt $folder $pin ('d'*64)}
        [IO.File]::Delete("$folder/verdict.json")
        Reject 'missing verdict' {Get-BankLoadReceipt $folder $pin $hash}
        $tests+=2
    } finally {
        foreach ($k in 'stop','after.json','exits.json','terrain-result.json','verdict.json',
            'close-timeout.json','invalid-close.txt') {[IO.File]::Delete("$folder/$k")}
        [IO.Directory]::Delete($folder)
    }
    $t=New-BankTrack Uphill | ConvertTo-Json -Depth 20 -Compress | ConvertFrom-Json -AsHashtable
    foreach ($role in 'Guest','Host') { $t[$role]=@(Add-RiderRepeatFixture $t[$role] 6) }
    $repeated=Measure-BankLoadPass $t Uphill
    if ($repeated.result.samples -ne $cases.Uphill.result.samples -or $repeated.frames.Count -ne 6 -or
        $repeated.result.durationMs -ne $cases.Uphill.result.durationMs) { throw 'Repeated frame counted as a bank observation.' }
    $tests++
    $t.Host[7].riderLoad.wheels[0].grounded=$false
    Reject 'lost tire during repeated proxy tick' {Measure-BankLoadPass $t Uphill}
    $tests++
    foreach ($edit in @(
        {$t.Host[-1].riderLoad.speed=.9}
        {$t.Guest[5].roof.measured=$false}
        {$t.Guest[6].riderLoad.owner=$true}
        {$t.Host[6].riderLoad.riders[0].result.lateral=-.47}
        {$t.Host[6].riderLoad.riders[0].result.moment-=10}
        {$t.Host[6].riderLoad.riders[0].result.force=0}
        {$t.Host[6].riderLoad.riders[0].result.applications--}
        {$t.Host[6].riderLoad.steering.frame=.9}
        {$t.Host[6].riderLoad.steering.direct=$false}
        {$t.Guest[5].riderLoad.steering.confirmed=.4}
        {$t.Guest[5].riderLoad.steering.local=$true}
        {$t.Guest[5].riderLoad.steering.confirmedTick++}
        {$t.Host[6].riderLoad.heading=60}
        {$t.Host[6].riderLoad.roll*=-1}
        {$t.Host[6].riderLoad.wheels[1].normal.x*=-1}
        {$t.Host[6].riderLoad.wheels[1].grounded=$false}
        {$t.Host[7].riderLoad.wheels[2].bank=-19}
        {$t.Host[7].riderLoad.speed=.2}
        {$t.Host[8].riderLoad.generation++}
        {$t.Host[8].riderLoad.turn=.6}
        {$t.Host[15].riderLoad.removed++}
        {$t.Host[16].riderLoad.speed=.8}
        {$t.Guest[16].paused=$true}
        {$t.Guest[13].roof.crouched=$true}
    )) {
        $t=New-BankTrack Uphill
        & $edit
        Reject $edit {Measure-BankLoadPass $t Uphill}
        $tests++
    }
    foreach ($edit in @(
        {$cases.Uphill.result.run=$cases.Center.result.run}
        {$cases.Uphill.frames[1].body.forward=-.4}
        {$cases.Uphill.frames[1].body.position.z-=.6}
        {$cases.Uphill.frames[2].body.kg+=1}
        {$cases.Uphill.frames[3].body.roll+=6}
        {$cases.Uphill.frames[4].wheel.bias-=3000}
    )) {
        $cases.Uphill=Measure-BankLoadPass (New-BankTrack Uphill) Uphill
        & $edit
        Reject $edit {Compare-BankLoadPasses $cases}
        $tests++
    }
    $tests
}
