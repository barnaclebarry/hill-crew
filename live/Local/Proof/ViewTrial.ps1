#Requires -Version 7.2
# Dot-source from the protected Controls runner. Test-ViewTrace can also replay a
# private trace offline. A trace pass alone never claims that a game was launched.
# The probe observes Unity cursor setters and mouse warps. A crosshair is
# drawn by the game. Its presence is independent of the system pointer.
function Test-CursorTrace {
    param([Parameter(Mandatory)][string]$Dir,[switch]$RequireWheel,[switch]$RequireLook)
    $result=[ordered]@{}
    $processes=@()
    foreach ($role in 'Guest','Host') {
        $previous=$null
        $count=$idle=$moved=$repairs=0
        $hoodRun=$wheelFrames=$openings=$afterWheel=$afterMotion=0
        $wheelClosed=$false
        $lastEye=$lastIdle=$false
        $file=Join-Path $Dir "$role.cursor.ndjson"
        foreach ($line in [IO.File]::ReadAllLines($file)) {
            $row=ConvertFrom-Json -InputObject $line -ErrorAction Stop
            foreach ($key in 'host','scripted','focus','paused','eye','reticle','owned','mouse','moved') {
                if ($row.$key -isnot [bool]) { throw "Missing $role cursor flag $key." }
            }
            if ($row.host -ne ($role -ceq 'Host') -or $row.scripted -or $row.pid -isnot [long] -or
                $row.pid -le 0 -or $row.frame -isnot [long] -or $row.frame -lt 0 -or
                ($previous -and ($row.pid -ne $previous.pid -or $row.frame -lt $previous.frame))) {
                throw "Unexpected process, scripted input or stale $role cursor row."
            }
            foreach ($state in $row.before,$row.after) {
                if ($state.mode -cnotin 'Locked','None','Confined' -or $state.visible -isnot [bool]) {
                    throw "Missing $role cursor readback."
                }
                foreach ($key in 'locks','shows','warps','repairs') {
                    if ($state.$key -isnot [long] -or $state.$key -lt 0 -or
                        $row.before.$key -gt $row.after.$key -or
                        ($previous -and $row.before.$key -lt $previous.after.$key)) {
                        throw "Invalid $role cursor $key counter."
                    }
                }
            }
            # Session state can advance between input and the render callback.
            # Compare consecutive active frames in the same walking interval.
            $eye=$row.focus -and !$row.paused -and $row.mode -ceq 'Walking'
            $wheel=$row.page -ceq 'Radial'
            if ($row.focus -and !$row.paused -and $row.mode -ceq 'Driving' -and $row.owned) {
                $hoodRun++
                if ($hoodRun -ge 3 -and $row.after.visible) { throw "$role kept a visible pointer in hood view." }
            } else { $hoodRun=0 }
            $blur=!$row.focus -and $row.paused
            if ($eye) {
                $lateReset=$lastEye -and $row.before.mode -ceq 'Confined' -and
                    $row.after.repairs -eq ($row.before.repairs+1) -and $row.after.locks -eq ($row.before.locks+1)
                if ($row.page -cnotin 'Closed','Radial' -or !$row.eye -or !$row.mouse -or
                    $row.reticle -eq $wheel -or !$row.owned -or
                    $row.before.visible -or $row.after.visible -or
                    ($row.before.mode -cne 'Locked' -and !$lateReset) -or $row.after.mode -cne 'Locked') {
                    throw "$role lost foreground eye capture at frame $($row.frame)."
                }
                if ($wheel) {
                    if (!$lastEye) { throw 'Missing focused walk before Q.' }
                    if ($previous.page -cne 'Radial') { $openings++ }
                    if ($row.frame -gt $previous.frame) { $wheelFrames++ }
                } elseif ($wheelFrames) {
                    if ($lastEye -and $previous.page -ceq 'Radial') { $wheelClosed=$true }
                    if ($wheelClosed -and $lastEye -and $row.frame -gt $previous.frame) { $afterWheel++ }
                }
            }
            if ($eye -and $lastEye) {
                $lockDelta=$row.after.locks-$previous.after.locks
                $repairDelta=$row.after.repairs-$previous.after.repairs
                if ($lockDelta -ne $repairDelta -or ($repairs+$repairDelta) -gt 1) {
                    throw "Unexpected $role relock at frame $($row.frame)."
                }
                $repairs+=$repairDelta
                foreach ($key in 'shows','warps') {
                    if ($row.after.$key -ne $previous.after.$key) {
                        throw "Unexpected $role cursor write ($key) at frame $($row.frame)."
                    }
                }
                if ($row.frame -gt $previous.frame) {
                    $count++
                    if ($row.moved) {
                        $moved++
                        if ($wheelClosed -and !$wheel -and $previous.page -ceq 'Closed') { $afterMotion++ }
                    }
                }
            }
            if ($blur -and $lastIdle) {
                if ($row.owned) { throw "$role kept cursor capture after focus loss." }
                if ($row.frame -gt $previous.frame) { $idle++ }
            }
            $lastEye=$eye
            $lastIdle=$blur
            $previous=$row
        }
        if ($count -lt 3 -or !$idle -or $previous.pid -in $processes) {
            throw "Incomplete foreground and idle cursor observations on $role."
        }
        if ($RequireWheel -and ($openings -ne 1 -or $wheelFrames -lt 2 -or $afterWheel -lt 2)) {
            throw "$role did not return directly to walking after one centered wheel."
        }
        if ($RequireLook -and (!$RequireWheel -or $afterMotion -lt 1)) {
            throw "Missing unscripted $role mouse movement after the wheel closed."
        }
        $processes+=$previous.pid
        $result[$role]=[ordered]@{walkingFrames=$count;pausedFrames=$idle;mouseDeltaFrames=$moved;
            radialFrames=$wheelFrames;afterWheel=$afterWheel;afterMotion=$afterMotion;repairs=$repairs}
    }
    return $result
}

