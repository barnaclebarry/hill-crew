#Requires -Version 7.2
# Synthetic receipt validation only. No launch, interactive desktop or asset access.
[CmdletBinding()]param()
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Native/Transaction.ps1"
. "$PSScriptRoot/../Lab/Support.ps1"
. "$PSScriptRoot/CabinReceipt.ps1"
$run=[guid]::NewGuid().ToString('N')
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$folder=Get-LabRun "$root/artifacts/engine-fixtures" $run
foreach ($name in 'fixture','engine') {[void][IO.Directory]::CreateDirectory("$folder/$name")}
$summary=@{run=$run;state='PASS';suite='Engine';mode='batch';players=1;signedIn='UNRUN';files=@{}}
foreach ($name in 'HillCrew.dll','HillCrew.EngineTests.dll') {
    [IO.File]::WriteAllText("$folder/fixture/$name","test $name")
    $summary.files[$name]=Get-LabSha "$folder/fixture/$name"
}
function EventRow([string]$Check,[string]$Detail) {
    @{run=$run;ms=1;check=$Check;pass=$true;detail=$Detail}|ConvertTo-Json -Compress
}
$boot=@((EventRow probe-loaded melon-init),(EventRow unity-frame melon-onupdate),
    (EventRow plugin-loaded 'version=0.8.0'))
[IO.File]::WriteAllLines("$folder/events.jsonl",[string[]]$boot)
$checks=@(
    'engine-loaded','engine-ready'
    'engine-key-press','engine-key-release','engine-key-cleanup'
    'engine-winch-struct','engine-winch-axes','engine-winch-reel','engine-winch-pay'
    'engine-winch-stop','engine-winch-release','engine-winch-timeout','engine-winch-loss'
    'engine-people-ground','engine-people-avatar','engine-people-walk','engine-people-wall'
    'engine-people-sprint','engine-people-jump','engine-people-eye','engine-people-seat','engine-people-cleanup'
    'engine-view-eye','engine-view-wall','engine-view-recovery','engine-view-hood','engine-view-cleanup'
    'engine-rig-pickup','engine-rig-carry','engine-rig-retarget','engine-rig-blocked','engine-rig-hide','engine-rig-cleanup'
)
$prefix=@(foreach ($item in $checks) {EventRow $item observed})
$line=Select-String -LiteralPath "$PSScriptRoot/CabinEngine.cs" -Pattern 'const string Passed="([^"]+)";'
$mark=$line.Matches[0].Groups[1].Value
$count=0
foreach ($case in 'course','regular','missing-stage','duo','unarmed','wrong','duplicate','partial','digest','incomplete') {
    $s=$summary|ConvertTo-Json|ConvertFrom-Json -AsHashtable
    $rows=$prefix+@(EventRow engine-complete $mark)
    switch ($case) {
        regular {$rows[-1]=EventRow engine-complete cases-finished}
        'missing-stage' {$rows[-1]=EventRow engine-complete ($mark.Replace('-wall',''))}
        duo {$s.suite='Duo';$s.players=2}
        unarmed {$s.signedIn='PASS'}
        wrong {$rows[-1]=$rows[-1].Replace($run,('e'*32))}
        duplicate {$rows+=$rows[-1]}
        partial {$rows=$rows[1..($rows.Count-1)]}
        digest {$s.files.'HillCrew.dll'='0'*64}
        incomplete {$s.state='UNRUN'}
    }
    [IO.File]::WriteAllText("$folder/summary.json",($s|ConvertTo-Json -Compress))
    [IO.File]::WriteAllText("$folder/engine/events.jsonl",(($rows -join "`n")+"`n"))
    try { $result=Confirm-CabinCourse $folder $run }
    catch {
        if ($case -ceq 'course') {throw}
        $count++
        continue
    }
    if ($case -cne 'course' -or $result.crew -ne 4 -or $result.stockPickup -cne 'UNRUN' -or
        $result.stockRearSeats -cne 'UNRUN' -or $result.network -cne 'UNRUN') {throw "Unexpected receipt $case."}
    $count++
}
"PASS $count synthetic Unity cabin receipt checks"
