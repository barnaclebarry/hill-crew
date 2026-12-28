#Requires -Version 7.2
# The cancelled Q preview supplies the stock eyelet without changing any
# attachment. Placement, pickup and attachment all use real game inputs.
function Start-CarryAnchor([string]$Dir,$Plan,$Survey,$Start) {
    $walker=$Plan.walker
    $driver=$Plan.driver
    if (!$Plan.directUse -or $walker -eq $driver -or !(Test-PickerStart $Start $walker $driver) -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') {
        throw 'A carried anchor requires a supervised walker and a separate parked driver.'
    }
    $Plan.tag='carry-anchor'
    $Plan.requests=$Start[$walker].picker.requests
    $Plan.peerCharges=$Start[$driver].tools.charges
    $Plan.peerPlacements=$Start[$driver].tools.placements
    $placed=Invoke-PickerEquipment $Dir $Plan $Start
    Set-AnchorPlan $Plan $Survey $placed
    $preview=Select-PickerPoint $Dir $Plan
    $target=Get-PickerChoice $preview[$walker] $Plan
    if (!$target -or $target.kind -cne 'Portable' -or $target.objectId -ne $Plan.anchor -or
        $Plan.anchor -le 0 -or !(Test-RescuePoint $target.end) -or
        !(Test-PickerEquipment $preview $Plan $true)) { throw 'No registered portable eyelet.' }
    Save-RescueCheckpoint $Dir 'carry-anchor-preview' $preview
    Send-FieldAction $Dir $walker menu
    $closed=Wait-PickerPage $Dir $Plan Closed
    if (!(Test-PickerIdle $preview[$walker] $closed[$walker]) -or !(Test-PlacementStock $closed $Plan $true)) {
        throw 'Cancelling the portable target changed stock, registry or cable.'
    }
    $Plan.end=$target.end
    Save-RescueCheckpoint $Dir 'carry-anchor-cancelled' $closed
    Save-RescueCheckpoint $Dir 'anchor-plan' $Plan
    return [ordered]@{owner=$Plan.people[$walker];item=$Plan.item;anchor=$Plan.anchor;cancel='PASS'
        place='PASS';repeat='unavailable';preview='cancelled';replacement='UNRUN';rejectedTerrain='UNRUN'}
}

function Complete-CarryAnchor([string]$Dir,$Plan,$Start) {
    $done=Get-FieldPair $Dir
    if (!(Test-ReleasedPair $done $Plan) -or !(Test-PlacementStock $done $Plan $true) -or
        $done[$Plan.walker].picker.requests -ne $Plan.requests) { throw 'Anchor, charge or cable changed after X.' }
    foreach ($role in 'Host','Guest') {
        $events=@(Read-PickerActions $Dir $Plan $role $Start $done)
        $id=Assert-PickerActions $events $Plan $role -Carried
        if ($role -eq 'Host') { $sequence=$id }
        elseif ($sequence -ne $id) { throw 'Different E clip decisions on the two peers.' }
    }
    return $sequence
}

function Test-CarryOffer($Pair,$Plan,[bool]$Holding) {
    if (!(Test-RescueWalker $Pair $Plan $Holding)) { return $false }
    $v=$Pair[$Plan.walker]
    $p=$v.picker
    $o=$v.offer
    $expectedId=if ($Holding -and $Plan.anchor) { $Plan.anchor } else { 0 }
    if ($Plan.anchor -and (!$Plan.directUse -or $Plan.anchor -le 0 -or
        !(Test-PickerEquipment $Pair $Plan $true) -or $p.requests -ne $Plan.requests)) { return $false }
    if ($v.state -cne 'StateGame' -or $v.paused -ne $false -or $v.tools.active -ne $false -or
        $v.view.first -ne $true -or $p.stage -cne 'Closed' -or $p.awaiting -ne $false -or
        $p.carrying -ne $Holding -or $o.truck -ne $Plan.truck -or $o.generation -ne $Plan.generation -or
        $o.socket -ne $Plan.socket -or $o.seat -ne 0 -or $o.objectId -ne $expectedId -or !(Test-RescuePoint $o)) {
        return $false
    }
    # An E action must be backed by exactly one painted, textured target.
    # Compare the same physical location even when static objects have no ID.
    $aimed=@($v.rings | Where-Object style -CEQ 'Aimed')
    if ($aimed.Count -ne 1) { return $false }
    $ring=$aimed[0]
    if ($ring.textured -ne $true -or $ring.depth -le 0 -or $ring.truck -ne $o.truck -or
        $ring.generation -ne $o.generation -or $ring.socket -ne $o.socket -or $ring.kind -cne $o.kind -or
        $ring.type -cne $o.type -or $ring.objectId -ne $o.objectId -or !(Test-RescuePoint $ring.world) -or
        (Get-RescueDistance $o $ring.world) -gt $(if ($Holding) {0} else {.04})) { return $false }
    if ($Holding -and $Plan.anchor) {
        return ($o.kind -ceq 'Clip' -and $o.type -ceq 'Portable' -and $o.prompt -cmatch '^E +clip ground anchor$' -and
            (Test-TargetInReach $v $Plan) -and (Test-RescuePoint $v.hook.hand) -and (Test-RescuePoint $v.hook.end) -and
            (Test-RescuePoint $p.hand) -and (Get-RescueDistance $o $p.hand) -le 1.5 -and
            (Get-RescueDistance $o $Plan.end) -le .002 -and (Get-RescueDistance $o $v.hook.end) -eq 0)
    }
    if ($Holding) {
        # The tree's coordinates are its identity. The reach check alone allows
        # a nearby point within the stock cable readback tolerance.
        $prompt=if ($Plan.standing) { '^E +clip tree$' }
                elseif ($Plan.standing -is [bool]) { '^E +clip stump$' }
                else { '^E +clip (tree|stump)$' }
        return ($o.kind -ceq 'Clip' -and $o.type -ceq 'Tree' -and $o.prompt -cmatch $prompt -and
            (Test-TargetInReach $v $Plan) -and (Get-RescueDistance $o $Plan.end) -eq 0 -and
            (Get-RescueDistance $o $v.hook.end) -eq 0)
    }
    $label="(?:P$($Plan.owner)|Truck $($Plan.truck))"
    $slots=@($p.sockets | Where-Object { $_.truck -eq $Plan.truck -and $_.index -eq $Plan.socket })
    return ($o.kind -ceq 'TakeHook' -and $o.type -ceq 'None' -and
        $o.prompt -cmatch "^E +take $label hook $($Plan.socket)$" -and
        $slots.Count -eq 1 -and $slots[0].generation -eq $Plan.generation -and $slots[0].owner -eq $Plan.owner -and
        (Get-RescueDistance $o $Plan.origin) -le .2 -and (Get-RescueDistance $o $slots[0].position) -le .2 -and
        (Get-RescueDistance $p.hand $slots[0].position) -le 1.5)
}

