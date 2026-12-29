#Requires -Version 7.2
# Replay only. A packet, a close tyre and an upload are separate observations.
# Join the local read with both accepted echoes before trying to attribute a
# change to one body region. No identifiers or coordinates leave the replay.
function Get-SprayKey($Event) {
    Assert-TerrainPoint $Event.origin
    Assert-TerrainPoint $Event.velocity
    if (!(Test-TerrainNumber $Event.strength) -or $Event.strength -le 0 -or $Event.strength -gt 1) {
        throw 'Invalid spray strength.'
    }
    $bits=foreach ($v in $Event.origin.x,$Event.origin.y,$Event.origin.z,
        $Event.velocity.x,$Event.velocity.y,$Event.velocity.z,$Event.strength) {
        [BitConverter]::SingleToInt32Bits([float]$v)
    }
    return @($Event.truck,$Event.generation,$Event.driver,$Event.wheel,$Event.kind,($bits -join '/')) -join '/'
}

function Assert-SpraySource($Event) {
    $s=$Event.source
    Assert-TerrainPoint $s.contact
    Assert-RiderInteger $s.seed
    if ($s.seed -gt [uint32]::MaxValue -or $s.type -cnotin 'Terrain','Composed','Material','Water' -or
        (($s.type -ceq 'Water') -ne ($Event.kind -ceq 'ShallowWater')) -or
        !(Test-TerrainNumber $s.age) -or $s.age -lt 0 -or $s.age -gt .25 -or
        !(Test-TerrainNumber $s.rim) -or $s.rim -lt .65 -or
        [math]::Abs([math]::Clamp($s.rim/14,.08,1.0)-$Event.strength) -gt .00001) {
        throw 'Invalid particle source, age or spinning contact.'
    }
    $start=@{}
    foreach ($k in 'x','y','z') { $start[$k]=$Event.origin.$k-$Event.velocity.$k*$s.age }
    $speed=Get-TerrainGap $Event.velocity @{x=0;y=0;z=0}
    if ($speed -lt .35 -or $speed -gt 75 -or (Get-TerrainGap $start $s.contact) -gt .65) {
        throw 'Particle did not originate on the measured wheel.'
    }
}

function Get-SprayHit($Event) {
    $t=$Event.target
    if (!$t) {return 'unseen'}
    Assert-RiderInteger $t.area -1
    if ($t.area -gt 3 -or $t.covered -isnot [bool]) {throw 'Invalid clothing area.'}
    if ($t.area -eq -1) {return 'miss'}
    Assert-TerrainPoint $t.point
    $v=$Event.velocity
    $speed=Get-TerrainGap $v @{x=0;y=0;z=0}
    $range=[math]::Min(6.0,.3+.52*$speed)
    $along=0.0
    foreach ($k in 'x','y','z') { $along+=($t.point.$k-$Event.origin.$k)*$v.$k/$speed }
    $axis=@{}
    foreach ($k in 'x','y','z') { $axis[$k]=$Event.origin.$k+$along*$v.$k/$speed }
    $offset=Get-TerrainGap $axis $t.point
    $width=@(.11,.085,.31,.14)[$t.area]+.135+.28*$along
    if ($along -le 0 -or $along -ge $range -or $offset -ge $width) {throw 'Body outside spray cone.'}
    $dose=255*.57*$Event.strength*(1-$along/$range)*(1-$offset/$width)
    $factor=@{}
    if (!$t.covered) {
        switch -CaseSensitive ($Event.kind) {
            Mud { $factor.Mud=1; $factor.Wetness=.48 }
            Gravel { $factor.Sand=.16 }
            Dirt {
                # 89/255 straddles the unquantised wetness decision.
                if ($t.before.Wetness -gt 89 -or ($t.before.Wetness -eq 89 -and $t.after.Mud -gt $t.before.Mud)) {
                    $factor.Mud=.46
                } else { $factor.Sand=.27 }
            }
            ShallowWater { $factor.Wetness=1 }
            default { $factor[$Event.kind]=1 }
        }
    }
    $changed=$null
    foreach ($k in 'Mud','Sand','Snow','Wetness') {
        $a=$t.before.$k; $b=$t.after.$k
        Assert-RiderInteger $a 0
        Assert-RiderInteger $b 0
        $expected=[math]::Min(255.0,$a+$dose*$factor[$k])
        if ($a -gt $b -or $b -gt 255 -or (!$factor[$k] -and $b -ne $a) -or
            [math]::Abs($expected-$b) -gt 1.001) {throw 'Layer change inconsistent with the particle dose.'}
        if ($b -gt $a -and !$changed) { $changed=$k }
    }
    if ($t.covered) { return 'covered' }
    if (!$changed) { return 'unchanged' }
    return $changed
}

