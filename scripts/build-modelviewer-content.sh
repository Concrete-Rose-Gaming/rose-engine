#!/usr/bin/env bash
# Compile engine + Model Viewer content into games/ModelViewer/Built and regenerate Assets.g.cs.
# Extra args go to forge (e.g. --content Extra=DIR).
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --content Game=games/ModelViewer/Content \
  --out games/ModelViewer/Built \
  --codegen-mount Game --codegen games/ModelViewer/Assets.g.cs --namespace ModelViewer \
  --budget-mb 400 "$@"
