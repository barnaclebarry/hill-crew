#Requires -Version 7.2
# A local, human-operated trial. No process control, invitation or input generation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('NewRun','Backup','Stage','Restore','Status','Score')][string]$Action,
    [string]$Run, [switch]$BothConsent,
    [string]$SteamDir, [string]$GameDir,
    [ValidateSet('Driver','Guest')][string]$Role, [string]$Path
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Action -eq 'NewRun') {
    if ($PSBoundParameters.ContainsKey('Run')) { throw 'NewRun takes no existing ID.' }
    return [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16)).ToLowerInvariant()
}
if ($Run -cnotmatch '\A[0-9a-f]{32}\z') { throw 'Enter the shared 32-character lowercase hexadecimal trial ID.' }

if ($Action -eq 'Score') {
    if (!$Role -or !$Path) { throw 'Score needs the local role and evidence path.' }
    $reader = Join-Path $PSScriptRoot '../Evidence/Read.ps1'
    $report = & $reader -Path $Path -Run $Run -Suite Observe -Json | ConvertFrom-Json
    if ($LASTEXITCODE -eq 1 -or $report.Status -eq 'FAIL') { "LOCAL FAIL $Role"; exit 1 }
    if ($LASTEXITCODE -ne 0 -or $report.Status -ne 'PASS') { "LOCAL UNRUN $Role (Observe)"; exit 2 }
    $needed = if ($Role -eq 'Driver') {
        'people-driver-decline','people-driver-approve','rig-driver-consent','rig-clip-tree',
        'rig-reel-in','rig-pay-out','rig-stop','rig-detach'
    } else {
        'people-exit','people-avatar-hand','people-walk','people-board','people-passenger-suppression',
        'people-passenger-follow','people-dismount','people-recover','rig-pickup','rig-cancel'
    }
    $missing = @($needed | Where-Object { $_ -cnotin $report.Trials[0].Passed })
    if ($missing.Count) { "LOCAL UNRUN $Role ($($missing -join ', '))"; exit 2 }
    "LOCAL PASS $Role"
    exit 0
}

if (!$SteamDir -or !$GameDir) { throw 'Supply both absolute directories on the isolated test PC.' }
$operator = Join-Path $PSScriptRoot '../Native/Run.ps1'
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
Assert-LabPath $SteamDir
Assert-LabPath $GameDir
$options = @{ Action=$Action; Run=$Run; SteamDir=$SteamDir; GameDir=$GameDir }
if ($Action -in 'Backup','Stage') {
    if (!$BothConsent) { throw 'Both testers must opt in before backup or staging.' }
    if (!(Get-Command -Name $operator -CommandType ExternalScript).Parameters.ContainsKey('Paired')) {
        throw 'Update the native operator before starting a paired trial.'
    }
    if ((Test-Path Env:HILLCREW_LAB_RUN) -or (Test-Path Env:HILLCREW_LAB_DIR)) {
        throw 'A lab environment override conflicts with native arming.'
    }
    $framework = Join-Path $GameDir 'UserLibs/JoofOTHFramework.dll'
    $scripted = Join-Path $GameDir 'Mods/HillCrew.SoloTest.dll'
    Assert-LabPath $framework
    Assert-LabPath $scripted
    if (![IO.File]::Exists($framework)) { throw 'A compatible co-op framework is required on both PCs.' }
    if (Test-Path -LiteralPath $scripted) { throw 'This installation contains a scripted solo harness.' }
}
if ($Action -eq 'Backup') {
    $result = & $operator @options
    if (($result | ConvertFrom-Json).run -cne $Run) { throw 'Backup returned a different trial ID. Stop here.' }
    return $result
}
if ($Action -eq 'Stage') { $options.Paired = $true }
& $operator @options
