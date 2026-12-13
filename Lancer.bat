@echo off
cd /d "%~dp0"
echo Compilation et lancement (SDK .NET 8 requis)...
dotnet run --project Scandium\Scandium.csproj -c Release -p:Platform=x64
pause
