#Requires -Version 7.2
# Optional developer route. A missing condition is a skipped experiment,
# never a pass on another route. All decisions precede any control input.
. "$PSScriptRoot/SprayTrial.ps1"

function Assert-WeatherOptions($Bound,[bool]$Development) {
    $extra=@($Bound.Keys|Where-Object {$_ -cnotin 'Controls','WeatherCase','Driver','Verbose','ErrorAction'})
    if (!$Development -or $extra.Count -or !$Bound['Controls'] -or
        ($Bound.ContainsKey('Driver') -and $Bound.Driver -cne 'Host') -or
        $Bound.WeatherCase -cnotin 'Rain','Spray','Auto') {
        throw 'Use -Controls -WeatherCase Auto, Rain or Spray alone in a development checkout.'
    }
}

function Get-StockWeather($owner,$remote) {
    $read=$owner.weatherCase
    if (!$read -or !$read.native -or $read.frame -ne $owner.frame -or $remote.frame -ne $owner.frame) {return 'Missing'}
    $active=foreach ($flag in 'Rain','Snow','Sand','Dust') {
        $native=$read.native.$flag
        if ($native -isnot [bool]) {return 'Missing'}
        foreach ($render in $owner.sky,$remote.sky) {
            if ($render.$flag -isnot [bool] -or $render.$flag -ne $native) {return 'Mismatch'}
        }
        if ($native) {$flag}
    }
    if ($active) {return ($active -join '+')}
    'Dry'
}

function Get-WeatherChoice($Request,$Before,$Now) {
    $read=@()
    foreach ($role in 'Host','Guest') {
        $a=$Before[$role];$b=$Now[$role]
        if (!$a.run -or $a.run -cne $b.run -or $a.me -ne $b.me -or $a.pid -ne $b.pid -or
            $b.atMs-$a.atMs -lt 500 -or $b.tick -le $a.tick -or $b.exposure.frame -le $a.exposure.frame -or
            $a.exposure.weatherCase.choice -cne $Request -or $b.exposure.weatherCase.choice -cne $Request -or
            $a.exposure.weatherCase.selected -or $b.exposure.weatherCase.selected) {
            throw 'Stale or preselected weather reading.'
        }
        $read+=Get-StockWeather $a.exposure $a.partnerExposure
        $read+=Get-StockWeather $b.exposure $b.partnerExposure
    }
    if ($Now.Host.run -cne $Now.Guest.run -or $Now.Host.me -eq $Now.Guest.me -or
        $Now.Host.pid -eq $Now.Guest.pid) { throw 'Need independent weather witnesses.' }
    $conditions=@($read|Select-Object -Unique)
    $observed=if ($conditions.Count -eq 1) {$conditions[0]} else {'Different'}
    $route=switch -CaseSensitive ($observed) {'Dry' {'Spray'} 'Rain' {'Rain'} default {'None'}}
    $grid=$Now.Host.exposure.weatherCase.grid
    $surface=[ordered]@{}
    if ($grid -cmatch '\A[DTGMSNR?]{81}\z') {
        foreach ($item in @{D='Dirt';T='Grass';G='Gravel';M='Mud';S='Sand';N='Snow';R='Rock';'?'='Unknown'}.GetEnumerator()) {
            $surface[$item.Value]=81-$grid.Replace($item.Key,'').Length
        }
    }
    $report=[ordered]@{status='UNRUN';requested=$Request;observed=$observed;selected='None';readings=$read
        parkedGround=$surface;reason=''}
    if ($route -ceq 'None' -or ($Request -cne 'Auto' -and $Request -cne $route)) {
        $report.reason="Stock conditions [$($conditions -join ', ')] do not support $Request. Both drivers stayed parked."
    } else {$report.selected=$route}
    $report
}

