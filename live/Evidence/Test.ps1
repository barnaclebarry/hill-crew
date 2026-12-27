#Requires -Version 7.2
# Offline synthetic regressions and mandatory replay of the repository's two recordings.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$elapsed = [Diagnostics.Stopwatch]::StartNew()
$reader = Join-Path $PSScriptRoot 'Read.ps1'
$folder = Join-Path $PSScriptRoot "artifacts/$([guid]::NewGuid().ToString('N'))"
$local = Join-Path $folder 'sensitive-driver.jsonl'
$peer = Join-Path $folder 'sensitive-guest.jsonl'
$capture = Join-Path $folder 'private-anchor.json'
$published = Join-Path $folder 'published'
$exporter = Join-Path $PSScriptRoot 'Export.ps1'
$replayer = Join-Path $PSScriptRoot 'Replay.ps1'
$pluginHash = 'A5' * 32
$token = '0123456789abcdef0123456789abcdef'
$other = 'fedcba9876543210fedcba9876543210'
$script:count = 0

function New-Event($Id,$Detail='synthetic',$Pass=$true,$Ms=5) {
    [ordered]@{run=$token;ms=$Ms;check=$Id;pass=$Pass;detail=$Detail} | ConvertTo-Json -Compress
}
function New-Marks([string[]]$Ids) { foreach ($id in $Ids) { New-Event $id } }
function Set-Log($Rows,$File=$local) { [IO.File]::WriteAllText($File,($Rows -join "`n")+"`n") }
function Assert-Result($Suite,$Expected,$Reason='',$PeerPath='',$RunId=$token) {
    $out = & $reader -Suite $Suite -Path $local -Run $RunId -PeerPath $PeerPath -Json
    $code = $LASTEXITCODE
    $summary = $out | ConvertFrom-Json
    $codes = @{PASS=0;FAIL=1;UNRUN=2}
    $reasons = @($summary.Problem) + @($summary.Trials | ForEach-Object { $_.Problem })
    if ($summary.Status -cne $Expected -or $code -ne $codes[$Expected] -or
        ($Reason -and $Reason -cnotin $reasons) -or $out -match "sensitive|$token|$other|synthetic|version=") {
        throw "Case $($script:count+1) expected $Suite $Expected $Reason (check status, code and redaction)."
    }
    $script:count++
    $script:last = $summary
}

function Assert-Export([string]$Label,[bool]$Ok,[string]$Id=$token,[string]$Sha=$pluginHash) {
    if ([IO.File]::Exists($capture)) { [IO.File]::Delete($capture) }
    $out = & $exporter -Path $local -Run $Id -Suite $Label -PluginSha256 $Sha -OutFile $capture
    $code = $LASTEXITCODE
    if (($code -eq 0) -ne $Ok -or [IO.File]::Exists($capture) -ne $Ok -or
        ($out -join '') -match "sensitive|$token|$other|synthetic|PASS" -or
        ($Ok -and $out -cnotlike "RECORDED $Label checks=*")) { throw 'Recorded export verdict or redaction.' }
    $script:count++
}

function Assert-Replay([string]$Label,[bool]$Ok) {
    $out = & $replayer -Path $capture -Suite $Label
    $code = $LASTEXITCODE
    if (($code -eq 0) -ne $Ok -or ($out -join '') -match "sensitive|$token|$other|synthetic|PASS" -or
        ($Ok -and $out -cnotlike "RECORDED $Label checks=*")) { throw 'Recorded replay verdict or redaction.' }
    $script:count++
}

. (Join-Path $PSScriptRoot 'Recordings.ps1')

function Assert-PairRejected([string]$Reason) {
    try { $null = Test-PublishedAnchors $published }
    catch {
        if ($_.Exception.Message -cne $Reason) { throw }
        $script:count++
        return
    }
    throw 'Invalid repository recording pair accepted.'
}

$boot = @(
    New-Event 'probe-loaded' 'melon-init' $true 0
    New-Event 'unity-frame' 'melon-onupdate' $true 1
    New-Event 'plugin-loaded' 'version=0.2.0' $true 1
)
$observe = $boot + @(
    New-Event 'session-ready' 'host-complete' $true 2
    New-Event 'input-callback' 'new-samples=3' $true 3
)
$walk = @(New-Marks people-exit,people-avatar-hand,people-walk)
$pickup = @(New-Marks rig-pickup,rig-cancel)
$motor = @(New-Marks rig-clip-tree,rig-reel-in,rig-pay-out,rig-stop,rig-detach)
$driver = $observe + @(New-Marks people-driver-board)
$rider = $observe + $walk + @(New-Marks people-board,people-passenger-suppression,people-passenger-follow,people-dismount,people-recover)

