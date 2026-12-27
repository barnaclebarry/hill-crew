#Requires -Version 7.2
# Paired, disposable field check. Source Monitor, Exercise and Rescue first.
# A successful trace needs active load, travel, stable hold and real detachment
# on both peers. The selected far slot must stay on the moving target body.
function Read-TowTrace([string]$Dir,[string]$Role,$Start,$End) {
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpected field trace size.' }
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if (!$line.Contains('"action":"field"')) { continue }
        $event=$line | ConvertFrom-Json -AsHashtable -Depth 13
        $v=$event.data
        if ($v.atMs -lt $Start.atMs) { continue }
        if ($v.atMs -gt $End.atMs) { break }
        if ($event.run -cne $Start.run -or $event.pid -ne $Start.pid -or $v.run -cne $event.run -or
            $v.pid -ne $event.pid -or $v.me -ne $Start.me -or $v.tick -ne $event.tick -or
            $v.server -ne $Start.server -or !$v.crew -or !$v.both -or $v.cars.Count -ne 2) {
            throw "Changed $Role session during tow check."
        }
        $v
    }
}

function Measure-TowTrial($Rows,$Plan) {
    $connected=$false
    $released=0
    $held=@{idle=@();pull=@();pay=@()}
    $peak=0.0
    $drift=0.0
    $stage='idle'
    $pull=$pay=0
    foreach ($v in $Rows) {
        $source=@($v.cars | Where-Object id -eq $Plan.source)
        $dest=@($v.cars | Where-Object id -eq $Plan.destination)
        $a=$source[0]; $b=$dest[0]
        if ($source.Count -ne 1 -or $dest.Count -ne 1 -or $a.owner -ne $Plan.owner -or $b.owner -ne $Plan.remote -or
            $a.cable.generation -ne $Plan.aGen -or $b.cable.generation -ne $Plan.bGen -or
            $b.stock.cable.attached -ne $false -or $v.expiredWinchNotice -ne $false) { throw 'Incorrect tow pair.' }
        $c=$a.stock.cable
        $t=$a.stock.tow
        if (!$c.attached) {
            if (!$connected) {continue}
            if ($c.state -cne 'Disabled' -or $a.stock.pull -or $a.stock.extend -or $t.farAttached -or $a.cable.attached) {
                if ($released) {throw 'Unexpected motor activity after release.'}
                continue
            }
            if (!$released) {$releaseAt=$v.atMs}
            $released++
            continue
        }
        $connected=$true
        $left=@($t.slots|Where-Object index -eq $Plan.sourceSocket)
        $right=@($b.stock.tow.slots|Where-Object index -eq $Plan.destinationSocket)
        if ($released -or $c.state -cne 'AttachedToOtherPlayer' -or $c.fixedPoint -ne $false -or
            $t.player -ne $Plan.remote -or $t.farId -ne $Plan.destination -or $t.farPlayer -ne $t.player -or
            $left.Count -ne 1 -or $right.Count -ne 1 -or $c.length -le 0 -or ![double]::IsFinite($c.length) -or
            (Get-RescueDistance $left[0].local $c.socketLocal) -gt .2 -or
            (Get-RescueDistance $right[0].local $c.end) -gt .2 -or
            (Get-RescueDistance $left[0].position $t.origin) -gt .2 -or
            (Get-RescueDistance $right[0].position $t.end) -gt .2) { throw "Native tow endpoints differ at tick $($v.tick)." }
        if ($a.throttle -ne 0 -or $b.throttle -ne 0) {throw 'Unexpected driving input.'}
        $peak=[math]::Max([double]$c.tension,$peak)
        if ($c.motion -ceq 'Pulling') {
            if ($stage -ceq 'pay') {throw 'Motor reversed during payout.'}
            $pull++
            $stage='pull'
            $held.pull=@()
        } elseif ($c.motion -ceq 'Extending') {
            $pay++
            $stage='pay'
            $held.pay=@()
        } elseif ($c.motion -ceq 'Still' -and !$a.stock.pull -and !$a.stock.extend) {
            $held[$stage]+=@{at=$v.atMs;length=$c.length;distance=$t.distance}
        }
    }
    if (!$connected -or $released -lt 5 -or $Rows[-1].atMs-$releaseAt -lt 850 -or $pull -lt 2 -or $pay -lt 2) {
        throw 'Missing loaded motions or sustained release.'
    }
    foreach ($phase in 'idle','pull','pay') {
        $h=$held[$phase]
        if ($h.Count -lt 3 -or $h[-1].at-$h[0].at -lt 250 -or [math]::Abs($h[0].length-$h[-1].length) -gt .02) {
            throw "Missing stable $phase interval."
        }
    }
    $drift=[math]::Abs($held.idle[0].distance-$held.idle[-1].distance)
    $reel=$held.idle[-1].length-$held.pull[-1].length
    $payOut=$held.pay[-1].length-$held.pull[-1].length
    $motion=$held.idle[-1].distance-$held.pull[-1].distance
    if ($reel -le .02 -or $payOut -le .02 -or $drift -gt .05 -or $peak -le 0 -or
        $motion -lt .1 -or $motion -lt 2*$drift) {throw 'Unproven native tension, length or movement.'}
    return [ordered]@{pullM=$reel;payM=$payOut;peak=$peak;towardM=$motion;idleM=$drift;released=$released}
}

