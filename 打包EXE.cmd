@echo off
setlocal
cd /d "%~dp0" || exit /b 1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "windows\build.ps1" %*
if errorlevel 1 (
    pause
    exit /b 1
)
