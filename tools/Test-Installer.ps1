#Requires -Version 5.1
# Runs only against purpose-built fixtures. Never ask Steam to select a game.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Assets,[Parameter(Mandatory)][string]$Tools)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $root 'installer/Install-HillCrew.ps1')
$package = Join-Path $Assets 'HillCrew-win-x64.zip'
$cmdFile = Join-Path $Assets 'Install-HillCrew.cmd'
$frameworkZip = Join-Path $Tools 'JoofOTHFramework-1.2.0-hc2.zip'
$loaderZip = Join-Path $Tools 'MelonLoader-0.7.3-x64.zip'
$build = [IO.File]::ReadAllText((Join-Path $Assets 'BUILD.json')) | ConvertFrom-Json
if (![IO.File]::Exists($frameworkZip)) {
    $pending = "$frameworkZip.$([guid]::NewGuid().ToString('N')).part"
    try {
        Receive-HillFile $frameworkUrl $pending
        if ((Get-FileHash -LiteralPath $pending).Hash -ne $frameworkHash) { throw 'Invalid download of JoofOTHFramework.' }
        [IO.File]::Move($pending,$frameworkZip)
    } finally { if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) } }
}
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('HillCrew-test-' + [guid]::NewGuid().ToString('N'))
$library = Join-Path $fixture "Player's Games & Steam"
$game = Join-Path $library 'steamapps/common/over the hill'
$missing = Join-Path $fixture 'missing'
$env:HILLCREW_GAME_DIR = $missing
$env:HILLCREW_NOPAUSE = '1'
$script:checks = 0
$script:downloads = 0
$script:running = $false

