#Requires -Version 7.2
[CmdletBinding()]
param([string]$Path,[string]$Suite)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
try {
    . (Join-Path $PSScriptRoot 'Anchor.ps1')
    if (!$Path -or $Path.Replace('\','/').StartsWith('//')) { throw 'path' }
    $file = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if ($file.Replace('\','/').StartsWith('//')) { throw 'path' }
    $info = [IO.FileInfo]::new($file)
    if (!$info.Exists -or $info.Length -gt 4096 -or ($info.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'file'
    }
    $text = $anchorEncoding.GetString([IO.File]::ReadAllBytes($file))
    Test-AnchorReplay $text $Suite
    exit 0
} catch {
    'FAIL recorded replay'
    exit 1
}
