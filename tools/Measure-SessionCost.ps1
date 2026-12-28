#Requires -Version 7.2
<#
.SYNOPSIS
Inspect the connected portion of private, closed control or fleet runs.
.EXAMPLE
./tools/Measure-SessionCost.ps1 -Run $first,$second
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string[]]$Run,
    [string]$Root="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs"
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
function Read-SessionCounts([string]$File,[string]$Id,[string]$Role,[int]$Players) {
    if ([IO.FileInfo]::new($File).Length -gt 2KB) {throw 'Unexpected timing record size.'}
    $cost=[IO.File]::ReadAllText($File) | ConvertFrom-Json -AsHashtable -Depth 3
    foreach ($key in 'players','frames','durationUs','p50CeilMs','p95CeilMs','maxUs','sent','payloadBytes','grouped') {
        if ($cost[$key] -isnot [long]) {throw "Missing $key in the $Role timing record."}
    }
    $time=$cost.durationUs/1e6
    $middle=$cost.p50CeilMs
    $tail=$cost.p95CeilMs
    if ($cost.run -cne $Id -or $cost.role -cne $Role -or $cost.players -ne $Players -or
        $cost.frames -lt 1 -or $time -le 0 -or $cost.durationUs -lt $cost.maxUs -or
        $cost.maxUs -lt 1 -or $cost.maxUs*$cost.frames -lt $cost.durationUs -or
        $cost.sent -lt 0 -or $cost.grouped -lt 0 -or $cost.grouped -gt $cost.sent -or
        $cost.payloadBytes -lt $cost.sent -or $cost.payloadBytes -gt 256*$cost.sent -or
        ($middle -ne -1 -and ($middle -lt 1 -or $middle -gt 999)) -or
        ($tail -ne -1 -and ($tail -lt 1 -or $tail -gt 999)) -or
        ($tail -ne -1 -and ($middle -eq -1 -or $tail -lt $middle -or ($tail-1)*1000 -ge $cost.maxUs)) -or
        ($tail -eq -1 -and $cost.maxUs -le 999000)) {
        throw "Invalid or mismatched $Role timing sample."
    }
    [ordered]@{seconds=[math]::Round($time,2);frames=$cost.frames;fps=[math]::Round($cost.frames/$time,2)
        p50CeilMs=$middle;p95CeilMs=$tail;maxMs=[math]::Round($cost.maxUs/1e3,2)
        sendsPerSecond=[math]::Round($cost.sent/$time,2);payloadBytesPerSecond=[math]::Round($cost.payloadBytes/$time,1)
        grouped=$cost.grouped}
}
foreach ($id in $Run) {
    $dir=Join-Path $Root $id
    $after=Get-Content -LiteralPath "$dir/after.json" -Raw | ConvertFrom-Json
    $v=Get-Content -LiteralPath "$dir/verdict.json" -Raw|ConvertFrom-Json -AsHashtable -Depth 90
    $n=$v.exitCodes.Count
    if (![IO.File]::Exists("$dir/stop") -or $after.armed -isnot [bool] -or $after.armed -or
        $v.status -cnotin 'PASS','OBSERVED' -or $v.runId -cne $id -or $n -lt 2 -or $n -gt 4 -or
        $v.revision -cnotmatch '\A[a-f0-9]{40}\z' -or $v.plugin -notmatch '\A[a-f0-9]{64}\z' -or
        $v.revision -cne [IO.File]::ReadAllText("$dir/revision.txt").Trim() -or
        $v.savesAndMods -cne 'unchanged' -or $v.cloudCacheChanges -isnot [long] -or $v.cloudCacheChanges -ne 0 -or
        $v.screenSettingsVerified -isnot [bool] -or !$v.screenSettingsVerified -or
        $v.loopback -isnot [bool] -or !$v.loopback) {throw 'Expected a closed, verified local recording.'}
    $roles=[ordered]@{}
    foreach ($side in @('Host','Guest','Third','Fourth')[0..($n-1)]) {
        if ($v.exitCodes[$side] -isnot [long] -or $v.exitCodes[$side] -ne 0) {throw "Missing clean exit for $side."}
        $roles[$side]=Read-SessionCounts "$dir/$side.cost.json" $id $side $n
    }
    [ordered]@{run=$id;trial=$v.status;revision=$v.revision;plugin=$v.plugin;roles=$roles} |
        ConvertTo-Json -Depth 4 -Compress
}
