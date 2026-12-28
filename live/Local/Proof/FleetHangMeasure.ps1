#Requires -Version 7.2
# Derive the comparison windows from the two people's observed Z and flight
# edges. All three processes must independently see the same supported body.
function Get-HangEdges($Role,$Track,$Before,$After,$Truck,$Generation,[switch]$Creep) {
    $start=$Before.grip
    $end=$After.grip
    $id=$Before.me
    $side=$start.overhead.site.side
    $point=$start.offer.point
    Assert-RiderInteger $end.releaseAt
    if (!$start.overhead.ready -or !$Before.motion.grounded -or !$After.motion.grounded -or
        $start.attempts -or $start.releases -or $start.down -or $start.hanging -or $start.grip -or
        $end.attempts -ne 1 -or $end.releases -ne 1 -or $end.releasedBy -ne $id -or $end.travel.heldAtRelease -or
        $end.down -or $end.hanging -or $end.grip -or $side -notin -1,1 -or $side*$point.x -lt .4 -or
        $end.releaseAt -ge $After.atMs -or $end.releaseAt -le $Before.atMs) {throw "Unpaired $Role offer or release."}
    foreach ($c in $start.offer,$end.last,$end.released) {Assert-RoofHold $c $Truck $Generation $point}
    $down=0L; $hop=0L; $hung=0L; $up=0L
    foreach ($v in $Track) {
        $g=$v.grip
        if ($g.rider -ne $id -or !$g.local -or !$g.keyboard -or $g.travel.heldAtRelease -or
            $g.down -isnot [bool] -or $g.hanging -isnot [bool] -or $v.motion.owner -ne $id -or
            $v.motion.grounded -isnot [bool] -or $g.attempts -gt 1 -or $g.releases -gt 1) {
            throw "Missing $Role contact controls."
        }
        Assert-TerrainPoint $g.feet
        if ($g.down) {
            if ($up -or $g.releases) {throw "Repeated or held $Role grip after release."}
            if (!$down) {$down=$v.atMs}
            if (!$hop -and !$g.hanging -and !$g.grip -and !$v.motion.grounded -and
                $g.feet.y-$start.feet.y -gt .018 -and !$v.riderLoad.riders.Where({$_.player -eq $id})[0].attached) {
                $hop=$v.atMs
            }
            if ($g.hanging) {
                if (!$hop -or $v.motion.grounded -or !$g.resolved -or $g.attempts -ne 1) {throw "No real $Role hop."}
                Assert-RoofHold $g.grip $Truck $Generation $point
                if (!$hung) {$hung=$v.atMs}
            } elseif ($hung) {throw "Lost $Role grip with Z held."}
        } elseif ($down -and !$up) {$up=$v.atMs}
    }
    if (!$hung -or $hung -le $hop -or !$up -or [math]::Abs($up-$end.releaseAt) -gt 270 -or
        $up-$down -lt 3300 -or $up-$down -gt 35500 -or $down -le $Before.atMs -or
        ($Role -cne 'Guest' -and ($up-$down -gt $(if ($Creep){10300}else{4800}) -or
            ($Creep -and $up-$down -lt 9650)))) { throw "Unobserved $Role high hold or independent Z release." }
    Assert-TerrainPoint $start.feet
    return @{id=$id;side=$side;point=$point;down=$down;hop=$hop;hung=$hung;up=$up;end=$end.releaseAt;ground=$start.feet.y}
}

