#Requires -Version 7.2
# Synthetic controls and recorded positions only. No game, keyboard injection or files.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/Proof/MotionTrial.ps1"

function New-MotionSequence {
    $x=12.0
    $z=100.0
    for ($i=0;$i -le 70;$i++) {
        $right=$forward=0
        if ($i -in 3..8 -or $i -in 28..35) { $forward=1 }
        if ($i -in 10..15) { $forward=-1 }
        if ($i -in 17..20) { $right=-1 }
        if ($i -in 22..25) { $right=1 }
        $sprint=$i -in 28..35
        $jump=$i -in 40..62
        $speed=if ($sprint) { 5.4 } elseif ($forward -or $right) { 2.15 } else { 0 }
        $x+=$right*$speed*.05
        $z+=$forward*$speed*.05
        $t=[Math]::Max(0.0,($i-39)*.05)
        $lift=[Math]::Max(0.0,5.6*$t-9*$t*$t)
        @{
            run='synthetic'; pid=1001; me=2; atMs=5000+50*$i; tick=200+$i
            state='StateGame'; mode='Walking'; crew=$true; both=$true; paused=$false
            motion=@{
                time=10+$i*.05; frame=200+3*$i; owner=2; truck=102
                x=$x; z=$z; y=8+$lift; speed=$speed; bodyYaw=359.9; viewYaw=-.1
                cameraYaw=if ($i%2) { 359.9 } else { .1 }
                grounded=$lift -eq 0; airborne=$lift -gt 0; carrying=$false
                firstPerson=$true; upperHidden=$true; upperVisible=$false; gloveEnabled=$true
                poseError=.001; handError=.001
                input=@{x=$right;z=$forward;sprint=$sprint;jump=$jump}
            }
        }
    }
}

$json=@(New-MotionSequence) | ConvertTo-Json -Depth 8 -Compress
foreach ($asMap in $true,$false) {
    $rows=$json | ConvertFrom-Json -AsHashtable:$asMap
    $summary=Measure-CrewMotionTrial -Rows $rows -RequireDirections
    if ($summary.walkM -lt 1.7 -or $summary.sprintM -lt 1.8 -or $summary.jumpHeightM -ne .87 -or
        $summary.flightMs -ne 600 -or $summary.yawDriftDeg -ne .2 -or $summary.heldMs -ne 1150) {
        throw 'Inconsistent accepted motion trace.'
    }
}
# Sample the coordinator's shorter straight-line route at 100 ms. Preserve
# the original timestamps and the raw Shift and Space transition frames.
$rows=$json | ConvertFrom-Json -AsHashtable
foreach ($i in 10..25) {
    $m=$rows[$i].motion
    $m.input.x=$m.input.z=$m.speed=0
    $m.x=$rows[9].motion.x
    $m.z=$rows[9].motion.z
}
foreach ($i in 26..70) { $rows[$i].motion.z+=.645 }
$rows=@(for ($i=0;$i -le 70;$i+=2) { $rows[$i] })
$summary=Measure-CrewMotionTrial -Rows $rows
if ($summary.directions.Count -ne 1 -or $summary.airborneSamples -ne 6) { throw 'Inconsistent straight-line trace.' }
$invalid=[ordered]@{
    paused={ $rows[22].paused=$true }
    stale={ $rows[13].motion.frame=$rows[12].motion.frame }
    rollback={ $rows[11].tick=$rows[7].tick }
    burst={ $rows[6].motion.time+=.25 }
    foreignRun={ $rows[21].run='other' }
    foreignActor={ $rows[28].motion.owner=8 }
    foreignTruck={ $rows[28].motion.truck++ }
    wrongMode={ $rows[55].mode='Riding' }
    absent={ $rows[36].motion=$null }
    noJumpInput={ $rows[40].motion.input.jump=$false }
    secondHop={ $rows[58].motion.grounded=$false; $rows[58].motion.airborne=$true }
    missingField={ $rows[33].motion.Remove('speed') }
    wrongType={ $rows[33].motion.speed='5.4' }
    invalidNumber={ $rows[30].motion.bodyYaw=[double]::NaN }
    yawSwing={ $rows[12].motion.cameraYaw=15 }
    turnBackwards={ $rows[12].motion.bodyYaw=180 }
    hiddenHand={ $rows[41].motion.gloveEnabled=$false }
    visibleFace={ $rows[44].motion.upperHidden=$false }
    handMismatch={ $rows[49].motion.handError=.1 }
    fakePose={ $rows[41].motion.poseError=.5 }
    noSprint={ $rows[30].motion.z=$rows[29].motion.z }
    wrongDirection={ $rows[18].motion.x=$rows[17].motion.x+.1075 }
    idleDisplacement={ $rows[37].motion.x+=.15 }
    modifierDrift={ $rows[37].motion.input.sprint=$true; $rows[37].motion.speed=1 }
    shortPhysicalHold={ for ($k=0;$k -lt $rows.Count;$k++) { $rows[$k].atMs=5000+34*$k } }
    shortPhysicalRelease={ foreach ($k in 64..70) { $rows[$k].atMs=$rows[63].atMs+15*($k-63) } }
    takeoffDrift={ $rows[42].motion.x+=.1 }
    noRise={ foreach ($r in $rows) { $r.motion.y=8 } }
    heldBriefly={ foreach ($j in 54..62) { $rows[$j].motion.input.jump=$false } }
    noRelease={ foreach ($j in 63..70) { $rows[$j].motion.input.jump=$true } }
    lateStart={ $rows[0].motion.input.jump=$true }
    wrongLanding={ $rows[55].motion.y+=.1 }
    earlyEnd={ $rows=$rows[0..48] }
}
foreach ($case in $invalid.Keys) {
    $rows=$json | ConvertFrom-Json -AsHashtable
    . $invalid[$case]
    $refused=$false
    try { $null=Measure-CrewMotionTrial -Rows $rows -RequireDirections }
    catch { $refused=$true }
    if (!$refused) { throw "Accepted invalid motion trace $case." }
}
Write-Output "PASS 3 valid JSON variants and $($invalid.Count) rejected synthetic motion traces"
