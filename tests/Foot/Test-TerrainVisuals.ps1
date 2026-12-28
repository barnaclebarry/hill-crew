#Requires -Version 7.2
# Disposable, synthetic reports only. A complete but off-camera peer is a
# legitimate observation. Missing rigs and stale bones fail the check.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$command="$PSScriptRoot/../../tools/Measure-TerrainVisuals.ps1"
$base=[IO.Path]::GetFullPath("$PSScriptRoot/../../artifacts/visual-tests")
$id=[guid]::NewGuid().ToString('N')
$dir=Join-Path $base $id
$version='1'*40
$null=New-Item -Path $dir -ItemType Directory -Force

function New-TerrainFrame([bool]$mine,[int]$i) {
    $p=if ($mine) {$actor} else {5-$actor}
    $first=$mine -and (!$wet -or $i -ne 5)
    $n=$i+20
    $eye=if ($first) {14} else {15}
    $origin=@{x=0;y=1;z=2}
    $body=$origin+@{visible=!$wet;outsideFrame=$wet;owner=$actor;mesh=$true;drawnLayer=$true;supported=$true}
    $s=@{mask=$eye;shadow=15;frame=$n;ms=35*$n;local=$mine;player=$actor;hip=$origin}
    $t=@{frame=$n;rider=$actor;driver=5-$actor;home=1;truck=2;generation=4;speed=1.3;local=$mine;measured=$true;hip=$origin}
    if ($wet) {
        $t+=@{state='Swimming';water=3}
        $s+=@{mode='Swimming';weight=1;head=@{X=0;Y=3.16;Z=1};observer=@{X=0;Y=3.2;Z=1}
            wristL=@{X=0;Y=2.85+($i%2)*.3;Z=1};wristR=@{X=0;Y=3.15-($i%2)*.3;Z=1}
            stockRing=$false;stockSpray=$false;liveRings=$null;liveDrops=$null}
        if (!$mine -and !$i) { $s.mode='Wading' }
    } else {
        $s+=@{mode='Dry';deck=@{NetworkId=2;Generation=4};soleL=@{X=0;Y=1.03;Z=2};soleR=@{X=0;Y=.97;Z=2}}
        # A packet may remove contact after the skeleton has drawn. Score
        # the mounted frame and report the queue separately on the observer.
        $t+=@{presentationFrame=$n;nextSupport=2}
        if (!$mine -and $i -eq 8) { $t.nextSupport=0 }
        $t+=@{stride=0;attached=$true;resolved=$true;gap=0;up=1;point=$origin;world=$origin;velocity=$origin;root=$origin}
    }
    $mode=if ($mine) {'Walking'} else {'Driving'}
    $r=@{run=$id;pid=100+$p;me=$p;atMs=1000+$i*50;tick=250+$i;state='StateGame';mode=$mode;crew=$true;both=$true
        view=@{first=$first;frame=$n};motion=@{firstPerson=$first};people=@($body)}
    $r[$kind.ToLowerInvariant()]=$t
    if ($mine) { $r.swimmer=$s } else { $r.partnerSwimmer=$s }
    return @{action='field';run=$id;pid=$r.pid;owner=$p;tick=$r.tick;sequence=$i+1;data=$r}
}

