#Requires -Version 5.1
# Windows x64. All downloads are data. The only installation targets are the
# selected game directory and the exact file names verified below.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repository = 'barnaclebarry/rv-over-the-hill-yet'
$repositoryId = 1512193808
$loaderUrl = 'https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip'
$loaderHash = '5b2b2f3d1cd42b59ec886c5bdc2663edae87a0097a4f4a8f58c0965a99dda416'
$frameworkUrl = "https://github.com/$repository/releases/download/joof-1.2.0-hc2/JoofOTHFramework-1.2.0-hc2.zip"
$frameworkHash = 'a69fd0d89c3b0af66f0631a1a1870d70d70ccd1989db42ba144ca9ea14da8501'
# Both Windows builds identify as 1.2.0. Only these exact build 1 files belong to this upgrade.
$previousFramework = @{
    'UserLibs/JoofOTHFramework.dll' = 'd696e2b49bdb2169f39c59aee5121bb61d4c3c55cb7f29fd0840ea1d75234345'
    'UserLibs/JoofOTHFramework.NOTICE.txt' = '79f5b4cbe4ed38c71d6b285e7c795eaaeef09308c9faa25fc3c0bc2282397fcb'
}
$packageFiles = @('Mods/HillCrew.dll','UserData/HillCrew.json','QUICKSTART.md','BUILD.json','Install-HillCrew.cmd','SHA256SUMS.txt')

function Assert-HillClosed {
    if (Get-Process -Name 'over the hill' -ErrorAction SilentlyContinue) {
        throw 'Please close over the hill before installing or updating.'
    }
}

function Resolve-HillGame([string]$Path) {
    if ($Path -notmatch '^[A-Za-z]:[\\/]') { throw 'Choose a local game installation on a Windows drive.' }
    $root = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    if (![IO.File]::Exists((Join-Path $root 'over the hill.exe')) -or
        ![IO.File]::Exists((Join-Path $root 'GameAssembly.dll')) -or
        ![IO.Directory]::Exists((Join-Path $root 'over the hill_Data'))) {
        throw "Could not verify over the hill in $root. Select the folder containing over the hill.exe."
    }
    if ([IO.File]::GetAttributes($root) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Select the real game folder instead of a directory link.'
    }
    return $root
}

