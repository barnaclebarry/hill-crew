#Requires -Version 7.2
# Run the real reader in an isolated, synthetic checkout. A concurrent
# candidate must neither be read by this test nor see its fake results.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
# Exercise the reader in a caller that rejects access to missing properties.
Set-StrictMode -Version Latest
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$fixture = Join-Path $root "artifacts/parallel/field-$([guid]::NewGuid().ToString('N'))"
$scripts = Join-Path $fixture 'tools/Parallel'
$candidates = Join-Path $fixture 'artifacts/candidates'
$id = '1' * 32
$dir = Join-Path $candidates $id
[void][IO.Directory]::CreateDirectory($scripts)
[void][IO.Directory]::CreateDirectory($dir)
foreach ($name in 'Candidate.ps1','Controls.ps1','Recovery.ps1','Read-Field.ps1') {
    [IO.File]::Copy((Join-Path $PSScriptRoot $name),(Join-Path $scripts $name))
}
$reader = Join-Path $scripts 'Read-Field.ps1'
$revision = 'a' * 40
$hash = 'b' * 64
$equipment=@{samples=240;hook=68;drawing=2;neutral=79;pressedIn=13;pressedOut=8;release=1;squeezes=1;stowed=18
        reeling=11;payingOut=6;stalled=0;peakSagM=.218;peakRiseMm=.1;maxRigMm=.05;maxContactMm=.05;maxPinMm=0}
