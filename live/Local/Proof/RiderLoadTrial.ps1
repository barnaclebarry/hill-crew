#Requires -Version 7.2
# Dot-source after RoofTrial.ps1. The marked roof route takes two still
# windows, while all wheels are down, before any driving input. No actuation.
function Test-RiderWindowStart($First,$Second) {
    if ($First.owner -isnot [bool] -or $Second.owner -isnot [bool] -or $First.owner -eq $Second.owner) {return $false}
    $speed=if ($First.owner) {$First.speed} else {$Second.speed}
    return (Test-TerrainNumber $speed) -and $speed -ge 0 -and $speed -le .10
}

function Read-RiderLoadWindow($Dir,$Walker,$Driver,[bool]$Loaded) {
    if (![IO.File]::Exists("$Dir/load") -or ![IO.File]::Exists("$Dir/watch") -or
        ![IO.File]::Exists("$Dir/live") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/terrain").Trim() -cne 'Roof') { throw 'Requires the marked roof route.' }
    $rows=[Collections.Generic.List[object]]::new()
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+650
    $null=Wait-FieldFact $Dir 'settled wheel and rider readbacks' { param($s)
        $w=$s[$Walker]; $d=$s[$Driver]
        if (!(Test-FieldParked $s) -or $w.mode -cne 'Walking' -or $d.mode -cne 'Driving' -or
            !$w.riderLoad -or !$d.riderLoad -or $w.atMs -lt $after -or $d.atMs -lt $after -or
            !(Test-RiderWindowStart $w.riderLoad $d.riderLoad) -or
            $w.riderLoad.riders.Count -ne 1 -or $d.riderLoad.riders.Count -ne 1 -or
            $w.riderLoad.riders[0].attached -ne $Loaded -or $d.riderLoad.riders[0].attached -ne $Loaded -or
            ($Loaded -and (!(Test-TerrainContact $w.roof) -or !(Test-TerrainContact $d.roof)))) {
            $rows.Clear()
            return $false
        }
        if ($rows.Count -and ($w.atMs -le $rows[-1].views[0].atMs -or $d.atMs -le $rows[-1].views[1].atMs)) {
            return $false
        }
        $rows.Add(@{views=@($w,$d)})
        return $rows.Count -ge 7 -and $w.atMs-$rows[0].views[0].atMs -ge 900
    } 10
    return $rows.ToArray()
}

function Assert-RiderInteger($Number,[int]$Min=1) {
    if (($Number -isnot [int] -and $Number -isnot [long]) -or $Number -lt $Min) {
        throw 'Invalid rider identity, count or time.'
    }
}

function Get-RiderWheelTotals($Wheels) {
    if ($Wheels.Count -lt 4 -or $Wheels.Count -gt 12) { throw 'Missing owner wheel set.' }
    $n=0; $bank=0.; $load=0.; $left=0.; $right=0.; $travel=0.; $compression=0.
    $shape=@{}
    foreach ($w in $Wheels) {
        foreach ($value in $w.x,$w.z,$w.compression,$w.travel,$w.wheelLoad,$w.vertical) {
            if (!(Test-TerrainNumber $value)) { throw 'Non-finite wheel state.' }
        }
        $pos='{0:F2},{1:F2}' -f $w.x,$w.z
        if ($shape.ContainsKey($pos) -or $w.grounded -isnot [bool] -or [math]::Abs($w.x) -lt .1) {
            throw 'Duplicate or unidentifiable wheel.'
        }
        $shape[$pos]=$true
        $travel+=$w.travel; $compression+=$w.compression
        if (!$w.grounded) { continue }
        if (!(Test-TerrainNumber $w.bank) -or [math]::Abs($w.bank) -gt 70 -or $w.wheelLoad -lt 0) {
            throw 'Invalid grounded patch.'
        }
        $n++; $bank+=$w.bank; $load+=$w.wheelLoad
        if ($w.x -lt 0) { $left+=$w.wheelLoad } else { $right+=$w.wheelLoad }
    }
    if ($n -lt 2 -or $load -le 0) { throw 'No credible wheel load.' }
    return @{bank=$bank/$n;sum=$load;bias=$right-$left;compression=$compression/$Wheels.Count
        travel=$travel/$Wheels.Count;lifted=$Wheels.Count-$n;shape=($shape.Keys | Sort-Object) -join '|'}
}

# A proxy can render two or three more Unity frames before receiving
# another Fusion tick. A repeated, otherwise identical proxy observation
# earns no travel, time station or count. Never excuse an authority repeat.
function Assert-RiderProxyRepeat($Last,$View) {
    $a=$Last.riderLoad; $b=$View.riderLoad
    if ($a.owner -or $b.owner -or $View.atMs-$Last.atMs -gt 80 -or $a.kinematic -ne $b.kinematic -or
        $a.riders.Count -ne 1 -or $b.riders.Count -ne 1 -or $a.riders[0].player -ne $b.riders[0].player -or
        $Last.roof.releases -ne $View.roof.releases) { throw 'Unverified repeated proxy tick.' }
    foreach ($key in 'speed','forward','turn','roll','heading') {
        if ($a[$key] -ne $b[$key]) { throw 'Proxy motion changed on a repeated tick.' }
    }
    foreach ($key in 'position','center','front','right') {
        Assert-TerrainPoint $a[$key]
        Assert-TerrainPoint $b[$key]
        if ((Get-TerrainGap $a[$key] $b[$key]) -ne 0) { throw 'Proxy pose changed on a repeated tick.' }
    }
    foreach ($key in 'attached','feet','grip','hanging') {
        if ($a.riders[0][$key] -ne $b.riders[0][$key]) { throw 'Repeated proxy changed its support.' }
    }
    if ($b.riders[0].attached) {
        foreach ($key in 'point','world') {
            Assert-TerrainPoint $Last.roof[$key]
            Assert-TerrainPoint $View.roof[$key]
            if ((Get-TerrainGap $Last.roof[$key] $View.roof[$key]) -ne 0) { throw 'Proxy contact changed on a repeated tick.' }
        }
    }
}

# The sign of the incline follows the truck's horizontal right axis,
# independently of body roll, driver ID and the side claimed by the rider.
function Assert-RiderBankFrame($Body,$Previous) {
    $axis=$Body.front;$right=$Body.right;$origin=$Body.center
    foreach ($p in $axis,$right,$origin) { Assert-TerrainPoint $p }
    $zero=@{x=0;y=0;z=0}
    $span=[math]::Sqrt($axis.x*$axis.x+$axis.z*$axis.z)
    $deg=180./[math]::PI
    if ($span -lt .01 -or [math]::Abs((Get-TerrainGap $axis $zero)-1) -gt .003 -or
        [math]::Abs((Get-TerrainGap $right $zero)-1) -gt .003 -or
        [math]::Abs($axis.x*$right.x+$axis.y*$right.y+$axis.z*$right.z) -gt .003 -or
        $axis.z*$right.x-$axis.x*$right.z -le 0 -or [math]::Abs($right.y) -gt 1 -or
        [math]::Abs($Body.roll-$deg*[math]::Asin($right.y)) -gt .01 -or
        [math]::Abs(($Body.heading-$deg*[math]::Atan2($axis.x,$axis.z)+540)%360-180) -gt .01) {
        throw 'Bank axes, heading or measured roll disagree.'
    }
    foreach ($wheel in $Body.wheels) {
        if (!$wheel.grounded) {continue}
        $n=$wheel.normal
        Assert-TerrainPoint $n
        $sq=$n.x*$n.x+$n.y*$n.y+$n.z*$n.z
        $bank=$deg*[math]::Atan2(($n.z*$axis.x-$n.x*$axis.z)/$span,$n.y)
        if ($sq -lt .98 -or $sq -gt 1.02 -or $n.y -le 0 -or [math]::Abs($wheel.bank-$bank) -gt .01) {
            throw 'Wrong wheel normal or cross-slope sign.'
        }
    }
    $increments=$steps=0
    foreach ($rider in $Body.riders) {
        if (!$rider.attached) {continue}
        $m=$rider.result
        Assert-RiderInteger $m.applications
        Assert-RiderInteger $m.player
        foreach ($p in $m.contact,$m.massCenter,$m.applied) { Assert-TerrainPoint $p }
        $x=$m.applied.x-$origin.x;$y=$m.applied.y-$origin.y;$z=$m.applied.z-$origin.z
        $moment=($z*$axis.x-$x*$axis.z)*$m.force
        $arm=$x*$right.x+$y*$right.y+$z*$right.z
        if ($m.player -ne $rider.player -or $m.applications -gt $Body.added -or
            [math]::Abs($m.moment-$moment) -gt .25 -or [math]::Abs($m.lateral-$arm) -gt .001 -or
            (Get-TerrainGap $m.applied $m.massCenter) -gt .002 -or (Get-TerrainGap $m.applied $m.contact) -gt 2.001) {
            throw 'Unmatched rider or applied bank moment.'
        }
        if ($Previous) {
            $before=@($Previous.riders.Where({$_.player -eq $rider.player}))
            if ($before.Count -ne 1 -or $m.applications -le $before[0].result.applications) {
                throw 'Missing individual rider application.'
            }
            $delta=$m.applications-$before[0].result.applications
            if ($steps -and $steps -ne $delta) {throw 'Unequal counts during continuous support.'}
            $steps=$delta
            $increments+=$delta
        }
    }
    if ($Previous -and $increments -ne $Body.added-$Previous.added) {throw 'Unaccounted rider application.'}
}

# Each row has views from the driver and all walkers. The physics owner is
# independent of who drove. A grip, a deck pose or a repeated receipt alone
# cannot establish a measured force.
function Measure-RiderLoadWindow([object[]]$Rows,
    [ValidateSet('Empty','Roof','Center','Uphill','Downhill','Two')]$Kind,[switch]$Moving,[int]$Observations=0,[switch]$Bank) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $members=if ($Kind -eq 'Two') { 3 } else { 2 }
    $count=if ($Kind -eq 'Empty') { 0 } else { $members-1 }
    if ($Rows.Count -lt 6 -or $Rows.Count -gt 240) { throw 'Insufficient or unbounded rider window.' }
    $first=$Rows[0].views[0]; $base=$first.riderLoad
    if ($first.run -isnot [string] -or $first.run -cnotmatch '^[a-f0-9]{32}$') { throw 'Bad run identity.' }
    $prior=@{}; $owner=0; $frames=@()
    $repeats=0; $lastFresh=$null
    foreach ($row in $Rows) {
        if ($row.views.Count -ne $members) { throw 'Expected independent driver and rider clients.' }
        $seen=@{}; $pids=@{}; $auth=$null; $repeat=$false
        foreach ($v in $row.views) {
            $r=$v.riderLoad
            foreach ($i in $v.pid,$v.me,$v.atMs,$v.tick,$r.frame,$r.truck,$r.generation,$r.driver) {
                Assert-RiderInteger $i
            }
            foreach ($i in $r.errors,$r.removed,$r.added) { Assert-RiderInteger $i 0 }
            foreach ($b in $r.owner,$r.kinematic,$v.crew,$v.both,$v.paused) {
                if ($b -isnot [bool]) { throw 'Malformed authority or session flag.' }
            }
            foreach ($n in $r.step,$r.kg,$r.g,$r.roll,$r.speed,$r.forward,$r.turn,$r.heading) {
                if (!(Test-TerrainNumber $n)) { throw 'Invalid body sample.' }
            }
            Assert-TerrainPoint $r.position
            if ($v.run -cne $first.run -or $v.state -cne 'StateGame' -or !$v.crew -or !$v.both -or $v.paused -or
                $seen.ContainsKey($v.me) -or $pids.ContainsKey($v.pid) -or $r.errors -ne 0 -or $r.step -lt 0 -or
                $r.driver -ne $base.driver -or $r.truck -ne $base.truck -or $r.generation -ne $base.generation -or
                $r.g -ne $base.g -or $r.kg -ne $base.kg -or $r.kg -le 0 -or $r.g -le 0 -or
                $r.speed -lt 0 -or [math]::Abs($r.forward) -gt $r.speed+.01 -or
                [math]::Abs($v.atMs-$row.views[0].atMs) -gt 350 -or
                (Get-TerrainGap $r.position $row.views[0].riderLoad.position) -gt .85) { throw 'Broken paired load interval.' }
            $expected=if ($v.me -eq $r.driver) { 'Driving' } else { 'Walking' }
            if ($v.mode -cne $expected) { throw 'Wrong rider role.' }
            if ($Bank) {
                $inputFrame=$r.steering
                Assert-RiderInteger $inputFrame.tick
                $direct=$v.me -eq $r.driver -or $r.owner
                $selected=if ($direct) {$inputFrame.frame} else {$inputFrame.confirmed}
                $tick=if ($direct) {$inputFrame.frameTick} else {$inputFrame.confirmedTick}
                Assert-RiderInteger $tick
                if ($inputFrame.local -isnot [bool] -or $inputFrame.local -ne ($v.me -eq $r.driver) -or
                    $inputFrame.direct -isnot [bool] -or $inputFrame.direct -ne $direct -or
                    $inputFrame.tick -ne $tick -or !(Test-TerrainNumber $selected) -or $selected -ne $r.turn) {
                    throw 'Wrong rider steering source or packet.'
                }
            }
            if ($prior.Count) {
                $last=$prior[$v.me]
                if (!$last -or $v.pid -ne $last.pid -or $r.frame -le $last.riderLoad.frame -or
                    $r.step -le $last.riderLoad.step -or $v.tick -lt $last.tick -or
                    ($v.atMs -le $last.atMs -or $v.atMs-$last.atMs -gt 800) -or $r.removed -ne $last.riderLoad.removed -or
                    $r.added -lt $last.riderLoad.added -or
                    ($r.owner -and $count -and $r.added-$last.riderLoad.added -lt $count) -or
                    ((!$r.owner -or !$count) -and $r.added -ne $last.riderLoad.added)) {
                    throw 'Stale frame, inconsistent load receipt or hidden handoff.'
                }
                if ($v.tick -eq $last.tick) {
                    if (!$Moving -or $Observations -lt $Rows.Count -or $members -ne 2 -or $frames[-1].repeat) {
                        throw 'Stale or repeated nonmoving observation.'
                    }
                    Assert-RiderProxyRepeat $last $v
                    $repeat=$true
                }
            }
            $seen[$v.me]=$v; $pids[$v.pid]=$true
            if ($r.owner) {
                if ($auth -or $r.kinematic -or $r.added -lt $r.removed+$count -or ($owner -and $owner -ne $v.me)) { throw 'Multiple or changed owners.' }
                $auth=$r; $owner=$v.me
            } elseif ($r.wheels.Count -or $r.added -or $r.removed) { throw 'Proxy applied a force.' }
        }
        if (!$auth -or !$seen.ContainsKey($auth.driver)) { throw 'No driver or physics owner.' }
        $wheel=Get-RiderWheelTotals $auth.wheels
        if ($Bank) {
            $previous=if ($prior.Count) {$prior[$owner].riderLoad}
            if ($previous -and $auth.steering.tick -lt $previous.steering.tick) {throw 'Bank input tick went backwards.'}
            Assert-RiderBankFrame $auth $previous
        }
        if (!$Moving -and ($auth.speed -gt .10 -or [math]::Abs($auth.turn) -gt .05 -or $wheel.lifted)) {
            throw 'Not a settled four-wheel measurement.'
        }
        $force=0.; $moment=0.
        foreach ($v in $row.views) {
            $r=$v.riderLoad
            if ($r.riders.Count -ne $members-1) { throw 'Rider count changed.' }
            $ids=@{}
            foreach ($actor in $r.riders) {
                Assert-RiderInteger $actor.player
                foreach ($flag in $actor.attached,$actor.feet,$actor.grip,$actor.hanging) {
                    if ($flag -isnot [bool]) { throw 'Invalid rider state.' }
                }
                if ($actor.player -eq $auth.driver -or !$seen.ContainsKey($actor.player) -or
                    $ids.ContainsKey($actor.player) -or $actor.attached -ne [bool]$count -or
                    ($Kind -in 'Center','Roof' -and (!$actor.feet -or $actor.hanging)) -or
                    ($Kind -in 'Uphill','Downhill','Two' -and (!$actor.grip -or !$actor.hanging -or $actor.feet)) -or
                    ($count -and !$actor.feet -and !($actor.grip -and $actor.hanging)) -or
                    (!$count -and ($actor.feet -or $actor.hanging -or $actor.grip))) { throw 'Unconfirmed contact.' }
                $ids[$actor.player]=$true
                $load=$actor.result
                if (!$r.owner -or !$count) {
                    if ($null -ne $load) { throw 'Unexpected weight on proxy or empty truck.' }
                    continue
                }
                foreach ($n in $load.kg,$load.force,$load.fraction,$load.moment,$load.lateral,$load.error) {
                    if (!(Test-TerrainNumber $n)) { throw 'Missing rider force or moment.' }
                }
                if ($load.kg -ne 80 -or $load.fraction -ne 1 -or [math]::Abs($load.force-$load.kg*$r.g) -gt .025 -or
                    $load.error -lt 0 -or $load.error -gt .25 -or
                    ($Kind -eq 'Center' -and [math]::Abs($load.lateral) -gt .20)) { throw 'Wrong applied rider force or position.' }
                if ($Kind -in 'Uphill','Downhill') {
                    $side=[math]::Sign($wheel.bank)
                    if ($Kind -eq 'Downhill') { $side=-$side }
                    if ($side*$load.lateral -lt .4 -or $side*$load.moment -ge 0) { throw 'Wrong hanging side or torque.' }
                }
                if ($Kind -eq 'Two' -and ([math]::Abs($load.lateral) -lt .4 -or $load.lateral*$load.moment -ge 0)) {
                    throw 'Missing outboard hanging load.'
                }
                $force+=$load.force; $moment+=$load.moment
            }
        }
        if ($repeat) { $repeats++ }
        else {
            if ($repeats -and $lastFresh) {
                foreach ($v in $row.views) {
                    if ($v.atMs-$lastFresh[$v.me].atMs -gt 250) { throw 'Interrupted fresh paired load readings.' }
                }
            }
            $lastFresh=$seen
        }
        $frames+=@{body=$auth;wheel=$wheel;force=$force;moment=$moment;repeat=$repeat}
        $prior=$seen
    }
    if ($Rows[-1].views[0].atMs-$first.atMs -lt 750) { throw 'Too brief to measure suspension.' }
    if ($Bank -and $frames[-1].body.steering.tick -eq $frames[0].body.steering.tick) {
        throw 'No fresh steering evidence during bank motion.'
    }
    $fresh=$frames.Count-$repeats
    if ($repeats -and ($frames[-1].repeat -or $fresh -lt 6 -or $fresh -lt .75*$Observations)) {
        throw 'Missing fresh moving overlap.'
    }
    return @{frames=$frames;owner=$owner;first=$first;last=$prior;fresh=$fresh}
}

