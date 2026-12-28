#Requires -Version 7.2
# Keep test runs off non-local daemons, even when a developer switches Docker contexts.
function Assert-LabEndpoint([string]$Endpoint) {
    if ($Endpoint -cnotmatch '\Anpipe:////\./pipe/(dockerDesktopLinuxEngine|docker_engine)\z') {
        throw 'Select a local Docker Desktop Linux engine before running this lab.'
    }
}
function Assert-LabSnapshot([string]$Cache,[Collections.IDictionary]$FieldAssets) {
    Assert-LabPath $Cache
    $key=[IO.Path]::GetFileName($Cache)
    $manifest=Join-Path $Cache 'inventory.json'
    Assert-LabPath $manifest
    if ($key -cnotmatch '\A27598189-[A-F0-9]{64}\z' -or $key -cne ('27598189-'+(Get-LabSha $manifest))) {
        throw 'Snapshot manifest mismatch. Prepare a fresh private copy.'
    }
    $files=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json -AsHashtable
    foreach ($required in 'game/over the hill.exe','game/GameAssembly.dll','game/version.dll','dotnet/dotnet.exe',
        'game/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll','game/UserLibs/JoofOTHFramework.dll') {
        if (!$files.Contains($required)) { throw 'Incomplete snapshot.' }
    }
    # Enumerate the tree itself. Never follow an inventory path outside it.
    foreach ($f in Get-LabFiles $Cache) {
        $name=[IO.Path]::GetRelativePath($Cache,$f.FullName).Replace('\','/')
        if ($name -ceq 'inventory.json') { continue }
        if ($name -match '^game/(userdata|mods|plugins|saves)/|wheeltuning' -or
            !$files.Contains($name)) { throw 'Unverified lab file. Prepare a fresh private copy.' }
        # Only the field launcher opts in. The Docker lab always hashes all inputs.
        $bulk = $null -ne $FieldAssets -and $name -cmatch '^game/over the hill_Data/.+\.(bundle|resS|bank|resource|assets)$'
        $mark = "$($files[$name]):$($f.Length):$($f.CreationTimeUtc.Ticks):$($f.LastWriteTimeUtc.Ticks)"
        if (!$bulk -or $FieldAssets[$name] -cne $mark) {
            if ((Get-LabSha $f.FullName) -cne $files[$name]) { throw 'Unverified lab file. Prepare a fresh private copy.' }
            if ($bulk) { $FieldAssets[$name]=$mark }
        }
        $files.Remove($name)
    }
    if ($files.Count) { throw 'Missing snapshot inputs.' }
}
function Get-LabCpuLimit([string]$Value) {
    if ([string]::IsNullOrEmpty($Value)) { return 6 }
    if ($Value -cnotmatch '\A[1-6]\z') { throw 'HILLCREW_LAB_CPUS must be a whole number from 1 to 6 per isolated player.' }
    return [int]$Value
}
function Assert-LabContainer($Info,[string]$Id,[string]$LoopbackOf,[ValidateRange(1,6)][int]$CpuLimit=6) {
    # Only the second player may share the freshly inspected first player's
    # network namespace. That namespace is created with --network=none.
    $name = "/hillcrew-lab-$Id"
    $network = 'none'
    if ($LoopbackOf) {
        if ($LoopbackOf -cnotmatch '\A[a-f0-9]{64}\z' -or $Info.Id -ceq $LoopbackOf) {
            throw 'Missing or invalid isolated partner.'
        }
        $name += '-guest'
        $network = "container:$LoopbackOf"
    }
    if ($Info.HostConfig.NanoCpus -ne (1000000000L * $CpuLimit)) { throw 'Unexpected CPU quota for isolated player.' }
    if ($Id -cnotmatch '\A[a-f0-9]{32}\z' -or $Info.Config.Labels.'hillcrew.run' -cne $Id -or
        $Info.Name -cne $name -or $Info.Config.User -cne '10001:10001' -or
        $Info.HostConfig.NetworkMode -cne $network -or $Info.HostConfig.Privileged -or
        $Info.HostConfig.CapDrop -notcontains 'ALL' -or $Info.HostConfig.SecurityOpt -notcontains 'no-new-privileges' -or
        $Info.Mounts.Count -ne 2 -or $Info.Mounts.Destination -notcontains '/snapshot' -or
        $Info.Mounts.Destination -notcontains '/fixture' -or @($Info.Mounts|Where-Object {$_.RW -or $_.Type -ne 'bind'}).Count) {
        throw 'Unexpected container or writable external mount.'
    }
}
function Get-LabResult([string]$Run,[string]$Directory,[string]$Suite,[switch]$BlockedExit) {
    if ($BlockedExit -and $Suite -ne 'Duo') { throw 'Wrong suite for the blocked exit.' }
    $relative=switch ($Suite) {
        Engine { 'engine/events.jsonl' }
        Duo { 'duo/events.jsonl' }
        default { 'events.jsonl' }
    }
    $path=Join-Path $Directory $relative
    $extra=@{}
    $trials=1
    if ($Suite -eq 'Duo') {
        $extra.PeerPath=Join-Path $Directory 'guest/duo/events.jsonl'
        if ($BlockedExit) { $extra.BlockedExit=$true }
        $trials=2
    }
    $report=& (Join-Path $PSScriptRoot '../Evidence/Read.ps1') -Path $path -Run $Run -Suite $Suite -Json @extra
    $rc=$LASTEXITCODE
    $summary=$report|ConvertFrom-Json
    $expected=@('PASS','FAIL','UNRUN')
    if ($rc -notin 0,1,2 -or !$summary -or $summary.Suite -cne $Suite -or
        $expected[$rc] -cne $summary.Status -or $summary.Trials.Count -ne $trials) { throw 'Invalid evidence reader response.' }
    if ($Suite -eq 'Duo' -and $summary.Status -ceq 'PASS' -and
        $summary.PluginSHA256 -cne (Get-LabSha (Join-Path $Directory 'fixture/HillCrew.dll'))) {
        $summary.Status='FAIL'
        $summary.Problem='staged-plugin-mismatch'
    }
    if ($BlockedExit -and $summary.Status -ceq 'PASS' -and
        ($summary.BlockedExit.Exits -ne 4 -or $summary.Steps -ne 1214)) {
        $summary.Status='FAIL'
        $summary.Problem='missing-blocked-exit'
    }
    return $summary
}

# Keep runtime diagnostics separate from check credit. A process that exits
# without evidence cannot pass, even with a zero exit code.
function Get-LabOutcome([string[]]$Results,[bool]$Terminal,$Runtime) {
    if (!$Results.Count -or @($Results | Where-Object { $_ -cnotin 'PASS','UNRUN','FAIL' }).Count -or
        $Runtime.Running -isnot [bool] -or $Runtime.OOMKilled -isnot [bool] -or $null -eq $Runtime.ExitCode) {
        throw 'Missing or invalid lab runtime state.'
    }
    $reason = if ($Runtime.OOMKilled) { 'out-of-memory' }
        elseif (!$Runtime.Running) { 'player-exited' }
        elseif ($Results -ccontains 'FAIL') { 'check-failed' }
        elseif (!$Terminal) { 'timeout' }
        elseif ($Results -ccontains 'UNRUN') { 'missing-evidence' }
        else { 'complete' }
    $state = if ($Results -ccontains 'FAIL') { 'FAIL' }
        elseif ($reason -eq 'complete') { 'PASS' }
        elseif ($Terminal -and ($Runtime.OOMKilled -or (!$Runtime.Running -and $Runtime.ExitCode -ne 0))) { 'FAIL' }
        else { 'UNRUN' }
    $code = if (!$Runtime.Running) { [int]$Runtime.ExitCode } else { $null }
    [pscustomobject]@{ State=$state; Reason=$reason; ExitCode=$code }
}

# Keep the strictest verdict. An exited player explains a peer's socket failure or timeout.
function Get-LabSummaryOutcome([object[]]$Outcomes,[string]$PairStatus) {
    if ($Outcomes.Count -notin 1,2 -or ($Outcomes.Count -eq 1 -and $PairStatus) -or
        ($Outcomes.Count -eq 2 -and $PairStatus -cnotin 'PASS','FAIL','UNRUN')) { throw 'Invalid player results.' }
    $states=@($Outcomes.State)
    if ($PairStatus) { $states+=$PairStatus }
    if (@($states | Where-Object { $_ -cnotin 'PASS','FAIL','UNRUN' }).Count) { throw 'Invalid player verdict.' }
    $state=if ($states -ccontains 'FAIL') { 'FAIL' } elseif ($states -ccontains 'UNRUN') { 'UNRUN' } else { 'PASS' }
    $reason=if ($state -ceq 'FAIL') { 'check-failed' } elseif ($state -ceq 'UNRUN') { 'missing-evidence' } else { 'complete' }
    $summary=[pscustomobject]@{ State=$state; Reason=$reason; ExitCode=$null; ExitedPlayer=$null }
    for ($i=0; $i -lt $Outcomes.Count; $i++) {
        $row=$Outcomes[$i]
        if ($row.Reason -cin 'out-of-memory','player-exited') {
            $summary.Reason=$row.Reason
            $summary.ExitCode=$row.ExitCode
            $summary.ExitedPlayer=$i+1
            break
        }
        if ($row.Reason -ceq 'timeout' -and $state -ceq 'UNRUN') { $summary.Reason='timeout' }
    }
    return $summary
}
