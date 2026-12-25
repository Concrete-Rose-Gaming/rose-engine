#!/usr/bin/env bash
# Compile engine + Sandbox content into games/Sandbox/Built and regenerate Assets.g.cs.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --content Game=games/Sandbox/Content \
  --out games/Sandbox/Built \
  --codegen-mount Game --codegen games/Sandbox/Assets.g.cs --namespace Sandbox \
  --budget-mb 200 "$@"
# The simulation embeds its maps, so the dedicated server stays one file and always has its client's walls.
map_id="$(sed -n 's/^guid = //p' games/Sandbox/Content/Maps/crossing.ldtk.meta)"
cmp -s "games/Sandbox/Built/$map_id.rmap" games/Sandbox.Sim/Maps/crossing.rmap || cp "games/Sandbox/Built/$map_id.rmap" games/Sandbox.Sim/Maps/crossing.rmap
