#Requires -Version 7.2
# Hosted fixture. Never call Docker, Steam, the game, or any operator entrypoint.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot '../Native/Transaction.ps1')
. (Join-Path $PSScriptRoot 'Support.ps1')
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$id=[guid]::NewGuid().ToString('N')
$dir=Get-LabRun (Join-Path $root 'artifacts/live/lab-tests') $id
[void][IO.Directory]::CreateDirectory($dir)
$script:checks=0
function Assert-Check([bool]$Value) {
    if (!$Value) { throw "Unexpected result in lab test $script:checks." }
    $script:checks++
}
function Assert-Denied([scriptblock]$Action) {
    $denied=$false
    try { & $Action } catch { $denied=$true }
    Assert-Check $denied
}
foreach ($file in 'Prepare.ps1','Run.ps1','Support.ps1','../Native/Run.ps1','../Engine/Run-Cabin.ps1') {
    $errors=$null
    [void][Management.Automation.Language.Parser]::ParseFile((Resolve-Path "$PSScriptRoot/$file").Path,[ref]$null,[ref]$errors)
    Assert-Check ($errors.Count -eq 0)
}
Assert-LabEndpoint 'npipe:////./pipe/dockerDesktopLinuxEngine'
Assert-LabEndpoint 'npipe:////./pipe/docker_engine'
foreach ($bad in 'tcp://invalid.invalid:2375','ssh://example','npipe:////remote/pipe/docker_engine','npipe:////./pipe/docker_engine/other','') {
    Assert-Denied { Assert-LabEndpoint $bad }
}
$fake=[ordered]@{
    Name="/hillcrew-lab-$id"
    Config=@{Labels=@{'hillcrew.run'=$id};User='10001:10001'}
    HostConfig=@{NanoCpus=6000000000L;NetworkMode='none';Privileged=$false;CapDrop=@('ALL');SecurityOpt=@('no-new-privileges')}
    Mounts=@(@{Destination='/snapshot';RW=$false;Type='bind'},@{Destination='/fixture';RW=$false;Type='bind'})
} | ConvertTo-Json -Depth 7 | ConvertFrom-Json
Assert-LabContainer $fake $id
Assert-Check ((Get-LabCpuLimit '') -eq 6)
foreach ($n in 1..6) { Assert-Check ((Get-LabCpuLimit "$n") -eq $n) }
foreach ($n in '0','7','3.2','--cpus=1',' 3',"3`n") { Assert-Denied { Get-LabCpuLimit $n } }
Assert-Denied { Assert-LabContainer $fake $id '' 3 }
$limited=$fake|ConvertTo-Json -Depth 7|ConvertFrom-Json
$limited.HostConfig.NanoCpus=3000000000L
Assert-LabContainer $limited $id '' 3
Assert-Denied { Assert-LabContainer $fake ('c'*32) }
foreach ($change in @(
    {$test.Name='other'},{$test.Config.User='root'},{$test.Config.Labels.'hillcrew.run'='different'},
    {$test.HostConfig.NanoCpus=0},{$test.HostConfig.NetworkMode='bridge'},{$test.HostConfig.Privileged=$true},
    {$test.HostConfig.SecurityOpt=@()},{$test.HostConfig.CapDrop=@()},
    {$test.Mounts[0].RW=$true},{$test.Mounts[1].Type='volume'},
    {$test.Mounts[0].Destination='/extra'},{$test.Mounts+=$test.Mounts[0]}
)) {
    $test=$fake|ConvertTo-Json -Depth 7|ConvertFrom-Json
    & $change
    Assert-Denied { Assert-LabContainer $test $id }
}
$partner='b'*64
$guest=$fake|ConvertTo-Json -Depth 7|ConvertFrom-Json
$guest.Name+='-guest'
$guest | Add-Member -NotePropertyName Id -NotePropertyValue ('c'*64)
$guest.HostConfig.NetworkMode="container:$partner"
Assert-LabContainer $guest $id $partner
Assert-Denied { Assert-LabContainer $guest $id }
Assert-Denied { Assert-LabContainer $guest $id $guest.Id }
Assert-Denied { Assert-LabContainer $guest $id 'short' }
Assert-Denied { Assert-LabContainer $guest $id ('d'*64) }
Assert-Denied { Assert-LabContainer $fake $id $partner }
$guest.HostConfig.NetworkMode='host'
Assert-Denied { Assert-LabContainer $guest $id $partner }
$inventory=[ordered]@{}
$inputs='game/over the hill.exe','game/GameAssembly.dll','game/version.dll','dotnet/dotnet.exe',
    'game/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll','game/UserLibs/JoofOTHFramework.dll',
    'game/over the hill_Data/test.bundle','game/over the hill_Data/Plugins/x86_64/fixture.dll'
