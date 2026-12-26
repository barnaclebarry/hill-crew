#Requires -Version 7.2
# Synthetic results only. This test never calls either candidate task.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Candidate.ps1')
$revision = 'a'*40
$hash = 'b'*64
$build = @{sourceRevision=$revision; pluginSHA256=$hash; targetSteamBuild='27598189'; offlineAssertions=456}
function New-Suite([string]$Name,[int]$Count) {
    $trial = @{Status='PASS'; Events=$Count; Passed=@(1..$Count | ForEach-Object {"check-$_"})
               Missing=@(); Failed=@(); Problem=''}
    @{Suite=$Name; Status='PASS'; Problem=''; Trials=@($trial)}
}
$lab = @{
    state='PASS'; reason='complete'; build='27598189'; signedIn='UNRUN'; twoPC='UNRUN'
    files=@{'HillCrew.dll'=$hash.ToUpperInvariant()}
    evidence=@((New-Suite Boot 3),(New-Suite Engine 26))
}
$result = Get-CrewCandidateResult $revision $build $lab $hash
if ($result.status -cne 'PASS' -or $result.engine -ne 26 -or $result.boot -ne 3 -or
    $result.signedIn -cne 'UNRUN' -or $result.twoPC -cne 'UNRUN') { throw 'Expected a bounded engine pass.' }

$cases = @(
    { $candidate.sourceRevision = 'd'*40 }
    { $candidate.offlineAssertions = 0 }
    { $candidate.pluginSHA256 = 'c'*64 }
    { $fixture = 'd'*64 }
    { $report.files.'HillCrew.dll' = 'e'*64 }
    { $report.files.Remove('HillCrew.dll') }
    { $report.state = 'UNRUN' }
    { $report.reason = 'timeout' }
    { $report.evidence = @($report.evidence[0]) }
    { $report.evidence[1].Suite = 'Boot' }
    { $report.evidence[0].Trials[0].Passed = @('only-one') }
    { $report.evidence[1].Trials[0].Passed = @('duplicate') * 26 }
    { $report.evidence[1].Trials[0].Missing = @('engine-complete') }
    { $report.evidence[1].Trials[0].Failed = @('engine-ready') }
    { $report.evidence[0].Trials[0].Events = 2 }
    { $report.evidence[1].Status = 'FAIL' }
)
foreach ($case in $cases) {
    $candidate = $build.Clone()
    $report = $lab | ConvertTo-Json -Depth 8 | ConvertFrom-Json -AsHashtable
    $fixture = $hash
    . $case
    $refused = $false
    try { Get-CrewCandidateResult $revision $candidate $report $fixture | Out-Null }
    catch { $refused = $true }
    if (!$refused) { throw "Unexpected candidate acceptance for $case" }
}
"PASS $($cases.Count+1) synthetic candidate checks"
