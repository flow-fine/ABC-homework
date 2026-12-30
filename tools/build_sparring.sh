#!/usr/bin/env bash
# Builds one sparring team set under sparring/<Team>3V3.
# Usage: tools/build_sparring.sh <TeamName> <Bot1> <Bot2> <Bot3> [...]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
JDK="${CHALLENGER_JDK:-$ROOT/_materials/jdk17}"
JAVAC="$JDK/bin/javac.exe"
[ -x "$JAVAC" ] || JAVAC="javac"
[ "$#" -ge 2 ] || { echo "usage: $0 <TeamName> <Bot1> <Bot2> <Bot3>" >&2; exit 2; }
TEAM="$1"; shift
BOTS=("$@")
VERSION="${SPARRING_VERSION:-0.1.0}"

mkdir -p "$ROOT/build/sparring_classes"
rm -rf "$ROOT/build/sparring_classes"/*
"$JAVAC" -encoding UTF-8 -cp "$ROOT/lib/robocode-tankroyale-bot-api-java.jar" \
  -d "$ROOT/build/sparring_classes" "$ROOT"/tools/sparring/java/challenger/sparring/*.java

OUT="$ROOT/sparring/${TEAM}3V3"
rm -rf "$OUT"
mkdir -p "$OUT/lib" "$OUT/${TEAM}Team"
cp "$ROOT/lib/robocode-tankroyale-bot-api-java.jar" "$OUT/lib/"

{
  echo "{"
  echo "  \"name\": \"$TEAM\","
  echo "  \"version\": \"$VERSION\","
  echo "  \"authors\": [\"ChallengerSparring\"],"
  echo "  \"description\": \"Sparring team $TEAM\","
  printf '  "teamMembers": ['
  sep=""
  for B in "${BOTS[@]}"; do printf '%s"%s"' "$sep" "$B"; sep=", "; done
  echo "]"
  echo "}"
} > "$OUT/${TEAM}Team/${TEAM}Team.json"

for B in "${BOTS[@]}"; do
  mkdir -p "$OUT/$B/classes/challenger/sparring"
  cp "$ROOT"/build/sparring_classes/challenger/sparring/*.class "$OUT/$B/classes/challenger/sparring/"
  cat > "$OUT/$B/$B.json" <<JSON
{
  "name": "$B",
  "base": "$B",
  "version": "$VERSION",
  "authors": ["ChallengerSparring"],
  "description": "Sparring opponent $B",
  "platform": "Java 17",
  "programmingLang": "Java",
  "gameTypes": ["custom", "melee", "1v1", "classic"]
}
JSON
  printf '@echo off\r\n' > "$OUT/$B/$B.cmd"
  printf 'setlocal\r\n' >> "$OUT/$B/$B.cmd"
  printf 'set "BOTDIR=%%~dp0"\r\n' >> "$OUT/$B/$B.cmd"
  printf 'for %%%%I in ("%%BOTDIR%%..") do set "TEAMDIR=%%%%~fI"\r\n' >> "$OUT/$B/$B.cmd"
  printf 'set "JAVA_EXE=%%TEAMDIR%%\\runtime\\bin\\java.exe"\r\n' >> "$OUT/$B/$B.cmd"
  printf 'if defined CHALLENGER_JAVA set "JAVA_EXE=%%CHALLENGER_JAVA%%"\r\n' >> "$OUT/$B/$B.cmd"
  printf 'if not exist "%%JAVA_EXE%%" if defined JAVA_HOME set "JAVA_EXE=%%JAVA_HOME%%\\bin\\java.exe"\r\n' >> "$OUT/$B/$B.cmd"
  printf 'if not exist "%%JAVA_EXE%%" set "JAVA_EXE=java"\r\n' >> "$OUT/$B/$B.cmd"
  printf '"%%JAVA_EXE%%" --add-opens java.base/sun.nio.ch=ALL-UNNAMED -Xms16m -Xmx48m -XX:MaxMetaspaceSize=64m -XX:ReservedCodeCacheSize=32m -XX:+UseSerialGC -Dfile.encoding=UTF-8 -cp "%%TEAMDIR%%\\lib\\*;%%BOTDIR%%classes" challenger.sparring.SparringBot\r\n' >> "$OUT/$B/$B.cmd"
done
echo "Built sparring team $TEAM at $OUT"
