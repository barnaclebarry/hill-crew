#Requires -Version 7.2
# Inspect a completed probe log. Never print paths, tokens, raw detail or parser exceptions.
[CmdletBinding()]
param([string]$Path, [string]$Run, [string]$Suite, [string]$PeerPath, [switch]$Json,
    [switch]$IncludePluginVersion,[switch]$BlockedExit)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$boot = 'probe-loaded','unity-frame','plugin-loaded'
$observe = $boot + @('session-ready','input-callback')
$walk = 'people-exit','people-avatar-hand','people-walk'
$solo = $walk + 'people-return'
$driver = 'people-driver-board'
$rider = $walk + @('people-board','people-passenger-suppression','people-passenger-follow','people-dismount','people-recover')
$carry = 'rig-pickup','rig-cancel'
$motor = 'rig-clip-tree','rig-reel-in','rig-pay-out','rig-stop','rig-detach'
$remote = $motor + 'rig-remote-control'
$advanced = 'people-blocked-exit','people-reset','rig-clip-portable','rig-clip-direct','rig-timeout'
$probeIds = $observe + $solo + $driver + $rider + $carry + $remote + $advanced + @('rig-key-release','probe-error')
$engine = @(
    'engine-loaded','engine-ready'
    'engine-key-press','engine-key-release','engine-key-cleanup'
    'engine-winch-struct','engine-winch-axes','engine-winch-reel','engine-winch-pay'
    'engine-winch-stop','engine-winch-release','engine-winch-timeout','engine-winch-loss'
    'engine-people-ground','engine-people-avatar','engine-people-walk','engine-people-wall'
    'engine-people-sprint','engine-people-jump','engine-people-eye'
    'engine-view-eye','engine-view-wall','engine-view-recovery','engine-view-hood','engine-view-cleanup'
    'engine-people-seat','engine-people-cleanup'
    'engine-rig-pickup','engine-rig-carry','engine-rig-retarget','engine-rig-blocked'
    'engine-rig-hide','engine-rig-cleanup','engine-complete'
)
$primary = @{
    Engine=$engine; Boot=$boot; Observe=$observe; Solo=$observe+$solo; Rigging=$observe+$carry+$motor+'rig-key-release'
    PairedSeats=$observe+$driver; PairedRigging=$observe+$remote; Paired=$observe+$driver+$remote
}
$guest = @{
    PairedSeats=$observe+$rider; PairedRigging=$observe+$carry; Paired=$observe+$rider+$carry
}

$isDuo = $Suite -eq 'Duo'
if ($BlockedExit -and !$isDuo) { throw 'Blocked exits require the isolated Duo lab.' }
if ($isDuo) {
    . (Join-Path $PSScriptRoot '../Duo/Evidence.ps1') -WithBlockedExit:$BlockedExit
    $primary.Duo = $guest.Duo = @($duoChecks.Keys)
}

