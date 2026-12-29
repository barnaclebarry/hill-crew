#Requires -Version 7.2
# All runs the same checks locally as the two independent hosted jobs.
[CmdletBinding()]
param([ValidateSet('All','Package','Fixtures')][string]$Slice='All')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on Windows.' }
. (Join-Path $PSScriptRoot 'Parallel/Runner.ps1')
$jobs = [Math]::Min(8,[Environment]::ProcessorCount)
if ($env:HILLCREW_JOBS) {
    if ($env:HILLCREW_JOBS -notmatch '^(?:[1-9]|10)$') { throw 'HILLCREW_JOBS must be an integer from 1 to 10.' }
    $jobs = [int]$env:HILLCREW_JOBS
}
$pwsh = Join-Path $PSHOME 'pwsh.exe'
$legacy = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
$scriptArgs = @('-NoProfile','-NonInteractive','-File')
# These use independent scratch paths and can share the local worker pool
# with the read-only checks on the staged package.
$fixtures = [ordered]@{
    # Give the longest synthetic Git checks a slot on smaller hosted runners.
    Team     = 'tools/Team/Test.ps1'
    Duo      = 'live/Duo/Test.ps1'
    Field    = 'live/Local/Proof/Test.ps1'
    Panes    = 'live/Local/Panes/Test.ps1'
    Fleet    = 'live/Local/Proof/Test-Fleet.ps1'
    Garage   = 'tests/Runtime/Test-FleetStage.ps1'
    Route    = 'live/Local/Proof/Test-Route.ps1'
    LampWalk       = 'live/Local/Proof/Test-LampWalk.ps1'
    StepLatency    = 'live/Local/Proof/Test-StepLatency.ps1'
    SessionCost    = 'live/Local/Proof/Test-SessionCost.ps1'
    WheelScreens   = 'live/Local/Proof/Test-WheelScreens.ps1'
    FleetDrive     = 'live/Local/Proof/Test-FleetDrive.ps1'
    FleetExit      = 'live/Local/Proof/Test-FleetDeparture.ps1'
    PassengerBrake = 'live/Local/Proof/Test-PassengerBrake.ps1'
    FieldCases     = 'tools/Parallel/Test-FieldCases.ps1'
    BankPath       = 'live/Local/Proof/Test-BankPath.ps1'
    TrailRoad      = 'live/Local/Proof/TrailChecks.ps1'
    MapZoom        = 'live/Local/Proof/MapZoomChecks.ps1'
    OrderlyExit    = 'tools/Parallel/Test-OrderlyExit.ps1'
    CabinAudio = 'live/Local/Proof/Test-Radio.ps1'
    Repair   = 'live/Local/Proof/Test-Repair.ps1'
    WorkProof = 'tools/Parallel/Test-Together.ps1'
    Push     = 'live/Local/Proof/Test-Panel.ps1'
    TwoHands = 'live/Local/Proof/Test-PairedShove.ps1'
    TreeReuse = 'live/Local/Proof/Test-RepeatTree.ps1'
    RolledTarget = 'live/Local/Proof/Test-RollSetup.ps1'
    MovingMap = 'tests/Hooks/MapDrive.Tests.ps1'
    Motion   = 'tests/Foot/Test-MotionTrial.ps1'
    Cabin    = 'tests/Foot/Test-CabinWalk.ps1'
    Controls = 'tests/Foot/Test-Controls.ps1'
    Picker   = 'tests/Hooks/PickerTrial.Tests.ps1'
    Carry    = 'tests/Hooks/CarryUse.Tests.ps1'
    Views    = 'tests/Seats/Views/Test-ViewTrial.ps1'
    Solo     = 'live/Solo/Test.ps1'
    Native   = 'live/Native/Test.ps1'
    Paired   = 'live/Paired/Test.ps1'
    Trip     = 'live/Native/Test-Trip.ps1'
    Probe    = 'live/Probe/Test.ps1'
    People   = 'live/People/Test.ps1'
    Rigging  = 'live/Rigging/Test.ps1'
    Parallel = 'tools/Parallel/Test.ps1'
    Candidate = 'tools/Parallel/Test-Candidate.ps1'
    ReleaseNotes = 'tools/Parallel/Test-ReleaseNotes.ps1'
    GameBuild = 'tools/Parallel/Test-GameBuild.ps1'
    Recovery = 'tools/Parallel/Test-Recovery.ps1'
    Continuation = 'tools/Parallel/Test-Continuation.ps1'
    Traverse = 'tests/Foot/Test-Traversal.ps1'
    MotorRange = 'tests/Hooks/Test-MotorRange.ps1'
    Character = 'tests/Foot/CharacterChecks.ps1'
    Hands = 'tests/Runtime/Test-Hands.ps1'
    FieldDigest = 'tools/Parallel/Test-Field.ps1'
    FieldReceipts = 'tools/Parallel/Test-FieldReceipts.ps1'
    Evidence = 'live/Evidence/Test.ps1'
    Lab      = 'live/Lab/Test.ps1'
}
$recordings = [ordered]@{
    Engine = 'live/Evidence/recorded/Engine.json'
    Solo   = 'live/Evidence/recorded/Solo.json'
}
$required = @()
if ($Slice -ne 'Package') {
    $required += $fixtures.Values
    $required += $recordings.Values
}
if ($Slice -ne 'Fixtures') { $required += 'sprint/Check-Contract.ps1','tools/Test-Installer.ps1' }
$missing = @($required | Where-Object { ![IO.File]::Exists((Join-Path $root $_)) })
if ($missing.Count) { throw "Missing mandatory CI files: $($missing -join ', ')" }

