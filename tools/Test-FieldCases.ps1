#Requires -Version 7.2
<#
.SYNOPSIS
Run selected feature checks sequentially on the local signed-in pair.
The default only prints the proposed trips. -Run starts disposable slot 5
on a reviewed development PC. Existing game sessions are never force closed.
.EXAMPLE
./tools/Test-FieldCases.ps1 -Case Map,Shove,Roof -Driver Host,Guest -Run
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('RollHand','RollQ','Map','Zoom','TreeReuse','LitWalk','Wheel','Shove','GripMove','GripLoad','GripHang','BrakeDrive','LoadedRoof','WetSwim','Impact','BankStop','Roof','Swim','Trail','TrailFinish')][string[]]$Case,
    [ValidateSet('Host','Guest')][string[]]$Driver=@('Host','Guest'),
    [ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$Plugin,
    [ValidatePattern('\A[a-f0-9]{32}\z')][string]$ResumeFrom,
    [switch]$Run
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/Parallel/Candidate.ps1"
. "$PSScriptRoot/Parallel/FieldCases.ps1"
. "$PSScriptRoot/Parallel/Continuation.ps1"
Assert-CrewFeatureContinuation $ResumeFrom $Run.IsPresent $Plugin ($Case.Count*$Driver.Count)
function Get-PinnedRevision {
    $head=git --no-optional-locks -C $root rev-parse HEAD
    if ($LASTEXITCODE -or $head -cnotmatch '\A[a-f0-9]{40}\z') { throw 'Missing source revision.' }
    $changes=git --no-optional-locks -C $root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'Use a clean checkout.' }
    return $head
}

$plan=[ordered]@{}
foreach ($name in $Case) {
    foreach ($seat in $Driver) {
        $key="$name-$seat"
        if ($plan.Contains($key)) { throw 'Repeated field case.' }
        $plan[$key]=Get-CrewFieldParameters $name $seat
    }
}
if (!$Run) { return ($plan | ConvertTo-Json -Compress) }
if (!$IsWindows -or $env:GITHUB_ACTIONS -or ![Environment]::UserInteractive) {
    throw 'Requires an interactive Windows development PC.'
}
$revision=Get-PinnedRevision
$scope="feature-v1|$revision|"
$continuation=New-CrewContinuation $root $ResumeFrom ($scope+([string]$Plugin).ToLowerInvariant()) -FieldCases
$last=@($plan.Keys)[-1]
$live=@()
$id=[guid]::NewGuid().ToString('N')
$dir=Join-Path $root "artifacts/field-cases/$id"
[void][IO.Directory]::CreateDirectory($dir)
$results=@()
$game=$null
foreach ($key in $plan.Keys) {
    if ((Get-PinnedRevision) -cne $revision) { throw 'Source changed between trips.' }
    $params=$plan[$key]
    $log=Join-Path $dir "$key.log"
    try {
        # Always run the final trip to compare a fresh game build with every saved result.
        $restored=$key -cne $last -and (Restore-CrewRoute $continuation $key $dir)
        if (!$restored) {
            Write-Host "Starting $key in field-cases/$id"
            & "$root/live/Local/Start.ps1" @params *> $log
        }
        $lines=@(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\{.*\}$' })
        if ($lines.Count -ne 1 -or (Get-PinnedRevision) -cne $revision) { throw 'Missing a single clean, closed result.' }
        $report=$lines[0] | ConvertFrom-Json
        if (!$Plugin) {
            $Plugin=$report.plugin
            $continuation.key=$scope+$Plugin.ToLowerInvariant()
        }
        if (!$game) { $game=$report.gameBuild }
        if ($game -cne $report.gameBuild) { throw 'Game version changed between trips.' }
        $name,$seat=$key.Split('-')
        $proof=Get-CrewFieldProof $name $seat $report $revision $Plugin
        if ($name -cin 'Roof','Swim') {
            # Score the rendered character as well as travel, including
            # resumed routes. A clean movement log alone once missed a
            # frame ordering error between the deck and the airborne rig.
            $view=& "$PSScriptRoot/Measure-TerrainVisuals.ps1" -Run $proof.runId -ForReport $report |
                ConvertFrom-Json
            if ($view.status -cne 'PASS') { throw 'Missing the two rendered terrain tracks.' }
            $proof.riderFrames=$view.rider.frames
            $proof.observerFrames=$view.observer.frames
            if ($name -ceq 'Roof') {
                $proof.maxSoleMidpointHeightErrorMm=[math]::Max(
                    $view.rider.maxSoleMidpointHeightErrorMm,$view.observer.maxSoleMidpointHeightErrorMm)
                $proof.queuedReleases=$view.observer.nextPacketDetached
            } else {
                $proof.minLensM=$view.rider.minLensM
                $proof.strokeFrames=$view.rider.strokeFrames
            }
        }
        $results+=$proof
        $proof|ConvertTo-Json -Compress|Set-Content -LiteralPath "$dir/$key.json"
        Save-CrewRoute $continuation $key $dir
        if ($restored) { Write-Host "RECHECKED $key from $ResumeFrom" }
        else {
            $live+=$key
            Write-Host "PASS $key ($($proof.seconds) s)"
        }
    } catch {
        $_ | Out-String | Add-Content -LiteralPath $log
        throw "$key failed. See artifacts/field-cases/$id/$key.log"
    }
}
$summary=[ordered]@{status='PASS';revision=$revision;plugin=$Plugin;game=$game;scope='local-pair'
    live=$live;rechecked=$continuation.restored.ToArray();cases=$results}
$json=$summary | ConvertTo-Json -Compress -Depth 5
[IO.File]::WriteAllText("$dir/summary.json",$json)
$json
