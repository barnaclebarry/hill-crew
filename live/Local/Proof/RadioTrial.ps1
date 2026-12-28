#Requires -Version 7.2
# Opt-in Controls only, after the paired parked navigation check. No content
# or titles are read. Both endpoints must confirm the same stock selection.
function Test-CabinCounters($Row,[string[]]$Names) {
    foreach ($key in $Names) {
        if (($Row.$key -isnot [long] -and $Row.$key -isnot [int]) -or $Row.$key -lt 0) { return $false }
    }
    return $true
}
function Test-CabinWheel($Now,$Previous,[string]$Choice) {
    return ((Test-CabinPaint $Now $Previous $Choice) -and
        $Now.navigation.wheel.closed -eq $Previous.navigation.wheel.closed+1)
}
function Test-CabinPaint($Now,$Previous,[string]$Choice) {
    $w=$Now.navigation.wheel
    $before=$Previous.navigation.wheel
    return ((Test-CabinCounters $w @('opened','closed','frames','native')) -and
        $w.opened -eq $before.opened+1 -and $w.mode -ceq $Now.mode -and
        $w.frames -ge 2 -and $w.native -eq $w.frames -and $w.neutral -is [bool] -and !$w.neutral -and
        $w.selected -ceq $Choice -and $w.painted -ceq $Choice -and $Choice -cin $w.enabled -and
        (($w.order|Sort-Object) -join ',') -ceq 'Camera,Compendium,Ignition,Map,Music,Photo,Tools,Winch')
}
function Test-CabinViews($Pair,[string]$Walker,[string]$Driver,$Before,[switch]$Outside) {
    if ($Walker -eq $Driver -or !(Test-FieldParked $Pair) -or
        !(Test-ControlMount $Pair[$Driver] Driving $true)) { return $false }
    if ($Outside) {
        if (!(Test-ControlWalker $Pair $Walker)) { return $false }
    } elseif (!(Test-ControlMount $Pair[$Walker] Riding $true) -or
        $Pair[$Walker].current -ne $Pair[$Driver].current -or
        $Pair[$Walker].view.generation -ne $Pair[$Driver].view.generation) { return $false }
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role]
        $n=$v.navigation
        if ($v.state -cne 'StateGame' -or $v.crew -isnot [bool] -or !$v.crew -or !$n -or $n.error -or
            $n.stage -cne 'Closed' -or $n.open -isnot [bool] -or $n.open -or !$n.top -or
            $n.wheel.fault -isnot [bool] -or $n.wheel.fault -or
            !(Test-CabinCounters $n.wheel @('opened','closed')) -or $n.wheel.opened -ne $n.wheel.closed -or
            ($role -eq $Walker -and ($n.orbit -isnot [bool] -or !$n.orbit)) -or
            ($role -eq $Driver -and ($n.driving -isnot [bool] -or !$n.driving))) { return $false }
        if (!$Before) { continue }
        $a=$Before[$role]
        if ($v.run -cne $a.run -or $v.pid -ne $a.pid -or $v.me -ne $a.me -or $v.tick -le $a.tick -or
            $v.atMs -le $a.atMs -or $v.samples -le $a.samples -or $v.current -ne $a.current -or
            $v.view.generation -ne $a.view.generation -or $n.top -cne $a.navigation.top -or
            ($role -eq $Driver -and $n.wheel.opened -ne $a.navigation.wheel.opened) -or
            !(Test-FieldStill $Before $Pair $a.me)) { return $false }
    }
    return $true
}

function Test-RadioPair($Pair,[string]$Walker,[string]$Driver,$Before) {
    if (!(Test-CabinViews $Pair $Walker $Driver $Before) -or !(Test-CrewStation $Pair $Walker $Driver)) { return $false }
    Test-StationReceipt $Pair $Walker $Driver $Before
}

