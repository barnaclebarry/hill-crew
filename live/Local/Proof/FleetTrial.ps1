#Requires -Version 7.2
# Confirm each real player's own local truck, and those same replicated
# identities in all processes. A filled lobby or a two-party subgraph fails.
function Measure-FieldFleet($Rows,[string[]]$Roles,$Previous=$null) {
    $n=$Roles.Count
    $columns=@('Host','Guest','Third','Fourth')
    if ($n -notin 3,4 -or $Rows.Count -ne $n -or
        ($Roles -join ',') -cne ($columns[0..($n-1)] -join ',')) {return}
    $trucks=@{}
    $pids=@{}
    $when=0L
    foreach ($role in $Roles) {
        $v=$Rows[$role]
        $isHost=$role -ceq 'Host'
        $mode=if ($isHost) {'Host'} else {'Client'}
        $id=4-[array]::IndexOf($columns,$role)
        if (!$v -or $v.pid -le 0 -or $pids.Contains($v.pid) -or $v.host -isnot [bool] -or
            $v.host -ne $isHost -or $v.server -isnot [bool] -or $v.server -ne $isHost -or $v.gameMode -cne $mode -or
            $v.me -ne $id -or $v.expected -ne $n -or $v.current -le 0 -or $v.tick -le 0 -or
            $v.mode -cne 'Driving' -or $v.area -cne 'R1A1_Valley' -or !$v.scene -or $v.scene -cne $Rows.Host.scene -or
            $v.run -cne $Rows.Host.run -or $v.run -cnotmatch '^[0-9a-f]{32}$' -or $v.atMs -le 0 -or
            $v.state -cne 'StateGame' -or $v.cars.Count -ne $n -or $v.people.Count -ne $n -or
            $v.paused -isnot [bool] -or $v.paused) {return}
        foreach ($key in 'running','spawned','inField','both','crew','motor') {
            if ($v[$key] -isnot [bool] -or !$v[$key]) {return}
        }
        if ($Previous -and ($v.tick -le $Previous[$role].tick -or $v.atMs -le $Previous[$role].atMs -or
            $v.pid -ne $Previous[$role].pid -or $v.run -cne $Previous[$role].run -or
            $v.current -ne $Previous[$role].current)) {return}
        if ($trucks.Values -contains $v.current) {return}
        $trucks["$id"]=$v.current
        $pids[$v.pid]=$true
        $when=[Math]::Max([long]$v.atMs,$when)
    }
    $maximum=0.0
    foreach ($role in $Roles) {
        $v=$Rows[$role]
        if ($when-$v.atMs -gt 1000) {return}
        foreach ($id in $trucks.Keys) {
            $a=@($v.cars | Where-Object owner -eq $id)
            $b=@($Rows.Host.cars | Where-Object owner -eq $id)
            $person=@($v.people | Where-Object owner -eq $id)
            if ($a.Count -ne 1 -or $b.Count -ne 1 -or $a[0].id -ne $trucks[$id] -or
                $a[0].local -isnot [bool] -or $a[0].local -ne ($v.me -eq $id) -or
                $person.Count -ne 1 -or $person[0].seated -isnot [bool] -or !$person[0].seated -or
                $b[0].kinematic -isnot [bool] -or $b[0].kinematic) {return}
            $sum=0.0
            foreach ($k in 'x','y','z') {
                if ($null -eq $a[0][$k] -or $null -eq $b[0][$k]) {return}
                $d=[double]$a[0][$k]-[double]$b[0][$k]
                $sum+=$d*$d
            }
            if (![double]::IsFinite($sum) -or $sum -gt .64) {return}
            $maximum=[Math]::Max($maximum,[Math]::Sqrt($sum))
        }
    }
    [ordered]@{count=$n;owners=$n;trucks=$n;dynamic=$n;maxGapM=[Math]::Round($maximum,4);seatedViews=$n*$n}
}

function Wait-FieldFleet([string]$Directory,$Children,[string[]]$Roles) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $prior=$null
    $stable=0
    $stage=''
    while ($timer.Elapsed.TotalSeconds -lt 220) {
        if ([IO.File]::Exists("$Directory/stop")) {throw 'Fleet stopped.'}
        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
        $rows=@{}
        $step=foreach ($role in $Roles) {
            if ($Children[$role].HasExited) {throw "$role closed before roster confirmation."}
            $v=Get-FieldSample $Directory $role
            if ($v) {$rows[$role]=$v}
            "$role $($v.state) $($v.cars.Count) trucks $($v.people.Count) people link $($v.crew)"
        }
        $phase=$step -join ' / '
        if ($phase -cne $stage) {Write-FieldProgress $phase 68; $stage=$phase}
        if ($full=Measure-FieldFleet $rows $Roles $prior) {
            $stable++
            $prior=$rows
            if ($stable -ge 5) {
                Confirm-FieldSocket $Directory
                $full.frames=$stable
                return $full
            }
        }
        elseif (!(Measure-FieldFleet $rows $Roles)) {$stable=0; $prior=$null}
        Start-Sleep -Milliseconds 360
    }
    throw "No complete replicated fleet on loopback. Last observation $stage"
}
