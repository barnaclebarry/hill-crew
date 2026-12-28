#Requires -Version 7.2
# Revalidate receipts without launching a game, the lab or a network request.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Continuation.ps1"
. "$PSScriptRoot/FieldCases.ps1"
$testRoot=Join-Path $PSScriptRoot "../../artifacts/parallel/continue-$([guid]::NewGuid().ToString('N'))"
$first='a'*32
$next='b'*32
$dir=Join-Path $testRoot "artifacts/candidates/$first"
$dest=Join-Path $testRoot "artifacts/candidates/$next"
$null=[IO.Directory]::CreateDirectory($dir)
$null=[IO.Directory]::CreateDirectory($dest)
$scope='revision|image|build|True|True|True|65|dll'
$init=New-CrewContinuation $testRoot '' $scope
$state=New-CrewContinuation $testRoot $first $scope
$cases=0
function Assert-Refused([scriptblock]$Action) {
    try { $null=& $Action } catch { $script:cases++; return }
    throw 'Unverified receipt or selector was accepted.'
}
foreach ($bad in '../a','me',('a'*33),('a'*31),('d'*32)) {
    Assert-Refused { New-CrewContinuation $testRoot $bad $scope }
}
foreach ($route in 'Field','CI','../Field','Climb-Host.txt','Lab') {
    Assert-Refused { Restore-CrewRoute $state $route $dest }
}
foreach ($route in 'Controls-Full-Host','Controls-Picker-Guest','Drive-Guest','Anchor-Host','TowQ-Guest',
        'TowE-Host','Traverse-Guest','Cutoff-Guest','Climb-Host','Repair-Host','Repair-Guest') {
    $file=Join-Path $dir "$route.log"
    [IO.File]::WriteAllText($file,'{"status":"PASS"}')
    [IO.File]::WriteAllText("$dir/$route.ok.tmp",'interrupted')
    if (Restore-CrewRoute $state $route $dest) { throw 'Missing receipt received credit.' }
    Save-CrewRoute $init $route $dir
    if (Restore-CrewRoute $init $route $dest) { throw 'Default fresh run reused a report.' }
    $other=New-CrewContinuation $testRoot $first "$scope-other"
    Assert-Refused { Restore-CrewRoute $other $route $dest }
    if (!(Restore-CrewRoute $state $route $dest) -or
        (Get-FileHash "$dest/$route.log").Hash -cne (Get-FileHash $file).Hash) { throw 'Missing restored log.' }
    Assert-Refused { Restore-CrewRoute $state $route $dest }
    Save-CrewRoute $state $route $dest
    $again=New-CrewContinuation $testRoot $next $scope
    [IO.File]::AppendAllText("$dest/$route.log",'altered')
    Assert-Refused { Restore-CrewRoute $again $route $testRoot }
    $cases+=3
}
if ($state.restored.Count -ne 11) { throw 'Continuation count.' }
# Feature sessions may also continue. They never read from the baseline folder.
$group=Join-Path $testRoot "artifacts/field-cases/$first"
$rechecked=Join-Path $testRoot "artifacts/field-cases/$next"
$null=[IO.Directory]::CreateDirectory($group)
$null=[IO.Directory]::CreateDirectory($rechecked)
$plugin='b'*64
$commit='c'*40
$key="feature-v1|$commit|$plugin"
$features=New-CrewContinuation $testRoot $first $key -FieldCases
foreach ($invalid in 'Survey-Host','RollQ-Host','Swim-Third','Roof-guest','Repair-Host','../Roof-Guest') {
    Assert-Refused { Restore-CrewRoute $features $invalid $rechecked }
}
$runner=Join-Path $PSScriptRoot '../Test-FieldCases.ps1'
Assert-Refused { & $runner -Case Roof -ResumeFrom $first -Plugin $plugin }
Assert-Refused { Assert-CrewFeatureContinuation $first $true '' 2 }
Assert-Refused { Assert-CrewFeatureContinuation $first $true $plugin 1 }
Assert-CrewFeatureContinuation $first $true $plugin 2
Assert-CrewFeatureContinuation '' $true '' 1
foreach ($name in 'Roof-Host','Swim-Guest','RollQ-Guest') {
    [IO.File]::WriteAllText("$group/$name.log","pending $name")
    if (Restore-CrewRoute $features $name $rechecked) { throw 'Missing receipt reused.' }
    Save-CrewRoute $features $name $group
    Assert-Refused { Restore-CrewRoute $state $name $rechecked }
    foreach ($changed in $key.Replace('c'*40,'e'*40),$key.Replace('b'*64,'d'*64)) {
        $different=New-CrewContinuation $testRoot $first $changed -FieldCases
        Assert-Refused { Restore-CrewRoute $different $name $rechecked }
    }
    if (!(Restore-CrewRoute $features $name $rechecked) -or
        [IO.File]::ReadAllText("$rechecked/$name.log") -cne "pending $name") {throw 'Feature restore changed input.'}
    [IO.File]::AppendAllText("$group/$name.log",'changed')
    Assert-Refused { Restore-CrewRoute $features $name $dest }
    $cases+=2
}
if ($features.restored.Count -ne 3) {throw 'Feature continuation count.'}
"PASS $cases continuation checks across baseline and feature trips."
