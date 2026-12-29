#Requires -Version 7.2
# Replay the paired wheel and body streams. This does not start a client or
# issue release receipts. Pin both source and player DLL before reading.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$Empty,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$Center,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$Uphill,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{32}\z')][string]$Downhill,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{40}\z')][string]$Revision,
    [Parameter(Mandatory)][ValidatePattern('\A[a-f0-9]{64}\z')][string]$Plugin,
    [string]$Root="$env:LOCALAPPDATA/HillCrew/Field/27598189/runs"
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../live/Local/Proof/RoofTrial.ps1"

function Assert-BankDirectory([string]$Path) {
    $item=[IO.DirectoryInfo]::new($Path)
    if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Missing or redirected bank directory.'
    }
}
Assert-BankDirectory $Root
$dirs=@{}
$game=''
$seen=@{}
foreach ($kind in 'Empty','Center','Uphill','Downhill') {
    $id=$PSBoundParameters[$kind]
    if ($seen[$id] -or $id -cnotmatch '\A[a-f0-9]{32}\z') {throw 'Expected four different field runs.'}
    $seen[$id]=$true
    $dir=[IO.Path]::Combine($Root,$id)
    Assert-BankDirectory $dir
    foreach ($name in 'stop','mode.txt','revision.txt','bank-load','terrain','load','verdict.json',
        'exits.json','after.json','terrain-result.json','Host.motion.ndjson','Guest.motion.ndjson') {
        $item=[IO.FileInfo]::new([IO.Path]::Combine($dir,$name))
        $limit=if ($name.EndsWith('.ndjson')) {64MB} else {4MB}
        if (!$item.Exists -or $item.Length -gt $limit -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Missing, oversized or redirected $kind bank file."
        }
    }
    $v=[IO.File]::ReadAllText("$dir/verdict.json") | ConvertFrom-Json -AsHashtable -Depth 48
    if ($v.revision -cne $Revision -or $v.plugin -ine $Plugin -or
        $v.gameBuild -isnot [string] -or $v.gameBuild -cnotmatch '\A[a-zA-Z0-9._+-]{1,64}\z' -or
        ($game -and $v.gameBuild -cne $game)) {
        throw 'Unexpected revision, mod binary or game build.'
    }
    $game=$v.gameBuild
    $dirs[$kind]=$dir
}
$m=Compare-CrewBankLoad @dirs
[pscustomobject]@{
    status='REPLAY'
    passes=4
    game=$game
    centerToUphillDeg=($m.deltas.Uphill.deltaRollDeg-$m.deltas.Center.deltaRollDeg)
    deltas=$m.deltas
}