$pair = @{
    status='PASS'; revision=$revision; plugin=$hash; seconds=83; area='R1A1_Valley'
    loopback=$true; dynamicBodies=2; crew=$true; input=$true; savesAndMods='unchanged'
    cloudCacheChanges=0; screenSettingsRestored=0; screenSettingsVerified=$true
}
$field = $pair + @{route=@{
    status='PASS'; area='R1A1_Valley'; dynamicBodies=2; directBoarding=$true; passengerCannotDrive=$true
    hookPickupCancel=$true; returnHome=$true; online='UNRUN'; loadedWinch='UNRUN'; walkM=1.5; maxGapM=.01
    rideM=@{Host=4.8;Guest=4.8}; guestDriveM=@{Host=3;Guest=3}
}}
function New-CrewRecovery([string]$Driver,[string]$Kind,[switch]$DirectUse) {
    $stroke = @{activeSamples=8;heldMs=600;transitMs=0;driverSettleMs=140;settleMs=140;settleTicks=7}
    $r = @{
        driver=$Driver; operator=if ($Driver -eq 'Host') {'Guest'} else {'Host'}
        truck=7; cable=1; socket=1; tree='PASS'; online='UNRUN'
        passengerDrive=@{rideM=@{Host=3;Guest=3};maxGapM=.01;returned=$true}
        loadedWinch=@{
            controlDriftM=.001; detached=$true; releaseSamples=@{Host=12;Guest=10}
            reel=$stroke + @{direction='Pulling';operation=1;peakTension=12000;fromM=7.59;toM=7.24;towardAnchorM=.2}
            payout=$stroke + @{direction='Extending';operation=2;fromM=7.24;toM=7.9}
        }
    }
    if ($Kind -eq 'Anchor') {
        $r.tree = $r.passengerDrive = 'UNRUN'
        $r.portable = @{owner=3;item=17;anchor=80;place='PASS';clip='PASS';cancel='PASS';repeat='unavailable'}
    } elseif ($DirectUse) {
        $owner = if ($Driver -eq 'Host') { 1 } else { 2 }
        $label = if ($Driver -eq 'Host') { "P$owner" } else { "Truck $($r.truck)" }
        $hook = @{truck=$r.truck; socket=$r.socket; owner=$owner; generation=2; objectId=0; aimError=.2; textured=$true}
        $pickup = "$($r.operator).view." + ('a' * 32)
        $clip = "$($r.operator).view." + ('b' * 32)
        $r.directUse = @{
            pickup=$hook + @{step='Pickup'; kind='TakeHook'; type='None'; prompt="E   take $label hook $($r.socket)"
                firstTick=71; lastTick=74; picture="$pickup.png"; trace="$pickup.ndjson"}
            clip=$hook + @{step='Clip'; kind='Clip'; type='Tree'; prompt='E   clip tree'; point='Standing'; handM=.981
                firstTick=120; lastTick=128; picture="$clip.png"; trace="$clip.ndjson"}
        }
    }
    if ($DirectUse) { return $pair + @{rescue=$r;hands=$equipment} }
    return $pair + @{rescue=$r}
}
function New-CrewFieldCapture([string]$Role,[string]$Step,[int]$Truck,[int]$Seat) {
    $ms = if ($Step -eq 'Walking') { 5250 } else { 950 }
    return @{
        role=$Role; step=$Step; scene='Parked'; truck=$Truck; seat=$Seat; generation=2
        mode=if ($Seat -eq 0) { 'Driving' } elseif ($Seat -eq 1) { 'Riding' } else { 'Walking' }
        firstMs=1200; lastMs=1200+$ms; durationMs=$ms; frames=54; maxYawDrift=.4; travel=.5; aimError=.2
        picture="$Role.view.$([guid]::NewGuid().ToString('N')).png"; trace='C:\PRIVATE\capture'
        yaw=if ($Step -in 'Ground','Side') { 166*(2*$Seat-1) } else { 0 }
        pitch=if ($Step -eq 'Ground') { 82 } else { 1 }; ground=$Step -eq 'Ground'
    }
}
function New-CrewFieldControls($Driver,$Trial) {
    $walker = if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $full = $Trial -eq 'Full'
    $load = (New-CrewRecovery $Driver Drive).rescue.loadedWinch
    $load.pay = $load.payout
    $load.Remove('payout')
    if (!$full -and $walker -ceq 'Guest') {
        $load.reel += @{keyToHostMs=210;confirmationMs=349;stopSequence=13}
        $load.reel.transitMs=105
        $load.pay += @{keyToHostMs=135;confirmationMs=278;stopSequence=16}
        $load.pay.transitMs=108
    }
    $c = @{
        status='PASS'; trial=$Trial; driver=$Driver; walker=$walker; home=8; truck=7; online='UNRUN'
        winch=@{
            status='PASS'; operator=$walker; cancel='PASS'; distanceM=6; handM=5.83; online='UNRUN'
            driver=if ($full) { $Driver } else { $walker }; truck=if ($full) { 7 } else { 8 }
            kind=if ($full) { 'Tree' } else { 'Portable' }; objectId=if ($full) { 0 } else { 45 }
            placement=if ($full) { 'UNRUN' } else { 'PASS' }; sequence=9; socket=1; cable=3; loadedWinch=$load
        }
    }
    if ($full) {
        $c.hood = New-CrewFieldCapture $walker Driver 8 0
        $c.walk = @{
            actor=$walker; observer=$Driver; status='PASS'
            motion=@{walkM=.7; sprintM=1.8; jumpHeightM=.87; heldMs=1250; airborneSamples=12; flightMs=620
                samples=80; yawDriftDeg=.2; peer=@{samples=77; travelM=3.11; riseM=.81}
                character=@{samples=80;vertices=17300;faces=24288;skinBakes=4;strideMm=1372;wristMm=555
                    maxGloveMm=5.3;maxBootMm=.16;maxDriftMm=0}}
            eye=New-CrewFieldCapture $walker Eye 8 -1
            follow=New-CrewFieldCapture $walker Follow 8 -1
            turns=New-CrewFieldCapture $walker Walking 8 -1
        }
        foreach ($which in 'board','hook','ride') {
            $c[$which] = @{
                driver=if ($which -eq 'board') { $walker } else { $Driver }; walker=$walker
                truck=if ($which -eq 'board') { 8 } else { 7 }; generation=2; seat=[int]($which -eq 'ride')
                mode=if ($which -eq 'board') { 'Driving' } elseif ($which -eq 'ride') { 'Riding' } else { 'Walking' }
                prompt='E   PRIVATE'; socket=[int]($which -eq 'hook'); pickupCancelled=$which -eq 'hook'
                aim=New-CrewFieldCapture $walker Aim 8 -1
            }
        }
        $c.sight = @{driver=$Driver; scene='Parked'; checks=@()}
        foreach ($role in $Driver,$walker) {
            foreach ($step in 'Forward','Side','Ground','Return') {
                $c.sight.checks += New-CrewFieldCapture $role $step 7 ([int]($role -eq $walker))
            }
        }
    }
    return $pair + @{controls=$c;hands=$equipment}
}
function Write-CrewFieldFixture($Name,$Report) {
    $Report | ConvertTo-Json -Depth 8 -Compress | Set-Content -LiteralPath "$dir/$Name.log"
}
function Read-CrewFixture {
    $json = & $reader -Candidate $id -Json
    if ($json -match '\bPASS\b|PRIVATE|[/\\]|\bCI\b|\.png|\.ndjson|directUse|prompt|E +(?:take|clip) ') {
        throw 'Digest leaked raw evidence or test credit.'
    }
    $json | ConvertFrom-Json -AsHashtable
}
$checks = 0
function Assert-CrewDigest($Condition,[string]$Label) {
    if (!$Condition) { throw "Field digest failed $Label." }
    $script:checks++
}

