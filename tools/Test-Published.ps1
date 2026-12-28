#Requires -Version 7.2
# Check the public update path against a known build. No Steam, game or sign-in.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+-build\.\d+\.\d+$')][string]$Tag,
    [string]$VerifiedAssets = (Join-Path $PSScriptRoot '../artifacts/publish')
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Run on 64-bit Windows.' }
. "$PSScriptRoot/../installer/Install-HillCrew.ps1"
$repo = Resolve-HillRepository (Read-HillRepository)
$api = "https://api.github.com/repos/$repo"
$headers = @{'Cache-Control'='no-cache';Accept='application/vnd.github+json'}
$assets = (Resolve-Path -LiteralPath $VerifiedAssets).Path
$build = [IO.File]::ReadAllText((Join-Path $assets 'BUILD.json')) | ConvertFrom-Json
$rev = git -C $PSScriptRoot rev-parse HEAD
if ($LASTEXITCODE -or !$rev -or $build.sourceRevision -cne $rev) { throw 'Use the checkout that produced this release.' }
$files = 'HillCrew-win-x64.zip','HillCrew-source.zip','Install-HillCrew.cmd','BUILD.json','QUICKSTART.md','SHA256SUMS.txt'
$hashes = @{}
foreach ($name in $files) {
    $hashes[$name] = (Get-FileHash -LiteralPath (Join-Path $assets $name)).Hash.ToLowerInvariant()
}
$reviewed = [Text.Encoding]::ASCII.GetBytes((& "$PSScriptRoot/New-Installer.ps1"))
$wrapperHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($reviewed))
if ($wrapperHash -ne $hashes['Install-HillCrew.cmd']) { throw 'Artifact differs from the reviewed launcher.' }

function Get-PublicHillRelease {
    Invoke-RestMethod -Uri "$api/releases/latest" -Headers $headers -UserAgent 'HillCrew-ReleaseTest/1' -TimeoutSec 30 -MaximumRetryCount 2 -RetryIntervalSec 5
}

$latest = Get-PublicHillRelease
for ($attempt=0; $latest.tag_name -cne $Tag -and $attempt -lt 5; $attempt++) {
    $tip = Invoke-RestMethod -Uri "$api/commits/master" -Headers $headers -UserAgent 'HillCrew-ReleaseTest/1' -TimeoutSec 30
    if ($tip.sha -cne $rev -and $tip.sha -ceq $latest.target_commitish) {
        Write-Output 'A newer master build is already latest. Its run owns the public install check.'
        return
    }
    Start-Sleep -Seconds 5
    $latest = Get-PublicHillRelease
}
if (!$latest.immutable -or $latest.draft -or $latest.prerelease -or $latest.tag_name -cne $Tag -or
    $latest.target_commitish -cne $rev -or !$build.compatibilityNotes -or
    !$latest.body.Replace("`r","").Contains($build.compatibilityNotes) -or (Compare-Object $latest.assets.name $files -CaseSensitive)) {
    throw 'Latest does not identify the expected published build.'
}
foreach ($asset in $latest.assets) {
    if ($asset.state -ne 'uploaded' -or $asset.digest -cne "sha256:$($hashes[$asset.name])") {
        throw "Public asset mismatch for $($asset.name)."
    }
}
Write-Output "PASS six public digests for $Tag"

$before = @{}
foreach ($key in 'HILLCREW_GAME_DIR','HILLCREW_NOPAUSE','GH_TOKEN','GITHUB_TOKEN') {
    $before[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
}
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$fixture=Join-Path $base ('hc-live-package-check-'+[guid]::NewGuid().ToString('N'))
$game=Join-Path $fixture "Games & Mods\over the hill"
$cmd = Join-Path $fixture 'Install-HillCrew.cmd'
try {
  $env:GH_TOKEN=$null
  $env:GITHUB_TOKEN=$null
  $env:HILLCREW_NOPAUSE='1'
  $env:HILLCREW_GAME_DIR=$game
  [void][IO.Directory]::CreateDirectory((Join-Path $game 'over the hill_Data'))
  $url = "https://github.com/$repo/releases/latest/download/Install-HillCrew.cmd"
  Invoke-WebRequest -Uri $url -OutFile $cmd -UserAgent 'HillCrew-ReleaseTest/1' -TimeoutSec 60 -MaximumRetryCount 2 -RetryIntervalSec 5
  foreach($leaf in 'over the hill.exe','GameAssembly.dll') { [IO.File]::WriteAllText((Join-Path $game $leaf),'test only') }
  $plugin=Join-Path $game 'Mods/HillCrew.dll'
  $config=Join-Path $game 'UserData/HillCrew.json'
  $loader=Join-Path $game 'MelonLoader/net6/MelonLoader.dll'
  $framework=Join-Path $game 'UserLibs/JoofOTHFramework.dll'
  $friend=Join-Path $game 'Mods/WheelTuning.dll'
  foreach($cycle in 1,2) {
    if ($env:HILLCREW_GAME_DIR -cne $game -or ![IO.File]::Exists((Join-Path $game 'over the hill.exe'))) {throw 'Unsafe target'}
    if ((Get-FileHash -LiteralPath $cmd).Hash -cne $wrapperHash) { throw 'Unverified launcher. Refusing to run.' }
    $reply=& $cmd
    $rc=$LASTEXITCODE
    $reply | Write-Output
    if ($rc -or ($reply -join ' ') -notmatch [regex]::Escape($Tag)) {throw "Public script failed on pass $cycle"}
    if ((Get-FileHash -LiteralPath $plugin).Hash -ne $build.pluginSHA256) {throw 'Wrong plugin installed.'}
    foreach ($path in $loader,$framework,(Join-Path $game 'version.dll'),(Join-Path $game 'UserLibs/JoofOTHFramework.LICENSE.txt')) {
        if (![IO.File]::Exists($path)) { throw "Missing prerequisite $path." }
    }
    if($cycle -eq 1) {
       $fresh=[IO.File]::ReadAllText($config)|ConvertFrom-Json
       if(!$fresh.Multiplayer){throw 'Multiplayer disabled'}
       $defaults=$fresh.Controls
       if($defaults.Use -cne 'E' -or $defaults.Menu -cne 'Q' -or $defaults.View -cne 'B' -or
          $defaults.Sprint -cne 'LeftShift' -or $defaults.Jump -cne 'Space' -or $defaults.Crouch -cne 'C' -or $defaults.Reel -cne 'R' -or
          $defaults.Pay -cne 'T' -or $defaults.Cancel -cne 'X'){throw 'Wrong public installer defaults'}
       [IO.File]::WriteAllText($config,'{"ShowHints":false}')
       [IO.File]::WriteAllText($friend,'synthetic mod')
    } else {
       if([IO.File]::ReadAllText($config) -cne '{"ShowHints":false}' -or [IO.File]::ReadAllText($friend) -cne 'synthetic mod' -or
         ($reply -join ' ') -notmatch 'already current'){ throw 'Rerun changed a previous file.' }
    }
    Write-Output "PASS public installer cycle $cycle, synthetic game, anonymous network."
  }
} finally {
  foreach ($key in $before.Keys) { [Environment]::SetEnvironmentVariable($key,$before[$key],'Process') }
  if ([IO.Directory]::Exists($fixture) -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($fixture)) -eq $base -and
      [IO.Path]::GetFileName($fixture) -cmatch '^hc-live-package-check-[a-f0-9]{32}$' -and
      !([IO.File]::GetAttributes($fixture) -band [IO.FileAttributes]::ReparsePoint)) { [IO.Directory]::Delete($fixture,$true) }
}
