#Requires -Version 7.2
# Require the first continuous moving roof interval. Do not cherry-pick
# readings with large forces, or count the landing on the hood as this ride.
function Get-MovingRoofInterval([object[]]$Local,[object[]]$Peer) {
    if ($Local.Count -lt 6 -or $Peer.Count -lt 6 -or $Local.Count -gt 8000 -or $Peer.Count -gt 8000) {
        throw 'Invalid moving roof track length.'
    }
    $start=$Local[0].roof
    if (!(Test-TerrainContact $start) -or $start.speed -gt .18 -or
        $start.root.y -lt $start.survey.top-.18) {throw 'Not an initially supported roof ride.'}
    $seen=0; $at=0; $previous=-1
    $rows=[Collections.Generic.List[object]]::new()
    foreach ($view in $Local) {
        $a=$view.roof
        if (!$a -or !$a.attached -or $a.releases -ne $start.releases) {break}
        if (!(Test-TerrainNumber $a.speed) -or $a.speed -lt 0 -or !(Test-TerrainContact $a) -or
            $a.rider -ne $start.rider -or $a.truck -ne $start.truck -or $a.generation -ne $start.generation -or
            (Get-TerrainGap $a.point $start.point) -gt .24) {throw 'Lost or changed support before release.'}
        if ($a.speed -lt .6) {
            if ($rows.Count) {break}
            continue
        }
        $seen++
        while ($at+1 -lt $Peer.Count -and
            [math]::Abs($Peer[$at+1].atMs-$view.atMs) -lt [math]::Abs($Peer[$at].atMs-$view.atMs)) { $at++ }
        $pair=$Peer[$at]
        if ($at -eq $previous -or [math]::Abs($pair.atMs-$view.atMs) -gt 180) {continue}
        $other=$pair.roof
        if (!(Test-TerrainContact $other) -or $other.rider -ne $a.rider -or $other.truck -ne $a.truck -or
            $other.generation -ne $a.generation -or (Get-TerrainGap $a.point $other.point) -gt .24) {
            throw 'Different contact on the other vehicle view.'
        }
        if ($rows.Count -and $view.atMs-$rows[-1].views[0].atMs -gt 250) {throw 'Interrupted moving evidence.'}
        $rows.Add(@{views=@($view,$pair)})
        $previous=$at
    }
    if ($rows.Count -lt 6 -or $rows.Count -lt .75*$seen -or
        $rows[-1].views[0].atMs-$rows[0].views[0].atMs -lt 750) {throw 'Insufficient moving support before release.'}
    $rows[0].observations=$seen
    $rows.ToArray()
}

