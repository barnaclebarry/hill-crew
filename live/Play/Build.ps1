#Requires -Version 7.2
param([Parameter(Mandatory)][string]$OutDir)
$ErrorActionPreference='Stop'
& "$PSScriptRoot/../Probe/Build-Environment.ps1" {
    $argsList = @('-c','Release','--nologo','--configfile',"$root/NuGet.Config",'-p:UseSharedCompilation=false',
        "-p:BaseIntermediateOutputPath=$OutDir/obj/",'-o',"$OutDir/bin")
    & $sdk build "$root/live/Play/HillCrew.Play.csproj" @argsList
    if ($LASTEXITCODE) { throw 'Cannot build the two practice windows.' }
}