function Get-ViewDelta([double]$A,[double]$B) {
    [Math]::Abs([Math]::IEEERemainder($A - $B,360))
}

# Rear lenses must reach the actual window on the observed truck generation.
# Wider tires move the lens farther out. A shortened wall sweep is not proof.
function Test-RearWindow($View,$Slot,[string]$Step) {
    if (!$Slot -or $Slot.Seat -notin 2,3 -or $Slot.Seat -ne $View.seat -or
        $Slot.Truck.NetworkId -ne $View.truck -or $Slot.Truck.Generation -ne $View.generation -or
        !$View.clear) { return $false }
    $side=if ($Slot.Seat -eq 2) {-1} else {1}
    $z=if ($Step -in 'Side','Ground') { $Slot.LocalDoor.Z } else { $Slot.LocalView.Z }
    foreach ($value in $Slot.LocalDoor.X,$Slot.LocalView.Y,$z) {
        if ($value -isnot [ValueType] -or $value -is [bool] -or ![double]::IsFinite($value)) { return $false }
    }
    return ($side*$Slot.LocalDoor.X -gt 0 -and
        $side*$View.lens.x -ge [math]::Abs($Slot.LocalDoor.X)+.25-.08 -and
        $View.lens.y -ge $Slot.LocalView.Y-.08 -and [math]::Abs($View.lens.z-$z) -le .08)
}

function Test-ViewTrace {
    param(
        [Parameter(Mandatory)][string]$Trace,
        [Parameter(Mandatory)][ValidateSet('Driver','Eye','Follow','Walking','Forward','Side','Ground','Return','Aim')][string]$Step,
        [ValidateSet('Parked','Slope','Wall')][string]$Scene='Parked',
        $RearSlot
    )
    $rows=@([IO.File]::ReadLines($Trace) | ForEach-Object { ConvertFrom-Json -InputObject $_ -ErrorAction Stop })
    Test-ViewSamples $rows $Step $Scene $RearSlot ([IO.Path]::GetFileName($Trace))
}

