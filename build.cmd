@echo off
setlocal
set "ROOT=%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%tools\build_dist.ps1"
if errorlevel 1 exit /b 1
echo Build complete: %ROOT%dist\Challenger3V3
