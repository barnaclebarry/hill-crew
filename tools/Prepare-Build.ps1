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
. (Join-Path $PSScriptRoot 'Parallel/Guards.ps1')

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

$lock = Open-CrewCacheLock $tools
try {
    if ($Sdk) {
        $sdkName = 'dotnet-sdk-6.0.428-win-x64.zip'
        $sdkHash = 'c027cb47b264a13e529f8c7f3ba33ac91152b56749c8681fede1d6cd48723ae1e5f04a43bac1302ee81e35a5383f3e169654e5bb7c1d331dc11cce5a95052e32'
        $archive = Get-CrewArchive $sdkName @("https://builds.dotnet.microsoft.com/dotnet/Sdk/6.0.428/$sdkName",
            "https://dotnetcli.blob.core.windows.net/dotnet/Sdk/6.0.428/$sdkName") SHA512 $sdkHash
        Initialize-CrewToolDirectory $tools 'dotnet' {
            param($dir,$fresh)
            if ($fresh) { [IO.Compression.ZipFile]::ExtractToDirectory($archive,$dir) }
            foreach ($file in 'dotnet.exe','sdk/6.0.428/dotnet.dll','sdk/6.0.428/MSBuild.dll') {
                if (![IO.File]::Exists((Join-Path $dir $file))) { throw "Incomplete SDK installation. Missing $file." }
            }
        }
        Write-Output "Local .NET SDK 6.0.428 at $(Join-Path $tools 'dotnet')"
    }

    if ($LoaderReferences) {
        $loaderHash = '5b2b2f3d1cd42b59ec886c5bdc2663edae87a0097a4f4a8f58c0965a99dda416'
        $archive = Get-CrewArchive 'MelonLoader-0.7.3-x64.zip' @('https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip') SHA256 $loaderHash
        Initialize-CrewToolDirectory $tools 'loader-0.7.3' {
            param($dir)
            $zip = [IO.Compression.ZipFile]::OpenRead($archive)
            try {
                # The final three dependencies support the managed callback test.
                foreach ($name in 'MelonLoader.dll','0Harmony.dll','Il2CppInterop.Runtime.dll',
                                  'Mono.Cecil.dll','MonoMod.Utils.dll','MonoMod.RuntimeDetour.dll') {
                    $entry = $zip.GetEntry("MelonLoader/net6/$name")
                    if (!$entry) { throw "Missing reference $name" }
                    $out = Join-Path $dir $name
                    $stream = $entry.Open()
                    try { $expected = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                    finally { $stream.Dispose() }
                    # Older caches may contain only the first three references.
                    $pending = "$out.$([guid]::NewGuid().ToString('N')).part"
                    try {
                        $check = $out
                        if (![IO.File]::Exists($out)) {
                            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$pending)
                            $check = $pending
                        }
                        if ((Get-FileHash -LiteralPath $check -Algorithm SHA256).Hash -ne $expected) {
                            throw "Unexpected reference contents $out"
                        }
                        if ($check -eq $pending) { [IO.File]::Move($pending,$out) }
                    } finally { [IO.File]::Delete($pending) }
                }
            } finally { $zip.Dispose() }
        }
        Write-Output "Compile-only MelonLoader 0.7.3 references at $(Join-Path $tools 'loader-0.7.3')"
    }
} finally { $lock.Dispose() }
