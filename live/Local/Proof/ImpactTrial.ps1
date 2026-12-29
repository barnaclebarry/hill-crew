#Requires -Version 7.2
# Opt-in, already supervised local pair only. Capture Start after the exterior
# pose and owner-side rider force settle. Use normal drive and brake actions
# on a surveyed clear route. Wait for the two standing, crouched or swimming
# displays to converge for End. The bounded in-air strip survives key-up.
# No relocation, force injection, simulated fall message or remote write here.

. "$PSScriptRoot/BankStopTrial.ps1"
. "$PSScriptRoot/ImpactApproach.ps1"

function Test-ImpactInteger($Value) {
    return (($Value -is [int] -or $Value -is [long]) -and $Value -ge 0)
}
function Test-ImpactNumber($Value) {
    return (($Value -is [double] -or $Value -is [long] -or $Value -is [int]) -and
        [double]::IsFinite($Value))
}
function Get-ImpactDistance($From,$To) {
    foreach ($p in $From,$To) {
        foreach ($axis in 'x','y','z') {
            if (!(Test-ImpactNumber $p[$axis])) { throw 'Invalid physical point.' }
        }
    }
    $x=$To.x-$From.x; $y=$To.y-$From.y; $z=$To.z-$From.z
    return [math]::Sqrt($x*$x+$y*$y+$z*$z)
}

