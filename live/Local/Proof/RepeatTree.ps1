#Requires -Version 7.2
# Both routes use the stock winch and ordinary Q, Tab, E, R, T and X.
# A tree has no network object ID. Require one unambiguous surveyed endpoint
# on the same vehicle generation and socket, with two separate operating strokes.
function Measure-RepeatTree($First,$Second,[string]$Driver) {
    Set-StrictMode -Version Latest
    $walker=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    if ($Driver -cnotin 'Host','Guest' -or $First.operator -cne $walker -or $Second.operator -cne $Driver -or
        $First.finishedMs -ge $Second.startedMs -or $First.point -cne $Second.point -or
        !(Test-PickerTarget $First $Second)) { throw 'A different walker must recover the same truck from the original tree.' }
    foreach ($w in $First,$Second) {
        $s=$w.loadedWinch
        foreach ($n in $w.truck,$w.generation,$w.socket,$w.cable,$w.startedMs,$w.finishedMs,$w.sequence,
            $s.reel.operation,$s.pay.operation,$s.reel.activeSamples,$s.pay.activeSamples,$s.reel.peakTension,
            $s.reel.fromM,$s.reel.toM,$s.pay.fromM,$s.pay.toM,$s.reel.towardAnchorM,$s.releaseSamples.Host,$s.releaseSamples.Guest) {
            if ($n -isnot [ValueType] -or $n -is [bool] -or ![double]::IsFinite($n) -or $n -le 0) {
                throw 'Missing stock winch observation.'
            }
        }
        if ($w.status -cne 'PASS' -or $w.kind -cne 'Tree' -or $w.objectId -ne 0 -or $w.cancel -cne 'PASS' -or
            $w.point -cnotin 'Standing','Stump' -or $w.driver -cne $Driver -or $w.startedMs -ge $w.finishedMs -or
            $s.reel.direction -cne 'Pulling' -or $s.pay.direction -cne 'Extending' -or $s.reel.operation -eq $s.pay.operation -or
            $s.reel.activeSamples -lt 2 -or $s.pay.activeSamples -lt 2 -or $s.reel.towardAnchorM -lt .1 -or
            $s.reel.fromM-$s.reel.toM -lt .02 -or $s.pay.toM-$s.pay.fromM -lt .02 -or
            $s.detached -isnot [bool] -or !$s.detached -or $s.releaseSamples.Host -lt 5 -or $s.releaseSamples.Guest -lt 5) {
            throw 'Both operators must reel under load, pay out and release.'
        }
    }
    [ordered]@{status='PASS';kind=$First.point;truck=$First.truck;generation=$First.generation;socket=$First.socket
        first=$First.operator;second=$Second.operator;gapM=Get-RescueDistance $First.end $Second.end
        next=$Second;loads=@($First.loadedWinch.reel.peakTension,$Second.loadedWinch.reel.peakTension)}
}

function Invoke-RepeatTree([string]$Dir,$Controls,[string]$Driver) {
    $first=$Controls.winch
    if ($Controls.status -cne 'PASS' -or $Controls.trial -cne 'Picker' -or $first.kind -cne 'Tree' -or
        $first.operator -ceq $Driver -or $first.driver -cne $Driver -or !$first.loadedWinch.detached) {
        throw 'Start with the other player on the selected vehicle.'
    }
    $null=Invoke-ControlExit $Dir $Driver
    $second=Invoke-PickerRoute -Dir $Dir -Walker $Driver -Driver $Driver -RepeatAt $first -Standing:($first.point -ceq 'Standing')
    $score=Measure-RepeatTree $first $second $Driver
    Reset-ControlDriver $Dir $Driver $first.truck
    Save-RescueCheckpoint $Dir 'same-tree' $score
    return $score
}