# Validate the two native decks only after the enclosing pair or fleet gate.
function Test-StationReceipt($Pair,[string]$Walker,[string]$Driver,$Before) {
    $leader=$Pair[$Driver].radio
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role]
        $c=$v.cabin
        $r=$v.radio
        $deck=$r.deck
        if (!$r -or $r.error -or !$deck -or
            !(Test-CabinCounters $c @('sequence','published','confirmed','refused')) -or
            !(Test-CabinCounters $c.truck @('NetworkId','Generation')) -or
            !(Test-CabinCounters $c.station @('Track','Album')) -or
            !(Test-CabinCounters $r @('receipts','menus','changes')) -or
            !(Test-CabinCounters $deck @('album','index','track','count')) -or $deck.playing -isnot [bool] -or
            $deck.count -lt 2 -or $deck.index -ge $deck.count -or ($deck.track-$deck.index) -notin 0,1 -or
            $deck.album -gt 1023 -or $deck.track -gt 4095 -or $c.station.Track -ne $deck.track -or
            $c.station.Album -ne $deck.album -or $c.station.Playing -ne $deck.playing -or
            $r.busy -isnot [bool] -or $r.busy) { return $false }
        foreach ($key in 'album','track','index','count','playing') {
            if ($deck.$key -ne $leader.deck.$key) { return $false }
        }
        $edited=[bool]$Before -and $role -eq $Walker
        foreach ($key in 'performed','cancelled','returned') {
            if ($r.$key -isnot [bool] -or $r.$key -ne $edited) { return $false }
        }
        if ($r.menus -ne [int]$edited -or $r.changes -ne [int]$edited) { return $false }
        if (!$Before) { continue }
        $a=$Before[$role].radio
        $prior=$Before[$role].cabin
        if (!(Test-CabinCounters $r @('sequenceSeen','player','truck','incarnation','album','track')) -or
            $r.sequenceSeen -ne $c.sequence -or $c.sequence -le $prior.sequence -or
            $r.player -ne $Pair[$Walker].me -or $r.truck -ne $v.current -or $r.incarnation -ne $v.view.generation -or
            $r.snapshot -isnot [bool] -or $r.snapshot -or $r.restart -isnot [bool] -or $r.restart -or
            $r.playing -isnot [bool] -or $r.playing -ne $deck.playing -or $r.track -ne $deck.track -or
            $r.album -ne $deck.album -or $deck.album -ne $a.deck.album -or $deck.count -ne $a.deck.count -or
            $deck.track -eq $a.deck.track -or $deck.index -eq $a.deck.index -or
            $deck.track-$deck.index -ne $a.deck.track-$a.deck.index -or
            $c.published -ne $prior.published+[int]$edited -or $c.confirmed -ne $prior.confirmed+1 -or
            $r.receipts -ne $a.receipts+1) { return $false }
        if ($edited -and ($r.binding -isnot [string] -or $r.binding -cnotmatch '^[a-z][a-zA-Z0-9]*Key$' -or
            !(Test-CabinWheel $v $Before[$role] Music))) { return $false }
    }
    return $true
}

# Both snapshots have already passed the paired or fleet receipt check.
# An unchanged sequence alone cannot establish which station was retained.
function Test-StationRetained($Confirmed,$After,[string]$Walker,[string]$Driver) {
    if ($Walker -ceq $Driver) { return $false }
    foreach ($role in $Walker,$Driver) {
        $first=$Confirmed[$role]
        $last=$After[$role]
        if (!$first.radio.deck -or !$last.radio.deck -or $last.run -cne $first.run -or
            $last.pid -ne $first.pid -or $last.me -ne $first.me -or $last.current -ne $first.current -or
            $last.view.generation -ne $first.view.generation -or $last.tick -le $first.tick -or
            $last.atMs -lt $first.atMs+600 -or $last.cabin.sequence -ne $first.cabin.sequence) { return $false }
        foreach ($name in 'album','track','index','count','playing') {
            if ($last.radio.deck.$name -ne $first.radio.deck.$name) { return $false }
        }
    }
    return $true
}

function Invoke-RadioTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -eq $Driver -or ![IO.File]::Exists("$Dir/radio") -or ![IO.File]::Exists("$Dir/live") -or
        ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'Radio requires supervised Controls.' }
    $before=Wait-FieldFact $Dir 'parked cabin with matched stock radio selections' {param($s)
        Test-RadioPair $s $Walker $Driver
    }
    Save-RescueCheckpoint $Dir 'radio-before' $before
    Send-FieldAction $Dir $Walker radio-wheel
    $changed=Wait-FieldFact $Dir 'one passenger selection and both native readbacks' {param($s)
        Test-RadioPair $s $Walker $Driver $before
    }
    Save-RescueCheckpoint $Dir 'radio-confirmed' $changed
    $after=Wait-FieldFact $Dir 'same selection after the menu closes without echoes' {param($s)
        (Test-RadioPair $s $Walker $Driver $before) -and (Test-StationRetained $changed $s $Walker $Driver)
    }
    Save-RescueCheckpoint $Dir 'radio-after' $after
    return [ordered]@{status='PASS';shared=$true;passengerEdit='PASS';passenger=$Walker;driver=$Driver;truck=$after[$Driver].current
        generation=$after[$Driver].view.generation;sequence=$after[$Walker].cabin.sequence;selector='Music'
        selection='SelectSong';nativeReadbacks=2;additionalEdits=0;playing=$after[$Walker].radio.deck.playing}
}

