#Requires -Version 7.2
# Exercise only the file transaction. Do not load the operator entry point.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Bundle.ps1')

# Override the process check in this script's scope before any transaction.
$script:checks = 0
$script:guardCalls = 0
$script:rejectAt = 0
$script:changeAt = 0
$script:change = $null
function Assert-LabClosed {
    $script:guardCalls++
    if ($script:guardCalls -eq $script:rejectAt) { throw 'Synthetic busy guard.' }
    if ($script:guardCalls -eq $script:changeAt) { & $script:change }
}
function Assert-Case($Condition,[string]$Label) {
    if (!$Condition) { throw "Failed synthetic transaction check. $Label" }
    $script:checks++
}
function Assert-Refusal([scriptblock]$Operation,[string]$Label) {
    $refused = $false
    try { $null = & $Operation } catch { $refused = $true }
    Assert-Case $refused $Label
}
function Set-Fixture([string]$Path,[string]$Value) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path,$Value)
}
function Test-Contents([string]$Path,[string]$Value) {
    [IO.File]::Exists($Path) -and [IO.File]::ReadAllText($Path) -ceq $Value
}

$clock = [Diagnostics.Stopwatch]::StartNew()
$parent = Join-Path $PSScriptRoot 'artifacts'
$root = Join-Path $parent ('native-' + [guid]::NewGuid().ToString('N'))
Assert-LabPath $root
$base = Join-Path $root 'lab'
$game = Join-Path $root 'mock installation'
$areas = [ordered]@{
    saves = Join-Path $root 'local profiles'
    data = Join-Path $game 'UserData'
    mods = Join-Path $game 'Mods'
    plugins = Join-Path $game 'Plugins'
    libraries = Join-Path $game 'UserLibs'
    loader = Join-Path $game 'version.dll'
    melon = Join-Path $game 'MelonLoader/net6/MelonLoader.dll'
    'cloud-1234' = Join-Path $root 'mock cloud/userdata/1234/2929250'
}
$save = Join-Path $areas.saves 'Mock/Saves/Player1.save'
$metadata = Join-Path $areas.saves 'Mock/ProfileMetadata.json'
$cache = Join-Path $areas['cloud-1234'] 'remotecache.vdf'
$remote = Join-Path $areas['cloud-1234'] 'remote/Player1.save'
$other = Join-Path $areas.mods 'Other.dll'
$targets = Get-LabTargets $game
$files = @{}
$run = '0123456789abcdef0123456789abcdef'
$old = '11111111111111111111111111111111'
$dir = Get-LabRun $base $run
$manifest = Join-Path $dir 'before.json'
$active = Join-Path $base 'active.txt'
$armed = Join-Path $dir 'armed.txt'
$events = Join-Path $dir 'events.jsonl'
$lease = Join-Path $dir 'lease.json'
function Assert-Unstaged {
    Assert-Case (![IO.File]::Exists($armed) -and ![IO.File]::Exists($active)) 'No arming or active lease'
    foreach ($path in $targets.Values) { Assert-Case (!(Test-Path -LiteralPath $path)) 'No staged file' }
}
function Start-Fixture { Start-LabTrial $areas $base $run $game $files }

