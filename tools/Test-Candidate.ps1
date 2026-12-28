#Requires -Version 7.2
<#
.SYNOPSIS
Run CI and the isolated lab in parallel. Add -RunField only when authorized to
also start the signed-in pair with disposable slot 5 on a reviewed Windows PC.
-RunRescue includes the cabin run and adds the tree and portable recoveries
with both driving assignments, one disposable session at a time.
-RunTogether includes the control suite with map, lights, footsteps, radio,
ignition and panel contact during both Full runs. It also adds one paid native
repair per role. It is required for a new public tested-build record.
-RunControls includes the cabin run, both E and Q seat assignments, and
both walkers operating their own winch at an equipped portable anchor.
-RunRecovery adds both driving assignments for carried E and ranged Q towing
and a marked round trip with the second truck moving while the walker waits.
The default traversal combines one 65 m walk with the remote cutoff test.
Other distances get a separate 65 m cutoff trip. A single additional session
compares an ascent with a driven truck on the same bank, then requires
a second ascent carrying the stalled truck's hook and a release at the crest.
-ResumeFrom accepts a previous 32-digit candidate ID. It repeats CI, Duo
and the cabin, then verifies any saved passes against the current build,
options and raw logs. Without this switch every route starts fresh.
.EXAMPLE
./tools/Test-Candidate.ps1 -RunLab -Json
#>
[CmdletBinding()]
param([switch]$RunLab,[switch]$SinglePlayer,[switch]$RunField,[switch]$RunRescue,[switch]$RunControls,
      [switch]$RunRecovery,[switch]$RunTogether,[ValidateSet(50,65,250,1000)][int]$DistanceM=65,
      [ValidatePattern('\A[a-f0-9]{32}\z')][string]$ResumeFrom,[switch]$Json,[switch]$RequireTestedPair)
if ($RunTogether) { $RunControls=$true }
if ($RunRescue -or $RunControls -or $RunRecovery) { $RunField = $true }
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'Parallel/Runner.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Candidate.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Controls.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Together.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Recovery.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Continuation.ps1')
. (Join-Path $PSScriptRoot 'Parallel/Compatibility.ps1')
. (Join-Path $root 'live/Lab/Support.ps1')

function Get-CandidateRevision {
    $head = git --no-optional-locks -C $root rev-parse HEAD
    if ($LASTEXITCODE -or !$head) { throw 'Missing commit.' }
    $changes = git --no-optional-locks -C $root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'Dirty worktree.' }
    return $head
}

