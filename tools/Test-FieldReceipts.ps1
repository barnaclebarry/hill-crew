#Requires -Version 7.2
<#
.SYNOPSIS
Check a finished release candidate against its original closed game runs.
.DESCRIPTION
Read only receipts and cleanup records. This command cannot start the
game, restore files or award feature credit. Extra runs may use newer
observer scripts, but must have the same game, platform and plugin.
The result is a short summary with no local paths, player IDs or raw logs.
.EXAMPLE
./tools/Test-FieldReceipts.ps1 -Directory $candidate -CaseDirectory $impact,$roof -Run $brake,$convoy
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [ValidatePattern('\A[a-f0-9]{32}\z')][string[]]$Run=@(),
    [string]$RunsDirectory,
    [string[]]$CaseDirectory=@()
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/../live/Local/FieldFiles.ps1"
. "$PSScriptRoot/Parallel/Compatibility.ps1"
. "$PSScriptRoot/Parallel/FieldCases.ps1"

function Read-ClosedFile([string]$Parent,[string]$Name,[int]$Limit=4194304) {
    $file=[IO.FileInfo]::new((Join-Path $Parent $Name))
    if (!$file.Exists -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $file.Length -gt $Limit) {
        throw "Missing or unexpected $Name in a closed trip."
    }
    [IO.File]::ReadAllText($file.FullName).TrimEnd([char[]]"`r`n")
}

