#Requires -Version 7.2
. "$PSScriptRoot/SprayEvidence.ps1"
# A wetting pass needs room to measure a rise on both clients. Do not
# dry the actor or alter the weather to meet this precondition.
function Assert-WetSwimStart($Pair,[string]$Walker,[string]$Driver) {
    foreach ($coat in $Pair[$Walker].exposure.layers.Coat,$Pair[$Driver].partnerExposure.layers.Coat) {
        $amount=$coat.Wetness
        if (($amount -isnot [int] -and $amount -isnot [long]) -or $amount -lt 0 -or $amount -gt 255) {
            throw 'Missing initial coat reading.'
        }
        if ($amount -eq 255) {
            throw 'UNRUN. The coat is already saturated. Repeat WetSwim in dry weather.'
        }
    }
}

# The measured output is the real bound 16x16 texture and render state.
# Neither a palette nor a camera frustum is a human review of final pixels.
# Hold the same third-person bearing on the dry aisle before and after
# swimming. The normal "view" request is B. Never send a vehicle reset.
function Show-ExposureWear($Dir,$Walker,$Driver,[ValidateSet('Before','After')]$Stage,$Heading) {
    if ($Walker -ceq $Driver -or $Walker -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or
        !(Test-TerrainNumber $Heading) -or [IO.File]::ReadAllText("$Dir/mode.txt") -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/terrain") -cne 'Swim' -or [IO.File]::ReadAllText("$Dir/exposure") -cne 'observe' -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::Exists("$Dir/Host.track") -or [IO.File]::Exists("$Dir/Guest.track")) {
        throw 'Clothing comparison requires the supervised swim pair outside the measured walk.'
    }
    $at=Wait-FieldFact $Dir 'stationary on the dry bank' { param($s)
        $s[$Walker].swim.state -ceq 'Dry' -and $s[$Driver].mode -ceq 'Driving' -and
            (Test-FieldParked $s) -and (Test-ControlWalker $s $Walker)
    }
    $p=$at[$Walker].motion
    $radians=$Heading*[math]::PI/180
    $null=Invoke-ViewAim -Run $Dir -Role $Walker -World @(($p.x+4*[math]::Sin($radians)),($p.y+.4),($p.z+4*[math]::Cos($radians)))
    Send-FieldAction $Dir $Walker view
    $deadline=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1150
    $outside=Wait-FieldFact $Dir 'exterior clothing view' { param($s)
        $w=$s[$Walker]
        ($w.atMs -gt $deadline -or ($w.terrainPhoto -and $w.terrainPhoto.stage -ceq $Stage)) -and
            (Test-FieldParked $s) -and (Test-ControlWalker $s $Walker $false)
    }
    # A missing optional PNG is never a reason to stay in third person.
    Send-FieldAction $Dir $Walker view
    $restored=Wait-FieldFact $Dir 'first person restored' { param($s)
        $s[$Walker].tick -gt $outside[$Walker].tick -and (Test-FieldParked $s) -and (Test-ControlWalker $s $Walker)
    }
    Save-RescueCheckpoint $Dir "exposure-$Stage" $outside
    return $restored
}

function Get-ExposureLayers($Wear) {
    $values=foreach ($part in 'Boots','Coat','Hands','Skin') {
        foreach ($key in 'Mud','Sand','Snow','Wetness') {
            $v=$Wear.$part.$key
            if (($v -isnot [int] -and $v -isnot [long]) -or $v -lt 0 -or $v -gt 255) {
                throw 'Invalid wearable byte.'
            }
            $v
        }
    }
    return $values -join '.'
}

# Optional corroboration in a swim. The shader can change with wetness
# alone. Compare each deposit separately. Only count a loss while that
# part is under water in both games. Concurrent rain or natural melting
# can contribute, so this observation does not isolate a sole cause.
function Get-ExposureWaterline($Body,$Wear,$Tolerance) {
    if ($Wear.Water -notin 1,2 -or $null -eq $Wear.witness['heights'] -or
        $Body.state -cne $(if ($Wear.Water -eq 1){'Wading'}else{'Swimming'}) -or
        $Body.measured -isnot [bool] -or !$Body.measured -or
        !(Test-TerrainNumber $Body.water) -or !(Test-TerrainNumber $Body.claimed) -or
        [math]::Abs($Body.water-$Body.claimed) -gt $Tolerance) { return $null }
    return [math]::Min([double]$Body.water,[double]$Body.claimed)
}

