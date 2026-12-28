#Requires -Version 7.2
# One normal E exit per owner, then hands off. Record only the four-player
# window, using the complete mod traffic and frame statistics in SessionCost.
function Confirm-WeatherRun($Plan) {
    $dir=$Plan.dir
    if (![IO.File]::Exists("$dir/live") -or [IO.File]::Exists("$dir/stop") -or
        [IO.File]::ReadAllText("$dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$dir/fleet-weather") -cne '4' -or
        [IO.File]::ReadAllText("$dir/fleet").Trim() -cne '4' -or
        [IO.File]::Exists("$dir/fleet-drive") -or [IO.File]::Exists("$dir/fleet-hang") -or
        $Plan.timer.Elapsed.TotalSeconds -gt 64 -or
        ([datetime]::UtcNow-[IO.File]::GetLastWriteTimeUtc("$dir/watch")).TotalSeconds -gt 6) {
        throw 'Outside the parked weather observation.'
    }
    foreach ($r in $Plan.roles) {
        $child=$Plan.children[$r]
        if (!$child -or $child.HasExited -or [IO.File]::Exists("$dir/$r.stop") -or
            ($Plan.initial -and $child.Id -ne $Plan.initial[$r].pid)) {throw "Lost $r during observation."}
    }
    [IO.File]::SetLastWriteTimeUtc("$dir/watch",[datetime]::UtcNow)
}

function Test-WeatherViews($Plan,$Rows,[long]$Now) {
    if ($Rows.Count -ne 4 -or ($Plan.roles -join ',') -cne 'Host,Guest,Third,Fourth') {return $false}
    foreach ($r in $Plan.roles) {
        $v=$Rows[$r]; $start=$Plan.initial[$r]
        $walking=$r -cin $Plan.outside
        if (!$v -or $v.run -cne $start.run -or $v.pid -ne $start.pid -or $v.me -ne $start.me -or
            $v.tick -le $start.tick -or $v.scene -cne $start.scene -or $v.area -cne $start.area -or
            $v.atMs -le $start.atMs -or $Now -lt $v.atMs -or $Now-$v.atMs -gt 900 -or $v.expected -ne 4 -or
            !$v.running -or !$v.crew -or !$v.inField -or !$v.both -or $v.paused -or $v.state -cne 'StateGame' -or
            $v.current -ne $start.current -or $v.view.truck -ne $start.current -or
            $v.view.generation -ne $start.view.generation -or $v.people.Count -ne 4 -or $v.cars.Count -ne 4 -or
            ($walking -and $v.mode -cne 'Walking') -or (!$walking -and ($v.mode -cne 'Driving' -or $v.view.seat -ne 0))) {
            return $false
        }
        foreach ($owner in $Plan.roles) {
            $source=$Plan.initial[$owner]
            $avatars=$v.people.Where({$_.owner -eq $source.me})
            $cars=$v.cars.Where({$_.owner -eq $source.me})
            $base=$start.cars.Where({$_.owner -eq $source.me})[0]
            $a=$avatars[0]; $c=$cars[0]
            if ($cars.Count -ne 1 -or !$base -or $c.id -ne $source.current -or
                $c.local -ne ($owner -ceq $r) -or $c.cable.generation -ne $source.view.generation -or
                $c.cable.id -ne 0 -or $c.cable.attached -or $null -eq $c.speed -or
                !($c.speed -ge 0 -and $c.speed -lt .15) -or $avatars.Count -ne 1 -or
                $a.seated -isnot [bool] -or $a.seated -ne ($owner -cnotin $Plan.outside) -or
                (!$a.seated -and (!$a.mesh -or $a.hiddenInSeat -or !$a.coating))) {return $false}
            foreach ($axis in 'x','y','z') {
                if ($null -eq $c[$axis] -or !([math]::Abs($c[$axis]-$base[$axis]) -lt .25)) {return $false}
            }
        }
    }
    return $true
}

function Test-WeatherExit($Row) {
    $o=$Row.offer
    return ($Row.mode -ceq 'Driving' -and $o.kind -ceq 'Exit' -and $o.truck -eq $Row.current -and
        $o.generation -gt 0 -and $o.generation -eq $Row.view.generation -and $o.prompt -cmatch '^E\s+get out$')
}

function Compare-WeatherViews($Plan,$Rows) {
    if ($Plan.outside.Count -ne 4) {throw 'All four owners must be outside.'}
    $different=0; $worn=0; $checked=0
    foreach ($owner in $Plan.roles) {
        $id=$Plan.initial[$owner].me
        $local=$Rows[$owner].people.Where({$_.owner -eq $id})[0].coating
        foreach ($r in $Plan.roles) {
            $other=$Rows[$r].people.Where({$_.owner -eq $id})[0].coating
            foreach ($part in 'Boots','Hands','Coat','Skin') {
                foreach ($channel in 'Mud','Sand','Snow','Wetness') {
                    $n=$other.$part.$channel
                    if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0 -or $n -gt 255) {
                        throw 'Invalid layer sample.'
                    }
                    if ($r -ceq $owner -and $n -gt 0) {++$worn}
                    if ($n -ne $local.$part.$channel) {++$different}
                    ++$checked
                }
            }
        }
    }
    [ordered]@{channels=$checked;different=$different;nonzeroOwnerChannels=$worn}
}