function Test-ViewSamples($Rows,[string]$Step,[string]$Scene,$RearSlot,[string]$Name,[switch]$Settled) {
    if ($rows.Count -lt 4) { throw "Too few rendered samples for $Step." }
    $first=$rows[0]
    $last=$rows[-1]
    $walking=$Step -in 'Walking','Eye','Follow','Aim'
    $duration=$last.ms - $first.ms
    if ($duration -lt $(if ($Step -eq 'Walking'){5000}else{750})) { throw "Short capture for $Step." }
    $prior=-1
    $ms=-1
    $maxYaw=0.0
    $move=0.0
    $held=0
    $obstructed=$false
    $buttons=@{}
    foreach ($r in $rows) {
        foreach ($n in 'frame','ms','truck','generation','seat','lookYaw','lookPitch','bodyYaw','worldYaw',
            'yaw','pitch','roll','eyeM','near','fov','speed','steering','slope','dx','dy','aimError') {
            if ($r.$n -isnot [ValueType] -or $r.$n -is [bool] -or ![double]::IsFinite($r.$n)) {
                throw "Invalid $n at $Step frame $($r.frame)."
            }
        }
        foreach ($point in $r.lens,$r.anchor,$r.ground) {
            foreach ($axis in 'x','y','z') {
                if ($point.$axis -isnot [ValueType] -or $point.$axis -is [bool] -or ![double]::IsFinite($point.$axis)) {
                    throw "Invalid point at $Step frame $($r.frame)."
                }
            }
        }
        foreach ($flag in 'hood','first','clear','groundHit','wall','w','a','s','d') {
            if ($r.$flag -isnot [bool]) { throw "Missing $flag at $Step frame $($r.frame)." }
        }
        if ($r.frame -le $prior -or $r.ms -lt $ms -or $r.truck -le 0 -or $r.generation -le 0 -or
            $r.truck -ne $first.truck -or $r.generation -ne $first.generation -or
            $r.mode -cne $first.mode -or $r.seat -ne $first.seat -or !$r.clear) {
            throw "Timeline, occupied truck or camera clearance changed at $Step frame $($r.frame)."
        }
        $prior=$r.frame
        $ms=$r.ms
        if ($walking) {
            if ($r.mode -cne 'Walking' -or $r.seat -ne -1 -or
                $r.first -ne ($Step -in 'Eye','Aim') -or [math]::Abs($r.roll) -gt 1 -or
                (Get-ViewDelta $r.lookYaw $r.worldYaw) -gt 1 -or (Get-ViewDelta $r.lookYaw $r.yaw) -gt 1 -or
                [math]::Abs($r.lookPitch-$r.pitch) -gt 1 -or [math]::Abs($r.fov-68) -gt 1 -or
                ($r.first -and $r.eyeM -gt .04) -or
                ($Step -ne 'Aim' -and ([math]::Abs($r.dx)+[math]::Abs($r.dy)) -gt .1) -or
                ($Step -eq 'Aim' -and $r.ms -ge ($last.ms-450) -and ($r.aimError -gt .5 -or $r.aimError -lt 0))) {
                throw "Incorrect walker pose or unexpected look at $Step frame $($r.frame)."
            }
            $maxYaw=[Math]::Max($maxYaw,(Get-ViewDelta $r.worldYaw $first.worldYaw))
            $move=[Math]::Max($move,[Math]::Sqrt([Math]::Pow($r.lens.x-$first.lens.x,2)+[Math]::Pow($r.lens.z-$first.lens.z,2)))
            foreach ($key in 'w','s','a','d') { if ($r.$key) { $buttons[$key]=$true } }
            continue
        }
        $driver=$r.seat -eq 0 -and $r.mode -ceq 'Driving'
        $rider=$r.seat -in 1,2,3 -and $r.mode -ceq 'Riding'
        $expected=if ($driver) { 'Hood' } else { 'Orbit' }
        if ((!$driver -and !$rider) -or ($Step -eq 'Driver' -and !$driver) -or !$r.hood -or
            $r.selected -cne $expected -or $r.live -cne $expected -or [Math]::Abs($r.steering) -gt .025) {
            throw "Incorrect mount, native view or unexpected steering at $Step frame $($r.frame)."
        }
        if (!$Settled -and $Step -ne 'Forward' -and $r.ms -lt ($last.ms-450)) { continue }
        $held++
        $side=if ($r.seat -in 0,2){-1}else{1}
        if (($RearSlot -or $r.seat -ge 2) -and (!(Test-RearWindow $r $RearSlot $Step) -or
            ($Scene -eq 'Parked' -and $r.speed -gt .15))) {
            throw "Lens missed the measured rear window at $Step frame $($r.frame)."
        }
        $wall=$Scene -eq 'Wall' -and $r.wall
        $obstructed=$obstructed -or $wall
        if ($Step -in 'Driver','Forward','Return') {
            $errorM=[Math]::Sqrt([Math]::Pow($r.lens.x-$r.anchor.x,2)+[Math]::Pow($r.lens.y-$r.anchor.y,2)+
                [Math]::Pow($r.lens.z-$r.anchor.z,2))
            if ((!$RearSlot -and $errorM -gt .3) -or [math]::Abs($r.yaw) -gt 8 -or [math]::Abs($r.pitch) -gt 18) {
                throw "Forward hood did not settle at $Step frame $($r.frame)."
            }
            continue
        }
        if ($Scene -eq 'Parked' -and $r.speed -gt .15) { throw 'Truck moved during parked inspection.' }
        if ($Scene -eq 'Slope' -and ($r.speed -lt .08 -or $r.speed -gt 2.5 -or $r.slope -lt 3)) {
            throw 'Slope trial needs a measured incline and slow motion.'
        }
        if ((Get-ViewDelta $r.yaw $r.lookYaw) -gt 3 -or [math]::Abs($r.pitch-$r.lookPitch) -gt 3 -or
            (!$wall -and $side*$r.lens.x -lt .75) -or ($wall -and $side*$r.lens.x -lt -.05)) {
            throw "Side or rendered heading mismatch at $Step frame $($r.frame)."
        }
        if ($Step -eq 'Side' -and ($side*$r.yaw -lt 158 -or [math]::Abs($r.pitch) -gt 12)) {
            throw "View does not extend along the occupied side at frame $($r.frame)."
        }
        if ($Step -eq 'Ground' -and ($side*$r.yaw -lt 115 -or $r.pitch -lt 79 -or
            (!$wall -and (!$r.groundHit -or $side*$r.ground.x -lt .75 -or
            [Math]::Abs($r.ground.z-$r.lens.z) -gt .75)))) {
            throw "Ground beside the occupied door not confirmed at frame $($r.frame)."
        }
    }
    if (!$walking -and $held -lt 3) { throw 'Insufficient settled frames.' }
    if ($walking -and (($Step -ne 'Aim' -and $maxYaw -gt 2) -or ($Step -eq 'Follow' -and $last.eyeM -lt .7) -or
        ($Step -eq 'Walking' -and ($buttons.Count -ne 4 -or $move -lt .35)))) {
        throw "Walker drift, follow distance or movement coverage failed for $Step."
    }
    [pscustomobject]@{
        step=$Step; scene=$Scene; frames=$rows.Count; durationMs=$duration; firstMs=$first.ms; lastMs=$last.ms
        mode=$last.mode; truck=$last.truck; generation=$last.generation; seat=$last.seat; yaw=$last.yaw
        pitch=$last.pitch; maxYawDrift=$maxYaw; travel=$move; ground=$last.groundHit; obstruction=$obstructed
        aimError=$last.aimError; trace=$Name
    }
}

