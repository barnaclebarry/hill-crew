#Requires -Version 7.2
# Offline acceptance and rejection cases for the live skin observer. The optional
# local art boards use the exact character, rig, gear and controls from source.
[CmdletBinding()]
param([switch]$Render,[switch]$Frames,[string]$GearSource)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
. "$root/live/Local/Proof/CharacterTrial.ps1"
$rows=@(for ($i=0;$i -lt 32;$i++) {
    $stage=if ($i -in 4..10) { 'Walk' } elseif ($i -in 12..19) { 'Sprint' }
        elseif ($i -in 22..27) { 'Air' } else { 'Idle' }
    $speed=if ($stage -eq 'Walk') { 2.15 } elseif ($stage -eq 'Sprint') { 5.4 } else { 0 }
    $side=if ($i%2 -eq 0) { 1 } else { -1 }
    @{
        run='test'; pid=4; me=2
        motion=@{owner=2;frame=100+$i;airborne=$stage -eq 'Air';speed=$speed}
        character=@{
            frame=100+$i;player=2;stage=$stage;mask=14;healthy=$true;first=$true
            shadowMask=15;shadowsOnly=1;seated=$false
            vertices=17300;faces=24288;joints=55;driftMm=.1
            gloveMm=5.4;bootMm=.3;strideMm=195*$side;sleeveMm=-105*$side
            bakeFrame=@{Idle=100;Walk=104;Sprint=112;Air=122}[$stage]
        }
    }
})
$json=$rows | ConvertTo-Json -Depth 5 -Compress
foreach ($map in $true,$false) {
    $sample=$json | ConvertFrom-Json -AsHashtable:$map
    $summary=Measure-CrewCharacterTrial -Rows $sample
    if ($summary.skinBakes -ne 4 -or $summary.strideMm -ne 390 -or
        $summary.wristMm -ne 210 -or $summary.maxGloveMm -ne 5.4) { throw 'Incorrect character summary.' }
}
$invalid=[ordered]@{
    noSkin={ $rows[5].character=$null }
    hiddenGlove={ $rows[20].character.mask=6 }
    hiddenCoat={ $rows[20].character.mask=12 }
    noHeadShadow={ $rows[20].character.shadowMask=14 }
    shadowOnlyArm={ $rows[20].character.shadowsOnly=5 }
    missingShadows={ $rows[20].character.Remove('shadowMask') }
    hiddenSeat={ $rows[20].character.seated=$true }
    visibleHead={ $rows[20].character.mask=15 }
    badMaterial={ $rows[3].character.healthy=$false }
    wrongBody={ $rows[9].character.player=7 }
    stale={ $rows[8].character.frame=107 }
    stalePair={ $rows[18].motion.frame=117 }
    badNumber={ $rows[15].character.gloveMm=[double]::NaN }
    noBoot={ $rows[17].character.bootMm=-1 }
    bootOutside={ $rows[3].character.bootMm=7 }
    thumbOutside={ $rows[2].character.gloveMm=12.9 }
    staleBake={ $rows[4].character.bakeFrame=100 }
    futureBake={ $rows[14].character.bakeFrame=128 }
    wrongGrip={ $rows[2].character.driftMm=5 }
    topologySwap={ $rows[11].character.faces+=2 }
    wrongBoneCount={ $rows[9].character.joints=52 }
    missingJump={ foreach ($r in $rows[22..27]) { $r.character.stage='Idle' } }
    frozenBoots={ foreach ($r in $rows) { $r.character.strideMm=20 } }
    frozenWrist={ foreach ($r in $rows) { $r.character.sleeveMm=10 } }
}
foreach ($id in $invalid.Keys) {
    $rows=$json | ConvertFrom-Json -AsHashtable
    . $invalid[$id]
    $refused=$false
    try { $null=Measure-CrewCharacterTrial -Rows $rows } catch { $refused=$true }
    if (!$refused) { throw "Accepted invalid character sample $id." }
}
Write-Output "PASS 2 JSON variants and $($invalid.Count) rejected synthetic character traces"
foreach ($view in 'Seat','World') {
    $seat=$view -eq 'Seat'
    $mask=if ($seat) { 0 } else { 15 }
    $sample=@{first=$false;seated=$seat;mask=$mask;shadowMask=$mask;shadowsOnly=0}
    Assert-CrewCharacterView $sample $view
    foreach ($field in 'mask','shadowMask','shadowsOnly','seated','first') {
        $wrong=$sample.Clone()
        $wrong[$field]=if ($wrong[$field] -is [bool]) { !$wrong[$field] } else { $wrong[$field] -bxor 1 }
        $failed=$false
        try { Assert-CrewCharacterView $wrong $view } catch { $failed=$true }
        if (!$failed) { throw "Incorrect $view accepted for $field." }
    }
}
Write-Output 'PASS seat and world views with 10 rejected renderer-state variants'
if (!$GearSource) { $GearSource="$root/src/Hands" }
$hasGear=Test-Path -LiteralPath "$GearSource/RecoveryKit.cs"
if (!$hasGear -and !$Render -and !$Frames) {
    Write-Output 'No equipment source in this checkout. Contact checks require the combined checkout.'
    return
}
$dotnet=Join-Path (& "$root/tools/ToolPath.ps1") 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) {
    $dotnet=(Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}
$vars=@{
    DOTNET_NOLOGO='1'
    DOTNET_MULTILEVEL_LOOKUP='0'
    DOTNET_CLI_HOME="$root/artifacts/cli"
    DOTNET_CLI_TELEMETRY_OPTOUT='1'
    NUGET_PACKAGES="$root/artifacts/packages"
}
$old=@{}
try {
    foreach ($k in $vars.Keys) {
        $old[$k]=[Environment]::GetEnvironmentVariable($k)
        [Environment]::SetEnvironmentVariable($k,$vars[$k])
    }
    $out="$root/artifacts/studio"
    $params=@('build',"$root/tools/Character/Portrait.csproj",'-c','Release','--nologo','-v:q')
    if ($hasGear) { $params+="-p:GearSource=$((Resolve-Path -LiteralPath $GearSource).Path)" }
    & $dotnet @params
    if ($LASTEXITCODE) { throw 'Character tool compilation failed.' }
    $mode=if ($Frames) { 'video' } elseif ($Render) { 'study' } else { 'contacts' }
    & $dotnet "$root/tools/Character/bin/Release/net6.0/Portrait.dll" $out $mode
    if ($LASTEXITCODE) { throw 'Character study or contact verification failed.' }
    if ($Frames -or $Render) { Write-Output "Rendered original character studies under $out" }
} finally {
    foreach ($k in $old.Keys) { [Environment]::SetEnvironmentVariable($k,$old[$k]) }
}
