#Requires -Version 7.2
# Synthetic controls, no game or input. The live session reader must stop
# at a matching flushed atomic field sample, even with an incomplete tail.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/FieldLoadout.ps1"
. "$PSScriptRoot/RepairTrial.ps1"
$script:count=0
function Assert-Repair($Ok,$Case) {
    if (!$Ok) { throw "Repair gate failed on $Case." }
    $script:count++
}
function Copy-RepairPair($Pair) {
    $Pair | ConvertTo-Json -Depth 12 -Compress | ConvertFrom-Json -AsHashtable
}
function Test-TrialDirection([string]$Actor,[string]$Driver) {
    $run=[guid]::NewGuid().ToString('N')
    $dir=Join-Path ([IO.Path]::GetTempPath()) $run
    $null=[IO.Directory]::CreateDirectory($dir)
    $ids=@{Host=1;Guest=2}
    $payer=$ids[$Actor]; $target=$ids[$Driver]
    $pair=@{}
    foreach ($side in 'Host','Guest') {
        $id=$ids[$side]
        $local=$side -ceq $Actor
        $truck=1000+$id
        $r=@{other=1000+$target;driver=$target;authority=$side -ceq 'Host';sent=$false;still=$true;damage=0;amount=20;max=100}
        $k=@{operation='OpenRepairingUI';vehicle=1000+$payer;owner=$payer;anchor=11;item=99;index=0;capacity=2
            local=$local;sent=$local;loaded=99;remaining=99;repair=$r}
        $v=@{owner=$id;truck=$truck;generation=1;damage=0;maxDamage=100;car=@{x=5*[int]$local;y=0;z=0}
            inventory=@(@{id=if ($local){99}else{11};available=1;equipped=1})}
        $pair[$side]=@{kit=$k;vehicleAction=$v;run=$run;pid=100+$id;current=$truck;me=$id;tick=5;
            state='StateGame';mode='Driving';crew=$true;both=$true;tools=@{charges=0};atMs=100;
            cars=@(@{speed=0;owner=1;id=1001;x=0;z=0},@{speed=0;owner=2;id=1002;x=5;z=0})}
    }
    $prior=$pair[$Actor].kit.Clone()
    $files=@{'mode.txt'='Controls';'watch'='active';'live'='';'kit'="$Actor|Repair";'repair'="$run|$Actor"}
    try {
        foreach ($key in $files.Keys) { [IO.File]::WriteAllText("$dir/$key",$files[$key]) }
        Assert-Repair (!(Test-FieldRepairArm $dir $Actor)) 'no damage result'
        Assert-Repair (Test-RepairPark $pair $Actor $Driver $prior $false) 'initial parked pair'
        foreach ($edit in @({$q[$Actor].vehicleAction.damage=2},{$q.Guest.kit.repair.authority=$true},
            {$q[$Driver].vehicleAction.truck=99},{$q.Host.kit.repair.still=$false},{$q.Guest.cars[0].speed=.8},
            {$q.Host.kit.repair.amount=21},{$q.Host.kit.owner=0},{$q[$Actor].mode='Walking'})) {
            $q=Copy-RepairPair $pair
            & $edit
            Assert-Repair (!(Test-RepairPark $q $Actor $Driver $prior $false)) $edit
        }
        foreach ($v in $pair.Values) {$v.kit.repair.damage=20}
        $pair.Host.kit.repair.sent=$true
        $pair[$Driver].vehicleAction.damage=20
        [IO.File]::WriteAllText("$dir/repair-ready","$run|$payer|$(1000+$payer)|99|$target|$(1000+$target)")
        [IO.File]::WriteAllText("$dir/repair-applied",'')
        Assert-Repair (Test-RepairPark $pair $Actor $Driver $prior $true) 'paired measured damage'
        Assert-Repair (!(Test-RepairPark $pair $Actor $Driver $prior $false)) 'no second attempt'
        Assert-Repair (Test-FieldRepairArm $dir $Actor) 'walking payer'
        Assert-Repair (!(Test-FieldRepairArm $dir $Driver)) 'wrong operator'
        [IO.File]::SetLastWriteTimeUtc("$dir/watch",[DateTime]::UtcNow.AddSeconds(-10))
        Assert-Repair (!(Test-FieldRepairArm $dir $Actor)) 'stale supervision'
        [IO.File]::SetLastWriteTimeUtc("$dir/watch",[DateTime]::UtcNow)
        $walker=$pair[$Actor]; $a=$walker.vehicleAction; $b=$pair[$Driver].vehicleAction
        $walker.state='StateSelectTool'; $walker.tools.active=$true; $walker.mode='Walking'
        $walker.tools.screen='Tools'; $a.repairSelectable=$true
        Assert-Repair (Test-RepairInput $pair $Actor 'choose-repair') 'real button required'
        $a.repairSelectable=$false
        Assert-Repair (!(Test-RepairInput $pair $Actor 'choose-repair')) 'hidden control'
        $walker.state='StateCarRepair'; $walker.tools.screen='Repair'; $walker.tools.item=99
        $a.actor=@{player=$payer;feet=@{x=1;y=0;z=0};eye=@{x=1;y=1.55;z=0}}
        $a.canRepair=$true; $a.item=99; $a.tool='Repair'; $a.quantity=1; $a.repairRange=3
        $a.buttons=@(@{target=$target;truck=$b.truck;enabled=$true;active=$true})
        Assert-Repair (Test-RepairInput $pair $Actor 'repair-use') 'E press'
        foreach ($edit in @({$q[$Actor].vehicleAction.buttons[0].enabled=$false},{$q[$Actor].tools.item=11},
            {$q[$Actor].vehicleAction.buttons[0].target=$payer},{$q[$Actor].vehicleAction.canRepair=$false},
            {$q[$Driver].vehicleAction.damage=0},{$q[$Actor].vehicleAction.receipt=@{attempt=3}},
            {$q[$Actor].vehicleAction.quantity=2},{$q[$Actor].tools.charges=1})) {
            $q=Copy-RepairPair $pair
            & $edit
            Assert-Repair (!(Test-RepairInput $q $Actor 'repair-use')) $edit
        }
        $after=Copy-RepairPair $pair
        $after[$Actor].vehicleAction.inventory[0].available=0
        $after[$Actor].vehicleAction.receipt=@{actor=$payer;home=$a.truck;homeGeneration=1;target=$b.truck;
            targetGeneration=1;attempt=1;sequence=2;item=99;status='Applied';quantity=0;damage=0;
            eye=$a.actor.eye;contact=@{x=.5;y=1;z=0}}
        $after[$Actor].state='StateGame'; $after[$Driver].vehicleAction.damage=0
        foreach ($view in $after.Values) {$view.atMs=500}
        $trace=@{}
        $health=@{actor=$payer;target=$target;truck=$b.truck;reason='HealedByOther'}
        foreach ($side in 'Host','Guest') {
            $rows=[Collections.Generic.List[string]]::new()
            function Add-RepairRow($Time,$Op,$Data) {
                $view=$pair[$side]
                $rows.Add((@{run=$run;pid=$view.pid;owner=$view.me;truck=$view.current;sequence=$rows.Count+1;
                    atMs=$Time;action=$Op;data=$Data} | ConvertTo-Json -Compress -Depth 12))
            }
            if ($side -ceq $Actor) {
                Add-RepairRow 25 PerformToolsMenuAction $null
                Add-RepairRow 50 PerformOperation @{op='OpenRepairingUI';item=99;player=$payer}
                Add-RepairRow 130 RepairButton @{target=$target;truck=$b.truck;item=99}
                Add-RepairRow 150 RepairRequested $health
                Add-RepairRow 170 AskForItemConsumption @{player=$payer;item=99}
            } else {
                Add-RepairRow 310 RepairApplied $health
                Add-RepairRow 320 RepairChanged $health
            }
            Add-RepairRow 501 field $after[$side]
            $rows.Add('{"unflushed":')
            [IO.File]::WriteAllLines("$dir/$side.rescue.ndjson",$rows)
            $trace[$side]=@(Read-RepairEvents $dir $side $after[$side])
            Assert-Repair ($trace[$side].Count -eq $rows.Count-1) 'bounded current trace'
        }
        Measure-RepairSelection $trace $Actor $pair
        $proof=Measure-PairedRepair $pair $after $Actor $trace
        Assert-Repair ($proof.status -ceq 'PASS' -and $proof.item -eq 99 -and $proof.charged -eq 1) 'same-side debit'
        # The host can apply directly after the button. Both windows must
        # then report the same post-heal damage and authority must be stable.
        $direct=@{}
        foreach ($side in 'Host','Guest') {
            foreach ($sample in $pair[$side],$after[$side]) {
                $sample.server=$sample.vehicleAction.authority=$side -ceq 'Host'
            }
            $direct[$side]=@()
            if ($side -ceq $Actor) {
                $direct[$side]+=$trace[$side][0..2]
                $direct[$side][2].data.range=3
            }
            function Add-DirectEvent($Time,$Name,$Fields) {
                $s=$pair[$side]
                $direct[$side]+=@{run=$run;pid=$s.pid;owner=$s.me;truck=$s.current;sequence=$direct[$side].Count+1
                    atMs=$Time;action=$Name;data=($Fields+$health)}
            }
            if ($side -ceq 'Host') {Add-DirectEvent 180 RepairApplied @{amount=100}}
            Add-DirectEvent $(if ($side -ceq 'Host') {190} else {210}) RepairChanged @{damage=0}
        }
        $proof=Measure-PairedRepair $pair $after $Actor $direct
        Assert-Repair ($proof.path -ceq 'AppliedAndReplicated' -and $proof.charged -eq 1) 'paired native application'
        foreach ($edit in @({$q.Host[-2].action='skip'},{$q.Host[-2].data.amount=1},{$q.Host[-2].atMs=119},
            {$q.Host[-1].action='RepairRequested'},{$q.Guest[-1].data.damage=5},{$q.Host[-1].action='none'},
            {$q[$Actor][2].data.range=4},{$q.Guest[-1].atMs=145},{$q.Guest[-1].data.target=$payer},
            {$end[$Actor].vehicleAction.inventory[0].available=1},{$end[$Driver].vehicleAction.inventory[0].available=0},
            {$end.Guest.vehicleAction.authority=$true},{$end.Host.tools.charges=1})) {
            $q=Copy-RepairPair $direct
            $end=Copy-RepairPair $after
            & $edit
            $denied=$false
            try {$null=Measure-PairedRepair $pair $end $Actor $q} catch {$denied=$true}
            Assert-Repair $denied $edit
        }
        $trace[$Actor][1].data.item=11
        $rejected=$false
        try { Measure-RepairSelection $trace $Actor $pair } catch {$rejected=$true}
        Assert-Repair $rejected 'wrong stock selection'
    } finally {
        foreach ($key in @($files.Keys)+@('repair-ready','repair-applied','Host.rescue.ndjson','Guest.rescue.ndjson')) {
            [IO.File]::Delete("$dir/$key")
        }
        [IO.Directory]::Delete($dir)
    }
}
Test-TrialDirection Host Guest
Test-TrialDirection Guest Host
"PASS $script:count synthetic paired repair checks"
