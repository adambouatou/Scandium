@echo off
cd /d "%~dp0"
echo Building and starting Scandium (.NET 8 SDK required)...
dotnet run --project Scandium\Scandium.csproj -c Release -p:Platform=x64
pause
