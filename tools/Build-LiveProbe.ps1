#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$PluginPath,
    [string]$OutDir,
    [Parameter(DontShow)][string]$FixtureContract
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$PluginPath) { $PluginPath = Join-Path $root 'tools/Plugin/bin/Release/net6.0/HillCrew.dll' }
if (!$OutDir) { $OutDir = Join-Path $root 'artifacts/live/probe' }
if (!(Test-Path -LiteralPath $PluginPath -PathType Leaf)) {
    throw 'Missing HillCrew.dll. Build with ./Build.ps1 -Mode Plugin or specify -PluginPath.'
}
$PluginPath = (Resolve-Path -LiteralPath $PluginPath).Path
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$plugin = [Reflection.AssemblyName]::GetAssemblyName($PluginPath)
if ($plugin.Name -cne 'HillCrew') { throw 'Expected the production HillCrew.dll.' }
$contract = Join-Path $root 'live/Contract/ILiveCheck.cs'
if (!(Test-Path -LiteralPath $contract -PathType Leaf)) {
    if (!$FixtureContract) { throw 'Missing live/Contract/ILiveCheck.cs. Test.ps1 can use the standalone fixture.' }
    $FixtureContract = (Resolve-Path -LiteralPath $FixtureContract).Path
} elseif ($FixtureContract) { throw 'A fixture cannot replace the live contract.' }
& (Join-Path $root 'live/Probe/Build-Environment.ps1') {
    $project = Join-Path $root 'live/Probe/HillCrew.LiveProbe.csproj'
    $obj = Join-Path $out 'obj/'
    & $sdk build $project -c Release --nologo --configfile (Join-Path $root NuGet.Config) -o $out `
        -p:UseSharedCompilation=false "-p:BaseIntermediateOutputPath=$obj" "-p:LoaderDir=$loader" `
        "-p:PluginPath=$PluginPath" "-p:PluginVersion=$($plugin.Version)" "-p:FixtureContract=$FixtureContract"
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath (Join-Path $out 'HillCrew.LiveProbe.dll') -PathType Leaf)) {
        throw 'Probe build failed.'
    }
}
