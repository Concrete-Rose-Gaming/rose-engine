#!/usr/bin/env bash
# Dedicated server release build: Native AOT, headless (no SDL, no GPU, no content). One file to copy to a VM.
#   scripts/publish-server.sh [rid]      -> artifacts/sandbox-server-<rid>/sandbox-server
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
rm -rf "artifacts/sandbox-server-$rid"
dotnet publish games/Sandbox.Server -c Release -r "$rid" -o "artifacts/sandbox-server-$rid" -nologo
du -sh "artifacts/sandbox-server-$rid"/* | sort -h