function Test-NativeBundles {
    $store = Join-Path $root 'bundle lab'
    $revision = 'a' * 40
    $first = [guid]::NewGuid().ToString('N')
    $second = [guid]::NewGuid().ToString('N')
    $third = [guid]::NewGuid().ToString('N')
    $passive = Get-LabRun $store $first
    $scripted = Get-LabRun $store $second
    $incomplete = Get-LabRun $store $third
    $prod = Get-LabBundleFiles $passive $false
    $solo = Get-LabBundleFiles $scripted $true
    $selector = Join-Path $store 'passive.current'
    $manifest = Join-Path $passive 'manifest.json'
    Assert-Refusal { Get-LabBundle $root $false } 'Untrusted root rejected before reading bundle'
    Assert-Refusal { Read-LabBundle $store $revision $false } 'No selector means no staged bundle'
    foreach ($name in $prod.Keys) { Set-Fixture $prod[$name] "passive $name" }
    $pin = Publish-LabBundle $store $first $revision $false
    Assert-Case ((Get-LabSha $manifest) -ceq $pin -and (Test-Contents $selector "$first.$pin")) 'Selector pins exact manifest bytes'
    $paths = Read-LabBundle $store $revision $false
    Assert-Case ($paths -is [hashtable] -and $paths.Count -eq 2 -and
        $paths['HillCrew.dll'] -ceq $prod['HillCrew.dll'] -and
        $paths['HillCrew.LiveProbe.dll'] -ceq $prod['HillCrew.LiveProbe.dll']) 'Passive contains exactly two fixed paths'
    Assert-Refusal { Publish-LabBundle $store $first $revision $false } 'Bundle generation cannot be overwritten'
    Assert-Refusal { Read-LabBundle $store ('b'*40) $false } 'Different checkout revision refused'
    Assert-Refusal { Read-LabBundle $store $revision $true } 'Passive bundle is never a scripted fallback'
    Set-Fixture (Join-Path $incomplete 'plugin/HillCrew.dll') 'partial'
    Assert-Refusal { Publish-LabBundle $store $third $revision $false } 'Incomplete output cannot publish'
    Assert-Case (!(Test-Path -LiteralPath (Join-Path $incomplete 'manifest.json')) -and
        (Test-Contents $selector "$first.$pin")) 'Interrupted build preserves previous selection'
    foreach ($name in $solo.Keys) { Set-Fixture $solo[$name] "scripted $name" }
    $scriptPin = Publish-LabBundle $store $second $revision $true
    $activeFiles = Read-LabBundle $store $revision $true
    Assert-Case ($activeFiles.Count -eq 3 -and $activeFiles['HillCrew.SoloTest.dll'] -ceq $solo['HillCrew.SoloTest.dll'] -and
        $activeFiles['HillCrew.dll'] -cne $paths['HillCrew.dll']) 'Scripted and passive selections independent'
    foreach ($name in $activeFiles.Keys) {
        Assert-Case ([IO.Path]::IsPathFullyQualified($activeFiles[$name]) -and
            $activeFiles[$name] -ceq [IO.Path]::GetFullPath($activeFiles[$name])) 'Normalized absolute payload path'
        Set-Fixture $activeFiles[$name] 'mutated'
        Assert-Refusal { Read-LabBundle $store $revision $true } 'Every payload hash checked'
        Set-Fixture $activeFiles[$name] "scripted $name"
    }
    Set-Fixture (Join-Path $root 'artifacts/live/probe/HillCrew.LiveProbe.dll') 'different ordinary output'
    Set-Fixture (Join-Path $root 'tools/Plugin/bin/Release/net6.0/HillCrew.dll') 'different ordinary plugin'
    Set-Fixture (Join-Path $passive 'extra.dll') 'never stage'
    $verified = Read-LabBundle $store $revision $false
    Assert-Case ($verified.Count -eq 2 -and (Test-Contents $verified['HillCrew.dll'] 'passive HillCrew.dll')) 'No fallback to ordinary or unrelated outputs'
    Set-Fixture $selector "$second.$scriptPin"
    Assert-Refusal { Read-LabBundle $store $revision $false } 'Cross-mode selector substitution rejected'
    Set-Fixture $selector "../$first.$pin"
    Assert-Refusal { Read-LabBundle $store $revision $false } 'Selector cannot escape its root'
    Set-Fixture $selector "$first.$pin"
    $body = [IO.File]::ReadAllText($manifest)
    Set-Fixture $manifest ($body + ' ')
    Assert-Refusal { Read-LabBundle $store $revision $false } 'Changed manifest refused'
    Set-Fixture $manifest '{"files":{"HillCrew.dll":"../untrusted.dll"}}'
    Set-Fixture $selector "$first.$(Get-LabSha $manifest)"
    Assert-Refusal { Read-LabBundle $store $revision $false } 'Even a re-pinned manifest cannot select arbitrary paths'
    Set-Fixture $manifest $body
    Set-Fixture $selector "$first.$pin"
    $alias = Join-Path $store 'other.dll'
    $null = New-Item -ItemType HardLink -Path $alias -Target $prod['HillCrew.dll']
    try {
        Assert-Refusal { Read-LabBundle $store $revision $false } 'Hard-linked payload refused'
    } finally {
        [IO.File]::Delete($alias)
    }
}

