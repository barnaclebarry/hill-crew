#Requires -Version 7.2
. "$PSScriptRoot/FarBank.ps1"
# RoofTrial.ps1 owns the common two-process identity and renderer checks.
function Measure-CrewSwimTrial([object[]]$Local,[object[]]$Peer) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $visible=Assert-TerrainPair $Local $Peer swim
    $at=0; $swims=0; $paired=0; $missing=0; $deep=0; $moving=0; $visibleStroke=0
    $eye=$follow=$in=$out=$land=$leftWater=$false
    $since=$null; $prev=$null; $tread=0; $gap=0.0; $minLens=[double]::PositiveInfinity
    $firstSwim=$rest=$null; $farthest=0.0; $inputs=0; $fresh=-1; $bedFrames=0; $clearBed=0
    $start=$Local[0].swim
    if ($start.state -cne 'Dry' -or !$start.ground) { throw 'Swim route does not start on dry ground.' }
    foreach ($r in $Local) {
        $a=$r.swim
        foreach ($k in 'bound','attached','ground','bottom','measured','crouched','clear') {
            if ($a.$k -isnot [bool]) { throw "Invalid swimming flag $k." }
        }
        if (!$a.bound -or !$a.clear -or $a.attached -or $a.state -cnotin 'Dry','Wading','Swimming' -or
            !(Test-TerrainNumber $a.speed) -or $a.speed -lt 0 -or $a.speed -gt 5.41 -or
            !(Test-TerrainNumber $a.stroke) -or $a.stroke -lt 0 -or $a.stroke -ge 1 -or
            $r.motion.firstPerson -isnot [bool]) { throw 'Inconsistent swimmer, geometry or view.' }
        if ($prev) {
            $dt=($r.atMs-$prev.atMs)*.001
            if ((Get-TerrainGap $a.root $prev.swim.root) -gt 1+9*$dt) { throw 'Unexplained position jump.' }
        }
        if ($swims -and $a.state -cne 'Swimming') { $leftWater=$true }
        if ($a.state -ceq 'Dry') {
            if ($swims -and $out -and $a.ground) { $land=$true }
            $since=$null
        } else {
            if (!$a.measured -or !(Test-TerrainNumber $a.water) -or !(Test-TerrainNumber $a.claimed) -or
                [math]::Abs($a.water-$a.claimed) -gt .10 -or !(Test-TerrainNumber $a.lens) -or
                $a.lens-$a.water -lt .08) { throw 'No independent surface or camera under water.' }
            $minLens=[math]::Min($minLens,$a.lens-$a.water)
            $depth=$a.water-$a.root.y
            if ($a.state -ceq 'Wading') {
                if ($a.ground -and $depth -gt .42 -and $depth -le 1.45) {
                    if ($swims) { $out=$true } else { $in=$true }
                }
                $since=$null
            } else {
                if (!$in -or $out -or $land -or $leftWater -or $a.crouched -or $a.ground -or
                    $depth -lt 1.10 -or $depth -gt 1.46 -or $a.speed -gt 1.66) { throw 'Invalid swimming depth or transition.' }
                if (!$firstSwim) { $firstSwim=$a.root }
                foreach ($axis in $r.motion.input.x,$r.motion.input.z) {
                    if (($axis -isnot [int] -and $axis -isnot [long]) -or $axis -notin -1,0,1) { throw 'Bad swimmer controls.' }
                }
                $deltaX=$a.root.x-$firstSwim.x
                $deltaZ=$a.root.z-$firstSwim.z
                $farthest=[math]::Max($farthest,[math]::Sqrt($deltaX*$deltaX+$deltaZ*$deltaZ))
                $swims++
                if (!$a.bottom) { $missing++ }
                else {
                    if (!(Test-TerrainNumber $a.bed) -or $a.bed -gt $a.root.y+.12) { throw 'Invalid submerged floor.' }
                    $bedFrames++
                    if ($a.root.y-$a.bed -gt .16) { $clearBed++ }
                }
                if ($r.motion.firstPerson) { $eye=$true } else { $follow=$true }
                Assert-TerrainPoint $a.direction
                if ($a.speed -gt .25) {
                    $moving++
                    if ($r.motion.input.x -or $r.motion.input.z) { $inputs++ }
                    $since=$null
                    $length=Get-TerrainGap $a.direction @{x=0;y=0;z=0}
                    if ([math]::Abs($length-1) -gt .01 -or $a.direction.y -ne 0) { throw 'No normalized swim direction.' }
                } elseif ($a.speed -lt .05 -and $r.motion.input.x -eq 0 -and $r.motion.input.z -eq 0) {
                    if ($null -eq $since) { $since=$r.motion.time; $rest=$a.root }
                    if ((Get-TerrainGap $rest $a.root) -gt .20) { throw 'Uncommanded drift while treading.' }
                    $tread=[math]::Max([double]$tread,($r.motion.time-$since)*1000.0)
                } else { $since=$null }
                if ($prev -and $prev.swim.state -ceq 'Swimming' -and $a.stroke -ne $prev.swim.stroke) { $visibleStroke++ }
                while ($at+1 -lt $Peer.Count -and
                    [math]::Abs($Peer[$at+1].atMs-$r.atMs) -lt [math]::Abs($Peer[$at].atMs-$r.atMs)) { $at++ }
                $b=$Peer[$at].swim
                if ([math]::Abs($Peer[$at].atMs-$r.atMs) -le 240 -and $b.state -ceq 'Swimming') {
                    if ($b.measured -isnot [bool] -or !$b.measured -or !(Test-TerrainNumber $b.water) -or
                        !(Test-TerrainNumber $b.claimed) -or [math]::Abs($b.water-$a.water) -gt .18 -or
                        [math]::Abs($b.water-$b.claimed) -gt .18) { throw 'The other client did not confirm the waterline.' }
                    $gap=[math]::Max($gap,(Get-TerrainGap $a.root $b.root))
                    if ($at -gt $fresh) {
                        $fresh=$at
                        if ($a.speed -gt .25 -and !$a.bottom -and $b.bottom -is [bool] -and !$b.bottom) { $deep++ }
                    }
                    $paired++
                }
            }
        }
        $prev=$r
    }
    if (!$in -or !$out -or !$land -or $prev.swim.state -cne 'Dry' -or !$prev.swim.ground -or
        $moving -lt 6 -or $inputs -lt 4 -or $farthest -lt .65 -or $deep -lt 2 -or $tread -lt 30000 -or !$eye -or !$follow -or
        $visibleStroke -lt 15 -or $paired -lt .85*$swims -or $gap -gt 1.1) {
        throw 'Incomplete dry, wade, open-water swim, 30-second tread, camera or paired return evidence.'
    }
    [ordered]@{status='PASS'; frames=$swims; paired=$paired; peerVisibleFrames=$visible
        visibleBedFrames=$bedFrames; aboveBedFrames=$clearBed; noBottomFrames=$missing; pairedDeep=$deep; swimReachM=$farthest; treadSeconds=$tread/1000; maxPeerGapM=$gap; minimumLensM=$minLens}
}