function Assert-DryPalette($Pair,[string]$Walker,[string]$Driver) {
    $a=$Pair[$Walker].exposure;$b=$Pair[$Driver].partnerExposure
    if ($a.local -isnot [bool] -or !$a.local -or $b.local -isnot [bool] -or $b.local -or
        $a.player -ne $Pair[$Walker].me -or $b.player -ne $a.player -or
        $a.model.ink -ne $b.model.ink) {throw 'No same-wearer dry atlas on both clients.'}
    foreach ($w in $a,$b) {
        Assert-RiderInteger $w.model.ink 0
        Assert-RiderInteger $w.model.updates 0
        $base=Get-ExposureLayers $w.model.surface
        if ($w.Seated -isnot [bool] -or !$w.Seated -or $w.Water -ne 0 -or $base -match '[1-9]' -or
            $base -cne (Get-ExposureLayers $w.layers)) {throw 'An actor did not start clean, seated and dry.'}
    }
}

function Test-RainVisible($w) {
    !$w.eye -and $w.witness.rainSight -is [bool] -and $w.witness.rainSight -and
        $w.witness.framed -and ($w.witness.visible -band 2) -eq 2
}

# Use the same chronological, single-use frame pairing, texture hash and
# upload checks as the swim scorer. Count new accepted levels only once.
function Measure-RainWalk($Before,$Walker,$Driver,[object[]]$Mine,[object[]]$Peer) {
    Assert-DryPalette $Before $Walker $Driver
    $matches=[Collections.Generic.List[object]]::new()
    $proof=Measure-CrewExposure $Mine $Peer Roof $matches
    $base=$Before[$Walker].exposure;$other=$Before[$Driver].partnerExposure
    $shots=[ordered]@{}
    foreach ($local in $true,$false) {
        $role=if ($local) {$Walker} else {$Driver}
        $rows=if ($local) {$Mine} else {$Peer}
        $origin=$rows[0].roof.root
        $start=$Before[$role]
        foreach ($row in $rows) {
            $r=$row.roof
            $w=if ($local) {$row.exposure} else {$row.partnerExposure}
            Assert-TerrainPoint $r.root
            if ($row.run -cne $start.run -or $row.pid -ne $start.pid -or $row.me -ne $start.me -or
                $row.atMs -le $start.atMs -or $row.tick -lt $start.tick -or $r.driver -ne $Before[$Driver].me -or
                $r.home -ne $Before[$Walker].current -or $r.truck -ne $Before[$Driver].current -or
                $r.generation -ne $Before[$Driver].view.generation -or $r.attached -isnot [bool] -or $r.attached -or
                !(Test-TerrainNumber $r.speed) -or $r.speed -gt .12 -or $r.speed -lt 0 -or
                !(Test-TerrainNumber $r.stride) -or $r.stride -ge .10 -or $r.stride -lt 0 -or
                (Get-TerrainGap $r.root $origin) -gt .12 -or $w.Water -ne 0 -or $w.falling -or
                $w.hits -ne 0 -or $w.touches -ne 0 -or $w.emitted -ne 0 -or $w.witness.sprays -ne 0 -or
                $w.witness.steps -ne 0 -or ($local -and (!$r.ground -or !$w.witness.ground.detectorBound)) -or
                $row.exposure.weatherCase.selected -cne 'Rain' -or
                (Get-StockWeather $row.exposure $row.partnerExposure) -cne 'Rain') {
                throw 'Exposure needs continuous stock rain on stationary dry ground, without tyre or foot events.'
            }
            $wet=$w.layers.Coat.Wetness
            foreach ($part in 'Boots','Coat','Hands','Skin') {
                $zone=$w.layers.$part
                if ($zone.Mud -ne 0 -or $zone.Snow -ne 0 -or $zone.Sand -ne 0 -or $zone.Wetness -ne $wet) {
                    throw 'Mixed or uneven rain source.'
                }
            }
            $cue=$row.terrainPhoto
            if ($cue) {
                $side=if ($local) {'Local'} else {'Peer'}
                $stage=if ($wet -ge 210) {'Wet'} elseif ($wet -in 1..144) {'Damp'} else {'Bad'}
                if ($stage -ceq 'Bad' -or $cue.stage -cne "$side$stage" -or !$cue.requested -or
                    $cue.rider -ne $w.player -or $cue.local -ne $local -or $cue.eye -or $cue.frame -ne $w.frame -or
                    $cue.ink -ne $w.model.ink -or $cue.coatWet -ne $wet -or !(Test-RainVisible $w) -or
                    (Get-ExposureLayers $w.layers) -cne (Get-ExposureLayers $w.model.surface) -or
                    $shots.Contains($cue.stage)) {throw 'A rain picture did not match the visible wearer.'}
                $shots[$cue.stage]=$wet
            }
        }
    }
    $count=$visible=$together=$last=$delay=0
    $first=$null;$sent=$base.sent;$up=$base.model.updates;$remote=$other.model.updates;$accepted=0
    $seen=@{};$seen[$base.model.ink]=$true
    foreach ($pair in $matches) {
        $a=$pair.mine;$b=$pair.peer
        $wet=$a.layers.Coat.Wetness
        if ($wet -lt $last) {throw 'Rain level regressed.'}
        if ($wet -eq $last -or $a.sent -le $sent -or $a.model.updates -le $up -or !$b.witness.confirmed -or
            $b.witness.accepted -le $accepted -or $b.model.updates -le $remote -or $seen.ContainsKey($a.model.ink)) {continue}
        $count++;$last=$wet;$seen[$a.model.ink]=$true
        $sent=$a.sent;$up=$a.model.updates;$remote=$b.model.updates;$accepted=$b.witness.accepted
        if (!$first) {$first=$wet}
        $delay=[math]::Max([long]$delay,[math]::Abs([long]($pair.there-$pair.at)))
        if (Test-RainVisible $a) {
            $visible++
            if (Test-RainVisible $b) {$together++}
        }
    }
    if ($count -lt 5 -or $visible -lt 3 -or $first -gt 144 -or $last -lt 210 -or
        !$shots.LocalDamp -or !$shots.LocalWet -or $proof.skyReads -lt 5) {
        throw "Insufficient $Walker rain evidence. Confirmed $count, clear $visible, levels $first to $last, photos $($shots.Keys -join ', ')."
    }
    [ordered]@{status='PASS';wearer=$Walker;dry=0;firstWet=$first;lastWet=$last;uploads=$count;pairedFrames=$proof.paired
        clearLocal=$visible;clearTogether=$together;maxPairGapMs=$delay;worstDriftMm=$proof.worstDriftMm;shots=$shots}
}

