#Requires -Version 7.2
# Keep a verified local build independent of checkout/branch changes.
[CmdletBinding()]
param([switch]$VerifyRelease)
$ErrorActionPreference='Stop'
if (!$IsWindows -or $env:GITHUB_ACTIONS) { throw 'Use your Windows development PC.' }
. "$PSScriptRoot/FieldFiles.ps1"
Assert-LabClosed
$source=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$sha=git -C $source rev-parse HEAD
if ($LASTEXITCODE -or $sha -cnotmatch '^[a-f0-9]{40}$' -or (git -C $source status --porcelain)) { throw 'Use a clean reviewed revision.' }
$base=& "$PSScriptRoot/Prepare.ps1"
$cache=& "$PSScriptRoot/../Lab/Prepare.ps1"
& "$PSScriptRoot/Build.ps1" | Out-Null
$deploy=Join-Path $base "launcher/$sha"
Assert-LabPath $deploy
$parts=@(
    'live/Local/Desktop.ps1','live/Local/Start.ps1','live/Local/Monitor.ps1',
    'live/Local/FieldFiles.ps1','live/Local/Prepare.ps1','live/Local/Proof/Compare.ps1',
    'live/Local/Proof/Exercise.ps1','live/Native/Run.ps1','live/Native/Transaction.ps1',
    'live/Local/OTH-LAN-LICENSE.txt','config/HillCrew.json',
    'artifacts/field/crew/HillCrew.dll','artifacts/field/local/HillCrew.Local.dll'
)
foreach ($file in $parts+'live/Local/inventory.json') {
    $src=if ($file -ceq 'live/Local/inventory.json') { "$cache/inventory.json" } else { Join-Path $source $file }
    $to=Join-Path $deploy $file
    Assert-LabPath $src
    Assert-LabPath $to
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
    if (![IO.File]::Exists($to)) { [IO.File]::Copy($src,$to) }
    $hash=Get-LabSha $to
    if ($hash -cne (Get-LabSha $src)) { throw "A pinned launcher file differs at $file." }
    if ($file.EndsWith('.dll')) {
        Assert-LabPath "$to.sha256"
        [IO.File]::WriteAllText("$to.sha256",$hash)
    }
}
# Cache only non-executable bulk asset stamps just verified by Prepare.
$stamps=[ordered]@{}
foreach ($role in 'Host','Guest') {
    $folder=Join-Path $base $role
    foreach ($file in Get-LabFiles $folder) {
        $rel=[IO.Path]::GetRelativePath($folder,$file.FullName).Replace('\','/')
        if ($rel -cmatch '^over the hill_Data/.+\.(bundle|resS|bank|resource|assets)$') {
            $stamps["$role/$rel"]="$($file.Length):$($file.CreationTimeUtc.Ticks):$($file.LastWriteTimeUtc.Ticks)"
        }
    }
}
$stampPath=Join-Path $deploy 'live/Local/assets.json'
Assert-LabPath $stampPath
[IO.File]::WriteAllText($stampPath,($stamps|ConvertTo-Json -Compress))
$pin=Join-Path $deploy 'live/Local/revision.txt'
Assert-LabPath $pin
[IO.File]::WriteAllText($pin,$sha)
if ((git -C $source rev-parse HEAD) -cne $sha -or (git -C $source status --porcelain)) { throw 'Source changed during setup.' }
# Prefer a stable PowerShell installation to an editor's versioned tools directory.
$current=Join-Path $PSHOME 'pwsh.exe'
$stable=Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'PowerShell/7/pwsh.exe'
$shell=$current
if (Test-Path -LiteralPath $stable -PathType Leaf) {
    $version=[Diagnostics.FileVersionInfo]::GetVersionInfo($stable)
    if ($version.FileMajorPart -eq 7 -and $version.FileMinorPart -ge 2) { $shell=$stable }
}
$desktop=[Environment]::GetFolderPath('DesktopDirectory')
$path=Join-Path $desktop 'Over the Hill - Local Co-op.lnk'
$cmd='-NoLogo -NoProfile -NonInteractive -STA -WindowStyle Hidden -File "'
$folder=Join-Path $base 'launcher'
$argsLine=$cmd+(Join-Path $deploy 'live/Local/Desktop.ps1')+'"'
# A release update can first exercise the exact deployed files in the two
# private game windows. Leave the previous shortcut in place on any failure.
$plugin=Get-LabSha "$deploy/artifacts/field/crew/HillCrew.dll"
$verified=$false
if ($VerifyRelease) {
    . "$source/tools/Parallel/Shortcut.ps1"
    $records=Get-Content "$source/sprint/tested-builds.json" -Raw | ConvertFrom-Json -AsHashtable
    $steam=Split-Path -Leaf $base
    $game=Get-ReviewedShortcutGame $records $plugin $steam
    $lines=@(& "$deploy/live/Local/Start.ps1" -Check)
    Assert-ShortcutLaunch $lines $sha $plugin $steam $game
    Assert-LabClosed
    if ((Get-LabSha "$deploy/artifacts/field/crew/HillCrew.dll") -cne $plugin -or
        (git -C $source rev-parse HEAD) -cne $sha -or (git -C $source status --porcelain)) {
        throw 'Build changed during the launch check.'
    }
    $verified=$true
}
$ws=New-Object -ComObject WScript.Shell
$link=$ws.CreateShortcut($path)
if (Test-Path -LiteralPath $path) {
    $allowed='^'+[regex]::Escape($cmd+$folder)+'\\[a-f0-9]{40}\\live\\Local\\Desktop\.ps1"$'
    if ((Get-Item -LiteralPath $path -Force).LinkType -or $link.TargetPath -notin $current,$shell -or
        $link.Arguments -notmatch $allowed) { throw 'An unrelated shortcut already uses this name.' }
}
$link.TargetPath=$shell
$link.Arguments=$argsLine
$link.WorkingDirectory=$deploy
$link.IconLocation=(Join-Path $base 'Host/over the hill.exe')+',0'
$link.Description='Two real game windows on Emerald Lake. Click to switch. Close one to end both.'
$link.Save()
$saved=$ws.CreateShortcut($path)
if ($saved.TargetPath -ine $shell -or $saved.Arguments -cne $argsLine -or $saved.WorkingDirectory -ine $deploy) {
    throw 'Desktop launch verification failed.'
}
[pscustomobject]@{Shortcut=$path;Revision=$sha;Plugin=$plugin;LaunchVerified=$verified}
