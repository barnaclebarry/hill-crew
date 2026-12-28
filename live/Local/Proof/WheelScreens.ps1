#Requires -Version 7.2
. "$PSScriptRoot/WheelImages.ps1"
. "$PSScriptRoot/WheelPhoto.ps1"
# -Controls -Driver Host|Guest -Trial Cabin -WheelScreens. Only after a
# replicated E exit. The paired driver stays parked and never opens Q.
function Test-WheelScreenStep($Pair,[string]$Walker,[string]$Driver,[int]$Step,$Start,$Prior) {
    $order='Camera','Camera','Map','Map','Compendium','Photo'
    if (!$Pair -or $Walker -ceq $Driver -or $Step -lt 0 -or $Step -gt $order.Count -or
        !(Test-FieldParked $Pair) -or !(Test-ControlWalker $Pair $Walker ($Step -ne 1)) -or
        !(Test-ControlMount $Pair[$Driver] Driving $true) -or $Pair[$Walker].pid -eq $Pair[$Driver].pid -or
        $Pair[$Walker].me -eq $Pair[$Driver].me -or $Pair[$Walker].run -cne $Pair[$Driver].run -or
        $Pair[$Walker].current -eq $Pair[$Driver].current) { return $false }
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role]
        $mine=$role -ceq $Walker
        $active=$mine -and $Step -eq 3
        $nav=$v.navigation; $w=$nav.wheel; $proof=$v.wheelScreens
        $map=if ($mine) { 'UIWithCameraZoomAndOrbit' } else { 'Driving' }
        if ($v.state -cne 'StateGame' -or $v.crew -isnot [bool] -or !$v.crew -or $v.inputMap -cne $map -or
            $nav.error -or $nav.top -cne $map -or $nav.orbit -isnot [bool] -or $nav.orbit -ne $mine -or
            (!$mine -and ($nav.driving -isnot [bool] -or !$nav.driving)) -or $nav.stage -cne 'Closed' -or
            $nav.modal -isnot [bool] -or $nav.modal -or $nav.open -isnot [bool] -or $nav.open -ne $active -or
            $w.fault -isnot [bool] -or $w.fault -or !$proof -or $proof.role -cne $role -or
            $proof.subject -cne $Walker -or $proof.busy -isnot [bool] -or $proof.busy -or $proof.failure) { return $false }
        foreach ($n in $proof.checks,$proof.interruptions,$proof.completed,$w.opened,$w.closed,$nav.requests) {
            if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0) { return $false }
        }
        $done=if ($mine) { $Step } else { 0 }
        if ($proof.completed -ne $done -or $proof.checks -lt 1 -or $w.opened -ne $w.closed -or
            ($active -and !(Test-NavigationInset $v)) -or (!$active -and $null -ne $nav.inset)) { return $false }
        if (!$Step) {
            if ($proof.reading -or $nav.requests -or $w.opened) { return $false }
            continue
        }
        $base=$Start[$role]; $old=$Prior[$role]
        if (!$base -or !$old -or $v.run -cne $base.run -or $v.pid -ne $base.pid -or $v.me -ne $base.me -or
            $v.current -ne $base.current -or $v.view.generation -ne $base.view.generation -or
            $v.tick -le $old.tick -or $v.samples -le $old.samples -or $v.atMs -le $old.atMs -or
            $v.view.frame -le $old.view.frame -or $proof.checks -le $old.wheelScreens.checks -or
            $proof.interruptions -ne $base.wheelScreens.interruptions -or $w.opened -ne $done -or
            $nav.requests -ne [math]::Clamp(($done-2),0,2) -or !(Test-FieldStill $Start $Pair $base.me)) { return $false }
        if (!$mine) {
            if ($proof.reading) { return $false }
            continue
        }
        $action=$order[$Step-1]; $r=$proof.reading
        if ($w.mode -cne 'Walking' -or $w.neutral -isnot [bool] -or $w.neutral -or
            $w.restored -isnot [bool] -or !$w.restored -or $w.selected -cne $action -or $w.painted -cne $action -or
            $action -cnotin $w.enabled -or $w.frames -lt 2 -or $w.native -ne $w.frames -or
            (($w.order|Sort-Object) -join ',') -cne 'Camera,Compendium,Ignition,Map,Music,Photo,Tools,Winch' -or
            $r.action -cne $action -or $r.step -ne $Step -or $r.shutter -isnot [bool] -or $r.shutter) { return $false }
        foreach ($n in $w.native,$w.frames,$r.step,$r.observed,$r.cancels,$r.releases,$r.neutralMs,$r.highlightMs) {
            if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0) { return $false }
        }
        if ($Step -eq 1) {
            if ($r.neutralMs -lt 220 -or $r.highlightMs -lt 150 -or
                $r.neutralMs+$r.highlightMs -gt 4800 -or $w.native -lt 4) { return $false }
        } elseif ($r.neutralMs -or $r.highlightMs) { return $false }
        if ($Step -ge 5) {
            $states=if ($Step -eq 5) { 'StateCompendiumMenu' } else { 'StatePhotoModeMenu','StatePolaroidModeMenu' }
            if ($r.state -isnot [string] -or $r.state -cnotin $states -or $r.observed -lt 2 -or $r.exitKey -cne 'escapeKey' -or
                $r.cancels -ne 1 -or $r.releases -ne 1) { return $false }
            if ($Step -eq 6) {
                foreach ($n in $r.originM,$r.angle) {
                    if (($n -isnot [double] -and $n -isnot [int] -and $n -isnot [long]) -or
                        ![double]::IsFinite($n) -or $n -lt 0) { return $false }
                }
                if ($r.originM -gt .25 -or $r.angle -gt 2) { return $false }
            }
        } elseif ($r.state -or $r.observed -or $r.exitKey -or $r.cancels -or $r.releases) { return $false }
        # Check the real lens and direction, not just the requested view mode.
        if (!(Test-RescuePoint $v.view.lens) -or !(Test-RescuePoint $base.view.lens) -or
            (Get-RescueDistance $v.motion $base.motion) -gt .08) { return $false }
        $offset=Get-RescueDistance $v.view.lens $base.view.lens
        if (($Step -eq 1 -and $offset -lt .2) -or ($Step -ne 1 -and $offset -gt .1) -or
            $v.view.live -cne $base.view.live -or $v.view.selected -cne $base.view.selected) { return $false }
        foreach ($name in 'worldYaw','pitch','roll','fov','near') {
            if ($Step -eq 1 -and $name -in 'fov','near') { continue }
            $x=$v.view[$name]; $y=$base.view[$name]
            foreach ($n in $x,$y) {
                if (($n -isnot [int] -and $n -isnot [long] -and $n -isnot [double]) -or
                    ![double]::IsFinite($n)) { return $false }
            }
            $limit=if ($name -eq 'near') { .005 } elseif ($name -eq 'fov') { .2 } else { 1 }
            if ([math]::Abs([math]::IEEERemainder([double]$x-$y,360)) -gt $limit) { return $false }
        }
    }
    return $true
}

