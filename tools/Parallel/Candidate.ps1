#Requires -Version 7.2
# Compare a validated release archive with the fresh, independent lab result.
function Assert-CrewTrial($Trial,[int]$Count) {
    Set-StrictMode -Version Latest
    if ($Trial.Status -cne 'PASS' -or $Trial.Problem -or $Trial.Missing.Count -or $Trial.Failed.Count -or
        $Trial.Events -ne $Count -or $Trial.Passed.Count -ne $Count -or
        @($Trial.Passed | Sort-Object -Unique).Count -ne $Count) { throw 'Incomplete lab checks.' }
}

# Accept only the complete exercise on the same production binary. An initial
# connection, focus-only check or saved comparison earns no route credit.
function Assert-CrewPair($Field,$Revision,$FixtureHash) {
    Set-StrictMode -Version Latest
    if ($Field.status -cne 'PASS' -or $Field.revision -cne $Revision -or $Field.plugin -ine $FixtureHash -or
        $Field.area -cne 'R1A1_Valley' -or $Field.dynamicBodies -ne 2 -or $Field.savesAndMods -cne 'unchanged' -or
        $Field.cloudCacheChanges -ne 0 -or
        ($Field.screenSettingsRestored -isnot [int] -and $Field.screenSettingsRestored -isnot [long]) -or
        $Field.screenSettingsRestored -lt 0 -or $Field.screenSettingsVerified -isnot [bool] -or
        !$Field.screenSettingsVerified) { throw 'Field run or cleanup mismatch.' }
    foreach ($flag in $Field.loopback,$Field.crew,$Field.input) {
        if ($flag -isnot [bool] -or !$flag) { throw 'Missing field connection.' }
    }
}

# One session only. Count distinct visual contacts and require motion of the
# native cable while those same buttons were held. No credit for a UI hint.
function Assert-CrewEquipment($Hands,[bool]$PhysicalHook) {
    Set-StrictMode -Version Latest
    foreach ($key in 'samples','hook','drawing','neutral','pressedIn','pressedOut','release','squeezes','stowed',
            'reeling','payingOut','stalled') {
        $n=$Hands.$key
        if (($n -isnot [int] -and $n -isnot [long]) -or $n -lt 0 -or $n -gt $Hands.samples) {
            throw "Invalid equipment count for $key."
        }
    }
    foreach ($key in 'peakSagM','peakRiseMm','maxRigMm','maxContactMm','maxPinMm') {
        $n=$Hands.$key
        if ($n -isnot [ValueType] -or $n -is [bool] -or ![double]::IsFinite($n) -or $n -lt 0) {
            throw "Invalid equipment measure for $key."
        }
    }
    if (($PhysicalHook -and !$Hands.hook) -or !$Hands.neutral -or !$Hands.release -or $Hands.squeezes -ne $Hands.release -or !$Hands.stowed -or
        !$Hands.reeling -or !$Hands.payingOut -or $Hands.reeling -gt $Hands.pressedIn -or
        $Hands.payingOut -gt $Hands.pressedOut -or $Hands.peakSagM -gt 1.2 -or $Hands.peakRiseMm -gt 2 -or
        $Hands.maxRigMm -gt 5 -or $Hands.maxContactMm -gt 5 -or $Hands.maxPinMm -gt 5) {
        throw 'Incomplete hand, remote, switch or cable proof.'
    }
}

function Assert-CrewFieldResult($Field,$Revision,$FixtureHash) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $route=$Field.route
    foreach ($flag in $route.directBoarding,
             $route.passengerCannotDrive,$route.hookPickupCancel,$route.returnHome) {
        if ($flag -isnot [bool] -or !$flag) { throw 'Missing field checkpoint.' }
    }
    if ($route.status -cne 'PASS' -or $route.area -cne $Field.area -or $route.dynamicBodies -ne 2 -or
        $route.online -cne 'UNRUN' -or $route.loadedWinch -cne 'UNRUN' -or
        $route.walkM -lt 1 -or $route.maxGapM -gt 1.5 -or $route.maxGapM -lt 0) { throw 'Incomplete field route.' }
    foreach ($drive in $route.rideM,$route.guestDriveM) {
        foreach ($value in $drive.Host,$drive.Guest) {
            if ($value -isnot [ValueType] -or $value -is [bool] -or ![double]::IsFinite($value) -or
                $value -lt 2) { throw 'Missing corroborated vehicle motion.' }
        }
    }
}

