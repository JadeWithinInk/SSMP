@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0export-combat-logs.ps1" %*
set "exportStatus=%errorlevel%"
pause
exit /b %exportStatus%