# Recompute the roll moment from *measured* world points and the forward
# axis rather than accepting an actor weight or a precomputed scalar alone.
function Measure-LoadedMotion($Tracks,[string]$Walker,[string]$Driver,$Parked) {
    Set-StrictMode -Version Latest
    $local=$Tracks[$Walker]; $peer=$Tracks[$Driver]
    $rows=@(Get-MovingRoofInterval $local $peer)
    $ride=Measure-RiderLoadWindow $rows Roof -Moving -Observations $rows[0].observations
    $ref=$Parked[-1].views
    foreach ($i in 0,1) {
        $a=$ref[$i]; $b=$rows[0].views[$i]
        if ($a.run -cne $b.run -or $a.pid -ne $b.pid -or $a.me -ne $b.me -or $a.atMs -ge $b.atMs -or
            $a.tick -ge $b.tick -or $a.riderLoad.driver -ne $b.riderLoad.driver -or
            $a.riderLoad.owner -ne $b.riderLoad.owner -or $a.riderLoad.truck -ne $b.riderLoad.truck -or
            $a.riderLoad.generation -ne $b.riderLoad.generation -or
            $a.riderLoad.removed -ne $b.riderLoad.removed -or $a.riderLoad.step -ge $b.riderLoad.step) {
            throw 'Moving rider is not the same uninterrupted load as the stationary rider.'
        }
    }
    $zero=@{x=0;y=0;z=0}
    $index=0
    $sum=$moment=$peak=$maxError=$top=$wheel=0.0
    foreach ($item in $ride.frames) {
        $r=$item.body
        $load=$r.riders[0].result
        $p=$load.applied; $axis=$r.front; $right=$r.right
        foreach ($v in $p,$load.massCenter,$load.contact,$axis,$r.center,$right) {Assert-TerrainPoint $v}
        $x=$p.x-$r.center.x; $y=$p.y-$r.center.y; $z=$p.z-$r.center.z
        $arm=$x*$right.x+$y*$right.y+$z*$right.z
        $computed=($z*$axis.x-$x*$axis.z)*$load.force
        $errorNm=[math]::Abs($load.moment-$computed)
        $ownerView=if ($r.driver -eq $ride.owner) {$rows[$index].views[1]} else {$rows[$index].views[0]}
        $index++
        if ((Get-TerrainGap $load.contact $ownerView.roof.world) -gt .30 -or
            $r.riders[0].player -ne $local[0].me -or $r.driver -ne $peer[0].me -or
            $r.truck -ne $local[0].roof.truck -or $r.generation -ne $local[0].roof.generation -or
            [math]::Abs((Get-TerrainGap $axis $zero)-1) -gt .003 -or
            [math]::Abs((Get-TerrainGap $right $zero)-1) -gt .003 -or
            [math]::Abs($axis.x*$right.x+$axis.y*$right.y+$axis.z*$right.z) -gt .003 -or
            (Get-TerrainGap $load.massCenter $p) -gt .002 -or (Get-TerrainGap $p $load.contact) -gt 2.001 -or
            [math]::Abs($arm-$load.lateral) -gt .001 -or $errorNm -gt .25) {
            throw 'Invalid application point, force arm or roll moment.'
        }
        $maxError=[math]::Max($maxError,$errorNm)
        if ($item.repeat) { continue }
        $peak=[math]::Max($peak,[math]::Abs($computed))
        $top=[math]::Max($top,[double]$r.speed)
        $sum+=$load.force; $moment+=$computed; $wheel+=$item.wheel.sum
    }
    $first=$ride.frames[0].body; $last=$ride.frames[-1].body
    $distance=Get-TerrainGap $first.position $last.position
    if ($distance -lt .5 -or $top -lt 1 -or $peak -lt 1) {throw 'No measured motion or distinct roll moment.'}
    $authority=if ($ride.owner -eq $local[0].me) {$Walker} else {$Driver}
    $previous=$ride.last[$ride.owner]
    $off=$null
    foreach ($sample in $Tracks[$authority]) {
        if ($sample.atMs -le $previous.atMs) {continue}
        $r=$sample.riderLoad
        if (!$r -or $r.removed -eq $last.removed) {continue}
        if (!$sample.crew -or !$sample.both -or $sample.paused -or $sample.state -cne 'StateGame' -or
            !$r.owner -or $r.errors -or $r.kinematic -or $r.truck -ne $last.truck -or
            $r.generation -ne $last.generation -or $r.driver -ne $last.driver -or $r.frame -le $last.frame -or
            $r.step -le $last.step -or $sample.me -ne $ride.owner -or $sample.run -cne $previous.run -or
            $sample.pid -ne $previous.pid -or $sample.tick -le $previous.tick -or $r.riders.Count -ne 1 -or
            $r.riders[0].player -ne $local[0].me -or $r.removed-$last.removed -ne 1 -or $r.added -lt $last.added -or
            $null -ne $r.riders[0].result -or $sample.atMs-$previous.atMs -gt 900) {
            throw 'Missing a fresh single release of the measured rider on the physics owner.'
        }
        $off=$sample
        break
    }
    if (!$off) {throw 'No removal of the moving rider force.'}
    $n=$ride.fresh
    [ordered]@{status='PASS';authority=$authority;rider=$local[0].me;truck=$last.truck;generation=$last.generation;
        samples=$n;loadedMs=$rows[-1].views[0].atMs-$rows[0].views[0].atMs;travelM=$distance;peakMps=$top;
        forceN=$sum/$n;meanMomentNm=$moment/$n;peakMomentNm=$peak;maxMomentErrorNm=$maxError;
        meanWheelLoad=$wheel/$n;ownerApplications=$last.added-$first.added+1;releaseCount=1}
}
