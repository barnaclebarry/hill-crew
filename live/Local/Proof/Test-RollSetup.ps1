#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/RollSetup.ps1"
. "$PSScriptRoot/TowTrial.ps1"
function New-RollPair([double]$Up) {
    $pair=@{}
    foreach ($i in 0..1) {
        $v=@{run='demo';pid=4242+$i;me=2+$i;current=1209+$i;server=!$i;mode='Driving';state='StateGame';cars=@();people=@()}
        $pair[@('Host','Guest')[$i]]=$v
        foreach ($j in 0..1) {
            $v.people+=@{owner=2+$j;seated=$true;hiddenInSeat=$true;visible=$false;mesh=$true;supported=$true;drawnLayer=$true}
            $pose=if ($j) {1.0} else {$Up}
            $tow=@{up=$pose;spin=.01;disabled=$false;slots=@()}
            foreach ($side in -1,1) {
                $tow.slots+=@{index=4+$side;position=@{x=6*$j+$side*.9*$pose;y=.9;z=0};local=@{x=$side*.9;y=.1;z=0}
                    sameBody=$true;collider=$true;markerId=1209+$j;markerOwner=2+$j}
            }
            $v.cars+=@{id=1209+$j;owner=2+$j;x=6*$j;y=.9;z=0;speed=0;throttle=0;cable=@{generation=77+$j;attached=$false}
                stock=@{tow=$tow;cable=@{attached=$false}}}
        }
    }
    return $pair
}
$old=New-RollPair 1
if (!(Test-RollPose $old $old $false) -or (Test-RollPose $old $old $true)) {throw 'Incorrect upright detection.'}
$flat=New-RollPair -.98
if (!(Test-RollPose $flat $old $true) -or (Test-RollPose $flat $old $false)) {throw 'Incorrect roof contact detection.'}
$plan=@{walker='Host';source=1210;destination=1209;bGen=77;roll=$true}
Set-TowGeometry $plan $flat
if ($plan.destinationSocket -ne 3 -or $plan.sourceSocket -ne 3) {throw 'Wrong world side after inversion.'}
$checks=5
# On a measured side roll the bottom mount was closer by only 6 cm.
$side=New-RollPair -.0656
$side.Host.cars[0].stock.tow.slots[0].position.y=0
$side.Host.cars[0].stock.tow.slots[1].position.y=1.744
$pick=$plan.Clone()
Set-TowGeometry $pick $side
if ($pick.sourceSocket -ne 3 -or $pick.destinationSocket -ne 5) {throw 'Expected exposed upper mount.'}
$checks++
foreach ($change in @(
    {$upper.position.y=1.20}, {$upper.collider=$false}, {$upper.markerId++},
    {$upper.sameBody=$false}, {$upper.markerOwner++}
)) {
    $bad=$side|ConvertTo-Json -Depth 16|ConvertFrom-Json -AsHashtable
    $upper=$bad.Host.cars[0].stock.tow.slots[1]
    & $change
    try {Set-TowGeometry $pick $bad} catch {$checks++;continue}
    throw "Selected a missing upper mount after $change."
}
foreach ($mutation in @(
    {$r.Guest.cars[0].stock.tow.up=1}, {$r.Host.cars[0].speed=2}, {$r.Guest.cars[0].stock.tow.spin=.8},
    {$r.Guest.cars[0].stock.tow.up=[double]::NaN}, {$r.Host.cars[1].stock.tow.up=-1},
    {$r.Guest.cars[0].cable.generation++}, {$r.Guest.cars[1].stock.cable.attached=$true},
    {$r.Host.pid++}, {$r.Host.current++}, {$r.Host.run='next'}, {$r.Guest.cars[0].throttle=.5}
)) {
    $r=New-RollPair -.98
    & $mutation
    if (Test-RollPose $r $old $true) {throw "Accepted bad roll $mutation"}
    $checks++
}
function New-RollClip {
    $v=(New-RollPair -.98).Guest
    $v.tick=120
    $v.cars[1].stock.cable=@{attached=$true;end=@{x=-.9;y=.1;z=0}}
    $v
}
$receipt=Get-FirstRollClip @((New-RollClip)) $plan
if ($receipt.socket -ne 3 -or $receipt.tick -ne 120) {throw 'Missing far attachment.'}
$checks++
foreach ($mutation in @(
    {$v.cars[0].stock.tow.slots[0].sameBody=$false}, {$v.cars[0].stock.tow.slots[0].collider=$false},
    {$v.cars[0].stock.tow.slots[0].markerId++}, {$v.cars[0].stock.tow.up=.6},
    {$v.cars[0].cable.generation++}, {$v.cars[1].stock.cable.attached=$false}, {$v.cars[1].stock.cable.end.x=.9}
)) {
    $v=New-RollClip
    & $mutation
    try {$null=Get-FirstRollClip @($v) $plan} catch {$checks++;continue}
    throw "Wrong socket accepted $mutation"
}
# The two live side rolls finished with a tip factor of .986 and .987.
function New-RollSeries {
    foreach ($n in 0..11) {
        $sample=New-RollClip
        $sample.tick+=$n
        $sample.cars[0].stock.tow.up=if ($n -lt 4) {-.062} else {.986}
        $sample.cars[1].cable.id=if ($n -in 1..6) {1} else {0}
        $sample.cars[1].stock.cable.motion=if ($n -in 2..4) {'Pulling'} else {'Still'}
        if ($n -ge 7) { $sample.cars[1].stock.cable=@{attached=$false;state='Disabled'} }
        $sample
    }
}
$series=@(New-RollSeries)
$done=Get-RollOutcome $series $plan
if ($done.cable -ne 1 -or $done.attachedSamples -ne 6 -or $done.uprightSamples -ne 5) {throw 'Lost the loaded stroke.'}
$checks++
foreach ($mutation in @(
    {$series[3].cars[1].cable.id=2},{$series[1].cars[1].cable.id='1'},{$series[4].cars[1].cable.id=0},
    {$series[9].cars[0].cable.generation++},{$series[10].cars[0].stock.tow.up=-.062},{$series[11].cars[1].stock.cable.state='Unknown'}
)) {
    $series=@(New-RollSeries)
    & $mutation
    try {$null=Get-RollOutcome $series $plan} catch {$checks++;continue}
    throw "Accepted interrupted recovery $mutation"
}
# Reduced owner sample. Both visible points trail the simulated endpoint
# by 46.7 mm, but each is within a millimetre of the matching stock point.
$car=@{id=1210;owner=3}
function New-ProofMount {
    @{id=-174;markerId=1210;markerOwner=3;sameBody=$true;collider=$true
      mount=@{x=.87499;y=.43798;z=0};bodyPoint=@{x=.875;y=.438;z=0}
      position=@{x=.875;y=.4847;z=0}}
}
function Confirm-ProofMount {
    $raw=@{x=.875;y=.43847656;z=0}
    Test-TowMount $slot $raw $raw @{x=.875;y=.48517656;z=0} $car -174
}
$slot=New-ProofMount
if (!(Confirm-ProofMount)) { throw 'Wrong sample frame on a moving mount.' }
$checks++
foreach ($mutation in @(
    {$slot.id++}, {$slot.markerId++}, {$slot.markerOwner++}, {$slot.sameBody=$false}, {$slot.collider=$false},
    {$slot.mount.y+=.0467}, {$slot.bodyPoint.y+=.0467}, {$slot.position.y-=.0467}
)) {
    $slot=New-ProofMount
    & $mutation
    if (Confirm-ProofMount) {throw "Mismatched moving mount accepted $mutation"}
    $checks++
}
"PASS $checks synthetic roll, stability and original socket checks"
