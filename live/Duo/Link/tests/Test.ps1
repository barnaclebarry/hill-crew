#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot '../../../Probe/Build-Environment.ps1') {
    $area = Join-Path $root 'artifacts/live/duo-link'
    & $sdk build "$root/live/Duo/Link/tests/Link.Tests.csproj" -c Release --nologo --configfile "$root/NuGet.Config" `
        -p:UseSharedCompilation=false "-p:BaseIntermediateOutputPath=$area/obj/" -o "$area/bin"
    if ($LASTEXITCODE) { throw 'Duo link test build failed' }
    & $sdk "$area/bin/Link.Tests.dll"
    if ($LASTEXITCODE) { throw 'Duo link test failed' }
}