function Test-WeatherParked($pair) {
    (Test-FieldParked $pair) -and (Test-ControlMount $pair.Host Driving $true) -and
        (Test-ControlMount $pair.Guest Driving $true)
}

function Read-RainTrack($Dir,$Role,$After,$Until) {
    $file=Get-Item -LiteralPath "$Dir/$Role.motion.ndjson"
    if ($file.Length -gt 32MB) {throw 'Oversized rain capture.'}
    foreach ($line in [IO.File]::ReadLines($file.FullName)) {
        $row=$line|ConvertFrom-Json -AsHashtable -Depth 16
        if ($row.atMs -gt $After -and $row.atMs -le $Until) {$row}
    }
}

function Assert-RainImage($Dir,$Role,$Stage) {
    $file=Get-Item -LiteralPath "$Dir/$Role.terrain.$Stage.png"
    if ($file.Length -lt 1024 -or $file.Length -gt 32MB) {throw "Unexpected $Role $Stage PNG length."}
    $s=$file.OpenRead()
    try {
        $header=[byte[]]::new(16)
        if ($s.Read($header,0,16) -ne 16 -or
            [Convert]::ToHexString($header) -cne '89504E470D0A1A0A0000000D49484452') {throw 'No PNG header.'}
        $s.Position=$s.Length-12
        if ($s.Read($header,0,12) -ne 12 -or
            [Convert]::ToHexString($header,0,12) -cne '0000000049454E44AE426082') {throw 'Incomplete rain PNG.'}
    } finally {$s.Dispose()}
}

