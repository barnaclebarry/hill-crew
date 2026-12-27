#Requires -Version 7.2
# Supervised cabin exercise only. Use current Fusion poses to choose the next
# fixed Unity key. No game object is placed, rotated or moved by the observer.
. "$PSScriptRoot/Load.ps1"
. "$PSScriptRoot/Placement.ps1"
. "$PSScriptRoot/Ride.ps1"
function Test-RescuePoint($Point) {
    if (!$Point) { return $false }
    foreach ($axis in 'x','y','z') {
        $value=$Point[$axis]
        if (($value -isnot [long] -and $value -isnot [double] -and $value -isnot [int]) -or
            ![double]::IsFinite($value)) { return $false }
    }
    return $true
}

function Get-RescueDistance($A,$B) {
    if (!(Test-RescuePoint $A) -or !(Test-RescuePoint $B)) { throw 'Missing physical endpoint.' }
    $x=$A.x-$B.x; $y=$A.y-$B.y; $z=$A.z-$B.z
    return [math]::Sqrt($x*$x+$y*$y+$z*$z)
}

function Get-RescueCar($View,$Plan) {
    $cars=@($View.cars | Where-Object { $_.owner -eq $Plan.owner -and $_.id -eq $Plan.truck })
    if ($cars.Count -eq 1) { return $cars[0] }
}

function Test-RescuePair($Pair,$Plan) {
    if (!(Test-FieldRigs $Pair)) { return $false }
    if ($Plan.focusedWalker -and (!(Test-FieldFocus $Pair $Plan.walker) -or !$Pair[$Plan.driver].relaying)) { return $false }
    foreach ($side in 'Host','Guest') {
        $view=$Pair[$side]
        $car=Get-RescueCar $view $Plan
        if (!$car -or $view.run -cne $Plan.run -or $view.me -ne $Plan.people[$side] -or $view.pid -ne $Plan.pids[$side] -or
            $view.rig -isnot [Collections.IDictionary] -or ($view.rig.Values -contains $false) -or
            $car.local -ne ($side -eq $Plan.driver) -or ($side -eq 'Host' -and $car.kinematic -ne $false) -or
            $car.cable.generation -ne $Plan.generation -or $view.server -ne ($side -eq 'Host') -or
            $car.stock.cable.attached -isnot [bool] -or $view.cars.Count -ne 2) { return $false }
    }
    return ($Pair[$Plan.driver].mode -ceq 'Driving' -and $Pair[$Plan.driver].current -eq $Plan.truck)
}

function Test-RescueWalker($Pair,$Plan,[bool]$Holding) {
    if (!(Test-RescuePair $Pair $Plan) -or $Pair[$Plan.walker].mode -cne 'Walking') { return $false }
    $who=$Plan.people[$Plan.walker]
    $a=Get-FieldPerson $Pair.Host $who
    $b=Get-FieldPerson $Pair.Guest $who
    if ($a.seated -ne $false -or $b.seated -ne $false -or $a.carrying -ne $Holding -or $b.carrying -ne $Holding -or
        (Get-RescueDistance $a $b) -gt .4) { return $false }
    $hook=$Pair[$Plan.walker].hook
    return (!$Holding -or ($hook.carrying -and $hook.truck -eq $Plan.truck -and $hook.socket -eq $Plan.socket -and
        $hook.generation -eq $Plan.generation))
}

function Get-RescueStep($Position,$Goal,[double]$Yaw,$Tree=$null) {
    $angle=[math]::PI*$Yaw/180
    $dx=$Goal.x-$Position.x
    $dz=$Goal.z-$Position.z
    $right=$dx*[math]::Cos($angle)-$dz*[math]::Sin($angle)
    $forward=$dx*[math]::Sin($angle)+$dz*[math]::Cos($angle)
    $size=if ([math]::Max([math]::Abs($right),[math]::Abs($forward)) -gt 1.05) { 'walk' } else { 'step' }
    # Two nearby trunks can swap selection during a single long stride.
    # Sample the hand again after a short step before getting boxed in.
    if ($Tree -and (Get-FieldDistanceM $Position $Tree) -lt 2.5) { $size='step' }
    $direction=if ([math]::Abs($right) -gt [math]::Abs($forward)) {
        if ($right -gt 0) { 'right' } else { 'left' }
    } elseif ($forward -gt 0) { 'forward' } else { 'back' }
    return "$size-$direction"
}

