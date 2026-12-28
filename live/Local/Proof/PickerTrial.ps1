#Requires -Version 7.2
# Source StockReference.ps1 first. Read an explicitly closed, seated stock
# observation. Expose actions seen, never infer success of unexercised items.
function Read-StockWheel([Parameter(Mandatory)][string]$Dir) {
    if (!(Test-Path -LiteralPath "$Dir/stop" -PathType Leaf) -or
        !(Test-Path -LiteralPath "$Dir/after.json" -PathType Leaf)) { throw 'Stock run is not closed.' }
    $after=Get-Content -LiteralPath "$Dir/after.json" -Raw|ConvertFrom-Json -AsHashtable
    if ($after.armed -isnot [bool] -or $after.armed -or
        (Get-Content -LiteralPath "$Dir/mode.txt" -Raw).Trim() -cnotin 'Stock','StockTools','StockGround') {
        throw 'Use a disarmed, supervised stock run.'
    }
    $r=Get-Content -LiteralPath "$Dir/Host.stock.json" -Raw|ConvertFrom-Json -AsHashtable
    if ($r.run -cne (Split-Path -Leaf $Dir) -or $r.mode -cne 'Single' -or $r.area -cne 'R1A1_Valley' -or
        $r.truck -le 0 -or $r.owner -le 0 -or $r.pid -le 0 -or $r.firstTick -ge $r.tick -or
        $r.completeTrace -isnot [bool] -or !$r.completeTrace -or $r.issue -or
        $r.gameplayDisabled -isnot [bool] -or !$r.gameplayDisabled) { throw 'Missing seated stock reference.' }
    $events=@(Read-EquipmentTrace "$Dir/Host.stock.ndjson" $r)
    $rows=@($events|Where-Object action -CEQ 'stock wheel')
    $closing=@($rows|Where-Object { $_.data.phase -ceq 'closing' })
    $maps=@($events|Where-Object { $_.action -ceq 'radial maps' -and $_.data.phase -ceq 'before action' -and
        $_.data.open -and $_.data.held -and $_.data.active -and $_.data.bound })
    if (!$rows.Count -or !$closing.Count -or !$maps.Count -or $events[-1].action -cne 'finished' -or
        $events[-1].data.issue -or $events[-1].tick -ne $r.tick) { throw 'No complete stock wheel observation.' }
    foreach ($row in $rows) {
        $d=$row.data
        if ($d.error -or $d.phase -cnotin 'open','select','closing','closed') { throw 'Incomplete stock wheel event.' }
        if ($d.phase -cne 'closing') { continue }
        if ($d.execute -isnot [bool] -or $d.execute -or !$d.open -or $d.items.Count -ne 8 -or
            (($d.items.action|Sort-Object) -join ',') -cne 'Camera,Compendium,Ignition,Map,Music,Photo,Tools,Winch') {
            throw 'Stock order, close intent or menu state is unresolved.'
        }
    }
    [pscustomobject]@{
        opened=@($rows|Where-Object { $_.data.phase -ceq 'open' }).Count
        closed=@($rows|Where-Object { $_.data.phase -ceq 'closed' -and !$_.data.open }).Count
        performed=@($events|Where-Object action -CIn 'PerformWinchAction','PerformToolsMenuAction' |
            ForEach-Object { $_.action })
        transitions=@($rows|ForEach-Object { [pscustomobject]@{atMs=$_.atMs; data=$_.data} })
    }
}

function Test-NavigationInset($View) {
    $map=$View.navigation.inset
    if (!$map -or $map.error -or $map.truck -ne $View.current -or $map.generation -ne $View.view.generation) {
        return $false
    }
    foreach ($flag in 'texture','fog','inFrame') {
        if ($map.$flag -isnot [bool] -or !$map.$flag) { return $false }
    }
    foreach ($key in 'x','y','size','errorM','errorUv','aligned','crop','paints','ageMs') {
        $v=$map.$key
        if (($v -isnot [double] -and $v -isnot [long] -and $v -isnot [int]) -or
            ![double]::IsFinite($v) -or $v -lt 0) { return $false }
    }
    return ($map.size -in .125,.25,.5,1 -and $map.x+$map.size -le 1.000001 -and
        $map.y+$map.size -le 1.000001 -and $map.errorM -le .15 -and $map.errorUv -le .0002 -and
        $map.aligned -ge .999 -and $map.aligned -le 1.000001 -and $map.crop -le .00001 -and
        $map.paints -isnot [double] -and $map.paints -ge 2 -and $map.ageMs -le 300)
}

function Test-NavigationPair($Pair,[string]$Walker,[string]$Driver,[bool]$Open,$Initial) {
    if ($Walker -eq $Driver -or !(Test-FieldParked $Pair) -or
        !(Test-ControlMount $Pair[$Walker] Riding $true) -or !(Test-ControlMount $Pair[$Driver] Driving $true) -or
        $Pair[$Walker].current -ne $Pair[$Driver].current -or
        $Pair[$Walker].view.generation -ne $Pair[$Driver].view.generation) { return $false }
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role]
        $nav=$v.navigation
        if ($v.state -cne 'StateGame' -or $v.crew -ne $true -or !$nav -or $nav.error -or
            $nav.open -isnot [bool] -or $nav.open -ne ($Open -and $role -eq $Walker) -or
            $nav.modal -isnot [bool] -or $nav.modal -or $nav.stage -cne 'Closed' -or
            !$nav.wheel -or $nav.wheel.fault -or !$nav.top -or
            ($role -eq $Walker -and ($nav.orbit -isnot [bool] -or !$nav.orbit)) -or
            ($role -eq $Driver -and ($nav.driving -isnot [bool] -or !$nav.driving))) { return $false }
        if ($nav.open) {
            if (!(Test-NavigationInset $v)) { return $false }
        } elseif ($nav.inset) { return $false }
        if (!$Initial) { continue }
        $a=$Initial[$role]
        if ($v.run -cne $a.run -or $v.pid -ne $a.pid -or $v.me -ne $a.me -or $v.tick -le $a.tick -or
            $v.samples -le $a.samples -or $v.atMs -le $a.atMs -or $v.current -ne $a.current -or
            $v.view.generation -ne $a.view.generation -or $nav.top -cne $a.navigation.top -or
            !(Test-FieldStill $Initial $Pair $a.me)) { return $false }
        $w=$nav.wheel
        $delta=[int]($role -eq $Walker)
        if ($w.opened -ne $a.navigation.wheel.opened+$delta -or
            $w.closed -ne $a.navigation.wheel.closed+$delta) { return $false }
        if ($role -ne $Walker) { continue }
        if ($w.mode -cne 'Riding' -or $w.frames -lt 1 -or $w.native -ne $w.frames -or
            $w.neutral -isnot [bool] -or !$w.neutral -or $w.selected -cne 'Neutral' -or
            $w.restored -isnot [bool] -or !$w.restored -or
            (($w.order|Sort-Object) -join ',') -cne 'Camera,Compendium,Ignition,Map,Music,Photo,Tools,Winch' -or
            'Camera' -cnotin $w.enabled -or 'Map' -cnotin $w.enabled -or
            'Winch' -cin $w.enabled -or 'Tools' -cin $w.enabled -or 'Ignition' -cin $w.enabled) { return $false }
    }
    return $true
}

