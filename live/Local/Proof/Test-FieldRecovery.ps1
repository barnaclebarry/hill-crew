#Requires -Version 7.2
# Only generated files, synthetic process identities and an in-memory display.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/../Recover-FieldTrip.ps1"
# Never take the operator's real mutex in a test. A live coordinator must
# exclude recovery just as it excludes another launch from another checkout.
$lock="[Threading.Mutex]::new(`$false,'Local\HillCrew.OverTheHill.PrivatePair')"
foreach ($file in 'Start.ps1','Recover-FieldTrip.ps1') {
    $source=[IO.File]::ReadAllText("$PSScriptRoot/../$file")
    if (!$source.Contains($lock) -or !$source.Contains('$guard.WaitOne(0)') -or
        !$source.Contains('$guard.ReleaseMutex()')) { throw 'Mismatched field guard.' }
}

$parent=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../artifacts/field-proof'))
$root=Join-Path $parent ([guid]::NewGuid().ToString('N'))
Assert-LabPath $root
$oldLocal=$env:LOCALAPPDATA
$checks=0
$busy=@()
function Get-Process([string]$Name) {
    if ($state.late -and ++$state.reads -eq 2) { return @{Name='over the hill';Id=777} }
    return $busy
}
function Get-FieldScreen { return @{'Screenmanager Resolution Width_h182942802'=$state.screen} }
function Set-ItemProperty($LiteralPath,$Name,$Type,$Value) { $state.screen=$Value; $state.writes++ }
function Remove-ItemProperty { throw 'Unexpected display removal.' }
function Complete-FieldTrip([string]$Directory) {
    $state.calls++
    if ($Directory -cne $dir -or !(Test-Path "$dir/invalid-close.txt") -or
        (Test-Path "$dir/exits.json") -or (Test-Path "$dir/verdict.json")) { throw 'Unexcluded timeout.' }
    $result=Restore-FieldScreen $Directory
    return @{armed=$false;screenSettingsVerified=$result.verified}
}
function Assert-Rejected([string]$Id=$trip) {
    $blocked=$false
    try { Invoke-FieldCloseRecovery $Id | Out-Null } catch { $blocked=$true }
    if (!$blocked -or $state.calls -or $state.writes -or (Test-Path "$dir/invalid-close.txt")) {
        throw 'Unsafe cleanup attempt.'
    }
    $script:checks++
}
function Test-Replaced([string]$Path,[string]$Value) {
    $original=[IO.File]::ReadAllBytes($Path)
    try { [IO.File]::WriteAllText($Path,$Value); Assert-Rejected }
    finally { [IO.File]::WriteAllBytes($Path,$original) }
}
function New-TimeoutFixture([int]$Count) {
    $script:state=@{calls=0;writes=0;screen=960;late=$false;reads=0}
    $script:trip=[guid]::NewGuid().ToString('N')
    $script:dir=Join-Path $runs $trip
    $script:backup=Join-Path $native $trip
    [void][IO.Directory]::CreateDirectory($dir)
    $null=Save-LabSnapshot @{saves="$root/data"} $native $trip -PackUnity
    [IO.File]::WriteAllText("$dir/screen.json",'{"Screenmanager Resolution Width_h182942802":1250}')
    Save-FieldRecoverySource $dir $backup
    [IO.File]::WriteAllText("$dir/live",$trip)
    [IO.File]::WriteAllText("$dir/revision.txt",('c'*40))
    [IO.File]::WriteAllText("$dir/watch",'active')
    [IO.File]::WriteAllText("$dir/mode.txt",'Controls')
    if ($Count -gt 2) { [IO.File]::WriteAllText("$dir/fleet","$Count") }
    $children=@{}
    foreach ($role in @('Host','Guest','Third','Fourth')[0..($Count-1)]) {
        $n=1101+$children.Count
        $child=[pscustomobject]@{Id=$n; HasExited=$role -ne 'Guest'; ExitCode=0}
        $child|Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {
            param($ms)
            # Skip the wait loop, then reproduce a timeout on the shared stop.
            return $ms -eq 500
        }
        $children[$role]=$child
        [IO.File]::WriteAllText("$dir/$role.pid","$n")
        [IO.File]::WriteAllText("$dir/$role.json",(@{pid=$n;run=$trip;host=$role -eq 'Host'
            atMs=[DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()}|ConvertTo-Json -Compress))
    }
    $timedOut=$false
    try { Close-FieldGames $dir $children | Out-Null }
    catch { $timedOut=$_.Exception.Message -like 'Close the remaining game*' }
    if (!$timedOut -or !(Test-Path "$dir/close-timeout.json") -or (Test-Path "$dir/exits.json")) {
        throw 'No timeout receipt or false exit record.'
    }
}
function Assert-Cleanup {
    $note=Invoke-FieldCloseRecovery $trip
    if ($note -notlike '*excluded*' -or $state.calls -ne 1 -or $state.writes -ne 1 -or
        $state.screen -ne 1250 -or (Test-Path "$dir/exits.json") -or (Test-Path "$dir/verdict.json") -or
        [IO.File]::ReadAllText("$root/data/$slot") -cne 'synthetic-slot') { throw 'Cleanup crossed the boundary.' }
    $blocked=$false
    try { Invoke-FieldCloseRecovery $trip|Out-Null } catch { $blocked=$true }
    if (!$blocked -or $state.calls -ne 1) { throw 'Repeated cleanup.' }
}
try {
    $env:LOCALAPPDATA=$root
    $native="$root/HillCrew/Lab/native"
    $runs="$root/HillCrew/Field/27598189/runs"
    $slot='Steam/123/Saves/Player5.json'
    foreach ($folder in "$root/data/Steam/123/Saves","$root/data/Unity") {
        [void][IO.Directory]::CreateDirectory($folder)
    }
    [IO.File]::WriteAllText("$root/data/$slot",'synthetic-slot')
    [IO.File]::WriteAllText("$root/data/Unity/item",'synthetic-unity')
    foreach ($count in 2,3) { New-TimeoutFixture $count; Assert-Cleanup }
    New-TimeoutFixture 4
    Assert-Rejected '../invalid'
    foreach ($path in "$dir/after.json","$dir/verdict.json","$dir/exits.json","$native/active.txt",
        "$backup/armed.txt","$backup/lease.json","$backup/restored.txt","$dir/extra.pid") {
        [IO.File]::WriteAllText($path,'1')
        try { Assert-Rejected } finally { [IO.File]::Delete($path) }
    }
    foreach ($path in "$dir/screen.json","$dir/stop","$dir/watch","$dir/close-timeout.json",
        "$dir/cleanup-source.json","$dir/Third.pid","$dir/Fourth.json","$backup/before.json",
        "$backup/Unity-files.zip","$backup/backup/saves/$slot") {
        [IO.File]::Move($path,"$root/held")
        try { Assert-Rejected } finally { [IO.File]::Move("$root/held",$path) }
    }
    foreach ($folder in $native,$runs) {
        $newer=Join-Path $folder ([guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($newer)
        try { Assert-Rejected } finally { [IO.Directory]::Delete($newer) }
    }
    if ($IsWindows) {
        $link=Join-Path $dir 'other'
        [void](New-Item -ItemType Junction -Path $link -Target "$root/data")
        try { Assert-Rejected } finally { [IO.Directory]::Delete($link) }
    }
    Test-Replaced "$dir/mode.txt" 'Stock'
    Test-Replaced "$dir/live" ('b'*32)
    Test-Replaced "$dir/fleet" '3'
    Test-Replaced "$dir/Guest.pid" '1101'
    Test-Replaced "$dir/Third.json" ([IO.File]::ReadAllText("$dir/Guest.json"))
    Test-Replaced "$dir/screen.json" '{"Screenmanager Resolution Width_h182942802":333}'
    Test-Replaced "$backup/backup/saves/$slot" 'different'
    Test-Replaced "$backup/Unity-files.zip" 'truncated'
    $timeout=Get-Content -LiteralPath "$dir/close-timeout.json" -Raw|ConvertFrom-Json
    $timeout.atMs-=1800001
    Test-Replaced "$dir/close-timeout.json" ($timeout|ConvertTo-Json -Compress)
    foreach ($busy in @(@{Name='over the hill';Id=1234},@{Name='recycled';Id=1102})) { Assert-Rejected }
    $busy=@()
    $state.late=$true
    Assert-Rejected
    $state.late=$false
    Assert-Cleanup
    "PASS $checks refused close retries and excluded display-only cleanup for 2, 3 and 4 clients."
} finally {
    $env:LOCALAPPDATA=$oldLocal
    if ([IO.Path]::GetDirectoryName($root) -ceq $parent -and [IO.Path]::GetFileName($root) -cmatch '^[a-f0-9]{32}$') {
        Assert-LabPath $root
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
