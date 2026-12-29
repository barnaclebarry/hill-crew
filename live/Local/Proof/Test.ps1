#Requires -Version 7.2
# Exercise the snapshot comparer with generated, non-player data and no game process.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
& "$PSScriptRoot/Test-FieldRecovery.ps1"
. "$PSScriptRoot/../FieldFiles.ps1"
# A client ephemeral socket reused the proposed host port after setup on
# 2026-12-26. Occupy the first choice and verify the retry and release.
& {
    $first = Get-FreeFieldPort
    if ($first -lt 20000 -or $first -ge 40000) { throw 'Field port in wrong range.' }
    $busy = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,$first))
    try {
        $choices = [Collections.Generic.Queue[int]]::new()
        $choices.Enqueue($first)
        function Get-Random([int]$Minimum,[int]$Maximum) {
            if ($choices.Count) { return $choices.Dequeue() }
            return Microsoft.PowerShell.Utility\Get-Random -Minimum $Minimum -Maximum $Maximum
        }
        $retry = Get-FreeFieldPort
        if ($retry -eq $first -or $retry -lt 20000 -or $retry -ge 40000) { throw 'Invalid retry.' }
        $released = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,$retry))
        $released.Dispose()
    } finally { $busy.Dispose() }
}
$compare = Join-Path $PSScriptRoot 'Compare.ps1'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../artifacts/field-proof'))
$dir = Join-Path $root ([guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($dir)
$pair = @{ HostPath="$dir/a.json"; GuestPath="$dir/b.json" }
$earlier = @{ BeforeHostPath="$dir/a0.json"; BeforeGuestPath="$dir/b0.json" }

function New-FieldView([bool]$Server, [int]$Step) {
    $a = @{ owner=2; id=380; local=$Server; kinematic=!$Server; x=7.3 + 3 * $Step; y=309; z=12; speed=0; throttle=0; steering=0 }
    $b = @{ owner=3; id=411; local=!$Server; kinematic=$false; x=12; y=309; z=9 - 4 * $Step; speed=0; throttle=0; steering=0 }
    if (!$Server) { $a.x += 0.1 }
    return @{
        pid=if ($Server) { 5 } else { 6 }
        me=if ($Server) { 2 } else { 3 }
        gameMode=if ($Server) { 'Host' } else { 'Client' }
        cars=if ($Server) { $a,$b } else { $b,$a }
        atMs=$now - (1 - $Step) * 2000
        tick=36 * ($Step + 1)
        samples=49 * ($Step + 1)
        host=$Server; server=$Server; state='StateGame'; area='TestRegion'; scene='SampleScene'
        motor=$true; crew=$true; mode='Driving'; spawned=$true; both=$true; running=$true; inField=$true
    }
}

function Save-FieldView($View, [string]$Path) {
    $View | ConvertTo-Json -Compress -Depth 4 | Set-Content -LiteralPath $Path
}

function Assert-FieldFailure([string]$Message, [scriptblock]$Run) {
    try { & $Run | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        return
    }
    throw "Expected failure containing '$Message'."
}

try {
    # Exercise display restoration in memory, including a no-op and a write
    # that silently fails. The fixture never reads or writes the registry.
    & {
        function Assert-LabClosed {}
        function Get-FieldScreen { return $display.Clone() }
        function Set-ItemProperty($LiteralPath,$Name,$Type,$Value) {
            if ($acceptWrite) { $display[$Name]=$Value }
        }
        function Remove-ItemProperty($LiteralPath,$Name) { $display.Remove($Name) }
        $key='Screenmanager Resolution Width_h182942802'
        $display=@{$key=1250}
        $display | ConvertTo-Json | Set-Content -LiteralPath "$dir/screen.json"
        $acceptWrite=$true
        $result=Restore-FieldScreen $dir
        if (!$result.verified -or $result.writes -ne 0) { throw 'Unchanged window rejected.' }
        $display[$key]=960
        $display['Screenmanager Resolution Window Width_h2524650974']=960
        $result=Restore-FieldScreen $dir
        if (!$result.verified -or $result.writes -ne 2) { throw 'Window cleanup failed.' }
        $display[$key]=960
        $acceptWrite=$false
        $result=Restore-FieldScreen $dir
        if ($result.verified -or $result.writes -ne 1) { throw 'Ineffective write accepted.' }
        $display=@{}
        if ((Restore-FieldScreen $dir).verified) { throw 'Missing setting accepted.' }
        $display=@{$key=1250; 'UnitySelectMonitor_h17969598'=1}
        if ((Restore-FieldScreen $dir).verified) { throw 'Unexpected monitor change accepted.' }
    }
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    Save-FieldView (New-FieldView $true 0) $earlier.BeforeHostPath
    Save-FieldView (New-FieldView $false 0) $earlier.BeforeGuestPath
    Save-FieldView (New-FieldView $true 1) $pair.HostPath
    Save-FieldView (New-FieldView $false 1) $pair.GuestPath
    $ok = & $compare @pair -RequireMotor -HostProcessId 5 -GuestProcessId 6 -ExpectedArea TestRegion | ConvertFrom-Json
    if ($ok.status -cne 'PASS' -or !$ok.crew -or !$ok.motor -or $ok.motion -cne 'UNRUN' -or
        $ok.maxGapM -ne 0.1 -or $ok.serverDynamicBodies -ne 2) {
        throw 'Fresh stationary pair was misreported.'
    }
    foreach ($side in 'Host','Guest') {
        $m = if ($side -eq 'Host') { 3 } else { 4 }
        $r = & $compare @pair @earlier -Driver $side -RequireCrew -Recorded | ConvertFrom-Json
        if ($r.status -cne 'RECORDED' -or $r.motion -cne $side -or $r.metres.Host -ne $m -or $r.metres.Guest -ne $m) {
            throw 'Recorded motion mislabeled.'
        }
    }

    Assert-FieldFailure 'Unexpected game process' { & $compare @pair -GuestProcessId 4 }
    Assert-FieldFailure 'Unexpected area' { & $compare @pair -ExpectedArea Wrong }
    Assert-FieldFailure 'both before' { & $compare @pair -Driver Guest }
    $cases = @(
        @{ error='Duplicate process'; change={ $guest.pid = 5 } }
        @{ error='Duplicate process'; change={ $guest.me = 2; $guest.cars[0].local = $false; $guest.cars[1].local = $true } }
        @{ error='Mismatched scene'; change={ $guest.scene = 'Other' } }
        @{ error='Mismatched scene'; change={ $guest.area = 'Other' } }
        @{ error='Fusion role'; change={ $guest.gameMode = 'Single' } }
        @{ error='Fusion role'; change={ $guest.server = $true } }
        @{ error='in gameplay'; change={ $guest.state = 'StateLobbyMenu' } }
        @{ error='in gameplay'; change={ $guest.spawned = $false } }
        @{ error='flag'; change={ $guest.both = 'true' } }
        @{ error='too far apart'; change={ $guest.atMs -= 2000 } }
        @{ error='positions disagree'; change={ $guest.cars[0].z += 2 } }
        @{ error='truck pose'; change={ $guest.cars[1].x = 'NaN' } }
        @{ error='truck pose'; change={ $guest.cars[1].speed = -1 } }
        @{ error='input authority'; change={ $guest.cars[0].local = $false } }
        @{ error='unique IDs'; change={ $guest.cars[1].id = 411 } }
        @{ error='owners disagree'; change={ $guest.cars[0].id = 772 } }
        @{ error='handshake'; change={ $guest.crew = $false } }
        @{ error='input binding'; change={ $guest.samples = 0 } }
    )
    foreach ($case in $cases) {
        $guest = New-FieldView $false 1
        & $case.change
        Save-FieldView $guest $pair.GuestPath
        Assert-FieldFailure $case.error { & $compare @pair -Recorded -RequireMotor }
    }

    $guest = New-FieldView $false 1
    $guest.crew = $false
    Save-FieldView $guest $pair.GuestPath
    if ((& $compare @pair -Recorded | ConvertFrom-Json).crew) { throw 'A missing handshake earned co-op credit.' }
    $guest.crew = $true
    $guest.tick = 36
    Save-FieldView $guest $pair.GuestPath
    Assert-FieldFailure 'advancing samples' { & $compare @pair @earlier -Driver Guest -Recorded }

    foreach ($server in $true,$false) {
        $swapped = New-FieldView $server 1
        $swapped.cars.Where({$_.owner -eq 3})[0].id = 958
        Save-FieldView $swapped $(if ($server) { $pair.HostPath } else { $pair.GuestPath })
    }
    Assert-FieldFailure 'Truck changed' { & $compare @pair @earlier -Driver Host -Recorded }

    foreach ($server in $true,$false) {
        $still = New-FieldView $server 1
        $still.cars.Where({$_.owner -eq 3})[0].z = 9
        Save-FieldView $still $(if ($server) { $pair.HostPath } else { $pair.GuestPath })
    }
    Assert-FieldFailure 'two horizontal metres' { & $compare @pair @earlier -Driver Guest -Recorded }
    # The first signed survey of both starting bays and the terrain sent
    # 17,498 bytes before any driving. Only Controls has the larger budget.
    $survey=New-FieldView $true 1
    $survey.trail=@{observe='.'*17500}
    Save-FieldView $survey $pair.HostPath
    Save-FieldView (New-FieldView $false 1) $pair.GuestPath
    Assert-FieldFailure 'complete field snapshot' { & $compare @pair -Recorded }
    [IO.File]::WriteAllText("$dir/mode.txt",'Controls')
    if ((& $compare @pair -Recorded|ConvertFrom-Json).status -cne 'RECORDED') {throw 'Lost the bounded survey.'}
    $survey.trail.observe='.'*131073
    Save-FieldView $survey $pair.HostPath
    Assert-FieldFailure 'complete field snapshot' { & $compare @pair -Recorded }
    [IO.File]::WriteAllText("$dir/mode.txt",'Live')
    $survey.trail.observe='.'*17500
    Save-FieldView $survey $pair.HostPath
    Assert-FieldFailure 'complete field snapshot' { & $compare @pair -Recorded }

    $now -= 20000
    Save-FieldView (New-FieldView $true 1) $pair.HostPath
    Save-FieldView (New-FieldView $false 1) $pair.GuestPath
    Assert-FieldFailure 'Stale' { & $compare @pair }
    if ((& $compare @pair -Recorded | ConvertFrom-Json).status -cne 'RECORDED') { throw 'Old samples earned live credit.' }
    'PASS synthetic field comparisons, both driving roles, stale data, bad authority and missing handshake.'
} finally {
    foreach ($path in $pair.Values + $earlier.Values + @("$dir/screen.json","$dir/mode.txt")) {
        if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path }
    }
    [IO.Directory]::Delete($dir)
}