function Add-ImmersedWear($Roll,$Mine,$Peer,$At,$TheirTime,$Water,$TheirWater) {
    if (!$Peer.witness.confirmed -or $Peer.witness.accepted -le 0 -or $Mine.sent -le 0) {
        $Roll.prior=$null
        return
    }
    $here=Get-ExposureWaterline $Water $Mine .10
    $there=Get-ExposureWaterline $TheirWater $Peer .18
    $wet=$null -ne $here -and $null -ne $there -and [math]::Abs($Water.water-$TheirWater.water) -le .18
    $prior=$Roll.prior
    if (!$prior -or $At-$prior.at -gt 800 -or $TheirTime-$prior.otherAt -gt 800) {
        $prior=$null
        $Roll.starts.Clear()
    }
    $now=@{mine=$Mine;peer=$Peer;at=$At;otherAt=$TheirTime}
    foreach ($part in 'Boots','Coat','Hands','Skin') {
        $touch=$wet -and (Test-TerrainNumber $Mine.witness.heights.$part) -and
            (Test-TerrainNumber $Peer.witness.heights.$part) -and
            $Mine.witness.heights.$part -lt $here -and $Peer.witness.heights.$part -lt $there
        foreach ($layer in 'Mud','Sand','Snow') {
            $key="$part.$layer"
            $v=$Mine.layers.$part.$layer
            if ($v -gt 0 -and (!$Roll.high[$key] -or $v -gt $Roll.high[$key].amount)) {
                $Roll.high[$key]=@{amount=$v;frame=$Mine.frame;peer=$Peer.frame}
            }
            if (!$touch -or !$prior) { $Roll.starts.Remove($key); continue }
            $anchor=$Roll.starts[$key]
            $prev=$prior.mine.layers.$part.$layer
            if (!$anchor -or $prev -gt $anchor.mine.layers.$part.$layer) {
                $Roll.starts[$key]=$anchor=$prior
            }
            $peak=$anchor.mine.layers.$part.$layer
            $drop=$peak-$v
            if ($drop -le 0 -or ($Roll.best[$key] -and $drop -le $Roll.best[$key].drop) -or
                $Mine.model.ink -eq $anchor.mine.model.ink -or
                $Mine.model.updates -le $anchor.mine.model.updates -or
                $Peer.model.updates -le $anchor.peer.model.updates -or
                $Mine.sent -le $anchor.mine.sent -or $Peer.witness.accepted -le $anchor.peer.witness.accepted) { continue }
            $high=$Roll.high[$key]
            $Roll.best[$key]=[ordered]@{peak=$high.amount;peakFrame=$high.frame;peerPeak=$high.peer
                before=$peak;immersed=$v;drop=$drop
                fromFrame=$anchor.mine.frame;toFrame=$Mine.frame;peerFrom=$anchor.peer.frame;peerTo=$Peer.frame
                elapsedMs=$At-$anchor.at;phase=$Water.state;steps=$Mine.witness.steps-$anchor.mine.witness.steps
                localDepthM=$here-$Mine.witness.heights.$part;peerDepthM=$there-$Peer.witness.heights.$part}
        }
    }
    $Roll.prior=$now
}

