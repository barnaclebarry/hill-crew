#Requires -Version 7.2
[CmdletBinding()]
param([switch] $Built)
$ErrorActionPreference = 'Stop'
if (!$Built) {
    & "$PSScriptRoot/../../Build.ps1" -Suite Runtime
}
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$dotnet = Join-Path (& "$root/tools/ToolPath.ps1") 'dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -CommandType Application).Source }
$project = "$root/tools/Equipment"
$vars = @{
    DOTNET_CLI_HOME = "$root/artifacts/cli"
    DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    NUGET_PACKAGES = "$root/artifacts/packages"
}
$prior = @{}
try {
    foreach ($key in $vars.Keys) {
        $prior[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $vars[$key], 'Process')
    }
    & $dotnet build "$project/Projection.csproj" --configfile "$root/NuGet.Config" -c Release --nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE) { throw "Equipment projection build failed" }
    & $dotnet "$project/bin/Release/net6.0/Projection.dll"
    if ($LASTEXITCODE) { throw "Equipment replay failed" }
}
finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key, $prior[$key], 'Process') }
}

# Score synthetic rows separately from the engine. These are refusals and
# thresholds for the observer, never evidence of a new field run.
. "$root/live/Local/Proof/HandsTrial.ps1"
$rows = foreach ($i in 1..7) {
    $h = [ordered]@{
        frame=$i; ms=100*$i; owner=5; eye=$true; phase='Idle'; tool='Remote'; raised=1
        glove=$true; drawn=$true; visible=$true; onScreen=$true
        wristMm=.01; handMm=.02; gripMm=0; thumbMm=.01; indexMm=.03
        keys=$true; inMm=0; outMm=0; releaseMm=0; travelErrorMm=0
        contactInMm=10; contactOutMm=10; contactReleaseMm=10
        loose=$false; knots=0; lineDrawn=$false; socketMm=-1; swivelMm=-1; sag=$null; supports=$null
        truck=2; generation=1; cable=9; attached=$true; length=6; stalled=$false; slipping=$false
        motor='Neutral'; lamp='Ready'; button='Neutral'; operating=$false
    }
    switch ($i) {
        1 {
            $h.tool='Hook'; $h.phase='Hook'; $h.raised=0; $h.keys=$false; $h.loose=$true
            $h.knots=13; $h.lineDrawn=$true; $h.attached=$false; $h.cable=0
            $h.socketMm=.1; $h.swivelMm=.3; $h.sag=.25; $h.supports=2
        }
        2 { $h.phase='Drawing'; $h.raised=.63 }
        4 {
            $h.phase='Held'; $h.inMm=4; $h.contactInMm=.1; $h.operating=$true
            $h.button=$h.lamp=$h.motor='In'; $h.length=5.9
        }
        5 {
            $h.phase='Held'; $h.outMm=4; $h.contactOutMm=.3; $h.operating=$true
            $h.button=$h.lamp=$h.motor='Out'
        }
        6 {
            $h.phase='Held'; $h.releaseMm=4; $h.contactReleaseMm=.6
            $h.lamp='Release'; $h.cable=0; $h.attached=$false
        }
        7 {
            $h.tool='None'; $h.raised=0; $h.keys=$false; $h.drawn=$false
            $h.visible=$false; $h.cable=0; $h.attached=$false
        }
    }
    [pscustomobject]@{ mode='Walking'; paused=$false; crew=$true; both=$true; run='test'
        state='StateGame'; atMs=100*$i; me=5; pid=21; host=$true; hands=[pscustomobject]$h }
}
$criteria = @{ Rows=$rows; RequireHook=$true; RequireIn=$true; RequireOut=$true
    RequireNeutral=$true; RequireMotor=$true; RequireRelease=$true }
$result = Measure-HandsTrial @criteria
if ($result.samples -ne 7 -or !$result.stowed -or !$result.drawing -or $result.maxContactMm -ne .6) {
    throw 'Valid contact sequence rejected.'
}
foreach ($mutation in @(0,'swivelMm',15), @(1,'handMm',[double]::NaN), @(2,'visible',$false),
    @(3,'owner',8), @(3,'outMm',1), @(3,'motor','Out'), @(4,'frame',3), @(4,'loose',$true),
    @(4,'travelErrorMm',1), @(5,'contactReleaseMm',6), @(6,'attached',$true)) {
    $sample = $rows[$mutation[0]].hands
    $key = $mutation[1]
    $saved = $sample.$key
    $sample.$key = $mutation[2]
    $blocked = $false
    try { $null = Measure-HandsTrial @criteria } catch { $blocked = $true }
    finally { $sample.$key = $saved }
    if (!$blocked) { throw "Accepted an invalid $key." }
}
'PASS hand evidence scoring and 11 invalid traces'
$trace = Join-Path $root 'artifacts/HandsTraceFixture'
$null = New-Item -ItemType Directory -Path $trace -Force
$rows | ForEach-Object {
    [ordered]@{ run=$_.run; pid=$_.pid; owner=$_.me; atMs=$_.atMs+1; action='field'; data=$_ } |
        ConvertTo-Json -Compress -Depth 6
} | Set-Content -LiteralPath "$trace/Host.rescue.ndjson"
$criteria.Rows = @(Read-HandsTrial -Dir $trace -Role Host -FromMs 100 -ToMs 700)
$repeat = Measure-HandsTrial @criteria
if ($repeat.samples -ne 7 -or $repeat.maxPinMm -ne .3) { throw 'Trace replay lost samples' }
if (@(Read-HandsTrial -Dir $trace -Role Host -FromMs 300 -ToMs 500).Count -ne 3) { throw 'Wrong replay range' }
'PASS bounded equipment trace reader'
