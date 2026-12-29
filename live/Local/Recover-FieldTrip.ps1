#Requires -Version 7.2
# Private operator only. A timeout permanently excludes this Controls trip.
# No launch, input, process termination, staging or save restoration here.
[CmdletBinding()]
param([string]$Run)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/FieldFiles.ps1"

function Read-FieldRecoveryFile([string]$Path,[int]$Max=8192) {
    # Read only immediate children of the two validated directories.
    $item=Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or $item.Attributes -band [IO.FileAttributes]::ReparsePoint -or
        $item.Length -lt 1 -or $item.Length -gt $Max) { throw 'Unexpected file.' }
    return [IO.File]::ReadAllText($Path).Trim()
}

function Assert-FieldRecoveryLatest([string]$Parent,[string]$Id) {
    $target=Get-Item -LiteralPath (Get-LabRun $Parent $Id) -Force
    if (!$target.PSIsContainer -or $target.Name -cne $Id) { throw 'Missing run.' }
    foreach ($entry in Get-ChildItem -LiteralPath $Parent -Directory -Force) {
        if ($entry.Name -cne $Id -and $entry.CreationTimeUtc -ge $target.CreationTimeUtc) { throw 'Newer run.' }
    }
    return $target.FullName
}

function Assert-FieldRecoveryBackup([string]$Backup,$Source) {
    $manifest="$Backup/before.json"
    Assert-LabPath $manifest
    if ($Source.inventory -isnot [string] -or $Source.inventory -cne (Get-LabSha $manifest)) {
        throw 'Wrong inventory.'
    }
    $inventory=Read-FieldRecoveryFile $manifest 67108864 | ConvertFrom-Json -AsHashtable
    if ($inventory -isnot [Collections.IDictionary] -or
        @($inventory.Keys -cmatch '\Asaves/Steam/[^/]+/Saves/Player5\.json\z').Count -ne 1) {
        throw 'No disposable backup.'
    }
    # Enumerate real files instead of resolving paths from the manifest.
    Assert-LabUnityArchive "$Backup/Unity-files.zip" $inventory
    $root=Join-Path $Backup 'backup'
    foreach ($file in Get-LabFiles $root) {
        $key=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        if ($key.StartsWith('saves/Unity/') -or $inventory[$key] -isnot [string] -or
            $inventory[$key] -cne (Get-LabSha $file.FullName)) { throw 'Backup changed.' }
        $inventory.Remove($key)
    }
    if (@($inventory.Keys -cnotmatch '\Asaves/Unity/').Count) { throw 'Incomplete backup.' }
}

