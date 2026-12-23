@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor.ps1" scan
set "SCAN_RESULT=%ERRORLEVEL%"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor.ps1" open
echo Scan result: %SCAN_RESULT%
pause