# Opt-in supervised Controls after both hood views are confirmed. A parked
# check cannot establish moving alignment, zoom, or waypoint placement.
function Invoke-NavigationTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -eq $Driver -or !(Test-Path -LiteralPath "$Dir/live" -PathType Leaf) -or
        !(Test-Path -LiteralPath "$Dir/watch" -PathType Leaf) -or (Test-Path -LiteralPath "$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') {
        throw 'Passenger navigation requires an active supervised Controls pair.'
    }
    $before=Wait-FieldFact $Dir 'parked occupants and closed maps' {param($s)
        Test-NavigationPair $s $Walker $Driver $false $null
    }
    Save-RescueCheckpoint $Dir 'map-before' $before
    Send-FieldAction $Dir $Walker menu
    $neutral=Wait-FieldFact $Dir 'neutral Q and restored stock canvas on passenger only' {param($s)
        Test-NavigationPair $s $Walker $Driver $false $before
    }
    Save-RescueCheckpoint $Dir 'map-neutral' $neutral
    Send-FieldAction $Dir $Walker map
    $open=Wait-FieldFact $Dir 'drawn local inset agrees with stock position, heading and fog' {param($s)
        $s[$Walker].atMs -ge $neutral[$Walker].atMs+300 -and (Test-NavigationPair $s $Walker $Driver $true $before)
    }
    Save-RescueCheckpoint $Dir 'map-visible' $open
    Request-FieldPortrait $Dir $Walker PassengerMap
    $shown=Wait-FieldFact $Dir 'new paired samples and continued repaints' {param($s)
        $s[$Walker].atMs -ge $open[$Walker].atMs+450 -and $s[$Driver].atMs -gt $open[$Driver].atMs -and
            (Test-NavigationPair $s $Walker $Driver $true $before) -and
            $s[$Walker].navigation.inset.paints -gt $open[$Walker].navigation.inset.paints
    }
    $zoom='UNRUN'
    if ([IO.File]::Exists("$Dir/zoom-map")) {
        . "$PSScriptRoot/MapZoomTrial.ps1"
        $zoom=Invoke-MapZoomTrial $Dir $Walker $Driver $shown
    }
    Send-FieldAction $Dir $Walker map
    $closed=Wait-FieldFact $Dir 'passenger map closed, camera and input retained' {param($s)
        $s[$Walker].atMs -gt $shown[$Walker].atMs -and $s[$Driver].atMs -gt $shown[$Driver].atMs -and
            (Test-NavigationPair $s $Walker $Driver $false $before)
    }
    Save-RescueCheckpoint $Dir 'map-after' $closed
    $data=$shown[$Walker].navigation
    return [ordered]@{status='PASS'; passenger=$Walker; driver=$Driver; truck=$shown[$Walker].current
        generation=$shown[$Walker].view.generation; neutralFrames=$data.wheel.native; order=$data.wheel.order
        paints=$data.inset.paints; aligned=$data.inset.aligned; errorM=$data.inset.errorM
        crop=$data.inset.crop; fog=$data.inset.fog; closed=$true; moving='UNRUN'; zoom=$zoom}
}

