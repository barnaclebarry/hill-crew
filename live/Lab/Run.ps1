#Requires -Version 7.2
<#
Run actual Unity, MelonLoader, the release plugin and separate test assemblies.
No Steam account, external network or writable host mount is supplied. Duo
uses two players sharing only a private loopback network. No online session.
#>
[CmdletBinding()]
param(
    [ValidateSet('Engine','Boot','Duo','Play')][string]$Suite='Engine',
    [ValidateSet('batch','window')][string]$Mode='batch',
    [ValidateRange(30,600)][int]$TimeoutSeconds=210,
    [string]$GameDir,
    [switch]$Refresh,
    [switch]$RebuildImage,
    [switch]$Json,
    [switch]$BlockedExit,
    [int]$PlayOwner,
    [string]$PlayLease
)
$ErrorActionPreference='Stop'
if ($BlockedExit -and $Suite -ne 'Duo') { throw '-BlockedExit requires the isolated Duo lab.' }
if (!$IsWindows) { throw 'Use Docker Desktop with Linux containers on a Windows game development PC.' }
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
. (Join-Path $PSScriptRoot 'Support.ps1')
$cpuLimit=Get-LabCpuLimit $env:HILLCREW_LAB_CPUS
$timer=[Diagnostics.Stopwatch]::StartNew()
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$id=[guid]::NewGuid().ToString('N')
$play=$Suite -eq 'Play'
$duo=$Suite -in 'Duo','Play'
if ($play) {
    if ($PlayOwner -le 0 -or $PlayLease -cnotmatch '^[a-f0-9]{32}$' -or $Mode -ne 'batch' -or $Json) {
        throw 'Use Play-HillCrew.cmd to open the two interactive windows.'
    }
    $owner=[Diagnostics.Process]::GetProcessById($PlayOwner)
    $stop=[Threading.EventWaitHandle]::OpenExisting("Local\HillCrew-Play-$PlayLease")
    function Test-PracticeExit { $owner.HasExited -or $stop.WaitOne(0) }
    if (Test-PracticeExit) { return }
    "STAGE|Checking the private game copy"
}
if ($Mode -eq 'window' -and !$PSBoundParameters.ContainsKey('TimeoutSeconds')) {
    $TimeoutSeconds=480  # allow for startup and software rendering on each private display
}
$dir=Get-LabRun (Join-Path $root 'artifacts/live') $id
$fixture=Join-Path $dir 'fixture'
[void][IO.Directory]::CreateDirectory($fixture)
$diag=Join-Path $dir 'build.log'
$requested=if ($env:DOCKER_HOST){$env:DOCKER_HOST}else{docker context inspect --format '{{.Endpoints.docker.Host}}'}
Assert-LabEndpoint $requested
$client=@('--host',$requested)
if ($play -and !(docker @client info --format '{{.OSType}}' 2>$null)) {
    'STAGE|Starting Docker Desktop'
    docker desktop start --timeout 90 *> $diag
    if ($LASTEXITCODE) { throw 'Start Docker Desktop in Linux container mode and try again.' }
    if (Test-PracticeExit) { return }
}
if ((docker @client info --format '{{.OSType}}') -cne 'linux') { throw 'Expected a local Linux container engine.' }
$image='hillcrew-lab:wine10-v1'
$present=docker @client image ls --quiet --no-trunc $image
if (!$present -or $RebuildImage) {
    & docker @client build -t $image (Join-Path $PSScriptRoot 'image') *> $diag
    if ($LASTEXITCODE) { throw "Image build failed. See $diag" }
}
$imageId=docker @client image inspect $image --format '{{.Id}}'
if ($LASTEXITCODE -or $imageId -cnotmatch '^sha256:[0-9a-f]{64}$') { throw 'No local lab image.' }
$capture=@{Refresh=$Refresh}
if ($GameDir) { $capture.GameDir=$GameDir }
$cache=& (Join-Path $PSScriptRoot 'Prepare.ps1') @capture
if (!$play) { Assert-LabSnapshot $cache }
if ($cache.Contains(',') -or $fixture.Contains(',')) { throw 'Choose local paths without commas for Docker bind mounts.' }

