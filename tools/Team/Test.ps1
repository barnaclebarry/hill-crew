#Requires -Version 7.2
# Synthetic local repos only. All fixtures live under ignored artifacts/.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:GIT_DIR -or $env:GIT_WORK_TREE -or $env:GIT_INDEX_FILE -or $env:GIT_COMMON_DIR) {
    throw 'Use a clean shell without Git directory overrides.'
}
$watch = [Diagnostics.Stopwatch]::StartNew()
$cmd = Join-Path $PSScriptRoot 'Wave.ps1'
$output = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../artifacts'))
$fixture = Join-Path $output "team test $([guid]::NewGuid().ToString('N').Substring(0,8))"
$main = Join-Path $fixture 'main'
$plan = Join-Path $fixture 'plan.json'
$script:passed = 0
function Assert-Case($Ok, $Label) {
    if (!$Ok) { throw "FAILED $Label" }
    $script:passed++
}
function Assert-Refused([scriptblock]$Call, $Pattern) {
    try { $null = & $Call } catch {
        if ($_.Exception.Message -notmatch $Pattern) { throw }
        $script:passed++
        return
    }
    throw "Expected refusal matching '$Pattern'."
}
function Invoke-FixtureGit {
    & git -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgSign=false @args
    if ($LASTEXITCODE) { throw "Fixture git $args failed." }
}
function Add-FixtureCommit($Path,$Value) {
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent (Join-Path $PWD $Path)))
    Set-Content -LiteralPath $Path -Value $Value
    Invoke-FixtureGit add -- $Path
    Invoke-FixtureGit commit --quiet -m fixture
    Invoke-FixtureGit rev-parse HEAD
}
function Set-FixturePlan($Lanes) {
    ConvertTo-Json -InputObject $Lanes -Depth 5 | Set-Content -LiteralPath $plan
}
function Start-Fixture($Name) {
    & $cmd Start -Wave $Name -Plan $plan -Base $base
}
function New-FixtureBoard($Name) {
    $board = Join-Path $main ".git/team-waves/$Name"
    [void][IO.Directory]::CreateDirectory($board)
    $json = [ordered]@{origin=$main;base=$base;lanes=@($a,$b)} | ConvertTo-Json -Depth 8
    [IO.File]::WriteAllText((Join-Path $board 'wave.json'),$json)
}
function Write-FixtureResult($Id,$Sha,$Result='Pass',$File='artifacts/check.log') {
    & $cmd Ready -Wave demo -Lane $Id -Reviewed $Sha -Verdict $Result -Test 'synthetic smoke' -Log $File
}
function New-FixtureLog {
    [void](New-Item -ItemType Directory -Path artifacts -Force)
    Set-Content -LiteralPath artifacts/check.log -Value 'test evidence'
}