function Compare-RiderPass($Reference,$Pass,[switch]$Moving) {
    $a=$Reference.frames
    $b=$Pass.frames
    if ($Moving -and $a.Count -ne $b.Count) { throw 'Moving passes must have matched stations.' }
    $sum=0.; $bias=0.; $roll=0.; $load=0.; $compression=0.; $travel=0.; $moment=0.
    $bank=0.; $lift=0; $restored=$false
    foreach ($i in 0..($b.Count-1)) {
        $lhs=$a[[math]::Min($i,$a.Count-1)]; $rhs=$b[$i]
        $base=$lhs.body; $probe=$rhs.body
        if ($lhs.wheel.shape -cne $rhs.wheel.shape -or $base.kg -ne $probe.kg -or $base.g -ne $probe.g -or
            [math]::Abs($base.forward-$probe.forward) -gt .25 -or [math]::Abs($base.speed-$probe.speed) -gt .25 -or
            [math]::Abs($base.turn-$probe.turn) -gt .035 -or
            [math]::Abs(($base.heading-$probe.heading+540)%360-180) -gt 2.5 -or
            [math]::Abs($lhs.wheel.bank-$rhs.wheel.bank) -gt 2.5 -or
            (Get-TerrainGap $base.position $probe.position) -gt .35) { throw 'Course, input or chassis mismatch.' }
        if ($Moving -and ($probe.speed -lt .6 -or [math]::Abs($lhs.wheel.bank) -lt 4 -or [math]::Abs($rhs.wheel.bank) -lt 4 -or
            [math]::Sign($rhs.wheel.bank) -ne [math]::Sign($a[0].wheel.bank))) {
            throw 'No consistent moving side slope.'
        }
        if ($rhs.wheel.lifted) { $lift++; $restored=$false }
        elseif ($lift) { $restored=$true }
        $sum+=$rhs.wheel.sum-$lhs.wheel.sum; $bias+=$rhs.wheel.bias-$lhs.wheel.bias
        $compression+=$rhs.wheel.compression-$lhs.wheel.compression
        $travel+=$rhs.wheel.travel-$lhs.wheel.travel
        $roll+=$probe.roll-$base.roll; $bank+=$rhs.wheel.bank; $load+=$rhs.force; $moment+=$rhs.moment
    }
    $n=$b.Count
    return [ordered]@{samples=$n;forceN=$load/$n;momentNm=$moment/$n;bankDeg=$bank/$n;deltaWheelLoad=$sum/$n
        deltaRightMinusLeft=$bias/$n;deltaCompression=$compression/$n;deltaTravel=$travel/$n
        deltaRollDeg=$roll/$n;liftSamples=$lift;recoveredFromLift=$restored}
}

