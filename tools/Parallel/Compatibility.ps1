#Requires -Version 7.2
# The public inputs are small, reviewed summaries. Field logs stay on the
# signed-in test PC. A squash can change the revision without changing the DLL.
function Get-CrewCompatibility {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$PluginSHA256,
        [AllowEmptyCollection()][object[]]$Evidence=@()
    )
    $catalog=@{}
    foreach ($entry in $Evidence) {
        if ($null -eq $entry -or $entry.status -isnot [string] -or $entry.status -cne 'PASS' -or
            $entry.pluginSHA256 -isnot [string] -or $entry.pluginSHA256 -ine $PluginSHA256) { continue }
        if ($entry.revision -isnot [string] -or
            $entry.revision -notmatch '\A[0-9a-f]{40}\z' -or $entry.scope -isnot [string] -or
            $entry.scope -cnotin 'local-pair','solo','unity-lab','two-pc' -or
            $entry.steamBuild -isnot [string] -or $entry.steamBuild -cnotmatch '\A[1-9][0-9]{0,14}\z' -or
            ($null -ne $entry.gameBuild -and ($entry.gameBuild -isnot [string] -or
                ($entry.gameBuild.Length -and $entry.gameBuild -cnotmatch '\A[a-zA-Z0-9][a-zA-Z0-9_.+-]{0,63}\z')))) {
            throw 'Invalid compatibility evidence for this player DLL.'
        }
        $id=$entry.steamBuild
        if (!$catalog.ContainsKey($id)) {
            $catalog[$id]=[ordered]@{ gameBuild=''; steamBuild=$id; platform='Windows x64'; scopes=@() }
        }
        $row=$catalog[$id]
        if ($entry.gameBuild) {
            if ($row.gameBuild -and $row.gameBuild -cne $entry.gameBuild) {
                throw 'Conflicting game versions for a single Steam build.'
            }
            $row.gameBuild=$entry.gameBuild
        }
        if ($entry.scope -cnotin $row.scopes) { $row.scopes+=@($entry.scope) }
    }
    foreach ($key in ($catalog.Keys | Sort-Object { [long]$_ } -Descending)) {
        $item=$catalog[$key]
        $item.scopes=@($item.scopes | Sort-Object)
        [pscustomobject]$item
    }
}

# Only call with the manifest returned by Test-Release.ps1. It validates the
# package DLL against the digest-indexed public records before this selection.
function Test-CrewPackagePair($Manifest) {
    if ($Manifest.targetSteamBuild -isnot [string] -or
        $Manifest.targetSteamBuild -cnotmatch '\A[1-9][0-9]{0,14}\z' -or
        $Manifest.testedGameBuilds -isnot [array]) { return $false }
    $found=@($Manifest.testedGameBuilds | Where-Object {
        $_.steamBuild -is [string] -and $_.steamBuild -ceq $Manifest.targetSteamBuild -and
        $_.platform -ceq 'Windows x64' -and $_.scopes -is [array] -and 'local-pair' -cin $_.scopes
    })
    return ($found.Count -eq 1)
}

function Format-CrewCompatibility {
    [CmdletBinding()]
    param([AllowEmptyCollection()][object[]]$Tested=@())
    $labels=@{
        'local-pair'='Two local game clients passed.'
        'solo'='Single-player game testing passed.'
        'unity-lab'='Isolated Unity lab passed.'
        'two-pc'='Separate-PC Steam multiplayer passed.'
    }
    if (!$Tested.Count) { return '**Live game testing pending.**' }
    $notes=foreach ($test in $Tested) {
        $game=if ($test.gameBuild) { ('`{0}`' -f $test.gameBuild) } else { '(game label unavailable)' }
        $scope=@(foreach ($key in $test.scopes) { $labels[$key] })
        if ('two-pc' -cnotin $test.scopes) { $scope+='Separate-PC Steam multiplayer remains unverified.' }
        if ('unity-lab' -in $test.scopes -and $test.scopes.Count -eq 1) {
            $scope+='Live game testing pending.'
        }
        $heading='**Tested with Over the Hill {0}** · Steam build `{1}` · {2}' -f $game,$test.steamBuild,$test.platform
        $heading+"`n`n"+($scope -join ' ')
    }
    return ($notes -join "`n`n")
}

function Read-CrewCompatibilityFile([string]$Root,[string]$PluginSHA256) {
    $source=Join-Path $Root 'sprint/tested-builds.json'
    if (![IO.File]::Exists($source)) { return }
    $evidence=[IO.File]::ReadAllText($source) | ConvertFrom-Json -NoEnumerate
    if ($evidence -isnot [array]) { throw 'Expected a list of reviewed game test records.' }
    Get-CrewCompatibility -PluginSHA256 $PluginSHA256 -Evidence $evidence
}

function Get-CrewReleaseRoutes {
    'Field'
    'Climb-Host'
    foreach ($kind in 'TowE','TowQ','Traverse','Controls-Full','Controls-Picker','Drive','Anchor','Repair') {
        foreach ($driver in 'Host','Guest') { "$kind-$driver" }
    }
}

function New-CrewTestedBuild {
    # Called after all route-specific assertions and identity checks, including
    # on resumed proofs. Reject mixed game builds across the entire matrix.
    param([Parameter(Mandatory)]$Build,[Parameter(Mandatory)][object[]]$Reports,
          [Parameter(Mandatory)][int]$Expected)
    if (!$Expected -or $Reports.Count -ne $Expected) { throw 'Incomplete field matrix.' }
    $version=$null
    foreach ($report in $Reports) {
        if ($report.status -isnot [string] -or $report.status -cne 'PASS' -or
            $report.revision -isnot [string] -or $report.revision -cne $Build.sourceRevision -or
            $report.plugin -isnot [string] -or $report.plugin -ine $Build.pluginSHA256 -or
            $report.steamBuild -isnot [string] -or $report.steamBuild -cne $Build.targetSteamBuild -or
            $report.gameBuild -isnot [string] -or ($null -ne $version -and $report.gameBuild -cne $version)) {
            throw 'Game build changed or was not measured for all field runs.'
        }
        $version=$report.gameBuild
    }
    $summary=[ordered]@{
        status='PASS'; pluginSHA256=$Build.pluginSHA256; revision=$Build.sourceRevision
        steamBuild=$Build.targetSteamBuild; gameBuild=$version; scope='local-pair'
    }
    $null=Get-CrewCompatibility -PluginSHA256 $Build.pluginSHA256 -Evidence @($summary)
    return $summary
}