# A separate on-foot check. The walker's own engine must remain unchanged.
# The occupied truck's input owner must confirm each toggle on both copies.
function Test-IgnitionPair($Pair,[string]$Walker,[string]$Driver,[int]$Pulses,$Before,[switch]$StockDriver) {
    if ($Pulses -notin 0,1,2 -or [bool]$Pulses -ne [bool]$Before -or
        !(Test-CabinViews $Pair $Walker $Driver $Before -Outside)) { return $false }
    $truck=$Pair[$Driver].current
    $generation=$Pair[$Driver].view.generation
    $who=$Pair[$Walker].me
    foreach ($role in $Walker,$Driver) {
        $v=$Pair[$role]
        $facts=$v.ignition
        $c=$v.cabin.ignition
        $sent=if (!$StockDriver -and $role -eq $Walker) { $Pulses } else { 0 }
        $owner=if (!$StockDriver -and $role -eq $Driver) { $Pulses } else { 0 }
        $physical=if ($StockDriver -and $role -eq $Driver) { $Pulses } else { 0 }
        if (!$facts -or $facts.error -or $facts.busy -isnot [bool] -or $facts.busy -or
            $facts.stock -isnot [bool] -or $facts.stock -ne [bool]$StockDriver -or
            $facts.held -isnot [bool] -or $facts.held -or
            !(Test-CabinCounters $facts @('nativeDown','nativeActions','nativeUp')) -or
            $facts.nativeDown -ne $physical -or $facts.nativeActions -ne $physical -or $facts.nativeUp -ne $physical -or
            !(Test-CabinCounters $facts @('requests','accepts','switches')) -or
            $facts.requests -ne $sent -or $facts.switches -ne $sent -or $facts.accepts -ne $owner -or
            $c.pending -isnot [bool] -or $c.pending -or !(Test-CabinCounters $c @('presses','sequence','confirmed','refused')) -or
            $c.presses -ne $owner -or $c.confirmed -ne $owner -or $c.refused -ne 0 -or
            (!$owner -and $c.sequence -ne 0) -or $facts.cars.Count -ne 2) { return $false }
        if ($Before -and $Before[$role].ignition.stock -ne [bool]$StockDriver) { return $false }
        if ($StockDriver -and (($role -eq $Driver -and $facts.bound -cne 'iKey') -or
            ($Before -and $v.navigation.wheel.opened -ne $Before[$role].navigation.wheel.opened))) { return $false }
        if ($role -eq $Walker) {
            if (!(Test-CabinCounters $facts.panel @('NetworkId','Generation')) -or
                $facts.panel.NetworkId -ne $truck -or $facts.panel.Generation -ne $generation) { return $false }
            if ($sent -and (!(Test-CabinCounters $facts.requested @('NetworkId','Generation')) -or
                $facts.requested.NetworkId -ne $truck -or $facts.requested.Generation -ne $generation -or
                !(Test-CabinWheel $v $Before[$role] Ignition))) { return $false }
        } elseif ($owner) {
            $a=$facts.accepted
            if (!(Test-CabinCounters $a @('Player','Sequence')) -or !(Test-CabinCounters $a.Truck @('NetworkId','Generation')) -or
                $a.Player -ne $who -or $a.Truck.NetworkId -ne $truck -or $a.Truck.Generation -ne $generation -or
                $a.Sequence -ne $c.sequence -or $c.sequence -le $Before[$role].cabin.ignition.sequence) { return $false }
        }
        foreach ($person in $Pair[$Walker].me,$Pair[$Driver].me) {
            $car=@($v.cars | Where-Object owner -eq $person)
            $motor=@($facts.cars | Where-Object owner -eq $person)
            if ($motor.Count -ne 1 -or $car.Count -ne 1 -or $car[0].id -ne $motor[0].id) { return $false }
            $engine=$motor[0]
            if (!(Test-CabinCounters $engine @('owner','id')) -or $engine.local -isnot [bool] -or
                $engine.local -ne ($person -eq $v.me) -or $engine.started -isnot [bool] -or
                $engine.server -isnot [bool] -or $engine.server -ne ($role -eq 'Host') -or
                $engine.motor -isnot [bool] -or $engine.motor -ne $engine.started -or
                ($engine.rpm -isnot [long] -and $engine.rpm -isnot [int] -and $engine.rpm -isnot [double]) -or
                ![double]::IsFinite($engine.rpm) -or $engine.rpm -lt 0 -or ($engine.rpm -gt 0) -ne $engine.motor -or
                $engine.running -isnot [bool] -or
                $engine.cranking -isnot [bool] -or $engine.cranking -or
                $engine.blocked -isnot [bool] -or ($engine.id -eq $truck -and $engine.blocked)) { return $false }
            $other=@($Pair[$Driver].ignition.cars | Where-Object owner -eq $person)
            # On the parked spawn IsEngineStarted can already be true with
            # EngineRunning false. Compare each signal to its own peer, then
            # require the native start state itself to change on the target.
            if ($other.Count -ne 1 -or $other[0].id -ne $engine.id -or
                $other[0].started -ne $engine.started -or $other[0].running -ne $engine.running) { return $false }
            if (!$Pulses) { continue }
            $old=@($Before[$role].ignition.cars | Where-Object owner -eq $person)
            if ($old.Count -ne 1 -or $old[0].id -ne $engine.id -or
                ($old[0].started -ne $engine.started) -ne ($engine.id -eq $truck) -or
                ($engine.id -ne $truck -and $old[0].running -ne $engine.running)) { return $false }
        }
    }
    return $true
}

