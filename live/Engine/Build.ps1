#Requires -Version 7.2
[CmdletBinding()]
param([string]$PluginPath,[string]$OutDir,[switch]$Duo)
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot '../Probe/Build-Environment.ps1') {
    if (!$OutDir) { $OutDir=Join-Path $root 'artifacts/live/engine' }
    $obj=Join-Path $OutDir 'obj'
    $options=@('-c','Release','--nologo','--configfile',(Join-Path $root 'NuGet.Config'),'-p:UseSharedCompilation=false',"-p:LoaderDir=$loader")
    if (!$PluginPath) {
        $PluginPath=Join-Path $OutDir 'plugin/HillCrew.dll'
        & $sdk build "$root/tools/Plugin/HillCrew.Plugin.csproj" @options "-p:BaseIntermediateOutputPath=$obj/plugin/" -o "$OutDir/plugin"
        if ($LASTEXITCODE) { throw 'Production plugin compile failed.' }
    }
    $plugin=(Resolve-Path -LiteralPath $PluginPath).Path
    $project=Join-Path $root 'live/Engine/HillCrew.EngineTests.csproj'
    # Run-Cabin.ps1 requests the isolated four-seat and truck-bed course.
    # Apply the symbol to this test assembly only, never to the plugin or Duo.
    if (!$Duo -and $env:HILLCREW_CABIN_LAB -ceq '1') { $options+='-p:DefineConstants=HILLCREW_CABIN_LAB' }
    & $sdk build $project @options "-p:BaseIntermediateOutputPath=$obj/cases/" "-p:PluginPath=$plugin" -o $OutDir
    if ($LASTEXITCODE -or ![IO.File]::Exists((Join-Path $OutDir 'HillCrew.EngineTests.dll'))) { throw 'Engine fixture compile failed.' }
    if ($Duo) {
        $project=Join-Path $root 'live/Duo/HillCrew.DuoTests.csproj'
        & $sdk build $project @options "-p:BaseIntermediateOutputPath=$obj/duo/" "-p:PluginPath=$plugin" -o $OutDir
        if ($LASTEXITCODE -or ![IO.File]::Exists((Join-Path $OutDir 'HillCrew.DuoTests.dll'))) { throw 'Duo fixture compile failed.' }
    }
}