function Invoke-VisualCheck([scriptblock]$Reject) {
    $a=@(0..8|ForEach-Object { New-TerrainFrame $true $_ })
    $b=@(0..8|ForEach-Object { New-TerrainFrame $false $_ })
    $trip=@{status='PASS';movement=@{status='PASS';paired=9};trial=$kind;walker=$walker;driver=$driver;home=1;truck=2}
    $v=@{status='PASS';revision=$version;plugin='A'*64;terrain=$trip;runId=$id;steamBuild='123';gameBuild='test'}
    $expected=$v|ConvertTo-Json -Depth 6|ConvertFrom-Json
    $after=@{armed=$false}
    if ($Reject) { . $Reject }
    foreach ($p in 'after','verdict') {
        $data=if ($p -eq 'after') {$after} else {$v}
        [IO.File]::WriteAllText("$dir/$p.json",($data|ConvertTo-Json -Depth 6 -Compress))
    }
    foreach ($side in $walker,$driver) {
        $events=if ($side -eq $walker) {$a} else {$b}
        $lines=@($events|ForEach-Object {$_|ConvertTo-Json -Depth 9 -Compress})
        [IO.File]::WriteAllLines("$dir/$side.rescue.ndjson",[string[]]$lines)
    }
    try { $seen=& $command -Root $base -Run $id -ForReport $expected|ConvertFrom-Json }
    catch { if ($Reject) { return }; throw }
    if ($Reject) { throw "Visual review accepted corrupted fixture $Reject." }
    if ($seen.status -cne 'PASS' -or $seen.rider.frames -ne 9 -or $seen.observer.frames -ne 9 -or
        ($wet -and ($seen.observer.inFrameAndVisible -ne 0 -or $seen.observer.swimming -ne 8 -or
            $seen.rider.firstPerson -ne 8 -or $seen.rider.minLensM -ne .2 -or $seen.observer.stockSpray)) -or
        (!$wet -and ($seen.observer.inFrameAndVisible -ne 9 -or $seen.rider.maxSupportGapMm -ne 0 -or
            $seen.rider.presentationFrames -ne 9 -or $seen.observer.presentationFrames -ne 9 -or
            $seen.rider.nextPacketDetached -ne 0 -or $seen.observer.nextPacketDetached -ne 1))) {
        throw 'Unexpected terrain visual rollup.'
    }
}
try {
    [IO.File]::WriteAllText("$dir/stop",'')
    [IO.File]::WriteAllText("$dir/mode.txt",'Controls')
    [IO.File]::WriteAllText("$dir/revision.txt",$version)
    $checks=0
    foreach ($kind in 'Roof','Swim') {
        $wet=$kind -eq 'Swim'
        foreach ($actor in 2,3) {
            if ($actor -eq 2) { $walker='Guest'; $driver='Host' } else { $walker='Host'; $driver='Guest' }
            Invoke-VisualCheck
        }
        $bad=@(
            { $expected.runId='2'*32 }, { $expected.revision='a'*40 }, { $expected.plugin='2'*64 },
            { $expected.gameBuild='changed' }, { $expected.steamBuild='456' }, { $expected.terrain.movement.paired++ },
            { $expected.terrain.driver=$walker }, { $expected.terrain.truck=6 },
            { $after.armed=$true }, { $v.revision='2'*40 }, { $trip.movement.status='UNRUN' },
            { $b[2].data.run='0'*32 }, { $a[3].data.swimmer=$null }, { $a[4].data.swimmer.mask=15 },
            { $b[2].data.partnerSwimmer.mask=14 }, { $b[4].data.partnerSwimmer.shadow=7 },
            { $b[1].data.partnerSwimmer.player=2 }, { $b[2].data.partnerSwimmer.hip.x=2; $b[2].data.people[0].x=0 },
            { $b[1].data.partnerSwimmer.frame-- }, { foreach ($row in $b) { $row.data.atMs+=4000 } }
        )
        if ($wet) {
            $bad+=@(
                { $a[4].data.swimmer.observer.Y=2.9 }, { $b[3].data.partnerSwimmer.head.Y=2.95 },
                { $b[2].data.partnerSwimmer.mode='Wading' }, { $b[3].data.partnerSwimmer.wristL.Y='0' },
                { foreach ($row in $b) { $row.data.partnerSwimmer.wristR.Y=3.05 } }
            )
        } else {
            $bad+=@(
                { foreach ($row in $b) { $null=$row.data.roof.Remove('presentationFrame') } },
                { $b[4].data.roof.presentationFrame-- }, { $b[4].data.roof.presentationFrame++ },
                { $b[4].data.roof.presentationFrame-=2 }, { $null=$b[4].data.roof.Remove('presentationFrame') },
                { $b[3].data.roof.nextSupport=99 }, { $a[3].data.roof.nextSupport=0 },
                { $b[8].data.partnerSwimmer.soleL.Y=1.425; $b[8].data.partnerSwimmer.soleR.Y=1.425 },
                { $a[5].data.swimmer.soleR.Y=2 }, { $b[3].data.partnerSwimmer.deck.Generation=5 },
                { $a[0].data.roof.resolved=$false }, { foreach ($row in $b) { $row.data.roof.generation=5; $row.data.partnerSwimmer.deck.Generation=5 } }
            )
        }
        $bad+={ $b[2].data.partnerSwimmer.ms=$b[1].data.partnerSwimmer.ms }
        foreach ($mutation in $bad) { Invoke-VisualCheck $mutation; $checks++ }
    }
    Write-Output "PASS 4 role-swapped terrain visual replays and $checks rejections."
} finally {
    $target=(Resolve-Path -LiteralPath $dir).Path
    if ($target -ceq (Join-Path $base $id)) { Remove-Item -LiteralPath $target -Recurse -Force }
}
