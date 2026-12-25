#!/usr/bin/env bash
# Build content and code, then run the Model Viewer under the dev host. It shows every glTF model in
# games/ModelViewer/Content/Models playing its clips. --extra DIR adds a folder of your own .glb/.gltf files.
# Other args go to the engine and viewer (e.g. --crowd 400, --yaw 180, --frames 120 --capture shot.png).
set -euo pipefail
from="$PWD"
cd "$(dirname "$0")/.."
extra=()
args=()
while [[ $# -gt 0 ]]; do
  if [[ "$1" == "--extra" ]]; then extra=(--content "Extra=$(cd "$from" && realpath "$2")"); shift 2; else args+=("$1"); shift; fi
done
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --content Game=games/ModelViewer/Content \
  "${extra[@]}" \
  --out games/ModelViewer/Built \
  --codegen-mount Game --codegen games/ModelViewer/Assets.g.cs --namespace ModelViewer \
  --budget-mb 400 >/dev/null
dotnet build games/ModelViewer -v q -nologo >/dev/null
dotnet build src/Rose.Host -v q -nologo >/dev/null
exec dotnet src/Rose.Host/bin/Debug/net10.0/rose.dll \
  --game games/ModelViewer/bin/Debug/net10.0/ModelViewer.dll --content games/ModelViewer/Built "${args[@]}"
