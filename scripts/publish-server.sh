#!/usr/bin/env bash
# Dedicated server release build: Native AOT, headless (no SDL, no GPU, no content). One file to copy to a VM.
#   scripts/publish-server.sh [rid]      -> artifacts/sandbox-server-<rid>/sandbox-server
#   rid: linux-x64 (cloud VMs), linux-arm64 (Raspberry Pi with a 64-bit OS; cross-builds from x64, see README)
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-linux-x64}"
rm -rf "artifacts/sandbox-server-$rid"
dotnet publish games/Sandbox.Server -c Release -r "$rid" -o "artifacts/sandbox-server-$rid" -nologo
du -sh "artifacts/sandbox-server-$rid"/* | sort -h
# Linux builds must run on glibc 2.34+ (Debian 12, Raspberry Pi OS Bookworm, Ubuntu 22.04); see RoseGlibcCompat.
if [[ "$rid" == linux-* && "$rid" != linux-musl-* ]] && command -v objdump >/dev/null; then
  newest="$(objdump -T "artifacts/sandbox-server-$rid/sandbox-server" | grep -o 'GLIBC_2\.[0-9]*' | sort -uV | tail -1)"
  if [[ "$(printf '%s\nGLIBC_2.34\n' "$newest" | sort -V | tail -1)" != GLIBC_2.34 ]]; then
    echo "sandbox-server-$rid needs $newest, newer than the GLIBC_2.34 we promise; bind the new symbol in glibc-compat.c" >&2
    exit 1
  fi
fi