function Read-Trial([string]$File, [string]$Role, [string[]]$Required) {
    $data = @{}
    $known = if ($isDuo) { $Required + @('duo-error','probe-error') }
        elseif ($Role -eq 'engine') { $engine + @('engine-error','probe-error') } else { $probeIds }
    $results = @{}
    $timing = [ordered]@{}
    $previous = -1L
    $phase = -1
    $line = 0
    $version = ''
    $digest = ''
    $problem = 'unreadable'
    $state = 'FAIL'
    try {
        if ($File.Replace('\','/').StartsWith('//')) { throw 'path' }
        $fileName = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($File)
        if ($fileName.Replace('\','/').StartsWith('//')) { throw 'path' }
        if (![IO.File]::Exists($fileName)) {
            $problem = 'absent'
            $state = 'UNRUN'
        } else {
            # A run contains at most one pass and one downgrade per known check.
            # Read a bounded snapshot without blocking a writer that reopens for each line.
            $stream = [IO.File]::Open($fileName,'Open','Read','ReadWrite')
            try {
                $length = $stream.Length
                if ($length -gt 131072) { $problem = 'size'; throw 'size' }
                $bytes = [byte[]]::new($length)
                $offset = 0
                while ($offset -lt $length) {
                    $n = $stream.Read($bytes,$offset,$length-$offset)
                    if (!$n) { throw 'short' }
                    $offset += $n
                }
                if ($stream.Length -ne $length) { $problem = 'changing'; throw 'changed' }
            } finally { $stream.Dispose() }
            if (!$length) {
                $problem = 'empty'
                $state = 'UNRUN'
            } else {
                $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                $problem = 'truncated'
                if ($bytes[-1] -ne 10) { throw 'newline' }
                $problem = 'encoding'
                $text = [Text.UTF8Encoding]::new($false,$true).GetString($bytes,0,$bytes.Length-1)
                foreach ($row in $text.Split("`n")) {
                    ++$line
                    $problem = 'json'
                    if ($row.Length -gt 2048) { throw 'row' }
                    $doc = [Text.Json.JsonDocument]::Parse($row,[Text.Json.JsonDocumentOptions]::new())
                    try {
                        $problem = 'schema'
                        $fields = @{}
                        foreach ($p in $doc.RootElement.EnumerateObject()) {
                            if ($p.Name -cnotin 'run','ms','check','pass','detail' -or $fields.ContainsKey($p.Name)) {
                                throw 'field'
                            }
                            $fields[$p.Name] = $p.Value
                        }
                        if ($fields.Count -ne 5) { throw 'count' }
                        $token = $fields.run.GetString()
                        $ms = $fields.ms.GetInt64()
                        $id = $fields.check.GetString()
                        $pass = $fields.pass.GetBoolean()
                        $detail = $fields.detail.GetString()
                        if (![string]::Equals($token,$Run,[StringComparison]::Ordinal)) {
                            $problem = 'wrong-run'; throw 'token'
                        }
                        if ($ms -lt 0 -or $ms -lt $previous) { $problem = 'clock'; throw 'ms' }
                        if ($id -cnotmatch '\A[a-z][a-z0-9-]{0,47}\z' -or $id -cnotin $known) {
                            $problem = 'unknown-check'; throw 'check'
                        }
                        if ([string]::IsNullOrWhiteSpace($detail) -or $detail.Length -gt 160 -or
                            $detail -match '[\p{Cc}\\]|:/|//') { $problem = 'detail'; throw 'detail' }
                        if ($results.ContainsKey($id)) {
                            if (!$results[$id] -or $pass) { $problem = 'duplicate'; throw 'duplicate' }
                            # Probe permits exactly one true -> false downgrade. Failure is final.
                        } elseif ($pass) {
                            $problem = 'detail'
                            switch ($id) {
                                'probe-loaded' { if ($detail -cne 'melon-init') { throw 'init' } }
                                'unity-frame' { if ($detail -cne 'melon-onupdate') { throw 'frame' } }
                                'plugin-loaded' {
                                    if ($detail -cnotmatch '\Aversion=[0-9]+\.[0-9]+\.[0-9]+\z') { throw 'version' }
                                    $version = $detail
                                }
                                'session-ready' { if ($detail -cne 'host-complete') { throw 'host' } }
                                'input-callback' {
                                    if ($detail -cnotmatch '\Anew-samples=([1-9][0-9]{0,9})\z' -or
                                        [long]$Matches[1] -gt [int]::MaxValue) { throw 'callback' }
                                }
                                'probe-error' { $problem = 'probe-error'; throw 'impossible' }
                                'engine-error' { $problem = 'engine-error'; throw 'impossible' }
                            }
                            if ($isDuo) {
                                $next = [array]::IndexOf($Required,$id)
                                if ($next -lt 0 -or $next -le $phase) { $problem='order'; throw 'order' }
                                Read-DuoDetail $Role $id $detail $data
                            } elseif ($Role -eq 'engine') {
                                $next = switch ($id) {
                                    'engine-loaded' { 0 }
                                    'engine-ready' { 1 }
                                    'engine-complete' { 3 }
                                    default { 2 }
                                }
                            } else {
                                $next = [array]::IndexOf($observe,$id)
                                if ($next -lt 0) { $next = 4 }
                            }
                            if ($next -lt $phase) { $problem = 'order'; throw 'order' }
                            $phase = $next
                        }
                        $previous = $ms
                        $results[$id] = $pass
                        $timing[$id] = $ms
                    } finally { $doc.Dispose() }
                }
                $problem = ''
                $state = 'PASS'
            }
        }
    } catch {
        # Exceptions can contain untrusted text. Only the fixed stage code leaves this function.
    }
    $failed = @($results.Keys | Where-Object { !$results[$_] } | Sort-Object)
    $missing = @($Required | Where-Object { !$results.ContainsKey($_) })
    if ($failed.Count) { $state = 'FAIL' }
    if ($state -eq 'PASS' -and $missing.Count) { $state = 'UNRUN' }
    [pscustomobject]@{
        Role=$Role; Status=$state; Events=$line; LastMs=$previous; AtMs=$timing
        Passed=@($results.Keys | Where-Object { $results[$_] } | Sort-Object)
        Missing=$missing; Failed=$failed; Problem=$problem
        Version=$version; Digest=$digest; Duo=$data
    }
}

$reports = @()
$problem = ''
$status = 'FAIL'
$label = 'Invalid'
if (!$primary.ContainsKey($Suite)) { $problem = 'invalid-suite' }
elseif ($Run -cnotmatch '\A[0-9a-f]{32}\z') { $problem = 'invalid-run' }
elseif (!$Path -or ($PeerPath -and !$guest.ContainsKey($Suite))) { $problem = 'invalid-paths' }
else {
    $label = $primary.Keys | Where-Object { $_ -eq $Suite }
    $paired = $guest.ContainsKey($label)
    $role = if ($isDuo) { 'host' } elseif ($paired) { 'driver' } elseif ($label -eq 'Engine') { 'engine' } else { 'local' }
    $reports += Read-Trial $Path $role $primary[$label]
    if ($paired) {
        if (!$PeerPath) { $problem = 'missing-peer' }
        else {
            $reports += Read-Trial $PeerPath guest $guest[$label]
            if ($reports[0].Digest -and $reports[0].Digest -ceq $reports[1].Digest) { $problem = 'same-log' }
            elseif ($reports[0].Version -and $reports[1].Version -cne '' -and
                $reports[0].Version -cne $reports[1].Version) { $problem = 'version-mismatch' }
        }
    }
    if ($reports.Status -contains 'FAIL' -or $problem -in 'version-mismatch','same-log') { $status = 'FAIL' }
    elseif ($problem -or $reports.Status -contains 'UNRUN') { $status = 'UNRUN' }
    else { $status = 'PASS' }
    if ($isDuo -and $status -ceq 'PASS') {
        $problem = Compare-DuoTrial $reports[0].Duo $reports[1].Duo
        if ($problem) { $status = 'FAIL' }
    }
}
$summary = [ordered]@{
    Suite=$label; Status=$status; Problem=$problem
    Trials=@($reports | Select-Object Role,Status,Events,LastMs,Passed,Missing,Failed,Problem,AtMs)
}
if ($isDuo -and $status -ceq 'PASS') {
    $a = $reports[0].Duo
    $b = $reports[1].Duo
    $summary.PluginSHA256 = $a.Plugin
    $summary.Steps = 2*$duoSteps.cleanup
    $summary.Packets = $a.Sent+$b.Sent
    $summary.Poses = $a.SentPoses+$b.SentPoses
    $summary.Dropped = $a.Dropped+$b.Dropped
    if ($BlockedExit) {
        $summary.BlockedExit=[ordered]@{Geometry='Unity test curbs';Seats=@(0,1);Exits=4;HoldMs=1000
            StockTerrain='UNRUN';RearSeats='UNRUN'}
    }
}
if ($IncludePluginVersion -and $status -ceq 'PASS' -and $label -ceq 'Solo') {
    # The only source metadata requested by the recorded exporter is the validated numeric version.
    $summary.PluginVersion = $reports[0].Version.Substring('version='.Length)
}
if ($Json) { ConvertTo-Json -InputObject $summary -Depth 6 -Compress }
else {
    "$status $label $problem".TrimEnd()
    foreach ($report in $reports) {
        "$($report.Role) $($report.Status) events=$($report.Events) ms=$($report.LastMs) $($report.Problem)".TrimEnd()
        if ($report.Missing.Count) { "  UNRUN $($report.Missing -join ' ')" }
        if ($report.Failed.Count) { "  FAIL $($report.Failed -join ' ')" }
    }
}
if ($status -eq 'PASS') { exit 0 }
if ($status -eq 'UNRUN') { exit 2 }
exit 1
