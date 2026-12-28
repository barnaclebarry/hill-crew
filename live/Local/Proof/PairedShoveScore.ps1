#Requires -Version 7.2
# Verify measured H contacts and overlapping actor holds as well as both
# actual state-authority impulses. Neither animation nor a summed number alone
# establishes that two people pushed the same truck.
function Test-PanelId($Value) {
    ($Value -is [long] -or $Value -is [int]) -and $Value -gt 0
}
function Test-PairedPanel($Pair,$Driver) {
    $target=$Pair[$Driver].vehicleAction
    if ($Driver -cnotin 'Host','Guest' -or $Pair.Host.run -cnotmatch '^[a-f0-9]{32}$' -or
        $Pair.Host.pid -eq $Pair.Guest.pid -or $Pair.Host.me -eq $Pair.Guest.me -or
        !(Test-PanelId $target.truck) -or !(Test-PanelId $target.generation) -or !(Test-FieldParked $Pair)) {return $false}
    foreach ($v in $Pair.Host,$Pair.Guest) {
        $p=$v.pairedShove;$offer=$p.offer
        if ($v.run -cne $Pair.Host.run -or !(Test-PanelId $v.pid) -or !(Test-PanelId $v.me) -or
            $v.mode -cne 'Walking' -or $v.motion.owner -ne $v.me -or $v.vehicleAction.owner -ne $v.me -or
            $p.driver -cne $Driver -or $p.truck -ne $target.truck -or $p.generation -ne $target.generation -or
            $p.conflict -isnot [bool] -or $p.conflict -or $p.braces -isnot [array] -or $p.braces.Count -ne 0 -or
            $v.vehicleAction.pushes -isnot [array] -or $v.vehicleAction.pushes.Count -ne 0 -or
            $offer.truck -ne $target.truck -or $offer.generation -ne $target.generation -or
            !(Test-RescuePoint $v.motion) -or !(Test-RescuePoint $offer.point) -or !(Test-RescuePoint $offer.direction)) {return $false}
        foreach ($flag in $v.motion.grounded,$v.motion.firstPerson,$v.vehicleAction.canPush,$p.plotted) {
            if ($flag -isnot [bool] -or !$flag) {return $false}
        }
        $gap=Get-FieldDistanceM $v.motion $offer.point
        if ($gap -lt .29 -or $gap -gt .91) {return $false}
    }
    $a=$Pair.Host.pairedShove.offer;$b=$Pair.Guest.pairedShove.offer
    $dist=Get-FieldDistanceM $a.point $b.point
    return ($dist -gt .55 -and $dist -lt 1.9 -and
        $a.direction.x*$b.direction.x+$a.direction.z*$b.direction.z -ge .75)
}

