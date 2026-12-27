#Requires -Version 7.2
# Synthetic checks for the private field validator. No game or input devices.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/../../../live/Local/Proof/ViewTrial.ps1"
$dir=Join-Path $PSScriptRoot "../../../artifacts/view-fixtures/$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($dir)
$trace=Join-Path $dir 'synthetic.ndjson'
function New-ViewRows([string]$Step,[int]$Seat) {
    $walk=$Seat -eq -1
    $sign=if ($Seat -eq 1) { 1 } else { -1 }
    $offset=if ($Step -in 'Side','Ground') { 1.3*$sign } else { 0 }
    $mode=@{-1='Walking';0='Driving';1='Riding'}[$Seat]
    $native=if ($Seat -eq 0) { 'Hood' } else { 'Orbit' }
    $yaw=$sign*$(switch ($Step) { Side {172} Ground {134} default {0} })
    $pitch=if ($Step -eq 'Ground') {83} else {0}
    $count=if ($Step -eq 'Walking') {52} else {10}
    foreach ($frame in 0..$count) {
        $x=if ($Step -eq 'Walking') { [math]::Sin($frame/5) } else { $offset }
        [pscustomobject]@{
            frame=$frame;ms=100*$frame;mode=$mode;seat=$Seat;truck=9;generation=10
            selected=$native;live=$native;hood=!$walk;first=$walk -and $Step -ne 'Follow'
            lookYaw=$yaw;lookPitch=$pitch;worldYaw=$yaw;bodyYaw=0;yaw=$yaw;pitch=$pitch;roll=0
            eyeM=$(if ($Step -eq 'Follow'){4.25}else{0});fov=68;near=.045
            lens=@{x=$x;y=1.45;z=.75};anchor=@{x=0;y=1.45;z=.75};ground=@{x=$x;y=0;z=.71}
            groundHit=$Step -eq 'Ground';clear=$true;wall=$false;speed=0;steering=0;slope=0;dx=0;dy=0
            w=$frame -eq 10;s=$frame -eq 20;a=$frame -eq 30;d=$frame -eq 40;aimError=.1
        }
    }
}
function Test-ViewCase($Rows,[string]$Step,[string]$Case,[bool]$Pass,[string]$Scene='Parked') {
    [IO.File]::WriteAllLines($trace,[string[]]@($Rows | ForEach-Object { $_ | ConvertTo-Json -Depth 5 -Compress }))
    try { $null=Test-ViewTrace -Trace $trace -Step $Step -Scene $Scene }
    catch { if ($Pass) { throw }; return }
    if (!$Pass) { throw "Unexpected trace acceptance for $Case." }
}
foreach ($step in 'Eye','Follow','Walking','Aim') {
    $rows=New-ViewRows $step -1
    Test-ViewCase $rows $step 'walk' $true
    $rows[-1].lookYaw=$rows[-1].worldYaw=12
    $rows[-1].aimError=6
    Test-ViewCase $rows $step 'late yaw kick or missed target' $false
}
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
[IO.File]::WriteAllText("$dir/mode.txt",'Live')
try { $null=Start-ViewCheck $dir Host Ground; throw 'Interactive view command permitted.' }
catch { if ($_.Exception.Message -notlike 'A supervised Controls*') { throw } }
Write-Output 'PASS rendered camera trace fixtures for both seats, aim, walk, orbit, incline, wall and negative cases.'