if ($play) {
    if (Test-PracticeExit) { return }
    # The build reads only the checkout and pinned SDK. Check every cached game
    # file concurrently, and join the verifier before creating either container.
    "STAGE|Checking the game copy and building Hill Crew"
    $inventory=Start-ThreadJob -ArgumentList $PSScriptRoot,$cache -ScriptBlock {
        param($lab,$folder)
        $ErrorActionPreference='Stop'
        . (Join-Path $lab '../Native/Transaction.ps1')
        . (Join-Path $lab 'Support.ps1')
        Assert-LabSnapshot $folder
        'verified'
    }
}
# Separate output directories allow simultaneous builds of other revisions.
$build=Join-Path $dir 'build'
try {
    & (Join-Path $PSScriptRoot '../Engine/Build.ps1') -OutDir $build -Duo:$duo *>> $diag
    $plugin=Join-Path $build 'plugin/HillCrew.dll'
    & (Join-Path $root 'tools/Build-LiveProbe.ps1') -PluginPath $plugin -OutDir "$build/probe" *>> $diag
    if ($play) {
        $checked=@(Receive-Job -Job $inventory -Wait -ErrorAction Stop)
        if ($inventory.State -ne 'Completed' -or $checked.Count -ne 1 -or $checked[0] -cne 'verified') {
            throw 'The private snapshot verification did not finish successfully.'
        }
    }
} finally {
    if ($play) { Remove-Job -Job $inventory -Force }
}
$files=@($plugin,"$build/probe/HillCrew.LiveProbe.dll","$root/config/HillCrew.json","$PSScriptRoot/launch.sh")
if ($Suite -ne 'Boot') { $files+="$build/HillCrew.EngineTests.dll" }
if ($duo) { $files+="$build/HillCrew.DuoTests.dll" }
if ($play) { $files+="$root/live/Play/relay.sh" }
$digests=[ordered]@{}
foreach ($file in $files) {
    $leaf=Split-Path $file -Leaf
    $destination=Join-Path $fixture $leaf
    [IO.File]::Copy($file,$destination)
    $digests[$leaf]=Get-LabSha $destination
}
$engine=[int]($Suite -ne 'Boot')

function New-LabPlayer([int]$Index,[string]$Partner) {
    $network=if ($Partner) { "container:$Partner" } else { 'none' }
    $name="hillcrew-lab-$id"
    $out=$dir
    if ($Partner) { $name+='-guest'; $out=Join-Path $dir 'guest' }
    $role=if ($duo) { $Index } else { 0 }
    $argsList=@('create','--name',$name,"--network=$network",'--label',"hillcrew.run=$id",
        '--cap-drop=ALL','--security-opt=no-new-privileges',"--cpus=$cpuLimit",'--memory=9g',
        '--pids-limit=768','--shm-size=512m',
        '--mount',"type=bind,source=$cache,target=/snapshot,readonly",
        '--mount',"type=bind,source=$fixture,target=/fixture,readonly",
        '--env',"HILLCREW_LAB_RUN=$id",'--env',"HILLCREW_LAB_ENGINE=$engine",
        '--env',"HILLCREW_LAB_PLAY=$([int]$play)",
        '--env',"HILLCREW_LAB_BLOCKED_EXIT=$([int]$BlockedExit.IsPresent)",
        '--env',"HILLCREW_LAB_PEER=$role",'--pull','never',$imageId,'sh','/fixture/launch.sh',$Mode)
    $cid=docker @client @argsList
    if ($LASTEXITCODE -or $cid -cnotmatch '\A[a-f0-9]{64}\z') { throw 'Failed to create an isolated lab container.' }
    # Register the immutable ID before any operation that might fail.
    $players.Add([pscustomobject]@{Id=$cid; Folder=$out; Terminal=$false; Runtime=$null})
    $details=docker @client inspect $cid | ConvertFrom-Json | Select-Object -First 1
    Assert-LabContainer $details $id $Partner $cpuLimit
    if ($details.Id -cne $cid -or $details.Image -cne $imageId) { throw 'Player or image changed between prepare and launch.' }
    docker @client start $cid | Out-Null
    if ($LASTEXITCODE) { throw 'Container failed to start.' }
}

