#!/usr/bin/env bash
# Development build script (Git Bash). Windows users can run build.cmd instead.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
JDK="${CHALLENGER_JDK:-$ROOT/_materials/jdk17}"
JAVAC="$JDK/bin/javac.exe"
[ -x "$JAVAC" ] || JAVAC="javac"

VERSION="${CHALLENGER_VERSION:-0.2.8}"
rm -rf "$ROOT/build/classes" "$ROOT/build/tools"
mkdir -p "$ROOT/build/classes" "$ROOT/build/tools" "$ROOT/logs"

"$JAVAC" -encoding UTF-8 -cp "$ROOT/lib/robocode-tankroyale-bot-api-java.jar" -d "$ROOT/build/classes" \
  "$ROOT"/src/main/java/challenger/*.java

"$JAVAC" -encoding UTF-8 -cp "$ROOT/_materials/platform_lib/robocode-tankroyale-server.jar" \
  -d "$ROOT/build/tools" "$ROOT"/tools/java/*.java "$ROOT/src/main/java/challenger/Launcher.java"

DIST="$ROOT/dist/Challenger3V3"
rm -rf "$DIST" "$ROOT/dist/ChallengerTeam"
mkdir -p "$DIST/lib" "$DIST/ChallengerTeam"
cp "$ROOT/lib/robocode-tankroyale-bot-api-java.jar" "$DIST/lib/"

if [ -x "$JDK/bin/jlink.exe" ]; then
  "$JDK/bin/jlink.exe" --add-modules java.base,java.management,java.net.http,java.sql --strip-debug --no-header-files --no-man-pages --compress=2 --output "$DIST/runtime"
fi

cat > "$DIST/ChallengerTeam/ChallengerTeam.json" <<EOF
{
  "name": "Challenger",
  "version": "$VERSION",
  "authors": ["Challenger"],
  "description": "Challenger 3v3 coordinated tank team",
  "teamMembers": ["ChallengerAegis", "ChallengerLancer", "ChallengerOracle"]
}
EOF

for BOT in ChallengerAegis ChallengerLancer ChallengerOracle; do
  mkdir -p "$DIST/$BOT/classes/challenger"
  cp "$ROOT"/build/classes/challenger/*.class "$DIST/$BOT/classes/challenger/"
  cat > "$DIST/$BOT/$BOT.json" <<EOF
{
  "name": "$BOT",
  "base": "$BOT",
  "version": "$VERSION",
  "authors": ["Challenger"],
  "description": "Challenger 3v3 team bot ($BOT)",
  "platform": "Java 17",
  "programmingLang": "Java",
  "gameTypes": ["custom", "melee", "1v1", "classic"]
}
EOF
  # cmd.exe script: prefer bundled runtime, then CHALLENGER_JAVA, then JAVA_HOME/PATH.
  printf '@echo off\r\n' > "$DIST/$BOT/$BOT.cmd"
  printf 'setlocal\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'set "BOTDIR=%%~dp0"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'for %%%%I in ("%%BOTDIR%%..") do set "TEAMDIR=%%%%~fI"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'set "JAVA_EXE=%%TEAMDIR%%\\runtime\\bin\\java.exe"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'if not exist "%%JAVA_EXE%%" if defined CHALLENGER_JAVA set "JAVA_EXE=%%CHALLENGER_JAVA%%"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'if not exist "%%JAVA_EXE%%" if defined JAVA_HOME set "JAVA_EXE=%%JAVA_HOME%%\\bin\\java.exe"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf 'if not exist "%%JAVA_EXE%%" set "JAVA_EXE=java"\r\n' >> "$DIST/$BOT/$BOT.cmd"
  printf '"%%JAVA_EXE%%" --add-opens java.base/sun.nio.ch=ALL-UNNAMED -Xms16m -Xmx48m -XX:MaxMetaspaceSize=64m -XX:ReservedCodeCacheSize=32m -XX:+UseSerialGC -Dfile.encoding=UTF-8 -cp "%%TEAMDIR%%\\lib\\*;%%BOTDIR%%classes" challenger.ChallengerBot\r\n' >> "$DIST/$BOT/$BOT.cmd"
done

echo "Built $DIST (version $VERSION)"