# Separate from the initial parked map proof. The second M-open stays active
# for one finite ordinary driver pulse. Neither camera nor game map is set.
function Measure-MapDrive($Rows,$Start,$Finish,[string]$Role,[string]$Driver) {
    $passenger=$Role -cne $Driver
    $a=$Start[$Role]
    $b=$Finish[$Role]
    $route=$a.navigation
    $origin=@($a.cars|Where-Object id -eq $a.current)
    $park=@($a.cars|Where-Object id -ne $a.current)
    if ($origin.Count -ne 1 -or $park.Count -ne 1 -or $Rows.Count -lt 5 -or
        $Rows[0].atMs -ne $a.atMs -or $Rows[-1].atMs -ne $b.atMs -or $a.tick -ge $b.tick) {
        throw 'Missing map drive interval.'
    }
    $mode=if ($passenger) {'Riding'} else {'Driving'}
    $previous=$previousCar=$null
    $advance=$inputFrames=$repaints=$confirmed=0
    $gas=$false
    $presses=0
    $lastPaint=-1
    $errorM=$crop=0.0
    $alignment=1.0
    $shift=0.0
    foreach ($v in $Rows) {
        $n=$v.navigation
        $truck=@($v.cars|Where-Object id -eq $a.current)
        $other=@($v.cars|Where-Object id -eq $park[0].id)
        if ($v.run -cne $a.run -or $v.pid -ne $a.pid -or $v.me -ne $a.me -or $v.current -ne $a.current -or
            !$v.both -or !$v.crew -or $v.current -ne $Start[$Driver].current -or $v.view.generation -ne $Start[$Driver].view.generation -or
            $v.state -cne 'StateGame' -or $v.paused -ne $false -or $v.view.generation -ne $a.view.generation -or
            !(Test-ControlMount $v $mode $true) -or $v.cars.Count -ne 2 -or $truck.Count -ne 1 -or $other.Count -ne 1 -or
            $truck[0].owner -ne $Start[$Driver].me -or $truck[0].local -ne (!$passenger) -or
            $other[0].owner -ne $park[0].owner -or (Get-FieldDistanceM $park[0] $other[0]) -gt .25 -or
            $n.error -or $n.top -cne $route.top -or $n.stage -cne 'Closed' -or $n.modal -isnot [bool] -or $n.modal -or
            $n.open -isnot [bool] -or $n.open -ne $passenger -or $n.requests -ne $route.requests -or
            $n.wheel.fault -or $n.wheel.opened -ne $route.wheel.opened -or $n.wheel.closed -ne $route.wheel.closed -or
            ($previous -and ($v.atMs -le $previous.atMs -or $v.atMs-$previous.atMs -gt 300 -or $v.tick -lt $previous.tick))) {
            throw "The $Role map, occupants, scene or observation stream changed while driving."
        }
        $car=$truck[0]
        if (!(Test-RescuePoint $car) -or !(Test-RescuePoint $other[0])) { throw 'Missing vehicle position.' }
        if (($car.throttle -isnot [long] -and $car.throttle -isnot [int] -and $car.throttle -isnot [double]) -or
            ![double]::IsFinite($car.throttle) -or [math]::Abs($car.throttle) -gt 1.001) {throw 'Missing confirmed input sample.'}
        if ($car.throttle -gt .2) {$confirmed++}
        $moving=$previousCar -and $v.tick -gt $previous.tick -and (Get-FieldDistanceM $previousCar $car) -gt .05
        if ($moving) { $advance++ }
        if ($passenger) {
            $map=$n.inset
            foreach ($key in 'u','v','span') {
                $value=$map.$key
                if (($value -isnot [double] -and $value -isnot [long] -and $value -isnot [int]) -or
                    ![double]::IsFinite($value)) { throw 'Missing stock map coordinates.' }
            }
            if ($n.orbit -isnot [bool] -or !$n.orbit -or !(Test-NavigationInset $v) -or
                $map.size -ne $route.inset.size -or $map.source -cne $route.inset.source -or $map.paints -lt $lastPaint -or
                $map.source -cnotin 'native-grid','native-view' -or $map.span -ne $route.inset.span -or $map.span -le 0 -or
                $map.u -lt $map.x -or $map.u -gt $map.x+$map.size -or
                $map.v -lt $map.y -or $map.v -gt $map.y+$map.size) { throw 'Missing or displaced moving map.' }
            if ($moving -and $map.paints -gt $lastPaint) { $repaints++ }
            $lastPaint=$map.paints
            $errorM=[math]::Max($errorM,[double]$map.errorM)
            $crop=[math]::Max($crop,[double]$map.crop)
            $alignment=[math]::Min($alignment,[double]$map.aligned)
            $dx=$map.u-$route.inset.u; $dy=$map.v-$route.inset.v
            $shift=[math]::Sqrt($dx*$dx+$dy*$dy)*$map.span
        } else {
            if ($n.driving -isnot [bool] -or !$n.driving -or $n.inset) { throw 'Driver lost independent controls.' }
            $power=$n.frameThrottle
            if ($n.throttlePressed -isnot [bool] -or
                ($power -isnot [long] -and $power -isnot [int] -and $power -isnot [double]) -or
                ![double]::IsFinite($power) -or $power -lt 0 -or $power -gt 1.001) {
                throw 'Missing local driver action or consumed input.'
            }
            if ($n.throttlePressed -and !$gas) {$presses++}
            $gas=$n.throttlePressed
            if ($gas -and $power -gt .2 -and $previous -and $v.tick -gt $previous.tick) {$inputFrames++}
            if ((!$previous -or $v.atMs -eq $b.atMs) -and ($gas -or $power -gt .01)) {throw 'Driver throttle was not released.'}
        }
        $previous=$v
        $previousCar=$car
    }
    $travel=Get-FieldDistanceM $origin[0] $previousCar
    if ($advance -lt 3 -or $travel -lt 2 -or (!$passenger -and ($inputFrames -lt 2 -or $presses -ne 1)) -or
        ($passenger -and ($repaints -lt 3 -or $shift -lt 2 -or [math]::Abs($travel-$shift) -gt .30))) {
        throw "Missing independent $Role input, travel or map tracking."
    }
    if (!$passenger) { return [ordered]@{frames=$Rows.Count;metres=$travel;throttle=$inputFrames
        presses=$presses;released=$true;lastConfirmed=$confirmed} }
    return [ordered]@{frames=$Rows.Count;metres=$travel;mapM=$shift;movingRepaints=$repaints;lastConfirmed=$confirmed
        inverseErrorM=$errorM;crop=$crop;minAlignment=$alignment}
}

function Invoke-MapDriveTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -eq $Driver -or ![IO.File]::Exists("$Dir/map-drive") -or ![IO.File]::Exists("$Dir/live") -or
        ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/map-drive").Trim() -cne $Driver -or ![IO.File]::Exists("$Dir/map-after.json")) {
        throw 'Moving map needs a parked map proof and an explicit supervised driver.'
    }
    . "$PSScriptRoot/TowTrial.ps1"
    $park=Get-Content -LiteralPath "$Dir/map-after.json" -Raw|ConvertFrom-Json -AsHashtable -Depth 15
    $ready=Wait-FieldFact $Dir 'same parked pair after M closed' {param($s)
        if (!(Test-NavigationPair $s $Walker $Driver $false $null)) { return $false }
        foreach ($side in $Walker,$Driver) {
            if ($s[$side].run -cne $park[$side].run -or $s[$side].pid -ne $park[$side].pid -or
                $s[$side].me -ne $park[$side].me -or $s[$side].current -ne $park[$side].current -or
                $s[$side].view.generation -ne $park[$side].view.generation -or
                !(Test-FieldStill $park $s $s[$side].me)) { return $false }
        }
        return $true
    }
    Send-FieldAction $Dir $Walker map
    $start=Wait-FieldFact $Dir 'second verified passenger map opening' {param($s)
        (Test-NavigationPair $s $Walker $Driver $true $null) -and
            $s[$Walker].navigation.requests -eq $ready[$Walker].navigation.requests+1
    }
    foreach ($role in $Driver,$Walker) {
        if ($start[$role].run -cne $ready[$role].run -or $start[$role].pid -ne $ready[$role].pid -or
            $start[$role].me -ne $ready[$role].me -or $start[$role].current -ne $ready[$role].current -or
            $start[$role].view.generation -ne $ready[$role].view.generation -or
            !(Test-FieldStill $ready $start $start[$role].me)) { throw 'Map open changed the pair.' }
    }
    Save-RescueCheckpoint $Dir 'map-drive-open' $start
    $drive=Invoke-FieldDrive $Dir $Driver
    $stop=Wait-FieldFact $Dir 'same seated pair, active map and parked again' {param($s)
        (Test-NavigationPair $s $Walker $Driver $true $null) -and
            $s[$Walker].navigation.inset.paints -gt $start[$Walker].navigation.inset.paints
    }
    Save-RescueCheckpoint $Dir 'map-drive-stopped' $stop
    Send-FieldAction $Dir $Walker map
    $closed=Wait-FieldFact $Dir 'moving map closed after stop' {param($s)
        (Test-NavigationPair $s $Walker $Driver $false $null) -and
            $s[$Walker].navigation.requests -eq $start[$Walker].navigation.requests+1
    }
    $report=[ordered]@{status='PASS';driver=$Driver;passenger=$Walker;truck=$start[$Driver].current
        generation=$start[$Driver].view.generation;maxGapM=$drive.maxGapM;zoom='UNRUN'}
    foreach ($role in $Driver,$Walker) {
        if ($closed[$role].run -cne $start[$role].run -or $closed[$role].pid -ne $start[$role].pid -or
            $closed[$role].current -ne $start[$role].current -or $closed[$role].view.generation -ne $start[$role].view.generation -or
            !(Test-FieldStill $stop $closed $start[$role].me)) { throw 'Map close changed the pair.' }
        $rows=@(Read-TowTrace $Dir $role $start[$role] $stop[$role])
        $report[$role]=Measure-MapDrive $rows $start $stop $role $Driver
    }
    Save-RescueCheckpoint $Dir 'map-drive-done' $report
    return $report
}

