#!/usr/bin/env bash
# End-to-end smoke test: content build -> dev host -> GPU render -> PNG -> pixel checks.
# Headless on Linux: needs Xvfb and a Vulkan driver (mesa lavapipe works: mesa-vulkan-drivers).
set -euo pipefail
cd "$(dirname "$0")/.."
out="${1:-artifacts/smoke.png}"
mkdir -p "$(dirname "$out")"
args=(--frames 30 --fixed-delta 0.0166667 --size 1280x720 --capture "$out")
tools_out="${out%.png}-tools.png"
run() {
  if [[ -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
    command -v xvfb-run >/dev/null || { echo "no display and no xvfb-run" >&2; exit 1; }
    xvfb-run -a -s "-screen 0 1280x720x24" scripts/run-sandbox.sh "$@"
  else
    scripts/run-sandbox.sh "$@"
  fi
}
run "${args[@]}"
# Same frame with the developer tools open (F1): the ImGui overlay must draw over the game.
run --frames 30 --fixed-delta 0.0166667 --size 1280x720 --capture "$tools_out" --dev-tools
python3 -B scripts/check-frame.py sandbox "$out" tools "$tools_out"
