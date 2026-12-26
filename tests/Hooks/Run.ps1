#Requires -Version 7.0
# Offline test project. Uses the shared SDK in a child process when called with pwsh -File.
$ErrorActionPreference = 'Stop'
$common = git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir
$sdk = Join-Path $common 'crew-tools/dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) { $sdk = (Get-Command 'dotnet' -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot 'obj/home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$project = Join-Path $PSScriptRoot 'Hooks.Tests.csproj'
& $sdk build $project --configuration Release --nologo -p:UseSharedCompilation=false -p:RestoreSources=$PSScriptRoot
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $sdk (Join-Path $PSScriptRoot 'bin/Release/net6.0/Hooks.Tests.dll')
exit $LASTEXITCODE
