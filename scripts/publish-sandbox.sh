#!/usr/bin/env bash
# Release build: Native AOT, game linked statically, content copied alongside. No tooling unless asked for.
set -euo pipefail
cd "$(dirname "$0")/.."
# publish-sandbox.sh [rid] [tools]: "tools" keeps the developer tools (F1, ImGui inspector) in the release build.
rid="${1:-linux-x64}"
tools=false
[[ "${2:-}" == "tools" ]] && tools=true
scripts/build-content.sh
rm -rf "artifacts/sandbox-$rid"
dotnet publish games/Sandbox -c Release -r "$rid" -p:MixerRid="$rid" -p:RoseStatic=true -p:RoseTools=$tools -o "artifacts/sandbox-$rid" -nologo
du -sh "artifacts/sandbox-$rid"/* | sort -h
