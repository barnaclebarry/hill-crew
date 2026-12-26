#Requires -Version 7.2
# No loader, game, NuGet packages or network required.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$common = git --no-optional-locks -C $root rev-parse --path-format=absolute --git-common-dir
$sdk = Join-Path $common 'crew-tools/dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) { $sdk = 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $root 'artifacts/seats/cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$proj = Join-Path $PSScriptRoot 'Seats.Tests.csproj'
& $sdk build $proj -c Release --nologo --verbosity quiet -p:UseSharedCompilation=false --source $PSScriptRoot
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $sdk (Join-Path $PSScriptRoot 'bin/Release/net6.0/Seats.Tests.dll')
exit $LASTEXITCODE
