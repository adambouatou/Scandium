@echo off
cd /d "%~dp0"
echo Building the Scandium MSIX installer (.NET 8 SDK + Windows SDK required)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0msix\Build-Msix.ps1"
echo.
pause
