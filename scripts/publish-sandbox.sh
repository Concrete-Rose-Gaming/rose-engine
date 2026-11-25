#!/usr/bin/env bash
# Release build: Native AOT, game linked statically, no tooling, content copied alongside.
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
scripts/build-content.sh
dotnet publish games/Sandbox -c Release -r "$rid" -p:RoseStatic=true -o "artifacts/sandbox-$rid" -nologo
du -sh "artifacts/sandbox-$rid"/* | sort -h
