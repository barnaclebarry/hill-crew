#Requires -Version 7.2
# The action scorer owns the hold, load and release. This additional check
# follows the same grip into both Unity renderers, then the walker's camera.
function Assert-GripPortrait($Dir) {
    $path=Join-Path $Dir 'Guest.view.Hang.png'
    $size=[IO.FileInfo]::new($path).Length
    if ($size -lt 1024 -or $size -gt 20MB) { throw 'Missing or excessive private roof photograph.' }
    $bytes=[IO.File]::ReadAllBytes($path)
    if ([Convert]::ToHexString($bytes,0,8) -cne '89504E470D0A1A0A' -or
        [Convert]::ToHexString($bytes,$bytes.Length-8,8) -cne '49454E44AE426082') {
        throw 'Incomplete private roof photograph.'
    }
}

function Measure-GripPresentation($Walker,$Driver,$Tracks,$Dir) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    if ($Walker -cne 'Guest' -or $Driver -cne 'Host') { throw 'Wrong roof camera roles.' }
    $first=$Tracks[$Walker][0]
    $summary=[ordered]@{}
    $shots=0
    foreach ($role in $Walker,$Driver) {
        $local=$role -ceq $Walker
        $rows=$Tracks[$role]
        $start=$last=$frames=$visible=0
        $worst=$drift=$reach=0.0
        $closest=1.0
        for ($i=0;$i -lt $rows.Count-1;$i++) {
            $row=$rows[$i]
            $g=$row.grip
            # A frame requested during Update arrives on the next observation.
            $v=$rows[$i+1].grip.visual
            if (!$g.hanging) { continue }
            if (!$v -or !(Test-TerrainNumber $v.weight) -or $v.weight -lt .999) {
                if ($frames -or $null -ne $g.palmError) { throw "Lost $role rendered grip." }
                continue
            }
            foreach ($flag in $v.hang,$v.local,$v.shot,$v.first,$v.visible,$g.local,$g.resolved,$g.hanging) {
                if ($flag -isnot [bool]) { throw "Missing $role renderer flag." }
            }
            foreach ($n in $v.frame,$v.mask,$v.shadow,$v.player,$v.truck,$v.generation,$v.DriftMm,$v.eyeGap,$v.roll) {
                if (!(Test-TerrainNumber $n)) { throw "Missing $role rig reading." }
            }
            if (!$g.resolved -or $g.grip.part -cne 'RoofEdge' -or $v.frame -ne $g.frame -or
                $row.run -cne $first.run -or $g.rider -ne $first.me -or $v.player -ne $g.rider -or
                $v.truck -ne $g.grip.truck -or $v.generation -ne $g.grip.generation -or
                $v.truck -ne $row.riderLoad.truck -or $v.generation -ne $row.riderLoad.generation -or
                $v.local -ne $local -or $g.local -ne $local -or $v.weight -gt 1 -or !$v.hang -or
                $v.first -ne $local -or $v.mask -ne 15-[int]$local -or $v.shadow -ne 15 -or
                $v.DriftMm -lt 0 -or $v.DriftMm -gt 12 -or ($v.shot -and !$local) -or
                ($last -and ($row.atMs -le $last -or $row.atMs-$last -gt 550))) {
                throw "Mismatched $role roof pose or hidden skin at frame $($v.frame)."
            }
            foreach ($hand in $v.left,$v.right) {
                if (!$hand) { throw "Unmeasured $role roof face or cap." }
                foreach ($value in $hand.palmGap,$hand.faceGap,$hand.capRise,$hand.tip,$hand.outside,$hand.raised,$hand.back) {
                    if (!(Test-TerrainNumber $value)) { throw 'Missing rendered contact.' }
                }
                # 17 cm each side of the grip, up to 60 mm face relief.
                # Middle pad radius is 13 mm. The center must lie within
                # 20 mm of this contact height on the actual sloping cap.
                if ($hand.palmGap -lt 0 -or $hand.palmGap -gt .012 -or $hand.faceGap -lt 0 -or
                    $hand.faceGap -gt .06 -or $hand.capRise -lt -.015 -or $hand.capRise -gt .07 -or
                    [math]::Abs($hand.tip-.013) -gt .020 -or $hand.outside -lt -.015 -or $hand.outside -gt .075 -or
                    $hand.free -isnot [bool] -or !$hand.free -or $hand.raised -lt .10 -or $hand.raised -gt .35 -or
                    $hand.back -lt .10 -or $hand.back -gt .48) {
                    throw "Lost $role palm, fingers, thumb or boot at $($v.frame)."
                }
                if ($local) {
                    Assert-TerrainPoint $hand.uv
                    if (!$v.visible -or $hand.clear -isnot [bool] -or !$hand.clear -or
                        $hand.uv.z -lt .20 -or $hand.uv.z -gt .60 -or $hand.uv.x -lt .08 -or $hand.uv.x -gt .92 -or
                        $hand.uv.y -lt .08 -or $hand.uv.y -gt .92 -or $v.eyeGap -lt 0 -or $v.eyeGap -gt .055 -or
                        [math]::Abs($v.roll) -gt 1) { throw 'High grip outside a clear first-person view.' }
                }
                $worst=[math]::Max($worst,$hand.palmGap)
                $reach=[math]::Max($reach,$hand.faceGap)
                $closest=[math]::Min($closest,$hand.raised)
            }
            if ($local -and $v.left.uv.x -ge $v.right.uv.x) { throw 'Reversed hands in frame.' }
            if (!$frames) { $start=$row.atMs }
            $last=$row.atMs
            $frames++
            $shots+=[int]$v.shot
            $visible+=[int]$v.visible
            $drift=[math]::Max($drift,$v.DriftMm)
        }
        if ($frames -lt 4 -or $last-$start -lt 350) { throw "Short $role rendered grip." }
        $summary[$role]=[ordered]@{frames=$frames;spanMs=$last-$start;visibleGloveFrames=$visible
            maxPalmMm=[math]::Round(1000*$worst,1);maxFaceMm=[math]::Round(1000*$reach,1)
            minBootLiftMm=[math]::Round(1000*$closest,1);maxDriftMm=$drift}
        if ($local) { $from=$start; $to=$last }
    }
    $overlap=[math]::Min($last,$to)-[math]::Max($from,$start)
    if ($overlap -lt 350 -or $shots -ne 1) { throw 'Missing paired stable hold or local photograph.' }
    Assert-GripPortrait $Dir
    [ordered]@{status='PASS';peers=$summary;overlapMs=$overlap;localPhotos=$shots}
}
