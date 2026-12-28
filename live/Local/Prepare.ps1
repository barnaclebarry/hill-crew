#Requires -Version 7.2
# Copy only the verified cache. Never make hard links to a Steam installation.
[CmdletBinding()]
param([switch]$BuildOnly,[switch]$Full,[ValidateRange(2,4)][int]$Windows=2)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'The local field lab requires Windows.' }
. "$PSScriptRoot/../Native/Transaction.ps1"
$pinned=Join-Path $PSScriptRoot 'inventory.json'
$stamp=Join-Path $PSScriptRoot 'assets.json'
$checked=@{}
if ([IO.File]::Exists($pinned)) {
    if ($Windows -ne 2) { throw 'Extra fleet windows require a development checkout.' }
    $releaseRoot=[IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'HillCrew/Field/27598189/launcher'))
    $folder=([IO.DirectoryInfo]$PSScriptRoot).Parent.Parent
    if ($folder.Parent.FullName -ine $releaseRoot -or $folder.Name -cnotmatch '^[a-f0-9]{40}$') {
        throw 'Unexpected pinned inventory in a source checkout.'
    }
    if (!$Full -and [IO.File]::Exists($stamp)) {
        Assert-LabPath $stamp
        $checked=Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json -AsHashtable
    }
    # A desktop deployment has a private copy of the validated game inventory.
    # It needs neither a mutable development branch nor a currently installed loader.
    Assert-LabPath $pinned
    $inventory = Get-Content -LiteralPath $pinned -Raw | ConvertFrom-Json -AsHashtable
    $cache = $null
} else {
    . "$PSScriptRoot/../Lab/Support.ps1"
    $cache = & "$PSScriptRoot/../Lab/Prepare.ps1"
    # Reuse only the non-executable assets already verified for this snapshot.
    # Do not read or write the deployed launcher's own stamp file here.
    $stamp=Join-Path $env:LOCALAPPDATA ("HillCrew/Field/27598189/assets-"+[IO.Path]::GetFileName($cache)+".json")
    Assert-LabPath $stamp
    if (!$Full -and [IO.File]::Exists($stamp) -and [IO.FileInfo]::new($stamp).Length -lt 8388608) {
        try {
            $known=Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json -AsHashtable -Depth 2
            if ($known -is [Collections.IDictionary]) { $checked=$known }
        } catch { $checked=@{} }
    }
    Assert-LabSnapshot $cache -FieldAssets $checked
    $inventory = Get-Content -LiteralPath "$cache/inventory.json" -Raw | ConvertFrom-Json -AsHashtable
}
if ($inventory['game/UserLibs/JoofOTHFramework.dll'] -cne '96B714EDED7E8619A75F1738B516FB77AB0F088294F3A1082CA05D74521D7BD8') {
    throw 'Local co-op requires the matching framework. Refresh the lab snapshot with the new dependency.'
}
if ($inventory['game/GameAssembly.dll'] -cne 'C9C930ED21F2B925179C6FD0F4B17D27DA8BB44966F1783F19597FA9C4D2282B' -or
    $inventory['game/over the hill_Data/il2cpp_data/Metadata/global-metadata.dat'] -cne 'DED131275E3719593C39B3DAB1F8EEBAB0A0A905751CB038BC6F20A69C2AED64' -or
    $inventory['game/over the hill_Data/Plugins/x86_64/steam_api64.dll'] -cne 'E082BF5C9F881C822B1540A76B74F9D15E18019A73EBD206A559595BADCB7F65') {
    throw 'Unsupported game or Steam library. Use the stock Windows build 27598189.'
}
if ($BuildOnly) { return $cache }
Assert-LabClosed
$root = Join-Path $env:LOCALAPPDATA 'HillCrew/Field/27598189'
Assert-LabPath $root
[void][IO.Directory]::CreateDirectory($root)
$slots=@('Host','Guest','Third','Fourth')
foreach ($role in $slots[0..($Windows-1)]) {
    $target=Join-Path $root $role
    Assert-LabPath $target
    if (!(Test-Path -LiteralPath $target)) {
        if (!$cache) { throw "Private $role copy missing. Recreate the shortcut from the development checkout." }
        $scratch = Join-Path $root ("preparing-"+[guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($scratch)
        foreach ($key in $inventory.Keys) {
            if (!$key.StartsWith('game/')) { continue }
            $dest = Join-Path $scratch $key.Substring(5)
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
            [IO.File]::Copy((Join-Path $cache $key),$dest)
        }
        [IO.File]::WriteAllText("$scratch/steam_appid.txt",'2929250',[Text.Encoding]::ASCII)
        [IO.Directory]::Move($scratch,$target)
    }
    $pending = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($key in $inventory.Keys) {
        if ($key.StartsWith('game/')) { [void]$pending.Add($key.Substring(5)) }
    }
    foreach ($file in Get-LabFiles $target) {
        $relative = [IO.Path]::GetRelativePath($target,$file.FullName).Replace('\','/')
        if ($pending.Remove($relative)) {
            # After a full install check, avoid rereading unchanged bulk graphics and audio.
            # Executables, game metadata, Steam, loader code and plugins always get hashed.
            $mark=$checked["$role/$relative"]
            $bulk=$relative -cmatch '^over the hill_Data/.+\.(bundle|resS|bank|resource|assets)$'
            $actual="$($file.Length):$($file.CreationTimeUtc.Ticks):$($file.LastWriteTimeUtc.Ticks)"
            if ($cache) { $actual=$inventory["game/$relative"]+":"+$actual }
            if ($bulk -and $mark -is [string] -and $mark -ceq $actual) { continue }
            if ((Get-LabSha $file.FullName) -cne $inventory["game/$relative"]) { throw "Private $role copy changed at $relative." }
            if ($bulk -and $cache) { $checked["$role/$relative"]=$actual }
            continue
        }
        if ($relative -ceq 'steam_appid.txt' -and [IO.File]::ReadAllText($file.FullName) -ceq '2929250') { continue }
        if ($relative -cmatch '^(Mods/HillCrew(\.Local)?\.dll|UserData/HillCrew\.json)$') { continue }
        if ($relative -match '\.(dll|exe|asi|js|cmd|ps1|bat|com|scr)$' -or $relative -match '^(Plugins|UserLibs|Mods|Patchers)/') {
            throw "Unexpected loadable file in the private $role directory."
        }
    }
    if ($pending.Count -or ![IO.File]::Exists("$target/steam_appid.txt")) { throw "Incomplete private $role directory." }
}
if ($cache) {
    $temporary=$stamp+'.'+[guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($temporary,($checked | ConvertTo-Json -Compress))
    [IO.File]::Move($temporary,$stamp,$true)
}
$root
