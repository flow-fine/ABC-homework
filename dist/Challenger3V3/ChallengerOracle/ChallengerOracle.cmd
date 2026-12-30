@echo off
setlocal
set "BOTDIR=%~dp0"
for %%I in ("%BOTDIR%..") do set "TEAMDIR=%%~fI"
set "JAVA_EXE=%TEAMDIR%\runtime\bin\java.exe"
if not exist "%JAVA_EXE%" if defined CHALLENGER_JAVA set "JAVA_EXE=%CHALLENGER_JAVA%"
if not exist "%JAVA_EXE%" if defined JAVA_HOME set "JAVA_EXE=%JAVA_HOME%\bin\java.exe"
if not exist "%JAVA_EXE%" set "JAVA_EXE=java"
"%JAVA_EXE%" --add-opens java.base/sun.nio.ch=ALL-UNNAMED -Xms16m -Xmx48m -XX:MaxMetaspaceSize=64m -XX:ReservedCodeCacheSize=32m -XX:+UseSerialGC -Dfile.encoding=UTF-8 -cp "%TEAMDIR%\lib\*;%BOTDIR%classes" challenger.ChallengerBot
