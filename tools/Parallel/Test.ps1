#Requires -Version 7.2
# Offline smoke tests for the scheduler. No game, loader, or project compilation.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Runner.ps1')
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$fixture = Join-Path $root "artifacts/parallel/smoke-$([guid]::NewGuid().ToString('N'))"
$pwsh = (Get-Process -Id $PID).Path
$pattern = (Get-CrewSuitePatterns)['Net']
$batch = @{
    Root = $fixture
    Executable = $pwsh
    Jobs = 2
    TimeoutSeconds = 20
}

function New-CrewFixture([string]$Name,[string]$Code) {
    [pscustomobject]@{
        Name = $Name
        Pattern = $pattern
        Arguments = @('-NoProfile','-NonInteractive','-NoLogo','-Command', $Code)
    }
}

# The first pair must overlap. The third must wait for an open slot.
$barrier = @'
$ErrorActionPreference = 'Stop'
[IO.File]::WriteAllText("$name.start",'')
$timer = [Diagnostics.Stopwatch]::StartNew()
while (!(Test-Path A.start) -or !(Test-Path B.start)) {
    if ($timer.Elapsed.TotalSeconds -gt 8) { exit 17 }
    Start-Sleep -Milliseconds 25
}
if ($name -eq 'A') { Start-Sleep -Milliseconds 300 }
[IO.File]::WriteAllText("$name.done",'')
Write-Output "$name online"
Write-Output 'PASS 1 offline network assertions'
'@
$success = @(
    New-CrewFixture A ('$name="A";' + $barrier)
    New-CrewFixture B ('$name="B";' + $barrier)
    New-CrewFixture C @'
if (!(Test-Path A.done) -and !(Test-Path B.done)) { exit 18 }
Write-Output 'C online'
Write-Output 'PASS 1 offline network assertions'
'@
)
$out = @(Invoke-CrewBatch @batch -Tasks $success -LogDir (Join-Path $fixture 'success'))
if (($out -match ' online$') -join ',' -ne 'A online,B online,C online') { throw 'Output order changed.' }
foreach ($name in 'A','B','C') {
    $log = Get-Content -LiteralPath (Join-Path $fixture "success/$name.log") -Raw
    if (($log -notmatch "$name online") -or ([regex]::Matches($log,$pattern).Count -ne 1)) {
        throw "Mixed or incomplete log for $name."
    }
}

$failure = @(
    New-CrewFixture NonZero @'
Write-Output 'PASS 1 offline network assertions'
[Console]::Error.WriteLine('fixture error')
exit 23
'@
    New-CrewFixture Duplicate "1..2 | ForEach-Object { 'PASS 1 offline network assertions' }"
    New-CrewFixture Missing "'No tests ran'"
    New-CrewFixture Zero "'PASS 0 offline network assertions'"
)
$reason = ''
try { Invoke-CrewBatch @batch -Tasks $failure -LogDir (Join-Path $fixture 'failure') | Out-Null }
catch { $reason = $_.Exception.Message }
foreach ($message in 'NonZero (exit 23)','Duplicate (missing','Missing (missing','Zero (missing') {
    if (!$reason.Contains($message)) { throw "Expected '$message' in '$reason'." }
}
if (!(Select-String -LiteralPath (Join-Path $fixture 'failure/NonZero.log') -Pattern '^fixture error$' -Quiet)) {
    throw 'Lost child stderr.'
}

$reason = ''
try {
    $hung = New-CrewFixture Hung 'Start-Sleep -Seconds 30'
    $batch.TimeoutSeconds = 1
    Invoke-CrewBatch @batch -Tasks @($hung) -LogDir (Join-Path $fixture 'timeout') | Out-Null
} catch { $reason = $_.Exception.Message }
if (!$reason.Contains('Hung (timed out')) { throw "Timeout did not stop the task. $reason" }

# Hosted verification uses mixed process hosts and requires extra output beyond
# the top-level PASS count. Environment overrides must stay local to one child.
$marker = 'HILLCREW_CHILD_' + [guid]::NewGuid().ToString('N')
$task = @{
    Name = 'Mixed'
    Executable = $pwsh
    Arguments = @('-NoProfile','-NonInteractive','-Command',
        "if ([Environment]::GetEnvironmentVariable('$marker') -ne 'yes') { exit 71 }; 'PASS 1 offline network assertions'")
    Environment = @{ $marker = 'yes' }
    Pattern = $pattern
    Required = @('(?m)^PASS 1 offline')
}
$batch.Executable = 'must-use-the-task-executable'
$batch.TimeoutSeconds = 20
$brief = @(Invoke-CrewBatch @batch -Tasks @($task) -LogDir (Join-Path $fixture 'mixed') -Brief)
if ($brief.Count -ne 1 -or $brief[0] -ne 'Mixed | PASS 1 offline network assertions' -or
    [Environment]::GetEnvironmentVariable($marker)) { throw 'Child environment or summary mismatch.' }
$task.Required += 'must not be silently skipped'
$reason = ''
try { Invoke-CrewBatch @batch -Tasks @($task) -LogDir (Join-Path $fixture 'missing-marker') -Brief | Out-Null }
catch { $reason = $_.Exception.Message }
if (!$reason.Contains('Mixed (missing expected output')) { throw "Unexpected marker handling. $reason" }
& (Join-Path $PSScriptRoot 'Test-Guards.ps1') | Out-Null
Write-Output 'PASS parallel scheduling, isolated children, errors, deadlines, summaries, cache locking and source privacy.'
