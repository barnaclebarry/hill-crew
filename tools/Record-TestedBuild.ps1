#Requires -Version 7.2
<#
.SYNOPSIS
Review a completed two-client candidate and append its public build summary.
.DESCRIPTION
Accept only the full signed-in baseline. The build machine can be on another
worktree of the same checkout. No game logs, user names or local paths are
copied. The publisher checks the final DLL digest again after merge.
#>
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Parallel/Compatibility.ps1"
. "$PSScriptRoot/Parallel/Candidate.ps1"
. "$PSScriptRoot/Parallel/Together.ps1"
. "$PSScriptRoot/../live/Local/FieldFiles.ps1"
$root=Split-Path -Parent $PSScriptRoot
$directory=(Resolve-Path -LiteralPath $Directory).Path
$summary=Get-Content -LiteralPath "$directory/tested-build.json" -Raw|ConvertFrom-Json -AsHashtable
$logs=@('Field','Climb-Host')
foreach ($kind in 'TowE','TowQ','Traverse','Controls-Full','Controls-Picker','Drive','Anchor') {
    foreach ($driver in 'Host','Guest') { $logs+="$kind-$driver" }
}
$logs+=@('Repair-Host','Repair-Guest')
$reports=foreach ($route in $logs) {
    $last=Get-Content -LiteralPath "$directory/$route.log" -Tail 1
    $r=$last|ConvertFrom-Json -AsHashtable -Depth 80
    Assert-FieldExit $r.exitCodes -Pair
    if ($r.loopback -ne $true -or $r.savesAndMods -cne 'unchanged' -or $r.cloudCacheChanges -ne 0 -or
        $r.screenSettingsVerified -ne $true -or $r.seconds -le 0) { throw "Incomplete local checks for $route." }
    if ($route -cmatch '^(Repair|Controls-Full)-(Host|Guest)$') {
        $repair=$Matches[1] -ceq 'Repair'
        $driver=$Matches[2]
        $null=Get-CrewWorkProof $r $summary.revision $summary.pluginSHA256 $driver -Repair:$repair
    }
    $r
}
$build=@{sourceRevision=$summary.revision;pluginSHA256=$summary.pluginSHA256;targetSteamBuild=$summary.steamBuild}
$checked=New-CrewTestedBuild -Build $build -Reports $reports -Expected 18
if ($summary.Count -ne $checked.Count) { throw 'Unexpected private attributes.' }
foreach ($field in $checked.Keys) {
    if ($summary[$field] -cne $checked[$field]) { throw "Mismatched $field." }
}
$source=git -C $root rev-parse --verify "$($checked.revision)^{commit}"
if ($LASTEXITCODE -or $source -cne $checked.revision) { throw 'Missing local test revision.' }
git -C $root diff --quiet $source -- src tools/Plugin HillCrew.csproj config
if ($LASTEXITCODE) { throw 'The source or default controls changed after testing.' }
$file=Join-Path $root 'sprint/tested-builds.json'
$all=@(Get-Content -LiteralPath $file -Raw|ConvertFrom-Json -AsHashtable)
$prior=@(Get-CrewCompatibility -PluginSHA256 $checked.pluginSHA256 -Evidence $all)
if ($prior|Where-Object { $_.steamBuild -ceq $checked.steamBuild -and $_.gameBuild -ceq $checked.gameBuild -and
        $checked.scope -cin $_.scopes }) {
    Write-Output 'Already recorded for this DLL.'
    return
}
$all+=$checked
$null=Get-CrewCompatibility -PluginSHA256 $checked.pluginSHA256 -Evidence $all
if ($PSCmdlet.ShouldProcess('sprint/tested-builds.json',"Append $($checked.gameBuild) ($($checked.scope))")) {
    [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject $all -Depth 4).Replace("`r`n","`n")+"`n")
}
$checked
