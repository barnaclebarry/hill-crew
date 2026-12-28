#Requires -Version 7.2
# Shared by the explicit Steam operator and the synthetic transaction tests.
# Never install the test harness as part of the player release.
function Assert-LabPath([string]$Path) {
    if (![IO.Path]::IsPathFullyQualified($Path)) { throw 'A local, absolute path is required.' }
    $p=[IO.Path]::GetFullPath($Path)
    if ($p.StartsWith('\\')) { throw 'Network paths cannot hold a private lab run.' }
    while ($p) {
        $entry=Get-Item -Force -LiteralPath $p -ErrorAction SilentlyContinue
        if ($entry -and ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Links are not allowed in the lab.' }
        $p=[IO.Path]::GetDirectoryName($p)
    }
}
function Get-LabSha([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash
}
function Get-LabFiles([string]$Root) {
    Assert-LabPath $Root
    if (![IO.Directory]::Exists($Root)) { throw 'Expected directory missing.' }
    foreach ($entry in Get-ChildItem -Force -LiteralPath $Root -Recurse -ErrorAction Stop) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'A backup source contains a link.' }
        if (!$entry.PSIsContainer) { $entry }
    }
}
function Assert-LabMelon([string]$Path) {
    Assert-LabPath $Path
    if (![IO.File]::Exists($Path) -or
        [Reflection.AssemblyName]::GetAssemblyName($Path).Version.ToString(3) -ne '0.7.3') {
        throw 'Expected MelonLoader 0.7.3 for native staging.'
    }
}
function Get-LabInventory($Sources,[string]$Backup,[switch]$AllowMissingMods,[IO.Compression.ZipArchive]$UnityArchive) {
    $hashes=[ordered]@{}
    foreach ($area in $Sources.Keys) {
        $root=$Sources[$area]
        Assert-LabPath $root
        try {
            $entry=Get-Item -Force -LiteralPath $root -ErrorAction Stop
        } catch [Management.Automation.ItemNotFoundException] {
            # An isolated test can use a clean Steam install. Keep every root
            # in the plan so both snapshot passes and Status see new files.
            if ($AllowMissingMods -and $area -in 'data','mods','plugins','libraries','loader','melon') { continue }
            throw 'Expected backup source missing.'
        }
        $single=!$entry.PSIsContainer
        if ($single -ne ($area -in 'loader','melon')) { throw 'Unexpected backup source type.' }
        $inputs=if ($single) { $entry } else { Get-LabFiles $root }
        foreach ($file in $inputs) {
            $relative=if ($single) {$file.Name} else {[IO.Path]::GetRelativePath($root,$file.FullName)}
            $key=$area+'/'+$relative.Replace('\','/')
            # The Unity runtime can accumulate thousands of tiny files. Use
            # direct file streams for these on both the pre- and post-game passes.
            if ($key.StartsWith('saves/Unity/',[StringComparison]::Ordinal)) {
                $source=[IO.File]::OpenRead($file.FullName)
                try {
                    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($source))
                    if ($UnityArchive) {
                        $source.Position=0
                        $item=$UnityArchive.CreateEntry($key,[IO.Compression.CompressionLevel]::NoCompression)
                        $out=$item.Open()
                        try { $source.CopyTo($out) } finally { $out.Dispose() }
                    }
                } finally { $source.Dispose() }
                if ($UnityArchive) {
                    if ($hashes.Contains($key)) {throw 'Duplicate Unity inventory key.'}
                    $hashes[$key]=$hash
                    continue
                }
            } else {
                $hash=Get-LabSha $file.FullName
            }
            if ($Backup) {
                $dst=Join-Path $Backup $key
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dst))
                [IO.File]::Copy($file.FullName,$dst)
                if ($hash -cne (Get-LabSha $dst)) { throw 'Backup verification failed.' }
            }
            $hashes[$key]=$hash
        }
    }
    return $hashes
}
function Compare-LabInventory($Original,$Current) {
    foreach ($k in $Original.Keys) { if ($Original[$k] -cne $Current[$k]) { $k } }
    foreach ($k in $Current.Keys) { if (!$Original.Contains($k)) { $k } }
}
function Assert-LabProfile([string]$Saves,[int]$Profile) {
    if ($Profile -lt 1 -or $Profile -gt 5) { throw 'Confirm a disposable profile from 1 through 5.' }
    $expected = "Player$Profile"
    $doc = $null
    try {
        Assert-LabPath $Saves
        $steam = Join-Path $Saves 'Steam'
        Assert-LabPath $steam
        $accounts = @(Get-ChildItem -Force -LiteralPath $steam -Directory -ErrorAction Stop)
        if ($accounts.Count -ne 1 -or $accounts[0].LinkType) { throw 'Ambiguous account.' }
        $folder = Join-Path $accounts[0].FullName 'Saves'
        Assert-LabPath $folder
        $metadata = Join-Path $folder 'ProfileMetadata.json'
        foreach ($path in $metadata,(Join-Path $folder "$expected.json")) {
            Assert-LabPath $path
            $item = Get-Item -Force -LiteralPath $path -ErrorAction Stop
            if ($item.PSIsContainer -or $item.LinkType -or ![IO.File]::Exists($path)) { throw 'Invalid file.' }
        }
        # Require one unambiguous string member. JSON arrays, duplicate keys and
        # numeric or case-insensitive PowerShell comparisons cannot authorize a slot.
        $doc = [Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($metadata))
        $selected = @($doc.RootElement.EnumerateObject() | Where-Object { $_.Name -ieq 'LastSelectedProfile' })
        if ($selected.Count -ne 1 -or !$selected[0].NameEquals('LastSelectedProfile') -or
            $selected[0].Value.ValueKind -ne [Text.Json.JsonValueKind]::String -or
            ![string]::Equals($selected[0].Value.GetString(),$expected,[StringComparison]::Ordinal)) {
            throw 'Profile mismatch.'
        }
    } catch {
        # Keep parser text, account names and private paths out of operator logs.
        throw 'Cannot verify the confirmed slot. Check for one local account, unlinked files and the selected profile.'
    } finally {
        if ($null -ne $doc) { $doc.Dispose() }
    }
}
function Get-LabProfileDiff($Original,$Diff,[int]$Profile=0) {
    $result = [pscustomobject][ordered]@{
        originalProfileFilesChanged = 0
        newProfileFiles = 0
        disposableChanges = 0
        metadataChanged = 0
    }
    # Compare-LabInventory supplies relative inventory keys for edits, removals
    # and additions. Do not read the files or expose keys in the summary.
    $confirmed = $Profile -ge 1 -and $Profile -le 5
    if ($confirmed) {
        # A second account may appear after confirmation. A slot number alone
        # cannot distinguish its files from the original account's files.
        $account = $null
        foreach ($key in @($Original.Keys) + @($Diff)) {
            if ($key -match '\Asaves/Steam/([^/]+)/') {
                if ($null -ne $account -and $account -cne $Matches[1]) { $confirmed = $false; break }
                $account = $Matches[1]
            }
        }
    }
    $prefix = '\Asaves/(?:Steam/)?[^/]+/Saves/'
    $allowed = $prefix + '(?:Player' + $Profile + '(?:\.json(?:\.bak)?|/[^/].*|_[^/]+)' +
        '|FogOfWar/Player' + $Profile + '_[^/]+\.fow|ProfileThumbnails/Player' + $Profile + '\.png)\z'
    foreach ($key in $Diff) {
        if ($key -match '/ProfileMetadata\.json\z') { $result.metadataChanged++ }
        if ($key -notmatch '\Asaves/.+/Saves/(?:.*/)?Player[0-9]+') { continue }
        if ($confirmed -and $key -cmatch $allowed -and $key -notmatch '(?:^|/)\.{1,2}(?:/|$)|\\|//') {
            $result.disposableChanges++
        } elseif ($Original.Contains($key)) {
            $result.originalProfileFilesChanged++
        } else {
            $result.newProfileFiles++
        }
    }
    return $result
}
function Get-LabRun([string]$Root,[string]$Run) {
    if ($Run -cnotmatch '\A[0-9a-f]{32}\z') { throw 'Specify a valid private run ID.' }
    $path=Join-Path $Root $Run
    Assert-LabPath $path
    return $path
}
function Set-LabFile([string]$Path,[string]$Data) {
    # CreateNew prevents an interrupted or second operator from claiming an old run.
    $file=[IO.File]::Open($Path,'CreateNew','Write','None')
    try { $file.Write([Text.Encoding]::UTF8.GetBytes($Data)) } finally { $file.Dispose() }
}
function Assert-LabClosed {
    if (Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue) { throw 'Quit the game normally first.' }
}
function Get-LabTargets([string]$Game,[bool]$Scripted=$false) {
    $list=[ordered]@{
        'HillCrew.json'='UserData/HillCrew.json'
        'HillCrew.dll'='Mods/HillCrew.dll'
        'HillCrew.LiveProbe.dll'='Mods/HillCrew.LiveProbe.dll'
    }
    if ($Scripted) { $list['HillCrew.SoloTest.dll']='Mods/HillCrew.SoloTest.dll' }
    foreach ($key in @($list.Keys)) {
        $list[$key]=Join-Path $Game $list[$key]
        Assert-LabPath $list[$key]
    }
    return $list
}
function Assert-LabUnityArchive([string]$Path,$Inventory) {
    Assert-LabPath $Path
    $pending=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($key in $Inventory.Keys) {
        if ($key.StartsWith('saves/Unity/',[StringComparison]::Ordinal)) {[void]$pending.Add($key)}
    }
    $zip=[IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($item in $zip.Entries) {
            if (!$pending.Remove($item.FullName)) {throw 'Duplicate or unexpected Unity backup entry.'}
            $inputFile=$item.Open()
            try { $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputFile)) }
            finally { $inputFile.Dispose() }
            if ($hash -cne $Inventory[$item.FullName]) {throw 'Unity backup verification failed.'}
        }
        if ($pending.Count) {throw 'Incomplete Unity backup.'}
    } finally { $zip.Dispose() }
}

