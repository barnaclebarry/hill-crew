#Requires -Version 7.2
# The first Photo callback can still be at the walking eye before the
# native free camera takes control. Judge the whole focused interval.
function Assert-WheelPhoto($Proof,[string]$State) {
    foreach ($n in $Proof.frames,$Proof.renders,$Proof.active,$Proof.after,$Proof.spanMs,$Proof.focusMs) {
        if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0) { throw 'Invalid Photo samples.' }
    }
    foreach ($n in $Proof.maxOriginM,$Proof.maxAngle,$Proof.maxAim) {
        if (($n -isnot [double] -and $n -isnot [int] -and $n -isnot [long]) -or
            ![double]::IsFinite($n) -or $n -lt 0) { throw 'Invalid Photo geometry.' }
    }
    # The projected reference is 3 m down the original optical axis.
    # A translated eye adds at most asin(.25/3) to the 2 degree allowance.
    $aimLimit=2+[math]::Asin(.25/3)*180/[math]::PI
    if ($Proof.status -cne 'PASS' -or $Proof.pass -cne 'end' -or $Proof.state -cne $State -or
        $State -cnotin 'StatePhotoModeMenu','StatePolaroidModeMenu' -or $Proof.frames -lt 2 -or
        $Proof.renders -lt 2 -or $Proof.active -lt 2 -or $Proof.active -gt $Proof.frames -or
        !$Proof.after -or $Proof.spanMs -lt 150 -or $Proof.focusMs -lt 220 -or
        $Proof.maxOriginM -gt .25 -or $Proof.maxAngle -gt 2 -or $Proof.maxAim -gt $aimLimit) {
        throw "Photo lens unverified ($($Proof.frames) end frames, $($Proof.maxOriginM) m, $($Proof.maxAngle) deg, projected $($Proof.maxAim) deg)."
    }
}

function Measure-WheelPhoto($Track,[string]$State,[int]$Start,[int]$End) {
    $rows=$Track.photos
    if ($Track.photoFault -isnot [bool] -or $Track.photoFault -or $Track.photoYield -or
        $rows.Count -lt 4 -or $rows.Count -ge 192 -or $rows[0].pass -cne 'before' -or
        $rows[0].state -cne 'Game' -or $rows[0].frame -lt $Start -or $rows[-1].frame -gt $End -or
        !(Test-RescuePoint $Track.prior) -or !(Test-RescuePoint $Track.direction)) {
        throw 'Missing, stale or incomplete Photo observations.'
    }
    $summary=[ordered]@{status='PASS';pass='end';state=$State;frames=0;renders=0;active=0;after=0
        spanMs=0;focusMs=0;maxOriginM=0;maxAngle=0;maxAim=0}
    $lastFrame=$Start-1
    $lastMs=-1
    $lastPass=''
    foreach ($p in $rows) {
        if ($p.capturing -isnot [bool] -or $p.capturing) { throw 'Unexpected shutter during Photo.' }
        foreach ($n in $p.frame,$p.ms,$p.focusMs) {
            if ($n -isnot [int] -and $n -isnot [long]) { throw 'Invalid Photo clock.' }
        }
        if ($p.ms -lt $lastMs -or $p.frame -lt $lastFrame -or $p.pass -cnotin 'before','render','end' -or
            ($p.frame -eq $lastFrame -and ($p.pass -ceq $lastPass -or $lastPass -ceq 'end'))) {
            throw 'Stale Photo render.'
        }
        $lastMs=$p.ms; $lastFrame=$p.frame; $lastPass=$p.pass
        if ($p.focusMs -lt 0 -and $p.state -cne $State -and !$summary.frames) { continue }
        $restored=$p.cancelled -eq 1 -and $p.state -ceq 'Game'
        if (!$restored -and ($p.state -cne $State -or $p.context -isnot [bool] -or !$p.context -or
            $p.exit -isnot [bool] -or !$p.exit -or $p.top -cnotin 'PhotoModeFreeCamera','PhotoModeUI' -or
            $summary.after)) { throw 'Lost native Photo context.' }
        $lens=$p.optics.main
        $pose=$lens.pose
        if (!$lens.isActiveAndEnabled -or !$pose.active -or !$pose.camera -or !(Test-RescuePoint $pose.pos) -or
            !(Test-RescuePoint $pose.direction) -or !(Test-RescuePoint $lens.aim) -or $lens.aim.z -le 0 -or
            $lens.orthographic -or !($lens.m00 -gt 0) -or !($lens.m11 -gt 0)) { throw 'Missing Photo lens.' }
        $offset=Get-RescueDistance $Track.prior $pose.pos
        # Unit direction chord gives a wrap-safe angular difference.
        $delta=Get-RescueDistance $Track.direction $pose.direction
        $angle=360/[math]::PI*[math]::Asin([math]::Min(1.0,[double]$delta/2))
        $dx=(2*$lens.aim.x-1)/$lens.m00
        $dy=(2*$lens.aim.y-1)/$lens.m11
        $aim=180/[math]::PI*[math]::Atan([math]::Sqrt($dx*$dx+$dy*$dy))
        if ($restored) {
            if ($p.pass -ceq 'end') {
                $summary.after++
                $returnM=$offset; $returnAngle=$angle; $returnAim=$aim
            }
            continue
        }
        $summary.maxOriginM=[math]::Max([double]$summary.maxOriginM,[double]$offset)
        $summary.maxAngle=[math]::Max([double]$summary.maxAngle,[double]$angle)
        $summary.maxAim=[math]::Max([double]$summary.maxAim,[double]$aim)
        if ($p.pass -ceq 'render') { $summary.renders++; continue }
        if ($p.pass -cne 'end') { throw 'Invalid Photo phase.' }
        $summary.frames++
        $summary.focusMs=$p.focusMs
        if ($p.optics.active -is [bool] -and $p.optics.active) {
            if (!$summary.active) { $first=$p.ms }
            $summary.active++
            $summary.spanMs=$p.ms-$first
        } elseif ($summary.active) { throw 'Lost active native Photo camera.' }
    }
    Assert-WheelPhoto $summary $State
    if ($returnM -gt .1 -or $returnAngle -gt 1 -or $returnAim -gt 1+[math]::Asin(.1/3)*180/[math]::PI) {
        throw 'Photo failed to restore the walking lens.'
    }
    return $summary
}
