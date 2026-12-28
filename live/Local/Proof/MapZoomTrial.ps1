#Requires -Version 7.2
# Optional parked part of -Controls -Trial Cabin -Navigation -MapDrive -ZoomMap.
# FieldMod samples both clients. Only the passenger gets a scroll request.
function Test-MapZoomNumber($Value) {
    ($Value -is [int] -or $Value -is [long] -or $Value -is [double]) -and [double]::IsFinite($Value)
}

function Test-MapZoomLevel($View,$Basis) {
    $m=$View.navigation.inset
    if (!(Test-NavigationInset $View) -or $m.height -ne $m.size -or $m.size -notin .125,.25,.5 -or
        $m.source -cnotin 'native-grid','native-view' -or $m.source -cne $Basis.source -or
        $m.span -ne $Basis.span -or $m.span -le 0 -or $m.units -ne $Basis.units) { return $false }
    foreach ($key in 'u','v','span','units','height','terrainCrop','fogCrop','terrainW','terrainH','fogW','fogH') {
        if (!(Test-MapZoomNumber $m.$key) -or $m.$key -lt 0) { return $false }
    }
    if ($m.u -gt 1 -or $m.v -gt 1 -or $m.terrainCrop+$m.fogCrop -gt .00001 -or
        [math]::Abs($m.terrainCrop+$m.fogCrop-$m.crop) -gt .0000001 -or
        [math]::Abs($m.x-[math]::Clamp([double]($m.u-$m.size/2),0.,1.-$m.size)) -gt .00001 -or
        [math]::Abs($m.y-[math]::Clamp([double]($m.v-$m.size/2),0.,1.-$m.size)) -gt .00001 -or
        [math]::Sqrt([math]::Pow($m.u-$Basis.u,2)+[math]::Pow($m.v-$Basis.v,2))*$m.span -gt .25) { return $false }
    foreach ($k in 'terrainW','terrainH','fogW','fogH') {
        if ($m.$k -le 0 -or [math]::Abs($m.$k-$Basis.$k*$m.size/.25) -gt .00001 -or
            ($m.source -ceq 'native-grid' -and [math]::Abs($m.$k-$m.size) -gt .00001)) { return $false }
    }
    return $true
}

