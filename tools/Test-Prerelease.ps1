#Requires -Version 7.2
# Run after Invoke-CI in the clean checkout that produced this published dev tag.
# This rehearsal never uses Latest. Only the existing synthetic installer test runs.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference='Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on Windows.' }
if ($Tag -cnotmatch '\Adev-([0-9]+\.[0-9]+\.[0-9]+)-[1-9][0-9]*\.[1-9][0-9]*\z') {
    throw 'Expected dev-X.Y.Z-N.A.'
}
$tagVersion=$Matches[1]
. "$PSScriptRoot/Parallel/Runner.ps1"
$root=Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/../installer/Install-HillCrew.ps1"
$repo=Resolve-HillRepository (Read-HillRepository)
$download="https://github.com/$repo/releases/download/$Tag"
$publish=Join-Path $root 'artifacts/publish'
$files='HillCrew-win-x64.zip','HillCrew-source.zip','Install-HillCrew.cmd','BUILD.json','QUICKSTART.md','SHA256SUMS.txt'

function Get-PrereleaseRevision {
    $head=git --no-optional-locks -C $root rev-parse --verify HEAD
    if ($LASTEXITCODE -or $head -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Missing source revision.' }
    $changes=git --no-optional-locks -C $root status --porcelain
    if ($LASTEXITCODE -or $changes) { throw 'Use a clean checkout.' }
    return $head
}

function Read-PrereleaseBytes([string]$Name) {
    # Never follow a URL supplied by release JSON. Allow only the signed GitHub
    # asset redirect, without forwarding credentials, cookies or another hop.
    $uri=if (!$Name) { "https://api.github.com/repos/$repo/releases/tags/$Tag" }
        elseif ($Name -cin $files) { "$download/$Name" } else { throw 'Unexpected asset.' }
    $response=$client.GetAsync($uri).GetAwaiter().GetResult()
    try {
        if ($Name -and [int]$response.StatusCode -in 301,302,303,307,308) {
            $cdn=$response.Headers.Location
            if (!$cdn.IsAbsoluteUri -or $cdn.Scheme -cne 'https' -or !$cdn.IsDefaultPort -or $cdn.UserInfo -or
                $cdn.Host -cnotin 'release-assets.githubusercontent.com','objects.githubusercontent.com') {
                throw "Unexpected download redirect for $Name."
            }
            $response.Dispose()
            $response=$client.GetAsync($cdn).GetAwaiter().GetResult()
        }
        if ([int]$response.StatusCode -ne 200) { throw "GitHub returned $([int]$response.StatusCode) for $Tag $Name." }
        return ,$response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
    } finally { $response.Dispose() }
}

$revision=Get-PrereleaseRevision
$build=[IO.File]::ReadAllText("$publish/BUILD.json") | ConvertFrom-Json
$local=@(Get-ChildItem -LiteralPath $publish -Force)
if ($build.version -cne $tagVersion -or $build.sourceRevision -cne $revision -or
    (Compare-Object $files $local.Name -CaseSensitive)) { throw 'Wrong local build or release file set.' }
$hashes=@{}
foreach ($name in $files) {
    $hashes[$name]=(Get-FileHash -LiteralPath "$publish/$name" -Algorithm SHA256).Hash.ToLowerInvariant()
}
$rows=foreach ($name in $files[0..4]) { "$($hashes[$name])  $name" }
if ([IO.File]::ReadAllText("$publish/SHA256SUMS.txt") -cne (($rows -join [char]10)+[char]10)) {
    throw 'Local release manifest mismatch.'
}

$tools=& "$PSScriptRoot/ToolPath.ps1"
$legacy=Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
$base=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
$fixture=Join-Path $base ('hc-dev-check-'+[guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $fixture) { throw 'Temporary directory already exists.' }
$assets=Join-Path $fixture 'assets'
$locks=[Collections.Generic.List[IO.FileStream]]::new()
$handler=[Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect=$false
$handler.UseCookies=$false
$handler.UseDefaultCredentials=$false
$client=[Net.Http.HttpClient]::new($handler)
try {
    # Keep both archives present so the test cannot attempt dependency setup.
    foreach ($name in 'JoofOTHFramework-1.2.0-hc2.zip','MelonLoader-0.7.3-x64.zip') {
        $locks.Add([IO.File]::OpenRead((Join-Path $tools $name)))
    }
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('HillCrew-PrereleaseTest/1')
    $client.DefaultRequestHeaders.Add('Cache-Control','no-cache')
    $client.MaxResponseContentBufferSize=16MB
    $release=[Text.Encoding]::UTF8.GetString((Read-PrereleaseBytes)) | ConvertFrom-Json
    if ($release.draft -isnot [bool] -or $release.draft -or $release.prerelease -isnot [bool] -or
        !$release.prerelease -or $release.immutable -isnot [bool] -or !$release.immutable -or
        $release.tag_name -cne $Tag -or $release.target_commitish -cne $revision -or
        !$build.compatibilityNotes -or !$release.body.Replace("`r","").Contains($build.compatibilityNotes) -or
        $release.assets.Count -ne $files.Count -or (Compare-Object $files $release.assets.name -CaseSensitive)) {
        throw 'Wrong or incomplete public prerelease.'
    }
    foreach ($item in $release.assets) {
        $name=$item.name
        if ($item.state -cne 'uploaded' -or $item.browser_download_url -cne "$download/$name" -or
            $item.size -ne [IO.FileInfo]::new("$publish/$name").Length -or $item.digest -cne "sha256:$($hashes[$name])") {
            throw "Public asset metadata mismatch for $name."
        }
    }

    [void][IO.Directory]::CreateDirectory($assets)
    foreach ($name in $files) {
        $path=Join-Path $assets $name
        [IO.File]::WriteAllBytes($path,(Read-PrereleaseBytes $name))
        $pin=[IO.File]::OpenRead($path)
        $locks.Add($pin)
        if ((Get-FileHash -InputStream $pin -Algorithm SHA256).Hash -ne $hashes[$name]) {
            throw "Downloaded digest mismatch for $name."
        }
    }
    $package="$assets/HillCrew-win-x64.zip"
    $verified=& "$PSScriptRoot/Test-Release.ps1" -Path $package -ExpectedRevision $revision
    # Test-Release checks the embedded CMD against New-Installer. Require the
    # same bytes in the standalone CMD before the fixture checks its refusal.
    $zip=[IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($name in $files[2..4]) {
            $stream=$zip.GetEntry($name).Open()
            try {
                if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $hashes[$name]) {
                    throw "Standalone $name differs from the verified package."
                }
            } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    if ((Get-PrereleaseRevision) -cne $revision) { throw 'Checkout changed before installer checks.' }
    $test=@{
        Name='Installer'; Pattern='(?m)^PASS (\d+) Windows installer checks'
        Environment=@{PSModulePath=(Join-Path (Split-Path -Parent $legacy) 'Modules')
            GH_TOKEN='';GITHUB_TOKEN='';HILLCREW_GAME_DIR="$fixture/missing";HILLCREW_NOPAUSE='1'}
        Arguments=@('-NoProfile','-NonInteractive','-ExecutionPolicy','RemoteSigned','-File',
            'tools/Test-Installer.ps1','-Assets',$assets,'-Tools',$tools)
    }
    Invoke-CrewBatch -Tasks @($test) -Executable $legacy -Root $root -LogDir $fixture -Jobs 1 -Brief
    if ((Get-PrereleaseRevision) -cne $revision) { throw 'Checkout changed during installer checks.' }
    Write-Output "PASS $Tag at $revision, six anonymous downloads, plugin SHA256 $($verified.pluginSHA256)"
} finally {
    $client.Dispose()
    foreach ($pin in $locks) { $pin.Dispose() }
    if ([IO.Directory]::Exists($fixture) -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($fixture)) -eq $base -and
        [IO.Path]::GetFileName($fixture) -cmatch '\Ahc-dev-check-[0-9a-f]{32}\z' -and
        !([IO.File]::GetAttributes($fixture) -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($fixture,$true)
    }
}
