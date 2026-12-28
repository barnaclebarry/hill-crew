#Requires -Version 7.2
# Synthetic checks for the private field validator. No game or input devices.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/../../../live/Local/Proof/ViewTrial.ps1"
Add-Type -LiteralPath "$PSScriptRoot/../../../live/Local/Proof/ViewAim.cs"
Add-Type -LiteralPath "$PSScriptRoot/../../../live/Local/Proof/ViewPickerFrames.cs"
# Only a missing device at the start of a supervised walker's aim may wait.
$gate=[HillCrew.Local.ViewAim+MouseStart]::new()
if ($gate.Ready($true,0,$false,$false) -or $gate.Ready($true,420,$false,$false) -or
    !$gate.Ready($true,799,$true,$false) -or !$gate.Ready($true,2200,$true,$false)) {
    throw 'Mouse startup did not defer and then accept a ready input device.'
}
foreach ($reason in 'mouse-lost','mouse-held','mouse-timeout','mouse-unavailable') {
    $m=[HillCrew.Local.ViewAim+MouseStart]::new()
    if ($reason -eq 'mouse-lost') { $m=$gate }
    if ($reason -eq 'mouse-timeout') { $null=$m.Ready($true,10,$false,$false) }
    try {
        $null=$m.Ready($reason -ne 'mouse-unavailable',800,$reason -eq 'mouse-timeout',$reason -eq 'mouse-held')
        throw 'Accepted a blocked mouse.'
    } catch { if ($_.Exception.GetBaseException().Message -cne $reason) { throw } }
}
foreach ($side in -1,1) {
    # The measured 60-degree inward stop prevents taking a shortcut through
    # the opposite side. A walking camera has no such stop at the yaw seam.
    $yaw=-60.0
    for ($i=0;$i -lt 15;$i++) {
        $delta=$side*[HillCrew.Local.ViewAim]::YawDelta($side*$yaw,$side*172,$true)
        $yaw=[math]::Clamp(($yaw+[math]::Clamp([double]$delta,-19.0,19.0)),-60.0,177.0)
    }
    if ([math]::Abs($yaw-172) -gt .01) { throw "Stuck at the inward stop on side $side." }
    if ([HillCrew.Local.ViewAim]::YawDelta(179*$side,-179*$side,$false) -ne 2*$side) {
        throw 'First-person aim took the long way around.'
    }
    # Reproduce the close door oscillator seen on Emerald Lake at 77 degrees
    # down. Turning about an advancing eye moves the target in the next frame.
    foreach ($arm in 0.0,.08,.255) {
        foreach ($gap in .055,.10,.24,1.1,4.0) {
            $yaw=$side*6.65
            for ($i=0;$i -lt 16;$i++) {
                $r=$yaw*[math]::PI/180
                $x=-($gap+$arm)*[math]::Sin($r)
                $z=($gap+$arm)*[math]::Cos($r)-$arm
                $errorDeg=[math]::Atan2($x,$z)*180/[math]::PI
                $turn=[HillCrew.Local.ViewAim]::WalkingTurn($errorDeg,[math]::Sqrt($x*$x+$z*$z),$arm)
                $yaw+=[math]::Clamp([double]$turn,-13.3,13.3)
            }
            if ([math]::Abs($errorDeg) -gt .25) { throw "Door aim did not settle on $side at $gap m." }
        }
    }
}
$dir=Join-Path $PSScriptRoot "../../../artifacts/view-fixtures/$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($dir)
$trace=Join-Path $dir 'synthetic.ndjson'
function Write-CursorCase([string]$Role,[scriptblock]$Inject={}) {
    $rows=@(foreach ($frame in 1..7) {
        $idle=$frame -le 2
        $sample=@{mode=$(if ($idle){'None'}else{'Locked'});visible=$idle;locks=[int]!$idle;shows=[int]!$idle;warps=0;repairs=0}
        [pscustomobject]@{
            frame=$frame; host=$Role -ceq 'Host'; pid=$(if ($Role -ceq 'Host'){12}else{13})
            scripted=$false; focus=!$idle;paused=$idle;mouse=!$idle;eye=!$idle;reticle=!$idle
            owned=!$idle;page='Closed';mode=$(if ($idle){'Driving'}else{'Walking'})
            moved=$frame -eq 5;before=$sample.Clone();after=$sample.Clone()
        }
    })
    & $Inject $rows
    [IO.File]::WriteAllLines("$dir/$Role.cursor.ndjson",[string[]]@(
        $rows | ForEach-Object { ConvertTo-Json $_ -Compress -Depth 5 }
    ))
}
Write-CursorCase Guest
Write-CursorCase Host
$set=Test-CursorTrace -Dir $dir
foreach ($role in 'Host','Guest') {
    if ($set[$role].walkingFrames -ne 4 -or $set[$role].pausedFrames -ne 1 -or $set[$role].mouseDeltaFrames -ne 1) {
        throw "Wrong $role focus observations."
    }
    foreach ($change in @(
        {param($r) $r[4].scripted=$true},
        {param($r) $r[2].owned=$false; $r[2].before.mode='Confined'; $r[2].after.mode='Confined'},
        {param($r) $r[2].before.visible=$true; $r[2].after.visible=$true},
        {param($r) $r[4].mouse=$false},
        {param($r) $r[4].before.visible=$true},
        {param($r) $r[4].after.mode='None'},
        {param($r) $r[4].after.warps++},
        {param($r) $r[4].after.shows+=2},
        {param($r) $r[4].before.locks++},
        {param($r) $r[6].before.locks++;$r[6].after.locks++},
        {param($r) $r[6].before.repairs++;$r[6].after.repairs++},
        {param($r) $r[6].before.mode='Confined'},
        {param($r) $r[6].before.mode='Confined';$r[6].after.mode='Confined';$r[6].after.locks++;$r[6].after.repairs++},
        {param($r) $r[6].before.mode='None';$r[6].after.locks++;$r[6].after.repairs++},
        {param($r) foreach($a in $r[6].before,$r[6].after){$a.locks+=2;$a.repairs+=2}},
        {param($r) $r[4].reticle=$false},
        {param($r) $r[1].owned=$true},
        {param($r) $r[4].before.shows='1'},
        {param($r) foreach($s in $r){$s.focus=$false}},
        {param($r) foreach($s in $r){$s.frame=1}},
        {param($r) foreach($s in $r){$s.pid=25-$s.pid}}
    )) {
        Write-CursorCase $role $change
        $rejected=$false
        try {$null=Test-CursorTrace -Dir $dir} catch {$rejected=$true}
        if (!$rejected) { throw "Accepted invalid $role cursor signal $change" }
    }
    Write-CursorCase $role
}
Write-Output 'PASS paired foreground eye capture, paused release and invalid cursor traces.'
$open={param($r) foreach($i in 3,4){$r[$i].page='Radial';$r[$i].reticle=$false}}
Write-CursorCase Guest $open
Write-CursorCase Host $open
$wheel=Test-CursorTrace -Dir $dir -RequireWheel
if ($wheel.Guest.radialFrames -ne 2 -or $wheel.Host.afterWheel -ne 2) { throw 'Missing wheel transition.' }
# A movement while selecting, or on the first frame of release, is not
# evidence of normal mouse input after the wheel.
foreach ($role in 'Guest','Host') {
    Write-CursorCase $role {
        param($r)
        & $open $r
        $r[6].moved=$true
    }
}
$turn=Test-CursorTrace -Dir $dir -RequireWheel -RequireLook
if ($turn.Guest.afterMotion -ne 1 -or $turn.Host.afterMotion -ne 1) { throw 'Missing motion after Q.' }
foreach ($motionIndex in 2,3,4,5) {
    Write-CursorCase Host {
        param($r)
        & $open $r
        foreach ($item in $r) { $item.moved=$false }
        $r[$motionIndex].moved=$true
    }
    $blocked=$false
    try { $null=Test-CursorTrace -Dir $dir -RequireWheel -RequireLook }
    catch { if ($_.Exception.Message -notlike 'Missing unscripted Host mouse movement*') {throw}; $blocked=$true }
    if (!$blocked) { throw "Accepted only a pre-release delta on $motionIndex." }
}
Write-CursorCase Guest $open
Write-Output 'PASS post-wheel mouse movement on both clients.'
Write-CursorCase Host {
    param($r)
    & $open $r
    foreach($a in $r[5].before,$r[5].after,$r[6].before,$r[6].after){$a.locks++;$a.repairs++}
}
if ((Test-CursorTrace -Dir $dir -RequireWheel).Host.repairs -ne 1) { throw 'Missed a native confined reset.' }
Write-CursorCase Host {
    param($r)
    & $open $r
    $r[6].before.mode='Confined'
    $r[6].after.locks++
    $r[6].after.repairs++
}
if ((Test-CursorTrace -Dir $dir -RequireWheel).Host.repairs -ne 1) { throw 'Missed a late confined reset.' }
foreach($mutation in @(
    {param($r) $r[3].reticle=$true},
    {param($r) $r[4].owned=$false},
    {param($r) $r[4].page='Sockets'},
    {param($r) $r[5].after.visible=$true},
    {param($r) $r[5].after.locks++},
    {param($r) $r[5].reticle=$false;$r[5].page='Radial'}
)) {
    Write-CursorCase Host {param($r) & $open $r; & $mutation $r}
    $bad=$false
    try { $null=Test-CursorTrace -Dir $dir -RequireWheel } catch { $bad=$true }
    if (!$bad) { throw "Invalid wheel transition was accepted $mutation" }
}
Write-Output 'PASS one contiguous Q gesture, release and post-wheel eye capture.'
function New-ViewRows([string]$Step,[int]$Seat) {
    $walk=$Seat -eq -1
    $sign=if ($Seat -in 1,3) { 1 } else { -1 }
    $offset=if ($Seat -ge 2 -or $Step -in 'Side','Ground') { 1.3*$sign } else { 0 }
    $z=if ($Seat -ge 2) {-.87} else {.75}
    $mode=@{-1='Walking';0='Driving';1='Riding';2='Riding';3='Riding'}[$Seat]
    $native=if ($Seat -eq 0) { 'Hood' } else { 'Orbit' }
    $yaw=$sign*$(switch ($Step) { Side {172} Ground {134} default {0} })
    $pitch=if ($Step -eq 'Ground') {83} else {0}
    $count=if ($Step -eq 'Walking') {52} else {10}
    foreach ($frame in 0..$count) {
        $x=if ($Step -eq 'Walking') { [math]::Sin($frame/5) } else { $offset }
        [pscustomobject]@{
            frame=$frame;ms=100*$frame;mode=$mode;seat=$Seat;truck=9;generation=10
            selected=$native;live=$native;hood=!$walk;first=$walk -and $Step -notin 'Follow','Walking'
            lookYaw=$yaw;lookPitch=$pitch;worldYaw=$yaw;bodyYaw=0;yaw=$yaw;pitch=$pitch;roll=0
            eyeM=$(if ($Step -eq 'Follow'){4.25}else{0});fov=68;near=.045
            lens=@{x=$x;y=1.45;z=$z};anchor=@{x=0;y=1.45;z=.75};ground=@{x=$x;y=0;z=$z-.04}
            groundHit=$Step -eq 'Ground';clear=$true;wall=$false;speed=0;steering=0;slope=0;dx=0;dy=0
            w=$frame -eq 10;s=$frame -eq 20;a=$frame -eq 30;d=$frame -eq 40;aimError=.1
        }
    }
}
function Test-ViewCase($Rows,[string]$Step,[string]$Case,[bool]$Pass,[string]$Scene='Parked',$Slot=$null) {
    [IO.File]::WriteAllLines($trace,[string[]]@($Rows | ForEach-Object { $_ | ConvertTo-Json -Depth 5 -Compress }))
    try { $null=Test-ViewTrace -Trace $trace -Step $Step -Scene $Scene -RearSlot $Slot }
    catch { if ($Pass) { throw }; return }
    if (!$Pass) { throw "Unexpected trace acceptance for $Case." }
}
foreach ($step in 'Eye','Follow','Walking','Aim') {
    $rows=New-ViewRows $step -1
    Test-ViewCase $rows $step 'walk' $true
    foreach ($r in $rows) { $r.lookPitch=$r.pitch=28; $r.worldYaw=355; $r.lookYaw=$r.yaw=-5 }
    Test-ViewCase $rows $step 'pitched camera across the yaw boundary' $true
    $rows[-1].pitch=-28
    Test-ViewCase $rows $step 'inverted rendered pitch' $false
    $rows[-1].pitch=28
    $rows[-1].yaw=45
    Test-ViewCase $rows $step 'camera ray disagrees with heading' $false
    $rows[-1].yaw=-5
    $rows[-1].lookYaw=$rows[-1].worldYaw=12
    $rows[-1].aimError=6
    Test-ViewCase $rows $step 'late yaw kick or missed target' $false
}
$rows=New-ViewRows Walking -1
foreach ($r in $rows) { $r.first=$true; $r.eyeM=0 }
Test-ViewCase $rows Walking 'first-person recording substituted for follow movement' $false
Test-ViewCase (New-ViewRows Driver 0) Driver 'native driver' $true
foreach ($seat in 0,1) {
    foreach ($step in 'Side','Ground','Forward','Return') {
        $rows=New-ViewRows $step $seat
        Test-ViewCase $rows $step 'seated' $true
        $rows[3].generation=12
        Test-ViewCase $rows $step 'truck replaced' $false
        $rows[3].generation=10
        $rows[3].steering=.02
        $rows[4].steering=.03
        Test-ViewCase $rows $step 'steering' $false
    }
    $rows=New-ViewRows Ground $seat
    foreach ($r in $rows) { $r.speed=.4; $r.slope=6 }
    Test-ViewCase $rows Ground 'crawl' $true Slope
    $rows[-1].groundHit=$false
    Test-ViewCase $rows Ground 'blocked ground' $false Slope
    $rows[-1].wall=$true
    Test-ViewCase $rows Ground 'wall prevents sightline' $true Wall
    $rows[-1].clear=$false
    Test-ViewCase $rows Ground 'lens in wall' $false Wall
}
foreach ($seat in 0..3) {
    $side=if ($seat -in 0,2) {-1} else {1}
    if ([HillCrew.Local.ViewAim]::CabinSide($seat) -ne $side) { throw "Wrong outward turn in seat $seat." }
    if ($seat -lt 2) { continue }
    $slot=@{Seat=$seat;Truck=@{NetworkId=9;Generation=10};LocalDoor=@{X=1.05*$side;Z=-.87}
        LocalView=@{Z=-.87;Y=1.45}}
    foreach ($step in 'Side','Ground','Return') {
        $rows=New-ViewRows $step $seat
        Test-ViewCase $rows $step 'unbound rear view' $false
        Test-ViewCase $rows $step 'matching rear view' $true Parked $slot
        $slot.Truck.Generation++
        Test-ViewCase $rows $step 'stale rear view' $false Parked $slot
        $slot.Truck.Generation--
        $rows[-1].lens.x*= -1
        Test-ViewCase $rows $step 'opposite window' $false Parked $slot
        $rows[-1].lens.x*= -1
        $rows[-1].lens.z=.75
        Test-ViewCase $rows $step 'front row view' $false Parked $slot
    }
}
Write-Output 'PASS both rows, signed inspection and generation-bound rear windows.'
$rideDir=Join-Path $dir 'four'
[void][IO.Directory]::CreateDirectory($rideDir)
foreach ($k in 'live','watch') { [IO.File]::WriteAllText("$rideDir/$k",'1') }
[IO.File]::WriteAllText("$rideDir/mode.txt",'Controls')
try { $null=Start-ViewCheck $rideDir Fourth Side -RearSlot $slot; throw 'Unmarked rear ride permitted.' }
catch { if ($_.Exception.Message -notlike 'Extra camera aiming*') { throw } }
[IO.File]::WriteAllText("$rideDir/fleet-drive",'Host')
[IO.File]::WriteAllText("$rideDir/fleet",'4')
foreach ($role in 'Host','Third','Guest') {
    try { $null=Start-ViewCheck $rideDir $role Side -RearSlot $slot; throw 'Wrong rear assignment accepted.' }
    catch { if ($_.Exception.Message -notlike 'Invalid rear inspection*') { throw } }
}
$right=Start-ViewCheck $rideDir Fourth Side -RearSlot $slot
if ($right.rearSlot.Seat -ne 3 -or [IO.File]::ReadAllText("$rideDir/Fourth.view") -cnotmatch '^Side [0-9a-f]{32}$') {
    throw 'The private fourth-player window request was not bound to the measured row.'
}
[IO.File]::WriteAllText("$dir/mode.txt",'Live')
try { $null=Start-ViewCheck $dir Host Ground; throw 'Interactive view command permitted.' }
catch { if ($_.Exception.Message -notlike 'A supervised Controls*') { throw } }