$missing = & $reader -Id ('f' * 32)
Assert-CrewDigest (@($missing -match '\bMISSING$').Count -eq 5 -and
    ($missing -join ' ') -notmatch 'PASS|[/\\]') 'unknown candidate with no fallback'
$missing = & $reader -Id ('f' * 32) -RunControls
Assert-CrewDigest (@($missing -match '\bMISSING$').Count -eq 9 -and
    ($missing -join ' ') -notmatch 'PASS|[/\\]') 'explicit controls never fall back to another candidate'
Write-CrewFieldFixture Field $field
foreach ($driver in 'Host','Guest') {
    foreach ($kind in 'Drive','Anchor') { Write-CrewFieldFixture "$kind-$driver" (New-CrewRecovery $driver $kind) }
}
$report = Read-CrewFixture
Assert-CrewDigest ($report.revision -ceq $revision -and $report.pluginSHA256 -ieq $hash -and
    $report.routes.Count -eq 5 -and @($report.routes.Values | Where-Object status -ne 'RECORDED').Count -eq 0) 'complete matrix'
Assert-CrewDigest ($report.routes.'Anchor-Guest'.pullM -eq .35 -and $report.routes.'Drive-Host'.stopMs -eq 140) 'metrics'
$absolute = & $reader -Directory "$dir\" -Json | ConvertFrom-Json -AsHashtable
Assert-CrewDigest ($absolute.candidate -eq $id) 'explicit candidate path'
$text = (& $reader -Candidate "artifacts/candidates/$id") -join [Environment]::NewLine
Assert-CrewDigest ($text.Contains($revision) -and $text.Contains('Anchor-Guest') -and
    $text -match 'Field\s+RECORDED\s+83s' -and $text -notmatch 'PASS|[/\\]') 'console'
