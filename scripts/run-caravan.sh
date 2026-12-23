#!/usr/bin/env bash
# Build content and code, then run Project 4X-2 under the dev host. Extra args go to the engine and game
# (e.g. --select Shelby, --size 1920x1080, --frames 120 --capture shot.png).
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --content Game=games/CaravanWars/Content \
  --content Game=games/CaravanWars.Sim/Data \
  --out games/CaravanWars/Built \
  --codegen-mount Game --codegen games/CaravanWars/Assets.g.cs --namespace CaravanWars \
  --budget-mb 200
dotnet build games/CaravanWars -v q -nologo >/dev/null
dotnet build src/Rose.Host -v q -nologo >/dev/null
exec dotnet src/Rose.Host/bin/Debug/net10.0/rose.dll \
  --game games/CaravanWars/bin/Debug/net10.0/CaravanWars.dll --content games/CaravanWars/Built --tick-rate 20 "$@"