# The route's static result is distinct from the bank and 3-client evidence.
# Motion inputs must be full fresh station-matched windows for every case,
# with one view from the driver and one from each exterior rider.
function Test-RiderLoadRoute([object[]]$Empty,[object[]]$Loaded,[switch]$Approach,
    [object[]]$Uphill,[object[]]$Downhill,[object[]]$Two,[object[]]$Released) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $base=Measure-RiderLoadWindow $Empty Empty -Moving:$Approach -Bank:$Approach
    $case=if ($Approach) { 'Center' } else { 'Roof' }
    $one=Measure-RiderLoadWindow $Loaded $case -Moving:$Approach -Bank:$Approach
    $delta=Compare-RiderPass $base $one -Moving:$Approach
    $result=[ordered]@{status='PASS';comparison=$case;one=$delta;bank='UNRUN';two='UNRUN';release='UNRUN'}
    if (!$Approach) {
        if ($Uphill -or $Downhill -or $Two) { throw 'Use -Approach for the matched bank suite.' }
        foreach ($v in $Loaded[0].views) {
            $earlier=$base.last[$v.me]
            if ($earlier.run -cne $v.run -or $earlier.pid -ne $v.pid -or $v.atMs -le $earlier.atMs -or
                ($v.riderLoad.owner -and $v.riderLoad.added -le $earlier.riderLoad.added) -or
                $v.riderLoad.removed -lt $earlier.riderLoad.removed -or $v.riderLoad.step -le $earlier.riderLoad.step -or
                $v.tick -le $earlier.tick -or $v.riderLoad.driver -ne $earlier.riderLoad.driver -or
                $v.riderLoad.truck -ne $earlier.riderLoad.truck -or $base.owner -ne $one.owner -or
                $v.riderLoad.generation -ne $earlier.riderLoad.generation) { throw 'Different parked session or truck.' }
        }
        if ($delta.deltaWheelLoad -le .01 -and $delta.deltaCompression -le .0001) {
            throw 'No added wheel load or compression measured.'
        }
    } else {
        if (!$Uphill -or !$Downhill -or (Get-TerrainGap $base.frames[0].body.position $base.frames[-1].body.position) -lt .5) {
            throw 'Require the complete moving bank comparison.'
        }
        $up=Compare-RiderPass $base (Measure-RiderLoadWindow $Uphill Uphill -Moving -Bank) -Moving
        $down=Compare-RiderPass $base (Measure-RiderLoadWindow $Downhill Downhill -Moving -Bank) -Moving
        $side=[math]::Sign($up.bankDeg)
        if ($side*($up.deltaRightMinusLeft-$delta.deltaRightMinusLeft) -le 0 -or
            $side*($down.deltaRightMinusLeft-$delta.deltaRightMinusLeft) -ge 0 -or
            $side*($up.deltaRollDeg-$delta.deltaRollDeg) -ge 0 -or
            $side*($down.deltaRollDeg-$delta.deltaRollDeg) -le 0) { throw 'No opposing roll and wheel load changes.' }
        $result.bank=@{uphill=$up;downhill=$down}
        if ($Two) {
            $pair=Measure-RiderLoadWindow $Two Two -Moving -Bank
            $result.two=Compare-RiderPass $base $pair -Moving
            if ($result.two.forceN -le $delta.forceN -or
                ($result.two.deltaWheelLoad -le $delta.deltaWheelLoad -and
                $result.two.deltaCompression -le $delta.deltaCompression)) {
                throw 'The second hanging load has no independent suspension response.'
            }
            $result.two.hanging=2
            $result.two.extraForceN=$result.two.forceN-$delta.forceN
            $result.two.applications=@(foreach ($actor in $pair.frames[-1].body.riders) {
                $firstReceipt=$pair.frames[0].body.riders.Where({$_.player -eq $actor.player})[0].result
                $actor.result.applications-$firstReceipt.applications
            })
        }
    }
    if ($Released) {
        $off=Measure-RiderLoadWindow $Released Empty
        foreach ($v in $Released[0].views) {
            $prior=$one.last[$v.me]
            $end=$v.riderLoad
            if ($off.owner -ne $one.owner -or $v.run -cne $prior.run -or $prior.pid -ne $v.pid -or
                $v.tick -le $prior.tick -or $prior.atMs -ge $v.atMs -or $prior.riderLoad.step -ge $end.step -or
                $end.truck -ne $prior.riderLoad.truck -or $end.driver -ne $prior.riderLoad.driver -or
                $end.generation -ne $prior.riderLoad.generation -or $end.added -lt $prior.riderLoad.added -or
                ($end.owner -and $end.removed -le $prior.riderLoad.removed)) { throw 'No subsequent measured release.' }
        }
        $result.release='PASS'
    }
    return $result
}