function Test-TargetInReach($View,$Plan) {
    $h=$View.hook
    if (!$h.carrying -or $h.truck -ne $Plan.truck -or $h.generation -ne $Plan.generation -or
        $h.socket -ne $Plan.socket -or !$h.ready -or (Get-RescueDistance $h.hand $h.end) -gt 1.5) { return $false }
    if ($Plan.anchor) {
        return ($h.kind -ceq 'Portable' -and $h.objectId -eq $Plan.anchor -and (Test-AnchorRegistry $View $Plan))
    }
    return ($h.kind -ceq 'Tree' -and $h.objectId -eq 0 -and (Get-RescueDistance $h.end $Plan.end) -le .2)
}

function Move-RescueWalker([string]$Dir,$Plan,$Goal,[double]$Radius,[bool]$Holding,[switch]$Aim,[switch]$Board) {
    $role=$Plan.walker
    $tree=if ($Holding -and !$Plan.anchor) { $Plan.end }
    $stuck=0
    # Background tests can still use the gameplay map. A focus pause must
    # interrupt the walk before the obstruction counter sees a stationary pose.
    $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $ready={
        param($s)
        $v=$s[$role]
        if ($v.atMs -le $after -or !(Test-RescueWalker $s $Plan $Holding)) { return $false }
        if ($v.inputMap -cin 'GameHasNoFocus','No focus') { throw "$role walking interrupted by focus loss." }
        return ($v.paused -is [bool] -and (Test-PlacementMap $v))
    }
    $pair=Wait-FieldFact $Dir "$role ready for unpaused walking" $ready
    for ($i=0; $i -lt 24; $i++) {
        $view=$pair[$role]
        $person=Get-FieldPerson $view $view.me
        if ($Board -and (Test-BoardApproach $pair $Plan)) { return $pair }
        if ($Holding -and !$Plan.standing -and (Test-TargetInReach $view $Plan)) { return $pair }
        $near=(Get-FieldDistanceM $person $Goal) -le $Radius
        if ($near -and !$Aim) { return $pair }
        # Turning moves the hand by half a metre. Once the walker is on the
        # surveyed approach, use short steps toward the actual endpoint.
        $action=if ($near) {
            (Get-RescueStep $person $Plan.end $view.yaw).Replace('walk-','step-')
        } else { Get-RescueStep $person $Goal $view.yaw $tree }
        if ($Board) {
            $truck=Get-RescueCar $view $Plan
            if (Test-FrontTree $truck $Plan.end) { $action=Get-BoardStep $truck $person $Goal $view.yaw $stuck }
            elseif ($action -ne 'walk-forward') { $action=$action.Replace('walk-','step-') }
        }
        Send-FieldAction $Dir $role $action
        # The settled release sample also precedes the next pulse.
        $after=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+250
        $pair=Wait-FieldFact $Dir "$role unpaused after $action" $ready
        $next=Get-FieldPerson $pair[$role] $view.me
        if ($Board -and (Test-BoardApproach $pair $Plan)) { return $pair }
        if ((Get-FieldDistanceM $next $person) -lt .08) { $stuck++ } else { $stuck=0 }
        if ($stuck -ge 2 -and (!$Board -or $stuck -ge 3)) { throw "Walking route blocked at $action." }
    }
    throw 'Walking route did not converge.'
}