$noDuration = New-CrewRecovery Host Drive
$noDuration.Remove('seconds')
Write-CrewFieldFixture Drive-Host $noDuration
$text = (& $reader -Candidate ".\artifacts\candidates\$id\") -join [Environment]::NewLine
Assert-CrewDigest ($text -match 'Drive-Host\s+RECORDED\s+reel ') 'optional duration'

# The first real controls log opts this candidate into all four sessions.
# A release operator can also display those rows before launching any of them.
'PRIVATE' | Set-Content -LiteralPath "$dir/Controls-Walk-Host.log"
Assert-CrewDigest ((Read-CrewFixture).routes.Count -eq 5) 'unrelated log preserves five rows'
$requested = & $reader -Id $id -Controls -Json | ConvertFrom-Json -AsHashtable
Assert-CrewDigest ($requested.routes.Count -eq 9 -and
    @($requested.routes.Values | Where-Object status -eq 'RECORDED').Count -eq 5 -and
    @($requested.routes.Values | Where-Object status -eq 'MISSING').Count -eq 4) 'requested controls before start'
$names = 'Controls-Full-Host','Controls-Full-Guest','Controls-Picker-Host','Controls-Picker-Guest'
'Checking the Picker controls route with Guest driving' | Set-Content -LiteralPath "$dir/Controls-Picker-Guest.log"
$requested = & $reader -Id $id -Controls -Json | ConvertFrom-Json -AsHashtable
Assert-CrewDigest ($requested.routes.'Drive-Host'.status -eq 'UNVERIFIED' -and
    $requested.routes.'Drive-Guest'.status -eq 'UNVERIFIED' -and
    $requested.routes.'Controls-Picker-Guest'.status -eq 'PENDING') 'a single Picker log enforces carry even with -Controls'
Remove-Item -LiteralPath "$dir/Controls-Picker-Guest.log"
'Checking the Full controls route with Host driving' | Set-Content -LiteralPath "$dir/Controls-Full-Host.log"
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows.Count -eq 9 -and $rows[$names[0]].status -eq 'PENDING' -and
    $rows[$names[0]].checkpoint -eq 'paired survey' -and $rows[$names[3]].status -eq 'MISSING') 'first controls log'
foreach ($driver in 'Host','Guest') {
    $row = $rows["Drive-$driver"]
    Assert-CrewDigest ($row.status -eq 'UNVERIFIED' -and $row.reason -eq 'invalid-evidence' -and
        !$row.Contains('aimedCarry') -and !$row.Contains('pullM') -and
        $rows["Anchor-$driver"].status -eq 'RECORDED') "$driver needs directUse only for Drive once Controls starts"
    $sample = New-CrewRecovery $driver Drive -DirectUse
    if ($driver -eq 'Host') { $sample.rescue.directUse.Remove('pickup') }
    else { $sample.rescue.directUse.clip.firstTick = $sample.rescue.directUse.pickup.lastTick }
    Write-CrewFieldFixture "Drive-$driver" $sample
}
$rows = (Read-CrewFixture).routes
foreach ($driver in 'Host','Guest') {
    $row = $rows["Drive-$driver"]
    Assert-CrewDigest ($row.status -eq 'UNVERIFIED' -and $row.reason -eq 'invalid-evidence' -and
        !$row.Contains('aimedCarry') -and !$row.Contains('pullM')) "$driver needs ordered E pickup and clip"
    Write-CrewFieldFixture "Drive-$driver" (New-CrewRecovery $driver Drive -DirectUse)
}
foreach ($name in $names) {
    $null,$trial,$driver = $name.Split('-')
    Write-CrewFieldFixture $name (New-CrewFieldControls $driver $trial)
}
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows.Count -eq 9 -and @($rows.Values | Where-Object status -ne 'RECORDED').Count -eq 0) 'complete nine sessions'
foreach ($driver in 'Host','Guest') {
    $row = $rows["Drive-$driver"]
    Assert-CrewDigest ($row.aimedCarry -eq $true -and $row.pullM -eq .35 -and $row.stopMs -eq 140 -and
        !$rows["Anchor-$driver"].Contains('aimedCarry')) "$driver verified carry retains only the flag and measurements"
}
foreach ($name in $names) {
    $row = $rows[$name]
    $null,$trial,$driver = $name.Split('-')
    $walker = if ($driver -eq 'Host') { 'Guest' } else { 'Host' }
    Assert-CrewDigest ($row.operator -ceq $walker -and $row.seconds -eq 83 -and $row.handM -eq 5.83 -and
        $row.pullM -eq .35 -and $row.payM -eq .66 -and $row.stopMs -eq 140) "$name measured winch"
    if ($trial -eq 'Full') {
        Assert-CrewDigest ($row.winch -ceq $driver -and $row.point -ceq 'Tree' -and $row.frames -eq 15 -and
            $row.jumpM -eq .87 -and $row.peerRiseM -eq .81 -and $row.driftDeg -eq .4) "$name full metrics"
    } else {
        Assert-CrewDigest ($row.winch -ceq $walker -and $row.point -ceq 'Portable' -and
            !$row.Contains('jumpM') -and !$row.Contains('frames')) "$name own portable winch"
    }
}
$text = (& $reader -Id $id -RunControls) -join [Environment]::NewLine
Assert-CrewDigest ($text -match 'Controls-Full-Host\s+RECORDED\s+83s\s+Tree\s+Guest on Host winch' -and
    $text -match '15 captures\s+reel ' -and $text -match 'Controls-Picker-Guest\s+RECORDED\s+83s\s+Portable\s+Host on Host winch' -and
    $text -notmatch 'PRIVATE|\.png|\.ndjson|PASS|[/\\]|E +(?:take|clip) ') 'compact controls console'

