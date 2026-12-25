#!/usr/bin/env bash
# Build Rose Editor and open it. Arguments go to the editor: a project folder, --new 2D, --play, ...
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/build-editor-content.sh
dotnet build src/Rose.Editor -v q -nologo
# Exported games are copies of the player.
dotnet publish src/Rose.Player -c Release --use-current-runtime --self-contained -p:PublishSingleFile=true -v q -nologo \
  -o src/Rose.Editor/bin/Debug/net10.0/Built/Editor/Player
exec dotnet src/Rose.Editor/bin/Debug/net10.0/RoseEditor.dll "$@"
