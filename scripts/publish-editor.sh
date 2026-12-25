#!/usr/bin/env bash
# Release build of Rose Editor, with the player that exported games are made from. Self-contained single files (no .NET
# install needed); they compile and load scripts at run time, so they are not Native AOT, and any system can build them
# for any other.
#   scripts/publish-editor.sh [win-x64|linux-x64|osx-arm64] [OUTPUT FOLDER]
# The editor's content must be compiled already: scripts/build-editor-content.sh.
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
out="${2:-artifacts/editor-$rid}"
[[ -f src/Rose.Editor/Built/manifest.bin ]] || { echo "src/Rose.Editor/Built is missing: run scripts/build-editor-content.sh first" >&2; exit 1; }
rm -rf "$out"
publish() { # project, output
  # One at a time per project folder: the two share the engine's projects.
  dotnet publish "$1" -c Release -r "$rid" --self-contained -p:PublishSingleFile=true -p:RoseTools=false -o "$2" -nologo -v q
}
publish src/Rose.Editor "$out"
publish src/Rose.Player "$out/Built/Editor/Player"
find "$out" \( -name '*.pdb' -o -name '*.dbg' -o -name '*.xml' \) -delete
du -sh "$out"
