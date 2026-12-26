#Requires -Version 7.2
# Run the real reader in an isolated, synthetic checkout. A concurrent
# candidate must neither be read by this test nor see its fake results.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$fixture = Join-Path $root "artifacts/parallel/field-$([guid]::NewGuid().ToString('N'))"
$scripts = Join-Path $fixture 'tools/Parallel'
$candidates = Join-Path $fixture 'artifacts/candidates'
$id = '1' * 32
$dir = Join-Path $candidates $id
[void][IO.Directory]::CreateDirectory($scripts)
[void][IO.Directory]::CreateDirectory($dir)
foreach ($name in 'Candidate.ps1','Read-Field.ps1') {
    [IO.File]::Copy((Join-Path $PSScriptRoot $name),(Join-Path $scripts $name))
}
$reader = Join-Path $scripts 'Read-Field.ps1'
$revision = 'a' * 40
$hash = 'b' * 64
$pair = @{
    status='PASS'; revision=$revision; plugin=$hash; seconds=83; area='R1A1_Valley'
    loopback=$true; dynamicBodies=2; crew=$true; input=$true; savesAndMods='unchanged'
    cloudCacheChanges=0; screenSettingsRestored=8
}
$field = $pair + @{route=@{
    status='PASS'; area='R1A1_Valley'; dynamicBodies=2; directBoarding=$true; passengerCannotDrive=$true
    hookPickupCancel=$true; returnHome=$true; online='UNRUN'; loadedWinch='UNRUN'; walkM=1.5; maxGapM=.01
    rideM=@{Host=4.8;Guest=4.8}; guestDriveM=@{Host=3;Guest=3}
}}
function New-CrewRecovery([string]$Driver,[string]$Kind) {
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
    }
    return $pair + @{rescue=$r}
}
function Write-CrewFieldFixture($Name,$Report) {
    $Report | ConvertTo-Json -Depth 8 -Compress | Set-Content -LiteralPath "$dir/$Name.log"
}
function Read-CrewFixture {
    $json = & $reader -Candidate $id -Json
    if ($json -match 'PASS|PRIVATE|[/\\]|\bCI\b') { throw 'Digest leaked raw evidence or test credit.' }
    $json | ConvertFrom-Json -AsHashtable
}
function Assert-CrewDigest($Condition,[string]$Label) {
    if (!$Condition) { throw "Field digest failed $Label." }
}

Write-CrewFieldFixture Field $field
foreach ($driver in 'Host','Guest') {
    foreach ($kind in 'Drive','Anchor') { Write-CrewFieldFixture "$kind-$driver" (New-CrewRecovery $driver $kind) }
}
$report = Read-CrewFixture
Assert-CrewDigest ($report.revision -ceq $revision -and $report.pluginSHA256 -ieq $hash -and
    $report.routes.Count -eq 5 -and @($report.routes.Values | Where-Object status -ne 'RECORDED').Count -eq 0) 'complete matrix'
Assert-CrewDigest ($report.routes.'Anchor-Guest'.pullM -eq .35 -and $report.routes.'Drive-Host'.stopMs -eq 140) 'metrics'
$absolute = & $reader -Directory $dir -Json | ConvertFrom-Json -AsHashtable
Assert-CrewDigest ($absolute.candidate -eq $id) 'explicit candidate path'
$text = (& $reader -Candidate "artifacts/candidates/$id") -join [Environment]::NewLine
Assert-CrewDigest ($text.Contains($revision) -and $text.Contains('Anchor-Guest') -and $text -notmatch 'PASS|[/\\]') 'console'

Write-CrewFieldFixture Drive-Host ((New-CrewRecovery Host Drive) + @{extra='PRIVATE'})
$wrong = New-CrewRecovery Guest Drive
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
Write-CrewFieldFixture Drive-Guest (New-CrewRecovery Host Drive)
Assert-CrewDigest ((Read-CrewFixture).routes.'Drive-Guest'.status -eq 'UNVERIFIED') 'wrong driver'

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
$latest = & $reader -Json
$report = $latest | ConvertFrom-Json -AsHashtable
$rows = $report.routes
Assert-CrewDigest ($report.candidate -ceq $partial -and !$report.revision -and !$report.pluginSHA256 -and
    $rows.Field.status -eq 'PENDING' -and $rows.Field.checkpoint -eq 'map' -and
    $rows.'Anchor-Host'.checkpoint -eq 'tools-place' -and $rows.'Anchor-Guest'.status -eq 'MISSING' -and
    $rows.'Drive-Guest'.status -eq 'UNVERIFIED') 'latest incomplete candidate'
Assert-CrewDigest ($rows.'Drive-Host'.status -eq 'FAILED' -and $rows.'Drive-Host'.checkpoint -eq 'reel' -and
    $rows.'Drive-Host'.failedAt -eq 'loaded winch' -and
    $latest -notmatch 'PRIVATE|PASS|[/\\]' -and ((& $reader) -join ' ') -notmatch 'PRIVATE|PASS|[/\\]') 'sanitized failure'

Add-Content -LiteralPath "$dir/Field.log" -Value '{"status":"PASS"}'
Assert-CrewDigest ((Read-CrewFixture).routes.Field.reason -eq 'multiple-summaries') 'duplicate summary'
$field.route.directBoarding = $false
Write-CrewFieldFixture Field $field
$report = Read-CrewFixture
Assert-CrewDigest (!$report.revision -and $report.routes.Field.status -eq 'UNVERIFIED' -and
    $report.routes.'Drive-Host'.status -eq 'UNVERIFIED') 'invalid base route'
foreach ($bad in '../PRIVATE',"$partial/../$id",'..\PRIVATE',"artifacts/candidates/$id/Field.log",'*','') {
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
'PASS saved field matrix, both roles, partial and failed routes, mismatched builds and path isolation'
