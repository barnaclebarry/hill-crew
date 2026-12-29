#Requires -Version 7.2
. "$PSScriptRoot/../Native/Transaction.ps1"

function Get-FieldGameBuild {
    param([Parameter(Mandatory)][string]$Directory,
          [Parameter(Mandatory)][ValidateSet('Host','Guest','Third','Fourth')][string[]]$Roles)
    # Only use the game's own startup line from fresh per-process logs. Do
    # not mistake a Unity engine, MelonLoader or assembly version for it.
    $label=''
    $missing=$false
    foreach ($role in $Roles) {
        $path=Join-Path $Directory "$role-player.log"
        $found=$false
        if ([IO.File]::Exists($path)) {
            $reader=[IO.File]::OpenText($path)
            try {
                while ($null -ne ($line=$reader.ReadLine())) {
                    if ($line -cmatch '\ABuild:\s+([a-zA-Z0-9][a-zA-Z0-9_.+-]{0,63})\s*\z') {
                        if ($label -and $label -cne $Matches[1]) { throw 'Different game builds in the same field run.' }
                        $label=$Matches[1]
                        $found=$true
                    }
                }
            } finally { $reader.Dispose() }
        }
        if (!$found) { $missing=$true }
    }
    if ($missing) { return '' }
    return $label
}

