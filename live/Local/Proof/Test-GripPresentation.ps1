#Requires -Version 7.2
# Synthetic geometry only. No camera, action requests or disk captures.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/RoofTrial.ps1"
. "$PSScriptRoot/GripPresentation.ps1"
function Assert-GripPortrait($Dir) { if ($Dir -cne 'in memory') { throw 'Unexpected path.' } }

function New-GripFixture([double]$Out=.34,[double]$Tilt=0.0) {
    # A 37 degree turn about a nonzero world position catches axis/sign errors.
    # Project a known pair centred at the lens elevation on a 68 degree camera.
    $feet=@{x=-34.4;y=161.8;z=72.8}
    $angle=37*[math]::PI/180; $fx=[math]::Sin($angle); $fz=[math]::Cos($angle)
    $rise=if ($Out -gt .60) {1.71-.55*[math]::Max(0.0,$Out-.68)} else {1.77}
    $point=@{x=$feet.x+$Out*$fx;y=$feet.y+$rise;z=$feet.z+$Out*$fz}
    $h=[math]::Sqrt(1-$Tilt*$Tilt)
    $normal=@{x=-$fx*$h;y=$Tilt;z=-$fz*$h}
    $eye=@{x=$feet.x;y=$feet.y+1.554;z=$feet.z}
    $up=$rise+.002-1.554
    $depth=[math]::Sqrt($Out*$Out+$up*$up)
    $forward=@{x=$Out*$fx/$depth;y=$up/$depth;z=$Out*$fz/$depth}
    $half=.17/(2*$depth*[math]::Tan(34*[math]::PI/180)*16/9)
    $left=@{x=$point.x-.17*$fz;y=$point.y+.002;z=$point.z+.17*$fx}
    $right=@{x=$point.x+.17*$fz;y=$point.y+.002;z=$point.z-.17*$fx}
    $tracks=@{}
    foreach ($role in 'Host','Guest') {
        $local=$role -ceq 'Guest'
        $tracks[$role]=@(0..9 | ForEach-Object {
            $n=$_
            $hand=@{palmGap=.002;faceGap=.003;capRise=.027;tip=.012;outside=.014;raised=.15;back=.35;free=$true;clear=$true}
            $camera=$n -ge 2
            $visual=if ($camera) {
                @{frame=699+$n;player=2;local=$local;truck=9;generation=17;weight=1;first=$local;mask=15-[int]$local
                    shadow=15;DriftMm=.3;eye=$eye;forward=$forward;eyeGap=.004;roll=.02;hang=$true;visible=$local;shot=$local -and $n -eq 5
                    left=$hand+@{palm=$left;uv=@{x=.5-$half;y=.5;z=$depth}}
                    right=$hand+@{palm=$right;uv=@{x=.5+$half;y=.5;z=$depth}}}
            }
            @{run='a'*32;me=if($local){2}else{1};atMs=1798478546353+70*$n+20*[int]$local
                riderLoad=@{truck=9;generation=17}
                grip=@{hanging=$n -lt 9;resolved=$true;local=$local;rider=2;frame=700+$n
                    point=$point;normal=$normal;feet=$feet;palmError=if($n -gt 0){0};grip=@{part='RoofEdge';truck=9;generation=17};visual=$visual}}
        })
    }
    return $tracks
}
$tracks=New-GripFixture
function Read-GripFixture($t) {Measure-GripPresentation Guest Host $t 'in memory'}
$pass=Read-GripFixture $tracks
if ($pass.status -cne 'PASS' -or $pass.overlapMs -ne 470 -or $pass.peers.Guest.frames -ne 8 -or
    $pass.peers.Host.visibleGloveFrames -ne 0 -or $pass.peers.Host.minBootLiftMm -ne 150 -or
    $pass.uphillDepthFrames -or $pass.maxDepthMm -gt 600 -or $pass.maxProjectionErrorMm -gt .01) {
    throw 'Lost the off-camera driver readback or the first-person grip.'
}
$checks=1
# Measured 13 degree panel and intermediate tilts on the same reach curve.
foreach ($cm in 61..74) {
    $tilt=@(.179,.186,.192,.198,.204,.210,.217,.226,.23,.235,.24,.245,.252,.28637)[$cm-61]
    $s=Read-GripFixture (New-GripFixture ($cm/100.0) $tilt)
    $dy=15.8-.55*[math]::Max(0,$cm-68)
    $expected=[math]::Round([math]::Sqrt($cm*$cm+$dy*$dy)*10,1)
    if ($s.uphillDepthFrames -ne 8 -or $s.maxDepthMm -ne $expected -or $s.maxProjectionErrorMm -gt .01) {
        throw "Lost projected hand depth at $cm cm."
    }
    $checks++
}
foreach ($bad in @((New-GripFixture .68 0),(New-GripFixture .68 -.226),
    (New-GripFixture .63 .10),(New-GripFixture .69 .21),
    (New-GripFixture .75 .28637),(New-GripFixture .74 .31))) {
    try { $null=Read-GripFixture $bad } catch { $checks++;continue }
    throw 'Long view accepted for a flat, downhill or unreachable panel.'
}
foreach ($sample in $tracks,(New-GripFixture .68 .226),(New-GripFixture .74 .28637)) {
    $copy=$sample | ConvertTo-Json -Compress -Depth 12
    foreach ($fault in {$v.frame--},{$v.generation++},{$v.truck++},{$v.player++},{$v.local=$false},{$v.first=$false},
        {$v.mask=15},{$v.shadow=7},{$v.DriftMm=20},{$v.hang=$false},{$v.weight=.6},{$v.visible=$false},
        {$v.eyeGap=.35},{$v.eye.x+=.05},{$v.eye=$null},{$v.forward.z+=.02},{$v.forward.x*=-1},
        {$t.Guest[4].grip.feet.y-=.075},{$t.Guest[4].grip.normal.x*=-1},{$t.Guest[4].grip.point.z+=.02},
        {$v.left.palm.y+=.04},{$v.right.palm=$null},{$v.left.uv.z+=.003},{$v.right.uv.z=.57},
        {$v.left.uv.z=[double]::NaN},{$v.right.palm.y=[double]::PositiveInfinity},
        {$v.roll=4},{$v.shot=$false},{$other.shot=$true},{$v.left.uv.y=.98},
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
}
"PASS $checks synthetic roof grip presentation checks."
