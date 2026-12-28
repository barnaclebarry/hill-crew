#Requires -Version 7.2
# A cached event survives later snapshots. Attribute the active FMOD channel
# only to its own onset and require actual advancement through the clip.
function Test-CrewMixerContact($Event,$Effects,[string]$Cue) {
    $a=$Event.audio
    $b=$Effects.atPlay
    $c=$Effects.current
    if (!$a -or !$b -or !$c -or $Effects.stage -cne 'fmod') {return $false}
    foreach ($v in $a.Channel,$b.Channel,$c.elapsedMs,$Effects.ms,$Event.ms) {
        if (($v -isnot [int] -and $v -isnot [long]) -or $v -lt 0) {return $false}
    }
    foreach ($v in $a.Playing,$b.Playing,$c.playing) {
        if ($v -isnot [bool] -or !$v) {return $false}
    }
    foreach ($v in $a.Paused,$b.Paused,$c.virtualized) {
        if ($v -isnot [bool] -or $v) {return $false}
    }
    foreach ($v in $a.Gain,$b.Gain,$c.audibility) {
        if ($v -isnot [ValueType] -or $v -is [bool] -or ![double]::IsFinite($v) -or $v -le 0) {return $false}
    }
    foreach ($axis in 'X','Y','Z') {
        $x=$a.Origin.$axis
        if ($null -eq $x -or $x -ne $b.Origin.$axis -or ![double]::IsFinite($x)) {return $false}
    }
    # Surface contacts can also include a splash or stroke.
    $limit=if ($Cue -ceq 'door') {440} elseif ($Event.ground -ceq 'ShallowWater') {430}
        elseif ($Event.landing) {330} else {235}
    $age=$Effects.ms-$Event.ms
    return $a.Channel -eq $b.Channel -and $a.Gain -eq $b.Gain -and
        $a.Route -cin 'bus:/SFX','bus:/' -and $a.Route -ceq $b.Route -and
        $a.Spatial -eq 1 -and $a.Listeners -gt 0 -and
        $c.elapsedMs -gt 0 -and $c.elapsedMs -le $limit -and $age -ge 0 -and $age -le $limit+125
}

function Read-CrewMixer([string]$File,[string]$Id,[string]$Role) {
    $events=@{}
    $pidSeen=$null
    foreach ($line in [IO.File]::ReadLines($File)) {
        if (!$line.Contains('"action":"field"') -or !$line.Contains('"effects":{')) {continue}
        $r=ConvertFrom-Json -InputObject $line -AsHashtable -Depth 60
        $s=$r.data
        if ($r.action -cne 'field' -or $r.run -cne $Id -or $s.run -cne $Id -or
            $s.host -isnot [bool] -or $s.host -ne ($Role -ceq 'Host') -or $r.pid -ne $s.pid -or
            $s.pid -le 0 -or ($pidSeen -and $pidSeen -ne $s.pid)) {throw 'Mismatched field audio source.'}
        $pidSeen=$s.pid
        if (!$s.crew -or !$s.both) {continue}
        $fx=$s.effects
        foreach ($cue in 'step','door') {
            $e=$fx[$cue]
            if (!$e -or $e.actor -lt 1 -or $e.id -lt 1) {continue}
            $key="$cue/$($e.actor)/$($e.id)"
            $kind=if ($cue -ceq 'step') {"$($e.ground)/$($e.landing)/$($e.left)"}
                else {"$($e.truck)/$($e.generation)/$($e.seat)/$($e.entering)"}
            if (!$events.Contains($key)) {
                $events[$key]=@{cue=$cue;kind=$kind;onset=$e.ms;playing=$false;event=$e}
            }
            $read=$events[$key]
            if ($read.kind -cne $kind -or $read.onset -ne $e.ms) {throw 'Conflicting audio event identity.'}
            if (!$read.playing -and (Test-CrewMixerContact $e $fx $cue)) {
                $read.playing=$true
                $read.audibility=$fx.current.audibility
                $read.elapsedMs=$fx.current.elapsedMs
            }
        }
    }
    if (!$events.Count) {throw 'No reported door or foot contacts.'}
    return @{events=$events;process=$pidSeen}
}

function Measure-CrewMixer($HostTrack,$GuestTrack) {
    if ($HostTrack.process -eq $GuestTrack.process) {throw 'Expected two closed game processes.'}
    $h=$HostTrack.events
    $g=$GuestTrack.events
    $observed=@{}
    $playing=@{}
    foreach ($key in ($h.Keys+$g.Keys)) {
        if (!$g.Contains($key) -or !$h.Contains($key) -or $h[$key].kind -cne $g[$key].kind) {continue}
        $observed[$key]=$true
        if ($g[$key].playing -and $h[$key].playing) { $playing[$key]=$h[$key] }
    }
    $doorCount=@($playing.Values | Where-Object cue -ceq 'door').Count
    $steps=@($playing.Values | Where-Object cue -ceq 'step')
    return [ordered]@{hostEvents=$h.Count;guestEvents=$g.Count;matching=$observed.Count
        bothPlaying=$playing.Count;doors=$doorCount;contacts=$steps.Count
        surfaces=@($steps | ForEach-Object { $_.event.ground } | Sort-Object -Unique)}
}
