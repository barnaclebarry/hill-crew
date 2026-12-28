#Requires -Version 7.2
# Synthetic rows only. Exercise the same bounded reader and staged DLL guard.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../Lab/Support.ps1')
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
. (Join-Path $PSScriptRoot 'Evidence.ps1')

# Expand only the literal Docker argument, never the launch script. The
# optional value is a PowerShell SwitchParameter even when the flag is absent.
$lines=@(Get-Content -LiteralPath "$PSScriptRoot/../Lab/Run.ps1" |
    Where-Object { $_ -cmatch 'HILLCREW_LAB_BLOCKED_EXIT=' })
if ($lines.Count -ne 1 -or $lines[0].Trim() -cnotmatch
    '^''--env'',"(HILLCREW_LAB_BLOCKED_EXIT=\$\(\[int\]\$BlockedExit(?:\.IsPresent)?\))",$') {
    throw 'Unexpected Duo blocked exit environment argument.'
}
$argument=$Matches[1]
function Read-ExitArgument([switch]$BlockedExit) {
    $ExecutionContext.InvokeCommand.ExpandString($argument)
}
if ((Read-ExitArgument) -cne 'HILLCREW_LAB_BLOCKED_EXIT=0' -or
    (Read-ExitArgument -BlockedExit:$false) -cne 'HILLCREW_LAB_BLOCKED_EXIT=0' -or
    (Read-ExitArgument -BlockedExit) -cne 'HILLCREW_LAB_BLOCKED_EXIT=1') {
    throw 'Incorrect Duo blocked exit environment value.'
}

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
            'duo-traffic' {
                $steps=2*$duoSteps.cleanup
                if ($Player -eq 1) { "$steps 315 222 117 117 54" } else { "$steps 222 315 117 117 47" }
            }
            'duo-transcript' { if ($Player -eq 1) { "$up $down" } else { "$down $up" } }
            default {
                if ($name -cmatch '^d([12])-s([01])-landed$') {
                    $driver=[int]$Matches[1]
                    $seat=[int]$Matches[2]
                    $who=if ($seat) { 3-$driver } else { $driver }
                    $x=if ($seat) { 2366 } else { -2366 }
                    "$($duoChecks[$name]) player=$who seq=5 x=$x y=0 z=258"
                } else { $duoChecks[$name] }
            }
        }
        $ms+=10
        [ordered]@{run=$id; ms=$ms; check=$name; pass=$true; detail=$detail} | ConvertTo-Json -Compress
    }
}
$left=@(New-Log 1)
$right=@(New-Log 2)
$index=3
function Assert-Verdict([string]$Status,[string]$Problem='',[switch]$RequireBlocked) {
    $result=Get-LabResult $id $dir 'Duo' -BlockedExit:$RequireBlocked
    if ($result.Status -cne $Status -or ($Problem -and $result.Problem -cne $Problem)) {
        throw "Duo evidence case $script:index expected $Status $Problem, got $($result.Status) $($result.Problem)"
    }
    if ($Status -ceq 'PASS') {
        if ($result.Trials.Count -ne 2 -or $result.Packets -ne 537 -or $result.Poses -ne 234 -or
            $result.Dropped -ne 101 -or $result.Steps -ne 2*$duoSteps.cleanup -or $result.PluginSHA256 -cne $plugin -or
            (($result|ConvertTo-Json -Depth 8) -cmatch "$first|$second|$up|$down")) { throw 'Unexpected pair report' }
        if ($RequireBlocked) {
            if ($result.BlockedExit.Exits -ne 4 -or ($result.BlockedExit.Seats -join ',') -cne '0,1' -or
                $result.BlockedExit.StockTerrain -cne 'UNRUN' -or $result.BlockedExit.RearSeats -cne 'UNRUN' -or
                $result.BlockedExit.HoldMs -ne 1000) { throw 'Missing or misleading blocked-exit evidence.' }
        } elseif ($result.PSObject.Properties['BlockedExit']) { throw 'Unexpected blocked exit.' }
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
[IO.File]::WriteAllText($dll,'test data only')
Assert-Verdict FAIL -RequireBlocked
. (Join-Path $PSScriptRoot 'Evidence.ps1') -WithBlockedExit
$left=@(New-Log 1)
$right=@(New-Log 2)
[IO.File]::WriteAllLines($one,[string[]]$left)
[IO.File]::WriteAllLines($two,[string[]]$right)
Assert-Verdict PASS -RequireBlocked
Assert-Verdict FAIL
foreach ($item in 'd1-s1-cancel','d2-opposite-door','d2-curbs-clean','d1-s0-held','d2-s0-landed') {
    [IO.File]::WriteAllLines($two,[string[]]($right | Where-Object { $_ -cnotmatch $item }))
    Assert-Verdict UNRUN -RequireBlocked
}
$source=($right -join [char]10)+[char]10
foreach ($case in @(
    @('tick=558 player=2','tick=558 player=1',''),
    @('tick=1214 player=2','tick=1213 player=2',''),
    @('seq=5','seq=0',''),
    @('seq=5','seq=4294967296',''),
    @('seq=5','seq=6','exit-mismatch'),
    @('x=2366','x=-2366',''),
    @('x=-2366','x=-1650',''),
    @('y=0','y=21',''),
    @('z=258','z=237',''),
    @('1214 222','980 222','')
)) {
    $bad=$source.Replace($case[0],$case[1])
    if ($bad -ceq $source) { throw 'Unexercised blocked exit mutation.' }
    [IO.File]::WriteAllText($two,$bad)
    Assert-Verdict FAIL $case[2] -RequireBlocked
}
"PASS $index synthetic Duo evidence checks"
