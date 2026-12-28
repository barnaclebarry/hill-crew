#Requires -Version 7.2
# Shared reader for the same flushed snapshots used by the load trial. Pass
# ToMs from the final atomic snapshot when scoring an in-progress field run.
function Read-HandsTrial {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Dir,
        [Parameter(Mandatory)][ValidateSet('Host','Guest')][string]$Role,
        [long]$FromMs=0, [long]$ToMs=[long]::MaxValue
    )
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    $path = Join-Path $Dir "$Role.rescue.ndjson"
    if ((Get-Item -LiteralPath $path).Length -gt 64MB -or $FromMs -lt 0 -or $ToMs -lt $FromMs) {
        throw 'Invalid equipment trace range.'
    }
    $events = [Collections.Generic.List[object]]::new()
    $rows = [Collections.Generic.List[object]]::new()
    $before = $null
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if ($line -cnotmatch '"action":"(field|key|decision|control|PerformToolsMenuAction)"') { continue }
        if ($line -match '^\{[^{}]*"atMs":(\d+)' -and [long]$Matches[1] -lt $FromMs) { continue }
        $entry = $line | ConvertFrom-Json -AsHashtable -Depth 15
        $v = $entry.data
        if ($entry.action -cne 'field') {
            if ($entry.action -cin 'key','decision','control','PerformToolsMenuAction') { $events.Add($entry) }
            continue
        }
        if ($v.atMs -gt $ToMs) { break }
        if ($v.atMs -lt $FromMs) { continue }
        if ($v.mode -cne 'Walking') { $before=$v; continue }
        if ($entry.owner -ne $v.me -or $entry.pid -ne $v.pid -or $entry.run -cne $v.run -or
            $v.host -ne ($Role -eq 'Host') -or $entry.atMs -lt $v.atMs) {
            throw "Wrong $Role source for equipment trial."
        }
        if (!$v.hands -and $before) { $v['seatBefore']=$before }
        $before=$null
        $rows.Add($v)
        if ($v.atMs -eq $ToMs) { break }
    }
    # Keep every walking row, with nearby input and stock events where a
    # state change can straddle a render pass.
    foreach ($v in $rows) {
        $h=$v.hands
        if (!$h -or $v.state -ceq 'StateSelectTool' -or ($h.phase -ceq 'Held' -and $h.button -ceq 'Neutral' -and $h.releaseMm -lt 3.9)) {
            $v['handEvents']=@($events.Where({ $_.run -ceq $v.run -and $_.pid -eq $v.pid -and
                $_.owner -eq $v.me -and $_.atMs -ge $v.atMs-450 -and $_.atMs -le $v.atMs+200 }))
        }
        $v
    }
}