# A second wheel may have fired in the same frame. Credit one change per
# independently uploaded pair and keep all other real contacts in the counts.
function Find-SprayUpload($Event,$Layer,$Pairs,$Used) {
    $t=$Event.target
    if (!(Test-TerrainNumber $t.rigGap) -or $t.rigGap -lt 0 -or $t.rigGap -gt .06) {return}
    $part=@('Boots','Hands','Coat','Skin')[$t.area]
    $mask=@(2,8,2,1)[$t.area]
    $before=$null
    foreach ($p in $Pairs) {
        if ($p.at -lt $Event.at -and $p.there -lt $Event.at) { $before=$p; continue }
        if (!$before -or $Event.at-$before.at -gt 900 -or $Event.at-$before.there -gt 900 -or
            $p.at-$Event.at -gt 900 -or $p.there-$Event.at -gt 900) {return}
        if ($p.at -lt $Event.at -or $p.there -lt $Event.at -or
            $p.mine.model.ink -eq $before.mine.model.ink -or !$p.peer.witness.confirmed -or
            $p.mine.model.updates -le $before.mine.model.updates -or $p.peer.model.updates -le $before.peer.model.updates -or
            $p.mine.sent -le $before.mine.sent -or $p.peer.witness.accepted -le $before.peer.witness.accepted -or
            $before.mine.layers.$part.$Layer -gt $t.before.$Layer -or $p.mine.layers.$part.$Layer -lt $t.after.$Layer) {continue}
        $key="$($p.mine.model.updates)/$($p.peer.model.updates)"
        if ($Used[$key]) {return}
        $Used[$key]=$true
        # The paired asset must show this particular delta. A larger,
        # unrelated upload on the next packet is insufficient on its own.
        $same=($before.mine.layers.$part.$Layer -eq $t.before.$Layer -and
            $p.mine.layers.$part.$Layer -eq $t.after.$Layer)
        return @{isolated=$same;framed=($p.peer.witness.framed -and ($p.peer.witness.visible -band $mask))
            sight=($p.pilot -and $p.pilot.clear -is [bool] -and $p.pilot.clear)
            part=$part;layer=$Layer;delta=$t.after.$Layer-$t.before.$Layer
            gapMm=$t.rigGap*1000;latencyMs=$p.there-$Event.at}
    }
}