function Find-HillSteamGame([string]$Steam) {
    if (!$Steam -or ![IO.Directory]::Exists($Steam)) { return }
    $libraries = @($Steam)
    $file = Join-Path $Steam 'steamapps/libraryfolders.vdf'
    if ([IO.File]::Exists($file)) {
        foreach ($m in [regex]::Matches([IO.File]::ReadAllText($file), '(?im)^\s*"(?:path|\d+)"\s+"([^"]+)"')) {
            $libraries += $m.Groups[1].Value.Replace('\\','\')
        }
    }
    foreach ($library in $libraries | Select-Object -Unique) {
        if ($library -notmatch '^[a-z]:[\\/]' -or ![IO.Directory]::Exists($library)) { continue }
        $apps = Join-Path $library 'steamapps'
        $manifest = Join-Path $apps 'appmanifest_2929250.acf'
        if (![IO.File]::Exists($manifest)) { continue }
        $info = [IO.File]::ReadAllText($manifest)
        if ($info -notmatch '"appid"\s+"2929250"' -or $info -notmatch '"installdir"\s+"([^"\\/:]+)"') { continue }
        $folder = $Matches[1]
        if ($folder -match '^\.+$') { continue }
        $path = Join-Path (Join-Path $apps 'common') $folder
        if ([IO.File]::Exists((Join-Path $path 'over the hill.exe'))) { Resolve-HillGame $path }
    }
}

function Select-HillGame {
    # An explicit path always wins, even if invalid. Never fall through to Steam.
    if ($env:HILLCREW_GAME_DIR) { return Resolve-HillGame $env:HILLCREW_GAME_DIR }
    $steam = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (!$steam) { $steam = (Get-ItemProperty -Path 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath }
    $choices = @(Find-HillSteamGame $steam | Sort-Object -Unique)
    if ($choices.Count -eq 1) { return $choices[0] }
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object Windows.Forms.OpenFileDialog
    try {
        $dialog.Title = 'Select over the hill.exe in your game folder'
        $dialog.Filter = 'over the hill|over the hill.exe'
        if ($dialog.ShowDialog() -ne 'OK') { throw 'No game selected.' }
        return Resolve-HillGame ([IO.Path]::GetDirectoryName($dialog.FileName))
    } finally { $dialog.Dispose() }
}

function Read-HillRepository {
    $url = "https://api.github.com/repositories/$repositoryId"
    try {
        return Invoke-RestMethod -Uri $url -Headers @{Accept='application/vnd.github+json';'Cache-Control'='no-cache'} -UserAgent 'HillCrew-Installer/1' -TimeoutSec 45
    } catch { throw 'Could not verify the Hill Crew repository on GitHub. Please retry later.' }
}

function Resolve-HillRepository($Metadata) {
    if (($Metadata.id -isnot [int] -and $Metadata.id -isnot [long]) -or $Metadata.id -ne $repositoryId -or
        $Metadata.full_name -isnot [string] -or
        $Metadata.full_name -cnotin @('barnaclebarry/rv-over-the-hill-yet','barnaclebarry/hill-crew') -or
        $Metadata.private -isnot [bool] -or $Metadata.private) {
        throw 'GitHub did not return the official public Hill Crew repository.'
    }
    return $Metadata.full_name
}

function Get-HillRelease {
    $url = "https://api.github.com/repositories/$repositoryId/releases/latest"
    try {
        return Invoke-RestMethod -Uri $url -Headers @{Accept='application/vnd.github+json';'Cache-Control'='no-cache'} -UserAgent 'HillCrew-Installer/1' -TimeoutSec 45
    } catch { throw "Could not check GitHub Releases. Check your connection and try again. https://github.com/$repository/releases/latest" }
}

function Get-HillAsset($Release) {
    $tag = [string]$Release.tag_name
    $name = 'HillCrew-win-x64.zip'
    if ($Release.draft -isnot [bool] -or $Release.draft -or $Release.prerelease -isnot [bool] -or $Release.prerelease -or
        $Release.immutable -isnot [bool] -or !$Release.immutable -or
        $tag -cnotmatch '\Av[0-9]+\.[0-9]+\.[0-9]+-build\.[0-9]+\.[0-9]+\z' -or
        $Release.html_url -isnot [string] -or $Release.html_url -cne "https://github.com/$repository/releases/tag/$tag") {
        throw 'Expected a published master build. Please use the current installer from GitHub Releases.'
    }
    $assets = @($Release.assets | Where-Object { $_.name -ceq $name })
    if ($assets.Count -ne 1 -or $assets[0].state -cne 'uploaded' -or
        $assets[0].browser_download_url -isnot [string] -or
        $assets[0].browser_download_url -cne "https://github.com/$repository/releases/download/$tag/$name" -or
        $assets[0].digest -cnotmatch '^sha256:[a-f0-9]{64}$' -or
        $assets[0].size -le 0 -or $assets[0].size -gt 8MB) {
        throw 'The release is missing a valid Windows package or its GitHub SHA-256 digest.'
    }
    return $assets[0]
}

function Receive-HillFile([string]$Url,[string]$OutFile) {
    Invoke-WebRequest -UseBasicParsing -Uri $Url -UserAgent 'HillCrew-Installer/1' -OutFile $OutFile -TimeoutSec 240
}

function Get-HillHash([byte[]]$Data) {
    $algo = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algo.ComputeHash($Data)).Replace('-','').ToLowerInvariant() }
    finally { $algo.Dispose() }
}

function Get-HillFileDigest([string]$Path) {
    # Windows PowerShell may inherit a PowerShell 7 module search path from
    # its launcher. Use the framework directly for every on-disk hash.
    $algo = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return [BitConverter]::ToString($algo.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
        finally { $stream.Dispose() }
    } finally { $algo.Dispose() }
}