# -Controls helpers. Also source Exercise.ps1 and Rescue.ps1.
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

# -Controls only. The user of Tools owns the item, even when the chosen
# cable is on the other player's truck. Require both registries and exactly
# one item in the disposable cabin loadout before attempting a placement.
function Test-PickerEquipment($Pair,$Plan,[bool]$Spent) {
    $view=$Pair[$Plan.walker]
    $inventory=$view.inventory
    $tool=$view.tools
    $count=[int]$Spent
    if ($view.mode -cne 'Walking' -or $view.me -ne $Plan.people[$Plan.walker] -or
        $inventory.item -ne $Plan.item -or $inventory.available -ne 1-$count -or $inventory.equipped -ne 1 -or
        $tool.charges -ne $count -or $tool.placements -ne $count -or !(Test-FieldParked $Pair)) { return $false }
    foreach ($side in 'Host','Guest') {
        $sample=$Pair[$side]
        if ($sample.run -cne $Plan.run -or $sample.pid -ne $Plan.pids[$side] -or
            ($side -ne $Plan.walker -and ($sample.tools.charges -ne $Plan.peerCharges -or
                $sample.tools.placements -ne $Plan.peerPlacements))) { return $false }
        $entry=Get-AnchorRegistry $sample $Plan
        if (!$entry -or (!$Spent -and $entry.id -ne 0) -or ($Spent -and
            ($entry.id -le 0 -or ($Plan.anchor -and $entry.id -ne $Plan.anchor) -or
            !(Test-RescuePoint $entry.position) -or !(Test-RescuePoint $tool.placedAt) -or
            (Get-RescueDistance $entry.position $tool.placedAt) -gt .2))) { return $false }
    }
    return (!$Spent -or ($tool.chargedOwner -eq $view.me -and $tool.chargedItem -eq $Plan.item -and
        $tool.placedItem -eq $Plan.item -and (Get-RescueDistance $tool.placedAt $Plan.cursor) -le .2 -and
        (Get-AnchorRegistry $Pair.Host $Plan).id -eq (Get-AnchorRegistry $Pair.Guest $Plan).id))
}

function Get-PickerRearSurvey($Plan,$Start) {
    $view=$Start[$Plan.walker]
    $car=Get-RescueCar $view $Plan
    $source=@($view.cars | Where-Object local)
    $slots=@($view.picker.sockets | Where-Object {
        $_.truck -eq $Plan.truck -and $_.generation -eq $Plan.generation -and $_.owner -eq $Plan.owner -and
        [math]::Abs($_.local.x) -lt .5 -and $_.local.z -lt -1
    })
    if ($slots.Count -ne 1 -or $source.Count -ne 1 -or $source[0].id -ne $Plan.home -or
        $car.cable.generation -ne $Plan.generation -or !(Test-RescuePoint $car.stock.facing) -or
        $car.stock.facing.z -lt .9 -or $slots[0].range -le 0) { throw 'Missing rear Q placement geometry.' }
    $survey=@{}
    $survey[$Plan.walker]=@{truck=$Plan.home;position=$source[0]}
    $survey[$Plan.driver]=@{truck=$car.id;owner=$car.owner;position=$car;facing=$car.stock.facing
        sockets=$slots;range=$slots[0].range;cable=$car.stock.cable}
    return $survey
}