function Measure-ImpactTrial($Start,$End,[string]$Walker,[string]$Driver,
    [ValidateSet('Brake','Impact','Bump','Rollover')][string]$Cause,$Air=$null) {
    Set-StrictMode -Version Latest
    if (!$Cause -or $Walker -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or
        $Walker -ceq $Driver -or $Start[$Walker].run -cnotmatch '^[a-f0-9]{32}$' -or
        $Start[$Walker].me -eq $Start[$Driver].me -or $Start[$Walker].pid -eq $Start[$Driver].pid) {
        throw 'Need two distinct signed-in roles.'
    }
    $pre=$Start[$Walker].impact
    $reference=$End[$Walker].impact
    $owner=$null
    $sides=[ordered]@{}
    $zero=@{x=0;y=0;z=0}
    foreach ($name in $Walker,$Driver) {
        $local=$name -ceq $Walker
        $before=$Start[$name]
        $after=$End[$name]
        $a=$before.impact
        $b=$after.impact
        $expected=if($local){'Walking'}else{'Driving'}
        $prior=$null
        $rows=if ($null -ne $Air) { $before,$Air[$name],$after } else { $before,$after }
        foreach ($row in $rows) {
            $m=$row.impact
            foreach ($n in $row.pid,$row.me,$row.tick,$row.atMs,$m.frame,$m.rider,$m.driver,$m.truck,
                $m.generation,$m.launches,$m.ends,$m.returns,$m.declines,$m.corrections,$m.weights,$m.offs,
                $m.drops,$m.grips,$m.id,$m.weightMs,$m.offMs) {
                if (!(Test-ImpactInteger $n)) { throw "Invalid $name counter." }
            }
            foreach ($flag in $row.running,$row.inField,$row.crew,$row.both,$row.paused,$m.local,
                $m.authority,$m.active,$m.capsule,$m.deck,$m.grip,$m.bed,$m.loaded,$m.crouched,$m.swimming) {
                if ($flag -isnot [bool]) { throw "Missing $name state." }
            }
            if ($row.run -cne $Start[$Walker].run -or $row.pid -ne $before.pid -or !$row.pid -or
                $row.me -ne $before.me -or !$row.running -or !$row.inField -or !$row.both -or !$row.crew -or
                $row.paused -or $row.mode -cne $expected -or $m.local -ne $local -or
                $m.rider -ne $Start[$Walker].me -or $m.driver -ne $Start[$Driver].me -or
                !$m.truck -or $m.truck -ne $Start[$Driver].current -or $m.generation -ne $pre.generation -or
                !$m.generation -or $m.authority -ne $a.authority -or
                ($prior -and ($row.tick -le $prior.tick -or $row.atMs -le $prior.atMs -or $m.frame -le $prior.impact.frame))) {
                throw "Changed $name scene, role, clock or vehicle."
            }
            $prior=$row
        }
        if ($null -ne $Air -and (!$Air[$name].impact.active -or $Air[$name].impact.id -ne $b.id)) {
            throw "Wrong $name flight sample."
        }
        foreach ($n in $b.startMs,$b.endMs,$b.lastStep,$b.landStep) {
            if (!(Test-ImpactInteger $n)) { throw "Invalid $name release." }
        }
        if ($a.active -or $b.active -or (!$a.deck -and !$a.grip) -or $a.grip -ne $pre.grip -or
            $a.bed -ne $pre.bed -or $a.deck -ne $pre.deck -or $a.capsule -ne $local -or $b.capsule -ne $local -or
            $b.launches-$a.launches -ne 1 -or $b.ends-$a.ends -ne 1 -or $b.corrections-$a.corrections -lt 2 -or
            $b.id -le $a.id -or $b.id -ne $reference.id -or $b.cause -cne $Cause -or
            $b.returns -ne $a.returns -or $b.declines -ne $a.declines -or
            $b.startMs -lt $before.atMs -or $b.endMs -le $b.startMs -or $b.endMs -gt $after.atMs+50 -or
            $b.startMs -ge $reference.endMs -or $b.endMs -le $reference.startMs -or
            $b.lastStep -ne $b.landStep -or !$b.lastStep -or $b.landStep -ne $reference.landStep -or
            $b.supported -isnot [bool] -or $b.water -isnot [bool] -or $b.low -isnot [bool] -or
            $b.swimming -ne $b.water -or $b.crouched -ne $b.low -or $b.water -ne $reference.water -or
            $b.low -ne $reference.low -or !(Test-ImpactNumber $b.maxSpeed) -or $b.maxSpeed -lt 0 -or
            (!$b.water -and (!$b.supported -or $b.maxSpeed -gt 1.4 -or ($local -and $b.endMs-$b.startMs -lt 350))) -or
            (Get-ImpactDistance $b.landing $b.pelvis) -gt 2.5 -or (Get-ImpactDistance $b.feet $b.landing) -gt .14 -or
            (Get-ImpactDistance $b.landing $reference.landing) -gt .03 -or
            (Get-ImpactDistance $b.contact $reference.contact) -gt .03 -or
            (Get-ImpactDistance $b.spin $reference.spin) -gt .03 -or
            (Get-ImpactDistance $b.speedAtRelease $reference.speedAtRelease) -gt .03) {
            throw "Missing paired physical flight or supported recovery on $name."
        }
        if ($local) {
            $hit=$b.trigger
            foreach ($n in $hit.up,$hit.brake,$hit.travel,$hit.compression,$hit.delta,$hit.deceleration) {
                if (!(Test-ImpactNumber $n)) { throw 'Missing stock impact readings.' }
            }
            if ($hit.grip -isnot [bool] -or $hit.bed -isnot [bool] -or $hit.hard -isnot [bool] -or
                $hit.cause -cne $Cause -or $hit.grip -ne $a.grip -or $hit.bed -ne $a.bed -or
                $b.grips-$a.grips -ne [int]$a.grip -or $b.drops-$a.drops -ne [int]$a.deck -or
                ($Cause -ceq 'Brake' -and ($hit.brake -lt .45 -or $hit.deceleration -lt 13 -or $hit.delta -lt 1.6)) -or
                ($Cause -ceq 'Impact' -and (!$hit.hard -or $hit.delta -lt 1.8)) -or
                ($Cause -ceq 'Bump' -and ($hit.travel -le 0 -or $hit.delta -lt 2.6)) -or
                ($Cause -ceq 'Rollover' -and $hit.up -ge .94)) { throw 'Unconfirmed physical cause or contact release.' }
        }
        if ($a.authority) {
            if ($owner -or !$a.loaded -or !$a.weights -or [math]::Abs($a.weightMs-$before.atMs) -gt 300 -or
                ($b.loaded -and !$b.deck -and !$b.grip) -or
                $b.offs-$a.offs -ne 1 -or [math]::Abs($b.offMs-$b.startMs) -gt 350) {
                throw 'Missing single chassis load release.'
            }
            $owner=$name
        } elseif ($a.loaded -or $b.loaded -or $b.offs -ne $a.offs -or $b.weights -ne $a.weights) {
            throw 'Non-authoritative truck load.'
        }
        if ($b.air.Count -lt 2 -or $b.air.Count -gt 8 -or
            (Get-ImpactDistance $b.air[0].hip $b.air[-1].hip) -lt .01) { throw "Missing $name airborne history." }
        # Both clients run on one system clock. Each owns its render frame
        # counter. Only the rider owns the terminal simulation step because
        # the observer may predict ahead while recovery is in transit.
        $prev=$null
        foreach ($f in $b.air) {
            foreach ($n in $f.at,$f.id,$f.frame,$f.step) {
                if (!(Test-ImpactInteger $n)) { throw 'Invalid airborne frame.' }
            }
            if ($f.capsule -isnot [bool] -or $f.localFall -isnot [bool] -or $f.loaded -isnot [bool] -or
                $f.capsule -or $f.loaded -or $f.localFall -ne $local -or !$f.step -or $f.id -ne $b.id -or
                $f.at -lt $b.startMs -or $f.at -gt $b.endMs -or
                $f.frame -le $a.frame -or $f.frame -ge $b.frame -or ($local -and $f.step -gt $b.landStep) -or
                ($prev -and ($f.frame -le $prev.frame -or $f.step -le $prev.step -or $f.at -le $prev.at)) -or
                (Get-ImpactDistance $f.hip $f.solved) -gt .04 -or
                [math]::Abs((Get-ImpactDistance $f.up $zero)-1) -gt .02 -or
                !(Test-ImpactNumber $f.roll) -or !(Test-ImpactNumber $f.yaw) -or
                ($local -and [math]::Abs([math]::IEEERemainder($f.roll,360)) -gt .35)) {
                throw "Invalid $name render, camera or body release."
            }
            $prev=$f
        }
        $sides[$name]=[ordered]@{flightMs=$b.endMs-$b.startMs;updates=$b.corrections-$a.corrections;frames=$b.air.Count}
    }
    if (!$owner) { throw 'No client owns the loaded truck.' }
    return [ordered]@{cause=$Cause;authority=$owner;id=$reference.id;steps=$reference.landStep;crouched=$reference.low;
        swimming=$reference.water;peers=$sides;speedMps=(Get-ImpactDistance $reference.speedAtRelease $zero)}
}