function Read-HillArchive([string]$Path,[string]$Hash,[string[]]$Names,[switch]$Loader) {
    if ($Hash -notmatch '^[a-f0-9]{64}$' -or (Get-HillFileDigest $Path) -ne $Hash) {
        throw "Download checksum mismatch for $([IO.Path]::GetFileName($Path))."
    }
    $files = @{}
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($archive.Entries.Count -gt 250) { throw 'Too many package files.' }
        $total = 0L
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if ($Loader) {
                if ($name -cnotmatch '^(version\.dll|MelonLoader/[A-Za-z0-9_+./ -]*)$' -or
                    $name -match '(^|/)\.{1,2}(/|$)|[ .](/|$)|//') { throw 'Unexpected loader path.' }
                if (!$entry.Name -and !$entry.Length) { continue }
            } elseif ($name -cnotin $Names) { throw 'Unexpected package entry.' }
            $total += $entry.Length
            if ($entry.Length -gt 20MB -or $total -gt 80MB -or $files.ContainsKey($name)) { throw 'Invalid archive entries.' }
            $data = [byte[]]::new($entry.Length)
            $s = $entry.Open()
            try {
                $offset = 0
                while ($offset -lt $data.Length) {
                    $count = $s.Read($data,$offset,$data.Length-$offset)
                    if (!$count) { throw 'Short archive entry.' }
                    $offset += $count
                }
                if ($s.ReadByte() -ne -1) { throw 'Oversized archive entry.' }
            } finally { $s.Dispose() }
            $files.Add($name,$data)
        }
        foreach ($name in $Names) { if (!$files.ContainsKey($name) -or !$files[$name].Length) { throw "Missing $name." } }
        return $files
    } finally { $archive.Dispose() }
}

function Test-HillPackage($Files,[string]$Tag) {
    $sums = [Text.Encoding]::UTF8.GetString($Files['SHA256SUMS.txt']).Trim() -split '\r?\n'
    if ($sums.Count -ne $packageFiles.Count-1) { throw 'Invalid checksum manifest.' }
    foreach ($name in $packageFiles) {
        if ($name -ceq 'SHA256SUMS.txt') { continue }
        if ($sums -cnotcontains "$(Get-HillHash $Files[$name])  $name") { throw "Invalid package digest for $name." }
    }
    $build = [Text.Encoding]::UTF8.GetString($Files['BUILD.json']) | ConvertFrom-Json
    if ($build.installerProtocol -ne 1 -or $build.version -cnotmatch '^\d+\.\d+\.\d+$' -or
        !$Tag.StartsWith("v$($build.version)-build.") -or $build.sourceRevision -cnotmatch '^[a-f0-9]{40}$' -or
        $build.pluginSHA256 -cne (Get-HillHash $Files['Mods/HillCrew.dll']) -or
        $build.loaderReference -ne '0.7.3.0' -or $build.offlineAssertions -lt 1) {
        throw 'Release metadata mismatch. Get a fresh installer from GitHub Releases.'
    }
    return $build
}

function Get-HillSafePath([string]$Root,[string]$Relative) {
    $path = $Root
    foreach ($part in $Relative.Split('/')) {
        if (!$part -or $part -notmatch '^[A-Za-z0-9_+ .-]+$' -or $part -match '[. ]$') { throw 'Unsafe file name.' }
        $path = Join-Path $path $part
        if ((Test-Path -LiteralPath $path) -and ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing to write through a linked file or directory at $path."
        }
    }
    if ([IO.Directory]::Exists($path)) { throw "Expected a file at $path." }
    return $path
}

function Get-HillAssembly([string]$Path,[string]$Expected) {
    try { $identity = [Reflection.AssemblyName]::GetAssemblyName($Path) }
    catch { throw "Cannot verify $Expected. Leave the existing files in place and check $Path." }
    if ($identity.Name -cne $Expected) { throw "An unrelated file occupies $Path. No replacement made." }
    return $identity.Version
}