function Invoke-PairedRain($Dir,$Start) {
    foreach ($role in 'Host','Guest') {
        if ([IO.File]::Exists("$Dir/$role.motion.ndjson") -or [IO.File]::Exists("$Dir/$role.track") -or
            (Get-ChildItem -LiteralPath $Dir -Filter "$role.terrain.*.png" -File)) {
            throw 'Refuse to mix rain captures.'
        }
    }
    $report=[ordered]@{status='UNRUN';actors=@();visibleTogether=0;imageReview='UNRUN'}
    foreach ($walker in 'Guest','Host') {
        $driver=if ($walker -ceq 'Guest') {'Host'} else {'Guest'}
        $before=Wait-FieldFact $Dir "two parked drivers before $walker rain walk" {param($s)
            (Test-WeatherParked $s) -and $s.Host.exposure.weatherCase.selected -ceq 'Rain' -and
                $s.Guest.exposure.weatherCase.selected -ceq 'Rain'
        }
        Assert-DryPalette $before $walker $driver
        foreach ($role in 'Host','Guest') {
            if ((Get-StockWeather $before[$role].exposure $before[$role].partnerExposure) -cne 'Rain') {
                throw 'Stock rain ended before the stationary comparison.'
            }
        }
        Save-RescueCheckpoint $Dir "rain-$walker-dry" $before
        Send-FieldAction $Dir $driver view
        $null=Wait-FieldFact $Dir 'parked exterior observer' {param($s)
            (Test-FieldParked $s) -and (Test-ControlMount $s[$driver] Driving $false)
        }
        $entered=Invoke-ControlExit $Dir $walker
        $opened=@()
        try {
            foreach ($role in 'Guest','Host') {
                $path="$Dir/$role.track"
                [IO.File]::Open($path,'CreateNew','Write').Dispose()
                $opened+=$path
            }
            Send-FieldAction $Dir $walker view
            $wet=Wait-FieldFact $Dir "$walker standing still under stock rain" {param($s)
                (Test-FieldParked $s) -and (Test-ControlWalker $s $walker $false) -and
                    (Test-ControlMount $s[$driver] Driving $false) -and
                    $s[$walker].exposure.model.surface.Coat.Wetness -ge 240 -and
                    $s[$driver].partnerExposure.model.surface.Coat.Wetness -ge 240 -and
                    $s[$driver].partnerExposure.witness.confirmed
            } 10
            Save-RescueCheckpoint $Dir "rain-$walker-wet" $wet
            Start-Sleep -Milliseconds 300
        } finally {
            foreach ($path in $opened) {[IO.File]::Delete($path)}
        }
        Send-FieldAction $Dir $walker view
        $null=Wait-FieldFact $Dir 'restored first person' {param($s)
            (Test-FieldParked $s) -and (Test-ControlWalker $s $walker)
        }
        Reset-ControlDriver $Dir $walker $before[$walker].current
        Send-FieldAction $Dir $driver view
        $rest=Wait-FieldFact $Dir 'original parked hoods' {param($s) Test-WeatherParked $s}
        foreach ($role in 'Host','Guest') {
            if ($rest[$role].me -ne $Start[$role].me -or $rest[$role].current -ne $Start[$role].current -or
                $rest[$role].view.generation -ne $Start[$role].view.generation -or
                !(Test-FieldStill $Start $rest $Start[$role].me)) {throw 'Original truck moved or changed.'}
        }
        $mine=@(Read-RainTrack $Dir $walker $entered[$walker].atMs $wet[$walker].atMs)
        $peer=@(Read-RainTrack $Dir $driver $entered[$driver].atMs $wet[$driver].atMs)
        $proof=Measure-RainWalk $before $walker $driver $mine $peer
        foreach ($stage in $proof.shots.Keys) {
            $lens=if ($stage.StartsWith('Local')) {$walker} else {$driver}
            Assert-RainImage $Dir $lens $stage
        }
        if ($proof.clearTogether -ge 2 -and $proof.shots.PeerWet) {$report.visibleTogether++}
        $report.actors+=$proof
    }
    if (!$report.visibleTogether) {throw 'Neither wet wearer was clearly observed from the parked partner.'}
    $report.status='PASS'
    $report
}

