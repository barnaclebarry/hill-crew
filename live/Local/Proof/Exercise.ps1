#Requires -Version 7.2
# The fixed cabin route is opt-in. Never issue inputs to an interactive play session.
function Get-FieldDistanceM($A,$B) {
    $x=$A.x-$B.x; $z=$A.z-$B.z
    return [math]::Sqrt($x*$x+$z*$z)
}
function Get-FieldPerson($View,[int]$Owner) {
    return $View.people | Where-Object owner -eq $Owner
}
function Test-FieldActor($Pair,[ValidateSet('Walking','Riding','Driving')][string]$Mode,[bool]$Hook=$false) {
    if (!(Test-FieldRigs $Pair) -or $Pair.Guest.mode -cne $Mode -or $Pair.Host.mode -cne 'Driving') { return $false }
    $guestId=$Pair.Guest.me
    $p=Get-FieldPerson $Pair.Guest $guestId
    $q=Get-FieldPerson $Pair.Host $guestId
    if ((Get-FieldDistanceM $p $q) -gt 0.4 -or [math]::Abs($p.y-$q.y) -gt 0.4) { return $false }
    foreach ($person in $p,$q) {
        if ($person.seated -ne ($Mode -ne 'Walking') -or $person.carrying -ne $Hook) { return $false }
    }
    if ($Mode -eq 'Walking') { return (Test-FieldRendered $p) -and (Test-FieldRendered $q) }
    if ($Mode -eq 'Driving') { return $Pair.Host.current -ne $Pair.Guest.current }
    if ($Pair.Host.current -ne $Pair.Guest.current) { return $false }
    foreach ($view in $Pair.Host,$Pair.Guest) {
        $truck=$view.cars | Where-Object owner -eq $Pair.Host.me
        $driver=Get-FieldPerson $view $Pair.Host.me
        $rider=Get-FieldPerson $view $guestId
        $spacing=Get-FieldDistanceM $driver $rider
        if ($truck.id -ne $Pair.Host.current -or !$driver.seated -or $spacing -lt 0.45 -or $spacing -gt 1.4 -or
            (Get-FieldDistanceM $truck $rider) -gt 1.5) { return $false }
    }
    return $true
}
function Test-FieldParked($Pair) {
    if (!$Pair) { return $false }
    foreach ($v in $Pair.Host,$Pair.Guest) {
        if ($v.cars.Count -ne 2 -or $v.cars.Where({$_.speed -gt 0.12}).Count) { return $false }
    }
    return $true
}
function Test-FieldStill($Before,$After,[int]$Owner) {
    foreach ($role in 'Host','Guest') {
        $a=$Before[$role].cars | Where-Object owner -eq $Owner
        $b=$After[$role].cars | Where-Object owner -eq $Owner
        if (!$a -or !$b -or $a.id -ne $b.id -or (Get-FieldDistanceM $a $b) -gt 0.25) { return $false }
    }
    return $true
}

function Invoke-FieldSurvey([string]$Dir) {
    $pair=Wait-FieldFact $Dir 'two parked drivers before the stock survey' { param($s)
        (Test-FieldParked $s) -and (Test-FieldSpawn $s)
    }
    $requested=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    [IO.File]::WriteAllText("$Dir/survey","$requested")
    $null=Wait-FieldFact $Dir 'both stock surveys' { param($s)
        [IO.File]::Exists("$Dir/Host.survey.json") -and [IO.File]::Exists("$Dir/Guest.survey.json") -and
            (Test-FieldParked $s) -and (Test-FieldSpawn $s)
    }
    $result=[ordered]@{}
    foreach ($side in 'Host','Guest') {
        $result[$side]=Get-DriverSurvey $Dir $pair[$side] $requested
    }
    return $result
}

