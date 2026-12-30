# Windows PowerShell build script: compiles source and creates dist\Challenger3V3 (offline bundle).
param([string]$Version = $env:CHALLENGER_VERSION)
$ErrorActionPreference = "Stop"
if (-not $Version) { $Version = "0.2.8" }
$Root = Split-Path -Parent $PSScriptRoot

$Jdk = $env:CHALLENGER_JDK
if (-not $Jdk -and (Test-Path "$Root\_materials\jdk17\bin\javac.exe")) { $Jdk = "$Root\_materials\jdk17" }
if (-not $Jdk -and $env:JAVA_HOME) { $Jdk = $env:JAVA_HOME }
$Javac = "javac"
if ($Jdk) { $Javac = Join-Path $Jdk "bin\javac.exe" }
if (-not (Test-Path $Javac) -and $Javac -ne "javac") { throw "javac not found: $Javac" }

$BuildClasses = "$Root\build\classes"
$BuildTools = "$Root\build\tools"
Remove-Item -Recurse -Force $BuildClasses, $BuildTools -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $BuildClasses, $BuildTools, "$Root\logs" | Out-Null

$BotSources = Get-ChildItem "$Root\src\main\java\challenger\*.java" | ForEach-Object { $_.FullName }
& $Javac -encoding UTF-8 -cp "$Root\lib\robocode-tankroyale-bot-api-java.jar" -d $BuildClasses @BotSources
if ($LASTEXITCODE -ne 0) { throw "bot compilation failed" }

$ServerJar = "$Root\_materials\platform_lib\robocode-tankroyale-server.jar"
if (Test-Path $ServerJar) {
  $ToolSources = @()
  $ToolSources += (Get-ChildItem "$Root\tools\java\*.java" | ForEach-Object { $_.FullName })
  $ToolSources += "$Root\src\main\java\challenger\Launcher.java"
  & $Javac -encoding UTF-8 -cp $ServerJar -d $BuildTools @ToolSources
  if ($LASTEXITCODE -ne 0) { throw "tool compilation failed" }
}

$Dist = "$Root\dist\Challenger3V3"
Remove-Item -Recurse -Force $Dist, "$Root\dist\ChallengerTeam" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$Dist\lib", "$Dist\ChallengerTeam" | Out-Null
Copy-Item "$Root\lib\robocode-tankroyale-bot-api-java.jar" "$Dist\lib\"

if ($Jdk -and (Test-Path (Join-Path $Jdk "bin\jlink.exe"))) {
  & (Join-Path $Jdk "bin\jlink.exe") --add-modules java.base,java.management,java.net.http,java.sql --strip-debug --no-header-files --no-man-pages --compress=2 --output "$Dist\runtime"
  if ($LASTEXITCODE -ne 0) { throw "jlink failed" }
}

$Utf8 = New-Object System.Text.UTF8Encoding($false)
$TeamJson = @"
{
  "name": "Challenger",
  "version": "$Version",
  "authors": ["Challenger"],
  "description": "Challenger 3v3 coordinated tank team",
  "teamMembers": ["ChallengerAegis", "ChallengerLancer", "ChallengerOracle"]
}
"@
[IO.File]::WriteAllText("$Dist\ChallengerTeam\ChallengerTeam.json", $TeamJson, $Utf8)

foreach ($Bot in @("ChallengerAegis", "ChallengerLancer", "ChallengerOracle")) {
  New-Item -ItemType Directory -Force "$Dist\$Bot\classes\challenger" | Out-Null
  Copy-Item "$BuildClasses\challenger\*.class" "$Dist\$Bot\classes\challenger\"
  $BotJson = @"
{
  "name": "$Bot",
  "base": "$Bot",
  "version": "$Version",
  "authors": ["Challenger"],
  "description": "Challenger 3v3 team bot ($Bot)",
  "platform": "Java 17",
  "programmingLang": "Java",
  "gameTypes": ["custom", "melee", "1v1", "classic"]
}
"@
  [IO.File]::WriteAllText("$Dist\$Bot\$Bot.json", $BotJson, $Utf8)
  $Cmd = "@echo off`r`nsetlocal`r`nset `"BOTDIR=%~dp0`"`r`nfor %%I in (`"%BOTDIR%..`") do set `"TEAMDIR=%%~fI`"`r`nset `"JAVA_EXE=%TEAMDIR%\runtime\bin\java.exe`"`r`nif not exist `"%JAVA_EXE%`" if defined CHALLENGER_JAVA set `"JAVA_EXE=%CHALLENGER_JAVA%`"`r`nif not exist `"%JAVA_EXE%`" if defined JAVA_HOME set `"JAVA_EXE=%JAVA_HOME%\bin\java.exe`"`r`nif not exist `"%JAVA_EXE%`" set `"JAVA_EXE=java`"`r`n`"%JAVA_EXE%`" --add-opens java.base/sun.nio.ch=ALL-UNNAMED -Xms16m -Xmx48m -XX:MaxMetaspaceSize=64m -XX:ReservedCodeCacheSize=32m -XX:+UseSerialGC -Dfile.encoding=UTF-8 -cp `"%TEAMDIR%\lib\*;%BOTDIR%classes`" challenger.ChallengerBot`r`n"
  [IO.File]::WriteAllText("$Dist\$Bot\$Bot.cmd", $Cmd, [System.Text.Encoding]::ASCII)
}

Write-Host "Built $Dist (version $Version)"
