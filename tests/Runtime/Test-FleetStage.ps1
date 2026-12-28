#Requires -Version 7.2
# Synthetic inventory, buttons and cabin proxies. No game or account access.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Add-Type -LiteralPath "$PSScriptRoot/../../live/Local/Map/FleetChoice.cs"
$survey=[HillCrew.Local.FleetRequest]::Parse('survey')
$bed=[HillCrew.Local.FleetRequest]::Parse('bed')
$other=[HillCrew.Local.FleetRequest]::Parse('owned:42')
$current=[HillCrew.Local.FleetOption]::new(70,$false,1,$true,$true,$true,$false,$false,$true)
$pickup=[HillCrew.Local.FleetOption]::new(23,$true,1,$true,$true,$false,$true,$false,$true)
$truck=[HillCrew.Local.FleetOption]::new(42,$false,1,$true,$true,$false,$true,$false,$true)
$rows=[HillCrew.Local.FleetOption[]]@($truck,$pickup,$current)
if ($survey.Pick(70,$rows) -ne 70 -or $bed.Pick(70,$rows) -ne 23 -or $other.Pick(70,$rows) -ne 42 -or
    !$bed.CanSubmit(70,23,23,$rows,$true,$true,$true,$true,$false,$false) -or
    !$other.CanSubmit(70,42,42,$rows,$true,$true,$true,$true,$false,$false)) { throw 'Owned option unavailable.' }
$negative=0
foreach ($bad in '','any','42','Owned:42','owned:','owned:0','owned:042','owned:-1','owned:4294967296','owned:1 2','bed+1') {
    try { $null=[HillCrew.Local.FleetRequest]::Parse($bad) } catch { $negative++; continue }
    throw 'Unrecognized selection marker accepted.'
}
foreach ($flag in 0..6) {
    $candidate=[HillCrew.Local.FleetOption]::new(23,$true,[int]($flag -ne 0),($flag -ne 1),($flag -ne 2),
        ($flag -eq 3),($flag -ne 4),($flag -eq 5),($flag -ne 6))
    $list=[HillCrew.Local.FleetOption[]]@($current,$candidate)
    if ($bed.Pick(70,$list) -ne 0 -or $bed.CanSubmit(70,23,23,$list,$true,$true,$true,$true,$false,$false)) {
        throw 'Unavailable item submitted.'
    }
    $negative++
}
foreach ($flag in 0..5) {
    if ($bed.CanSubmit(70,23,23,$rows,($flag -ne 0),($flag -ne 1),($flag -ne 2),($flag -ne 3),
        ($flag -eq 4),($flag -eq 5))) { throw 'Wrong or disabled UI accepted.' }
    $negative++
}
$duplicate=[HillCrew.Local.FleetOption[]]@($current,$pickup,$pickup)
$single=[HillCrew.Local.FleetOption[]]@($current)
if ($bed.Pick(70,$duplicate) -ne 0 -or $bed.Pick(70,$single) -ne 0 -or $other.Pick(70,$single) -ne 0 -or
    $bed.Pick(69,$rows) -ne 0 -or $survey.CanSubmit(70,23,23,$rows,$true,$true,$true,$true,$false,$false) -or
    $bed.CanSubmit(70,23,42,$rows,$true,$true,$true,$true,$false,$false) -or
    $other.CanSubmit(70,42,23,$rows,$true,$true,$true,$true,$false,$false) -or
    $other.CanSubmit(70,42,42,$single,$true,$true,$true,$true,$false,$false)) { throw 'Ambiguous or stale choice.' }