function Assert-HangStream($Role,$Track,$Before,$After,$Driver,$Partner,[switch]$Creep) {
    $src=$Before[$Role]
    $final=$After[$Role]
    $mode=if ($Role -ceq $Driver) {'Driving'} else {'Walking'}
    $key=$Before[$Driver]
    $seat=if ($Role -ceq $Driver) {0} else {-1}
    foreach ($bound in $src,$final) {
        if ($bound.view.seat -ne $seat -or $bound.view.truck -ne $src.current -or $bound.current -ne $src.current -or
            $bound.view.generation -ne $src.view.generation -or $bound.riderLoad.truck -ne $key.current -or
            $bound.riderLoad.driver -ne $key.me -or $bound.riderLoad.generation -ne $key.view.generation) {
            throw 'Lost the assigned seat, home or truck.'
        }
    }
    if ($src.run -cne $key.run -or $final.run -cne $key.run -or $final.pid -ne $src.pid -or $final.me -ne $src.me -or
        $final.mode -cne $mode -or $src.mode -cne $mode -or $Track.Count -lt 40 -or $Track.Count -gt 950) {
        throw "Invalid $Role hang boundaries."
    }
    $last=$null
    foreach ($v in $Track) {
        $r=$v.riderLoad
        foreach ($n in $v.atMs,$v.tick,$r.frame) {Assert-RiderInteger $n}
        foreach ($n in $r.added,$r.removed,$r.errors) {Assert-RiderInteger $n 0}
        foreach ($n in $r.step,$r.speed,$r.kg,$r.g,$r.roll,$r.heading) {
            if (!(Test-TerrainNumber $n)) {throw 'Missing measured truck sample.'}
        }
        if ($v.run -cne $key.run -or $v.pid -ne $src.pid -or $v.me -ne $src.me -or $v.mode -cne $mode -or
            !$v.crew -or !$v.both -or $v.paused -ne $false -or $v.state -cne 'StateGame' -or
            $v.atMs -le $src.atMs -or $v.atMs -gt $final.atMs+450 -or $r.errors -or $r.truck -ne $key.current -or
            $r.generation -ne $key.view.generation -or $r.driver -ne $key.me -or $r.riders.Count -ne 2 -or
            $r.owner -isnot [bool] -or $r.owner -ne ($Role -ceq 'Host') -or ($r.owner -and $r.kinematic -ne $false) -or
            $r.steering.local -isnot [bool] -or $r.steering.local -ne ($Role -ceq $Driver) -or
            $r.steering.direct -isnot [bool] -or $r.steering.direct -ne ($r.owner -or $r.steering.local) -or
            (!$r.owner -and ($r.added -or $r.removed -or $r.wheels.Count)) -or $r.step -le 0 -or
            $r.kg -le 0 -or $r.g -le 0 -or $r.speed -lt 0 -or $r.speed -gt 1.5 -or (!$Creep -and $r.speed -gt .2) -or
            $r.kg -ne $key.riderLoad.kg -or $r.g -ne $key.riderLoad.g -or
            ($last -and ($v.atMs -le $last.atMs -or $v.atMs-$last.atMs -gt 325 -or $v.tick -lt $last.tick -or
                $r.frame -le $last.riderLoad.frame -or $r.step -lt $last.riderLoad.step -or
                $r.added -lt $last.riderLoad.added -or $r.removed -lt $last.riderLoad.removed))) {
            throw "Changed $Role load source or discontinuous observation."
        }
        foreach ($name in 'Guest',$Partner) {
            $a=$r.riders.Where({$_.player -eq $Before[$name].me})
            if ($a.Count -ne 1 -or $a[0].feet -or (!$r.owner -and $a[0].result)) {throw 'Changed rider identity or contact.'}
        }
        $last=$v
    }
}

