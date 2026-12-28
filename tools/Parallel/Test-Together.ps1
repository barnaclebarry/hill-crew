#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Candidate.ps1"
. "$PSScriptRoot/Together.ps1"
$tests=0
foreach ($driver in 'Guest','Host') {
    $walker=if ($driver -ceq 'Host') {'Guest'} else {'Host'}
    $reading=@{status='PASS';driver=$driver;passenger=$walker;truck=1210;generation=1210}
    $lamp=@{status='PASS';mode='Walking';pairedSwitches=2;range=19}
    $generation='a'*40; $digest='B'*64
    $states=foreach ($on in $false,$true) {
        $shown=@{Started=$on;Starting=$false;Serial=34+[int]$on;Truck=@{NetworkId=1210;Generation=1210}}
        @{hostDisplay=$shown;guestDisplay=$shown;hostStarted=$on;hostMotor=$on;hostRpm=750*[int]$on
            guestStarted=$true;guestMotor=$true;guestRpm=750;strictPair=$false}
    }
    $field=@{
        status='PASS';revision=$generation;plugin=$digest;area='R1A1_Valley';dynamicBodies=2;
        screenSettingsRestored=6;screenSettingsVerified=$true;savesAndMods='unchanged';cloudCacheChanges=0
        loopback=$true;crew=$true;input=$true
        controls=@{
            status='PASS';driver=$driver;walker=$walker;truck=1210;trial='Full'
            walk=@{motion=@{light=$lamp;sounds=@{status='PASS';ground='Gravel';localSteps=18;peerSteps=18}}}
            doorIn=25;doorOut=31;light=@{mode='Riding';pairedSwitches=2;range=19;status='PASS'}
            navigation=$reading+@{fog=$true;closed=$true;paints=3;neutralFrames=9;aligned=1;errorM=.021;crop=.000002}
            radio=$reading+@{passengerEdit='PASS';shared=$true;nativeReadbacks=2;additionalEdits=0;selector='Music'}
            ride=@{walker=$walker;driver=$driver;truck=1210;generation=1210;seat=1;mode='Riding'
                panel=@{
                    shove=@{status='PASS';truck=1210;actor=$walker;target=$driver;impulses=1;observers=2;
                        impulseNs=141.82;responseTicks=2;speedChangeMps=.09247}
                    ignition=$reading+@{source='walker-Q';operator=$walker;ownerPresses=2;homePresses=0;restored=$true
                        scope='authority-and-both-huds';peerAgreement=$false;observed=$states}
                }
            }
        }
    }
    foreach ($repair in $false,$true) {
        if ($repair) {
            $field.controls.trial='Cabin'
            $field.controls.ride.panel=@{repair=@{status='PASS';actor=2;target=3;truck=1210;item=1619438792;
                path='AppliedAndReplicated';charged=1;damageBefore=20;damageAfter=0;
                reach=@{stockButtons=1;stockEnabled=$true;shortcut=$true}}}
            $field.fixture=@{kind='Repair';subject=$walker;scope='disposable'
                after=@{vehicle=1212;owner=2;item=1619438792;remaining=1619438792}
                target=@{owner=3;truck=1210;observed=20}}
        }
        $json=$field|ConvertTo-Json -Depth 14 -Compress
        foreach ($format in $true,$false) {
            $copy=$json|ConvertFrom-Json -AsHashtable:$format
            $null=Get-CrewWorkProof $copy $generation $digest $driver -Repair:$repair
            $tests++
        }
        $bad=@({$x.plugin='x'},{$x.cloudCacheChanges=1},{$c.walker=$driver},{$c.ride.seat=0},{$c.truck++})
        if ($repair) {
            $bad+=@({$p.repair.actor=3},{$p.repair.truck++},{$p.repair.charged=2},{$p.repair.damageAfter=20},
                {$p.repair.reach.stockEnabled=$false},{$x.fixture.after.remaining=0},{$p.repair.path='Unknown'})
        } else {
            $bad+=@({$p.ignition.source='stock-driver-I'},{$p.ignition.homePresses=1},{$p.shove.impulses=2},
                {$p.ignition.observed[1].guestDisplay.Started=$false},{$p.ignition.observed[0].hostRpm=750},
                {$p.ignition.observed[1].guestDisplay.Serial=34},{$p.ignition.observed[0].guestDisplay.Truck.Generation++},
                {$p.ignition.peerAgreement=$true},{$p.ignition.scope='DELIVERY_ONLY'},{$p.ignition.observed=@()},
                {$p.shove.responseTicks=0},{$c.radio.nativeReadbacks=1},{$c.radio.additionalEdits=1},
                {$c.light.pairedSwitches=1},{$c.doorOut=$c.doorIn},{$c.walk.motion.sounds.peerSteps=0},
                {$c.navigation.fog=$false},{$c.navigation.paints=1},{$c.navigation.aligned=.98},
                {$c.navigation.generation++},{$c.Remove('radio')})
        }
        foreach ($mutate in $bad) {
            $x=$json|ConvertFrom-Json -AsHashtable
            $c=$x.controls
            $p=$c.ride.panel
            & $mutate
            $rejected=$false
            try {$null=Get-CrewWorkProof $x $generation $digest $driver -Repair:$repair} catch {$rejected=$true}
            if (!$rejected) { throw "Accepted damaged proof $mutate" }
            $tests++
        }
    }
}
. "$PSScriptRoot/Mixer.ps1"
# First contact on gravel on the measured passenger route. FMOD's onset can
# still read zero on the first poll. Only a later advancing channel counts.
$onset=@{Channel=977;Gain=.314;Spatial=1;Playing=$true;Paused=$false;Listeners=1;Route='bus:/SFX'
    Origin=@{X=-.1;Y=0;Z=-.1}}
