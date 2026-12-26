#Requires -Version 7.2
# Synthetic rows only. Exercise the same bounded reader and staged DLL guard.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../Lab/Support.ps1')
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
. (Join-Path $PSScriptRoot 'Evidence.ps1')
$id=[guid]::NewGuid().ToString('N')
$dir=Join-Path $Directory 'synthetic'
foreach ($path in 'duo','guest/duo','fixture') { [void][IO.Directory]::CreateDirectory("$dir/$path") }
$one=Join-Path $dir 'duo/events.jsonl'
$two=Join-Path $dir 'guest/duo/events.jsonl'
$dll=Join-Path $dir 'fixture/HillCrew.dll'
Set-LabFile $dll 'test data only'
$plugin=Get-LabSha $dll
$first='a'*32
$second='b'*32
$up='C'*64
$down='D'*64
function New-Log([int]$Player) {
    $ms=0
    foreach ($name in $duoChecks.Keys) {
        $detail=switch ($name) {
            'duo-loaded' { "player=$Player" }
            'duo-plugin' { $plugin }
            'duo-linked' { if ($Player -eq 1) { "$first $second" } else { "$second $first" } }
            'duo-traffic' { if ($Player -eq 1) { '980 315 222 117 117 54' } else { '980 222 315 117 117 47' } }
            'duo-transcript' { if ($Player -eq 1) { "$up $down" } else { "$down $up" } }
            default { $duoChecks[$name] }
        }
        $ms+=10
        [ordered]@{run=$id; ms=$ms; check=$name; pass=$true; detail=$detail} | ConvertTo-Json -Compress
    }
}
$left=@(New-Log 1)
$right=@(New-Log 2)
$index=0
function Assert-Verdict([string]$Status,[string]$Problem='') {
    $result=Get-LabResult $id $dir 'Duo'
    if ($result.Status -cne $Status -or ($Problem -and $result.Problem -cne $Problem)) {
        throw "Duo evidence case $script:index expected $Status $Problem, got $($result.Status) $($result.Problem)"
    }
    if ($Status -ceq 'PASS') {
        if ($result.Trials.Count -ne 2 -or $result.Packets -ne 537 -or $result.Poses -ne 234 -or
            $result.Dropped -ne 101 -or $result.Steps -ne 980 -or $result.PluginSHA256 -cne $plugin -or
            (($result|ConvertTo-Json -Depth 8) -cmatch "$first|$second|$up|$down")) { throw 'Unexpected pair report' }
    }
    $script:index++
}
Assert-Verdict UNRUN
[IO.File]::WriteAllLines($one,[string[]]$left)
Assert-Verdict UNRUN
[IO.File]::WriteAllLines($two,[string[]]$right)
Assert-Verdict PASS
[IO.File]::WriteAllLines($two,[string[]]$left)
Assert-Verdict FAIL
[IO.File]::WriteAllLines($two,[string[]]$right[0..($right.Count-2)])
Assert-Verdict UNRUN
$bad=$right.Clone()
$bad[6],$bad[7]=$bad[7],$bad[6]
[IO.File]::WriteAllLines($two,[string[]]$bad)
Assert-Verdict FAIL
[IO.File]::WriteAllLines($two,[string[]]($right+$right[-1]))
Assert-Verdict FAIL
[IO.File]::WriteAllLines($two,[string[]]($right | Where-Object { $_ -cnotmatch 'd2-silence' }))
Assert-Verdict UNRUN
$source=($right -join [char]10)+[char]10
foreach ($case in @(
    @($id,('e'*32),''),
    @('player=2','player=1',''),
    @($first,$second,''),
    @($second,('e'*32),'peer-mismatch'),
    @($plugin,('F'*64),'plugin-mismatch'),
    @('tick=490','tick=489',''),
    @('d2-fresh-seat','d1-fresh-seat',''),
    @('980 222','981 222',''),
    @('980 222','980 220','traffic-mismatch'),
    @('117 117 47','116 117 47','traffic-mismatch'),
    @('117 117 47','117 117 0',''),
    @($up,('B'*64),'transcript-mismatch'),
    @($down,$up,''),
    @('"pass":true','"pass":false',''),
    @('"pass":true','"pass":true,"pass":true',''),
    @('both-drivers','other','')
)) {
    $bad=$source.Replace($case[0],$case[1])
    if ($bad -ceq $source) { throw 'Unexercised evidence mutation.' }
    [IO.File]::WriteAllText($two,$bad)
    Assert-Verdict FAIL $case[2]
}
[IO.File]::WriteAllText($two,$source.TrimEnd())
Assert-Verdict FAIL
[IO.File]::WriteAllText($two,$source)
[IO.File]::WriteAllText($dll,'other')
Assert-Verdict FAIL 'staged-plugin-mismatch'
"PASS $index synthetic Duo evidence checks"
