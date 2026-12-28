#Requires -Version 7.2
# Both signed clients run on the same PC. Subtract each event's age from
# that client's UTC field timestamp. The bus clocks have different origins.
# Step ids belong to the host, including when the guest is walking.
function New-FieldStepWatch($Initial,[string]$Walker) {
    $actor=$Initial[$Walker].me
    if ($actor -le 0 -or !$Initial.Host.run -or $Initial.Guest.run -cne $Initial.Host.run -or
        $Initial.Host.pid -eq $Initial.Guest.pid) { throw 'No shared field clock.' }
    return @{initial=$Initial;actor=$actor;Host=@{};Guest=@{}}
}

function Add-FieldStep($Watch,[string]$Side,$Sample) {
    $base=$Watch.initial[$Side]
    if (!$base -or $Sample.run -cne $base.run -or $Sample.pid -ne $base.pid -or $Sample.me -ne $base.me) {
        throw 'Footstep client changed.'
    }
    $fx=$Sample.effects
    $step=$fx.step
    if (!$step -or $step.actor -ne $Watch.actor) { return }
    foreach ($x in $step.id,$step.ms,$fx.ms,$Sample.atMs) {
        if (($x -isnot [long] -and $x -isnot [int]) -or $x -le 0) { throw 'Missing footstep clock.' }
    }
    if ($fx.ms -lt $step.ms) { throw 'Future footstep.' }
    $when=[long]$Sample.atMs-($fx.ms-$step.ms)
    if ($when -lt $base.atMs) {return}
    $map=$Watch[$Side]
    $id=[long]$step.id
    if ($map.ContainsKey($id)) {
        if ($map[$id].ms -ne $step.ms) { throw 'Repeated stock footstep event.' }
        return
    }
    if ($step.left -isnot [bool] -or $step.landing -isnot [bool] -or !$step.ground) {
        throw 'Incomplete footstep identity.'
    }
    $map[$id]=@{ms=$step.ms;when=$when;ground=$step.ground;left=$step.left;landing=$step.landing}
}

function Measure-FieldStepDelay($Watch) {
    $times=[Collections.Generic.List[long]]::new()
    $first=$last=0L
    $worst=0
    foreach ($id in ($Watch.Host.Keys|Sort-Object)) {
        $source=$Watch.Host[$id]
        $heard=$Watch.Guest[$id]
        if (!$heard) {continue}
        if ($heard.ground -cne $source.ground -or $heard.left -ne $source.left -or
            $heard.landing -ne $source.landing -or $source.when -lt $last) {throw 'Mismatched footstep echo.'}
        if (!$first) {$first=$source.when}
        $last=$source.when
        $delay=$heard.when-$source.when
        if ($delay -lt -50) {throw 'Echo predates its source.'}
        $times.Add($delay)
        # Nine steps cover about two seconds at a sprint. A growing queue in
        # either leg is a failure even if the median for the whole trip is low.
        if ($times.Count -ge 9) {
            $median=($times.GetRange($times.Count-9,9)|Sort-Object)[4]
            $worst=[math]::Max([long]$worst,[long]$median)
        }
    }
    $n=$times.Count
    if ($n -lt 24 -or $last-$first -lt 5000 -or $n -lt .70*[math]::Max($Watch.Host.Count,$Watch.Guest.Count)) {
        throw "Too few matching footstep events ($n of $($Watch.Host.Count) / $($Watch.Guest.Count))."
    }
    $ms=$times|Sort-Object
    $p95=$ms[[int][math]::Ceiling(.95*$n)-1]
    if ($p95 -gt 250 -or $worst -gt 250) {
        throw "Footstep backlog, $n matched, p95 $p95 ms, worst 9-step median $worst ms."
    }
    [ordered]@{matched=$n;sent=$Watch.Host.Count;seen=$Watch.Guest.Count;spanMs=$last-$first;
        medianMs=$ms[[int][math]::Floor(.50*$n)];p95Ms=$p95;worstWindowMs=$worst;peakMs=$ms[-1]}
}
