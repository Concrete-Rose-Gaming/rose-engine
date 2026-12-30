#!/usr/bin/env bash
# Build the browser trial (games/WebTrial) into artifacts/web-trial: a folder any web server can serve.
# Needs: a .NET 11 SDK with the wasm-tools workload (DOTNET11, default dotnet), naga (cargo install naga-cli; ROSE_NAGA),
# and an SDL for browsers (ROSE_SDL_WEB: its libSDL3.a), made as games/WebTrial/README.md says.
# Extra args go to dotnet publish, e.g. -p:RunAOTCompilation=true for faster C# and a bigger download.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${ROSE_NAGA:?where naga is}" "${ROSE_SDL_WEB:?where the libSDL3.a for browsers is}"
export ROSE_NAGA
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --content Game=games/ModelViewer/Content \
  --content Sprites=games/Sandbox/Content/Creatures \
  --out games/WebTrial/Built
rm -rf artifacts/web-trial
python3 - games/WebTrial/Built games/WebTrial/wwwroot/content.json <<'PY'
import base64, json, pathlib, sys
files = sorted(f for f in pathlib.Path(sys.argv[1]).iterdir() if f.suffix not in ('.txt', '.lock'))
pathlib.Path(sys.argv[2]).write_text('[\n' + ',\n'.join(json.dumps({'name': f.name, 'data': base64.b64encode(f.read_bytes()).decode()}) for f in files) + '\n]\n')
PY
# .NET links a library under its file's name, and the engine asks for "SDL3".
mkdir -p games/WebTrial/obj && cp "$ROSE_SDL_WEB" games/WebTrial/obj/SDL3.a
"${DOTNET11:-dotnet}" publish games/WebTrial -c Release -o artifacts/web-trial -p:RoseSdl="$PWD/games/WebTrial/obj/SDL3.a" -nologo "$@"