$pin = $null
$logs = $null
$timer = [Diagnostics.Stopwatch]::StartNew()
$phase = 'Use -RunLab only for a reviewed local Windows checkout'
try {
    if (!$RunLab -or !$IsWindows -or $env:GITHUB_ACTIONS) { throw $phase }
    if ($RunField -and ($SinglePlayer -or ![Environment]::UserInteractive)) {
        $phase='-RunField needs an interactive Windows development PC and the Duo lab'
        throw $phase
    }
    $phase = 'Check out a clean committed revision'
    $revision = Get-CandidateRevision
    $phase = 'Prepared local SDK, loader and framework caches required'
    $tools = & (Join-Path $PSScriptRoot 'ToolPath.ps1')
    foreach ($name in 'dotnet/dotnet.exe','dotnet-sdk-6.0.428-win-x64.zip','MelonLoader-0.7.3-x64.zip',
                       'loader-0.7.3/MelonLoader.dll','JoofOTHFramework-1.2.0-hc2.zip') {
        if (![IO.File]::Exists((Join-Path $tools $name))) { throw $phase }
    }

    # Keep the prepared pin readable and prevent replacement throughout the run.
    $phase = 'Prepared lab snapshot required'
    $labRoot = Join-Path $env:LOCALAPPDATA 'HillCrew/Lab'
    $pinPath = Join-Path $labRoot 'current.txt'
    $pin = [IO.File]::Open($pinPath,'Open','Read','Read')
    $key = [IO.File]::ReadAllText($pinPath).Trim()
    if ($key -cnotmatch '\A27598189-[A-F0-9]{64}\z' -or
        ![IO.File]::Exists((Join-Path $labRoot "cache/$key/inventory.json"))) { throw $phase }
    $phase = 'Missing native Unity or game binding'
    & "$root/live/Local/Proof/Test-Bindings.ps1" | Out-Null
    $phase = 'Prepared local lab image required'
    $endpoint = if ($env:DOCKER_HOST) { $env:DOCKER_HOST } else {
        docker context inspect --format '{{.Endpoints.docker.Host}}' 2>$null
    }
    Assert-LabEndpoint $endpoint
    $image = docker --host $endpoint image inspect hillcrew-lab:wine10-v1 --format '{{.Id}}' 2>$null
    if ($LASTEXITCODE -or $image -cnotmatch '\Asha256:[a-f0-9]{64}\z') { throw $phase }

    $phase='Resume requires a local candidate ID and at least one route group'
    if ($ResumeFrom -and !($RunControls -or $RunRecovery -or $RunRescue)) { throw $phase }
    $scope="$revision|$image|$key|$RunControls|$RunRecovery|$RunRescue|$DistanceM|$RunTogether"
    $continuation=New-CrewContinuation $root $ResumeFrom $scope
    $logs = 'artifacts/candidates/' + [guid]::NewGuid().ToString('N')
    $dir = Join-Path $root $logs
    $started = [DateTime]::UtcNow
    $phase = 'CI or cached lab failed'
    $common = @('-NoProfile','-NonInteractive','-File')
    $suite = if ($SinglePlayer) { 'Engine' } else { 'Duo' }
    $tasks = @(
        @{ Name='CI'; Arguments=$common + 'tools/Invoke-CI.ps1'; Pattern=$null
           Required=@("(?m)^PASS [1-9][0-9]* offline assertions for $revision\b",
                      '(?m)^PASS 24 extended linked trips','(?m)^PASS [1-9][0-9]* fixture scripts') }
        @{ Name='Lab'; Pattern=$null; Environment=@{DOCKER_HOST=$endpoint}
           # An absent, unique fallback path prevents selection of an installed game.
           Arguments=$common + @('live/Lab/Run.ps1','-Suite',$suite,'-Json','-GameDir',"$dir/no-capture") }
    )
    $batch=@{ Tasks=$tasks; Executable=(Join-Path $PSHOME 'pwsh.exe'); Root=$root; LogDir=$dir
              Jobs=2; TimeoutSeconds=1200; Brief=$true }
    if (!$RunField) { Invoke-CrewBatch @batch | Out-Null }
    else {
        # The normal batch runner can kill a timed-out task tree. Keep the
        # signed-in games and their orderly shutdown on the main thread.
        [void][IO.Directory]::CreateDirectory($dir)
        $background=[PowerShell]::Create()
        $running=$null
        try {
            $block={
                param($spec)
                $ErrorActionPreference='Stop'
                . (Join-Path $spec.Root 'tools/Parallel/Runner.ps1')
                Invoke-CrewBatch @spec | Out-Null
            }
            [void]$background.AddScript($block.ToString()).AddArgument($batch)
            $running=$background.BeginInvoke()
            $phase='Signed-in pair failed or did not finish cleanup'
            try { & "$root/live/Local/Start.ps1" -Exercise *> "$dir/Field.log" }
            catch { $_ | Out-String | Add-Content -LiteralPath "$dir/Field.log"; throw }
            $lines=@(Get-Content -LiteralPath "$dir/Field.log" | Where-Object { $_ -match '^\{.*\}$' })
            if ($lines.Count -ne 1) { throw $phase }
            $fieldReport=$lines[0] | ConvertFrom-Json
            $phase='CI or cached lab failed'
        } finally {
            try { if ($running) { $null=$background.EndInvoke($running) } }
            finally { $background.Dispose() }
        }
    }

    $phase = 'Missing or stale CI package'
    $publish = Join-Path $root 'artifacts/publish'
    if ([IO.File]::GetLastWriteTimeUtc("$publish/SHA256SUMS.txt") -lt $started) { throw $phase }
    $build = & "$PSScriptRoot/Test-Release.ps1" -Path "$publish/HillCrew-win-x64.zip" -ExpectedRevision $revision
    $reviewedPair=Test-CrewPackagePair $build
    if ($RequireTestedPair -and !$reviewedPair) {
        $phase='Missing reviewed local pair evidence for the packaged DLL and target Steam build'
        throw $phase
    }
    $phase = 'Missing or stale lab output'
    $lines = @(Get-Content -LiteralPath "$dir/Lab.log" | Where-Object { $_ -match '^\{.*\}$' })
    if ($lines.Count -ne 1) { throw $phase }
    $lab = $lines[0] | ConvertFrom-Json
    if ($lab.run -cnotmatch '\A[a-f0-9]{32}\z' -or $lab.image -cne $image) { throw $phase }
    $run = Join-Path $root "artifacts/live/$($lab.run)"
    if ([IO.File]::GetLastWriteTimeUtc("$run/summary.json") -lt $started -or
        [IO.File]::ReadAllText("$run/summary.json").Trim() -cne $lines[0]) { throw $phase }
    $hash = (Get-FileHash -LiteralPath "$run/fixture/HillCrew.dll" -Algorithm SHA256).Hash
    $phase = 'Candidate revision changed or checkout became dirty'
    if ((Get-CandidateRevision) -cne $revision) { throw $phase }
    $phase = "Plugin mismatch or incomplete $suite checks"
    $result = Get-CrewCandidateResult $revision $build $lab $hash -Duo:(!$SinglePlayer)
    if ($RunField) {
        $phase='Signed-in field evidence or plugin mismatch'
        Assert-CrewFieldResult $fieldReport $revision $hash
        $testedRuns=@($fieldReport)
        $continuation.key+="|$hash"
        $result.signedIn='PASS'
        $result | Add-Member -NotePropertyName field -NotePropertyValue 'PASS'
        $result | Add-Member -NotePropertyName fieldSeconds -NotePropertyValue $fieldReport.seconds
    }
    # Run the most terrain-sensitive trial as soon as the clean cabin, CI
    # and lab have passed. An approach failure should surface in minutes.
    if ($RunRecovery) {
        $measures=[ordered]@{}
        $routes=@('Climb','TowE','TowQ','Traverse')
        if ($DistanceM -ne 65) { $routes+='Cutoff' }
        foreach ($route in $routes) {
            foreach ($driver in 'Host','Guest') {
                if (($route -eq 'Climb' -and $driver -ne 'Host') -or
                    ($route -eq 'Cutoff' -and $driver -ne 'Guest')) { continue }
                $motor=$route -eq 'Cutoff' -or ($route -eq 'Traverse' -and $driver -eq 'Guest' -and $DistanceM -eq 65)
                $targetM=if ($route -in 'Cutoff','Climb') { 65 } else { $DistanceM }
                $name="$route-$driver"
                $phase="$name changed checkout or failed the signed-in check"
                $log=Join-Path $dir "$name.log"
                if ((Get-CandidateRevision) -cne $revision) { throw $phase }
                $argsForRun=if ($route -in 'Traverse','Climb','Cutoff') {
                    @{Traverse=$true; DistanceM=$targetM; MotorRange=$motor
                          Climb=$route -eq 'Climb'; HookClimb=$route -eq 'Climb'}
                }
                    else { @{Tow=$true; Hand=$route -eq 'TowE'} }
                $phase="Cannot restore matched evidence for $name"
                if (!(Restore-CrewRoute $continuation $name $dir)) {
                    $phase="$name failed on the signed-in pair"
                    try { & "$root/live/Local/Start.ps1" -Driver $driver @argsForRun *> $log }
                    catch { $_ | Out-String | Add-Content -LiteralPath $log; throw }
                }
                $rows=@(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\{.*\}$' })
                if ($rows.Count -ne 1 -or (Get-CandidateRevision) -cne $revision) { throw $phase }
                $phase="$name incomplete recovery evidence"
                $field=$rows[0] | ConvertFrom-Json
                $testedRuns+=$field
                $measures[$name]=if ($route -eq 'Climb') {
                    Get-CrewClimbProof $field $revision $hash $driver $targetM
                } elseif ($route -in 'Traverse','Cutoff') {
                    Get-CrewTraversalProof $field $revision $hash $driver $targetM -MotorRange:$motor
                } else { Get-CrewTowProof $field $revision $hash $driver ($route -eq 'TowE') }
                Save-CrewRoute $continuation $name $dir
            }
        }
        $result | Add-Member -NotePropertyName recovery -NotePropertyValue $measures
        $result.stockCable='PASS'
    }
    if ($RunControls) {
        $outcomes=[ordered]@{}
        foreach ($trial in 'Full','Picker') {
            foreach ($driver in 'Host','Guest') {
                $name="Controls-$trial-$driver"
                $phase="$name failed on the signed-in pair"
                if ((Get-CandidateRevision) -cne $revision) { throw $phase }
                $own=$trial -ceq 'Picker'
                $log=Join-Path $dir "$name.log"
                $standing=$RunRecovery -and !$own -and $driver -eq 'Host'
                $phase="Cannot restore matched evidence for $name"
                if (!(Restore-CrewRoute $continuation $name $dir)) {
                    $phase="$name failed on the signed-in pair"
                    $work=@{}
                    if ($RunTogether -and !$own) {
                        $work=@{Shove=$true;CabinGear=$true;Radio=$true;Navigation=$true;Ignition=$true;IgnitionAuthority=$true}
                    }
                    try { & "$root/live/Local/Start.ps1" -Controls -Driver $driver -Trial $trial -Own:$own -Portable:$own -Standing:$standing @work *> $log }
                    catch { $_ | Out-String | Add-Content -LiteralPath $log; throw }
                }
                $rows=@(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\{.*\}$' })
                if ($rows.Count -ne 1 -or (Get-CandidateRevision) -cne $revision) { throw $phase }
                $phase="$name incomplete control, camera, motion or winch evidence"
                $field=$rows[0] | ConvertFrom-Json
                $testedRuns+=$field
                $outcomes[$name]=Get-CrewControlProof $field $revision $hash $driver $trial -RequireStance
                if ($standing -and $field.controls.winch.point -cne 'Standing') { throw 'No independent standing tree.' }
                $outcomes[$name].point=$field.controls.winch.point
                if ($RunTogether -and !$own) {
                    $outcomes[$name].together=Get-CrewWorkProof $field $revision $hash $driver
                }
                Save-CrewRoute $continuation $name $dir
            }
        }
        if ($RunTogether) {
            foreach ($driver in 'Host','Guest') {
                $name="Repair-$driver"
                $log=Join-Path $dir "$name.log"
                $phase="Could not confirm $name or its cleanup"
                if ((Get-CandidateRevision) -cne $revision) {throw $phase}
                if (!(Restore-CrewRoute $continuation $name $dir)) {
                    try { & "$root/live/Local/Start.ps1" -Controls -Driver $driver -Trial Cabin -Kit Repair -Repair *> $log }
                    catch { $_ | Out-String | Add-Content -LiteralPath $log; throw }
                }
                $rows=@(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\{.*\}$' })
                if ($rows.Count -ne 1 -or (Get-CandidateRevision) -cne $revision) {throw $phase}
                $field=$rows[0]|ConvertFrom-Json
                $outcomes[$name]=Get-CrewWorkProof $field $revision $hash $driver -Repair
                $testedRuns+=$field
                Save-CrewRoute $continuation $name $dir
            }
        }
        $result | Add-Member -NotePropertyName controls -NotePropertyValue $outcomes
        $result.stockCable='PASS'
    }
    if ($RunRescue) {
        # The signed-in profile is the only serial resource. Reuse the verified
        # copies and check the exact revision and DLL after every orderly exit.
        $matrix = [ordered]@{}
        foreach ($until in 'Drive','Anchor') {
            foreach ($driver in 'Host','Guest') {
                $name = "$until-$driver"
                $phase = "$name changed checkout or failed signed-in test"
                if ((Get-CandidateRevision) -cne $revision) { throw $phase }
                $log = Join-Path $dir "$name.log"
                $directUse=$RunControls -and $until -ceq 'Drive'
                $upright=$directUse -and $RunRecovery -and $driver -eq 'Host'
                $phase="Cannot restore matched evidence for $name"
                if (!(Restore-CrewRoute $continuation $name $dir)) {
                    $phase="$name failed on the signed-in pair"
                    try { & "$root/live/Local/Start.ps1" -Rescue -Driver $driver -Until $until -DirectUse:$directUse -Standing:$upright *> $log }
                    catch { $_ | Out-String | Add-Content -LiteralPath $log; throw }
                }
                $lines = @(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\{.*\}$' })
                if ($lines.Count -ne 1 -or (Get-CandidateRevision) -cne $revision) { throw $phase }
                $phase = "$name missing or inconsistent recovery evidence"
                $field = $lines[0] | ConvertFrom-Json
                $testedRuns+=$field
                Assert-CrewRescueResult $field $revision $hash $driver $until -DirectUse:$directUse
                $load = $field.rescue.loadedWinch
                $matrix[$name] = [ordered]@{ seconds=$field.seconds
                    pullM=[math]::Round($load.reel.fromM-$load.reel.toM,3)
                    payM=[math]::Round($load.payout.toM-$load.payout.fromM,3)
                    movedM=$load.reel.towardAnchorM; peak=[math]::Round($load.reel.peakTension,1)
                    slowestStopMs=[math]::Max($load.reel.driverSettleMs,$load.payout.driverSettleMs)
                    releaseSamples=$load.releaseSamples }
                if ($until -eq 'Drive') { $matrix[$name].rideM=$field.rescue.passengerDrive.rideM }
                if ($directUse) {
                    $e=$field.rescue.directUse
                    $matrix[$name].point=$e.clip.point
                    $matrix[$name].handM=[math]::Round($e.clip.handM,3)
                    if ($upright -ne ($e.clip.point -ceq 'Standing')) { throw 'The operator clipped a different terrain target.' }
                    $matrix[$name].maxAimErrorDeg=[math]::Round([math]::Max([double]$e.pickup.aimError,[double]$e.clip.aimError),3)
                }
                Save-CrewRoute $continuation $name $dir
            }
        }
        if ($RunControls -and $RunRecovery -and
            'Stump' -notin @($matrix['Drive-Host'].point,$matrix['Drive-Guest'].point)) {
            throw 'Missing a physical E clip to a native stump.'
        }
        $result | Add-Member -NotePropertyName rescues -NotePropertyValue $matrix
        $result.stockCable='PASS'
    }
    if ($RunRescue -and $RunRecovery -and $RunControls) {
        $phase='Candidate game version or route count mismatch'
        $complete=if ($DistanceM -eq 65) { 16 } else { 17 }
        if ($RunTogether) { $complete+=2 }
        $tested=New-CrewTestedBuild -Build $build -Reports $testedRuns -Expected $complete
        [IO.File]::WriteAllText("$dir/tested-build.json",($tested | ConvertTo-Json))
        $result | Add-Member -NotePropertyName testedBuild -NotePropertyValue $tested
    }
    if ($ResumeFrom) {
        $result | Add-Member -NotePropertyName continuedFrom -NotePropertyValue $ResumeFrom
        $result | Add-Member -NotePropertyName revalidated -NotePropertyValue $continuation.restored.ToArray()
        if (!$Json) { "Revalidated $($continuation.restored.Count) previous route(s) from $ResumeFrom" }
    }
    $elapsed = [math]::Round($timer.Elapsed.TotalSeconds,1)
    $result | Add-Member -NotePropertyName elapsedSeconds -NotePropertyValue $elapsed
    $result | Add-Member -NotePropertyName matchesRecordedPlugin -NotePropertyValue $build.recorded.samePlugin
    $result | Add-Member -NotePropertyName matchesReviewedPair -NotePropertyValue $reviewedPair
    if ($Json) { $result | ConvertTo-Json -Compress -Depth 6 }
    else {
        $label=if ($SinglePlayer) { 'Duo UNRUN' } else { "Duo $($result.duoChecks) | $($result.packets) packets" }
        if ($RunField) { $label+=" | Emerald Lake PASS in $($result.fieldSeconds)s" }
        if ($RunControls) { $label+=' | Controls and sightlines PASS in both roles' }
        if ($RunRescue) { $label+=' | Tree and portable recoveries PASS in both roles' }
        if ($RunRecovery) { $label+=" | E and Q tow and $DistanceM m round trip PASS in both roles" }
        "PASS $($revision.Substring(0,10)) in ${elapsed}s | CI $($result.offline) | same DLL | Boot $($result.boot) Engine $($result.engine) | $label | stock cable $($result.stockCable) | online UNRUN"
    }
} catch {
    $failure = [ordered]@{status='FAIL'; reason=$phase; logs=$logs}
    if ($Json) { $failure | ConvertTo-Json -Compress }
    else { "FAIL $phase $logs".Trim() }
    exit 1
} finally {
    if ($pin) { $pin.Dispose() }
}