function Invoke-PickerEquipment([string]$Dir,$Plan,$Start) {
    $walker=$Plan.walker
    $Plan.item=$Start[$walker].inventory.item
    if ($Plan.item -le 0 -or !(Test-PickerEquipment $Start $Plan $false)) {
        throw 'Q Tools requires one equipped and available portable anchor and an empty personal registry.'
    }
    $survey=Get-PickerRearSurvey $Plan $Start
    Move-RearView $Dir $Plan $survey $Start
    foreach ($step in 'cancel','place','repeat') {
        $repeat=$step -eq 'repeat'
        Send-FieldAction $Dir $walker tools
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $tools=Wait-FieldFact $Dir 'Q Tools on the walking operator' { param($s)
            $v=$s[$walker]
            $v.atMs -gt $released+800 -and $v.state -ceq 'StateSelectTool' -and $v.tools.active -and
                $v.tools.screen -ceq 'Tools' -and (Test-PickerEquipment $s $Plan $repeat)
        } -ToolUser $walker
        Save-RescueCheckpoint $Dir "$($Plan.tag)-tools-$step" $tools
        if ($tools[$walker].selectable -ne (-not $repeat)) { throw 'The native Tools choice disagrees with stock.' }
        if (!$repeat) {
            Send-FieldAction $Dir $walker choose-anchor
            $preview=Wait-FieldFact $Dir 'the equipped item in a native preview' { param($s)
                $v=$s[$walker]
                $v.state -ceq 'StatePortableWinchAnchorPositioning' -and $v.tools.screen -ceq 'Anchor' -and
                    $v.tools.active -and $v.tools.item -eq $Plan.item -and $v.atMs -gt $tools[$walker].atMs+1200 -and
                    (Test-PickerEquipment $s $Plan $false)
            } -ToolUser $walker
            if ($step -eq 'place') {
                Save-RescueCheckpoint $Dir "$($Plan.tag)-preview-default" $preview
                $preview=Invoke-RearAim $Dir $Plan $survey -Picker
            }
            Save-RescueCheckpoint $Dir "$($Plan.tag)-preview-$step" $preview
        }
        if ($step -eq 'place') {
            $Plan.cursor=$preview[$walker].tools.cursor
            if (!(Test-RescuePoint $Plan.cursor)) { throw 'Stock preview has no placement hit.' }
            Send-FieldAction $Dir $walker use
        } else { Send-FieldAction $Dir $walker cancel-tools }
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $result=Wait-FieldFact $Dir "walking after portable $step with correct stock and registry" { param($s)
            $s[$walker].atMs -gt $released+900 -and !$s[$walker].tools.active -and
                (Test-PickerEquipment $s $Plan ($step -ne 'cancel'))
        }
        Save-RescueCheckpoint $Dir "$($Plan.tag)-$step" $result
        if ($step -eq 'place') {
            $entry=Get-AnchorRegistry $result.Host $Plan
            $Plan.anchor=$entry.id
            $Plan.basePoint=$entry.position
        }
    }
    return $result
}

function Wait-PickerPage([string]$Dir,$Plan,[string]$Stage) {
    $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    return Wait-FieldFact $Dir "Q picker $Stage" { param($s)
        $view=$s[$Plan.walker]
        $view.atMs -gt $released+125 -and $view.mode -ceq 'Walking' -and $view.run -ceq $Plan.run -and
            $view.pid -eq $Plan.pids[$Plan.walker] -and $view.picker.stage -ceq $Stage -and
            $view.picker.awaiting -eq $false -and $view.picker.requests -eq $Plan.requests -and
            !$view.picker.carrying -and (Test-FieldParked $s)
    }
}

function Get-PickerChoice($View,$Plan) {
    $p=$View.picker
    $chosen=$p.chosenPoint
    if (!$chosen -or $p.stage -cne 'Points' -or !(Test-RescuePoint $chosen.end) -or
        $p.selected.owner -ne $Plan.owner -or $p.selected.truck -ne $Plan.truck -or
        $p.selected.generation -ne $Plan.generation -or $p.selected.index -ne $Plan.socket) { return }
    $matching=@($p.targets | Where-Object {
        $_.kind -ceq $chosen.kind -and $_.objectId -eq $chosen.objectId -and $_.objectId -eq $Plan.anchor -and
        (!$Plan.standing -or ($_.kind -ceq 'Tree' -and $_.stump -is [bool] -and !$_.stump)) -and
        (!$Plan.Contains('repeatAt') -or (Test-PickerTarget $_ $Plan.repeatAt)) -and
        (Get-RescueDistance $_.end $chosen.end) -le .002 -and (Test-PickerCandidate $View $_)
    })
    if ($matching.Count -eq 1) { return $matching[0] }
}

# Drive the actual chooser with Q, Tab and E. Never call SelectSocket or
# SelectTarget from the exercise. Cycle at most once over the displayed choices.
function Select-PickerPoint([string]$Dir,$Plan) {
    $walker=$Plan.walker
    Send-FieldAction $Dir $walker winch-menu
    $page=Wait-PickerPage $Dir $Plan Sockets
    $limit=$page[$walker].picker.sockets.Count
    for ($i=0;$i -le $limit;$i++) {
        $current=$page[$walker].picker.chosenSocket
        if ($current.truck -eq $Plan.truck -and $current.generation -eq $Plan.generation -and
            $current.index -eq $Plan.socket) { break }
        if ($i -eq $limit) { throw 'Q never highlighted the selected truck and socket.' }
        Send-FieldAction $Dir $walker next
        $page=Wait-PickerPage $Dir $Plan Sockets
    }
    Save-RescueCheckpoint $Dir "$($Plan.tag)-socket" $page
    Send-FieldAction $Dir $walker use
    $page=Wait-PickerPage $Dir $Plan Points
    $limit=$page[$walker].picker.targets.Count
    for ($i=0;$i -le $limit;$i++) {
        $view=$page[$walker]
        $target=Get-PickerChoice $view $Plan
        if ($target) { return $page }
        if ($i -eq $limit -or !@($view.picker.targets | Where-Object {
            $_.objectId -eq $Plan.anchor -and (!$Plan.Contains('repeatAt') -or (Test-PickerTarget $_ $Plan.repeatAt)) -and
                (!$Plan.standing -or
                ($_.kind -ceq 'Tree' -and $_.stump -is [bool] -and !$_.stump)) -and (Test-PickerCandidate $view $_)
        }).Count) { throw 'No unambiguous eligible point beyond hand reach for this socket.' }
        Send-FieldAction $Dir $walker next
        $page=Wait-PickerPage $Dir $Plan Points
    }
}

function Read-PickerActions([string]$Dir,$Plan,[string]$Role,$Start,$Finish) {
    $path="$Dir/$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB) { throw 'Unexpectedly long picker trace.' }
    $first=$Start[$Role].atMs
    $last=$Finish[$Role].atMs
    $truck=($Start[$Role].cars | Where-Object local).id
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if ($line.Contains('"action":"field"') -or $line -notmatch '^\{[^{}]*"atMs":(\d+)') { continue }
        if ([long]$Matches[1] -lt $first -or [long]$Matches[1] -gt $last) { continue }
        $row=$line | ConvertFrom-Json -AsHashtable -Depth 12
        if ($row.run -cne $Plan.run -or $row.pid -ne $Plan.pids[$Role] -or
            $row.owner -ne $Plan.people[$Role] -or $row.truck -ne $truck -or
            $row.action -cin 'observer fault','error','unavailable','PerformWinchAction','RequestWinchPointSelection') {
            throw "Unexpected stock UI or trace identity on $Role."
        }
        $row
    }
}