function Invoke-CarryUse([string]$Dir,$Plan,[ValidateSet('Pickup','Clip')][string]$Step) {
    $walker=$Plan.walker
    $holding=$Step -eq 'Clip'
    $goal=if ($holding) { $Plan.end } else { $Plan.origin }
    if (!$Step -or ($Plan.anchor -and (!$Plan.directUse -or $Plan.anchor -le 0 -or
        $Plan.walker -eq $Plan.driver -or !(Test-RescuePoint $Plan.basePoint))) -or !(Test-RescuePoint $goal) -or $Plan.socket -lt 1 -or $Plan.generation -lt 1 -or
        $Plan.truck -lt 1 -or $Plan.owner -ne $Plan.people[$Plan.driver]) { throw 'Invalid E recovery plan.' }
    # Turning in eye view moves the hand. Require the right carry before
    # looking, but assess final reach only after the view has settled.
    $prior=Wait-FieldFact $Dir "$walker ready to aim for $Step" { param($s)
        (Test-RescueWalker $s $Plan $holding) -and $s[$walker].view.first -eq $true -and
            $s[$walker].picker.stage -ceq 'Closed'
    }
    $aim=Invoke-ViewAim -Run $Dir -Role $walker -World @($goal.x,$goal.y,$goal.z)
    $camera=$prior[$walker].view
    if ($aim.role -cne $walker -or $aim.step -cne 'Aim' -or $aim.mode -cne 'Walking' -or
        $aim.truck -ne $Plan.home -or $aim.truck -ne $camera.truck -or $aim.generation -ne $camera.generation -or
        $null -eq $aim.aimError -or ![double]::IsFinite($aim.aimError) -or
        $aim.aimError -lt 0 -or $aim.aimError -gt .5) { throw "Invalid $Step aim trace." }
    # Wait beyond the offer polling interval twice. Never act on a repeated
    # snapshot, a different label, or a different endpoint.
    foreach ($sample in 1,2) {
        $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+120
        $reading=Wait-FieldFact $Dir "$walker fresh E $Step offer" { param($s)
            foreach ($side in 'Host','Guest') {
                if ($s[$side].atMs -lt $after -or $s[$side].atMs -lt $prior[$side].atMs+100 -or
                    $s[$side].tick -le $prior[$side].tick) { return $false }
            }
            $sample -eq 2 -or (Test-CarryOffer $s $Plan $holding)
        }
        $view=$reading[$walker]
        if ($view.view.truck -ne $aim.truck -or $view.view.generation -ne $aim.generation -or
            ($sample -eq 2 -and !(Test-CarryOffer $reading $Plan $holding))) { throw "Lost the E $Step target." }
        if ($sample -eq 1) { $first=$view }
        $prior=$reading
    }
    $o=$view.offer
    if ($first.offer.prompt -cne $o.prompt -or (Get-RescueDistance $first.offer $o) -gt .2) {
        throw "E $Step offer changed before use."
    }
    Send-FieldAction $Dir $walker use
    $report=[ordered]@{step=$Step; owner=$Plan.owner; truck=$o.truck; generation=$o.generation; socket=$o.socket; kind=$o.kind
        type=$o.type; objectId=$o.objectId; aimError=$aim.aimError; prompt=$o.prompt; trace=$aim.trace
        picture=$aim.picture; firstTick=$first.tick; lastTick=$view.tick; textured=$true}
    if ($holding) {
        $report.point=if ($Plan.anchor) { 'Portable' } elseif ($o.prompt -cmatch '^E +clip tree$') { 'Standing' } else { 'Stump' }
        $report.end=$view.hook.end
        $report.handM=Get-RescueDistance $view.hook.hand $view.hook.end
    }
    return $report
}
