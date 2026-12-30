#!/usr/bin/env bash
# The dedicated server as a container image, from a build that scripts/publish-server.sh made.
#   scripts/server-image.sh [linux-x64|linux-arm64] [name]      (name: rose-server)
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
name="${2:-rose-server}"
arch="${rid#linux-}"; [[ "$arch" == x64 ]] && arch=amd64
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -m 700 "$work/data"
cp "artifacts/sandbox-server-$rid/sandbox-server" "$work/sandbox-server-linux-$arch"
docker build -q --platform "linux/$arch" -t "$name" -f games/Sandbox.Server/Dockerfile "$work"
docker image inspect "$name" --format '{{.Size}}' | awk '{ printf "%.0f MB\n", $1 / 1e6 }'
