#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$common = git -C $root rev-parse --path-format=absolute --git-common-dir
$sdk = Join-Path $common 'crew-tools/dotnet/dotnet.exe'
if (Test-Path -LiteralPath $sdk) {
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot 'obj/.dotnet'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    & $sdk run --project (Join-Path $PSScriptRoot 'FootTests.csproj') --configuration Release -p:UseSharedCompilation=false
    exit $LASTEXITCODE
}
$paths = @((Join-Path $root 'src/Shared/CrewV1.cs'), (Join-Path $root 'src/Host/Live.cs')) + @(
    Get-ChildItem -Path (Join-Path $root 'src/Foot') -Filter '*.cs' -File -Recurse | ForEach-Object FullName
    Get-ChildItem -Path $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName
)
$paths += (Join-Path $root 'live/Local/Proof/TraversePath.cs')
Add-Type -Path $paths
[HillCrew.Foot.Tests.Program]::Main()
