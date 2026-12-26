#Requires -Version 7.2
$ErrorActionPreference='Stop'
$clock=[Diagnostics.Stopwatch]::StartNew()
& (Join-Path $PSScriptRoot '../Probe/Build-Environment.ps1') {
    $area=Join-Path $root 'artifacts/live/solo-tests'
    New-Item -ItemType Directory -Force -Path $area | Out-Null
    $log=Join-Path $area 'build.log'
    # Synthetic fixtures only. Hosted runners discard local files on exit, so
    # keep the failed assertion and its call site in the failing job's output.
    function Stop-SoloFixture([string]$Stage, [string]$Path) {
        if ([IO.File]::Exists($Path)) { Get-Content -LiteralPath $Path -Tail 12 }
        throw "Solo fixture failed during $Stage."
    }
    $opts=@('-c','Release','--nologo','--configfile',(Join-Path $root 'NuGet.Config'),'-p:UseSharedCompilation=false')
    & $sdk build "$root/tools/Plugin/HillCrew.Plugin.csproj" @opts "-p:LoaderDir=$loader" `
        "-p:BaseIntermediateOutputPath=$area/obj/plugin/" -o "$area/plugin" *> $log
    if ($LASTEXITCODE) { Stop-SoloFixture 'plugin compilation' $log }
    $plugin=Join-Path $area 'plugin/HillCrew.dll'
    $hash=(Get-FileHash -LiteralPath $plugin).Hash
    & "$root/live/Solo/Build.ps1" -PluginPath $plugin -OutDir "$area/solo" *>> $log
    if ($hash -ne (Get-FileHash -LiteralPath $plugin).Hash) { throw 'Production plugin changed.' }
    $payload=@(Get-ChildItem "$area/solo/*.dll")
    if ($payload.Count -ne 1 -or $payload[0].Name -cne 'HillCrew.SoloTest.dll') { throw 'Unexpected solo payload' }
    & $sdk build "$root/tests/Runtime/Runtime.Tests.csproj" @opts `
        "-p:BaseIntermediateOutputPath=$area/obj/runtime/" -o "$area/runtime" *>> $log
    if ($LASTEXITCODE) { Stop-SoloFixture 'runtime compilation' $log }
    & $sdk build "$root/live/Solo/tests/Solo.Tests.csproj" @opts "-p:RuntimePath=$area/runtime/Runtime.Tests.dll" `
        "-p:BaseIntermediateOutputPath=$area/obj/tests/" -o "$area/runner" *>> $log
    if ($LASTEXITCODE) { Stop-SoloFixture 'test compilation' $log }
    if (Select-String -LiteralPath $log -Pattern '(: warning [A-Z]+[0-9]+|^\s*[1-9][0-9]* Warning\(s\))' -Quiet) {
        Stop-SoloFixture 'compiler warnings' $log
    }
    $cases=Join-Path $area ('cases-'+[guid]::NewGuid().ToString('N'))
    & $sdk "$area/runner/Solo.Tests.dll" $cases *> "$area/test.log"
    if ($LASTEXITCODE) { Stop-SoloFixture 'simulated session' "$area/test.log" }
    $result=Get-Content "$area/test.log" -Tail 1
    if ($result -cnotmatch '^PASS [1-9][0-9]* offline SoloTest assertions$') {
        Stop-SoloFixture 'result validation' "$area/test.log"
    }
    "$result in $([math]::Round($clock.Elapsed.TotalSeconds,2)) s"
}
