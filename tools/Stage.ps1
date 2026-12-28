#Requires -Version 7.2
<#
.SYNOPSIS
Run the offline suites, inspect the plugin and stage the source and Windows packages.
All outputs stay under this checkout's artifacts directory. No deployment or game calls.
#>
[CmdletBinding()]
param([ValidatePattern('^[0-9]+-[A-F0-9]{64}$')][string]$SnapshotKey)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Parallel/Runner.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Guards.ps1')
. (Join-Path $root 'live/Evidence/Recordings.ps1')
. (Join-Path $root 'tools/Parallel/Compatibility.ps1')
$release = Join-Path $root 'artifacts/release'
$reports = Join-Path $root 'artifacts/reports'
foreach ($folder in $release,$reports) { [void][IO.Directory]::CreateDirectory($folder) }
$utf = [Text.UTF8Encoding]::new($false)
$runId = [guid]::NewGuid().ToString('N')
$pluginTemp = Join-Path $release "$runId.zip.part"
$sourceTemp = Join-Path $release "$runId.src.part"

function Get-CrewDigest([byte[]]$Bytes) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Publish-CrewArchive([string]$Temp,[string]$Name) {
    $dest = Join-Path $release $Name
    if ([IO.File]::Exists($dest)) {
        if ((Get-FileHash -LiteralPath $dest).Hash -ne (Get-FileHash -LiteralPath $Temp).Hash) {
            throw "Different archive already exists at $dest. Preserve it for review."
        }
    } else { [IO.File]::Move($Temp,$dest) }
    Write-Output $dest
}

function Get-CrewRevision {
    if (!(Test-Path -LiteralPath (Join-Path $root '.git'))) { throw 'Staging requires the integration Git checkout.' }
    $rev = git --no-optional-locks -C $root rev-parse HEAD
    if ($LASTEXITCODE -or !$rev) { throw 'Missing Git commit.' }
    $changes = git --no-optional-locks -C $root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'A clean revision is required for a matching source bundle.' }
    return $rev
}

