#Requires -Version 7.2
# Check real on/off edges, the paired lamp and a second cross-client stream
# (the regular traversal step echo) throughout a 65 m sprint and return.
function New-LampWalk($Start,[string]$Walker,[string]$Driver) {
    if ($Walker -ceq $Driver -or $Start[$Walker].lamp.active -ne $true -or
        $Start[$Driver].partnerLamp.active -ne $true) { throw 'No initial paired light.' }
    return @{start=$Start;walker=$Walker;driver=$Driver;last=0L;count=0;aligned=0;furthest=0.0;
        outward=0;back=0;far=0;maxGrip=0.0}
}

function Add-LampWalk($Trial,$Pair,[double]$Distance) {
    $w=$Trial.walker; $d=$Trial.driver
    $actor=$Trial.start[$w].me
    if ($Trial.last -eq $Pair[$w].atMs) {return}
    if ($Trial.last -gt $Pair[$w].atMs) {throw 'Duplicate or reversed walking clock.'}
    $Trial.last=$Pair[$w].atMs
    $axis=@{}
    foreach ($role in $w,$d) {
        $name=if ($role -ceq $w) {'lamp'}else{'partnerLamp'}
        $s=$Pair[$role]
        $a=$s[$name]
        $b=$Trial.start[$role]
        $origin=@{x=$a.origin.X;y=$a.origin.Y;z=$a.origin.Z}
        $beam=@{x=$a.direction.X;y=$a.direction.Y;z=$a.direction.Z}
        if ($s.run -cne $b.run -or $s.me -ne $b.me -or $s.pid -ne $b.pid -or $s.mode -cne $b.mode -or
            $s.atMs -lt $b.atMs -or !$s.crew -or $s.paused -or $a.player -ne $actor -or
            $a.ms -lt $b[$name].ms -or $a.clicks -ne $b[$name].clicks -or
            $a.on -ne $true -or $a.active -ne $true -or $a.emitter -ne $true -or $a.raised -lt .99 -or
            $a.window -ne $false -or $a.jacket -ne $false -or $a.shadows -ceq 'None' -or
            $a.range -lt 10 -or $a.intensity -le 0 -or !(Test-RescuePoint $origin) -or
            !(Test-RescuePoint $beam)) { throw "Lost $role flashlight or replayed a switch." }
        $p=Get-ControlHip $s $actor
        $gap=Get-RescueDistance $p $origin
        if ($gap -gt 1.65) { throw 'Lamp left the walking player.' }
        $Trial.maxGrip=[math]::Max([double]$Trial.maxGrip,[double]$gap)
        $axis[$role]=$beam
        if ([math]::Abs((Get-RescueDistance $beam @{x=0;y=0;z=0})-1) -gt .01) { throw 'Invalid beam direction.' }
    }
    $u=$axis[$w];$v=$axis[$d]
    $dot=$u.x*$v.x+$u.y*$v.y+$u.z*$v.z
    if ($dot -ge .96) { $Trial.aligned++ }
    $t=$Pair[$w].traversal
    if ($t.stage -ceq 'Rest' -and $Distance -ge 65 -and $dot -ge .96) { $Trial.far++ }
    if ($t.sprint -and $t.speed -gt 1) {
        if ($t.stage -ceq 'Out') { $Trial.outward++ }
        if ($t.stage -ceq 'Home') { $Trial.back++ }
    }
    $Trial.count++
    $Trial.furthest=[math]::Max($Trial.furthest,$Distance)
}

function Measure-LampWalk($Trial,$Closed) {
    if ($Trial.count -lt 80 -or $Trial.outward -lt 20 -or $Trial.back -lt 20 -or $Trial.furthest -lt 65 -or
        $Trial.far -lt 2 -or $Trial.aligned -lt .8*$Trial.count -or
        !(Test-CrewLampPair $Closed $Trial.start $Trial.walker $Trial.driver Walking $false)) {
        throw 'Missing a stowed beam, paired aiming or the 65 m turnaround.'
    }
    [ordered]@{status='PASS';walker=$Trial.walker;driver=$Trial.driver;paired=$Trial.count;
        outward=$Trial.outward;back=$Trial.back;far=$Trial.far;aligned=$Trial.aligned;
        maxHipDistanceM=[math]::Round($Trial.maxGrip,3);pairedSwitches=2}
}