$reject = [ordered]@{
    'Controls-Full-Host' = { $sample.controls.walk.motion.peer.Remove('riseM') }
    'Controls-Full-Guest' = { $sample.controls.ride.aim.picture=$sample.controls.board.aim.picture }
    'Controls-Picker-Host' = { $sample.controls.winch.loadedWinch.releaseSamples.Guest=1 }
    'Controls-Picker-Guest' = { $sample.controls.winch.placement='UNRUN' }
}
foreach ($name in $names) {
    $null,$trial,$driver = $name.Split('-')
    $sample = New-CrewFieldControls $driver $trial
    . $reject[$name]
    Write-CrewFieldFixture $name $sample
}
$rows = (Read-CrewFixture).routes
foreach ($name in $names) {
    Assert-CrewDigest ($rows[$name].status -eq 'UNVERIFIED' -and $rows[$name].reason -eq 'invalid-evidence' -and
        !$rows[$name].Contains('pullM')) "$name rejects an incomplete summary"
}
Write-CrewFieldFixture Controls-Full-Host (New-CrewFieldControls Guest Full)
Write-CrewFieldFixture Controls-Full-Guest (New-CrewFieldControls Guest Picker)
$sample = New-CrewFieldControls Host Picker
$sample.plugin = 'c' * 64
Write-CrewFieldFixture Controls-Picker-Host $sample
$sample = New-CrewFieldControls Guest Picker
$sample.revision = 'e' * 40
Write-CrewFieldFixture Controls-Picker-Guest $sample
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows[$names[0]].status -eq 'UNVERIFIED' -and $rows[$names[1]].status -eq 'UNVERIFIED' -and
    $rows[$names[2]].reason -eq 'build-mismatch' -and $rows[$names[3]].reason -eq 'build-mismatch') 'controls keyed to role, trial and build'

Write-CrewFieldFixture Controls-Full-Host $field
$sample = New-CrewFieldControls Guest Full
$sample.Remove('screenSettingsRestored')
Write-CrewFieldFixture Controls-Full-Guest $sample
$sample = New-CrewFieldControls Host Picker
$sample.controls.winch.loadedWinch.pay.heldMs = 'PRIVATE'
Write-CrewFieldFixture Controls-Picker-Host $sample
'Observed controls-start in both games.', 'Q picker stopped at PRIVATE. PRIVATE C:\PRIVATE\profile' |
    Set-Content -LiteralPath "$dir/Controls-Picker-Guest.log"
$rows = (Read-CrewFixture).routes
foreach ($name in $names[0..2]) {
    Assert-CrewDigest ($rows[$name].status -eq 'UNVERIFIED' -and $rows[$name].reason -eq 'invalid-evidence' -and
        !$rows[$name].Contains('operator')) "$name requires a valid controls report, cleanup and measurements"
}
Assert-CrewDigest ($rows[$names[3]].status -eq 'FAILED' -and !$rows[$names[3]].Contains('failedAt') -and
    $rows[$names[3]].checkpoint -eq 'controls-start') 'unknown error retains only an allowlisted checkpoint'

'Observed controls-walk in both games.', 'Observed PRIVATE in both games.', '{"status":"P' |
    Set-Content -LiteralPath "$dir/Controls-Full-Host.log"
'Observed controls-seats in both games.', 'Observed controls-error in both games.',
    'Controls stopped at independent cameras in both seats. PRIVATE C:\PRIVATE\screenshot.png' |
    Set-Content -LiteralPath "$dir/Controls-Full-Guest.log"