function Test-ProfileGuards {
    $profiles = Join-Path $root 'profile guard'
    $steam = Join-Path $profiles 'Steam'
    $folder = Join-Path $steam 'synthetic-account/Saves'
    $meta = Join-Path $folder 'ProfileMetadata.json'
    $selected = Join-Path $folder 'Player5.json'
    $valid = '{"LastSelectedProfile":"Player5"}'
    [void][IO.Directory]::CreateDirectory($steam)
    Assert-Refusal { Assert-LabProfile $profiles 5 } 'Account required'
    Set-Fixture $meta $valid
    Assert-Refusal { Assert-LabProfile $profiles 5 } 'Missing profile file'
    Set-Fixture $selected 'synthetic-private-content'
    Assert-Case (@(Assert-LabProfile $profiles 5).Count -eq 0) 'Exact profile verified silently'
    foreach ($number in 0,-1,6,50) {
        Assert-Refusal { Assert-LabProfile $profiles $number } 'Invalid slot refused'
    }
    Set-Fixture (Join-Path $folder 'Player1.json') '{}'
    Assert-Refusal { Assert-LabProfile $profiles 1 } 'Different existing profile selected'
    Set-Fixture $meta '{"LastSelectedProfile":"Player1","other":5}'
    Assert-Case (@(Assert-LabProfile $profiles 1).Count -eq 0) 'Slot one accepted'
    foreach ($text in @(
        '{}','{"LastSelectedProfile":5}','{"LastSelectedProfile":"5"}','{"LastSelectedProfile":"player5"}',
        '{"LastSelectedProfile":"Player50"}','{"LastSelectedProfile":"Player5 "}',
        '{"LastSelectedProfile":null}','{"LastSelectedProfile":["Player5"]}',
        '{"LastSelectedProfile":"Player1","LastSelectedProfile":"Player5"}',
        '{"lastselectedprofile":"Player5"}','[{"LastSelectedProfile":"Player5"}]','synthetic-private-content'
    )) {
        Set-Fixture $meta $text
        $failure = ''
        try { Assert-LabProfile $profiles 5 } catch { $failure = $_.Exception.Message }
        Assert-Case ($failure -and !$failure.Contains($profiles) -and $failure -notmatch 'synthetic-') 'Exact metadata required without private errors'
    }
    Set-Fixture $meta $valid
    $linked = Join-Path $root 'linked profiles'
    $link = Join-Path $linked 'Steam'
    [void][IO.Directory]::CreateDirectory($linked)
    $kind = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
    $null = New-Item -ItemType $kind -Path $link -Target $steam
    try {
        Assert-Refusal { Assert-LabProfile $linked 5 } 'Linked Steam directory refused'
    } finally {
        [IO.Directory]::Delete($link)
    }
    $aliasFile = Join-Path $profiles 'alias'
    foreach ($target in $meta,$selected) {
        $null = New-Item -ItemType HardLink -Path $aliasFile -Target $target
        try {
            Assert-Refusal { Assert-LabProfile $profiles 5 } 'Hard-linked metadata or profile refused'
        } finally {
            [IO.File]::Delete($aliasFile)
        }
    }
    [void][IO.Directory]::CreateDirectory((Join-Path $steam 'second-account'))
    Assert-Refusal { Assert-LabProfile $profiles 5 } 'Multiple account directories refused'
    Assert-Case (Test-Contents $selected 'synthetic-private-content') 'Profile validation is read only'
}

function Test-ProfileDiff {
    $prefix = 'saves/Steam/synthetic-account/Saves/'
    $baseline = [ordered]@{}
    $current = [ordered]@{}
    foreach ($name in 'Player1.json','Player2/save.bin','Player50.json','Player5.json','Player5.json.bak',
        'Player5/regions/chunk','Player5_settings','ProfileMetadata.json') {
        $baseline[$prefix+$name] = 'old'
        $current[$prefix+$name] = 'changed'
    }
    $current.Remove($prefix+'Player2/save.bin')
    foreach ($name in 'Player5/new','Player5_preview.png','Player50_backup','Player4.json',
        'Player5.json.tmp','folder/Player5.json','player5_preview.jpg','Player5/../Player1.json') {
        $current[$prefix+$name] = 'new'
    }
    $current['mods/Player5.json'] = 'mod'
    $current['cloud-1234/remote/Player4.json'] = 'cloud'
    $changes = @(Compare-LabInventory $baseline $current)
    $normal = Get-LabProfileDiff $baseline $changes
    Assert-Case ($normal.originalProfileFilesChanged -eq 7 -and $normal.newProfileFiles -eq 8 -and
        $normal.disposableChanges -eq 0 -and $normal.metadataChanged -eq 1) 'No automatic disposable slot'
    $slot = Get-LabProfileDiff $baseline $changes 5
    $images = Get-LabProfileDiff $baseline @(($prefix+'FogOfWar/Player5_Area.fow'),
        ($prefix+'ProfileThumbnails/Player5.png'),($prefix+'FogOfWar/Player50_Area.fow')) 5
    Assert-Case ($images.disposableChanges -eq 2 -and $images.newProfileFiles -eq 1) 'Only confirmed map and thumbnail changes'
    Assert-Case ($slot.originalProfileFilesChanged -eq 3 -and $slot.newProfileFiles -eq 6 -and
        $slot.disposableChanges -eq 6 -and $slot.metadataChanged -eq 1) 'Existing, deleted, new and disposable files counted separately'
    $otherSlot = Get-LabProfileDiff $baseline $changes 1
    Assert-Case ($otherSlot.originalProfileFilesChanged -eq 6 -and $otherSlot.newProfileFiles -eq 8 -and
        $otherSlot.disposableChanges -eq 1) 'Only the confirmed slot is disposable'
    $newAccount = Get-LabProfileDiff $baseline ($changes + 'saves/Steam/another/Saves/Player5.json') 5
    Assert-Case ($newAccount.originalProfileFilesChanged -eq 7 -and $newAccount.newProfileFiles -eq 9 -and
        $newAccount.disposableChanges -eq 0) 'A slot in a second account is never implicitly disposable'
    $invalid = Get-LabProfileDiff $baseline ($prefix+'Player50.json') 50
    Assert-Case ($invalid.originalProfileFilesChanged -eq 1 -and $invalid.disposableChanges -eq 0) 'Out-of-range slot grants no exemption'
    $empty = Get-LabProfileDiff $baseline @() 5
    Assert-Case (@($empty.PSObject.Properties).Count -eq 4 -and
        @($empty.PSObject.Properties | Where-Object { $_.Value -isnot [int] -or $_.Value -ne 0 }).Count -eq 0) 'Only four integer counts returned'
}

