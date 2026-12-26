#Requires -Version 7.2
$ErrorActionPreference='Stop'
$clock=[Diagnostics.Stopwatch]::StartNew()
& (Join-Path $PSScriptRoot '../Probe/Build-Environment.ps1') {
    $area=Join-Path $root 'artifacts/live/solo-tests'
    New-Item -ItemType Directory -Force -Path $area | Out-Null
    $log=Join-Path $area 'build.log'
    $opts=@('-c','Release','--nologo','--configfile',(Join-Path $root 'NuGet.Config'),'-p:UseSharedCompilation=false')
    & $sdk build "$root/tools/Plugin/HillCrew.Plugin.csproj" @opts "-p:LoaderDir=$loader" `
        "-p:BaseIntermediateOutputPath=$area/obj/plugin/" -o "$area/plugin" *> $log
    if ($LASTEXITCODE) { throw "Production build failed, see $log" }
    $plugin=Join-Path $area 'plugin/HillCrew.dll'
    $hash=(Get-FileHash -LiteralPath $plugin).Hash
    & "$root/live/Solo/Build.ps1" -PluginPath $plugin -OutDir "$area/solo" *>> $log
    if ($hash -ne (Get-FileHash -LiteralPath $plugin).Hash) { throw 'Production plugin changed.' }
    $payload=@(Get-ChildItem "$area/solo/*.dll")
    if ($payload.Count -ne 1 -or $payload[0].Name -cne 'HillCrew.SoloTest.dll') { throw 'Unexpected solo payload' }
    & $sdk build "$root/tests/Runtime/Runtime.Tests.csproj" @opts `
        "-p:BaseIntermediateOutputPath=$area/obj/runtime/" -o "$area/runtime" *>> $log
    if ($LASTEXITCODE) { throw "Runtime doubles failed, see $log" }
    & $sdk build "$root/live/Solo/tests/Solo.Tests.csproj" @opts "-p:RuntimePath=$area/runtime/Runtime.Tests.dll" `
        "-p:BaseIntermediateOutputPath=$area/obj/tests/" -o "$area/runner" *>> $log
    if ($LASTEXITCODE) { throw "Solo tests failed to compile, see $log" }
    $cases=Join-Path $area ('cases-'+[guid]::NewGuid().ToString('N'))
    & $sdk "$area/runner/Solo.Tests.dll" $cases *> "$area/test.log"
    if ($LASTEXITCODE) { throw "Solo tests failed, see $area/test.log" }
    "$((Get-Content "$area/test.log" -Tail 1)) in $([math]::Round($clock.Elapsed.TotalSeconds,2)) s"
}
