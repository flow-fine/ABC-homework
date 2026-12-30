#!/usr/bin/env bash
# Creates a renamed sparring package from the current built package.
# usage: make_sparring.sh <dest-root> <TeamName> <Bot1> <Bot2> <Bot3> [version]
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DEST="$1"; TEAM="$2"; B1="$3"; B2="$4"; B3="$5"; VER="${6:-0.1.0}"
rm -rf "$DEST"
mkdir -p "$(dirname "$DEST")"
cp -r "$ROOT/dist/Challenger3V3" "$DEST"
cd "$DEST"
rm -rf ChallengerTeam
mkdir -p "${TEAM}Team"
cat > "${TEAM}Team/${TEAM}Team.json" <<EOF
{
  "name": "$TEAM",
  "version": "$VER",
  "authors": ["Sparring"],
  "description": "$TEAM sparring team",
  "teamMembers": ["$B1", "$B2", "$B3"]
}
EOF
i=0
for pair in "ChallengerAegis:$B1" "ChallengerLancer:$B2" "ChallengerOracle:$B3"; do
  old=${pair%%:*}; new=${pair##*:}
  mv "$old" "$new"
  mv "$new/$old.json" "$new/$new.json"
  mv "$new/$old.cmd" "$new/$new.cmd"
  sed -i "s/\"$old\"/\"$new\"/g; s/\"Challenger 3v3 team bot ($old)\"/\"$TEAM sparring bot ($new)\"/; s/\"$VER\"/\"$VER\"/" "$new/$new.json"
  sed -i "s/$old/$new/g" "$new/$new.cmd"
  i=$((i+1))
done
echo "Created $DEST"
