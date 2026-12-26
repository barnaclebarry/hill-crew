#Requires -Version 7.2
# Synthetic files and a substitute operator only. Never load Native/Run.ps1.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Transaction.ps1')
$timer = [Diagnostics.Stopwatch]::StartNew()
$parent = Join-Path $PSScriptRoot 'artifacts'
$root = Join-Path $parent ('trip-' + [guid]::NewGuid().ToString('N'))
Assert-LabPath $root
$entry = Join-Path $root 'Native/Trip.ps1'
$lab = Join-Path $root 'HillCrew/Lab/native'
$script:count = 0

# Deliver delayed signals, or advance the current wait to its deadline without sleeping.
function Start-Sleep([int]$Milliseconds) {
    if ($Milliseconds -lt 1 -or $Milliseconds -gt 200) { throw 'Unexpected polling interval.' }
    if ($scenario -eq 'delayed') {
        switch ($Name) {
            'depart-result' { [IO.File]::WriteAllText("$folder/depart-result.txt","released`n") }
            'solo-state' { [IO.File]::AppendAllText("$folder/solo-state.txt","map`nfresh`nready`n") }
            'solo-result' { [IO.File]::WriteAllText("$folder/solo-result.txt","complete`n") }
        }
    } else {
        $measurement.Budget = $Deadline - $clock.ElapsedMilliseconds
        Set-Variable -Scope 1 -Name Deadline -Value 0
    }
}
function Test-Case([string]$Scenario,[string]$Calls='',[switch]$Depart,[switch]$Pass,[int]$Timeout=0,
    [switch]$RequireHook,[int]$Checks=9) {
    $id = [guid]::NewGuid().ToString('N')
    $folder = Join-Path $lab $id
    [void][IO.Directory]::CreateDirectory($folder)
    $options = @{Run=$id;Profile='5';Depart=$Depart}
    if ($RequireHook) { $options.RequireHook = $true }
    [IO.File]::WriteAllText("$lab/active.txt",$id)
    [IO.File]::WriteAllText("$folder/armed.txt",$id)
    [IO.File]::WriteAllText("$folder/scripted-slot.txt",'Player5')
    $initial = if ($Depart) { "ready`nlobby`n" } else { "fresh`nready`n" }
    [IO.File]::WriteAllText("$folder/solo-state.txt",$initial)
    switch ($Scenario) {
        'wrong-run' { [IO.File]::WriteAllText("$lab/active.txt",('a' * 32)) }
        'wrong-slot' { $options.Profile = '4' }
        'wrong-arm' { [IO.File]::WriteAllText("$folder/armed.txt","$id`n") }
        'bad-id' { $options.Run = '../other' }
        'bad-profile' { $options.Profile = '0' }
        'scripted' { $options.Scripted = $true }
        'stale' { [IO.File]::SetLastWriteTimeUtc("$folder/solo-state.txt",[DateTime]::UtcNow.AddHours(-3)) }
        'expired' { [IO.File]::SetLastWriteTimeUtc("$lab/active.txt",[DateTime]::UtcNow.AddHours(-3)) }
        'paused' { [IO.File]::AppendAllText("$folder/solo-state.txt","pause`n") }
        'parked' { [IO.File]::AppendAllText("$folder/solo-state.txt","ready`n") }
        'lobby' { [IO.File]::AppendAllText("$folder/solo-state.txt","lobby`n") }
        'old-solo' { [IO.File]::WriteAllText("$folder/solo-result.txt","complete`n") }
        'old-depart' { [IO.File]::WriteAllText("$folder/depart-result.txt","released`n") }
        'prearmed' { [IO.File]::WriteAllText("$folder/solo.txt",$id) }
        'claimed' { [IO.File]::WriteAllText("$folder/solo-progress.txt","scripted-solo`n") }
    }
    $rows = [ordered]@{
        'probe-loaded'='melon-init'; 'unity-frame'='melon-onupdate'; 'plugin-loaded'='version=1.2.3'
        'session-ready'='host-complete'; 'input-callback'='new-samples=1'
    }
    if ($Scenario -eq 'earlier-return') { $rows['people-return']='synthetic' }
    if ($Scenario -eq 'prior-pickup') { $rows['rig-pickup']='synthetic' }
    if ($Scenario -eq 'prior-cancel') { $rows['rig-cancel']='synthetic' }
    $evidenceId = if ($Scenario -eq 'wrong-evidence') { '0' * 32 } else { $id }
    $rows.GetEnumerator() | ForEach-Object {
        @{run=$evidenceId;ms=1;check=$_.Key;pass=$true;detail=$_.Value} | ConvertTo-Json -Compress
    } | Set-Content -LiteralPath "$folder/events.jsonl" -Encoding utf8NoBOM
    $measurement = @{Budget=0}
    $failed = $false
    try { $out = & $entry @options 6>$null } catch {
        if ($Pass) { throw }
        if ($Timeout -and $_.Exception.Message -notlike 'Timed out*') { throw }
        $failed = $true
    }
    $actual = if ([IO.File]::Exists("$folder/calls")) { [IO.File]::ReadAllText("$folder/calls") } else { '' }
    if ($actual -cne $Calls -or $failed -eq $Pass -or
        ($Timeout -and ($measurement.Budget -le 0 -or $measurement.Budget -gt $Timeout)) -or
        ($Pass -and (@($out).Count -ne 1 -or $out -cnotmatch "^PASS scripted solo checks=$Checks time="))) {
        throw "Unexpected outcome for $Scenario. Calls=$actual, failure=$failed, budget=$($measurement.Budget)."
    }
    $script:count++
}

