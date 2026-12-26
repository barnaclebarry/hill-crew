#Requires -Version 7.2

function Assert-CrewSourceIndex([string]$Root) {
    # A clean checkout can still contain a private file added with git add -f.
    # Use only the repository policy, independent of user and machine excludes.
    $blocked = git --no-optional-locks -C $Root ls-files --cached --ignored --exclude-from=.gitignore
    if ($LASTEXITCODE) { throw 'Could not check the source release against .gitignore.' }
    if ($blocked) { throw 'Source release refused. Tracked files match the repository .gitignore.' }
}

function Open-CrewCacheLock([string]$Root, [ValidateRange(0,1800)][int]$TimeoutSeconds = 900) {
    [void][IO.Directory]::CreateDirectory($Root)
    $path = Join-Path $Root '.prepare.lock'
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try {
            # The open handle owns the lock. Leave the file in place so process
            # termination releases ownership without a stale lockfile race.
            return [IO.File]::Open($path,'OpenOrCreate','ReadWrite','None')
        } catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band 0xffff) -notin 11,32,33) { throw }
            if ($clock.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw 'Timed out waiting for the shared build cache.' }
            Start-Sleep -Milliseconds 100
        }
    }
}

# The caller holds the one cache lock across downloads and both installations.
# Populate and validate on the same volume before the directory becomes visible.
function Initialize-CrewToolDirectory([string]$Root, [string]$Name, [scriptblock]$Setup) {
    if ($Name -notmatch '^[a-z0-9][a-z0-9._-]*$') { throw 'Expected a tool directory name.' }
    $dest = Join-Path $Root $Name
    if ([IO.Directory]::Exists($dest)) {
        & $Setup $dest $false
        return
    }
    $stage = Join-Path $Root ('.prepare-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        & $Setup $stage $true
        [IO.Directory]::Move($stage,$dest)
    } finally {
        if ([IO.Directory]::Exists($stage)) {
            $resolved = (Resolve-Path -LiteralPath $stage).Path
            if ([IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::GetFullPath($Root).TrimEnd('\','/') -or
                [IO.Path]::GetFileName($resolved) -cnotmatch '^\.prepare-[a-f0-9]{32}$' -or
                [IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint) {
                throw 'Unexpected tool staging path.'
            }
            [IO.Directory]::Delete($resolved,$true)
        }
    }
}
