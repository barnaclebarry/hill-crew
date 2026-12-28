# Observe both games at the same time. Only the supervised Controls route can
# send L. No manipulation of an avatar, Light, mixer, radio or network state.
function Test-CrewLampPair($Pair,$Baseline,[string]$Walker,[string]$Driver,[string]$Mode,[bool]$On) {
    if ($Walker -eq $Driver -or $Pair[$Walker].mode -cne $Mode -or $Pair[$Driver].mode -cne 'Driving') { return $false }
    $seat=$Mode -ceq 'Riding'
    foreach ($role in $Walker,$Driver) {
        $row=$Pair[$role]
        $old=$Baseline[$role]
        if (!$row -or !$old -or $row.run -cne $old.run -or $row.me -ne $old.me -or $row.pid -ne $old.pid -or
            $row.atMs -le $old.atMs -or $row.current -ne $old.current -or $row.paused) { return $false }
        $field=if ($role -eq $Walker) { 'lamp' } else { 'partnerLamp' }
        $lamp=$row[$field]
        if (!$lamp -or !$old[$field] -or $lamp.player -ne $Pair[$Walker].me -or $lamp.ms -le $old[$field].ms -or
            $lamp.clicks -ne $old[$field].clicks+1 -or $lamp.active -isnot [bool] -or $lamp.active -ne $On) { return $false }
        if ($On -and ($lamp.on -ne $true -or $lamp.emitter -ne $true -or $lamp.raised -lt .99 -or
            $lamp.window -ne $seat -or $lamp.jacket -ne $false -or $lamp.shadows -ceq 'None' -or
            $lamp.range -lt 10 -or $lamp.intensity -le 0 -or !$lamp.origin -or !$lamp.direction -or
            $lamp.localHand -ne ($seat -and $role -eq $Walker))) { return $false }
    }
    if (!$On) { return $true }
    $a=$Pair[$Walker].lamp.direction
    $b=$Pair[$Driver].partnerLamp.direction
    $dot=$a.X*$b.X+$a.Y*$b.Y+$a.Z*$b.Z
    return ($dot -ge .96 -and $dot -lt 1.01)
}

function Invoke-CrewLamp([string]$Dir,[string]$Walker,[string]$Driver,[ValidateSet('Riding','Walking')]$Mode) {
    $initial=Wait-FieldFact $Dir 'stowed flashlight on both clients' {param($s)
        $s[$Walker].mode -ceq $Mode -and $s[$Walker].lamp.active -eq $false -and
        $s[$Driver].partnerLamp.active -eq $false -and $s[$Driver].partnerLamp.player -eq $s[$Walker].me
    }
    Send-FieldAction $Dir $Walker light
    $lit=Wait-FieldFact $Dir 'raised flashlight, matching beam and one switch sound per game' {param($s)
        Test-CrewLampPair $s $initial $Walker $Driver $Mode $true
    }
    Save-RescueCheckpoint $Dir "lamp-$Mode" $lit
    if ($Mode -eq 'Riding') {
        Request-FieldPortrait $Dir $Walker SeatLamp
        Request-FieldPortrait $Dir $Driver PartnerSeatLamp
    } else {
        Request-FieldPortrait $Dir $Walker Lamp
        Request-FieldPortrait $Dir $Driver PartnerLamp
    }
    Send-FieldAction $Dir $Walker light
    $closed=Wait-FieldFact $Dir 'stowed flashlight and second click on both clients' {param($s)
        Test-CrewLampPair $s $lit $Walker $Driver $Mode $false
    }
    Save-RescueCheckpoint $Dir "stowed-$Mode" $closed
    return [ordered]@{status='PASS'; mode=$Mode; pairedSwitches=2; range=$lit[$Walker].lamp.range
        localHand=$lit[$Walker].lamp.localHand; peerMount=$lit[$Driver].partnerLamp.window
        lightAtTarget='VISUAL_REVIEW'; hearing='UNMEASURED'}
}

function Test-CrewDoor($Pair,[string]$Walker,[string]$Driver,[uint32]$Truck,[int]$Seat,[bool]$In) {
    $id=$Pair[$Walker].effects.door.id
    if (!$id -or !$Truck -or $Pair[$Walker].me -eq $Pair[$Driver].me) { return $false }
    foreach ($role in $Walker,$Driver) {
        $fx=$Pair[$role].effects; $d=$fx.door
        if (!$d -or $d.id -ne $id -or $d.seat -ne $Seat -or $d.actor -ne $Pair[$Walker].me -or
            $d.entering -isnot [bool] -or $d.entering -ne $In -or $d.truck -ne $Truck -or
            !$d.world -or !$d.generation -or $fx.doors -lt 1 -or $fx.ms -lt $d.ms) { return $false }
    }
    return $Pair[$Walker].effects.door.generation -eq $Pair[$Driver].effects.door.generation
}

function Test-CrewStation($Pair,[string]$Walker,[string]$Driver) {
    if ($Pair[$Walker].mode -cne 'Riding' -or $Pair[$Driver].mode -cne 'Driving') { return $false }
    $a=$Pair[$Walker].cabin; $b=$Pair[$Driver].cabin
    foreach ($side in $Walker,$Driver) {
        $row=$Pair[$side]; $c=$row.cabin
        if (!$c -or !$c.station -or $c.station.Playing -isnot [bool] -or $c.station.Track -lt 0 -or
            $c.station.Album -lt 0 -or $c.sequence -le 0 -or $c.confirmed -lt 1 -or $c.refused -ne 0 -or
            $c.truck.NetworkId -ne $Pair[$Driver].current -or $c.truck.Generation -ne $row.view.generation) { return $false }
    }
    return ($a.sequence -eq $b.sequence -and $a.station.Playing -eq $b.station.Playing -and
        $a.station.Track -eq $b.station.Track -and $a.station.Album -eq $b.station.Album -and $b.published -gt 0)
}

function Measure-CrewSounds($Before,$After,[string]$Walker,[string]$Driver) {
    $heard=$After[$Walker].effects.step
    if (!$heard -or !$heard.id -or $heard.actor -ne $After[$Walker].me -or !$heard.ground -or !$heard.world -or
        $After[$Walker].effects.contacts -le $Before[$Walker].effects.contacts) { throw 'Missing new local boot contacts.' }
    $added=@()
    foreach ($role in $Walker,$Driver) {
        $a=$Before[$role]; $b=$After[$role]; $fx=$b.effects
        if ($a.run -cne $b.run -or $a.me -ne $b.me -or $b.atMs -le $a.atMs -or $fx.steps -lt $a.effects.steps+2 -or
            $fx.step.id -ne $heard.id -or $fx.step.actor -ne $heard.actor -or $fx.step.ground -cne $heard.ground -or
            $fx.step.ms -le $a.effects.ms -or !$fx.step.world -or !$fx.source -or $fx.spatial -lt .95) {
            throw "Missing paired terrain sounds for $role."
        }
        $added+=($fx.steps-$a.effects.steps)
    }
    return [ordered]@{status='PASS'; ground=$heard.ground; localSteps=$added[0]; peerSteps=$added[1]
        localContacts=($After[$Walker].effects.contacts-$Before[$Walker].effects.contacts); hearing='UNMEASURED'}
}