function Save-LabPlayer($Player) {
    $cid=$Player.Id
    $out=$Player.Folder
    [void][IO.Directory]::CreateDirectory($out)
    docker @client logs $cid *> (Join-Path $out 'launcher.log')
    $paths=[ordered]@{
        'events.jsonl'='/lab/runs/events.jsonl'
        'loader.log'='/lab/game/MelonLoader/Latest.log'
        'unity.log'='/lab/runs/unity.log'
        'wine.log'='/lab/runs/wine.log'
    }
    if ($engine) { $paths['engine/events.jsonl']='/lab/runs/engine/events.jsonl' }
    if ($duo) { $paths['duo/events.jsonl']='/lab/runs/duo/events.jsonl' }
    foreach ($relative in $paths.Keys) {
        $to=Join-Path $out $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        # A missing file receives no credit from the strict evidence reader.
        & docker @client cp "$($cid):$($paths[$relative])" $to 2>$null
    }
    $Player.Runtime=docker @client inspect --format '{{json .State}}' $cid | ConvertFrom-Json
    if ($LASTEXITCODE -or !$Player.Runtime) { throw 'Could not verify the player state.' }
}

$players=[Collections.Generic.List[object]]::new()
$startup=$timer.Elapsed.TotalSeconds
try {
    if ($play) {
        if (Test-PracticeExit) { return }
        'STAGE|Starting two isolated game processes'
    }
    New-LabPlayer 1
    if ($duo) { New-LabPlayer 2 $players[0].Id }
    if ($play) {
        # This is a manual session. Do not pass its logs through the CI verdict path.
        # Monitor the viewer's actual process as well as its normal stop signal.
        if (Test-PracticeExit) { return }
        "PLAY|$id|$requested|$($players[0].Id)|$($players[1].Id)"
        while (!(Test-PracticeExit)) {
            if ($stop.WaitOne(1500)) { break }
            foreach ($player in $players) {
                if (Test-PracticeExit) { break }
                $cid=$player.Id
                $running=docker @client inspect --format '{{.State.Running}}' $cid
                if ($LASTEXITCODE -or $running -cne 'true') {
                    throw "A game stopped. Review artifacts/live/$id/."
                }
            }
        }
        return
    }
    $paths=@('/lab/runs/events.jsonl')
    $pattern='plugin-loaded|probe-error'
    if ($engine) {
        $paths+='/lab/runs/engine/events.jsonl'
        $pattern='engine-complete|engine-error|probe-error'
    }
    if ($duo) {
        $paths+='/lab/runs/duo/events.jsonl'
        $pattern='duo-complete|duo-error|engine-error|probe-error|"pass":false'
    }
    :watch while ($timer.Elapsed.TotalSeconds-$startup -lt $TimeoutSeconds) {
        foreach ($player in $players) {
            if ($player.Terminal) { continue }
            $cid=$player.Id
            # Only the strict replays below award credit. Stop both on a reported failure.
            & docker @client exec $cid grep -qE $pattern @paths 2>$null
            if (!$LASTEXITCODE) {
                $player.Terminal=$true
                if ($duo) {
                    & docker @client exec $cid grep -qE '"pass":false' @paths 2>$null
                    if (!$LASTEXITCODE) { break watch }
                }
                continue
            }
            if ((docker @client inspect --format '{{.State.Running}}' $cid) -ne 'true') { break watch }
        }
        if ($players.Terminal -notcontains $false) { break }
        Start-Sleep -Milliseconds 950
    }
    foreach ($player in $players) { Save-LabPlayer $player }
} finally {
    if ($play -and $players.Count) {
        foreach ($player in $players) {
            try {
                [void][IO.Directory]::CreateDirectory($player.Folder)
                $cid=$player.Id
                docker @client logs $cid *> (Join-Path $player.Folder 'launcher.log')
                docker @client cp "$($cid):/lab/runs/duo/events.jsonl" (Join-Path $player.Folder 'play.jsonl') 2>$null
                docker @client cp "$($cid):/lab/game/MelonLoader/Latest.log" (Join-Path $player.Folder 'loader.log') 2>$null
            } catch { Write-Warning 'Some practice diagnostics were unavailable.' }
        }
    }
    # The guest borrows the first player's loopback. Retire that guest first.
    $cleanupFailed=$false
    for ($i=$players.Count-1; $i -ge 0; --$i) {
        $cid=$players[$i].Id
        $own=docker @client inspect --format '{{index .Config.Labels "hillcrew.run"}}' $cid
        if ($LASTEXITCODE -or $own -cne $id) { $cleanupFailed=$true; continue }
        docker @client rm --force $cid | Out-Null
        if ($LASTEXITCODE) { $cleanupFailed=$true }
    }
    if ($cleanupFailed) { throw 'Lab identity check or cleanup failed. Review the local run.' }
}

