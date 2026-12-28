#Requires -Version 7.2
# Offline. Use distinct player / vehicle identities in both directions.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/Controls.ps1"
. "$PSScriptRoot/WheelScreens.ps1"

function New-ScreenReplay([string]$Walker,[int]$Step) {
    $pair=@{}
    $owners=@{Host=2;Guest=3}
    $cars=foreach ($id in 2,3) { @{owner=$id;id=40+$id;speed=0;x=$id*5;z=1;cable=@{generation=12}} }
    $people=foreach ($id in 2,3) { @{owner=$id;seated=$id -ne $owners[$Walker];carrying=$false;x=$id;y=1;z=2
        mesh=$true;supported=$true;drawnLayer=$true} }
    foreach ($role in 'Guest','Host') {
        $me=$owners[$role]; $truck=40+$me
        $walk=$role -ceq $Walker; $d=if ($walk) { $Step } else { 0 }
        $first=$walk -and $d -ne 1
        $mode=if ($walk) { 'Walking' } else { 'Driving' }
        $map=if ($walk) { 'UIWithCameraZoomAndOrbit' } else { 'Driving' }
        $live=if ($walk) { 'Orbit' } else { 'Hood' }
        $action=@('Neutral','Camera','Camera','Map','Map','Compendium','Photo')[$d]
        $wheel=@{opened=$d;closed=$d;mode=$mode;fault=$false;neutral=$false;restored=$true;selected=$action
            frames=6;native=6;painted=$action;enabled=@('Photo','Camera','Map','Compendium')
            order=@('Photo','Compendium','Map','Music','Camera','Ignition','Tools','Winch')}
        $proof=@{role=$role;subject=$Walker;checks=22+$Step;interruptions=0;busy=$false;completed=$d}
        if ($d) {
            $proof.reading=@{action=$action;step=$d;observed=0;cancels=0;releases=0;shutter=$false
                neutralMs=220*[int]($d -eq 1);highlightMs=150*[int]($d -eq 1)}
            if ($d -ge 5) {
                $proof.reading.state=if ($d -eq 5) { 'StateCompendiumMenu' } else { 'StatePhotoModeMenu' }
                $proof.reading.exitKey='escapeKey'
                $proof.reading.observed=3; $proof.reading.cancels=1; $proof.reading.releases=1
                if ($d -eq 6) { $proof.reading.originM=.012; $proof.reading.angle=.3 }
            }
        }
        $pair[$role]=@{run='pair';pid=53+$me;me=$me;current=$truck;state='StateGame';mode=$mode;paused=$false
            inputMap=$map;crew=$true;tick=21+$Step;samples=15+$Step;atMs=1000+780*$Step;people=$people;cars=$cars
            view=@{mode=$mode;first=$first;seat=-[int]$walk;hood=!$walk;live=$live;selected=$live;truck=$truck;generation=12
                worldYaw=91;roll=0;pitch=4;near=.045;fov=68;frame=12+$Step;lens=@{x=1+2*[int]($d -eq 1);y=2;z=3}}
            motion=@{owner=$me;truck=$truck;x=1;y=0;z=3;firstPerson=$first;upperHidden=$first;upperVisible=!$first
                grounded=$true;airborne=$false;speed=0;gloveEnabled=$true;carrying=$false;input=@{x=0;z=0;sprint=$false;jump=$false}}
            wheelScreens=$proof
            navigation=@{top=$map;stage='Closed';modal=$false;open=$d -eq 3;driving=$true;orbit=$walk;wheel=$wheel
                requests=[math]::Clamp(($d-2),0,2)}}
        if ($d -eq 3) {
            $pair[$role].navigation.inset=@{truck=$truck;generation=12;texture=$true;fog=$true;inFrame=$true;x=.3;y=.3
                size=.25;errorM=.0001;errorUv=0;aligned=1;crop=0;paints=14;ageMs=44}
        }
    }
    return $pair
}

$count=0
foreach ($walker in 'Host','Guest') {
    $driver=if ($walker -eq 'Host') { 'Guest' } else { 'Host' }
    $start=New-ScreenReplay $walker 0; $last=$start
    foreach ($index in 0..6) {
        $now=New-ScreenReplay $walker $index
        if (!(Test-WheelScreenStep $now $walker $driver $index $start $last)) {
            throw "Rejected valid screen step $index for $walker."
        }
        $count++
        $bad=@({$a.wheelScreens.subject=$driver},{$b.paused=$true},
            {$a.navigation.orbit=$false},{$a.paused=$true},{$a.view.first=!$a.view.first},{$a.wheelScreens.busy=$true})
        if ($index) {
            $bad+=@({$b.wheelScreens.interruptions++},{$a.run='other'},{$a.navigation.wheel.painted='Neutral'},{$a.navigation.wheel.enabled=@()},
                {$a.navigation.wheel.restored=$false},{$a.navigation.wheel.native--},{$a.view.fov=81;$a.view.pitch+=20},
                {$a.view.lens.x=1+3*[int]($index -ne 1)},{$a.navigation.requests++},{$a.wheelScreens.completed--},
                {$a.wheelScreens.reading.shutter=$true},{$a.wheelScreens.reading.step='1'},{$b.navigation.wheel.opened++},
                {$a.view.frame=$last[$walker].view.frame},{$a.wheelScreens.reading.action='Other'})
        }
        if ($index -eq 1) {
            $bad+=@({$r.neutralMs=219},{$r.highlightMs=149},{$r.neutralMs='220'},{$r.Remove('highlightMs')},
                {$r.neutralMs=4800},{$a.navigation.wheel.native=$a.navigation.wheel.frames=3})
        } elseif ($index) {
            $bad+=@({$r.neutralMs=220},{$r.highlightMs=150})
        }
        if ($index -eq 3) { $bad+=@({$a.navigation.inset.fog=$false},{$a.navigation.inset.aligned=.86}) }
        if ($index -ge 5) {
            $bad+=@({$r.observed=1},{$r.cancels=2},{$r.releases=0},{$r.exitKey='enterKey'},{$r.state='StateGame'},
                {$r.Remove('shutter')},{$r.shutter='false'})
        }
        if ($index -eq 5) { $bad+=@({$r.state='StatePolaroidModeMenu'}) }
        if ($index -eq 6) {
            $now[$walker].wheelScreens.reading.state='StatePolaroidModeMenu'
            if (!(Test-WheelScreenStep $now $walker $driver $index $start $last)) {
                throw "Rejected the co-op Polaroid screen for $walker."
            }
            $count++
            $bad+=@({$r.originM=2},{$r.angle=8},{$r.Remove('originM')},{$r.angle=[double]::NaN},
                {$r.state='StatePhotoModeEffectsMenu'},{$r.state='StateCompendiumMenu'},{$r.state=@('StatePolaroidModeMenu')},
                {$r.state='StatePolaroidModeMenu';$r.shutter=$true},
                {$r.state='StatePolaroidModeMenu';$r.exitKey='spaceKey'},
                {$r.state='StatePolaroidModeMenu';$r.originM=2})
        }
        foreach ($change in $bad) {
            $tampered=New-ScreenReplay $walker $index
            $a=$tampered[$walker]; $b=$tampered[$driver]; $r=$a.wheelScreens.reading
            & $change
            if (Test-WheelScreenStep $tampered $walker $driver $index $start $last) {
                throw "Accepted $change on step $index for $walker."
            }
            $count++
        }
        $last=$now
    }
}
Write-Host "PASS $count offline wheel screen checks"
& "$PSScriptRoot/Test-WheelImages.ps1"
& "$PSScriptRoot/Test-WheelPhoto.ps1"
