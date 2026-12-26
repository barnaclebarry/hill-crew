#Requires -Version 7.2
# Run the wrapper beside a recording double, never beside the real native operator.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$watch = [Diagnostics.Stopwatch]::StartNew()
$script:checks = 0
function Assert-Check($Ok, $Name) {
    if (!$Ok) { throw "Paired fixture failed. $Name" }
    $script:checks++
}
function Assert-Blocked([scriptblock]$Call) {
    $caught = $false
    try { $null = & $Call } catch { $caught = $true }
    Assert-Check ($caught -and ![IO.File]::Exists($record)) 'Blocked before native operator'
}
function Assert-Score($File,$Role,$Code) {
    $result = & $entry -Action Score -Run $trial -Role $Role -Path $File
    $label = @('PASS','FAIL','UNRUN')[$Code]
    Assert-Check ($LASTEXITCODE -eq $Code -and $result.StartsWith("LOCAL $label $Role") -and
        !$result.Contains($trial)) 'Local score and exit status'
}
function Write-Events($File,$Names) {
    $rows = [ordered]@{
        'probe-loaded'='melon-init'; 'unity-frame'='melon-onupdate'; 'plugin-loaded'='version=1.2.3'
        'session-ready'='host-complete'; 'input-callback'='new-samples=1'
    }
    foreach ($name in $Names) { $rows[$name] = 'synthetic' }
    $rows.GetEnumerator() | ForEach-Object {
        @{run=$trial;ms=1;check=$_.Key;pass=$true;detail=$_.Value} | ConvertTo-Json -Compress
    } | Set-Content -LiteralPath $File -Encoding utf8NoBOM
}

$parent = Join-Path $PSScriptRoot 'artifacts'
$root = Join-Path $parent ('paired-' + [guid]::NewGuid().ToString('N'))
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
Assert-LabPath $root
$entry = Join-Path $root 'Paired/Run.ps1'
$operator = Join-Path $root 'Native/Run.ps1'
$record = Join-Path $root 'Native/call.json'
$framework = Join-Path $root 'game/UserLibs/JoofOTHFramework.dll'
$solo = Join-Path $root 'game/Mods/HillCrew.SoloTest.dll'
try {
    foreach ($name in 'Paired','Native','Evidence','platform','game/UserLibs','game/Mods') {
        [void][IO.Directory]::CreateDirectory((Join-Path $root $name))
    }
    foreach ($name in 'Paired/Run.ps1','Native/Transaction.ps1','Evidence/Read.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../$name") -Destination (Join-Path $root $name)
    }
    $trial = & $entry -Action NewRun
    Assert-Check ($trial -cmatch '\A[0-9a-f]{32}\z' -and $trial -cne (& $entry -Action NewRun)) 'Fresh shared ID'
    $argsForPc = @{Run=$trial;SteamDir=Join-Path $root 'platform';GameDir=Join-Path $root 'game'}
    $stub = @'
[CmdletBinding()]
param([string]$Action,[string]$Run,[string]$SteamDir,[string]$GameDir,[switch]$Paired)
if ($PSBoundParameters.ContainsKey('Paired')) { $PSBoundParameters['Paired'] = [bool]$Paired }
$PSBoundParameters | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'call.json')
@{run=$Run} | ConvertTo-Json -Compress
'@
    Set-Content -LiteralPath $operator -Value ($stub.Replace(',[switch]$Paired',''))
    Set-Content -LiteralPath $framework -Value 'synthetic'
    Assert-Blocked { & $entry -Action Backup @argsForPc -BothConsent }
    Set-Content -LiteralPath $operator -Value $stub
    Assert-Blocked { & $entry -Action Backup @argsForPc }
    Assert-Blocked { & $entry -Action Stage @argsForPc }
    Assert-Blocked { & $entry -Action ArmSolo @argsForPc -BothConsent }
    Assert-Blocked { & $entry -Action Stage @argsForPc -BothConsent -Scripted }
    Assert-Blocked { & $entry -Action Backup -Run '../wrong' -BothConsent }
    Assert-Blocked { & $entry -Action Stage -Run $trial -BothConsent }
    Set-Content -LiteralPath $solo -Value 'synthetic'
    Assert-Blocked { & $entry -Action Stage @argsForPc -BothConsent }
    Remove-Item -LiteralPath $solo
    Set-Content -LiteralPath $operator -Value ($stub.Replace('@{run=$Run}',"@{run='mismatch'}"))
    $caught = $false
    try { $null = & $entry -Action Backup @argsForPc -BothConsent } catch { $caught = $true }
    Assert-Check ($caught -and [IO.File]::Exists($record)) 'Wrong backup ID stops the operator'
    Remove-Item -LiteralPath $record
    Set-Content -LiteralPath $operator -Value $stub
    foreach ($action in 'Backup','Stage','Status','Restore') {
        $optIn = $action -in 'Backup','Stage'
        if ($action -eq 'Status') { Remove-Item -LiteralPath $framework }
        $null = & $entry -Action $action @argsForPc -BothConsent:$optIn
        $call = Get-Content -LiteralPath $record -Raw | ConvertFrom-Json -AsHashtable
        Assert-Check ($call.Action -eq $action -and $call.Run -ceq $trial -and
            $call.GameDir -eq $argsForPc.GameDir -and $call.SteamDir -eq $argsForPc.SteamDir -and
            $call.Contains('Paired') -eq ($action -eq 'Stage') -and
            ($action -ne 'Stage' -or $call.Paired -eq $true) -and !$call.Contains('Scripted')) 'Native dispatch'
        Remove-Item -LiteralPath $record
    }
    Assert-Blocked { & $entry -Action Stage @argsForPc -BothConsent }
    $driver = Join-Path $root 'driver.jsonl'
    $guest = Join-Path $root 'guest.jsonl'
    Assert-Score $driver Driver 2
    $observations = @('people-driver-board','rig-remote-control','rig-clip-tree',
        'rig-reel-in','rig-pay-out','rig-stop','rig-detach')
    foreach ($missing in 'people-driver-board','rig-remote-control','rig-clip-tree') {
        Write-Events $driver ($observations -cne $missing)
        Assert-Score $driver Driver 2
    }
    Write-Events $driver $observations
    Write-Events $guest @('people-exit','people-avatar-hand','people-walk','people-board','people-passenger-suppression',
        'people-passenger-follow','people-dismount','people-recover','rig-pickup','rig-cancel')
    Assert-Score $driver Driver 0
    Assert-Score $guest Guest 0
    Assert-Score $driver Guest 2
    Assert-Score $guest Driver 2
    $null = & (Join-Path $root 'Evidence/Read.ps1') -Suite Paired -Run $trial -Path $driver -PeerPath $guest
    Assert-Check ($LASTEXITCODE -eq 0) 'Local fixtures match paired validator'
    Add-Content -LiteralPath $guest -Value 'invalid'
    Assert-Score $guest Guest 1
    Assert-Check (![IO.File]::Exists($record)) 'Scoring is read-only'
    'PASS {0} synthetic paired checks in {1:n2}s' -f $script:checks,$watch.Elapsed.TotalSeconds
} finally {
    $actual = (Resolve-Path -LiteralPath $root).Path
    if ($actual -cne $root -or (Split-Path -Parent $actual) -cne $parent -or
        (Split-Path -Leaf $actual) -cnotmatch '^paired-[0-9a-f]{32}$') { throw 'Unexpected synthetic directory.' }
    $null = Get-LabFiles $actual
    Remove-Item -LiteralPath $actual -Recurse -Force
}