function Get-SurveySummary($Drivers) {
    $summary=[ordered]@{}
    foreach ($side in 'Host','Guest') {
        $driver=$Drivers[$side]
        $eligible=@($driver.sockets | Where-Object eligible -gt 0)
        $summary[$side]=[ordered]@{
            truck=$driver.truck; rangeM=$driver.range; attached=$driver.cable.attached; disabled=$driver.disabled
            sockets=$driver.sockets.Count; treesLoaded=$driver.treesLoaded; socketsWithClearTrees=$eligible.Count
            anchorsAvailable=$driver.inventory.available; anchorsEquipped=$driver.inventory.equipped
            itemId=$driver.inventory.anchorItem; tools=$driver.inventory.items; placed=$driver.portable.id
        }
    }
    return $summary
}

# Match the foreground window and Hill Crew's native input state. Never activate
# a window here. A tester picks a player and retains the keyboard at all times.
function Test-FieldFocus($Pair,[ValidateSet('Host','Guest')][string]$Role) {
    if (!$Pair) { return $false }
    $other=if ($Role -eq 'Guest') { 'Host' } else { 'Guest' }
    $active=$Pair[$Role]; $idle=$Pair[$other]
    return ($active.focus -and !$active.paused -and $active.inputMap -cin 'Driving','UIWithCameraZoomAndOrbit' -and
        !$idle.focus -and $idle.paused -and $idle.inputMap -ceq 'No focus')
}
function Test-FieldSelection($Pair,[string]$Role,[bool]$Walking) {
    if (!(Test-FieldRigs $Pair) -or !(Test-FieldFocus $Pair $Role) -or !(Test-FieldParked $Pair)) { return $false }
    $other=if ($Role -eq 'Guest') { 'Host' } else { 'Guest' }
    $idle=$Pair[$other]
    $maps=@($idle.maps)
    $driving=($maps.Count -eq 1 -and $maps[0] -ceq 'Driving') -or
        ($maps.Count -eq 2 -and $maps[0] -ceq 'GameHasNoFocus' -and $maps[1] -ceq 'Driving')
    if ($idle.relaying -isnot [bool] -or !$idle.relaying -or
        $idle.peerWindow -isnot [bool] -or !$idle.peerWindow -or !$driving -or
        $idle.drivingMapActive -isnot [bool] -or !$idle.drivingMapActive -or
        $idle.underlyingMap -cne $maps[0] -or $idle.toolsActive -ne $false) { return $false }
    $owner=$Pair[$Role].me
    foreach ($view in $Pair.Host,$Pair.Guest) {
        $onFoot=$Walking -and $view.me -eq $owner
        if ($view.mode -cne $(if ($onFoot) { 'Walking' } else { 'Driving' })) { return $false }
        foreach ($person in $view.people) {
            if ($person.seated -ne !($Walking -and $person.owner -eq $owner)) { return $false }
        }
    }
    return $true
}
function Invoke-FieldFocus([string]$Dir,[switch]$MouseLook) {
    $look=[ordered]@{}
    foreach ($role in 'Guest','Host') {
        Write-Host "Select $role. Keep this window focused until the driver returns."
        $start=Wait-FieldFact $Dir "$role foreground controls" {
            param($s) Test-FieldSelection $s $role $false
        } 90
        Send-FieldAction $Dir $role exit
        $null=Wait-FieldFact $Dir "$role exit with other driver seated" {
            param($s) Test-FieldSelection $s $role $true
        }
        # A centered press and release must leave the reticle and eye live.
        Send-FieldAction $Dir $role focus-wheel
        $after=Wait-FieldFact $Dir "$role eye and free controls after Q" {
            param($s) Test-FieldSelection $s $role $true
        }
        if ($MouseLook) {
            Write-Host "Turn the $role view horizontally with the mouse after Q."
            $turned=Wait-FieldFact $Dir "$role mouse turn after Q" {
                param($s)
                if (!(Test-FieldSelection $s $role $true) -or $s[$role].pid -ne $after[$role].pid -or
                    $s[$role].atMs -le $after[$role].atMs -or $s[$role].me -ne $after[$role].me) { return $false }
                (Get-ViewDelta $after[$role].yaw $s[$role].yaw) -ge 2
            } 60
            $look[$role]=Get-ViewDelta $after[$role].yaw $turned[$role].yaw
        }
        Start-Sleep -Milliseconds 350
        Send-FieldAction $Dir $role return
        $end=Wait-FieldFact $Dir "$role return and controls" {
            param($s) Test-FieldSelection $s $role $false
        }
        foreach ($owner in $start.Guest.me,$start.Host.me) {
            if (!(Test-FieldStill $start $end $owner)) { throw 'A parked vehicle moved during the window switch.' }
        }
        Write-Host "$role controls verified."
    }
    return @{status='PASS';lookDegrees=$look;switchOrder='Guest,Host';pausedPeer=$true;peerRelayReady=$true;input='focused Unity keyboard';exitKey='E';returnKey='Ctrl+Home'}
}