'Observed picker-Guest-Guest-Portable-tools-place in both games.',
    'Observed picker-Host-Host-Portable-detached in both games.', 'Closing the pair and checking your saves' |
    Set-Content -LiteralPath "$dir/Controls-Picker-Host.log"
'Observed picker-Host-Host-Portable-pay in both games.',
    'Controls stopped at Q selection and native cable. Q picker stopped at R pull, T extend, release and detach. PRIVATE' |
    Set-Content -LiteralPath "$dir/Controls-Picker-Guest.log"
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows[$names[0]].status -eq 'PENDING' -and $rows[$names[0]].checkpoint -eq 'controls-walk' -and
    $rows[$names[1]].status -eq 'FAILED' -and $rows[$names[1]].failedAt -eq 'independent cameras in both seats' -and
    $rows[$names[1]].checkpoint -eq 'controls-seats') 'safe controls progress and failure'
Assert-CrewDigest ($rows[$names[2]].status -eq 'PENDING' -and $rows[$names[2]].closing -and
    $rows[$names[2]].checkpoint -eq 'picker-tools-place' -and $rows[$names[3]].status -eq 'FAILED' -and
    $rows[$names[3]].checkpoint -eq 'picker-pay' -and
    $rows[$names[3]].failedAt -eq 'R pull, T extend, release and detach') 'picker checkpoints bound to the intended owner'
Write-CrewFieldFixture Controls-Full-Host (New-CrewFieldControls Host Full)
Add-Content -LiteralPath "$dir/Controls-Full-Host.log" -Value '{"status":"PASS"}'
Write-CrewFieldFixture Controls-Full-Guest (New-CrewFieldControls Guest Full)
Add-Content -LiteralPath "$dir/Controls-Full-Guest.log" -Value 'Observed controls-error in both games.'
Write-CrewFieldFixture Controls-Picker-Host (New-CrewFieldControls Host Picker)
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows[$names[0]].reason -eq 'multiple-summaries' -and $rows[$names[1]].status -eq 'FAILED' -and
    $rows[$names[2]].status -eq 'RECORDED') 'controls reject duplicates and trailing errors independently'

Write-CrewFieldFixture Drive-Host ((New-CrewRecovery Host Drive -DirectUse) + @{extra='PRIVATE'})
$wrong = New-CrewRecovery Guest Drive -DirectUse
$wrong.plugin = 'c' * 64
Write-CrewFieldFixture Drive-Guest $wrong
$wrong = New-CrewRecovery Host Anchor
$wrong.revision = 'd' * 40
Write-CrewFieldFixture Anchor-Host $wrong
$wrong = New-CrewRecovery Guest Anchor
$wrong.rescue.loadedWinch.releaseSamples.Guest = 1
Write-CrewFieldFixture Anchor-Guest $wrong
$rows = (Read-CrewFixture).routes
Assert-CrewDigest ($rows.'Drive-Host'.status -eq 'RECORDED' -and $rows.'Drive-Guest'.reason -eq 'build-mismatch' -and
    $rows.'Anchor-Host'.reason -eq 'build-mismatch' -and $rows.'Anchor-Guest'.status -eq 'UNVERIFIED') 'build and evidence isolation'
Write-CrewFieldFixture Drive-Guest (New-CrewRecovery Host Drive -DirectUse)
Assert-CrewDigest ((Read-CrewFixture).routes.'Drive-Guest'.status -eq 'UNVERIFIED') 'wrong driver'

# New field challenges share the session and DLL verification of the other logs.
$missing=& $reader -Id ('f' * 32) -RunControls -Recovery -Json | ConvertFrom-Json -AsHashtable
Assert-CrewDigest ($missing.routes.Count -eq 16) 'all release routes listed'
$load=@{pullM=.49;payM=.58;peak=19358.2;towardM=.24;idleM=.001;released=13}
$tow=$pair+@{hands=$equipment;tow=@{status='PASS';route='Hand';driver='Host';operator='Guest';release=$true
    source=12;sourceSocket=4;destination=11;destinationSocket=3;online='UNRUN'
    pullM=.49;payM=.58;towardM=.24;peers=@{Host=$load;Guest=$load}}}
