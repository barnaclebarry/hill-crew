@echo off
setlocal
set "shell=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not exist "%shell%" (
  echo Install PowerShell 7 and follow live\Local\README.md to prepare both game copies.
  pause
  exit /b 1
)
start "" "%shell%" -NoLogo -NoProfile -NonInteractive -STA -WindowStyle Hidden -File "%~dp0live\Local\Desktop.ps1"
exit /b %ERRORLEVEL%
