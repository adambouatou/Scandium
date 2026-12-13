@echo off
cd /d "%~dp0"
echo Creation de l'installeur MSIX de Scandium (SDK .NET 8 + SDK Windows requis)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0msix\Build-Msix.ps1"
echo.
pause
