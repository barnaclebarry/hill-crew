#Requires -Version 7.2
# Run from the checkout being coordinated. Only Start creates worktrees.
[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][ValidateSet('Preview','Start','Status','Ready','Verify')][string]$Action,
    [Parameter(Mandatory)][string]$Wave,
    [string]$Plan, [string]$Base, [string]$Foundation, [string]$Lane, [string]$Reviewed,
    [ValidateSet('Pass','Fail')][string]$Verdict, [string]$Test, [string]$Log,
    [switch]$Diff
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-Label([string]$Name) {
    if ($Name -cnotmatch '\A[a-z][a-z0-9-]{0,30}\z' -or
        $Name -match '^(con|prn|aux|nul|com[0-9]|lpt[0-9])$') { throw "Invalid name '$Name'." }
}
function Invoke-LocalGit([string]$Dir, [Parameter(ValueFromRemainingArguments)]$Argv) {
    # Preserve NUL-delimited paths, including whitespace. No shell interpolation.
    $start = [Diagnostics.ProcessStartInfo]::new('git')
    $start.WorkingDirectory = $Dir
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.Environment['GIT_NO_LAZY_FETCH'] = '1'
    foreach ($arg in @('--no-optional-locks','--no-replace-objects') + $Argv) { $start.ArgumentList.Add($arg) }
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $err = $proc.StandardError.ReadToEndAsync()
        $text = $proc.StandardOutput.ReadToEnd()
        $proc.WaitForExit()
        if ($proc.ExitCode) { throw "git $($Argv[0]) failed in $Dir. $($err.Result.Trim())" }
        return $text.TrimEnd("`r","`n")
    } finally { $proc.Dispose() }
}
function Write-PrivateFile($File, $Text) {
    $temp = "$File.$([guid]::NewGuid().ToString('N')).tmp"
    [IO.File]::WriteAllText($temp, $Text)
    [IO.File]::Move($temp,$File,$true)
}
function Get-Json($File) { [IO.File]::ReadAllText($File) | ConvertFrom-Json -Depth 12 }
function Test-Under([string]$Path, [string]$Owner) {
    $Path -eq $Owner -or $Path.StartsWith("$Owner/", [StringComparison]::OrdinalIgnoreCase)
}
function Get-Root($Dir) {
    [IO.Path]::GetFullPath((Invoke-LocalGit $Dir rev-parse --show-toplevel))
}
function Get-Board($Dir) {
    $common = Invoke-LocalGit $Dir rev-parse --path-format=absolute --git-common-dir
    [IO.Path]::GetFullPath((Join-Path $common "team-waves/$Wave"))
}
function Get-Lanes($Spec) {
    if ($Spec.Count -lt 2 -or $Spec.Count -gt 6) { throw 'A wave needs 2 to 6 lanes.' }
    $owners = @{}
    $ids = @{}
    foreach ($entry in $Spec) {
        $id = $entry.lane
        Assert-Label $id
        if ($ids.ContainsKey($id)) { throw "Duplicate lane $id." }
        $ids[$id] = $true
        if ($entry.paths -isnot [array] -or !$entry.paths.Count -or
            [string]::IsNullOrWhiteSpace($entry.task)) { throw "Missing task or paths for $id." }
        foreach ($path in $entry.paths) {
            if ($path -isnot [string] -or $path -match '[\\:*?"<>|\x00-\x1f]' -or
                ($path.Split('/') -match '^$|^ |[. ]$|^\.git$').Count) { throw "Invalid owned path '$path'." }
            foreach ($other in $owners.Keys) {
                if ((Test-Under $path $other) -or (Test-Under $other $path)) {
                    throw "Ownership overlap between $id ($path) and $($owners[$other]) ($other)."
                }
            }
            $owners[$path] = $id
        }
        [pscustomobject]@{
            Lane=$id; Paths=$entry.paths; Task=$entry.task; Branch="team/$Wave/$id"
            Dir=Join-Path (Split-Path -Parent $origin) "hc-$Wave-$id"
            Prompt=Join-Path $board "$id.txt"; Record=Join-Path $board "ready.$id.json"
        }
    }
}
function Assert-Checkout($Row) {
    $dir = $Row.Dir
    if ((Get-Item -LiteralPath $dir -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        (Get-Root $dir) -ne $dir -or (Get-Board $dir) -ne $board -or
        (Invoke-LocalGit $dir branch --show-current) -cne $Row.Branch) {
        throw "Unexpected worktree or branch at $dir."
    }
}
function Assert-Clean($Dir) {
    if (Invoke-LocalGit $Dir status --porcelain=v1 --untracked-files=all) { throw "Dirty checkout at $Dir." }
}
function Assert-CurrentBase {
    if ($masterPin -cne (Invoke-LocalGit $root rev-parse --verify 'refs/remotes/origin/master^{commit}')) {
        throw 'The local origin/master moved. Review a fresh base before continuing.'
    }
}
function Start-Lanes {
    if ($root -ne $origin -or $masterPin -cne $upstream -or (Invoke-LocalGit $root rev-parse HEAD) -cne $Base) {
        throw 'Start requires the original coordinator at the exact pinned origin/master commit or explicit foundation.'
    }
    Assert-Clean $root
    $worktrees = (Invoke-LocalGit $root worktree list --porcelain -z).Split([char]0)
    $heads = (Invoke-LocalGit $root for-each-ref '--format=%(refname:strip=2)' refs/heads).Split("`n")
    $allocate = @()
    $complete = Join-Path $board 'allocated'
    foreach ($row in $rows) {
        $dir = $row.Dir
        if ($existing -and (Test-Path -LiteralPath $dir)) {
            $check = Get-Changes $row
            if ($check.State -notin 'Empty','Committed') { throw "$($check.State) checkout at $dir." }
            continue
        }
        if (Test-Path -LiteralPath $complete) { throw "Missing allocated worktree $dir. Inspect before retrying." }
        if (Test-Path -LiteralPath $dir) { throw "Occupied destination $dir." }
        foreach ($item in $worktrees) {
            if (!$item.StartsWith('worktree ')) { continue }
            $tree = $item.Substring(9).Replace('\','/')
            $dest = $dir.Replace('\','/')
            if ((Test-Under $dest $tree) -or (Test-Under $tree $dest)) { throw "Worktree conflict at $dir." }
        }
        foreach ($head in $heads) {
            if ((Test-Under $head $row.Branch) -or (Test-Under $row.Branch $head)) {
                throw "Branch conflict with $head."
            }
        }
        $allocate += $row
    }
    Assert-CurrentBase
    if (!$existing) { Write-PrivateFile $manifest $definition }
    foreach ($row in $allocate) {
        $null = Invoke-LocalGit $root worktree add --quiet -b $row.Branch $row.Dir $Base
        Assert-Checkout $row
    }
    Assert-CurrentBase
    Write-PrivateFile $complete $Base
    foreach ($row in $rows) {
        $prompt = @"
Work in $($row.Dir) on $($row.Branch) from $Base with origin/master pinned to $masterPin. Read AGENTS.md.
Own only $($row.Paths -join ', '). $($row.Task)
Commit small checkpoints locally. Run focused tests. Review the full diff and record a nonempty log under artifacts/.
From this checkout, substitute the reviewed full SHA, command and log below. Use Fail if tests fail.
./tools/Team/Wave.ps1 Ready -Wave $Wave -Lane $($row.Lane) -Reviewed <sha> -Verdict Pass -Test '<command>' -Log artifacts/test.log
Report SHA, result and limitations. Leave pushes, PRs, integration and live testing to the coordinator.
"@
        Write-PrivateFile $row.Prompt $prompt
        $row | Select-Object Lane, Branch, Dir, Prompt
    }
}

Assert-Label $Wave
if ($Lane) { Assert-Label $Lane }
if ($Action -eq 'Preview') {
    if (!$Plan) { throw 'Supply -Plan to preview ownership.' }
    # Share Start's validator without allocating directories, reading local
    # refs or taking a wave lock. Also works for a shallow hosted checkout.
    $origin=$PWD.Path
    $board=Join-Path $origin ".git/team-waves/$Wave"
    $spec=@(Get-Json (Resolve-Path -LiteralPath $Plan).Path)
    Get-Lanes $spec | Select-Object Lane,Branch,Paths,Task
    return
}
if ($env:GIT_DIR -or $env:GIT_WORK_TREE -or $env:GIT_INDEX_FILE -or $env:GIT_COMMON_DIR) {
    throw 'Clear Git directory and index overrides before coordinating worktrees.'
}
$root = Get-Root $PWD.Path
$upstream = Invoke-LocalGit $root rev-parse --verify 'refs/remotes/origin/master^{commit}'
$board = Get-Board $root
$manifest = Join-Path $board 'wave.json'
if ($Action -eq 'Start') {
    if (!$Plan -or $Base -cne $upstream) { throw 'Supply -Plan and the full local origin/master SHA in -Base.' }
    $masterPin=$Base
    if ($Foundation) {
        if ($Foundation -cnotmatch '\A[0-9a-f]{40}\z' -or
            $Foundation -cne (Invoke-LocalGit $root rev-parse --verify 'HEAD^{commit}')) {
            throw 'Supply the full checked-out coordinator SHA as the foundation.'
        }
        $null=Invoke-LocalGit $root merge-base --is-ancestor $masterPin $Foundation
        $Base=$Foundation
    }
    $origin = $root
    $spec = @(Get-Json (Resolve-Path -LiteralPath $Plan).Path)
    $rows = @(Get-Lanes $spec)
    $metadata = [ordered]@{origin=$origin;base=$Base;lanes=$spec}
    if ($Base -cne $masterPin) { $metadata.masterPin=$masterPin }
    $definition = $metadata | ConvertTo-Json -Depth 8
    [void][IO.Directory]::CreateDirectory($board)
} elseif ($Foundation) { throw 'Supply -Foundation only when starting a wave.' }
if (!(Test-Path -LiteralPath $board -PathType Container)) { throw "Unknown wave $Wave." }
$wait = [Diagnostics.Stopwatch]::StartNew()
do {
    try {
        $lock = [IO.File]::Open((Join-Path $board '.lock'),'OpenOrCreate','ReadWrite','None')
        break
    } catch [IO.IOException] {
        if ($wait.Elapsed.TotalSeconds -ge 20) { throw }
        Start-Sleep -Milliseconds 100
    }
} while ($true)
try {
    . (Join-Path $PSScriptRoot 'Handoff.ps1')
    $existing = [IO.File]::Exists($manifest)
    if ($Action -eq 'Start') {
        if ($existing -and [IO.File]::ReadAllText($manifest) -cne $definition) { throw 'Different plan or base. Use a new wave.' }
        Start-Lanes
        return
    }
    $saved = Get-Json $manifest
    $origin = $saved.origin
    $Base = $saved.base
    $masterPin = if ($saved.PSObject.Properties['masterPin']) { $saved.masterPin } else { $Base }
    if ($masterPin -cne $Base) { $null=Invoke-LocalGit $root merge-base --is-ancestor $masterPin $Base }
    $rows = @(Get-Lanes $saved.lanes)
    if ($Lane) { $rows = @($rows | Where-Object Lane -CEQ $Lane) }
    if (!$rows.Count) { throw "No lane named $Lane." }
    Invoke-Handoff
} finally { $lock.Dispose() }
