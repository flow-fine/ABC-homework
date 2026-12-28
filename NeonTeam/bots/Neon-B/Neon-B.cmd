@echo off
setlocal
set "ABC_PRACTICE_POSITION="
set "DOTNET_ROOT=%~dp0..\..\..\tmp\runtime"
if not exist "%DOTNET_ROOT%\dotnet.exe" set "DOTNET_ROOT=%~dp0..\..\..\tmp\sdk"
set "DOTNET_GCHeapHardLimit=4000000"
set "DOTNET_EnableDiagnostics=0"
if exist "%DOTNET_ROOT%\dotnet.exe" (
  "%DOTNET_ROOT%\dotnet.exe" "%~dp0..\..\bin\publish\NeonTeam.dll" Neon-B full
) else (
  dotnet "%~dp0..\..\bin\publish\NeonTeam.dll" Neon-B full
)
exit /b %ERRORLEVEL%