# Synthetic duplicate between two fresh readings. Only the proxy's network
# tick repeats. Both render frames, fixed clocks and the real owner advance.
function Add-RiderRepeatFixture($Track,[int]$Index) {
    $extra=$Track[$Index] | ConvertTo-Json -Depth 20 -Compress | ConvertFrom-Json -AsHashtable
    $extra.atMs+=48; $extra.riderLoad.step+=.04
    if ($extra.Contains('motion')) { $extra.motion.time+=.04 }
    $all=@($Track[0..$Index]) + @($extra) + @($Track[($Index+1)..($Track.Count-1)])
    foreach ($v in $all[($Index+1)..($all.Count-1)]) {
        $v.riderLoad.frame++
        if ($v.Contains('motion')) { $v.motion.frame++; $v.roof.frame++ }
        if ($v.riderLoad.owner) {
            $v.tick++; $v.riderLoad.added++
            foreach ($person in $v.riderLoad.riders) {
                if ($person.result -and $person.result.Contains('applications')) { $person.result.applications++ }
            }
        }
    }
    $all
}
function Test-RiderLoadFixtures {
    $ErrorActionPreference='Stop'
    $checks=0
    # A real unloaded coast passed the general parked check one sample
    # early. The 0.102 m/s owner sample must not start the 900 ms window.
    foreach ($driverOwns in $true,$false) {
        foreach ($speed in .119,.102,.100,.019,.010,.002,0) {
            $owner=@{owner=$true;speed=$speed}
            $other=@{owner=$false;speed=.010}
            $a,$b=if ($driverOwns) {$owner,$other} else {$other,$owner}
            if ((Test-RiderWindowStart $a $b) -ne ($speed -le .10)) {
                throw "Wrong parked window start at $speed."
            }
            $checks++
        }
    }
    if ((Test-RiderWindowStart $owner $owner) -or (Test-RiderWindowStart $other $other) -or
        (Test-RiderWindowStart @{owner=$true;speed=[double]::NaN} $other)) {
        throw 'Invalid stationary rider owner.'
    }
    $checks+=3
    function New-Window($Kind,[int]$Offset=0) {
        $hanging=$Kind -in 'Uphill','Downhill','Two'
        $attached=$Kind -notin 'Empty','Released'
        $n=if ($Kind -eq 'Two') {3} else {2}
        $right=if ($Kind -in 'Uphill','Two') {$sign} elseif ($Kind -eq 'Downhill') {-$sign} else {0}
        $rad=[math]::PI/180.
        $roll=(12*$sign-$right)*$rad
        $lever=($right-.5*[math]::Sin($roll))/[math]::Cos($roll)
        $riders=@(1..$n | Where-Object {$_ -ne $pilot})
        foreach ($i in 0..6) {
            $frame=$Offset+$i+10
            $views=foreach ($who in 1..$n) {
                $auth=$who -eq $simulator
                $load=if ($auth -and $attached) { ($n-1)*$frame } elseif ($auth -and $Kind -eq 'Released') {$Offset} else {0}
                $people=@(foreach ($p in $riders) {
                    $receipt=if ($auth -and $attached) {
                        $z=$speed*$i*.15+.45*($p-2)
                        $point=@{x=$lever;y=2.5;z=$z}
                        @{player=$p;applications=$frame;kg=80;fraction=1;force=784.8;lateral=$right;moment=-784.8*$lever
                            error=.02;massCenter=$point;applied=$point;contact=@{x=$right;y=3.;z=$z}}
                    } else { $null }
                    @{player=$p;attached=$attached;grip=$hanging;hanging=$hanging;feet=($attached -and !$hanging);result=$receipt}
                })
                $wheels=@(if ($auth) {
                    foreach ($x in -1,1) {
                        foreach ($z in -1,1) {
                            $change=if ($attached) { 196*($n-1)+$x*$right*125 } else {0}
                            @{x=$x;z=$z;bank=12*$sign;compression=.32+$change*.0001;travel=.35;
                                normal=@{x=-[math]::Sin(12*$sign*$rad);y=[math]::Cos(12*$rad);z=0.}
                                wheelLoad=3500+$change;vertical=3500+$change;grounded=$true}
                        }
                    }
                })
                $mode=if ($who -eq $pilot) { 'Driving' } else { 'Walking' }
                $r=@{frame=$frame;step=$frame*.15;owner=$auth;kinematic=!$auth;truck=22;generation=3;driver=$pilot
                    speed=$speed;forward=$speed;heading=0;turn=.01;roll=12*$sign-$right;g=9.81;kg=1400
                    center=@{x=0.;y=2.;z=$speed*$i*.15};front=@{x=0.;y=0.;z=1.}
                    right=@{x=[math]::Cos($roll);y=[math]::Sin($roll);z=0.}
                    steering=@{local=$who -eq $pilot;direct=($auth -or $who -eq $pilot);tick=$frame;frameTick=$frame
                        frame=.01;confirmed=$(if ($auth){0.}else{.01});confirmedTick=$(if ($auth){0}else{$frame})}
                    position=@{x=0.;y=2.;z=$speed*$i*.15};wheels=$wheels;added=$load;errors=0;riders=$people
                    removed=[int]($auth -and $Kind -eq 'Released')}
                @{run='b'*32;pid=1000+$who;me=$who;atMs=$frame*150;tick=$frame;mode=$mode
                    state='StateGame';crew=$true;both=$true;paused=$false;riderLoad=$r}
            }
            @{views=$views}
        }
    }
    function Reject($Case,[scriptblock]$Probe) {
        $rejected=$false
        try { $null=& $Probe } catch { $rejected=$true }
        if (!$rejected) { throw "Rider regression accepted $Case." }
    }
    foreach ($pilot in 1,2) {
        $sign=if ($pilot -eq 1) {1} else {-1}
        $simulator=1
        $speed=0
        $base=New-Window Empty
        $roof=New-Window Roof 12
        # The real pair is read from JSON and may use 64-bit times.
        $probe=@{empty=$base;loaded=$roof;released=(New-Window Released 30)} |
            ConvertTo-Json -Depth 20 -Compress | ConvertFrom-Json
        $pass=Test-RiderLoadRoute $probe.empty $probe.loaded -Released $probe.released
        if ($pass.release -cne 'PASS' -or $pass.bank -cne 'UNRUN' -or $pass.two -cne 'UNRUN' -or
            [math]::Abs($pass.one.forceN-784.8) -gt .01) { throw 'Incorrect parked result.' }
        $checks++
        foreach ($edit in @(
            { $a.owner=$false },{ $p.owner=$true },{ $a.generation++ },{ $p.added++ },{ $a.errors++ },
            { $p.driver=3 },{ $a.step=$bad[1].views[0].riderLoad.step },{ $a.riders[0].player='2' },
            { $a.riders[0].result.force*=2 },{ $a.riders[0].result=$null },{ $p.riders[0].attached=$false },
            { $a.wheels[0].wheelLoad=[double]::NaN },{ $a.wheels[1]=$a.wheels[0] },
            { $bad[2].views[0].paused=$true },{ $a.position.x=4 },{ $a.speed=1 })) {
            $bad=New-Window Roof 12
            $a=$bad[2].views[0].riderLoad; $p=$bad[2].views[1].riderLoad
            & $edit
            Reject $edit { Test-RiderLoadRoute $base $bad }
            $checks++
        }
        Reject 'unchanged wheels' {
            $bad=New-Window Roof 12
            foreach ($row in $bad) { $row.views[0].riderLoad.wheels=$base[0].views[0].riderLoad.wheels }
            Test-RiderLoadRoute $base $bad
        }
        Reject 'premature release' { Test-RiderLoadRoute $base $roof -Released $base }
        Reject 'hidden receipt reset' {
            $off=New-Window Released 30
            foreach ($row in $off) { $row.views[0].riderLoad.added=2 }
            Test-RiderLoadRoute $base $roof -Released $off
        }
        $checks+=3
        # From still load through one moving interval, then a single release.
        # Keep the authority constant while the rider swaps sides.
        $speed=1.5
        $ride=New-Window Roof 20
        $off=New-Window Released 27
        $off[0].views[0].riderLoad.added=$ride[-1].views[0].riderLoad.added
        $tracks=@{Walker=@();Driver=@()}
        $walk=2-$pilot; $drive=$pilot-1
        $reference=@(@{views=@($roof[-1].views[$walk],$roof[-1].views[$drive])})
        $sequence=@($roof[-1])+$ride+@($off[0])
        foreach ($k in 0..8) {
            foreach ($v in $sequence[$k].views) {
                $r=$v.riderLoad; $z=$r.position.z
                $foot=@{x=.175;y=3.;z=$z}
                $v.roof=@{rider=3-$pilot;truck=22;generation=3;releases=1+[int]($k -eq 8)
                    speed=$r.speed;point=@{x=.175;y=1;z=0};world=$foot;root=$foot;up=1;gap=.01
                    velocity=@{x=0;y=0;z=$r.speed};survey=@{top=3};attached=$k -lt 8;resolved=$true;measured=$true}
                $r.front=@{x=0;y=0;z=1}; $r.right=@{x=1;y=0;z=0}; $r.center=$r.position
                if ($r.owner -and $k -in 1..7) {
                    $force=$r.riders[0].result
                    $force.applied=$force.massCenter=@{x=.175;y=3.9;z=$z}
                    $force.contact=$foot; $force.lateral=.175; $force.moment=-137.34
                }
            }
            $tracks.Walker+=$sequence[$k].views[$walk]
            $tracks.Driver+=$sequence[$k].views[$drive]
        }
        $sample=@{tracks=$tracks;before=$reference}|ConvertTo-Json -Depth 15 -Compress
        $test=$sample|ConvertFrom-Json -AsHashtable
        $check=Measure-LoadedMotion $test.tracks Walker Driver $test.before
        if ($check.samples -ne 7 -or $check.releaseCount -ne 1 -or [math]::Abs($check.forceN-784.8) -gt .01 -or
            [math]::Abs($check.meanMomentNm+137.34) -gt .01) { throw 'Incorrect moving load or moment.' }
        $checks++
        foreach ($role in 'Walker','Driver') {
            $test.tracks[$role]=@(Add-RiderRepeatFixture $test.tracks[$role] 2)
        }
        $again=Measure-LoadedMotion $test.tracks Walker Driver $test.before
        if ($again.samples -ne $check.samples -or $again.loadedMs -ne $check.loadedMs -or
            $again.forceN -ne $check.forceN -or $again.ownerApplications -ne $check.ownerApplications+1) {
            throw 'Repeated proxy tick earned motion credit or hid an owner receipt.'
        }
        $checks++
        # In a real 23-pair roof ride the very last rider tick repeated
        # just before release. Earlier fresh motion cannot certify that end.
        $tail=$sample|ConvertFrom-Json -AsHashtable
        foreach ($role in 'Walker','Driver') {
            $tail.tracks[$role]=@(Add-RiderRepeatFixture $tail.tracks[$role] 7)
        }
        try {
            $null=Measure-LoadedMotion $tail.tracks Walker Driver $tail.before
            throw 'Repeated last tick accepted as a fresh roof endpoint.'
        } catch {
            if ($_.Exception.Message -cne 'Missing fresh moving overlap.') { throw }
        }
        $checks++
        $replay=$test|ConvertTo-Json -Depth 18 -Compress
        foreach ($edit in @(
            { $owner[3].tick-- }, { $owner[3].riderLoad.added-- }, { $owner[3].riderLoad.riders[0].result.moment+=4 },
            { $proxy[3].riderLoad.step=$proxy[2].riderLoad.step },{ $proxy[3].riderLoad.frame-- },
            { $proxy[3].atMs+=40 }, { $proxy[3].riderLoad.position.x+=.01 }, { $proxy[3].riderLoad.roll+=.1 },
            { $proxy[3].roof.point.x+=.001 }, { $proxy[3].riderLoad.removed++ }, { $proxy[3].tick-- },
            { $proxy[4].tick=$proxy[3].tick }, { $proxy[4].atMs+=105 })) {
            $test=$replay|ConvertFrom-Json -AsHashtable
            $bad=$test.tracks
            $owner=$bad.Walker; $proxy=$bad.Driver
            if ($drive -eq 0) { $owner=$bad.Driver; $proxy=$bad.Walker }
            & $edit
            Reject $edit { Measure-LoadedMotion $bad Walker Driver $test.before }
            $checks++
        }
        foreach ($edit in @(
            { $result.moment*=-1 },{ $result.applied.x+=.20 },{ $result.contact.z+=.50 },
            { $owner[3].riderLoad.added=$owner[2].riderLoad.added },{ $proxy[3].riderLoad.added=1 },
            { $bad.Walker[3].roof.measured=$false },{ $bad.Driver[3].roof.generation++ },
            { $owner[8].riderLoad.removed=0 },{ $owner[8].riderLoad.removed=2 },
            { $owner[8].atMs+=1000 },{ $owner[8].riderLoad.riders[0].result=$result },
            { $test.before[0].views[0].pid++ })) {
            $test=$sample|ConvertFrom-Json -AsHashtable
            $bad=$test.tracks
            $owner=$bad.Walker; $proxy=$bad.Driver
            if ($drive -eq 0) { $owner=$bad.Driver; $proxy=$bad.Walker }
            $result=$owner[3].riderLoad.riders[0].result
            & $edit
            Reject $edit { Measure-LoadedMotion $bad Walker Driver $test.before }
            $checks++
        }
        $base=New-Window Empty
        $center=New-Window Center 20
        $up=New-Window Uphill 40
        $down=New-Window Downhill 60
        $two=New-Window Two 80
        $passes=@{Empty=$base;Loaded=$center;Uphill=$up;Downhill=$down;Approach=$true;Two=$two}
        $bank=Test-RiderLoadRoute @passes
        if ($bank.bank.uphill.momentNm*$sign -ge 0 -or [math]::Abs($bank.two.forceN-1569.6) -gt .01 -or
            $bank.two.hanging -ne 2 -or [math]::Abs($bank.two.extraForceN-784.8) -gt .01 -or
            ($bank.two.applications -join ',') -cne '6,6') {
            throw 'Bank or independent pair comparison incorrect.'
        }
        $checks++
        foreach ($edit in @(
            { $u.turn=.55 },{ $u.speed=2.4 },{ $u.heading=-34 },{ $u.roll=12*$sign },
            { $u.riders[0].result.moment*=-1 },{ $u.riders[0].hanging=$false },
            { $t.steering.frame=.7 },{ $t.steering.direct=$false },{ $t.steering.local=!$t.steering.local },
            { $t.steering.tick=$t.steering.frameTick=88 },
            { $t.wheels[0].normal.x*=-1 },{ $t.right.y*=-1 },{ $t.riders[1].result.moment+=30 },
            { $t.riders[1].result.applications=8 },{ $t.riders[1].result.player=$t.riders[0].player },
            { $t.riders[1].result.applied.x+=.15 },{ $t.riders[1].grip=$false },
            { $t.wheels=$center[$j].views[0].riderLoad.wheels },
            { foreach ($v in $passes.Two[$j].views) {
                foreach ($actor in $v.riderLoad.riders) {$actor.feet=$true;$actor.grip=$actor.hanging=$false}
            } },
            { $t.riders[0].player=$t.riders[1].player },{ $t.riders[0].result=$null })) {
            $passes.Uphill=New-Window Uphill 40
            $passes.Two=New-Window Two 80
            foreach ($j in 0..6) {
                $u=$passes.Uphill[$j].views[0].riderLoad
                $t=$passes.Two[$j].views[0].riderLoad
                & $edit
            }
            Reject $edit { Test-RiderLoadRoute @passes }
            $checks++
        }
        # Flip the actual contact normals without changing the driver or
        # simulation authority. The uphill sign must follow the ground.
        $sign=-$sign
        $mirror=Test-RiderLoadRoute -Empty (New-Window Empty) -Loaded (New-Window Center 20) -Approach `
            -Uphill (New-Window Uphill 40) -Downhill (New-Window Downhill 60) -Two (New-Window Two 80)
        if ($mirror.bank.uphill.momentNm*$bank.bank.uphill.momentNm -ge 0 -or
            $mirror.bank.uphill.deltaRightMinusLeft*$bank.bank.uphill.deltaRightMinusLeft -ge 0 -or
            $mirror.two.hanging -ne 2) {throw 'Counterweight sign followed the driver instead of the ground.'}
        $checks++
    }
    return $checks
}
