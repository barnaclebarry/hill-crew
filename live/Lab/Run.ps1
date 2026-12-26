#Requires -Version 7.2
<#
Run actual Unity, MelonLoader, the release plugin and separate test assemblies.
No Steam account, network or writable host mount is supplied. Tests stop at
the engine boundary. Passing never implies signed-in play or two live clients.
#>
[CmdletBinding()]
param(
    [ValidateSet('Engine','Boot')][string]$Suite='Engine',
    [ValidateSet('batch','window')][string]$Mode='batch',
    [ValidateRange(30,600)][int]$TimeoutSeconds=150,
    [string]$GameDir,
    [switch]$Refresh,
    [switch]$RebuildImage,
    [switch]$Json
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Use Docker Desktop with Linux containers on a Windows game development PC.' }
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
. (Join-Path $PSScriptRoot 'Support.ps1')
$timer=[Diagnostics.Stopwatch]::StartNew()
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$id=[guid]::NewGuid().ToString('N')
$name="hillcrew-lab-$id"
$dir=Get-LabRun (Join-Path $root 'artifacts/live') $id
$fixture=Join-Path $dir 'fixture'
[void][IO.Directory]::CreateDirectory($fixture)
$diag=Join-Path $dir 'build.log'
$requested=if ($env:DOCKER_HOST){$env:DOCKER_HOST}else{docker context inspect --format '{{.Endpoints.docker.Host}}'}
Assert-LabEndpoint $requested
$client=@('--host',$requested)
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
Assert-LabSnapshot $cache
if ($cache.Contains(',') -or $fixture.Contains(',')) { throw 'Choose local paths without commas for Docker bind mounts.' }

# Separate output directories allow simultaneous builds of other revisions.
$build=Join-Path $dir 'build'
& (Join-Path $PSScriptRoot '../Engine/Build.ps1') -OutDir $build *>> $diag
$plugin=Join-Path $build 'plugin/HillCrew.dll'
& (Join-Path $root 'tools/Build-LiveProbe.ps1') -PluginPath $plugin -OutDir "$build/probe" *>> $diag
$files=@($plugin,"$build/probe/HillCrew.LiveProbe.dll","$root/config/HillCrew.json","$PSScriptRoot/launch.sh")
if ($Suite -eq 'Engine') { $files+="$build/HillCrew.EngineTests.dll" }
$digests=[ordered]@{}
foreach ($file in $files) {
    $leaf=Split-Path $file -Leaf
    $destination=Join-Path $fixture $leaf
    [IO.File]::Copy($file,$destination)
    $digests[$leaf]=Get-LabSha $destination
}
$engine=[int]($Suite -eq 'Engine')
$argsList=@('create','--name',$name,'--network=none','--label',"hillcrew.run=$id",'--cap-drop=ALL',
    '--security-opt=no-new-privileges','--cpus=6','--memory=9g','--pids-limit=768','--shm-size=512m',
    '--mount',"type=bind,source=$cache,target=/snapshot,readonly",
    '--mount',"type=bind,source=$fixture,target=/fixture,readonly",
    '--env',"HILLCREW_LAB_RUN=$id",'--env',"HILLCREW_LAB_ENGINE=$engine",
    '--pull','never',$imageId,'sh','/fixture/launch.sh',$Mode)
$cid=docker @client @argsList
if ($LASTEXITCODE -or $cid -cnotmatch '^[a-f0-9]{64}$') { throw 'Failed to create an isolated lab container.' }
$observed=$false
$startup=$timer.Elapsed.TotalSeconds
try {
    $details=docker @client inspect $cid | ConvertFrom-Json | Select-Object -First 1
    Assert-LabContainer $details $id
    if ($details.Image -cne $imageId) { throw 'Image changed between prepare and launch.' }
    docker @client start $cid | Out-Null
    if ($LASTEXITCODE) { throw 'Container failed to start.' }
    $file=if ($engine){'/lab/runs/engine/events.jsonl'}else{'/lab/runs/events.jsonl'}
    $pattern=if ($engine){'engine-complete|engine-error|probe-error'}else{'plugin-loaded|probe-error'}
    while ($timer.Elapsed.TotalSeconds-$startup -lt $TimeoutSeconds) {
        # A terminal record ends polling. Only the full strict replay below awards credit.
        & docker @client exec $cid grep -qE $pattern $file 2>$null
        if (!$LASTEXITCODE) { $observed=$true; break }
        if ((docker @client inspect --format '{{.State.Running}}' $cid) -ne 'true') { break }
        Start-Sleep -Milliseconds 950
    }
    docker @client logs $cid *> (Join-Path $dir 'launcher.log')
    # Single files limit diagnostics to the private output directory.
    foreach ($pair in @(
        @('/lab/runs/events.jsonl','events.jsonl'),
        @('/lab/runs/engine/events.jsonl','engine/events.jsonl'),
        @('/lab/game/MelonLoader/Latest.log','loader.log'),
        @('/lab/runs/unity.log','unity.log'),
        @('/lab/runs/wine.log','wine.log')
    )) {
        $to=Join-Path $dir $pair[1]
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        & docker @client cp "$($cid):$($pair[0])" $to 2>$null
    }
    $runtime=docker @client inspect --format '{{json .State}}' $cid | ConvertFrom-Json
    if ($LASTEXITCODE -or !$runtime) { throw 'Could not verify the player state.' }
} finally {
    # Only the immutable container ID returned by this invocation is eligible.
    $own=docker @client inspect --format '{{index .Config.Labels "hillcrew.run"}}' $cid
    if ($LASTEXITCODE -or $own -cne $id) { throw 'Lab identity changed. Review the local run.' }
    docker @client rm --force $cid | Out-Null
    if ($LASTEXITCODE) { throw 'Lab cleanup failed.' }
}
$reports=@(Get-LabResult $id $dir Boot)
if ($engine) { $reports+=Get-LabResult $id $dir Engine }
$outcome=Get-LabOutcome $reports.Status $observed $runtime
$state=$outcome.State
$summary=[ordered]@{
    run=$id; state=$state; mode=$Mode; build='27598189'; elapsedSeconds=[math]::Round($timer.Elapsed.TotalSeconds,2)
    reason=$outcome.Reason; playerExit=$outcome.ExitCode
    startupSeconds=[math]::Round($startup,2); image=$imageId; files=$digests; evidence=$reports
    signedIn='UNRUN'; twoPC='UNRUN'
}
Set-LabFile (Join-Path $dir 'summary.json') ($summary|ConvertTo-Json -Depth 10 -Compress)
if ($Json) { $summary | ConvertTo-Json -Depth 10 -Compress }
else {
    foreach ($result in $reports) {
        $row=$result.Trials[0]
        "$($result.Status) $($result.Suite) events=$($row.Events) ms=$($row.LastMs) $($row.Problem)".TrimEnd()
        if ($row.Failed.Count) { "  failed $($row.Failed -join ' ')" }
        if ($row.Missing.Count) { "  unrun $($row.Missing -join ' ')" }
    }
    if ($state -ne 'PASS') {
        $code=if ($null -ne $outcome.ExitCode) { " exit=$($outcome.ExitCode)" } else { '' }
        "Lab reason=$($outcome.Reason)$code"
    }
    "$state in $($summary.elapsedSeconds)s. Private diagnostics in artifacts/live/$id/"
}
if ($state -eq 'FAIL') { exit 1 }
if ($state -eq 'UNRUN') { exit 2 }
exit 0
