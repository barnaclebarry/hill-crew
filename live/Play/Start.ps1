#Requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Manual')]
param(
    [Parameter(ParameterSetName='Pipe')][switch]$Smoke,
    [Parameter(ParameterSetName='Windows')][switch]$VerifyUI
)
$ErrorActionPreference='Stop'
if (!$IsWindows) { throw 'Use Windows and Docker Desktop in Linux container mode.' }
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$out=Join-Path $root 'artifacts/play'
[void][IO.Directory]::CreateDirectory($out)
$log=Join-Path $out 'startup.log'
$lock=[Threading.Mutex]::new($false,'Local\HillCrew-Practice-Windows')
$owned=$false
try {
    try { $owned=$lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned=$true }
    if (!$owned) {
        if ($Smoke -or $VerifyUI) { throw 'Close the previous pair before running a desktop test.' }
        try {
            $show=[Threading.EventWaitHandle]::OpenExisting('Local\HillCrew-Show-Practice')
            [void]$show.Set()
            $show.Dispose()
        } catch [Threading.WaitHandleCannotBeOpenedException] { Write-Host 'Already starting Hill Crew.' }
        return
    }
    $tools=& "$root/tools/ToolPath.ps1"
    $sdk=Join-Path $tools 'dotnet/dotnet.exe'
    if (!(Test-Path -LiteralPath $sdk)) { throw 'Run the project build once to prepare the private SDK.' }
    Write-Host 'Opening Hill Crew practice...'
    & "$PSScriptRoot/Build.ps1" -OutDir $out *> $log
    $options=@("$out/bin/HillCrew.Play.dll",$root,"$PSHOME/pwsh.exe")
    if ($Smoke) { $options+='--smoke' }
    if ($VerifyUI) { $options+='--verify-ui' }
    & $sdk @options
    if ($LASTEXITCODE -eq 1 -and !$Smoke -and !$VerifyUI) { exit 1 } # Viewer already reported the problem.
    if ($LASTEXITCODE) { throw "Practice closed with an error. See $out/viewer.log" }
} catch {
    if ($Smoke -or $VerifyUI) { throw }
    Add-Type -AssemblyName PresentationFramework
    $message="Could not start Hill Crew practice. $($_.Exception.Message)  Build log at $log"
    [void][Windows.MessageBox]::Show($message,'Hill Crew practice','OK','Error')
    exit 1
} finally {
    if ($owned) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
