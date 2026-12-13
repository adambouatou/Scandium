@echo off
chcp 65001 >nul
setlocal
rem ===========================================================================
rem  Startup diagnostic: runs Scandium.exe (an already built Debug or Release build) and records everything the .NET runtime
rem  writes BEFORE Scandium's own code starts. The result is in:
rem      %LOCALAPPDATA%\Scandium\host-trace.log   (.NET loading)   and   stderr.log   (error message)
rem  Usage: close Scandium and Visual Studio (debugging), double-click this file, then read both logs.
rem ===========================================================================
set "OUT=%LOCALAPPDATA%\Scandium"
if not exist "%OUT%" mkdir "%OUT%"
set "EXE="
for %%C in (Debug Release) do (
  for /f "delims=" %%F in ('dir /s /b "%~dp0Scandium\bin\x64\%%C\Scandium.exe" 2^>nul') do if not defined EXE set "EXE=%%F"
)
if not defined EXE (
  echo Scandium.exe not found: build the solution first in Visual Studio ^(Build ^> Rebuild Solution^).
  pause & exit /b 1
)
echo Starting: %EXE%
set COREHOST_TRACE=1
set COREHOST_TRACE_VERBOSITY=3
set COREHOST_TRACE_FILEPATH=%OUT%\host-trace.log
if exist "%OUT%\host-trace.log" del "%OUT%\host-trace.log"
"%EXE%" 2> "%OUT%\stderr.log"
echo.
echo Exit code: %ERRORLEVEL%
echo Logs: %OUT%\host-trace.log and %OUT%\stderr.log
pause
