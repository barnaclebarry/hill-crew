#Requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$timer = [Diagnostics.Stopwatch]::StartNew()
& (Join-Path $PSScriptRoot 'Build-Environment.ps1') {
    $area = Join-Path $root 'artifacts/live/probe-tests'
    New-Item -ItemType Directory -Force -Path $area | Out-Null
    $diag = Join-Path $area 'build.log'
    $config = Join-Path $root 'NuGet.Config'
    $plugin = Join-Path $area 'plugin/HillCrew.dll'
    $probe = Join-Path $area 'probe/HillCrew.LiveProbe.dll'
    $options = @('-c','Release','--nologo','--configfile',$config,'-p:UseSharedCompilation=false')
    & $sdk build (Join-Path $root 'tools/Plugin/HillCrew.Plugin.csproj') @options "-p:LoaderDir=$loader" `
        "-p:BaseIntermediateOutputPath=$area/obj/plugin/" -o (Split-Path -Parent $plugin) *> $diag
    if ($LASTEXITCODE) { throw "Production plugin compilation failed. See $diag" }

    $build = @{PluginPath=$plugin; OutDir=(Split-Path -Parent $probe)}
    if (!(Test-Path -LiteralPath (Join-Path $root 'live/Contract/ILiveCheck.cs'))) {
        # An independent worktree can exercise the exact interface before A's merge.
        $build.FixtureContract = Join-Path $area 'ILiveCheck.cs'
        @'
using System;
using HillCrew.Host;
using HillCrew.V1;
namespace HillCrew.Lab;
public interface ILiveCheck : IDisposable
{
    void Bind(GameSession session, ICrew bus, Action<string, bool, string> report);
    void Tick(long nowMs);
}
'@ | Set-Content -LiteralPath $build.FixtureContract -Encoding utf8NoBOM
    }
    $hash = (Get-FileHash -LiteralPath $plugin).Hash
    & (Join-Path $root 'tools/Build-LiveProbe.ps1') @build *>> $diag
    if ((Get-FileHash -LiteralPath $plugin).Hash -cne $hash) { throw 'Production plugin changed.' }
    if (@(Get-ChildItem -Path $build.OutDir -Filter '*.dll').Count -ne 1) { throw 'Extra probe payload.' }

    $project = Join-Path $root 'live/Probe/tests/HillCrew.LiveProbe.Tests.csproj'
    & $sdk build $project @options "-p:PluginPath=$plugin" "-p:ProbePath=$probe" `
        "-p:BaseIntermediateOutputPath=$area/obj/tests/" -o "$area/runner" *>> $diag
    if ($LASTEXITCODE) { throw "Probe test compilation failed. See $diag" }
    $caseDir = Join-Path $area ('cases-' + [guid]::NewGuid().ToString('N'))
    if ($IsWindows) {
        # All test links stay inside this synthetic case directory.
        $id = '0123456789abcdef0123456789abcdef'
        $j = Join-Path $caseDir 'native-synthetic-junction'
        $h = Join-Path $caseDir 'native-synthetic-hardlink/HillCrew/Lab/native'
        $target = Join-Path $caseDir 'junction-target/Lab/native'
        New-Item -ItemType Directory -Path $j,"$h/$id","$target/$id" -Force | Out-Null
        foreach ($dir in @($h,$target)) {
            [IO.File]::WriteAllText("$dir/active.txt",$id)
            [IO.File]::WriteAllText("$dir/$id/armed.txt",$id)
        }
        New-Item -ItemType Junction -Path "$j/HillCrew" -Target "$caseDir/junction-target" | Out-Null
        New-Item -ItemType HardLink -Path "$h/alias.txt" -Target "$h/active.txt" | Out-Null
    }
    & $sdk "$area/runner/HillCrew.LiveProbe.Tests.dll" $caseDir *> "$area/test.log"
    if ($LASTEXITCODE) { throw "Probe tests failed. See $area/test.log" }
    $summary = Get-Content -LiteralPath "$area/test.log" -Tail 1
    if ($summary -notmatch '^PASS ') { throw 'Unexpected test result.' }
    "$summary in $([math]::Round($timer.Elapsed.TotalSeconds, 2)) s"
}
