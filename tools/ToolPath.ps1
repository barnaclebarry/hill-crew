# Return a path shared by all Git worktrees. Source bundles work without Git.
$base = Split-Path -Parent $PSScriptRoot
if ((Test-Path -LiteralPath (Join-Path $base '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $common = git --no-optional-locks -C $base rev-parse --path-format=absolute --git-common-dir 2>$null
    if ($common) { return (Join-Path $common 'crew-tools') }
}
return (Join-Path $base 'artifacts/tools')
