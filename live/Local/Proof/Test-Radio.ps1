#Requires -Version 7.2
# Offline only. Replay both driver assignments without using the launcher.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/Controls.ps1"
. "$PSScriptRoot/RadioTrial.ps1"
$count=0
function Assert-CabinReplay([bool]$Passed,[string]$Name) {
    if (!$Passed) { throw "Cabin wheel replay failed for $Name." }
    $script:count++
}
function New-RadioPair([string]$Walker,[bool]$Changed) {
    $pair=@{}
    $id=@{Host=2;Guest=3}
    $truck=505-$id[$Walker]
    $d=[int]$Changed
    $cars=foreach ($num in 2,3) { @{owner=$num;id=500+$num;x=$num*5;z=0;speed=0;cable=@{generation=29}} }
    foreach ($role in 'Host','Guest') {
        $ride=$role -eq $Walker
        $selected=$ride -and $Changed
        $edit=[int]$selected
        $mode=if ($ride) {'Riding'} else {'Driving'}
        $native=if ($ride) {'Orbit'} else {'Hood'}
        $pair[$role]=@{run='fixture';pid=100+$id[$role];me=$id[$role];mode=$mode;paused=$false;crew=$true
            state='StateGame';atMs=100+1500*$d;tick=30+50*$d;samples=10+45*$d;current=$truck;cars=$cars
            view=@{mode=$mode;truck=$truck;seat=[int]$ride;hood=$true;first=$false;generation=29;selected=$native;live=$native}
            navigation=@{stage='Closed';open=$false;orbit=$ride;driving=!$ride
                top=if ($ride) {'UIWithCameraZoomAndOrbit'} else {'Driving'}
                wheel=@{fault=$false;opened=3+$edit;closed=3+$edit;frames=8;native=8;mode=$mode;neutral=!$selected
                    selected='Music';painted='Music';enabled=@('Music','Map')
                    order=@('Winch','Tools','Ignition','Music','Map','Camera','Photo','Compendium')}}
            cabin=@{truck=@{NetworkId=$truck;Generation=29};sequence=10+3*$d;published=2+$edit
                confirmed=1+$d;refused=0;station=@{Album=1;Track=4+$d;Playing=$true}}
            radio=@{sequenceSeen=10+3*$d;receipts=3+$d;menus=$edit;changes=$edit;performed=$selected
                returned=$selected;cancelled=$selected;binding='upArrowKey';busy=$false;player=$id[$Walker]
                truck=$truck;incarnation=29;album=1;track=4+$d;playing=$true;snapshot=$false;restart=$false
                deck=@{album=1;track=4+$d;playing=$true;index=3+$d;count=6}}}
    }
    return $pair | ConvertTo-Json -Depth 8 -Compress | ConvertFrom-Json -AsHashtable
}
foreach ($walker in 'Host','Guest') {
    $driver=if ($walker -eq 'Host') {'Guest'} else {'Host'}
    $before=New-RadioPair $walker $false
    $after=New-RadioPair $walker $true
    Assert-CabinReplay (Test-RadioPair $before $walker $driver) "$walker settled"
    Assert-CabinReplay (Test-RadioPair $after $walker $driver $before) "$walker active native selection"
    Assert-CabinReplay (!(Test-RadioPair $after $walker $walker $before)) 'duplicate role'
    $retained=New-RadioPair $walker $true
    foreach ($v in $retained.Values) { $v.atMs+=600; $v.tick+=30 }
    Assert-CabinReplay (Test-StationRetained $after $retained $walker $driver) 'held for 600 ms'
    foreach ($role in $walker,$driver) {
        $retained[$role].atMs--
        Assert-CabinReplay (!(Test-StationRetained $after $retained $walker $driver)) "$role early hold"
        $retained[$role].atMs++
        $retained[$role].cabin.sequence++
        Assert-CabinReplay (!(Test-StationRetained $after $retained $walker $driver)) "$role changed sequence"
        $retained[$role].cabin.sequence--
    }
    # All readbacks agree with one another, but not with the original edit.
    foreach ($v in $retained.Values) {
        $v.radio.deck.index++; $v.radio.deck.track++; $v.radio.track++; $v.cabin.station.Track++
    }
    Assert-CabinReplay ((Test-RadioPair $retained $walker $driver $before) -and
        !(Test-StationRetained $after $retained $walker $driver)) 'rewritten station with same receipt'
    foreach ($role in $walker,$driver) {
        foreach ($field in 'cabin.sequence','sequenceSeen','cabin.published','cabin.confirmed','receipts','cabin.refused',
            'truck.NetworkId','truck.Generation','station.Playing','station.Album','station.Track',
            'menus','changes','performed','returned','cancelled','busy','player','truck','incarnation','album',
            'track','playing','restart','snapshot','deck.index','deck.count','deck.album','deck.track','deck.playing') {
            $prefix,$name=$field.Split('.')
            $r=$after[$role].radio
            if (!$name) { $name=$prefix }
            elseif ($prefix -eq 'cabin') { $r=$after[$role].cabin }
            elseif ($prefix -eq 'deck') { $r=$r.deck }
            else { $r=$after[$role].cabin[$prefix] }
            $original=$r[$name]
            $r[$name]=if ($original -is [bool]) {!$original} else {$original+1}
            Assert-CabinReplay (!(Test-RadioPair $after $walker $driver $before)) "$role $field mismatch"
            $r[$name]="$original"
            Assert-CabinReplay (!(Test-RadioPair $after $walker $driver $before)) "$role $field text"
            $r[$name]=$original
        }
    }
    foreach ($field in 'opened','closed','frames','native','painted','selected','enabled','order','neutral','mode') {
        $w=$after[$walker].navigation.wheel
        $old=$w[$field]
        $w[$field]=$null
        Assert-CabinReplay (!(Test-RadioPair $after $walker $driver $before)) "missing $field"
        $w[$field]=$old
    }
    foreach ($change in @(
        { $v[$driver].cars[0].speed=.9 }, { $v[$walker].tick=$before[$walker].tick },
        { $v[$walker].radio.binding='' }, { $v[$driver].state='StateMusicMenu' },
        { $v[$walker].paused=$true }, { $v[$driver].pid++ }, { $v[$walker].view.generation++ },
        { $v[$driver].navigation.wheel.opened++; $v[$driver].navigation.wheel.closed++ },
        { foreach ($row in $v.Values) { $row.cabin.station.Track--; $row.radio.track--; $row.radio.deck.track--; $row.radio.deck.index-- } }
    )) {
        $v=New-RadioPair $walker $true
        & $change
        Assert-CabinReplay (!(Test-RadioPair $v $walker $driver $before)) "rejected $change"
    }
    Assert-CabinReplay (Test-RadioPair $after $walker $driver $before) 'unchanged source'
}

