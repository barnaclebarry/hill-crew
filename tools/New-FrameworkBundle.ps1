#Requires -Version 7.2
<#
.SYNOPSIS
Maintainer-only Windows x64 build of the pinned MIT-licensed Joof dependency.
The regular CI uses the published content-addressed asset. This tool never deploys.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SnapshotRoot)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$root=Split-Path -Parent $PSScriptRoot
$tools=& "$PSScriptRoot/ToolPath.ps1"
$sdk=Join-Path $tools 'dotnet/dotnet.exe'
if (![IO.File]::Exists($sdk)) { throw 'Prepare the pinned SDK first.' }
$snap=(Resolve-Path -LiteralPath $SnapshotRoot).Path
$manifest=Join-Path $snap 'manifest.json'
$key=Split-Path -Leaf $snap
if ($key -cne "27598189-$((Get-FileHash -LiteralPath $manifest).Hash)") { throw 'Expected a verified build 27598189 snapshot.' }
$index=Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
foreach ($name in $index.Files.Keys) {
    if ($name -notmatch '^MelonLoader/(net6|Il2CppAssemblies)/[\w.-]+\.dll$' -or
        (Get-FileHash -LiteralPath (Join-Path $snap $name)).Hash -cne $index.Files[$name]) { throw 'Reference digest mismatch.' }
}
foreach ($file in Get-ChildItem -LiteralPath "$snap/MelonLoader/Il2CppAssemblies" -File -Filter '*.dll') {
    if (!$index.Files.Contains("MelonLoader/Il2CppAssemblies/$($file.Name)")) { throw 'Unlisted game reference.' }
}
$revision='eabe5bdf42b7f93972bce20293c052843a78c357'
$files=[ordered]@{
    'HillNet.cs'='7B3B7451AECD889917F7D34410CF688B7A9DC69D19435E8B12AD831516C7573C'
    'Hooks.cs'='C4F5FA98021A82C16602C509F9856D23675A66355B984D4DCAB531470CD001EE'
    'Tracking.cs'='B84C1F150B877E3DD2910A0072428E3090EC6F139B60921C65DEAB6CF5CA4F94'
    'WinchHooks.cs'='1C9C081A2D16905232F47570F6D326C02B3D40DF7276405C39224882C5C52AB9'
    'LICENSE'='F183486F645C04EF4E992AD3767A6B11A068403A0249A794EBD564523D76D463'
}
$cache=Join-Path $root 'artifacts/joof/upstream'
$source=Join-Path $root 'artifacts/joof/windows'
foreach($dir in $cache,$source){[void][IO.Directory]::CreateDirectory($dir)}
$utf=[Text.UTF8Encoding]::new($false)
foreach ($file in $files.Keys) {
    $path=Join-Path $cache $file
    if (![IO.File]::Exists($path)) {
        $data=Invoke-RestMethod -Uri "https://api.github.com/repos/Jeffrharr/JoofOTHFramework/contents/${file}?ref=$revision" -TimeoutSec 30
        [IO.File]::WriteAllBytes($path,[Convert]::FromBase64String($data.content))
    }
    if ((Get-FileHash -LiteralPath $path).Hash -cne $files[$file]){throw "Upstream digest mismatch for $file"}
    if ($file -eq 'Hooks.cs') {
        # This exact upstream revision contains an optional process-termination timer
        # for Proton. Omit its preference, call and implementation from our Windows build.
        $raw=[IO.File]::ReadAllLines($path)
        $out=for ($i=1;$i -le $raw.Count;$i++) {
            if ($i -eq 19 -or ($i -ge 32 -and $i -le 35) -or $i -eq 53 -or ($i -ge 56 -and $i -le 66)) {continue}
            $raw[$i-1]
        }
        $patched=($out -join "`n")+"`n"
        if ($patched -match 'QuitWatchdog|\.Kill\(' -or !$patched.Contains('Patches.DetachNative();')) { throw 'Unexpected upstream shutdown logic.' }
        [IO.File]::WriteAllText((Join-Path $source $file),$patched,$utf)
    } elseif ($file -eq 'HillNet.cs') {
        $raw=[IO.File]::ReadAllText($path).Replace("`r`n","`n")
        $old=@'
        var key = Il2CppFusion.Sockets.ReliableKey.FromInts(Magic, ProtocolVersion, 0, 0);
        if (to is { } p) r.SendReliableDataToPlayer(p, key, span.Span);
        else r.SendReliableDataToServer(key, span.Span);
'@
        $old=$old.Replace("`r`n","`n")
        if (!$raw.Contains($old)) { throw 'Unknown upstream send method.' }
        $patched=$raw.Replace($old,'        WindowsSend.Send(r, to, Magic, ProtocolVersion, span.Span);')
        [IO.File]::WriteAllText((Join-Path $source $file),$patched,$utf)
    } else { [IO.File]::Copy($path,(Join-Path $source $file),$true) }
}
$project=Join-Path $PSScriptRoot 'Joof/Joof.Dependency.csproj'
$env:DOTNET_ROOT=Split-Path -Parent $sdk
$env:DOTNET_MULTILEVEL_LOOKUP='0'
$env:DOTNET_CLI_HOME=Join-Path $root 'artifacts/cli'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:NUGET_PACKAGES=Join-Path $root 'artifacts/packages'
& $sdk build $project -c Release --nologo --configfile "$root/NuGet.Config" --no-incremental -warnaserror `
    -p:UseSharedCompilation=false "-p:Snapshot=$snap" "-p:DependencySource=$source"
if ($LASTEXITCODE) {throw 'Dependency build failed.'}
$binary=Join-Path $PSScriptRoot 'Joof/bin/Release/net6.0/JoofOTHFramework.dll'
if ([Reflection.AssemblyName]::GetAssemblyName($binary).Version.ToString(3) -ne '1.2.0') { throw 'Unexpected dependency version.' }
$notice=@"
JoofOTHFramework 1.2.0 for Windows x64, Hill Crew build 2
Copyright (c) 2026 Jeff Harrison. MIT license in LICENSE.txt.
Source https://github.com/Jeffrharr/JoofOTHFramework/tree/$revision
Build https://github.com/barnaclebarry/rv-over-the-hill-yet/blob/master/tools/New-FrameworkBundle.ps1
This independent build omits the optional end-process timer for Proton.
WindowsSend.cs passes the complete 16-byte Fusion message label to the game.
The upstream project and author have not endorsed this build.
"@
$payload=[ordered]@{
    'JoofOTHFramework.dll'=[IO.File]::ReadAllBytes($binary)
    'LICENSE.txt'=[IO.File]::ReadAllBytes((Join-Path $source 'LICENSE'))
    'NOTICE.txt'=$utf.GetBytes($notice.Replace("`r`n","`n")+"`n")
}
$target=Join-Path $root 'artifacts/joof/JoofOTHFramework-1.2.0-hc2.zip'
$stream=[IO.MemoryStream]::new()
try {
    $z=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        foreach($name in $payload.Keys) {
            $entry=$z.CreateEntry($name,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime=[DateTimeOffset]::FromUnixTimeSeconds(1793754000)
            $s=$entry.Open()
            try {$s.Write($payload[$name],0,$payload[$name].Length)}finally{$s.Dispose()}
        }
    } finally {$z.Dispose()}
    [IO.File]::WriteAllBytes($target,$stream.ToArray())
} finally {$stream.Dispose()}
Get-FileHash -LiteralPath $target,$binary | Select-Object Hash,Path
