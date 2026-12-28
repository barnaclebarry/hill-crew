#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Compatibility.ps1"
. "$PSScriptRoot/../../live/Local/FieldFiles.ps1"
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
    'PASS paired game version, missing label, mixed game, revision, DLL and incomplete matrix checks.'
} finally {
    foreach ($role in 'Host','Guest') { [IO.File]::Delete("$dir/$role-player.log") }
    [IO.Directory]::Delete($dir)
}