function Assert-PickerActions($Events,$Plan,[string]$Role,[switch]$Carried) {
    $decisions=@($Events | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'Clip' })
    $issued=@($Events | Where-Object action -CEQ 'AttachToAnchorPoint')
    $portable=$Plan.anchor -gt 0
    if ($Carried) {
        $takes=@($Events | Where-Object { $_.action -ceq 'decision' -and $_.data.action -ceq 'TakeHook' })
        # Check for both decisions before comparing their sequence numbers.
        if (!$portable -or !$Plan.directUse) { throw "E pickup on $Role failed the direct portable route check." }
        if (!$takes.Count) { throw "E pickup on $Role has no take decision." }
        if ($takes.Count -gt 1) { throw "E pickup on $Role has duplicate take decisions." }
        if (!$decisions.Count) { throw "E pickup on $Role has no clip decision." }
        if ($decisions.Count -gt 1) { throw "E pickup on $Role has duplicate clip decisions." }
        $take=$takes[0].data
        if ($take.Accepted -ne $true) { throw "E pickup on $Role was not accepted." }
        if ($take.Sequence -le 0 -or $take.Sequence -ge $decisions[0].data.Sequence) {
            throw "E pickup on $Role must precede the clip."
        }
        if ($take.Ref -ne 0) { throw "E pickup on $Role has a manual selection reference." }
        if ($take.Sender -ne $Plan.people[$Plan.walker]) { throw "E pickup on $Role has the wrong walker." }
        if ($take.truck -ne $Plan.truck -or $take.generation -ne $Plan.generation) {
            throw "E pickup on $Role has the wrong source truck or generation."
        }
        if ($take.socket -ne $Plan.socket) { throw "E pickup on $Role has the wrong socket." }
        if ($take.kind -cne 'None' -or $take.ObjectId -ne 0) { throw "E pickup on $Role has a destination." }
        if (!(Test-RescuePoint $take.end)) { throw "E pickup on $Role has no valid endpoint." }
        if ((Get-RescueDistance $take.end $Plan.origin) -gt .2) { throw "E pickup on $Role missed the source point." }
    }
    $decision=$decisions[0].data
    $kind=if ($portable) { 'Portable' } else { 'Tree' }
    if ($decisions.Count -ne 1 -or $decision.Accepted -ne $true -or $decision.Sender -ne $Plan.people[$Plan.walker] -or
        $decision.Sequence -le 0 -or $decision.Ref -ne [int](!$Carried) -or $decision.Cable -ne 0 -or
        $decision.truck -ne $Plan.truck -or $decision.generation -ne $Plan.generation -or
        $decision.socket -ne $Plan.socket -or $decision.kind -cne $kind -or $decision.ObjectId -ne $Plan.anchor -or
        (Get-RescueDistance $decision.end $Plan.end) -gt .002 -or $issued.Count -ne [int]($Role -eq $Plan.driver)) {
        throw "Missing, duplicate or mismatched clip action on $Role."
    }
    if ($issued.Count) {
        $call=$issued[0].data
        if ($call.target.moving -ne $portable -or $call.target.collider -ne $portable -or
            (Get-RescueDistance $call.local $Plan.local) -gt .2 -or
            (Get-RescueDistance $call.target.end $Plan.end) -gt .2) { throw 'Native attachment changed endpoints.' }
    }
    if ($portable -and $Role -eq $Plan.walker) {
        Assert-PortableActions $Events $Plan.people[$Role] $Plan.item $Plan.basePoint
    } elseif (@($Events | Where-Object action -CIn 'PerformToolsMenuAction','PerformObjectPlacement','AskForItemConsumption').Count) {
        throw "Unexpected equipment action on $Role."
    }
    return $decision.Sequence
}

function Test-PickerHold($Pair,$Plan,$Before,$Target) {
    if (!(Test-PickerAttached $Pair $Plan.walker $Before $Target) -or !(Test-FieldParked $Pair)) { return $false }
    foreach ($side in 'Host','Guest') {
        $car=Get-RescueCar $Pair[$side] $Plan
        if (!(Test-CableReading $car $Plan) -or ($Plan.anchor -and !(Test-AnchorRegistry $Pair[$side] $Plan)) -or
            $car.operation.id -ne 0 -or $car.throttle -ne 0 -or
            $car.stock.cable.motion -cne 'Still' -or $car.stock.pull -ne $false -or
            $car.stock.extend -ne $false -or $car.stock.release -ne $false -or
            [math]::Abs($car.cable.length-$car.stock.cable.length) -gt .05) { return $false }
    }
    $hostCar=Get-RescueCar $Pair.Host $Plan
    $guestCar=Get-RescueCar $Pair.Guest $Plan
    return ((Get-RescueDistance $hostCar $guestCar) -le .2 -and
        [math]::Abs($hostCar.stock.cable.length-$guestCar.stock.cable.length) -le .05)
}

function Test-PickerDetached($Pair,$Plan) {
    if (!(Test-FieldParked $Pair) -or !$Pair[$Plan.driver].rig['rig-detach'] -or
        $Pair[$Plan.walker].picker.requests -ne $Plan.requests+1) { return $false }
    foreach ($side in 'Host','Guest') {
        if (!(Test-ReleasedCar (Get-RescueCar $Pair[$side] $Plan) $Plan)) { return $false }
    }
    return $true
}

