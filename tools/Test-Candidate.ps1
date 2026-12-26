#Requires -Version 7.2
<#
.SYNOPSIS
Opt into a full local CI run and a cached engine lab without sign-in for reviewed code.
.EXAMPLE
./tools/Test-Candidate.ps1 -RunLab -Json
#>
[CmdletBinding()]
param([switch]$RunLab,[switch]$SinglePlayer,[switch]$Json)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Parallel/Runner.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Candidate.ps1')
. (Join-Path $root 'live/Lab/Support.ps1')

function Get-CandidateRevision {
    $head = git --no-optional-locks -C $root rev-parse HEAD
    if ($LASTEXITCODE -or !$head) { throw 'Missing commit.' }
    $changes = git --no-optional-locks -C $root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'Dirty worktree.' }
    return $head
}

$pin = $null
$logs = $null
$timer = [Diagnostics.Stopwatch]::StartNew()
$phase = 'Use -RunLab only for a reviewed local Windows checkout'
try {
    if (!$RunLab -or !$IsWindows -or $env:GITHUB_ACTIONS) { throw $phase }
    $phase = 'Check out a clean committed revision'
    $revision = Get-CandidateRevision
    $phase = 'Prepared local SDK, loader and framework caches required'
    $tools = & (Join-Path $PSScriptRoot 'ToolPath.ps1')
    foreach ($name in 'dotnet/dotnet.exe','dotnet-sdk-6.0.428-win-x64.zip','MelonLoader-0.7.3-x64.zip',
                       'loader-0.7.3/MelonLoader.dll','JoofOTHFramework-1.2.0-hc1.zip') {
        if (![IO.File]::Exists((Join-Path $tools $name))) { throw $phase }
    }

    # Keep the prepared pin readable and prevent replacement throughout the run.
    $phase = 'Prepared lab snapshot required'
    $labRoot = Join-Path $env:LOCALAPPDATA 'HillCrew/Lab'
    $pinPath = Join-Path $labRoot 'current.txt'
    $pin = [IO.File]::Open($pinPath,'Open','Read','Read')
    $key = [IO.File]::ReadAllText($pinPath).Trim()
    if ($key -cnotmatch '\A27598189-[A-F0-9]{64}\z' -or
        ![IO.File]::Exists((Join-Path $labRoot "cache/$key/inventory.json"))) { throw $phase }
    $phase = 'Prepared local lab image required'
    $endpoint = if ($env:DOCKER_HOST) { $env:DOCKER_HOST } else {
        docker context inspect --format '{{.Endpoints.docker.Host}}' 2>$null
    }
    Assert-LabEndpoint $endpoint
    $image = docker --host $endpoint image inspect hillcrew-lab:wine10-v1 --format '{{.Id}}' 2>$null
    if ($LASTEXITCODE -or $image -cnotmatch '\Asha256:[a-f0-9]{64}\z') { throw $phase }

    $logs = 'artifacts/candidates/' + [guid]::NewGuid().ToString('N')
    $dir = Join-Path $root $logs
    $started = [DateTime]::UtcNow
    $phase = 'CI or cached lab failed'
    $common = @('-NoProfile','-NonInteractive','-File')
    $suite = if ($SinglePlayer) { 'Engine' } else { 'Duo' }
    $tasks = @(
        @{ Name='CI'; Arguments=$common + 'tools/Invoke-CI.ps1'; Pattern=$null
           Required=@("(?m)^PASS [1-9][0-9]* offline assertions for $revision\b",
                      '(?m)^PASS 24 extended linked trips','(?m)^PASS [1-9][0-9]* fixture scripts') }
        @{ Name='Lab'; Pattern=$null; Environment=@{DOCKER_HOST=$endpoint}
           # An absent, unique fallback path prevents selection of an installed game.
           Arguments=$common + @('live/Lab/Run.ps1','-Suite',$suite,'-Json','-GameDir',"$dir/no-capture") }
    )
    Invoke-CrewBatch -Tasks $tasks -Executable (Join-Path $PSHOME 'pwsh.exe') -Root $root -LogDir $dir `
        -Jobs 2 -TimeoutSeconds 1200 -Brief | Out-Null

    $phase = 'Missing or stale CI package'
    $publish = Join-Path $root 'artifacts/publish'
    if ([IO.File]::GetLastWriteTimeUtc("$publish/SHA256SUMS.txt") -lt $started) { throw $phase }
    $build = & "$PSScriptRoot/Test-Release.ps1" -Path "$publish/HillCrew-win-x64.zip" -ExpectedRevision $revision
    $phase = 'Missing or stale lab output'
    $lines = @(Get-Content -LiteralPath "$dir/Lab.log" | Where-Object { $_ -match '^\{.*\}$' })
    if ($lines.Count -ne 1) { throw $phase }
    $lab = $lines[0] | ConvertFrom-Json
    if ($lab.run -cnotmatch '\A[a-f0-9]{32}\z' -or $lab.image -cne $image) { throw $phase }
    $run = Join-Path $root "artifacts/live/$($lab.run)"
    if ([IO.File]::GetLastWriteTimeUtc("$run/summary.json") -lt $started -or
        [IO.File]::ReadAllText("$run/summary.json").Trim() -cne $lines[0]) { throw $phase }
    $hash = (Get-FileHash -LiteralPath "$run/fixture/HillCrew.dll" -Algorithm SHA256).Hash
    $phase = 'Candidate revision changed or checkout became dirty'
    if ((Get-CandidateRevision) -cne $revision) { throw $phase }
    $phase = "Plugin mismatch or incomplete $suite checks"
    $result = Get-CrewCandidateResult $revision $build $lab $hash -Duo:(!$SinglePlayer)
    $elapsed = [math]::Round($timer.Elapsed.TotalSeconds,1)
    $result | Add-Member -NotePropertyName elapsedSeconds -NotePropertyValue $elapsed
    $result | Add-Member -NotePropertyName matchesRecordedPlugin -NotePropertyValue $build.recorded.samePlugin
    if ($Json) { $result | ConvertTo-Json -Compress }
    else {
        $label=if ($SinglePlayer) { 'Duo UNRUN' } else { "Duo $($result.duoChecks) | $($result.packets) packets" }
        "PASS $($revision.Substring(0,10)) in ${elapsed}s | CI $($result.offline) | same DLL | Boot $($result.boot) Engine $($result.engine) | $label | online and stock cable UNRUN"
    }
} catch {
    $failure = [ordered]@{status='FAIL'; reason=$phase; logs=$logs}
    if ($Json) { $failure | ConvertTo-Json -Compress }
    else { "FAIL $phase $logs".Trim() }
    exit 1
} finally {
    if ($pin) { $pin.Dispose() }
}