# A separate command-delivery experiment. It does not turn stock disagreement
# into a passing paired engine test. Each selection is a fresh Q on the same panel.
function Test-DeliveryEdges($Prior,$Engine,[long]$Sent,[bool]$Server) {
    $a=$Prior.observation
    $b=$Engine.observation
    if (!$a -or !$b -or $a.issue -or $b.issue -or !(Test-CabinCounters $b @('samples','edges','last')) -or
        $b.samples -le $a.samples -or $b.last -le $a.last -or $b.edges -le $a.edges) { return $false }
    $previous=$a.changes[-1]
    if (!$previous -or $previous.edge -ne $a.edges -or $previous.held -or $previous.current -or
        $previous.pending -or $previous.confirmed -or $previous.started -ne $Prior.started -or
        $previous.motor -ne $Prior.motor) { return $false }
    $counts=@{current=0;confirmed=0;pending=0;motor=0;started=0}
    foreach ($entry in $b.changes) {
        if ($entry.edge -le $a.edges) { continue }
        if (!(Test-CabinCounters $entry @('edge','atMs','tick')) -or $entry.edge -ne $previous.edge+1 -or
            $entry.tick -lt $previous.tick -or $entry.atMs -lt $previous.atMs -or
            $entry.atMs -lt $Sent-40 -or $entry.atMs -gt $Sent+2000 -or
            $entry.held -isnot [bool] -or $entry.held) { return $false }
        foreach ($key in @('current','confirmed','pending','motor','started')) {
            if ($entry.$key -isnot [bool]) { return $false }
            if ($entry.$key -ne $previous.$key -and ($entry.$key -or $key -in 'motor','started')) {
                $counts[$key]++
            }
        }
        $previous=$entry
    }
    return ($previous.edge -eq $b.edges -and !$previous.current -and !$previous.confirmed -and !$previous.pending -and
        $previous.started -eq $Engine.started -and $previous.motor -eq $Engine.motor -and
        $counts.current -eq 1 -and $counts.confirmed -le 1 -and $counts.pending -le [int]$Engine.local -and
        $counts.motor -le 1 -and $counts.started -le 1 -and (!$Server -or ($counts.motor -eq 1 -and $counts.started -eq 1)))
}

