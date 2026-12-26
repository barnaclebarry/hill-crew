#Requires -Version 7.2
# Run the same cooperative route in two managed processes, with synthetic
# engine services. This script never starts a player or consumes live logs.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot ('../../artifacts/live/duo-tests/'+[guid]::NewGuid().ToString('N'))
$dir=[IO.Path]::GetFullPath($dir)
[void][IO.Directory]::CreateDirectory($dir)
$assemblyRoot=Join-Path $dir 'build'
& "$PSScriptRoot/../Engine/Build.ps1" -OutDir $assemblyRoot -Duo
$name=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $assemblyRoot 'HillCrew.DuoTests.dll'))
if ($name.Name -cne 'HillCrew.DuoTests') { throw 'Missing isolated Duo assembly.' }
. (Join-Path $PSScriptRoot 'Evidence.ps1')

& "$PSScriptRoot/../Probe/Build-Environment.ps1" {
    $argsList = @('-c','Release','--nologo','--configfile',"$root/NuGet.Config",'-p:UseSharedCompilation=false',
        "-p:PluginPath=$assemblyRoot/plugin/HillCrew.dll","-p:BaseIntermediateOutputPath=$dir/obj/",'-o',"$dir/bin")
    & $sdk build "$root/live/Duo/tests/Duo.Tests.csproj" @argsList
    if ($LASTEXITCODE) { throw 'Duo managed build failed.' }
    $result = & $sdk "$dir/bin/Duo.Tests.dll"
    if ($LASTEXITCODE) { throw 'Duo managed tests failed.' }
    $actual = @($result | Where-Object { $_ -cmatch '^ROUTE ' })
    $expected = foreach ($key in $duoChecks.Keys) {
        if ($key -cmatch '^d[12]-') { "$key=$($duoChecks[$key])" }
    }
    if ($actual.Count -ne 1 -or $actual[0] -cne ('ROUTE '+($expected -join ' '))) { throw 'Route differs from the live contract.' }
    $result | Where-Object { $_ -cmatch '^PASS ' }
}
& "$PSScriptRoot/Test-Evidence.ps1" -Directory $dir
# Compile the interactive WPF client without launching any windows or games in CI.
& "$PSScriptRoot/../Play/Build.ps1" -OutDir "$dir/viewer"
if (!(Test-Path -LiteralPath "$dir/viewer/bin/HillCrew.Play.dll")) { throw 'Missing interactive client.' }
"PASS 980 simulated Duo steps on two managed processes and both driver assignments"
