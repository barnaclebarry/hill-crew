@echo off
setlocal
set "shell=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not exist "%shell%" (
  echo Install PowerShell 7 and follow live\Play\README.md to prepare the local game lab.
  pause
  exit /b 1
)
start "" "%shell%" -NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -File "%~dp0live\Play\Start.ps1"
exit /b %ERRORLEVEL%
