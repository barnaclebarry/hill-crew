#Requires -Version 7.2
# The stock game and a signed-in profile are never required here.
$ErrorActionPreference='Stop'
Add-Type -Path "$PSScriptRoot/SessionCost.cs"
$count=0
function Confirm-FieldCost([bool]$Value,[string]$Message) {
    if (!$Value) { throw "Frame timing regression at $Message" }
    $script:count++
}

foreach ($players in 2,3,4) {
    $c=[HillCrew.Local.SessionCost]::new()
    $c.Frame(1)
    $c.Sample($false,$players,1,50,0)
    $c.Frame(60000000)
    $c.Sample($true,$players,100,4500,8)
    Confirm-FieldCost ($null -eq $c.Summary()) 'loading excluded'
    $at=[long]60000000
    foreach ($n in 1..20) {
        $at+=if ($n -le 18) {16667} elseif ($n -eq 19) {24100} else {2550000}
        $c.Frame($at)
    }
    $c.Sample($true,$players,112,5050,11)
    $data=$c.Summary()|ConvertFrom-Json
    Confirm-FieldCost ($data.players -eq $players -and $data.frames -eq 20) 'complete frame count'
    Confirm-FieldCost ($data.p50CeilMs -eq 17 -and $data.p95CeilMs -eq 25 -and $data.maxUs -eq 2550000) 'right tail'
    Confirm-FieldCost ($data.durationUs -eq $at-60000000) 'elapsed time'
    Confirm-FieldCost ($data.sent -eq 12 -and $data.payloadBytes -eq 550 -and $data.grouped -eq 3) 'only on-map sends'
    $initial=$c.Summary()
    foreach ($case in 'disconnect','reconnect','time','restart','missing','impossible','roster') {
        $at+=25000
        $c.Frame($at)
        switch ($case) {
            disconnect { $c.Sample($false,$players,115,5200,12) }
            reconnect  { $c.Sample($true,$players,200,6600,16) }
            time       { $c.Frame($at); $c.Sample($true,$players,205,7800,17) }
            restart    { $c.Sample($true,$players,3,90,1) }
            missing    { $c.Sample($true,$players,-1,-1,1) }
            impossible { $c.Sample($true,$players,0,90,5) }
            roster     { $c.Sample($true,6-$players+1,12,300,4) }
        }
        Confirm-FieldCost ($c.Summary() -ceq $initial) $case
    }
    $c.Sample($true,$players,8,400,1)
    $at+=16000
    $c.Frame($at)
    Confirm-FieldCost ($c.Summary() -ceq $initial) 'open tail'
    $c.Sample($true,$players,9,450,2)
    $data=$c.Summary()|ConvertFrom-Json
    Confirm-FieldCost ($data.frames -eq 21 -and $data.sent -eq 13 -and $data.payloadBytes -eq 600) 'resume'
}
$c=[HillCrew.Local.SessionCost]::new()
$c.Frame(0)
$c.Sample($true,2,5,600,1)
$c.Frame(2000000)
$c.Sample($true,2,5,600,1)
$overflow=$c.Summary()|ConvertFrom-Json
Confirm-FieldCost ($overflow.p50CeilMs -eq -1 -and $overflow.p95CeilMs -eq -1) 'out of range'
# Exercise the report reader under a temporary project-local directory. These
# totals are fabricated for this test only and have no signed-in evidence.
$root=Join-Path $PSScriptRoot "../../../artifacts/session-cost/$([guid]::NewGuid().ToString('N'))"
$id='c'*32
$dir=Join-Path $root $id
[void][IO.Directory]::CreateDirectory($dir)
$read=Join-Path $PSScriptRoot '../../../tools/Measure-SessionCost.ps1'
$meta=@{status='OBSERVED';runId=$id;revision=('d'*40);plugin=('e'*64);loopback=$true
    screenSettingsVerified=$true;savesAndMods='unchanged';cloudCacheChanges=0
    exitCodes=@{Host=0;Guest=0;Third=0;Fourth=0}}
$meta|ConvertTo-Json|Set-Content "$dir/verdict.json"
$meta.revision|Set-Content "$dir/revision.txt"
'{"armed":false}'|Set-Content "$dir/after.json"
'closed'|Set-Content "$dir/stop"
$c=[HillCrew.Local.SessionCost]::new()
$c.Frame(500)
$c.Sample($true,4,1,30,0)
foreach ($frame in 1..100) { $c.Frame(500+$frame*20000) }
$c.Sample($true,4,51,5030,21)
foreach ($role in $meta.exitCodes.Keys) { $c.Summary($id,$role)|Set-Content "$dir/$role.cost.json" }
$r=& $read -Run $id -Root $root | ConvertFrom-Json
Confirm-FieldCost ($r.trial -ceq 'OBSERVED' -and $r.roles.Guest.fps -eq 50 -and
    $r.roles.Third.payloadBytesPerSecond -eq 2500 -and $r.roles.Fourth.sendsPerSecond -eq 25) 'closed four-client reading'
foreach ($fault in 'role','pair','run','size','bucket','quit','armed') {
    $bad=$c.Summary($id,'Guest')|ConvertFrom-Json
    switch ($fault) {
        role { $bad.role='Host' }
        pair { $bad.players=2 }
        run { $bad.run='a'*32 }
        size { $bad.payloadBytes=300*$bad.sent }
        bucket { $bad.p95CeilMs=500 }
        quit { $meta.exitCodes.Host=1; $meta|ConvertTo-Json|Set-Content "$dir/verdict.json" }
        armed {
            $meta.exitCodes.Host=0
            $meta|ConvertTo-Json|Set-Content "$dir/verdict.json"
            '{"armed":true}'|Set-Content "$dir/after.json"
        }
    }
    $bad|ConvertTo-Json|Set-Content "$dir/Guest.cost.json"
    $refused=$false
    try { $null=& $read -Run $id -Root $root } catch { $refused=$true }
    Confirm-FieldCost $refused "accepted bad $fault evidence"
}
"PASS $count connected timing and payload checks"
