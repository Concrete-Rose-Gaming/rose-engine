#!/usr/bin/env bash
# One-time setup so an x64 Ubuntu 24.04 machine (or CI) can build the linux-arm64 server for a Raspberry Pi:
# the arm64 C libraries and linker that Native AOT links against. Then: scripts/publish-server.sh linux-arm64
set -euo pipefail
sudo dpkg --add-architecture arm64
# Pin the existing mirrors to amd64 (they do not carry arm64) and get arm64 from ports.ubuntu.com.
grep -q '^Architectures:' /etc/apt/sources.list.d/ubuntu.sources \
  || sudo sed -i '/^Types: deb/a Architectures: amd64' /etc/apt/sources.list.d/ubuntu.sources
sudo tee /etc/apt/sources.list.d/arm64.sources >/dev/null <<'SOURCES'
Types: deb
URIs: http://ports.ubuntu.com/ubuntu-ports
Suites: noble noble-updates noble-security
Components: main universe
Architectures: arm64
SOURCES
sudo apt-get update
sudo apt-get install -y clang llvm gcc-aarch64-linux-gnu binutils-aarch64-linux-gnu zlib1g-dev:arm64