function Test-HillProxy([string]$Path) {
    # Read only the PE headers. Never load the proxy or require a particular build.
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        $file = $reader.BaseStream
        if ($file.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) { return $false }
        $file.Position = 60
        $pe = [long]$reader.ReadUInt32()
        if ($pe -lt 64 -or $pe+26 -gt $file.Length) { return $false }
        $file.Position = $pe
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { return $false }
        $count = $reader.ReadUInt16()
        $file.Position = $pe+20
        $optional = $reader.ReadUInt16()
        if (!$count -or $count -gt 96 -or $optional -lt 112 -or
            !($reader.ReadUInt16() -band 0x2000) -or $reader.ReadUInt16() -ne 0x20B) { return $false }
        # Every file-backed section must fit, including the last one after an interrupted copy.
        $table = $pe+24+$optional
        $end = $table+40*$count
        if ($end -gt $file.Length) { return $false }
        $data = $false
        for ($i=0; $i -lt $count; ++$i) {
            $file.Position = $table+40*$i+16
            $size = [long]$reader.ReadUInt32()
            $offset = [long]$reader.ReadUInt32()
            if (!$size) { continue }
            if ($offset -lt $end -or $offset+$size -gt $file.Length) { return $false }
            $data = $true
        }
        return $data
    } finally { $reader.Dispose() }
}

function Get-HillPrerequisites([string]$Root,[string]$Temp) {
    $plan = [ordered]@{}
    $loader = Get-HillSafePath $Root 'MelonLoader/net6/MelonLoader.dll'
    $proxy = Get-HillSafePath $Root 'version.dll'
    if ([IO.File]::Exists($loader) -and [IO.File]::Exists($proxy)) {
        $version = Get-HillAssembly $loader 'MelonLoader'
        if ($version -lt [version]'0.7.3' -or $version -ge [version]'0.8.0') {
            throw "Found MelonLoader $version. Use a separate game copy with MelonLoader 0.7.3 or another compatible 0.7.x build."
        }
        if ([IO.FileInfo]::new($proxy).Length -eq 0) {
            throw 'Found an empty version.dll. Repair MelonLoader or select a clean copy.'
        }
        if (!(Test-HillProxy $proxy)) {
            throw 'Found an invalid or incomplete x64 version.dll. Repair MelonLoader or select a clean copy.'
        }
        $harmony = Get-HillSafePath $Root 'MelonLoader/net6/0Harmony.dll'
        if (![IO.File]::Exists($harmony) -or [IO.FileInfo]::new($harmony).Length -eq 0) {
            throw 'Missing or empty 0Harmony.dll. Repair MelonLoader or select a clean copy.'
        }
        [void](Get-HillAssembly $harmony '0Harmony')
        Write-Host "Keeping existing MelonLoader $version."
    } else {
        foreach ($conflict in 'version.dll','MelonLoader','winhttp.dll','winmm.dll','doorstop_config.ini','BepInEx') {
            if (Test-Path -LiteralPath (Join-Path $Root $conflict)) {
                throw "Found $conflict in a partial or different loader setup. Repair it or select a clean copy. Nothing will be overwritten."
            }
        }
        Write-Host 'Getting MelonLoader 0.7.3 x64 from LavaGang on GitHub...'
        $file = Join-Path $Temp 'loader.zip'
        Receive-HillFile $loaderUrl $file
        $payload = Read-HillArchive $file $loaderHash @('MelonLoader/net6/MelonLoader.dll','MelonLoader/net6/0Harmony.dll','version.dll') -Loader
        foreach ($name in $payload.Keys | Sort-Object) { $plan[$name] = $payload[$name] }
    }
    $frameworkName = 'UserLibs/JoofOTHFramework.dll'
    $framework = Get-HillSafePath $Root $frameworkName
    if ([IO.File]::Exists($framework)) {
        $version = Get-HillAssembly $framework 'JoofOTHFramework'
        if ($version -lt [version]'1.2.0' -or $version -ge [version]'2.0.0') {
            throw "Found JoofOTHFramework $version. Use a separate game copy with JoofOTHFramework 1.2.0 or a compatible 1.x release."
        }
        if ((Get-HillFileDigest $framework) -cne $previousFramework[$frameworkName]) {
            Write-Host "Keeping existing JoofOTHFramework $version."
            return $plan
        }
        Write-Host 'Updating the Hill Crew build 1 framework to fix Windows co-op messages.'
    }
    Write-Host 'Getting JoofOTHFramework 1.2.0 for multiplayer (Hill Crew Windows build 2)...'
    $file = Join-Path $Temp 'framework.zip'
    Receive-HillFile $frameworkUrl $file
    $payload = Read-HillArchive $file $frameworkHash @('JoofOTHFramework.dll','LICENSE.txt','NOTICE.txt')
    $plan['UserLibs/JoofOTHFramework.LICENSE.txt'] = $payload['LICENSE.txt']
    $plan['UserLibs/JoofOTHFramework.NOTICE.txt'] = $payload['NOTICE.txt']
    $plan[$frameworkName] = $payload['JoofOTHFramework.dll']
    return $plan
}

