#Requires -Version 7.2
# Additional synthetic proof cases used by Test-CrewTerrainFixtures.
function Test-FarBankFixtures([int]$Rider) {
    function New-Crossing([bool]$Own) {
        foreach ($i in 0..116) {
            $returning=$i -gt 58
            $from=if ($returning) {$i-59} else {[math]::Min(57,$i)}
            $v=New-Frame $Own $Rider $from $true
            $v.tick=$v.swim.frame=10+$i
            $v.atMs=1000+800*$i
            $z=$v.swim.root.z
            if ($returning) { $z=17-$z; $v.swim.direction.z=-$v.swim.direction.z }
            $y=if ($i -in 56..60) {.10} else {$v.swim.root.y}
            if ($i -in 56..60) { $z=17 }
            $v.swim.root.z=$v.swim.hip.z=$v.people[0].z=$z
            $v.swim.root.y=$v.swim.bed=$y
            $v.swim.hip.y=$v.people[0].y=$y+.8
            if ($Own) {
                $v.motion.z=$z
                $v.motion.y=$y
                $v.motion.time=1.0+.8*$i
                $v.motion.frame=10+$i
            }
            $v
        }
    }
    $count=0
    foreach ($fault in @({},{$water.far.route=$null},{$water.far.entry.z+=3},{$water.far.route.angle=74},
        {$water.far.route.point.z=-17},{$water.far.route.distance=80},{$water.far.route.wade=0},
        {$peer[57].swim.bottom=$false},{$local[58].swim.ground=$false},{$peer[60].pid++},
        {$peer[98].swim.claimed=.2},{$local[84].swim.speed=.2},{$local[115].swim.root.z=2},
        {$peer[65].swim.generation++},{$local[52].swim.direction.z=-1;$local[53].swim.direction.z=-1;
            $local[51].swim.direction.z=-1},{$local[103].motion.firstPerson=$true;
            $local[73].motion.firstPerson=$true;$local[74].motion.firstPerson=$true})) {
        $local=@(New-Crossing $true)
        $peer=@(New-Crossing $false)
        $pause=@{rider=$local[58].atMs;peer=$peer[58].atMs}
        $water=@{course=@{point=@{x=0;y=-1.35;z=9};surface=0}
            far=@{entry=@{x=0;y=0;z=2};done=$true;Samples=920;Candidates=3;Sector=29;issue=$null
                route=@{point=@{x=0;y=.1;z=17};distance=8;angle=0;open=12;wade=3}}}
        & $fault
        $count++
        try {
            $score=Measure-FarBank $local $peer $water $pause
        } catch {
            if ($count -eq 1) {throw}
            continue
        }
        if ($count -ne 1 -or $score.status -cne 'PASS' -or $score.dryBankM -ne 15) {
            throw "Far shore credited without both measured swims: $fault"
        }
    }
    return $count
}