function Invoke-WeatherCase([string]$Dir,[ValidateSet('Rain','Spray','Auto')][string]$Request) {
    $ErrorActionPreference='Stop'
    if ([IO.File]::ReadAllText("$Dir/weather-case") -cne $Request -or
        [IO.File]::ReadAllText("$Dir/mode.txt") -cne 'Controls' -or
        [IO.File]::ReadAllText("$Dir/terrain") -cne 'Roof' -or
        [IO.File]::ReadAllText("$Dir/exposure") -cne 'observe' -or
        ![IO.File]::Exists("$Dir/live") -or ![IO.File]::Exists("$Dir/watch") -or
        @('stop','spray','rain','load','bank-load','impact','bank-stop').Where({[IO.File]::Exists("$Dir/$_")}).Count) {
        throw 'Requires the standalone paired weather diagnostic.'
    }
    $base=Wait-FieldFact $Dir 'two weather detectors and parked hoods' {param($s)
        (Test-WeatherParked $s) -and $s.Host.exposure.weatherCase -and $s.Guest.exposure.weatherCase
    }
    [IO.File]::WriteAllText("$Dir/weather-scan",'parked')
    $now=Wait-FieldFact $Dir 'a second independent parked weather sample' {param($s)
        (Test-WeatherParked $s) -and $s.Host.atMs-$base.Host.atMs -ge 500 -and
            $s.Guest.atMs-$base.Guest.atMs -ge 500 -and
            ($s.Host.exposure.weatherCase.grid -or $s.Host.atMs-$base.Host.atMs -ge 4000)
    }
    Save-RescueCheckpoint $Dir 'weather-parked' $now
    $report=Get-WeatherChoice $Request $base $now
    try {
        if ($report.selected -ceq 'Rain') {
            [IO.File]::WriteAllText("$Dir/rain",'paired')
            $report.rain=Invoke-PairedRain $Dir $now
            if ($report.rain.status -cne 'PASS') {throw 'Incomplete wetting comparison.'}
        } elseif ($report.selected -ceq 'Spray') {
            [IO.File]::WriteAllText("$Dir/spray",'Host')
            $ready=Wait-FieldFact $Dir 'actual parked survey and two spray markers' {param($s)
                (Test-WeatherParked $s) -and $s.Host.sprayLane -and
                    $s.Host.exposure.weatherCase.selected -ceq 'Spray' -and $s.Guest.exposure.weatherCase.selected -ceq 'Spray'
            }
            if (!(Test-SprayLane $ready.Host.sprayLane $false)) {
                $lane=$ready.Host.sprayLane
                $report.reason="No safe approach from $($lane.rear), $($lane.survey), loose $($lane.loose)/35. No drive."
                return $report
            }
            $report.spray=Invoke-CrewTerrainTrial $Dir Host Roof -Spray
            if ($report.spray.status -cne 'PASS' -or $report.spray.trial -cne 'Spray' -or
                $report.spray.movement.status -cne 'PASS') {throw 'No paired spray result.'}
        } else {return $report}
        $report.status='PASS'
        $report
    } catch {
        Save-RescueCheckpoint $Dir 'weather-error' @{attempt=$report;pair=(Get-FieldPair $Dir)}
        throw
    }
}