function New-HillParent([string]$Path,$Folders) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    if ([IO.Directory]::Exists($parent)) { return }
    if ([IO.File]::Exists($parent)) { throw "A file blocks $parent." }
    New-HillParent $parent $Folders
    [void][IO.Directory]::CreateDirectory($parent)
    $Folders.Push($parent)
}

function Write-HillFile([string]$Name,[byte[]]$Data) {
    $stream = [IO.File]::Open($Name,'CreateNew','Write','None')
    try { $stream.Write($Data,0,$Data.Length) }
    finally { $stream.Dispose() }
}

function Install-HillPlan([string]$Root,$Plan) {
    # Preflight all destinations before the first write. Check each old framework file independently.
    $changes = [Collections.Generic.List[object]]::new()
    $written = [Collections.Generic.Stack[object]]::new()
    $folders = [Collections.Generic.Stack[string]]::new()
    $id = [guid]::NewGuid().ToString('N')
    foreach ($name in $Plan.Keys) {
        $target = Get-HillSafePath $Root $name
        $hash = Get-HillHash $Plan[$name]
        $old = $null
        $backup = $null
        if ([IO.File]::Exists($target)) {
            if ($name -eq 'UserData/HillCrew.json') { Write-Host 'Keeping your current Hill Crew settings.'; continue }
            $old = Get-HillFileDigest $target
            if ($old -eq $hash) { continue }
            if ($name -ceq 'Mods/HillCrew.dll') {
                [void](Get-HillAssembly $target 'HillCrew')
                $label = 'HillCrew'
            } elseif ($previousFramework.ContainsKey($name) -and $old -ceq $previousFramework[$name]) {
                $label = [IO.Path]::GetFileName($name)
            } else { throw "Existing file conflicts with $name. No files replaced." }
            $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
            $backup = Get-HillSafePath $Root "UserData/HillCrew/Backups/$label-$stamp-$id.bak"
        }
        $changes.Add([pscustomobject]@{ Name=$name; Target=$target; Hash=$hash; Old=$old; Backup=$backup })
    }
    Assert-HillClosed
    if ($changes.Count -eq 0) { Write-Host 'All files are already current.'; return }
    $part = Join-Path $Root ".hillcrew-$id.part"
    try {
        foreach ($item in $changes) {
            [void](Get-HillSafePath $Root $item.Name)
            New-HillParent $item.Target $folders
            Write-HillFile $part $Plan[$item.Name]
            if ((Get-HillFileDigest $part) -ne $item.Hash) { throw 'Staging integrity check failed.' }
            if ($item.Name -in @('version.dll','Mods/HillCrew.dll','UserLibs/JoofOTHFramework.dll')) { Assert-HillClosed }
            if ($item.Name -ceq 'Mods/HillCrew.dll') { [void](Get-HillAssembly $part 'HillCrew') }
            if ($item.Name -ceq 'UserLibs/JoofOTHFramework.dll') { [void](Get-HillAssembly $part 'JoofOTHFramework') }
            if ($item.Backup) {
                New-HillParent $item.Backup $folders
                if ((Get-HillFileDigest $item.Target) -ne $item.Old) { throw "The installed $($item.Name) changed during the update." }
                [IO.File]::Replace($part,$item.Target,$item.Backup)
            } else { [IO.File]::Move($part,$item.Target) }
            $written.Push($item)
            if ((Get-HillFileDigest $item.Target) -ne $item.Hash) { throw "Failed to verify $($item.Name)." }
            if ($item.Backup) { Write-Host "Previous $($item.Name) backed up at $($item.Backup)" }
        }
    } catch {
        $cause = $_
        Write-Warning 'Install failed. Undoing only the changes made by this run.'
        while ($written.Count) {
            $item = $written.Pop()
            try {
                [void](Get-HillSafePath $Root $item.Name)
                if ((Get-HillFileDigest $item.Target) -ne $item.Hash) { throw 'File changed concurrently.' }
                if ($item.Backup) {
                    if ((Get-HillFileDigest $item.Backup) -ne $item.Old) { throw 'Backup changed concurrently.' }
                    # PowerShell converts $null to an empty path for this .NET string argument.
                    [IO.File]::Replace($item.Backup,$item.Target,[System.Management.Automation.Language.NullString]::Value)
                    if ((Get-HillFileDigest $item.Target) -ne $item.Old) { throw 'Rollback verification failed.' }
                } else { [IO.File]::Delete($item.Target) }
            } catch { Write-Warning "Check $($item.Target) manually. $($_.Exception.Message)" }
        }
        while ($folders.Count) {
            $dir = $folders.Pop()
            try { [IO.Directory]::Delete($dir,$false) } catch { Write-Warning "Leaving $dir in place." }
        }
        throw $cause
    } finally {
        if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) }
    }
}

