#Requires -Version 7.2
# This procedure is available only in a supervised paired field run. All input
# goes through the two Unity test devices. Never interact with other programs.
. "$PSScriptRoot/StockReference.ps1"
. "$PSScriptRoot/MotionTrial.ps1"
. "$PSScriptRoot/PickerTrial.ps1"
. "$PSScriptRoot/ViewTrial.ps1"

function Test-ControlMount($View,[string]$Mode,[bool]$Hood) {
    if (!$View -or $View.mode -cne $Mode -or $View.paused -or $View.view.mode -cne $Mode -or
        $View.view.truck -ne $View.current -or $View.view.generation -le 0 -or
        $View.view.hood -isnot [bool] -or $View.view.hood -ne $Hood -or $View.view.first -ne $false) { return $false }
    $native=if ($Hood -and $Mode -ceq 'Driving') { 'Hood' } else { 'Orbit' }
    $seat=if ($Mode -ceq 'Driving') { 0 } else { 1 }
    return ($View.view.seat -eq $seat -and $View.view.selected -ceq $native -and $View.view.live -ceq $native)
}

function Test-ControlWalker($Pair,[string]$Role,[bool]$Eye=$true) {
    $v=$Pair[$Role]
    $person=Get-FieldPerson $v $v.me
    $remote=Get-FieldPerson $(if ($Role -eq 'Host') {$Pair.Guest} else {$Pair.Host}) $v.me
    return ((Test-FieldRigs $Pair) -and $v.mode -ceq 'Walking' -and !$v.paused -and $v.view.mode -ceq 'Walking' -and
        $v.view.seat -eq -1 -and $v.view.first -is [bool] -and $v.view.first -eq $Eye -and
        $v.motion.owner -eq $v.me -and $v.motion.firstPerson -eq $Eye -and $v.motion.gloveEnabled -and
        $v.motion.upperHidden -eq $Eye -and $v.motion.upperVisible -ne $Eye -and $v.motion.grounded -and
        $v.motion.speed -lt .1 -and !$person.seated -and !$remote.seated -and !$person.carrying -and !$remote.carrying -and
        (Get-RescueDistance $person $remote) -lt .4)
}

function Invoke-ControlExit([string]$Dir,[string]$Role,[string]$Mode='Driving') {
    $prior=Wait-FieldFact $Dir "$Role parked with E exit prompt" { param($s)
        (Test-FieldParked $s) -and (Test-ControlMount $s[$Role] $Mode $true) -and
            $s[$Role].offer.kind -ceq 'Exit' -and $s[$Role].offer.truck -eq $s[$Role].current -and
            $s[$Role].offer.prompt -cmatch '^E +get out$'
    }
    Send-FieldAction $Dir $Role use
    $walking=Wait-FieldFact $Dir "$Role in first person with a replicated walker" { param($s)
        $s[$Role].atMs -ge $prior[$Role].atMs+850 -and (Test-ControlWalker $s $Role)
    }
    foreach ($owner in $prior.Host.me,$prior.Guest.me) {
        if (!(Test-FieldStill $prior $walking $owner)) { throw 'A parked truck moved during E exit.' }
    }
    return $walking
}

function Reset-ControlDriver([string]$Dir,[string]$Role,[uint32]$HomeTruck) {
    Send-FieldAction $Dir $Role return
    $null=Wait-FieldFact $Dir "$Role back in the original hood" { param($s)
        (Test-FieldParked $s) -and (Test-ControlMount $s[$Role] Driving $true) -and
            $s[$Role].current -eq $HomeTruck -and !$s[$Role].tools.active
    }
}

function Test-ControlToggle([string]$Dir,[string]$Role,[string]$Mode) {
    foreach ($hood in $false,$true) {
        Send-FieldAction $Dir $Role view
        $null=Wait-FieldFact $Dir "$Role $Mode camera toggle" { param($s)
            (Test-ControlMount $s[$Role] $Mode $hood) -and (Test-FieldParked $s)
        }
    }
}