function Measure-PairedShove($Before,$After,[ValidateSet('Host','Guest')]$Driver) {
    if (!(Test-PairedPanel $Before $Driver) -or !(Test-FieldParked $After)) {throw 'Unstable panel baseline or release.'}
    $target=$Before[$Driver].vehicleAction
    $owner=$null;$overlap=999999
    $accepted=@{}
    foreach ($side in 'Host','Guest') {
        $b=$Before[$side];$v=$After[$side];$p=$v.pairedShove
        if ($v.run -cne $b.run -or $v.pid -ne $b.pid -or $v.me -ne $b.me -or $v.tick -le $b.tick -or
            $v.atMs -lt $b.atMs+700 -or $v.mode -cne 'Walking' -or $v.vehicleAction.owner -ne $v.me -or
            $v.vehicleAction.truck -ne $b.vehicleAction.truck -or $v.vehicleAction.generation -ne $b.vehicleAction.generation -or
            $p.truck -ne $target.truck -or $p.generation -ne $target.generation -or $p.driver -cne $Driver -or
            $p.conflict -isnot [bool] -or $p.conflict -or !(Test-PanelId $p.both) -or
            $p.braces -isnot [array] -or $p.braces.Count -ne 2 -or $p.authority -isnot [bool] -or
            $p.authority -ne $b.pairedShove.authority -or $v.vehicleAction.pushes -isnot [array]) {
            throw "Missing a simultaneous two-person brace on $side."
        }
        if ($p.authority) {
            if ($owner -or $p.dynamicBody -isnot [bool] -or !$p.dynamicBody -or $v.vehicleAction.pushes.Count -ne 2) {
                throw 'Expected exactly two impulses on one dynamic authority.'
            }
            $owner=$side
        } elseif ($v.vehicleAction.pushes.Count) {throw 'A proxy supplied force.'}
        $earliest=[long]::MaxValue;$latest=0L
        foreach ($role in 'Host','Guest') {
            $id=$Before[$role].me
            $events=@($p.braces | Where-Object player -EQ $id)
            $a=$events[0]
            if ($events.Count -ne 1 -or $a.truck -ne $target.truck -or $a.generation -ne $target.generation -or
                !(Test-PanelId $a.sequence) -or !(Test-PanelId $a.player) -or !(Test-PanelId $a.presses) -or
                $a.releases -ne 1 -or !(Test-PanelId $a.samples) -or !(Test-PanelId $a.firstTick) -or
                $a.lastTick -le $a.firstTick -or !(Test-PanelId $a.pressed) -or !(Test-PanelId $a.released) -or
                !(Test-ShoveNumber $a.peak) -or $a.peak -le .05 -or $a.peak -gt 1 -or
                !(Test-ShoveNumber $a.weight) -or $a.weight -lt 0 -or $a.weight -gt .01 -or
                (Get-RescueDistance $a.point $Before[$role].pairedShove.offer.point) -gt .15 -or
                (Get-RescueDistance $a.direction $Before[$role].pairedShove.offer.direction) -gt .16 -or
                ($accepted[$role] -and $a.sequence -ne $accepted[$role])) {throw 'Changed hold, actor or contact.'}
            $accepted[$role]=$a.sequence
            $earliest=[math]::Min([long]$a.released,$earliest)
            $latest=[math]::Max([long]$a.pressed,$latest)
        }
        $overlap=[math]::Min([long]$overlap,($earliest-$latest))
    }
    if (!$owner -or $overlap -lt 100 -or $accepted.Host -eq $accepted.Guest) {throw 'No overlapping accepted pushers.'}
    $view=$After[$owner]
    $receipts=$view.vehicleAction.pushes
    $total=0.0;$x=0.0;$z=0.0;$seen=@{};$parts=@()
    foreach ($r in $receipts) {
        $event=@($view.pairedShove.braces|Where-Object player -EQ $r.Player)
        $a=$event[0];$g=$r.Support
        if ($event.Count -ne 1 -or $seen[$a.player] -or !(Test-PanelId $r.Player) -or
            $r.Sequence -ne $a.sequence -or $r.Truck.NetworkId -ne $target.truck -or
            $r.Truck.Generation -ne $target.generation -or !(Test-PanelId $r.Tick) -or !(Test-PanelId $r.NextTick) -or
            $r.Tick -lt $a.firstTick -or $r.Tick -ge $a.lastTick -or $r.NextTick-$r.Tick -lt 2 -or
            (Get-RescueDistance $a.point (Get-ShoveVector $r.Contact)) -gt .15 -or
            (Get-RescueDistance $a.direction (Get-ShoveVector $r.Direction)) -gt .16) {throw 'Mismatched owner impulse.'}
        $seen[$a.player]=$true
        foreach ($n in $r.ImpulseNs,$r.WindowNs,$r.Step,$r.NextStep,$g.Mass,$g.Speed,$g.MeanUp,
            $g.Load,$g.Compression,$g.Wheels,$g.Loaded) {
            if (!(Test-ShoveNumber $n)) {throw 'Missing support or impulse data.'}
        }
        if ($r.Step -le 0 -or $r.NextStep -le $r.Step -or $r.NextStep-$r.Step -gt .10001 -or
            $g.Wheels -lt 2 -or $g.Wheels -gt 24 -or $g.Loaded -lt 2 -or $g.Loaded -gt $g.Wheels -or
            $g.MeanUp -lt .5 -or $g.MeanUp -gt 1 -or $g.Speed -lt 0 -or $g.Speed -ge .35 -or
            $g.Mass -le 0 -or $g.Mass -ne $view.pairedShove.mass -or $g.Compression -lt 0 -or $g.Load -le 0) {
            throw 'Unsupported physical step.'
        }
        $cap=[math]::Min(144.0,$g.Mass*[math]::Min(.09,(.35-$g.Speed)*.5))*$g.MeanUp*$g.Loaded/$g.Wheels
        $total+=$r.ImpulseNs
        if ($r.ImpulseNs -le 0 -or [math]::Abs($r.ImpulseNs-$cap) -gt .001 -or
            [math]::Abs($r.WindowNs-$total) -gt .001 -or $total -gt 2*[math]::Min(144.0,$g.Mass*.09)+.001) {
            throw 'Missing a distinct bounded contribution.'
        }
        $d=Get-ShoveVector $r.Direction
        if ([math]::Abs($d.y) -gt .01 -or [math]::Abs($d.x*$d.x+$d.z*$d.z-1) -gt .02 -or
            (Get-RescueDistance (Get-ShoveVector $r.Before.Position) (Get-ShoveVector $r.After.Position)) -gt .25) {
            throw 'Invalid impulse direction or displacement.'
        }
        $x+=$d.x*$r.ImpulseNs;$z+=$d.z*$r.ImpulseNs
        $parts+=@{actor=$r.Player;sequence=$r.Sequence;tick=$r.Tick;impulseNs=$r.ImpulseNs;loaded=$g.Loaded}
    }
    $gap=$receipts[1].Step-$receipts[0].Step
    $axis=[math]::Sqrt($x*$x+$z*$z)
    $pre=Get-ShoveVector $receipts[0].Before.Linear
    $post=Get-ShoveVector $receipts[1].After.Linear
    if ($gap -lt 0 -or $gap -ge .35 -or $axis -lt .85*$total) {throw 'Impulses did not share one aligned hold.'}
    $response=(($post.x-$pre.x)*$x+($post.z-$pre.z)*$z)/$axis
    if ($response -lt .001) {throw 'No measured forward response to both impulses.'}
    [ordered]@{status='PASS';driver=$Driver;truck=$target.truck;generation=$target.generation;authority=$owner;
        stockKick=$false;impulses=2;observers=2;overlapMs=$overlap;stepGapS=$gap;impulseNs=$total;
        projectedMps=$response;contributions=$parts}
}
