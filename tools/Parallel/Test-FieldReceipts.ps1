#Requires -Version 7.2
# All files are artificial and isolated from both active and closed game runs.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Compatibility.ps1"
$root=Join-Path $PSScriptRoot "../../artifacts/parallel/receipt-$([guid]::NewGuid().ToString('N'))"
$dir=Join-Path $root candidate
$runs=Join-Path $root trips
[void][IO.Directory]::CreateDirectory($dir)
$read=Join-Path $PSScriptRoot ../Test-FieldReceipts.ps1
$checks=0
$proof=@{status='PASS';scope='local-pair';steamBuild='27598189';gameBuild='local fixture'
    revision='a'*40;pluginSHA256='e'*64}
function Write-Receipt($Name,$Content) {
    [IO.File]::WriteAllText($Name,($Content|ConvertTo-Json -Compress -Depth 15))
}
function Write-Trip($Label,[int]$Seats=2) {
    $run=[guid]::NewGuid().ToString('N')
    $path=Join-Path $runs $run
    [void][IO.Directory]::CreateDirectory($path)
    $codes=@{Host=0;Guest=0}
    if ($Seats -gt 2) { $codes.Third=0 }
    if ($Seats -gt 3) { $codes.Fourth=0 }
    $report=@{status='PASS';plugin=$proof.pluginSHA256;gameBuild=$proof.gameBuild;steamBuild=$proof.steamBuild
        loopback=$true;runId=$run;seconds=60;exitCodes=$codes;revision=$proof.revision
        savesAndMods='unchanged';cloudCacheChanges=0;screenSettingsVerified=$true;screenSettingsRestored=6}
    if ($Seats -eq 2) { $report.startupSeconds=30 }
    else {
        $report.revision='b'*40
        $report.fleet=@{count=$Seats;trucks=$Seats;owners=$Seats;seatedViews=$Seats*$Seats}
    }
    [IO.File]::WriteAllText("$path/revision.txt",$report.revision)
    [IO.File]::WriteAllText("$path/stop",'stop')
    Write-Receipt "$path/after.json" @{armed=$false;screenSettingsVerified=$true;resolutionRestored=6
        originalProfileFilesChanged=0;disposableChanges=0;metadataChanged=0;modChanges=0;configChanges=0
        newProfileFiles=0;cloudCacheChanges=0}
    Write-Receipt "$path/verdict.json" $report
    Write-Receipt "$path/exits.json" $codes
    if ($Label) {
        [IO.File]::WriteAllLines("$dir/$Label.log",@('boot',([IO.File]::ReadAllText("$path/verdict.json"))))
    }
    $run
}
function Deny-Receipt([string[]]$Ids) {
    try { $null=& $read -Directory $dir -RunsDirectory $runs -Run $Ids }
    catch { $script:checks++; return }
    throw 'Invalid receipt was accepted.'
}
Write-Receipt "$dir/tested-build.json" $proof
$ids=@(foreach ($label in Get-CrewReleaseRoutes) { Write-Trip $label })
$third=Write-Trip '' 3
$last=Write-Trip '' 4
$ok=& $read -Directory $dir -RunsDirectory $runs -Run $third,$last
if ($ok.status -cne 'PASS' -or $ok.baseline -ne 18 -or $ok.extra -ne 2 -or $ok.clients -ne 43 -or
    $ok.seconds -ne 1200 -or $ok.startupSeconds -ne 540 -or $ok.measuredStarts -ne 18 -or
    ($ok|ConvertTo-Json) -match ($ids[0]+'|'+$third+'|'+$last+'|'+$proof.revision+'|receipt-')) {
    throw 'Closed trip summary or data minimization failed.'
}
$checks++
Deny-Receipt @($third,$third)
Deny-Receipt @($ids[7])
Deny-Receipt @('../outside')
function Reject-Change($File,[scriptblock]$Edit) {
    $prior=[IO.File]::ReadAllText($File)
    $bad=$prior|ConvertFrom-Json -AsHashtable
    & $Edit $bad
    Write-Receipt $File $bad
    try { Deny-Receipt @($last) } finally { [IO.File]::WriteAllText($File,$prior) }
}
# Closed feature groups may use a different observer revision. Bind both
# the fresh and restored reports back to the original clean game exits.
$group=Join-Path $root 'features'
[void][IO.Directory]::CreateDirectory($group)
$g=@{scope='local-pair';game=$proof.gameBuild;status='PASS';revision='f'*40;plugin=$proof.pluginSHA256
    live=@('Impact-Guest');rechecked=@('Impact-Host');cases=@()}