function Measure-MapZoom($Rows,$Start,$End,[string]$Role,[string]$Driver) {
    $riding=$Role -cne $Driver
    $mode=if ($riding) {'Riding'} else {'Driving'}
    $top=if ($riding) {'UIWithCameraZoomAndOrbit'} else {'Driving'}
    $first=$Start[$Role]
    $initial=$first.navigation
    if ($Rows.Count -lt 10 -or $Rows.Count -gt 350 -or $first.run -cnotmatch '^[0-9a-f]{32}$' -or
        $Rows[0].atMs -ne $first.atMs -or $Rows[-1].atMs -ne $End[$Role].atMs -or
        $Rows[0].navigation.zoom.issued -ne 0 -or ($riding -and $initial.inset.size -ne .25)) {
        throw "Missing $Role zoom interval."
    }
    $prior=$null
    $levels=4,8,4,2,4
    $signs=0,1,-1,-1,1
    $settled=@{}
    $confirmed=@{}
    $minAlignment=1.
    $maxError=$crop=0.
    foreach ($v in $Rows) {
        $n=$v.navigation
        $z=$n.zoom
        if ($v.run -cne $first.run -or $v.pid -ne $first.pid -or $v.me -ne $first.me -or
            $v.state -cne 'StateGame' -or !$v.crew -or !$v.both -or $v.current -ne $Start[$Driver].current -or
            $v.view.generation -ne $Start[$Driver].view.generation -or !(Test-ControlMount $v $mode $true) -or
            $v.cars.Count -ne 2 -or $n.error -or $n.top -cne $top -or $n.stage -cne 'Closed' -or
            $n.modal -isnot [bool] -or $n.modal -or $n.open -isnot [bool] -or $n.open -ne $riding -or
            $n.requests -ne $initial.requests -or $n.wheel.fault -or $n.wheel.opened -ne $initial.wheel.opened -or
            $n.wheel.closed -ne $initial.wheel.closed -or !$z -or $z.fault) { throw "Lost $Role zoom session." }
        foreach ($car in $first.cars) {
            $at=@($v.cars|Where-Object id -eq $car.id)
            if ($at.Count -ne 1 -or $at[0].owner -ne $car.owner -or $at[0].local -ne $car.local -or
                !(Test-MapZoomNumber $at[0].speed) -or $at[0].speed -gt .12 -or
                !(Test-MapZoomNumber $at[0].throttle) -or [math]::Abs($at[0].throttle) -gt .01 -or
                (Get-FieldDistanceM $at[0] $car) -gt .25) { throw 'Zoom test needs both original parked trucks.' }
        }
        foreach ($key in 'frames','issued','pressed','reset','sign','atPress','atReset') {
            if ($z.$key -isnot [int] -and $z.$key -isnot [long]) {throw "Missing $Role wheel counter."}
        }
        if ($z.frames -le 0 -or $z.issued -notin 0..4 -or $z.sign -ne $signs[$z.issued] -or
            $z.reset -lt 0 -or $z.issued-$z.reset -gt 1 -or $z.reset -gt $z.pressed -or $z.pressed -gt $z.issued -or
            !(Test-MapZoomNumber $z.impulse) -or [math]::Abs($z.impulse-120*$signs[$z.pressed]) -gt .05 -or
            $z.atPress -gt $z.frames -or $z.atReset -gt $z.frames -or
            ($z.pressed -eq 0 -and $z.atPress -ne 0) -or ($z.reset -eq 0 -and $z.atReset -ne 0) -or
            ($z.pressed -gt $z.reset -and $z.atPress -le $z.atReset) -or
            ($z.reset -gt 0 -and $z.pressed -eq $z.reset -and $z.atPress -ge $z.atReset)) {
            throw "Missing or repeated $Role wheel input."
        }
        if ($prior) {
            $p=$prior.navigation.zoom
            if ($v.atMs-$prior.atMs -notin 1..500 -or $v.tick -le $prior.tick -or $z.frames -le $p.frames -or
                $z.issued-$p.issued -notin 0,1 -or $z.pressed-$p.pressed -notin 0,1 -or $z.reset-$p.reset -notin 0,1 -or
                $(if ($z.pressed -eq $p.pressed) {$z.atPress -ne $p.atPress} else {$z.atPress -le $p.frames}) -or
                $(if ($z.reset -eq $p.reset) {$z.atReset -ne $p.atReset} else {$z.atReset -le $p.frames})) {
                throw "Discontinuous $Role zoom observations."
            }
        }
        if (!$riding) {
            if ($z.issued -ne 0 -or $n.inset -or $n.driving -isnot [bool] -or !$n.driving -or
                $n.throttlePressed -isnot [bool] -or $n.throttlePressed -or
                !(Test-MapZoomNumber $n.frameThrottle) -or [math]::Abs($n.frameThrottle) -gt .01) {
                throw 'Zoom interrupted driver controls.'
            }
        } else {
            $m=$n.inset
            if ($n.orbit -isnot [bool] -or !$n.orbit -or !(Test-MapZoomLevel $v $initial.inset) -or
                $m.size -notin (1/$levels[$z.issued]),(1/$levels[$z.reset]) -or
                ($prior -and $m.paints -lt $prior.navigation.inset.paints)) {
                throw 'Passenger window, terrain, fog or truck marker did not match the wheel.'
            }
            $minAlignment=[math]::Min($minAlignment,[double]$m.aligned)
            $maxError=[math]::Max($maxError,[double]$m.errorM)
            $crop=[math]::Max($crop,[double]$m.crop)
            if ($z.reset -eq $z.issued) {
                $i=[int]$z.reset
                if (!$settled[$i]) { $settled[$i]=@{ms=$v.atMs;paints=$m.paints} }
                if ($v.atMs-$settled[$i].ms -ge 125 -and $m.paints -ge $settled[$i].paints+2) {
                    $confirmed[$i]=1/$m.size
                }
            }
        }
        $prior=$v
    }
    if (!$riding) {return @{samples=$Rows.Count;frames=$z.frames;scrolls=0;driving=$true}}
    if ($confirmed.Count -ne 5 -or $z.reset -ne 4) { throw 'Missing fresh passenger repaints at each zoom level.' }
    return @{samples=$Rows.Count;frames=$z.frames;scrolls=$z.pressed;resets=$z.reset
        levels=@(0..4 | ForEach-Object {$confirmed[$_]});minAlignment=$minAlignment;errorM=$maxError;crop=$crop}
}

