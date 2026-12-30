#!/usr/bin/env bash
# Runs one EvalRunner game: Challenger vs sparring/<Opponent>3V3.
# Usage: tools/eval_one.sh <OpponentTeam> <Label> [rounds] [width] [height]
set -euo pipefail
ROOT="D:/新C/结课任务/ChallengerTeam"
OPP="$1"; LABEL="$2"; ROUNDS="${3:-1}"; W="${4:-800}"; H="${5:-600}"
JAVA="${CHALLENGER_JAVA:-$ROOT/_materials/jdk17/bin/java.exe}"
PORT=$((7700 + RANDOM % 1000))
BOOT="$ROOT/dist/Challenger3V3/ChallengerTeam;$ROOT/sparring/${OPP}3V3/${OPP}Team"
"$JAVA" --add-opens java.base/sun.nio.ch=ALL-UNNAMED -Xmx256m \
  -cp "$ROOT/build/tools;$ROOT/_materials/platform_lib/robocode-tankroyale-server.jar" EvalRunner \
  --java "$JAVA" \
  --server-jar "$ROOT/_materials/platform_lib/robocode-tankroyale-server.jar" \
  --booter-jar "$ROOT/_materials/platform_lib/robocode-tankroyale-booter.jar" \
  --boot-dirs "$BOOT" --bot-count 6 --rounds "$ROUNDS" --width "$W" --height "$H" --tps 60 \
  --out "$ROOT/experiments/${LABEL}.json" --log-dir "$ROOT/logs" --label "$LABEL" --port "$PORT" >/dev/null