function Test-RescueClip($Pair,$Plan) {
    if (!(Test-RescueWalker $Pair $Plan $false)) { return $false }
    $id=0
    foreach ($view in $Pair.Host,$Pair.Guest) {
        $car=Get-RescueCar $view $Plan
        $line=$car.cable
        $stock=$car.stock.cable
        if ($Plan.anchor -and !(Test-AnchorRegistry $view $Plan)) { return $false }
        if (!$line.attached -or $line.id -le 0 -or $line.generation -ne $Plan.generation -or
            ($id -and $line.id -ne $id) -or ($Plan.cable -and $line.id -ne $Plan.cable) -or
            !(Test-StockAttachment $stock $Plan)) { return $false }
        $id=$line.id
    }
    $marker=if ($Plan.anchor) { 'rig-clip-portable' } else { 'rig-clip-tree' }
    return ($Pair[$Plan.driver].rig['rig-clip-direct'] -eq $true -and $Pair[$Plan.driver].rig[$marker] -eq $true)
}

function Save-RescueCheckpoint([string]$Dir,[string]$Stage,$Pair) {
    [IO.File]::WriteAllText("$Dir/$Stage.json",($Pair | ConvertTo-Json -Compress -Depth 10))
    Write-Host "Observed $Stage in both games."
}

function Get-TreeClearance($View,$Plan) {
    $car=Get-RescueCar $View $Plan
    $person=Get-FieldPerson $View $Plan.people[$Plan.walker]
    $socket=$car.stock.cable.socketLocal
    $tree=$car.stock.cable.end
    if ($Plan.anchor -or !(Test-RescuePoint $socket) -or $socket.z -lt 1 -or
        !(Test-RescuePoint $tree) -or !(Test-RescuePoint $person)) { throw 'Missing front cable geometry.' }
    # Reconstruct the live socket on the banked truck. Its local height also
    # contributes to X/Z through the truck's up axis (forward cross right).
    $f=$car.stock.facing
    $r=$car.stock.right
    $start=Get-RescueDoor $car $socket.x $socket.z
    $start.x+=$socket.y*($f.y*$r.z-$f.z*$r.y)
    $start.z+=$socket.y*($f.x*$r.y-$f.y*$r.x)
    $length=Get-FieldDistanceM $start $tree
    if ($length -lt 1) { throw 'No reliable front cable direction.' }
    $nx=($start.z-$tree.z)/$length
    $nz=($tree.x-$start.x)/$length
    $gap=($person.x-$start.x)*$nx+($person.z-$start.z)*$nz
    $side=[math]::Sign($gap)
    $distance=Get-FieldDistanceM $person $car
    $outward=$side*(($person.x-$car.x)*$nx+($person.z-$car.z)*$nz)
    # The close cabin tree leaves the walker alongside the front corner.
    # Stay on the same side of the line and never step back into that bumper.
    if ([math]::Abs($gap) -lt .02 -or ($outward -lt 0 -and $distance -lt 3.75)) {
        throw 'No clear step away from both the truck and the front cable.'
    }
    $goal=@{x=$person.x+$side*$nx;z=$person.z+$side*$nz}
    return @{side=$side;gap=[math]::Abs($gap);clear=([math]::Abs($gap) -ge .8 -and $distance -ge 3.05)
        step=(Get-RescueStep $person $goal $View.yaw)}
}

function Move-ClearOfTreeCable([string]$Dir,$Plan) {
    $pair=Wait-FieldFact $Dir 'stationary front cable' { param($s) Test-CableHold $s $Plan }
    $last=$null
    for ($i=0; $i -le 3; $i++) {
        $local=Get-TreeClearance $pair[$Plan.walker] $Plan
        $remote=Get-TreeClearance $pair[$Plan.driver] $Plan
        if ($local.side -ne $remote.side -or ($last -and
            ($local.side -ne $last.side -or $local.gap -lt $last.gap+.08))) {
            throw 'Walker crossed the cable, stalled or disagreed with the peer.'
        }
        if ($local.clear -and $remote.clear) { return $pair }
        if ($i -eq 3) { throw 'Walker did not clear the truck and cable.' }
        $last=$local
        Send-FieldAction $Dir $Plan.walker $local.step
        $released=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $pair=Wait-FieldFact $Dir 'both players clear after a short step' { param($s)
            $s.Host.atMs -gt $released+250 -and $s.Guest.atMs -gt $released+250 -and (Test-CableHold $s $Plan)
        }
    }
}