function Assert-ClosedFolder([string]$Path) {
    $d=[IO.DirectoryInfo]::new($Path)
    if (!$d.Exists -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Expected a local receipt folder.'}
}

function Test-CrewCount($Value) {
    ($Value -is [int] -or $Value -is [long]) -and $Value -ge 0
}

function Read-ClosedTrip([string]$Id,[string]$Original,[string]$ExpectedRevision) {
    if ($Id -cnotmatch '\A[a-f0-9]{32}\z' -or !$seen.Add($Id)) {throw 'Missing or duplicated game run.'}
    $path=Join-Path $RunsDirectory $Id
    Assert-ClosedFolder $path
    if ([IO.File]::Exists("$path/invalid-close.txt") -or [IO.File]::Exists("$path/close-timeout.json")) {
        throw 'A timed out or invalidated game cannot count.'
    }
    $null=Read-ClosedFile $path stop 256
    $raw=Read-ClosedFile $path verdict.json
    if ($Original -and $Original -cne $raw) {throw 'Route and original verdict differ.'}
    $v=$raw | ConvertFrom-Json -AsHashtable -Depth 64
    $revision=Read-ClosedFile $path revision.txt 128
    if ($revision -cnotmatch '\A[0-9a-f]{40}\z' -or $revision -cne $v.revision -or
        ($Original -and $revision -cne $ExpectedRevision) -or $v.runId -cne $Id -or
        $v.status -cne 'PASS' -or $v.steamBuild -cne $b.steamBuild -or $v.gameBuild -cne $b.gameBuild -or
        $v.plugin -ine $b.pluginSHA256 -or $v.savesAndMods -cne 'unchanged' -or
        !(Test-CrewCount $v.cloudCacheChanges) -or $v.cloudCacheChanges -ne 0 -or
        !(Test-CrewCount $v.seconds) -or $v.seconds -lt 1) { throw 'No matching live build or clean verdict.' }
    $after=Read-ClosedFile $path after.json 65536 | ConvertFrom-Json -AsHashtable
    if ($after.armed -isnot [bool] -or $after.armed) {throw 'The trip is still armed.'}
    foreach ($flag in $v.loopback,$v.screenSettingsVerified,$after.screenSettingsVerified) {
        if ($flag -isnot [bool] -or !$flag) { throw 'Missing local connection or display restoration.' }
    }
    if (!(Test-CrewCount $after.resolutionRestored) -or !(Test-CrewCount $v.screenSettingsRestored) -or
        $after.resolutionRestored -ne $v.screenSettingsRestored) { throw 'Display restoration counts disagree.' }
    foreach ($name in 'originalProfileFilesChanged','disposableChanges','newProfileFiles','metadataChanged',
        'modChanges','configChanges','cloudCacheChanges') {
        if (!(Test-CrewCount $after[$name]) -or $after[$name] -ne 0) {throw "Unexpected $name at shutdown."}
    }
    $codes=Read-ClosedFile $path exits.json 1024 | ConvertFrom-Json -AsHashtable
    if ($codes -isnot [Collections.IDictionary] -or $codes.Count -notin 2,3,4 -or
        $v.exitCodes -isnot [Collections.IDictionary] -or $codes.Count -ne $v.exitCodes.Count -or
        ($Original -and $codes.Count -ne 2)) {throw 'Wrong number of closed clients.'}
    Assert-FieldExit $codes
    Assert-FieldExit $v.exitCodes
    foreach ($role in @('Host','Guest','Third','Fourth')[0..($codes.Count-1)]) {
        if ($role -cnotin $codes.Keys -or $role -cnotin $v.exitCodes.Keys) {throw "Missing $role exit."}
    }
    $boot=0
    if ($codes.Count -gt 2) {
        $n=$codes.Count
        if ($v.fleet.count -ne $n -or $v.fleet.trucks -ne $n -or $v.fleet.owners -ne $n -or
            $v.fleet.seatedViews -ne $n*$n) {throw 'Incomplete fleet roster.'}
    }
    if ($codes.Count -eq 2 -or $v.Contains('startupSeconds')) {
        if (!(Test-CrewCount $v.startupSeconds) -or $v.startupSeconds -lt 1 -or
            $v.startupSeconds -gt $v.seconds) {throw 'Invalid game startup reading.'}
        $boot=$v.startupSeconds
    }
    [pscustomobject]@{clients=$codes.Count;seconds=$v.seconds;startup=$boot}
}

# A feature group has its own probe revision and may reuse rechecked
# routes. Only its original, complete two-client trips count here.
function Read-ClosedGroup([string]$Folder) {
    $folder=(Resolve-Path -LiteralPath $Folder).Path
    Assert-ClosedFolder $folder
    $group=Read-ClosedFile $folder summary.json | ConvertFrom-Json -AsHashtable -Depth 24
    if ($group.status -cne 'PASS' -or $group.scope -cne 'local-pair' -or
        $group.revision -cnotmatch '\A[0-9a-f]{40}\z' -or $group.plugin -ine $b.pluginSHA256 -or
        $group.game -cne $b.gameBuild -or $group.cases -isnot [array] -or $group.cases.Count -notin (1..128) -or
        $group.live -isnot [array] -or !$group.live.Count -or $group.rechecked -isnot [array]) {
        throw 'Incomplete or incompatible field case group.'
    }
    $labels=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($label in ($group.live+$group.rechecked)) {
        if ($label -isnot [string] -or $label -cnotmatch '\A[A-Za-z]{1,40}-(Host|Guest)\z' -or
            !$labels.Add($label)) {throw 'Invalid or repeated case label.'}
    }
    foreach ($row in $group.cases) {
        $label="$($row.case)-$($row.driver)"
        if (!$labels.Remove($label)) {throw 'Unexpected field case.'}
        $null=Get-CrewFieldParameters $row.case $row.driver
        $saved=Read-ClosedFile $folder "$label.json" 65536 | ConvertFrom-Json -AsHashtable
        foreach ($key in 'case','driver','runId','seconds') {
            if ($saved[$key] -cne $row[$key]) {throw 'Case summary disagrees with its row.'}
        }
        $log=Read-ClosedFile $folder "$label.log" 1048576
        $digest=(Get-FileHash -LiteralPath (Join-Path $folder "$label.log") -Algorithm SHA256).Hash
        $receipt=Read-ClosedFile $folder "$label.ok" 2048
        if ($receipt -cne "feature-v1|$($group.revision)|$($b.pluginSHA256)|$label|$digest") {
            throw 'Case log or case receipt changed.'
        }
        $reports=@($log -split '\r?\n' | Where-Object {$_ -match '^\{.*\}$'})
        if ($reports.Count -ne 1) {throw 'Missing a single closed case report.'}
        $trip=Read-ClosedTrip $row.runId $reports[0] $group.revision
        if ($trip.clients -ne 2 -or !(Test-CrewCount $row.seconds) -or $trip.seconds -ne $row.seconds) {
            throw 'Case duration or player count does not match.'
        }
        $trip
    }
    if ($labels.Count -or $label -cne $group.live[-1]) {throw 'Missing feature rows or no fresh final trip.'}
}

$Directory=(Resolve-Path -LiteralPath $Directory).Path
Assert-ClosedFolder $Directory
$b=Read-ClosedFile $Directory tested-build.json 65536 | ConvertFrom-Json -AsHashtable
if ($b.status -cne 'PASS' -or $b.scope -cne 'local-pair' -or $b.pluginSHA256 -cnotmatch '\A[a-f0-9]{64}\z' -or
    $b.steamBuild -cnotmatch '\A[0-9]{5,12}\z' -or !$b.gameBuild) {throw 'Expected a completed local pair.'}
if (!$RunsDirectory) { $RunsDirectory=Join-Path $env:LOCALAPPDATA "HillCrew/Field/$($b.steamBuild)/runs" }
Assert-ClosedFolder $RunsDirectory
$seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$baseline=@(Get-CrewReleaseRoutes)
if ($baseline.Count -ne 18) {throw 'Expected 18 baseline routes.'}
$rows=@(
    foreach ($label in $baseline) {
        $log=Read-ClosedFile $Directory "$label.log" 16777216
        $line=$log.Substring($log.LastIndexOf("`n")+1)
        $v=$line|ConvertFrom-Json -AsHashtable -Depth 64
        Read-ClosedTrip $v.runId $line $b.revision
    }
    foreach ($folder in $CaseDirectory) { Read-ClosedGroup $folder }
    foreach ($id in $Run) { Read-ClosedTrip $id '' }
)
if ($rows.Count -ne $seen.Count -or $rows.Count -lt 18+$Run.Count+$CaseDirectory.Count) {
    throw 'Missing baseline or supplementary run.'
}
[pscustomobject]@{
    status='PASS'
    baseline=18
    extra=$rows.Count-18
    clients=($rows|Measure-Object clients -Sum).Sum
    seconds=($rows|Measure-Object seconds -Sum).Sum
    measuredStarts=@($rows|Where-Object startup -GT 0).Count
    startupSeconds=($rows|Measure-Object startup -Sum).Sum
}
