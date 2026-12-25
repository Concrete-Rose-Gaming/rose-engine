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
PYTHONPATH=scripts PYTHONDONTWRITEBYTECODE=1 python3 - "$out" <<'PY'
import sys
from png import read_png
w, h, px = read_png(sys.argv[1])
assert (w, h) == (1280, 720), f'unexpected size {w}x{h}'
def near(c, ref, tol=40): return all(abs(a-b) <= tol for a, b in zip(c, ref))
def count(test, x0, x1, y0, y1): return sum(1 for x in range(x0, x1, 4) for y in range(y0, y1, 4) if test(px(x, y)))
purple = lambda c: c[2] > c[1] + 60 and c[2] > 90
checks = {
  'sky at the top': near(px(100, 20), (158, 184, 209)),
  'sunlit ground': near(px(1100, 650), (176, 191, 154)),
  'the character stands in front (purple limbs)': count(purple, 640, 840, 370, 560) > 100,
  'its face is textured (yellow)': near(px(745, 520), (190, 145, 50), 50),
  'it casts a shadow on the ground': near(px(700, 595), (88, 122, 110)),
  'the crowd is behind it': count(purple, 280, 920, 170, 370) > 300,
}
for name, ok in checks.items(): print(('PASS ' if ok else 'FAIL ') + name)
sys.exit(0 if all(checks.values()) else 1)
PY
