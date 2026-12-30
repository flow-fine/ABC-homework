#!/usr/bin/env bash
# Usage: tools/eval_suite.sh <tag> <rounds> <width> <height> <Opponent1> [Opponent2 ...]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TAG="$1"; ROUNDS="$2"; W="$3"; H="$4"; shift 4
for OPP in "$@"; do
  bash "$ROOT/tools/eval_one.sh" "$OPP" "${TAG}_${OPP}_${W}x${H}" "$ROUNDS" "$W" "$H"
done
