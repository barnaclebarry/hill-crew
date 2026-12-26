#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$sdk = Join-Path (& (Join-Path $root 'tools/ToolPath.ps1')) 'dotnet/dotnet.exe'
$output = Join-Path $root 'artifacts/people'
[void][IO.Directory]::CreateDirectory($output)
$env:DOTNET_ROOT = Split-Path -Parent $sdk
$env:DOTNET_CLI_HOME = Join-Path $output 'cli'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:MSBUILDDISABLENODEREUSE = '1'
$env:NUGET_PACKAGES = Join-Path $output 'packages'
$contract = Join-Path $root 'live/Contract/ILiveCheck.cs'
if (!(Test-Path -LiteralPath $contract)) {
    # Standalone worker checkout before the coordinator's contract is merged.
    $contract = Join-Path $output 'ILiveCheck.cs'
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
'@ | Set-Content -LiteralPath $contract
}
function Build-PeopleProject([string]$project, [string]$name) {
    $log = Join-Path $output "$name.log"
    & $sdk build $project --nologo -c Release --configfile (Join-Path $root 'NuGet.Config') `
        -p:UseSharedCompilation=false "-p:BaseIntermediateOutputPath=$output/$name/obj/" `
        "-p:OutputPath=$output/$name/bin/" "-p:PeopleRoot=$output" "-p:PeopleContract=$contract" *> $log
    if ($LASTEXITCODE) { Get-Content -LiteralPath $log; throw "$name failed." }
}
$timer = [Diagnostics.Stopwatch]::StartNew()
Build-PeopleProject (Join-Path $root 'HillCrew.csproj') 'core'
Build-PeopleProject (Join-Path $PSScriptRoot 'People.Tests.csproj') 'spec'
$log = Join-Path $output 'results.log'
& $sdk (Join-Path $output 'spec/bin/People.Tests.dll') *> $log
if ($LASTEXITCODE) { Get-Content -LiteralPath $log; throw 'People checks failed.' }
$summary = Get-Content -LiteralPath $log -Tail 1
Write-Output "PASS people | $summary | $($timer.ElapsedMilliseconds) ms"
