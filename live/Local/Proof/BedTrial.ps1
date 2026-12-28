#Requires -Version 7.2
# Loaded by RoofTrial.ps1. Only -Controls -Driver Host -Garage bed -Terrain Bed.
# A catalog bed or unoccupied platform does not count as a seated rider.
function Assert-BedStart($Dir,$Driver,$Start) {
    if ($Driver -cne 'Host' -or (Get-Content -LiteralPath "$Dir/garage" -Raw).Trim() -cne 'bed') {
        throw 'Requires an explicit owned pickup request on Host.'
    }
    . "$PSScriptRoot/GarageSurvey.ps1"
    $g=Get-Content -LiteralPath "$Dir/Host.garage.json" -Raw | ConvertFrom-Json -AsHashtable -Depth 30
    $stock=Measure-GarageSurvey $g $Start (Split-Path -Leaf $Dir)
    $owned=$g.choices.Where({$_.Item -eq $g.current -and $_.Owned -and $_.Listed -and
        $_['Count'] -gt 0 -and $_.Entitled -and $_.Bed})
    if ($owned.Count -ne 1 -or $stock.peers -ne 2 -or $stock.requested -cne 'bed' -or $stock.selection -cne 'assigned' -or
        !$stock.ownedBeds -or !$stock.equippedBed -or !$stock.supportedBedContacts) {
        throw 'No confirmed owned pickup with a physically usable bed.'
    }
}

function Test-BedReady($Pair,[bool]$Seated,[switch]$Depart) {
    if (!(Test-FieldParked $Pair) -or $Pair.Host.mode -cne 'Driving' -or $Pair.Guest.mode -cne 'Walking' -or
        !$Pair.Guest.motion.firstPerson -or !$Pair.Guest.bed.grounded -or !$Pair.Guest.bed.available -or
        $Pair.Guest.bed.down -or $Pair.Host.bed.drive -or ($Depart -and !$Pair.Host.bed.clear) -or
        $Pair.Guest.bed.sitHint -ne !$Seated -or $Pair.Guest.bed.standHint -ne $Seated) {return $false}
    foreach ($role in 'Host','Guest') {
        $s=$Pair[$role]
        $b=$s.bed
        if (!$b -or !$b.bed -or !$b.floor -or $b.cabin -or $b.truck -ne $Pair.Host.current -or
            $b.rider -ne $Pair.Guest.me -or $b.generation -ne $Pair.Host.view.generation -or
            $b.seated -ne $Seated -or !(Test-TerrainNumber $b.weight) -or
            [math]::Abs($b.weight-[int]$Seated) -gt .005 -or !(Test-TerrainContact $s.roof)) {return $false}
    }
    (Get-TerrainGap $Pair.Host.bed.point $Pair.Guest.bed.point) -le .18
}

function Invoke-TerrainBed($Dir,$Walker,$Driver) {
    if ($Walker -cne 'Guest' -or $Driver -cne 'Host' -or
        (Get-Content -LiteralPath "$Dir/terrain" -Raw).Trim() -cne 'Bed' -or
        (Get-Content -LiteralPath "$Dir/garage" -Raw).Trim() -cne 'bed') {throw 'Bed marker changed.'}
    $start=Wait-FieldFact $Dir 'stable standing bed contact' {param($s) Test-BedReady $s $false}
    Send-FieldAction $Dir $Walker bed
    $ready=Wait-FieldFact $Dir 'J seated and a clear lane' {param($s) Test-BedReady $s $true -Depart}
    foreach ($role in $Walker,$Driver) {
        if (!(Test-FieldStill $start $ready $start[$role].me)) { throw 'Truck moved before the pulse.' }
    }
    Send-FieldAction $Dir $Driver drive
    $null=Wait-FieldFact $Dir 'both stopped on the same bed' {param($s)
        (Test-BedReady $s $true) -and (Get-TerrainGap $s.Host.bed.center $ready.Host.bed.center) -ge 2
    } 22
    Send-FieldAction $Dir $Walker bed
    $end=Wait-FieldFact $Dir 'both saw the rider get up' {param($s) Test-BedReady $s $false}
    if (!(Test-FieldStill $start $end $start[$Walker].me)) {throw 'Walker home moved.'}
}