function Invoke-CrewImpactTrial([string]$Dir,[string]$Walker,[string]$Driver) {
    if ($Walker -ceq $Driver -or $Walker -cnotin 'Guest','Host' -or $Driver -cnotin 'Guest','Host' -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/terrain").Trim() -cne 'Roof' -or
        [IO.File]::ReadAllText("$Dir/impact") -cne 'brake' -or ![IO.File]::Exists("$Dir/load") -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop")) {
        throw 'The impact route requires the supervised loaded roof test.'
    }
    $start=Wait-FieldFact $Dir 'one loaded vehicle and two supported views' { param($s)
        (Test-FieldParked $s) -and $s[$Walker].impact.deck -and $s[$Driver].impact.deck -and
            !$s[$Walker].impact.launches -and !$s[$Driver].impact.launches -and
            $s[$Driver].mode -ceq 'Driving' -and $s[$Walker].mode -ceq 'Walking' -and
            $s[$Walker].impact.authority -ne $s[$Driver].impact.authority -and
            $s[$Walker].impact.authority -eq $s[$Walker].impact.loaded -and
            $s[$Driver].impact.authority -eq $s[$Driver].impact.loaded
    }
    Save-RescueCheckpoint $Dir 'impact-before' $start
    # Same bounded drive and stock brake actions used by the cabin and deck
    # routes. No velocity, suspension or pose is supplied by this fixture.
    $bank=[IO.File]::Exists("$Dir/bank-stop")
    if ($bank) {
        if ($Driver -cne 'Host' -or $Walker -cne 'Guest') {throw 'Host south course only.'}
        $pulses=Invoke-BankStop $Dir $start
        # Stock reverse is already up. Hold the driver on the slope only
        # after BOTH clients have observed the unassisted physical release.
        $null=Wait-FieldFact $Dir 'bank launch and neutral driver' {param($s) Test-BankParkRequest $s} 2
        Send-FieldAction $Dir Host bank-park
    } else {
        if ($Driver -ceq 'Host' -and (!$start.Host.impact.approach.ready -or
            $start.Host.impact.approach.strip -ne 100)) { throw 'No clear loaded brake approach.' }
        Send-FieldAction $Dir $Driver drive
        $roll=if ($Driver -ceq 'Host') {
            Wait-FieldFact $Dir 'one guarded throttle release before braking' {param($s)
                $a=$s.Host.impact.approach
                if ($a.Cut) {throw 'Brake approach cut by vehicle or lane readback.'}
                $a.Started -and $a.Coasting -and !$s.Host.navigation.throttlePressed -and
                    $a.controls.Neutral -eq $true -and $a.Power -gt .05 -and
                    $s.Host.atMs -gt $start.Host.atMs -and $s.Guest.atMs -gt $start.Guest.atMs
            } 1
        } else { Get-FieldPair $Dir }
        if (!$roll -or $roll[$Driver].mode -cne 'Driving' -or
            $roll[$Driver].current -ne $start[$Driver].current -or !$roll[$Walker].impact.deck -or
            $roll[$Walker].impact.launches -or $roll[$Driver].impact.launches) {
            throw 'Lost the controlled ride before the brake press.'
        }
        $moving=@($roll[$Driver].cars | Where-Object id -eq $roll[$Driver].current)
        if ($moving.Count -ne 1 -or !(Test-ImpactNumber $moving[0].speed) -or $moving[0].speed -lt 3) {
            throw 'Insufficient approach speed for a sharp stop.'
        }
        Send-FieldAction $Dir $Driver reverse
    }
    $end=Wait-FieldFact $Dir 'braking, one release and a supported landing on both clients' { param($s)
        (!$bank -or (Test-BankHeld $s.Host.impact.bank.hold)) -and
        $s[$Walker].impact.ends -eq 1 -and $s[$Driver].impact.ends -eq 1 -and
            !$s[$Walker].impact.active -and !$s[$Driver].impact.active -and
            $s[$Walker].atMs -ge $s[$Walker].impact.endMs+650 -and
            $s[$Driver].atMs -ge $s[$Driver].impact.endMs+650 -and (Test-FieldParked $s)
    } 20
    Save-RescueCheckpoint $Dir 'impact-landing' $end
    if ($bank) { return Measure-BankStop $start $end $pulses }
    $report=Measure-ImpactTrial -Start $start -End $end -Walker $Walker -Driver $Driver -Cause Brake
    if ($Driver -ceq 'Host') { $report.approach=Measure-ImpactApproach $start $roll $end }
    return $report
}