# Build a link wholly inside the synthetic lab. Never recurse into it on cleanup.
function Test-FixtureLink {
    $junction = Join-Path $areas.plugins 'link'
    $kind = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
    $null = New-Item -ItemType $kind -Path $junction -Target $areas.saves
    try {
        Assert-Refusal { Assert-LabPath (Join-Path $junction 'Mock/Saves/Player1.save') } 'Linked ancestor rejected'
        Assert-Refusal { Get-LabFiles $areas.plugins } 'Nested link rejected during enumeration'
        Assert-Refusal { Get-LabInventory $areas } 'Linked inventory rejected'
        Assert-Refusal { Get-LabInventory $areas -AllowMissingMods } 'Optional roots still reject links'
    } finally {
        [IO.Directory]::Delete($junction)
    }
    Assert-Case (Test-Contents $save 'original profile') 'Link target unchanged'
}

function Test-PackedUnity {
    $inputRoot = Join-Path $root 'runtime inventories'
    $store = Join-Path $root 'packed runs'
    $sources = [ordered]@{ saves=$inputRoot }
    $tag = 'saves/Unity/Session/a'
    Set-Fixture "$inputRoot/Unity/Session/a" 'tiny'
    Set-Fixture "$inputRoot/Unity/Session/blank" ''
    Set-Fixture "$inputRoot/Unity/level two/ñ" 'b'
    Set-Fixture "$inputRoot/Unity-other/config" 'plain'
    Set-Fixture "$inputRoot/Mock/Saves/Player1.save" 'always loose'
    $plain = [guid]::NewGuid().ToString('N')
    $packed = [guid]::NewGuid().ToString('N')
    $n = Save-LabSnapshot $sources $store $plain
    $p = Save-LabSnapshot $sources $store $packed -PackUnity
    $before = Get-Content -LiteralPath "$store/$plain/before.json" -Raw | ConvertFrom-Json -AsHashtable
    $after = Get-Content -LiteralPath "$store/$packed/before.json" -Raw | ConvertFrom-Json -AsHashtable
    $archive = "$store/$packed/Unity-files.zip"
    Assert-Case ($n -eq 5 -and $p -eq $n -and @(Compare-LabInventory $before $after).Count -eq 0) 'Packed inventory matches the loose backup'
    Assert-Case ((Test-Contents "$store/$plain/backup/$tag" 'tiny') -and !(Test-Path -LiteralPath "$store/$packed/backup/$tag") -and
        (Test-Contents "$store/$packed/backup/saves/Unity-other/config" 'plain') -and
        (Test-Contents "$store/$packed/backup/saves/Mock/Saves/Player1.save" 'always loose')) 'Pack only the exact Unity directory under saves'
    Assert-Case ($after[$tag] -ceq (Get-LabSha "$inputRoot/Unity/Session/a")) 'Packed entries retain their ordinary SHA256 inventory keys'
    Assert-LabUnityArchive $archive $before
    $missing = $before.Clone()
    $missing.Remove($tag)
    Assert-Refusal { Assert-LabUnityArchive $archive $missing } 'Unexpected packed file rejected'
    $missing[$tag] = $before[$tag]
    $missing['saves/Unity/extra'] = $before[$tag]
    Assert-Refusal { Assert-LabUnityArchive $archive $missing } 'Incomplete archive rejected'
    $after[$tag] = $before['saves/Unity/Session/blank']
    Assert-Refusal { Assert-LabUnityArchive $archive $after } 'Packed file checksum mismatch rejected'
    $update = [IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Update)
    try { [void]$update.CreateEntry($tag) } finally { $update.Dispose() }
    Assert-Refusal { Assert-LabUnityArchive $archive $before } 'Duplicate entries rejected'
    Set-Fixture $archive 'damaged'
    Assert-Refusal { Assert-LabUnityArchive $archive $before } 'Unreadable archive rejected'
    Assert-Refusal { Assert-LabUnityArchive "$store/$plain/Unity-files.zip" $before } 'Missing archive rejected'
    $late = [guid]::NewGuid().ToString('N')
    $script:changeAt = $script:guardCalls + 2
    $script:change = { Set-Fixture "$inputRoot/Unity/Session/a" 'changed' }
    Assert-Refusal { Save-LabSnapshot $sources $store $late -PackUnity } 'Runtime change during capture cancels the snapshot'
    Assert-Case ((Test-Contents "$inputRoot/Unity/Session/a" 'changed') -and ![IO.File]::Exists("$store/$late/before.json")) 'Unsealed backup preserves the new bytes'
}