foreach ($driver in 'Host','Guest') {
    $id=Write-Trip ''
    [IO.File]::WriteAllText("$runs/$id/revision.txt",$g.revision)
    $v=[IO.File]::ReadAllText("$runs/$id/verdict.json")|ConvertFrom-Json -AsHashtable
    $v.revision=$g.revision
    Write-Receipt "$runs/$id/verdict.json" $v
    $record=@{case='Impact';driver=$driver;seconds=60;runId=$id}
    $g.cases+=$record
    $label="Impact-$driver"
    Write-Receipt "$group/$label.json" $record
    [IO.File]::WriteAllLines("$group/$label.log",@('depart',([IO.File]::ReadAllText("$runs/$id/verdict.json"))))
    $digest=(Get-FileHash "$group/$label.log").Hash
    [IO.File]::WriteAllText("$group/$label.ok","feature-v1|$($g.revision)|$($g.plugin)|$label|$digest")
}
Write-Receipt "$group/summary.json" $g
$options=@{Directory=$dir;RunsDirectory=$runs;CaseDirectory=@($group);Run=@($last)}
$ok=& $read @options
if ($ok.status -cne 'PASS' -or $ok.clients -ne 44 -or $ok.extra -ne 3 -or $ok.seconds -ne 1260 -or
    ($ok|ConvertTo-Json -Compress) -match 'Impact|features|[a-f0-9]{32}') {throw 'Unexpected group summary.'}
$checks++
function Deny-Group([scriptblock]$Change) {
    $bad=$options.Clone()
    $summary=[IO.File]::ReadAllText("$group/summary.json")|ConvertFrom-Json -AsHashtable
    & $Change
    Write-Receipt "$group/summary.json" $summary
    try { $null=& $read @bad } catch { $script:checks++;return }
    finally { Write-Receipt "$group/summary.json" $g }
    throw 'Invalid field case folder was accepted.'
}
foreach ($change in @(
    {$bad.Run=@($id)},
    {$bad.CaseDirectory=@($group,$group)},
    {$summary.plugin='c'*64},
    {$summary.game='different'},
    {$summary.revision=$proof.revision},
    {$summary.scope='course'},
    {$summary.status='OBSERVED'},
    {$summary.cases[0].runId=$id},
    {$summary.cases[1].driver='Host'},
    {$summary.cases[0].seconds++},
    {$summary.live=@()},
    {$summary.rechecked=@('Impact-Guest')},
    {$summary.cases[0].case='../outside'}
)) { Deny-Group $change }
foreach ($name in 'Impact-Guest.log','Impact-Guest.ok','Impact-Guest.json') {
    $file="$group/$name"
    $before=[IO.File]::ReadAllText($file)
    [IO.File]::WriteAllText($file,'{}')
    try { Deny-Group {} } finally { [IO.File]::WriteAllText($file,$before) }
}
foreach ($flag in 'invalid-close.txt','close-timeout.json') {
    $marker="$runs/$id/$flag"
    [IO.File]::WriteAllText($marker,'excluded')
    try { Deny-Group {} } finally { [IO.File]::Delete($marker) }
}
$first="$runs/$($ids[0])"
foreach ($key in 'originalProfileFilesChanged','disposableChanges','newProfileFiles','metadataChanged',
    'modChanges','configChanges','cloudCacheChanges') {
    Reject-Change "$first/after.json" {param($x) $x[$key]=1}
}
foreach ($edit in {param($x) $x.armed=$true},{param($x) $x.resolutionRestored=0},
        {param($x) $x.screenSettingsVerified='true'},{param($x) $x.Remove('disposableChanges')}) {
    Reject-Change "$first/after.json" $edit
}
Reject-Change "$first/verdict.json" {param($x) $x.seconds++}
Reject-Change "$first/exits.json" {param($x) $x.Guest='0'}
Reject-Change "$runs/$last/exits.json" {param($x) $x.Third=2}
foreach ($edit in {param($x) $x.fleet.seatedViews=15},{param($x) $x.exitCodes.Fourth=3},
        {param($x) $x.fleet.owners=2},{param($x) $x.runId=$third},{param($x) $x.gameBuild='prior'},
        {param($x) $x.plugin='a'*64},{param($x) $x.revision='d'*40},{param($x) $x.status='OBSERVED'}) {
    Reject-Change "$runs/$last/verdict.json" $edit
}
[IO.File]::WriteAllText("$first/revision.txt",'c'*40)
Deny-Receipt @($third)
"PASS $checks closed game receipt and cleanup checks"