# Reuse the loaded-rescue evidence reader and physics thresholds. Its original
# carry and remote-only prerequisites do not apply to a manual or own-truck clip.
function Invoke-PickerStroke([string]$Dir,$Plan,$Before,$Target) {
    $walker=$Plan.walker
    $driver=$Plan.driver
    $control=Wait-FieldFact $Dir 'Q cable stationary' { param($s) Test-PickerHold $s $Plan $Before $Target }
    $prior=Wait-FieldFact $Dir 'Q cable at rest before R' { param($s)
        $s.Host.atMs -gt $control.Host.atMs+1250 -and (Test-PickerHold $s $Plan $Before $Target)
    }
    $drift=0.0
    foreach ($side in 'Host','Guest') {
        $rows=@(Read-LoadInterval $Dir $Plan $side $control $prior)
        foreach ($row in $rows) {
            if ($row.operation.id -ne 0 -or $row.stock.cable.motion -cne 'Still' -or
                [math]::Abs($row.stock.cable.length-$rows[0].stock.cable.length) -gt .02) { throw 'Motion before R.' }
            $drift=[math]::Max($drift,(Get-RescueDistance $row $rows[0]))
        }
    }
    if ($drift -gt .05) { throw 'Parked truck drift exceeded 5 cm.' }
    $result=[ordered]@{controlDriftM=$drift}
    $parked=($prior.Host.cars | Where-Object id -ne $Plan.truck).owner
    foreach ($step in 'reel','pay') {
        $direction=if ($step -eq 'reel') { 'Pulling' } else { 'Extending' }
        $marker=if ($step -eq 'reel') { 'rig-reel-in' } else { 'rig-pay-out' }
        Send-FieldAction $Dir $walker $step
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $after=Wait-FieldFact $Dir "$step followed by neutral" { param($s)
            $s.Host.atMs -gt $released+900 -and $s.Guest.atMs -gt $released+900 -and
                $s[$driver].rig[$marker] -and ($driver -eq $walker -or $s[$driver].rig['rig-remote-control']) -and
                $s[$driver].rig['rig-stop'] -and (Test-PickerHold $s $Plan $Before $Target)
        } 12
        Save-RescueCheckpoint $Dir "$($Plan.tag)-$step" $after
        $server=@(Read-LoadInterval $Dir $Plan Host $prior $after)
        $guest=@(Read-LoadInterval $Dir $Plan Guest $prior $after)
        $ownerSamples=if ($driver -eq 'Guest') { $guest }
        $result[$step]=Measure-LoadedStroke $server $Plan $direction $drift $ownerSamples
        $ids=@($guest | Where-Object { $_.operation.id -gt 0 } | ForEach-Object { $_.operation.id } | Sort-Object -Unique)
        if ($ids.Count -ne 1 -or $ids[0] -ne $result[$step].operation -or
            [math]::Abs($result[$step].toM-$guest[-1].stock.cable.length) -gt .05 -or
            !(Test-FieldStill $prior $after $parked)) { throw 'Operation, length or idle truck changed.' }
        $prior=$after
    }
    if ($result.reel.operation -eq $result.pay.operation) { throw 'R and T reused one operation.' }
    if ($driver -eq 'Guest' -and $walker -eq 'Guest' -and $result.pay.stopSequence -le $result.reel.stopSequence) {
        throw 'T did not retire after R.'
    }
    # Exercise the same unmodified X key that a walking player uses.
    Send-FieldAction $Dir $walker drop
    $firstOff=Wait-FieldFact $Dir 'Q cable release' { param($s) Test-PickerDetached $s $Plan }
    $clear=$firstOff
    if ($Plan.anchor -gt 0 -and $Plan.driver -ceq 'Host' -and $Plan.walker -ceq 'Host') {
        $clear=Wait-FieldFact $Dir 'Q cable release packet settled' { param($s)
            $s.Host.atMs-$firstOff.Host.atMs -ge 300 -and $s.Guest.atMs-$firstOff.Guest.atMs -ge 300 -and
                (Test-PickerDetached $s $Plan)
        }
        foreach ($side in 'Host','Guest') {
            $window=@(Read-LoadInterval $Dir $Plan $side $firstOff $clear -Detached -PickerTransition)
            if ($window.Count -lt 3 -or $window[-1].atMs-$window[0].atMs -gt 750) {
                throw "Incomplete $side release transition."
            }
            if ($side -ceq 'Guest') {
                $result.observerReleasePulses=@($window | Where-Object { $_.stock.release }).Count
            }
        }
    }
    $done=Wait-FieldFact $Dir 'sustained Q cable release' { param($s)
        $s.Host.atMs-$clear.Host.atMs -ge 1000 -and $s.Guest.atMs-$clear.Guest.atMs -ge 1000 -and
            (Test-PickerDetached $s $Plan)
    }
    $result.releaseSamples=[ordered]@{}
    foreach ($side in 'Host','Guest') {
        $rows=@(Read-LoadInterval $Dir $Plan $side $clear $done -Detached | Where-Object { !$_.repeated })
        if ($rows.Count -lt 5 -or $rows[-1].tick-$rows[0].tick -lt 25 -or $rows[-1].atMs-$rows[0].atMs -lt 1000) {
            throw "Incomplete $side release."
        }
        $result.releaseSamples[$side]=$rows.Count
    }
    Save-RescueCheckpoint $Dir "$($Plan.tag)-detached" $done
    $result.detached=$true
    return $result
}

function Test-PickerStart($Pair,[string]$Walker,[string]$Peer) {
    $view=$Pair[$Walker]
    if (!(Test-FieldParked $Pair) -or $view.mode -cne 'Walking' -or $Pair[$Peer].mode -cne 'Driving' -or
        $view.picker.stage -cne 'Closed' -or $view.picker.carrying -ne $false -or
        $view.picker.awaiting -ne $false -or $view.picker.selected -or $null -eq $view.picker.requests -or
        $Pair.Host.run -cne $Pair.Guest.run -or $Pair.Host.me -eq $Pair.Guest.me) { return $false }
    foreach ($side in 'Host','Guest') {
        $sample=$Pair[$side]
        if (!$sample.crew -or $sample.server -ne ($side -eq 'Host') -or $sample.tools.active -or
            $sample.state -cne 'StateGame' -or @($sample.cars | Where-Object local).Count -ne 1) { return $false }
        foreach ($car in $sample.cars) {
            if ($car.local -ne ($sample.me -eq $car.owner) -or $car.cable.generation -le 0 -or
                $car.cable.id -ne 0 -or $car.cable.attached -ne $false -or $car.stock.cable.attached -ne $false -or
                $car.operation.id -ne 0 -or $car.throttle -ne 0) { return $false }
        }
    }
    return $true
}