function New-RescuePlan($Pair,$Driver,$Survey,[switch]$Portable,[switch]$DirectUse,[switch]$Standing) {
    if ($Standing -and (!$DirectUse -or $Portable)) { throw 'A standing tree requires a supervised E recovery.' }
    $walker=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $world=$Survey[$Driver]
    $car=$Pair[$Driver].cars | Where-Object id -eq $world.truck
    if ($car.cable.generation -lt 1 -or $car.cable.attached -or $car.cable.id -ne 0) { throw 'No free driver readback.' }
    $plan=@{
        driver=$Driver; walker=$walker; owner=$world.owner; truck=$world.truck; generation=$car.cable.generation
        run=$Pair.Host.run; cable=0; people=@{Host=$Pair.Host.me;Guest=$Pair.Guest.me}
        pids=@{Host=$Pair.Host.pid;Guest=$Pair.Guest.pid}
    }
    if ($Portable) { return $plan }
    if (!$world.treesLoaded -or $world.disabled -or $world.cable.attached -or $world.truck -ne $Pair[$Driver].current -or
        $world.owner -ne $Pair[$Driver].me -or $world.range -le 0) { throw 'No detached stock driver winch.' }
    # Use the front point on the starter truck, chosen by its projected local
    # coordinates. Approach across the unobstructed space ahead of both trucks.
    $slot=$world.sockets | Sort-Object { $_.local.z } -Descending | Select-Object -First 1
    if (!$slot -or $slot.local.z -lt 1 -or [math]::Abs($slot.local.x) -gt .5 -or $world.facing.z -lt .9) {
        throw 'The parked vehicles do not match this cabin route.'
    }
    $trees=@($slot.trees | Where-Object {
        # FieldSurvey independently intersects native Winchable and Tree.
        # A trunk itself can stop the raw ray. This only chooses a walking
        # destination. The game must still validate the hook and offer E.
        $candidate=if ($Standing) {
            $_.standing -is [bool] -and $_.standing -and $_.inRange -is [bool] -and
                ($_.clear -or ($_.contact.isTerrain -eq $true -and $_.hitGap -gt 0 -and $_.hitGap -le .35))
        } else { $_.clear -and (!$DirectUse -or ($_.standing -is [bool] -and !$_.standing)) }
        $candidate -and $_.inRange -and !$_.moving -and $_.ground -and $_.distance -le $world.range -and
        $_.distance -gt 2 -and $_.end.z -gt $slot.position.z
    } | Sort-Object distance)
    if (!$trees.Count) { throw 'No reachable winchable tree ahead of the cabin.' }
    $tree=$trees[0]
    $near=@($slot.trees | Where-Object { (Get-RescueDistance $_.end $tree.end) -le .2 })
    if ($near.Count -ne 1) { throw 'Tree endpoint is ambiguous.' }
    $approach=$tree.ground.point
    if ($DirectUse) { $plan.standing=[bool]$Standing }
    if ($Standing) {
        # The surveyed ground lies directly on the cable. Stop a short step
        # to its side before aiming, away from the parked trucks (+Z).
        $length=Get-FieldDistanceM $slot.position $tree.end
        $dx=$tree.end.x-$slot.position.x
        $dz=$tree.end.z-$slot.position.z
        if ($length -lt 2 -or !(Test-RescuePoint $approach)) { throw 'No standing tree approach.' }
        $offset=if ($dx -lt 0) { -.8/$length } else { .8/$length }
        $approach=@{x=$approach.x-$dz*$offset; y=$approach.y; z=$approach.z+$dx*$offset}
    }
    return $plan+@{
        socket=$slot.index; origin=$slot.position; local=$slot.local; end=$tree.end; approach=$approach
    }
}

