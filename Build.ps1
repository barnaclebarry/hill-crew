#Requires -Version 7.2
<#
.SYNOPSIS
Build offline or run one or all regression suites.
.DESCRIPTION
The default runs Host. Select one test folder with -Suite, or build the plugin
and run all nine suites with -Mode All. The worker limit is -Jobs, then
HILLCREW_JOBS, then the processor count capped at eight. Use 1 for serial work.
Each run has its own directory under artifacts/parallel with Build.log and
one log per suite. Suite output is replayed in a stable order for Stage.ps1.
.EXAMPLE
./Build.ps1 -Suite Net
.EXAMPLE
./Build.ps1 -Mode All -Jobs 4
#>
[CmdletBinding()]
param(
    [ValidateSet('Test','Build','Plugin','All')][string]$Mode='Test',
    [ValidateSet('Release','Debug')][string]$Configuration='Release',
    [string]$Suite='Host',
    [ValidateRange(1,10)][int]$Jobs=[Math]::Min(8,[Environment]::ProcessorCount)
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
. (Join-Path $root 'tools/Parallel/Runner.ps1')
if (!$PSBoundParameters.ContainsKey('Jobs') -and $env:HILLCREW_JOBS) {
    if ($env:HILLCREW_JOBS -notmatch '^(?:[1-9]|10)$') { throw 'HILLCREW_JOBS must be an integer from 1 to 10.' }
    $Jobs = [int]$env:HILLCREW_JOBS
}
if ($Mode -ne 'Test' -and $PSBoundParameters.ContainsKey('Suite')) {
    throw '-Suite is only supported with -Mode Test.'
}
$patterns = Get-CrewSuitePatterns
if ($Mode -eq 'Test' -and !$patterns.Contains($Suite)) { throw "Unknown test suite '$Suite'." }
$tests = @()
if ($Mode -in 'Test','All') {
    $projects = @(Get-ChildItem -Path "$root/tests/*/*.csproj" -File)
    if ($Mode -eq 'All' -and $projects.Count -ne $patterns.Count) { throw 'Unexpected number of test projects.' }
    foreach ($name in $patterns.Keys) {
        if ($Mode -eq 'Test' -and $Suite -ne $name) { continue }
        $matchesForSuite = @($projects | Where-Object { $_.Directory.Name -eq $name })
        if ($matchesForSuite.Count -ne 1) { throw "Expected one project for $name." }
        $project = $matchesForSuite[0]
        $tests += [pscustomobject]@{
            Name = $name
            Project = $project.FullName
            Pattern = $patterns[$name]
            Arguments = @(Join-Path $project.DirectoryName "bin/$Configuration/net6.0/$($project.BaseName).dll")
        }
    }
}
$target = switch ($Mode) {
    'Test' { $tests[0].Project }
    'Build' { 'HillCrew.csproj' }
    'Plugin' { 'tools/Plugin/HillCrew.Plugin.csproj' }
    'All' { 'tools/Parallel/All.csproj' }
}
$options = @('build',$target,'-c',$Configuration,'--configfile','./NuGet.Config','--nologo',
             '-p:UseSharedCompilation=false',"-m:$Jobs")
$loader = Join-Path $tools 'loader-0.7.3'
$plugin = $Mode -in 'All','Plugin'
$callbacks = $Mode -eq 'All' -or ($Mode -eq 'Test' -and $Suite -eq 'Callbacks')
if ($plugin -or $callbacks) {
    if (($plugin -and !(Test-Path -LiteralPath (Join-Path $loader 'MelonLoader.dll'))) -or
        ($callbacks -and !(Test-Path -LiteralPath (Join-Path $loader 'MonoMod.RuntimeDetour.dll')))) {
        throw 'Private loader references unavailable. Run ./tools/Prepare-Build.ps1 -LoaderReferences.'
    }
    $options += "-p:LoaderDir=$loader"
}

$batch = @{
    Executable = $sdk
    Jobs = $Jobs
    Root = $root
    LogDir = Join-Path $root "artifacts/parallel/$Configuration/$Mode-$([guid]::NewGuid().ToString('N'))"
}
try {
    foreach ($k in $processVars.Keys) {
        $before[$k]=[Environment]::GetEnvironmentVariable($k,'Process')
        [Environment]::SetEnvironmentVariable($k,$processVars[$k],'Process')
    }
    Write-Output "Build logs ($Jobs workers) $($batch.LogDir)"
    Invoke-CrewBatch @batch -Tasks @(@{Name='Build'; Arguments=$options; Pattern=$null})
    if ($plugin -and !(Test-Path -LiteralPath "$root/tools/Plugin/bin/$Configuration/net6.0/HillCrew.dll" -PathType Leaf)) {
        throw 'Plugin output missing after build.'
    }
    if ($tests.Count) { Invoke-CrewBatch @batch -Tasks $tests }
} finally {
    foreach ($k in $before.Keys) { [Environment]::SetEnvironmentVariable($k,$before[$k],'Process') }
}
