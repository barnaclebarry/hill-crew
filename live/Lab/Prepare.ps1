#Requires -Version 7.2
<#
Prepare a private game-only cache. No game execution, Steam changes or network access.
The second and later runs use the pinned snapshot without touching Steam.
#>
[CmdletBinding()]
param(
    [string]$GameDir = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Steam/steamapps/common/over the hill'),
    [switch]$Refresh
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Run this preparation step on the Windows development host.' }
$lab=Join-Path $env:LOCALAPPDATA 'HillCrew/Lab'
$cache=Join-Path $lab 'cache'
$pin=Join-Path $lab 'current.txt'
if (!$Refresh -and [IO.File]::Exists($pin)) {
    $key=[IO.File]::ReadAllText($pin).Trim()
    if ($key -cnotmatch '^27598189-[A-F0-9]{64}$') { throw 'Invalid lab snapshot key.' }
    $cached=Join-Path $cache $key
    if (![IO.File]::Exists((Join-Path $cached 'inventory.json'))) { throw 'Missing snapshot. Prepare again with -Refresh.' }
    return $cached
}
if (Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue) { throw 'Close the game before capturing a lab snapshot.' }
$game=(Resolve-Path -LiteralPath $GameDir).Path
$manifest=[IO.File]::ReadAllText([IO.Path]::GetFullPath((Join-Path $game '../../appmanifest_2929250.acf')))
if ($manifest -notmatch '"appid"\s+"2929250"' -or $manifest -notmatch '"buildid"\s+"27598189"' -or $manifest -notmatch '"StateFlags"\s+"4"') {
    throw 'Expected a fully installed Steam build 27598189. Check compatibility before capturing another build.'
}
$tools=& (Join-Path $PSScriptRoot '../../tools/ToolPath.ps1')
$loader=Join-Path $tools 'MelonLoader-0.7.3-x64.zip'
$framework=Join-Path $tools 'JoofOTHFramework-1.2.0-hc1.zip'
$runtime=Join-Path $tools 'dotnet-sdk-6.0.428-win-x64.zip'
$archives=[ordered]@{
    $loader='5b2b2f3d1cd42b59ec886c5bdc2663edae87a0097a4f4a8f58c0965a99dda416'
    $framework='350502a052630f73cfc26221edc4ae5a7ba48eda0a62928f730086957e6d2f4c'
    $runtime='c027cb47b264a13e529f8c7f3ba33ac91152b56749c8681fede1d6cd48723ae1e5f04a43bac1302ee81e35a5383f3e169654e5bb7c1d331dc11cce5a95052e32'
}
foreach($path in $archives.Keys) {
    $algorithm=if ($path -eq $runtime){'SHA512'}else{'SHA256'}
    if ((Get-FileHash -Algorithm $algorithm -LiteralPath $path).Hash -ne $archives[$path]){throw 'Run the verified build before preparing the lab.'}
}
function Confirm-PlainFile([string]$Path) {
    $item=Get-Item -LiteralPath $Path -Force
    while($item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link in $Path" }
        if ($item.FullName -eq $game) { return }
        $item=if ($item -is [IO.DirectoryInfo]){$item.Parent}else{$item.Directory}
    }
    throw 'Path outside the game directory.'
}
$generator='MelonLoader/Dependencies/Il2CppAssemblyGenerator'
$config=Join-Path $game "$generator/Config.cfg"
Confirm-PlainFile $config
$cfg=[IO.File]::ReadAllText($config)
$assembly=Join-Path $game 'GameAssembly.dll'
Confirm-PlainFile $assembly
$gameHash=(Get-FileHash -LiteralPath $assembly -Algorithm SHA512).Hash
if ($cfg -notmatch ('(?m)^GameAssemblyHash = "'+$gameHash+'"') -or $cfg -notmatch '(?m)^UnityVersion = "6000\.0\.75"' -or
    $cfg -notmatch '(?m)^OldFiles = \[ (.+) \]\r?$') {
    throw 'Stale or absent generated IL2CPP references. Prepare a matching loader snapshot before a refresh.'
}
$names = @([regex]::Matches($Matches[1],'"([^"]+)"') | ForEach-Object {$_.Groups[1].Value})
if ($names -cnotcontains 'Assembly-CSharp.dll' -or $names -notcontains 'UnityEngine.CoreModule.dll' -or
    ($names -notmatch '^[A-Za-z0-9_.-]+\.(dll|db)$') -or ($names -match 'Wheel.?Tun|^HillCrew|^JoofOTH')) {
    throw 'Unexpected game reference inventory.'
}
[void][IO.Directory]::CreateDirectory($cache)
$temp=Join-Path $cache ('capture-'+[guid]::NewGuid().ToString('N'))
$stage=Join-Path $temp 'game'
[void][IO.Directory]::CreateDirectory($stage)
function Copy-LabInput([string]$Relative) {
    $source=Join-Path $game $Relative
    Confirm-PlainFile $source
    $dest=Join-Path $stage $Relative
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    [IO.File]::Copy($source,$dest)
}
function Expand-LabInput([string]$Zip,[string]$Destination,[string]$Pattern) {
    $archive=[IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        foreach ($entry in $archive.Entries) {
            if (!$entry.Name -or $entry.FullName -cnotmatch $Pattern) { continue }
            $path=[IO.Path]::GetFullPath((Join-Path $Destination $entry.FullName))
            if (!$path.StartsWith($Destination + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe archive path.' }
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path)
        }
    } finally { $archive.Dispose() }
}
try {
    foreach ($name in 'over the hill.exe','UnityPlayer.dll','UnityCrashHandler64.exe','GameAssembly.dll','baselib.dll') { Copy-LabInput $name }
    foreach ($subdir in 'D3D12','over the hill_Data') {
        $dir=Join-Path $game $subdir
        Confirm-PlainFile $dir
        foreach ($entry in Get-ChildItem -LiteralPath $dir -File -Recurse) {
            Copy-LabInput ([IO.Path]::GetRelativePath($game,$entry.FullName))
        }
    }
    Expand-LabInput $loader $stage '^(MelonLoader/.*|version.dll)$'
    Expand-LabInput $framework (Join-Path $stage 'UserLibs') '^(JoofOTHFramework.dll|LICENSE.txt|NOTICE.txt)$'
    Expand-LabInput $runtime (Join-Path $temp 'dotnet') '^(host/fxr/6\.0\.36/.*|shared/Microsoft\.(NETCore|WindowsDesktop)\.App/6\.0\.36/.*|dotnet.exe|LICENSE.txt|ThirdPartyNotices.txt)$'
    Copy-LabInput "$generator/Config.cfg"
    # The loader checks these package files even when the generated assemblies
    # are current. Pin them to the upstream Cpp2IL 2022.1.0-pre-release.21 assets.
    $support=@{
        'Cpp2IL/Cpp2IL.exe'='663fb432433b4371fd1ee0ebc321a8fff2a9aac5ac4230c843f9e03ddee4e04c'
        'Cpp2IL/Plugins/Cpp2IL.Plugin.StrippedCodeRegSupport.dll'='2cc4f8c66541f18b4daed5410149ee7859c3190454d30bda5ccd0895d2989ee6'
    }
    foreach ($name in $support.Keys) {
        Copy-LabInput "$generator/$name"
        if ((Get-FileHash -LiteralPath (Join-Path $stage "$generator/$name")).Hash -ne $support[$name]) { throw 'Unexpected generator dependency.' }
    }
    foreach ($unity in Get-ChildItem -LiteralPath (Join-Path $game "$generator/UnityDependencies") -File -Filter 'UnityEngine*.dll') {
        Copy-LabInput "$generator/UnityDependencies/$($unity.Name)"
    }
    foreach ($name in $names) { Copy-LabInput "MelonLoader/Il2CppAssemblies/$name" }
    if ((Get-FileHash -LiteralPath (Join-Path $stage 'GameAssembly.dll') -Algorithm SHA512).Hash -cne $gameHash -or
        [IO.File]::ReadAllText($config) -cne $cfg -or [IO.File]::ReadAllText([IO.Path]::GetFullPath((Join-Path $game '../../appmanifest_2929250.acf'))) -cne $manifest -or
        (Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue)) { throw 'Game changed during capture.' }
    $all=[ordered]@{}
    foreach ($f in Get-ChildItem -LiteralPath $temp -Recurse -File | Sort-Object FullName) {
        $all[[IO.Path]::GetRelativePath($temp,$f.FullName).Replace('\','/')]=(Get-FileHash -LiteralPath $f.FullName).Hash
    }
    $inventory=Join-Path $temp 'inventory.json'
    [IO.File]::WriteAllText($inventory,($all | ConvertTo-Json -Compress),[Text.UTF8Encoding]::new($false))
    $key='27598189-'+(Get-FileHash -LiteralPath $inventory).Hash
    $dest=Join-Path $cache $key
    if (![IO.Directory]::Exists($dest)) { [IO.Directory]::Move($temp,$dest) }
    $pending=Join-Path $lab ([guid]::NewGuid().ToString('N')+'.tmp')
    [IO.File]::WriteAllText($pending,$key,[Text.UTF8Encoding]::new($false))
    [IO.File]::Move($pending,$pin,$true)
    return $dest
} finally {
    if ([IO.Directory]::Exists($temp) -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($temp)) -eq $cache -and
        [IO.Path]::GetFileName($temp) -cmatch '^capture-[a-f0-9]{32}$' -and
        !([IO.File]::GetAttributes($temp) -band [IO.FileAttributes]::ReparsePoint)) { [IO.Directory]::Delete($temp,$true) }
}