function Install-HillCrew {
    if (![Environment]::Is64BitProcess) { throw 'Start this installer from 64-bit Windows.' }
    Assert-HillClosed
    $root = Select-HillGame
    Write-Host "Installing the latest Hill Crew alpha in $root"
    Write-Host 'Your game stays closed. Live multiplayer is experimental. Use a separate save.'
    # Resolve once and keep the same canonical name for both downloads.
    $repository = Resolve-HillRepository (Read-HillRepository)
    $frameworkUrl = "https://github.com/$repository/releases/download/joof-1.2.0-hc2/JoofOTHFramework-1.2.0-hc2.zip"
    $release = Get-HillRelease
    $asset = Get-HillAsset $release
    $temp = Join-Path ([IO.Path]::GetTempPath()) ('HillCrew-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($temp)
    try {
        $archive = Join-Path $temp 'plugin.zip'
        Write-Host "Downloading $($release.tag_name) from GitHub Releases..."
        Receive-HillFile $asset.browser_download_url $archive
        if ((Get-Item -LiteralPath $archive).Length -ne $asset.size) { throw 'Package download incomplete.' }
        $files = Read-HillArchive $archive $asset.digest.Substring(7) $packageFiles
        $build = Test-HillPackage $files $release.tag_name
        $plan = Get-HillPrerequisites $root $temp
        $plan['UserData/HillCrew.json'] = $files['UserData/HillCrew.json']
        $plan['Mods/HillCrew.dll'] = $files['Mods/HillCrew.dll']
        Install-HillPlan $root $plan
        Write-Host "Hill Crew $($build.version) installed. Build $($build.sourceRevision.Substring(0,10)), protocol $($build.wireVersion)." -ForegroundColor Green
        Write-Host 'Update both PCs with this file. Start the copy you installed to and press F9 in a truck.'
        if ([version]$build.version -ge [version]'0.4.0') {
            Write-Host 'Default controls include E to get out or use, B for the camera and Q on foot for winch and tools.'
            if ([version]$build.version -ge [version]'0.5.0') {
                Write-Host 'Press E at a truck circle to take a hook, then E at a marked target to clip. Check the cable length. R pulls, T pays out, X detaches.'
            }
        }
        Write-Host 'For your regular installation, launch through Steam. For a test copy, keep using the same target folder on updates.'
        Write-Host 'MelonLoader may finish setting up its runtime on the first launch.'
        Write-Host "Controls and troubleshooting at https://github.com/$repository/blob/master/QUICKSTART.md"
    } finally {
        foreach ($leaf in 'plugin.zip','loader.zip','framework.zip') {
            $file = Join-Path $temp $leaf
            if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
        }
        [IO.Directory]::Delete($temp,$false)
    }
}

if ($MyInvocation.InvocationName -ne '.') { Install-HillCrew }