function Measure-CrewJointPair($Tracks,[string]$Walker,[string]$Driver) {
    $result=[ordered]@{}
    foreach($role in $Walker,$Driver) {
        $frames=0
        $visible=$hidden=$framed=$rising=$settled=0
        $ended=$false
        $max=$drift=$roll=0
        $weight=1
        $preferred=$soleGap=$support=$water=$null
        $prior=-1
        $last=0
        $first=$Tracks[$role][0]
        $roof=$Tracks[$Walker][0].roof
        # The next poll delivers the previous frame's post-camera pose.
        # Never count the outstanding last poll as a visible sample.
        $rows=$Tracks[$role]
        for ($i=0;$i+1 -lt $rows.Count;$i++) {
            $row=$rows[$i]
            $receipt=$rows[$i+1].joints
            $rig=$receipt.render
            $active=$row.impact.active
            if (!$last -and $active -ne $true) {continue}
            if (($ended -and $active) -or $active -isnot [bool] -or !$rig -or $rig.falling -ne $active -or
                !(Test-ImpactInteger $receipt.frame) -or $receipt.frame -le $rig.frame -or
                $receipt.frame -ne $rows[$i+1].impact.frame -or $receipt.player -ne $rig.player -or
                $row.joints.frame -ne $rig.frame -or $row.joints.player -ne $rig.player -or
                !(Test-ImpactInteger $row.impact.id) -or !$row.impact.id -or ($last -and $last -ne $row.impact.id) -or
                $row.pid -ne $first.pid -or $row.me -ne $first.me -or $row.run -cne $first.run -or
                $row.state -cne 'StateGame' -or !$row.crew -or !$row.both -or $row.paused -or
                $row.impact.rider -ne $Tracks[$Walker][0].me -or $row.impact.driver -ne $Tracks[$Driver][0].me -or
                $row.impact.truck -ne $roof.truck -or $row.impact.generation -ne $roof.generation -or
                $rig.player -ne $row.impact.rider -or $rig.local -isnot [bool] -or $rig.local -ne ($role -ceq $Walker) -or
                $rig.falling -isnot [bool] -or $rig.Seated -isnot [bool] -or $rig.Seated -or
                !(Test-ImpactInteger $rig.frame) -or $rig.frame -lt $prior -or $rig.positions.Count -ne 15 -or
                !(Test-ImpactInteger $row.impact.frame) -or $rig.frame -ne $row.impact.frame -or
                !(Test-ImpactInteger $rig.shadow) -or $rig.shadow -ne 15 -or !(Test-ImpactInteger $rig.drawn) -or
                $rig.eye -isnot [bool] -or $rig.requestedEye -isnot [bool] -or $rig.covered -isnot [bool] -or
                $rig.framed -isnot [bool] -or $rig.preferredEye -isnot [bool] -or
                !(Test-ImpactNumber $rig.cameraRoll) -or
                !(Test-ImpactNumber $rig.pullback) -or $rig.pullback -lt 0 -or $rig.pullback -gt 1 -or
                !(Test-ImpactNumber $rig.driftMm) -or $rig.driftMm -lt 0 -or $rig.driftMm -gt 3 -or
                !(Test-ImpactNumber $rig.rise) -or $rig.rise -lt 0 -or $rig.rise -gt 1 -or
                !(Test-ImpactNumber $rig.maxLinkMm) -or
                $rig.maxLinkMm -lt 0 -or $rig.maxLinkMm -gt 35) { throw "Invalid $role jointed render." }
            foreach ($p in $rig.positions) {
                foreach ($v in $p.X,$p.Y,$p.Z) {
                    if (!(Test-ImpactNumber $v)) { throw "Missing $role joint coordinate." }
                }
            }
            # Heading can switch to exterior during a clear pullback even
            # though the local preference remains first person. A wall can
            # also shorten the lens before the next input callback.
            if ($null -eq $preferred) { $preferred=$rig.preferredEye }
            if ($rig.local) {
                # The rider never inherits the truck or ragdoll roll. Keep
                # the same .35 degree bound through the last get-up frame.
                $roll=[math]::Max([double]$roll,[math]::Abs([math]::IEEERemainder($rig.cameraRoll,360)))
                if ($roll -gt .35) { throw 'Impact rolled the player camera.' }
            }
            $close=$preferred -and $rig.pullback -gt 0
            $eye=if ($close) { $rig.inside } else { $rig.requestedEye }
            $draw=if ($close -and $eye) {0} elseif ($eye) {14} else {15}
            if ($preferred -ne $rig.preferredEye -or (!$rig.local -and ($preferred -or $rig.pullback)) -or
                (!$preferred -and $rig.requestedEye) -or ($active -and $frames -and $preferred -and !$close) -or
                ($close -and $rig.inside -isnot [bool]) -or (!$close -and $null -ne $rig.inside) -or
                $rig.eye -ne $eye -or $rig.covered -ne ($draw -eq 0) -or $rig.drawn -ne $draw) {
                throw "Partial $role silhouette or wrong lens."
            }
            if ($close) {
                $lens=$rig.cameraPosition
                foreach ($v in $lens.X,$lens.Y,$lens.Z) {
                    if (!(Test-ImpactNumber $v)) { throw 'Missing impact camera.' }
                }
                $gap=[double]::PositiveInfinity
                foreach ($p in $rig.positions[0..2]) {
                    $x=$p.X-$lens.X; $y=$p.Y-$lens.Y; $z=$p.Z-$lens.Z
                    $gap=[math]::Min($gap,[math]::Sqrt($x*$x+$y*$y+$z*$z))
                }
                # CrossesLens sweeps an .18 m lens against the .22 m coat.
                # Only tolerate the same 3 mm as the measured rig binding.
                if (($rig.covered -and $gap -gt .403) -or (!$rig.covered -and $gap -lt .397)) {
                    throw 'Rendered rider and camera clearance disagree.'
                }
            }
            if ($active) {
                $hip=$rig.positions[0]
                $pelvis=$rig.pose.Pelvis
                if ($rig.rise -or $rig.pose.Player -ne $rig.player -or $rig.pose.Id -ne $row.impact.id -or
                    (Get-ImpactDistance @{x=$hip.X;y=$hip.Y;z=$hip.Z} @{x=$pelvis.X;y=$pelvis.Y;z=$pelvis.Z}) -gt .04) {
                    throw "Mismatched $role fall and rendered hip."
                }
                if ($rig.frame -gt $prior) {
                    $frames++
                    if ($rig.covered) {$hidden++} elseif ($rig.drawn -eq 15) {
                        $visible++
                        if ($rig.framed) {$framed++}
                    }
                }
            } else {
                $ended=$true
                if ($row.impact.ends -ne 1 -or $null -ne $rig.pose -or $rig.rise -gt $weight -or
                    $row.impact.water -isnot [bool] -or ($null -ne $water -and $water -ne $row.impact.water)) {
                    throw "Missing or reversed $role recovery."
                }
                $water=$row.impact.water
                $weight=$rig.rise
                if ($weight -gt 0) {
                    if ($rig.frame -gt $prior -and $weight -lt 1) { $rising++ }
                } else {
                    if (!$settled) { $support=$rig.frame }
                    if ($rig.frame -gt $prior) { $settled++ }
                }
            }
            $prior=$rig.frame
            $drift=[math]::Max([double]$drift,[double]$rig.driftMm)
            $max=[math]::Max([double]$max,[double]$rig.maxLinkMm)
            $last=$row.impact.id
        }
        if ($frames -lt 2 -or !$visible -or !$last) { throw "Missing $role jointed fall frames." }
        if (!$rising -or $settled -lt 2 -or $rig.pullback -or $rig.requestedEye -ne $preferred -or
            $rig.eye -ne $preferred -or $rig.Crouched -ne $row.impact.low -or ($rig.local -and !$framed)) {
            throw "Missing $role in-view fall, get-up, or restored camera and body."
        }
        if (!$water) {
            $hit=$rig.landing
            if ($hit.id -ne $last -or !(Test-ImpactInteger $hit.frame) -or
                $hit.frame -lt $support -or $hit.frame -gt $rig.frame) { throw "Missing $role boot survey." }
            foreach ($gap in $hit.left,$hit.right) {
                if ($null -eq $gap) { continue }
                if (!(Test-ImpactNumber $gap)) { throw "Invalid $role boot surface." }
                $d=[math]::Abs([double]$gap)
                if ($null -eq $soleGap -or $d -lt $soleGap) { $soleGap=$d }
            }
            # Same 90 mm floor allowance as a verified dry landing. Record
            # only the nearest foot. One can be over the edge of the panel.
            if ($null -eq $soleGap -or $soleGap -gt .09) { throw "Unplanted $role recovery." }
        }
        $result[$role]=@{id=$last;frames=$frames;visible=$visible;covered=$hidden;framed=$framed;worstLinkMm=$max
            rising=$rising;settled=$settled;worstDriftMm=$drift;nearestSoleM=$soleGap;swimming=$water;restored=$true
            worstRiderRoll=if ($role -ceq $Walker) {$roll}}
    }
    if($result[$Walker].id -ne $result[$Driver].id -or $result[$Walker].swimming -ne $result[$Driver].swimming) {
        throw 'Different fall identities or recovery surfaces.'
    }
    return $result
}

