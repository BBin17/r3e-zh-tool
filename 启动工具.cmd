@echo off
setlocal
cd /d "%~dp0" || exit /b 1
dotnet run --project "windows\R3eZh\R3eZh.csproj" --configuration Release
if errorlevel 1 (
    pause
    exit /b 1
)
