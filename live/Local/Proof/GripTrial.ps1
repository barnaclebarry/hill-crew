#Requires -Version 7.2
. "$PSScriptRoot/GripMove.ps1"
# A parked passenger-door trial in an existing supervised cabin route.
# Z is held through ordinary controls. Only the caller can board afterward.
function Test-GripInteger($Value) {
    return (($Value -is [long] -or $Value -is [int]) -and $Value -ge 0)
}

function Test-GripDoor($Contact,$Truck,$Generation) {
    return ($Contact -and $Contact.part -ceq 'Door' -and
        (Test-GripInteger $Contact.truck) -and $Contact.truck -eq $Truck -and
        (Test-GripInteger $Contact.generation) -and $Contact.generation -eq $Generation -and
        (Test-RescuePoint $Contact.point) -and (Test-RescuePoint $Contact.normal) -and
        $Contact.point.x -gt .45 -and $Contact.point.x -lt 2.25 -and
        [math]::Abs($Contact.point.z-.25) -lt .35 -and $Contact.normal.x -gt .6 -and
        [math]::Abs((Get-RescueDistance $Contact.normal @{x=0;y=0;z=0})-1) -lt .02)
}

function Measure-GripTrial($Start,$End,[string]$Walker,[string]$Driver,[switch]$Moving) {
    $maxHold=if ($Moving) { 3000 } else { 1600 }
    if ($Walker -cnotin 'Host','Guest' -or $Driver -cnotin 'Host','Guest' -or $Walker -ceq $Driver) {
        throw 'Two distinct grip roles are required.'
    }
    $source=$Start[$Walker]
    $driverSide=$Start[$Driver]
    $truck=$driverSide.current
    $generation=$driverSide.view.generation
    $before=$source.grip
    $after=$End[$Walker].grip
    if ($source.run -cnotmatch '^[0-9a-f]{32}$' -or $source.me -eq $driverSide.me -or
        $source.pid -eq $driverSide.pid -or !(Test-GripInteger $truck) -or !$truck -or
        !(Test-GripInteger $generation) -or !$generation -or
        !(Test-GripDoor $before.offer $truck $generation) -or $before.resolved -isnot [bool] -or
        !$before.resolved -or !(Test-RescuePoint $before.point)) { throw 'Invalid grip start.' }
    $sides=[ordered]@{}
    foreach ($side in $Walker,$Driver) {
        $local=$side -ceq $Walker
        $first=$Start[$side]
        $last=$End[$side]
        foreach ($row in $first,$last) {
            $g=$row.grip
            foreach ($n in $row.pid,$row.me,$row.tick,$row.atMs,$g.frame,$g.rider,$g.attempts,$g.releases) {
                if (!(Test-GripInteger $n)) { throw "Invalid $side identity or clock." }
            }
            if ($g -isnot [Collections.IDictionary] -or !$g.Contains('grip') -or $g.issue -or
                !$row.pid -or !$row.me -or $row.run -cne $source.run -or
                $row.host -isnot [bool] -or $row.host -ne ($side -ceq 'Host') -or
                $row.motor -isnot [bool] -or !$row.motor -or
                $row.me -ne $first.me -or $row.pid -ne $first.pid -or $row.crew -isnot [bool] -or
                !$row.crew -or $row.state -cne 'StateGame' -or $row.paused -isnot [bool] -or $row.paused -or
                $g.rider -ne $source.me -or $g.local -isnot [bool] -or $g.local -ne $local -or
                $g.keyboard -isnot [bool] -or $g.keyboard -ne $local -or $g.down -isnot [bool] -or $g.down -or
                $g.hanging -isnot [bool] -or $g.hanging -or $null -ne $g.grip -or !(Test-RescuePoint $g.feet)) {
                throw "Bad $side pair or hands still attached."
            }
            if ($local) {
                if ($row.mode -cne 'Walking' -or $row.view.seat -ne -1) { throw 'Walker changed seat.' }
                if ($Moving -and [object]::ReferenceEquals($row,$last)) { continue }
                if ($row.offer.kind -cne 'Board' -or
                    !(Test-GripInteger $row.offer.truck) -or !(Test-GripInteger $row.offer.generation) -or
                    !(Test-GripInteger $row.offer.seat) -or
                    $row.offer.truck -ne $truck -or $row.offer.generation -ne $generation -or $row.offer.seat -ne 1 -or
                    $row.offer.prompt -cnotmatch '^E\s+ride with ' -or $row.offer.prompt -cne $source.offer.prompt) {
                    throw 'Passenger E changed during grip.'
                }
            } elseif ($row.mode -cne 'Driving' -or !(Test-GripInteger $row.current) -or
                !(Test-GripInteger $row.view.generation) -or $row.current -ne $truck -or
                $row.view.generation -ne $generation) {
                throw 'Driver changed during grip.'
            }
        }
        $a=$first.grip
        $b=$last.grip
        foreach ($n in $b.heldRider,$b.samples,$b.begin,$b.end,$b.gap) {
            if (!(Test-GripInteger $n)) { throw "Invalid $side grip sample." }
        }
        if ($b.frame -le $a.frame -or $last.tick -le $first.tick -or
            $b.attempts -ne $a.attempts+1 -or $b.heldRider -ne $source.me -or
            $b.releases -ne $a.releases+[int]$local -or !(Test-GripDoor $b.last $truck $generation) -or
            $b.samples -lt 3 -or $b.gap -gt 350 -or $b.gap -lt 1 -or $b.samples -gt $b.frame-$a.frame -or
            ($b.samples-1)*$b.gap -lt $b.end-$b.begin -or
            $b.begin -lt $first.atMs -or $b.end -gt $last.atMs -or $b.end-$b.begin -lt 250 -or
            $b.end-$b.begin -gt $maxHold -or
            ($b.error -isnot [double] -and !(Test-GripInteger $b.error)) -or
            ![double]::IsFinite($b.error) -or $b.error -lt 0 -or $b.error -gt .06 -or
            (Get-RescueDistance $b.last.point $before.offer.point) -gt .12 -or
            (Get-RescueDistance $b.last.normal $before.offer.normal) -gt .2 -or
            (Get-RescueDistance $b.anchor $before.point) -gt .15 -or
            (Get-RescueDistance $a.feet $b.feet) -gt .12) { throw "Incomplete or different $side door hold." }
        # The door pilot stays in first person. Only the owner's head is
        # shadow-only. A valid off-camera partner still has all four sections.
        $skin=$b.skin
        foreach ($n in $skin.frames,$skin.eyes,$skin.mask,$skin.shadow) {
            if (!(Test-GripInteger $n)) { throw "Missing or inconsistent $side grip model." }
        }
        if ($skin.frames -ne $b.samples -or $skin.eyes -ne [int]$local*$b.samples -or
            $skin.mask -ne 15-[int]$local -or $skin.shadow -ne 15 -or
            ($skin.error -isnot [double] -and !(Test-GripInteger $skin.error)) -or
            ![double]::IsFinite($skin.error) -or $skin.error -lt 0 -or $skin.error -gt .06) {
            throw "Missing $side rendered hands or incorrect rider visibility during Z."
        }
        $sides[$side]=[ordered]@{samples=$b.samples;heldMs=$b.end-$b.begin;maxPalmErrorM=$b.error
            skinFrames=$skin.frames;maxSkinPalmErrorM=$skin.error;mask=$skin.mask;shadow=$skin.shadow}
    }
    $peer=$End[$Driver].grip
    $overlap=[math]::Min($after.end,$peer.end)-[math]::Max($after.begin,$peer.begin)
    if ($overlap -lt 200 -or (Get-RescueDistance $after.last.point $peer.last.point) -gt .04 -or
        (Get-RescueDistance $after.anchor $peer.anchor) -gt .1 -or
        !(Test-GripInteger $after.releaseAt) -or !(Test-GripInteger $after.releasedBy) -or
        $after.releasedBy -ne $source.me -or $after.releaseAt -lt $after.end -or
        $after.releaseAt-$after.end -gt 350 -or $after.releaseAt -gt $End[$Walker].atMs -or
        !(Test-GripDoor $after.released $truck $generation) -or
        (Get-RescueDistance $after.released.point $after.last.point) -gt .001 -or
        (Get-RescueDistance $after.released.normal $after.last.normal) -gt .001 -or
        !(Test-RescuePoint $after.releaseVelocity)) { throw 'Missing simultaneous grip or the matching Z release.' }
    if ($Moving) { return Measure-GripTravel $Start $End $Walker $Driver $sides $overlap }
    return [ordered]@{status='PASS';scope='parked passenger door';key='Z';walker=$Walker;driver=$Driver
        truck=$truck;generation=$generation;overlapMs=$overlap;peers=$sides;released=$true;moving='UNRUN'}
}