# Both HUDs must have a current, matching server sample from this generation.
# The stock client flags remain a separate observation even on a display pass.
function Test-EngineReadback($Pair,[string]$Driver,[bool]$On,$Before) {
    $id=$Pair[$Driver].current
    $generation=$Pair[$Driver].view.generation
    $serial=0
    foreach ($side in 'Host','Guest') {
        $row=@($Pair[$side].ignition.cars|Where-Object id -eq $id)
        if ($row.Count -ne 1) {return $false}
        $v=$row[0].display
        if (!$v -or !(Test-CabinCounters $v @('Serial')) -or $v.Serial -le 0 -or
            !(Test-CabinCounters $v.Truck @('NetworkId','Generation')) -or
            $v.Truck.NetworkId -ne $id -or $v.Truck.Generation -ne $generation -or
            $v.Started -isnot [bool] -or $v.Started -ne $On -or $v.Starting -isnot [bool] -or $v.Starting -or
            ($serial -and $serial -ne $v.Serial)) {return $false}
        $serial=$v.Serial
        if ($Before) {
            $old=@($Before[$side].ignition.cars|Where-Object id -eq $id)
            if ($old.Count -ne 1 -or !$old[0].display -or $serial -le $old[0].display.Serial -or
                $old[0].display.Started -eq $On) {return $false}
        }
    }
    return $true
}

function Test-IgnitionDelivery($Pair,[string]$Walker,[string]$Driver,[int]$Pulse,$Before,$Initial,[switch]$Authority) {
    if ($Authority -and !(Test-EngineReadback $Pair $Driver ($Pulse -eq 2) $Before)) { return $false }
    if ($Pulse -notin 1,2 -or !$Before -or !$Initial -or !(Test-CabinViews $Pair $Walker $Driver $Before -Outside)) { return $false }
    $truck=$Initial[$Driver].current
    $generation=$Initial[$Driver].view.generation
    $request=$Pair[$Walker].ignition
    $owner=$Pair[$Driver].ignition
    $grant=$owner.accepted
    if (!(Test-CabinCounters $request @('requestedAt')) -or !(Test-CabinCounters $owner @('acceptedAt')) -or
        $request.requestedAt -le $Before[$Walker].atMs -or $owner.acceptedAt -le $Before[$Driver].atMs -or
        $owner.acceptedAt -lt $request.requestedAt-40 -or $owner.acceptedAt -gt $request.requestedAt+1500 -or
        !(Test-CabinCounters $grant @('Player','Sequence')) -or $grant.Player -ne $Pair[$Walker].me -or
        $grant.Sequence -ne $Pair[$Driver].cabin.ignition.sequence -or
        $grant.Sequence -le $Before[$Driver].cabin.ignition.sequence -or
        !(Test-CabinWheel $Pair[$Walker] $Before[$Walker] Ignition)) { return $false }
    foreach ($key in $request.panel,$request.requested,$grant.Truck) {
        if (!(Test-CabinCounters $key @('NetworkId','Generation')) -or
            $key.NetworkId -ne $truck -or $key.Generation -ne $generation) { return $false }
    }
    foreach ($role in 'Host','Guest') {
        $v=$Pair[$role]; $i=$v.ignition; $c=$v.cabin.ignition
        $sent=if ($role -eq $Walker) { $Pulse } else { 0 }
        $press=$Pulse-$sent
        if ($i.error -or $i.delivery -isnot [bool] -or !$i.delivery -or $i.stock -isnot [bool] -or $i.stock -or
            $i.held -isnot [bool] -or $i.held -or $i.busy -isnot [bool] -or $i.busy -or $i.cars.Count -ne 2 -or
            !(Test-CabinCounters $i @('nativeDown','nativeActions','nativeUp','requests','accepts','switches')) -or
            $i.nativeDown -or $i.nativeActions -or $i.nativeUp -or
            $i.requests -ne $sent -or $i.switches -ne $sent -or $i.accepts -ne $press -or
            $c.pending -isnot [bool] -or $c.pending -or !(Test-CabinCounters $c @('presses','sequence','confirmed','refused')) -or
            $c.presses -ne $press -or $c.confirmed+$c.refused -ne $press -or (!$press -and $c.sequence) -or
            ($c.refused -and ($Authority -or $role -ne 'Guest')) -or
            ($c.refused -gt $Before[$role].cabin.ignition.refused -and $v.atMs -lt $owner.acceptedAt+6000)) { return $false }
        foreach ($person in $Initial[$Walker].me,$Initial[$Driver].me) {
            $engine=@($i.cars | Where-Object owner -eq $person)
            $prior=@($Before[$role].ignition.cars | Where-Object owner -eq $person)
            $first=@($Initial[$role].ignition.cars | Where-Object owner -eq $person)
            $body=@($v.cars | Where-Object owner -eq $person)
            if ($engine.Count -ne 1 -or $body.Count -ne 1 -or $prior.Count -ne 1 -or $first.Count -ne 1) { return $false }
            $e=$engine[0]; $p=$prior[0]
            if (!(Test-CabinCounters $e @('owner','id')) -or $e.id -ne $p.id -or $e.id -ne $first[0].id -or
                $e.id -ne $body[0].id -or $e.local -isnot [bool] -or $e.local -ne ($person -eq $v.me) -or
                $e.server -isnot [bool] -or $e.server -ne ($role -eq 'Host') -or
                $e.started -isnot [bool] -or $e.running -isnot [bool] -or $e.motor -isnot [bool] -or
                $e.cranking -isnot [bool] -or $e.cranking -or $e.blocked -isnot [bool] -or $e.blocked -or
                ($e.rpm -isnot [long] -and $e.rpm -isnot [int] -and $e.rpm -isnot [double]) -or
                ![double]::IsFinite($e.rpm) -or $e.rpm -lt 0 -or $null -eq $e.gas -or $e.gas -ne 0 -or
                $e.observation.issue -or $e.observation.samples -le $p.observation.samples) { return $false }
            if ($person -ne $Initial[$Driver].me) {
                if ($e.id -eq $truck -or $e.started -ne $p.started -or $e.motor -ne $p.motor -or
                    $e.running -ne $p.running -or $e.observation.edges -ne $p.observation.edges) { return $false }
                continue
            }
            # In the authority trial, prove one real engine transition on the simulator.
            # The separate button experiment still requires the exact edge on both clients.
            if ($e.id -ne $truck -or (($e.server -or !$Authority) -and
                !(Test-DeliveryEdges $p $e $owner.acceptedAt $e.server))) { return $false }
            if ($e.server -and ($e.started -ne ($Pulse -eq 2) -or $e.motor -ne $e.started -or
                ($Pulse -eq 1 -and $e.rpm -ne 0) -or ($Pulse -eq 2 -and
                [math]::Abs($e.rpm-$first[0].rpm) -gt .05*$first[0].rpm))) { return $false }
        }
    }
    return $true
}