function Wait-WeatherViews($Plan,[switch]$Opening) {
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    $fresh=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    while ($elapsed.Elapsed.TotalSeconds -lt 6) {
        Confirm-WeatherRun $Plan
        Start-Sleep -Milliseconds 230
        $rows=@{}
        foreach ($r in $Plan.roles) {
            $v=Get-FieldSample $Plan.dir $r
            if ($v -and $v.atMs -gt $fresh) {$rows[$r]=$v}
        }
        if ($rows.Count -ne 4) {continue}
        if ($Opening) {
            if ((Measure-FieldFleet $rows $Plan.roles) -and
                !$Plan.roles.Where({!(Test-WeatherExit $rows[$_]) -or $rows[$_].pid -ne $Plan.children[$_].Id})) {
                return $rows
            }
        } elseif (Test-WeatherViews $Plan $rows ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())) {
            return $rows
        }
    }
    throw "Lost the stationary four-way roster after $($Plan.outside.Count) exits."
}

function Invoke-FleetWeather($Dir,$Children,[string[]]$Roles) {
    $p=@{roles=$Roles;children=$Children;dir=$Dir;initial=$null;outside=@();timer=[Diagnostics.Stopwatch]::StartNew()}
    $p.initial=Wait-WeatherViews $p -Opening
    foreach ($who in $Roles) {
        $start=Wait-WeatherViews $p
        Confirm-WeatherRun $p
        if (!(Test-WeatherExit $start[$who]) -or $who -cin $p.outside -or
            [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$start[$who].atMs -gt 600) {
            throw "Missing fresh exit prompt for $who."
        }
        $log="$Dir/$who.log"
        $length=[IO.FileInfo]::new($log).Length
        $pending="$Dir/$who.exit-pending"
        [IO.File]::WriteAllText($pending,'use')
        [IO.File]::Move($pending,"$Dir/$who.request")
        $clock=[Diagnostics.Stopwatch]::StartNew()
        $released=$false
        while ($clock.ElapsedMilliseconds -lt 4200) {
            Start-Sleep -Milliseconds 120
            Confirm-WeatherRun $p
            $stream=[IO.File]::Open($log,'Open','Read','ReadWrite')
            try {
                $stream.Position=$length
                $reader=[IO.StreamReader]::new($stream)
                try { $lines=$reader.ReadToEnd() } finally { $reader.Dispose() }
            } finally { $stream.Dispose() }
            if ($lines -match 'check .*missed|check .*cancelled|check rejected') {break}
            if ($lines -match 'check use released') {$released=$true;break}
        }
        if (!$released) {throw "No normal release of E for $who."}
        $p.outside+=$who
    }
    $rows=Wait-WeatherViews $p
    $first=$rows
    $start=$rows.Host.atMs
    $matches=0; $count=0; $nonzero=0; $gap=0
    $witness=[ordered]@{}
    do {
        $next=Wait-WeatherViews $p
        foreach ($who in $Roles) {
            $elapsed=$next[$who].atMs-$rows[$who].atMs
            if ($elapsed -le 0 -or $elapsed -gt 1200 -or $next[$who].tick -le $rows[$who].tick -or
                $next[$who].messagesSent -lt $rows[$who].messagesSent -or
                $next[$who].bytesSent -lt $rows[$who].bytesSent) {throw 'Discontinuous four-player sample.'}
            $gap=[math]::Max([long]$gap,[long]$elapsed)
        }
        $stats=Compare-WeatherViews $p $next
        $nonzero=[math]::Max($nonzero,$stats.nonzeroOwnerChannels)
        if ($stats.different -eq 0 -and $stats.channels -eq 256) {++$matches}
        ++$count
        $rows=$next
    } until ($rows.Host.atMs-$start -ge 10500 -and $count -ge 16)
    if ($matches -lt 8 -or $stats.different) {throw 'The four coating readers did not agree.'}
    foreach ($who in $Roles) {
        $a=$first[$who];$b=$rows[$who]
        if ($b.atMs-$a.atMs -lt 9000 -or $b.messagesSent -le $a.messagesSent -or $b.bytesSent -le $a.bytesSent) {
            throw "Missing four-player traffic on $who."
        }
        $witness[$who]=[ordered]@{ms=$b.atMs-$a.atMs;sent=$b.messagesSent-$a.messagesSent;bytes=$b.bytesSent-$a.bytesSent}
    }
    [ordered]@{status='PASS';owners=4;observers=4;walking=4;channels=256;matched=$matches;samples=$count
        nonzeroOwnerChannels=$nonzero;maxGapMs=$gap;traffic=$witness}
}