# The handshake binds both monitors to this run and the actual local seat.
# The child accepts only the next numbered request. No key or axis comes from a file.
function Send-MapZoomStep($Dir,$Pair,$Role,$Driver,[int]$Step) {
    $id=Split-Path -Leaf $Dir
    $v=$Pair[$Role]
    if ($Role -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or $Step -notin 0..4 -or
        ($Step -and $Role -ceq $Driver) -or $id -cnotmatch '^[a-f0-9]{32}$' -or $v.run -cne $id -or
        [IO.File]::Exists("$Dir/stop") -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/map-drive").Trim() -cne $Driver -or
        [IO.File]::ReadAllText("$Dir/zoom-map").Trim() -cne $Driver -or
        [IO.File]::ReadAllText("$Dir/zoom-period") -cne $id -or
        [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()-$v.atMs -notin 0..500) {
        throw 'No active parked zoom permission.'
    }
    $text=$id,$Role,$v.pid,$v.me,$v.current,$v.view.generation,$Step -join '|'
    [IO.File]::WriteAllText("$Dir/$Role.zoom.tmp",$text)
    [IO.File]::Move("$Dir/$Role.zoom.tmp","$Dir/$Role.zoom")
}

function Test-MapZoomStep($Pair,$Walker,$Driver,$Basis,[int]$Step,$Prior,[long]$Now) {
    if ($Step -notin 0..4 -or $Walker -ceq $Driver) { return $false }
    $size=1/(4,8,4,2,4)[$Step]
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role];$b=$Basis[$role];$z=$v.navigation.zoom
        if ($z.fault) {throw "Lost $role zoom at $($z.fault), impulse $($z.impulse), step $($z.issued)."}
        if (!$z -or $v.run -cne $b.run -or $v.me -ne $b.me -or $v.pid -ne $b.pid -or $v.current -ne $b.current -or
            $v.view.generation -ne $b.view.generation -or $v.navigation.requests -ne $b.navigation.requests -or
            $v.atMs - $Prior[$role].atMs -lt 175 -or $v.tick -le $Prior[$role].tick -or $Now-$v.atMs -notin 0..400 -or
            $z.issued -ne $(if($role -ceq $Walker){$Step}else{0}) -or
            $z.pressed -ne $z.issued -or $z.reset -ne $z.issued -or
            !(Test-FieldStill $Basis $Pair $v.me)) {return $false}
    }
    $m=$Pair[$Walker].navigation.inset
    $m.size -eq $size -and $m.paints -ge $Prior[$Walker].navigation.inset.paints+2 -and
        [math]::Abs($Pair.Host.atMs-$Pair.Guest.atMs) -le 200 -and
        (Test-NavigationPair $Pair $Walker $Driver $true $null) -and
        (Test-MapZoomLevel $Pair[$Walker] $Basis[$Walker].navigation.inset)
}

function Wait-MapZoomStep($Dir,$Walker,$Driver,$Basis,[int]$Step,$Prior) {
    Wait-FieldFact $Dir "parked map zoom step $Step" {param($s)
        Test-MapZoomStep $s $Walker $Driver $Basis $Step $Prior ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
    } 4
}

