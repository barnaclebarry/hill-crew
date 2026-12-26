#Requires -Version 7.2
# Compare a validated release archive with the fresh, independent lab result.
function Assert-CrewTrial($Trial,[int]$Count) {
    Set-StrictMode -Version Latest
    if ($Trial.Status -cne 'PASS' -or $Trial.Problem -or $Trial.Missing.Count -or $Trial.Failed.Count -or
        $Trial.Events -ne $Count -or $Trial.Passed.Count -ne $Count -or
        @($Trial.Passed | Sort-Object -Unique).Count -ne $Count) { throw 'Incomplete lab checks.' }
}

# Accept only the complete exercise on the same production binary. An initial
# connection, focus-only check or saved comparison earns no route credit.
function Assert-CrewFieldResult($Field,$Revision,$FixtureHash) {
    Set-StrictMode -Version Latest
    if ($Field.status -cne 'PASS' -or $Field.revision -cne $Revision -or $Field.plugin -ine $FixtureHash -or
        $Field.area -cne 'R1A1_Valley' -or $Field.dynamicBodies -ne 2 -or $Field.savesAndMods -cne 'unchanged' -or
        $Field.cloudCacheChanges -ne 0 -or $Field.screenSettingsRestored -lt 1) { throw 'Field run or cleanup mismatch.' }
    $route=$Field.route
    foreach ($flag in $Field.loopback,$Field.crew,$Field.input,$route.approvedPassenger,
             $route.passengerCannotDrive,$route.hookPickupCancel,$route.returnHome) {
        if ($flag -isnot [bool] -or !$flag) { throw 'Missing field checkpoint.' }
    }
    if ($route.status -cne 'PASS' -or $route.area -cne $Field.area -or $route.dynamicBodies -ne 2 -or
        $route.online -cne 'UNRUN' -or $route.loadedWinch -cne 'UNRUN' -or
        $route.walkM -lt 1 -or $route.maxGapM -gt 1.5 -or $route.maxGapM -lt 0) { throw 'Incomplete field route.' }
    foreach ($drive in $route.rideM,$route.guestDriveM) {
        foreach ($value in $drive.Host,$drive.Guest) {
            if ($value -isnot [ValueType] -or $value -is [bool] -or ![double]::IsFinite($value) -or
                $value -lt 2) { throw 'Missing corroborated vehicle motion.' }
        }
    }
}

function Get-CrewCandidateResult($Revision,$Build,$Lab,$FixtureHash,[switch]$Duo) {
    Set-StrictMode -Version Latest
    if ($Revision -cnotmatch '\A[0-9a-f]{40}\z' -or $Build.sourceRevision -cne $Revision) {
        throw 'Release revision changed.'
    }
    if ($Build.pluginSHA256 -isnot [string] -or $Build.pluginSHA256 -notmatch '\A[0-9a-f]{64}\z' -or
        $Lab.files.'HillCrew.dll' -isnot [string] -or
        $Build.pluginSHA256 -ine $FixtureHash -or $Lab.files.'HillCrew.dll' -ine $FixtureHash) {
        throw 'Release and lab plugin hashes differ.'
    }
    $players = if ($Duo) { 2 } else { 1 }
    $reportCount = if ($Duo) { 5 } else { 2 }
    if ($Build.offlineAssertions -le 0 -or $Lab.state -cne 'PASS' -or $Lab.reason -cne 'complete' -or $Lab.evidence.Count -ne $reportCount -or
        $Lab.build -cne $Build.targetSteamBuild -or $Lab.signedIn -cne 'UNRUN' -or $Lab.twoPC -cne 'UNRUN') {
        throw 'Incomplete cached lab result.'
    }
    $expected = [ordered]@{Boot=3; Engine=26}
    foreach ($player in 1..$players) {
        foreach ($suite in $expected.Keys) {
            $reports = @($Lab.evidence | Where-Object {
                $_.Suite -ceq $suite -and (!$Duo -or $_.Player -eq $player)
            })
            if ($reports.Count -ne 1 -or $reports[0].Status -cne 'PASS' -or $reports[0].Problem -or
                $reports[0].Trials.Count -ne 1) { throw "Missing or incomplete $suite report." }
            Assert-CrewTrial $reports[0].Trials[0] $expected[$suite]
        }
    }
    $result=[ordered]@{
        status='PASS'; revision=$Revision; pluginSHA256=$Build.pluginSHA256
        offline=$Build.offlineAssertions; players=$players; boot=3*$players; engine=26*$players
        duo='UNRUN'; signedIn='UNRUN'; twoPC='UNRUN'; online='UNRUN'; stockCable='UNRUN'
    }
    if ($Duo) {
        $pairs=@($Lab.evidence | Where-Object Suite -ceq 'Duo')
        if ($pairs.Count -ne 1 -or $Lab.suite -cne 'Duo' -or $Lab.players -ne 2 -or
            $Lab.online -cne 'UNRUN' -or $Lab.stockCable -cne 'UNRUN' -or
            $Lab.files.'HillCrew.DuoTests.dll' -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Missing both local players.' }
        $pair=$pairs[0]
        if ($pair.Status -cne 'PASS' -or $pair.Problem -or $pair.Trials.Count -ne 2 -or
            $pair.Trials[0].Role -cne 'host' -or $pair.Trials[1].Role -cne 'guest' -or
            $pair.PluginSHA256 -ine $FixtureHash -or $pair.Steps -ne 980 -or $pair.Poses -lt 2 -or
            $pair.Packets -le $pair.Poses -or $pair.Dropped -lt 2) { throw 'Incomplete two-player trip.' }
        . (Join-Path $PSScriptRoot '../../live/Duo/Evidence.ps1')
        foreach ($trial in $pair.Trials) {
            Assert-CrewTrial $trial $duoChecks.Count
            if (Compare-Object @($duoChecks.Keys) @($trial.Passed) -CaseSensitive) { throw 'Missing Duo checkpoint.' }
        }
        $result.duo='PASS'
        $result.duoChecks=2*$duoChecks.Count
        $result.steps=$pair.Steps
        $result.packets=$pair.Packets
        $result.poses=$pair.Poses
        $result.dropped=$pair.Dropped
    }
    return [pscustomobject]$result
}
