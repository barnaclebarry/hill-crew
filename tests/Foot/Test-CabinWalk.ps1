#Requires -Version 7.2
# Synthetic cabin snapshots only. Replace all three live boundaries before
# exercising the route. No process launch, device events or file requests.
$ErrorActionPreference='Stop'
$proof="$PSScriptRoot/../../live/Local/Proof"
. "$proof/../Monitor.ps1"
. "$proof/Exercise.ps1"
. "$proof/Rescue.ps1"
. "$proof/ViewTrial.ps1"
. "$proof/CabinWalk.ps1"

function Assert-Cabin([bool]$Condition,[string]$Case) {
    if (!$Condition) { throw "Failed cabin check $Case." }
    $script:count++
}

function New-CabinFixture($Walker,$Driver,[bool]$Hook,[double]$Degrees) {
    $angle=$Degrees*[math]::PI/180
    $sin=[math]::Sin($angle)
    $cos=[math]::Cos($angle)
    $world=@{}
    $who=if ($Walker -eq 'Host') { 17 } else { 41 }
    $target=if ($Driver -eq 'Host') { 17 } else { 41 }
    $seat=[int]($who -ne $target -and !$Hook)
    $side=2*$seat-1
    $slots=@()
    foreach ($role in 'Host','Guest') {
        $me=if ($role -eq 'Host') { 17 } else { 41 }
        $mode=if ($role -eq $Walker) { 'Walking' } else { 'Driving' }
        $view=@{run='fixture'; pid=1200+$me; me=$me; current=700+$me; mode=$mode; paused=$false
            tick=77; atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            cars=@(); people=@(); view=@{mode=$mode; truck=700+$me; generation=$me+3; seat=0; worldYaw=$Degrees}}
        $world[$role]=$view
        foreach ($owner in 17,41) {
            $shift=if ($owner -eq 17) { 0 } else { 5.3 }
            $ahead=if ($owner -eq 17) { 0 } else { .44 }
            $x=152+$shift*$cos+$ahead*$sin
            $z=-219-$shift*$sin+$ahead*$cos
            $view.cars+=@{owner=$owner; id=700+$owner; local=$me -eq $owner; x=$x; y=.48; z=$z; speed=0
                cable=@{generation=3+$owner; attached=$false; id=0}
                stock=@{facing=@{x=$sin;y=0;z=$cos};right=@{x=$cos;y=0;z=-$sin};cable=@{attached=$false}}}
            $view.people+=@{owner=$owner;mesh=$true;visible=$owner -ne $me;drawnLayer=$true;supported=$true
                carrying=$false;seated=$owner -ne $who;x=$x-.43*$cos+.25*$sin;y=1.32;z=$z+.43*$sin+.25*$cos}
            if ($role -ne $Walker) { continue }
            foreach ($length in -2.05,2.11) {
                $slots+=@{index=if ($length -lt 0) { 1 } else { 4 }; truck=700+$owner; generation=3+$owner
                    owner=$owner; local=@{x=0;y=.15;z=$length}; position=@{x=$x+$length*$sin;y=.63;z=$z+$length*$cos}}
            }
            if ($owner -eq $target) {
                $aim=if ($Hook) { $slots[-1].position } else {
                    @{x=$x+$side*1.1*$cos+.25*$sin; y=1.48; z=$z-$side*1.1*$sin+.25*$cos}
                }
                $place=@{x=$x+$side*.43*$cos+.25*$sin; y=1.32; z=$z-$side*.43*$sin+.25*$cos}
            }
            if ($owner -ne $who) { continue }
            $view.view.seat=-1
            $view.view.first=$true
            $view.view.worldYaw=$Degrees+57
            $view.motion=@{x=$x-1.65*$cos+.18*$sin;y=0;z=$z+1.65*$sin+.18*$cos; owner=$me;truck=700+$me
                firstPerson=$true;grounded=$true;speed=0;carrying=$false;input=@{x=0;z=0;sprint=$false;jump=$false}}
        }
    }
    $world[$Walker].picker=@{sockets=$slots;carrying=$false;stage='Closed';awaiting=$false}
    $world[$Walker].hook=@{carrying=$false}
    $script:sim=@{world=$world;actor=$world[$Walker];role=$Walker;who=$who;target=$target;hook=$Hook
        seat=$seat;aim=$aim;place=$place;events=@();offered=0;fault='';aimed=$false}
}

