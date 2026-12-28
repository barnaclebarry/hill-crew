# Paired synthetic telemetry only. No input, entity creation or file I/O.
function Test-SprayEvents($Freeze) {
    $s=$Freeze|ConvertFrom-Json -AsHashtable
    $walker=$s.mine[3].exposure
    $driver=$s.peer[3].partnerExposure
    foreach ($w in $s.mine.exposure+$s.peer.partnerExposure) {
        $w.Water=0
        $w.witness.spray='Sand'
        foreach ($k in 'Boots','Coat','Hands','Skin') { $w.layers.$k.Wetness=0 }
        if ($w.frame -ge 4) {
            $w.layers.Coat.Sand=53
            $w.emitted=2
            if ($w.local) { $w.hits=1 }
        }
        $w.model.surface=$w.layers
    }
    $point=@{x=0;y=1.1;z=.8}
    $clean=@{Mud=0;Sand=0;Snow=0;Wetness=0}
    $packet=@{driver=$s.peer[0].me;truck=73;generation=2;wheel=3;kind='Sand';strength=.5
        origin=@{x=0;y=1.1;z=0};velocity=@{x=0;y=0;z=5}}
    $source=@{contact=@{x=0;y=1.1;z=-.1};age=.02;rim=7;seed=389;type='Terrain'}
    $event=$packet+@{at=4570;sequence=1;source=$null;target=$null}
    $read=$packet+@{at=4571;sequence=0;source=$source;target=$null}
    $hit=$event.Clone(); $hit.at=4590
    $hit.target=@{area=2;point=$point;covered=$false;before=$clean;after=$walker.layers.Coat;rigGap=.008}
    $other=$event.Clone(); $other.wheel=0; $other.sequence=2
    $miss=$other.Clone()
    $miss.target=@{area=-1;covered=$false}
    $second=$read.Clone(); $second.wheel=0
    $driver.witness.plumes=@{lost=0;events=@($event,$read,$second,$other)}
    $walker.witness.plumes=@{lost=0;events=@($hit,$miss)}
    $base=$s|ConvertTo-Json -Depth 15 -Compress
    $checks=0
    foreach ($test in 'pair','dust','hidden','stale','actor','wheel','velocity','staleParticle','tire','cover',
        'gap','oldModel','seenTwice','oldContact','falseDose','backwards','tooFar','tooWide','saturated') {
        $s=$base|ConvertFrom-Json -AsHashtable
        $r=$s.peer[3].partnerExposure.witness.plumes.events
        $p=$s.mine[3].exposure.witness.plumes.events[0]
        $bad=$false; $paired=2; $changed=1; $uploaded=1; $framed=1
        switch ($test) {
            pair {}
            dust {
                $r[0].kind=$r[1].kind=$p.kind='Gravel'
                $p.target.after.Sand=8
                foreach ($w in $s.mine.exposure+$s.peer.partnerExposure) {
                    $w.witness.spray='Gravel'
                    if ($w.frame -ge 4) {$w.model.surface.Coat.Sand=$w.layers.Coat.Sand=8}
                }
            }
            hidden {foreach ($q in $s.peer) {$q.partnerExposure.witness.framed=$false}; $framed=0}
            stale {$p.generation++; $paired=1}
            actor {$p.driver=$s.mine[0].me; $paired=1}
            wheel {$p.wheel++; $paired=1}
            velocity {$p.velocity.z+=.01; $paired=1}
            staleParticle {$r[1].source.age=.251; $bad=$true}
            tire {$r[1].source.contact.x+=1; $bad=$true}
            cover {$p.target.covered=$true; $p.target.after=$p.target.before; $changed=0}
            gap {$p.target.rigGap=.061; $uploaded=0}
            oldModel {foreach ($q in $s.peer) {$q.partnerExposure.model.updates=0}; $uploaded=0}
            seenTwice {$r[3].sequence=1; $bad=$true}
            oldContact {$p.at=4000; $paired=1}
            falseDose {$p.target.after.Sand=11; $bad=$true}
            backwards {$p.target.point.z=-.8; $bad=$true}
            tooFar {$p.target.point.z=3; $bad=$true}
            tooWide {$p.target.point.x=.7; $bad=$true}
            saturated {$p.target.before.Sand=$p.target.after.Sand=255; $changed=0}
        }
        if ($paired -lt 2) {$changed=0}
        if (!$changed) {$uploaded=0}
        if (!$uploaded) {$framed=0}
        try { $proof=(Measure-CrewExposure $s.mine $s.peer Roof).spray }
        catch { if (!$bad) {throw}; $checks++; continue }
        if ($bad -or $proof.native -ne 2 -or $proof.paired -ne $paired -or $proof.miss -ne 1 -or
            $proof.changed -ne $changed -or $proof.uploaded -ne $uploaded -or $proof.inFrame -ne $framed -or
            ($test -ceq 'dust' -and $proof.example.deposit -cne 'Gravel dust') -or
            ($test -ceq 'cover' -and $proof.covered -ne 1) -or ($test -ceq 'saturated' -and $proof.unchanged -ne 1)) {
            throw "Incorrect spray credit $test $($proof|ConvertTo-Json -Compress)"
        }
        $checks++
    }
    return $checks
}
