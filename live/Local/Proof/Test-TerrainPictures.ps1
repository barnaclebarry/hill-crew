#Requires -Version 7.2
# The real selector with an in-memory frame sink. No Unity, key or screenshot calls.
$ErrorActionPreference='Stop'
if (!('HillCrew.Local.TerrainPictures' -as [type])) { Add-Type -LiteralPath "$PSScriptRoot/TerrainPictures.cs" }
. "$PSScriptRoot/ExposureTrial.ps1"
$case=Join-Path ([IO.Path]::GetTempPath()) ('crew-looks-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($case)
$count=0
function Check([bool]$ok,$why) {
    if (!$ok) {throw "Terrain camera fixture failed for $why."}
    $script:count++
}
function Mark($name,$value) {[IO.File]::WriteAllText("$case/$name",$value)}
function Test-TerrainNumber($number) { [double]::IsFinite($number) }
function Test-FieldParked($pair) { $true }
function Test-ControlWalker($pair,$role,$eye=$true) { $role -ceq $rider -and $eye -eq $sim.eye }
function Invoke-ViewAim($Run,$Role,$World) {
    Check ($Run -ceq $case -and $Role -ceq $rider -and $World.Count -eq 3 -and $sim.eye) 'camera bearing'
    if ($sim.world) {Check (($sim.world -join ',') -ceq ($World -join ',')) 'same aim after returning'}
    $sim.world=$World
}
function Send-FieldAction($Dir,$Role,$action) {
    Check ($Dir -ceq $case -and $Role -ceq $rider -and $action -ceq 'view') 'only B on foot'
    $sim.eye=!$sim.eye; $sim.toggles++
}
function Wait-FieldFact($Dir,$label,$test) {
    $sim.tick++
    $pair=@{}
    $pair[$driverName]=@{mode='Driving'}
    $pair[$rider]=@{tick=$sim.tick;motion=@{x=1;y=2;z=3};swim=@{state='Dry'}
        atMs=[long]::MaxValue;terrainPhoto=$null}
    Check (& $test $pair) $label
    $pair
}
function Save-RescueCheckpoint($Dir,$tag,$pair) {Check ($sim.eye -and $tag -cin 'exposure-Before','exposure-After') 'restored'}
try {
    $binding=Get-Content "$PSScriptRoot/../FieldCheck.cs" -Raw
    Check ($binding -cmatch '"view" when controls => "bKey"' -and $binding -cnotmatch '"view"[^\n]*"vKey"') 'physical binding'
    Mark watch ''; Mark live ''; Mark mode.txt Controls; Mark terrain Swim; Mark exposure observe
    foreach ($rider in 'Host','Guest') {
        $driverName=if ($rider -ceq 'Host') {'Guest'} else {'Host'}
        $sim=@{tick=1;eye=$true;toggles=0}
        foreach ($label in 'Before','After') { $null=Show-ExposureWear $case $rider $driverName $label 135 }
        Check ($sim.toggles -eq 4 -and $sim.eye) 'two exterior comparisons with missing optional PNGs'
    }
    $files=[Collections.Generic.List[string]]::new()
    $save=[Action[string]]{param($path) $files.Add([IO.Path]::GetFileName($path))}
    $book=[HillCrew.Local.TerrainPictures]::new("$case/Guest.view",'Swim',$false,$true)
    $f=[HillCrew.Local.TerrainPictures+Frame]::new()
    $f.Framed=$f.Local=$true; $f.Water='Dry'
    Check (!$book.Observe($f,1,$save)) 'camera settling'
    Check ($book.Observe($f,280,$save) -ceq 'Before') 'before'
    $f.Tracking=$true; Mark Guest.track ''
    $f.Water='Wading';$f.Immersion=.8;$f.Eye=$true
    Check ($book.Observe($f,500,$save) -ceq 'Wading') 'wading'
    $f.Water='Swimming';$f.FloatWeight=.99;$f.Moving=$true
    Check (!$book.Observe($f,620,$save)) 'insufficient wetness'
    $f.CoatWet=223
    Check ($book.Observe($f,630,$save) -ceq 'Stroke') 'wet strokes'
    $f.Moving=$false; $f.Treading=$true
    Check (!$book.Observe($f,670,$save)) 'capture throttle'
    Check ($book.Observe($f,800,$save) -ceq 'Surface') 'first person waterline'
    $f.Eye=$false
    Check ($book.Observe($f,980,$save) -ceq 'Treading') 'external waterline'
    Check (!$book.Observe($f,2000,$save)) 'no repeat'
    $f.Tracking=$false; $f.Water='Dry'
    [IO.File]::Delete("$case/Guest.track")
    Check (!$book.Observe($f,2300,$save)) 'camera settling again'
    Check ($book.Observe($f,2600,$save) -ceq 'After') 'after'
    Check ($files.Count -eq 6 -and $files[5] -ceq 'Guest.terrain.After.png') 'six local views'
    Mark terrain Roof; Mark impact brake; Mark load observe; Mark Host.track ''
    $probe=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$true,$true)
    $f=[HillCrew.Local.TerrainPictures+Frame]::new()
    $f.Water='Dry'; $f.Tracking=$f.Framed=$true
    Check ($probe.Observe($f,100,$save) -ceq 'Deck') 'deck'
    $f.BootDeposit=120
    Check ($probe.Observe($f,302,$save) -ceq 'Deposit') 'actual change'
    $flight=[HillCrew.Local.TerrainPictures+Flight]::new(50,2,1,3,$true,$false,0)
    Check (!$f.Match($flight,51,2,1,1,0)) 'previous render cannot time a new shot'
    Check (!$f.Match($flight,50,3,1,1,0)) 'wrong rider'
    Check (!$f.Match($flight,50,2,2,1,0)) 'wrong flight'
    Check (!$f.Match($flight,50,2,1,1,1)) 'stale pose after recovery'
    Check ($f.Match($flight,50,2,1,1,0)) 'same frame physical flight'
    $f.Framed=$false
    Check (!$probe.Observe($f,500,$save)) 'off screen'
    $f.Framed=$true
    $f.HipAboveRelease=.49
    Check (!$probe.Observe($f,501,$save)) 'projected falling rider hidden by a rock'
    $f.Sight=$true
    $f.HipAboveRelease=.88
    Check (!$probe.Observe($f,501,$save)) 'still upright above the roof'
    $f.HipAboveRelease=[float]::NaN
    Check (!$probe.Observe($f,501,$save)) 'unknown release height'
    $f.HipAboveRelease=.49
    Check ($probe.Observe($f,502,$save) -ceq 'Flight') 'body release'
    $contact=[HillCrew.Local.TerrainPictures+Flight]::new(55,2,1,9,$true,$true,0)
    Check ($f.Match($contact,55,2,1,1,0)) 'same flight, supported'
    $f.HipAboveRelease=.70
    Check (!$probe.Observe($f,830,$save)) 'early roof support'
    $f.HipAboveRelease=-1.17
    $f.Sight=$false
    Check (!$probe.Observe($f,840,$save)) 'contact hidden behind the truck'
    $f.Sight=$true
    Check ($probe.Observe($f,850,$save) -ceq 'Contact') 'body support below the old deck'
    $rising=[HillCrew.Local.TerrainPictures+Flight]::new(80,2,0,0,$false,$false,.52)
    Check (!$f.Match($rising,80,2,1,1,0)) 'a standing frame cannot fill a missing fall'
    Check ($f.Match($rising,80,2,1,1,1)) 'same recovery'
    $f.Sight=$false
    Check (!$probe.Observe($f,1150,$save)) 'projected recovery behind the bank'
    $f.Sight=$true
    Check ($probe.Observe($f,1160,$save) -ceq 'Rising') 'half rise'
    $f.Rise=0
    Check ($probe.Observe($f,1490,$save) -ceq 'Recovered') 'stance'
    Check ($files.Count -eq 12 -and $files[11] -ceq 'Host.terrain.Recovered.png') 'six peer views'
    $blocked=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$true,$true)
    foreach ($marker in 'load','impact','exposure','terrain','mode.txt','stop','Host.stop','Host.terrain.Recovered.png') {
        $old=if (Test-Path -LiteralPath "$case/$marker"){ [IO.File]::ReadAllText("$case/$marker") }
        Mark $marker wrong
        Check (!$blocked.Observe($f,1700,$save)) "invalid $marker"
        if ($old) { Mark $marker $old } else { [IO.File]::Delete("$case/$marker") }
    }
    [IO.File]::SetLastWriteTimeUtc("$case/watch",[DateTime]::UtcNow.AddMinutes(-2))
    $stale=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$true,$true)
    Check (!$stale.Observe($f,2400,$save)) 'expired supervision'
    Mark watch ''
    Check (!$stale.Observe($f,2410,[Action[string]]{throw 'no disk'})) 'capture failure is nonfatal'
    Check (!$stale.Observe($f,2900,$save) -and $files.Count -eq 12) 'no retries'
    $f=[HillCrew.Local.TerrainPictures+Frame]::new()
    $f.Water='Dry'; $f.Tracking=$f.Framed=$f.Spray=$f.Sight=$true
    $drive=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$false,$true)
    Check (!$drive.Observe($f,100,$save)) 'explicit spray marker'
    Mark spray Host
    Check ($drive.Observe($f,200,$save) -ceq 'BeforeDrive') 'clear before driving'
    $f.Driving=$true
    Check (!$drive.Observe($f,500,$save)) 'no capture while driving'
    $f.Stopped=$true; $f.Sight=$false
    Check (!$drive.Observe($f,2300,$save)) 'blocked by truck'
    $f.Sight=$true
    Check ($drive.Observe($f,2500,$save) -ceq 'AfterDrive') 'at rest only'
    Check (!$drive.Observe($f,2900,$save)) 'one comparison only'
    foreach ($key in 'spray','impact','exposure') { [IO.File]::Delete("$case/$key") }
    [IO.File]::Delete("$case/load")
    Mark exposure observe
    Mark weather-case Auto
    $f=[HillCrew.Local.TerrainPictures+Frame]@{
        Water='Dry';Tracking=$true;Framed=$true;Sight=$true;Rain=$true;CoatWet=67;Local=$true
    }
    $probe=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$false,$true)
    Check (!$probe.Observe($f,100,$save)) 'no weather capture without selection'
    Mark rain paired
    Mark spray Host
    Check (!$probe.Observe($f,100,$save)) 'not a spray'
    [IO.File]::Delete("$case/spray")
    foreach ($key in 'Framed','Sight','Tracking','Eye','Spray') {
        $f.$key=!$f.$key
        Check (!$probe.Observe($f,100,$save)) "no weather cue on invalid $key"
        $f.$key=!$f.$key
    }
    Check ($probe.Observe($f,200,$save) -ceq 'LocalDamp') 'local damp coat'
    $f.CoatWet=179
    Check (!$probe.Observe($f,500,$save)) 'hold until dark coat'
    $f.CoatWet=215
    Check ($probe.Observe($f,600,$save) -ceq 'LocalWet') 'local wet coat'
    $f.Local=$false
    Check ($probe.Observe($f,900,$save) -ceq 'PeerWet') 'partner wet coat'
    $f.CoatWet=45
    Check ($probe.Observe($f,1100,$save) -ceq 'PeerDamp') 'partner damp coat'
    foreach ($key in 'exposure','rain','weather-case') {[IO.File]::Delete("$case/$key")}
    $f=[HillCrew.Local.TerrainPictures+Frame]@{
        Water='Dry';Tracking=$true;Framed=$true;Stopped=$true;Supported=$true;Sight=$true;Bank='Uphill'
    }
    $probe=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$false,$false)
    Check (!$probe.Observe($f,3000,$save)) 'no unsolicited bank image'
    Mark bank-load Uphill
    Mark load disabled
    Check (!$probe.Observe($f,3000,$save)) 'no bank without measured load'
    Mark load observe
    Mark Guest.track ''
    $guest=[HillCrew.Local.TerrainPictures]::new("$case/Guest.view",'Roof',$false,$false)
    Check (!$guest.Observe($f,3000,$save)) 'driver camera only'
    foreach ($key in 'spray','impact','exposure','bank-stop','Host.stop','Host.terrain.BankUphill.png') {
        Mark $key invalid
        Check (!$probe.Observe($f,3000,$save)) "no bank with $key"
        [IO.File]::Delete("$case/$key")
    }
    foreach ($key in 'Local','Framed','Stopped','Supported','Tracking','Sight','Eye') {
        $f.$key=!$f.$key
        Check (!$probe.Observe($f,3000,$save)) "no bank with invalid $key"
        $f.$key=!$f.$key
    }
    $f.Bank='Downhill'
    Check (!$probe.Observe($f,3000,$save)) 'mismatched bank case'
    Mark bank-load Empty
    $f.Bank='Empty'
    Check (!$probe.Observe($f,3000,$save)) 'empty baseline'
    foreach ($stance in 'Uphill','Downhill','Center') {
        Mark bank-load $stance
        $f.Bank=$stance
        $probe=[HillCrew.Local.TerrainPictures]::new("$case/Host.view",'Roof',$false,$false)
        Check ($probe.Observe($f,3000,$save) -ceq "Bank$stance" -and
            $files[-1] -ceq "Host.terrain.Bank$stance.png") "one stable $stance exterior"
        Check (!$probe.Observe($f,3400,$save)) 'no repeats'
    }
    Write-Output "PASS $count private weather and impact camera checks (synthetic)"
} finally {
    foreach ($name in 'weather-case','rain','watch','live','mode.txt','terrain','exposure','spray','load','impact','Guest.track','Host.track','stop','Host.stop',
        'bank-stop','bank-load','Host.terrain.BankUphill.png','Host.terrain.Recovered.png') {
        [IO.File]::Delete("$case/$name")
    }
    [IO.Directory]::Delete($case)
}
