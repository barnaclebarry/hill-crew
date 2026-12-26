#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$destination = Join-Path $repo 'artifacts/panes'
$project = Join-Path $PSScriptRoot 'tests/Pane.Tests.csproj'
& (Join-Path $repo 'live/Probe/Build-Environment.ps1') {
    & $sdk build $project --nologo -c Release --configfile (Join-Path $repo 'NuGet.Config') `
        -p:UseSharedCompilation=false "-p:BaseIntermediateOutputPath=$destination/obj/" -o "$destination/bin"
    if ($LASTEXITCODE) { throw 'Pane tests failed to compile.' }
    & $sdk "$destination/bin/Pane.Tests.dll"
    if ($LASTEXITCODE) { throw 'Pane tests failed.' }
}
