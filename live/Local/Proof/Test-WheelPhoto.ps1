#Requires -Version 7.2
# Synthetic render sequences only. A first good observation followed by
# the native camera jumping to truck centre must not pass.
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/WheelPhoto.ps1"
$count=0
foreach ($state in 'StatePolaroidModeMenu','StatePhotoModeMenu') {
    $prior=@{x=1;y=2;z=3}
    $direction=@{x=0;y=0;z=1}
    $rows=foreach ($i in 0..6) {
        $inView=$i -in 1..5
        $row=@{frame=21+$i;pass=if ($i) {'end'} else {'before'};ms=100*$i
            state=if ($inView) {$state} else {'Game'};cancelled=[int]($i -eq 6);capturing=$false
            context=$inView;exit=$inView;focusMs=100*$i-100;top=if ($inView) {'PhotoModeFreeCamera'} else {'UIWithCameraZoomAndOrbit'}
            optics=@{active=$inView -and $i -gt 1;main=@{isActiveAndEnabled=$true;m00=1;m11=1.5
                orthographic=$false;aim=@{x=.5;y=.5;z=3};pose=@{camera=$true;active=$true;pos=$prior;direction=$direction}}}}
        if ($i) { $early=$row.Clone(); $early.pass='render'; $early }
        $row
    }
    $json=@{photoYield=$null;photoFault=$false;photos=$rows;prior=$prior;direction=$direction} | ConvertTo-Json -Depth 9
    $track=$json|ConvertFrom-Json -AsHashtable
    $good=Measure-WheelPhoto $track $state 19 30
    if ($good.frames -ne 5 -or $good.spanMs -ne 300 -or $good.active -ne 4 -or $good.renders -ne 5 -or $good.after -ne 1) { throw 'Wrong Photo coverage.' }
    $count++
    foreach ($break in @(
        { $p[4].optics.main.pose.pos.y+=2.59 }
        { $p[7].optics.main.pose.pos.x+=.26 }
        { $p[6].optics.main.aim.y=.88 }
        { $p[9].optics.main.aim.z=-3 }
        { $p[6].optics.active=$false }
        { foreach ($f in $p) { $f.optics.active=$false } }
        { $p[9].ms=-2 }
        { $p[5].optics.main.pose.camera=$false }
        { $p[12].optics.main.aim.y=.9 }
        { $p[3].optics.main.pose.direction=@{x=0;y=-.64;z=.768} }
        { $p[3].optics.main.pose.pos.x+=.26 }
        { $p[4].optics.main.pose.pos=$null }
        { $p[2].exit=$false }
        { $p[2].capturing=$true }
        { $p[2].context=$false }
        { $p[5].top='Driving' }
        { $p[3].frame=22 }
        { $p[12].optics.main.pose.pos.x+=.2 }
        { $p[2].state='Other' }
        { $track.photoFault=$true }
        { $track.photos=$p[0,1,2,3,4,11,12] }
        { $track.photos=$p[0..10] }
        { foreach ($f in $p[1..12]) { $f.pass='render' } }
    )) {
        $track=$json|ConvertFrom-Json -AsHashtable
        $p=$track.photos
        & $break
        $caught=$false
        try { $null=Measure-WheelPhoto $track $state 19 30 } catch { $caught=$true }
        if (!$caught) { throw "Accepted stale Photo frame $break." }
        $count++
    }
}
Write-Host "PASS $count native Photo trajectory checks"
