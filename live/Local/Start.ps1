#Requires -Version 7.2
<#
Runs two private copies of a reviewed Windows build. Default mode is manual
play. -Check loads and verifies the pair then closes. -Survey reads stock
targets and equipment from the parked drivers. -Stock runs a single private
game with Hill Crew disabled for a stock trace. Add -ToolsOnly to
skip the tree and exercise the placed anchor from the rear socket.
-Tow -Driver Host runs the vehicle to vehicle check. Add -Baseline for seated stock selection.
-Controls -WeatherCase Auto observes stock weather with two parked drivers.
Rain runs two stationary exits and compares wet clothing from both clients.
Dry skies allow the bounded spray route below. Specify Rain or Spray instead
of Auto to request only that case. Incompatible conditions return UNRUN.
-Controls -Terrain Roof -Driver Host -Exposure -Spray allows one short right approach
with both drivers seated if the surveyed dry strip is clear, then a separate
straight drive past a stationary Guest clear of the right side, then the stock parking brake.
Requires visible native rear-wheel particles and a clear contact observed in both clothing
palettes. Dry geometry alone cannot pass.
-Traverse -DistanceM 50 tests the walking player with the other player seated.
-Traverse -DistanceM 1000 -ParkFirst parks south of the cabin before the walker exits.
-Traverse -Driver Guest -DistanceM 1000 -ParkAtBank uses the Host's fifth stop before the bank.
Add -Climb to survey real ledges, or -MotorRange with 65 m to drive the remote through its limit.
-Controls -Driver Host runs the paired 0.4 checks with Guest on foot.
-Controls -Terrain Swim -FarBank -Driver Host requires a measured opposite shore,
the original swim checks in both directions and return through the entry.
-Controls -Terrain Swim -SwimWitness -Driver Host runs a separate two-walker
shore portrait. The observer leaves the parked truck. This grants no crossing credit.
Use -Trial Walk|Cabin|Picker to rerun a single stage. Picker can exercise
the walker's -Own truck and -Portable inventory.
-Controls -Trial Picker -Standing -RepeatTree uses one tree twice with different walkers.
With -Controls -Trial Cabin -Ignition, add -StockIgnition for a distinct
driver-key control. It cannot establish the walker's Q ignition result.
-Exercise drives the fixed local route. -FocusCheck waits for a tester to select each window.
-Rescue -Driver Host -Until Pull uses a walking Guest for a real cable test.
Add -DirectUse for aimed E pickup and tree or portable clip with R/T/X on foot. Use
it with Clip, Pull, Drive or Anchor. Separate legacy and focus runs preserve
previous shortcut coverage.
Add -FocusedWalker to keep the actual foreground checks and manually focus
the walking window through the entire trial. Drive adds a passenger ride
after the pull. Portable tests the walking tools UI. Anchor uses that
placement as the target for a loaded pull at the rear of the truck.
Use -InvalidGround with -Stock or -Rescue -Until Portable for an isolated
refusal check. It cancels if no invalid ground can be observed.
None of these modes installs a file in Steam's game folder.
#>
[CmdletBinding(DefaultParameterSetName='Play')]
param(
    [Parameter(ParameterSetName='Smoke')][switch]$Check,
    [Parameter(ParameterSetName='Survey')][switch]$Survey,
    [Parameter(ParameterSetName='Stock',Mandatory)][switch]$Stock,
    [Parameter(ParameterSetName='Stock')][switch]$ToolsOnly,
    [Parameter(ParameterSetName='Stock')][switch]$Push,
    [Parameter(ParameterSetName='Stock')][switch]$ReleasePark,
    [Parameter(ParameterSetName='Stock')][switch]$DrivePulse,
    [Parameter(ParameterSetName='Stock')][switch]$CompareKick,
    [Parameter(ParameterSetName='Stock')][switch]$KickMethod,
    [Parameter(ParameterSetName='Stock')][Parameter(ParameterSetName='Rescue')][switch]$InvalidGround,
    [Parameter(ParameterSetName='Route')][switch]$Exercise,
    [Parameter(ParameterSetName='Tow',Mandatory)][switch]$Tow,
    [Parameter(ParameterSetName='Tow')][switch]$Baseline,
    [Parameter(ParameterSetName='Tow')][switch]$Hand,
    [Parameter(ParameterSetName='Tow')][switch]$RollTarget,
    [Parameter(ParameterSetName='Traverse',Mandatory)][switch]$Traverse,
    [Parameter(ParameterSetName='Traverse')][ValidateSet(50,65,250,1000)][int]$DistanceM=50,
    [Parameter(ParameterSetName='Traverse')][switch]$Climb,
    [Parameter(ParameterSetName='Traverse')][switch]$HookClimb,
    [Parameter(ParameterSetName='Traverse')][switch]$MotorRange,
    [Parameter(ParameterSetName='Traverse')][switch]$LitWalk,
    [Parameter(ParameterSetName='Traverse')][switch]$ParkFirst,
    [Parameter(ParameterSetName='Traverse')][switch]$ParkAtBank,
    [Parameter(ParameterSetName='Controls',Mandatory)][switch]$Controls,
    [Parameter(ParameterSetName='Controls')][switch]$SwimWitness,
    [Parameter(ParameterSetName='Controls')][switch]$Portraits,
    [Parameter(ParameterSetName='Controls')][switch]$Navigation,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Roof','Swim','Survey','Bed')][string]$Terrain,
    [Parameter(ParameterSetName='Controls')][switch]$FarBank,
    [Parameter(ParameterSetName='Play')][Parameter(ParameterSetName='Stock')]
    [Parameter(ParameterSetName='Controls')][switch]$Trail,
    [Parameter(ParameterSetName='Controls')][switch]$TrailDrive,
    [Parameter(ParameterSetName='Controls')][switch]$TrailFinish,
    [Parameter(ParameterSetName='Controls')][switch]$TrailCrawl,
    [Parameter(ParameterSetName='Controls')][switch]$CaptureMap,
    [Parameter(ParameterSetName='Controls')][switch]$MapDrive,
    [Parameter(ParameterSetName='Controls')][switch]$ZoomMap,
    [Parameter(ParameterSetName='Controls')][switch]$WheelScreens,
    [Parameter(ParameterSetName='Controls')][switch]$CabinGear,
    [Parameter(ParameterSetName='Play')][Parameter(ParameterSetName='Stock')]
    [Parameter(ParameterSetName='Controls')][switch]$Brake,
    [Parameter(ParameterSetName='Controls')][switch]$Radio,
    [Parameter(ParameterSetName='Controls')][switch]$Ignition,
    [Parameter(ParameterSetName='Controls')][switch]$Grip,
    [Parameter(ParameterSetName='Controls')][switch]$GripMove,
    [Parameter(ParameterSetName='Controls')][switch]$GripHang,
    [Parameter(ParameterSetName='Controls')][switch]$BrakeDrive,
    [Parameter(ParameterSetName='Controls')][switch]$RiderLoad,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Empty','Center','Uphill','Downhill',IgnoreCase=$false)][string]$BankLoad,
    [Parameter(ParameterSetName='Controls')][switch]$Impact,
    [Parameter(ParameterSetName='Controls')][switch]$BankStop,
    [Parameter(ParameterSetName='Controls')][switch]$Exposure,
    [Parameter(ParameterSetName='Controls')][switch]$Spray,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Auto','Rain','Spray',IgnoreCase=$false)][string]$WeatherCase,
    [Parameter(ParameterSetName='Controls')][switch]$StockIgnition,
    [Parameter(ParameterSetName='Controls')][switch]$IgnitionDelivery,
    [Parameter(ParameterSetName='Controls')][switch]$IgnitionAuthority,
    [Parameter(ParameterSetName='Controls')][switch]$Shove,
    [Parameter(ParameterSetName='Controls')][switch]$PairShove,
    [Parameter(ParameterSetName='Controls')][switch]$Repair,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Repair','Plank','Jack')][string]$Kit,
    [Parameter(ParameterSetName='Controls')][ValidateSet(3,4)][int]$Fleet,
    [Parameter(ParameterSetName='Controls')][switch]$FleetDrive,
    [Parameter(ParameterSetName='Controls')][switch]$FleetWeather,
    [Parameter(ParameterSetName='Controls')][switch]$FleetHang,
    [Parameter(ParameterSetName='Controls')][switch]$FleetStack,
    [Parameter(ParameterSetName='Controls')][switch]$FleetCreep,
    [Parameter(ParameterSetName='Controls')][switch]$FleetThird,
    [Parameter(ParameterSetName='Controls')][ValidatePattern('^(survey|bed|owned:[1-9][0-9]{0,9})$')][string]$Garage,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Full','Walk','Cabin','Picker')][string]$Trial='Full',
    [Parameter(ParameterSetName='Controls')][switch]$Portable,
    [Parameter(ParameterSetName='Controls')][switch]$Own,
    [Parameter(ParameterSetName='Controls')][switch]$RepeatTree,
    [Parameter(ParameterSetName='Controls')][Parameter(ParameterSetName='Rescue')][switch]$Standing,
    [Parameter(ParameterSetName='Rescue',Mandatory)][switch]$Rescue,
    [Parameter(ParameterSetName='Rescue')][switch]$DirectUse,
    [Parameter(ParameterSetName='Rescue')][switch]$FocusedWalker,
    [Parameter(ParameterSetName='Tow')][Parameter(ParameterSetName='Traverse')]
    [Parameter(ParameterSetName='Controls')][Parameter(ParameterSetName='Rescue')][ValidateSet('Host','Guest')][string]$Driver='Host',
    [Parameter(ParameterSetName='Rescue')][ValidateSet('Clip','Pull','Portable','Drive','Anchor')][string]$Until='Pull',
    [Parameter(ParameterSetName='Switch')][switch]$FocusCheck,
    [Parameter(ParameterSetName='Switch')][switch]$MouseLook,
    [Parameter(ParameterSetName='Play')][Collections.IDictionary]$ProgressState
)
$ErrorActionPreference='Stop'
if ($MouseLook -and (!$FocusCheck -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or
    !(Test-Path -LiteralPath "$PSScriptRoot/../../.git"))) {
    throw 'Use -FocusCheck -MouseLook in a development checkout.'
}
if ($HookClimb -and !$Climb) { throw 'Repeat an ascent with a hook using -Traverse -Climb -HookClimb.' }
if ($MotorRange -and ($Climb -or $DistanceM -ne 65)) { throw 'Use -MotorRange on a separate -Traverse -DistanceM 65 run.' }
if ($ParkFirst -and ($Climb -or $DistanceM -ne 1000)) { throw 'Use -ParkFirst only on the unladen kilometre walk.' }
if ($LitWalk -and ($DistanceM -ne 65 -or $Climb -or $MotorRange -or $HookClimb -or $ParkFirst -or $ParkAtBank)) {
    throw 'Use -Traverse -DistanceM 65 -LitWalk for a dedicated light run.'
}
if ($ParkAtBank -and ($ParkFirst -or $Driver -cne 'Guest' -or $Climb -or $DistanceM -ne 1000)) {
    throw 'Use -ParkAtBank only with -Traverse -Driver Guest -DistanceM 1000 and no other parking option.'
}
if ($RollTarget) {
    if ($Driver -cne 'Guest' -or $Baseline -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or
        !(Test-Path -LiteralPath "$PSScriptRoot/../../.git")) {
        throw 'Use -Tow -Driver Guest -RollTarget with optional -Hand in a private source checkout.'
    }
    . "$PSScriptRoot/Proof/RollSetup.ps1"
}
if ($Hand -and $Baseline) { throw 'Select either a seated baseline or a physical carry.' }
$towRoute=if($Baseline){'Baseline'}elseif($Hand){'Hand'}else{'Walker'}
if ($CompareKick -and !$DrivePulse) { throw 'Use -CompareKick with -Stock -DrivePulse.' }
if ($DrivePulse) {
    if ($Push -or $ReleasePark -or $KickMethod -or $ToolsOnly -or $InvalidGround) {
        throw 'Run -Stock -DrivePulse separately. Add -CompareKick only for the paired throttle control.'
    }
    $Push=$true
    $ReleasePark=$true
}
if ($ReleasePark -and !$Push) { throw 'Use -ReleasePark only for -Stock -Push.' }
if (($KickMethod -or $Push) -and ($ToolsOnly -or $InvalidGround -or ($Push -and $KickMethod))) {
    throw 'Run -Stock -Push or -Stock -KickMethod as separate solo trials.'
}
if ($InvalidGround -and ($ToolsOnly -or ($Rescue -and $Until -ne 'Portable'))) {
    throw 'Use -InvalidGround with -Stock or -Rescue -Until Portable.'
}
if ($RepeatTree) {
    $extra=@($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Trial','Driver','RepeatTree','Standing','Verbose','ErrorAction' })
    if ($Trial -cne 'Picker' -or $extra.Count -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json")) {
        throw 'Use -Controls -Trial Picker -RepeatTree with an optional -Driver and -Standing in a development checkout.'
    }
    . "$PSScriptRoot/Proof/RepeatTree.ps1"
}
if ($Standing -and $Rescue -and !$DirectUse) { throw 'Use -Standing with -DirectUse for a physical tree recovery.' }
if ($Standing -and $Controls -and ($Portable -or $Trial -notin 'Full','Picker')) { throw 'Use -Standing with Full or Picker on terrain.' }
if ($WheelScreens -and ($Trial -cne 'Cabin' -or
    @($PSBoundParameters.Keys|Where-Object { $_ -cnotin 'WheelScreens','Controls','Trial','Driver','Verbose','ErrorAction' }).Count)) {
    throw 'Use -Controls -Trial Cabin -WheelScreens and choose a driver.'
}
if ($ZoomMap -and (!$MapDrive -or !$Navigation -or $Trial -cne 'Cabin')) {
    throw 'Use -Controls -Trial Cabin -Navigation -MapDrive -ZoomMap for a passenger zoom check.'
}
if (($CaptureMap -or $MapDrive) -and !$Navigation) { throw 'Use -Navigation for inset image or motion checks.' }
if ($MapDrive -and ($Trial -ne 'Cabin' -or $Ignition -or $Repair -or $Shove -or $CabinGear)) {throw 'Use -MapDrive with a parked Navigation Cabin run.'}
if ($Navigation -and $Trial -notin 'Full','Cabin') { throw 'Use -Navigation with Full or Cabin for a passenger trip.' }
if ($Kit -and ($Trial -ne 'Cabin' -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json"))) { throw 'Use a development checkout and -Controls -Trial Cabin for the disposable loadout.' }
if ($Repair -and (!$Controls -or $Kit -cne 'Repair' -or $Trial -cne 'Cabin' -or $Shove -or $Radio -or
    $Ignition -or $CabinGear -or $Navigation -or $Portraits -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git"))) {
    throw 'Use -Controls -Trial Cabin -Kit Repair -Repair alone in a development checkout.'
}
if ($CabinGear -and $Trial -eq 'Picker') { throw 'Use -CabinGear with Full, Walk or Cabin.' }
if ($Brake -and ($Terrain -or $Trial -notin 'Full','Cabin')) { throw 'Use the brake check during a cabin trip.' }
if ($Grip -and ($Terrain -or $Trial -notin 'Full','Cabin')) { throw 'Use the grip check during a cabin trip.' }
if ($PSBoundParameters.ContainsKey('GripHang')) {
    $extra=@($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Driver','Trial','GripHang','Verbose','ErrorAction' })
    if (!$Controls -or !$GripHang -or $Driver -cne 'Host' -or $Trial -cne 'Cabin' -or $extra.Count -or
        (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git")) {
        throw 'Use -Controls -Trial Cabin -Driver Host -GripHang alone in a development checkout.'
    }
    $RiderLoad=$true
}
if ($GripMove -or $BrakeDrive) {
    $required=if ($GripMove) { 'Grip','GripMove' } else { 'Brake','BrakeDrive' }
    $allowed=@('Controls','Trial','Driver','Verbose','ErrorAction')+$required
    if ($GripMove) { $allowed+='RiderLoad' }
    if ($Trial -cne 'Cabin' -or ($GripMove -and !$Grip) -or ($BrakeDrive -and !$Brake) -or
        @($PSBoundParameters.Keys|Where-Object {$_ -cnotin $allowed}).Count) {
        throw 'Use a dedicated -Controls -Trial Cabin trip with -Brake -BrakeDrive or -Grip -GripMove.'
    }
}
if ($PSBoundParameters.ContainsKey('BankLoad')) {
    $extra=@($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Terrain','Driver','RiderLoad','BankLoad','Verbose','ErrorAction' })
    if (!$Controls -or !$RiderLoad -or $Terrain -cne 'Roof' -or $Driver -cne 'Host' -or $extra.Count -or
        (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git")) {
        throw 'Use -Controls -Driver Host -Terrain Roof -RiderLoad -BankLoad alone in a development checkout.'
    }
}
if ($BankStop -and (!$Impact -or $Driver -cne 'Host' -or $Terrain -cne 'Roof')) { throw 'BankStop requires -Impact -Terrain Roof -Driver Host.' }
if ($WeatherCase) {
    . "$PSScriptRoot/Proof/WeatherCase.ps1"
    Assert-WeatherOptions $PSBoundParameters ((Test-Path -LiteralPath "$PSScriptRoot/../../.git") -and
        !(Test-Path -LiteralPath "$PSScriptRoot/inventory.json"))
    $Terrain='Roof'
    $Exposure=$true
}
if ($Exposure -and $Terrain -cnotin 'Roof','Swim') { throw 'Use -Exposure with -Controls -Terrain Roof or Swim.' }
if ($Spray) {
    . "$PSScriptRoot/Proof/SprayTrial.ps1"
    Assert-SprayOptions $PSBoundParameters ((Test-Path -LiteralPath "$PSScriptRoot/../../.git") -and
        !(Test-Path -LiteralPath "$PSScriptRoot/inventory.json"))
}
if ($Impact) { $RiderLoad=$true }
if ($GripMove -and $RiderLoad -and ($Driver -cne 'Host' -or !$Controls -or !$Grip -or
    (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git"))) {
    throw 'Use -Controls -Trial Cabin -Driver Host -Grip -GripMove -RiderLoad alone in a development checkout.'
}
if ($RiderLoad -and !$GripMove -and !$GripHang -and $Terrain -cne 'Roof') { throw 'Use the load or impact check with -Terrain Roof.' }
if ($TrailFinish -or $TrailCrawl) {
    . "$PSScriptRoot/Proof/TrailOptions.ps1"
    Assert-TrailFinishOptions $PSBoundParameters ((Test-Path -LiteralPath "$PSScriptRoot/../../.git") -and
        !(Test-Path -LiteralPath "$PSScriptRoot/inventory.json"))
}
if ($TrailDrive -and (!$Trail -or $Trial -cne 'Cabin' -or $Terrain -or $Navigation -or $CabinGear -or $Shove -or $Radio -or $Ignition -or $Kit)) {
    throw 'Use a dedicated -Controls -Trial Cabin -Trail -TrailDrive run.'
}
if ($SwimWitness) {
    . "$PSScriptRoot/Proof/SwimWitness.ps1"
    Assert-SwimWitnessOptions $PSBoundParameters ((Test-Path -LiteralPath "$PSScriptRoot/../../.git") -and
        !(Test-Path -LiteralPath "$PSScriptRoot/inventory.json"))
}
if ($FarBank) {
    $extra=@($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Terrain','Driver','FarBank','Verbose','ErrorAction' })
    if (!$Controls -or $Terrain -cne 'Swim' -or $extra.Count -or
        !(Test-Path -LiteralPath "$PSScriptRoot/../../.git") -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json")) {
        throw 'Use -Controls -Terrain Swim -FarBank with a single driver in a development checkout.'
    }
}
if ($Terrain -and ($PSBoundParameters.ContainsKey('Trial') -or $Navigation -or $CabinGear -or $Radio -or $Ignition -or $Portable -or $Standing -or $Own)) {
    throw 'Run the selected terrain case separately from walking, cabin and picker checks.'
}
if (($Radio -or $Ignition) -and $Trial -notin 'Full','Cabin') { throw 'Use -Radio and -Ignition with Full or Cabin.' }
if ($IgnitionAuthority -and (!$Ignition -or $StockIgnition -or $IgnitionDelivery)) {
    throw 'Use -Ignition -IgnitionAuthority separately from the stock parity and input diagnostics.'
}
if ($IgnitionDelivery -and (!$Ignition -or $StockIgnition -or $Trial -ne 'Cabin')) {
    throw 'Use -Controls -Trial Cabin -Ignition -IgnitionDelivery separately from the native I check.'
}
if ($StockIgnition -and (!$Ignition -or $Trial -ne 'Cabin')) {
    throw 'The stock driver control requires -Controls -Trial Cabin -Ignition.'
}
if ($PairShove) {
    if (@($PSBoundParameters.Keys | Where-Object {$_ -cnotin 'Controls','PairShove','Driver','Verbose','ErrorAction'}).Count -or
        !(Test-Path -LiteralPath "$PSScriptRoot/../../.git")) {
        throw 'Use -Controls -PairShove -Driver Host or Guest in a development checkout.'
    }
    $Trial='Cabin'
}
if ($Shove -and $Trial -notin 'Full','Cabin') { throw 'Use -Shove with Full or Cabin.' }
if (($Own -or $Portable) -and $Trial -notin 'Full','Picker') { throw 'Use -Own or -Portable with Full or Picker.' }
$carryAnchor=$Rescue -and $DirectUse -and $Until -eq 'Anchor'
if ($DirectUse -and ($Until -notin 'Clip','Pull','Drive','Anchor' -or $FocusedWalker -or $InvalidGround -or
    ($carryAnchor -and $Standing))) {
    throw 'Use -DirectUse for Clip, Pull, Drive or Anchor. Standing only applies to trees.'
}
if ($FocusedWalker -and $Until -ne 'Pull') { throw 'Use -FocusedWalker only with -Rescue -Until Pull.' }
if (!$IsWindows -or $env:GITHUB_ACTIONS -or ![Environment]::UserInteractive) {
    throw 'Use the signed-in Windows desktop for local game tests.'
}
. "$PSScriptRoot/FieldFiles.ps1"
. "$PSScriptRoot/Monitor.ps1"
$windows=2
if ($Terrain -eq 'Bed') {
    $extra=@($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Terrain','Driver','Garage','Verbose','ErrorAction' })
    if (!$Controls -or $Garage -cne 'bed' -or $Driver -cne 'Host' -or $Terrain -cne 'Bed' -or $extra.Count -or
        (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git")) {
        throw 'Use -Controls -Driver Host -Garage bed -Terrain Bed alone in a development checkout.'
    }
}
if ($PSBoundParameters.ContainsKey('FleetHang') -or $PSBoundParameters.ContainsKey('FleetStack') -or
    $PSBoundParameters.ContainsKey('FleetCreep') -or $PSBoundParameters.ContainsKey('FleetThird')) {
    if (!$Controls -or !$FleetHang -or $Fleet -ne 3 -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git") -or
        ($FleetThird -and ($FleetStack -or $FleetCreep)) -or
        @($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Fleet','FleetHang','FleetStack','FleetCreep','FleetThird','Verbose','ErrorAction' }).Count) {
        throw 'Use -Controls -Fleet 3 -FleetHang in a development checkout. Use -FleetThird only for the parked opposing-grip trial.'
    }
}
if ($PSBoundParameters.ContainsKey('FleetWeather') -and
    (!$Controls -or !$FleetWeather -or $Fleet -ne 4 -or !(Test-Path -LiteralPath "$PSScriptRoot/../../.git") -or
     @($PSBoundParameters.Keys | Where-Object { $_ -cnotin 'Controls','Fleet','FleetWeather','Verbose','ErrorAction' }).Count)) {
    throw 'Use -Controls -Fleet 4 -FleetWeather alone in a development checkout.'
}
if ($FleetDrive -and ($Fleet -ne 4 -or $Garage -eq 'survey')) {
    throw 'Use -Controls -Fleet 4 -FleetDrive with the current vehicle or an owned garage selection.'
}
$garageOnly=$Garage -and !$FleetDrive -and !$Terrain -and !$PSBoundParameters.ContainsKey('Trial')
if ($Garage) {
    $Garage=$Garage.ToLowerInvariant()
    if ($Driver -ne 'Host' -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json") -or
        ($Garage -ceq 'survey' -and !$garageOnly) -or
        ($garageOnly -and @($PSBoundParameters.Keys | Where-Object {$_ -cnotin 'Controls','Garage','Driver','Fleet','Verbose','ErrorAction'}).Count)) {
        throw 'Select the Host in a development checkout. Use -Garage survey alone or with -Fleet.'
    }
    if ($Garage.StartsWith('owned:') -and [long]$Garage.Substring(6) -gt [uint32]::MaxValue) {throw 'Invalid garage item ID.'}
}
if ($Fleet) {
    $extras=@($PSBoundParameters.Keys | Where-Object {$_ -cnotin 'Controls','Fleet','FleetDrive','FleetWeather','FleetHang','FleetStack','FleetCreep','FleetThird','Garage','Verbose','ErrorAction'})
    if (!$Controls -or $extras.Count -or (Test-Path -LiteralPath "$PSScriptRoot/inventory.json")) {
        throw 'Use only -Controls -Fleet 3 or -Controls -Fleet 4 in a development checkout.'
    }
    . "$PSScriptRoot/Proof/FleetTrial.ps1"
    $windows=$Fleet
}
$scriptedControls=$Controls -or $Traverse -or $Tow
if ($Exercise -or $scriptedControls -or $FocusCheck -or $Survey -or $Rescue) { . "$PSScriptRoot/Proof/Exercise.ps1" }
if ($Exercise -or $Rescue -or $scriptedControls) { . "$PSScriptRoot/Proof/Rescue.ps1" }
if ($scriptedControls -or $carryAnchor) { . "$PSScriptRoot/Proof/Controls.ps1" }
if ($Terrain -or $GripHang -or $FleetHang -or ($GripMove -and $RiderLoad)) { . "$PSScriptRoot/Proof/RoofTrial.ps1" }
if ($GripHang -or $FleetHang) { . "$PSScriptRoot/Proof/GripHang.ps1" }
if ($Tow -or $MotorRange) { . "$PSScriptRoot/Proof/TowTrial.ps1" }
$checkEquipment=$carryAnchor -or ($Tow -and !$Baseline) -or ($DirectUse -and $Until -in 'Drive','Pull') -or
    ($Controls -and !$Fleet -and !$garageOnly -and !$Terrain -and $Trial -in 'Full','Picker')
if ($checkEquipment) { . "$PSScriptRoot/Proof/HandsTrial.ps1" }
if ($Traverse) { . "$PSScriptRoot/Proof/TraverseTrial.ps1" }
if ($DirectUse -or $Tow -or $HookClimb -or $FocusCheck) {
    . "$PSScriptRoot/Proof/ViewTrial.ps1"
    if (!$FocusCheck) { . "$PSScriptRoot/Proof/CarryUse.ps1" }
}

function Write-FieldProgress([string]$Line,[int]$Percent) {
    if ($ProgressState) {
        $ProgressState.Label=$Line
        $ProgressState.Percent=$Percent
    } else { Write-Host $Line }
}
function Wait-GarageReadback([string]$Directory) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 18) {
        if ([IO.File]::Exists("$Directory/stop") -or ![IO.File]::Exists("$Directory/watch")) {throw 'Garage observation stopped.'}
        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
        Start-Sleep -Milliseconds 200
        $file="$Directory/Host.garage.json"
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) {continue}
        if ((Get-Item -LiteralPath $file).Length -gt 262144) {throw 'Oversized garage response.'}
        $read=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json -AsHashtable -Depth 30
        if ($read.marker -cne $Garage) {throw 'Mismatched stock garage request.'}
        if ($read.phase -cnotin 'observed','no eligible alternative','assigned') {continue}
        if (!$read.truck.matched -or !$read.current -or (!$garageOnly -and $read.phase -cne 'assigned') -or
            ($Garage -ceq 'survey' -and ($read.initial -ne $read.current -or $read.submitted))) {throw 'Unconfirmed stock garage assignment.'}
        return $read
    }
    throw 'Stock garage did not verify the spawned truck.'
}

function Get-RunningField([string]$Directory,$Children,[switch]$CheckControls) {
    $blockedAt=$null
    $note='Waiting for the two trucks'
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $nextCheck=0
    $was=$null
    $consecutive=0
    while ($timer.Elapsed.TotalSeconds -lt 240) {
        if (${ProgressState}?['Cancelled'] -or [IO.File]::Exists("$Directory/stop")) { return }
        foreach ($side in 'Host','Guest') {
            if ($Children[$side].HasExited) { throw "$side closed before the pair was ready. Check Steam, then retry." }
        }
        [IO.File]::SetLastWriteTimeUtc("$Directory/watch",[DateTime]::UtcNow)
        $a=Get-FieldSample $Directory Host
        $b=Get-FieldSample $Directory Guest
        $step = if (!$a -or !$b) { 1 }
                elseif (!$a.running) { 2 }
                elseif (!$b.running) { 3 }
                elseif (!$a.both -or !$b.both) { 4 }
                else { 5 }
        if ($step -gt [int]$was) {
            $was=$step
            $note=@('', 'Opening both game windows', 'Starting Emerald Lake', 'Connecting the guest on this PC',
                'Spawning both trucks at the cabin', 'Checking seats, controls and the Hill Crew connection')[$step]
            Write-FieldProgress $note (38+10*$step)
        }
        $pair=if ($step -eq 5) { Get-FieldPair $Directory }
        $spawned=$step -eq 5 -and (Test-FieldSpawn $pair)
        $issue=if ($spawned -and $CheckControls) { Get-FieldControlIssue $pair }
        if ($issue) {
            if ($null -eq $blockedAt) { $blockedAt=$timer.ElapsedMilliseconds }
            if ($timer.ElapsedMilliseconds-$blockedAt -ge 10000) {
                throw "Scripted controls never became ready before the first action. $issue."
            }
        } else { $blockedAt=$null }
        if ($spawned -and !$issue) {
            if (++$consecutive -ge 3 -and $nextCheck -le $timer.ElapsedMilliseconds) {
                $nextCheck=$timer.ElapsedMilliseconds+1000
                try {
                    $sample=Compare-FieldRun $Directory
                    Confirm-FieldSocket $Directory
                    return $sample
                } catch { $note=$_.Exception.Message }
            }
        } else { $consecutive=0 }
        Start-Sleep -Milliseconds 280
    }
    throw "The pair took too long to start. Last step was $note."
}

$guard=[Threading.Mutex]::new($false,'Local\HillCrew.OverTheHill.PrivatePair')
$owned=$false
$run=$null
$launched=@{}
$started=[Diagnostics.Stopwatch]::StartNew()
$result=$null
$issue=$null
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$deployed=Test-Path -LiteralPath "$PSScriptRoot/inventory.json" -PathType Leaf
try {
    try { $owned=$guard.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned=$true }
    if (!$owned) { throw 'A local pair is already starting or running. Switch to Host or Guest with Alt+Tab.' }
    Assert-LabClosed
    if (!(Get-Process -Name steam -ErrorAction SilentlyContinue)) { throw 'Open Steam with your game account, then retry.' }
    if (!$deployed) {
        $sha=git -C $root rev-parse HEAD
        if ($LASTEXITCODE -or $sha -cnotmatch '^[a-f0-9]{40}$' -or (git -C $root status --porcelain)) {
            throw 'Use a reviewed, clean local branch or the installed desktop shortcut.'
        }
        Write-FieldProgress 'Building the private test mod' 4
        & "$PSScriptRoot/Build.ps1" | Out-Null
        if ((git -C $root rev-parse HEAD) -cne $sha -or (git -C $root status --porcelain)) { throw 'Branch changed during the build.' }
    } else {
        $sha=[IO.File]::ReadAllText("$PSScriptRoot/revision.txt").Trim()
        if ($sha -cnotmatch '^[a-f0-9]{40}$') { throw 'Recreate the local launcher.' }
        foreach ($file in 'crew/HillCrew.dll','local/HillCrew.Local.dll') {
            $path="$root/artifacts/field/$file"
            Assert-LabPath $path
            if ((Get-LabSha $path) -cne [IO.File]::ReadAllText("$path.sha256").Trim()) { throw 'Pinned test build changed. Recreate the shortcut.' }
        }
    }
    Write-FieldProgress 'Verifying both private game copies' 14
    $base=& "$PSScriptRoot/Prepare.ps1" -Windows $windows
    if (!${ProgressState}?['Cancelled']) {
        Write-FieldProgress 'Backing up saves and checking slot 5' 29
        $run=New-FieldTrip $base
        if ($Stock) { Install-FieldBuild $base -Stock } else { Install-FieldBuild $base -Windows $windows }
        $mode=if ($InvalidGround -and $Stock){'StockGround'}elseif ($InvalidGround){'RescueGround'}
            elseif ($scriptedControls -or $DirectUse){'Controls'}elseif ($FocusedWalker){'FocusedRescue'}elseif ($Rescue){'Rescue'}elseif ($Exercise){'Exercise'}
            elseif ($FocusCheck){'Verify'}elseif ($Survey){'Survey'}
            elseif ($Stock -and $ToolsOnly){'StockTools'}elseif ($Stock -and $Push){'StockPush'}
            elseif ($Stock -and $KickMethod){'StockKick'}elseif ($Stock){'Stock'}else{'Live'}
        $mod=Get-LabSha "$base/Host/Mods/HillCrew.dll"
        if ($mod -cne (Get-LabSha "$base/Guest/Mods/HillCrew.dll")) { throw 'The two mod builds differ.' }
        [IO.File]::WriteAllText("$run/mode.txt",$mode)
        if ($Garage) { [IO.File]::WriteAllText("$run/garage",$Garage) }
        if ($CaptureMap) { [IO.File]::WriteAllText("$run/map-portrait","PassengerMap") }
        if ($MapDrive) { [IO.File]::WriteAllText("$run/map-drive",$Driver) }
        if ($ZoomMap) { [IO.File]::WriteAllText("$run/zoom-map",$Driver) }
        if ($WheelScreens) {
            $subject=if ($Driver -ceq 'Host') { 'Guest' } else { 'Host' }
            [IO.File]::WriteAllText("$run/wheel-screens",$subject)
        }
        if ($Fleet) {
            $roles=@('Host','Guest','Third','Fourth')[0..($Fleet-1)]
            foreach ($role in $roles) {
                if ($mod -cne (Get-LabSha "$base/$role/Mods/HillCrew.dll")) { throw 'Mixed fleet builds.' }
            }
            [IO.File]::WriteAllText("$run/fleet","$Fleet")
            if ($FleetDrive) { [IO.File]::WriteAllText("$run/fleet-drive","Host") }
            if ($FleetWeather) { [IO.File]::WriteAllText("$run/fleet-weather","4") }
            if ($FleetHang) { [IO.File]::WriteAllText("$run/fleet-hang",$(if ($FleetStack) {'Stack'} else {'Parked'})) }
            if ($FleetCreep) { [IO.File]::WriteAllText("$run/fleet-creep","Host") }
            if ($FleetThird) { [IO.File]::WriteAllText("$run/fleet-third","Third") }
        }
        if ($Portraits) { [IO.File]::WriteAllText("$run/portraits","character") }
        if ($TrailDrive) { [IO.File]::WriteAllText("$run/traildrive",$Driver) }
        if ($TrailFinish) { [IO.File]::WriteAllText("$run/trailfinish",$Driver) }
        if ($TrailCrawl) { [IO.File]::WriteAllText("$run/trailcrawl",$Driver) }
        if ($Trail) { [IO.File]::WriteAllText("$run/trail","observe") }
        if ($Brake -or $FleetDrive) { [IO.File]::WriteAllText("$run/brake","observe") }
        if ($Grip) { [IO.File]::WriteAllText("$run/grip","door") }
        if ($GripMove) { [IO.File]::WriteAllText("$run/grip-move",$Driver) }
        if ($GripHang) { [IO.File]::WriteAllText("$run/grip-hang",$Driver) }
        if ($BrakeDrive) { [IO.File]::WriteAllText("$run/brake-drive",$Driver) }
        if ($RiderLoad -or $FleetHang) { [IO.File]::WriteAllText("$run/load","observe") }
        if ($BankLoad) { [IO.File]::WriteAllText("$run/bank-load",$BankLoad) }
        if ($Impact) { [IO.File]::WriteAllText("$run/impact","brake") }
        if ($BankStop) { [IO.File]::WriteAllText("$run/bank-stop",'south') }
        if ($Exposure) { [IO.File]::WriteAllText("$run/exposure",'observe') }
        if ($WeatherCase) { [IO.File]::WriteAllText("$run/weather-case",$WeatherCase) }
        if ($Spray) { [IO.File]::WriteAllText("$run/spray",'Host') }
        if ($Terrain) { [IO.File]::WriteAllText("$run/terrain",$Terrain) }
        if ($FarBank) { [IO.File]::WriteAllText("$run/far-bank",$Driver) }
        if ($SwimWitness) { [IO.File]::WriteAllText("$run/swim-witness",$Driver) }
        if ($Radio -or $FleetDrive) { [IO.File]::WriteAllText("$run/radio","passenger") }
        if ($Ignition) { [IO.File]::WriteAllText("$run/ignition","walker") }
        if ($IgnitionAuthority) { [IO.File]::WriteAllText("$run/ignition-authority",$Driver) }
        if ($IgnitionDelivery -or $IgnitionAuthority) { [IO.File]::WriteAllText("$run/ignition-delivery",$Driver) }
        if ($StockIgnition) { [IO.File]::WriteAllText("$run/stock-ignition",$Driver) }
        if ($PairShove) { [IO.File]::WriteAllText("$run/pair-shove",$Driver) }
        if ($Shove) { [IO.File]::WriteAllText("$run/shove","walker") }
        if ($Kit) {
            $subject=if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
            [IO.File]::WriteAllText("$run/kit","$subject|$Kit")
            if ($Repair) { [IO.File]::WriteAllText("$run/repair","$(Split-Path -Leaf $run)|$subject") }
        }
        if ($ReleasePark) { [IO.File]::WriteAllText("$run/release-park","brake") }
        if ($DrivePulse) {
            $pilot=if ($CompareKick) { 'compare' } else { 'throttle' }
            [IO.File]::WriteAllText("$run/traction",$pilot)
        }
        if ($Tow) { [IO.File]::WriteAllText("$run/tow.txt",$towRoute) }
        if ($RollTarget) { [IO.File]::WriteAllText("$run/roll-target","$(Split-Path -Leaf $run)|Host") }
        if ($Traverse) { [IO.File]::WriteAllText("$run/traverse",$Driver) }
        if ($LitWalk) { [IO.File]::WriteAllText("$run/lit-walk",$Driver) }
        if ($MotorRange) { [IO.File]::WriteAllText("$run/motor-range",$Driver) }
        [IO.File]::WriteAllText("$run/watch",'active')
        [IO.File]::WriteAllText("$run/revision.txt",$sha)
        $initial=$null
        if ($Stock) {
            if ($DrivePulse) { Write-FieldProgress 'Measuring one solo launch pulse, separate from the native kick reference' 37 }
            elseif ($KickMethod) { Write-FieldProgress 'Measuring one native CarKicker invocation in a separate solo trial' 37 }
            elseif ($Push) { Write-FieldProgress 'Recording a single stock push on a stationary solo vehicle' 37 }
            else { Write-FieldProgress 'Observing the solo stock winch and tool UI on Emerald Lake' 37 }
            $launched.Host=Start-FieldGame $base $run Host
            $observation=Wait-StockRun $run $launched.Host
            $result=[ordered]@{status='OBSERVED'; revision=$sha; plugin=$mod; loopback=$false
                area=$observation.area; stock=$observation}
        } elseif ($Fleet) {
            Write-FieldProgress "Launching $Fleet supervised game windows" 37
            foreach ($role in $roles) {
                if ($launched.Count) { Start-Sleep -Milliseconds 3800 }
                foreach ($child in $launched.Values) {
                    if ($child.HasExited) { throw 'A previous fleet window closed early.' }
                }
                [IO.File]::SetLastWriteTimeUtc("$run/watch",[DateTime]::UtcNow)
                $launched[$role]=Start-FieldGame $base $run $role
            }
            $fleetReport=Wait-FieldFleet $run $launched $roles
            $result=[ordered]@{status='OBSERVED';revision=$sha;plugin=$mod;loopback=$true;
                area='R1A1_Valley';fleet=$fleetReport}
            if ($Garage) { $result.garage=Wait-GarageReadback $run }
            if ($garageOnly) {
                . "$PSScriptRoot/Proof/GarageSurvey.ps1"
                $result.garageRoster=Wait-GarageRoster $run $result.garage $launched
            }
            if ($FleetWeather) {
                . "$PSScriptRoot/Proof/FleetWeather.ps1"
                $result.fleetWeather=Invoke-FleetWeather $run $launched $roles
                if ($result.fleetWeather.status -cne 'PASS') {throw 'No four-way weather comparison.'}
            }
            if ($FleetDrive) {
                . "$PSScriptRoot/Proof/FleetDrive.ps1"
                $result.ride=Invoke-FleetDrive -Dir $run -Children $launched
                if ($result.ride.status -cnotin 'PASS','UNAVAILABLE') {throw 'No verified four-person drive.'}
            }
            if ($FleetHang) {
                . "$PSScriptRoot/Proof/FleetHang.ps1"
                $result.fleetHang=Invoke-FleetHang -Dir $run -Children $launched -Stack:$FleetStack -Creep:$FleetCreep -ThirdDriver:$FleetThird
                if ($result.fleetHang.status -cne 'PASS') { throw 'No matched three-person high grips.' }
            }
        } else {
            Write-FieldProgress 'Launching Host and Guest' 37
            # The two native game processes share an analytics database. Avoid
            # simultaneous startup writes (observed SQLITE lock and native exit).
            $launched.Host=Start-FieldGame $base $run Host
            Start-Sleep -Milliseconds 1850
            if ($launched.Host.HasExited) { throw 'Host exited before starting the guest.' }
            $launched.Guest=Start-FieldGame $base $run Guest
            $initial=Get-RunningField $run $launched -CheckControls:($mode -ceq 'Controls')
        }
        if ($initial) {
            $result=[ordered]@{status='CONNECTED';revision=$sha;plugin=$mod;loopback=$true;area=$initial.area;
                dynamicBodies=$initial.serverDynamicBodies;maxGapM=$initial.maxGapM;crew=$initial.crew;
                input=$initial.motor;startupSeconds=[int]$started.Elapsed.TotalSeconds}
            $result|ConvertTo-Json -Compress|Set-Content -LiteralPath "$run/ready.json"
            Write-FieldProgress 'Ready on Emerald Lake. Click a window or use Alt+Tab.' 100
            if ($ProgressState) { $ProgressState.Ready=$true }
            if ($Garage) { $result.garage=Wait-GarageReadback $run }
            if ($garageOnly) {
                . "$PSScriptRoot/Proof/GarageSurvey.ps1"
                $result.garageRoster=Wait-GarageRoster $run $result.garage $launched
                Write-FieldProgress 'Observed the equipped truck and stock garage' 100
            } elseif ($Tow) {
                Write-FieldProgress "Testing vehicle attachment with $Driver as source" 100
                $result.tow=Invoke-TowTrial $run $Driver -Baseline:$Baseline -Hand:$Hand -RollTarget:$RollTarget
                if ($result.tow.status -cne 'PASS' -or !$result.tow.release -or
                    $result.tow.driver -cne $Driver -or $result.tow.route -cne $towRoute -or
                    !$result.tow.source -or !$result.tow.destination -or $result.tow.source -eq $result.tow.destination) {
                    throw 'Missing or mismatched vehicle attachment observations.'
                }
            } elseif ($Traverse) {
                Write-FieldProgress "Testing walking at $DistanceM metres with $Driver driving" 100
                if ($MotorRange -or $Climb) { $null=Invoke-FieldSurvey $run }
                $result.traverse=Invoke-CrewTraverseTrial $run $Driver -DistanceM $DistanceM -Climb:$Climb -MotorRange:$MotorRange -HookClimb:$HookClimb -ParkFirst:$ParkFirst -ParkAtBank:$ParkAtBank
                if ($result.traverse.status -cne 'PASS' -or $result.traverse.driver -cne $Driver -or
                    $result.traverse.targetM -ne $DistanceM) { throw 'Missing or incomplete traversal observations.' }
            } elseif ($SwimWitness) {
                Write-FieldProgress "Checking the swimmer from shore with $Driver watching" 100
                $result.swimWitness=Invoke-SwimWitness $run $Driver
                if ($result.swimWitness.status -cne 'PASS') { throw 'Missing swimmer portrait.' }
            } elseif ($GripHang) {
                Write-FieldProgress 'Checking an elevated two-hand hold and release' 100
                $result.gripHang=Invoke-GripHang $run $Driver
                if ($result.gripHang.status -cne 'PASS') {throw 'No paired overhead hold.'}
            } elseif ($WeatherCase) {
                Write-FieldProgress "Reading stock weather for $WeatherCase" 100
                $result.weather=Invoke-WeatherCase $run $WeatherCase
                if ($result.weather.status -cnotin 'PASS','UNRUN') {throw 'Missing weather result.'}
            } elseif ($Spray) {
                Write-FieldProgress 'Checking a single wheel plume against the two real clothing palettes' 100
                $result.spray=Invoke-CrewTerrainTrial $run $Driver $Terrain -Spray
                if ($result.spray.status -cne 'PASS' -or $result.spray.trial -cne 'Spray' -or
                    $result.spray.movement.status -cne 'PASS') { throw 'No paired wheel-spray result.' }
            } elseif ($Terrain) {
                Write-FieldProgress "Checking terrain $Terrain with $Driver driving" 100
                $result.terrain=Invoke-CrewTerrainTrial $run $Driver $Terrain -FarBank:$FarBank
                if ($FarBank -and $result.terrain.route.crossed -ne $true) {throw 'The opposite bank crossing was not confirmed.'}
                if ($result.terrain.status -cne 'PASS' -or ($Terrain -cne 'Survey' -and
                    $result.terrain.movement.status -cne 'PASS')) { throw 'Terrain checks are incomplete.' }
            } elseif ($PairShove) {
                Write-FieldProgress 'Checking two simultaneous physical pushes' 100
                . "$PSScriptRoot/Proof/PairedShoveTrial.ps1"
                $result.pairShove=Invoke-PairedShove -Dir $run -Driver $Driver
                if ($result.pairShove.status -cne 'PASS') { throw 'Two independent pushes have not been confirmed.' }
            } elseif ($Controls) {
                if ($Kit) {
                    . "$PSScriptRoot/Proof/FieldLoadout.ps1"
                    $result.fixture=Set-FieldLoadout $run $subject $Driver $Kit
                    if ($Repair) {
                        . "$PSScriptRoot/Proof/RepairTrial.ps1"
                        $result.fixture.target=Set-FieldRepairDamage $run $subject $Driver $result.fixture.after
                    }
                }
                Write-FieldProgress "Checking the $Trial controls route with $Driver driving" 100
                $result.controls=Invoke-FieldControls $run $Driver $Trial -Portable:$Portable -Own:$Own -Standing:$Standing -Navigation:$Navigation -CabinGear:$CabinGear -Brake:$Brake
                if ($RepeatTree) {
                    $result.reuse=Invoke-RepeatTree $run $result.controls $Driver
                }
                if ($Repair -and ($result.controls.ride.panel.repair.status -cne 'PASS' -or
                    $result.controls.ride.panel.repair.truck -ne $result.fixture.target.truck -or
                    $result.controls.ride.panel.repair.item -ne $result.fixture.after.item)) {
                    throw 'Missing the requested paired repair and payment.'
                }
            } elseif ($Rescue) {
                Write-FieldProgress "Testing a walking recovery with $Driver driving" 100
                $result.rescue=Invoke-FieldRescue $run $Driver $Until -FocusedWalker:$FocusedWalker -InvalidGround:$InvalidGround -DirectUse:$DirectUse -Standing:$Standing
            } elseif ($Exercise) {
                Write-FieldProgress 'Testing walking, boarding, driving and the hook in both games' 100
                $result.route=Invoke-FieldExercise $run
            } elseif ($Survey) {
                Write-FieldProgress 'Reading the stock winch, trees, terrain and tool inventory' 100
                $result.survey=Get-SurveySummary (Invoke-FieldSurvey $run)
            } elseif ($FocusCheck) {
                $result.switches=Invoke-FieldFocus $run -MouseLook:$MouseLook
                $result.cursor=Test-CursorTrace -Dir $run -RequireWheel -RequireLook:$MouseLook
            } elseif (!$Check) {
                while (!${ProgressState}?['Cancelled'] -and !$launched.Host.HasExited -and !$launched.Guest.HasExited -and
                       ![IO.File]::Exists("$run/stop")) {
                    [IO.File]::SetLastWriteTimeUtc("$run/watch",[DateTime]::UtcNow)
                    Start-Sleep -Milliseconds 650
                }
            }
        }
    }
} catch {
    $issue=$_.Exception.Message
} finally {
    try {
        if ($run) {
            Write-FieldProgress 'Closing the pair and checking your saves' 100
            $exits=Close-FieldGames $run $launched
            $after=Complete-FieldTrip $run
            Assert-FieldExit $exits
            if ($result -and !$issue) {
                if ($TrailFinish) {
                    . "$PSScriptRoot/Proof/ChallengeTrial.ps1"
                    $result.trailFinish=Read-ChallengeTrial -Dir $run -Driver $Driver -Trail $result.controls.trailDrive.trail -SessionFinish
                    if ($result.trailFinish.session.status -cne 'PASS' -or $result.trailFinish.credit -cne 'UNVERIFIED') {
                        throw 'Missing session-only passenger finish.'
                    }
                }
                if ($DrivePulse) {
                    # Never enter Read-StockKick or count traction as an isolated kick.
                    $result.traction=[ordered]@{mode=$pilot;source='Driving.Throttle';kickMeasurement=$false
                        reviewRequired=$true;limits='Solo low-speed traction only. Review the closed fixed-step trace before use.'}
                } elseif (($Push -or $KickMethod) -and !$result.stock.issue -and $result.stock.completeTrace) {
                    . "$PSScriptRoot/Proof/Placement.ps1"
                    if ($ReleasePark) {
                        $kickFile=Get-Item -LiteralPath "$run/Host.kick.ndjson"
                        if ($kickFile.Length -gt 8MB) { throw 'Oversized brake comparison.' }
                        foreach ($line in [IO.File]::ReadLines($kickFile.FullName)) {
                            $r=$line | ConvertFrom-Json -AsHashtable -ErrorAction Stop
                            if ($r.park -cne 'Disengaged' -or $r.parkBit -isnot [bool] -or $r.parkBit -or
                                ($r.brake -isnot [double] -and $r.brake -isnot [long]) -or [math]::Abs($r.brake) -gt .01) {
                                throw 'Stock brake changed during the comparison.'
                            }
                        }
                    }
                    $result.stockPush=Read-StockKick -Path "$run/Host.kick.ndjson" -Run (Split-Path -Leaf $run) -KickMethod:$KickMethod
                }
                if ($ZoomMap) {
                    . "$PSScriptRoot/Proof/MapZoomTrial.ps1"
                    $checkedZoom=Read-ClosedMapZoom $run $result.controls.navigation.zoom $Driver $result.controls.walker
                    $result.controls.navigation.zoom=$checkedZoom
                    Save-RescueCheckpoint $run 'map-zoom-done' $checkedZoom
                }
                if ($checkEquipment) {
                    $operator=if ($Tow) { $result.tow.operator } elseif ($Controls) { $result.controls.walker } else { $result.rescue.operator }
                    $handRows=@(Read-HandsTrial -Dir $run -Role $operator)
                    $expectHook=$DirectUse -or $Hand -or ($Controls -and $Trial -ceq 'Full')
                    $result.hands=Measure-HandsTrial -Rows $handRows -RequireHook:$expectHook -RequireNeutral `
                        -RequireIn -RequireOut -RequireRelease -RequireMotor
                    if ($RepeatTree) {
                        $secondRows=@(Read-HandsTrial -Dir $run -Role $Driver)
                        $result.reuse.hands=Measure-HandsTrial -Rows $secondRows -RequireNeutral -RequireIn -RequireOut -RequireRelease -RequireMotor
                    }
                }
                $result.status=if ($Stock -and ($result.stock.issue -or !$result.stock.completeTrace)){'BLOCKED'}
                    elseif ($WeatherCase -and $result.weather.status -cne 'PASS'){'UNRUN'}
                    elseif ($InvalidGround -and $Stock -and $result.stock.equipment -cne 'REFUSED'){'UNRUN'}
                    elseif ($InvalidGround -and $Rescue -and $result.rescue.portable.rejectedTerrain -cne 'PASS'){'UNRUN'}
                    elseif ($garageOnly -or ($Fleet -and !$FleetHang -and !$FleetWeather -and (!$FleetDrive -or $result.ride.status -cne 'PASS')) -or $IgnitionDelivery -or $Survey -or $Terrain -ceq 'Survey' -or $Stock -or ($Tow -and $Baseline)){'OBSERVED'}elseif ($Exercise -or $FocusCheck -or $Check -or $Rescue -or $scriptedControls){'PASS'}else{'CLOSED'}
                $result.exitCodes=$exits
                $result.savesAndMods='unchanged'
                $result.cloudCacheChanges=$after.cloudCacheChanges
                $result.screenSettingsRestored=$after.resolutionRestored
                $result.screenSettingsVerified=$after.screenSettingsVerified
                $result.steamBuild=Split-Path -Leaf $base
                $result.gameBuild=Get-FieldGameBuild -Directory $run -Roles @($launched.Keys)
                $result.seconds=[int]$started.Elapsed.TotalSeconds
                # Let a reviewer find both live tracks even after a second pair has started.
                $result.runId=Split-Path -Leaf $run
                $summary=$result | ConvertTo-Json -Depth 12 -Compress
                [IO.File]::WriteAllText("$run/verdict.json",$summary)
                if (!$deployed -and !$WeatherCase -and !$SwimWitness -and $Terrain -cin 'Roof','Swim' -and $result.status -ceq 'PASS') {
                    Write-Host "Replay the closed terrain visuals with ./tools/Measure-TerrainVisuals.ps1 -Run $(Split-Path -Leaf $run)"
                }
                Write-Output $summary
            }
        }
    } catch { $issue=("$issue "+$_.Exception.Message).Trim() }
    finally {
        foreach ($child in $launched.Values) { $child.Dispose() }
        if ($owned) { $guard.ReleaseMutex() }
        $guard.Dispose()
    }
}
if ($issue) {
    if ($run) { $issue+=" Private diagnostics are in $run." }
    throw $issue
}