Push-Location -LiteralPath $root
try {
    $rev = Get-CrewRevision
    Assert-CrewSourceIndex $root
    $short = $rev.Substring(0,10)
    $stamp = [DateTimeOffset]::FromUnixTimeSeconds([long](git log -1 --format=%ct $rev))
    $log = Join-Path $reports "validation-$short.log"
    $output = & ./Build.ps1 -Mode All 2>&1 | Tee-Object -FilePath $log
    $details = $output -join [Environment]::NewLine
    if ($details -match '(?im)\b[1-9][0-9]* (?:Warning|Error)\(s\)|: (?:warning|error) [A-Z]+[0-9]+') {
        throw "Compiler diagnostics must be checked in $log"
    }
    $tests = Get-CrewSuitePatterns
    $results = [ordered]@{}
    foreach ($check in $tests.GetEnumerator()) {
        $hits = [regex]::Matches($details,$check.Value)
        if ($hits.Count -ne 1 -or [int]$hits[0].Groups[1].Value -le 0) { throw "Missing or duplicate $($check.Name) result." }
        $results[$check.Name] = [int]$hits[0].Groups[1].Value
    }
    $total = ($results.Values | Measure-Object -Sum).Sum
    $dll = Join-Path $root 'tools/Plugin/bin/Release/net6.0/HillCrew.dll'
    $metadata = & ./tools/Test-Plugin.ps1 -Dll $dll
    $bindings = 'UNRUN'
    if ($SnapshotKey) {
        $bindings = & ./tools/Test-Bindings.ps1 -SnapshotKey $SnapshotKey
        if ($bindings.steamBuild -ne '27598189') { throw 'The binding snapshot does not match this release target.' }
        $record = $bindings | ConvertTo-Json -Depth 4 -Compress
        Add-Content -LiteralPath $log -Value "Verified API snapshot $record"
    }
    if ((Get-CrewRevision) -ne $rev) { throw 'Source changed during tests. Rebuild from one revision.' }
    $wireSource = [IO.File]::ReadAllText((Join-Path $root 'src/Net/Wire.cs'))
    if ($wireSource -cnotmatch 'public const byte Version = ([0-9]+);') { throw 'Wire protocol version missing.' }
    $wireVersion = [int]$Matches[1]
    $label = "HillCrew-$($metadata.Version)-alpha-$short"
    $tested=@(Read-CrewCompatibilityFile $root $metadata.SHA256)
    $notes=[IO.File]::ReadAllText((Join-Path $root 'sprint/RELEASE.md')).Replace("`r`n","`n").Trim()
    if (!$notes.StartsWith("### Hill Crew $($metadata.Version) ",[StringComparison]::Ordinal) -or
        $notes.Length -gt 4000 -or $notes.Contains([char]0)) { throw 'Update sprint/RELEASE.md for this version.' }
    $build = [ordered]@{
        release = $label
        version = $metadata.Version
        installerProtocol = 1
        sourceRevision = $rev
        targetSteamBuild = '27598189'
        testedGameBuilds = $tested
        compatibilityNotes = Format-CrewCompatibility -Tested $tested
        releaseNotes = $notes
        platform = 'Windows x64, .NET 6'
        loaderReference = $metadata.Loader
        harmonyReference = $metadata.Harmony
        entryPoint = $metadata.Entry
        moduleCount = $metadata.Modules
        wireVersion = $wireVersion
        pluginSHA256 = $metadata.SHA256
        verification = 'Offline build. Managed game and network simulation, Harmony callbacks and recorded trip replay. Live runs are separate.'
        recorded = Test-PublishedAnchors (Join-Path $root 'live/Evidence/recorded') -PluginSha256 $metadata.SHA256
        bindingCheck = $bindings
        offlineAssertions = [int]$total
        suites = $results
        liveGame = 'UNRUN'
        twoPCs = 'UNRUN'
        portableAnchorPlacement = 'On foot hold Q, tap D, release Q and choose the anchor in Tools. Press E to confirm the stock preview. The game checks placement and charge use.'
        existingPortableAnchor = 'Carry a hook and use E at the point, or select it through Q at cable range. Both peers check its current identity.'
        wheelTuning = 'Optional. See sprint/VERIFICATION.md for the separately tested configuration.'
    }
    $files = [ordered]@{
        'Mods/HillCrew.dll' = [IO.File]::ReadAllBytes($dll)
        'UserData/HillCrew.json' = [IO.File]::ReadAllBytes((Join-Path $root 'config/HillCrew.json'))
        'QUICKSTART.md' = [IO.File]::ReadAllBytes((Join-Path $root 'QUICKSTART.md'))
        'BUILD.json' = $utf.GetBytes(($build | ConvertTo-Json -Depth 5) + "`n")
        'Install-HillCrew.cmd' = [Text.Encoding]::ASCII.GetBytes((& ./tools/New-Installer.ps1))
    }
    $sumRows = foreach ($item in $files.GetEnumerator()) { "$(Get-CrewDigest $item.Value)  $($item.Key)" }
    $files['SHA256SUMS.txt'] = $utf.GetBytes(($sumRows -join "`n") + "`n")
    $zip = [IO.Compression.ZipFile]::Open($pluginTemp,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($item in $files.GetEnumerator()) {
            $entry = $zip.CreateEntry($item.Key,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $stamp
            $stream = $entry.Open()
            try { $stream.Write($item.Value,0,$item.Value.Length) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    & ./tools/Test-Release.ps1 -Path $pluginTemp -ExpectedRevision $rev | Out-Null
    # Git encodes ZIP timestamps in the host's local zone. Normalize this one
    # process invocation so a developer and the Windows runner produce the same ZIP.
    $previousZone = [Environment]::GetEnvironmentVariable('TZ','Process')
    try {
        $env:TZ = 'UTC0'
        git archive --format=zip "--output=$sourceTemp" "--prefix=$label-source/" $rev
        if ($LASTEXITCODE) { throw 'Git source export failed.' }
    } finally { [Environment]::SetEnvironmentVariable('TZ',$previousZone,'Process') }
    $bundle = [IO.Compression.ZipFile]::OpenRead($sourceTemp)
    try {
        # ZIP records contain wall time at two-second resolution, without a zone.
        $expectedStamp = $stamp.UtcDateTime.AddSeconds(-($stamp.Second % 2))
        foreach ($item in $bundle.Entries) {
            if ($item.LastWriteTime.DateTime -ne $expectedStamp) { throw 'Source timestamp must match the commit in UTC.' }
        }
        if ($bundle.Entries.FullName -match '(?i)\.(dll|exe|zip|pdb|nupkg)$|/(\.git|artifacts|obj|bin|Mods|UserData|UserLibs)/') {
            throw 'Unexpected local files in source archive.'
        }
    } finally { $bundle.Dispose() }
    $source = Publish-CrewArchive $sourceTemp "$label-source.zip"
    $package = Publish-CrewArchive $pluginTemp "$label-win-x64.zip"
    [pscustomobject]@{
        PluginPackage = $package; SourcePackage = $source; ValidationLog = $log
        PackageSHA256 = (Get-FileHash -LiteralPath $package).Hash.ToLowerInvariant()
        Assertions = $total; BindingCheck = $bindings; Revision = $rev; Live='UNRUN'
    }
} finally {
    foreach ($file in $pluginTemp,$sourceTemp) { if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) } }
    Pop-Location
}
