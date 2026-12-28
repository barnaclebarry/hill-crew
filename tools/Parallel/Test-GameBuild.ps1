#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Shortcut.ps1"
$dir=Join-Path ([IO.Path]::GetTempPath()) ("crew-version-"+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($dir)
function Expect-Rejected([scriptblock]$Action, [string]$Pattern) {
    try { & $Action } catch { if ($_.Exception.Message -match $Pattern) { return }; throw }
    throw "Expected rejection matching $Pattern"
}
try {
    $roles=@('Host','Guest')
    $version='26.12.22_4754739'
    $game=@('Unity 6000','Game Version: 0.0.1','unrelated Build: other',"Build: $version")
    Set-Content -LiteralPath "$dir/Host-player.log" -Value $game
    if ((Get-FieldGameBuild $dir Host) -cne $version) { throw 'Wrong game version.' }
    if ((Get-FieldGameBuild $dir $roles).Length) { throw 'Missing peer labeled.' }
    foreach ($bad in '26.12.22<script>',('x'*65),'**draft**','spoof label') {
        Set-Content -LiteralPath "$dir/Guest-player.log" -Value "Build: $bad"
        if ((Get-FieldGameBuild $dir $roles).Length) { throw 'Invalid label accepted.' }
    }
    Set-Content -LiteralPath "$dir/Guest-player.log" -Value 'Build: old'
    Expect-Rejected { Get-FieldGameBuild $dir $roles } 'Different game builds'
    Set-Content -LiteralPath "$dir/Guest-player.log" -Value $game
    $build=@{pluginSHA256='a'*64; sourceRevision='b'*40; targetSteamBuild='27598189'}
    $row=@{status='PASS'; revision=$build.sourceRevision; plugin=$build.pluginSHA256
        steamBuild=$build.targetSteamBuild; gameBuild=Get-FieldGameBuild $dir $roles}
    foreach ($size in 16,17) {
        $entry=New-CrewTestedBuild $build (@($row)*$size) $size
        if ($entry.gameBuild -cne $version -or $entry.scope -cne 'local-pair' -or $entry.Count -ne 6) { throw 'Wrong evidence scope.' }
        Expect-Rejected { New-CrewTestedBuild $build @($row) $size } 'Incomplete field'
    }
    foreach ($key in $row.Keys) {
        $copy=$row.Clone()
        $copy[$key]='changed'
        Expect-Rejected { New-CrewTestedBuild $build @($row,$copy) 2 } 'Game build changed'
    }
    $revision='f'*40 # The published squash can differ from the evidence commit.
    $steam=$build.targetSteamBuild
    $plugin=$build.pluginSHA256
    if ((Get-ReviewedShortcutGame @($entry) $plugin $steam) -cne $version) {throw 'Missing launch build.'}
    foreach ($field in 'steamBuild','scope','pluginSHA256','status') {
        $badEntry=($entry|ConvertTo-Json -Compress|ConvertFrom-Json -AsHashtable)
        $badEntry[$field]=@{steamBuild='27598188';scope='solo';pluginSHA256=('f'*64);status='UNRUN'}[$field]
        Expect-Rejected {Get-ReviewedShortcutGame @($badEntry) $plugin $steam} 'no reviewed'
    }
    $good=@{status='PASS';revision=$revision;plugin=$plugin.ToUpperInvariant();area='R1A1_Valley'
        dynamicBodies=2;gameBuild=$version;steamBuild=$steam;loopback=$true;crew=$true;input=$true
        savesAndMods='unchanged';cloudCacheChanges=0;screenSettingsVerified=$true;screenSettingsRestored=4
        exitCodes=@{Host=0;Guest=0}} | ConvertTo-Json -Compress
    Assert-ShortcutLaunch @($good) $revision $plugin $steam $version
    Expect-Rejected { Assert-ShortcutLaunch @($good,$good) $revision $plugin $steam $version } 'one closed'
    Expect-Rejected { Assert-ShortcutLaunch @() $revision $plugin $steam $version } 'one closed'
    foreach ($change in @(
        {$bad.status='CLOSED'},{$bad.plugin='f'*64},{$bad.revision='b'*40},{$bad.loopback=$false},
        {$bad.input=$false},{$bad.crew='true'},{$bad.area='wrong'},{$bad.dynamicBodies='2'},
        {$bad.gameBuild='different'},{$bad.steamBuild='1'},{$bad.screenSettingsVerified=$false},
        {$bad.cloudCacheChanges=1},{$bad.savesAndMods='changed'},{$bad.exitCodes.Guest=1},
        {$bad.exitCodes.Host='0'},{$bad.exitCodes.Remove('Host')},{$bad.exitCodes.Other=0}
    )) {
        $bad=$good|ConvertFrom-Json -AsHashtable
        & $change
        $test=@(($bad|ConvertTo-Json -Compress))
        Expect-Rejected {Assert-ShortcutLaunch $test $revision $plugin $steam $version} 'Field|Missing|Unexpected|Abnormal'
    }
    'PASS paired version, mixed builds, incomplete matrix, reviewed shortcut and closed launch checks.'
} finally {
    foreach ($role in 'Host','Guest') { [IO.File]::Delete("$dir/$role-player.log") }
    [IO.Directory]::Delete($dir)
}
