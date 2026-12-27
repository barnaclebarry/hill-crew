#Requires -Version 7.2
# Synthetic route checks. Only the separate signed-in field run proves a real cable.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/Proof/Rescue.ps1"
. "$PSScriptRoot/../../live/Local/Proof/PickerTrial.ps1"
function Assert-Picker([bool]$Pass,[string]$Case) {
    if (!$Pass) { throw "Picker trial failed at $Case" }
    $script:assertions++
}
function New-PickerView([bool]$HostSide,[bool]$Attached) {
    $number=if ($HostSide) { 1 } else { 2 }
    $stock=@{attached=$Attached;fixedPoint=$true;state='AttachedToStaticObject';end=$end;socketLocal=$origin;length=8}
    $stockB=@{attached=$false}
    $cable=@{generation=1;attached=$Attached;id=[int]$Attached}
    $car=@{owner=1;id=11;speed=0;local=$HostSide;cable=$cable;stock=@{cable=$stock;portable=@{id=0}}}
    $carB=@{owner=2;id=12;speed=0;local=!$HostSide;cable=@{generation=1;attached=$false;id=0};stock=@{cable=$stockB;portable=@{id=0}}}
    $picker=@{hand=$origin;carrying=$false;awaiting=$false;requests=[int]$Attached;targets=@($target);last=$target}
    return @{me=$number;pid=200+$number;run='picker';atMs=1200;mode='Walking';server=$HostSide;crew=$true;
        cars=@($car,$carB);tools=@{charges=0;placements=0};picker=$picker}
}
$assertions=0
$origin=@{x=0;y=1;z=0}
$end=@{x=8;y=1;z=0}
$target=@{truck=11;generation=1;socket=2;kind='Tree';objectId=0;end=$end;distance=8;handDistance=8}
$socket=@{truck=11;generation=1;index=2;position=$origin;local=$origin;owner=1;range=10}
foreach ($role in 'Host','Guest') {
    $before=New-PickerView ($role -eq 'Host') $false
    $before.atMs=1000
    $before.picker.selected=$socket
    $after=New-PickerView ($role -eq 'Host') $false
    Assert-Picker (Test-PickerIdle $before $after) 'cancel before confirm'
    $after.picker.requests=1
    Assert-Picker (!(Test-PickerIdle $before $after)) 'cancel must not issue an intent'
    Assert-Picker (Test-PickerCandidate $before $target) 'stock point beyond hand reach'
    $before.picker.targets=@()
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'removed while shown'
    $before.picker.targets=@($target,$target)
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'ambiguous'
    $before.picker.targets=@($target)
    $socket.range=7
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'past cable limit'
    $socket.range=10
    $before.picker.hand=@{x=7;y=1;z=0}
    Assert-Picker (!(Test-PickerCandidate $before $target)) 'cannot prove beyond hand reach'
    $before.picker.hand=$origin
    $pair=@{Host=New-PickerView $true $true;Guest=New-PickerView $false $true}
    Assert-Picker (Test-PickerAttached $pair $role $before $target) 'matching ownership and stock readback'
    foreach ($change in @(
        { $pair[$role].picker.requests=2 }, { $pair.Guest.cars[0].cable.id=2 },
        { $pair.Host.cars[0].stock.cable.end=$origin }, { $pair.Guest.cars[0].cable.generation=2 },
        { $pair.Host.cars[0].stock.cable.attached=$false }, { $pair.Guest.cars[1].stock.cable.attached=$true },
        { $pair[$role].tools.charges=1 }, { $pair[$role].picker.last=$target.Clone(); $pair[$role].picker.last.socket=1 }
    )) {
        $pair=@{Host=New-PickerView $true $true;Guest=New-PickerView $false $true}
        & $change
        Assert-Picker (!(Test-PickerAttached $pair $role $before $target)) "reject inconsistent pair $change"
    }
}
"PASS $assertions synthetic picker observations"