function Measure-HangStage($Tracks,$From,$Until,$Edges,$Key,[string[]]$Loaded,[int]$Removed) {
    $views=@{}; $cursor=@{}; $used=@{}
    foreach ($name in 'Host','Guest','Third') {
        $views[$name]=@($Tracks[$name].Where({$_.atMs -ge $From -and $_.atMs -le $Until}))
        $cursor[$name]=0; $used[$name]=-1
        if (!$views[$name].Count) {throw "No $name plateau."}
        foreach ($v in $views[$name]) {
            $b=$v.riderLoad
            if ($Edges.ContainsKey($name) -and ($v.grip.down -ne ($name -cin $Loaded) -or
                $v.motion.grounded -eq ($name -cin $Loaded))) {throw "Unconfirmed $name controls during plateau."}
            foreach ($who in $Edges.Keys) {
                $e=$Edges[$who]; $live=$who -cin $Loaded
                $a=$b.riders.Where({$_.player -eq $e.id})[0]
                foreach ($x in $a.hanging,$a.grip,$a.attached) {
                    if ($x -isnot [bool] -or $x -ne $live) { throw "Lost $who contact on $name." }
                }
                if ([bool]$a.result -ne ($live -and $name -ceq 'Host') -or [bool]$a.hold -ne $live) { throw 'Missing or duplicated weight.' }
                if (!$live) {continue}
                $hold=$a.hold
                Assert-RoofHold $hold.grip $Key.current $Key.view.generation $e.point
                Assert-TerrainPoint $hold.point
                Assert-TerrainPoint $hold.feet
                if (!(Test-TerrainNumber $hold.palmError) -or $hold.palmError -lt 0 -or $hold.palmError -gt .06 -or
                    $hold.feet.y-$e.ground -lt .05 -or $hold.feet.y-$e.ground -gt .37 -or
                    [math]::Abs($hold.point.y-$hold.feet.y-1.77) -gt .055) {throw 'Suspended hands or feet drifted.'}
                if ($name -ceq 'Host') {
                    Assert-HangForce $b $a
                    if ($a.result.lateral*$e.side -lt .4 -or (Get-TerrainGap $hold.point $a.result.contact) -gt .09) {
                        throw 'Wrong side or point for applied force.'
                    }
                }
            }
        }
    }
    $previous=$null; $shape=$null; $frames=@(); $last=$null
    foreach ($v in $views.Host) {
        $b=$v.riderLoad
        if ($b.removed -ne $Removed) {throw 'Unexpected retirement of rider weight.'}
        if ($previous -and $b.step -eq $previous.step) {continue}
        Assert-RiderBankFrame $b $previous
        $previous=$b
        $w=Get-RiderWheelTotals $b.wheels
        if (!$shape) {$shape=$w.shape}
        if ($w.lifted -or $shape -cne $w.shape) {throw 'Lost native tyre contact.'}
        $ok=$true
        foreach ($name in 'Guest','Third') {
            $seq=$views[$name]; $i=$cursor[$name]
            while ($i+1 -lt $seq.Count -and [math]::Abs($seq[$i+1].atMs-$v.atMs) -lt [math]::Abs($seq[$i].atMs-$v.atMs)) {$i++}
            $cursor[$name]=$i
            $p=$seq[$i]
            if (($used[$name] -ge 0 -and $p.tick -le $seq[$used[$name]].tick) -or
                [math]::Abs($p.atMs-$v.atMs) -gt 120) {$ok=$false; continue}
            foreach ($actor in $b.riders.Where({$_.hanging})) {
                $peer=$p.riderLoad.riders.Where({$_.player -eq $actor.player})[0]
                if ((Get-TerrainGap $peer.hold.feet $actor.hold.feet) -gt .16 -or
                    (Get-TerrainGap $peer.hold.point $actor.hold.point) -gt .16) {throw 'Unmatched peer high hold.'}
            }
        }
        if (!$ok) {continue}
        if ($last -and $v.atMs-$last -gt 325) {throw 'Sparse matched high holds.'}
        $last=$v.atMs
        $used.Guest=$cursor.Guest; $used.Third=$cursor.Third
        $frame=@{ms=$last;tyres=$w.sum;bias=$w.bias;compression=$w.compression;bank=$w.bank;roll=$b.roll;force=0.;Host=0.;Guest=0.;Third=0.}
        foreach ($name in $Loaded) {
            $a=$b.riders.Where({$_.player -eq $Edges[$name].id})[0]
            $frame[$name]=$a.result.moment
            $frame.force+=$a.result.force
        }
        $frames+=$frame
    }
    if ($frames.Count -lt 6 -or $last-$frames[0].ms -lt 500 -or $frames[0].ms-$From -gt 325 -or
        $Until-$last -gt 325) {throw 'Short or unmatched three-person measurement.'}
    $means=[ordered]@{paired=$frames.Count;ms=$last-$frames[0].ms;shape=$shape}
    foreach ($keyName in 'tyres','bias','compression','bank','roll','force','Guest','Third','Host') {
        $means[$keyName]=($frames | ForEach-Object {$_[$keyName]} | Measure-Object -Average).Average
    }
    return $means
}

