#Requires -Version 7.2
# Inspect only previously closed, verified control runs. No microphone, output
# recording or game launch. These readings cannot establish listener quality.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string[]]$Run,
    [string]$Root="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs"
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Parallel/Mixer.ps1"
. "$PSScriptRoot/Parallel/Candidate.ps1"
foreach ($id in $Run) {
    $dir=Join-Path $Root $id
    $a=Get-Content -LiteralPath "$dir/after.json" -Raw|ConvertFrom-Json
    $v=Get-Content -LiteralPath "$dir/verdict.json" -Raw|ConvertFrom-Json -AsHashtable -Depth 90
    if (![IO.File]::Exists("$dir/stop") -or $a.armed -isnot [bool] -or $a.armed -or
        $v.plugin -notmatch '\A[a-f0-9]{64}\z' -or $v.revision -cnotmatch '\A[a-f0-9]{40}\z' -or
        $v.revision -cne [IO.File]::ReadAllText("$dir/revision.txt").Trim() -or
        $v.exitCodes.Count -ne 2 -or $v.exitCodes.Host -isnot [long] -or $v.exitCodes.Host -ne 0 -or
        $v.exitCodes.Guest -isnot [long] -or $v.exitCodes.Guest -ne 0) {throw 'Use a stopped, verified pair.'}
    Assert-CrewPair $v $v.revision $v.plugin
    $left=Read-CrewMixer "$dir/Host.rescue.ndjson" $id 'Host'
    $right=Read-CrewMixer "$dir/Guest.rescue.ndjson" $id 'Guest'
    $result=Measure-CrewMixer $left $right
    $result.scope='active game channels'
    $result.game=$v.gameBuild
    $result.plugin=$v.plugin
    $result|ConvertTo-Json -Compress
}
