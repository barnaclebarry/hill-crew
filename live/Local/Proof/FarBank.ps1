#Requires -Version 7.2
# A surveyed endpoint only proposes a route. A crossing requires two
# independently scored swims sharing a measured dry interval on that bank.
function Get-FarBank($Survey) {
    $f=$Survey.far
    $x=$f.route
    if (!$f -or $f.issue -or $f.done -isnot [bool] -or !$f.done -or !$x -or
        $f.Sector -ne 29 -or $f.Candidates -lt 1 -or $f.Samples -lt 69 -or $f.Samples -gt 17400 -or
        !(Test-TerrainNumber $x.angle) -or [math]::Abs($x.angle) -gt 70 -or
        !(Test-TerrainNumber $x.distance) -or $x.distance -lt 8 -or $x.distance -gt 72.01 -or
        $x.open -lt 10 -or $x.wade -lt 2) {throw 'No continuous three-lane route to a distinct dry shore.'}
    $c=$Survey.course
    $end=$x.point
    foreach ($p in $c.point,$f.entry,$end) {Assert-TerrainPoint $p}
    $d=Get-FieldDistanceM $c.point $end
    $first=Get-FieldDistanceM $f.entry $c.point
    $dx=$end.x-$c.point.x
    $dz=$end.z-$c.point.z
    $ax=$c.point.x-$f.entry.x
    $az=$c.point.z-$f.entry.z
    $angle=[math]::Atan2($dx*$az-$dz*$ax,$dx*$ax+$dz*$az)*180/[math]::PI
    if (!(Test-TerrainNumber $c.surface) -or [math]::Abs($c.point.y+1.35-$c.surface) -gt .08 -or
        $first -lt 3 -or $first -gt 60 -or $end.y-$c.surface -lt .079 -or
        [math]::Abs($d-$x.distance) -gt .01 -or [math]::Abs($angle-$x.angle) -gt .25) {
        throw 'The measured bank is off the outgoing water bearing.'
    }
    return $end
}

function Test-FarBankLand($Sample,$End,[bool]$Local) {
    $a=$Sample.swim
    return ($a -and $a.local -eq $Local -and $a.state -ceq 'Dry' -and
        (!$Local -or ($a.ground -and $Sample.motion.firstPerson -and !$Sample.motion.input.x -and !$Sample.motion.input.z)) -and
        $a.clear -is [bool] -and $a.clear -and $a.bottom -is [bool] -and $a.bottom -and
        (Test-TerrainNumber $a.bed) -and [math]::Abs($a.bed-$a.root.y) -lt .1 -and
        (!$a.measured -or ((Test-TerrainNumber $a.water) -and $a.bed -ge $a.water-.005)) -and
        $a.speed -lt .1 -and (Get-TerrainGap $a.root $End) -lt .5)
}

function Get-FarSplit($Rows,$End,$Time,[bool]$Local) {
    if (($Time -isnot [long] -and $Time -isnot [int]) -or $Time -le 0) {throw 'Invalid far shore clock.'}
    $i=0
    while ($i+1 -lt $Rows.Count -and $Rows[$i+1].atMs -le $Time) { $i++ }
    $k=$i
    if ($i -lt 12 -or $i+12 -ge $Rows.Count -or $Time-$Rows[$i].atMs -gt 200) { throw 'Stale shore observation.' }
    while ($k -ge 0 -and (Test-FarBankLand $Rows[$k] $End $Local)) { $k-- }
    if ($i-$k -lt 3 -or $Rows[$i].atMs-$Rows[$k+1].atMs -lt 1100) {
        throw 'Both peers must observe a settled dry walker on the far bank.'
    }
    return $i
}

function Measure-FarBank($Local,$Peer,$Survey,$Pause) {
    Set-StrictMode -Version Latest
    $end=Get-FarBank $Survey
    $center=$Survey.course.point
    $i=Get-FarSplit $Local $end $Pause.rider $true
    $j=Get-FarSplit $Peer $end $Pause.peer $false
    if ([math]::Abs($Local[$i].atMs-$Peer[$j].atMs) -gt 240 -or
        (Get-TerrainGap $Local[$i].swim.root $Peer[$j].swim.root) -gt .18 -or
        (Get-TerrainGap $Local[0].swim.root $Local[-1].swim.root) -gt .65) {
        throw 'Missing paired opposite shore or return to the actual entry.'
    }
    # Share one verified dry frame at the turn. Every recorded sample is
    # evaluated, including the ordinary motion, identity and camera guards.
    $out=Measure-CrewSwimTrial $Local[0..$i] $Peer[0..$j]
    $back=Measure-CrewSwimTrial $Local[$i..($Local.Count-1)] $Peer[$j..($Peer.Count-1)]
    $near=$null
    $observed=@(0,0)
    $at=0;$used=-1
    $dx=$end.x-$center.x
    $dz=$end.z-$center.z
    $distance=Get-FieldDistanceM $center $end
    for ($n=0;$n -lt $Local.Count;$n++) {
        $r=$Local[$n]
        $a=$r.swim
        if (!$near -and $a.state -ceq 'Wading') { $near=$a.root }
        if ($a.state -cne 'Swimming' -or $a.bottom -or $a.speed -lt .25 -or $r.motion.input.z -ne 1 -or
            (($a.root.x-$center.x)*$dx+($a.root.z-$center.z)*$dz) -lt .60*$distance) {continue}
        while ($at+1 -lt $Peer.Count -and
            [math]::Abs($Peer[$at+1].atMs-$r.atMs) -lt [math]::Abs($Peer[$at].atMs-$r.atMs)) { $at++ }
        $b=$Peer[$at].swim
        if ($at -gt $used -and [math]::Abs($Peer[$at].atMs-$r.atMs) -le 240 -and $b.state -ceq 'Swimming' -and
            $b.bottom -is [bool] -and !$b.bottom -and (Get-TerrainGap $a.root $b.root) -le 1.1) {
            $leg=[int]($n -gt $i)
            if ((1-2*$leg)*($a.direction.x*$dx+$a.direction.z*$dz) -gt .9*$distance) {
                $used=$at
                $observed[$leg]++
            }
        }
    }
    if (!$near -or (Get-FieldDistanceM $near $Survey.far.entry) -gt 1.5 -or
        ($center.x-$near.x)*$dx+($center.z-$near.z)*$dz -lt .25*$distance*(Get-FieldDistanceM $center $near) -or
        $observed[0] -lt 2 -or $observed[1] -lt 2) {
        throw 'No matched open water motion beyond the tread point on both legs.'
    }
    [ordered]@{status='PASS';outbound=$out;inbound=$back;pairedPastTread=$observed
        dryBankM=Get-FieldDistanceM $near $Local[$i].swim.root
        maxPeerGapM=[math]::Max($out.maxPeerGapM,$back.maxPeerGapM)
        minimumLensM=[math]::Min($out.minimumLensM,$back.minimumLensM)
        treadSeconds=[math]::Min($out.treadSeconds,$back.treadSeconds)}
}
