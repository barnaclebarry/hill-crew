#Requires -Version 7.2
# Validate one uninterrupted first-person interval, starting and ending at rest.
# The caller binds the source to the current candidate and authorized field run.
# Reading an array on its own establishes measurements only.
function Measure-CrewMotionTrial {
    [CmdletBinding()]
    param([Parameter(Mandatory)][object[]]$Rows,[switch]$RequireDirections)
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    function Test-MotionNumber($Value) {
        return (($Value -is [int] -or $Value -is [long] -or $Value -is [single] -or $Value -is [double]) -and
            [double]::IsFinite($Value) -and [Math]::Abs([double]$Value) -le [float]::MaxValue)
    }
    function Measure-MotionAngle([double]$A,[double]$B) {
        return [Math]::Abs([Math]::IEEERemainder($A-$B,360.0))
    }
    if ($Rows.Count -lt 18) { throw 'Too few samples for a walk, sprint, held jump and release.' }
    $start=$Rows[0]
    $prev=$null
    $directions=@{}
    $walk=0.0
    $sprint=0.0
    $yaw=0.0
    $peak=0.0
    $air=0
    $rise=0
    $fall=0
    $edge=$launch=$landing=$release=$null
    $idle=$start.motion
    $heldMs=0
    for ($i=0;$i -lt $Rows.Count;$i++) {
        $r=$Rows[$i]
        $m=$r.motion
        if (!$m) { throw "No live capsule at motion sample $i." }
        foreach ($k in 'pid','me','tick','atMs') {
            if (($r.$k -isnot [int] -and $r.$k -isnot [long]) -or $r.$k -le 0) { throw "Invalid $k at sample $i." }
        }
        foreach ($k in 'frame','owner','truck') {
            if (($m.$k -isnot [int] -and $m.$k -isnot [long]) -or $m.$k -le 0) { throw "Invalid $k at sample $i." }
        }
        if ($r.run -isnot [string] -or !$r.run.Trim() -or $r.run -cne $start.run -or
            $r.me -ne $start.me -or $r.pid -ne $start.pid -or $r.me -ne $m.owner -or
            $m.truck -ne $start.motion.truck -or $r.state -cne 'StateGame' -or $r.mode -cne 'Walking' -or
            $r.crew -isnot [bool] -or !$r.crew -or $r.both -isnot [bool] -or !$r.both -or
            $r.paused -isnot [bool] -or $r.paused) { throw "Walking session changed at sample $i." }
        foreach ($k in 'time','x','y','z','speed','bodyYaw','viewYaw','cameraYaw','handError','poseError') {
            if (!(Test-MotionNumber $m.$k)) { throw "Invalid $k at sample $i." }
        }
        foreach ($k in 'grounded','airborne','carrying','firstPerson','upperHidden','upperVisible','gloveEnabled') {
            if ($m.$k -isnot [bool]) { throw "Invalid $k at sample $i." }
        }
        $keys=$m.input
        if ($keys.sprint -isnot [bool] -or $keys.jump -isnot [bool] -or
            !(Test-MotionNumber $keys.x) -or !(Test-MotionNumber $keys.z) -or
            $keys.x -notin -1,0,1 -or $keys.z -notin -1,0,1) { throw "Invalid movement input at sample $i." }
        if (!$m.firstPerson -or !$m.upperHidden -or $m.upperVisible -or !$m.gloveEnabled -or
            $m.carrying -or $m.grounded -eq $m.airborne -or $m.handError -lt 0 -or $m.handError -gt .025 -or
            $m.poseError -lt 0 -or $m.poseError -gt .025 -or $m.speed -lt 0 -or $m.speed -gt 5.41) {
            throw "Body, feet or hand disagree at sample $i."
        }
        $yaw=[Math]::Max($yaw,(Measure-MotionAngle $m.cameraYaw $start.motion.cameraYaw))
        if ($yaw -gt 2 -or (Measure-MotionAngle $m.bodyYaw $m.viewYaw) -gt 2 -or
            (Measure-MotionAngle $m.cameraYaw $m.viewYaw) -gt 2) { throw "Uncommanded yaw at sample $i." }
        if (!$prev) {
            if (!$m.grounded -or $m.speed -gt .1 -or $keys.jump -or $keys.sprint -or $keys.x -or $keys.z) {
                throw 'The motion trial must start at rest with all movement keys released.'
            }
            $prev=$r
            continue
        }
        $p=$prev.motion
        $dt=[double]$m.time-$p.time
        if ($r.tick -lt $prev.tick -or $m.frame -le $p.frame -or $r.atMs -le $prev.atMs -or
            $r.atMs-$prev.atMs -gt 260 -or $dt -le 0 -or $dt -gt .22) {
            throw "Stale, missing or unordered motion sample $i."
        }
        $dx=[double]$m.x-$p.x
        $dz=[double]$m.z-$p.z
        $dist=[Math]::Sqrt($dx*$dx+$dz*$dz)
        if ($dist -gt 6.0*$dt+.05 -or [Math]::Abs($m.y-$p.y) -gt 6.2*$dt+.06) {
            throw "Implausible capsule displacement at sample $i."
        }
        # Shift is pressed and released on separate updates from W. A
        # modifier alone must leave the walker at rest across the idle gap.
        if (!$keys.x -and !$keys.z -and !$keys.jump -and $m.grounded) {
            if (!$idle) { $idle=$m }
            elseif ($m.speed -gt .1 -or [Math]::Abs($m.x-$idle.x) -gt .06 -or
                [Math]::Abs($m.z-$idle.z) -gt .06) { throw "Uncommanded movement at sample $i." }
        } else { $idle=$null }
        # Score only intervals for which the physical direction and Shift state
        # are stable at both ends. A reported speed alone never proves travel.
        if (($keys.x -or $keys.z) -and $keys.x -eq $p.input.x -and $keys.z -eq $p.input.z -and
            $keys.sprint -eq $p.input.sprint -and $m.grounded -and $p.grounded) {
            $angle=$m.viewYaw*[Math]::PI/180
            $right=$dx*[Math]::Cos($angle)-$dz*[Math]::Sin($angle)
            $forward=$dz*[Math]::Cos($angle)+$dx*[Math]::Sin($angle)
            $projection=($right*$keys.x+$forward*$keys.z)/[Math]::Sqrt($keys.x*$keys.x+$keys.z*$keys.z)
            $speed=$dist/$dt
            $min=if ($keys.sprint) { 4.45 } else { 1.65 }
            $max=if ($keys.sprint) { 6.0 } else { 2.65 }
            if ($projection -lt .9*$dist -or $speed -lt $min -or $speed -gt $max -or
                $m.speed -lt $min -or $m.speed -gt $max) { throw "Direction or speed mismatch at sample $i." }
            if ($keys.sprint) { $sprint+=$dist }
            else { $walk+=$dist }
            $directions["$($keys.x),$($keys.z)"]=$true
        }
        if ($keys.jump -and !$p.input.jump) {
            if ($edge -or !$p.grounded -or $p.speed -gt .1 -or $walk -lt .18 -or $sprint -lt .55) {
                throw "Jump needs one fresh press after walking, sprinting and stopping at sample $i."
            }
            $edge=$m
            $pressedAt=$r.atMs
            $floor=$p
        }
        if ($edge) {
            if ($keys.x -or $keys.z -or $keys.sprint -or $m.speed -gt .1 -or
                [Math]::Abs($m.x-$floor.x) -gt .06 -or [Math]::Abs($m.z-$floor.z) -gt .06) {
                throw "Standing jump drift at sample $i."
            }
            if (!$keys.jump -and $p.input.jump) {
                # FieldCheck holds a physical key on a wall-clock deadline.
                # Flight, displacement and velocity use Unity's scaled time.
                $heldMs=$r.atMs-$pressedAt
                if (!$landing -or $heldMs -lt 900) { throw "Space released before settled landing at sample $i." }
                $release=$m
                $releasedAt=$r.atMs
            }
        }
        if (!$m.grounded) {
            if (!$edge -or $landing -or (!$launch -and $m.time-$edge.time -gt .15)) {
                throw "Unexpected airborne transition at sample $i."
            }
            if (!$launch) { $launch=$m }
            $air++
            if ($m.y -gt $p.y+.01) { $rise++ }
            if ($m.y -lt $p.y-.01) { $fall++ }
            $peak=[Math]::Max($peak,([double]$m.y-$floor.y))
        } elseif ($launch) {
            if (!$landing) { $landing=$m }
            if ([Math]::Abs($m.y-$floor.y) -gt .08) { throw "Changed landing height at sample $i." }
        }
        $prev=$r
    }
    if (!$landing -or !$release -or $r.atMs-$releasedAt -lt 140 -or $m.time-$release.time -lt .14 -or
        $r.tick -le $start.tick -or
        $air -lt 5 -or $rise -lt 2 -or $fall -lt 2 -or $peak -lt .7 -or $peak -gt 1.02 -or
        $landing.time-$launch.time -lt .44 -or $landing.time-$launch.time -gt .82) {
        throw 'Missing complete jump, descent, stable landing or key release.'
    }
    if ($RequireDirections) {
        foreach ($direction in '0,1','0,-1','1,0','-1,0') {
            if (!$directions[$direction]) { throw "Missing cardinal direction $direction." }
        }
    }
    return [ordered]@{
        samples=$Rows.Count; walkM=[Math]::Round($walk,3); sprintM=[Math]::Round($sprint,3)
        directions=@($directions.Keys | Sort-Object); yawDriftDeg=[Math]::Round($yaw,3)
        jumpHeightM=[Math]::Round($peak,3); flightMs=[Math]::Round(($landing.time-$launch.time)*1000)
        heldMs=$heldMs; airborneSamples=$air
    }
}