function Measure-HangCreep($Tracks,$Edges) {
    $start=$Edges.Third.hung+500
    $end=$Edges.Third.up-150
    $ready=$pulse=$down=$up=$rest=0L; $ticks=@{}; $peak=0.
    foreach ($v in $Tracks.Host) {
        $r=$v.riderLoad; $c=$r.steering.creep
        foreach ($flag in $c.key,$c.action,$c.ready,$c.pressed,$c.supported) {
            if ($flag -isnot [bool]) {throw 'Unobserved driver control.'}
        }
        foreach ($value in $c.along,$c.lateral,$c.throttle,$c.brake,$c.peak,$r.turn,$r.forward) {
            if (!(Test-TerrainNumber $value)) {throw 'Unobserved native drive response.'}
        }
        if (!$r.steering.local -or !$r.steering.direct -or $r.steering.tick -ne $r.steering.frameTick -or
            [math]::Abs($r.turn) -gt .05 -or [math]::Abs($c.lateral) -gt .18 -or
            $c.along -lt -.10 -or $c.along -gt 1.8 -or $c.peak -gt 1.5 -or ($pulse -and !$c.pressed)) {
            throw 'Lost straight, observed forward motion.'
        }
        if ($v.atMs -lt $start -or $v.atMs -gt $end) {
            if ($c.key -or $c.action -or $c.throttle -gt .02 -or $r.speed -gt .2 -or
                ($v.atMs -lt $start -and $c.pressed)) {throw 'Motion outside both loaded holds.'}
            continue
        }
        if (!$c.supported -or $c.strip -ne 100 -or $c.pads -ne 22 -or $r.forward -lt -.1) {
            throw 'Lost measured dry lane or a loaded grip.'
        }
        if ($c.ready -and !$c.pressed -and !$c.key -and $r.speed -lt .1) {$ready=$v.atMs}
        if ($c.pressed -and !$pulse) {
            if (!$ready -or $v.atMs-$ready -gt 225) {throw 'Driver pressed without fresh clearance.'}
            $pulse=$v.atMs
        }
        if ($c.key) {
            if (!$pulse -or $up -or $c.brake -gt .02) {throw 'Repeated throttle or braking during the stroke.'}
            if (!$down) {$down=$v.atMs}
            if ($c.action -and $c.throttle -gt .05) {
                Assert-RiderInteger $r.steering.tick
                $ticks[$r.steering.tick]=$true
            }
        } elseif ($down -and !$up) {$up=$v.atMs}
        if (!$down -and ($r.speed -gt .2 -or $c.action -or $c.throttle -gt .02)) {throw 'Uncommanded roll.'}
        if ($up -and $c.along -ge .22 -and !$c.action -and $c.throttle -lt .02 -and $r.speed -lt .1) {
            if (!$rest) {$rest=$v.atMs}
        } else {$rest=0L}
        $peak=[math]::Max($peak,$r.speed)
    }
    if (!$down -or !$up -or !$rest -or $end-$rest -lt 1200 -or $up-$down -gt 1600 -or
        $ticks.Count -lt 2 -or $peak -lt .25) {throw 'Incomplete native drive and stop.'}
    $travel=@{}
    foreach ($name in 'Host','Guest','Third') {
        $track=$Tracks[$name]
        $origin=$track.Where({$_.atMs -le $pulse},'Last')[0].riderLoad
        $finish=$track.Where({$_.atMs -le $end},'Last')[0].riderLoad
        $moving=0; $settled=0
        foreach ($v in $track) {
            $r=$v.riderLoad
            Assert-TerrainPoint $r.position
            if ($v.atMs -ge $pulse -and $v.atMs -le $rest+325) {
                if ($r.forward -ge .18 -and $r.forward -le $r.speed+.01) {$moving++}
            } elseif ($r.speed -gt .2) { throw "Uncommanded $name movement." }
            if ($v.atMs -ge $rest+325 -and $v.atMs -le $end -and $r.speed -lt .1) {$settled++}
        }
        $offset=Get-TerrainGap $origin.position $finish.position
        $along=($finish.position.x-$origin.position.x)*$origin.front.x+($finish.position.z-$origin.position.z)*$origin.front.z
        if ($offset -lt .22 -or $offset -gt 1.8 -or $along -lt .96*$offset -or $moving -lt 3 -or $settled -lt 6 -or
            ($name -ceq 'Host' -and [math]::Abs($offset-$finish.steering.creep.along) -gt .08)) {throw "No observed $name creep."}
        $travel[$name]=$offset
        if ([math]::Abs($travel.Host-$offset) -gt .10) {throw 'Disagreeing peer travel.'}
        foreach ($rider in $origin.riders) {
            $matched=$finish.riders.Where({$_.player -eq $rider.player})[0]
            foreach ($point in 'feet','point') {
                $a=$rider.hold[$point]; $b=$matched.hold[$point]
                $expected=@{}
                foreach ($axis in 'x','y','z') { $expected[$axis]=$a[$axis]+$finish.position[$axis]-$origin.position[$axis] }
                if ((Get-TerrainGap $expected $b) -gt .16 -or (Get-TerrainGap $a $b) -lt .16) {
                    throw 'Grip or hanging body did not follow the truck.'
                }
            }
        }
    }
    return [ordered]@{status='PASS';pulse=$pulse;rest=$rest;keyMs=$up-$down;packets=$ticks.Count;peakMps=$peak
        metres=$travel;strip=100;dryPads=22}
}

