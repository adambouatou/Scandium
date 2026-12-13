@echo off
chcp 65001 >nul
setlocal
rem ===========================================================================
rem  Diagnostic de demarrage : lance Scandium.exe (Debug ou Release deja compile) en enregistrant tout ce que le runtime .NET
rem  ecrit AVANT que le code de Scandium ne demarre. Le resultat est dans :
rem      %LOCALAPPDATA%\Scandium\host-trace.log   (chargement .NET)   et   stderr.log   (message d'erreur)
rem  Utilisation : fermer Scandium et Visual Studio (debogage), double-cliquer ce fichier, puis dire "diagnostic fait".
rem ===========================================================================
set "OUT=%LOCALAPPDATA%\Scandium"
if not exist "%OUT%" mkdir "%OUT%"
set "EXE="
for %%C in (Debug Release) do (
  for /f "delims=" %%F in ('dir /s /b "%~dp0Scandium\bin\x64\%%C\Scandium.exe" 2^>nul') do if not defined EXE set "EXE=%%F"
)
if not defined EXE (
  echo Scandium.exe introuvable : compilez d'abord la solution dans Visual Studio ^(Generer ^> Regenerer la solution^).
  pause & exit /b 1
)
echo Lancement de : %EXE%
set COREHOST_TRACE=1
set COREHOST_TRACE_VERBOSITY=3
set COREHOST_TRACE_FILEPATH=%OUT%\host-trace.log
if exist "%OUT%\host-trace.log" del "%OUT%\host-trace.log"
"%EXE%" 2> "%OUT%\stderr.log"
echo.
echo Code de sortie : %ERRORLEVEL%
echo Journaux : %OUT%\host-trace.log et %OUT%\stderr.log
echo Dites-moi "diagnostic fait" : je les lirai.
pause