# Begin after exit near two stationary starter trucks. Driver always denotes
# the selected truck's input owner, including the operator's own parked truck.
function Invoke-PickerRoute([string]$Dir,[ValidateSet('Host','Guest')][string]$Walker,
        [ValidateSet('Host','Guest')][string]$Driver,[switch]$Portable,[switch]$HoldOnly,[switch]$Standing,$RepeatAt) {
    if ($Standing -and ($Portable -or $HoldOnly)) { throw 'Choose exactly one field target.' }
    if ($HoldOnly -and ($Portable -or $Driver -cne $Walker -or ![IO.File]::Exists("$Dir/traverse"))) {
        throw 'A held test cable requires a traversal run and the walking player''s own truck.'
    }
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'Requires a Controls run.' }
    $peer=if ($Walker -eq 'Host') { 'Guest' } else { 'Host' }
    $kind=if ($Portable) { 'Portable' } else { 'Tree' }
    $tag="picker-$Walker-$Driver-$kind"
    $stage='parked trucks'
    try {
        $start=Wait-FieldFact $Dir 'walking with two free winches' { param($s) Test-PickerStart $s $Walker $peer }
        $owner=$start[$Driver].me
        $selected=@($start[$Walker].cars | Where-Object owner -eq $owner)
        $personal=@($start[$Walker].cars | Where-Object local)
        if ($selected.Count -ne 1 -or $personal.Count -ne 1) { throw 'Ambiguous truck identity.' }
        $plan=@{tag=$tag;standing=[bool]$Standing;run=$start.Host.run;driver=$Driver;walker=$Walker;owner=$owner;truck=$selected[0].id
            generation=$selected[0].cable.generation;cable=0;home=$personal[0].id;anchor=0
            requests=$start[$Walker].picker.requests;people=@{Host=$start.Host.me;Guest=$start.Guest.me}
            pids=@{Host=$start.Host.pid;Guest=$start.Guest.pid};focusedWalker=$false
            peerCharges=$start[$peer].tools.charges;peerPlacements=$start[$peer].tools.placements}
        if ($RepeatAt) {
            if ($Portable -or $HoldOnly -or $RepeatAt.kind -cne 'Tree' -or $RepeatAt.truck -ne $plan.truck -or
                $RepeatAt.generation -ne $plan.generation -or !(Test-RescuePoint $RepeatAt.end)) {
                throw 'The original vehicle and winch point must still be present.'
            }
            $plan.repeatAt=$RepeatAt
        }
        Save-RescueCheckpoint $Dir "$tag-start" $start
        $open=$start
        if ($Portable) {
            $stage='Q Tools, cancel, E placement and empty stock'
            $open=Invoke-PickerEquipment $Dir $plan $start
        }
        $stage='starter socket'
        $sockets=@($open[$Walker].picker.sockets | Where-Object {
            $_.truck -eq $plan.truck -and $_.generation -eq $plan.generation -and $_.owner -eq $plan.owner -and
            [math]::Abs($_.local.x) -lt .5 -and (($Portable -and $_.local.z -lt -1) -or
                (!$Portable -and $_.local.z -gt 1))
        })
        if ($sockets.Count -ne 1) { throw 'Missing or ambiguous starter socket on the chosen truck.' }
        $plan.socket=$sockets[0].index
        $stage='Q cancel'
        $preview=Select-PickerPoint $Dir $plan
        Save-RescueCheckpoint $Dir "$tag-preview" $preview
        Send-FieldAction $Dir $Walker menu
        $closed=Wait-PickerPage $Dir $plan Closed
        if (!(Test-PickerIdle $preview[$Walker] $closed[$Walker])) { throw 'Q cancel changed stock or a cable.' }
        Save-RescueCheckpoint $Dir "$tag-cancelled" $closed
        $stage='Q reopen and E confirm'
        $display=Select-PickerPoint $Dir $plan
        $before=$display[$Walker]
        $target=Get-PickerChoice $before $plan
        if (!$target) { throw 'Missing selected point.' }
        $plan.end=$target.end
        $plan.local=$before.picker.selected.local
        $plan.origin=$before.picker.selected.position
        Save-RescueCheckpoint $Dir "$tag-before" $display
        Send-FieldAction $Dir $Walker use
        $attached=Wait-FieldFact $Dir 'one manual request and both native endpoints' { param($s)
            Test-PickerAttached $s $Walker $before $target
        }
        $car=Get-RescueCar $attached.Host $plan
        $plan.cable=$car.cable.id
        if ($Portable) { $plan.anchorLocal=$car.stock.cable.end }
        $settled=Wait-FieldFact $Dir 'stable clip after releasing E' { param($s)
            $s.Host.atMs -gt $attached.Host.atMs+800 -and $s.Guest.atMs -gt $attached.Guest.atMs+800 -and
                (Test-PickerHold $s $plan $before $target)
        }
        Save-RescueCheckpoint $Dir "$tag-attached" $settled
        [IO.File]::WriteAllText("$Dir/$tag-plan.json",($plan | ConvertTo-Json -Depth 6 -Compress))
        $stage='stock call and matching decisions'
        foreach ($side in 'Host','Guest') {
            $events=@(Read-PickerActions $Dir $plan $side $start $settled)
            $sequence=Assert-PickerActions $events $plan $side
            if ($side -eq 'Host') { $issued=$sequence }
            elseif ($sequence -ne $issued) { throw 'Clip decision sequence disagrees.' }
        }
        if ($HoldOnly) { return @{plan=$plan;settled=$settled} }
        $stage='R pull, T extend, release and detach'
        $stroke=Invoke-PickerStroke $Dir $plan $before $target
        return [ordered]@{status='PASS';operator=$Walker;driver=$Driver;truck=$plan.truck;cable=$plan.cable
            socket=$plan.socket;kind=$kind;objectId=$plan.anchor;distanceM=$target.distance;handM=$target.handDistance
            generation=$plan.generation;end=$target.end;startedMs=$start.Host.atMs;finishedMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            point=if ($Portable) { 'Portable' } elseif ($target.stump -isnot [bool]) { 'Unknown' }
                elseif ($target.stump) { 'Stump' } else { 'Standing' }
            cancel='PASS';placement=if ($Portable) { 'PASS' } else { 'UNRUN' }
            sequence=$issued;loadedWinch=$stroke;online='UNRUN'}
    } catch {
        $errorText=$_.Exception.Message
        $failure=@{stage=$stage;failure=$errorText;pair=(Get-FieldPair $Dir $Walker)}
        [IO.File]::WriteAllText("$Dir/$tag-divergence.json",($failure | ConvertTo-Json -Depth 10 -Compress))
        throw "Q picker stopped at $stage. $errorText"
    }
}
