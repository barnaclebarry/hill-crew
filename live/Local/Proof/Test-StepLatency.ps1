#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/StepLatency.ps1"

# The stable measurements reproduce the order of magnitude seen in a Guest
# sprint. Both regressing series have 40 matching ids, high final lag and a
# normal first second, as on the two failed Host sprints. No profile data.
function New-StepSeries([string]$Walker,[int]$Count,[scriptblock]$Delay) {
    $pair=@{Host=@{me=3;pid=288;run='a';atMs=10000000};Guest=@{me=2;pid=880;run='a';atMs=10000040}}
    $watch=New-FieldStepWatch $pair $Walker
    foreach ($i in 1..$Count) {
        foreach ($side in 'Guest','Host') {
            $guest=$side -ceq 'Guest'
            $age=if ($guest){17}else{89}
            $lag=if ($guest){& $Delay $i}else{0}
            $played=$i*224+$(if ($guest){30000}else{60000})+$lag
            $s=@{me=$pair[$side].me;pid=$pair[$side].pid;run='a';atMs=10000000+$i*224+$lag+$age
                effects=@{ms=$played+$age;step=@{actor=$pair[$Walker].me;id=$i+30;ms=$played;ground='Gravel';left=($i%2 -eq 0);landing=$false}}}
            Add-FieldStep $watch $side $s
            $s.atMs+=92
            $s.effects.ms+=92
            Add-FieldStep $watch $side $s
        }
    }
    return $watch
}
$count=0
foreach ($walker in 'Host','Guest') {
    $ok=New-StepSeries $walker 122 {param($i) if($i%8) {56} else {78} }
    $p=Measure-FieldStepDelay $ok
    if ($p.matched -ne 122 -or $p.medianMs -ne 56 -or $p.p95Ms -ne 78 -or $p.worstWindowMs -ne 56) {
        throw 'Wrong same-clock step echo.'
    }
    $count++
    foreach ($change in @(
        {$w=New-StepSeries $walker 44 {param($i) 62+9*$i}},
        {$w=New-StepSeries $walker 120 {param($i) if($i -in 44..48){385}else{99}}},
        {$w=New-StepSeries $walker 21 {60}},
        {$w.Guest[51L].left=!$w.Guest[51L].left},
        {$w.Guest[57L].ground='Snow'},
        {$w.Guest[31L].when-=150},
        {foreach ($k in 31..50) {$w.Guest.Remove([long]$k)}},
        {Add-FieldStep $w Host @{me=3;run='b';pid=288}},
        {Add-FieldStep $w Guest @{me=2;run='a';pid=881}},
        {Add-FieldStep $w Host @{me=3;run='a';pid=288;atMs=10000224;effects=@{ms=60100;step=@{actor=$w.actor;id=31;ms=60224}}}},
        {Add-FieldStep $w Guest @{me=2;run='a';pid=880;atMs=10000600;effects=@{ms=30300;step=@{actor=$w.actor;id=31;ms=30200}}}}
    )) {
        $w=New-StepSeries $walker 40 {60}
        $failed=$false
        try { . $change; $null=Measure-FieldStepDelay $w } catch { $failed=$true }
        if (!$failed) { throw "Invalid event measurement accepted for $walker in $change" }
        $count++
    }
}
"PASS $count footstep timing checks."