# Offline fixture only. Synthetic records never leave this function.
function Test-ImpactTrialReplay {
    function Measure-JointFixture($Tracks,[string]$Walker,[string]$Driver) {
        foreach ($role in $Walker,$Driver) {
            $prior=$null
            foreach ($row in $Tracks[$role]) {
                $pose=$row.joints
                $row.joints=@{frame=$row.impact.frame;player=8;render=$prior}
                $prior=$pose
            }
            $Tracks[$role]+=@{impact=@{frame=47};joints=@{frame=47;player=8;render=$prior}}
        }
        Measure-CrewJointPair $Tracks $Walker $Driver
    }
    $count=0
    foreach ($walker in 'Host','Guest') {
        $driver=if($walker -ceq 'Host'){'Guest'}else{'Host'}
        $tracks=@{}
        foreach ($role in $walker,$driver) {
            $local=$role -eq $walker
            $tracks[$role]=@(foreach($f in 40..46) {
                $active=$f -lt 43
                $rising=$f -in 43,44
                $eye=$local -and $f -ge 45
                @{me=8+[int]($role -eq $driver);pid=40+[int]($role -eq $driver);run='c'*32
                  state='StateGame';crew=$true;both=$true;paused=$false;roof=@{truck=15;generation=1}
                  impact=@{id=3;rider=8;driver=9;truck=15;generation=1;active=$active;frame=$f
                    ends=[int](!$active);low=$false;water=$false}
                  joints=@{player=8;local=$local;frame=$f;driftMm=.05;framed=$local;Crouched=$false
                  falling=$active;Seated=$false;shadow=15;drawn=15-[int]$eye;maxLinkMm=5.4
                  pose=if ($active){@{Player=8;Id=3;Pelvis=@{X=0;Y=3;Z=1}}}
                  rise=if ($rising) {(45-$f)*.4} else {0}
                  requestedEye=$local -and $f -notin 41,42;preferredEye=$local;eye=$eye;covered=$false
                  pullback=[int]($local -and !$eye);inside=if ($local -and !$eye){$false}else{$null}
                  landing=if ($f -ge 45) {@{id=3;frame=45;left=.025;right=$null}}
                  cameraPosition=@{X=0;Y=3;Z=1.6};cameraRoll=if ($local) {359.99} else {8}
                  positions=@(foreach ($k in 0..14){@{X=$k;Y=3;Z=1}})}}
            })
        }
        $json=$tracks|ConvertTo-Json -Depth 9 -Compress
        $trial=Measure-JointFixture ($json|ConvertFrom-Json -AsHashtable) $walker $driver
        if ($trial[$walker].frames -ne 3 -or $trial[$driver].worstLinkMm -ne 5.4 -or
            $trial[$walker].rising -ne 2 -or $trial[$driver].settled -ne 2 -or
            $trial[$driver].nearestSoleM -ne .025 -or $trial[$driver].framed) {throw 'Joint replay lost context.'}
        $count++
        $copy=$json|ConvertFrom-Json -AsHashtable
        $first=$copy[$walker][0].joints
        $first.inside=$first.covered=$first.eye=$true
        $first.drawn=0
        $first.cameraPosition.Z=1.19
        $trial=Measure-JointFixture $copy $walker $driver
        if ($trial[$walker].visible -ne 2 -or $trial[$walker].covered -ne 1 -or
            $trial[$driver].visible -ne 3) {throw 'Lost the transient interior lens.'}
        $count++
        $copy=$json|ConvertFrom-Json -AsHashtable
        foreach($f in $copy[$walker]) {
            $g=$f.joints; $g.requestedEye=$g.preferredEye=$g.eye=$false; $g.inside=$null; $g.pullback=0; $g.drawn=15
        }
        $trial=Measure-JointFixture $copy $walker $driver
        if ($trial[$walker].visible -ne 3) {throw 'Missing third-person flight.'}
        $count++
        $copy=$json|ConvertFrom-Json -AsHashtable
        foreach ($w in $walker,$driver) {
            foreach ($f in $copy[$w]) { $f.joints.landing=$null; $f.impact.water=$true }
        }
        $trial=Measure-JointFixture $copy $walker $driver
        if ($null -ne $trial[$walker].nearestSoleM) { throw 'Invented dry contact in water.' }
        $count++
        foreach($badCase in @(
            {$copy[$walker][1].joints=$null},
            {$copy[$driver][1].joints=$null},
            {$copy[$walker][1].impact=$null},
            {$copy[$driver][1].impact.active=$false},
            {$copy[$walker][1].joints.falling=$false},
            {$copy[$driver][1].joints.falling=$false},
            {$copy[$driver][1].joints.drawn=14},
            {$copy[$walker][1].joints.drawn=14},
            {$copy[$walker][1].joints.drawn=1},
            {$copy[$driver][1].joints.shadow=14},
            {$copy[$walker][1].joints.shadow=7},
            {$copy[$walker][1].joints.drawn=0},
            {$copy[$walker][1].joints.inside='false'},
            {$copy[$walker][1].joints.inside=$null},
            {$copy[$walker][1].joints.covered=$true},
            {$copy[$walker][1].joints.cameraPosition.Z=1.19},
            {$copy[$walker][1].joints.cameraPosition.Z=1.39},
            {$copy[$walker][3].joints.cameraRoll=355},
            {$copy[$walker][6].joints.cameraRoll=$null},
            {$copy[$walker][1].joints.cameraPosition.Remove('Z')},
            {$copy[$driver][1].joints.requestedEye=$true},
            {$copy[$driver][1].impact.frame++},
            {$copy[$walker][1].joints.frame++},
            {$g=$copy[$walker][1].joints; $g.drawn=0; $g.eye=$g.inside=$g.covered=$true},
            {foreach($f in $copy[$walker]) {$g=$f.joints; $g.drawn=0; $g.eye=$g.inside=$g.covered=$true; $g.cameraPosition.Z=1.19}},
            {$copy[$driver][1].joints.drawn=0},
            {$copy[$driver][1].joints.Seated=$true},
            {$copy[$driver][1].joints.shadow=0},
            {$copy[$walker][1].joints.local=$false},
            {$copy[$walker][1].joints.positions[8].Remove('X')},
            {$copy[$walker][1].joints.maxLinkMm=36},
            {$copy[$walker][1].joints.frame=1},
            {$copy[$walker][2].impact.id=5},
            {$copy[$driver][1].impact.id=4},
            {$copy[$walker][1].impact.generation++},
            {$copy[$driver][1].pid++},
            {$copy[$driver][1].paused=$true},
            {$copy[$walker][3].joints=$null},
            {$copy[$driver][4].joints.drawn=0},
            {$copy[$walker][1].joints.pose.Pelvis.X=.1},
            {$copy[$walker][0].joints.driftMm=3.1},
            {$copy[$driver][3].joints.driftMm=$null},
            {$copy[$walker][5].joints.driftMm=-1},
            {$copy[$walker][4].joints.rise=.9},
            {$copy[$driver][6].joints.landing.id++},
            {$copy[$driver][6].joints.landing.left=.11},
            {$copy[$walker][6].joints.landing.left=$null},
            {$copy[$walker][6].joints.requestedEye=$false},
            {$copy[$walker][6].joints.drawn=15},
            {$copy[$walker][6].joints.preferredEye=$false},
            {$copy[$walker][5].joints.Crouched=$true;$copy[$walker][6].joints.Crouched=$true},
            {foreach ($r in $copy[$walker]) { $r.joints.framed=$false }},
            {$copy[$walker]=$copy[$walker][0,1,2,5,6]},
            {$copy[$driver]=$copy[$driver][0..2]},
            {$copy[$driver]=@($copy[$driver][0])}
        )){
            $copy=$json|ConvertFrom-Json -AsHashtable
            $null=& $badCase
            $rejected=$false
            try { $null=Measure-JointFixture $copy $walker $driver } catch { $rejected=$true }
            if (!$rejected) { throw "Accepted malformed fall render $badCase" }
            $count++
        }
        $first=@{}; $end=@{}
        foreach ($side in $walker,$driver) {
            $local=$side -ceq $walker
            $authority=$side -ceq 'Host'
            $first[$side]=@{
                run='a'*32; pid=1200+[int]$local; me=21+[int]$local; current=53; tick=10; atMs=1000
                running=$true; inField=$true; both=$true; crew=$true; paused=$false
                mode=if($local){'Walking'}else{'Driving'}
                impact=@{rider=22;driver=21;truck=53;generation=4;local=$local;authority=$authority;active=$false;
                    capsule=$local;grip=$true;bed=$false;deck=$true;loaded=$authority;crouched=$false;swimming=$false;
                    id=0;frame=10;launches=0;ends=0;corrections=0;weights=[int]$authority;offs=0;drops=0;
                    grips=0;returns=0;declines=0;weightMs=990;offMs=0}
            }
            $end[$side]=$first[$side].Clone()
            $end[$side].tick=61
            $end[$side].atMs=2300
            $m=$first[$side].impact.Clone()
            $end[$side].impact=$m
            $m.frame=62; $m.id=2; $m.launches=1; $m.ends=1; $m.corrections=10
            $m.loaded=$false; $m.offs=[int]$authority; $m.offMs=1105
            $m.drops=[int]$local; $m.grips=[int]$local; $m.grip=$false; $m.deck=$false
            $m.startMs=1100; $m.endMs=2100; $m.lastStep=50; $m.landStep=50; $m.cause='Brake'
            $m.supported=$true; $m.maxSpeed=.14; $m.low=$false; $m.water=$false
            $m.feet=@{x=1;y=0;z=5}; $m.landing=$m.feet.Clone(); $m.pelvis=@{x=1;y=.2;z=5}
            $m.contact=@{x=1;y=1;z=2}; $m.speedAtRelease=@{x=0;y=0;z=5}; $m.spin=@{x=1;y=0;z=0}
            $m.trigger=@{cause='Brake';grip=$true;bed=$false;hard=$false;brake=1;up=1;
                travel=.2;compression=.5;deceleration=31;delta=3}
            $m.air=foreach ($i in 1,2,3) {
                $p=@{x=1;y=1;z=2+$i*.2}
                @{at=1100+$i*60;frame=12+$i;step=3*$i;id=2;hip=$p;solved=$p.Clone();up=@{x=0;y=1;z=0};
                    localFall=$local;loaded=$false;capsule=$false;yaw=12;roll=0}
            }
        }
        $confirmed=Measure-ImpactTrial $first $end $walker $driver Brake
        if ($confirmed.authority -cne 'Host' -or $confirmed.steps -ne 50) { throw 'Impact replay lost the vehicle owner.' }
        $count++
        $snapshot=$end | ConvertTo-Json -Depth 12 -Compress
        $ahead=$snapshot | ConvertFrom-Json -AsHashtable
        $ahead[$driver].impact.air[-1].step=$ahead[$driver].impact.landStep+1
        $null=Measure-ImpactTrial $first $ahead $walker $driver Brake
        $count++
        foreach ($break in @(
            { $bad[$driver].impact.id=3 }
            { $bad[$driver].impact.launches=2 }
            { $bad[$walker].impact.grips=0 }
            { $bad[$walker].impact.drops=2 }
            { $bad.Host.impact.offs=0 }
            { $bad.Guest.impact.authority=$true }
            { $bad[$walker].impact.trigger.brake=.10 }
            { $bad[$driver].impact.supported=$false }
            { $bad[$driver].impact.landing.x=2 }
            { $bad[$walker].impact.capsule=$false }
            { $bad[$walker].impact.air[1].roll=38 }
            { $bad[$walker].impact.air[1].loaded=$true }
            { $bad[$driver].impact.air[1].hip.y=4 }
            { $bad[$driver].impact.air[1].id=9 }
            { $bad[$driver].impact.air[0].frame=$first[$driver].impact.frame }
            { $bad[$walker].impact.air[-1].frame=$bad[$walker].impact.frame }
            { $bad[$walker].impact.air[-1].step=$bad[$walker].impact.landStep+1 }
            { $bad.Host.impact.loaded=$true }
            {
                # Same fall number and internally ordered times, no overlap.
                $shift=$bad[$driver].impact
                $bad[$driver].atMs+=1700
                $shift.startMs+=1700; $shift.endMs+=1700; $shift.offMs+=1700
                foreach ($f in $shift.air) { $f.at+=1700 }
            }
            { $bad[$walker].impact.endMs=1210 }
            { $bad[$driver].impact.returns=1 }
            { $bad[$walker].paused=$true }
            { $bad[$driver].impact.corrections='10' }
            { $bad[$walker].impact.maxSpeed=[double]::NaN }
        )) {
            $bad=$snapshot | ConvertFrom-Json -AsHashtable
            & $break
            $rejected=$false
            try { $null=Measure-ImpactTrial $first $bad $walker $driver Brake } catch { $rejected=$true }
            if (!$rejected) { throw "False impact pass for $break" }
            $count++
        }
    }
    return $count+(Test-BankStopFixtures $first $end)+(Test-ImpactApproach)
}