$prior = $env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA = $root
    foreach ($name in 'Native','Evidence') { [void][IO.Directory]::CreateDirectory((Join-Path $root $name)) }
    foreach ($name in 'Native/Trip.ps1','Native/Transaction.ps1','Evidence/Read.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../$name") -Destination (Join-Path $root $name)
    }
    @'
[CmdletBinding()]
param([string]$Action,[string]$Run,[int]$Profile)
[IO.File]::AppendAllText("$folder/calls",$Action)
if ($Run -cne $id -or $Profile -ne 5) { throw 'Bad delegation' }
if ($Action -eq 'Depart') {
    [IO.File]::WriteAllText("$folder/depart.txt",$Run)
    if ($scenario -eq 'during-depart') {
        @{run=$Run;ms=2;check='rig-pickup';pass=$true;detail='synthetic'} | ConvertTo-Json -Compress |
            Add-Content -LiteralPath "$folder/events.jsonl" -Encoding utf8NoBOM
    }
    if ($scenario -in 'delayed','missing-release') { return }
    $code = if ($scenario -eq 'bad-release') { 'abort-key' } else { 'released' }
    [IO.File]::WriteAllText("$folder/depart-result.txt","$code`n")
    if ($scenario -eq 'stale-release') { [IO.File]::SetLastWriteTimeUtc("$folder/depart-result.txt",[DateTime]::UtcNow.AddHours(-1)) }
    if ($scenario -eq 'revoked') { [IO.File]::Delete("$folder/armed.txt") }
    if ($scenario -ne 'never-ready') { [IO.File]::AppendAllText("$folder/solo-state.txt","fresh`nready`n") }
} elseif ($Action -eq 'ArmSolo') {
    [IO.File]::WriteAllText("$folder/solo.txt",$Run)
    $keys = @('people-exit','people-avatar-hand','people-walk','people-return')
    if ($scenario -in 'both-hooks','pickup-only','failed-cancel','failed-pickup','hooks-no-return') { $keys += 'rig-pickup' }
    if ($scenario -in 'both-hooks','cancel-only','failed-cancel','failed-pickup','hooks-no-return') { $keys += 'rig-cancel' }
    if ($scenario -eq 'unrelated') { $keys += 'rig-reel-in','rig-stop' }
    foreach ($key in $keys) {
        if ($scenario -in 'missing-check','hooks-no-return' -and $key -eq 'people-return') { continue }
        $ok = $scenario -ne $key.Replace('rig-','failed-')
        @{run=$Run;ms=2;check=$key;pass=$ok;detail='synthetic'} | ConvertTo-Json -Compress |
            Add-Content -LiteralPath "$folder/events.jsonl" -Encoding utf8NoBOM
    }
    if ($scenario -eq 'wrong-solo') { [IO.File]::WriteAllText("$folder/solo.txt",'wrong') }
    if ($scenario -in 'missing-result','delayed') { return }
    $code = if ($scenario -in 'recovered','abort-guard') { $scenario } else { 'complete' }
    [IO.File]::WriteAllText("$folder/solo-result.txt","$code`n")
    if ($scenario -eq 'stale-result') { [IO.File]::SetLastWriteTimeUtc("$folder/solo-result.txt",[DateTime]::UtcNow.AddHours(-1)) }
} else { throw 'Unexpected action' }
'@ | Set-Content -LiteralPath "$root/Native/Run.ps1"
    Test-Case direct ArmSolo -Pass
    Test-Case delayed DepartArmSolo -Depart -Pass
    Test-Case both-hooks ArmSolo -RequireHook -Pass -Checks 11
    Test-Case both-hooks DepartArmSolo -Depart -RequireHook -Pass -Checks 11
    Test-Case prior-pickup -RequireHook
    Test-Case prior-cancel -RequireHook -Depart
    Test-Case during-depart Depart -RequireHook -Depart
    foreach ($case in 'direct','pickup-only','cancel-only','failed-pickup','failed-cancel','unrelated','hooks-no-return') {
        Test-Case $case ArmSolo -RequireHook
    }
    foreach ($case in 'wrong-run','wrong-slot','wrong-arm','bad-id','bad-profile','scripted','paused','stale',
        'expired','lobby','old-solo','prearmed','claimed','earlier-return','wrong-evidence') { Test-Case $case }
    foreach ($case in 'parked','old-depart','old-solo') { Test-Case $case -Depart }
    foreach ($case in 'revoked','stale-release','bad-release') { Test-Case $case Depart -Depart }
    Test-Case missing-release Depart -Depart -Timeout 10000
    Test-Case never-ready Depart -Depart -Timeout 90000
    Test-Case missing-result ArmSolo -Timeout 26000
    foreach ($case in 'recovered','abort-guard','missing-check','stale-result','wrong-solo') { Test-Case $case ArmSolo }
    'PASS {0} synthetic trip checks in {1:n2}s' -f $script:count,$timer.Elapsed.TotalSeconds
} finally {
    $env:LOCALAPPDATA = $prior
    $actual = (Resolve-Path -LiteralPath $root).Path
    if ($actual -cne $root -or (Split-Path -Parent $actual) -cne $parent -or
        (Split-Path -Leaf $actual) -cnotmatch '^trip-[0-9a-f]{32}$') { throw 'Unexpected synthetic directory.' }
    $null = Get-LabFiles $actual
    Remove-Item -LiteralPath $actual -Recurse -Force
}
