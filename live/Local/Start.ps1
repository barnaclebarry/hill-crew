#Requires -Version 7.2
<#
Runs two private copies of a reviewed Windows build. Default mode is manual
play. -Check loads and verifies the pair then closes. -Survey reads stock
targets and equipment from the parked drivers. -Stock runs a single private
game with Hill Crew disabled for a stock trace. Add -ToolsOnly to
skip the tree and exercise the placed anchor from the rear socket.
-Tow -Driver Host runs the vehicle to vehicle check. Add -Baseline for seated stock selection.
-Traverse -DistanceM 50 tests the walking player with the other player seated.
-Traverse -DistanceM 1000 -ParkFirst parks south of the cabin before the walker exits.
-Traverse -Driver Guest -DistanceM 1000 -ParkAtBank uses the Host's fifth stop before the bank.
Add -Climb to survey real ledges, or -MotorRange with 65 m to drive the remote through its limit.
-Controls -Driver Host runs the paired 0.4 checks with Guest on foot.
Use -Trial Walk|Cabin|Picker to rerun a single stage. Picker can exercise
the walker's -Own truck and -Portable inventory.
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
    [Parameter(ParameterSetName='Stock')][Parameter(ParameterSetName='Rescue')][switch]$InvalidGround,
    [Parameter(ParameterSetName='Route')][switch]$Exercise,
    [Parameter(ParameterSetName='Tow',Mandatory)][switch]$Tow,
    [Parameter(ParameterSetName='Tow')][switch]$Baseline,
    [Parameter(ParameterSetName='Tow')][switch]$Hand,
    [Parameter(ParameterSetName='Traverse',Mandatory)][switch]$Traverse,
    [Parameter(ParameterSetName='Traverse')][ValidateSet(50,65,250,1000)][int]$DistanceM=50,
    [Parameter(ParameterSetName='Traverse')][switch]$Climb,
    [Parameter(ParameterSetName='Traverse')][switch]$HookClimb,
    [Parameter(ParameterSetName='Traverse')][switch]$MotorRange,
    [Parameter(ParameterSetName='Traverse')][switch]$ParkFirst,
    [Parameter(ParameterSetName='Traverse')][switch]$ParkAtBank,
    [Parameter(ParameterSetName='Controls',Mandatory)][switch]$Controls,
    [Parameter(ParameterSetName='Controls')][switch]$Portraits,
    [Parameter(ParameterSetName='Controls')][ValidateSet('Full','Walk','Cabin','Picker')][string]$Trial='Full',
    [Parameter(ParameterSetName='Controls')][switch]$Portable,
    [Parameter(ParameterSetName='Controls')][switch]$Own,
    [Parameter(ParameterSetName='Controls')][Parameter(ParameterSetName='Rescue')][switch]$Standing,
    [Parameter(ParameterSetName='Rescue',Mandatory)][switch]$Rescue,
    [Parameter(ParameterSetName='Rescue')][switch]$DirectUse,
    [Parameter(ParameterSetName='Rescue')][switch]$FocusedWalker,
    [Parameter(ParameterSetName='Tow')][Parameter(ParameterSetName='Traverse')]
    [Parameter(ParameterSetName='Controls')][Parameter(ParameterSetName='Rescue')][ValidateSet('Host','Guest')][string]$Driver='Host',
    [Parameter(ParameterSetName='Rescue')][ValidateSet('Clip','Pull','Portable','Drive','Anchor')][string]$Until='Pull',
    [Parameter(ParameterSetName='Switch')][switch]$FocusCheck,
    [Parameter(ParameterSetName='Play')][Collections.IDictionary]$ProgressState
)
$ErrorActionPreference='Stop'
if ($HookClimb -and !$Climb) { throw 'Repeat an ascent with a hook using -Traverse -Climb -HookClimb.' }
if ($MotorRange -and ($Climb -or $DistanceM -ne 65)) { throw 'Use -MotorRange on a separate -Traverse -DistanceM 65 run.' }
if ($ParkFirst -and ($Climb -or $DistanceM -ne 1000)) { throw 'Use -ParkFirst only on the unladen kilometre walk.' }
if ($ParkAtBank -and ($ParkFirst -or $Driver -cne 'Guest' -or $Climb -or $DistanceM -ne 1000)) {
    throw 'Use -ParkAtBank only with -Traverse -Driver Guest -DistanceM 1000 and no other parking option.'
}
if ($Hand -and $Baseline) { throw 'Select either a seated baseline or a physical carry.' }
$towRoute=if($Baseline){'Baseline'}elseif($Hand){'Hand'}else{'Walker'}
if ($InvalidGround -and ($ToolsOnly -or ($Rescue -and $Until -ne 'Portable'))) {
    throw 'Use -InvalidGround with -Stock or -Rescue -Until Portable.'
}
if ($Standing -and $Rescue -and !$DirectUse) { throw 'Use -Standing with -DirectUse for a physical tree recovery.' }
if ($Standing -and $Controls -and ($Portable -or $Trial -notin 'Full','Picker')) { throw 'Use -Standing with Full or Picker on terrain.' }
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
$scriptedControls=$Controls -or $Traverse -or $Tow
if ($Exercise -or $scriptedControls -or $FocusCheck -or $Survey -or $Rescue) { . "$PSScriptRoot/Proof/Exercise.ps1" }
if ($Exercise -or $Rescue -or $scriptedControls) { . "$PSScriptRoot/Proof/Rescue.ps1" }
if ($scriptedControls -or $carryAnchor) { . "$PSScriptRoot/Proof/Controls.ps1" }
if ($Tow -or $MotorRange) { . "$PSScriptRoot/Proof/TowTrial.ps1" }
$checkEquipment=$carryAnchor -or ($Tow -and !$Baseline) -or ($DirectUse -and $Until -in 'Drive','Pull') -or
    ($Controls -and $Trial -in 'Full','Picker')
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
    $base=& "$PSScriptRoot/Prepare.ps1"
    if (!${ProgressState}?['Cancelled']) {
        Write-FieldProgress 'Backing up saves and checking slot 5' 29
        $run=New-FieldTrip $base
        if ($Stock) { Install-FieldBuild $base -Stock } else { Install-FieldBuild $base }
        $mode=if ($InvalidGround -and $Stock){'StockGround'}elseif ($InvalidGround){'RescueGround'}
            elseif ($scriptedControls -or $DirectUse){'Controls'}elseif ($FocusedWalker){'FocusedRescue'}elseif ($Rescue){'Rescue'}elseif ($Exercise){'Exercise'}
            elseif ($FocusCheck){'Verify'}elseif ($Survey){'Survey'}
            elseif ($Stock -and $ToolsOnly){'StockTools'}elseif ($Stock){'Stock'}else{'Live'}
        $mod=Get-LabSha "$base/Host/Mods/HillCrew.dll"
        if ($mod -cne (Get-LabSha "$base/Guest/Mods/HillCrew.dll")) { throw 'The two mod builds differ.' }
        [IO.File]::WriteAllText("$run/mode.txt",$mode)
        if ($Portraits) { [IO.File]::WriteAllText("$run/portraits","character") }
        if ($Tow) { [IO.File]::WriteAllText("$run/tow.txt",$towRoute) }
        if ($Traverse) { [IO.File]::WriteAllText("$run/traverse",$Driver) }
        if ($MotorRange) { [IO.File]::WriteAllText("$run/motor-range",$Driver) }
        [IO.File]::WriteAllText("$run/watch",'active')
        [IO.File]::WriteAllText("$run/revision.txt",$sha)
        $initial=$null
        if ($Stock) {
            Write-FieldProgress 'Observing the solo stock winch and tool UI on Emerald Lake' 37
            $launched.Host=Start-FieldGame $base $run Host
            $observation=Wait-StockRun $run $launched.Host
            $result=[ordered]@{status='OBSERVED'; revision=$sha; plugin=$mod; loopback=$false
                area=$observation.area; stock=$observation}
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
            if ($Tow) {
                Write-FieldProgress "Testing vehicle attachment with $Driver as source" 100
                $result.tow=Invoke-TowTrial $run $Driver -Baseline:$Baseline -Hand:$Hand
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
            } elseif ($Controls) {
                Write-FieldProgress "Checking the $Trial controls route with $Driver driving" 100
                $result.controls=Invoke-FieldControls $run $Driver $Trial -Portable:$Portable -Own:$Own -Standing:$Standing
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
                $result.switches=Invoke-FieldFocus $run
                $result.cursor=Test-CursorTrace -Dir $run -RequireWheel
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
            [IO.File]::WriteAllText("$run/stop","stop")
            foreach ($child in $launched.Values) {
                if (!$child.WaitForExit(45000)) { throw 'Close the remaining game window normally, then check the private run log.' }
            }
            $after=Complete-FieldTrip $run
            if ($result -and !$issue) {
                if ($checkEquipment) {
                    $operator=if ($Tow) { $result.tow.operator } elseif ($Controls) { $result.controls.walker } else { $result.rescue.operator }
                    $handRows=@(Read-HandsTrial -Dir $run -Role $operator)
                    $expectHook=$DirectUse -or $Hand -or ($Controls -and $Trial -ceq 'Full')
                    $result.hands=Measure-HandsTrial -Rows $handRows -RequireHook:$expectHook -RequireNeutral `
                        -RequireIn -RequireOut -RequireRelease -RequireMotor
                }
                $result.status=if ($Stock -and ($result.stock.issue -or !$result.stock.completeTrace)){'BLOCKED'}
                    elseif ($InvalidGround -and $Stock -and $result.stock.equipment -cne 'REFUSED'){'UNRUN'}
                    elseif ($InvalidGround -and $Rescue -and $result.rescue.portable.rejectedTerrain -cne 'PASS'){'UNRUN'}
                    elseif ($Survey -or $Stock -or ($Tow -and $Baseline)){'OBSERVED'}elseif ($Exercise -or $FocusCheck -or $Check -or $Rescue -or $scriptedControls){'PASS'}else{'CLOSED'}
                $result.savesAndMods='unchanged'
                $result.cloudCacheChanges=$after.cloudCacheChanges
                $result.screenSettingsRestored=$after.resolutionRestored
                $result.screenSettingsVerified=$after.screenSettingsVerified
                $result.steamBuild=Split-Path -Leaf $base
                $result.gameBuild=Get-FieldGameBuild -Directory $run -Roles @($launched.Keys)
                $result.seconds=[int]$started.Elapsed.TotalSeconds
                $summary=$result | ConvertTo-Json -Depth 12 -Compress
                [IO.File]::WriteAllText("$run/verdict.json",$summary)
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
