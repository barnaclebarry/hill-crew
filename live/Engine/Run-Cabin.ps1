#Requires -Version 7.2
<#
.SYNOPSIS
Opt into the four-seat cabin and moving bed in the isolated Unity lab.
.DESCRIPTION
Uses a private synthetic kinematic test article, four crew IDs and one
engine. No stock vehicle, network session, garage or unlock is exercised.
Run with -Replay <run> to read a completed lab result without launching.
#>
[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(Mandatory,ParameterSetName='Replay')][string]$Replay,
    [Parameter(ParameterSetName='Run')][ValidateRange(30,600)][int]$TimeoutSeconds=210,
    [Parameter(ParameterSetName='Run')][string]$GameDir,
    [switch]$Json
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../Native/Transaction.ps1"
. "$PSScriptRoot/../Lab/Support.ps1"
. "$PSScriptRoot/CabinReceipt.ps1"
if ($PSCmdlet.ParameterSetName -eq 'Run') {
    $params=@{Suite='Engine';Mode='batch';Json=$true;TimeoutSeconds=$TimeoutSeconds}
    if ($GameDir) { $params.GameDir=$GameDir }
    $prior=$env:HILLCREW_CABIN_LAB
    try {
        $env:HILLCREW_CABIN_LAB='1'
        $raw=& "$PSScriptRoot/../Lab/Run.ps1" @params
        $code=$LASTEXITCODE
    } finally { $env:HILLCREW_CABIN_LAB=$prior }
    $answer=$raw|ConvertFrom-Json
    $Replay=$answer.run
    if ($code -or $answer.state -cne 'PASS') {throw "Engine failed. Inspect the private run $Replay."}
}
Set-StrictMode -Version Latest
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$path=Get-LabRun "$root/artifacts/live" $Replay
$result=Confirm-CabinCourse $path $Replay
if ($Json) { $result|ConvertTo-Json -Depth 4 -Compress } else { $result }
