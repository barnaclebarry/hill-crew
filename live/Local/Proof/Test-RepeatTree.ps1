#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/PickerTrial.ps1"
. "$PSScriptRoot/RepeatTree.ps1"
. "$PSScriptRoot/../../../tools/Parallel/Candidate.ps1"
. "$PSScriptRoot/../../../tools/Parallel/FieldCases.ps1"
$flags=& "$PSScriptRoot/../../../tools/Test-FieldCases.ps1" -Case TreeReuse|ConvertFrom-Json -AsHashtable
if (!$flags.'TreeReuse-Host'.RepeatTree -or !$flags.'TreeReuse-Guest'.Standing -or
    $flags.'TreeReuse-Guest'.Trial -cne 'Picker') {throw 'Wrong field route.'}
$checks=0
foreach ($role in 'Host','Guest') {
    $friend=if ($role -ceq 'Host') {'Guest'} else {'Host'}
    $first=@{status='PASS';operator=$friend;driver=$role;truck=1209;generation=1209;socket=1;cable=1
        end=@{x=-1054.6875;y=162.66524;z=-427.73438};kind='Tree';objectId=0;point='Standing'
        sequence=12;startedMs=1020;finishedMs=15360;cancel='PASS'
        loadedWinch=@{reel=@{operation=1;direction='Pulling';activeSamples=8;fromM=6.170;toM=5.668;towardAnchorM=.248;peakTension=25000}
            pay=@{operation=2;direction='Extending';activeSamples=8;fromM=5.668;toM=6.284}
            detached=$true;releaseSamples=@{Host=13;Guest=13}}}
    $next=$first|ConvertTo-Json -Depth 5|ConvertFrom-Json -AsHashtable
    $next.operator=$role
    $next.startedMs=18340
    $next.finishedMs=33115
    $next.cable=2
    $next.sequence=4
    $next.end.z+=.001
    # Reduce the December 28 two-walker trip to the counters the closed-run reader needs.
    $hands=@{samples=220;hook=0;drawing=3;neutral=56;pressedIn=13;pressedOut=8;release=3;squeezes=3
        stowed=15;reeling=10;payingOut=4;stalled=7;peakSagM=0;maxRigMm=.03;maxContactMm=.04;maxPinMm=0;peakRiseMm=0}
    $repeat=Measure-RepeatTree $first $next $role
    $repeat.hands=$hands.Clone()
    $r=@{revision='a'*40;plugin='b'*64;status='PASS';steamBuild='27598189';gameBuild='26.12.22_4754739';seconds=134
        loopback=$true;crew=$true;input=$true;area='R1A1_Valley';dynamicBodies=2;savesAndMods='unchanged'
        cloudCacheChanges=0;screenSettingsVerified=$true;screenSettingsRestored=0;exitCodes=@{Host=0;Guest=0}
        controls=@{driver=$role;walker=$friend;status='PASS';trial='Picker';truck=$first.truck;winch=$first};reuse=$repeat;hands=$hands}
    $json=$r|ConvertTo-Json -Compress -Depth 11
    $result=Get-CrewFieldProof TreeReuse $role ($json|ConvertFrom-Json) $r.revision $r.plugin
    if ($result.peakSecond -ne 25000) { throw 'Missing second load.' }
    $checks++
    foreach ($change in @(
        { $b.reuse.hands.reeling=0 }, { $b.hands.payingOut=0 }, { $b.exitCodes.Guest=2 },
        { $b.reuse.generation++ }, { $b.reuse.gapM=.3 }, { $b.reuse.next.end.z+=.5 }, { $b.reuse.first=$role }
    )) {
        $b=$json|ConvertFrom-Json
        & $change
        try { $null=Get-CrewFieldProof TreeReuse $role $b $r.revision $r.plugin } catch { $checks++;continue }
        throw "Wrong closed trip accepted $change"
    }
    foreach ($point in 'Standing','Stump') {
        $first.point=$next.point=$point
        $r=Measure-RepeatTree $first $next $role
        if ($r.second -cne $role -or $r.kind -cne $point -or $r.gapM -gt .002) {throw 'Missing second pull.'}
        $checks++
    }
    foreach ($bad in @(
        { $b.end.x+=.01 }, { $b.generation++ }, { $b.socket++ }, { $b.driver=$friend }, { $b.operator=$friend },
        { $b.point='Standing' }, { $b.truck++ }, { $b.startedMs=$first.finishedMs }, { $b.cancel='UNRUN' },
        { $b.kind='Portable' }, { $b.loadedWinch.reel.peakTension=0 }, { $b.loadedWinch.pay.activeSamples=0 },
        { $b.loadedWinch.detached='false' }, { $b.loadedWinch.releaseSamples.Host=1 }, { $b.loadedWinch.releaseSamples.Guest=0 },
        { $b.loadedWinch.reel.toM=6.17 }, { $b.loadedWinch.pay.toM=5.65 }, { $b.loadedWinch.reel.towardAnchorM=.05 },
        { $b.loadedWinch.pay.operation=$b.loadedWinch.reel.operation }, { $b.end.y=[double]::NaN }
    )) {
        $b=$next|ConvertTo-Json -Depth 5|ConvertFrom-Json -AsHashtable
        & $bad
        try { $null=Measure-RepeatTree $first $b $role } catch { $checks++;continue }
        throw "Accepted a different tree or missing second recovery $bad"
    }
}
"PASS $checks shared tree selection, recovery and release checks"