$stub=Join-Path $dir 'stub'
Set-LabFile $stub 'synthetic'
foreach ($name in $inputs) { $inventory[$name]=Get-LabSha $stub }
$file=Join-Path $dir 'inventory.json'
Set-LabFile $file ($inventory|ConvertTo-Json -Compress)
$cache=Join-Path $dir ('27598189-'+(Get-LabSha $file))
[void][IO.Directory]::CreateDirectory($cache)
[IO.File]::Copy($file,"$cache/inventory.json")
Assert-Denied { Assert-LabSnapshot $cache }
foreach ($name in $inputs) {
    $path=Join-Path $cache $name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::Copy($stub,$path)
}
Assert-LabSnapshot $cache
$checked=@{}
Assert-LabSnapshot $cache -FieldAssets $checked
$bulkName='game/over the hill_Data/test.bundle'
if ($checked.Count -ne 1 -or !$checked.Contains($bulkName)) { throw 'Field cache must contain only bulk assets.' }
Assert-LabSnapshot $cache -FieldAssets $checked
[IO.File]::WriteAllText("$cache/$bulkName",'changed size')
Assert-Denied { Assert-LabSnapshot $cache -FieldAssets $checked }
[IO.File]::WriteAllText("$cache/$bulkName",'synthetic')
Assert-LabSnapshot $cache -FieldAssets $checked
[IO.File]::WriteAllText($path,'changed')
Assert-Denied { Assert-LabSnapshot $cache -FieldAssets $checked }
Assert-Denied { Assert-LabSnapshot $cache }
[IO.File]::WriteAllText($path,'synthetic')
Set-LabFile "$cache/other.txt" 'extra'
Assert-Denied { Assert-LabSnapshot $cache }
[IO.File]::AppendAllText("$cache/inventory.json",' ')
Assert-Denied { Assert-LabSnapshot $cache }
Assert-Check ((Get-LabResult $id $dir 'Boot').Status -ceq 'UNRUN')
Set-LabFile "$dir/events.jsonl" 'invalid'
Assert-Check ((Get-LabResult $id $dir 'Boot').Status -ceq 'FAIL')
$running = @{ Running=$true; OOMKilled=$false; ExitCode=0 }
$ended = @{ Running=$false; OOMKilled=$false; ExitCode=9 }
Assert-Check ((Get-LabOutcome @('PASS','PASS') $true $running).State -ceq 'PASS')
Assert-Check ((Get-LabOutcome 'PASS' $false $running).Reason -ceq 'timeout')
Assert-Check ((Get-LabOutcome @('PASS','UNRUN') $true $running).Reason -ceq 'missing-evidence')
$early = Get-LabOutcome @('UNRUN','UNRUN') $false $ended
Assert-Check ($early.Reason -ceq 'player-exited' -and $early.ExitCode -eq 9 -and $early.State -ceq 'UNRUN')
Assert-Check ((Get-LabOutcome 'PASS' $true $ended).State -ceq 'FAIL')
Assert-Check ((Get-LabOutcome 'FAIL' $false $ended).State -ceq 'FAIL')
$waiting=Get-LabOutcome 'UNRUN' $false $running
$failed=Get-LabOutcome 'FAIL' $true $running
$good=Get-LabOutcome 'PASS' $true $running
Assert-Check ((Get-LabSummaryOutcome @($waiting,$early) UNRUN).Reason -ceq 'player-exited')
$broken=Get-LabSummaryOutcome @($waiting,$early) FAIL
Assert-Check ($broken.State -ceq 'FAIL' -and $broken.ExitedPlayer -eq 2 -and
    $broken.ExitCode -eq 9 -and $broken.Reason -ceq 'player-exited')
Assert-Check ((Get-LabSummaryOutcome @($good,$failed) UNRUN).State -ceq 'FAIL')
Assert-Check ((Get-LabSummaryOutcome @($good,$waiting) UNRUN).State -ceq 'UNRUN')
Assert-Check ((Get-LabSummaryOutcome @($good,$good) PASS).State -ceq 'PASS')
Assert-Check ((Get-LabSummaryOutcome @($good,$good) FAIL).State -ceq 'FAIL')
Assert-Check ((Get-LabSummaryOutcome @($good)).State -ceq 'PASS')
Assert-Denied { Get-LabSummaryOutcome @($good,$good) }
Assert-Denied { Get-LabSummaryOutcome @($good,$good) 'unknown' }
$ended.OOMKilled=$true
Assert-Check ((Get-LabOutcome 'UNRUN' $false $ended).Reason -ceq 'out-of-memory')
Assert-Denied { Get-LabOutcome 'PASS' $true @{} }
Assert-Denied { Get-LabOutcome 'unknown' $true $running }
$build=Join-Path $dir 'build'
$prior=$env:HILLCREW_CABIN_LAB
try {
    $env:HILLCREW_CABIN_LAB='0'
    & "$PSScriptRoot/../Engine/Build.ps1" -OutDir $build *> "$dir/build.log"
} finally { $env:HILLCREW_CABIN_LAB=$prior }
$assembly=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $build 'HillCrew.EngineTests.dll'))
Assert-Check ($assembly.Name -ceq 'HillCrew.EngineTests')
Assert-Check (@(Get-ChildItem -LiteralPath $build -File -Filter '*.dll').Count -eq 1)
Assert-Check (@(Get-ChildItem -LiteralPath "$build/plugin" -File -Filter '*.dll').Name -ceq 'HillCrew.dll')
# The optional assembly reuses the same release plugin. Compile both forms
# here without starting Unity, Docker, the private launcher or a player.
& "$PSScriptRoot/../Engine/Test-Cabin.ps1"
try {
    $env:HILLCREW_CABIN_LAB='1'
    & "$PSScriptRoot/../Engine/Build.ps1" -PluginPath "$build/plugin/HillCrew.dll" -OutDir "$dir/cabin" *> "$dir/cabin.log"
} finally { $env:HILLCREW_CABIN_LAB=$prior }
$type='CabinEngine'
Assert-Check (![Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$build/HillCrew.EngineTests.dll")).Contains($type))
Assert-Check ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$dir/cabin/HillCrew.EngineTests.dll")).Contains($type))
"PASS $script:checks lab safety and isolated compilation checks"