function New-IgnitionPair([string]$Walker,[int]$Pulses,[switch]$StockDriver) {
    $pair=New-RadioPair $Walker $false
    $who=$pair[$Walker].me
    $truck=$pair[$Walker].current
    $key=@{NetworkId=$truck; Generation=29}
    foreach ($v in $pair.Values) {
        $outside=$v.me -eq $who
        $req=if (!$StockDriver -and $outside) { $Pulses } else { 0 }
        $owner=if (!$StockDriver -and !$outside) { $Pulses } else { 0 }
        $physical=if ($StockDriver -and !$outside) { $Pulses } else { 0 }
        $v.samples+=50*$Pulses; $v.tick+=25*$Pulses; $v.atMs+=900*$Pulses
        $v.people=foreach ($num in 2,3) {
            @{owner=$num;seated=$num -ne $who;carrying=$false;x=1;y=1;z=1;mesh=$true;supported=$true;drawnLayer=$true}
        }
        $v.cabin.ignition=@{sequence=5*$owner;presses=$owner;confirmed=$owner;refused=0;pending=$false}
        $v.ignition=@{panel=$key;requests=$req;requested=$key;accepts=$owner;busy=$false;switches=$req
            stock=[bool]$StockDriver;held=$false;bound=if (!$outside) { 'iKey' }
            nativeDown=$physical;nativeUp=$physical;nativeActions=$physical
            accepted=@{Truck=$key;Player=$who;Sequence=5*$owner}
            cars=foreach ($num in 2,3) {
                $on=$num -ne $who -and $Pulses -eq 1
                @{id=500+$num;owner=$num;local=$v.me -eq $num;started=$on;running=$on;blocked=$false;cranking=$false
                    server=$v.me -eq $pair.Host.me;motor=$on;rpm=750*[int]$on}
            }}
        if (!$outside) { continue }
        $v.mode='Walking';$v.current=0
        $v.view=@{mode='Walking';seat=-1;first=$true;truck=500+$who;generation=29}
        $v.motion=@{owner=$who;truck=500+$who;firstPerson=$true;gloveEnabled=$true;upperHidden=$true;upperVisible=$false
            grounded=$true;airborne=$false;carrying=$false;speed=0;input=@{x=0;z=0;sprint=$false;jump=$false}}
        $v.navigation.wheel=@{fault=$false;opened=3+$req;closed=3+$req;frames=8;native=8;mode='Walking';neutral=$false
            selected='Ignition';painted='Ignition';enabled=@('Ignition','Map')
            order=@('Winch','Tools','Ignition','Music','Map','Camera','Photo','Compendium')}
    }
    return $pair | ConvertTo-Json -Depth 8 -Compress | ConvertFrom-Json -AsHashtable
}
foreach ($walker in 'Host','Guest') {
    $driver=if ($walker -eq 'Host') {'Guest'} else {'Host'}
    $base=New-IgnitionPair $walker 0
    Assert-CabinReplay (Test-IgnitionPair $base $walker $driver 0) "$walker eligible parked panel"
    $spawn=New-IgnitionPair $walker 0
    foreach ($peer in $spawn.Values) { foreach($motor in $peer.ignition.cars) {
        $motor.started=$true
        $motor.running=$false
        $motor.motor=$true
        $motor.rpm=750
    } }
    Assert-CabinReplay (Test-IgnitionPair $spawn $walker $driver 0) "$walker parked Emerald Lake engine flags"
    $spawn[$driver].ignition.cars[0].started=$false
    Assert-CabinReplay (!(Test-IgnitionPair $spawn $walker $driver 0)) "reject conflicting engine flags"
    foreach ($pulse in 1,2) {
        $ok=New-IgnitionPair $walker $pulse
        Assert-CabinReplay (Test-IgnitionPair $ok $walker $driver $pulse $base) "$walker paired engine toggle $pulse"
        foreach ($change in @(
            { $v[$driver].cabin.ignition.presses++ }, { $v[$driver].cabin.ignition.pending=$true },
            { $v[$walker].cabin.ignition.presses++ }, { $v[$walker].ignition.requests++ },
            { $v[$driver].cabin.ignition.confirmed-- }, { $v[$driver].cabin.ignition.refused++ },
            { $v[$driver].ignition.accepted.Sequence-- }, { $v[$driver].ignition.accepted.Player=$v[$driver].me },
            { $v[$driver].ignition.accepted.Sequence=[string]$v[$driver].cabin.ignition.sequence },
            { $v[$walker].ignition.panel.NetworkId=[string]$v[$driver].current },
            { $v[$walker].ignition.requested.Generation='29' }, { $v[$driver].ignition.accepted.Truck=$null },
            { $v[$driver].ignition.accepted.Truck.Generation++ }, { $v[$walker].ignition.panel.NetworkId++ },
            { $v[$walker].ignition.requested.Generation++ }, { $v[$walker].navigation.wheel.painted='Music' },
            { $v[$walker].ignition.cars[0].local=!$v[$walker].ignition.cars[0].local },
            { $v.Guest.ignition.cars[0].server=$true }, { $v.Host.ignition.cars[0].motor='false' },
            { $v[$walker].ignition.nativeDown=1 }, { $v[$driver].ignition.held=$true },
            { $v[$driver].ignition.cars[0].rpm=[double]::NaN },
            { $v[$driver].ignition.cars[0].rpm=-1 },
            { $v[$walker].ignition.cars[0].motor=!$v[$walker].ignition.cars[0].motor },
            { $v[$driver].ignition.cars[0].started='false' }, { $v[$driver].ignition.cars[1].cranking=$true },
            { foreach ($row in $v.Values) { foreach ($eng in $row.ignition.cars) {
                if ($eng.owner -eq $v[$walker].me) { $eng.running=$true; $eng.started=$true }
            }}},
            { foreach ($row in $v.Values) { $row.ignition.cars=$base[$driver].ignition.cars }},
            { $v[$walker].ignition.cars[1].running=!$v[$walker].ignition.cars[1].running }
        )) {
            $v=New-IgnitionPair $walker $pulse
            & $change
            Assert-CabinReplay (!(Test-IgnitionPair $v $walker $driver $pulse $base)) "rejected $change"
        }
        $base=$ok
    }
    $prior=New-IgnitionPair $walker 0 -StockDriver
    Assert-CabinReplay (Test-IgnitionPair $prior $walker $driver 0 -StockDriver) "$walker stock control baseline"
    foreach ($pulse in 1,2) {
        $ok=New-IgnitionPair $walker $pulse -StockDriver
        Assert-CabinReplay (Test-IgnitionPair $ok $walker $driver $pulse $prior -StockDriver) "$driver stock key $pulse"
        Assert-CabinReplay (!(Test-IgnitionPair $ok $walker $driver $pulse $prior)) 'no stock result as Q'
        foreach ($change in @(
            { $v[$walker].ignition.requests++ },{ $v[$driver].ignition.accepts++ },
            { $v[$driver].cabin.ignition.presses++ },{ $v[$driver].ignition.bound='qKey' },
            { $v[$driver].ignition.nativeDown-- },{ $v[$driver].ignition.nativeUp-- },
            { $v[$driver].ignition.nativeActions++ },{ $v[$walker].ignition.nativeActions++ },
            { $v[$driver].ignition.nativeActions=[string]$pulse },{ $v[$driver].ignition.held=$true },
            { $v[$walker].navigation.wheel.opened++; $v[$walker].navigation.wheel.closed++ },
            { $v.Guest.ignition.stock='true' },
            { $v.Guest.ignition.cars=$prior.Guest.ignition.cars },
            { ($v.Guest.ignition.cars|Where-Object owner -eq $v[$driver].me).rpm=if ($pulse -eq 1) {0} else {750} }
        )) {
            $v=New-IgnitionPair $walker $pulse -StockDriver
            & $change
            Assert-CabinReplay (!(Test-IgnitionPair $v $walker $driver $pulse $prior -StockDriver)) "stock rejected $change"
        }
        $prior=$ok
    }
}