Write-CrewFieldFixture TowE-Host $tow
Write-CrewFieldFixture TowQ-Host $tow
$walk=$pair+@{traverse=@{status='PASS';driver='Host';walker='Guest';targetM=65;reachedM=65.4;furthestM=65.4
    homewardM=63.24;maxPeerGapM=.37;checks=302;driveAwayM=7.3;stationary='PASS';milestones=@(50,59,61)
    peerVisible=$true;returnReason='Ctrl+Home after arrival';motorBoundary='UNRUN';scramble='UNRUN';mantle='UNRUN'
    stepLatency=@{matched=122;sent=122;seen=122;spanMs=30862;medianMs=56;p95Ms=78;worstWindowMs=74;peakMs=114}
    farPeer='Visible';farGapM=.002;farFloorGapM=0}}
Write-CrewFieldFixture Traverse-Host $walk
'Observed climb-crest in both games.','Observed PRIVATE in both games.' | Set-Content "$dir/Climb-Host.log"
$rows=(Read-CrewFixture).routes
Assert-CrewDigest ($rows.'TowE-Host'.status -eq 'RECORDED' -and $rows.'TowE-Host'.towardM -eq .24 -and
    $rows.'TowQ-Host'.status -eq 'UNVERIFIED') 'tow assignment isolated'
Assert-CrewDigest ($rows.'Traverse-Host'.status -eq 'RECORDED' -and $rows.'Traverse-Host'.checks -eq 302 -and
    $rows.'Climb-Host'.checkpoint -ceq 'climb-crest') 'walk and climb progress'
$unpainted = New-CrewRecovery Host Drive -DirectUse
$unpainted.rescue.directUse.clip.textured=$false
Write-CrewFieldFixture Drive-Host $unpainted
$tow.hands=$equipment.Clone()
$tow.hands.Remove('peakRiseMm')
Write-CrewFieldFixture TowE-Host $tow
$walk.traverse.farFloorGapM=$null
Write-CrewFieldFixture Traverse-Host $walk
$rows=(Read-CrewFixture).routes
Assert-CrewDigest ($rows.'TowE-Host'.status -eq 'UNVERIFIED' -and
    $rows.'TowE-Host'.reason -eq 'invalid-evidence') 'missing cable rise measurement'
Assert-CrewDigest ($rows.'Drive-Host'.status -eq 'UNVERIFIED' -and
    $rows.'Drive-Host'.reason -eq 'invalid-evidence') 'missing clip circle'
Assert-CrewDigest ($rows.'Traverse-Host'.status -eq 'UNVERIFIED' -and
    $rows.'Traverse-Host'.reason -eq 'invalid-evidence') 'missing floor measurement at the far stop'
$partial = '2' * 32
$work = Join-Path $candidates $partial
[void][IO.Directory]::CreateDirectory($work)
[IO.Directory]::SetCreationTimeUtc($dir,[DateTime]::UtcNow.AddMinutes(-5))
'Launching Host and Guest','Starting Emerald Lake' | Set-Content -LiteralPath "$work/Field.log"
'Observed parked in both games.','Observed reel in both games.','Observed PRIVATE in both games.',
    'Closing the pair and checking your saves','Exception: Rescue stopped at loaded winch. PRIVATE C:\PRIVATE\profile' |
    Set-Content -LiteralPath "$work/Drive-Host.log"
