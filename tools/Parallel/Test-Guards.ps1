#Requires -Version 7.2
# Synthetic cache and Git index only. Do not prepare or mutate the real shared tools.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Guards.ps1')
. (Join-Path $PSScriptRoot 'Runner.ps1')
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$area = Join-Path $root "artifacts/parallel/guards-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($area)

# Coordinate by files, not elapsed time. The first process holds the lock during
# population. The second must observe contention and then reuse only the final tree.
$race = @'
$ErrorActionPreference = 'Stop'
. $env:CREW_GUARDS
$dir = $PWD.Path
function Wait-CrewSignal([string]$Signal) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (![IO.File]::Exists((Join-Path $dir $Signal))) {
        if ($clock.Elapsed.TotalSeconds -gt 10) { throw "No signal $Signal" }
        Start-Sleep -Milliseconds 20
    }
}
if ($env:CREW_ROLE -eq 'Writer') {
    $handle = Open-CrewCacheLock $dir
    try {
        Initialize-CrewToolDirectory $dir 'tool' {
            param($stage,$fresh)
            if (!$fresh) { throw 'Expected a cold cache.' }
            [IO.File]::WriteAllText((Join-Path $stage 'data'),'partial')
            [IO.File]::WriteAllText((Join-Path $dir 'started'),'')
            Wait-CrewSignal 'contended'
            [IO.File]::WriteAllText((Join-Path $stage 'data'),'ready')
        }
    } finally { $handle.Dispose() }
} else {
    Wait-CrewSignal 'started'
    if (Test-Path -LiteralPath './tool') { throw 'Premature cache publication.' }
    $reason = ''
    try { (Open-CrewCacheLock $dir -TimeoutSeconds 0).Dispose() } catch { $reason = $_.Exception.Message }
    if ($reason -notmatch '^Timed out waiting') { throw "Expected lock contention. $reason" }
    [IO.File]::WriteAllText((Join-Path $dir 'contended'),'')
    $handle = Open-CrewCacheLock $dir -TimeoutSeconds 10
    try {
        Initialize-CrewToolDirectory $dir 'tool' {
            param($stage,$fresh)
            if ($fresh -or [IO.File]::ReadAllText((Join-Path $stage 'data')) -cne 'ready') {
                throw 'Expected a completed warm cache.'
            }
        }
    } finally { $handle.Dispose() }
}
'PASS cache guard'
'@
$tasks = foreach ($role in 'Writer','Reader') {
    @{
        Name=$role; Pattern=$null; Required=@('(?m)^PASS cache guard')
        Environment=@{CREW_ROLE=$role; CREW_GUARDS=(Join-Path $PSScriptRoot 'Guards.ps1')}
        Arguments=@('-NoProfile','-NonInteractive','-Command',$race)
    }
}
Invoke-CrewBatch -Tasks $tasks -Root $area -Executable (Join-Path $PSHOME 'pwsh.exe') -Jobs 2 -TimeoutSeconds 25 -LogDir $area | Out-Null

$reason = ''
$lock = Open-CrewCacheLock $area -TimeoutSeconds 0
try {
    Initialize-CrewToolDirectory $area 'broken' { throw 'synthetic interruption' }
} catch { $reason = $_.Exception.Message }
finally { $lock.Dispose() }
if ($reason -ne 'synthetic interruption' -or (Test-Path -LiteralPath (Join-Path $area 'broken')) -or
    (Get-ChildItem -LiteralPath $area -Force -Directory -Filter '.prepare-*')) { throw 'Failed setup left a partial installation.' }

