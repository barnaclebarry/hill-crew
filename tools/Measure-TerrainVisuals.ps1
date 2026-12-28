#Requires -Version 7.2
<#
.SYNOPSIS
Review the actual two character renders from a stopped Swim or Roof trial.
.PARAMETER ForReport
Bind one live receipt to the closed pair. Require the render-time observer
sample on roof rides. Without this option, older logs remain readable.
.EXAMPLE
./tools/Measure-TerrainVisuals.ps1 -Run $swimId,$roofId
.DESCRIPTION
Read only the named disarmed runs. The normal trial owns movement acceptance.
This independent replay examines both full rescue streams, including supported
travel after landing. Counts therefore need not equal the scored driving leg.
Visibility counts are renderer observations within the camera bounds. Even a
complete mesh and shadow do not prove an unobstructed view or lit pixels.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-f]{32}\z')][string[]]$Run,
    [string]$Root="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs",
    [ValidateNotNull()]$ForReport
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../live/Local/Proof/RoofTrial.ps1"

function Assert-VisualId($Value) {
    if (($Value -isnot [int] -and $Value -isnot [long]) -or $Value -le 0) { throw 'Invalid visual identity or frame.' }
}

function Read-CharacterTrack($File,$Id,$Trip,[bool]$Own) {
    $swim=$Trip.trial -ceq 'Swim'
    $key=$Trip.trial.ToLowerInvariant()
    $visual=if ($Own) {'swimmer'} else {'partnerSwimmer'}
    $mode=if ($Own) {'Walking'} else {'Driving'}
    $who=$null
    $prior=0; $lastPose=0
    $frames=0; $inView=0; $eyes=0; $peakHip=0.0
    $start=0; $end=0; $seq=0
    $maxSole=0.0; $maxAnchor=0.0
    $presented=0; $drawFrame=0; $queuedChanges=0
    $lag=0; $lastLag=$false; $propelling=0
    $head=[double]::PositiveInfinity; $lens=[double]::PositiveInfinity
    $crest=@{wristL=-1.0;wristR=-1.0}
    $trough=@{wristL=1.0;wristR=1.0}
    $rings=0; $drops=0; $stockRing=$false; $stockSpray=$false

    $reader=[IO.File]::OpenText($File)
    try { while ($null -ne ($line=$reader.ReadLine())) {
        $row=ConvertFrom-Json -InputObject $line -Depth 32
        if ($row.action -cne 'field') { continue }
        $r=$row.data
        $p=$r.$key
        if (!$p) { continue }
        if ($swim) {
            if ($p.state -cne 'Swimming') { continue }
        } else {
            if ($p.attached -isnot [bool] -or !(Test-TerrainNumber $p.speed) -or
                !(Test-TerrainNumber $p.stride)) { throw 'Invalid roof movement.' }
            if (!$p.attached -or $p.speed -lt .75 -or $p.stride -ne 0) { continue }
        }

        $s=$r.$visual
        if (!$s) { throw 'Missing the rendered terrain character.' }
        foreach ($v in $row.pid,$row.owner,$row.sequence,$r.atMs,$r.tick,$p.frame,$p.rider,
                $p.driver,$p.generation,$s.player,$s.frame,$s.ms,$s.mask,$s.shadow) { Assert-VisualId $v }
        $me=if ($Own) {$p.rider} else {$p.driver}
        if ($swim -and $end -and $r.atMs-$end -gt 1200) { throw 'Discontinuous swim presentation.' }
        if (!$who) {
            $start=$r.atMs
            $who=@{pid=$row.pid;rider=$p.rider;driver=$p.driver;generation=$p.generation}
        }
        if ($row.run -cne $Id -or $r.run -cne $Id -or $row.pid -ne $r.pid -or $r.pid -ne $who.pid -or
            $row.owner -ne $me -or $r.me -ne $me -or $r.mode -cne $mode -or $r.state -cne 'StateGame' -or
            $r.crew -isnot [bool] -or !$r.crew -or $r.both -isnot [bool] -or !$r.both -or
            $row.tick -ne $r.tick -or $row.sequence -le $seq -or $r.atMs -le $end -or $s.frame -le $prior -or $s.ms -le $lastPose -or
            $p.rider -ne $who.rider -or $p.driver -ne $who.driver -or $p.rider -eq $p.driver -or
            $p.home -ne $Trip.home -or $p.truck -ne $Trip.truck -or $p.generation -ne $who.generation -or
            $p.local -isnot [bool] -or $s.local -isnot [bool] -or $p.local -ne $Own -or $s.local -ne $Own -or
            $p.rider -ne $s.player -or $p.frame -ne $s.frame -or !(Test-TerrainNumber $p.speed)) {
            throw 'Unpaired, stale or wrong terrain character.'
        }
        $seq=$row.sequence; $end=$r.atMs; $prior=$s.frame; $lastPose=$s.ms; $frames++
        $person=@($r.people.Where({$_.owner -eq $p.rider}))
        if ($person.Count -ne 1) { throw 'Missing or duplicate terrain renderer.' }
        $avatar=$person[0]
        foreach ($k in 'mesh','drawnLayer','supported','visible','outsideFrame') {
            if ($avatar.$k -isnot [bool]) { throw 'Invalid terrain renderer flag.' }
        }
        if ($avatar.visible -and !$avatar.outsideFrame) { $inView++ }
        Assert-TerrainPoint $avatar
        Assert-TerrainPoint $p.hip
        Assert-TerrainPoint $s.hip
        $delta=Get-TerrainGap $s.hip $p.hip
        $peakHip=[math]::Max($peakHip,$delta)
        # The regular terrain trial allows four centimetres between the
        # game object and its hip. Check the actual bone as well.
        if (!$avatar.mesh -or !$avatar.drawnLayer -or !$avatar.supported -or
            (Get-TerrainGap $avatar $s.hip) -gt .04 -or $delta -gt .04) { throw 'Terrain hip detached.' }
        if ($Own -and ($r.view.frame -ne $p.frame -or $r.view.first -isnot [bool] -or
            $r.motion.firstPerson -isnot [bool] -or $r.view.first -ne $r.motion.firstPerson)) {
            throw 'Terrain view and body were sampled separately.'
        }
        $mask=15
        if ($Own -and $r.view.first) { $mask=14; $eyes++ }
        if ($s.shadow -ne 15 -or $s.mask -ne $mask) { throw 'Incorrect hand, head, body or shadow visibility.' }

        if (!$swim) {
            if (!(Test-TerrainContact $p) -or $s.mode -cne 'Dry' -or
                $s.deck.NetworkId -ne $p.truck -or $s.deck.Generation -ne $p.generation) {
                throw 'Rig on wrong deck or unresolved support.'
            }
            if ($p.PSObject.Properties['presentationFrame']) {
                Assert-VisualId $p.presentationFrame
                if ($p.presentationFrame -le $drawFrame -or $p.presentationFrame -gt $p.frame -or
                    $p.frame-$p.presentationFrame -gt 1 -or
                    ($p.nextSupport -isnot [int] -and $p.nextSupport -isnot [long]) -or
                    $p.nextSupport -notin 0,$p.truck -or ($Own -and $p.nextSupport -ne $p.truck)) {
                    throw 'Stale roof presentation frame or unrelated next packet.'
                }
                $presented++
                $drawFrame=$p.presentationFrame
                if ($p.nextSupport -ne $p.truck) { $queuedChanges++ }
            }
            Assert-TerrainPoint $s.soleL
            Assert-TerrainPoint $s.soleR
            $maxAnchor=[math]::Max($maxAnchor,(Get-TerrainGap $p.world $p.root))
            # The central support normal has no azimuth in these logs.
            # The midpoint height is descriptive, never a slip measurement.
            $mid=[math]::Abs(.5*($s.soleL.Y+$s.soleR.Y)-$p.world.y)
            $maxSole=[math]::Max($maxSole,$mid)
            if ($mid -gt .17) { throw 'Boot midpoint left the deck support band.' }
            continue
        }

        if ($p.measured -isnot [bool] -or !$p.measured -or !(Test-TerrainNumber $p.water) -or
            !(Test-TerrainNumber $s.weight) -or $s.weight -lt 0 -or $s.weight -gt 1) { throw 'Invalid float state.' }
        if ($Own) {
            Assert-TerrainPoint $s.observer
            $above=$s.observer.Y-$p.water
            if ($above -lt .08) { throw 'Swim camera lost clearance.' }
            $lens=[math]::Min($lens,$above)
        }
        # The remote pose can enter water one presentation update ahead
        # of its skeleton. Never count that transition as a swim pose.
        if ($lastLag) { throw 'Interior swim pose was missing.' }
        if ($s.mode -cne 'Swimming') {
            if ($Own -or $s.mode -cne 'Wading') { throw 'Missing swim pose.' }
            $lastLag=$frames -gt 1
            $lag++
            continue
        }
        if ($s.weight -ge .99) {
            Assert-TerrainPoint $s.head
            $head=[math]::Min($head,$s.head.Y-$p.water)
            if ($head -le 0) { throw 'Fully buoyant head under water.' }
            if ($p.speed -gt .25) {
                $propelling++
                foreach ($joint in 'wristL','wristR') {
                    Assert-TerrainPoint $s.$joint
                    $y=$s.$joint.Y-$p.water
                    $crest[$joint]=[math]::Max($crest[$joint],$y)
                    $trough[$joint]=[math]::Min($trough[$joint],$y)
                }
            }
        }
        # Particles can be disabled by the game. Report the stock resources
        # and live particle counts separately from motion acceptance.
        $stockRing=$stockRing -or ($s.stockRing -is [bool] -and $s.stockRing)
        $stockSpray=$stockSpray -or ($s.stockSpray -is [bool] -and $s.stockSpray)
        if ($null -ne $s.liveRings) { $rings=[math]::Max($rings,$s.liveRings) }
        if ($null -ne $s.liveDrops) { $drops=[math]::Max($drops,$s.liveDrops) }
    } } finally { $reader.Dispose() }
    if ($frames -lt 4) { throw 'Insufficient moving terrain visuals.' }
    $out=[ordered]@{frames=$frames; inFrameAndVisible=$inView; firstPerson=$eyes
        maxBoneHipGapMm=[math]::Round(1000*$peakHip,2)}
    if ($swim) {
        if ($propelling -lt 6 -or $Own -and (!$eyes -or $eyes -eq $frames)) { throw 'Incomplete swim draw or view evidence.' }
        foreach ($joint in 'wristL','wristR') {
            if ($trough[$joint] -ge 0 -or $crest[$joint] -le 0) { throw "No waterline crossing at $joint." }
        }
        $out.swimming=$frames-$lag; $out.edgeWades=$lag
        $out.strokeFrames=$propelling
        $out.minHeadM=[math]::Round($head,4)
        if ($Own) { $out.minLensM=[math]::Round($lens,4) }
        $out.stockRing=$stockRing; $out.stockSpray=$stockSpray
        $out.peakLiveRings=$rings; $out.peakLiveDrops=$drops
    } else {
        if ($presented -and $presented -ne $frames) { throw 'Partial roof presentation timeline.' }
        $out.presentationFrames=$presented
        $out.nextPacketDetached=$queuedChanges
        $out.maxSupportGapMm=[math]::Round(1000*$maxAnchor,2)
        $out.maxSoleMidpointHeightErrorMm=[math]::Round(1000*$maxSole,2)
    }
    return @{who=$who;start=$start;end=$end;summary=$out}
}