'Observed tools-place in both games.','{"status":"P' | Set-Content -LiteralPath "$work/Anchor-Host.log"
[IO.File]::Copy("$dir/Drive-Host.log","$work/Drive-Guest.log")
$writer = [IO.File]::Open("$work/Anchor-Host.log",'Open','ReadWrite','Read')
try { $latest = & $reader -Json } finally { $writer.Dispose() }
$report = $latest | ConvertFrom-Json -AsHashtable
$rows = $report.routes
Assert-CrewDigest ($report.candidate -ceq $partial -and !$report.revision -and !$report.pluginSHA256 -and
    $rows.Field.status -eq 'PENDING' -and $rows.Field.checkpoint -eq 'map' -and
    $rows.'Anchor-Host'.status -eq 'PENDING' -and $rows.'Anchor-Host'.checkpoint -eq 'tools-place' -and
    $rows.'Anchor-Guest'.status -eq 'MISSING' -and
    $rows.'Drive-Guest'.status -eq 'UNVERIFIED') 'latest incomplete candidate'
$text = (& $reader) -join [Environment]::NewLine
Assert-CrewDigest ($rows.'Drive-Host'.status -eq 'FAILED' -and $rows.'Drive-Host'.checkpoint -eq 'reel' -and
    $rows.'Drive-Host'.failedAt -eq 'loaded winch' -and
    $text -match 'Drive-Host\s+FAILED\s+at loaded winch\s+last reel' -and
    $text -match 'Anchor-Host\s+PENDING\s+last tools-place' -and
    $latest -notmatch 'PRIVATE|PASS|[/\\]' -and $text -notmatch 'PRIVATE|PASS|[/\\]') 'sanitized failure'
'Observed attached in both games.','Closing the pair and checking your saves' | Set-Content -LiteralPath "$work/Anchor-Host.log"
'{"status":"FAIL","message":"PRIVATE"}' | Set-Content -LiteralPath "$work/Anchor-Guest.log"
$text = (& $reader) -join [Environment]::NewLine
Assert-CrewDigest ($text -match 'Anchor-Host\s+PENDING\s+last attached\s+closing' -and
    $text -match 'Anchor-Guest\s+FAILED' -and $text -notmatch 'PRIVATE|PASS|[/\\]') 'cleanup pending and explicit failure'

'Observed attached in both games.', 'Rescue stopped at step clear of the front cable. PRIVATE' |
    Set-Content -LiteralPath "$work/Drive-Guest.log"
'Observed cleared in both games.' | Set-Content -LiteralPath "$work/Drive-Host.log"
$checkedClearance = (& $reader -Json | ConvertFrom-Json -AsHashtable).routes
Assert-CrewDigest ($checkedClearance.'Drive-Host'.checkpoint -eq 'cleared' -and
    $checkedClearance.'Drive-Guest'.failedAt -eq 'step clear of the front cable') 'clearance checkpoint and safe failure label'

Add-Content -LiteralPath "$dir/Field.log" -Value '{"status":"PASS"}'
Assert-CrewDigest ((Read-CrewFixture).routes.Field.reason -eq 'multiple-summaries') 'duplicate summary'
$field.route.directBoarding = $false
Write-CrewFieldFixture Field $field
$report = Read-CrewFixture
Assert-CrewDigest (!$report.revision -and $report.routes.Field.status -eq 'UNVERIFIED' -and
    $report.routes.'Drive-Host'.status -eq 'UNVERIFIED' -and
    $report.routes.'Controls-Picker-Host'.reason -eq 'field-required') 'invalid base route'
foreach ($bad in '../PRIVATE',"$partial/../$id",'..\PRIVATE',"artifacts/candidates/$id/Field.log",
    "$dir/../$partial","$fixture/PRIVATE/$id",'*','') {
    $response = & $reader -Candidate $bad -Json
    $report = $response | ConvertFrom-Json -AsHashtable
    Assert-CrewDigest (!$report.candidate -and $report.reason -eq 'invalid-candidate' -and $response -notmatch 'PRIVATE') 'selector'
}
$linkId = '3' * 32
$link = Join-Path $candidates $linkId
$type = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
[void](New-Item -ItemType $type -Path $link -Target $work)
try {
    $report = & $reader -Id $linkId -Json | ConvertFrom-Json -AsHashtable
    Assert-CrewDigest (!$report.candidate -and $report.reason -eq 'invalid-candidate') 'redirected candidate'
} finally { Remove-Item -LiteralPath $link }
"PASS $checks saved field digest checks for legacy and Controls routes, partial logs, evidence and path isolation"