function Test-OptionalMods {
    $install = Join-Path $root 'unmodded game'
    $store = Join-Path $root 'backup only'
    [void][IO.Directory]::CreateDirectory($install)
    $sources = [ordered]@{
        saves=$areas.saves; 'cloud-1234'=$areas['cloud-1234']
        mods=Join-Path $install 'Mods'
        data=Join-Path $install 'UserData'
        plugins=Join-Path $install 'Plugins'
        libraries=Join-Path $install 'UserLibs'
        loader=Join-Path $install 'version.dll'
        melon=Join-Path $install 'MelonLoader/net6/MelonLoader.dll'
    }
    $id = [guid]::NewGuid().ToString('N')
    $count = Save-LabSnapshot $sources $store $id -AllowMissingMods
    $before = Get-Content -LiteralPath "$store/$id/before.json" -Raw | ConvertFrom-Json -AsHashtable
    Assert-Case ($count -eq 4 -and $before.Count -eq 4 -and
        (Test-Contents "$store/$id/backup/saves/Mock/Saves/Player1.save" 'original profile') -and
        (Test-Contents "$store/$id/backup/cloud-1234/remote/Player1.save" 'cloud copy')) 'Clean install still backs up profiles and cloud'
    Assert-Case (@(Get-ChildItem -Force -LiteralPath $install).Count -eq 0) 'Backup does not create missing mod paths'
    Assert-Case (@(Compare-LabInventory $before (Get-LabInventory $sources -AllowMissingMods)).Count -eq 0) 'Clean Status unchanged'
    Assert-Refusal { Assert-LabMelon $sources.melon } 'Absent loader blocks staging'
    Assert-Refusal { Start-LabTrial $sources $store $id $install $files } 'Missing paths still block native staging'
    foreach ($key in 'saves','cloud-1234','unknown') {
        $missing = @{}
        $missing[$key] = Join-Path $install 'missing'
        Assert-Refusal { Get-LabInventory $missing -AllowMissingMods } 'Only listed mod locations may be absent'
    }
    Assert-Refusal { Get-LabInventory @{mods=$save} -AllowMissingMods } 'Unexpected file in place of a mod folder refused'
    Assert-Refusal { Get-LabInventory @{melon=$install} -AllowMissingMods } 'Directory in place of the runtime refused'
    $late = [guid]::NewGuid().ToString('N')
    $wheel = Join-Path $sources.mods 'WheelTuning.dll'
    $script:changeAt = $script:guardCalls + 2
    $script:change = { Set-Fixture $wheel 'other mod' }
    Assert-Refusal { Save-LabSnapshot $sources $store $late -AllowMissingMods } 'Mod added during backup rejected'
    Assert-Case ((Test-Contents $wheel 'other mod') -and ![IO.File]::Exists("$store/$late/before.json")) 'Concurrent addition kept without sealing backup'

    Add-Type -TypeDefinition '[assembly: System.Reflection.AssemblyVersion("0.7.2.0")] internal class MockOutdatedLoader {}' -OutputAssembly $sources.loader
    Set-Fixture (Join-Path $sources.data 'Other.cfg') 'config'
    Set-Fixture (Join-Path $sources.libraries 'Helper.dll') 'library'
    Set-Fixture (Join-Path $sources.plugins 'Other.dll') 'plugin'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($sources.melon))
    Add-Type -TypeDefinition '[assembly: System.Reflection.AssemblyVersion("0.7.3.0")] internal class MockLoader {}' -OutputAssembly $sources.melon
    Assert-Case (@(Assert-LabMelon $sources.melon).Count -eq 0) 'Pinned runtime version accepted'
    Assert-Refusal { Assert-LabMelon $sources.loader } 'Outdated runtime refused for staging'
    $added = @(Compare-LabInventory $before (Get-LabInventory $sources -AllowMissingMods))
    Assert-Case ($added.Count -eq 6 -and 'mods/WheelTuning.dll' -in $added -and 'melon/MelonLoader.dll' -in $added -and
        'loader/version.dll' -in $added -and 'data/Other.cfg' -in $added) 'Status detects files in previously absent locations'
    Assert-Refusal { Start-LabTrial $sources $store $id $install $files } 'Loader changes require a fresh snapshot before staging'
    $loaded = [guid]::NewGuid().ToString('N')
    $count = Save-LabSnapshot $sources $store $loaded -AllowMissingMods
    $present = Get-Content -LiteralPath "$store/$loaded/before.json" -Raw | ConvertFrom-Json -AsHashtable
    Assert-Case ($count -eq 10 -and (Get-LabSha "$store/$loaded/backup/melon/MelonLoader.dll") -ceq (Get-LabSha $sources.melon)) 'Installed loader backed up by digest'
    foreach ($file in $sources.loader,$sources.melon,$wheel) { [IO.File]::Delete($file) }
    $removed = @(Compare-LabInventory $present (Get-LabInventory $sources -AllowMissingMods))
    Assert-Case ($removed.Count -eq 3 -and 'mods/WheelTuning.dll' -in $removed -and 'loader/version.dll' -in $removed -and
        'melon/MelonLoader.dll' -in $removed) 'Status detects loader and mod removal'
}