function Invoke-IgnitionDelivery([string]$Dir,[string]$Walker,[string]$Driver) {
    $authority=[IO.File]::Exists("$Dir/ignition-authority")
    if ($authority -and [IO.File]::ReadAllText("$Dir/ignition-authority").Trim() -cne $Driver) {
        throw 'Wrong authority test driver.'
    }
    if ([IO.File]::Exists("$Dir/stock-ignition") -or ![IO.File]::Exists("$Dir/ignition") -or
        ![IO.File]::Exists("$Dir/ignition-delivery") -or ![IO.File]::Exists("$Dir/live") -or
        ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/ignition-delivery").Trim() -cne $Driver -or $Walker -eq $Driver) {
        throw 'The separate ignition delivery route requires a named supervised pair.'
    }
    $base=Wait-FieldFact $Dir 'paired idle, no stock driver input' {param($s)
        (!$authority -or (Test-EngineReadback $s $Driver $true $null)) -and
        (Test-IgnitionPair $s $Walker $Driver 0) -and $s.Host.ignition.delivery -and $s.Guest.ignition.delivery -and
        @($s.Host.ignition.cars|Where-Object { $_.id -eq $s[$Driver].current -and $_.started -and $_.rpm -gt 0 }).Count -eq 1
    }
    Save-RescueCheckpoint $Dir 'ignition-delivery-before' $base
    $prior=$base
    $rows=@()
    foreach ($pulse in 1,2) {
        Send-FieldAction $Dir $Walker ignition-wheel
        $check=if ($authority) {'one host engine transition and two fresh matching wheel states'}
            else {'one received button on both copies and a settled state-authority engine'}
        $changed=Wait-FieldFact $Dir $check {param($s)
            Test-IgnitionDelivery $s $Walker $Driver $pulse $prior $base -Authority:$authority
        } 9
        $settled=Wait-FieldFact $Dir 'same command and state-authority result after one second' {param($s)
            (Test-IgnitionDelivery $s $Walker $Driver $pulse $prior $base -Authority:$authority) -and
            $s[$Driver].cabin.ignition.sequence -eq $changed[$Driver].cabin.ignition.sequence -and
            $s.Host.atMs -ge $changed.Host.atMs+1000 -and $s.Guest.atMs -ge $changed.Guest.atMs+1000
        }
        Save-RescueCheckpoint $Dir "ignition-delivery-$pulse" $settled
        $h=$settled.Host.ignition.cars|Where-Object id -eq $base[$Driver].current
        $g=$settled.Guest.ignition.cars|Where-Object id -eq $base[$Driver].current
        $rows+=[ordered]@{hostStarted=$h.started;guestStarted=$g.started;hostMotor=$h.motor;guestMotor=$g.motor
            hostDisplay=$h.display;guestDisplay=$g.display
            hostRpm=$h.rpm;guestRpm=$g.rpm;hostPhysics=$h.physics;guestPhysics=$g.physics
            strictPair=((Test-IgnitionPair $changed $Walker $Driver $pulse $prior) -and
                (Test-IgnitionPair $settled $Walker $Driver $pulse $prior))}
        $prior=$settled
    }
    foreach ($role in 'Host','Guest') {
        if (!(Test-FieldStill $base $settled $base[$role].me)) { throw 'Truck moved during the delivery comparison.' }
    }
    if ($authority) {
        return [ordered]@{status='PASS';scope='authority-and-both-huds';source='walker-Q';operator=$Walker;driver=$Driver
            truck=$base[$Driver].current;generation=$base[$Driver].view.generation;ownerPresses=2;homePresses=0
            restored=$true;peerAgreement=($rows[0].strictPair -and $rows[1].strictPair);observed=$rows}
    }
    return [ordered]@{status='DELIVERY_ONLY';source='walker-Q';operator=$Walker;driver=$Driver
        truck=$base[$Driver].current;generation=$base[$Driver].view.generation;ownerPresses=2;homePresses=0
        hostRestored=$true;peerAgreement=($rows[0].strictPair -and $rows[1].strictPair);observed=$rows}
}

