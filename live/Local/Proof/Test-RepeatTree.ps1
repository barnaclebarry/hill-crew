#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/PickerTrial.ps1"
. "$PSScriptRoot/RepeatTree.ps1"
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