function Get-CrewCandidateResult($Revision,$Build,$Lab,$FixtureHash,[switch]$Duo) {
    Set-StrictMode -Version Latest
    if ($Revision -cnotmatch '\A[0-9a-f]{40}\z' -or $Build.sourceRevision -cne $Revision) {
        throw 'Release revision changed.'
    }
    if ($Build.pluginSHA256 -isnot [string] -or $Build.pluginSHA256 -notmatch '\A[0-9a-f]{64}\z' -or
        $Lab.files.'HillCrew.dll' -isnot [string] -or
        $Build.pluginSHA256 -ine $FixtureHash -or $Lab.files.'HillCrew.dll' -ine $FixtureHash) {
        throw 'Release and lab plugin hashes differ.'
    }
    $players = if ($Duo) { 2 } else { 1 }
    $reportCount = if ($Duo) { 5 } else { 2 }
    if ($Build.offlineAssertions -le 0 -or $Lab.state -cne 'PASS' -or $Lab.reason -cne 'complete' -or $Lab.evidence.Count -ne $reportCount -or
        $Lab.build -cne $Build.targetSteamBuild -or $Lab.signedIn -cne 'UNRUN' -or $Lab.twoPC -cne 'UNRUN') {
        throw 'Incomplete cached lab result.'
    }
    $expected = [ordered]@{Boot=3; Engine=34}
    foreach ($player in 1..$players) {
        foreach ($suite in $expected.Keys) {
            $reports = @($Lab.evidence | Where-Object {
                $_.Suite -ceq $suite -and (!$Duo -or $_.Player -eq $player)
            })
            if ($reports.Count -ne 1 -or $reports[0].Status -cne 'PASS' -or $reports[0].Problem -or
                $reports[0].Trials.Count -ne 1) { throw "Missing or incomplete $suite report." }
            Assert-CrewTrial $reports[0].Trials[0] $expected[$suite]
        }
    }
    $result=[ordered]@{
        status='PASS'; revision=$Revision; pluginSHA256=$Build.pluginSHA256
        offline=$Build.offlineAssertions; players=$players; boot=3*$players; engine=34*$players
        duo='UNRUN'; signedIn='UNRUN'; twoPC='UNRUN'; online='UNRUN'; stockCable='UNRUN'
    }
    if ($Duo) {
        $pairs=@($Lab.evidence | Where-Object Suite -ceq 'Duo')
        if ($pairs.Count -ne 1 -or $Lab.suite -cne 'Duo' -or $Lab.players -ne 2 -or
            $Lab.online -cne 'UNRUN' -or $Lab.stockCable -cne 'UNRUN' -or
            $Lab.files.'HillCrew.DuoTests.dll' -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Missing both local players.' }
        $pair=$pairs[0]
        if ($pair.Status -cne 'PASS' -or $pair.Problem -or $pair.Trials.Count -ne 2 -or
            $pair.Trials[0].Role -cne 'host' -or $pair.Trials[1].Role -cne 'guest' -or
            $pair.PluginSHA256 -ine $FixtureHash -or $pair.Steps -ne 980 -or $pair.Poses -lt 2 -or
            $pair.Packets -le $pair.Poses -or $pair.Dropped -lt 2) { throw 'Incomplete two-player trip.' }
        . (Join-Path $PSScriptRoot '../../live/Duo/Evidence.ps1')
        foreach ($trial in $pair.Trials) {
            Assert-CrewTrial $trial $duoChecks.Count
            if (Compare-Object @($duoChecks.Keys) @($trial.Passed) -CaseSensitive) { throw 'Missing Duo checkpoint.' }
        }
        $result.duo='PASS'
        $result.duoChecks=2*$duoChecks.Count
        $result.steps=$pair.Steps
        $result.packets=$pair.Packets
        $result.poses=$pair.Poses
        $result.dropped=$pair.Dropped
    }
    return [pscustomobject]$result
}

# Validate physical outcomes even if a summarized run claims PASS. Hardware IDs
# and private traces stay on the field machine. Only the short metrics leave it.
function Assert-CrewRescueResult($Field,$Revision,$FixtureHash,
        [ValidateSet('Host','Guest')][string]$Driver,[ValidateSet('Drive','Anchor')][string]$Until,[switch]$DirectUse) {
    Set-StrictMode -Version Latest
    Assert-CrewPair $Field $Revision $FixtureHash
    $r = $Field.rescue
    $walker = if ($Driver -eq 'Host') { 'Guest' } else { 'Host' }
    if ($Driver -cne $r.driver -or $walker -cne $r.operator -or 'UNRUN' -cne $r.online) { throw 'Wrong crew.' }
    $ids=@($r.truck,$r.cable,$r.socket)
    if ($Until -ceq 'Anchor') { $ids+=@($r.portable.owner,$r.portable.item,$r.portable.anchor) }
    foreach ($id in $ids) {
        if (($id -isnot [int] -and $id -isnot [long]) -or $id -lt 1) { throw 'Missing physical attachment ID.' }
    }
    $hasOffer=if ($r -is [Collections.IDictionary]) { $r.Contains('directUse') }
        else { $null -ne $r.PSObject.Properties['directUse'] }
    if ($hasOffer -ne [bool]$DirectUse) { throw 'Unexpected or missing aimed carry evidence.' }
    if ($DirectUse) {
        Assert-CrewEquipment $Field.hands $true
        $take=$r.directUse.pickup
        $clip=$r.directUse.clip
        foreach ($a in $take,$clip) {
            if ($a.textured -isnot [bool] -or !$a.textured) {
                throw 'Missing a painted circle at pickup or clip.'
            }
            foreach ($value in $a.owner,$a.truck,$a.generation,$a.socket,$a.objectId,$a.firstTick,$a.lastTick) {
                if (($value -isnot [int] -and $value -isnot [long]) -or $value -lt 0) {
                    throw 'Missing or invalid aimed carry identity or tick.'
                }
            }
            if ($a.aimError -isnot [ValueType] -or $a.aimError -is [bool] -or
                ![double]::IsFinite($a.aimError) -or $a.aimError -lt 0) { throw 'Invalid aim measurement.' }
            if ($a.owner -lt 1 -or $a.owner -ne [int]$a.owner -or $a.truck -ne $r.truck -or $a.socket -ne $r.socket -or $a.generation -lt 1 -or
                $a.lastTick -le $a.firstTick -or $a.aimError -gt .5 -or
                $a.picture -cnotmatch ("^"+$walker+'\.view\.[0-9a-f]{32}\.png$') -or
                $a.trace -cne ($a.picture -creplace '\.png$','.ndjson')) {
                throw 'Aimed carry does not match the recorded truck, socket or walker.'
            }
        }
        $label="(?:P$([int]$take.owner)|Truck $([int]$take.truck))"
        if ($Until -ceq 'Anchor') {
            $placed=$r.portable
            if (($placed.sequence -isnot [int] -and $placed.sequence -isnot [long]) -or
                $placed.sequence -lt 1) { throw 'Missing accepted clip sequence.' }
            if ($placed.owner -eq $take.owner -or $placed.anchor -eq $r.truck -or
                'cancelled' -cne $placed.preview -or 'PASS' -cne $placed.reuse -or
                'Portable' -cne $clip.type -or $clip.objectId -ne $placed.anchor -or
                $clip.prompt -cnotmatch '^E +clip ground anchor$') {
                throw 'The aimed anchor must match the peer placement and the single charge.'
            }
            foreach ($v in $clip.end.x,$clip.end.y,$clip.end.z) {
                if ($v -isnot [ValueType] -or $v -is [bool] -or ![double]::IsFinite($v)) {
                    throw 'Missing portable eyelet position.'
                }
            }
            $expected='Portable'
        } else {
            if ($clip.type -cne 'Tree' -or $clip.objectId -ne 0 -or $clip.prompt -cnotmatch '^E +clip (tree|stump)$') {
                throw 'Expected an aimed tree or stump.'
            }
            $expected=if ($clip.prompt -cmatch 'stump$') { 'Stump' } else { 'Standing' }
        }
        if ($expected -cne $clip.point -or $clip.handM -isnot [ValueType] -or $clip.handM -is [bool] -or
            ![double]::IsFinite($clip.handM) -or $clip.handM -lt 0 -or $clip.handM -gt 1.5) {
            throw 'Missing in-reach evidence for the exact target.'
        }
        if ($take.owner -ne $clip.owner -or $take.step -cne 'Pickup' -or $take.kind -cne 'TakeHook' -or $take.type -cne 'None' -or
            $take.prompt -cnotmatch "^E +take $label hook $([int]$r.socket)$" -or $clip.step -cne 'Clip' -or
            $clip.kind -cne 'Clip' -or $take.objectId -ne 0 -or
            $take.picture -ceq $clip.picture -or $take.generation -ne $clip.generation -or $take.lastTick -ge $clip.firstTick) {
            throw 'Missing ordered E pickup and clip.'
        }
    }
    $load = $r.loadedWinch
    $pull = $load.reel
    $pay = $load.payout
    $metrics = @($load.controlDriftM, $pull.peakTension, $pull.towardAnchorM, $load.releaseSamples.Host, $load.releaseSamples.Guest)
    if ($load.releaseSamples.Host -lt 5 -or $load.releaseSamples.Guest -lt 5) {
        throw 'Missing sustained physical release in both games.'
    }
    foreach ($stroke in $pull,$pay) {
        $metrics += @($stroke.activeSamples, $stroke.operation, $stroke.fromM, $stroke.toM,
            $stroke.heldMs, $stroke.transitMs, $stroke.driverSettleMs, $stroke.settleMs, $stroke.settleTicks)
        if ($stroke.heldMs -lt 250 -or $stroke.transitMs -gt 800 -or $stroke.driverSettleMs -gt 400 -or
            ($Driver -eq 'Host' -and ($stroke.transitMs -ne 0 -or $stroke.driverSettleMs -ne $stroke.settleMs)) -or
            $stroke.settleMs -gt 400+$stroke.transitMs -or $stroke.settleTicks -gt 25+[math]::Ceiling($stroke.transitMs/20)) {
            throw 'Missing stable neutral or late motor stop.'
        }
        if ($stroke.activeSamples -lt 2 -or $stroke.operation -lt 1 -or $stroke.fromM -le 0 -or $stroke.toM -le 0) {
            throw 'Missing active stroke or cable length.'
        }
    }
    if ($Until -eq 'Drive') {
        $ride = $r.passengerDrive
        $metrics += @($ride.rideM.Host, $ride.rideM.Guest, $ride.maxGapM)
        if ($r.tree -cne 'PASS' -or $ride.returned -isnot [bool] -or !$ride.returned -or
            $ride.rideM.Host -lt 2 -or $ride.rideM.Guest -lt 2 -or $ride.maxGapM -gt 1.5) {
            throw 'Passenger drive or tree evidence missing.'
        }
    } else {
        $p = $r.portable
        if ('UNRUN' -cne $r.tree -or 'UNRUN' -cne $r.passengerDrive -or 'PASS' -cne $p.cancel -or
            'PASS' -cne $p.place -or 'PASS' -cne $p.clip -or 'unavailable' -cne $p.repeat) { throw 'Portable placement or reuse missing.' }
    }
    foreach ($number in $metrics) {
        if ($number -isnot [ValueType] -or $number -is [bool] -or ![double]::IsFinite($number) -or $number -lt 0) {
            throw 'Invalid recovery measurement.'
        }
    }
    if ($load.detached -isnot [bool] -or !$load.detached -or $load.controlDriftM -gt .05 -or
        $pull.direction -cne 'Pulling' -or $pay.direction -cne 'Extending' -or $pull.operation -eq $pay.operation -or
        $pull.peakTension -le 0 -or $pull.towardAnchorM -lt [math]::Max(.1,$load.controlDriftM+.05) -or
        $pull.fromM-$pull.toM -lt .02 -or $pay.toM-$pay.fromM -lt .02 -or
        [math]::Abs($pull.toM-$pay.fromM) -gt .05) { throw 'Unconfirmed loaded recovery.' }
}
