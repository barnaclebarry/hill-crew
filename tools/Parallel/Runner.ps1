#Requires -Version 7.2

# Shared with Stage.ps1. An exit code of zero alone must not turn a skipped suite into a pass.
function Get-CrewSuitePatterns {
    [ordered]@{
        Callbacks = '(?m)^PASS (\d+) managed Harmony checks'
        Foot = '(?m)^PASS (\d+) offline Foot assertions'
        Hooks = '(?m)^PASS (\d+) offline hook checks'
        Host = '(?m)^PASS (\d+) offline checks\. Modules present:'
        Linked = '(?m)^PASS (\d+) linked plugin checks'
        Net = '(?m)^PASS (\d+) offline network assertions'
        Runtime = '(?m)^PASS (\d+) projected loader checks'
        Seats = '(?m)^Seats offline PASS \((\d+) checks\)'
        Winch = '(?m)^PASS: (\d+) winch assertions'
    }
}

function Invoke-CrewBatch {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][object[]]$Tasks,
        [Parameter(Mandatory)][string]$Executable,
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$LogDir,
        [Parameter(Mandatory)][ValidateRange(1,10)][int]$Jobs,
        [ValidateRange(1,3600)][int]$TimeoutSeconds = 300,
        [switch]$Brief
    )
    $ErrorActionPreference = 'Stop'
    $names = @{}
    foreach ($task in $Tasks) {
        if ($task.Name -notmatch '^[A-Za-z0-9-]+$' -or $names.ContainsKey($task.Name)) {
            throw "Invalid or duplicate task name '$($task.Name)'."
        }
        $names[$task.Name] = $true
    }
    [void][IO.Directory]::CreateDirectory($LogDir)
    $running = [Collections.Generic.List[object]]::new()
    $failed = [ordered]@{}
    $next = 0
    try {
        while ($next -lt $Tasks.Count -or $running.Count) {
            while ($next -lt $Tasks.Count -and $running.Count -lt $Jobs) {
                $task = $Tasks[$next++]
                # CI mixes the private SDK, PowerShell 7, and the legacy installer host.
                $program = if ($task -is [Collections.IDictionary] -and $task.Contains('Executable')) {
                    $task.Executable
                } else { $Executable }
                $info = [Diagnostics.ProcessStartInfo]::new($program)
                $info.WorkingDirectory = $Root
                $info.UseShellExecute = $false
                $info.CreateNoWindow = $true
                $info.RedirectStandardOutput = $true
                $info.RedirectStandardError = $true
                if ($task -is [Collections.IDictionary] -and $task.Contains('Environment')) {
                    foreach ($entry in $task.Environment.GetEnumerator()) {
                        $info.Environment[$entry.Key] = $entry.Value
                    }
                }
                foreach ($arg in $task.Arguments) { $info.ArgumentList.Add($arg) }
                $child = [Diagnostics.Process]::Start($info)
                $running.Add([pscustomobject]@{
                    Task = $task
                    Process = $child
                    Out = $child.StandardOutput.ReadToEndAsync()
                    Err = $child.StandardError.ReadToEndAsync()
                    Elapsed = [Diagnostics.Stopwatch]::StartNew()
                })
            }
            # Drain both pipes from process start. Replay finished logs only in submission order.
            foreach ($work in $running.ToArray()) {
                $child = $work.Process
                $problem = $null
                if (!$child.HasExited) {
                    if ($work.Elapsed.Elapsed.TotalSeconds -lt $TimeoutSeconds) { continue }
                    $child.Kill($true)
                    $child.WaitForExit()
                    $problem = "timed out after $TimeoutSeconds s"
                }
                $task = $work.Task
                $stdout = $work.Out.GetAwaiter().GetResult()
                $stderr = $work.Err.GetAwaiter().GetResult()
                $log = Join-Path $LogDir "$($task.Name).log"
                [IO.File]::WriteAllText($log, $stdout + [Environment]::NewLine + $stderr)
                if (!$problem -and $child.ExitCode -ne 0) { $problem = "exit $($child.ExitCode)" }
                if (!$problem -and $task.Pattern) {
                    $hits = [regex]::Matches($stdout, $task.Pattern)
                    if ($hits.Count -ne 1 -or [int]$hits[0].Groups[1].Value -le 0) {
                        $problem = 'missing, zero or duplicate pass count'
                    }
                }
                if (!$problem -and $task -is [Collections.IDictionary] -and $task.Contains('Required')) {
                    foreach ($marker in $task.Required) {
                        if ($stdout -cnotmatch $marker) {
                            $problem = "missing expected output '$marker'"
                            break
                        }
                    }
                }
                if ($problem) { $failed[$task.Name] = "$($task.Name) ($problem)" }
                [void]$running.Remove($work)
                $child.Dispose()
            }
            if ($running.Count -ge $Jobs -or ($running.Count -and $next -eq $Tasks.Count)) {
                [void]$running[0].Process.WaitForExit(15)
            }
        }
        foreach ($task in $Tasks) {
            $path = Join-Path $LogDir "$($task.Name).log"
            if (!$Brief) { [IO.File]::ReadLines($path) }
            elseif ($failed.Contains($task.Name)) {
                Write-Output $failed[$task.Name]
                Get-Content -LiteralPath $path -Tail 20
            } else {
                $last = ([IO.File]::ReadAllText($path).TrimEnd() -split '\r?\n')[-1]
                Write-Output "$($task.Name) | $last"
            }
        }
        if ($failed.Count) { throw "Failed $($failed.Values -join ', '). See $LogDir" }
    } finally {
        foreach ($work in $running) {
            if (!$work.Process.HasExited) { $work.Process.Kill($true) }
            $work.Process.Dispose()
        }
    }
}
