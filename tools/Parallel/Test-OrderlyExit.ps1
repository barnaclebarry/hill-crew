#Requires -Version 7.2
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../../live/Local/FieldFiles.ps1"
$parent=[IO.Path]::GetTempPath()
$checks=0
foreach ($roles in @(@('Host'),@('Host','Guest'),@('Host','Guest','Third','Fourth'))) {
    $dir=Join-Path $parent ('crew-exit-'+[guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($dir)
    try {
        $children=@{}
        $expected=@($roles)
        [array]::Reverse($expected)
        $seen=[Collections.Generic.List[string]]::new()
        foreach ($role in $roles) {
            $child=[pscustomobject]@{Role=$role;HasExited=$false;ExitCode=0;Calls=0}
            $child | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {
                param($ms)
                if ($ms -ne 500 -or $this.HasExited -or $this.Role -cne $expected[$seen.Count] -or
                    !(Test-Path "$dir/$($this.Role).stop") -or (Test-Path "$dir/stop") -or
                    @(Get-ChildItem -LiteralPath $dir -Filter '*.stop').Count -ne $seen.Count+1) {
                    throw 'Overlapping or unordered game shutdown.'
                }
                $this.Calls++
                if ($this.Calls -eq 1) {return $false}
                $this.HasExited=$true
                $seen.Add($this.Role)
                return $true
            }
            $children[$role]=$child
        }
        [IO.File]::WriteAllText("$dir/watch","alive")
        $result=Close-FieldGames $dir $children
        if ($result.Count -ne $roles.Count -or ($seen -join ',') -cne ($expected -join ',') -or
            !(Test-Path "$dir/stop") -or !(Test-Path "$dir/exits.json")) { throw 'Missing exit or final stop.' }
        Assert-FieldExit $result
        $checks++
        foreach ($failure in -1073741819,1,'0',$null) {
            $result.Host=$failure
            $rejected=$false
            try { Assert-FieldExit $result } catch { $rejected=$_.Exception.Message -match 'Abnormal Host game exit' }
            if (!$rejected) {throw 'Abnormal game exit accepted.'}
            $checks++
        }
    } finally {
        foreach ($name in 'watch','exits.json','stop','Host.stop','Guest.stop','Third.stop','Fourth.stop') {
            [IO.File]::Delete("$dir/$name")
        }
        [IO.Directory]::Delete($dir)
    }
}
Assert-FieldExit ('{"Host":0,"Guest":0}'|ConvertFrom-Json -AsHashtable) -Pair
$checks++
foreach ($invalid in @($null,@{},@{Host=0},@{Host=0;Guest=0;Third=0},@{Host=0;Guest=-1073741819},
        @{Host=0;Guest='0'},@{Host=$false;Guest=0},@{Host=$null;Guest=0},@{Host=0;guest=0})) {
    $rejected=$false
    try { Assert-FieldExit $invalid -Pair } catch { $rejected=$true }
    if (!$rejected) { throw 'Accepted an incomplete or faulted pair.' }
    $checks++
}
$clean='{"armed":false,"modChanges":0,"configChanges":0,"metadataChanged":0,"originalProfileFilesChanged":0,"newProfileFiles":0,"disposableChanges":0,"cloudCacheChanges":0,"screenSettingsVerified":true}'
Assert-FieldInventory ($clean|ConvertFrom-Json)
$checks++
foreach ($key in ($clean|ConvertFrom-Json -AsHashtable).Keys) {
    $mutations=if ($key -ceq 'armed') { @($true,0,"False") }
        elseif ($key -ceq 'screenSettingsVerified') { @($false,1,"True") }
        else { @(1,-1,$false,'0') }
    foreach ($value in @($null,'omit')+$mutations) {
        $record=$clean|ConvertFrom-Json
        if ($value -is [string] -and $value -ceq 'omit') { $record.PSObject.Properties.Remove($key) }
        else { $record.$key=$value }
        $rejected=$false
        try { Assert-FieldInventory $record } catch { $rejected=$true }
        if (!$rejected) {throw "Accepted invalid post-trial field $key."}
        $checks++
    }
}
"PASS $checks sequential shutdown, abnormal exits and closing inventory checks"
