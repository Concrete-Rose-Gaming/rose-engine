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
content=games/WebTrial/wwwroot/content
# .bin on every name, because some web servers refuse endings they do not know.
rm -rf artifacts/web-trial "$content" && mkdir -p "$content"
for f in games/WebTrial/Built/*.*; do case "$f" in *.txt|*.lock) ;; *) cp "$f" "$content/$(basename "$f").bin" ;; esac; done
(cd "$content" && printf '["%s"]\n' "$(ls | paste -sd, | sed 's/,/","/g')" > /tmp/rose-web-files.$$ && mv /tmp/rose-web-files.$$ files.json)
# .NET links a library under its file's name, and the engine asks for "SDL3".
mkdir -p games/WebTrial/obj && cp "$ROSE_SDL_WEB" games/WebTrial/obj/SDL3.a
"${DOTNET11:-dotnet}" publish games/WebTrial -c Release -o artifacts/web-trial -p:RoseSdl="$PWD/games/WebTrial/obj/SDL3.a" -nologo "$@"
