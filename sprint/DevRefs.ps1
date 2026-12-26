#Requires -Version 7.0
# Read-only status by default. Capture a new immutable reference set from master.
# $r = & ./sprint/DevRefs.ps1; if ($r.Status -eq 'CURRENT') { & ./Check-Bindings.ps1 -GameDir $r.GameDir }
[CmdletBinding(DefaultParameterSetName='Discover')]
param(
    [Parameter(ParameterSetName='Discover')][string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\over the hill',
    [Parameter(ParameterSetName='Discover')][switch]$Capture,
    [Parameter(Mandatory,ParameterSetName='Offline')][ValidatePattern('^[0-9]+-[A-F0-9]{64}$')][string]$SnapshotKey
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$common = git --no-optional-locks -C $repo rev-parse --path-format=absolute --git-common-dir
if ($LASTEXITCODE) { throw 'Run the script from a crew worktree.' }
$common = [IO.Path]::GetFullPath($common)
$cache = Join-Path $common 'crew-refs'
if ([IO.Directory]::Exists($cache) -and ((Get-Item -LiteralPath $cache).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Refusing a linked cache directory.'
}
$game = [IO.Path]::GetFullPath($GameDir)
$loader = 'MelonLoader/net6'
$interop = 'MelonLoader/Il2CppAssemblies'
$required = @("$loader/MelonLoader.dll", "$loader/0Harmony.dll", "$loader/Il2CppInterop.Runtime.dll",
              "$interop/Assembly-CSharp.dll", "$interop/UnityEngine.PhysicsModule.dll",
              "$interop/UnityEngine.CoreModule.dll", "$interop/Unity.InputSystem.dll",
              "$interop/Il2CppFusion.Runtime.dll", "$interop/Il2CppCinemachine.dll",
              "$interop/UnityEngine.AnimationModule.dll")

function Open-SharedRead($path) {
    [IO.File]::Open($path, 'Open', 'Read', ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
}
function Read-SteamBuild {
    $path = [IO.Path]::GetFullPath((Join-Path $game '../../appmanifest_2929250.acf'))
    try {
        $reader = [IO.StreamReader]::new((Open-SharedRead $path))
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($text -match '"appid"\s+"2929250"' -and $text -match '"buildid"\s+"([1-9][0-9]*)"') {
            return $Matches[1]
        }
    } catch { return $null }
}
function Test-RunningGame {
    [bool](Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue)
}
function Get-RefInventory($root) {
    # Only approved roots and their managed dependencies. No directory-wide mod copies.
    foreach ($dir in 'MelonLoader', $loader, $interop) {
        if ((Get-Item -LiteralPath (Join-Path $root $dir)).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Linked reference directory rejected. $dir"
        }
    }
    $queue = [Collections.Generic.Queue[string]]::new()
    foreach ($file in $required) { $queue.Enqueue($file) }
    $hashes = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    while ($queue.Count) {
        $key = $queue.Dequeue()
        if ($hashes.ContainsKey($key)) { continue }
        $path = Join-Path $root $key
        if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked DLL rejected. $key" }
        $stream = Open-SharedRead $path
        $pe = $null
        try {
            $hashes[$key] = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
            $stream.Position = 0
            $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
            $md = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            if (!$md.IsAssembly) { throw "Invalid assembly. $key" }
            $parent = if ($key.StartsWith("$loader/")) { $loader } else { $interop }
            foreach ($ref in $md.AssemblyReferences) {
                $name = $md.GetString($md.GetAssemblyReference($ref).Name)
                if ($name -notmatch '^[\w.-]+$' -or $name -match 'Wheel[\W_]*Tun') { continue }
                $local = "$parent/$name.dll"
                if ([IO.File]::Exists((Join-Path $root $local))) { $queue.Enqueue($local) }
            }
        } finally {
            if ($pe) { $pe.Dispose() }
            $stream.Dispose()
        }
    }
    $hashes
}
function Get-RefManifest($root, $id) {
    $files = Get-RefInventory $root
    $json = [ordered]@{ Build = $id; Files = $files } | ConvertTo-Json -Depth 4 -Compress
    $bytes = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($json))
    try { $digest = (Get-FileHash -InputStream $bytes -Algorithm SHA256).Hash } finally { $bytes.Dispose() }
    @{ Key = "$id-$digest"; Json = $json; Files = $files }
}
function Assert-RefSet($root, $key) {
    if ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked cache entry rejected.' }
    $manifest = Get-RefManifest $root ($key.Split('-')[0])
    if ($manifest.Key -cne $key -or [IO.File]::ReadAllText((Join-Path $root 'manifest.json')) -cne $manifest.Json) {
        throw 'Reference manifest or content mismatch.'
    }
    $null = & (Join-Path $repo 'Check-Bindings.ps1') -GameDir $root
    if ($LASTEXITCODE -ne 0) { throw 'Binding metadata checks failed.' }
}
function Publish-RefSet {
    $manifest = Get-RefManifest $game $build
    $destination = Join-Path $cache $manifest.Key
    if ([IO.Directory]::Exists($destination)) { Assert-RefSet $destination $manifest.Key; return $destination }
    $stage = Join-Path $common ('.crew-refs-' + [guid]::NewGuid().ToString('N'))
    try {
        foreach ($dir in $loader, $interop) { [void][IO.Directory]::CreateDirectory((Join-Path $stage $dir)) }
        foreach ($key in $manifest.Files.Keys) {
            $inputFile = Open-SharedRead (Join-Path $game $key)
            try {
                $out = [IO.File]::Open((Join-Path $stage $key), 'CreateNew', 'Write')
                try { $inputFile.CopyTo($out) } finally { $out.Dispose() }
            } finally { $inputFile.Dispose() }
        }
        [IO.File]::WriteAllText((Join-Path $stage 'manifest.json'), $manifest.Json)
        Assert-RefSet $stage $manifest.Key
        if ((Get-RefManifest $game $build).Key -cne $manifest.Key -or (Read-SteamBuild) -ne $build -or (Test-RunningGame)) {
            throw 'Game started or source changed during capture. Retry after it settles.'
        }
        [void][IO.Directory]::CreateDirectory($cache)
        [IO.Directory]::Move($stage, $destination)
        $destination
    } finally {
        if ([IO.Directory]::Exists($stage) -and [IO.Path]::GetDirectoryName($stage) -eq $common -and
            [IO.Path]::GetFileName($stage) -match '^\.crew-refs-[a-f0-9]{32}$') { [IO.Directory]::Delete($stage, $true) }
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Offline') {
    # Do not examine live game files, running processes, or the Steam manifest in this mode.
    $selected = Join-Path $cache $SnapshotKey
    Assert-RefSet $selected $SnapshotKey
    $index = [IO.File]::ReadAllText((Join-Path $selected 'manifest.json')) | ConvertFrom-Json -AsHashtable
    foreach ($dir in $loader,$interop) {
        foreach ($item in Get-ChildItem -LiteralPath (Join-Path $selected $dir) -Force -File -Filter '*.dll') {
            if (!$index.Files.Contains("$dir/$($item.Name)")) { throw "Unlisted DLL in snapshot." }
        }
    }
    return [pscustomobject]@{ Status='VERIFIED'; Build=$index.Build; GameDir=$selected
        Key=$SnapshotKey; FileCount=$index.Files.Count }
}

$build = Read-SteamBuild
$source = if (Test-RunningGame) { 'RUNNING' }
          elseif ($required.Where({ ![IO.File]::Exists((Join-Path $game $_)) })) { 'MISSING' }
          else { 'PRESENT' }
$selected = $null
$notes = @()
$failed = $captureFailed = $false
if ($Capture) {
    if ((git --no-optional-locks -C $repo branch --show-current) -cne 'master') {
        $failed = $true; $notes += 'Switch to the master worktree for capture.'
    } elseif (!$build -or $source -ne 'PRESENT') {
        $notes += 'Capture skipped. A known Steam build, closed game and complete loader are required.'
    } else {
        try { $selected = Publish-RefSet; $notes += 'Verified the current source and snapshot.' }
        catch {
            $captureFailed = $true
            $source = 'UNVERIFIED'
            $build = Read-SteamBuild
            $notes += "Capture failed. Live references may be stale or incomplete. $($_.Exception.Message)"
        }
    }
}
if (!$selected -and [IO.Directory]::Exists($cache)) {
    $entries = Get-ChildItem -LiteralPath $cache -Directory | Where-Object Name -CMatch '^[0-9]+-[A-F0-9]{64}$' |
        Sort-Object @{Expression = { $_.Name.StartsWith("$build-") }}, LastWriteTimeUtc -Descending
    foreach ($entry in $entries) {
        try { Assert-RefSet $entry.FullName $entry.Name; $selected = $entry.FullName; break }
        catch { $notes += "Ignored invalid cache entry. $($_.Exception.Message)" }
    }
    if (!$selected -and $entries) { $failed = $true }
}
if ($captureFailed -and !$selected) { $failed = $true }
$status = if ($failed) { 'ERROR' } elseif (!$build) { 'UNVERIFIED' } elseif (!$selected) { 'BLOCKED' }
          elseif ([IO.Path]::GetFileName($selected).StartsWith("$build-")) { 'CURRENT' } else { 'STALE' }
if (!$selected) { $notes += 'No verified snapshot. Run ./sprint/DevRefs.ps1 -Capture from master when ready.' }
elseif ($status -eq 'CURRENT') { $notes += 'Cached metadata verified for this build. Runtime behavior remains untested.' }
else { $notes += 'Do not use this snapshot for current-build validation.' }
[pscustomobject]@{
    Status = $status; Build = $build; Source = $source; Cache = $cache
    GameDir = $selected; Message = $notes -join ' '
}
if ($failed) { exit 1 }
if ($status -ne 'CURRENT') { exit 2 }
exit 0
