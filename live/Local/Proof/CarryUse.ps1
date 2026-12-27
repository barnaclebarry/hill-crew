#Requires -Version 7.2
# Supervised Controls tree route. Rescue verifies the resulting carry or cable.
function Test-CarryOffer($Pair,$Plan,[bool]$Holding) {
    if (!(Test-RescueWalker $Pair $Plan $Holding)) { return $false }
    $v=$Pair[$Plan.walker]
    $p=$v.picker
    $o=$v.offer
    if ($v.state -cne 'StateGame' -or $v.paused -ne $false -or $v.tools.active -ne $false -or
        $v.view.first -ne $true -or $p.stage -cne 'Closed' -or $p.awaiting -ne $false -or
        $p.carrying -ne $Holding -or $o.truck -ne $Plan.truck -or $o.generation -ne $Plan.generation -or
        $o.socket -ne $Plan.socket -or $o.seat -ne 0 -or $o.objectId -ne 0 -or !(Test-RescuePoint $o)) {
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
    if (!$Step -or $Plan.anchor -or !(Test-RescuePoint $goal) -or $Plan.socket -lt 1 -or $Plan.generation -lt 1 -or
        $Plan.truck -lt 1 -or $Plan.owner -ne $Plan.people[$Plan.driver]) { throw 'Invalid tree recovery plan.' }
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
        $report.point=if ($o.prompt -cmatch '^E +clip tree$') { 'Standing' } else { 'Stump' }
        $report.end=$view.hook.end
        $report.handM=Get-RescueDistance $view.hook.hand $view.hook.end
    }
    return $report
}
