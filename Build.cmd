@echo off
setlocal
pushd "%~dp0"
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%CD%\tools\build.ps1"
if errorlevel 1 (
  if not defined ABC_NO_BROWSER pause
  popd
  exit /b 1
)
popd
exit /b 0
