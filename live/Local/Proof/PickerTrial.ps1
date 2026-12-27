#Requires -Version 7.2
# Read-only predicates for -Controls. Source Rescue.ps1 first for the shared
# point, distance and stock endpoint checks. Before and After are walker views.
function Test-PickerTarget($Actual,$Expected) {
    return ($Actual.truck -eq $Expected.truck -and $Actual.generation -eq $Expected.generation -and
        $Actual.socket -eq $Expected.socket -and $Actual.kind -ceq $Expected.kind -and
        $Actual.objectId -eq $Expected.objectId -and (Test-RescuePoint $Actual.end) -and
        (Test-RescuePoint $Expected.end) -and (Get-RescueDistance $Actual.end $Expected.end) -le .002)
}

function Test-PickerCandidate($View,$Target,[switch]$AllowNear) {
    $p=$View.picker
    $s=$p.selected
    if ($View.mode -cne 'Walking' -or !$s -or !$Target -or $p.awaiting -ne $false -or
        $s.truck -le 0 -or $s.generation -le 0 -or $s.index -lt 1 -or $s.index -gt 128 -or
        $s.owner -le 0 -or $s.range -le 0 -or ![double]::IsFinite($s.range) -or
        $s.truck -ne $Target.truck -or $s.index -ne $Target.socket -or $s.generation -ne $Target.generation -or
        !(Test-RescuePoint $p.hand) -or !(Test-RescuePoint $s.local) -or !(Test-RescuePoint $s.position) -or
        !(Test-RescuePoint $Target.end) -or !(($Target.kind -ceq 'Tree' -and $Target.objectId -eq 0) -or
        ($Target.kind -ceq 'Portable' -and $Target.objectId -gt 0))) { return $false }
    $from=Get-RescueDistance $s.position $Target.end
    $hand=Get-RescueDistance $p.hand $Target.end
    $matches=@($p.targets | Where-Object {
        (Test-RescuePoint $_.end) -and (Get-RescueDistance $_.end $Target.end) -le .2
    })
    $car=@($View.cars | Where-Object { $_.owner -eq $s.owner -and $_.id -eq $s.truck })
    return ($matches.Count -eq 1 -and (Test-PickerTarget $matches[0] $Target) -and
        $from -gt 0 -and $from -le $s.range+.001 -and ($AllowNear -or $hand -gt 1.5) -and
        [math]::Abs($matches[0].distance-$from) -lt .01 -and [math]::Abs($matches[0].handDistance-$hand) -lt .01 -and
        $car.Count -eq 1 -and $car[0].speed -le .5 -and $car[0].cable.generation -eq $s.generation -and
        $car[0].cable.attached -eq $false -and $car[0].stock.cable.attached -eq $false)
}

function Test-PickerIdle($Before,$After) {
    if (!$Before.picker -or !$After.picker -or $Before.mode -cne 'Walking' -or $After.mode -cne 'Walking' -or
        $After.run -cne $Before.run -or $After.pid -ne $Before.pid -or $After.me -ne $Before.me -or
        $After.atMs -le $Before.atMs -or $After.picker.requests -ne $Before.picker.requests -or
        $After.picker.awaiting -ne $false -or $After.picker.selected -or
        $After.picker.carrying -ne $Before.picker.carrying -or
        $After.tools.charges -ne $Before.tools.charges -or $After.tools.placements -ne $Before.tools.placements -or
        $After.cars.Count -ne 2 -or $Before.cars.Count -ne 2) { return $false }
    foreach ($car in $Before.cars) {
        $next=@($After.cars | Where-Object { $_.owner -eq $car.owner -and $_.id -eq $car.id })
        if ($next.Count -ne 1 -or $next[0].cable.generation -ne $car.cable.generation -or
            $next[0].cable.id -ne $car.cable.id -or $next[0].cable.attached -ne $car.cable.attached -or
            $next[0].stock.cable.attached -ne $car.stock.cable.attached) { return $false }
    }
    return $true
}

function Test-PickerAttached($Pair,[ValidateSet('Host','Guest')]$Walker,$Before,$Target,[switch]$AllowNear) {
    $view=$Pair[$Walker]
    if (!(Test-PickerCandidate $Before $Target -AllowNear:$AllowNear) -or $view.mode -cne 'Walking' -or
        $view.me -ne $Before.me -or $view.pid -ne $Before.pid -or $view.atMs -le $Before.atMs -or
        $view.picker.requests -ne $Before.picker.requests+1 -or $view.picker.awaiting -ne $false -or
        $view.picker.selected -or $view.picker.carrying -or !(Test-PickerTarget $view.picker.last $Target) -or
        $view.tools.charges -ne $Before.tools.charges -or $view.tools.placements -ne $Before.tools.placements) {
        return $false
    }
    $s=$Before.picker.selected
    $plan=@{truck=$s.truck;owner=$s.owner;generation=$s.generation;local=$s.local;end=$Target.end;anchor=$Target.objectId}
    if ($plan.anchor) {
        $placed=@($Before.cars | Where-Object { $_.stock.portable.id -eq $plan.anchor })
        if ($placed.Count -ne 1 -or !(Test-RescuePoint $placed[0].stock.portable.position)) { return $false }
        $plan.basePoint=$placed[0].stock.portable.position
    }
    $id=0
    foreach ($role in 'Host','Guest') {
        $sample=$Pair[$role]
        $car=Get-RescueCar $sample $plan
        if (!$sample.crew -or $sample.run -cne $Before.run -or $sample.server -ne ($role -eq 'Host') -or
            !$car -or $car.local -ne ($sample.me -eq $s.owner) -or $car.cable.generation -ne $s.generation -or
            $car.cable.id -le 0 -or ($id -and $id -ne $car.cable.id) -or $car.cable.attached -ne $true -or
            !(Test-StockAttachment $car.stock.cable $plan)) { return $false }
        $id=$car.cable.id
        $others=@($sample.cars | Where-Object id -ne $s.truck)
        if ($others.Count -ne 1 -or $others[0].stock.cable.attached -ne $false -or
            $others[0].cable.attached -ne $false) { return $false }
    }
    return $true
}
