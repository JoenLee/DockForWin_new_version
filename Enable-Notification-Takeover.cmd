@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Register-NotificationIdentity.ps1" -Signed
if errorlevel 1 (
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Run.ps1"
if errorlevel 1 pause