function Start-ViewCheck {
    param(
        [Parameter(Mandatory)][string]$Run,
        [Parameter(Mandatory)][ValidateSet('Host','Guest','Third','Fourth')][string]$Role,
        [Parameter(Mandatory)][ValidateSet('Driver','Eye','Follow','Walking','Forward','Side','Ground','Return','Aim')][string]$Step,
        [ValidateSet('Parked','Slope','Wall')][string]$Scene='Parked',
        [double[]]$World,
        $RearSlot
    )
    if ([IO.File]::ReadAllText("$Run/mode.txt").Trim() -cne 'Controls' -or
        ![IO.File]::Exists("$Run/live") -or ![IO.File]::Exists("$Run/watch") -or
        [IO.File]::Exists("$Run/stop")) { throw 'A supervised Controls pair is required.' }
    $rear=$RearSlot -and $Step -cin 'Side','Ground','Return' -and $Scene -ceq 'Parked' -and
        (($Role -ceq 'Guest' -and $RearSlot.Seat -eq 2) -or ($Role -ceq 'Fourth' -and $RearSlot.Seat -eq 3))
    if ($RearSlot -and !$rear) { throw 'Invalid rear inspection role or step.' }
    $hang=$Role -ceq 'Third' -and !$RearSlot -and $Step -ceq 'Aim' -and $Scene -ceq 'Parked' -and
        [IO.File]::Exists("$Run/fleet-hang") -and ![IO.File]::Exists("$Run/fleet-drive") -and
        [IO.File]::ReadAllText("$Run/fleet") -ceq '3' -and [IO.File]::ReadAllText("$Run/load") -ceq 'observe' -and
        [IO.File]::ReadAllText("$Run/fleet-hang") -cin 'Parked','Stack'
    if (!$hang -and ($rear -or $Role -in 'Third','Fourth') -and
        ((!$rear -and ($Role -cnotin 'Third','Fourth' -or $Step -cne 'Aim')) -or
        ![IO.File]::Exists("$Run/fleet-drive") -or
        [IO.File]::ReadAllText("$Run/fleet").Trim() -cne '4' -or
        [IO.File]::ReadAllText("$Run/fleet-drive").Trim() -cne 'Host')) {
        throw 'Extra camera aiming requires a marked four-player ride.'
    }
    $token=[guid]::NewGuid().ToString('N')
    $prefix="$Run/$Role.view.$token"
    $command="$Step $token"
    if ($Step -eq 'Aim') {
        if (!$World -or $World.Count -ne 3) { throw 'Aim requires exactly one world point.' }
        foreach ($value in $World) {
            if (![double]::IsFinite($value) -or [math]::Abs($value) -gt 1000000) { throw 'Invalid world point.' }
            $command+=' '+$value.ToString('R',[cultureinfo]::InvariantCulture)
        }
    }
    [IO.File]::WriteAllText("$prefix.pending",$command)
    [IO.File]::Move("$prefix.pending","$Run/$Role.view")
    [pscustomobject]@{run=$Run;role=$Role;step=$Step;scene=$Scene;file=$prefix;rearSlot=$RearSlot}
}

