# Dot-sourced by Wave.ps1 while holding the wave lock.
function Get-Evidence($Dir,[string]$Relative) {
    if ($Relative -cnotmatch '^artifacts/[^\\:*?"<>|\x00-\x1f]+$' -or
        ($Relative.Split('/') -match '^$|^ |[. ]$').Count) { throw 'Use a relative log path under artifacts/.' }
    $file = $Dir
    foreach ($part in $Relative.Split('/')) {
        $file = Join-Path $file $part
        if ((Get-Item -LiteralPath $file -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw 'Evidence cannot use a link.'
        }
    }
    if (![IO.File]::Exists($file) -or !(Get-Item -LiteralPath $file).Length) { throw "Empty log $file." }
    (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
}

function Get-Changes($Row) {
    Assert-Checkout $Row
    $dir = $Row.Dir
    $sha = Invoke-LocalGit $dir rev-parse HEAD
    $null = Invoke-LocalGit $dir merge-base --is-ancestor $Base $sha
    $dirty = [bool](Invoke-LocalGit $dir status --porcelain=v1 --untracked-files=all)
    $names = Invoke-LocalGit $dir diff --no-renames --name-only -z $Base $sha --
    $committed = [bool]$names
    # A later revert does not remove the earlier change from a published branch.
    $names += Invoke-LocalGit $dir log --format= --name-only --no-renames -z "$Base..$sha" --
    if ($dirty) {
        $names += Invoke-LocalGit $dir diff --cached --no-renames --name-only -z $sha --
        $names += Invoke-LocalGit $dir diff --no-renames --name-only -z --
        $names += Invoke-LocalGit $dir ls-files --others --exclude-standard -z
    }
    $files = @($names.Split([char]0,[StringSplitOptions]::RemoveEmptyEntries) | Sort-Object -Unique -CaseSensitive)
    $outside = @(foreach ($file in $files) {
        if (!($Row.Paths | Where-Object { Test-Under $file $_ })) { $file }
    })
    $state = if ($upstream -cne $masterPin) { 'StaleBase' }
        elseif ($outside.Count) { 'OutOfScope' }
        elseif ($dirty) { 'Dirty' }
        elseif (!$committed) { 'Empty' }
        else { 'Committed' }
    [pscustomobject]@{
        Lane=$Row.Lane; Branch=$Row.Branch; Dir=$dir; Head=$sha; Base=$Base
        Files=$files; Outside=$outside; State=$state; Evidence=$null
    }
}

function Get-LaneStatus($Row) {
    $change = Get-Changes $Row
    if ($change.State -ne 'Committed' -or ![IO.File]::Exists($Row.Record)) { return $change }
    $r = Get-Json $Row.Record
    if ($r.base -cne $Base -or $r.lane -cne $Row.Lane -or $r.sha -cne $change.Head -or
        $r.branch -cne $Row.Branch -or !$r.test -or !$r.time -or
        (Get-Evidence $Row.Dir $r.log) -cne $r.digest) {
        $change.State = 'StaleRecord'
    } elseif ($r.verdict -ceq 'Pass') {
        $change.State = 'Ready'
        $change.Evidence = $r
    } else { $change.State = 'Failed' }
    $change
}

function Assert-Pin($Change) {
    Assert-Checkout $Change
    Assert-Clean $Change.Dir
    if ((Invoke-LocalGit $Change.Dir rev-parse HEAD) -cne $Change.Head) { throw "HEAD moved for $($Change.Lane)." }
}

function Invoke-Handoff {
    if ($Action -eq 'Ready') {
        if (!$Lane -or !$Verdict -or !$Log -or [string]::IsNullOrWhiteSpace($Test)) {
            throw 'Ready requires -Lane, -Reviewed, -Verdict, -Test and -Log.'
        }
        $row = $rows[0]
        $change = Get-Changes $row
        if ($root -ne $row.Dir -or $change.State -ne 'Committed' -or $Reviewed -cne $change.Head) {
            throw "Ready requires a clean owned diff on the exact reviewed lane HEAD. State $($change.State)."
        }
        $record = [ordered]@{
            lane=$Lane; branch=$row.Branch; base=$Base; sha=$Reviewed; time=[DateTime]::UtcNow.ToString('o')
            verdict=$Verdict; test=$Test; log=$Log; digest=Get-Evidence $row.Dir $Log
        }
        Assert-Pin $change
        Assert-CurrentBase
        Write-PrivateFile $row.Record ($record | ConvertTo-Json)
        return [pscustomobject]$record
    }
    $changes = @(foreach ($row in $rows) {
        try { Get-LaneStatus $row }
        catch {
            if ($Action -ne 'Status') { throw }
            [pscustomobject]@{Lane=$row.Lane; State="Invalid ($($_.Exception.Message))"; Head=''; Files=@(); Outside=@()}
        }
    })
    if ($Action -eq 'Verify') {
        Assert-Clean $root
        $bad = @($changes | Where-Object State -ne 'Ready')
        if ($bad.Count) { throw "Unverified lanes: $($bad.Lane -join ', '). Run Status -Diff." }
        foreach ($change in $changes) { Assert-Pin $change }
        Assert-CurrentBase
        # Do not stream a partial set if a later worker failed.
        foreach ($change in $changes) {
            $r = $change.Evidence
            [pscustomobject]@{
                Lane=$change.Lane; Branch=$change.Branch; Base=$Base; Sha=$change.Head
                Verdict=$r.verdict; Test=$r.test; Log=Join-Path $change.Dir $r.log; Digest=$r.digest
            }
        }
        return
    }
    foreach ($change in $changes) {
        $others = @($changes | Where-Object Lane -ne $change.Lane | ForEach-Object { $_.Files })
        $overlap = @($change.Files | Where-Object { $_ -in $others })
        $status = [ordered]@{
            Lane=$change.Lane; State=$change.State; Head=$change.Head -replace '^(.{10}).+','$1'
            Files=$change.Files.Count; Outside=$change.Outside -join ', '; Overlap=$overlap -join ', '
        }
        if ($Diff) { $status.Paths = $change.Files -join ', ' }
        [pscustomobject]$status
    }
}
