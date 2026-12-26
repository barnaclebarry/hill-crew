#Requires -Version 7.2
<#
.SYNOPSIS
Compile API checks against a private, content-addressed snapshot without running any game assembly.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[0-9]+-[A-F0-9]{64}$')][string]$SnapshotKey)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tools = & (Join-Path $PSScriptRoot 'ToolPath.ps1')
$reference = & (Join-Path $root 'sprint/DevRefs.ps1') -SnapshotKey $SnapshotKey
if ($reference.Status -cne 'VERIFIED') { throw 'No verified binding snapshot.' }
$folder = $reference.GameDir
foreach ($file in 'MelonLoader.dll','0Harmony.dll','Il2CppInterop.Runtime.dll') {
    $cached = Get-FileHash -LiteralPath (Join-Path $folder "MelonLoader/net6/$file")
    $pinned = Get-FileHash -LiteralPath (Join-Path $tools "loader-0.7.3/$file")
    if ($cached.Hash -cne $pinned.Hash) { throw "Loader reference mismatch. $file" }
}
$names = & (Join-Path $root 'Check-Bindings.ps1') -GameDir $folder
$passes = @($names | Where-Object { $_ -match '^\[PASS\]' }).Count
if ($LASTEXITCODE -or !$passes) { throw 'The game metadata checks failed.' }
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
if (![IO.File]::Exists($sdk)) { throw 'Prepare the private SDK first with tools/Prepare-Build.ps1 -Sdk.' }
$settings = @{
    DOTNET_ROOT=(Split-Path -Parent $sdk)
    DOTNET_CLI_HOME=(Join-Path $root 'artifacts/cli')
    DOTNET_MULTILEVEL_LOOKUP='0'
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
    DOTNET_CLI_TELEMETRY_OPTOUT='1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
    DOTNET_NOLOGO='1'
    NUGET_PACKAGES=(Join-Path $root 'artifacts/packages')
}
$prior = @{}
try {
    foreach ($k in $settings.Keys) {
        $prior[$k] = [Environment]::GetEnvironmentVariable($k)
        [Environment]::SetEnvironmentVariable($k, $settings[$k])
    }
    $project = Join-Path $PSScriptRoot 'Bindings/HillCrew.Bindings.csproj'
    $config = Join-Path $root 'NuGet.Config'
    $diagnostics = & $sdk build $project -c Release --configfile $config --nologo --no-incremental `
        -p:UseSharedCompilation=false "-p:Snapshot=$folder" 2>&1
    if ($LASTEXITCODE -or ($diagnostics -match '(?i): (error|warning) \w+')) {
        throw ("Binding compilation failed." + [Environment]::NewLine + ($diagnostics -join [Environment]::NewLine))
    }
    $output = Join-Path $PSScriptRoot 'Bindings/bin/Release/net6.0'
    $files = @(Get-ChildItem -LiteralPath $output -File -Recurse -Filter '*.dll')
    if ($files.Count -ne 1 -or $files[0].Name -cne 'HillCrew.Bindings.dll') { throw 'Unexpected probe build payload.' }
    [pscustomobject][ordered]@{
        steamBuild = $reference.Build
        digestVerifiedFiles = $reference.FileCount
        memberNames = $passes
        pinnedLoaderFiles = 3
        typedApiCompilation = 'PASS'
        probeGroups = @('Session','Input','Seats','Foot','Winch','Anchors','Draw')
        gameExecution = 'UNRUN'
    }
} finally {
    foreach ($k in $prior.Keys) { [Environment]::SetEnvironmentVariable($k, $prior[$k]) }
}