function Finish-ViewCheck {
    param([Parameter(Mandatory)]$Request)
    $file=$Request.file
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt 16) {
        if ([IO.File]::Exists("$($Request.run)/stop")) { throw 'View exercise stopped.' }
        [IO.File]::SetLastWriteTimeUtc("$($Request.run)/watch",[DateTime]::UtcNow)
        if ([IO.File]::Exists("$file.done")) {
            try { $result=[IO.File]::ReadAllText("$file.done").Trim() }
            catch [IO.IOException] { Start-Sleep -Milliseconds 110; continue }
            if ($result -and $result -cne 'captured') { throw "View $($Request.role) $($Request.step) failed ($result)." }
            if ($result -and [IO.File]::Exists("$file.png")) {
                try { $bytes=[IO.File]::ReadAllBytes("$file.png") }
                catch [IO.IOException] { Start-Sleep -Milliseconds 110; continue }
                if ($bytes.Length -gt 1024 -and [Convert]::ToHexString($bytes,0,8) -ceq '89504E470D0A1A0A' -and
                    [Convert]::ToHexString($bytes,$bytes.Length-8,8) -ceq '49454E44AE426082') {
                    $check=Test-ViewTrace -Trace "$file.ndjson" -Step $Request.step -Scene $Request.scene -RearSlot $Request.rearSlot
                    $check | Add-Member -NotePropertyName picture -NotePropertyValue ([IO.Path]::GetFileName("$file.png"))
                    $check | Add-Member -NotePropertyName role -NotePropertyValue $Request.role
                    return $check
                }
            }
        }
        Start-Sleep -Milliseconds 110
    }
    throw "Missing complete rendered frame for $($Request.role) $($Request.step)."
}

function Invoke-ViewCheck {
    param([string]$Run,[string]$Role,[string]$Step,[string]$Scene='Parked')
    Finish-ViewCheck -Request (Start-ViewCheck @PSBoundParameters)
}

function Invoke-ViewAim {
    param([string]$Run,[string]$Role,[double[]]$World)
    Finish-ViewCheck -Request (Start-ViewCheck -Run $Run -Role $Role -Step Aim -World $World)
}

# The coordinator supplies an already boarded pair and the named terrain.
# While one player aims down, require an overlapping forward-facing trace from
# the other process on the same simulation truck, then reverse their roles.
function Invoke-ViewTrial {
    param(
        [Parameter(Mandatory)][string]$Run,
        [ValidateSet('Parked','Slope','Wall')][string]$Scene='Parked',
        [ValidateSet('Host','Guest')][string]$Driver='Host'
    )
    $rider=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $proof=@()
    foreach ($role in $Driver,$rider) {
        $peer=if ($role -eq $Driver) { $rider } else { $Driver }
        $side=Invoke-ViewCheck $Run $role Side $Scene
        $active=Start-ViewCheck $Run $role Ground $Scene
        $passive=Start-ViewCheck $Run $peer Forward $Scene
        $ground=Finish-ViewCheck $active
        $forward=Finish-ViewCheck $passive
        $back=Invoke-ViewCheck $Run $role Return $Scene
        if (($role -eq $Driver) -ne ($ground.seat -eq 0) -or $ground.seat -eq $forward.seat -or
            $ground.seat -ne $side.seat -or $ground.seat -ne $back.seat -or
            [math]::Min($ground.lastMs,$forward.lastMs) - [math]::Max(($ground.lastMs-450),$forward.firstMs) -lt 200) {
            throw 'Missing simultaneous side inspection and independent forward view.'
        }
        $proof+=$side,$ground,$forward,$back
    }
    if (@($proof.truck | Sort-Object -Unique).Count -ne 1 -or
        @($proof.generation | Sort-Object -Unique).Count -ne 1) { throw 'The pair did not observe the same truck.' }
    if ($Scene -eq 'Wall' -and !($proof | Where-Object obstruction)) { throw 'No nearby wall was observed.' }
    [pscustomobject]@{scene=$Scene;driver=$Driver;checks=$proof}
}