function Invoke-FieldCloseRecovery([string]$Id) {
    $base=Join-Path $env:LOCALAPPDATA 'HillCrew'
    $runs=Join-Path $base 'Field/27598189/runs'
    $native=Join-Path $base 'Lab/native'
    $dir=Assert-FieldRecoveryLatest $runs $Id
    $backup=Assert-FieldRecoveryLatest $native $Id
    $files=@(Get-ChildItem -LiteralPath $dir -Force)
    if (@($files|Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint -or
        $_.Name -in 'after.json','verdict.json','exits.json','invalid-close.txt' }).Count -or
        @(Get-ChildItem -LiteralPath $backup -Force|Where-Object {
            $_.Attributes -band [IO.FileAttributes]::ReparsePoint -or
            $_.Name -notin 'before.json','backup','Unity-files.zip' }).Count -or
        (Get-ChildItem -LiteralPath $native -Filter 'active.txt' -Force)) { throw 'Closed, linked or staged.' }
    if ((Read-FieldRecoveryFile "$dir/mode.txt") -cne 'Controls' -or
        (Read-FieldRecoveryFile "$dir/live") -cne $Id -or
        (Read-FieldRecoveryFile "$dir/revision.txt") -cnotmatch '\A[a-f0-9]{40}\z' -or
        (Read-FieldRecoveryFile "$dir/watch") -cne 'active' -or
        (Read-FieldRecoveryFile "$dir/stop") -cne 'stop') { throw 'Wrong field run.' }
    $timeout=Read-FieldRecoveryFile "$dir/close-timeout.json"|ConvertFrom-Json -AsHashtable
    $start=Read-FieldRecoveryFile "$dir/cleanup-source.json"|ConvertFrom-Json -AsHashtable
    $now=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $opened=([DateTimeOffset][IO.Directory]::GetCreationTimeUtc($dir)).ToUnixTimeMilliseconds()
    if ($timeout.run -isnot [string] -or $timeout.run -cne $Id -or
        $start.run -isnot [string] -or $start.run -cne $Id -or $timeout.atMs -isnot [long] -or
        $timeout.atMs -lt $opened -or $timeout.atMs -gt $now -or $now-$timeout.atMs -gt 1800000 -or
        $now-$opened -gt 7200000) { throw 'Wrong or expired timeout.' }
    $count=2
    if ('fleet' -in $files.Name) {
        $fleet=Read-FieldRecoveryFile "$dir/fleet"
        if ($fleet -cnotin '3','4') { throw 'Unexpected fleet.' }
        $count=[int]$fleet
    }
    $roles=@('Host','Guest','Third','Fourth')[0..($count-1)]
    if ($timeout.clients -isnot [Collections.IDictionary] -or $timeout.clients.Count -ne $count -or
        @($files.Name -match '\.pid$').Count -ne $count) { throw 'Wrong roster.' }
    $ids=@()
    foreach ($role in $roles) {
        $number=$timeout.clients[$role]
        if ($number -isnot [long] -or $number -lt 1 -or $number -gt [int]::MaxValue -or
            $number -in $ids -or (Read-FieldRecoveryFile "$dir/$role.pid") -cne "$number") { throw 'Wrong client.' }
        $ids+=$number
    }
    # Refuse even a recycled PID. Wait for every original process to disappear.
    function Assert-ClientsGone {
        if (Get-Process -ErrorAction Stop | Where-Object { $_.Name -eq 'over the hill' -or $_.Id -in $ids }) {
            throw 'A client may still be active.'
        }
    }
    Assert-ClientsGone
    foreach ($role in $roles) {
        $row=Read-FieldRecoveryFile "$dir/$role.json" 131072 | ConvertFrom-Json -AsHashtable
        if ($row.run -isnot [string] -or $row.run -cne $Id -or
            $row.pid -isnot [long] -or $row.pid -ne $timeout.clients[$role] -or
            $row.host -isnot [bool] -or $row.host -ne ($role -ceq 'Host') -or
            $row.atMs -isnot [long] -or $row.atMs -lt $opened -or $row.atMs -gt $now) {
            throw 'Missing paired snapshot.'
        }
    }
    Assert-FieldRecoveryBackup $backup $start
    # Keep the exact display file pinned until the ordinary restore reads it.
    Assert-LabPath "$dir/screen.json"
    $pin=[IO.File]::OpenRead("$dir/screen.json")
    try {
        $screen=Read-FieldRecoveryFile "$dir/screen.json" | ConvertFrom-Json -AsHashtable
        if ($start.screen -isnot [string] -or $start.screen -cne (Get-LabSha "$dir/screen.json") -or
            $screen -isnot [Collections.IDictionary] -or !$screen.Count) { throw 'Missing or changed display backup.' }
        foreach ($name in $screen.Keys) {
            if ($name -cnotmatch '\A(Screenmanager [a-zA-Z0-9 ]+|UnitySelectMonitor)_h[0-9]+\z' -or
                $screen[$name] -isnot [long] -or [int]$screen[$name] -ne $screen[$name]) { throw 'Unexpected setting.' }
        }
        Assert-ClientsGone
        Set-LabFile "$dir/invalid-close.txt" 'Timeout. Cleanup only. Excluded from evidence.'
        $after=Complete-FieldTrip $dir
    } finally { $pin.Dispose() }
    if ($after.armed -isnot [bool] -or $after.armed -or $after.screenSettingsVerified -isnot [bool] -or
        !$after.screenSettingsVerified) { throw 'Verification incomplete.' }
    'Display restored and inventory checked. This timed-out trial remains excluded.'
}

if ($MyInvocation.InvocationName -eq '.') { return }
try {
    if (!$IsWindows -or $env:LOCALAPPDATA -ne [Environment]::GetFolderPath('LocalApplicationData')) {
        throw 'Use the original local Windows account.'
    }
    $guard=[Threading.Mutex]::new($false,'Local\HillCrew.OverTheHill.PrivatePair')
    $owned=$false
    try {
        try { $owned=$guard.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned=$true }
        if (!$owned) { throw 'Launcher busy.' }
        Invoke-FieldCloseRecovery $Run
    } finally {
        if ($owned) { $guard.ReleaseMutex() }
        $guard.Dispose()
    }
} catch {
    [Console]::Error.WriteLine('Cleanup refused or incomplete. Keep the private backup and review locally. Do not count this trip.')
    exit 1
}