function New-DeliveryPair([string]$Walker,[int]$Pulse,[switch]$Diverge) {
    $pair=New-IgnitionPair $Walker $Pulse
    $user=$pair[$Walker].me
    foreach ($role in 'Host','Guest') {
        $v=$pair[$role]
        $i=$v.ignition
        $i.delivery=$true
        $i.requestedAt=$v.atMs-320
        $i.acceptedAt=$v.atMs-300
        foreach ($e in $i.cars) {
            $target=$e.owner -ne $user
            $e.gas=0
            $e.display=@{Truck=@{NetworkId=$e.id; Generation=$i.panel.Generation}
                Started=(!$target -or $Pulse -ne 1); Starting=$false; Serial=146+10*$Pulse}
            $e.started=$e.motor=!$target -or $Pulse -ne 1 -or ($Diverge -and $role -eq 'Guest')
            $e.running=$false
            $e.rpm=if ($Diverge -and $target -and $role -eq 'Guest' -and $Pulse -eq 1) {16} elseif ($e.motor) {750} else {0}
            $count=if ($target) {1+2*$Pulse} else {1}
            $events=@()
            if ($count -gt 1) {
                $events+=@{edge=$count-1;tick=$v.tick-5;atMs=$i.acceptedAt+70;held=$false;pending=$false
                    current=$true;confirmed=$false;motor=$e.motor;started=$e.started}
            }
            $events+=@{edge=$count;tick=$v.tick-3;atMs=$v.atMs-65;held=$false;pending=$false
                current=$false;confirmed=$false;motor=$e.motor;started=$e.started}
            $e.observation=@{samples=$v.samples;last=$v.tick;edges=$count;changes=$events;issue=$null}
        }
    }
    return $pair
}
foreach ($walker in 'Host','Guest') {
    $driver=if ($walker -eq 'Host') {'Guest'} else {'Host'}
    $base=New-DeliveryPair $walker 0
    Assert-CabinReplay (Test-IgnitionPair $base $walker $driver 0) 'stock idle before delivery'
    foreach ($diverge in $false,$true) {
        $prior=$base
        foreach ($pulse in 1,2) {
            $v=New-DeliveryPair $walker $pulse -Diverge:$diverge
            Assert-CabinReplay (Test-IgnitionDelivery $v $walker $driver $pulse $prior $base -Authority) 'both Q labels match the physical simulation'
            Assert-CabinReplay (Test-IgnitionDelivery $v $walker $driver $pulse $prior $base) "paired button $driver $pulse"
            Assert-CabinReplay ((Test-IgnitionPair $v $walker $driver $pulse $prior) -eq !$diverge) 'keep strict peer settlement separate'
            $prior=$v
        }
    }
    foreach ($bad in @(
        { $g.Serial=146 }, { $h.Serial++ }, { $h.Truck.Generation++ }, { $g.Truck.NetworkId++ },
        { $g.Started=$true }, { $h.Starting=$true }, { $h.Serial='156' }, { $v[$driver].cabin.ignition.refused++ },
        { $local.rpm=750 }, { $local.motor=$true }, { $local.observation.changes[0].current=$false }
    )) {
        $v=New-DeliveryPair $walker 1 -Diverge
        $local=$v.Host.ignition.cars|Where-Object id -eq $base[$driver].current
        $h=$local.display
        $g=($v.Guest.ignition.cars|Where-Object id -eq $base[$driver].current).display
        Assert-CabinReplay (Test-IgnitionDelivery $v $walker $driver 1 $base $base -Authority) 'valid fresh authority reading'
        & $bad
        Assert-CabinReplay (!(Test-IgnitionDelivery $v $walker $driver 1 $base $base -Authority)) "authority rejected $bad"
    }
    foreach ($bad in @(
        { $v.Guest.ignition.delivery=$false }, { $v.Host.ignition.stock=$true },
        { $g.changes[0].current=$false }, { $g.changes[-1].current=$true }, { $g.changes[-1].edge++ },
        { $g.changes[-1].atMs+=2100 }, { $g.changes[0].pending='false' }, { $g.changes[0].held=$true },
        { $g.issue='unreadable' }, { $g.edges++ }, { $h.changes[0].current=$false },
        { $v[$walker].navigation.wheel.painted='Music' },{ $v[$driver].cabin.ignition.presses++ },
        { $v[$driver].ignition.accepted.Player++ }, { $v[$walker].ignition.requests++ },
        { $v[$walker].ignition.requested.Generation++ }, { $v[$driver].ignition.nativeActions++ },
        { $off.rpm=750 }, { $off.gas=1 }, { $off.started=$true }, { $off.motor=$true },
        { $other.observation.edges++ }, { $peer.rpm=[double]::NaN }, { $peer.motor='false' }
    )) {
        $v=New-DeliveryPair $walker 1
        $off=$v.Host.ignition.cars|Where-Object owner -eq $v[$driver].me
        $other=$v.Guest.ignition.cars|Where-Object owner -eq $v[$walker].me
        $peer=$v.Guest.ignition.cars|Where-Object owner -eq $v[$driver].me
        $g=$peer.observation
        $h=$off.observation
        & $bad
        Assert-CabinReplay (!(Test-IgnitionDelivery $v $walker $driver 1 $base $base)) "delivery rejected $bad"
    }
}

