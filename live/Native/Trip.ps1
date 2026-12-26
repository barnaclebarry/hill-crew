#Requires -Version 7.2
<#
From a fresh scripted trial with a disposable solo profile, keep the game focused.
At the operator-selected Staging screen use ./live/Native/Trip.ps1 -Run $trial -Profile 5 -Depart
When already parked, omit -Depart. A failed attempt never retries an operator action.
Add -RequireHook to require fresh observer passes for both pickup and cancellation.
#>
[CmdletBinding()]
param([string]$Run, [string]$Profile, [switch]$Depart, [string]$SteamDir, [string]$GameDir, [switch]$RequireHook)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Run -cnotmatch '\A[0-9a-f]{32}\z' -or $Profile -cnotmatch '\A[1-5]\z') {
    throw 'Supply the active run and the confirmed disposable profile number (1-5).'
}
. (Join-Path $PSScriptRoot 'Transaction.ps1')
$base = Join-Path $env:LOCALAPPDATA 'HillCrew/Lab/native'
$dir = Get-LabRun $base $Run
$operator = Join-Path $PSScriptRoot 'Run.ps1'
$reader = Join-Path $PSScriptRoot '../Evidence/Read.ps1'
$options = @{Run=$Run; Profile=[int]$Profile}
foreach ($key in 'SteamDir','GameDir') {
    if ($PSBoundParameters.ContainsKey($key)) { $options[$key] = $PSBoundParameters[$key] }
}
$clock = [Diagnostics.Stopwatch]::StartNew()
$hookChecks = 'rig-pickup','rig-cancel'

function Read-TripFlag([string]$File) {
    Assert-LabPath $File
    if (![IO.File]::Exists($File)) { return '' }
    # The writer appends state transitions. Keep its write access open while reading.
    $stream = [IO.File]::Open($File,'Open','Read','ReadWrite')
    try {
        if ($stream.Length -gt 1024) { throw 'Oversized trip flag.' }
        $buffer = [byte[]]::new(1024)
        $n = $stream.Read($buffer,0,$buffer.Length)
        return [Text.Encoding]::ASCII.GetString($buffer,0,$n)
    } finally { $stream.Dispose() }
}
function Assert-TripPermit {
    foreach ($marker in "$base/active.txt","$dir/armed.txt") {
        if (![string]::Equals((Read-TripFlag $marker),$Run,[StringComparison]::Ordinal)) { throw 'Wrong or revoked native trial.' }
        $age = [DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($marker)
        if ($age.TotalSeconds -lt 0 -or $age.TotalHours -ge 2) { throw 'Expired native trial.' }
    }
    if (![string]::Equals((Read-TripFlag "$dir/scripted-slot.txt"),"Player$Profile",[StringComparison]::Ordinal)) {
        throw 'Wrong scripted profile.'
    }
}
function Get-TripEvidence([string]$Suite) {
    $summary = & $reader -Run $Run -Path "$dir/events.jsonl" -Suite $Suite -Json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $summary.Status -cne 'PASS') { throw "$Suite evidence incomplete or failed." }
    return $summary.Trials[0]
}
function Assert-FreshEvidence {
    # Each observer success is recorded once, so an existing pass cannot prove this trip.
    $seen = (Get-TripEvidence Observe).Passed
    if ('people-return' -in $seen) { throw 'Prior return detected. Use a fresh trial.' }
    if ($RequireHook) {
        foreach ($id in $hookChecks) {
            if ($id -cin $seen) { throw "Prior $id detected. Use a fresh trial." }
        }
    }
}
function Assert-Unused([string]$Prefix) {
    foreach ($suffix in '.txt','-progress.txt','-result.txt') {
        if (Test-Path -LiteralPath "$dir/$Prefix$suffix") { throw 'Trial already requested or completed.' }
    }
}
function Wait-TripSignal([string]$Name,[string]$Expected,[long]$Deadline,[string]$History='') {
    $state = $Name -eq 'solo-state'
    $match = if ($state) { '(?:\A|\n)ready\r?\n\z' } else { "\A$Expected\r?\n\z" }
    $marker = if ($Name -eq 'solo-result') { 'solo' } else { 'depart' }
    $issued = if ($state) { "$dir/depart-result.txt" } else { "$dir/$marker.txt" }
    $path = "$dir/$Name.txt"
    while ($clock.ElapsedMilliseconds -lt $Deadline) {
        Assert-TripPermit
        if (![string]::Equals((Read-TripFlag "$dir/$marker.txt"),$Run,[StringComparison]::Ordinal)) {
            throw 'Trip request changed or revoked.'
        }
        $value = Read-TripFlag $path
        if ($value -and $value.EndsWith("`n")) {
            if ($state -and !$value.StartsWith($History,[StringComparison]::Ordinal)) { throw 'State history replaced.' }
            if ($value -cmatch $match) {
                if ([IO.File]::GetLastWriteTimeUtc($path) -lt [IO.File]::GetLastWriteTimeUtc($issued)) {
                    throw 'Stale trial signal.'
                }
                if ($clock.ElapsedMilliseconds -lt $Deadline) { return }
            } elseif (!$state) { throw "Scripted solo did not reach $Expected." }
        }
        $left = $Deadline - $clock.ElapsedMilliseconds
        if ($left -gt 0) { Start-Sleep -Milliseconds ([Math]::Min(200L,$left)) }
    }
    throw "Timed out waiting for $Expected. No automatic retry."
}

Assert-TripPermit
Assert-Unused 'solo'
Assert-Unused 'depart'
if ($Depart) { Assert-FreshEvidence }
$statePath = Join-Path $dir 'solo-state.txt'
$initial = Read-TripFlag $statePath
$required = if ($Depart) { 'lobby' } else { 'ready' }
if ($initial -cnotmatch "(?:\A|\n)$required\r?\n\z" -or
    [IO.File]::GetLastWriteTimeUtc($statePath) -lt [IO.File]::GetLastWriteTimeUtc("$dir/armed.txt")) {
    throw "The latest state must be $required for this trial."
}
if ($Depart) {
    $null = & $operator @options -Action Depart
    Wait-TripSignal depart-result released ($clock.ElapsedMilliseconds + 10000)
    Write-Information 'Waiting for parking. On older disposable maps you may need to click an uncovered spawn cabin.' -InformationAction Continue
    Wait-TripSignal solo-state ready ($clock.ElapsedMilliseconds + 90000) $initial
}
Assert-TripPermit
Assert-Unused 'solo'
Assert-FreshEvidence
$null = & $operator @options -Action ArmSolo
Wait-TripSignal solo-result complete ($clock.ElapsedMilliseconds + 26000)
$summary = Get-TripEvidence Solo
if ($RequireHook) {
    foreach ($id in $hookChecks) {
        if ($id -cnotin $summary.Passed) { throw "Missing $id observation for this trip." }
    }
}
'PASS scripted solo checks={0} time={1:n1}s' -f $summary.Passed.Count,$clock.Elapsed.TotalSeconds
