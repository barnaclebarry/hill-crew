#Requires -Version 7.2
# This procedure is available only in a supervised paired field run. All input
# goes through the two Unity test devices. Never interact with other programs.
. "$PSScriptRoot/StockReference.ps1"
. "$PSScriptRoot/MotionTrial.ps1"
. "$PSScriptRoot/CharacterTrial.ps1"
. "$PSScriptRoot/PickerTrial.ps1"
. "$PSScriptRoot/ViewTrial.ps1"
. "$PSScriptRoot/CabinWalk.ps1"
. "$PSScriptRoot/CabinGear.ps1"
. "$PSScriptRoot/PassengerBrakeTrial.ps1"
. "$PSScriptRoot/GripTrial.ps1"
. "$PSScriptRoot/RadioTrial.ps1"
. "$PSScriptRoot/WheelScreens.ps1"
. "$PSScriptRoot/PushTrial.ps1"
. "$PSScriptRoot/TrailDrive.ps1"

function Test-ControlMount($View,[string]$Mode,[bool]$Hood) {
    if (!$View -or $Mode -cnotin 'Driving','Riding' -or $View.mode -cne $Mode -or $View.paused -ne $false -or
        $View.view.mode -cne $Mode -or $View.current -le 0 -or
        $View.view.truck -ne $View.current -or $View.view.generation -le 0 -or
        $View.view.hood -isnot [bool] -or $View.view.hood -ne $Hood -or $View.view.first -ne $false) { return $false }
    $occupied=@($View.cars | Where-Object id -eq $View.current)
    if ($occupied.Count -ne 1 -or $occupied[0].cable.generation -ne $View.view.generation -or
        ($occupied[0].owner -eq $View.me) -ne ($Mode -ceq 'Driving')) { return $false }
    $native=if ($Hood -and $Mode -ceq 'Driving') { 'Hood' } else { 'Orbit' }
    $seat=if ($Mode -ceq 'Driving') { 0 } else { 1 }
    return ($View.view.seat -eq $seat -and $View.view.selected -ceq $native -and $View.view.live -ceq $native)
}

function Test-ControlWalker($Pair,[string]$Role,[bool]$Eye=$true) {
    $v=$Pair[$Role]
    $ownTruck=@($v.cars | Where-Object owner -eq $v.me)
    $person=Get-FieldPerson $v $v.me
    $remote=Get-FieldPerson $(if ($Role -eq 'Host') {$Pair.Guest} else {$Pair.Host}) $v.me
    return ((Test-FieldRigs $Pair) -and $v.mode -ceq 'Walking' -and $v.paused -eq $false -and $v.view.mode -ceq 'Walking' -and
        $v.view.seat -eq -1 -and $v.view.first -is [bool] -and $v.view.first -eq $Eye -and
        $ownTruck.Count -eq 1 -and $ownTruck[0].id -eq $v.view.truck -and
        $ownTruck[0].cable.generation -eq $v.view.generation -and
        $v.view.truck -gt 0 -and $v.motion.truck -eq $v.view.truck -and $v.view.generation -gt 0 -and
        $v.motion.owner -eq $v.me -and $v.motion.firstPerson -eq $Eye -and $v.motion.gloveEnabled -eq $true -and
        $v.motion.upperHidden -eq $Eye -and $v.motion.upperVisible -eq (!$Eye) -and $v.motion.grounded -eq $true -and
        $v.motion.airborne -eq $false -and $v.motion.carrying -eq $false -and
        $v.motion.speed -ge 0 -and $v.motion.speed -lt .1 -and
        $v.motion.input.x -eq 0 -and $v.motion.input.z -eq 0 -and
        $v.motion.input.sprint -eq $false -and $v.motion.input.jump -eq $false -and
        $person.seated -eq $false -and $remote.seated -eq $false -and
        $person.carrying -eq $false -and $remote.carrying -eq $false -and
        (Get-RescueDistance $person $remote) -lt .4)
}

