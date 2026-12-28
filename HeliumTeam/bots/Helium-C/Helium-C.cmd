@echo off
setlocal
set "HELIUM_START_POS="
set "DOTNET_ROOT=%~dp0..\..\..\tmp\runtime"
if not exist "%DOTNET_ROOT%\dotnet.exe" set "DOTNET_ROOT=%~dp0..\..\..\tmp\sdk"
set "DOTNET_GCHeapHardLimit=4000000"
set "DOTNET_EnableDiagnostics=0"
if exist "%DOTNET_ROOT%\dotnet.exe" (
  "%DOTNET_ROOT%\dotnet.exe" "%~dp0..\..\bin\publish\Helium.dll" Helium-C
) else (
  dotnet "%~dp0..\..\bin\publish\Helium.dll" Helium-C
)
exit /b %ERRORLEVEL%