function Measure-ClosedTerrain([string]$Id) {
    $dir=Join-Path $Root $Id
    if (![IO.File]::Exists("$dir/stop") -or ![IO.File]::Exists("$dir/after.json")) { throw 'Terrain run is not closed.' }
    $after=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText("$dir/after.json"))
    if ($after.armed -isnot [bool] -or $after.armed) { throw 'Terrain run is still armed.' }
    $v=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText("$dir/verdict.json"))
    $t=$v.terrain
    if ([IO.File]::ReadAllText("$dir/mode.txt").Trim() -cne 'Controls' -or
        $v.status -cne 'PASS' -or $t.status -cne 'PASS' -or $t.movement.status -cne 'PASS' -or
        $v.revision -cnotmatch '\A[0-9a-f]{40}\z' -or $v.plugin -notmatch '\A[0-9a-f]{64}\z' -or
        $v.revision -cne [IO.File]::ReadAllText("$dir/revision.txt").Trim() -or
        $t.trial -cnotin 'Roof','Swim' -or $t.walker -cnotin 'Host','Guest' -or
        $t.driver -cnotin 'Host','Guest' -or $t.walker -ceq $t.driver -or $t.home -eq $t.truck) {
        throw 'Use a passed signed-in terrain pair with matching revision.'
    }
    if ($null -ne $ForReport) {
        if ($Run.Count -ne 1 -or $ForReport.runId -cne $Id -or $v.runId -cne $Id) {
            throw 'The terrain result is from another trip.'
        }
        foreach ($field in 'status','revision','plugin','steamBuild','gameBuild') {
            if ($ForReport.$field -cne $v.$field) { throw "Mismatched terrain build or status ($field)." }
        }
        foreach ($field in 'status','trial','driver','walker','home','truck') {
            if ($ForReport.terrain.$field -cne $t.$field) { throw "Mismatched terrain participants or case ($field)." }
        }
        if ($ForReport.terrain.movement.status -cne 'PASS' -or
            $ForReport.terrain.movement.paired -ne $t.movement.paired) {
            throw 'Mismatched terrain travel.'
        }
    }
    Assert-VisualId $t.home
    Assert-VisualId $t.truck
    $a=Read-CharacterTrack "$dir/$($t.walker).rescue.ndjson" $Id $t $true
    $b=Read-CharacterTrack "$dir/$($t.driver).rescue.ndjson" $Id $t $false
    if ($a.who.pid -eq $b.who.pid -or $a.who.rider -ne $b.who.rider -or $a.who.driver -ne $b.who.driver -or
        $a.who.generation -ne $b.who.generation -or $a.start -ge $b.end -or $b.start -ge $a.end) {
        throw 'Visual tracks are not the same two active players, truck and time.'
    }
    if ($null -ne $ForReport -and $t.trial -ceq 'Roof' -and
        ($a.summary.presentationFrames -ne $a.summary.frames -or $b.summary.presentationFrames -ne $b.summary.frames)) {
        throw 'The live roof proof requires the presentation timeline.'
    }
    [ordered]@{status='PASS';trial=$t.trial;revision=$v.revision;plugin=$v.plugin;walker=$t.walker
        rider=$a.summary;observer=$b.summary}
}

foreach ($id in $Run) { Measure-ClosedTerrain $id | ConvertTo-Json -Depth 4 -Compress }