function Measure-FleetHang($Tracks,$Before,$After,$Second,[switch]$Stack,[switch]$Creep,[switch]$ThirdDriver) {
    Set-StrictMode -Version Latest
    $driver=if ($ThirdDriver) {'Third'} else {'Host'}
    $partner=if ($ThirdDriver) {'Host'} else {'Third'}
    $h=$Before[$driver]
    foreach ($n in $h.current,$h.view.generation,$h.me,$Before.Host.pid,$Before.Guest.pid,$Before.Third.pid) {Assert-RiderInteger $n}
    if (($ThirdDriver -and ($Stack -or $Creep)) -or $h.run -cnotmatch '^[0-9a-f]{32}$' -or
        $Before.Host.me -ne 4 -or $Before.Guest.me -ne 3 -or $Before.Third.me -ne 2 -or
        $Before.Host.pid -in $Before.Guest.pid,$Before.Third.pid -or $Before.Guest.pid -eq $Before.Third.pid -or
        $Before.Host.riderLoad.added -ne 0 -or $Before.Host.riderLoad.removed -ne 0 -or $After.Host.riderLoad.removed -ne 2 -or
        $Second.run -cne $h.run -or $Second.pid -ne $Before[$partner].pid -or $Second.me -ne $Before[$partner].me -or
        !$Second.grip.overhead.loaded -or $Second.state -cne 'StateGame' -or $Second.paused) {
        throw 'No unique three-person comparison.'
    }
    $edges=@{}
    foreach ($role in 'Host','Guest','Third') {
        Assert-HangStream $role $Tracks[$role] $Before $After $driver $partner -Creep:$Creep
        if ($role -cne $driver) {
            $offer=if ($role -ceq $partner) {$Second} else {$Before.Guest}
            $edges[$role]=Get-HangEdges $role $Tracks[$role] $offer $After[$role] $h.current $h.view.generation -Creep:$Creep
        }
    }
    $g=$edges.Guest; $t=$edges[$partner]
    if (($g.side -eq $t.side) -ne $Stack.IsPresent -or ($Stack -and [math]::Abs($t.point.z-$g.point.z) -lt .9) -or
        $Second.atMs -le $g.hung+500 -or $t.down -le $g.hung -or $t.up -ge $g.up -or $t.end -ge $g.end) {
        throw 'Missing separate holds or ordered releases.'
    }
    $start=($Tracks.Values | ForEach-Object {$_[0].atMs} | Measure-Object -Maximum).Maximum
    $end=($Tracks.Values | ForEach-Object {$_[-1].atMs} | Measure-Object -Minimum).Minimum
    $empty=Measure-HangStage $Tracks $start ($g.down-150) $edges $h @() 0
    $single=Measure-HangStage $Tracks ($g.hung+500) ($t.down-150) $edges $h @('Guest') 0
    $both=$settled=Measure-HangStage $Tracks ($t.hung+500) ($t.up-150) $edges $h @('Guest',$partner) 0
    $drive=$null
    if ($Creep) {
        $drive=Measure-HangCreep $Tracks $edges
        $drive.allPaired=$both.paired
        $both=Measure-HangStage $Tracks ($t.hung+500) ($drive.pulse-150) $edges $h @('Guest','Third') 0
        $settled=Measure-HangStage $Tracks ($drive.rest+350) ($t.up-150) $edges $h @('Guest','Third') 0
        $drive.stopped=$settled
    }
    $again=Measure-HangStage $Tracks ($t.end+550) ($g.up-150) $edges $h @('Guest') 1
    $free=Measure-HangStage $Tracks ($g.end+550) $end $edges $h @() 2
    if (@($single,$both,$again,$free).Where({$_.shape -cne $empty.shape}).Count -or
        ($both.Guest*$both[$partner] -gt 0) -ne $Stack.IsPresent -or
        ([math]::Abs($both.Guest+$both[$partner]) -gt [math]::Abs($single.Guest)) -ne $Stack.IsPresent -or
        $single.tyres -le $empty.tyres -or $both.tyres -le $single.tyres -or
        $again.tyres -ge $settled.tyres -or $free.tyres -ge $again.tyres -or
        ($single.bias-$empty.bias)*$g.side -le 0 -or ($both.bias-$single.bias)*$t.side -le 0) {
        throw 'No independent change in native suspension or rider moment.'
    }
    $kind=if ($Stack) {'Additive'} else {'Opposing'}
    return [ordered]@{status='PASS';driver=$driver;authority='Host';trial=$kind;truck=$h.current;generation=$h.view.generation
        empty=$empty;first=$single;both=$both;remaining=$again;released=$free;guestSide=$g.side
        addedN=$both.tyres-$single.tyres;netMomentNm=$both.Guest+$both[$partner]
        guestHeldMs=$g.up-$g.down;secondRole=$partner;secondHeldMs=$t.up-$t.down;independentReleases=2;drive=$drive}
}
