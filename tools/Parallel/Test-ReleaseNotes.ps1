#Requires -Version 7.2
# Offline compatibility notes. Only the first example describes a real release.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Compatibility.ps1')
$plugin = '933f5a80c83ce202f556eca13254a6a879b2860d6374cc359fcf6883acc3b9df'
$published = @{
    pluginSHA256=$plugin.ToUpperInvariant(); revision='9ab2889173579ea2fb632f6d4fc48d6f9c6b8cd1'
    gameBuild='26.12.22_4754739'; steamBuild='27598189'; scope='local-pair'; status='PASS'
}

function Get-Note([object[]]$Rows, [string]$Digest=$plugin) {
    $tested = @(Get-CrewCompatibility -PluginSHA256 $Digest -Evidence $Rows)
    Format-CrewCompatibility -Tested $tested
}
function Assert-Note([bool]$Match, [string]$Name) {
    if (!$Match) { throw "Compatibility note mismatch for $Name." }
    Write-Output "PASS $Name"
}
function Assert-Rejected([hashtable]$Bad, [string]$Name) {
    $rejected=$false
    try { $null = Get-Note @($published,$Bad) }
    catch { $rejected=$true }
    Assert-Note $rejected $Name
}

$meta=@{targetSteamBuild=$published.steamBuild;recorded=@{samePlugin=$false}}
$meta.testedGameBuilds=@(Get-CrewCompatibility -PluginSHA256 $plugin -Evidence @($published))
Assert-Note (Test-CrewPackagePair $meta) 'reviewed signed-in pair independent of old replay digest'
$meta.recorded.samePlugin=$true
foreach ($scope in 'solo','unity-lab','two-pc') {
    $other=$published.Clone()
    $other.scope=$scope
    $meta.testedGameBuilds=@(Get-CrewCompatibility -PluginSHA256 $plugin -Evidence @($other))
    Assert-Note (!(Test-CrewPackagePair $meta)) "a $scope check and matching replay do not establish a local pair"
}
$meta.testedGameBuilds=@(Get-CrewCompatibility -PluginSHA256 ('d'*64) -Evidence @($published))
Assert-Note (!(Test-CrewPackagePair $meta)) 'reviewed pair excludes a changed DLL'
$meta.testedGameBuilds=@(Get-CrewCompatibility -PluginSHA256 $plugin -Evidence @($published))
$meta.targetSteamBuild='27598190'
Assert-Note (!(Test-CrewPackagePair $meta)) 'reviewed pair excludes a changed Steam build'

$heading = '**Tested with Over the Hill `26.12.22_4754739`** · Steam build `27598189` · Windows x64'
$limit = 'Separate-PC Steam multiplayer remains unverified.'
$local = "Two local game clients passed. $limit"
$sample = "$heading`n`n$local"
$pending = '**Live game testing pending.**'
Assert-Note ((Get-Note @($published)) -ceq $sample) '0.5.0 build 51.1 exact compatibility body'
Assert-Note ((Get-Note @()) -ceq $pending) 'offline-only prerelease'
Assert-Note ((Get-Note @($published) ('d'*64)) -ceq $pending) 'same version packaged with another DLL'
foreach ($status in @('FAIL','PENDING','UNRUN','pass',$null)) {
    $bad=$published.Clone()
    $bad.status=$status
    Assert-Note ((Get-Note @($bad)) -ceq $pending) "no verified result for status [$status]"
}
$next=$published.Clone()
$next.steamBuild='30000000'
$next.gameBuild='27.01.04_5000011'
$newHeading='**Tested with Over the Hill `27.01.04_5000011`** · Steam build `30000000` · Windows x64'
$updated="$newHeading`n`n$local"
Assert-Note ((Get-Note @($next)) -ceq $updated) 'only game and Steam build updated'
Assert-Note ((Get-Note @($published,$next,$published,$next)) -ceq "$updated`n`n$sample") 'deduplicated newest first'
$failed=$next.Clone()
$failed.status='FAIL'
Assert-Note ((Get-Note @($published,$failed)) -ceq $sample) 'failed newer build adds no support claim'

$guest=$published.Clone()
$guest.gameBuild=$next.gameBuild
Assert-Rejected $guest 'Host and Guest disagree on the same Steam build'
$guest.gameBuild=''
Assert-Note ((Get-Note @($guest)) -ceq $sample.Replace('`26.12.22_4754739`','(game label unavailable)')) 'captured Steam ID alone'
Assert-Note ((Get-Note @($guest,$published)) -ceq $sample) 'missing duplicate label cannot erase a known one'
foreach ($change in @(
    @{revision='invalid'}, @{scope='offline'}, @{gameBuild="game`n# invalid note"},
    @{steamBuild=27598189}, @{steamBuild='0'}, @{steamBuild='27598189-beta'}
)) {
    $bad=$published.Clone()
    $field=@($change.Keys)[0]
    $bad[$field]=$change[$field]
    Assert-Rejected $bad "malformed $field"
}
$solo=$published.Clone()
$solo.scope='solo'
Assert-Note ((Get-Note @($solo)) -ceq "$heading`n`nSingle-player game testing passed. $limit") 'solo scope'
$lab=$published.Clone()
$lab.scope='unity-lab'
Assert-Note ((Get-Note @($lab)) -ceq "$heading`n`nIsolated Unity lab passed. $limit Live game testing pending.") 'lab alone remains pending'
$remote=$next.Clone()
$remote.scope='two-pc'
$two="$newHeading`n`nSeparate-PC Steam multiplayer passed."
Assert-Note ((Get-Note @($published,$remote)) -ceq "$two`n`n$sample") 'separate PCs verified on one build only'
$combo = @(Get-CrewCompatibility -PluginSHA256 $plugin -Evidence @($published,$lab,$published,$solo))
Assert-Note ($combo.Count -eq 1 -and ($combo[0].scopes -join ',') -ceq 'local-pair,solo,unity-lab') 'multiple tested modes retained once'
$note = Format-CrewCompatibility -Tested $combo
Assert-Note ($note.Contains($limit) -and !$note.Contains('pending') -and !$note.Contains('multiplayer passed')) 'paired pass and lab remain distinct'
$bad=$published.Clone()
$bad.status=@()
Assert-Note ((Get-Note @($bad)) -ceq $pending) 'an empty status array is not a pass'
$bad.status=@('PASS')
Assert-Note ((Get-Note @($bad)) -ceq $pending) 'a list of statuses is not a scalar pass'
