#Requires -Version 7.2
<#
Local operator only. The game is launched and exited by hand in Steam.
Backup, then Stage, use an empty in-game solo profile, quit, then Restore.
Status compares the current installation and existing saves with the backup.
Never restore a cloud save automatically.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Backup','Stage','Restore','Status','ArmSolo','Depart')][string]$Action,
    [string]$Run,
    [switch]$Scripted,
    [switch]$Paired,
    [ValidateRange(1,5)][int]$Profile,
    [string]$SteamDir=(Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Steam'),
    [string]$GameDir=(Join-Path $SteamDir 'steamapps/common/over the hill')
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Use the Windows game host.' }
. (Join-Path $PSScriptRoot 'Transaction.ps1')
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$base=Join-Path $env:LOCALAPPDATA 'HillCrew/Lab/native'
$game=(Resolve-Path -LiteralPath $GameDir).Path
if ($Action -eq 'Backup' -and !$PSBoundParameters.ContainsKey('Run')) { $Run=[guid]::NewGuid().ToString('N') }
if (($Paired -or $Scripted) -and $Action -ne 'Stage') { throw 'Choose the lab mode when staging only.' }
if ($Paired -and $Scripted) { throw 'Paired trials are passive only.' }
$dir=Get-LabRun $base $Run
if ($Action -eq 'Restore') { Stop-LabTrial $base $Run $game }
$areas=[ordered]@{
    saves=Join-Path $env:USERPROFILE 'AppData/LocalLow/Funselektor/over the hill'
    data=Join-Path $game 'UserData'
    mods=Join-Path $game 'Mods'
    plugins=Join-Path $game 'Plugins'
    libraries=Join-Path $game 'UserLibs'
    loader=Join-Path $game 'version.dll'
    melon=Join-Path $game 'MelonLoader/net6/MelonLoader.dll'
}
foreach ($account in Get-ChildItem -LiteralPath (Join-Path $SteamDir 'userdata') -Directory) {
    $cloud=Join-Path $account.FullName '2929250'
    if ([IO.Directory]::Exists($cloud) -and $account.Name -match '^\d+$') { $areas['cloud-'+$account.Name]=$cloud }
}
switch ($Action) {
    'Backup' {
        $acf=[IO.File]::ReadAllText([IO.Path]::GetFullPath((Join-Path $game '../../appmanifest_2929250.acf')))
        if ($acf -notmatch '"appid"\s+"2929250"' -or $acf -notmatch '"buildid"\s+"27598189"' -or $acf -notmatch '"StateFlags"\s+"4"') {
            throw 'Expected a fully installed Steam build 27598189.'
        }
        $version=[Reflection.AssemblyName]::GetAssemblyName($areas.melon).Version
        if ($version.ToString(3) -ne '0.7.3') { throw 'Expected MelonLoader 0.7.3.' }
        $count=Save-LabSnapshot $areas $base $Run
        [pscustomobject]@{run=$Run;verified=$count;cloudAreas=@($areas.Keys -like 'cloud-*').Count} | ConvertTo-Json -Compress
    }
    'Stage' {
        if (Test-Path -LiteralPath (Join-Path $game 'Mods/HillCrew.SoloTest.dll')) { throw 'Another test assembly is already installed.' }
        if ($Paired -and ![IO.File]::Exists((Join-Path $game 'UserLibs/JoofOTHFramework.dll'))) { throw 'The paired trial requires JoofOTHFramework.' }
        . (Join-Path $PSScriptRoot 'Bundle.ps1')
        $files=Get-LabBundle $root ([bool]$Scripted)
        $files['HillCrew.json']=Join-Path $dir 'HillCrew.json'
        if ($Scripted) {
            if (!$Profile) { throw 'Confirm the disposable slot with -Profile.' }
            Set-LabFile "$dir/scripted-slot.txt" "Player$Profile"
        }
        $settings=Get-Content -LiteralPath (Join-Path $root 'config/HillCrew.json') -Raw|ConvertFrom-Json
        $settings.Multiplayer=[bool]$Paired
        $settings.Diagnostics=$true
        Set-LabFile $files['HillCrew.json'] ($settings|ConvertTo-Json -Depth 5)
        Start-LabTrial $areas $base $Run $game $files
        $kind=if ($Paired){'passive two-PC'}else{'supervised solo'}
        "Staged $Run for $kind play. Select a disposable profile. Restore after exiting."
    }
    { $_ -in 'ArmSolo','Depart' } {
        if (!$Profile) { throw 'Confirm the disposable in-game slot number using -Profile.' }
        $lease=Get-Content -LiteralPath "$dir/lease.json" -Raw | ConvertFrom-Json -AsHashtable
        if (!$lease.Contains('HillCrew.SoloTest.dll') -or [IO.File]::ReadAllText("$base/active.txt") -cne $Run -or
            [IO.File]::ReadAllText("$dir/armed.txt") -cne $Run) { throw 'This run cannot start a supervised input fixture.' }
        $processes=@(Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue)
        if ($processes.Count -ne 1 -or $processes[0].Path -ne (Join-Path $game 'over the hill.exe') -or
            $processes[0].StartTime.ToUniversalTime() -lt [IO.File]::GetLastWriteTimeUtc("$dir/armed.txt")) { throw 'No matching game launch.' }
        Assert-LabProfile $areas.saves $Profile
        if ([IO.File]::ReadAllText("$dir/scripted-slot.txt") -cne "Player$Profile") { throw 'Staging slot mismatch.' }
        $observed=& (Join-Path $root 'live/Evidence/Read.ps1') -Path "$dir/events.jsonl" -Run $Run -Suite Observe -Json
        if ($LASTEXITCODE -or ($observed|ConvertFrom-Json).Status -cne 'PASS') { throw 'No confirmed local session and input callback.' }
        if ($Action -eq 'Depart') {
            if ((Get-Content -LiteralPath "$dir/solo-state.txt" -Tail 1) -cne 'lobby' -or
                [IO.File]::Exists("$dir/solo.txt")) { throw 'Wait for the supervised solo staging screen.' }
            Set-LabFile (Join-Path $dir 'depart.txt') $Run
            'Requested one in-game Enter press on the verified solo staging screen.'
            break
        }
        if ((Get-Content -LiteralPath "$dir/solo-state.txt" -Tail 1) -cne 'ready') { throw 'Wait for a focused, parked solo session.' }
        Set-LabFile (Join-Path $dir 'solo.txt') $Run
        'Requested one supervised, scripted solo test. Observe the game until the result is available.'
    }
    default {
        $original=Get-Content -LiteralPath (Join-Path $dir 'before.json') -Raw | ConvertFrom-Json -AsHashtable
        $current=Get-LabInventory $areas
        $diff=@(Compare-LabInventory $original $current)
        $profiles=Get-LabProfileDiff $original $diff $Profile
        $inventory=[ordered]@{
            run=$Run
            armed=[IO.File]::Exists((Join-Path $dir 'armed.txt'))
            restored=[IO.File]::Exists((Join-Path $dir 'restored.txt'))
            originalProfileFilesChanged=$profiles.originalProfileFilesChanged
            metadataChanged=$profiles.metadataChanged
            newProfileFiles=$profiles.newProfileFiles
            disposableChanges=$profiles.disposableChanges
            modChanges=@($diff -match '^(mods|plugins|libraries|loader|melon)/').Count
            configChanges=@($diff -match '^data/').Count
            cloudCacheChanges=@($diff -match '^cloud-').Count
        }
        $inventory|ConvertTo-Json -Compress
        if ($Action -eq 'Restore' -and ($inventory.modChanges -or $inventory.configChanges -or $inventory.originalProfileFilesChanged)) {
            throw 'Review changed files privately. No personal data has been overwritten by cleanup.'
        }
    }
}
