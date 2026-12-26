#Requires -Version 7.2
# Use a script scope for the SDK environment and restore it even after a failed build.
param([Parameter(Mandatory)][scriptblock]$Build)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$tools = & (Join-Path $root 'tools/ToolPath.ps1')
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
$loader = Join-Path $tools 'loader-0.7.3'
if (!(Test-Path -LiteralPath $sdk -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $loader 'MelonLoader.dll') -PathType Leaf)) {
    throw 'Missing the private .NET 6 SDK or MelonLoader 0.7.3 references.'
}
$vars = @{
    DOTNET_ROOT = Split-Path -Parent $sdk
    DOTNET_MULTILEVEL_LOOKUP = '0'
    DOTNET_CLI_HOME = Join-Path $root 'artifacts/cli'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    DOTNET_NOLOGO = '1'
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    NUGET_PACKAGES = Join-Path $root 'artifacts/packages'
    MSBUILDDISABLENODEREUSE = '1'
}
$before = @{}
try {
    foreach ($k in $vars.Keys) {
        $before[$k] = [Environment]::GetEnvironmentVariable($k,'Process')
        [Environment]::SetEnvironmentVariable($k,$vars[$k],'Process')
    }
    & $Build
} finally {
    foreach ($k in $before.Keys) { [Environment]::SetEnvironmentVariable($k,$before[$k],'Process') }
}
