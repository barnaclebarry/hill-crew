#Requires -Version 7.2
param([string]$Sdk)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (!$Sdk) {
    $Sdk = Join-Path (git -C $root rev-parse --path-format=absolute --git-common-dir) "crew-tools/dotnet/dotnet.exe"
    if (!(Test-Path -LiteralPath $Sdk)) { $Sdk = 'dotnet' }
}
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_HOME = Join-Path $root 'artifacts/network-tests'
& $Sdk run --project (Join-Path $PSScriptRoot 'NetworkTests.csproj') -c Release -p:UseSharedCompilation=false
exit $LASTEXITCODE