function Invoke-IgnitionTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -eq $Driver -or ![IO.File]::Exists("$Dir/ignition") -or ![IO.File]::Exists("$Dir/live") -or
        ![IO.File]::Exists("$Dir/watch") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') { throw 'Ignition requires supervised Controls.' }
    if ([IO.File]::Exists("$Dir/ignition-delivery")) { return Invoke-IgnitionDelivery $Dir $Walker $Driver }
    $isStockControl=[IO.File]::Exists("$Dir/stock-ignition")
    if ($isStockControl -and [IO.File]::ReadAllText("$Dir/stock-ignition").Trim() -cne $Driver) {
        throw 'Stock ignition control requires the named driver.'
    }
    $operator=if ($isStockControl) { $Driver } else { $Walker }
    $label=if ($isStockControl) { 'stock-ignition' } else { 'ignition' }
    $before=Wait-FieldFact $Dir 'walker facing the occupied parked vehicle' {param($s)
        Test-IgnitionPair $s $Walker $Driver 0 -StockDriver:$isStockControl
    }
    Save-RescueCheckpoint $Dir "$label-before" $before
    $truck=$before[$Driver].current
    $prior=$before
    foreach ($pulse in 1,2) {
        Send-FieldAction $Dir $operator ignition-wheel
        $changed=Wait-FieldFact $Dir 'single owner toggle on the intended vehicle' {param($s)
            Test-IgnitionPair $s $Walker $Driver $pulse $prior -StockDriver:$isStockControl
        }
        $stable=Wait-FieldFact $Dir 'both native engines settled' {param($s)
            (Test-IgnitionPair $s $Walker $Driver $pulse $prior -StockDriver:$isStockControl) -and
                $s[$Driver].cabin.ignition.sequence -eq $changed[$Driver].cabin.ignition.sequence -and
                $s[$Driver].atMs -ge $changed[$Driver].atMs+700 -and $s[$Walker].atMs -ge $changed[$Walker].atMs+700
        }
        Save-RescueCheckpoint $Dir "$label-$pulse" $stable
        $prior=$stable
    }
    foreach ($side in $Walker,$Driver) {
        if (!(Test-FieldStill $before $stable $before[$side].me)) { throw 'A parked truck moved during ignition.' }
    }
    if ($isStockControl) {
        return [ordered]@{status='PASS';source='stock-driver-I';operator=$Driver;driver=$Driver;truck=$truck
            generation=$before[$Driver].view.generation;nativePresses=2;ownerPresses=0;walkerRequests=0;restored=$true}
    }
    return [ordered]@{status='PASS';source='walker-Q';operator=$Walker;driver=$Driver;truck=$truck;generation=$before[$Driver].view.generation
        ownerPresses=2;homePresses=0;restored=$true}
}
