# Called by PickerTrial.Tests.ps1. Relative offsets reproduce the two stock
# cabin defaults, one too far and one obstructed across the rear bumper.
function Test-PlacementAimScript([string]$Driver) {
    . "$PSScriptRoot/../../live/Local/Monitor.ps1"
    $walk=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
    $sign=if ($Driver -ceq 'Host') { 1 } else { -1 }
    $people=@{Host=1;Guest=2}
    $plan=@{driver=$Driver;walker=$walk;people=$people;pids=@{Host=201;Guest=202};run='picker'
        owner=$people[$Driver];truck=10+$people[$Driver];generation=1;home=10+$people[$walk];item=77}
    $socket=@{index=2;local=@{x=0;y=.48;z=-1.87};position=@{x=0;y=.5;z=0}}
    $survey=@{}
    $survey[$Driver]=@{sockets=@($socket);truck=$plan.truck;owner=$plan.owner;facing=@{x=0;y=0;z=1}
        range=10;disabled=$false;cable=@{attached=$false}}
    $survey[$walk]=@{position=@{x=5*$sign;y=0;z=2};truck=10+$people[$walk]}
    $original=if ($sign -eq 1) { @{x=-4.628;y=0;z=-.55} } else { @{x=-14.776;y=0;z=-.922} }
    $wanted=@{x=1.25*$sign;y=0;z=-5}
    $pair=@{Host=New-PickerView $true $false;Guest=New-PickerView $false $false}
    foreach ($v in $pair.Values) {
        $v.people=@(foreach ($n in 1,2) {
            @{owner=$n;seated=$n -eq $plan.owner;carrying=$false;mesh=$true;supported=$true;drawnLayer=$true;x=1;y=0;z=2}
        })
        $v.rig=@{}
        $v.current=10+$v.me
        $v.tick=1
        foreach ($car in $v.cars) { $car.kinematic=$false }
    }
    $pair[$Driver].mode='Driving'
    $walker=$pair[$walk]
    $walker.state='StatePortableWinchAnchorPositioning'
    $walker.inventory=@{item=77;available=1;equipped=1}
    $walker.tools=@{screen='Anchor';active=$true;charges=0;placements=0;item=77;cursor=$original}
    Assert-Picker (!(Test-RearPreview $pair $plan $survey)) "$Driver original unsafe preview"
    $sim=@{keys=@();reads=0}
    function Send-FieldAction($Dir,$Role,$Action) {
        if ($Role -cne $walk -or $Action -cne 'aim-rear') { throw 'Wrong rear aim action.' }
        $sim.keys+=$Action
        $walker.tools.cursor=$wanted
        $walker.atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()+1000
    }
    function Wait-FieldFact($Dir,$Name,$Accept,$Timeout=8,$ToolUser='') {
        $sim.reads++
        if ($ToolUser -cne $walk) { throw 'Wrong tool operator.' }
        $row=$pair|ConvertTo-Json -Depth 12 -Compress|ConvertFrom-Json -AsHashtable
        if ($sim.reads -eq 2) {
            Assert-Picker (!(& $Accept $row)) 'duplicate preview'
            $row[$walk].atMs+=200
            Assert-Picker (!(& $Accept $row)) 'stale tick'
            $row[$walk].tick+=10
            $row[$walk].tools.cursor.z+=.1
            Assert-Picker (!(& $Accept $row)) 'moving cursor'
            $row[$walk].tools.cursor.z=-5
        }
        if (!(& $Accept $row)) { throw "Synthetic rear aim failed at $Name" }
        return $row
    }
    $stable=Invoke-RearAim synthetic $plan $survey
    Assert-Picker ($sim.keys.Count -eq 1 -and $sim.reads -eq 2 -and $stable[$walk].tools.cursor.z -eq -5) "$Driver single local aim"
    foreach ($change in @(
        { $w.tools.cursor.x*=-1 }, { $w.tools.cursor.z=-.5 }, { $w.tools.cursor.x=0 },
        { $w.tools.cursor.z=-10 }, { $w.tools.cursor.y=[double]::NaN }, { $w.tools.cursor=$null },
        { $w.inventory.available=0 }, { $w.tools.item++ }, { $w.tools.active=$false },
        { $s[$Driver].sockets+=$socket }, { $s[$Driver].truck++ }, { $s[$Driver].range=4 },
        { $s[$Driver].facing.z=-1 }, { $s[$walk].truck++ }
    )) {
        $row=$stable|ConvertTo-Json -Depth 12|ConvertFrom-Json -AsHashtable
        $w=$row[$walk]
        $s=$survey|ConvertTo-Json -Depth 10|ConvertFrom-Json -AsHashtable
        Assert-Picker (Test-RearPreview $row $plan $s) 'unmodified rear candidate'
        & $change
        Assert-Picker (!(Test-RearPreview $row $plan $s)) "$Driver reject rear placement after $change"
    }
}
foreach ($driver in 'Host','Guest') { Test-PlacementAimScript $driver }