function Invoke-TowTrial([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,[switch]$Baseline) {
    $mode=if ($Baseline) { 'Baseline' } else { 'Walker' }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/tow.txt").Trim() -cne $mode) { throw 'Requires dedicated Tow field run.' }
    $other=if ($Driver -ceq 'Host') {'Guest'} else {'Host'}
    $start=Wait-FieldFact $Dir 'parked trucks and available tow sockets' {param($s)
        (Test-FieldParked $s) -and (Test-FieldSpawn $s) -and
            @($s.Host.cars|Where-Object {$_.stock.tow.slots.Count -gt 0 -and !$_.stock.cable.attached}).Count -eq 2
    }
    $a=$start[$Driver].cars | Where-Object local
    $b=$start[$other].cars | Where-Object local
    $plan=@{source=$a.id;destination=$b.id;owner=$a.owner;remote=$b.owner;aGen=$a.cable.generation;bGen=$b.cable.generation}
    if ($Baseline) {
        $request="$Dir/$Driver.tow"
        [IO.File]::WriteAllText("$request.tmp",'stock')
        [IO.File]::Move("$request.tmp",$request)
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $last=$null
        do {
            if ([IO.File]::Exists("$Dir/stop")) {throw 'Tow exercise stopped.'}
            [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
            Start-Sleep -Milliseconds 155
            if (![IO.File]::Exists("$request.ndjson")) {continue}
            $last=Get-Content -LiteralPath "$request.ndjson" -Tail 1 | ConvertFrom-Json -AsHashtable -Depth 12
            if ($last.label -ceq 'result') {break}
        } while ($watch.Elapsed.TotalSeconds -lt 45)
        if (!$last -or $last.label -cne 'result' -or $last.pid -ne $start[$Driver].pid -or $last.data.error -cne '') {
            throw "Stock tow incomplete after $($last.step). $($last.data.error)"
        }
        $plan.sourceSocket=$last.data.sourceIndex
        $plan.destinationSocket=$last.data.targetIndex
    } else {throw 'Walker tow requires an integrated moving-target adapter.'}
    $stop=Wait-FieldFact $Dir 'two released trucks' {param($s)
        @($s.Host.cars|Where-Object {$_.stock.cable.attached -or $_.stock.tow.farAttached}).Count -eq 0
    }
    $samples=@{}
    foreach ($role in 'Host','Guest') {
        $rows=@(Read-TowTrace $Dir $role $start[$role] $stop[$role])
        $samples[$role]=Measure-TowTrial $rows $plan
    }
    foreach ($metric in 'pullM','payM','towardM') {
        if ([math]::Abs($samples.Host[$metric]-$samples.Guest[$metric]) -gt .075) {throw "Peers disagree on $metric."}
    }
    return [ordered]@{status='PASS';route=$mode;driver=$Driver;operator=if($Baseline){$Driver}else{$other}
        source=$a.id;sourceSocket=$plan.sourceSocket;destination=$b.id;destinationSocket=$plan.destinationSocket
        release=$true;pullM=$samples.Host.pullM;payM=$samples.Host.payM;peak=$samples.Host.peak;towardM=$samples.Host.towardM
        peers=$samples;online='UNRUN'}
}
