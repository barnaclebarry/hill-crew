#Requires -Version 7.2
# Independent public vocabulary. Extending the live reader never silently expands an export.
$anchorEngine = @(
    'engine-loaded','engine-ready'
    'engine-key-press','engine-key-release','engine-key-cleanup'
    'engine-winch-struct','engine-winch-axes','engine-winch-reel','engine-winch-pay'
    'engine-winch-stop','engine-winch-release','engine-winch-timeout','engine-winch-loss'
    'engine-people-ground','engine-people-avatar','engine-people-walk','engine-people-wall'
    'engine-people-seat','engine-people-cleanup'
    'engine-rig-pickup','engine-rig-carry','engine-rig-retarget','engine-rig-blocked'
    'engine-rig-hide','engine-rig-cleanup','engine-complete'
)
$anchorSolo = @(
    'probe-loaded','unity-frame','plugin-loaded','session-ready','input-callback'
    'people-exit','people-avatar-hand','people-walk','people-return'
)
$anchorPickup = 'rig-pickup','rig-cancel'
$anchorEncoding = [Text.UTF8Encoding]::new($false,$true)

function Get-AnchorTrial([string]$File,[string]$Token,[string]$Label) {
    if ($Label -cnotin 'Engine','Solo') { throw 'suite' }
    $output = & (Join-Path $PSScriptRoot 'Read.ps1') -Path $File -Run $Token -Suite $Label -Json -IncludePluginVersion
    if ($LASTEXITCODE -ne 0) { throw 'evidence' }
    $report = $output | ConvertFrom-Json
    if ($report.Status -cne 'PASS' -or $report.Suite -cne $Label -or $report.Trials.Count -ne 1) { throw 'trial' }
    $trial = $report.Trials[0]
    $role = if ($Label -ceq 'Engine') { 'engine' } else { 'local' }
    if ($trial.Role -cne $role -or $trial.Status -cne 'PASS' -or $trial.Missing.Count -or
        $trial.Failed.Count -or $trial.Events -ne $trial.Passed.Count) { throw 'trial' }
    $report
}

function New-AnchorText([string]$Label,[string]$Version,[string]$Hash,[System.Collections.Specialized.OrderedDictionary]$Times) {
    if ($Hash -cnotmatch '\A[0-9A-F]{64}\z' -or $Version -cnotmatch '\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z' -or
        ([version]$Version).ToString(3) -cne $Version) { throw 'metadata' }
    $ids = @($Times.Keys)
    if ($Label -ceq 'Engine') {
        $expected = $anchorEngine
        $source = 'project'
        if ($ids[0] -cne 'engine-loaded' -or $ids[1] -cne 'engine-ready' -or
            $ids[-1] -cne 'engine-complete') { throw 'engine-order' }
    } elseif ($Label -ceq 'Solo') {
        $expected = $anchorSolo
        if ($ids.Count -eq 11) { $expected += $anchorPickup }
        $source = 'observed'
        if (($ids[0..4] -join ',') -cne ($anchorSolo[0..4] -join ',')) { throw 'solo-order' }
    } else { throw 'suite' }
    if ($expected.Count -ne $ids.Count -or $Times[$ids[0]] -ne 0) { throw 'coverage' }
    $last = 0L
    foreach ($id in $ids) {
        $ms = $Times[$id]
        if ($id -cnotin $expected -or $ms -isnot [long] -or $ms -lt $last) { throw 'milestone' }
        $last = $ms
    }
    $record = [ordered]@{
        kind='RECORDED'; schema=1; suite=$Label; targetBuild='27598189'
        pluginVersion=$Version; versionSource=$source; pluginSha256=$Hash
        count=$ids.Count; elapsedMs=$last; atMs=$Times
    }
    $payload = ConvertTo-Json -InputObject $record -Depth 4 -Compress
    $record.integrity = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($anchorEncoding.GetBytes($payload)))
    (ConvertTo-Json -InputObject $record -Depth 4 -Compress) + "`n"
}

function Test-AnchorReplay([string]$Text,[string]$Label) {
    $doc = [Text.Json.JsonDocument]::Parse($Text,[Text.Json.JsonDocumentOptions]::new())
    try {
        $obj = $doc.RootElement
        $times = [ordered]@{}
        foreach ($item in $obj.GetProperty('atMs').EnumerateObject()) {
            $times.Add($item.Name,$item.Value.GetInt64())
        }
        $version = $obj.GetProperty('pluginVersion').GetString()
        $hash = $obj.GetProperty('pluginSha256').GetString()
        $canonical = New-AnchorText $Label $version $hash $times
        # Includes exact field names, scalar types, count, duration, checksum and LF.
        if (![string]::Equals($Text,$canonical,[StringComparison]::Ordinal)) { throw 'noncanonical' }
    } finally { $doc.Dispose() }

    # Reconstruct only inside a private, disposable synthetic reader fixture.
    # This is not a probe log and is never saved beside a public anchor.
    $scratch = Join-Path $PSScriptRoot 'artifacts'
    [void][IO.Directory]::CreateDirectory($scratch)
    $file = Join-Path $scratch ("replay-" + [guid]::NewGuid().ToString('N') + '.tmp')
    $token = [guid]::NewGuid().ToString('N')
    $stream = [IO.File]::Open($file,'CreateNew','Write','Read')
    try {
        foreach ($id in $times.Keys) {
            $detail = switch ($id) {
                'probe-loaded'   { 'melon-init' }
                'unity-frame'    { 'melon-onupdate' }
                'plugin-loaded'  { "version=$version" }
                'session-ready'  { 'host-complete' }
                'input-callback' { 'new-samples=1' }
                default          { 'recorded-replay' }
            }
            $row = [ordered]@{run=$token;ms=$times[$id];check=$id;pass=$true;detail=$detail}
            $bytes = $anchorEncoding.GetBytes((ConvertTo-Json -InputObject $row -Compress)+"`n")
            $stream.Write($bytes,0,$bytes.Length)
        }
        $stream.Flush()
        $replay = Get-AnchorTrial $file $token $Label
        $trial = $replay.Trials[0]
        if ($trial.Passed.Count -ne $times.Count -or
            ($Label -ceq 'Solo' -and $replay.PluginVersion -cne $version)) { throw 'replay' }
        foreach ($id in $times.Keys) {
            if ($id -cnotin $trial.Passed -or $trial.AtMs.$id -ne $times[$id]) { throw 'replay' }
        }
        "RECORDED $Label checks=$($times.Count) elapsedMs=$($trial.LastMs)"
    } finally {
        $stream.Dispose()
        [IO.File]::Delete($file)
    }
}