$e=@{ground='Gravel';ms=57565;landing=$false;audio=$onset}
$sample=@{stage='fmod';ms=57582;atPlay=$onset;current=@{elapsedMs=11;audibility=.312;playing=$true;virtualized=$false}}
if (!(Test-CrewMixerContact $e $sample step)) {throw 'Lost an active footfall.'}
$tests++
foreach ($change in @(
    {$s.current.elapsedMs=0},{$s.current.elapsedMs=236},{$s.current.playing=$false},
    {$s.current.playing='true'},{$s.current.virtualized=$true},{$s.current.audibility=0},
    {$s.current.audibility=[double]::NaN},{$s.current.audibility='0.312'},
    {$s.atPlay.Channel++},{$s.atPlay.Origin.X++},{$s.atPlay.Gain=.8},
    {$s.atPlay.Route='bus:/Other'},{$s.atPlay.Paused=$true},{$s.ms=57560},
    {$s.ms=58990},{$s.stage='idle'},{$s.current=$null}
)) {
    $s=$sample|ConvertTo-Json -Depth 5|ConvertFrom-Json -AsHashtable
    & $change
    if (Test-CrewMixerContact $e $s step) { throw "Counted stale or silent playback $change" }
    $tests++
}
$row=@{kind='Gravel/False/True';cue='step';playing=$true;event=$e}
$a=@{process=1;events=@{'step/2/6'=$row;'step/2/7'=$row}}
$b=@{process=2;events=@{'step/2/6'=$row;'step/2/7'=$row.Clone()}}
if ((Measure-CrewMixer $a $b).bothPlaying -ne 2) {throw 'Lost a matching pair.'}
$b.events['step/2/7'].playing=$false
$r=Measure-CrewMixer $a $b
if ($r.bothPlaying -ne 1 -or $r.matching -ne 2) {throw 'Single listener counted twice.'}
$b.events['step/2/7'].kind='Grass/False/True'
if ((Measure-CrewMixer $a $b).matching -ne 1) {throw 'Mismatched surface.'}
$b.process=1
$rejected=$false
try {$null=Measure-CrewMixer $a $b} catch {$rejected=$true}
if (!$rejected) {throw 'Duplicate process counted twice.'}
$tests+=4
"PASS $tests paired feature record and mixer checks"