function Test-FileOwnership {
    # A matching digest alone cannot tell a file we created from another copy.
    # Exercise both cases even when one fails, using independent synthetic leases.
    $issues = [Collections.Generic.List[string]]::new()
    $testBase = Join-Path $root 'interrupted-lease'
    $id = [guid]::NewGuid().ToString('N')
    $null = Save-LabSnapshot $areas $testBase $id
    $script:changeAt = $script:guardCalls + 2
    $script:change = { Set-Fixture $targets['HillCrew.LiveProbe.dll'] 'synthetic HillCrew.LiveProbe.dll' }
    Assert-Refusal { Start-LabTrial $areas $testBase $id $game $files } 'Late collision rejected'
    if (!(Test-Contents $targets['HillCrew.LiveProbe.dll'] 'synthetic HillCrew.LiveProbe.dll')) {
        $issues.Add('Rollback removed a byte-identical file created by another writer during staging')
    }

    $testBase = Join-Path $root 'bound-lease'
    $id = [guid]::NewGuid().ToString('N')
    $install = Join-Path $root 'second installation'
    $foreign = Join-Path $root 'unrelated installation'
    $expected = Get-LabTargets $install
    $unowned = Get-LabTargets $foreign
    $sources = @{mods=Join-Path $install 'Mods'; data=Join-Path $install 'UserData'}
    Set-Fixture (Join-Path $sources.mods 'Other.dll') 'unowned'
    Set-Fixture (Join-Path $sources.data 'Other.json') '{}'
    foreach ($name in $unowned.Keys) { Set-Fixture $unowned[$name] "synthetic $name" }
    $null = Save-LabSnapshot $sources $testBase $id
    Start-LabTrial $sources $testBase $id $install $files
    $refused = $false
    try { Stop-LabTrial $testBase $id $foreign } catch { $refused = $true }
    $untouched = $refused -and (Test-Contents (Join-Path $testBase 'active.txt') $id)
    foreach ($name in $expected.Keys) {
        $untouched = $untouched -and (Test-Contents $expected[$name] "synthetic $name") -and
            (Test-Contents $unowned[$name] "synthetic $name")
    }
    if (!$untouched) { $issues.Add('Restore accepted a different installation with identical target bytes') }
    if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
    $script:checks += 2
}

