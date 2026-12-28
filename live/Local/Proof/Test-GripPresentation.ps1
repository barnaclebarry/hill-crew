#Requires -Version 7.2
# Synthetic geometry only. No camera, action requests or disk captures.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/GripPresentation.ps1"
function Assert-GripPortrait($Dir) { if ($Dir -cne 'in memory') { throw 'Unexpected path.' } }

$tracks=@{}
foreach ($role in 'Host','Guest') {
    $local=$role -ceq 'Guest'
    $tracks[$role]=@(0..9 | ForEach-Object {
        $n=$_
        $hand=@{palmGap=.002;faceGap=.003;capRise=.027;tip=.012;outside=.014;raised=.15;back=.35;free=$true;clear=$true}
        $camera=$n -ge 2
        $visual=if ($camera) {
            @{frame=699+$n;player=2;local=$local;truck=9;generation=17;weight=1;first=$local;mask=15-[int]$local
                shadow=15;DriftMm=.3;eyeGap=.004;roll=.02;hang=$true;visible=$local;shot=$local -and $n -eq 5
                left=$hand+@{uv=@{x=.32;y=.28;z=.4}};right=$hand+@{uv=@{x=.67;y=.28;z=.4}}}
        }
        @{run='a'*32;me=if($local){2}else{1};atMs=1798478546353+70*$n+20*[int]$local
            riderLoad=@{truck=9;generation=17}
            grip=@{hanging=$n -lt 9;resolved=$true;local=$local;rider=2;frame=700+$n
                palmError=if($n -gt 0){0};grip=@{part='RoofEdge';truck=9;generation=17};visual=$visual}}
    })
}
function Read-GripFixture($t) {Measure-GripPresentation Guest Host $t 'in memory'}
$pass=Read-GripFixture $tracks
if ($pass.status -cne 'PASS' -or $pass.overlapMs -ne 470 -or $pass.peers.Guest.frames -ne 8 -or
    $pass.peers.Host.visibleGloveFrames -ne 0 -or $pass.peers.Host.minBootLiftMm -ne 150) {
    throw 'Lost the off-camera driver readback or the first-person grip.'
}
$checks=1
$copy=$tracks|ConvertTo-Json -Compress -Depth 12
foreach ($fault in {$v.frame--},{$v.generation++},{$v.truck++},{$v.player++},{$v.local=$false},{$v.first=$false},
    {$v.mask=15},{$v.shadow=7},{$v.DriftMm=20},{$v.hang=$false},{$v.weight=.6},{$v.visible=$false},
    {$v.eyeGap=.35},{$v.roll=4},{$v.shot=$false},{$other.shot=$true},{$v.left.uv.y=.98},
    {$v.left.uv.x=.75},{$v.right.uv.z=-.3},{$v.left.clear=$false},{$v.left.tip=-.03},
    {$v.right.outside=-.05},{$v.left.free=$false},{$v.right.faceGap=.085},{$v.left.palmGap=.031},
    {$other.mask=14},{$other.left.raised=.03},{$other.left.back=-.1},{$other.right.capRise=.12},
    {$other.left.tip=[double]::NaN},{$other.right=$null},{$t.Host[4].grip.visual=$null},
    {$t.Host[4].grip.grip.part='Door'},{$t.Guest[4].riderLoad.generation=21},
    {foreach($r in $t.Host){$r.atMs+=490}}) {
    $t=$copy|ConvertFrom-Json -AsHashtable
    $v=$t.Guest[5].grip.visual
    $other=$t.Host[5].grip.visual
    & $fault
    try { $null=Read-GripFixture $t } catch { $checks++; continue }
    throw "Invalid hanging pose accepted $fault."
}
"PASS $checks synthetic roof grip presentation checks."
