#requires -Version 7.2
# Render the original README plates locally without loading a game or a window.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '../../..')
$dotnet = Join-Path (& "$repo/tools/ToolPath.ps1") 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { throw 'Run ./tools/Prepare-Build.ps1 -Sdk first.' }
$dest = Join-Path $repo 'artifacts/illustrations'
& $dotnet build "$PSScriptRoot/Guide.csproj" -m:2 -c Release --nologo --configfile "$repo/NuGet.Config" -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Guide build failed.' }
& $dotnet "$PSScriptRoot/bin/Release/net6.0/Guide.dll" $dest
if ($LASTEXITCODE) { throw 'Guide render failed.' }
Get-ChildItem $dest -Filter '*.png' -File | Select-Object Name, Length