function Wait-FieldFact($Dir,$Name,$Accept) {
    $w=$sim.actor
    $m=$w.motion
    $next=$sim.world | ConvertTo-Json -Compress -Depth 12 | ConvertFrom-Json -AsHashtable
    foreach ($side in 'Host','Guest') {
        $sample=$next[$side]
        $source=$sim.world[$side]
        $source.atMs=[math]::Max([long]$source.atMs,[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())+300
        $sample.atMs=$source.atMs
        if ($sim.fault -ne 'stale' -or $side -eq $sim.role) { $source.tick+=10 }
        $sample.tick=$source.tick
        $person=Get-FieldPerson $sample $sim.who
        if ($w.mode -eq 'Walking') {
            $person.x=$m.x
            $person.z=$m.z
            $person.y=.925
            $person.carrying=$m.carrying
            if ($sim.fault -eq 'remote' -and $side -ne $sim.role) { $person.carrying=$false }
        }
        else {
            $person.seated=$true
            $person.x=$sim.place.x
            $person.z=$sim.place.z
            $person.y=$sim.place.y
            if ($sim.fault -eq 'seat' -and $side -ne $sim.role) { $person.x+=.9 }
        }
    }
    $v=$next[$sim.role]
    $v.picker.hand=@{x=$m.x+.2;y=.8;z=$m.z}
    if ($sim.aimed -and !$sim.events.Contains('use')) {
        $sim.offered++
        if ($sim.offered -eq 2) {
            switch ($sim.fault) {
                'truck' { $v.offer.truck++ }
                'generation' { $v.offer.generation++ }
                'prompt' { $v.offer.prompt='E   changed' }
                'slot' { $v.offer.socket=1 }
                'distance' { $v.picker.hand.y=4 }
                'target' { $v.offer.z+=.5 }
                'owner' { $v.me++ }
                'motion' { $next.Host.cars[0].speed=.4 }
                'attached' { $next.Guest.cars[0].stock.cable.attached=$true }
                'picker' { $v.picker.stage='Sockets' }
                'step' { $v.motion.input.x=1 }
            }
        }
    }
    if (!(& $Accept $next)) { throw "Rejected $Name." }
    return $next
}

function Invoke-ViewAim($Run,$Role,[double[]]$World) {
    if ($Role -ne $sim.role) { throw 'Wrong view owner.' }
    $w=$sim.actor
    $w.view.worldYaw=[math]::Atan2(($World[0]-$w.motion.x),($World[2]-$w.motion.z))*180/[math]::PI
    $p=@{x=$World[0];y=$World[1];z=$World[2]}
    if ((Get-RescueDistance $p $sim.aim) -lt .001) {
        $sim.aimed=$true
        $w.offer=$p+@{truck=700+$sim.target;generation=3+$sim.target;seat=$sim.seat;objectId=0;type='None'
            kind=if ($sim.hook) { 'TakeHook' } else { 'Board' }; socket=if ($sim.hook) { 4 } else { 0 }
            prompt=if ($sim.hook) { "E   take P$($sim.target) hook 4" }
                elseif ($sim.seat) { "E   ride with P$($sim.target)" } else { 'E   drive' }}
    }
    return @{aimError=0;picture='synthetic'}
}

function Send-FieldAction($Dir,$Role,$Action) {
    if ($Role -ne $sim.role -or $Dir -cne 'fixture') { throw 'Wrong player or run.' }
    $w=$sim.actor
    $sim.events+=$Action
    if ($Action -match '^(walk|step)-(forward|back|left|right)$') {
        if ($sim.fault -eq 'blocked') { return }
        $offset=@{forward=0;back=180;right=90;left=-90}
        $angle=($w.view.worldYaw+$offset[$Matches[2]])*[math]::PI/180
        $length=if ($Matches[1] -eq 'walk') { 1.51 } else { .41 }
        for ($i=0; $i -lt 8; $i++) {
            $w.motion.x+=$length*[math]::Sin($angle)/8
            $w.motion.z+=$length*[math]::Cos($angle)/8
            foreach ($car in $w.cars) {
                $at=Get-RideOffset $car $w.motion
                if ([math]::Abs($at.right) -lt 1.23 -and [math]::Abs($at.ahead) -lt 2.34) {
                    throw "Path crosses a truck during $Action."
                }
            }
        }
        return
    }
    if ($Action -eq 'use' -and !$sim.hook) {
        $w.mode=if ($sim.seat) { 'Riding' } else { 'Driving' }
        $w.current=700+$sim.target
        $w.view=@{mode=$w.mode;seat=$sim.seat;truck=$w.current;generation=3+$sim.target}
        return
    }
    if ($Action -notin 'use','drop') { throw "Unrecognized action $Action." }
    $w.hook=@{carrying=$Action -eq 'use';truck=700+$sim.target;generation=3+$sim.target;socket=4}
    $w.picker.carrying=$w.hook.carrying
    $w.motion.carrying=$w.hook.carrying
    if ($sim.fault -eq 'carry') { $w.hook.socket=1 }
}

$count=0
foreach ($walker in 'Host','Guest') {
    foreach ($driver in 'Host','Guest') {
        foreach ($degrees in 0,72,-142) {
            New-CabinFixture $walker $driver $false $degrees
            $r=Invoke-CabinPassenger -Dir fixture -Walker $walker -Driver $driver
            $seat=[int]($walker -ne $driver)
            $mode=if ($seat) { 'Riding' } else { 'Driving' }
            Assert-Cabin ($r.seat -eq $seat -and $r.mode -ceq $mode -and $sim.offered -eq 2 -and
                $sim.events[-1] -eq 'use' -and $sim.events.Count -eq ($r.steps+1) -and
                (!$seat -or $r.walkM -gt 1)) "$walker boards $driver at $degrees"
            New-CabinFixture $walker $driver $true $degrees
            $r=Invoke-CabinHook -Dir fixture -Walker $walker -Driver $driver
            Assert-Cabin ($r.mode -ceq 'Walking' -and $r.socket -eq 4 -and $r.truck -eq (700+$sim.target) -and
                $r.pickupCancelled -and $sim.offered -eq 2 -and $sim.events[-2] -eq 'use' -and
                $sim.events[-1] -eq 'drop' -and $sim.events.Count -eq ($r.steps+2) -and
                $r.walkM -gt 2) "$walker takes $driver hook at $degrees"
        }
    }
}

foreach ($z in -2.8,2.96) {
    New-CabinFixture Guest Host $false 0
    $sim.actor.motion.x=152.1
    $sim.actor.motion.z=-219+$z
    $r=Invoke-CabinPassenger fixture Guest Host
    Assert-Cabin ($r.mode -ceq 'Riding' -and $r.walkM -gt 2) "boards from bumper $z"
}

foreach ($change in 'truck','generation','prompt','slot','distance','target','owner','motion','attached',
    'picker','step','stale','blocked','remote','carry','seat') {
    New-CabinFixture Guest Host ($change -ne 'seat') 31
    $sim.fault=$change
    $failure=''
    try {
        if ($sim.hook) { $null=Invoke-CabinHook fixture Guest Host }
        else { $null=Invoke-CabinPassenger fixture Guest Host }
    } catch { $failure=$_.Exception.Message }
    $post=$change -in 'remote','carry','seat'
    Assert-Cabin ($failure -match '^(Rejected |Cabin (prompt changed|approach blocked))' -and
        $sim.events.Contains('use') -eq $post -and !$sim.events.Contains('drop')) "reject $change ($failure)"
}
"PASS $count synthetic cabin walk checks."