$reports=@()
$outcomes=@()
foreach ($player in $players) {
    $checks=@(Get-LabResult $id $player.Folder Boot)
    if ($engine) { $checks+=Get-LabResult $id $player.Folder Engine }
    if ($duo) {
        foreach ($check in $checks) { $check | Add-Member -NotePropertyName Player -NotePropertyValue ($outcomes.Count+1) }
    }
    $reports+=$checks
    $outcomes+=Get-LabOutcome $checks.Status $player.Terminal $player.Runtime
}
$pairStatus=''
if ($duo) {
    $pair=Get-LabResult $id $dir Duo -BlockedExit:$BlockedExit
    $reports+=$pair
    $pairStatus=$pair.Status
}
$outcome=Get-LabSummaryOutcome $outcomes $pairStatus
$state=$outcome.State
$summary=[ordered]@{
    cpuLimitPerPlayer=$cpuLimit
    run=$id; state=$state; mode=$Mode; suite=$Suite; players=$players.Count; build='27598189'; elapsedSeconds=[math]::Round($timer.Elapsed.TotalSeconds,2)
    reason=$outcome.Reason; playerExit=$outcome.ExitCode; exitedPlayer=$outcome.ExitedPlayer
    startupSeconds=[math]::Round($startup,2); image=$imageId; files=$digests; evidence=$reports
    signedIn='UNRUN'; twoPC='UNRUN'; online='UNRUN'; stockCable='UNRUN'
}
if ($BlockedExit) { $summary.blockedExitRequested=$true }
Set-LabFile (Join-Path $dir 'summary.json') ($summary|ConvertTo-Json -Depth 10 -Compress)
if ($Json) { $summary | ConvertTo-Json -Depth 10 -Compress }
else {
    foreach ($result in $reports) {
        foreach ($row in $result.Trials) {
            $role=if ($result.Player) { "P$($result.Player)" } else { $row.Role }
            "$($row.Status) $($result.Suite) $role events=$($row.Events) ms=$($row.LastMs) $($row.Problem)".TrimEnd()
            if ($row.Failed.Count) { "  failed $($row.Failed -join ' ')" }
            if ($row.Missing.Count) { "  unrun $($row.Missing.Count) starting at $($row.Missing[0])" }
        }
        if ($result.Problem) { "  $($result.Suite) $($result.Problem)" }
    }
    if ($duo -and $pair.Status -ceq 'PASS') {
        if ($BlockedExit) { 'Blocked exit | Unity test geometry | seats 0 and 1 | both drivers | stock terrain and rear seats UNRUN' }
        "Duo | both drivers | $($pair.Packets) exchanged | $($pair.Poses) poses | $($pair.Dropped) deliberately dropped | online and stock cable UNRUN"
    }
    if ($state -ne 'PASS') {
        $code=if ($null -ne $outcome.ExitCode) { " P$($outcome.ExitedPlayer) exit=$($outcome.ExitCode)" } else { '' }
        "Lab reason=$($outcome.Reason)$code"
    }
    "$state in $($summary.elapsedSeconds)s. Private diagnostics in artifacts/live/$id/"
}
if ($state -eq 'FAIL') { exit 1 }
if ($state -eq 'UNRUN') { exit 2 }
exit 0
