#Requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$private=& "$PSScriptRoot/../Lab/Prepare.ps1"
$interop=Join-Path $private 'game/MelonLoader/Il2CppAssemblies'
$ml=Join-Path $private 'game/MelonLoader/net6'
& "$PSScriptRoot/../Probe/Build-Environment.ps1" {
    $out=Join-Path $root 'artifacts/field'
    $obj=Join-Path $out 'obj'
    $flags=@('-c','Release','--nologo','--configfile',"$root/NuGet.Config",'-p:UseSharedCompilation=false')
    & $sdk build "$root/tools/Plugin/HillCrew.Plugin.csproj" @flags "-p:LoaderDir=$loader" "-p:BaseIntermediateOutputPath=$obj/crew/" -o "$out/crew"
    if ($LASTEXITCODE) { throw 'Production mod build failed.' }
    $plugin=Join-Path $out 'crew/HillCrew.dll'
    & $sdk build "$root/live/Local/HillCrew.Local.csproj" @flags "-p:LoaderDir=$ml" "-p:Interop=$interop" "-p:PluginPath=$plugin" "-p:BaseIntermediateOutputPath=$obj/local/" -o "$out/local"
    if ($LASTEXITCODE) { throw 'Local field plugin build failed.' }
}