function Save-LabSnapshot($Sources,[string]$Base,[string]$Run,[switch]$AllowMissingMods,[switch]$PackUnity) {
    Assert-LabClosed
    $dir=Get-LabRun $Base $Run
    if (Test-Path -LiteralPath $dir) { throw 'Run already exists.' }
    [void][IO.Directory]::CreateDirectory($dir)
    $backup=Join-Path $dir 'backup'
    $zip=$null
    try {
        if ($PackUnity) {
            $target=Join-Path $dir 'Unity-files.zip'
            Assert-LabPath $target
            $zip=[IO.Compression.ZipFile]::Open($target,[IO.Compression.ZipArchiveMode]::Create)
        }
        $original=Get-LabInventory $Sources $backup -AllowMissingMods:$AllowMissingMods -UnityArchive $zip
    } finally { if ($zip) { $zip.Dispose() } }
    if ($PackUnity) { Assert-LabUnityArchive $target $original }
    Assert-LabClosed
    $verified=Get-LabInventory $Sources -AllowMissingMods:$AllowMissingMods
    if (@(Compare-LabInventory $original $verified).Count) { throw 'Game files changed during backup.' }
    Set-LabFile (Join-Path $dir 'before.json') ($original | ConvertTo-Json -Compress)
    return $original.Count
}
function Start-LabTrial($Sources,[string]$Base,[string]$Run,[string]$Game,$Artifacts) {
    Assert-LabClosed
    $dir=Get-LabRun $Base $Run
    $active=Join-Path $Base 'active.txt'
    $targets=Get-LabTargets $Game ($Artifacts.Contains('HillCrew.SoloTest.dll'))
    $manifest=Join-Path $dir 'before.json'
    $before=Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
    if (@(Compare-LabInventory $before (Get-LabInventory $Sources)).Count) { throw 'Installation or save changed. Start with a fresh backup.' }
    if ((Test-Path -LiteralPath $active) -or (Test-Path -LiteralPath (Join-Path $dir 'events.jsonl'))) { throw 'Use a new run after restoring the previous one.' }
    $lease=[ordered]@{install=[IO.Path]::GetFullPath($Game)}
    foreach ($name in $targets.Keys) {
        $dst=$targets[$name]
        if (Test-Path -LiteralPath $dst) { throw "A pre-existing $name must be kept. Use a clean lab install." }
        if (![IO.Directory]::Exists([IO.Path]::GetDirectoryName($dst))) { throw 'Prepare a compatible MelonLoader install first.' }
        $lease[$name]=Get-LabSha $Artifacts[$name]
    }
    Assert-LabClosed
    Set-LabFile (Join-Path $dir 'lease.json') ($lease|ConvertTo-Json -Compress)
    Set-LabFile $active $Run
    try {
        foreach ($name in $targets.Keys) {
            Assert-LabPath $targets[$name]
            [IO.File]::Copy($Artifacts[$name],$targets[$name])
            # A late, even identical collision belongs to the other writer.
            # Only a successful no-overwrite copy grants removal rights.
            Set-LabFile (Join-Path $dir "created-$name.txt") $Run
            if ((Get-LabSha $targets[$name]) -cne $lease[$name]) { throw 'Trial deployment changed.' }
        }
        Assert-LabClosed
        Set-LabFile (Join-Path $dir 'armed.txt') $Run
    } catch {
        Stop-LabTrial $Base $Run $Game
        throw
    }
}
function Stop-LabTrial([string]$Base,[string]$Run,[string]$Game) {
    Assert-LabClosed
    $dir=Get-LabRun $Base $Run
    $active=Join-Path $Base 'active.txt'
    $armed=Join-Path $dir 'armed.txt'
    Assert-LabPath $active
    Assert-LabPath $armed
    if ([IO.File]::ReadAllText($active) -cne $Run) { throw 'Another run owns the current lease.' }
    $lease=Get-Content -LiteralPath (Join-Path $dir 'lease.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($lease.install -ne [IO.Path]::GetFullPath($Game)) { throw 'This run belongs to a different installation.' }
    $targets=Get-LabTargets $Game ($lease.Contains('HillCrew.SoloTest.dll'))
    foreach ($name in @($targets.Keys)) {
        $created=Join-Path $dir "created-$name.txt"
        Assert-LabPath $created
        if (![IO.File]::Exists($created)) {
            if ([IO.File]::Exists($armed)) { throw 'Incomplete ownership record. Review this run.' }
            $targets.Remove($name)
        } elseif ([IO.File]::ReadAllText($created) -cne $Run) { throw 'File ownership changed.' }
    }
    if ([IO.File]::Exists($armed) -and [IO.File]::ReadAllText($armed) -cne $Run) { throw 'Arming file changed.' }
    [IO.File]::Delete($armed)
    foreach ($name in $targets.Keys) {
        $path=$targets[$name]
        if ((Test-Path -LiteralPath $path) -and (Get-LabSha $path) -cne $lease[$name]) { throw "Changed $name preserved. Review this run before continuing." }
    }
    Assert-LabClosed
    foreach ($name in $targets.Keys) {
        $path=$targets[$name]
        if ([IO.File]::Exists($path)) {
            Assert-LabPath $path
            if ((Get-LabSha $path) -cne $lease[$name]) { throw 'Trial file changed during cleanup.' }
            [IO.File]::Delete($path)
        }
    }
    [IO.File]::Delete($active)
    Set-LabFile (Join-Path $dir 'restored.txt') $Run
}