function Measure-CrewBedTrial([object[]]$Local,[object[]]$Peer) {
    Set-StrictMode -Version Latest
    $ErrorActionPreference='Stop'
    $null=Assert-TerrainPair $Local $Peer roof
    $a=$Local[0].roof
    $sides=@()
    foreach ($own in $true,$false) {
        $track=if ($own) {$Local} else {$Peer}
        $t=$track[0].roof
        $down=$false; $prior=$false; $press=@(); $up=@()
        $sit=0; $rise=0; $moving=0; $visible=0; $clearAt=0; $peak=0.0; $stroke=0
        foreach ($r in $track) {
            $d=$r.roof; $b=$r.bed
            if (!$b -or $b.frame -ne $d.frame -or $b.rider -ne $a.rider -or $b.truck -ne $a.truck -or
                $b.generation -ne $a.generation -or $b.local -ne $own -or $b.cabin -or !$b.floor -or !$b.bed -or
                $d.releases -ne $t.releases -or !(Test-TerrainContact $d)) {throw 'Wrong rider or lost bed support.'}
            foreach ($key in 'local','floor','bed','cabin','grounded','crouch','seated','down','drive','clear','available','sitHint','standHint') {
                if ($b[$key] -isnot [bool]) {throw 'Missing bed state.'}
            }
            foreach ($key in 'center','feet','point','world','hip','left','right') {Assert-TerrainPoint $b[$key]}
            foreach ($n in $d.speed,$d.ahead,$b.ahead,$b.weight,$b.up,$b.stride) {
                if (!(Test-TerrainNumber $n)) {throw 'Invalid bed measurement.'}
            }
            if ($b.weight -lt 0 -or $b.weight -gt 1 -or $b.up -lt .743 -or $b.up -gt 1.001 -or
                $d.speed -lt 0 -or [math]::Abs($b.ahead) -gt $d.speed+.02 -or
                [math]::Abs($d.ahead-$b.ahead) -gt .01 -or (Get-TerrainGap $d.center $b.center) -gt .01 -or
                (Get-TerrainGap $b.world $d.world) -gt .01 -or (Get-TerrainGap $d.point $b.point) -gt .01 -or
                (Get-TerrainGap $b.point $b.feet) -gt .18 -or (Get-TerrainGap $b.point $t.point) -gt .18) {
                throw 'Unverified bed contact or passenger drift.'
            }
            if ($own) {
                if (!$b.grounded -or !$b.available -or $b.drive -or !$r.motion.firstPerson -or
                    ($b.weight -ge .995 -and $b.seated -and !$b.standHint) -or
                    ($b.weight -le .005 -and !$b.seated -and !$b.sitHint) -or
                    $r.motion.input.jump -or $r.motion.input.x -or $r.motion.input.z) {throw 'Rider input or view changed.'}
                $down=$b.down
            } else {
                if ($b.down) {throw 'Driver issued the rider action.'}
                $down=$b.drive
            }
            if ($down -and !$prior) {
                if (!$own -and (!$clearAt -or $r.atMs-$clearAt -gt 240 -or !$b.seated)) {
                    throw 'No fresh parked lane check before the driver pulse.'
                }
                $press+=$r.atMs
            }
            if (!$down -and $prior) {$up+=$r.atMs}
            $prior=$down
            if ($b.seated) {
                if (!$sit) {$sit=$r.atMs}
                if ($rise -or !$b.crouch -or [math]::Abs($b.stride) -gt .02) {throw 'Interrupted bed pose.'}
            } elseif ($sit -and !$rise) {$rise=$r.atMs}
            $clearAt=if (!$own -and !$down -and $b.seated -and $b.weight -ge .995 -and
                $b.clear -and $d.speed -le .12) {$r.atMs} else {0}
            if ($d.speed -lt .75) {continue}
            if (!$b.seated -or $b.weight -lt .995 -or $b.ahead -lt .60 -or
                [math]::Abs($b.hip.y-$b.point.y-.12) -gt .12 -or
                ($own -and (!(Test-TerrainNumber $b.height) -or [math]::Abs($b.height-.77) -gt .13))) {
                throw 'Missing seated pelvis, eye or forward motion.'
            }
            foreach ($boot in $b.left,$b.right) {
                if ([math]::Abs($boot.z-$b.point.z+.60) -gt .13 -or
                    [math]::Abs($boot.y-$b.point.y) -gt .12) {throw 'Boots left the truck floor.'}
            }
            if (!$own) {
                if (!$press.Count) { throw 'Truck moved before W.' }
                if ($down) {$stroke++}
                $person=$r.people.Where({$_.owner -eq $a.rider})[0]
                if ($person.visible -and !$person.outsideFrame) {$visible++}
            }
            $moving++
            $peak=[math]::Max($peak,$d.speed)
        }
        $distance=Get-TerrainGap $track[-1].roof.center $t.center
        $needed=if ($own) {2} else {1}
        if ($press.Count -ne $needed -or $up.Count -ne $needed -or !$sit -or !$rise -or $moving -lt 5 -or
            [math]::Abs($distance-(Get-TerrainGap $track[-1].roof.root $t.root)) -gt .35 -or
            $t.speed -gt .12 -or $track[-1].roof.speed -gt .12 -or $distance -lt 2 -or
            $track[0].bed.weight -gt .005 -or $track[-1].bed.weight -gt .005 -or
            (!$own -and ($stroke -lt 3 -or $visible -lt 2)) -or ($own -and $track[-1].roof.motions-$t.motions -lt 4)) {
            throw 'Incomplete J / W / J sequence, travel or stand-up.'
        }
        $sides+=@{press=$press;up=$up;sit=$sit;rise=$rise;moving=$moving;distance=$distance;peak=$peak;visible=$visible}
    }
    $j=$sides[0]; $w=$sides[1]
    foreach ($side in $sides) {
        if ($side.sit -lt $j.press[0]-240 -or $side.sit -gt $w.press[0] -or
            $side.rise -lt $j.press[1]-240 -or $side.rise -gt $j.up[1]+900 -or
            $j.up[0] -ge $w.press[0] -or $w.up[0] -ge $j.press[1]) {throw 'Unrelated rider or driver edges.'}
    }
    $i=0; $matched=0; $gap=0.0; $lastPeer=-1
    foreach ($r in $Local) {
        if ($r.roof.speed -lt .75) {continue}
        while ($i+1 -lt $Peer.Count -and
            [math]::Abs($Peer[$i+1].atMs-$r.atMs) -lt [math]::Abs($Peer[$i].atMs-$r.atMs)) {$i++}
        if ($i -eq $lastPeer -or [math]::Abs($Peer[$i].atMs-$r.atMs) -gt 240 -or !$Peer[$i].bed.seated -or
            $Peer[$i].roof.ahead -lt .60) {continue}
        $lastPeer=$i
        $gap=[math]::Max($gap,(Get-TerrainGap $r.bed.point $Peer[$i].bed.point))
        $matched++
    }
    if ($matched -lt [math]::Max(4,.75*$j.moving) -or $gap -gt .18 -or
        [math]::Abs($j.distance-$w.distance) -gt .35) {throw 'Peer movement did not match.'}
    [ordered]@{status='PASS';rider=$a.rider;driver=$a.driver;truck=$a.truck;generation=$a.generation
        moving=$j.moving;paired=$matched;gapM=$gap;distanceM=$j.distance;driverDistanceM=$w.distance
        visibleMoving=$w.visible;peakMps=$w.peak;seatedMs=$j.rise-$j.sit}
}