function Measure-CrewSprays($Local,$Peer,$Field,$Pairs) {
    $roll=[ordered]@{native=0;paired=0;lost=0;unseen=0;miss=0;covered=0;unchanged=0;changed=0;uploaded=0
        inFrame=0;sources=@();materials=@();example=$null;driven=$null}
    $poweredAt=0L
    $sources=@{}; $materials=@{}; $births=@{}; $echoes=@{}; $hits=@{}; $used=@{}; $seeds=@{}
    $start=[math]::Max([long]$Local[0].atMs,[long]$Peer[0].atMs)
    $until=[math]::Min([long]$Local[-1].atMs,[long]$Peer[-1].atMs)
    foreach ($mine in $false,$true) {
        $rows=if ($mine) {$Local} else {$Peer}
        foreach ($r in $rows) {
            $obs=if ($mine) {$r.exposure} else {$r.partnerExposure}
            $batch=$obs.witness['plumes']
            if (!$mine -and $Field -ceq 'roof' -and $r.roof -and ($drive=$r.roof['spray']) -and
                $drive.Started -and !$drive.Released -and !$drive.Cut -and $drive.gas -and
                $drive.throttle -ge .5 -and $r.roof.ahead -gt .4 -and $drive.rim -ge .65) {
                $poweredAt=$r.atMs
            }
            if (!$batch) {continue}
            Assert-RiderInteger $batch.lost 0
            $roll.lost+=$batch.lost
            if ($batch.events -isnot [array] -or $batch.events.Count -gt 24) {throw 'Invalid plume batch.'}
            $body=$r.$Field
            if (!$body -and $Field -ceq 'roof') {$body=$r.impact}
            foreach ($e in $batch.events) {
                foreach ($n in $e.at,$e.truck,$e.generation,$e.driver) { Assert-RiderInteger $n }
                foreach ($n in $e.sequence,$e.wheel) { Assert-RiderInteger $n 0 }
                if ($e.at -le $start -or $e.at -gt $until -or $e.driver -ne $Peer[0].me -or
                    $e.truck -ne $body.truck -or $e.generation -ne $body.generation) { continue }
                if ($e.at -gt $r.atMs -or $r.atMs-$e.at -gt 800 -or $e.wheel -gt 7 -or
                    $e.kind -cnotin 'Mud','Dirt','Snow','Sand','Gravel','ShallowWater') {throw 'Invalid spray observation.'}
                $key=Get-SprayKey $e
                if (!$e.sequence) {
                    if ($mine -or !$e.source -or $e.target) {throw 'Not the emitting driver.'}
                    Assert-SpraySource $e
                    $tag="$($e.wheel)/$($e.source.type)/$($e.source.seed)"
                    if ($seeds[$tag] -and $e.at-$seeds[$tag] -lt 250) {throw 'Reused particle.'}
                    $seeds[$tag]=$e.at
                    $roll.native++
                    if (!$births[$key]) {$births[$key]=[Collections.Generic.Queue[object]]::new()}
                    $births[$key].Enqueue(@{at=$e.at;source=$e.source;pilot=$body['spray'];poweredAt=$poweredAt;ahead=$body['ahead']})
                    continue
                }
                $map=if ($mine) {$hits} else {$echoes}
                $sequence=[long]$e.sequence
                if ($e.source -or (!$mine -and $e.target) -or $map.ContainsKey($sequence)) {
                    throw 'Repeated or inconsistent spray receipt.'
                }
                $map[$sequence]=@{key=$key;event=$e}
            }
        }
    }
    foreach ($id in @($hits.Keys|Sort-Object)) {
        $hit=$hits[$id]; $echo=$echoes[$id]
        if (!$echo -or $hit.key -cne $echo.key -or !$births[$hit.key]) {continue}
        $e=$hit.event
        $queue=$births[$hit.key]
        while ($queue.Count -and [math]::Max($e.at,$echo.event.at)-$queue.Peek().at -gt 500) {$null=$queue.Dequeue()}
        # The host's bus can echo synchronously before calling the probe.
        if (!$queue.Count -or [math]::Min($e.at,$echo.event.at) -lt $queue.Peek().at-10) {continue}
        $origin=$queue.Dequeue()
        $sources[$origin.source.type]=$true; $materials[$e.kind]=$true
        $roll.paired++
        $layer=Get-SprayHit $e
        if ($layer -cin 'miss','unseen','covered','unchanged') { $roll[$layer]++; continue }
        $roll.changed++
        $u=Find-SprayUpload $e $layer $Pairs $used
        if (!$u) {continue}
        $roll.uploaded++
        if ($u.framed) { $roll.inFrame++ }
        $result=$u+@{kind=$e.kind;source=$origin.source.type;wheel=$e.wheel;
            deposit=if ($e.kind -ceq 'Gravel') {'Gravel dust'} else {$layer}
            distanceM=Get-TerrainGap $e.target.point $origin.source.contact}
        if (!$roll.example -or ($u.framed -and !$roll.example.framed)) { $roll.example=$result }
        $pilot=$origin.pilot
        # A real tyre can still throw gravel in the brief runout after
        # key-up. Require a measured powered crossing immediately beforehand
        # and a loaded wheel still rolling forward before the parking brake.
        if (!$pilot -or !$pilot.Started -or $pilot.Cut -or $pilot.ParkRequested -or $pilot.key -or
            $pilot.latch -or $pilot.handbrake -ge .05 -or $origin.ahead -le .4) { continue }
        $phase=if (!$pilot.Released -and $pilot.gas -and $pilot.throttle -ge .5) {'Powered'}
            elseif ($pilot.Released -and !$pilot.gas -and $pilot.throttle -eq 0 -and
                $origin.poweredAt -and $origin.at -ge $origin.poweredAt -and $origin.at-$origin.poweredAt -le 500) {'Coast'}
        if (!$roll.driven -and $phase -and $u.isolated -and $e.target['sight'] -ceq 'Clear' -and $u.sight -and $u.framed -and $result.distanceM -gt .50 -and
            $pilot.wheel -eq $e.wheel -and
            ($pilot.material -creplace '^(Deep|Shallow)','') -ceq $e.kind -and $pilot.rim -ge .65 -and
            (Get-TerrainGap $pilot.contact $origin.source.contact) -le .15) {
            $roll.driven=$result+@{phase=$phase}
        }
    }
    $roll.sources=@($sources.Keys|Sort-Object)
    $roll.materials=@($materials.Keys|Sort-Object)
    return $roll
}
