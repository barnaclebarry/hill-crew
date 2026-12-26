#Requires -Version 7.2
# Compare a validated release archive with the fresh, independent lab result.
function Get-CrewCandidateResult($Revision,$Build,$Lab,$FixtureHash) {
    Set-StrictMode -Version Latest
    if ($Revision -cnotmatch '\A[0-9a-f]{40}\z' -or $Build.sourceRevision -cne $Revision) {
        throw 'Release revision changed.'
    }
    if ($Build.pluginSHA256 -isnot [string] -or $Build.pluginSHA256 -notmatch '\A[0-9a-f]{64}\z' -or
        $Lab.files.'HillCrew.dll' -isnot [string] -or
        $Build.pluginSHA256 -ine $FixtureHash -or $Lab.files.'HillCrew.dll' -ine $FixtureHash) {
        throw 'Release and lab plugin hashes differ.'
    }
    if ($Build.offlineAssertions -le 0 -or $Lab.state -cne 'PASS' -or $Lab.reason -cne 'complete' -or $Lab.evidence.Count -ne 2 -or
        $Lab.build -cne $Build.targetSteamBuild -or $Lab.signedIn -cne 'UNRUN' -or $Lab.twoPC -cne 'UNRUN') {
        throw 'Incomplete cached lab result.'
    }
    $expected = [ordered]@{Boot=3; Engine=26}
    foreach ($suite in $expected.Keys) {
        $reports = @($Lab.evidence | Where-Object { $_.Suite -ceq $suite })
        if ($reports.Count -ne 1 -or $reports[0].Status -cne 'PASS' -or $reports[0].Problem -or
            $reports[0].Trials.Count -ne 1) { throw "Missing or incomplete $suite report." }
        $trial = $reports[0].Trials[0]
        if ($trial.Status -cne 'PASS' -or $trial.Problem -or $trial.Missing.Count -or $trial.Failed.Count -or
            $trial.Events -ne $expected[$suite] -or $trial.Passed.Count -ne $expected[$suite] -or
            @($trial.Passed | Sort-Object -Unique).Count -ne $expected[$suite]) {
            throw "Incomplete $suite checks."
        }
    }
    [pscustomobject][ordered]@{
        status='PASS'; revision=$Revision; pluginSHA256=$Build.pluginSHA256
        offline=$Build.offlineAssertions; boot=3; engine=26; signedIn='UNRUN'; twoPC='UNRUN'
    }
}
