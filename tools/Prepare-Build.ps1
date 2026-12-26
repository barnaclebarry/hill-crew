#Requires -Version 7.2
<#
.SYNOPSIS
Fetch checksum-pinned Windows x64 compiler and/or MelonLoader compile-time references.
No files are installed into Steam, the user profile or the system PATH.
#>
[CmdletBinding()]
param([switch]$Sdk,[switch]$LoaderReferences)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (!$Sdk -and !$LoaderReferences) { throw 'Select -Sdk, -LoaderReferences or both.' }
$tools = & (Join-Path $PSScriptRoot 'ToolPath.ps1')
[void][IO.Directory]::CreateDirectory($tools)

function Get-CrewArchive([string]$name,[string[]]$urls,[string]$algorithm,[string]$digest) {
    $file = Join-Path $tools $name
    if ([IO.File]::Exists($file)) {
        if ((Get-FileHash -LiteralPath $file -Algorithm $algorithm).Hash -eq $digest) { return $file }
        throw "Unexpected local checksum for $name. Inspect this cached archive."
    }
    $temp = "$file.$([guid]::NewGuid().ToString('N')).part"
    try {
        foreach ($url in $urls) {
            try {
                Invoke-WebRequest -Uri $url -OutFile $temp -TimeoutSec 300
                if ((Get-FileHash -LiteralPath $temp -Algorithm $algorithm).Hash -eq $digest) {
                    [IO.File]::Move($temp,$file)
                    return $file
                }
                Write-Warning "Checksum mismatch for $url"
            } catch { Write-Warning $_.Exception.Message }
        }
        throw "Unable to verify $name"
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}

if ($Sdk) {
    $sdkName = 'dotnet-sdk-6.0.428-win-x64.zip'
    $sdkHash = 'c027cb47b264a13e529f8c7f3ba33ac91152b56749c8681fede1d6cd48723ae1e5f04a43bac1302ee81e35a5383f3e169654e5bb7c1d331dc11cce5a95052e32'
    $archive = Get-CrewArchive $sdkName @("https://builds.dotnet.microsoft.com/dotnet/Sdk/6.0.428/$sdkName",
        "https://dotnetcli.blob.core.windows.net/dotnet/Sdk/6.0.428/$sdkName") SHA512 $sdkHash
    $dest = Join-Path $tools 'dotnet'
    if (![IO.Directory]::Exists($dest)) { [IO.Compression.ZipFile]::ExtractToDirectory($archive,$dest) }
    if (![IO.File]::Exists((Join-Path $dest 'sdk/6.0.428/dotnet.dll'))) { throw 'Incomplete SDK installation.' }
    Write-Output "Local .NET SDK 6.0.428 at $dest"
}

if ($LoaderReferences) {
    $loaderHash = '5b2b2f3d1cd42b59ec886c5bdc2663edae87a0097a4f4a8f58c0965a99dda416'
    $archive = Get-CrewArchive 'MelonLoader-0.7.3-x64.zip' @('https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip') SHA256 $loaderHash
    $dest = Join-Path $tools 'loader-0.7.3'
    [void][IO.Directory]::CreateDirectory($dest)
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        # The final three dependencies are used only by the self-contained managed callback test.
        foreach ($name in @('MelonLoader.dll','0Harmony.dll','Il2CppInterop.Runtime.dll',
                            'Mono.Cecil.dll','MonoMod.Utils.dll','MonoMod.RuntimeDetour.dll')) {
            $entry = $zip.GetEntry("MelonLoader/net6/$name")
            if (!$entry) { throw "Missing reference $name" }
            $out = Join-Path $dest $name
            if (![IO.File]::Exists($out)) { [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$out) }
            $stream = $entry.Open()
            try { $expected = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ((Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash -ne $expected) {
                throw "Unexpected reference contents $out"
            }
        }
    } finally { $zip.Dispose() }
    Write-Output "Compile-only MelonLoader 0.7.3 references at $dest"
}