function Measure-PeerMotion($Start,[string]$Walker,[object[]]$Local,[object[]]$Remote) {
    $peer=if ($Walker -eq 'Host') { 'Guest' } else { 'Host' }
    $first=$Start[$Walker]
    $other=$Start[$peer]
    if ($Remote.Count -lt 18 -or $Local.Count -lt 18 -or $first.run -cne $other.run -or
        $first.pid -eq $other.pid -or $first.me -eq $other.me -or
        $Local[0].run -cne $first.run -or $Local[0].pid -ne $first.pid -or $Local[0].me -ne $first.me -or
        $Local[0].atMs -lt $first.atMs) { throw 'Inconsistent motion session.' }
    $jumpStart=($Local | Where-Object {$_.motion.input.jump} | Select-Object -First 1).atMs
    $jumpEnd=($Local | Where-Object {$_.motion.input.jump} | Select-Object -Last 1).atMs
    $last=$null
    $initial=Get-FieldPerson $other $first.me
    $peaks=@()
    foreach ($row in $Remote) {
        $p=Get-FieldPerson $row $first.me
        if ($row.run -cne $first.run -or $row.pid -ne $other.pid -or $row.me -ne $other.me -or
            $row.mode -cne 'Driving' -or $row.state -cne 'StateGame' -or !$row.crew -or !$row.both -or
            $row.paused -or $row.atMs -lt $other.atMs -or $row.tick -lt $other.tick -or
            ($last -and ($row.atMs -le $last.atMs -or $row.atMs-$last.atMs -gt 300 -or $row.tick -lt $last.tick)) -or
            @($p).Count -ne 1 -or !(Test-RescuePoint $p) -or $p.seated -or $p.carrying -or
            !$p.mesh -or !$p.drawnLayer -or !$p.supported) { throw 'Remote walking actor or sample continuity lost.' }
        if ($row.atMs -ge $jumpStart -and $row.atMs -le $jumpEnd) { $peaks+=$p.y }
        $last=$row
    }
    $localHip=Get-FieldPerson $Local[-1] $first.me
    $advance=Get-FieldDistanceM $initial $p
    $height=($peaks | Measure-Object -Maximum).Maximum-$p.y
    if (!$jumpStart -or $peaks.Count -lt 6 -or $advance -lt 1.5 -or $height -lt .5 -or $height -gt 1.2 -or
        $last.atMs -lt $jumpEnd+120 -or $last.tick -le $other.tick -or (Get-RescueDistance $localHip $p) -gt .3) {
        throw 'The other player did not replicate the walk and complete jump.'
    }
    return [ordered]@{samples=$Remote.Count; travelM=[math]::Round($advance,3); riseM=[math]::Round($height,3)}
}

function Invoke-ControlMotion([string]$Dir,[string]$Walker,[string]$Driver) {
    $eye=Invoke-ViewCheck $Dir $Walker Eye
    $before=Wait-FieldFact $Dir 'ready for the movement sample' { param($s) Test-ControlWalker $s $Walker }
    foreach ($side in $Walker,$Driver) {
        if ([IO.File]::Exists("$Dir/$side.motion.ndjson")) { throw 'A motion recording already exists for this run.' }
    }
    try {
        foreach ($side in $Walker,$Driver) { [IO.File]::WriteAllText("$Dir/$side.track",'motion') }
        Start-Sleep -Milliseconds 320
        foreach ($action in 'stride','sprint','jump') { Send-FieldAction $Dir $Walker $action }
        Start-Sleep -Milliseconds 480
    } finally {
        foreach ($side in $Walker,$Driver) { [IO.File]::Delete("$Dir/$side.track") }
    }
    $after=Wait-FieldFact $Dir 'settled after the jump' { param($s)
        (Test-ControlWalker $s $Walker) -and $s[$Walker].atMs -gt $before[$Walker].atMs+3000
    }
    foreach ($who in $before.Host.me,$before.Guest.me) {
        if (!(Test-FieldStill $before $after $who)) { throw 'Movement controls leaked to a parked truck.' }
    }
    $tracks=@{}
    foreach ($side in $Walker,$Driver) {
        $file="$Dir/$side.motion.ndjson"
        if (![IO.File]::Exists($file) -or [IO.FileInfo]::new($file).Length -gt 2MB) { throw 'Invalid motion file.' }
        $tracks[$side]=@(Get-Content -LiteralPath $file | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable -Depth 8 })
    }
    $motion=Measure-CrewMotionTrial -Rows $tracks[$Walker]
    $motion.peer=Measure-PeerMotion $before $Walker $tracks[$Walker] $tracks[$Driver]
    Send-FieldAction $Dir $Walker view
    $null=Wait-FieldFact $Dir 'follow mode with complete local human' { param($s) Test-ControlWalker $s $Walker $false }
    $follow=Invoke-ViewCheck $Dir $Walker Follow
    $view=Start-ViewCheck -Run $Dir -Role $Walker -Step Walking
    foreach ($step in 'step-forward','step-back','step-left','step-right') { Send-FieldAction $Dir $Walker $step }
    $turns=Finish-ViewCheck -Request $view
    Send-FieldAction $Dir $Walker view
    $null=Wait-FieldFact $Dir 'eye toggle' { param($s) Test-ControlWalker $s $Walker }
    return [ordered]@{status='PASS';observer=$Driver;actor=$Walker;motion=$motion;eye=$eye;follow=$follow;turns=$turns}
}