# Passive measurements only. The field runner binds the role, revision, DLL digest
# and fresh run. A saved trace may reproduce a regression but cannot grant a live pass.
function Measure-HandsTrial {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Rows,
        [switch]$RequireHook, [switch]$RequireIn, [switch]$RequireOut,
        [switch]$RequireRelease, [switch]$RequireMotor, [switch]$RequireNeutral,
        [switch]$RequireGate,
        # For prior trace analysis only. Legacy runs never earn a two-contact squeeze.
        [switch]$LegacyTrigger
    )
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    function Test-HandsNumber($Value) {
        return ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [single]) -and
            [double]::IsFinite($Value)
    }
    function Test-SeatChange($v,$next) {
        # The host can publish Walking after the seat skin was retired but
        # before the next walk tick. Require a real Exit and both sides of it.
        if ($v -isnot [Collections.IDictionary] -or !$v.Contains('seatBefore') -or !$next -or
            !$next.hands -or !$next.motion -or $v.motion -or $v.hook.carrying) { return $false }
        $prev=$v.seatBefore
        $person=@($prev.people.Where({ $_.owner -eq $v.me -and $_.seated -and $_.mesh }))
        $arrived=@($next.people.Where({ $_.owner -eq $v.me -and !$_.seated -and $_.mesh }))
        $key=@($v.handEvents.Where({ $_.action -ceq 'key' -and $_.data.key -ceq 'Exit' -and
            $_.data.Held -eq $true -and $_.atMs -le $v.atMs }))
        # On Guest an authoritative pose can render before the reliable
        # decision arrives. Allow one extra capture interval for that receipt
        # only. The missing sample still has to be a single empty seat edge.
        $receiptEnd=$next.atMs
        if ($v.host -is [bool] -and !$v.host -and $prev.host -eq $false -and $next.host -eq $false) {
            $receiptEnd=[math]::Min([long]$next.atMs+100,[long]$v.atMs+200)
        }
        $exit=@($v.handEvents.Where({ $_.action -ceq 'decision' -and $_.data.action -ceq 'Exit' -and
            $_.data.Sender -eq $v.me -and $_.data.Accepted -eq $true -and $_.data.truck -eq $prev.current -and
            $_.data.generation -eq $prev.view.generation -and $_.atMs -ge $prev.atMs -and $_.atMs -le $receiptEnd }))
        return $prev.run -ceq $v.run -and $prev.pid -eq $v.pid -and $prev.me -eq $v.me -and
            $next.run -ceq $v.run -and $next.pid -eq $v.pid -and $next.me -eq $v.me -and
            $prev.mode -cin 'Driving','Riding' -and $prev.crew -and $prev.both -and !$prev.paused -and
            $prev.atMs -lt $v.atMs -and $v.atMs -lt $next.atMs -and $next.atMs-$prev.atMs -le 350 -and
            $person.Count -eq 1 -and $arrived.Count -eq 1 -and !$v.people.Where({$_.owner -eq $v.me}) -and
            $key.Count -eq 1 -and $exit.Count -eq 1 -and $exit[0].atMs -ge $key[0].atMs -and
            $next.mode -ceq 'Walking' -and $next.crew -and $next.both -and !$next.paused -and
            $next.motion.frame -eq $next.hands.frame -and $next.hands.tool -ceq 'None' -and !$next.hands.loose
    }
    function Test-ToolsOpening($prev,$row,$next) {
        # Plant can open the stock menu one render before the pause and
        # action-map change. Prove that exact boundary, never an idle gap.
        if (!$prev -or !$next -or $row.state -cne 'StateSelectTool' -or
            $prev.state -cne 'StateGame' -or $prev.paused -or $prev.picker.stage -cne 'Radial' -or $prev.tools.active -or
            $row.picker.stage -cne 'Closed' -or !$row.tools.active -or $row.tools.screen -or
            $next.state -cne 'StateSelectTool' -or !$next.paused -or $next.picker.stage -cne 'Closed' -or
            !$next.tools.active -or $next.tools.screen -cne 'Tools' -or
            $prev.inputMap -cne 'UIWithCameraZoomAndOrbit' -or $row.inputMap -cne $prev.inputMap -or
            $next.inputMap -cne 'UIWithCameraZoomOrbitAndMouse' -or $row.current -le 0 -or $row.view.generation -le 0 -or
            $prev.atMs -ge $row.atMs -or $next.atMs -le $row.atMs -or $next.atMs-$prev.atMs -gt 350 -or
            $next.hands.frame -le $row.hands.frame -or $next.hands.ms -lt $row.hands.ms) { return $false }
        foreach ($v in $prev,$row,$next) {
            $h=$v.hands
            if ($v.run -cne $row.run -or $v.pid -ne $row.pid -or $v.me -ne $row.me -or
                !$v.crew -or !$v.both -or $v.mode -cne 'Walking' -or $v.current -ne $row.current -or
                $v.motion.truck -ne $row.current -or $v.view.truck -ne $row.current -or $v.view.generation -ne $row.view.generation -or
                $h.owner -ne $v.me -or $v.motion.owner -ne $v.me -or $v.motion.frame -ne $h.frame -or
                $v.view.frame -ne $h.frame -or $v.motion.carrying -or $v.hook.carrying -or $v.picker.carrying -or
                $h.tool -cne 'None' -or $h.phase -cne 'Idle' -or $h.button -cne 'Neutral' -or
                $h.motor -cne 'Neutral' -or $h.lamp -cne 'Off' -or $h.operating -or $h.keys -or $h.drawn -or
                $h.visible -or $h.attached -or $h.loose -or $h.lineDrawn -or $h.cable -or $h.raised -or
                $h.knots -or $h.truck -or $h.generation -or $h.length -or $h.stalled -or $h.slipping -or
                $h.inMm -or $h.outMm -or $h.releaseMm -or $h.latchMm) { return $false }
        }
        $events=@($row.handEvents.Where({ $_.atMs -gt $prev.atMs -and $_.atMs -le $row.atMs }))
        if ($events.Count -ne 3 -or $events[0].action -cne 'PerformToolsMenuAction' -or
            $events[0].atMs -lt $row.atMs-40) { return $false }
        for ($j=0; $j -lt 3; ++$j) {
            $e=$events[$j]
            if ($e.run -cne $row.run -or $e.pid -ne $row.pid -or $e.owner -ne $row.me -or
                $e.truck -ne $row.current -or $e.tick -ne $events[0].tick) { return $false }
            if ($j -and ($e.sequence -le $events[$j-1].sequence -or $e.atMs -lt $events[$j-1].atMs -or
                $e.action -cne 'key' -or $e.data.key -cne 'Plant' -or
                $e.data.Held -isnot [bool] -or $e.data.Held -ne ($j -eq 1))) { return $false }
        }
        return $true
    }
    function Test-ButtonLift($prev,$row,$next,$direction) {
        # Input can neutralize the grant within one frame of the previous
        # fully pressed mesh. Check that exact grant and the next render.
        if (!$prev -or !$next -or !$prev.hands -or !$next.hands -or
            $row -isnot [Collections.IDictionary] -or !$row.Contains('handEvents')) { return $false }
        $h=$row.hands
        $key=if ($direction -ceq 'In') { 'ReelIn' } else { 'PayOut' }
        $up=@($row.handEvents.Where({ $_.action -ceq 'key' -and $_.data.key -ceq $key -and
            $_.data.Held -eq $false -and $_.atMs -gt $prev.atMs -and
            $_.atMs -ge $row.atMs-40 -and $_.atMs -le $row.atMs }))
        $stop=@($row.handEvents.Where({ $_.action -ceq 'control' -and $_.data.Grant -eq 0 -and
            $_.data.Operator -eq 0 -and $_.data.Cable -eq $h.cable -and $_.data.Truck.NetworkId -eq $h.truck -and
            $_.data.Truck.Generation -eq $h.generation -and $_.atMs -ge $row.atMs-40 -and $_.atMs -le $row.atMs }))
        return $up.Count -eq 1 -and $stop.Count -eq 1 -and $prev.hands.button -ceq $direction -and
            $prev.hands.operating -and $prev.hands.cable -eq $h.cable -and $next.hands.cable -eq $h.cable -and
            $prev.hands.truck -eq $h.truck -and $next.hands.truck -eq $h.truck -and
            $next.atMs-$row.atMs -le 200 -and $next.atMs -gt $row.atMs -and
            $next.crew -and $next.both -and !$next.paused -and $next.mode -ceq 'Walking' -and
            !$h.operating -and !$next.hands.operating -and $next.hands.button -ceq 'Neutral' -and
            ($next.hands.inMm+$next.hands.outMm) -lt .05
    }
    $count = $hook = $draw = $neutral = $pull = $pay = $trigger = $gone = $inMotor = $outMotor = $stalled = 0
    $gateSamples = $openGate = 0
    $worstRig = $worstButton = $worstLine = $maxSag = $maxRise = 0.0
    $initial = $prior = $null
    $seatEdges = $keyEdges = $squeezes = $toolsEdges = 0
    for ($i=0; $i -lt $Rows.Count; ++$i) {
        $row=$Rows[$i]
        $next=if ($i+1 -lt $Rows.Count) { $Rows[$i+1] }
        if ($row.mode -cne 'Walking' -or $row.paused -or !$row.crew -or !$row.both) { continue }
        $h = $row.hands
        if (!$h) {
            if (!(Test-SeatChange $row $next)) { throw "Missing rendered hand sample at $($row.atMs)." }
            ++$seatEdges
            continue
        }
        if (!$initial) { $initial = $row }
        if (!$initial.run -or $initial.run -cne $row.run -or $initial.pid -ne $row.pid -or $initial.me -ne $row.me -or
            $row.me -ne $h.owner -or $row.me -le 0 -or $row.pid -le 0 -or
            $h.frame -le 0 -or $h.ms -lt 0 -or ($prior -and ($h.frame -le $prior.hands.frame -or
            $h.ms -lt $prior.hands.ms -or $row.atMs -le $prior.atMs))) { throw 'Mixed, stale or unordered equipment samples.' }
        $prev = $prior
        $prior = $row
        foreach ($key in 'glove','drawn','visible','eye','onScreen','keys','loose','lineDrawn','attached','operating','stalled','slipping') {
            if ($h.$key -isnot [bool]) { throw "Malformed equipment field $key at $($h.frame)." }
        }
        foreach ($key in 'frame','ms','owner','raised','wristMm','handMm','gripMm','thumbMm','indexMm','inMm','outMm',
            'releaseMm','contactInMm','contactOutMm','contactReleaseMm','travelErrorMm','length','knots','truck','generation','cable') {
            if (!(Test-HandsNumber $h.$key)) { throw "Missing or nonfinite $key at $($h.frame)." }
        }
        if ($h.tool -cnotin 'Hook','Remote','None' -or $h.attached -ne ($h.cable -gt 0) -or $h.length -lt 0 -or
            $h.raised -lt 0 -or $h.raised -gt 1 -or $h.loose -ne ($h.knots -gt 0) -or ($h.loose -and $h.attached) -or
            $h.inMm -lt 0 -or $h.outMm -lt 0 -or $h.releaseMm -lt 0 -or $h.inMm -gt 4.01 -or $h.outMm -gt 4.01 -or
            $h.releaseMm -gt 4.01 -or ($h.inMm -gt 0 -and $h.outMm -gt 0) -or $h.travelErrorMm -lt 0 -or
            $h.travelErrorMm -gt .05) { throw "Conflicting tool, line or switch state at $($h.frame)." }
        if ($h.loose -ne ($h.tool -ceq 'Hook') -or $h.lineDrawn -ne $h.loose) {
            throw "Orphaned hook or loose line at $($h.frame)."
        }
        if ($row.state -cne 'StateGame') {
            if (!$i -or !(Test-ToolsOpening $Rows[$i-1] $row $next)) {
                throw "Unexpected walking state $($row.state) at $($h.frame)."
            }
            # This idle change of menu is neither gameplay nor a stow.
            ++$toolsEdges
            continue
        }
        ++$count
        if ($h.tool -ceq 'None') {
            if ($trigger -and !$h.attached -and !$h.loose -and !$h.operating) { ++$gone }
            continue
        }
        foreach ($key in 'wristMm','handMm','gripMm','thumbMm','indexMm') {
            if ($h.$key -lt 0 -or $h.$key -gt 5) { throw "Skinned hand disagreement in $key at $($h.frame)." }
            $worstRig = [Math]::Max($worstRig, [double]$h.$key)
        }
        if (!$h.glove -or !$h.drawn) { throw "Hidden or unsupported equipment at $($h.frame)." }
        $shown = $h.eye -and $h.visible -and $h.onScreen
        if ($h.tool -ceq 'Hook') {
            if (!$h.loose -or !$h.lineDrawn -or $h.knots -ne 13 -or $h.phase -cne 'Hook' -or
                !(Test-HandsNumber $h.sag) -or $h.sag -lt 0 -or $h.sag -gt 1.2) {
                throw "Missing hook or cable at $($h.frame)."
            }
            $hasGate = if ($h -is [Collections.IDictionary]) { $h.Contains('gateTravel') } else {
                $null -ne $h.PSObject.Properties['gateTravel']
            }
            if ($hasGate -or $RequireGate) {
                # Verify the rendered hinge and actual angular travel in
                # addition to the request made by the animation.
                if (!$hasGate -or $h.gateDrawn -isnot [bool] -or !$h.gateDrawn -or
                    !(Test-HandsNumber $h.hingeMm) -or $h.hingeMm -lt 0 -or $h.hingeMm -gt 2 -or
                    !(Test-HandsNumber $h.gateTravel) -or $h.gateTravel -lt 0 -or $h.gateTravel -gt 1 -or
                    !(Test-HandsNumber $h.gateDegrees) -or
                    [Math]::Abs($h.gateDegrees - $h.gateTravel * 0.93 * 180 / [Math]::PI) -gt 0.1) {
                    throw "Unpinned, hidden or stuck hook latch at $($h.frame)."
                }
                ++$gateSamples
                if ($shown -and $h.gateTravel -ge .9) { ++$openGate }
            }
            # Check every carried sample, even when the hook leaves the
            # frame. The two endpoints alone cannot detect an upward loop.
            if (!$LegacyTrigger) {
                if (!(Test-HandsNumber $h.riseMm) -or $h.riseMm -lt 0 -or $h.riseMm -gt 2) {
                    throw "Invalid cable rise at $($h.frame)."
                }
                $maxRise = [Math]::Max($maxRise,[double]$h.riseMm)
            }
            # The stock winch can attach before its owner's cable report reaches
            # the walker. Match this exact carried source, even during that gap.
            $source=@($row.cars | Where-Object { $_.id -eq $h.truck })
            if ($h.truck -le 0 -or $h.generation -le 0 -or $row.hook.carrying -isnot [bool] -or
                !$row.hook.carrying -or $row.hook.truck -ne $h.truck -or $row.hook.generation -ne $h.generation -or
                $source.Count -ne 1 -or $source[0].cable.generation -ne $h.generation -or
                $source[0].stock.cable.attached -isnot [bool]) {
                throw "Missing or inconsistent carried winch at $($h.frame)."
            }
            if ($source[0].stock.cable.attached) {
                throw "Loose line overlaps its stock cable at $($h.frame)."
            }
            foreach ($key in 'socketMm','swivelMm') {
                if (!(Test-HandsNumber $h.$key) -or $h.$key -lt 0 -or $h.$key -gt 12) {
                    throw "Unpinned cable at $($h.frame)."
                }
                $worstLine = [Math]::Max($worstLine,[double]$h.$key)
            }
            if ($shown) { ++$hook; $maxSag = [Math]::Max($maxSag,[double]$h.sag) }
            continue
        }
        if (!$h.keys -or $h.loose) { throw "Malformed remote handoff at $($h.frame)." }
        $hasLatch = if ($h -is [Collections.IDictionary]) { $h.Contains('latchMm') } else {
            $null -ne $h.PSObject.Properties['latchMm']
        }
        if ($hasLatch -eq [bool]$LegacyTrigger) { throw "Wrong remote revision at $($h.frame)." }
        if (!$LegacyTrigger -and (!(Test-HandsNumber $h.latchMm) -or !(Test-HandsNumber $h.contactLatchMm) -or
            $h.latchMm -lt 0 -or $h.latchMm -gt 4.01 -or [Math]::Abs($h.latchMm-$h.releaseMm) -gt .05 -or
            ($h.latchMm -gt 0 -and ($h.inMm -gt 0 -or $h.outMm -gt 0)))) {
            throw "Release paddle and rear trigger disagree at $($h.frame)."
        }
        if (!$shown) { continue }
        if ($h.phase -ceq 'Drawing') { ++$draw }
        if ($h.raised -lt .99) { continue }
        if ($h.attached -and !$h.operating -and $h.button -ceq 'Neutral' -and $h.phase -ceq 'Idle' -and
            ($h.inMm + $h.outMm + $h.releaseMm) -lt .05) { ++$neutral }
        if ($h.phase -cne 'Held') { continue }
        $contact = -1
        if ($h.inMm -ge 3.9 -and $h.button -ceq 'In' -and $h.attached) {
            ++$pull
            if ($h.operating -and $h.motor -ceq 'In') { ++$inMotor }
            $contact = $h.contactInMm
        } elseif ($h.outMm -ge 3.9 -and $h.button -ceq 'Out' -and $h.attached) {
            ++$pay
            if ($h.operating -and $h.motor -ceq 'Out') { ++$outMotor }
            $contact = $h.contactOutMm
        } elseif ($h.releaseMm -ge 3.9 -and $h.lamp -ceq 'Release') {
            ++$trigger
            $contact = $h.contactReleaseMm
            if (!$LegacyTrigger) {
                if ($h.latchMm -lt 3.9 -or $h.contactLatchMm -lt 0 -or $h.contactLatchMm -gt 5 -or $contact -lt 0) {
                    throw "Missing two-finger release at $($h.frame)."
                }
                ++$squeezes
                $contact = [Math]::Max([double]$contact,[double]$h.contactLatchMm)
            }
        } elseif ($h.button -ceq 'Neutral' -and $h.attached -and ($h.inMm -ge 3.9 -or $h.outMm -ge 3.9)) {
            $direction=if ($h.inMm -ge 3.9) { 'In' } else { 'Out' }
            if (Test-ButtonLift $prev $row $next $direction) {
                $contact = $h.("contact"+$direction+"Mm")
                ++$keyEdges
            }
        }
        if ($contact -lt 0 -or $contact -gt 5) { throw "Wrong finger, button or readback at $($h.frame)." }
        $worstButton = [Math]::Max($worstButton,[double]$contact)
        if ($h.stalled) { ++$stalled }
    }
    if (!$count) { throw 'No active walking samples.' }
    if ($RequireHook -and !$hook) { throw 'No first-person hook pinned to the cable.' }
    if ($RequireGate -and !$openGate) { throw 'No open first-person hook latch.' }
    if ($RequireNeutral -and !$neutral) { throw 'No attached remote at rest.' }
    if ($RequireIn -and !$pull) { throw 'No visible thumb contact on IN.' }
    if ($RequireOut -and !$pay) { throw 'No visible thumb contact on OUT.' }
    if ($RequireRelease -and (!$trigger -or !$gone -or (!$LegacyTrigger -and $squeezes -ne $trigger))) {
        throw 'No matched release contact followed by clean detachment.'
    }
    if ($RequireMotor -and (($RequireIn -and !$inMotor) -or ($RequireOut -and !$outMotor) -or
        (!$RequireIn -and !$RequireOut -and !$inMotor -and !$outMotor))) {
        throw 'No simultaneous button contact and matching native cable motion.'
    }
    $result=[pscustomobject]@{
        seatTransitions=$seatEdges; buttonLifts=$keyEdges; squeezes=$squeezes
        samples=$count; hook=$hook; drawing=$draw; neutral=$neutral; pressedIn=$pull; pressedOut=$pay; release=$trigger
        stowed=$gone; reeling=$inMotor; payingOut=$outMotor; stalled=$stalled; peakSagM=[Math]::Round($maxSag,3)
        maxRigMm=$worstRig; maxContactMm=$worstButton; maxPinMm=$worstLine
    }
    if (!$LegacyTrigger) { $result | Add-Member -NotePropertyName peakRiseMm -NotePropertyValue $maxRise }
    if ($gateSamples) {
        $result | Add-Member -NotePropertyName gateSamples -NotePropertyValue $gateSamples
        $result | Add-Member -NotePropertyName openGate -NotePropertyValue $openGate
    }
    if ($toolsEdges) { $result | Add-Member -NotePropertyName toolsTransitions -NotePropertyValue $toolsEdges }
    $result
}