function Invoke-MapZoomTrial($Dir,$Walker,$Driver,$Shown) {
    if ($Walker -ceq $Driver -or !(Test-NavigationPair $Shown $Walker $Driver $true $null) -or
        $Shown[$Walker].navigation.inset.size -ne .25 -or
        [IO.File]::Exists("$Dir/zoom-period") -or [IO.File]::Exists("$Dir/map-zoom-before.json")) {
        throw 'Zoom needs the original parked 4x map.'
    }
    [IO.File]::WriteAllText("$Dir/zoom-period",$Shown[$Walker].run)
    try {
        foreach ($side in $Driver,$Walker) {Send-MapZoomStep $Dir $Shown $side $Driver 0}
        $begin=Wait-MapZoomStep $Dir $Walker $Driver $Shown 0 $Shown
        Save-RescueCheckpoint $Dir 'map-zoom-before' $begin
        $fresh=$begin
        foreach ($step in 0..4) {
            if ($step) {
                Send-MapZoomStep $Dir $held $Walker $Driver $step
                $fresh=Wait-MapZoomStep $Dir $Walker $Driver $Shown $step $held
            }
            $held=Wait-MapZoomStep $Dir $Walker $Driver $Shown $step $fresh
            Save-RescueCheckpoint $Dir "map-zoom-$step" $held
        }
    } finally { [IO.File]::Delete("$Dir/zoom-period") }
    # Record only the boundaries while the clients are still writing.
    # Neither this token nor a picture can satisfy the closed zoom check.
    return New-MapInterval $begin $held $Driver $Walker
}

function New-MapInterval($Begin,$End,[string]$Driver,[string]$Walker) {
    $interval=[ordered]@{status='CAPTURED';driver=$Driver;passenger=$Walker;run=$Begin.Host.run;truck=$Begin[$Driver].current}
    foreach ($role in 'Host','Guest') {
        $interval[$role]=@{pid=$Begin[$role].pid;owner=$Begin[$role].me;start=$Begin[$role].atMs;stop=$End[$role].atMs}
    }
    return $interval
}

function Assert-MapInterval($Interval,$Begin,$End,[string]$Run,[string]$Driver,[string]$Walker) {
    if ($Run -cnotmatch '^[0-9a-f]{32}$' -or $Interval.run -cne $Run -or $Interval.status -cne 'CAPTURED' -or
        $Driver -cnotin 'Host','Guest' -or $Walker -cnotin 'Host','Guest' -or $Walker -ceq $Driver -or
        $Driver -cne $Interval.driver -or $Walker -cne $Interval.passenger -or
        $Interval.truck -le 0 -or $Interval.Host.pid -eq $Interval.Guest.pid -or $Interval.Guest.owner -eq $Interval.Host.owner) {
        throw 'Mismatched map interval.'
    }
    foreach ($role in 'Host','Guest') {
        $p=$Interval[$role]
        if ($p.stop -le $p.start -or $Begin[$role].atMs -ne $p.start -or $End[$role].atMs -ne $p.stop) {
            throw 'Mismatched opening or closing frame.'
        }
        foreach ($row in $Begin[$role],$End[$role]) {
            if ($row.run -cne $Run -or $row.pid -ne $p.pid -or $row.me -ne $p.owner -or $row.current -ne $Interval.truck) {
                throw 'Map interval changed player or truck.'
            }
        }
    }
}

function Read-ClosedMapZoom([string]$Dir,$Interval,[string]$Driver,[string]$Walker) {
    $run=Split-Path -Leaf $Dir
    if (![IO.File]::Exists("$Dir/stop") -or ![IO.File]::Exists("$Dir/after.json") -or
        [IO.File]::ReadAllText("$Dir/zoom-map") -cne $Driver) {throw 'Require a closed zoom trip.'}
    . "$PSScriptRoot/TowTrial.ps1"
    $first=Get-Content "$Dir/map-zoom-before.json" -Raw|ConvertFrom-Json -AsHashtable -Depth 14
    $last=Get-Content "$Dir/map-zoom-4.json" -Raw|ConvertFrom-Json -AsHashtable -Depth 14
    Assert-MapInterval $Interval $first $last $run $Driver $Walker
    $report=[ordered]@{status='PASS';driver=$Driver;passenger=$Walker;parked=$true;truck=$first[$Driver].current}
    foreach ($role in $Driver,$Walker) {
        $rows=@(Read-TowTrace $Dir $role $first[$role] $last[$role])
        $report[$role]=Measure-MapZoom $rows $first $last $role $Driver
    }
    return $report
}