function Write-CrewRecordedComparison([string]$BuildFile) {
    $record = (Get-Content -LiteralPath $BuildFile -Raw | ConvertFrom-Json).recorded
    $status = if ($record.samePlugin) { 'plugin hash matches' } else { 'different plugin' }
    foreach ($key in $recordings.Keys) {
        Write-Output "RECORDED $key | $status | no fresh live test"
    }
}

function Invoke-CrewPackageChecks([object[]]$Alongside = @()) {
    $result = & ./tools/Stage.ps1
    $package = $result.PluginPackage
    & ./tools/Test-Release.ps1 -Path $package -ExpectedRevision $result.Revision | Out-Null
    Write-Output "PASS $($result.Assertions) offline assertions for $($result.Revision)"
    $publish = Join-Path $root 'artifacts/publish'
    [void][IO.Directory]::CreateDirectory($publish)
    $names = 'HillCrew-win-x64.zip','HillCrew-source.zip','Install-HillCrew.cmd','BUILD.json','QUICKSTART.md'
    [IO.File]::Copy($package,(Join-Path $publish $names[0]),$true)
    [IO.File]::Copy($result.SourcePackage,(Join-Path $publish $names[1]),$true)
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($name in $names[2..4]) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),(Join-Path $publish $name),$true)
        }
    } finally { $zip.Dispose() }
    Write-CrewRecordedComparison (Join-Path $publish 'BUILD.json')

    # The linked program runs 12 deterministic trips per driver. Require both
    # summaries so a fallback to the short default run cannot pass this gate.
    $checks = @(
        @{
            Name='Stress'; Executable=$sdk
            Arguments=@('tests/Linked/bin/Release/net6.0/Linked.Tests.dll','--stress','12','748221')
            Pattern=(Get-CrewSuitePatterns)['Linked']
            Required=@('(?m)^PASS P1 driving seed 748221, 12 trips,','(?m)^PASS P2 driving seed 749647, 12 trips,')
        }
        @{
            Name='Installer'; Executable=$legacy
            # ProcessStartInfo otherwise passes PowerShell 7 modules to Windows PowerShell 5.1.
            Environment=@{ PSModulePath=(Join-Path (Split-Path -Parent $legacy) 'Modules') }
            Arguments=@('-NoProfile','-NonInteractive','-ExecutionPolicy','RemoteSigned','-File',
                        'tools/Test-Installer.ps1','-Assets',$publish,'-Tools',$tools)
            Pattern='(?m)^PASS (\d+) Windows installer checks'
        }
        @{
            Name='Contract'; Arguments=$scriptArgs + 'sprint/Check-Contract.ps1'; Pattern=$null
            Required=@('(?m)^Contract compiled\.')
        }
    )
    Invoke-CrewBatch @batch -Tasks ($checks + $Alongside)
    $rows = foreach ($name in $names) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $publish $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $name"
    }
    $manifest = 'SHA256SUMS.txt'
    [IO.File]::WriteAllText((Join-Path $publish $manifest),($rows -join [char]10)+[char]10,[Text.UTF8Encoding]::new($false))
    $actual = @(Get-ChildItem -LiteralPath $publish -Force | ForEach-Object { $_.Name })
    if (Compare-Object ($names + $manifest) $actual -CaseSensitive) { throw 'Unexpected publish directory contents.' }
    Write-Output "PASS 24 extended linked trips and six release assets in $publish"
}

