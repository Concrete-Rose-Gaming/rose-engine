#!/usr/bin/env bash
# Compile the engine's own content (shaders) for the editor and the games it exports, into src/Rose.Editor/Built.
# A project's own content is compiled by the editor itself.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build tools/Forge -v q -nologo >/dev/null
dotnet tools/Forge/bin/Debug/net10.0/forge.dll build \
  --content Engine=src/Rose.Engine/Content \
  --out src/Rose.Editor/Built "$@"
