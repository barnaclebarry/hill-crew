#Requires -Version 7.2
[CmdletBinding()]
param([switch] $Built)
$ErrorActionPreference = 'Stop'
if (!$Built) {
    & "$PSScriptRoot/../../Build.ps1" -Suite Runtime
}
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$dotnet = Join-Path (& "$root/tools/ToolPath.ps1") 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -CommandType Application).Source }
$project = "$root/tools/Equipment"
$vars = @{
    DOTNET_CLI_HOME = "$root/artifacts/cli"
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    NUGET_PACKAGES = "$root/artifacts/packages"
}
$prior = @{}
try {
    foreach ($key in $vars.Keys) {
        $prior[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $vars[$key], 'Process')
    }
    & $dotnet build "$project/Projection.csproj" --configfile "$root/NuGet.Config" -c Release --nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw "Equipment projection build failed" }
    & $dotnet "$project/bin/Release/net6.0/Projection.dll"
    if ($LASTEXITCODE) { throw "Equipment replay failed" }
}
finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key, $prior[$key], 'Process') }
}