# Passive Q screenshots use a bounded writer in the existing private field run.
# These callbacks only record synthetic paths. No Unity or screen APIs are loaded.
$images=[Collections.Generic.List[string]]::new()
$record=[Action[string]]{ param($name) $images.Add($name) }
$request="$dir/Guest.view"
function Test-PrivatePickerGuard {
    $probe=[HillCrew.Local.ViewPickerFrames]::new()
    $probe.Wheel($request,10,$true,$true,$record)
    $probe.Wheel($request,100,$true,$true,$record)
    $probe.Wheel($request,160,$true,$true,$record)
    $probe.Wheel($request,210,$false,$true,$record)
    if ($images.Count) { throw 'Unsupervised menu capture permitted.' }
}
foreach ($mode in 'Live','Rescue','Verify') {
    [IO.File]::WriteAllText("$dir/mode.txt",$mode)
    [IO.File]::WriteAllText("$dir/live",'1')
    [IO.File]::WriteAllText("$dir/watch",'1')
    Test-PrivatePickerGuard
}
[IO.File]::WriteAllText("$dir/mode.txt",'Controls')
[IO.File]::SetLastWriteTimeUtc("$dir/watch",[DateTime]::UtcNow.AddMinutes(-2))
Test-PrivatePickerGuard
[IO.File]::WriteAllText("$dir/watch",'1')
$frames=[HillCrew.Local.ViewPickerFrames]::new()
$frames.Observe($request,'Closed',$record)
$frames.Observe($request,'../untrusted',$record)
foreach ($page in 'Radial','Sockets','Points','Radial','Sockets','Points') {
    $frames.Observe($request,$page,$record)
}
$expected=@('Radial','Sockets','Points') | ForEach-Object { "$dir/Guest.picker.$_.png" }
if (!$frames.Complete -or ($images -join '|') -cne ($expected -join '|')) {
    throw 'Wrong count, location or order for private Q frames.'
}
$images.Clear()
$wheel=[HillCrew.Local.ViewPickerFrames]::new()
$wheel.Wheel($request,10,$true,$false,$record)
$wheel.Wheel($request,90,$true,$true,$record)
$wheel.Wheel($request,129,$true,$true,$record)
$wheel.CloseWheel()
$wheel.Wheel($request,500,$true,$true,$record)
$wheel.Wheel($request,570,$true,$true,$record)
$wheel.Wheel($request,680,$false,$false,$record)
if ($images.Count -ne 1 -or $images[0] -cne "$dir/Guest.picker.Radial.png") {
    throw 'Opening lost or unobserved sector counted.'
}
$wheel.Wheel($request,690,$true,$true,$record)
$wheel.Wheel($request,690,$false,$true,$record)
if ($images.Count -ne 2 -or $images[1] -cne "$dir/Guest.picker.Settled.png") {throw 'Missing the settled centre.'}
$wheel.Wheel($request,750,$false,$true,$record)
$wheel.CloseWheel()
foreach ($at in 900,975,1075) { $wheel.Wheel($request,$at,$false,$true,$record) }
if (!$wheel.WheelComplete -or $images.Count -ne 3 -or $images[2] -cne "$dir/Guest.picker.Selected.png") {
    throw 'Failed to record exactly one observed selection per game.'
}
foreach ($hz in 30,60,120) {
    $images.Clear()
    $held=[HillCrew.Local.ViewPickerFrames]::new()
    for ($tick=0; $tick*1000/$hz -le 370; $tick++) {
        $time=[long]($tick*1000/$hz)
        $held.Wheel($request,$time,($time -lt 220),($tick -gt 0),$record)
    }
    $expected='Radial','Settled','Selected' | ForEach-Object { "$dir/Guest.picker.$_.png" }
    if (!$held.WheelComplete -or ($images -join ',') -cne ($expected -join ',')) {
        throw "Missing observed centre or highlight in the held wheel at $hz Hz."
    }
}
$images.Clear()
$failed=[HillCrew.Local.ViewPickerFrames]::new()
$failed.Observe($request,'Points',[Action[string]]{ throw 'Capture unavailable' })
$failed.Observe($request,'Points',$record)
if ($images.Count) { throw 'Repeated a failed image capture.' }
[IO.File]::WriteAllText("$dir/stop",'1')
Test-PrivatePickerGuard
Write-Output 'PASS private Q image supervision, page cap and optional capture failure.'
Write-Output 'PASS rendered camera trace fixtures for both seats, aim, walk, orbit, incline, wall and negative cases.'
