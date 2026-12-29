#Requires -Version 7.2
<#
.SYNOPSIS
Recompute a closed three-player grip measurement without launching a game.
This is a diagnostic replay. A stopped run remains stopped.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{40}\z')][string]$Revision,
    [string]$Root="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs"
)
$ErrorActionPreference='Stop'
$folder=Join-Path $Root $Run
function Read-HangInput($Name,[int]$Limit=2MB) {
    $file=[IO.FileInfo]::new((Join-Path $folder $Name))
    if (!$file.Exists -or $file.Length -gt $Limit) {throw "Missing or oversized hold evidence in $Name."}
    [IO.File]::ReadAllText($file.FullName).Trim()
}
function Read-HangObject($Name) {
    Read-HangInput $Name | ConvertFrom-Json -AsHashtable -Depth 20
}
if (![IO.File]::Exists("$folder/stop") -or [IO.File]::Exists("$folder/invalid-close.txt") -or
    (Read-HangInput revision.txt) -cne $Revision -or (Read-HangInput mode.txt) -cne 'Controls' -or
    (Read-HangInput fleet) -cne '3' -or (Read-HangInput load) -cne 'observe') {
    throw 'Expected the original revision and a normally closed three-player grip run.'
}
$closed=Read-HangObject after.json
if ($closed.armed -isnot [bool] -or $closed.armed -or $closed.screenSettingsVerified -isnot [bool] -or
    !$closed.screenSettingsVerified) {throw 'Field setup is still armed or not restored.'}
foreach ($name in 'originalProfileFilesChanged','newProfileFiles','metadataChanged','disposableChanges',
    'configChanges','modChanges','cloudCacheChanges') {
    if ($closed[$name] -isnot [long] -or $closed[$name] -ne 0) {throw 'Changed field setup.'}
}
$exits=Read-HangObject exits.json
$kind=Read-HangInput fleet-hang
$third=[IO.File]::Exists("$folder/fleet-third")
$creep=[IO.File]::Exists("$folder/fleet-creep")
if ($exits.Count -ne 3 -or $kind -cnotin 'Parked','Stack' -or
    ($third -and ($creep -or $kind -ceq 'Stack' -or (Read-HangInput fleet-third) -cne 'Third')) -or
    ($creep -and (Read-HangInput fleet-creep) -cne 'Host')) {throw 'Changed observer roles.'}
$start=Read-HangObject fleet-hang-ready.json
$end=Read-HangObject fleet-hang-landed.json
$second=Read-HangObject fleet-hang-second.json
$original=Read-HangObject fleet-hang.json
if ($original.status -cnotin 'PASS','STOP' -or $start.Host.run -cne $Run -or $second.run -cne $Run) {
    throw 'Wrong run or original measurement.'
}
$tracks=@{}
foreach ($side in 'Host','Guest','Third') {
    if ($exits[$side] -isnot [long] -or $exits[$side] -ne 0) {throw 'Missing clean exit.'}
    $raw=Read-HangInput "$side.motion.ndjson" 20MB
    $tracks[$side]=@($raw -split '\r?\n' | ConvertFrom-Json -AsHashtable -Depth 16)
}
$proof=Join-Path $PSScriptRoot '../live/Local/Proof'
. "$proof/RoofTrial.ps1"
. "$proof/GripTrial.ps1"
. "$proof/GripHang.ps1"
. "$proof/FleetHang.ps1"
$report=Measure-FleetHang $tracks $start $end $second -Stack:($kind -ceq 'Stack') -Creep:$creep -ThirdDriver:$third
[ordered]@{kind='Offline replay';original=$original.status;run=$Run;source=$Revision;measurement=$report} |
    ConvertTo-Json -Compress -Depth 12