[void][IO.Directory]::CreateDirectory($main)
Push-Location -LiteralPath $main
try {
    Invoke-FixtureGit init -q -b master
    $base = Add-FixtureCommit '.gitignore' 'artifacts/'
    Invoke-FixtureGit update-ref refs/remotes/origin/master $base
    $a = @{lane='one';task='First task';paths=@('src/One','tests/One')}
    $b = @{lane='two';task='Second task';paths=@('src/Two','docs/Two.md')}
    $plans=@(Get-ChildItem -Path "$PSScriptRoot/../../sprint/waves/*.json" -File)
    Assert-Case ($plans.Count -ge 7) 'Expected all release templates'
    foreach ($example in $plans) {
        $preview=@(& $cmd Preview -Wave $example.BaseName -Plan $example.FullName)
        Assert-Case ($preview.Count -eq 3 -and @($preview | Where-Object { !$_.Paths.Count -or !$_.Task }).Count -eq 0) 'Team plan'
        Assert-Case (!(Test-Path ".git/team-waves/$($example.BaseName)")) 'Preview wrote a board'
    }
    Set-FixturePlan @($a,@{lane='two';task='overlap';paths=@('src/one/File.cs')})
    Assert-Refused { & $cmd Preview -Wave demo -Plan $plan } 'overlap'
    Set-FixturePlan @($a)
    Assert-Refused { Start-Fixture demo } '2 to 6'
    Set-FixturePlan @($a,$a)
    Assert-Refused { Start-Fixture demo } 'Duplicate'
    Set-FixturePlan @($a,$b)
    Assert-Refused { Start-Fixture '../demo' } 'Invalid name'
    foreach ($bad in '../src','src/../other','C:/src','src/*.cs','src//Two','.git/config') {
        Set-FixturePlan @($a,@{lane='two';task='bad';paths=@($bad)})
        Assert-Refused { Start-Fixture demo } 'Invalid owned path'
    }
    Set-FixturePlan @($a,@{lane='two';task='overlap';paths=@('SRC/one/files')})
    Assert-Refused { Start-Fixture demo } 'overlap'
    Set-FixturePlan @($a,$b)
    Assert-Refused { & $cmd Start -Wave demo -Plan $plan -Base $base.Substring(0,8) } 'full local'
    Invoke-FixtureGit branch team/busy/two
    Assert-Refused { Start-Fixture busy } 'Branch conflict'
    Assert-Case (!(Test-Path ../hc-busy-one)) 'preflight all branches before allocation'
    [void](New-Item -ItemType Directory -Path ../hc-existing-two)
    Set-Content ../hc-existing-two/keep.txt 'do not overwrite'
    Assert-Refused { Start-Fixture existing } 'Occupied'
    Assert-Case ((Get-Content ../hc-existing-two/keep.txt) -eq 'do not overwrite') 'preserve occupied directory'
    Set-Content untracked.txt 'dirty'
    Assert-Refused { Start-Fixture demo } 'Dirty'
    Remove-Item -LiteralPath ./untracked.txt
    New-FixtureBoard 'missing'
    Set-Content .git/team-waves/missing/allocated $base
    Assert-Refused { Start-Fixture missing } 'Missing allocated'
    New-FixtureBoard 'wrong'
    Invoke-FixtureGit worktree add --quiet -b unexpected ../hc-wrong-one $base
    Assert-Refused { Start-Fixture wrong } 'Unexpected worktree'
    New-FixtureBoard 'recover'
    Invoke-FixtureGit worktree add --quiet -b team/recover/one ../hc-recover-one $base
    Assert-Case (@(Start-Fixture recover).Count -eq 2) 'resume after interruption between worktrees'
    $work = @(Start-Fixture demo)
    Assert-Case ($work.Count -eq 2 -and $work[0].Branch -ceq 'team/demo/one') 'two lanes'
    Assert-Case ((Get-Content -Raw -LiteralPath $work[1].Prompt).Contains($base)) 'private prompt includes pin'
    Assert-Case ((Get-Content -Raw -LiteralPath $work[0].Prompt).Contains($work[0].Dir)) 'prompt includes worktree'
    Assert-Case (!(Invoke-FixtureGit status --porcelain)) 'coordinator clean'
    Assert-Case (@(Start-Fixture demo).Count -eq 2) 'idempotent start'
    Set-FixturePlan @($b,$a)
    Assert-Refused { Start-Fixture demo } 'Different plan'
    Set-FixturePlan @($a,$b)
    Assert-Refused { & $cmd Verify -Wave demo } 'Unverified'
    Set-Location -LiteralPath $work[0].Dir
    $first = Add-FixtureCommit 'src/One/space ü.txt' 'first'
    New-FixtureLog
    Assert-Refused { Write-FixtureResult one $base } 'exact reviewed'
    Assert-Refused { Write-FixtureResult one $first Pass 'artifacts/../src/One/space ü.txt' } 'relative log'
    Assert-Refused { Write-FixtureResult two $first } 'exact reviewed'
    $fail = Write-FixtureResult one $first Fail
    Assert-Case ($fail.verdict -eq 'Fail') 'failed verdict recorded'
    Assert-Refused { & $cmd Verify -Wave demo -Lane one } 'Unverified'
    $ready = Write-FixtureResult one $first
    Assert-Case ($ready.sha -ceq $first -and $ready.base -ceq $base) 'exact reviewed pin'
    $single = & $cmd Verify -Wave demo -Lane one
    Assert-Case ($single.Sha -ceq $first -and (Test-Path -LiteralPath $single.Log)) 'independent verification'
    Assert-Refused { & $cmd Verify -Wave demo } 'Unverified'
    Add-Content artifacts/check.log 'modified'
    Assert-Refused { & $cmd Verify -Wave demo -Lane one } 'Unverified'
    New-FixtureLog
    Set-Location -LiteralPath $work[1].Dir
    New-FixtureLog
    $second = Add-FixtureCommit 'docs/Two.md' 'other worker'
    $null = Write-FixtureResult two $second
    Set-Location -LiteralPath $main
    $batch = @($work | ForEach-Object -Parallel {
        $ErrorActionPreference = 'Stop'
        Set-Location -LiteralPath $_.Dir
        & $using:cmd Ready -Wave demo -Lane $_.Lane -Reviewed (git rev-parse HEAD) `
            -Verdict Pass -Test 'concurrent check' -Log artifacts/check.log
    } -ThrottleLimit 2)
    Assert-Case ($batch.Count -eq 2) 'simultaneous publications'
    $pins = @(& $cmd Verify -Wave demo)
    Assert-Case ($pins.Count -eq 2 -and $pins[0].Sha -ceq $first -and $pins[1].Sha -ceq $second) 'paired pins'
    Assert-Case (@($pins | Where-Object Test -eq 'concurrent check').Count -eq 2) 'updated records complete'
    Set-Content -LiteralPath untracked.txt -Value 'dirty coordinator'
    Assert-Refused { & $cmd Verify -Wave demo } 'Dirty'
    Remove-Item -LiteralPath untracked.txt
    Assert-Case ((Invoke-FixtureGit rev-parse HEAD) -ceq $base) 'no integration or checkout'
    Set-Location -LiteralPath $work[1].Dir
    [void](New-Item -ItemType Directory -Path src/One)
    Set-Content -LiteralPath 'src/One/space ü.txt' 'out of scope'
    Set-Location -LiteralPath $main
    $status = @(& $cmd Status -Wave demo -Diff)
    Assert-Case ($status[1].State -eq 'OutOfScope' -and $status[0].Overlap -ceq 'src/One/space ü.txt') 'actual collision across worktrees'
    Assert-Refused { & $cmd Verify -Wave demo } 'Unverified'
    Assert-Refused { Start-Fixture demo } 'OutOfScope'
    Set-Location -LiteralPath $work[1].Dir
    Remove-Item -LiteralPath 'src/One/space ü.txt'
    Add-Content -LiteralPath 'docs/Two.md' 'uncommitted'
    Assert-Refused { Write-FixtureResult two $second } 'Dirty'
    $new = Add-FixtureCommit 'docs/Two.md' 'next version'
    Assert-Refused { & $cmd Verify -Wave demo } 'Unverified'
    Assert-Refused { Write-FixtureResult two $second } 'exact reviewed'
    $null = Write-FixtureResult two $new
    $badCommit = Add-FixtureCommit 'src/One/other.txt' 'wrong lane'
    Assert-Refused { Write-FixtureResult two $badCommit } 'OutOfScope'
    Invoke-FixtureGit rm -q -- src/One/other.txt
    Invoke-FixtureGit commit -qm 'revert outsider'
    $reverted = Invoke-FixtureGit rev-parse HEAD
    Assert-Refused { Write-FixtureResult two $reverted } 'OutOfScope'
    Set-Location -LiteralPath $main
    # Exercise the shipped plan in the disposable repository. The prompts are
    # plain text. No worker, Steam process, game installation or remote is used.
    $source = Join-Path $PSScriptRoot '../..'
    $spec = Join-Path $source 'sprint/rescue-wave.json'
    $six = @(Get-Content -LiteralPath $spec -Raw | ConvertFrom-Json)
    $expected = 'course','ground','hooks','motor','network','crew'
    Assert-Case (!(Compare-Object $expected @($six.lane) -CaseSensitive)) 'six rescue assignments'
    $reserved = 'src/Shared/CrewV1.cs','src/Host/GameSession.cs','src/Host/GameWorld.cs',
                'src/Host/Controls.cs','tools/Test-Candidate.ps1','tools/Invoke-CI.ps1',
                'live/Local/New-Shortcut.ps1'
    foreach ($path in $six.paths) {
        $collision = @($reserved | Where-Object {
            $_ -eq $path -or $_.StartsWith("$path/", [StringComparison]::OrdinalIgnoreCase)
        })
        Assert-Case (!$collision.Count) "shared integration ownership for $path"
    }
    $allocated = @(& $cmd Start -Wave large -Plan $spec -Base $base)
    Assert-Case ($allocated.Count -eq 6) 'six workers'
    foreach ($assignment in $six) {
        $job = @($allocated | Where-Object Lane -ceq $assignment.lane)
        Assert-Case ($job.Count -eq 1) "unique allocation for $($assignment.lane)"
        $prompt = Get-Content -Raw -LiteralPath $job[0].Prompt
        Assert-Case ($prompt.Contains($assignment.task) -and
                     $prompt.Contains(($assignment.paths -join ', ')) -and
                     $prompt.Contains($base)) "worker instructions for $($assignment.lane)"
    }
    Set-FixturePlan ($six + $a)
    Assert-Refused { Start-Fixture extra } '2 to 6'
    Set-FixturePlan @($a,$b)
    Invoke-FixtureGit switch -q -c work/predecessor
    $foundation=Add-FixtureCommit 'src/Shared/contract.cs' 'reviewed'
    Assert-Refused { Start-Fixture wronghead } 'exact pinned'
    Assert-Refused { & $cmd Start -Wave wronghead -Plan $plan -Base $base -Foundation $first } 'full checked-out'
    Assert-Refused { & $cmd Start -Wave wronghead -Plan $plan -Base $base -Foundation $foundation.Substring(0,8) } 'full checked-out'
    $staged=@(& $cmd Start -Wave staged -Plan $plan -Base $base -Foundation $foundation)
    Assert-Case ($staged.Count -eq 2 -and (& $cmd Status -Wave staged -Lane two).State -eq 'Empty') 'shared files precede lane ownership'
    Push-Location $staged[0].Dir
    try {
        $stacked=Add-FixtureCommit 'src/One/change.cs' 'next'
        New-FixtureLog
        $null=& $cmd Ready -Wave staged -Lane one -Reviewed $stacked -Verdict Pass -Test smoke -Log artifacts/check.log
    } finally { Pop-Location }
    $checked=& $cmd Verify -Wave staged -Lane one
    Assert-Case ($checked.Base -eq $foundation -and $checked.Sha -eq $stacked) 'review only changes above the foundation'
    Invoke-FixtureGit update-ref refs/remotes/origin/master $first
    Assert-Case ((& $cmd Status -Wave staged -Lane one).State -eq 'StaleBase') 'master drift invalidates a local foundation'
    Assert-Refused { & $cmd Start -Wave unrelated -Plan $plan -Base $first -Foundation $foundation } 'merge-base failed'
    Assert-Case ((& $cmd Status -Wave demo -Lane one).State -eq 'StaleBase') 'origin/master advanced'
    Assert-Refused { & $cmd Verify -Wave demo -Lane one } 'Unverified'
    'PASS {0} synthetic team checks in {1:n2}s' -f $script:passed,$watch.Elapsed.TotalSeconds
} finally {
    Pop-Location
    $actual = (Resolve-Path -LiteralPath $fixture).Path
    if ($actual -ceq $fixture -and (Split-Path -Parent $actual) -ceq $output -and
        (Split-Path -Leaf $actual) -cmatch '^team test [a-f0-9]{8}$') {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