function Invoke-ControlExit([string]$Dir,[string]$Role,[string]$Mode='Driving') {
    $prior=Wait-FieldFact $Dir "$Role parked with E exit prompt" { param($s)
        (Test-FieldParked $s) -and (Test-ControlMount $s[$Role] $Mode $true) -and
            $s[$Role].offer.kind -ceq 'Exit' -and $s[$Role].offer.truck -eq $s[$Role].current -and
            $s[$Role].offer.generation -eq $s[$Role].view.generation -and
            $s[$Role].offer.seat -eq $s[$Role].view.seat -and $s[$Role].offer.prompt -cmatch '^E +get out$'
    }
    Send-FieldAction $Dir $Role use
    $walking=Wait-FieldFact $Dir "$Role in first person with a replicated walker" { param($s)
        $s[$Role].atMs -ge $prior[$Role].atMs+850 -and (Test-FieldParked $s) -and (Test-ControlWalker $s $Role)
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
            $s[$Role].current -eq $HomeTruck -and $s[$Role].tools.active -eq $false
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

# Both observations record hip positions. The controller reports feet and can
# only be read in its owning process. Verify the remote movement independently.
function Get-ControlHip($Row,[int]$Who) {
    $p=@(Get-FieldPerson $Row $Who)
    if ($p.Count -ne 1 -or !(Test-RescuePoint $p[0]) -or $p[0].seated -ne $false -or
        $p[0].carrying -ne $false -or $p[0].mesh -ne $true -or $p[0].drawnLayer -ne $true -or
        $p[0].supported -ne $true) { throw 'Missing or ambiguous walking actor.' }
    return $p[0]
}

function Measure-PeerMotion($Start,[ValidateSet('Host','Guest')][string]$Walker,[object[]]$Local,[object[]]$Remote) {
    $peer=if ($Walker -eq 'Host') { 'Guest' } else { 'Host' }
    $first=$Start[$Walker]
    $other=$Start[$peer]
    if ($Remote.Count -lt 18 -or $Local.Count -lt 18 -or $first.run -cne $other.run -or
        $first.pid -eq $other.pid -or $first.me -eq $other.me -or $other.mode -cne 'Driving' -or
        $Local[0].atMs -lt $first.atMs -or $Local[0].tick -lt $first.tick -or
        [math]::Abs($Local[0].atMs-$Remote[0].atMs) -gt 300 -or
        [math]::Abs($Local[-1].atMs-$Remote[-1].atMs) -gt 300) { throw 'Inconsistent motion session.' }
    # Measure-CrewMotionTrial checks capsule continuity, controls and the full
    # trajectory first. Bind both endpoints to that same human and run.
    foreach ($row in $Local[0],$Local[-1]) {
        $localHip=Get-ControlHip $row $first.me
        if ((Get-FieldDistanceM $row.motion $localHip) -gt .1 -or
            [math]::Abs($localHip.y-$row.motion.y-.925) -gt .1) { throw 'Local actor or truck changed.' }
    }
    $jumpStart=$jumpEnd=$null
    foreach ($row in $Local) {
        if ($row.run -cne $first.run -or $row.pid -ne $first.pid -or $row.me -ne $first.me -or
            $row.motion.owner -ne $first.me -or $row.motion.truck -ne $first.motion.truck) {
            throw 'Local actor or truck changed.'
        }
        if ($row.motion.input.jump) {
            if (!$jumpStart) { $jumpStart=$row.atMs }
            $jumpEnd=$row.atMs
        }
    }
    if (!$jumpStart) { throw 'Missing jump interval.' }
    $initial=Get-ControlHip $other $first.me
    if ((Get-RescueDistance $initial (Get-ControlHip $Local[0] $first.me)) -gt .4) { throw 'Starting positions differ.' }
    $landed=Get-ControlHip $Remote[-1] $first.me
    $advance=Get-FieldDistanceM $initial $landed
    $last=$prior=$null
    $midStep=$ground=$false
    $rising=$falling=$peaks=0
    $height=0.0
    foreach ($row in $Remote) {
        $p=Get-ControlHip $row $first.me
        if ($row.run -cne $first.run -or $row.pid -ne $other.pid -or $row.me -ne $other.me -or
            $row.crew -isnot [bool] -or $row.both -isnot [bool] -or $row.paused -isnot [bool] -or
            ($row.tick -isnot [long] -and $row.tick -isnot [int]) -or
            ($row.atMs -isnot [long] -and $row.atMs -isnot [int]) -or
            $row.mode -cne 'Driving' -or $row.state -cne 'StateGame' -or $row.crew -ne $true -or $row.both -ne $true -or
            $row.paused -ne $false -or $row.atMs -lt $other.atMs -or $row.tick -lt $other.tick -or
            ($last -and ($row.atMs -le $last.atMs -or $row.atMs-$last.atMs -gt 300 -or $row.tick -lt $last.tick))) {
            throw 'Remote walking actor or sample continuity lost.'
        }
        if (!$last -and (Get-RescueDistance $initial $p) -gt .3) { throw 'Missing start of remote motion.' }
        $travel=Get-FieldDistanceM $initial $p
        if ($row.atMs -lt $jumpStart -and $travel -gt .3 -and $travel -lt $advance-.3) { $midStep=$true }
        # Start with a settled foot on the final ground. A single bad height
        # sample or a change in terrain while sprinting cannot prove a jump.
        if ($row.atMs -ge $jumpStart-300 -and $row.atMs -le $jumpStart+100 -and
            (Get-RescueDistance $p $localHip) -le .2) { $ground=$true }
        if ($row.atMs -ge $jumpStart -and $row.atMs -le $jumpEnd) {
            $peaks++
            $lift=$p.y-$landed.y
            if ($lift -gt $height) { $height=$lift }
            if ($ground -and $last -and $p.y -gt $prior.y+.02) { $rising++ }
            if ($last -and $height -ge .5 -and $p.y -lt $prior.y-.02) { $falling++ }
            if ((Get-FieldDistanceM $p $localHip) -gt .35) { throw 'Remote standing jump drift.' }
        }
        $prior=$p
        $last=$row
    }
    if (!$midStep -or !$ground -or $peaks -lt 6 -or $advance -lt 1.5 -or $height -lt .5 -or $height -gt 1.2 -or
        $rising -lt 2 -or $falling -lt 2 -or $last.atMs -lt $jumpEnd+120 -or $last.tick -le $other.tick -or
        (Get-RescueDistance $localHip $p) -gt .3) {
        throw 'The other player did not replicate the walk and complete jump.'
    }
    return [ordered]@{samples=$Remote.Count; travelM=[math]::Round($advance,3); riseM=[math]::Round($height,3)}
}

function Request-FieldPortrait([string]$Dir,[ValidateSet('Host','Guest')]$Role,
    [ValidateSet('Crouch','PartnerCrouch','BFirst','BThird','BeforeQ','QClosed','QSockets','QPoints','Gate','Low','LowHook','LowRemote',
        'Lamp','SeatLamp','PartnerLamp','PartnerSeatLamp','PassengerMap')]$Stage) {
    $inset=$Stage -ceq 'PassengerMap' -and [IO.File]::Exists("$Dir/map-portrait")
    if (!$inset -and ![IO.File]::Exists("$Dir/portraits")) { return }
    if ($inset -and ![IO.File]::Exists("$Dir/live")) { throw 'Missing supervised map capture marker.' }
    if (![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'No active supervised portrait run.' }
    $path="$Dir/$Role.character.$Stage.png"
    if ([IO.File]::Exists($path)) { throw 'Stale character capture.' }
    [IO.File]::WriteAllText("$Dir/$Role.shot.pending",$Stage)
    [IO.File]::Move("$Dir/$Role.shot.pending","$Dir/$Role.shot")
    $null=Wait-FieldFact $Dir "$Role $Stage character capture" {
        param($pair)
        ![IO.File]::Exists("$Dir/$Role.shot") -and [IO.File]::Exists($path) -and
            [IO.FileInfo]::new($path).Length -gt 1024
    }
}

function Test-ControlStance($Pair,[string]$Walker,[string]$Driver,[bool]$Down) {
    if (!(Test-ControlWalker $Pair $Walker)) { return $false }
    $local=$Pair[$Walker]
    $ground=$local.exitProbe.ground
    $height=if ($Down) { 1.27 } else { 1.82 }
    if (!$ground -or !$ground.grounded -or !$local.exitProbe.locked -or
        $local.exitProbe.player -ne $local.me -or $ground.crouched -isnot [bool] -or $ground.crouched -ne $Down -or
        !([math]::Abs($ground.height-$height) -lt .005) -or !([math]::Abs($ground.radius-.30) -lt .005) -or
        !([math]::Abs($ground.center.y-$height/2) -lt .005)) { return $false }
    foreach ($role in $Walker,$Driver) {
        $rig=Get-FieldPerson $Pair[$role] $local.me
        if ($rig.crouched -isnot [bool] -or $rig.crouched -ne $Down -or $null -eq $rig.stance -or
            !([math]::Abs($rig.stance-[int]$Down) -lt .01)) { return $false }
    }
    return $true
}

function Invoke-ControlStance([string]$Dir,[string]$Walker,[string]$Driver) {
    $before=Wait-FieldFact $Dir 'standing controller and two rigs' {
        param($s) Test-ControlStance $s $Walker $Driver $false
    }
    Send-FieldAction $Dir $Walker crouch
    $low=Wait-FieldFact $Dir 'lowered capsule and replicated crouch' {
        param($s) Test-ControlStance $s $Walker $Driver $true
    }
    Request-FieldPortrait $Dir $Walker Crouch
    Request-FieldPortrait $Dir $Driver PartnerCrouch
    Send-FieldAction $Dir $Walker crouch
    $up=Wait-FieldFact $Dir 'standing controller restored on both clients' {
        param($s) Test-ControlStance $s $Walker $Driver $false
    }
    $feet=$before[$Walker].exitProbe.ground.position
    foreach ($pair in $low,$up) {
        if ($pair[$Walker].me -ne $before[$Walker].me -or
            (Get-RescueDistance $feet $pair[$Walker].exitProbe.ground.position) -gt .05) {
            throw 'Stance changed player or shifted the controller.'
        }
    }
    return @{status='PASS';peer=$Driver;lowM=$low[$Walker].exitProbe.ground.height;upM=$up[$Walker].exitProbe.ground.height}
}

function Invoke-ControlMotion([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver,[switch]$CabinGear) {
    if ($Walker -eq $Driver) { throw 'Motion requires two distinct actors.' }
    foreach ($side in $Walker,$Driver) {
        if ([IO.File]::Exists("$Dir/$side.motion.ndjson") -or [IO.File]::Exists("$Dir/$side.track")) {
            throw 'A motion recording already exists for this run.'
        }
    }
    $eye=Invoke-ViewCheck $Dir $Walker Eye
    $stance=Invoke-ControlStance $Dir $Walker $Driver
    $before=Wait-FieldFact $Dir 'ready for the movement sample' { param($s)
        (Test-FieldParked $s) -and (Test-ControlWalker $s $Walker) -and (Test-ControlMount $s[$Driver] Driving $true)
    }
    $opened=@()
    try {
        foreach ($side in $Walker,$Driver) {
            $path="$Dir/$side.track"
            $file=[IO.File]::Open($path,'CreateNew','Write')
            $opened+=$path
            $bytes=[Text.Encoding]::ASCII.GetBytes('motion')
            try { $file.Write($bytes,0,$bytes.Length) } finally { $file.Dispose() }
        }
        Start-Sleep -Milliseconds 320
        foreach ($action in 'stride','sprint','jump') { Send-FieldAction $Dir $Walker $action }
        Start-Sleep -Milliseconds 480
    } finally {
        foreach ($path in $opened) { [IO.File]::Delete($path) }
    }
    $after=Wait-FieldFact $Dir 'settled after the jump' { param($s)
        (Test-ControlWalker $s $Walker) -and (Test-FieldParked $s) -and
        $s[$Walker].atMs -gt $before[$Walker].atMs+3000 -and $s[$Driver].atMs -gt $before[$Driver].atMs+3000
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
    $motion.character=Measure-CrewCharacterTrial -Rows $tracks[$Walker]
    $motion.peer=Measure-PeerMotion $before $Walker $tracks[$Walker] $tracks[$Driver]
    if ($CabinGear) {
        $motion.sounds=Measure-CrewSounds $before $after $Walker $Driver
        $motion.light=Invoke-CrewLamp $Dir $Walker $Driver Walking
    }
    Send-FieldAction $Dir $Walker view
    $null=Wait-FieldFact $Dir 'follow mode with complete local human' { param($s) Test-ControlWalker $s $Walker $false }
    $follow=Invoke-ViewCheck $Dir $Walker Follow
    Request-FieldPortrait $Dir $Walker BThird
    $view=Start-ViewCheck -Run $Dir -Role $Walker -Step Walking
    foreach ($step in 'step-forward','step-back','step-left','step-right') { Send-FieldAction $Dir $Walker $step }
    $turns=Finish-ViewCheck -Request $view
    Send-FieldAction $Dir $Walker view
    $restored=Wait-FieldFact $Dir 'eye toggle' { param($s) (Test-FieldParked $s) -and (Test-ControlWalker $s $Walker) }
    Request-FieldPortrait $Dir $Walker BFirst
    foreach ($who in $before.Host.me,$before.Guest.me) {
        if (!(Test-FieldStill $before $restored $who)) { throw 'Walking view controls moved a parked truck.' }
    }
    return [ordered]@{status='PASS';observer=$Driver;actor=$Walker;stance=$stance;motion=$motion;eye=$eye;follow=$follow;turns=$turns}
}

function Invoke-FieldControls([string]$Dir,[ValidateSet('Host','Guest')][string]$Driver,
        [ValidateSet('Full','Walk','Cabin','Picker')][string]$Trial='Full',[switch]$Portable,[switch]$Own,[switch]$Standing,
        [switch]$Navigation,[switch]$CabinGear,[switch]$Brake) {
    if (![IO.File]::Exists("$Dir/mode.txt") -or [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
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
        foreach ($role in $walker,$Driver) {
            if ($survey[$role].truck -ne $start[$role].current -or $survey[$role].owner -ne $start[$role].me) {
                throw 'Survey changed.'
            }
        }
        if ($Trial -in 'Full','Walk') {
            $stage='default driving view and exterior toggle'
            $report.hood=Invoke-ViewCheck $Dir $walker Driver
            Test-ControlToggle $Dir $walker Driving
            $stage='walk, sprint, landing and orbit'
            $null=Invoke-ControlExit $Dir $walker
            $report.walk=Invoke-ControlMotion $Dir $walker $Driver -CabinGear:$CabinGear
            Reset-ControlDriver $Dir $walker $homeTruck
            Save-RescueCheckpoint $Dir 'controls-walk' $report.walk
        }
        if ($Trial -in 'Full','Cabin') {
            $stage='use own door'
            $null=Invoke-ControlExit $Dir $walker
            if ([IO.File]::Exists("$Dir/wheel-screens")) {
                $stage='wheel screens on foot'
                $report.wheelScreens=Invoke-WheelScreens -Dir $Dir -Walker $walker -Driver $Driver
                if ($report.wheelScreens.status -cne 'PASS') { throw 'Unverified on-foot menu screens.' }
                $stage='use own door'
            }
            $report.board=Invoke-CabinPassenger -Dir $Dir -Walker $walker -Driver $walker
            if ($report.board.mode -cne 'Driving' -or $report.board.seat -ne 0 -or $report.board.truck -ne $homeTruck) {
                throw 'The walker did not re-enter the original driver seat.'
            }
            $stage='physical hook and passenger entry'
            $null=Invoke-ControlExit $Dir $walker
            $report.hook=Invoke-CabinHook -Dir $Dir -Walker $walker -Driver $Driver
            if ($report.hook.truck -ne $report.truck -or $report.hook.pickupCancelled -ne $true -or
                $report.hook.mode -cne 'Walking') { throw 'Missing pickup and cancellation at the selected truck.' }
            $report.ride=Invoke-CabinPassenger -Dir $Dir -Walker $walker -Driver $Driver
            if ($report.ride.mode -cne 'Riding' -or $report.ride.seat -ne 1 -or $report.ride.truck -ne $report.truck) {
                throw 'Wrong passenger ride.'
            }
            $stage='independent cameras in both seats'
            $null=Wait-FieldFact $Dir 'a shared truck with hood views' {param($s)
                (Test-ControlMount $s[$walker] Riding $true) -and (Test-ControlMount $s[$Driver] Driving $true) -and
                    $s[$walker].current -eq $report.truck -and $s[$Driver].current -eq $report.truck -and
                    $s[$walker].view.generation -eq $s[$Driver].view.generation
            }
            Test-ControlToggle $Dir $walker Riding
            $report.sight=Invoke-ViewTrial -Run $Dir -Driver $Driver -Scene Parked
            if ($report.sight.checks.Count -lt 8 -or @($report.sight.checks | Where-Object {
                $_.truck -ne $report.truck -or $_.generation -ne $start[$Driver].view.generation
            }).Count) { throw 'Sightline truck changed.' }
            Save-RescueCheckpoint $Dir 'controls-seats' $report.sight
            if ($CabinGear) {
                $stage='passenger door sound and flashlight'
                $entry=Wait-FieldFact $Dir 'paired closing sound at the occupied passenger door' {param($s)
                    Test-CrewDoor $s $walker $Driver $report.truck 1 $true
                }
                $report.doorIn=$entry[$walker].effects.door.id
                $report.light=Invoke-CrewLamp $Dir $walker $Driver Riding
            }
            if ($Navigation) {
                $stage='passenger wheel and navigation'
                $report.navigation=Invoke-NavigationTrial -Dir $Dir -Walker $walker -Driver $Driver
                Save-RescueCheckpoint $Dir 'controls-navigation' $report.navigation
            }
            if ($CabinGear) {
                $stage='radio snapshot on both native decks'
                $radio=Wait-FieldFact $Dir 'same confirmed radio setting in both seats' {param($s)
                    Test-CrewStation $s $walker $Driver
                }
                Save-RescueCheckpoint $Dir 'controls-radio' $radio
                $report.radio=[ordered]@{shared=$true;sequence=$radio[$Driver].cabin.sequence; passengerEdit='UNRUN'}
            }
            if ([IO.File]::Exists("$Dir/radio")) {
                $stage='one real passenger Music selection and paired stock readback'
                $report.radio=Invoke-RadioTrial -Dir $Dir -Walker $walker -Driver $Driver
            }
            if ([IO.File]::Exists("$Dir/traildrive")) {
                $stage='driver and passenger cross a stock challenge gate'
                $report.trailDrive=Invoke-TrailDrive -Dir $Dir -Walker $walker -Driver $Driver
                Save-RescueCheckpoint $Dir 'controls-trail-drive' $report.trailDrive
            }
            if ([IO.File]::Exists("$Dir/map-drive")) {
                $stage='tracking a moving truck in the passenger inset'
                $report.mapDrive=Invoke-MapDriveTrial -Dir $Dir -Walker $walker -Driver $Driver
                Save-RescueCheckpoint $Dir 'controls-map-drive' $report.mapDrive
            }
            $stage='passenger E exit and recovery'
            if ($Brake) {
                $stage='passenger brake press and release'
                $report.brake=Invoke-PassengerBrakeTrial -Dir $Dir -Walker $walker -Driver $Driver
                $stage='passenger E exit and recovery'
            }
            $null=Invoke-ControlExit $Dir $walker Riding
            if ([IO.File]::Exists("$Dir/grip-move")) {
                $stage='release the grip on a moving door'
                $report.gripMove=Invoke-GripMove $Dir $walker $Driver
                if ($report.gripMove.status -cne 'PASS') { throw 'Moving door grip incomplete.' }
            }
            if ($CabinGear) {
                $left=Wait-FieldFact $Dir 'exit sound and released radio' {param($s)
                    $s[$walker].cabin.sequence -eq 0 -and !$s[$walker].cabin.truck.Generation -and
                    $s[$walker].effects.door.id -ne $report.doorIn -and (Test-CrewDoor $s $walker $Driver $report.truck 1 $false)
                }
                $report.doorOut=$left[$walker].effects.door.id
            }
            Reset-ControlDriver $Dir $walker $homeTruck
        }
        if ($Trial -in 'Full','Picker') {
            $stage='Q selection and native cable'
            $owner=if ($Own) { $walker } else { $Driver }
            $null=Invoke-ControlExit $Dir $walker
            $report.winch=Invoke-PickerRoute -Dir $Dir -Walker $walker -Driver $owner -Portable:$Portable -Standing:$Standing
            if ($Standing -and $report.winch.point -cne 'Standing') { throw 'The selected point was not a standing tree.' }
            if ($report.winch.status -cne 'PASS' -or $report.winch.operator -ne $walker -or
                $report.winch.driver -ne $owner -or $report.winch.truck -ne $start[$owner].current -or
                $report.winch.loadedWinch.detached -ne $true) { throw 'Incomplete picker route on the selected truck.' }
            Reset-ControlDriver $Dir $walker $homeTruck
            Save-RescueCheckpoint $Dir 'controls-winch' $report.winch
        }
        $stage='same drivers restored'
        $end=Wait-FieldFact $Dir 'both drivers restored' { param($s)
            (Test-FieldParked $s) -and (Test-ControlMount $s.Host Driving $true) -and (Test-ControlMount $s.Guest Driving $true)
        }
        foreach ($side in 'Host','Guest') {
            $a=$start[$side]; $b=$end[$side]
            if ($a.run -cne $b.run -or $a.pid -ne $b.pid -or $a.me -ne $b.me -or $a.current -ne $b.current -or
                $a.view.generation -ne $b.view.generation -or $a.atMs -ge $b.atMs -or
                $a.samples -ge $b.samples -or $a.tick -ge $b.tick) { throw "The $side identity changed or stopped." }
        }
        $report.status='PASS'
        return $report
    } catch {
        Save-RescueCheckpoint $Dir 'controls-error' @{stage=$stage;result=$report;pair=(Get-FieldPair $Dir $walker)}
        throw "Controls stopped at $stage. $($_.Exception.Message)"
    }
}
