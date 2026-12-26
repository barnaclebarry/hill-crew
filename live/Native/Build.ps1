#Requires -Version 7.2
[CmdletBinding()]
param([switch]$Scripted)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Bundle.ps1')
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$revision = Get-LabBundleRevision $root
$base = Join-Path $root 'artifacts/live/native'
$id = [guid]::NewGuid().ToString('N')
$directory = Get-LabRun $base $id
if (Test-Path -LiteralPath $directory) { throw 'Native build directory already exists.' }
[void][IO.Directory]::CreateDirectory($directory)
$files = Get-LabBundleFiles $directory ([bool]$Scripted)
$production = $files['HillCrew.dll']

# Every project has a distinct output and intermediate tree inside this generation.
& (Join-Path $root 'live/Probe/Build-Environment.ps1') {
    $project = Join-Path $root 'tools/Plugin/HillCrew.Plugin.csproj'
    & $sdk build $project -c Release --nologo --configfile (Join-Path $root 'NuGet.Config') `
        -p:UseSharedCompilation=false "-p:LoaderDir=$loader" "-p:BaseIntermediateOutputPath=$directory/obj/" `
        -o (Join-Path $directory 'plugin')
    if ($LASTEXITCODE) { throw 'Native production plugin build failed.' }
}
Assert-LabBundleFile $production
$pluginHash = Get-LabSha $production
& (Join-Path $root 'tools/Build-LiveProbe.ps1') -PluginPath $production -OutDir (Join-Path $directory 'probe')
if ($Scripted) {
    & (Join-Path $root 'live/Solo/Build.ps1') -PluginPath $production -OutDir (Join-Path $directory 'solo')
}
foreach ($name in $files.Keys) {
    Assert-LabBundleFile $files[$name]
    if ([Reflection.AssemblyName]::GetAssemblyName($files[$name]).Name -cne [IO.Path]::GetFileNameWithoutExtension($name)) {
        throw 'Unexpected native test assembly identity.'
    }
}
if ((Get-LabSha $production) -cne $pluginHash -or (Get-LabBundleRevision $root) -cne $revision) {
    throw 'Plugin or checkout changed while compiling the bundle.'
}
$pin = Publish-LabBundle $base $id $revision ([bool]$Scripted)
[pscustomobject]@{ revision=$revision; build=$id; scripted=[bool]$Scripted; manifestSha256=$pin } | ConvertTo-Json -Compress
