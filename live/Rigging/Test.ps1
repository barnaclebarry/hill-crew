#Requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$timer = [Diagnostics.Stopwatch]::StartNew()
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tools = & (Join-Path $root 'tools/ToolPath.ps1')
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) {
    $sdk = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}
$out = Join-Path $root 'artifacts/rigging'
[void][IO.Directory]::CreateDirectory($out)
$env:DOTNET_ROOT = Split-Path -Parent $sdk
$env:DOTNET_CLI_HOME = Join-Path $out 'cli'
$env:NUGET_PACKAGES = Join-Path $out 'packages'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDDISABLENODEREUSE = '1'
function Build-RiggingProject([string]$project,[string]$name,[string[]]$extra=@()) {
    $log = Join-Path $out "$name.log"
    & $sdk build $project -c Release --nologo --configfile (Join-Path $root 'NuGet.Config') "-p:BaseIntermediateOutputPath=$out/$name/obj/" "-p:BaseOutputPath=$out/$name/bin/" -p:UseSharedCompilation=false @extra *> $log
    if ($LASTEXITCODE) { Get-Content -LiteralPath $log; throw "Rigging $name build failed." }
}
Build-RiggingProject (Join-Path $root 'HillCrew.csproj') 'core'
Build-RiggingProject (Join-Path $PSScriptRoot 'Rigging.Tests.csproj') 'observer' @("-p:RiggingCore=$out/core/bin/Release/net6.0/HillCrew.Core.dll")
$log = Join-Path $out 'replay.log'
& $sdk (Join-Path $out 'observer/bin/Release/net6.0/Rigging.Tests.dll') *> $log
if ($LASTEXITCODE) { Get-Content -LiteralPath $log; throw 'Rigging replay failed.' }
Write-Output ("PASS rigging | {0} | {1} ms" -f (Get-Content -LiteralPath $log -Tail 1), $timer.ElapsedMilliseconds)
