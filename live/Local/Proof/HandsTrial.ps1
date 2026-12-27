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
    foreach ($line in (Get-Content -LiteralPath $path -ReadCount 0)) {
        if (!$line.Contains('"action":"field"')) { continue }
        if ($line -match '^\{[^{}]*"atMs":(\d+)' -and [long]$Matches[1] -lt $FromMs) { continue }
        $entry = $line | ConvertFrom-Json -AsHashtable -Depth 15
        $v = $entry.data
        if ($v.atMs -gt $ToMs) { break }
        if ($entry.action -cne 'field' -or $v.atMs -lt $FromMs -or $v.mode -cne 'Walking') { continue }
        if ($entry.owner -ne $v.me -or $entry.pid -ne $v.pid -or $entry.run -cne $v.run -or
            $v.host -ne ($Role -eq 'Host') -or $entry.atMs -lt $v.atMs) {
            throw "Wrong $Role source for equipment trial."
        }
        $v
        if ($v.atMs -eq $ToMs) { break }
    }
}

# Passive measurements only. The field runner binds the role, revision, DLL digest
# and fresh run. A saved trace may reproduce a regression but cannot grant a live pass.
function Measure-HandsTrial {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Rows,
        [switch]$RequireHook, [switch]$RequireIn, [switch]$RequireOut,
        [switch]$RequireRelease, [switch]$RequireMotor, [switch]$RequireNeutral
    )
    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    function Test-HandsNumber($Value) {
        return ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [single]) -and
            [double]::IsFinite($Value)
    }
    $count = $hook = $draw = $neutral = $pull = $pay = $trigger = $gone = $inMotor = $outMotor = $stalled = 0
    $worstRig = $worstButton = $worstLine = $maxSag = 0.0
    $initial = $prior = $null
    foreach ($row in $Rows) {
        if ($row.mode -cne 'Walking' -or $row.paused -or !$row.crew -or !$row.both) { continue }
        $h = $row.hands
        if (!$h) { throw "Missing rendered hand sample at $($row.atMs)." }
        if (!$initial) { $initial = $row }
        if (!$initial.run -or $initial.run -cne $row.run -or $initial.pid -ne $row.pid -or $initial.me -ne $row.me -or
            $row.me -ne $h.owner -or $row.me -le 0 -or $row.pid -le 0 -or $row.state -cne 'StateGame' -or
            $h.frame -le 0 -or $h.ms -lt 0 -or ($prior -and ($h.frame -le $prior.hands.frame -or
            $h.ms -lt $prior.hands.ms -or $row.atMs -le $prior.atMs))) { throw 'Mixed, stale or unordered equipment samples.' }
        $prior = $row
        ++$count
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
        }
        if ($contact -lt 0 -or $contact -gt 5) { throw "Wrong finger, button or readback at $($h.frame)." }
        $worstButton = [Math]::Max($worstButton,[double]$contact)
        if ($h.stalled) { ++$stalled }
    }
    if (!$count) { throw 'No active walking samples.' }
    if ($RequireHook -and !$hook) { throw 'No first-person hook pinned to the cable.' }
    if ($RequireNeutral -and !$neutral) { throw 'No attached remote at rest.' }
    if ($RequireIn -and !$pull) { throw 'No visible thumb contact on IN.' }
    if ($RequireOut -and !$pay) { throw 'No visible thumb contact on OUT.' }
    if ($RequireRelease -and (!$trigger -or !$gone)) { throw 'No index contact followed by clean detachment.' }
    if ($RequireMotor -and (($RequireIn -and !$inMotor) -or ($RequireOut -and !$outMotor) -or
        (!$RequireIn -and !$RequireOut -and !$inMotor -and !$outMotor))) {
        throw 'No simultaneous button contact and matching native cable motion.'
    }
    [pscustomobject]@{
        samples=$count; hook=$hook; drawing=$draw; neutral=$neutral; pressedIn=$pull; pressedOut=$pay; release=$trigger
        stowed=$gone; reeling=$inMotor; payingOut=$outMotor; stalled=$stalled; peakSagM=[Math]::Round($maxSag,3)
        maxRigMm=$worstRig; maxContactMm=$worstButton; maxPinMm=$worstLine
    }
}
