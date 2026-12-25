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
PYTHONPATH=scripts PYTHONDONTWRITEBYTECODE=1 python3 - "$out" "$tools_out" <<'PY'
import sys
from png import read_png
w, h, px = read_png(sys.argv[1])
assert (w, h) == (1280, 720), f'unexpected size {w}x{h}'
def near(c, ref, tol=40): return all(abs(a-b) <= tol for a, b in zip(c, ref))
checks = {
  'ground in the yard': near(px(80, 80), (60, 52, 70)),
  'the wall around the yard is darker than the ground': sum(px(20, 300)) < sum(px(80, 80)) * 0.8,
  'the bridge deck is planks (warm, brighter than the ground)': px(1096, 300)[0] > px(80, 80)[0] + 30 and px(1096, 300)[0] > px(1096, 300)[2],
  'hero belly pink below centre': near(px(640, 390), (240, 150, 160)),
  'hero is upright (crest above eyes is red)': px(640, 320)[0] > 150 and px(640, 320)[2] < 120,
  'an orbiter on the right edge of the ring': any(max(px(x, 360)) - min(px(x, 360)) > 80 for x in range(870, 920)),
  'a budling (green, from the shared atlas page) in the ring': any(px(x, y)[1] > px(x, y)[0] + 60 for y in range(180, 540, 3) for x in range(350, 940, 3)),
}
w2, h2, tp = read_png(sys.argv[2])
dark = lambda c: max(c) < 45
checks.update({
  'tools: menu bar across the top': all(dark(tp(x, 8)) for x in range(200, 1200, 50)) and not dark(px(600, 8)),
  'tools: entities window with text (light pixels inside a dark panel)': sum(1 for x in range(30, 230) for y in range(285, 300) if min(tp(x, y)) > 150) > 20,
  'tools: the game still draws beside the windows': near(tp(640, 390), (240, 150, 160)),
})
for name, ok in checks.items(): print(('PASS ' if ok else 'FAIL ') + name)
sys.exit(0 if all(checks.values()) else 1)
PY