function Get-FieldScreen {
    $values=[ordered]@{}
    $key=Get-Item -LiteralPath 'HKCU:\Software\Funselektor\over the hill' -ErrorAction Stop
    foreach ($item in $key.Property) {
        if ($item -cmatch '^(Screenmanager [a-zA-Z0-9 ]+|UnitySelectMonitor)_h[0-9]+$' -and $key.GetValueKind($item) -eq 'DWord') {
            $values[$item]=[int]$key.GetValue($item)
        }
    }
    return $values
}
function Restore-FieldScreen([string]$Directory) {
    Assert-LabClosed
    $before=Get-Content -LiteralPath "$Directory/screen.json" -Raw|ConvertFrom-Json -AsHashtable
    $current=Get-FieldScreen
    $restored=0
    foreach ($key in $current.Keys) {
        if (!$before.Contains($key) -and $key -cmatch '^Screenmanager Resolution Window (Width_h2524650974|Height_h1684712807)$') {
            Remove-ItemProperty -LiteralPath 'HKCU:\Software\Funselektor\over the hill' -Name $key
            $restored++
        } elseif ($before.Contains($key) -and $before[$key] -ne $current[$key]) {
            Set-ItemProperty -LiteralPath 'HKCU:\Software\Funselektor\over the hill' -Name $key -Type DWord -Value ([int]$before[$key])
            $restored++
        }
    }
    # A windowed launch can leave every value unchanged. Count writes for
    # diagnostics and independently re-read the complete settings snapshot.
    $after=Get-FieldScreen
    $same=$before.Count -gt 0 -and $before.Count -eq $after.Count
    foreach ($key in $before.Keys) {
        if (!$after.Contains($key) -or $before[$key] -ne $after[$key]) { $same=$false }
    }
    return @{writes=$restored; verified=$same}
}
function Get-FreeFieldPort {
    # The trip setup releases its reservation before Fusion starts. Keep the
    # game port below Windows' default dynamic pool so a new client socket
    # cannot immediately reuse it. Still verify the live bind and PID later.
    for ($attempt=0; $attempt -lt 24; $attempt++) {
        $port=Get-Random -Minimum 20000 -Maximum 40000
        $socket=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
        try {
            $socket.ExclusiveAddressUse=$true
            $socket.Client.Bind([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,$port))
            return $port
        } catch [Net.Sockets.SocketException] {
            if ($_.Exception.SocketErrorCode -notin 'AddressAlreadyInUse','AccessDenied') { throw }
        } finally { $socket.Dispose() }
    }
    throw 'Could not reserve a private local game port. Retry when a port is available.'
}
function Save-FieldRecoverySource([string]$Directory,[string]$Backup) {
    Assert-LabPath "$Backup/before.json"
    Set-LabFile "$Directory/cleanup-source.json" (@{
        run=Split-Path -Leaf $Directory
        screen=Get-LabSha "$Directory/screen.json"
        inventory=Get-LabSha "$Backup/before.json"
    }|ConvertTo-Json -Compress)
}
function New-FieldTrip([string]$Base) {
    Assert-LabClosed
    if (!(Get-Process -Name 'steam' -ErrorAction SilentlyContinue)) { throw 'Open Steam with your game account, then retry.' }
    $slot=@(Get-ChildItem -Path "$env:USERPROFILE/AppData/LocalLow/Funselektor/over the hill/Steam/*/Saves/Player5.json" -File)
    if ($slot.Count -ne 1) { throw 'Expected one local Steam profile with an existing disposable slot 5.' }
    Assert-LabPath $slot[0].FullName
    try { $header=(Get-Content -LiteralPath $slot[0].FullName -Raw|ConvertFrom-Json -AsHashtable).Header }
    catch { throw 'Unable to verify your disposable profile.' }
    if ($header.Name -cne 'Player5') { throw 'Slot check failed.' }
    $saved=& "$PSScriptRoot/../Native/Run.ps1" -Action Backup -PackUnity | ConvertFrom-Json
    if ($saved.run -cnotmatch '^[0-9a-f]{32}$' -or $saved.verified -lt 1) { throw 'Backup failed.' }
    $run=Join-Path $Base ('runs/'+$saved.run)
    Assert-LabPath $run
    if (Test-Path -LiteralPath $run) { throw 'Duplicate field trial.' }
    [void][IO.Directory]::CreateDirectory($run)
    $screen=Get-FieldScreen
    if (!$screen.Count) { throw 'Unable to preserve the existing screen settings.' }
    $screen | ConvertTo-Json -Compress | Set-Content -LiteralPath "$run/screen.json"
    Save-FieldRecoverySource $run (Get-LabRun "$env:LOCALAPPDATA/HillCrew/Lab/native" $saved.run)
    Get-FreeFieldPort | Set-Content -LiteralPath "$run/port.txt"
    $saved.run | Set-Content -LiteralPath "$run/live"
    return $run
}
function Install-FieldBuild([string]$Base,[switch]$Stock,[ValidateRange(2,4)][int]$Windows=2) {
    Assert-LabClosed
    $root=(Resolve-Path "$PSScriptRoot/../..").Path
    $slots=@('Host','Guest','Third','Fourth')
    foreach ($name in $slots[0..($Windows-1)]) {
        $folder=Join-Path $Base $name
        foreach ($sub in 'Mods','UserData') {
            Assert-LabPath "$folder/$sub"
            [void][IO.Directory]::CreateDirectory("$folder/$sub")
        }
        $paths=@{
            'Mods/HillCrew.dll'='artifacts/field/crew/HillCrew.dll'
            'Mods/HillCrew.Local.dll'='artifacts/field/local/HillCrew.Local.dll'
        }
        foreach ($path in $paths.Keys) {
            $src=Join-Path $root $paths[$path]
            $dest=Join-Path $folder $path
            Assert-LabPath $dest
            $tmp=$dest+'.'+[guid]::NewGuid().ToString('N')
            [IO.File]::Copy($src,$tmp)
            if ((Get-LabSha $tmp) -cne (Get-LabSha $src)) { throw 'Field build changed while copying.' }
            [IO.File]::Move($tmp,$dest,$true)
        }
        $settings=Get-Content -LiteralPath "$root/config/HillCrew.json" -Raw | ConvertFrom-Json
        # Disable gameplay hooks only in the private single-player reference run.
        $settings.Enabled= !$Stock
        $settings.Diagnostics=$true
        $settings.ShowHints=$true
        $settings.Multiplayer=$true
        $settings | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$folder/UserData/HillCrew.json"
    }
}
function Start-FieldGame([string]$Base,[string]$Directory,[ValidateSet('Host','Guest','Third','Fourth')][string]$Role) {
    $game=Join-Path $Base $Role
    $start=[Diagnostics.ProcessStartInfo]::new()
    $start.FileName=Join-Path $game 'over the hill.exe'
    $start.WorkingDirectory=$game
    $start.UseShellExecute=$false
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(GITHUB_TOKEN|GH_TOKEN|HILLCREW_LAB_.*|HILL_FIELD_.*|DOTNET_STARTUP_HOOKS)$') { [void]$start.Environment.Remove($key) }
    }
    $start.Environment['HILL_FIELD_RUN']=Split-Path -Leaf $Directory
    $start.Environment['HILL_FIELD_ROLE']=$Role
    foreach ($arg in '-screen-fullscreen','0','-screen-width','960','-screen-height','540','-monitor','1','-logFile',"$Directory/$Role-player.log",'--melonloader.hideconsole','--melonloader.agfoffline','--melonloader.disablestartscreen') {
        $start.ArgumentList.Add($arg)
    }
    $child=[Diagnostics.Process]::Start($start)
    if (!$child) { throw "Could not launch $Role." }
    $child.Id | Set-Content -LiteralPath "$Directory/$Role.pid"
    return $child
}
# The copies share a native analytics database. Let one game finish quitting
# before asking the next to leave. Guest and Host watch each other's PIDs,
# so the guest of the original pair is the final client to depart.
function Close-FieldGames([string]$Directory,[System.Collections.IDictionary]$Children) {
    $codes=[ordered]@{}
    $order=@('Fourth','Third','Guest','Host')
    try {
        if (@($Children.Keys|Where-Object { $_ -cnotin $order }).Count) { throw 'Unexpected field role.' }
        foreach ($role in $order) {
            if (!$Children.Contains($role)) {continue}
            $child=$Children[$role]
            if (!$child.HasExited) {
                [IO.File]::WriteAllText("$Directory/$role.stop",'end')
                $clock=[Diagnostics.Stopwatch]::StartNew()
                while (!$child.WaitForExit(500)) {
                    if ($clock.Elapsed.TotalSeconds -ge 45) {break}
                    if ([IO.File]::Exists("$Directory/watch")) {
                        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
                    }
                }
            }
            if (!$child.HasExited) { break }
            $codes[$role]=$child.ExitCode
        }
    } finally {
        # The shared stop is still honored immediately on cancellation or error.
        [IO.File]::WriteAllText("$Directory/stop","stop")
    }
    foreach ($role in $Children.Keys) {
        if ($codes.Contains($role)) { continue }
        if (!$Children[$role].WaitForExit(45000)) {
            if ($Children.Count -ge 2) {
                # These are the launcher's original child IDs. No exit codes
                # can be inferred when the supervisor loses a process handle.
                $ids=@{}
                foreach ($key in $Children.Keys) { $ids[$key]=$Children[$key].Id }
                Set-LabFile "$Directory/close-timeout.json" (@{
                    run=Split-Path -Leaf $Directory
                    atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                    clients=$ids
                }|ConvertTo-Json -Compress)
            }
            throw 'Close the remaining game window normally, then check the private run log.'
        }
        $codes[$role]=$Children[$role].ExitCode
    }
    [IO.File]::WriteAllText("$Directory/exits.json",($codes|ConvertTo-Json -Compress))
    return $codes
}

