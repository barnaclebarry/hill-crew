#Requires -Version 7.2
# Return a self-contained batch file. CMD reads the wrapper, PowerShell reads the
# local source below the marker. No second script is fetched or run.
$ErrorActionPreference = 'Stop'
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../installer/Install-HillCrew.ps1'))
if ($source -match '[^\x00-\x7F]' -or $source.Contains('# BEGIN HILL CREW')) {
    throw 'The Windows PowerShell wrapper needs ASCII source and a unique marker.'
}
$wrapper = @'
@echo off
setlocal DisableDelayedExpansion
set "HILLCREW_SELF=%~f0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -Command "try { $s=[IO.File]::ReadAllText($env:HILLCREW_SELF); $m='# BEGIN HILL CREW'; $i=$s.LastIndexOf($m); if ($i -lt 0) { throw 'Missing installer body' }; & ([ScriptBlock]::Create($s.Substring($i+$m.Length))) } catch { Write-Host ('Installation stopped. '+$_.Exception.Message) -ForegroundColor Red; exit 1 }"
set "HILLCREW_RC=%ERRORLEVEL%"
if not defined HILLCREW_NOPAUSE pause
exit /b %HILLCREW_RC%
# BEGIN HILL CREW
'@
return (($wrapper.TrimEnd() + [Environment]::NewLine + $source.TrimEnd() + [Environment]::NewLine) -replace '\r?\n',[Environment]::NewLine)