function Measure-CrewExposure([object[]]$Local,[object[]]$Peer,[ValidateSet('Roof','Swim')]$Terrain,
    [System.Collections.IList]$Matched=$null) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $field=$Terrain.ToLowerInvariant()
    $actor=$Local[0].me
    $driver=$Peer[0].me
    $run=$Local[0].run
    if ($run -cnotmatch '^[a-f0-9]{32}$' -or $Local[0].pid -eq $Peer[0].pid -or $actor -eq $driver) {
        throw 'Not two independent exposure witnesses.'
    }
    $weather=@{}; $material=@{}; $packets=@{}; $detector=0
    $candidate=@{}; $seen=$paired=$framed=$changed=$visibleChange=$wet=$eye=$outside=0
    $before=$last=$null
    $coveredFrames=0
    $drift=0
    $firstPeer=$Peer[0].partnerExposure
    $peak=@{Mud=0;Sand=0;Snow=0;Wetness=0}
    $wash=@{prior=$null;high=@{};starts=@{};best=[ordered]@{}}
    $loss=$peak.Clone()
    foreach ($mine in $false,$true) {
        $rows=if ($mine) {$Local} else {$Peer}
        if ($rows.Count -lt 6 -or $rows.Count -gt 8000) {throw 'Invalid exposure track length.'}
        $prior=$null; $sampled=0
        foreach ($row in $rows) {
            $w=if ($mine) {$row.exposure} else {$row.partnerExposure}
            foreach ($n in $row.pid,$row.me,$row.atMs,$row.tick,$w.frame,$w.player) {Assert-RiderInteger $n}
            if (!$w -or $row.run -cne $run -or $row.me -ne $rows[0].me -or $row.pid -ne $rows[0].pid -or
                $row.crew -isnot [bool] -or !$row.crew -or $row.both -isnot [bool] -or !$row.both -or
                $row.paused -isnot [bool] -or $row.paused -or $row.state -cne 'StateGame' -or
                ($mine -and $row.mode -cne 'Walking') -or (!$mine -and $row.mode -cne 'Driving') -or
                $w.local -isnot [bool] -or $w.local -ne $mine -or $w.player -ne $actor -or $w.Seated -or
                ($prior -and ($row.atMs -le $prior.atMs -or $row.tick -lt $prior.tick -or
                    $row.atMs-$prior.atMs -gt 800 -or $w.frame -le $frame))) {throw 'Invalid exposure stream.'}
            $prior=$row; $frame=$w.frame
            # Check every bound silhouette before sampling palette changes.
            # Use the eye actually applied to this model. A camera request
            # can precede the corresponding render by a frame.
            $o=$w.witness
            $body=$row.$field
            if (!$body -and $field -ceq 'roof') { $body=$row.impact }
            foreach ($n in $body.frame,$body.rider,$w.shadow) {Assert-RiderInteger $n}
            foreach ($n in $o.visible,$o.bound,$w.drawn) {Assert-RiderInteger $n 0}
            if (!(Test-TerrainNumber $o.driftMm) -or $o.driftMm -lt 0 -or $o.driftMm -gt 3 -or
                $body.frame -ne $frame -or $body.rider -ne $actor -or
                $body.local -isnot [bool] -or $body.local -ne $mine -or
                $w.Seated -isnot [bool] -or $w.shadow -ne 15 -or $w.eye -isnot [bool] -or
                (!$mine -and $w.eye) -or $o.framed -isnot [bool] -or
                $o.bound -ne $w.drawn -or ($o.visible -band $o.bound) -ne $o.visible) {
                throw 'Missing or unbound exposure renderer.'
            }
            $drift=[math]::Max([double]$drift,[double]$o.driftMm)
            if (!$w.drawn) {
                # An overlapping first-person lens during a measured fall
                # can leave the entire rig shadow-only. Never count that
                # as a visible material sample.
                $j=$row.joints
                if (!$mine -or !$w.eye -or $field -cne 'roof' -or
                    $row.impact.frame -ne $frame -or $row.impact.rider -ne $actor -or $j.frame -ne $frame -or $j.player -ne $actor -or
                    $j.preferredEye -isnot [bool] -or !$j.preferredEye -or $j.eye -isnot [bool] -or !$j.eye -or
                    !(Test-TerrainNumber $j.pullback) -or $j.pullback -le 0 -or $j.pullback -gt 1 -or
                    $j.local -isnot [bool] -or !$j.local -or $j.covered -isnot [bool] -or !$j.covered -or
                    $j.inside -isnot [bool] -or !$j.inside -or $j.drawn -ne 0 -or $j.shadow -ne 15) {
                    throw 'Unexplained shadow-only exposure frame.'
                }
                $coveredFrames++
                continue
            }
            if ($w.drawn -ne $(if ($w.eye) {14} else {15})) {throw 'Incomplete exposure silhouette.'}
            # Sample palettes every ~0.12 s. Keep both start and end evidence.
            if ($row.atMs-$sampled -lt 120 -and $row.atMs -ne $rows[-1].atMs) {continue}
            $sampled=$row.atMs
            $m=$w.model
            foreach ($n in $m.ink,$m.updates,$o.accepted,$o.step,$o.sequence,$w.hits,$w.touches,$w.emitted,$w.sent) {
                Assert-RiderInteger $n 0
            }
            if ($w.Water -notin 0,1,2 -or $m.ink -gt [uint32]::MaxValue -or
                $o.confirmed -isnot [bool]) {throw 'Missing exposure texture or delivery state.'}
            $key=Get-ExposureLayers $w.layers
            # A material upload can trail the logical state by one frame.
            if ($key -cne (Get-ExposureLayers $m.surface)) {continue}
            if (!$mine) {
                if ($o.sequence -and $o.driver -eq $driver -and $o.sequence -ne $rows[0].partnerExposure.witness.sequence -and
                    $o.truck -eq $body.truck -and $o.generation -eq $body.generation -and
                    $o.wheel -in 0..7 -and $o.spray -cin 'Mud','Sand','Dirt','Gravel','Snow','ShallowWater') {
                    $packets[$o.sequence]="$($o.truck)/$($o.generation)/$($o.wheel)/$($o.spray)"
                }
                $candidate[$sampled]=@{key=$key;w=$w;body=$body}
                continue
            }
            $seen++
            $last=$w
            if (!$before) {$before=$w}
            if ($o.ground.detectorBound) {
                $detector++
                foreach ($sky in 'Rain','Snow','Sand','Dust') { if ($w.sky.$sky) {$weather[$sky]=$true} }
            }
            foreach ($boot in $o.ground.left,$o.ground.right) {
                if ($boot) { $material[$boot.material]=$true }
            }
            if ($o.step) {$material[$o.kind]=$true}
        }
    }
    # Match chronologically, with a bounded lead for the recipient. Each
    # peer frame can corroborate at most one local frame.
    $times=@($candidate.Keys|Sort-Object); $p=0; $sampled=0; $sprays=@{}
    $pairs=[Collections.Generic.List[object]]::new()
    foreach ($row in $Local) {
        if (!$row.exposure.drawn) {continue}
        if ($row.atMs-$sampled -lt 120 -and $row.atMs -ne $Local[-1].atMs) {continue}
        $sampled=$row.atMs
        $w=$row.exposure; $o=$w.witness
        $key=Get-ExposureLayers $w.layers
        if ($key -cne (Get-ExposureLayers $w.model.surface)) {continue}
        if ($o.sequence -and $o.sequence -ne $before.witness.sequence -and $o.driver -eq $driver -and $packets[$o.sequence] -ceq
            "$($o.truck)/$($o.generation)/$($o.wheel)/$($o.spray)") {$sprays[$o.sequence]=$true}
        while ($p -lt $times.Count -and $times[$p] -lt $sampled-130) {$p++}
        for ($j=$p;$j -lt $times.Count -and $times[$j] -le $sampled+500;$j++) {
            $item=$candidate[$times[$j]]
            if ($item.key -cne $key) {continue}
            $other=$item.w
            if ($w.model.ink -ne $other.model.ink) {throw 'Different textures for the same accepted wearer.'}
            $paired++; $p=$j+1
            $pairs.Add(@{at=$sampled;there=$times[$j];mine=$w;peer=$other;pilot=$item.body['spray']})
            if ($Terrain -ceq 'Swim') {
                Add-ImmersedWear $wash $w $other $sampled $times[$j] $row.swim $item.body
            }
            $inFrame=$other.witness.framed -and ($other.witness.visible -band 2)
            if ($inFrame) {$framed++}
            if ($w.eye) {$eye++} else {$outside++}
            if ($w.sent -gt $before.sent -and $w.model.updates -gt $before.model.updates -and
                $other.witness.confirmed -and $other.witness.accepted -gt $firstPeer.witness.accepted -and
                $other.model.updates -gt $firstPeer.model.updates -and $w.model.ink -ne $before.model.ink -and
                $other.model.ink -ne $firstPeer.model.ink) {
                $changed++
                if ($inFrame) {$visibleChange++}
                foreach ($channel in 'Mud','Sand','Snow','Wetness') {
                    foreach ($part in 'Boots','Coat','Hands','Skin') {
                        $diff=$w.layers.$part.$channel-$before.layers.$part.$channel
                        if ($diff -gt $peak[$channel]) {$peak[$channel]=$diff}
                        if (-$diff -gt $loss[$channel]) {$loss[$channel]=-$diff}
                    }
                }
                if ($Terrain -ceq 'Swim' -and $row.swim.state -ceq 'Swimming' -and $w.Water -eq 2 -and
                    $other.Water -eq 2 -and $w.layers.Coat.Wetness -ge 180 -and
                    $w.layers.Coat.Wetness -gt $before.layers.Coat.Wetness) {$wet++}
            }
            break
        }
    }
    if ($seen -lt 5 -or $paired -lt 4 -or $paired -lt $seen*.6 -or
        ($Terrain -ceq 'Swim' -and $wet -lt 3)) {throw 'No consistent paired material or required swim wetting.'}
    $emissions=$Peer[-1].partnerExposure.emitted-$Peer[0].partnerExposure.emitted
    $proof=Measure-CrewSprays $Local $Peer $field $pairs
    if ($emissions -lt $sprays.Count -or $emissions -lt $proof.native -or
        $last.hits -lt $before.hits -or $last.touches -lt $before.touches) {
        throw 'Stale or unmatched tyre activity.'
    }
    if ($null -ne $Matched) {foreach ($pair in $pairs) {$null=$Matched.Add($pair)}}
    [ordered]@{status='PASS';player=$actor;paired=$paired;eye=$eye;outside=$outside;peerFramed=$framed;coveredFrames=$coveredFrames
        materials=@($material.Keys|Sort-Object);sky=@($weather.Keys|Sort-Object);skyReads=$detector
        changed=$changed;changedInFrame=$visibleChange;wetSwimming=$wet;peakIncrease=$peak;peakDecrease=$loss;sprayEmissions=$emissions
        pairedPackets=$sprays.Count;pairedSprays=$proof.paired;spray=$proof
        tireChanges=$last.touches-$before.touches;hits=$last.hits-$before.hits
        immersedLoss=$wash.best;worstDriftMm=$drift;imageReview='UNRUN'}
}