function Wait-FieldFact([string]$Dir,[string]$Name,[scriptblock]$Accept,[int]$Timeout=8,[string]$ToolUser='') {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        if (Test-Path -LiteralPath "$Dir/stop") { throw 'Live exercise stopped.' }
        [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
        $pair=Get-FieldPair $Dir $ToolUser
        if ($pair -and (& $Accept $pair)) { return $pair }
        Start-Sleep -Milliseconds 145
    } while ($watch.Elapsed.TotalSeconds -lt $Timeout)
    throw "Live exercise did not confirm $Name."
}
function Test-FieldFocusKey([string]$Lines,[string]$Action) {
    $expected=switch -CaseSensitive ($Action) {
        'exit' { 'exit plain eKey' }
        'focus-wheel' { 'focus-wheel plain qKey' }
        'return' { 'return leftCtrlKey homeKey' }
        default { return $false }
    }
    return $Lines -cmatch "(?m)\bfocus binding $expected\r?$"
}
function Send-FieldAction([string]$Dir,[ValidateSet('Host','Guest')][string]$Role,
        [ValidateSet('exit','walk-forward','board','drive','reverse','pickup','cancel','return','focus-wheel',
            'walk-back','walk-left','walk-right','step-forward','step-back','step-left','step-right',
            'clip','plant','reel','payout','stop','detach','choose-anchor','confirm-anchor','cancel-tools','probe-ground','aim-rear','aim-own',
            'use','menu','winch-menu','tools','view','crouch','map','light','push','brake','unpark','grip','bed','sprint','stride','jump','vault','next','drop','pay',
            'radio-wheel','ignition-wheel','wheel-screens','choose-repair','repair-use','roof-align','roof-vault','grip-space','grip-nudge','spray-align','spray-park','bank-park')][string]$Action) {
    $mode=[IO.File]::ReadAllText("$Dir/mode.txt").Trim()
    if ($Action -cin 'roof-align','roof-vault' -and ($mode -cne 'Controls' -or ![IO.File]::Exists("$Dir/terrain") -or
        [IO.File]::ReadAllText("$Dir/terrain") -cne 'Roof' -or ![IO.File]::Exists("$Dir/watch") -or
        ![IO.File]::Exists("$Dir/live") -or [IO.File]::Exists("$Dir/stop"))) {throw 'Missing supervised roof pilot.'}
    if ($Action -ceq 'grip-nudge' -and ($mode -cne 'Controls' -or $Role -cne 'Guest' -or
        ![IO.File]::Exists("$Dir/grip-hang") -or !(Test-GripHangMarker $Dir))) { throw 'No supervised high grip.' }
    if ($Action -ceq 'grip-space' -and ($mode -cne 'Controls' -or $Role -cne 'Guest' -or
        !(Test-GripLoadMarker $Dir))) { throw 'No marked guest grip stance.' }
    if ($Action -ceq 'wheel-screens') {
        if ($mode -cne 'Controls' -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
            ![IO.File]::Exists("$Dir/wheel-screens") -or [IO.File]::ReadAllText("$Dir/wheel-screens") -cne $Role) {
            throw 'Wheel screens require the designated walker in a dedicated supervised pair.'
        }
    }
    if ($Action -cin 'radio-wheel','ignition-wheel') {
        $marker=if ($Action -ceq 'radio-wheel') { 'radio' } else { 'ignition' }
        if ($mode -cne 'Controls' -or ![IO.File]::Exists("$Dir/$marker") -or
            ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch")) {
            throw 'Cabin wheel input requires an armed supervised Controls run.'
        }
    }
    if ($mode -cne 'Controls' -and $Action -cin 'use','menu','winch-menu','tools','view','crouch','map','light','push','brake','grip','bed','sprint','stride','jump','vault','next','drop','pay') {
        throw 'Contextual controls require the supervised Controls exercise.'
    }
    $repairAction=$Action -cin 'choose-repair','repair-use'
    if ($repairAction -and ($mode -cne 'Controls' -or !(Test-FieldRepairArm $Dir $Role))) {
        throw 'A supervised disposable repair trial is required.'
    }
    $tools=$repairAction -or $Action -cin 'choose-anchor','confirm-anchor','cancel-tools','probe-ground','aim-rear','aim-own'
    if (($Action -ceq 'aim-rear' -and $mode -cnotin 'Rescue','Controls') -or
        ($Action -ceq 'aim-own' -and $mode -cne 'Controls') -or
        ($Action -ceq 'probe-ground' -and $mode -cne 'RescueGround') -or
        ($mode -ceq 'RescueGround' -and $Action -cnotin 'exit','plant','choose-anchor','probe-ground','cancel-tools')) {
        throw 'No such control in this exercise.'
    }
    $snapshot=if ($tools -or $Action -ceq 'use') { Get-FieldPair $Dir $Role } else { Get-FieldPair $Dir }
    if ($Action -ceq 'bank-park' -and ($mode -cne 'Controls' -or $Role -cne 'Host' -or
        ![IO.File]::Exists("$Dir/impact-before.json") -or [IO.File]::ReadAllText("$Dir/bank-stop") -cne 'south' -or
        !(Test-BankParkRequest $snapshot))) {throw 'A released rider and neutral bank driver are required.'}
    if ($Action -ceq 'spray-park' -and ($mode -cne 'Controls' -or $Role -cne 'Host' -or
        ![IO.File]::Exists("$Dir/spray-before.json") -or [IO.File]::ReadAllText("$Dir/spray") -cne 'Host' -or
        !(Test-SprayParkRequest $snapshot))) {throw 'No coasting spray driver to park.'}
    if ($Action -ceq 'spray-align' -and ($mode -cne 'Controls' -or $Role -cne 'Host' -or
        ![IO.File]::Exists("$Dir/spray-lane.json") -or [IO.File]::Exists("$Dir/spray-before.json") -or
        [IO.File]::ReadAllText("$Dir/spray") -cne 'Host' -or !(Test-FieldParked $snapshot) -or
        !(Test-ControlMount $snapshot.Host Driving $true) -or !(Test-ControlMount $snapshot.Guest Driving $true))) {
        throw 'Approach requires the scoped spray marker and both parked drivers.'
    }
    if ($Action -cin 'aim-rear','aim-own' -and (!$snapshot -or $snapshot[$Role].state -cne 'StatePortableWinchAnchorPositioning')) {
        throw 'Aiming requires the stock placement preview.'
    }
    if ($Action -ceq 'use' -and $snapshot -and $snapshot[$Role].state -cne 'StateGame') {
        if ($snapshot[$Role].state -cne 'StatePortableWinchAnchorPositioning') { throw 'Use requires gameplay or a placement preview.' }
        $tools=$true
    }
    if ($Action -ceq 'unpark') {
        $peer=if ($Role -ceq 'Host') {'Guest'} else {'Host'}
        if ($mode -cne 'Controls' -or ![IO.File]::Exists("$Dir/brake") -or
            ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
            !(Test-BrakeClearPair $snapshot $peer $Role -ParkedByDriver)) {
            throw 'Only an observed parked driver with a passenger can release the stock brake.'
        }
    }
    if ($tools -and (!$snapshot -or $mode -cnotin 'Rescue','RescueGround','Controls' -or
        $snapshot[$Role].mode -cne 'Walking' -or !$snapshot[$Role].tools.active)) {
        throw 'No active stock tool screen for the walking operator.'
    }
    if ($repairAction -and !(Test-RepairInput $snapshot $Role $Action)) {
        throw 'The requested repair no longer matches the stock control.'
    }
    if ($Action -ceq 'focus-wheel' -and ($mode -cne 'Verify' -or !$snapshot -or
        !(Test-FieldSelection $snapshot $Role $true))) { throw 'The focused walker must be outside.' }
    $permitted=$mode -cin 'Exercise','Rescue','RescueGround','Controls' -or
        ($mode -ceq 'FocusedRescue' -and (Test-FieldFocus $snapshot $Role)) -or
        ($mode -ceq 'Verify' -and $Action -cin 'exit','focus-wheel','return' -and
        (Test-FieldFocus $snapshot $Role))
    if (!$permitted -or (Test-Path -LiteralPath "$Dir/stop") -or !$snapshot) { throw 'Game pair unavailable for automated input.' }
    $log="$Dir/$Role.log"
    $before=[IO.FileInfo]::new($log).Length
    $pending="$Dir/$Role.tmp"
    [IO.File]::WriteAllText($pending,$Action)
    [IO.File]::Move($pending,"$Dir/$Role.request")
    $wait=[Diagnostics.Stopwatch]::StartNew()
    while ($wait.Elapsed.TotalSeconds -lt 6) {
        Start-Sleep -Milliseconds 120
        $stream=[IO.File]::Open($log,'Open','Read','ReadWrite')
        try {
            $stream.Position=$before
            $reader=[IO.StreamReader]::new($stream)
            try { $lines=$reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        if ($lines -match "check $Action released") {
            if ($mode -ceq 'Verify' -and !(Test-FieldFocusKey $lines $Action)) {
                throw "The $Role game did not verify the expected $Action binding."
            }
            return
        }
        if ($lines -match 'check .*missed|check .*cancelled|check rejected') { break }
    }
    throw "The $Role game did not complete and release $Action."
}
function Invoke-FieldDrive([string]$Dir,[ValidateSet('Host','Guest')][string]$Role,[switch]$Reverse) {
    $before=Wait-FieldFact $Dir 'two stationary vehicles' { param($s) Test-FieldParked $s }
    foreach ($side in 'Host','Guest') {
        $before[$side] | ConvertTo-Json -Compress -Depth 8 | Set-Content -LiteralPath "$Dir/$side-before-$Role.json"
    }
    if ($Reverse) { Send-FieldAction $Dir $Role reverse }
    else { Send-FieldAction $Dir $Role drive }
    $after=Wait-FieldFact $Dir "$Role drive and stop" {
        param($s)
        $s[$Role].atMs -gt ($before[$Role].atMs + 1750) -and (Test-FieldParked $s)
    } 18
    $other=if ($Role -eq 'Host') { 'Guest' } else { 'Host' }
    if (!(Test-FieldStill $before $after $before[$other].me)) { throw 'The parked vehicle moved too.' }
    if ($Role -eq 'Host') {
        if (!(Test-FieldActor $after Riding)) { throw 'Passenger did not stay in the moving truck.' }
        foreach ($side in 'Host','Guest') {
            $start=Get-FieldPerson $before[$side] $before.Guest.me
            $finish=Get-FieldPerson $after[$side] $before.Guest.me
            if ((Get-FieldDistanceM $start $finish) -lt 2) { throw 'Passenger displacement not confirmed.' }
        }
    }
    return Compare-FieldRun $Dir $Role
}

function Invoke-FieldExercise([string]$Dir) {
    $start=Wait-FieldFact $Dir 'parked drivers at the cabin' { param($s)
        (Test-FieldParked $s) -and (Test-FieldActor $s Driving)
    }
    $sw=[Diagnostics.Stopwatch]::StartNew()
    Send-FieldAction $Dir Guest exit
    # Rotate the direction into the actual camera frame, including the
    # new eye view and the turning phase after an exit from a moving rig.
    $walking=Wait-FieldFact $Dir 'guest on foot and settled exit camera' { param($s)
        (Test-FieldActor $s Walking) -and $s.Guest.atMs -gt $start.Guest.atMs+1200 -and
            $null -ne $s.Guest.yaw -and [double]::IsFinite($s.Guest.yaw)
    }
    $from=Get-FieldPerson $walking.Guest $walking.Guest.me
    $toward=$walking.Guest.cars | Where-Object owner -eq $walking.Host.me
    $step=Get-RescueStep $from $toward $walking.Guest.yaw
    Send-FieldAction $Dir Guest $step
    $walk=Wait-FieldFact $Dir 'replicated walking motion' { param($s)
        # The remote pose can cross 1 m while the paired local snapshot still reads 0.99 m.
        (Test-FieldActor $s Walking) -and
            (Get-FieldDistanceM $from (Get-FieldPerson $s.Host $s.Guest.me)) -gt 1 -and
            (Get-FieldDistanceM $from (Get-FieldPerson $s.Guest $s.Guest.me)) -gt 1
    }
    $distance=Get-FieldDistanceM $from (Get-FieldPerson $walk.Guest $walk.Guest.me)
    Send-FieldAction $Dir Guest board
    $seated=Wait-FieldFact $Dir 'guest directly in the host passenger seat' { param($s) Test-FieldActor $s Riding }
    Send-FieldAction $Dir Guest drive
    $still=Wait-FieldFact $Dir 'passenger input without driving' { param($s)
        $s.Guest.atMs -gt $seated.Guest.atMs + 1600 -and $s.Guest.samples -gt $seated.Guest.samples -and
            (Test-FieldActor $s Riding) -and (Test-FieldParked $s)
    }
    foreach ($owner in $start.Host.me,$start.Guest.me) {
        if (!(Test-FieldStill $start $still $owner)) { throw 'Passenger moved a vehicle.' }
    }
    $hostDrive=Invoke-FieldDrive $Dir Host
    [IO.File]::SetLastWriteTimeUtc("$Dir/watch",[DateTime]::UtcNow)
    Send-FieldAction $Dir Guest exit
    $null=Wait-FieldFact $Dir 'passenger exit' { param($s) Test-FieldActor $s Walking }
    Send-FieldAction $Dir Guest pickup
    $null=Wait-FieldFact $Dir 'carried hook on both players' { param($s) Test-FieldActor $s Walking $true }
    Send-FieldAction $Dir Guest cancel
    $null=Wait-FieldFact $Dir 'hook cancelled on both players' { param($s) Test-FieldActor $s Walking }
    Send-FieldAction $Dir Guest return
    $null=Wait-FieldFact $Dir 'return to the original truck' { param($s)
        (Test-FieldActor $s Driving) -and $s.Guest.current -eq $start.Guest.current
    }
    $guestDrive=Invoke-FieldDrive $Dir Guest
    $end=Wait-FieldFact $Dir 'two independent drivers' { param($s) Test-FieldActor $s Driving }
    if ($start.Host.pid -ne $end.Host.pid -or $start.Guest.pid -ne $end.Guest.pid) { throw 'Pair changed during verification.' }
    return [ordered]@{
        status='PASS'; area=$hostDrive.area; walkM=[math]::Round($distance,2); rideM=$hostDrive.metres
        guestDriveM=$guestDrive.metres; dynamicBodies=$hostDrive.serverDynamicBodies
        maxGapM=[math]::Max($hostDrive.maxGapM,$guestDrive.maxGapM)
        directBoarding=$true; passengerCannotDrive=$true; hookPickupCancel=$true; returnHome=$true
        loadedWinch='UNRUN'; online='UNRUN'; routeSeconds=[int]$sw.Elapsed.TotalSeconds
    }
}
