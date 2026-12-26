#Requires -Version 7.2
# The local validation command and the GitHub Actions build use the same code.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on Windows.' }
Push-Location -LiteralPath $root
try {
    & ./tools/Prepare-Build.ps1 -Sdk -LoaderReferences
    $tools = & ./tools/ToolPath.ps1
    & pwsh -NoProfile -File ./sprint/Check-Contract.ps1
    if ($LASTEXITCODE) { throw 'Contract fixture failed.' }
    $result = & ./tools/Stage.ps1
    $package = $result.PluginPackage
    $info = & ./tools/Test-Release.ps1 -Path $package -ExpectedRevision $result.Revision
    Write-Output "PASS $($result.Assertions) offline assertions for $($result.Revision)"
    $info.suites | Format-List
    $sdk = Join-Path $tools 'dotnet/dotnet.exe'
    $env:DOTNET_ROOT = Split-Path -Parent $sdk
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    & $sdk ./tests/Linked/bin/Release/net6.0/Linked.Tests.dll --stress 12 748221
    if ($LASTEXITCODE) { throw 'Two-peer outage regression failed.' }

    $publish = Join-Path $root 'artifacts/publish'
    [void][IO.Directory]::CreateDirectory($publish)
    $names = 'HillCrew-win-x64.zip','HillCrew-source.zip','Install-HillCrew.cmd','BUILD.json','QUICKSTART.md'
    [IO.File]::Copy($package,(Join-Path $publish $names[0]),$true)
    [IO.File]::Copy($result.SourcePackage,(Join-Path $publish $names[1]),$true)
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($name in $names[2..4]) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),(Join-Path $publish $name),$true)
        }
    } finally { $zip.Dispose() }

    # The real standalone wrapper targets Windows PowerShell 5.1.
    $legacy = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
    & $legacy -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File ./tools/Test-Installer.ps1 -Assets $publish -Tools $tools
    if ($LASTEXITCODE) { throw 'Installer regression failed.' }
    $rows = foreach ($name in $names) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $publish $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $name"
    }
    $manifest = 'SHA256SUMS.txt'
    [IO.File]::WriteAllText((Join-Path $publish $manifest),($rows -join [char]10)+[char]10,[Text.UTF8Encoding]::new($false))
    $actual = @(Get-ChildItem -LiteralPath $publish -Force | ForEach-Object { $_.Name })
    if (Compare-Object ($names + $manifest) $actual -CaseSensitive) { throw 'Unexpected publish directory contents.' }
    $changes = git --no-optional-locks status --porcelain
    if ($LASTEXITCODE -or $changes -or (git rev-parse HEAD) -cne $result.Revision) { throw 'Checkout changed during verification.' }
    Write-Output "Validated six release assets in $publish"
    Write-Output $rows
} finally { Pop-Location }
