#Requires -Version 7.2
# Read-only check of a staged test build. No extraction, loader or game execution.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path,[string]$ExpectedRevision)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Parallel/Compatibility.ps1"
$allowed = 'Mods/HillCrew.dll','UserData/HillCrew.json','QUICKSTART.md','BUILD.json','Install-HillCrew.cmd','SHA256SUMS.txt'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
try {
    $files = @{}
    foreach ($entry in $zip.Entries) {
        if ($entry.FullName -cnotin $allowed -or $entry.Length -le 0 -or $entry.Length -gt 2MB) {
            throw "Unexpected package entry $($entry.FullName)"
        }
        $bytes = [IO.MemoryStream]::new()
        $stream = $entry.Open()
        try { $stream.CopyTo($bytes); $files.Add($entry.FullName,$bytes.ToArray()) }
        finally { $stream.Dispose(); $bytes.Dispose() }
    }
    if ($files.Count -ne $allowed.Count) { throw 'Incomplete archive.' }
    $build = [Text.Encoding]::UTF8.GetString($files['BUILD.json']) | ConvertFrom-Json
    if ($ExpectedRevision -and $ExpectedRevision -cne $build.sourceRevision) { throw 'Wrong source revision.' }
    $notes=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '../sprint/RELEASE.md')).Replace("`r`n","`n").Trim()
    if ($build.releaseNotes -cne $notes -or !$notes.StartsWith("### Hill Crew $($build.version) ")) {
        throw 'The bundle must carry the reviewed player notes for its own version.'
    }
    $record = $build.recorded
    $expectedEngine = if ($record.pluginVersion -ceq '0.2.2' -and
        $record.pluginSHA256 -ceq '75af480d9782f8935d56f76f66ad818863d430a7d95768cd1ec07ec10b293242') { 26 } else { 34 }
    if ($build.liveGame -cne 'UNRUN' -or $build.twoPCs -cne 'UNRUN' -or
        $record.kind -cne 'RECORDED' -or $record.engineChecks -ne $expectedEngine -or $record.soloChecks -ne 11 -or
        $record.pluginSHA256 -cnotmatch '\A[0-9a-f]{64}\z' -or $record.samePlugin -isnot [bool] -or
        $record.samePlugin -ne ($build.pluginSHA256 -ceq $record.pluginSHA256)) {
        throw 'Invalid recorded evidence or unearned live result.'
    }
    $settings = [Text.Encoding]::UTF8.GetString($files['UserData/HillCrew.json']) | ConvertFrom-Json
    if ($settings.Help -cne 'F9' -or !$settings.Keys.ReelIn -or !$settings.Keys.PayOut) { throw 'Missing controls.' }
    $defaults = @{ Use='E'; Menu='Q'; View='B'; Sprint='LeftShift'; Jump='Space'; Reel='R'; Pay='T'; Cancel='X' }
    foreach ($key in $defaults.Keys) {
        if ($settings.Controls.$key -cne $defaults[$key]) { throw "Unexpected default binding for $key." }
    }
    if ($build.version -cne '0.9.0' -or $build.wireVersion -ne 12) { throw 'Unexpected multiplayer protocol version.' }
    $tested=@(Read-CrewCompatibilityFile (Split-Path -Parent $PSScriptRoot) $build.pluginSHA256)
    if ($build.testedGameBuilds -isnot [array] -or
        (ConvertTo-Json -InputObject $tested -Compress -Depth 5) -cne
        (ConvertTo-Json -InputObject $build.testedGameBuilds -Compress -Depth 5) -or
        (Format-CrewCompatibility -Tested $tested) -cne $build.compatibilityNotes) {
        throw 'Published compatibility does not match the tested player DLL.'
    }
    # Validate the guide in this archive. A later section may discuss a different release.
    $guide = [Text.Encoding]::UTF8.GetString($files['QUICKSTART.md']).TrimStart([char]0xFEFF)
    # Compare the editable example in the shipped guide with the archive's own settings.
    $example=[regex]::Match($guide,'(?ms)^```json\s*([^\x60]+?)\s*^```\s*')
    if (!$example.Success) { throw 'Missing control settings in QUICKSTART.md.' }
    $bindings=($example.Groups[1].Value | ConvertFrom-Json -AsHashtable).Controls
    $actual=@($settings.Controls.PSObject.Properties)
    if ($bindings -isnot [Collections.IDictionary] -or $bindings.Count -ne $actual.Count) {
        throw 'The control guide and shipped control list have different sizes.'
    }
    foreach ($binding in $actual) {
        if ($binding.Name -cnotin $bindings.Keys -or $binding.Value -cne $bindings[$binding.Name]) {
            throw "Guide does not show the packaged key for $($binding.Name)."
        }
    }
    $intro = ($guide -split '(?m)^##[ \t]',2)[0]
    $title = [regex]::Match($intro,'\A# Hill Crew ([0-9]+\.[0-9]+\.[0-9]+)(?=\s|$)')
    $wire = [regex]::Match($intro,'(?i)\bwire[ \t]+protocol[ \t]+(?:\*\*)?([0-9]+)\b(?!\.\d)')
    if (!$title.Success -or $title.Groups[1].Value -cne $build.version) {
        throw 'QUICKSTART.md version does not match BUILD.json.'
    }
    if (!$wire.Success -or $wire.Groups[1].Value -cne [string]$build.wireVersion) {
        throw 'QUICKSTART.md wire protocol does not match BUILD.json.'
    }
    $sums = [Text.Encoding]::UTF8.GetString($files['SHA256SUMS.txt']).Trim() -split '\r?\n'
    if ($sums.Count -ne $allowed.Count-1) { throw 'Invalid manifest count.' }
    if ($build.installerProtocol -ne 1 -or $build.version -cnotmatch '^\d+\.\d+\.\d+$') { throw 'Invalid installer metadata.' }
    if ([Text.Encoding]::ASCII.GetString($files['Install-HillCrew.cmd']) -cne (& "$PSScriptRoot/New-Installer.ps1")) { throw 'Wrong installer source.' }
    foreach ($name in $allowed[0..($allowed.Count-2)]) {
        $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($files[$name])).ToLowerInvariant()
        if ($sums -cnotcontains "$hash  $name") { throw "Digest mismatch for $name." }
        if ($name -eq 'Mods/HillCrew.dll' -and $hash -cne $build.pluginSHA256) { throw 'Plugin does not match build record.' }
    }
    $build
} finally { $zip.Dispose() }
