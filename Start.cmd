@echo off
setlocal
pushd "%~dp0"
chcp 65001 >nul
echo ABC 3V3 - Tank Royale 1.6.0
if not exist "artifacts\Pilot\Pilot.dll" goto setup
if not exist "artifacts\Arena\Arena.dll" goto setup
if /i "%~2"=="orca" if not exist "artifacts\Rivals\Rivals.dll" goto setup
if /i "%~2"=="kite" if not exist "artifacts\Rivals\Rivals.dll" goto setup
if /i "%~2"=="comet" if not exist "artifacts\Rivals\Rivals.dll" goto setup
if not exist "tmp\server.jar" goto setup
if not exist "tmp\jre" goto setup
goto run
:setup
call Build.cmd
if errorlevel 1 goto failed
:run
set "DOTNET_ROOT=%CD%\tmp\runtime"
if not exist "%DOTNET_ROOT%\dotnet.exe" set "DOTNET_ROOT=%CD%\tmp\sdk"
if not exist "%DOTNET_ROOT%\dotnet.exe" goto failed
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "DOTNET_MULTILEVEL_LOOKUP=0"
set "NO_PROXY=localhost,127.0.0.1"
"%DOTNET_ROOT%\dotnet.exe" artifacts\Arena\Arena.dll %*
if errorlevel 1 goto failed
if /i "%~4"=="--batch" goto done
if /i "%~5"=="--batch" goto done
if not exist "artifacts\replay.html" goto failed
if not defined ABC_NO_BROWSER start "" "%CD%\artifacts\replay.html"
:done
popd
exit /b 0
:failed
echo Match failed. See artifacts\match.log or run Build.cmd to rebuild.
if not defined ABC_NO_BROWSER pause
popd
exit /b 1