# Do not let markers in another mode or the other trial authorize input.
$dir=Join-Path ([IO.Path]::GetTempPath()) ('radio-replay-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
try {
    foreach ($name in 'live','watch') { [IO.File]::WriteAllText("$dir/$name",'') }
    foreach ($name in 'radio','ignition') {
        foreach ($wrong in $false,$true) {
            [IO.File]::WriteAllText("$dir/mode.txt",$(if ($wrong) { 'Live' } else { 'Controls' }))
            $marker=if ($wrong) { $name } elseif ($name -eq 'radio') { 'ignition' } else { 'radio' }
            [IO.File]::WriteAllText("$dir/$marker",'')
            $refused=$false
            try { Send-FieldAction $dir Guest "$name-wheel" }
            catch { $refused=$_.Exception.Message -ceq 'Cabin wheel input requires an armed supervised Controls run.' }
            Assert-CabinReplay ($refused -and ![IO.File]::Exists("$dir/Guest.request")) "guard $name $marker"
            [IO.File]::Delete("$dir/$marker")
        }
    }
} finally {
    foreach ($name in 'live','watch','mode.txt','radio','ignition') { [IO.File]::Delete("$dir/$name") }
    [IO.Directory]::Delete($dir)
}
if (!('HillCrew.Local.SongWindowTests' -as [type])) {
    Add-Type -Path "$PSScriptRoot/SongWindow.cs","$PSScriptRoot/SongWindowTests.cs"
}
$count+=[HillCrew.Local.SongWindowTests]::Check()
Write-Host "PASS $count paired radio, ignition and wheel checks."