# Exercise both switches together in a source-bundle layout. Only the scratch
# copy gets the synthetic ZIP checksums. Never fetch an archive on a cache miss.
function Test-CrewPreparation {
    function Invoke-WebRequest { throw 'No downloads in the test fixture.' }
    $copy = Join-Path $area 'bundle/tools'
    $cache = Join-Path $area 'bundle/artifacts/tools'
    [void][IO.Directory]::CreateDirectory("$copy/Parallel")
    [void][IO.Directory]::CreateDirectory($cache)
    Copy-Item -LiteralPath "$PSScriptRoot/Guards.ps1" -Destination "$copy/Parallel"
    Copy-Item -LiteralPath "$root/tools/ToolPath.ps1" -Destination $copy
    $recipe = Get-Content -LiteralPath "$root/tools/Prepare-Build.ps1" -Raw
    $archives = @{
        SHA512 = @('dotnet-sdk-6.0.428-win-x64.zip','dotnet.exe','sdk/6.0.428/dotnet.dll','sdk/6.0.428/MSBuild.dll')
        SHA256 = @('MelonLoader-0.7.3-x64.zip','MelonLoader/net6/MelonLoader.dll','MelonLoader/net6/0Harmony.dll',
            'MelonLoader/net6/Il2CppInterop.Runtime.dll','MelonLoader/net6/Mono.Cecil.dll',
            'MelonLoader/net6/MonoMod.Utils.dll','MelonLoader/net6/MonoMod.RuntimeDetour.dll')
    }
    foreach ($algo in $archives.Keys) {
        $files = $archives[$algo]
        $path = Join-Path $cache $files[0]
        $zip = [IO.Compression.ZipFile]::Open($path,'Create')
        try { foreach ($file in $files[1..($files.Length-1)]) { [void]$zip.CreateEntry($file) } }
        finally { $zip.Dispose() }
        $hash = (Get-FileHash -LiteralPath $path -Algorithm $algo).Hash
        $recipe = $recipe -replace "'[a-f0-9]{$($hash.Length)}'", "'$hash'"
    }
    Set-Content -LiteralPath "$copy/Prepare-Build.ps1" -Value $recipe
    & "$copy/Prepare-Build.ps1" -Sdk -LoaderReferences | Out-Null
    & "$copy/Prepare-Build.ps1" -Sdk -LoaderReferences | Out-Null
    if (![IO.File]::Exists("$cache/dotnet/sdk/6.0.428/MSBuild.dll") -or
        @(Get-ChildItem "$cache/loader-0.7.3/*.dll").Count -ne 6) { throw 'Incomplete cold or warm preparation.' }
    $bad = "$cache/loader-0.7.3/0Harmony.dll"
    [IO.File]::WriteAllText($bad,'unexpected')
    $why = ''
    try { & "$copy/Prepare-Build.ps1" -LoaderReferences | Out-Null } catch { $why = $_.Exception.Message }
    if ($why -notmatch '^Unexpected reference contents') { throw 'Altered cached reference accepted.' }
    (Open-CrewCacheLock $cache -TimeoutSeconds 0).Dispose()
}
Test-CrewPreparation

# Force-add both allowed and prohibited files to exercise the actual release gate.
if ($env:GIT_DIR -or $env:GIT_WORK_TREE -or $env:GIT_INDEX_FILE -or $env:GIT_COMMON_DIR) {
    throw 'Run without Git directory overrides.'
}
$repo = Join-Path $area 'index'
git init --quiet $repo
if ($LASTEXITCODE) { throw 'Cannot create synthetic Git repository.' }
Copy-Item -LiteralPath (Join-Path $root '.gitignore') -Destination $repo
function Add-CrewFixtureFiles([string[]]$Paths) {
    foreach ($path in $Paths) {
        $file = Join-Path $repo $path
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
        [IO.File]::WriteAllText($file,'synthetic')
    }
    git -C $repo add --force -- @Paths
    if ($LASTEXITCODE) { throw 'Cannot stage synthetic files.' }
}
Add-CrewFixtureFiles @('PLAYBOOK.md','config/HillCrew.json','live/Evidence/anchors/engine.json',
    'live/Evidence/anchors/solo.json','tests/fixtures/example.json')
Assert-CrewSourceIndex $repo
$private = @('Player1.save','nested/summary.json','nested/inventory.json','events.jsonl','Player.log',
    'depart.txt','nested/depart-armed.txt','nested/scripted-slot.txt','restored.txt','lease.json','backup/data')
Add-CrewFixtureFiles $private
$blocked = git -C $repo ls-files --cached --ignored --exclude-from=.gitignore
if ($LASTEXITCODE -or (Compare-Object $private $blocked)) { throw 'Unexpected private file rules.' }
$reason = ''
try { Assert-CrewSourceIndex $repo } catch { $reason = $_.Exception.Message }
if ($reason -notmatch '^Source release refused') { throw 'Force-added private files passed staging.' }
Write-Output 'PASS cache exclusion, atomic publication, interrupted setup and source release privacy.'