function Test-CrewExposureFixtures {
    . "$PSScriptRoot/Test-SprayEvidence.ps1"
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $checks=0
    # The rain-soaked Guest in a full paired swim started and finished
    # at 255/255. Catch this at camp without driving a redundant swim.
    foreach ($role in 'Host','Guest') {
        $other=if ($role -ceq 'Host') {'Guest'} else {'Host'}
        $readings=@{}
        $mine=@{Wetness=0}
        $peer=@{Wetness=0}
        $readings[$role]=@{exposure=@{layers=@{Coat=$mine}}}
        $readings[$other]=@{partnerExposure=@{layers=@{Coat=$peer}}}
        foreach ($v in 0,79,254,255,-1,256,$null,'0') {
            $mine.Wetness=$v
            $peer.Wetness=if ($null -eq $v) {0} else {$v}
            $ok=$v -is [int] -and $v -in 0,79,254
            $pass=$true
            try {Assert-WetSwimStart $readings $role $other} catch {$pass=$false}
            if ($ok -ne $pass) {throw 'Wrong saturated-coat decision.'}
            $checks++
        }
        $mine.Wetness=21
        $peer.Wetness=255
        $rejected=$false
        try {Assert-WetSwimStart $readings $role $other} catch {$rejected=$true}
        if (!$rejected) {throw 'Ignored a saturated starting peer sample.'}
        $checks++
    }
    function Row($Mine,$Tick) {
        $wet=$Tick -ge 4
        $active=[int]$wet
        $view=@{steps=2;step=3;kind='Dirt';accepted=$active;confirmed=$wet;visible=15;bound=15;framed=!$Mine;driftMm=.2
            ground=@{left=@{material='Dirt'};right=$null;detectorBound=$true}
            sequence=$active;driver=$driver;truck=73;generation=2;wheel=3;spray='ShallowWater'}
        $layers=@{}
        foreach ($k in 'Boots','Coat','Hands','Skin') {
            $layers[$k]=@{Mud=0;Snow=0;Sand=0;Wetness=230*$active}
        }
        $w=@{drawn=15;shadow=15;eye=$false;frame=$Tick;Water=2*$active;Seated=$false;emitted=$active
            sent=$active;hits=0;touches=0;layers=$layers;player=$actor;local=$Mine;witness=$view
            model=@{surface=$layers;updates=$active;ink=200+$active};sky=@{Snow=$false;Rain=$false;Sand=$false;Dust=$false}}
        $id=if ($Mine) {$actor} else {$driver}
        $body=@{frame=$Tick;rider=$actor;local=$Mine;truck=73;generation=2}
        $r=@{state='StateGame';run='a'*32;me=$id;pid=200+$id;atMs=4000+150*$Tick;tick=$Tick
            swim=$body+@{state=if ($wet) {'Swimming'} else {'Dry'}};roof=$body;impact=$null;joints=$null
            crew=$true;both=$true;paused=$false}
        if ($Mine) { $r.mode='Walking';$r.exposure=$w }
        else { $r.mode='Driving';$r.partnerExposure=$w }
        $r
    }
    foreach ($actor in 1,2) {
        $driver=3-$actor
        $freeze=@{mine=@(foreach ($t in 1..10) { Row $true $t });peer=@(foreach ($t in 1..10) { Row $false $t })}|
            ConvertTo-Json -Depth 14 -Compress
        $s=$freeze|ConvertFrom-Json -AsHashtable
        $proof=Measure-CrewExposure $s.mine $s.peer Swim
        $checks+=Test-SprayEvents $freeze
        if ($proof.changedInFrame -ne 7 -or $proof.pairedPackets -ne 1 -or $proof.pairedSprays -or $proof.hits -or
            $proof.wetSwimming -ne 7 -or $proof.peakIncrease.Mud -or $proof.immersedLoss.Count) {throw 'Wrong exposure coverage.'}
        $checks++
        # The track begins clean. Of the 126 units collected on dry ground,
        # 36 disappear before any water contact. The coat stays above water.
        for ($i=0;$i -lt 10;$i++) {
            foreach ($q in $s.mine[$i],$s.peer[$i]) {
                $x=if ($q.me -eq $actor) { $q.exposure } else { $q.partnerExposure }
                $dirt=@(0,126,90,64,32,0,0,0,0,0)[$i]
                $x.sent=$x.witness.accepted=$x.model.updates=[math]::Min(5,$i)
                $x.witness.confirmed=$i -gt 0
                $x.witness.steps=$i
                $x.model.ink=200+$x.model.updates
                $x.layers.Boots.Mud=$x.model.surface.Boots.Mud=$dirt
                $x.layers.Coat.Mud=$x.model.surface.Coat.Mud=$dirt
                $x.witness.heights=@{Boots=-.45;Hands=.1;Coat=.25;Skin=.43}
                $q.swim.measured=$i -ge 3
                $q.swim.water=$q.swim.claimed=0
            }
        }
        $proof=Measure-CrewExposure $s.mine $s.peer Swim
        $wash=$proof.immersedLoss['Boots.Mud']
        if ($proof.peakDecrease.Mud -or $proof.immersedLoss.Count -ne 1 -or $wash.peak -ne 126 -or
            $wash.peakFrame -ne 2 -or $wash.peerPeak -ne 2 -or
            $wash.before -ne 90 -or $wash.immersed -ne 0 -or $wash.drop -ne 90 -or $wash.fromFrame -ne 3 -or
            $wash.toFrame -ne 6 -or $wash.steps -ne 3 -or $wash.elapsedMs -ne 450) {throw 'Wrong immersed comparison.'}
        $checks++
        $wetCase=$s|ConvertTo-Json -Depth 14 -Compress
        foreach ($change in @(
            { $a.swim.measured=$false }
            { $b.swim.claimed=.4 }
            { $b.swim.water=$b.swim.claimed=.22 }
            { $b.partnerExposure.witness.heights.Boots=.15 }
            { $a.exposure.witness.Remove('heights') }
            { $a.exposure.witness.heights.Boots=[double]::NaN }
            { if ($i -lt 3) { $b.partnerExposure.witness.confirmed=$false }
              if ($i -ge 3) { $a.exposure.layers.Boots.Mud=$a.exposure.model.surface.Boots.Mud=0
                  $b.partnerExposure.layers.Boots.Mud=$b.partnerExposure.model.surface.Boots.Mud=0 } }
            { if ($i -in 1,2) { $a.exposure.model.updates=$b.partnerExposure.model.updates=5 } elseif ($i -ge 3) {
                  $a.exposure.layers.Boots.Mud=$a.exposure.model.surface.Boots.Mud=0
                  $b.partnerExposure.layers.Boots.Mud=$b.partnerExposure.model.surface.Boots.Mud=0 } }
            { $a.exposure.layers.Boots.Mud=$a.exposure.model.surface.Boots.Mud=0
              $b.partnerExposure.layers.Boots.Mud=$b.partnerExposure.model.surface.Boots.Mud=0 }
        )) {
            $s=$wetCase|ConvertFrom-Json -AsHashtable
            for ($i=0;$i -lt 10;$i++) {
                $a=$s.mine[$i]; $b=$s.peer[$i]
                & $change
            }
            $proof=Measure-CrewExposure $s.mine $s.peer Swim
            if ($proof.immersedLoss.Count) {throw "Attributed unsupported loss to immersion $change"}
            $checks++
        }
        foreach ($break in @(
            { $s.peer[3].partnerExposure.player++ }
            { $s.peer[3].pid++ }
            { $s.peer[6].swim.frame-- }
            { $s.mine[6].swim.rider++ }
            { $s.peer[2].swim.local=$true }
            { $s.mine[1].paused=$true }
            { $s.mine[1].exposure.eye=$true }
            { $s.peer[1].partnerExposure.eye=$true }
            { $s.mine[1].exposure.drawn=$s.mine[1].exposure.witness.bound=$s.mine[1].exposure.witness.visible=14 }
            { $s.mine[2].atMs-=100; $s.mine[2].exposure.shadow=7 }
            { $s.peer[5].atMs-=100; $s.peer[5].partnerExposure.witness.bound=0 }
            { $s.peer[5].atMs-=100; $s.peer[5].partnerExposure.witness.driftMm=3.01 }
            { $s.mine[7].exposure.witness.driftMm=$null }
            { $s.mine[5].exposure.drawn=$s.mine[5].exposure.witness.bound=$s.mine[5].exposure.witness.visible=0 }
            { $s.mine[4].exposure.witness.bound=0 }
            { $s.mine[7].exposure.layers.Hands.Mud=300 }
            { $s.peer[4].partnerExposure.model.ink++ }
            { foreach ($q in $s.peer) { $q.partnerExposure.witness.confirmed=$false } }
            { foreach ($q in $s.peer) { $q.partnerExposure.emitted=0 } }
            { foreach ($q in $s.peer) { $q.partnerExposure.Water=0 } }
            { foreach ($q in $s.mine) { $q.exposure.model.surface.Coat.Wetness=0 } }
        )) {
            $s=$freeze|ConvertFrom-Json -AsHashtable
            & $break
            $rejected=$false
            try { $null=Measure-CrewExposure $s.mine $s.peer Swim } catch { $rejected=$true }
            if (!$rejected) {throw "Exposure proof accepted $break"}
            $checks++
        }
        $s=$freeze|ConvertFrom-Json -AsHashtable
        foreach ($q in $s.peer) { $q.partnerExposure.witness.framed=$false; $q.partnerExposure.witness.visible=0 }
        # Preserve valid changes of view while neither camera observes
        # the other's coat. The model's applied eye owns its draw flags.
        foreach ($q in $s.mine[3..5]) {
            $q.exposure.eye=$true
            $q.exposure.drawn=$q.exposure.witness.bound=$q.exposure.witness.visible=14
        }
        $outside=Measure-CrewExposure $s.mine $s.peer Swim
        if ($outside.changedInFrame -or !$outside.wetSwimming -or $outside.eye -ne 3 -or $outside.outside -ne 7) {
            throw 'Invented on-screen coverage or lost a camera transition.'
        }
        # Dry, quiet roof. No accepted packets necessary until wear changes.
        foreach ($w in $s.mine.exposure+$s.peer.partnerExposure) {
            $w.Water=0; $w.sent=$w.emitted=$w.witness.sequence=$w.witness.accepted=0
            $w.model.updates=0; $w.model.ink=200; $w.witness.confirmed=$false
            $w.layers=$w.model.surface=$s.mine[0].exposure.layers
        }
        $roof=Measure-CrewExposure $s.mine $s.peer Roof
        if ($roof.changed -or $roof.wetSwimming -or $roof.pairedSprays) {throw 'Invented dry roof changes.'}
        $checks+=2
        $overlap=$s.mine[4]
        $overlap.impact=$overlap.roof
        $overlap.roof=$null
        $overlap.joints=@{player=$actor;local=$true;covered=$true;inside=$true;shadow=15;drawn=0;
            eye=$true;requestedEye=$false;preferredEye=$true;pullback=.2;frame=$overlap.exposure.frame}
        $overlap.exposure.drawn=$overlap.exposure.witness.bound=$overlap.exposure.witness.visible=0
        $crash=Measure-CrewExposure $s.mine $s.peer Roof
        if ($crash.coveredFrames -ne 1 -or $crash.paired -ne 9) { throw 'Occluded material received visual credit.' }
        $overlap.joints.inside=$false
        $rejected=$false
        try { $null=Measure-CrewExposure $s.mine $s.peer Roof } catch { $rejected=$true }
        if (!$rejected) { throw 'Unexplained hidden material passed.' }
        $checks+=2
    }
    return $checks
}
