#Requires -Version 7.2
[CmdletBinding()]
param([string]$PluginPath,[string]$OutDir)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (!$PluginPath) { $PluginPath=Join-Path $root 'tools/Plugin/bin/Release/net6.0/HillCrew.dll' }
if (!$OutDir) { $OutDir=Join-Path $root 'artifacts/live/solo' }
$soloOutput=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$PluginPath=(Resolve-Path -LiteralPath $PluginPath).Path
if ([Reflection.AssemblyName]::GetAssemblyName($PluginPath).Name -cne 'HillCrew') { throw 'Expected production HillCrew.dll.' }
& (Join-Path $root 'live/Probe/Build-Environment.ps1') {
    $project=Join-Path $root 'live/Solo/HillCrew.SoloTest.csproj'
    $dir=$soloOutput
    & $sdk build $project -c Release -o $dir --nologo --configfile (Join-Path $root 'NuGet.Config') `
        "-p:LoaderDir=$loader" "-p:PluginPath=$PluginPath" "-p:BaseIntermediateOutputPath=$dir/obj/" -p:UseSharedCompilation=false
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$dir/HillCrew.SoloTest.dll")) { throw 'Solo test build failed.' }
}
