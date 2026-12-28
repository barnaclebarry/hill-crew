#Requires -Version 7.2
function Test-FieldKit($Pair,[string]$Role,[string]$Peer,[string]$Operation,[bool]$After,$Prior=$null) {
    $a=$Pair[$Role].kit
    $b=$Pair[$Peer].kit
    if (!$a -or !$b -or $a.local -ne $true -or $b.local -ne $false -or $b.sent -ne $false -or
        $a.sent -ne $After -or $a.owner -ne $Pair[$Role].me -or $Pair[$Peer].me -eq $a.owner -or
        $a.vehicle -le 0 -or $a.vehicle -ne $Pair[$Role].current -or $a.item -le 0 -or
        $a.capacity -lt 1 -or $a.capacity -gt 32 -or $a.index -lt 0 -or $a.index -ge $a.capacity -or
        $a.anchor -le 0 -or $a.item -eq $a.anchor -or $a.operation -cne $Operation) {return $false}
    foreach ($key in 'operation','vehicle','owner','item','anchor','loaded','remaining','index','capacity') {
        if ($a[$key] -cne $b[$key]) {return $false}
    }
    if ($After) {
        if (!$Prior) {return $false}
        foreach ($key in 'operation','vehicle','owner','item','anchor','index','capacity') {
            if ($a[$key] -cne $Prior[$key]) {return $false}
        }
    }
    $expected=if ($After) {$a.item} else {$a.anchor}
    return ($a.loaded -eq $expected -and $a.remaining -eq $expected)
}

function Set-FieldLoadout([string]$Dir,[string]$Role,[string]$Peer,[string]$Name) {
    $op=switch -CaseSensitive ($Name) {
        'Repair' {'OpenRepairingUI'}
        'Plank' {'OpenPortablePlankUI'}
        'Jack' {'OpenPortableJackUI'}
        default {throw 'Unknown field kit.'}
    }
    $before=Wait-FieldFact $Dir 'unspent anchor on the same truck in both games' {
        param($s)
        (Test-FieldKit $s $Role $Peer $op $false)
    } 14
    $prior=$before[$Role].kit
    [IO.File]::WriteAllText("$Dir/kit-ready",'one substitution')
    $after=Wait-FieldFact $Dir 'equipped and available stock kit on both peers' {
        param($s)
        (Test-FieldKit $s $Role $Peer $op $true $prior)
    } 15
    return @{kind=$Name;subject=$Role;scope='disposable';before=$prior;after=$after[$Role].kit;observer=$after[$Peer].kit}
}