function Invoke-FieldControls([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,
        [ValidateSet('Full','Walk','Cabin','Picker')][string]$Trial='Full',[switch]$Portable,[switch]$Own) {
    if ([IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        [IO.File]::Exists("$Dir/stop")) { throw 'An active supervised Controls run is required.' }
    $walker=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    $stage='paired survey'
    $report=[ordered]@{status='UNRUN';trial=$Trial;driver=$Driver;walker=$walker;online='UNRUN'}
    try {
        $survey=Invoke-FieldSurvey $Dir
        $start=Wait-FieldFact $Dir 'both native hood cameras' { param($s)
            (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
        }
        Save-RescueCheckpoint $Dir 'controls-start' $start
        $homeTruck=$start[$walker].current
        $report.home=$homeTruck
        $report.truck=$start[$Driver].current
        if ($survey[$walker].truck -ne $homeTruck -or $survey[$Driver].truck -ne $report.truck) { throw 'Survey changed.' }
        if ($Trial -in 'Full','Walk') {
            $stage='default driving view and exterior toggle'
            $report.hood=Invoke-ViewCheck $Dir $walker Driver
            Test-ControlToggle $Dir $walker Driving
            $stage='walk, sprint, landing and orbit'
            $null=Invoke-ControlExit $Dir $walker
            $report.walk=Invoke-ControlMotion $Dir $walker $Driver
            Reset-ControlDriver $Dir $walker $homeTruck
            Save-RescueCheckpoint $Dir 'controls-walk' $report.walk
        }
        if ($Trial -in 'Full','Cabin') {
            . "$PSScriptRoot/CabinWalk.ps1"
            $stage='use own door'
            $null=Invoke-ControlExit $Dir $walker
            $report.board=Invoke-CabinPassenger -Dir $Dir -Walker $walker -Driver $walker
            $stage='physical hook and passenger entry'
            $null=Invoke-ControlExit $Dir $walker
            $report.hook=Invoke-CabinHook -Dir $Dir -Walker $walker -Driver $Driver
            $report.ride=Invoke-CabinPassenger -Dir $Dir -Walker $walker -Driver $Driver
            $stage='independent cameras in both seats'
            $null=Wait-FieldFact $Dir 'a shared truck with hood views' {param($s)
                (Test-ControlMount $s[$walker] Riding $true) -and (Test-ControlMount $s[$Driver] Driving $true) -and
                    $s[$walker].current -eq $s[$Driver].current
            }
            Test-ControlToggle $Dir $walker Riding
            $report.sight=Invoke-ViewTrial -Run $Dir -Driver $Driver -Scene Parked
            Save-RescueCheckpoint $Dir 'controls-seats' $report.sight
            $stage='passenger E exit and recovery'
            $null=Invoke-ControlExit $Dir $walker Riding
            Reset-ControlDriver $Dir $walker $homeTruck
        }
        if ($Trial -in 'Full','Picker') {
            $stage='Q selection and native cable'
            $owner=if ($Own) { $walker } else { $Driver }
            $null=Invoke-ControlExit $Dir $walker
            $report.winch=Invoke-PickerRoute -Dir $Dir -Walker $walker -Driver $owner -Portable:$Portable
            Reset-ControlDriver $Dir $walker $homeTruck
            Save-RescueCheckpoint $Dir 'controls-winch' $report.winch
        }
        $stage='same drivers restored'
        $end=Wait-FieldFact $Dir 'both drivers restored' { param($s)
            (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
        }
        foreach ($side in 'Host','Guest') {
            $a=$start[$side]; $b=$end[$side]
            if ($a.run -cne $b.run -or $a.pid -ne $b.pid -or $a.me -ne $b.me -or $a.current -ne $b.current -or
                $a.samples -ge $b.samples -or $a.tick -ge $b.tick) { throw "The $side identity changed or stopped." }
        }
        $report.status='PASS'
        return $report
    } catch {
        Save-RescueCheckpoint $Dir 'controls-error' @{stage=$stage;result=$report;pair=(Get-FieldPair $Dir $walker)}
        throw "Controls stopped at $stage. $($_.Exception.Message)"
    }
}
