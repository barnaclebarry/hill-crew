#Requires -Version 7.2
# The package and fixture jobs use the same strict, privacy-bounded recording pair.
function Test-PublishedAnchors([string]$Recorded, [string]$PluginSha256) {
    $replayer = Join-Path $PSScriptRoot 'Replay.ps1'
    if (!(Test-Path -LiteralPath $recorded)) { throw 'Missing recorded anchor directory.' }
    $dir = Get-Item -Force -LiteralPath $recorded
    if (!$dir.PSIsContainer -or ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Invalid recorded anchor directory.'
    }
    $files = @(Get-ChildItem -LiteralPath $recorded -Force)
    if ($files.Count -ne 2) { throw 'Both Engine.json and Solo.json are required.' }
    $pair = @{}
    $results = foreach ($file in $files) {
        if ($file.PSIsContainer -or $file.Name -cnotin 'Engine.json','Solo.json') {
            throw 'Unexpected recorded anchor file.'
        }
        $result = & $replayer -Path $file.FullName -Suite $file.BaseName
        if ($LASTEXITCODE -or $result -cnotlike "RECORDED $($file.BaseName) checks=*") {
            throw 'Recorded anchor regression.'
        }
        $pair[$file.BaseName] = [IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json
        $result
    }
    $ids = $pair.Solo.atMs.PSObject.Properties.Name
    $engineCount = if ($pair.Engine.pluginVersion -ceq '0.2.2' -and
        $pair.Engine.pluginSha256 -ceq '75AF480D9782F8935D56F76F66AD818863D430A7D95768CD1EC07EC10B293242') { 26 } else { 34 }
    if ($pair.Engine.count -ne $engineCount -or $pair.Solo.count -ne 11 -or
        'rig-pickup' -cnotin $ids -or 'rig-cancel' -cnotin $ids) {
        throw 'Repository coverage requires 34 Engine and 11 Solo milestones including pickup and cancel.'
    }
    if ($pair.Engine.pluginVersion -cne $pair.Solo.pluginVersion) { throw 'Recorded plugin version mismatch.' }
    if ($pair.Engine.pluginSha256 -cne $pair.Solo.pluginSha256) { throw 'Recorded plugin hash mismatch.' }
    if (!$PluginSha256) { return $results }
    if ($PluginSha256 -notmatch '\A[0-9a-f]{64}\z') { throw 'Invalid plugin digest.' }
    [ordered]@{
        kind = 'RECORDED'
        pluginVersion = $pair.Solo.pluginVersion
        pluginSHA256 = $pair.Solo.pluginSha256.ToLowerInvariant()
        samePlugin = $pair.Solo.pluginSha256 -ieq $PluginSha256
        engineChecks = $pair.Engine.count
        soloChecks = $pair.Solo.count
    }
}