[void][IO.Directory]::CreateDirectory($folder)
try {
    Assert-Result Boot UNRUN absent
    [IO.File]::WriteAllBytes($local,[byte[]]@())
    Assert-Result Boot UNRUN empty
    Set-Log $boot
    Assert-Result Boot PASS
    Assert-Result Observe UNRUN
    if ($last.Trials[0].Missing.Count -ne 2) { throw 'Observe must require the session and sample.' }
    Assert-Result Unknown FAIL invalid-suite
    Assert-Result Boot FAIL invalid-run '' $token.ToUpperInvariant()
    Assert-Result Boot FAIL wrong-run '' $other
    Assert-Result Boot FAIL invalid-paths $local
    Set-Log $observe
    Assert-Result Observe PASS
    if ($last.Trials[0].AtMs.'probe-loaded' -ne 0 -or $last.Trials[0].AtMs.'input-callback' -ne 3) {
        throw 'Replay clock did not preserve milestone times.'
    }
    Assert-Result Solo UNRUN
    Set-Log ($observe + $walk + (New-Event people-return))
    Assert-Result Solo PASS
    Set-Log ($observe + $pickup + $motor + (New-Event rig-key-release))
    Assert-Result Rigging PASS
    Set-Log ($observe + @(New-Marks people-blocked-exit,people-reset,rig-clip-portable,rig-clip-direct,rig-timeout))
    Assert-Result Observe PASS

    # Check the complete stream even after all required milestones have passed.
    Set-Log ($observe + (New-Event probe-error 'sensitive' $false))
    Assert-Result Boot FAIL
    if ('probe-error' -notin $last.Trials[0].Failed) { throw 'Missing failed probe.' }
    Set-Log ($observe + (New-Event rig-timeout) + (New-Event rig-timeout 'sensitive' $false))
    Assert-Result Observe FAIL
    if ('rig-timeout' -in $last.Trials[0].Passed -or 'rig-timeout' -notin $last.Trials[0].Failed) {
        throw 'Downgrade failed.'
    }
    Set-Log ($observe + (New-Event rig-timeout 'sensitive' $false) + (New-Event rig-timeout))
    Assert-Result Observe FAIL duplicate
    Set-Log ($observe + (New-Event rig-timeout) + (New-Event rig-timeout))
    Assert-Result Observe FAIL duplicate
    Set-Log ($observe + (New-Event probe-error))
    Assert-Result Observe FAIL probe-error
    Set-Log ($observe + (New-Event 'sensitive-unknown'))
    Assert-Result Observe FAIL unknown-check
    Set-Log ($observe + (New-Event people-exit 'synthetic' $true 2))
    Assert-Result Observe FAIL clock
    Set-Log @($boot[0],$boot[2],$boot[1])
    Assert-Result Boot FAIL order
    Set-Log ($observe + (New-Event people-exit).Replace($token,$other))
    Assert-Result Observe FAIL wrong-run
    Set-Log ($observe -replace 'new-samples=3','new-samples=0')
    Assert-Result Observe FAIL detail
    Set-Log ($observe -replace 'new-samples=3','new-samples=9999999999')
    Assert-Result Observe FAIL detail
    Set-Log ($boot + (New-Event plugin-loaded version-mismatch $false))
    Assert-Result Boot FAIL
    Set-Log ($observe + (New-Event people-exit 'C:\sensitive'))
    Assert-Result Observe FAIL detail
    Set-Log ($observe + (New-Event people-exit ('a' * 161)))
    Assert-Result Observe FAIL detail

    $valid = New-Event people-exit
    foreach ($bad in @(
        $valid.Replace('"ms":5','"ms":"5"')
        $valid.Replace('"ms":5','"ms":5.0')
        $valid.Replace('"ms":5','"ms":5,"ms":5')
        $valid.Replace('"ms":5','"ms":5,"extra":"sensitive"')
        $valid.Replace('"pass":true','"pass":1')
        $valid.Replace('"pass":true','"pass":"true"')
        $valid.Replace('"pass":true,','')
        $valid.Replace('"check"','"Check"')
        '[]'
    )) {
        Set-Log ($observe + $bad)
        Assert-Result Boot FAIL schema
    }
    Set-Log ($observe + '{"sensitive":')
    Assert-Result Observe FAIL json
    Set-Log ($observe + '')
    Assert-Result Observe FAIL json
    [IO.File]::WriteAllText($local,($observe -join "`n"))
    Assert-Result Observe FAIL truncated
    [IO.File]::WriteAllBytes($local,[byte[]]@(0xff,10))
    Assert-Result Observe FAIL encoding
    [IO.File]::WriteAllBytes($local,[byte[]]::new(131073))
    Assert-Result Observe FAIL size
    Set-Log ($observe + (New-Event people-avatar-hand "sensitive`ntext"))
    Assert-Result Observe FAIL detail

    Set-Log $driver
    Assert-Result PairedSeats UNRUN missing-peer
    Assert-Result PairedSeats UNRUN absent $peer
    Set-Log $rider $peer
    Assert-Result PairedSeats PASS '' $peer
    Assert-Result Paired UNRUN '' $peer
    $driverAll = $driver + $motor + (New-Event rig-remote-control)
    $guestAll = $rider + $pickup
    Set-Log $driverAll
    Set-Log $guestAll $peer
    Assert-Result PairedRigging PASS '' $peer
    Assert-Result Paired PASS '' $peer
    Set-Log $driverAll $peer
    Assert-Result Paired FAIL same-log $peer
    Set-Log ($guestAll -replace $token,$other) $peer
    Assert-Result Paired FAIL wrong-run $peer
    Set-Log ($guestAll -replace 'version=0.2.0','version=0.2.1') $peer
    Assert-Result Paired FAIL version-mismatch $peer
    Set-Log ($guestAll + (New-Event people-avatar-hand 'sensitive' $false)) $peer
    Assert-Result Paired FAIL '' $peer
    Set-Log $guestAll
    Set-Log $driverAll $peer
    Assert-Result Paired UNRUN '' $peer

    # A different emitter uses the same envelope in a separate file.
    $engineStart = @(
        New-Event engine-loaded 'Engine loaded (test) - ready?'
        New-Event engine-ready 'Engine ready, platforms: 1/1.'
    )
    $middle = @(New-Marks engine-rig-carry,engine-people-seat,engine-rig-hide,engine-people-avatar,
        engine-key-press,engine-key-release,engine-key-cleanup,
        engine-people-sprint,engine-people-jump,engine-people-eye,
        engine-view-eye,engine-view-wall,engine-view-recovery,engine-view-hood,engine-view-cleanup,
        engine-winch-struct,engine-winch-axes,engine-winch-reel,engine-winch-pay,
        engine-winch-stop,engine-winch-release,engine-winch-timeout,engine-winch-loss,
        engine-rig-retarget,engine-people-wall,engine-rig-cleanup,engine-people-walk,
        engine-rig-pickup,engine-people-cleanup,engine-rig-blocked,engine-people-ground)
    $done = New-Event engine-complete ('.' * 160)
    $engineRows = $engineStart + $middle + $done
    Set-Log $engineRows
    Assert-Result Engine PASS
    if ($last.Trials[0].Passed.Count -ne 34) { throw 'Expected 34 engine milestones.' }
    Set-Log @($engineRows | Where-Object { $_ -notmatch 'engine-view-|engine-people-(sprint|jump|eye)' })
    Assert-Result Engine UNRUN
    if ($last.Trials[0].Missing.Count -ne 8) { throw 'Old recordings cannot satisfy the current engine gate.' }
    Assert-Export Engine $false
    Set-Log @($engineRows | Where-Object { $_ -notmatch 'engine-key-' })
    Assert-Result Engine UNRUN
    if ($last.Trials[0].Missing.Count -ne 3) { throw 'A historical engine log needs all three key checks.' }
    Set-Log $engineRows
    Assert-Result Boot FAIL unknown-check
    Assert-Result Engine FAIL invalid-paths $peer
    Assert-Result Engine FAIL wrong-run '' $other
    foreach ($absent in $engineRows) {
        Set-Log @($engineRows | Where-Object { $_ -cne $absent })
        Assert-Result Engine UNRUN
        if ($last.Trials[0].Missing.Count -ne 1) { throw 'Missing engine milestone.' }
    }
    Set-Log ($engineStart + $done + $middle)
    Assert-Result Engine FAIL order
    Set-Log ($middle + $engineStart + $done)
    Assert-Result Engine FAIL order
    Set-Log ($engineRows + $middle[0])
    Assert-Result Engine FAIL duplicate
    Set-Log ($engineRows + (New-Event engine-error 'sensitive' $false))
    Assert-Result Engine FAIL
    Set-Log ($engineRows + (New-Event probe-error 'sensitive' $false))
    Assert-Result Engine FAIL
    Set-Log ($engineRows + (New-Event engine-error))
    Assert-Result Engine FAIL engine-error
    Set-Log ($engineRows + (New-Event people-exit))
    Assert-Result Engine FAIL unknown-check
    Set-Log $observe
    Assert-Result Engine FAIL unknown-check
    Set-Log ($observe + (New-Event engine-ready))
    Assert-Result Observe FAIL unknown-check
    Set-Log ($engineStart + $middle + (New-Event engine-complete ('!' * 161)))
    Assert-Result Engine FAIL detail
    Set-Log $guestAll

    $out = & pwsh -NoProfile -File $reader -Path $local -Run $token -Suite Observe
    if ($LASTEXITCODE -or $out[0] -cne 'PASS Observe' -or ($out -join '') -match "sensitive|$token|synthetic") {
        throw 'Plain CLI output or exit status.'
    }
    $script:count++
    Set-Log ($observe + '{"sensitive":')
    $out = & pwsh -NoProfile -File $reader -Path $local -Run $token -Suite Observe -Json 2>&1
    if ($LASTEXITCODE -ne 1 -or ($out -join '') -match "sensitive|$token|synthetic" -or
        ($out | ConvertFrom-Json).Status -cne 'FAIL') { throw 'Failed CLI leaked input or returned success.' }
    $script:count++
    # Standalone tools still accept the minimal nine-event Solo suite.
    $soloRows = $observe + $walk + (New-Event people-return)
    Set-Log $observe
    Assert-Export Solo $false
    Set-Log $soloRows
    Assert-Export Engine $false
    Assert-Export Boot $false
    Assert-Export Solo $false $other
    Assert-Export Solo $false $token 'bad-hash'
    Assert-Export Solo $false $token ($token * 2)
    Assert-Export Solo $true
    Assert-Replay Solo $true
    Assert-Replay Engine $false
    $snapshot = [IO.File]::ReadAllText($capture)
    $baseline = $snapshot | ConvertFrom-Json
    if ($baseline.count -ne 9 -or $baseline.pluginVersion -cne '0.2.0' -or
        $baseline.versionSource -cne 'observed' -or $baseline.pluginSha256 -cne $pluginHash -or
        $snapshot -match "sensitive|$token|synthetic|version=|new-samples|[\\/]|detail|PASS|jsonl") {
        throw 'Solo anchor contains unapproved information.'
    }
    Assert-PairRejected 'Missing recorded anchor directory.'
    [void][IO.Directory]::CreateDirectory($published)
    $soloFile = Join-Path $published 'Solo.json'
    [IO.File]::WriteAllText($soloFile,$snapshot)
    Assert-PairRejected 'Both Engine.json and Solo.json are required.'
    [IO.File]::Delete($soloFile)
    $null = & $exporter -Path $local -Run $token -Suite Solo -PluginSha256 $pluginHash -OutFile $capture
    if (!$LASTEXITCODE -or [IO.File]::ReadAllText($capture) -cne $snapshot) { throw 'Anchor overwrite.' }
    $script:count++
    [IO.File]::WriteAllText($local,$snapshot)
    Assert-Result Solo FAIL schema
    foreach ($bad in @(
        $snapshot.Replace('"count":9','"count":8')
        $snapshot.Replace('people-exit','other-check')
        $snapshot.Replace('"schema":1','"schema":1,"schema":1')
        $snapshot.Replace('RECORDED','PASS')
        $snapshot.Replace('0.2.0','0.2.1')
        $snapshot.Replace($pluginHash,('BC' * 32))
        $snapshot.Replace('"unity-frame":1','"unity-frame":0')
        $snapshot.Replace('"suite":','"detail":"sensitive","suite":')
        $snapshot.TrimEnd()
        ('x'*4097)
    )) {
        [IO.File]::WriteAllText($capture,$bad)
        Assert-Replay Solo $false
    }
    Set-Log ($soloRows + (New-Event people-exit 'sensitive' $false))
    Assert-Export Solo $false
    Set-Log ($soloRows + '{"sensitive":')
    Assert-Export Solo $false
    Set-Log ($soloRows + (New-Event people-board))
    Assert-Export Solo $false
    Set-Log ($soloRows + (New-Event rig-pickup))
    Assert-Export Solo $false
    Set-Log ($soloRows + $pickup)
    Assert-Export Solo $true
    Assert-Replay Solo $true
    if (([IO.File]::ReadAllText($capture) | ConvertFrom-Json).count -ne 11) { throw 'Optional pickup coverage.' }
    Set-Log @($engineRows | Where-Object { $_ -notmatch 'engine-key-' })
    Assert-Export Engine $false
    Set-Log ($engineRows + (New-Event engine-error 'sensitive' $false))
    Assert-Export Engine $false
    Set-Log ($engineStart + $middle + (New-Event engine-complete 'sensitive' $true 94))
    Assert-Export Solo $false
    Assert-Export Engine $true
    Assert-Replay Engine $true
    Assert-Replay Solo $false
    $snapshot = [IO.File]::ReadAllText($capture)
    $baseline = $snapshot | ConvertFrom-Json
    if ($baseline.count -ne 34 -or $baseline.elapsedMs -ne 89 -or $baseline.atMs.'engine-loaded' -ne 0 -or
        $baseline.atMs.'engine-complete' -ne 89 -or $baseline.versionSource -cne 'project' -or
        $snapshot -match "sensitive|$token|synthetic|platforms|detail|PASS|jsonl") { throw 'Engine anchor redaction or timing.' }
    $script:count++
    $engineFile = Join-Path $published 'Engine.json'
    [IO.File]::WriteAllText($engineFile,$snapshot)
    Assert-PairRejected 'Both Engine.json and Solo.json are required.'
    # Export each negative case independently so all checksums and individual replays are valid.
    $matching = $soloRows -replace 'version=0\.2\.0',("version=" + $baseline.pluginVersion)
    Set-Log $matching
    Assert-Export Solo $true
    [IO.File]::Copy($capture,$soloFile)
    Assert-PairRejected 'Repository coverage requires 34 Engine and 11 Solo milestones including pickup and cancel.'
    $different = if ($baseline.pluginVersion -ceq '1.0.0') { '1.0.1' } else { '1.0.0' }
    Set-Log (($soloRows + $pickup) -replace 'version=0\.2\.0',"version=$different")
    Assert-Export Solo $true
    [IO.File]::Copy($capture,$soloFile,$true)
    Assert-PairRejected 'Recorded plugin version mismatch.'
    Set-Log ($matching + $pickup)
    Assert-Export Solo $true $token ('6C' * 32)
    [IO.File]::Copy($capture,$soloFile,$true)
    Assert-PairRejected 'Recorded plugin hash mismatch.'
    Assert-Export Solo $true
    [IO.File]::Copy($capture,$soloFile,$true)
    $detected = @(Test-PublishedAnchors $published)
    $same = Test-PublishedAnchors $published -PluginSha256 $pluginHash.ToLowerInvariant()
    $otherBuild = Test-PublishedAnchors $published -PluginSha256 ('6C' * 32)
    if (!$same.samePlugin -or $otherBuild.samePlugin -or $same.kind -cne 'RECORDED' -or
        $same.engineChecks -ne 34 -or $same.soloChecks -ne 11 -or
        $same.pluginSHA256 -cne $otherBuild.pluginSHA256) { throw 'Recorded build comparison.' }
    $script:count++
    if ($detected.Count -ne 2 -or !($detected -clike 'RECORDED Engine checks=34 *') -or
        !($detected -clike 'RECORDED Solo checks=11 *')) { throw 'Anchor discovery.' }
    $script:count++
    [IO.File]::WriteAllText($engineFile,$snapshot.Replace('engine-key-release','engine-key-cleanup'))
    Assert-PairRejected 'Recorded anchor regression.'
    Test-PublishedAnchors (Join-Path $PSScriptRoot 'recorded')
    'PASS {0} synthetic evidence checks in {1:n2}s' -f $script:count,$elapsed.Elapsed.TotalSeconds
} finally {
    foreach ($file in $local,$peer,$capture) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    if ([IO.Directory]::Exists($published)) {
        foreach ($name in 'Engine.json','Solo.json') { [IO.File]::Delete((Join-Path $published $name)) }
        [IO.Directory]::Delete($published)
    }
    [IO.Directory]::Delete($folder)
}
