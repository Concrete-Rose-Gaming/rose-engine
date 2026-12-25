#!/usr/bin/env bash
# Build Rose Editor and open it. Arguments go to the editor: a project folder, --new 2D, --play, ...
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/build-editor-content.sh
dotnet build src/Rose.Player -v q -nologo
dotnet build src/Rose.Editor -v q -nologo
# Exporting copies the player from here.
player=src/Rose.Editor/bin/Debug/net10.0/Built/Editor/Player
rm -rf "$player"
cp -R src/Rose.Player/bin/Debug/net10.0 "$player"
exec dotnet src/Rose.Editor/bin/Debug/net10.0/RoseEditor.dll "$@"
