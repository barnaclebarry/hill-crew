#Requires -Version 7.2
# Run the standard engine reader first. This extra terminal mark is never
# present in a default engine recording or a two-window session.
function Confirm-CabinCourse($Directory,[string]$Run) {
    $s=Get-Content -LiteralPath "$Directory/summary.json" -Raw|ConvertFrom-Json
    if ($s.run -cne $Run -or $s.state -cne 'PASS' -or $s.suite -cne 'Engine' -or
        $s.mode -cne 'batch' -or $s.players -ne 1 -or $s.signedIn -cne 'UNRUN') {
        throw 'This is not a completed isolated engine trial.'
    }
    foreach ($name in 'HillCrew.dll','HillCrew.EngineTests.dll') {
        $digest=Get-LabSha "$Directory/fixture/$name"
        if ($digest -cne $s.files.$name) {throw 'The staged engine build changed.'}
    }
    foreach ($check in 'Boot','Engine') {
        $result=Get-LabResult $Run $Directory $check
        if ($result.Status -cne 'PASS') {throw 'The isolated engine suite did not pass.'}
    }
    $last=Get-Content -LiteralPath "$Directory/engine/events.jsonl" -Tail 1|ConvertFrom-Json
    $receipt='cases-finished synthetic-cabin=4 front-only=2 seats-moved deck=stand-walk-wall-crouch-sit-rise cargo-blocked retired'
    if ($last.run -cne $Run -or $last.check -cne 'engine-complete' -or $last.pass -isnot [bool] -or
        !$last.pass -or $last.detail -cne $receipt) {throw 'Missing opt-in cabin and bed evidence.'}
    [pscustomobject]@{status='PASS';run=$Run;plugin=$s.files.'HillCrew.dll'
        course='Synthetic Unity geometry';crew=4;seats=@(0,1,2,3);hiddenRowCapacity=2
        movingBed='Stand, walk, rail contact, crouch, sit, rise'
        stockPickup='UNRUN';stockRearSeats='UNRUN';network='UNRUN'}
}
