#Requires -Version 7.2
# Trusted local checkout only. The pin detects stale or changed files, not a
# hostile writer who can replace both the selector and its entire bundle.
. (Join-Path $PSScriptRoot 'Transaction.ps1')

function Get-LabBundleRevision([string]$Root) {
    $trusted = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    if (![IO.Path]::IsPathFullyQualified($Root) -or
        [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root)) -cne $trusted) {
        throw 'Use the checkout containing this native operator.'
    }
    Assert-LabPath $trusted
    $top = git --no-optional-locks -C $trusted rev-parse --show-toplevel
    if ($LASTEXITCODE -or !$top -or [IO.Path]::GetFullPath($top) -cne $trusted) {
        throw 'Expected the trusted Hill Crew Git worktree.'
    }
    $revision = git --no-optional-locks -C $trusted rev-parse --verify 'HEAD^{commit}'
    if ($LASTEXITCODE -or $revision -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Cannot determine the native bundle revision.' }
    $changes = git --no-optional-locks -C $trusted status --porcelain=v1 --untracked-files=all --ignore-submodules=none
    if ($LASTEXITCODE -or $changes) { throw 'Native bundles require a clean worktree and index.' }
    return $revision
}

function Get-LabBundleFiles([string]$Directory,[bool]$Scripted) {
    $files = @{
        'HillCrew.dll' = [IO.Path]::GetFullPath((Join-Path $Directory 'plugin/HillCrew.dll'))
        'HillCrew.LiveProbe.dll' = [IO.Path]::GetFullPath((Join-Path $Directory 'probe/HillCrew.LiveProbe.dll'))
    }
    if ($Scripted) {
        $files['HillCrew.SoloTest.dll'] = [IO.Path]::GetFullPath((Join-Path $Directory 'solo/HillCrew.SoloTest.dll'))
    }
    return $files
}

function Assert-LabBundleFile([string]$Path) {
    Assert-LabPath $Path
    if (![IO.File]::Exists($Path)) { throw 'Native bundle missing or incomplete. Build the requested mode first.' }
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($item.LinkType -or !$item.Length) { throw 'Linked or empty native bundle file refused.' }
}

function Get-LabBundleRecord([string]$Directory,[string]$Revision,[bool]$Scripted) {
    # Generate the canonical record from a closed list of paths. Never follow
    # paths supplied by a manifest or discover payloads by searching build bins.
    $files = Get-LabBundleFiles $Directory $Scripted
    $hashes = [ordered]@{}
    foreach ($name in ($files.Keys | Sort-Object -CaseSensitive)) {
        Assert-LabBundleFile $files[$name]
        $hashes[$name] = Get-LabSha $files[$name]
    }
    [ordered]@{
        format = 1
        revision = $Revision
        build = [IO.Path]::GetFileName($Directory)
        scripted = $Scripted
        sha256 = $hashes
    } | ConvertTo-Json -Depth 3 -Compress
}

function Publish-LabBundle([string]$Base,[string]$Id,[string]$Revision,[bool]$Scripted) {
    $mode = if ($Scripted) { 'scripted' } else { 'passive' }
    $directory = Get-LabRun $Base $Id
    $manifest = Join-Path $directory 'manifest.json'
    $selector = Join-Path $Base "$mode.current"
    Assert-LabPath $manifest
    Assert-LabPath $selector
    $record = Get-LabBundleRecord $directory $Revision $Scripted
    # CreateNew seals this build once, after all production outputs exist.
    Set-LabFile $manifest $record
    $pin = Get-LabSha $manifest
    # The only replaceable file is the mode selector. Publish it by same-volume
    # rename, so concurrent readers get one complete generation or the other.
    $pending = Join-Path $Base "$Id.pending"
    Set-LabFile $pending "$Id.$pin"
    [IO.File]::Move($pending,$selector,$true)
    return $pin
}

function Read-LabBundle([string]$Base,[string]$Revision,[bool]$Scripted) {
    $mode = if ($Scripted) { 'scripted' } else { 'passive' }
    $selector = Join-Path $Base "$mode.current"
    Assert-LabBundleFile $selector
    $value = [IO.File]::ReadAllText($selector)
    if ($value -cnotmatch '\A([0-9a-f]{32})\.([A-F0-9]{64})\z') { throw 'Invalid native bundle selector.' }
    $id = $Matches[1]
    $pin = $Matches[2]
    $directory = Get-LabRun $Base $id
    $manifest = Join-Path $directory 'manifest.json'
    Assert-LabBundleFile $manifest
    if ((Get-LabSha $manifest) -cne $pin) { throw 'The selected native bundle manifest changed.' }
    $record = Get-LabBundleRecord $directory $Revision $Scripted
    if (![string]::Equals([IO.File]::ReadAllText($manifest),$record,[StringComparison]::Ordinal)) {
        throw 'Native bundle revision, mode or DLL bytes differ. Rebuild before staging.'
    }
    return Get-LabBundleFiles $directory $Scripted
}

function Get-LabBundle([string]$Root,[bool]$Scripted = $false) {
    $revision = Get-LabBundleRevision $Root
    $files = Read-LabBundle (Join-Path $Root 'artifacts/live/native') $revision $Scripted
    if ((Get-LabBundleRevision $Root) -cne $revision) { throw 'Checkout changed during bundle verification.' }
    return $files
}
