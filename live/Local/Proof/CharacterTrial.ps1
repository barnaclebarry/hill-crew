#Requires -Version 7.2
# Pair with Measure-CrewMotionTrial. The same rows must have fresh samples of
# the actual renderer, skeleton and controller in the supervised movement run.
function Assert-CrewCharacterView {
    [CmdletBinding()]
    param([Parameter(Mandatory)]$Sample,[Parameter(Mandatory)][ValidateSet('Seat','Eye','World')]$View)
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    foreach ($field in 'mask','shadowMask','shadowsOnly') {
        if ($Sample.$field -isnot [int] -and $Sample.$field -isnot [long]) { throw "Missing or invalid $field." }
    }
    $seat=$View -eq 'Seat'
    $eye=$View -eq 'Eye'
    $visible=if ($seat) {0} elseif ($eye) {14} else {15}
    $shadows=if ($seat) {0} else {15}
    if ($Sample.seated -isnot [bool] -or $Sample.first -isnot [bool] -or
        $Sample.seated -ne $seat -or $Sample.first -ne $eye -or $Sample.mask -ne $visible -or
        $Sample.shadowMask -ne $shadows -or $Sample.shadowsOnly -ne [int]$eye) {
        throw "Inconsistent character visibility or shadows for $View."
    }
}

function Measure-CrewCharacterTrial {
    [CmdletBinding()]
    param([Parameter(Mandatory)][object[]]$Rows)
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    if ($Rows.Count -lt 18) { throw 'No complete rendered walk, sprint and jump.' }
    $first=$Rows[0]
    $stages=@{}
    $previous=0
    $peakGlove=$peakBoot=$peakDrift=0.0
    $footLow=$handLow=2000
    $footHigh=$handHigh=-2000
    foreach ($row in $Rows) {
        $v=$row.character
        $m=$row.motion
        if (!$v -or !$m -or $row.run -cne $first.run -or $row.pid -ne $first.pid -or
            $row.me -ne $first.me -or $v.player -ne $row.me -or $m.owner -ne $v.player -or
            $v.frame -ne $m.frame -or $v.frame -le $previous -or $v.bakeFrame -gt $v.frame -or
            $v.bakeFrame -lt 1) { throw 'Missing, mismatched or stale rendered movement sample.' }
        foreach ($key in 'mask','vertices','faces','joints','player','frame','bakeFrame','strideMm','sleeveMm') {
            if ($v.$key -isnot [int] -and $v.$key -isnot [long]) { throw "Invalid integer $key." }
        }
        foreach ($key in 'gloveMm','bootMm','driftMm') {
            $x=$v.$key
            if (!($x -is [int] -or $x -is [long] -or $x -is [single] -or $x -is [double]) -or
                ![double]::IsFinite($x) -or $x -lt 0) { throw "Missing rendered $key." }
        }
        Assert-CrewCharacterView $v Eye
        if ($v.healthy -isnot [bool] -or !$v.healthy -or
            $v.joints -ne 55 -or $v.vertices -ne $first.character.vertices -or
            $v.faces -ne $first.character.faces -or $v.vertices -le 8000 -or $v.vertices -ge 22000 -or
            $v.faces -le 12000 -or $v.faces -ge 30000) {
            throw 'Unexpected first-person mask, shader, skin or model budget.'
        }
        if ($v.driftMm -gt 3 -or $v.gloveMm -gt 10 -or $v.bootMm -gt 5 -or
            [Math]::Abs($v.strideMm) -gt 1100 -or [Math]::Abs($v.sleeveMm) -gt 1000) {
            throw 'Rendered glove, boot or skeleton outside contact tolerances.'
        }
        if ($v.stage -cnotin 'Idle','Walk','Sprint','Air' -or
            ($v.stage -ceq 'Air') -ne $m.airborne -or
            ($v.stage -ceq 'Walk' -and ($m.speed -le 1 -or $m.speed -gt 3)) -or
            ($v.stage -ceq 'Sprint' -and $m.speed -le 3)) { throw 'Motion and skin phases disagree.' }
        if ($stages.ContainsKey($v.stage)) {
            if ($v.bakeFrame -ne $stages[$v.stage]) { throw 'Unexpected re-bake in the same phase.' }
        } else {
            if ($v.bakeFrame -in $stages.Values) { throw 'The same skin capture was reused for a different phase.' }
            $stages[$v.stage]=$v.bakeFrame
        }
        if ($v.stage -in 'Walk','Sprint') {
            $footLow=[Math]::Min([int]$v.strideMm,$footLow)
            $footHigh=[Math]::Max([int]$v.strideMm,$footHigh)
            $handLow=[Math]::Min([int]$v.sleeveMm,$handLow)
            $handHigh=[Math]::Max([int]$v.sleeveMm,$handHigh)
        }
        $peakDrift=[Math]::Max($peakDrift,[double]$v.driftMm)
        $peakGlove=[Math]::Max($peakGlove,[double]$v.gloveMm)
        $peakBoot=[Math]::Max($peakBoot,[double]$v.bootMm)
        $previous=$v.frame
    }
    if ($stages.Count -ne 4 -or $footHigh-$footLow -lt 180 -or $handHigh-$handLow -lt 70) {
        throw 'Missing movement phase or frozen ankle and arm motion.'
    }
    return [ordered]@{
        samples=$Rows.Count; vertices=$first.character.vertices; faces=$first.character.faces
        skinBakes=$stages.Count; strideMm=$footHigh-$footLow; wristMm=$handHigh-$handLow
        maxGloveMm=[math]::Round($peakGlove,2); maxBootMm=[math]::Round($peakBoot,2)
        maxDriftMm=[math]::Round($peakDrift,2)
    }
}