function Confirm-HillTest([bool]$Condition,[string]$Label) {
    if (!$Condition) { throw "Failed installer check - $Label" }
    $script:checks++
}
function Confirm-HillRefusal([scriptblock]$Call,[string]$Pattern) {
    $message = $null
    try { & $Call | Out-Null } catch { $message = $_.Exception.Message }
    Confirm-HillTest ($message -and $message -match $Pattern) "Expected refusal '$Pattern', got '$message'."
}
function New-HillFixture([string]$Folder) {
    [void][IO.Directory]::CreateDirectory((Join-Path $Folder 'over the hill_Data'))
    foreach ($leaf in 'over the hill.exe','GameAssembly.dll') { [IO.File]::WriteAllText((Join-Path $Folder $leaf),'Synthetic') }
}
function Get-HillFixtureRelease {
    $tag = "v$($build.version)-build.10.1"
    $hash = (Get-FileHash -LiteralPath $package).Hash.ToLowerInvariant()
    return [pscustomobject]@{ tag_name=$tag; draft=$false; prerelease=$false; immutable=$true
        html_url="https://github.com/$repository/releases/tag/$tag"; assets=@(
        [pscustomobject]@{ name='HillCrew-win-x64.zip'; state='uploaded'; size=(Get-Item -LiteralPath $package).Length
            digest="sha256:$hash"; browser_download_url="https://github.com/$repository/releases/download/$tag/HillCrew-win-x64.zip" }
    ) }
}
# Override only network operations and the running-game query, in this test process.
$script:fixtureRepo=$repository
function Read-HillRepository { return @{ id=1512193808; full_name=$script:fixtureRepo; private=$false } }
function Get-HillRelease { return Get-HillFixtureRelease }
function Get-Process { if ($script:running) { return 'fixture process' } }
function Receive-HillFile([string]$Url,[string]$OutFile) {
    $script:downloads++
    $source = if ($Url -ceq $frameworkUrl) { $frameworkZip }
        elseif ($Url -ceq $loaderUrl) { $loaderZip }
        elseif ($Url -ceq (Get-HillFixtureRelease).assets[0].browser_download_url) { $package }
        else { throw 'Unexpected network address.' }
    [IO.File]::Copy($source,$OutFile)
}
function New-HillFixturePlugin([string]$Version) {
    # Only the assembly identity is needed. Never download or run an old plugin.
    $prior = Join-Path $fixture 'HillCrew.dll'
    $source = Join-Path $fixture 'Prior.cs'
    [IO.File]::WriteAllText($source,('[assembly: System.Reflection.AssemblyVersion("' + $Version + '.0")] internal class Prior {}'))
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /target:library "/out:$prior" $source
    Confirm-HillTest ($LASTEXITCODE -eq 0 -and (Get-HillAssembly $prior 'HillCrew').ToString(3) -ceq $Version) "prior plugin identity $Version"
    return $prior
}
function Get-HillFixtureState([string[]]$Except=@()) {
    $rows = foreach ($item in Get-ChildItem -LiteralPath $game -Force -Recurse | Sort-Object FullName) {
        if ($item.FullName -cin $Except) { continue }
        if ($item.PSIsContainer) { $item.FullName }
        else { "$($item.FullName)|$($item.LastWriteTimeUtc.Ticks)|$(Get-HillFileDigest $item.FullName)" }
    }
    return $rows -join "`n"
}
function Test-HillLoaderToggle([string]$Settings) {
    $prior = New-HillFixturePlugin '0.4.0'
    [IO.File]::Copy($prior,$plugin,$true)
    [IO.File]::WriteAllText($config,$Settings)
    $proxy = Join-Path $game 'version.dll'
    $backupDir = Join-Path $game 'UserData/HillCrew/Backups'

    # A player left MelonLoader installed but switched its proxy off.
    [IO.File]::Move($proxy,"$proxy.disabled")
    $off = Get-HillFixtureState
    Confirm-HillRefusal { Install-HillCrew } 'partial or different loader'
    Confirm-HillTest ((Get-HillFixtureState) -ceq $off) 'disabled loader leaves every file and backup untouched'

    # Restore only the loader. Wheel Tuning can be absent during the upgrade.
    [IO.File]::Move("$proxy.disabled",$proxy)
    [IO.File]::Move($other,"$other.disabled")
    $before = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | ForEach-Object Name)
    $protected = Get-HillFixtureState -Except $plugin
    $count = $script:downloads
    Install-HillCrew
    $saved = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | Where-Object { $_.Name -notin $before })
    Confirm-HillTest ($script:downloads -eq $count+1 -and (Get-HillFileDigest $plugin) -ceq $build.pluginSHA256) 'restored loader updates only Hill Crew'
    Confirm-HillTest ($saved.Count -eq 1 -and (Get-HillFileDigest $saved[0].FullName) -ceq (Get-HillFileDigest $prior)) 'single recoverable 0.4.0 backup'
    Confirm-HillTest ((Get-HillFixtureState -Except $plugin,$saved[0].FullName) -ceq $protected) 'upgrade preserves loader, settings, disabled Wheel Tuning and earlier backups'

    [IO.File]::Move("$other.disabled",$other)
    $restored = Get-HillFixtureState
    Install-HillCrew
    Confirm-HillTest ($script:downloads -eq $count+2 -and (Get-HillFixtureState) -ceq $restored) 'repeat with Wheel Tuning enabled creates no backups or rewrites'
}
function Test-HillSettingsUpdates {
    # The public installer preserves existing settings verbatim. The runtime
    # supplies new controls in memory. Pin the exact default file at 03d4b9b.
    $stock = @'
{
  "Enabled": true,
  "Multiplayer": true,
  "ShowHints": true,
  "Diagnostics": false,
  "Help": "F9",
  "Keys": {
    "Exit": "Ctrl+E",
    "Board": "Ctrl+J",
    "ReturnHome": "Ctrl+Home",
    "TakeHook": "Ctrl+G",
    "CancelHook": "Ctrl+B",
    "Clip": "Ctrl+C",
    "Plant": "Ctrl+P",
    "ReelIn": "[",
    "PayOut": "]",
    "Stop": "\\",
    "Detach": "Ctrl+X"
  }
}
'@
    $stock = $stock.Replace("`r",'') + "`n"
    Confirm-HillTest ((Get-HillHash ([Text.Encoding]::UTF8.GetBytes($stock))) -ceq
        '393e4c4507a561183e100b84378fd7410257845fd5d7cdc922a85fb03ff15b45') 'exact stock 0.3.0 settings'
    $legacy = $stock | ConvertFrom-Json
    $legacy.ShowHints = $false
    $legacy.Keys.Board = 'Ctrl+L'
    $legacy.Keys.ReturnHome = 'Ctrl+End'
    $layouts = [ordered]@{
        Stock03=$stock
        Custom03=($legacy | ConvertTo-Json -Depth 4 -Compress)
        Custom04='{"Help":"F8","Controls":{"Use":"U","Menu":"M","Sprint":"RightShift","Jump":"RightAlt"}}'
    }

    $prior = New-HillFixturePlugin '0.3.0'
    $backupDir = Join-Path $game 'UserData/HillCrew/Backups'
    foreach ($case in $layouts.Keys) {
        [IO.File]::Copy($prior,$plugin,$true)
        [IO.File]::WriteAllText($config,$layouts[$case],[Text.UTF8Encoding]::new($false))
        $before = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | ForEach-Object Name)
        $protected = @{}
        foreach ($file in $config,$loader,$framework,$other,$otherConfig,$wheelSettings) {
            $protected[$file] = @((Get-HillFileDigest $file),[IO.File]::GetLastWriteTimeUtc($file))
        }
        $count = $script:downloads
        foreach ($attempt in 1,2) {
            Install-HillCrew
            Confirm-HillTest ($script:downloads -eq $count+$attempt -and
                (Get-HillFileDigest $plugin) -ceq $build.pluginSHA256) "$case update $attempt gets only current package"
            $saved = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | Where-Object { $_.Name -notin $before })
            Confirm-HillTest ($saved.Count -eq 1 -and (Get-HillFileDigest $saved[0].FullName) -ceq (Get-HillFileDigest $prior)) "$case recoverable 0.3.0 backup"
            foreach ($file in $protected.Keys) {
                Confirm-HillTest ((Get-HillFileDigest $file) -ceq $protected[$file][0] -and
                    [IO.File]::GetLastWriteTimeUtc($file) -eq $protected[$file][1]) "$case preserves $([IO.Path]::GetFileName($file))"
            }
            if ($attempt -eq 1) { $protected[$plugin] = @((Get-HillFileDigest $plugin),[IO.File]::GetLastWriteTimeUtc($plugin)) }
        }
    }
    Test-HillLoaderToggle $layouts.Custom04
}
function Test-HillFrameworkUpdate {
    $dllName = 'UserLibs/JoofOTHFramework.dll'
    $noticeName = 'UserLibs/JoofOTHFramework.NOTICE.txt'
    $notice = Join-Path $game $noticeName
    $backupDir = Join-Path $game 'UserData/HillCrew/Backups'
    $priorBackups = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | ForEach-Object { $_.Name })
    $currentDll = [IO.File]::ReadAllBytes($framework)
    $currentNotice = [IO.File]::ReadAllBytes($notice)
    $currentPlugin = [IO.File]::ReadAllBytes($plugin)
    Confirm-HillTest ((Get-HillHash $currentDll) -ceq '96b714eded7e8619a75f1738b516fb77ab0f088294f3a1082ca05d74521d7bd8') 'HC2 DLL installed'
    Confirm-HillTest ((Get-HillHash $currentNotice) -ceq '9d0614ee23aa14e8a23f1dc5aee79bf5661f086e957a61194a760b3813613acb') 'HC2 notice installed'
    Confirm-HillTest ($previousFramework[$dllName] -ceq 'd696e2b49bdb2169f39c59aee5121bb61d4c3c55cb7f29fd0840ea1d75234345' -and
        $previousFramework[$noticeName] -ceq '79f5b4cbe4ed38c71d6b285e7c795eaaeef09308c9faa25fc3c0bc2282397fcb') 'exact HC1 replacement pins'

    # Exercise a compatible custom 1.2.0 binary that has the same assembly identity as our builds.
    [IO.File]::AppendAllText($framework,'user build')
    [IO.File]::WriteAllText($notice,'user notice')
    $custom = Get-HillFileDigest $framework
    $count = $script:downloads
    Install-HillCrew
    Confirm-HillTest ($script:downloads -eq $count+1 -and (Get-HillFileDigest $framework) -ceq $custom -and
        [IO.File]::ReadAllText($notice) -ceq 'user notice') 'custom framework and notice retained without a dependency download'

    $legacyZip = Join-Path $Tools 'JoofOTHFramework-1.2.0-hc1.zip'
    if ([IO.File]::Exists($legacyZip)) {
        $old = Read-HillArchive $legacyZip '350502a052630f73cfc26221edc4ae5a7ba48eda0a62928f730086957e6d2f4c' @('JoofOTHFramework.dll','LICENSE.txt','NOTICE.txt')
        $oldDll = $old['JoofOTHFramework.dll']
        $oldNotice = $old['NOTICE.txt']
        Write-Host 'Testing upgrade from cached HC1.'
    } else {
        # A clean CI runner needs only HC2. Shadow the old pins in this fixture scope only.
        $oldDll = [byte[]]($currentDll + [byte]17)
        $oldNotice = [Text.Encoding]::UTF8.GetBytes('old fixture notice')
        $previousFramework = @{ $dllName=(Get-HillHash $oldDll); $noticeName=(Get-HillHash $oldNotice) }
        Write-Host 'Testing upgrade from an isolated synthetic prior build.'
    }
    [IO.File]::WriteAllBytes($framework,$oldDll)
    Confirm-HillRefusal { Install-HillCrew } 'conflicts with UserLibs/JoofOTHFramework.NOTICE.txt'
    Confirm-HillTest ((Get-HillFileDigest $framework) -ceq $previousFramework[$dllName] -and
        [IO.File]::ReadAllText($notice) -ceq 'user notice') 'unknown notice blocks replacement before changing any files'
    [IO.File]::WriteAllBytes($notice,$oldNotice)
    [IO.File]::AppendAllText($plugin,'old plugin for framework rollback')
    $oldPlugin = Get-HillFileDigest $plugin

    # Introduce a blocked parent after all three replacements to exercise actual reverse-order restore.
    $plan = Get-HillPrerequisites $game $fixture
    $plan['Mods/HillCrew.dll'] = $currentPlugin
    $plan['Blocked/fail.bin'] = [byte[]]@(5)
    [IO.File]::WriteAllText((Join-Path $game 'Blocked'),'leave alone')
    Confirm-HillRefusal { Install-HillPlan $game $plan } 'blocks'
    Confirm-HillTest ((Get-HillFileDigest $framework) -ceq (Get-HillHash $oldDll) -and
        (Get-HillFileDigest $notice) -ceq (Get-HillHash $oldNotice) -and
        (Get-HillFileDigest $plugin) -ceq $oldPlugin) 'DLL, notice and plugin restored byte for byte'
    Confirm-HillTest (@(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak').Count -eq $priorBackups.Count) 'rollback leaves earlier backups intact'

    Install-HillCrew
    Confirm-HillTest ((Get-HillFileDigest $framework) -ceq (Get-HillHash $currentDll) -and
        (Get-HillFileDigest $notice) -ceq (Get-HillHash $currentNotice) -and
        (Get-HillFileDigest $plugin) -ceq (Get-HillHash $currentPlugin)) 'known prior framework, notice and plugin upgraded'
    $saved = @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak' | Where-Object { $_.Name -cnotin $priorBackups })
    Confirm-HillTest ($saved.Count -eq 3) 'three upgrade backups'
    $expected = @{ 'HillCrew'=$oldPlugin; 'JoofOTHFramework.dll'=(Get-HillHash $oldDll); 'JoofOTHFramework.NOTICE.txt'=(Get-HillHash $oldNotice) }
    foreach ($key in $expected.Keys) {
        $found = @($saved | Where-Object { $_.Name.StartsWith("$key-") })
        Confirm-HillTest ($found.Count -eq 1 -and (Get-HillFileDigest $found[0].FullName) -ceq $expected[$key]) "backup for $key"
    }
    $count = $script:downloads
    $times = @{}
    foreach ($path in $framework,$notice,$plugin) { $times[$path] = [IO.File]::GetLastWriteTimeUtc($path) }
    Install-HillCrew
    Confirm-HillTest ($script:downloads -eq $count+1 -and
        @(Get-ChildItem -LiteralPath $backupDir -Filter '*.bak').Count -eq $priorBackups.Count+3) 'repeat upgrade downloads only package and creates no backups'
    foreach ($path in $times.Keys) {
        Confirm-HillTest ([IO.File]::GetLastWriteTimeUtc($path) -eq $times[$path]) 'no rewrites after upgrade'
    }
}
try {
    New-HillFixture $game
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture 'steamapps'))
    [IO.File]::WriteAllText((Join-Path $fixture 'steamapps/libraryfolders.vdf'),('"path" "' + $library.Replace('\','\\') + '"'))
    [IO.File]::WriteAllText((Join-Path $library 'steamapps/appmanifest_2929250.acf'),'"appid" "2929250" "installdir" "over the hill"')
    Confirm-HillTest ((Find-HillSteamGame $fixture) -ceq $game) 'secondary Steam library with punctuation'
    Confirm-HillRefusal { Select-HillGame } 'Could not verify'
    $output = & $cmdFile
    $wrapperExit = $LASTEXITCODE
    Confirm-HillTest ($wrapperExit -ne 0 -and ($output -join ' ') -match 'Could not verify|close over the hill') 'real CMD wrapper stops on invalid explicit path'
    Confirm-HillRefusal { Get-HillSafePath $game '../evil.dll' } 'Unsafe'
    Confirm-HillRefusal { Get-HillSafePath $game 'Mods/plugin.dll:alternate' } 'Unsafe'
    $bad = Get-HillFixtureRelease
    $bad.prerelease = $true
    Confirm-HillRefusal { Get-HillAsset $bad } 'published master'
    foreach ($name in 'barnaclebarry/rv-over-the-hill-yet','barnaclebarry/hill-crew') {
        $meta=@{id=1512193808;full_name=$name;private=$false}
        Confirm-HillTest ((Resolve-HillRepository $meta) -ceq $name) 'original public project across rename'
        $meta.id=1512193809
        Confirm-HillRefusal { Resolve-HillRepository $meta } 'official public'
        $meta.id=1512193808
        $meta.private=$true
        Confirm-HillRefusal { Resolve-HillRepository $meta } 'official public'
    }
    foreach ($name in 'other/hill-crew','barnaclebarry/hill-crew-copy','barnaclebarry/hill-crew/..') {
        Confirm-HillRefusal { Resolve-HillRepository @{id=1512193808;full_name=$name;private=$false} } 'official public'
    }
    $bad = Get-HillFixtureRelease
    $bad.immutable=$false
    Confirm-HillRefusal { Get-HillAsset $bad } 'published master'
    $bad = Get-HillFixtureRelease
    $bad.html_url="https://github.com/other/hill-crew/releases/tag/$($bad.tag_name)"
    Confirm-HillRefusal { Get-HillAsset $bad } 'published master'
    $bad = Get-HillFixtureRelease
    $bad.assets[0].browser_download_url = 'https://example.invalid/payload.zip'
    Confirm-HillRefusal { Get-HillAsset $bad } 'valid Windows'
    $bad = Get-HillFixtureRelease
    $bad.assets[0].digest = ''
    Confirm-HillRefusal { Get-HillAsset $bad } 'valid Windows'
    $bad = Get-HillFixtureRelease
    $bad.assets += $bad.assets[0]
    Confirm-HillRefusal { Get-HillAsset $bad } 'valid Windows'
    Confirm-HillRefusal { Read-HillArchive $package ('0'*64) $packageFiles } 'checksum mismatch'
    Confirm-HillTest ((Get-HillFileDigest $package) -eq (Get-FileHash -LiteralPath $package).Hash) 'independent streaming SHA-256'
    Confirm-HillTest (![IO.File]::ReadAllText($cmdFile).Contains('Get-FileHash')) 'wrapper works without legacy utility function'
    $badZip = Join-Path $fixture 'bad.zip'
    $zip = [IO.Compression.ZipFile]::Open($badZip,'Create')
    try { [void]$zip.CreateEntry('../outside.dll') } finally { $zip.Dispose() }
    Confirm-HillRefusal { Read-HillArchive $badZip (Get-FileHash $badZip).Hash $packageFiles } 'Unexpected package'
    $valid = Read-HillArchive $package (Get-FileHash $package).Hash $packageFiles
    Confirm-HillTest ((Get-HillHash $valid['Install-HillCrew.cmd']) -eq (Get-FileHash $cmdFile).Hash) 'wrapper bytes match ZIP'
    $valid['Mods/HillCrew.dll'][0] = $valid['Mods/HillCrew.dll'][0] -bxor 1
    Confirm-HillRefusal { Test-HillPackage $valid (Get-HillFixtureRelease).tag_name } 'Invalid package digest'

    $env:HILLCREW_GAME_DIR = $game
    $script:running = $true
    Confirm-HillRefusal { Install-HillCrew } 'close over the hill'
    Confirm-HillTest ($script:downloads -eq 0) 'running game rejected before downloads'
    $script:running = $false
    $other = Join-Path $game 'Mods/WheelTuning.dll'
    $otherConfig = Join-Path $game 'UserData/Friend.cfg'
    $wheelSettings = Join-Path $game 'UserData/WheelTuning.json'
    foreach ($path in $other,$otherConfig,$wheelSettings) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path,'fixture only')
    }
    Install-HillCrew
    $plugin = Join-Path $game 'Mods/HillCrew.dll'
    $config = Join-Path $game 'UserData/HillCrew.json'
    $framework = Join-Path $game 'UserLibs/JoofOTHFramework.dll'
    $loader = Join-Path $game 'MelonLoader/net6/MelonLoader.dll'
    Confirm-HillTest ($script:downloads -eq 3) 'fresh install downloads dependencies'
    $script:fixtureRepo='barnaclebarry/hill-crew'
    Confirm-HillTest ((Get-FileHash -LiteralPath $plugin).Hash -eq $build.pluginSHA256) 'plugin digest'
    Confirm-HillTest (([IO.File]::ReadAllText($config) | ConvertFrom-Json).Multiplayer) 'fresh multiplayer settings'
    if ([version]$build.version -ge [version]'0.4.0') {
        $controls = ([IO.File]::ReadAllText($config) | ConvertFrom-Json).Controls
        Confirm-HillTest ($controls.Use -ceq 'E' -and $controls.Menu -ceq 'Q' -and $controls.View -ceq 'B' -and
            $controls.Sprint -ceq 'LeftShift' -and $controls.Jump -ceq 'Space' -and
            $controls.Reel -ceq 'R' -and $controls.Pay -ceq 'T' -and $controls.Cancel -ceq 'X') 'fresh direct controls'
    }
    Confirm-HillTest ((Get-HillAssembly $framework 'JoofOTHFramework').ToString(3) -eq '1.2.0') 'framework install'
    Confirm-HillTest ([IO.File]::Exists((Join-Path $game 'UserLibs/JoofOTHFramework.LICENSE.txt'))) 'framework license'
    Confirm-HillTest ((Get-HillAssembly $loader 'MelonLoader').ToString(3) -eq '0.7.3') 'loader install'
    Confirm-HillTest ([IO.File]::Exists((Join-Path $game 'version.dll'))) 'loader proxy'
    $times = @{}
    foreach ($path in $loader,$framework,$plugin) { $times[$path] = [IO.File]::GetLastWriteTimeUtc($path) }
    [IO.File]::WriteAllText($config,'{"ShowHints":false}')
    Install-HillCrew
    Confirm-HillTest ($script:downloads -eq 4) 'repeat downloads only current package'
    foreach ($path in $times.Keys) { Confirm-HillTest ([IO.File]::GetLastWriteTimeUtc($path) -eq $times[$path]) 'no rewrites on repeat' }
    [IO.File]::AppendAllText($plugin,'simulated older assembly')
    $previous = (Get-FileHash $plugin).Hash
    Install-HillCrew
    $backups = @(Get-ChildItem -LiteralPath (Join-Path $game 'UserData/HillCrew/Backups') -Filter '*.bak')
    Confirm-HillTest ($backups.Count -eq 1 -and (Get-FileHash -LiteralPath $backups[0].FullName).Hash -eq $previous) 'recoverable binary backup'
    Confirm-HillTest ((Get-FileHash $plugin).Hash -eq $build.pluginSHA256) 'plugin updated'
    Test-HillFrameworkUpdate
    Confirm-HillTest ([IO.File]::ReadAllText($config) -ceq '{"ShowHints":false}') 'custom settings preserved'
    Test-HillSettingsUpdates
    foreach ($path in $other,$otherConfig,$wheelSettings) { Confirm-HillTest ([IO.File]::ReadAllText($path) -ceq 'fixture only') 'other mods untouched' }
    [IO.File]::WriteAllText($plugin,'unrecognized file')
    Confirm-HillRefusal { Install-HillCrew } 'Cannot verify HillCrew'
    Confirm-HillTest ([IO.File]::ReadAllText($plugin) -ceq 'unrecognized file') 'foreign binary preserved'
    $conflict = Join-Path $fixture 'different loader'
    New-HillFixture $conflict
    $env:HILLCREW_GAME_DIR = $conflict
    [IO.File]::WriteAllText((Join-Path $conflict 'version.dll'),'another loader')
    Confirm-HillRefusal { Install-HillCrew } 'partial or different loader'
    Confirm-HillTest (![IO.Directory]::Exists((Join-Path $conflict 'Mods'))) 'no changes on conflict'

    # Leave a real loader in place while the proxy or Harmony dependency is incomplete.
    $net = Join-Path $conflict 'MelonLoader/net6'
    [void][IO.Directory]::CreateDirectory($net)
    [IO.File]::Copy($loader,(Join-Path $net 'MelonLoader.dll'))
    $proxy = Join-Path $conflict 'version.dll'
    $harmony = Join-Path $net '0Harmony.dll'
    $good = Join-Path $game 'MelonLoader/net6/0Harmony.dll'
    [IO.File]::Copy($good,$harmony)
    [IO.File]::WriteAllBytes($proxy,[byte[]]::new(0))
    Confirm-HillRefusal { Install-HillCrew } 'empty version\.dll'
    # A loader update may stop during the header or after writing most sections.
    $working = Join-Path $game 'version.dll'
    foreach ($length in 2,([IO.FileInfo]::new($working).Length-1)) {
        [IO.File]::Copy($working,$proxy,$true)
        $stream = [IO.File]::OpenWrite($proxy)
        try { $stream.SetLength($length) } finally { $stream.Dispose() }
        $hash = Get-HillFileDigest $proxy
        $changed = [IO.File]::GetLastWriteTimeUtc($proxy)
        Confirm-HillRefusal { Install-HillCrew } 'invalid or incomplete x64 version\.dll'
        Confirm-HillTest ((Get-HillFileDigest $proxy) -ceq $hash -and
            [IO.File]::GetLastWriteTimeUtc($proxy) -eq $changed) 'truncated proxy untouched'
    }
    [IO.File]::Copy((Join-Path ([Environment]::SystemDirectory) 'version.dll'),$proxy,$true)
    Confirm-HillTest (Test-HillProxy $proxy) 'accept another x64 DLL without a hash pin'
    [IO.File]::Copy((Join-Path $game 'version.dll'),$proxy,$true)
    [IO.File]::Delete($harmony)
    Confirm-HillRefusal { Install-HillCrew } 'missing or empty 0Harmony'
    [IO.File]::WriteAllBytes($harmony,[byte[]]::new(0))
    Confirm-HillRefusal { Install-HillCrew } 'missing or empty 0Harmony'
    [IO.File]::WriteAllText($harmony,'not an assembly')
    Confirm-HillRefusal { Install-HillCrew } 'Cannot verify 0Harmony'
    [IO.File]::Copy($loader,$harmony,$true)
    Confirm-HillRefusal { Install-HillCrew } 'unrelated file'
    Confirm-HillTest ((Get-HillFileDigest $harmony) -ceq (Get-HillFileDigest $loader)) 'foreign assembly preserved'
    [IO.File]::Delete($harmony)
    # The loader is read-only on update. A mod manager can hardlink its
    # libraries. Reject a foreign assembly even through that path.
    [void](New-Item -ItemType HardLink -Path $harmony -Target $loader)
    try { Confirm-HillRefusal { Install-HillCrew } 'unrelated file' }
    finally { [IO.File]::Delete($harmony) }
    foreach ($folder in 'Mods','UserLibs','UserData') {
        Confirm-HillTest (!(Test-Path -LiteralPath (Join-Path $conflict $folder))) 'no writes on incomplete loader'
    }
    $broken = Join-Path $fixture 'rollback'
    New-HillFixture $broken
    [IO.File]::WriteAllText((Join-Path $broken 'Blocked'),'existing file')
    $plan = [ordered]@{'UserLibs/fixture.txt'=[byte[]]@(1,2,3); 'Blocked/fail.bin'=[byte[]]@(4)}
    Confirm-HillRefusal { Install-HillPlan $broken $plan } 'blocks'
    Confirm-HillTest (![IO.Directory]::Exists((Join-Path $broken 'UserLibs'))) 'partial write rolled back'
    Confirm-HillTest ([IO.File]::ReadAllText((Join-Path $broken 'Blocked')) -ceq 'existing file') 'rollback keeps original content'
    Write-Output "PASS $script:checks Windows installer checks"
} finally {
    $base = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Directory]::Exists($fixture) -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($fixture)) -eq $base -and
        [IO.Path]::GetFileName($fixture) -cmatch '^HillCrew-test-[0-9a-f]{32}$' -and
        !([IO.File]::GetAttributes($fixture) -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($fixture,$true)
    }
}