function Invoke-TerrainSwim($Dir,$Walker,$Driver,$Pair,[switch]$FarBank) {
    $survey=$Pair[$Walker].swim.survey
    if (!$survey.course) { throw 'No deep, clear water point in the bounded survey.' }
    $start=$Pair[$Walker].motion
    $course=$survey.course
    # The standard route returns through the measured entry. The additional
    # shore requires a continuous route past the existing open water stop.
    $steps=$across=0
    $pause=$null
    $path=@(if ($course.path) {$course.path} elseif ($course.bend) {$course.bend})
    if ($path.Count -gt 19) {throw 'Too many bank turns.'}
    $legs=@($course.via)+$path+@($course.point)
    if ($FarBank) {
        $end=Get-FarBank $survey
        $legs+=@($end,$course.point)
    }
    for ($i=$path.Count-1;$i -ge 0;$i--) {$legs+=$path[$i]}
    $legs+=@($course.via,$start)
    for ($i=0;$i -lt $legs.Count;$i++) {
        $way=if (!$i) {'aisle'} elseif ($i -eq $path.Count+1) {'out'}
            elseif ($FarBank -and $i -eq $path.Count+2) {'far'}
            elseif ($FarBank -and $i -eq $path.Count+3) {'in'}
            elseif ($i -eq $legs.Count-1) {'home'} elseif ($i -eq $legs.Count-2) {'shore'} else {'bend'}
        $target=$legs[$i]
        Assert-TerrainPoint $target
        $stuck=0
        $hit=$false
        $extension=$way -cin 'far','in'
        while ($true) {
            if ($extension) { if (++$across -gt 164) {break} }
            elseif (++$steps -gt 165) {break}
            $a=$Pair[$Walker].swim
            $remaining=Get-FieldDistanceM $a.root $target
            if ($way -cin 'out','in' -and $a.state -ceq 'Swimming' -and !$a.bottom -and $remaining -lt .45) {
                $hit=$true
                break
            }
            if ($way -ceq 'bend' -and $remaining -lt .32 -and
                ($a.ground -or ($course.path -and $a.state -ceq 'Swimming'))) {
                $hit=$true
                break
            }
            if ($way -notin 'out','in','bend' -and $a.state -ceq 'Dry' -and $a.ground -and
                $remaining -lt $(if ($extension) {.32} else {.48})) {
                $hit=$true
                break
            }
            if ($remaining -lt .1) { throw "Surveyed $way point no longer supports the requested stance." }
            $dx=($target.x-$a.root.x)/$remaining
            $dz=($target.z-$a.root.z)/$remaining
            $yaw=[math]::Atan2($dx,$dz)*180/[math]::PI
            if ((Get-ViewDelta $Pair[$Walker].view.worldYaw $yaw) -gt $(if ($extension) {.8} else {6})) {
                Set-TerrainHeading $Dir $Walker $a.root $dx $dz
            }
            $key=if ($stuck -eq 1) { 'step-left' } elseif ($stuck -eq 3) { 'step-right' }
                elseif ($a.state -ceq 'Dry' -and $remaining -gt 3 -and $way -in 'out','shore','bend') { 'sprint' }
                elseif ($remaining -gt 1.5) { 'walk-forward' } elseif ($remaining -gt .83) { 'stride' } else { 'step-forward' }
            Send-FieldAction $Dir $Walker $key
            $Pair=Wait-TerrainStep $Dir $Walker $Driver $Pair 'swim'
            $advance=Get-FieldDistanceM $a.root $Pair[$Walker].swim.root
            if ($key -notin 'step-left','step-right') {
                if ($advance -lt .06) { $stuck++ } else { $stuck=0 }
            } else { $stuck++ }
            if ($stuck -gt 4) { throw "No safe walking approach to $way." }
        }
        if (!$hit) { throw 'Surveyed swim path exceeded the bounded walking budget.' }
        if ($way -ceq 'far') {
            $since=$Pair[$Walker].motion.time
            $Pair=Wait-FieldFact $Dir 'paired planted feet on the measured opposite shore' {param($s)
                $s[$Walker].motion.time-$since -gt 1.9 -and (Test-FieldParked $s) -and
                    (Test-FarBankLand $s[$Walker] $end $true) -and (Test-FarBankLand $s[$Driver] $end $false)
            } 7
            $pause=@{rider=$Pair[$Walker].atMs;peer=$Pair[$Driver].atMs}
            Save-RescueCheckpoint $Dir 'terrain-bank' $Pair
        }
        if ($way -cin 'out','in') {
            $name=if ($way -ceq 'out') {'terrain-water'} else {'terrain-return-water'}
            Save-RescueCheckpoint $Dir $name $Pair
            $since=$Pair[$Walker].motion.time
            # Stay in each view long enough for the normal follow camera
            # and the private waterline image to settle. Both observations
            # fit inside the existing tread interval.
            foreach ($eye in $false,$true) {
                $startView=$Pair[$Walker].motion.time
                Send-FieldAction $Dir $Walker view
                $Pair=Wait-FieldFact $Dir 'surface camera toggle' { param($s)
                    $s[$Walker].motion.time-$startView -ge .9 -and
                    $s[$Walker].swim.state -ceq 'Swimming' -and $s[$Walker].motion.firstPerson -eq $eye -and
                    $s[$Walker].swim.lens -gt $s[$Walker].swim.water -and $s[$Driver].swim.state -ceq 'Swimming'
                }
            }
            $Pair=Wait-FieldFact $Dir '30 seconds of physical treading' { param($s)
                $s[$Walker].motion.time-$since -ge 30.8 -and $s[$Walker].swim.state -ceq 'Swimming' -and
                    $s[$Driver].swim.state -ceq 'Swimming' -and (Test-FieldParked $s)
            } 36
        }
    }
    if ($FarBank) {
        return [ordered]@{steps=$steps;extraSteps=$across;surveyedFarBank=$true;returnedToEntry=$true
            crossed=$false;pause=$pause;bearing=$course.bearing;radiusM=$course.radius}
    }
    [ordered]@{steps=$steps; surveyedFarBank=[bool]$survey.bank; returnedToEntry=$true; crossed=$false
        bearing=$course.bearing; radiusM=$course.radius}
}