function Get-GripDoorStart([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    if ($Walker -ceq $Driver -or ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        ![IO.File]::Exists("$Dir/grip") -or [IO.File]::Exists("$Dir/stop") -or
        [IO.File]::ReadAllText("$Dir/mode.txt").Trim() -cne 'Controls') {
        throw 'An active supervised passenger-door grip trial is required.'
    }
    $pair=Wait-FieldFact $Dir 'parked outside passenger door' {param($s)
        $plan=New-CabinPlan $s $Walker $Driver $false
        $plan -and (Test-CabinOffer $s $plan) -and (Test-ControlWalker $s $Walker)
    }
    $plan=New-CabinPlan $pair $Walker $Driver $false
    $steps=0
    while (!(Test-GripDoor $pair[$Walker].grip.offer $plan.truck $plan.generation)) {
        $v=$pair[$Walker]
        $m=$v.motion
        $a=$plan.aim
        $yaw=[math]::Atan2($a.x-$m.x,$a.z-$m.z)*180/[math]::PI
        if (!$v.grip -or $v.grip.issue -or $v.grip.down -or $v.grip.grip -or $steps -ge 3 -or
            (Get-FieldDistanceM $m $a) -le .35 -or (Get-ViewDelta $v.view.worldYaw $yaw) -gt 12) {
            throw 'No confirmed door grip within the supervised approach.'
        }
        Send-FieldAction $Dir $Walker step-forward
        $pair=Wait-CabinReading $Dir $plan $pair -Offer
        $steps++
        if ((Get-FieldDistanceM $m $pair[$Walker].motion) -lt .04 -and !$pair[$Walker].grip.offer) {
            throw 'No clear step toward a door handle.'
        }
    }
    $before=Wait-CabinReading $Dir $plan $pair -Offer
    $g=$before[$Walker].grip
    if (!(Test-GripDoor $g.offer $plan.truck $plan.generation) -or !$g.resolved -or !$g.keyboard -or
        $g.grip -or $g.down -or !(Test-ControlWalker $before $Walker)) { throw 'Door grip changed before Z.' }
    return @{pair=$before;steps=$steps}
}

function Invoke-GripTrial([string]$Dir,[ValidateSet('Host','Guest')]$Walker,[ValidateSet('Host','Guest')]$Driver) {
    $start=Get-GripDoorStart $Dir $Walker $Driver
    $before=$start.pair
    $steps=$start.steps
    $plan=New-CabinPlan $before $Walker $Driver $false
    $g=$before[$Walker].grip
    Save-RescueCheckpoint $Dir 'grip-before' $before
    Send-FieldAction $Dir $Walker grip
    $after=Wait-FieldFact $Dir 'Z released on both roles, same E passenger offer' {param($s)
        $s[$Walker].atMs -ge $before[$Walker].atMs+1450 -and $s[$Driver].atMs -ge $before[$Driver].atMs+1450 -and
        $s[$Walker].grip.releases -gt $g.releases -and !$s[$Walker].grip.grip -and !$s[$Driver].grip.grip -and
        (Test-CabinPair $s $plan) -and (Test-CabinOffer $s $plan) -and (Test-ControlWalker $s $Walker)
    }
    Save-RescueCheckpoint $Dir 'grip-after' $after
    foreach ($side in $Walker,$Driver) {
        if (!(Test-FieldStill $before $after $before[$side].me)) { throw 'Truck moved during parked grip.' }
    }
    $result=Measure-GripTrial $before $after $Walker $Driver
    $result.steps=$steps
    return $result
}


# Synthetic receipts exercise the same acceptance function without any input.
function Test-GripTrialFixtures {
    $count=0
    foreach ($actor in 'Host','Guest') {
        $other=if ($actor -ceq 'Host') { 'Guest' } else { 'Host' }
        $door=@{truck=101;generation=2;part='Door';point=@{x=1.03;y=1;z=.25};normal=@{x=1;y=0;z=0}}
        $before=@{}
        foreach ($side in $actor,$other) {
            $mine=$side -ceq $actor
            $row=@{host=$side -ceq 'Host';run=('a'*32);pid=102+[int]$mine;me=2+[int]$mine;tick=80;atMs=1000
                state='StateGame';crew=$true;motor=$true;paused=$false;mode='Driving';current=101
                view=@{seat=0;generation=2};grip=@{local=$mine;rider=3;keyboard=$mine;down=$false;hanging=$false;grip=$null
                feet=@{x=4.42;y=0;z=6.4};attempts=5;releases=0;frame=100}}
            if ($mine) {
                $row.mode='Walking'
                $row.view.seat=-1
                $row.offer=@{kind='Board';seat=1;truck=101;generation=2;prompt='E ride with P2'}
                $row.grip.offer=$door
                $row.grip.point=@{x=3.95;y=1.1;z=6.4}
                $row.grip.resolved=$true
            }
            $before[$side]=$row
        }
        $after=$before|ConvertTo-Json -Depth 8 -Compress|ConvertFrom-Json -AsHashtable
        foreach ($side in $actor,$other) {
            $row=$after[$side]
            $row.tick=175
            $row.atMs=2600
            $g=$row.grip
            $g.frame=210
            $g.attempts++
            $g.samples=7
            $g.heldRider=3
            $g.last=$door
            $g.begin=1410
            $g.end=2040
            $g.gap=117
            $g.anchor=@{x=3.95;y=1.1;z=6.4}
            $g.error=.019
            $g.skin=@{frames=7;eyes=0;mask=15;shadow=15;error=.021}
            if ($side -ceq $actor) {
                $g.skin.eyes=7
                $g.skin.mask=14
                $g.releases=1
                $g.released=$door
                $g.releasedBy=3
                $g.releaseAt=2130
                $g.releaseVelocity=@{x=0;y=0;z=0}
            }
        }
        $json=$after | ConvertTo-Json -Depth 8 -Compress
        $base=Measure-GripTrial $before ($json|ConvertFrom-Json -AsHashtable) $actor $other
        if ($base.status -cne 'PASS' -or $base.overlapMs -ne 630 -or !$base.released) {
            throw 'Valid grip receipt rejected.'
        }
        $count++
        $count+=Test-GripMoveFixtures $before $after $actor $other
        foreach ($failure in @(
            { $b[$actor].grip.down=$true },
            { $b[$actor].grip.attempts++ },
            { $b[$other].grip.attempts-- },
            { $b[$actor].grip.released.generation++ },
            { $b[$actor].grip.releases=0 },
            { $b[$actor].grip.releases++ },
            { $b[$actor].grip.releasedBy=2 },
            { $b[$other].grip.last.part='Bumper' },
            { $b[$other].grip.last.point.x+=.08 },
            { $b[$other].grip.last.normal.z=1 },
            { $b[$other].grip.grip=$door },
            { $b[$other].grip.Remove('grip') },
            { $b[$actor].grip.releaseAt=1980 },
            { $b[$other].grip.frame=99 },
            { $b[$other].grip.samples=1 },
            { $b[$actor].grip.keyboard=$false },
            { $b[$actor].grip.rider='3' },
            { $b[$actor].grip.error=.34 },
            { $b[$other].grip.error=[double]::NaN },
            { $b[$other].grip.skin.error=.061 },
            { $b[$actor].grip.skin.error=[double]::NaN },
            { $b[$other].grip.skin.error='0' },
            { $b[$actor].grip.skin.frames-- },
            { $b[$other].grip.skin.frames++ },
            { $b[$actor].grip.skin.eyes-- },
            { $b[$other].grip.skin.eyes++ },
            { $b[$other].grip.skin.mask=14 },
            { $b[$actor].grip.skin.mask=15 },
            { $b[$other].grip.skin.mask=-1 },
            { $b[$actor].grip.skin.shadow=14 },
            { $b[$other].grip.Remove('skin') },
            { $b[$actor].grip.gap=500 },
            { $b[$other].grip.begin=1910; $b[$other].grip.end=2400 },
            { $b[$actor].grip.feet.x+=.19 },
            { $b[$actor].offer.kind='TakeHook' },
            { $b[$actor].offer.seat=2 },
            { $b[$other].grip.last.truck='101' },
            { $b[$other].pid++ },
            { $b[$actor].mode='Riding' },
            { $b[$other].run='b'*32 }
        )) {
            $b=$json | ConvertFrom-Json -AsHashtable
            & $failure
            $rejected=$false
            try { $null=Measure-GripTrial $before $b $actor $other } catch { $rejected=$true }
            if (!$rejected) { throw "Grip receipt accepted $failure." }
            $count++
        }
    }
    "Grip receipt PASS ($count role-swapped synthetic cases)"
    . "$PSScriptRoot/Test-GripLoad.ps1"
    Test-GripLoadFixtures
    & "$PSScriptRoot/Test-GripHang.ps1"
}
