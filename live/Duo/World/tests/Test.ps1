#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
$sdk = Join-Path (& (Join-Path $root 'tools/ToolPath.ps1')) 'dotnet/dotnet.exe'
$out = Join-Path $root 'artifacts/duo-world'
[void][IO.Directory]::CreateDirectory($out)
$env:DOTNET_ROOT = Split-Path -Parent $sdk
$env:DOTNET_CLI_HOME = Join-Path $out 'cli'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:NUGET_PACKAGES = Join-Path $out 'packages'

# Adapt only the scratch copy of the foot suite's simulated Unity scene.
$fixture = Get-Content -Raw -LiteralPath (Join-Path $root 'tests/Foot/UnityFixture.cs')
$fixture.Replace('public bool Dead;', 'public bool Dead, Kept; public static void DontDestroyOnLoad(Object o) => o.Kept = true;').
    Replace('river ? Depth : 0', 'river ? Depth : BoxCollider.Top') |
    Set-Content -LiteralPath (Join-Path $out 'UnityFixture.cs')
& $sdk build (Join-Path $PSScriptRoot 'World.Tests.csproj') --nologo -c Release -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Duo world build failed' }
& $sdk (Join-Path $PSScriptRoot 'bin/Release/net6.0/World.Tests.dll')
if ($LASTEXITCODE) { throw 'Duo world tests failed' }
