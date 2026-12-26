#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('Test','Build','Plugin','All')][string]$Mode='Test',
    [ValidateSet('Release','Debug')][string]$Configuration='Release'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$tools = & (Join-Path $root 'tools/ToolPath.ps1')
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) {
    $sdk = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}
$processVars = @{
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
function Invoke-CrewBuild([string]$project,[string[]]$options=@()) {
    & $sdk build $project -c $Configuration --configfile ./NuGet.Config --nologo -p:UseSharedCompilation=false @options
    if ($LASTEXITCODE) { throw "Offline build failed for $project ($LASTEXITCODE)." }
}
function Invoke-CrewTest([string]$project) {
    $options = @()
    if ([IO.Path]::GetFileName($project) -eq 'Callbacks.Tests.csproj') {
        $loader = Join-Path $tools 'loader-0.7.3'
        if (!(Test-Path -LiteralPath (Join-Path $loader 'MonoMod.RuntimeDetour.dll'))) {
            throw 'Run ./tools/Prepare-Build.ps1 -LoaderReferences for the managed Harmony test dependencies.'
        }
        $options = @("-p:LoaderDir=$loader")
    }
    Invoke-CrewBuild $project $options
    $dll = Join-Path (Split-Path -Parent $project) "bin/$Configuration/net6.0/$([IO.Path]::GetFileNameWithoutExtension($project)).dll"
    & $sdk $dll
    if ($LASTEXITCODE) { throw "Tests failed for $project ($LASTEXITCODE)." }
}
Push-Location -LiteralPath $root
try {
    foreach ($k in $processVars.Keys) {
        $before[$k]=[Environment]::GetEnvironmentVariable($k,'Process')
        [Environment]::SetEnvironmentVariable($k,$processVars[$k],'Process')
    }
    if ($Mode -eq 'Build') { Invoke-CrewBuild 'HillCrew.csproj' }
    if ($Mode -eq 'Test') { Invoke-CrewTest 'tests/Host/Host.Tests.csproj' }
    if ($Mode -eq 'All') {
        foreach ($project in Get-ChildItem -Path ./tests/*/*.csproj | Sort-Object -Property FullName) {
            Invoke-CrewTest $project.FullName
        }
    }
    if ($Mode -in 'Plugin','All') {
        $loader = Join-Path $tools 'loader-0.7.3'
        if (!(Test-Path -LiteralPath (Join-Path $loader 'MelonLoader.dll'))) {
            throw 'Private loader references unavailable. Run ./tools/Prepare-Build.ps1 -LoaderReferences.'
        }
        Invoke-CrewBuild 'tools/Plugin/HillCrew.Plugin.csproj' @("-p:LoaderDir=$loader")
    }
} finally {
    foreach ($k in $before.Keys) { [Environment]::SetEnvironmentVariable($k,$before[$k],'Process') }
    Pop-Location
}