try {
    Test-NativeBundles
    Test-ProfileGuards
    Test-ProfileDiff
    Set-Fixture $save 'original profile'
    Set-Fixture $metadata '{"selected":1}'
    Set-Fixture $cache '"2929250" { "syncstate" "1" }'
    Set-Fixture $remote 'cloud copy'
    Set-Fixture $other 'another mod'
    Set-Fixture (Join-Path $areas.data 'Other.json') '{}'
    Set-Fixture (Join-Path $areas.plugins 'Other.dll') 'other plugin'
    Set-Fixture (Join-Path $areas.libraries 'Helper.dll') 'other library'
    Set-Fixture $areas.loader 'test loader stub'
    Set-Fixture $areas.melon 'test runtime stub'
    foreach ($name in $targets.Keys) {
        $files[$name] = Join-Path $root "build/$name"
        Set-Fixture $files[$name] "synthetic $name"
    }

    Assert-Refusal { Get-LabRun $base '../escape' } 'Relative run rejected'
    Assert-Refusal { Get-LabRun $base $run.ToUpperInvariant() } 'Noncanonical run rejected'
    Assert-Refusal { Assert-LabPath 'relative' } 'Relative area rejected'
    $script:rejectAt = $script:guardCalls + 1
    Assert-Refusal { Save-LabSnapshot $areas $base $run } 'Busy backup rejected'
    Assert-Case ($script:guardCalls -eq 1 -and !(Test-Path -LiteralPath $dir)) 'Mock guard before backup'
    Assert-Refusal { Start-Fixture } 'Missing snapshot rejected'
    Assert-Unstaged
    Test-FixtureLink
    Test-OptionalMods
    Test-PackedUnity

    # Simulate a writer between the first copy and the second inventory.
    $changing = [guid]::NewGuid().ToString('N')
    $script:changeAt = $script:guardCalls + 2
    $script:change = { Set-Fixture $save 'new progress' }
    Assert-Refusal { Save-LabSnapshot $areas $base $changing } 'Concurrent save mutation rejected'
    Assert-Case (Test-Contents $save 'new progress') 'Changed progress retained'
    Assert-Case (!(Test-Path -LiteralPath (Join-Path $base "$changing/before.json"))) 'No partial backup manifest'
    Set-Fixture $save 'original profile'

    $count = Save-LabSnapshot $areas $base $run
    $original = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
    Assert-Case ($count -eq 10 -and $original.Count -eq 10) 'Complete before manifest'
    foreach ($key in 'saves/Mock/Saves/Player1.save','saves/Mock/ProfileMetadata.json',
        'cloud-1234/remotecache.vdf','cloud-1234/remote/Player1.save','loader/version.dll','melon/MelonLoader.dll') {
        Assert-Case ($original.Contains($key)) 'Manifest includes profiles, cloud and single-file areas'
    }
    foreach ($key in $original.Keys) {
        $copy = Join-Path $dir "backup/$key"
        Assert-Case ((Get-LabSha $copy) -ceq $original[$key]) 'Backup matches manifest'
    }
    $beforeHash = Get-LabSha $manifest
    Assert-Refusal { Save-LabSnapshot $areas $base $run } 'Run cannot be reused'
    Assert-Case ((Get-LabSha $manifest) -ceq $beforeHash) 'Snapshot immutable on retry'
    $savedManifest = [IO.File]::ReadAllText($manifest)
    Set-Fixture $manifest '{}'
    Assert-Refusal { Start-Fixture } 'Incomplete before manifest rejected'
    Set-Fixture $manifest $savedManifest
    Assert-Case ((Get-LabSha $manifest) -ceq $beforeHash) 'Fixture restored exact manifest'
    $script:rejectAt = $script:guardCalls + 2
    Assert-Refusal { Start-Fixture } 'Second staging guard blocks deployment'
    Assert-Unstaged

    Set-Fixture $cache 'changed cloud metadata'
    $diff = @(Compare-LabInventory $original (Get-LabInventory $areas))
    Assert-Case ($diff.Count -eq 1 -and $diff[0] -ceq 'cloud-1234/remotecache.vdf') 'Cloud change isolated'
    Assert-Refusal { Start-Fixture } 'Cloud drift blocks staging'
    Assert-Case (Test-Contents $cache 'changed cloud metadata') 'No cloud repair'
    Set-Fixture $cache '"2929250" { "syncstate" "1" }'
    Set-Fixture $events '{}'
    Assert-Refusal { Start-Fixture } 'Stale evidence rejected'
    Remove-Item -LiteralPath $events
    Set-Fixture $active $old
    Assert-Refusal { Start-Fixture } 'Concurrent staging rejected'
    Assert-Case (Test-Contents $active $old) 'Other active token preserved'
    Remove-Item -LiteralPath $active
    Assert-Case (![IO.File]::Exists($lease)) 'No lease written by a refused stage'
    Assert-Unstaged

    Start-Fixture
    Assert-Case ((Test-Contents $active $run) -and (Test-Contents $armed $run) -and
        (Get-Item -LiteralPath $armed).Length -eq 32) 'Exact arming bytes and active token'
    $owned = Get-Content -LiteralPath $lease -Raw | ConvertFrom-Json -AsHashtable
    foreach ($name in $targets.Keys) {
        Assert-Case ($owned[$name] -ceq (Get-LabSha $files[$name]) -and
            $owned[$name] -ceq (Get-LabSha $targets[$name])) 'Staged file and lease match source'
    }
    Assert-Refusal { Stop-LabTrial $base $old $game } 'Wrong run cannot restore'
    Assert-Case (Test-Contents $armed $run) 'Wrong run cannot disarm'
    $script:rejectAt = $script:guardCalls + 1
    Assert-Refusal { Stop-LabTrial $base $run $game } 'Busy restore rejected'
    Assert-Case (Test-Contents $active $run) 'Lease remains active during busy restore'
    Set-Fixture $armed $old
    Assert-Refusal { Stop-LabTrial $base $run $game } 'Changed arming token rejected'
    Assert-Case (Test-Contents $armed $old) 'Changed arming token preserved'
    Set-Fixture $armed $run

    $changed = $targets['HillCrew.LiveProbe.dll']
    Set-Fixture $changed 'externally changed'
    Assert-Refusal { Stop-LabTrial $base $run $game } 'Changed staged file rejected'
    Assert-Case ((Test-Contents $changed 'externally changed') -and (Test-Contents $active $run)) 'Edited artifact protected'
    Assert-Case ((Test-Path -LiteralPath $targets['HillCrew.json']) -and
        (Test-Path -LiteralPath $targets['HillCrew.dll'])) 'No partial deletion before conflict'
    Set-Fixture $changed 'synthetic HillCrew.LiveProbe.dll'
    Stop-LabTrial $base $run $game
    Assert-Unstaged
    Assert-Case (Test-Contents (Join-Path $dir 'restored.txt') $run) 'Restore acknowledged'
    Assert-Case (@(Compare-LabInventory $original (Get-LabInventory $areas)).Count -eq 0) 'All original files unchanged'
    Assert-Case ((Test-Contents $other 'another mod') -and (Test-Contents $save 'original profile') -and
        (Test-Contents $remote 'cloud copy')) 'Unowned mod and save copies retained'
    Assert-Refusal { Start-Fixture } 'Restored run cannot be rearmed'
    Assert-Refusal { Stop-LabTrial $base $run $game } 'Second restore does not claim files'
    Assert-Unstaged

    # A pre-existing file is unowned even when byte-identical to a proposed copy.
    $busy = [guid]::NewGuid().ToString('N')
    Set-Fixture $changed 'synthetic HillCrew.LiveProbe.dll'
    $null = Save-LabSnapshot $areas $base $busy
    Assert-Refusal { Start-LabTrial $areas $base $busy $game $files } 'Target collision rejected before first copy'
    Assert-Case (Test-Contents $changed 'synthetic HillCrew.LiveProbe.dll') 'Pre-existing target preserved'
    Assert-Case (!(Test-Path -LiteralPath $active) -and !(Test-Path -LiteralPath $targets['HillCrew.json']) -and
        !(Test-Path -LiteralPath $targets['HillCrew.dll'])) 'Collision left no partial deployment'
    Remove-Item -LiteralPath $changed

    # Remove an input after hashing it so an actual copy fails partway through.
    $interrupted = [guid]::NewGuid().ToString('N')
    $null = Save-LabSnapshot $areas $base $interrupted
    $script:changeAt = $script:guardCalls + 2
    $script:change = { Remove-Item -LiteralPath $files['HillCrew.LiveProbe.dll'] }
    Assert-Refusal { Start-LabTrial $areas $base $interrupted $game $files } 'Copy failure propagates'
    Assert-Case (!(Test-Path -LiteralPath $files['HillCrew.LiveProbe.dll'])) 'Fault injection reached'
    Assert-Case (!(Test-Path -LiteralPath (Join-Path $base "$interrupted/armed.txt"))) 'Interrupted run never armed'
    Assert-Unstaged
    Assert-Case (@(Compare-LabInventory $original (Get-LabInventory $areas)).Count -eq 0) 'Earlier copies rolled back'
    Set-Fixture $files['HillCrew.LiveProbe.dll'] 'synthetic HillCrew.LiveProbe.dll'

    # Restore only owns the staged files. New player progress and cloud metadata survive.
    $progress = [guid]::NewGuid().ToString('N')
    $null = Save-LabSnapshot $areas $base $progress
    Start-LabTrial $areas $base $progress $game $files
    $added = Join-Path $areas.saves 'Mock/Saves/Player2.save'
    Set-Fixture $added 'disposable slot'
    Set-Fixture $metadata '{"selected":2}'
    Set-Fixture $cache '"2929250" { "syncstate" "2" }'
    Stop-LabTrial $base $progress $game
    $diff = @(Compare-LabInventory $original (Get-LabInventory $areas))
    Assert-Case ($diff.Count -eq 3 -and 'saves/Mock/ProfileMetadata.json' -in $diff -and
        'saves/Mock/Saves/Player2.save' -in $diff -and 'cloud-1234/remotecache.vdf' -in $diff) 'Only expected save and cloud changes'
    Assert-Case ((Test-Contents $save 'original profile') -and (Test-Contents $added 'disposable slot') -and
        (Test-Contents $metadata '{"selected":2}') -and (Test-Contents $cache '"2929250" { "syncstate" "2" }')) 'Progress never rolled back'

    Test-FileOwnership
    'PASS {0} synthetic native transaction checks in {1:n2}s' -f $script:checks,$clock.Elapsed.TotalSeconds
} finally {
    if (Test-Path -LiteralPath $root -PathType Container) {
        $resolved = (Resolve-Path -LiteralPath $root).Path
        if ($resolved -cne $root -or (Split-Path -Parent $resolved) -cne $parent -or
            (Split-Path -Leaf $resolved) -cnotmatch '^native-[0-9a-f]{32}$') { throw 'Unexpected synthetic path.' }
        $null = Get-LabFiles $resolved
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
