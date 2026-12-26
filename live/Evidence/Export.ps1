#Requires -Version 7.2
[CmdletBinding()]
param([string]$Path,[string]$Run,[string]$Suite,[string]$PluginSha256,[string]$OutFile)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
try {
    . (Join-Path $PSScriptRoot 'Anchor.ps1')
    if (!$Path -or !$OutFile -or $PluginSha256 -cnotmatch '\A[a-fA-F0-9]{64}\z' -or
        $Run -cnotmatch '\A[a-f0-9]{32}\z' -or $OutFile.Replace('\','/').StartsWith('//')) { throw 'arguments' }
    $report = Get-AnchorTrial $Path $Run $Suite
    $version = if ($Suite -ceq 'Solo') { $report.PluginVersion } else {
        # Engine has no loaded-version milestone. Label this as project metadata.
        $project = [xml][IO.File]::ReadAllText((Join-Path $PSScriptRoot '../../tools/Plugin/HillCrew.Plugin.csproj'))
        $project.Project.PropertyGroup.Version
    }
    $times = [ordered]@{}
    $origin = $null
    foreach ($p in $report.Trials[0].AtMs.PSObject.Properties) {
        if ($null -eq $origin) { $origin = [long]$p.Value }
        $times.Add($p.Name,([long]$p.Value - $origin))
    }
    $text = New-AnchorText $Suite $version $PluginSha256.ToUpperInvariant() $times
    if ($text.Contains($Run,[StringComparison]::OrdinalIgnoreCase)) { throw 'identifier' }
    $result = Test-AnchorReplay $text $Suite
    $dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
    if ($dest.Replace('\','/').StartsWith('//')) { throw 'output' }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    $bytes = $anchorEncoding.GetBytes($text)
    $stream = [IO.File]::Open($dest,'CreateNew','Write','None')
    try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    $result
    exit 0
} catch {
    'FAIL recorded export'
    exit 1
}