# Reuse the two independent renderer and controller frames in the terrain
# fixture. Geometry here represents a fictitious flat local support.
function Test-CrewBedFixtures {
    function New-BedFrame([bool]$Mine,[int]$At) {
        $r=New-Frame $Mine 1 $At $false
        $sit=$At -in 2..21
        $go=$At -in 10..17
        $z=[math]::Clamp(($At-9)*.4,0.0,3.2)
        $q=$r.roof
        $q.point=@{x=0.0;y=.75;z=-1.0}
        $q.root.y=2.0
        $q.root.z=$z
        $q.center=@{x=0.0;y=1.25;z=$z+1.0}
        $q.speed=$q.ahead=4*[int]$go
        $q.velocity.z=$q.ahead
        $q.releases=0
        $q.resolved=$q.attached=$q.measured=$q.ground=$true
        $q.crouched=$sit
        $q.hip.y=$r.people[0].y=if ($sit) {2.12} else {2.8}
        $q.hip.z=$r.people[0].z=$z
        if ($Mine) {
            $r.motion.y=2.0
            $r.motion.z=$z
            $r.motion.input.jump=$false
        }
        $r.bed=@{frame=$q.frame;rider=1;local=$Mine;truck=22;generation=1;down=$Mine -and $At -in 2,22
            sitHint=$Mine -and !$sit;standHint=$Mine -and $sit
            drive=!$Mine -and $At -in 8..15;clear=!$Mine -and $sit -and !$go;weight=[int]$sit
            available=$Mine;seated=$sit;cabin=$false;crouch=$sit;grounded=$Mine;floor=$true;bed=$true
            center=$q.center;ahead=$q.ahead;height=.77;stride=0;point=$q.point;world=$q.root;up=1.0
            feet=$q.point;hip=@{x=0;y=.87;z=-1};left=@{x=.14;y=.75;z=-1.6};right=@{x=-.14;y=.75;z=-1.6}}
        $r
    }
    $raw=@{r=@(0..27|ForEach-Object {New-BedFrame $true $_})
        d=@(0..27|ForEach-Object {New-BedFrame $false $_})}|ConvertTo-Json -Depth 12 -Compress
    $data=$raw|ConvertFrom-Json -AsHashtable
    $proof=Measure-CrewBedTrial $data.r $data.d
    if ($proof.status -cne 'PASS' -or $proof.paired -ne 8 -or $proof.visibleMoving -ne 8 -or
        $proof.distanceM -lt 3.19) {throw 'Missing synthetic seated trip.'}
    $checks=1
    foreach ($edit in {$r[2].bed.down=$false},{$r[22].bed.down=$false},{$r[7].bed.down=$true},
        {$r[0].bed.sitHint=$false},{$r[14].bed.standHint=$false},
        {$d[11].bed.drive=$false},{$d[5..8]|ForEach-Object {$_.bed.clear=$false}},
        {$d[11].bed.generation++},{$d[15].bed.cabin=$true},{$r[13].bed.seated=$false},
        {$r[13].bed.bed=$false},{$d[15].roof.measured=$false},{$r[17].bed.weight=.5},
        {$r[16].bed.height=1.55},{$d[12].bed.hip.y+=.65},{$r[10].bed.right.z+=.46},
        {$r[11].bed.left.y=[double]::NaN},{$d[14].bed.point.z-=.3},{$d[12].bed.bed='true'},
        {$r[11].motion.input.jump=$true},{$d[11].mode='Walking'},{$d[10..17]|ForEach-Object {$_.people[0].visible=$false}},
        {$r[13].roof.releases++},{$d[22..27]|ForEach-Object {$_.bed.seated=$true}},
        {$r[-1].roof.center.z=1.0;$r[-1].bed.center.z=1.0}) {
        $data=$raw|ConvertFrom-Json -AsHashtable
        $r=$data.r
        $d=$data.d
        & $edit
        try { $null=Measure-CrewBedTrial $r $d } catch { $checks++;continue }
        throw "False bed ride credit for $edit."
    }
    Write-Host "Bed acceptance PASS ($checks synthetic cases)"
}