function Invoke-FieldRescue([string]$Dir,[string]$Driver,[string]$Until,[switch]$FocusedWalker,[switch]$InvalidGround,
        [switch]$DirectUse,[switch]$Standing) {
    if ($Standing -and (!$DirectUse -or $Until -eq 'Anchor')) { throw 'Use -Standing only with a supervised E tree recovery.' }
    if ($DirectUse -and ($FocusedWalker -or $InvalidGround -or $Until -notin 'Clip','Pull','Drive','Anchor' -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls')) { throw 'Direct use requires a supervised recovery.' }
    $stage='survey'
    try {
        $survey=Invoke-FieldSurvey $Dir
        $start=Get-FieldPair $Dir
        $useTool=$Until -in 'Portable','Anchor'
        $plan=New-RescuePlan $start $Driver $survey -Portable:$useTool -DirectUse:$DirectUse -Standing:$Standing
        $walker=$plan.walker
        $plan.home=$start[$walker].current
        $plan.focusedWalker=[bool]$FocusedWalker
        $plan.directUse=[bool]$DirectUse
        if ($FocusedWalker) {
            $stage='foreground selection'
            Write-Host "Select $walker and keep that window focused through the entire walking rescue."
            $start=Wait-FieldFact $Dir 'focused walker and background driver relay' { param($s)
                (Test-FieldSelection $s $walker $false) -and (Test-RescuePair $s $plan)
            } 90
        }
        [IO.File]::WriteAllText("$Dir/plan.json",($plan | ConvertTo-Json -Depth 6 -Compress))
        if (!(Test-RescuePair $start $plan)) { throw 'No matching crew and stock readback at the cabin.' }
        Save-RescueCheckpoint $Dir 'parked' $start
        $stage='exit'
        if ($DirectUse) {
            $null=Wait-FieldFact $Dir 'an E offer to leave the home truck' { param($s)
                $offer=$s[$walker].offer
                (Test-RescuePair $s $plan) -and $s[$walker].mode -ceq 'Driving' -and
                    $offer.kind -ceq 'Exit' -and $offer.truck -eq $plan.home -and $offer.prompt -cmatch '^E +get out$'
            }
            Send-FieldAction $Dir $walker use
        } else { Send-FieldAction $Dir $walker exit }
        $walking=Wait-FieldFact $Dir 'both walkers at the same exit' { param($s)
            $s[$walker].atMs -gt $start[$walker].atMs+1600 -and (Test-RescueWalker $s $plan $false)
        }
        $carryAnchor=$DirectUse -and $Until -eq 'Anchor'
        if ($carryAnchor) {
            $stage='Q Tools placement and cancelled anchor preview'
            $portable=Start-CarryAnchor $Dir $plan $survey $walking
            $walking=Get-FieldPair $Dir
        } elseif ($useTool) {
            $stage='portable placement'
            $portable=Invoke-PortableTrial $Dir $plan $survey -InvalidGround:$InvalidGround -Rear:($Until -eq 'Anchor')
            if ($Until -eq 'Portable') {
                return [ordered]@{driver=$Driver; operator=$walker; portable=$portable; tree='UNRUN'; online='UNRUN'}
            }
            $stage='rear socket for placed anchor'
            $walking=Get-FieldPair $Dir
            Set-AnchorPlan $plan $survey $walking
            [IO.File]::WriteAllText("$Dir/anchor-plan.json",($plan | ConvertTo-Json -Depth 6 -Compress))
        }
        else { $stage='front socket' }
        $from=Get-FieldPerson $walking[$walker] $walking[$walker].me
        $extent=$survey.Host.sockets+$survey.Guest.sockets | ForEach-Object { $_.position.z } | Measure-Object -Minimum -Maximum
        $aisle=if ($useTool) { $extent.Minimum-1.15 } else { $extent.Maximum+1.15 }
        $pickupZ=if ($useTool) { $plan.origin.z-.58 } else { $plan.origin.z+.58 }
        $null=Move-RescueWalker $Dir $plan @{x=$from.x;z=$aisle} .46 $false
        $null=Move-RescueWalker $Dir $plan @{x=$plan.origin.x;z=$aisle} .49 $false
        $null=Move-RescueWalker $Dir $plan @{x=$plan.origin.x;z=$pickupZ} .35 $false
        $null=Wait-FieldFact $Dir 'matching pickup on intended truck' { param($s)
            $pick=$s[$walker].hook
            (Test-RescueWalker $s $plan $false) -and $pick.truck -eq $plan.truck -and $pick.socket -eq $plan.socket
        }
        $stage='pickup'
        if ($DirectUse) {
            $pickup=Invoke-CarryUse -Dir $Dir -Plan $plan -Step Pickup
        } else { Send-FieldAction $Dir $walker pickup }
        $held=Wait-FieldFact $Dir 'verified matching hook' { param($s)
            (Test-RescueWalker $s $plan $true) -and $s[$walker].rig['rig-pickup']
        }
        Save-RescueCheckpoint $Dir 'carried' $held
        $stage=if ($useTool) { 'portable approach' } else { 'tree approach' }
        if (!$useTool) { $null=Move-RescueWalker $Dir $plan @{x=$plan.approach.x;z=$aisle} .49 $true }
        # A first-person turn also moves the hand. On the E route let the
        # aimed verifier demand physical reach twice after facing the tree.
        $radius=if ($Standing) { .38 } else { .55 }
        $null=Move-RescueWalker $Dir $plan $plan.approach $radius $true -Aim:(!$DirectUse)
        $aim=Wait-FieldFact $Dir 'matching stock approach' { param($s)
            (Test-RescueWalker $s $plan $true) -and ($DirectUse -or (Test-TargetInReach $s[$walker] $plan))
        }
        # A direct portable route already has the exact raised eyelet from
        # the cancelled Q preview. Never replace it with a nearby hover.
        if ($useTool -and !$carryAnchor) { $plan.end=$aim[$walker].hook.end }
        Save-RescueCheckpoint $Dir 'target' $aim
        $stage='attachment'
        if ($DirectUse) {
            $clip=Invoke-CarryUse -Dir $Dir -Plan $plan -Step Clip
        } else { Send-FieldAction $Dir $walker clip }
        $attached=Wait-FieldFact $Dir 'one matching cable and both physical endpoints' { param($s) Test-RescueClip $s $plan }
        $plan.cable=(Get-RescueCar $attached.Host $plan).cable.id
        if ($useTool) {
            $plan.anchorLocal=(Get-RescueCar $attached.Host $plan).stock.cable.end
            if (!(Test-RescueClip $attached $plan)) { throw 'Portable body-local endpoint differed between vehicles.' }
        }
        [IO.File]::WriteAllText("$Dir/cable-plan.json",($plan | ConvertTo-Json -Depth 6 -Compress))
        Save-RescueCheckpoint $Dir 'attached' $attached
        $summary=[ordered]@{ driver=$Driver; operator=$walker; truck=$plan.truck; cable=$plan.cable; socket=$plan.socket
            tree='PASS'; loadedWinch='UNRUN'; passengerDrive='UNRUN'; online='UNRUN' }
        if ($DirectUse) { $summary.directUse=[ordered]@{pickup=$pickup;clip=$clip} }
        if ($useTool) {
            $summary.tree='UNRUN'
            $portable.clip='PASS'
            $summary.portable=$portable
        }
        if ($Until -eq 'Clip') { return $summary }
        if (!$useTool) {
            $stage='step clear of the front cable'
            $cleared=Move-ClearOfTreeCable $Dir $plan
            Save-RescueCheckpoint $Dir 'cleared' $cleared
        }
        $stage='loaded winch'
        $summary.loadedWinch=Invoke-LoadedWinch $Dir $plan
        if ($carryAnchor) {
            $stage='carried anchor identity and consumption after release'
            $summary.portable.sequence=Complete-CarryAnchor $Dir $plan $start
            $summary.portable.reuse='PASS'
        }
        if ($FocusedWalker) { $summary.focusedWalker=$walker }
        if ($Until -eq 'Drive') {
            $stage='board, drive and return'
            $summary.passengerDrive=Invoke-RescueDrive $Dir $plan $survey
        }
        return $summary
    } catch {
        $failure=@{stage=$stage; failure=$_.Exception.Message; pair=(Get-FieldPair $Dir $walker)}
        [IO.File]::WriteAllText("$Dir/divergence.json",($failure | ConvertTo-Json -Depth 10 -Compress))
        throw "Rescue stopped at $stage. $($_.Exception.Message)"
    }
}