$negative+=8
$already=[HillCrew.Local.FleetOption]::new(70,$true,1,$true,$true,$true,$false,$false,$true)
$options=[HillCrew.Local.FleetOption[]]@($pickup,$already)
if ($bed.Pick(70,$options) -ne 70 -or $bed.CanSubmit(70,70,70,$options,$true,$true,$true,$true,$false,$false)) {
    throw 'Already equipped pickup must stay selected.'
}
$map="$PSScriptRoot/../../live/Local/Map"
Add-Type -LiteralPath "$map/GarageMeshes.cs","$map/GarageMeshesTests.cs"
function Read-CabinProxy([string]$Case) {
    $scan=[HillCrew.Local.GarageMeshesTests]::Sample($Case)
    $text=[System.Text.Json.JsonSerializer]::Serialize($scan,$scan.GetType())
    if ($text.Length -gt 12288 -or $text -match 'private_|"name"|vehicle|seatCount|capacity|slots|vertices') {
        throw "Unbounded or identifying garage diagnostics for $Case."
    }
    $result=$text | ConvertFrom-Json -AsHashtable
    foreach ($box in $result.boxes) {
        if (($box.Keys | Sort-Object) -join ',' -cne 'active,basis,center,enabled,extents,hidden,kind,named,skinned,source,visible' -or
            $box.basis -cnotin 'renderer','mesh' -or $box.visible -isnot [bool] -or
            ($box.center.Keys | Sort-Object) -join ',' -cne 'x,y,z' -or ($box.extents.Keys | Sort-Object) -join ',' -cne 'x,y,z') {
            throw 'Unexpected cabin diagnostic field.'
        }
    }
    $result
}
$read=Read-CabinProxy normal
$boxes=$read.boxes
if ($read.limit -or $read.failed -or $read.invalid -or $read.sharedMeshes -ne 7 -or
    $read.components.skinned -ne 1 -or $read.components.solid -ne 6 -or $read.visibility.displayed -ne 5 -or
    $boxes[3].basis -cne 'renderer' -or $boxes[1].basis -cne 'mesh' -or
    ($boxes.kind -join ',') -cne 'Bench,Door,Window,Backrest,Seat,Cushion,Glass' -or
    ($boxes.source -join ',') -cne 'mesh,node,material,mesh,mesh,mesh,mesh' -or
    $boxes.Where({!$_.active}).Count -or $boxes.Where({$_.named}).Count -ne 1 -or !$boxes[1].named -or
    $boxes[2].enabled -or !$boxes[3].hidden -or !$boxes[3].skinned -or $boxes[0].skinned) {
    throw 'Missing garage mesh, source, visibility or overlap evidence.'
}
foreach ($b in $boxes) {
    $x=if ($b.kind -ceq 'Seat') {-.62} else {.18}
    if ($b.center.x -ne $x -or $b.center.y -ne 1 -or $b.center.z -ne -.66 -or
        $b.extents.x -ne .28 -or $b.extents.y -ne .1875 -or $b.extents.z -ne .28) {
        throw 'Incorrect truck-local center or projected half-extents.'
    }
}
$bad=Read-CabinProxy reject
if ($bad.failed -ne 1 -or $bad.foreign -ne 3 -or $bad.invalid -ne 9 -or
    $bad.boxes.Count -ne 1 -or $bad.boxes[0].kind -cne 'Window') {
    throw 'An inactive, foreign or malformed item was probed or a bad component aborted the survey.'
}
# The old probe reported 53 invalid components and zero shared meshes on
# this synthetic static batch. It cannot establish which cause was live.
$batch=Read-CabinProxy batch
if ($batch.limit -or $batch.failed -or $batch.renderers -ne 53 -or $batch.sharedMeshes -ne 53 -or
    $batch.components.batched -ne 53 -or $batch.components.indexed -ne 1 -or
    $batch.visibility.disabled -ne 1 -or $batch.visibility.hidden -ne 1 -or
    $batch.visibility.unseen -ne 1 -or $batch.visibility.displayed -ne 50 -or
    $batch.bounds.unrendered -ne 2 -or $batch.bounds.fallback -ne 51 -or $batch.bounds.sharedAgreement -ne 50 -or
    ($batch.boxes.kind -join ',') -cne 'Bench,Glass,Interior' -or
    ($batch.boxes.source -join ',') -cne 'node,material,mesh' -or
    $batch.boxes[2].visible -or $batch.boxes.Where({$_.basis -cne 'renderer'}).Count) {
    throw 'Confused static batches, merged shapes, camera culling or hidden parts.'
}
$missing=Read-CabinProxy missing
if ($missing.components.noFilter -ne 3 -or $missing.components.noShared -ne 1 -or
    $missing.components.unpaired -ne 1 -or $missing.components.unpairedShared -ne 1 -or
    $missing.bounds.unrendered -ne 1 -or $missing.bounds.disjoint -ne 2 -or $missing.bounds.badBounds -ne 2 -or
    $missing.boxes.Count -ne 1 -or $missing.boxes[0].kind -cne 'Window' -or
    $missing.boxes[0].basis -cne 'renderer' -or !$missing.boxes[0].visible) {
    throw 'Unpaired filter, orphaned bounds or misprojected box became a cabin hint.'
}
foreach ($b in $batch.boxes+$missing.boxes) {
    if ($b.center.x -ne .18 -or $b.center.y -ne 1 -or $b.center.z -ne -.66 -or
        $b.extents.x -ne .28 -or $b.extents.y -ne .1875 -or $b.extents.z -ne .28) {
        throw 'The world-aligned box was used instead of the measured local axes.'
    }
}
$alt=Read-CabinProxy alternate
if ($alt.lookup.nativeRenderer -ne 1 -or $alt.lookup.nativeFilter -ne 2 -or $alt.lookup.typedFilter -ne 1 -or
    $alt.lookup.disagreement -ne 1 -or $alt.lookup.lookupErrors -ne 1 -or
    ($alt.boxes.kind -join ',') -cne 'Bench,Glass,Cushion' -or $alt.invalid -ne 1) {
    throw 'Component overload fallback missing or mismatched filter accepted.'
}
foreach ($key in 'nodes','renderers','errors','lookup','boxes','budget') {
    $limited=Read-CabinProxy $key
    if ($limited.limit -cne $key -or $limited.nodes -gt 768 -or $limited.renderers -gt 320 -or
        $limited.failed -gt 8 -or $limited.lookup.lookupErrors -gt 8 -or $limited.boxes.Count -gt 40 -or
        ($key -ceq 'budget' -and $limited.nodes -ne 1)) {
        throw "Unbounded garage observation for $key."
    }
}
"PASS fleet inventory fixture. Survey, existing pickup, spare and explicit choice, $negative rejected cases. Bounded cabin mesh projections. No field credit."
