#Requires -Version 7.2
# Read completed local observations only. Never stage, launch, inject input
# or write a verdict. A run name is the 32 hex characters of its folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$Run,
    [ValidatePattern('^[a-f0-9]{32}$')][string]$WalkingRun
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Monitor.ps1"
. "$PSScriptRoot/Exercise.ps1"
. "$PSScriptRoot/Rescue.ps1"
. "$PSScriptRoot/StockReference.ps1"
$base="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs"
$dir="$base/$Run"
$mode=(Get-Content -LiteralPath "$dir/mode.txt" -Raw).Trim()
$result=Get-Content -LiteralPath "$dir/Host.stock.json" -Raw | ConvertFrom-Json -AsHashtable
if ($mode -cnotin 'Stock','StockTools','StockGround' -or [IO.File]::Exists("$dir/Guest.pid") -or
    $result.pid -ne [int](Get-Content -LiteralPath "$dir/Host.pid" -Raw)) { throw 'Expected a solo stock trace.' }
$walk=''
$ground=$mode -ceq 'StockGround'
if ($WalkingRun) {
    $walk="$base/$WalkingRun"
    $expected=if ($ground) { 'RescueGround' } else { 'Rescue' }
    if ((Get-Content -LiteralPath "$walk/mode.txt" -Raw).Trim() -cne $expected) { throw 'Mismatched walking exercise.' }
}
$summary=Get-StockReference $dir $result ($mode -ceq 'StockTools') $walk -InvalidGround:$ground
[ordered]@{status='RECORDED';stock=$summary} | ConvertTo-Json -Depth 4 -Compress
