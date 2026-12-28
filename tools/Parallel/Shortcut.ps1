#Requires -Version 7.2
# Source-only checks for a pinned two-player release. The public installer
# and the deployed shortcut have no dependency on this checkout.
. "$PSScriptRoot/Candidate.ps1"
. "$PSScriptRoot/Compatibility.ps1"
. "$PSScriptRoot/../../live/Local/FieldFiles.ps1"

function Get-ReviewedShortcutGame($Evidence,[string]$Plugin,[string]$SteamBuild) {
    $matchesForBuild=@(Get-CrewCompatibility -PluginSHA256 $Plugin -Evidence $Evidence |
        Where-Object { $_.steamBuild -ceq $SteamBuild -and $_.gameBuild -and 'local-pair' -cin $_.scopes })
    if ($matchesForBuild.Count -ne 1) {
        throw 'This DLL has no reviewed two-client result for the installed game build.'
    }
    $matchesForBuild[0].gameBuild
}

function Assert-ShortcutLaunch($Lines,[string]$Revision,[string]$Plugin,[string]$SteamBuild,[string]$GameBuild) {
    Set-StrictMode -Version Latest
    if (@($Lines).Count -ne 1 -or @($Lines)[0] -isnot [string]) {
        throw 'Expected exactly one closed launch result.'
    }
    $view=ConvertFrom-Json -InputObject @($Lines)[0] -AsHashtable -Depth 32
    if ($view -isnot [Collections.IDictionary] -or
        $view.revision -isnot [string] -or $view.plugin -isnot [string] -or
        $view.gameBuild -isnot [string] -or $view.gameBuild -cne $GameBuild -or
        $view.steamBuild -isnot [string] -or $view.steamBuild -cne $SteamBuild -or
        $view.dynamicBodies -isnot [long] -or $view.cloudCacheChanges -isnot [long]) {
        throw 'Unexpected release or game build on the pinned desktop launch.'
    }
    Assert-CrewPair $view $Revision $Plugin
    Assert-FieldExit $view.exitCodes -Pair
}