function Get-CrewFixtureTasks($scripts) {
    foreach ($fixture in $scripts.GetEnumerator()) {
        $arguments=$scriptArgs + $fixture.Value
        # Runtime is part of the required package checks. Only the separate
        # mesh projection and live-observer replay belong in the fixture job.
        if ($fixture.Key -ceq 'Hands') { $arguments+='-Built' }
        @{
            Name=$fixture.Key; Arguments=$arguments; Pattern=$null
            Required=@('(?m)^PASS\b')
        }
    }
}

$batch = @{
    Executable=$pwsh; Root=$root; Jobs=$jobs; Brief=$true
    LogDir=(Join-Path $root "artifacts/parallel/CI-$Slice-$([guid]::NewGuid().ToString('N'))")
}
$before = @{}
Push-Location -LiteralPath $root
try {
    $revision = git --no-optional-locks rev-parse HEAD
    if ($LASTEXITCODE -or !$revision) { throw 'Missing Git revision.' }
    $changes = git --no-optional-locks status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'CI requires a clean checkout.' }
    # Hosted slices have separate checkouts. Locally both reuse the prepared
    # worktree tools without a global install or persisting PATH in the runner.
    & ./tools/Prepare-Build.ps1 -Sdk -LoaderReferences
    $tools = & ./tools/ToolPath.ps1
    $dotnet = Join-Path $tools 'dotnet'
    $sdk = Join-Path $dotnet 'dotnet.exe'
    if (![IO.File]::Exists($sdk)) { throw 'Prepared SDK executable missing.' }
    $settings = @{
        DOTNET_ROOT=$dotnet; DOTNET_ROOT_X64=$dotnet; DOTNET_MULTILEVEL_LOOKUP='0'
        DOTNET_CLI_HOME=(Join-Path $root 'artifacts/cli')
        DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'; DOTNET_NOLOGO='1'
        PATH="$dotnet$([IO.Path]::PathSeparator)$env:PATH"
    }
    foreach ($key in $settings.Keys) {
        $before[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')
    }
    Write-Output "CI $Slice ($jobs workers) logs at $($batch.LogDir)"
    switch ($Slice) {
        'Package'  { Invoke-CrewPackageChecks }
        'Fixtures' { Invoke-CrewBatch @batch -Tasks @(Get-CrewFixtureTasks $fixtures) }
        'All'      { Invoke-CrewPackageChecks -Alongside @(Get-CrewFixtureTasks $fixtures) }
    }
    if ($Slice -ne 'Package') { Write-Output "PASS $($fixtures.Count) fixture scripts" }
    $changes = git --no-optional-locks status --porcelain
    if ($LASTEXITCODE -or $changes -or (git rev-parse HEAD) -cne $revision) { throw 'Checkout changed during verification.' }
} finally {
    foreach ($key in $before.Keys) { [Environment]::SetEnvironmentVariable($key,$before[$key],'Process') }
    Pop-Location
}
