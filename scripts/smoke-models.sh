#!/usr/bin/env bash
# End-to-end check of the 3D pass: the Model Viewer renders its glTF character and a small crowd, lit with a sun
# shadow, and the pixels are checked. Headless on Linux: needs Xvfb and a Vulkan driver, like smoke.sh.
set -euo pipefail
cd "$(dirname "$0")/.."
out="${1:-artifacts/smoke-models.png}"
mkdir -p "$(dirname "$out")"
cmd=(scripts/run-modelviewer.sh --frames 30 --fixed-delta 0.0166667 --size 1280x720 --yaw 200 --crowd 40 --capture "$out")
if [[ -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
  command -v xvfb-run >/dev/null || { echo "no display and no xvfb-run" >&2; exit 1; }
  xvfb-run -a -s "-screen 0 1280x720x24" "${cmd[@]}"
else
  "${cmd[@]}"
fi
python3 -B scripts/check-frame.py models "$out"