function Invoke-WheelScreens([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -ceq $Driver -or [IO.File]::Exists("$Dir/stop") -or ![IO.File]::Exists("$Dir/live") -or
        ![IO.File]::Exists("$Dir/watch") -or [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/wheel-screens") -cne $Walker) { throw 'No supervised wheel screen check.' }
    $start=Wait-FieldFact $Dir 'parked walker and unaffected driver' {param($s)
        Test-WheelScreenStep $s $Walker $Driver 0 $null $null
    }
    Save-RescueCheckpoint $Dir 'wheel-screens-before' $start
    $previous=$start
    $steps=@()
    foreach ($index in 1..6) {
        Send-FieldAction $Dir $Walker wheel-screens
        $observed=Wait-FieldFact $Dir "Q step $index and restored cameras and input" {param($s)
            Test-WheelScreenStep $s $Walker $Driver $index $start $previous
        }
        Save-RescueCheckpoint $Dir "wheel-screens-$index" $observed
        $data=$observed[$Walker]
        if ($index -eq 1) { $first=$data }
        if ($index -eq 5) { $beforePhoto=$data.view.frame }
        $steps+=[ordered]@{action=$data.wheelScreens.reading.action;frames=$data.navigation.wheel.native
            neutralMs=$data.wheelScreens.reading.neutralMs;highlightMs=$data.wheelScreens.reading.highlightMs
            first=$data.view.first;inset=$data.navigation.open;paints=$data.navigation.inset.paints
            modal=$data.wheelScreens.reading.state;observations=$data.wheelScreens.reading.observed
            exitKey=$data.wheelScreens.reading.exitKey;originM=$data.wheelScreens.reading.originM
            angle=$data.wheelScreens.reading.angle;shutter=$data.wheelScreens.reading.shutter}
        $previous=$observed
    }
    $visual=Measure-WheelImages $Dir $Walker $start[$Walker] $first
    $track=Get-Content -LiteralPath "$Dir/$Walker.photo.json" -Raw|ConvertFrom-Json -AsHashtable
    $photo=Measure-WheelPhoto $track $steps[5].modal $beforePhoto $data.view.frame
    return [ordered]@{status='PASS';walker=$Walker;driver=$Driver;steps=$steps;visual=$visual;photo=$photo
        driverChecks=$previous[$Driver].wheelScreens.checks-$start[$Driver].wheelScreens.checks}
}