function Assert-FieldExit($Codes,[switch]$Pair) {
    if ($Pair -and ($Codes -isnot [System.Collections.IDictionary] -or $Codes.Count -ne 2 -or
        'Host' -cnotin $Codes.Keys -or 'Guest' -cnotin $Codes.Keys)) {
        throw 'Missing exit codes for the signed-in pair.'
    }
    foreach ($role in $Codes.Keys) {
        if (($Codes[$role] -isnot [int] -and $Codes[$role] -isnot [long]) -or $Codes[$role] -ne 0) {
            throw "Abnormal $role game exit ($($Codes[$role])). Review the closed player log and repeat this route."
        }
    }
}

function Assert-FieldInventory($Status) {
    # Raw Status is a deserialized snapshot. Null, a string or a missing
    # counter cannot prove a clean close even if PowerShell treats it as zero.
    if ($null -eq $Status -or $Status.armed -isnot [bool] -or $Status.armed) {
        throw 'Field session still armed or missing its closing inventory.'
    }
    foreach ($key in 'modChanges','configChanges','metadataChanged','originalProfileFilesChanged',
              'newProfileFiles','disposableChanges','cloudCacheChanges') {
        $value=$Status.$key
        if (($value -isnot [int] -and $value -isnot [long]) -or $value -ne 0) {
            throw "Field inventory check failed for $key. Inspect the private backup before another run."
        }
    }
    if ($Status.screenSettingsVerified -isnot [bool] -or !$Status.screenSettingsVerified) {
        throw 'Display settings differ after cleanup. Check the private screen snapshot before another run.'
    }
}

function Complete-FieldTrip([string]$Directory) {
    # WaitForExit can return slightly before the game's entry disappears from
    # the system process list. Never touch shared settings while a game is open.
    for ($i=0; $i -lt 20 -and (Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue); $i++) {
        Start-Sleep -Milliseconds 250
    }
    Assert-LabClosed
    $run=Split-Path -Leaf $Directory
    $screen=Restore-FieldScreen $Directory
    $status=& "$PSScriptRoot/../Native/Run.ps1" -Action Status -Run $run -Profile 5 | ConvertFrom-Json
    $status.PSObject.Properties.Remove('run')
    $status|Add-Member -NotePropertyName resolutionRestored -NotePropertyValue $screen.writes
    $status|Add-Member -NotePropertyName screenSettingsVerified -NotePropertyValue $screen.verified
    $status | ConvertTo-Json -Compress | Set-Content -LiteralPath "$Directory/after.json"
    Assert-FieldInventory $status
    return $status
}
