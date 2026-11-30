#!/usr/bin/env bash
# Build content and code, then run the Sandbox under the dev host. Extra args go to the engine
# (e.g. --frames 120 --capture shot.png).
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/build-content.sh
dotnet build games/Sandbox -v q -nologo >/dev/null
dotnet build src/Rose.Host -v q -nologo >/dev/null
exec dotnet src/Rose.Host/bin/Debug/net10.0/rose.dll \
  --game games/Sandbox/bin/Debug/net10.0/Sandbox.dll --content games/Sandbox/Built --tick-rate 20 "$@"
