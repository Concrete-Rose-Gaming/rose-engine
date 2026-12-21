#!/usr/bin/env bash
# Headless check of the 3D path: draw the Tennessee map with Shelby County selected and look at pixels.
set -euo pipefail
cd "$(dirname "$0")/.."
out="${1:-artifacts/caravan.png}"
mkdir -p "$(dirname "$out")"
run=(scripts/run-caravan.sh --frames 40 --fixed-delta 0.0333 --size 1280x720 --capture "$out" --play memphis --select Shelby --distance 240)
if [[ -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
  xvfb-run -a -s "-screen 0 1280x720x24" "${run[@]}"
else
  "${run[@]}"
fi
python3 - "$out" <<'PY'
import sys, zlib, struct
data = open(sys.argv[1], 'rb').read()
pos, idat = 8, b''
while pos < len(data):
    n, kind = struct.unpack('>I4s', data[pos:pos+8]); body = data[pos+8:pos+8+n]; pos += 12 + n
    if kind == b'IHDR': w, h, _, ctype = struct.unpack('>IIBB', body[:10])
    if kind == b'IDAT': idat += body
bpp = {2: 3, 6: 4}[ctype]; raw = zlib.decompress(idat); stride = w * bpp; rows = []; prev = bytearray(stride)
for y in range(h):
    i = y * (stride + 1); f = raw[i]; line = bytearray(raw[i+1:i+1+stride])
    for x in range(stride):
        a = line[x-bpp] if x >= bpp else 0; b = prev[x]; c = prev[x-bpp] if x >= bpp else 0
        if f == 1: line[x] = (line[x] + a) & 255
        elif f == 2: line[x] = (line[x] + b) & 255
        elif f == 3: line[x] = (line[x] + (a + b) // 2) & 255
        elif f == 4:
            p = a + b - c; pa, pb, pc = abs(p-a), abs(p-b), abs(p-c)
            line[x] = (line[x] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
    rows.append(line); prev = line
px = lambda x, y: tuple(rows[y][x*bpp:x*bpp+3])
near = lambda c, ref, tol=14: all(abs(p-q) <= tol for p, q in zip(c, ref))
grid = [px(x, y) for y in range(0, h, 2) for x in range(0, w, 2)]
count = lambda test: sum(1 for c in grid if test(c))
checks = {
    'the frame is 1280x720': (w, h) == (1280, 720),
    'haze fills the sky': near(px(640, 12), (219, 196, 163)),
    'the selected county wears the Memphis blue': count(lambda c: c[2] > 150 and c[2] > c[0] + 70 and c[2] > c[1] + 40) > 800,
    'the resource strip is drawn (steel)': near(px(300, 4), (200, 208, 217), 12) and count(lambda c: near(c, (47, 98, 181), 4)) > 20,
    'its outline is drawn (cream)': count(lambda c: near(c, (255, 242, 204), 6)) > 150,
    'its neighbours are outlined (rust)': count(lambda c: near(c, (204, 92, 46), 10)) > 100,
    'the info panel is drawn over the map (steel)': near(px(30, 660), (200, 208, 217), 12),
}
for name, ok in checks.items(): print(('PASS ' if ok else 'FAIL ') + name)
sys.exit(0 if all(checks.values()) else 1)
PY

# Troops mode: the Nashville army marches west.
troops="${out%.png}-troops.png"
run=(scripts/run-caravan.sh --frames 40 --fixed-delta 0.0333 --size 1280x720 --capture "$troops" --play nashville --mode Troops --march Davidson:Cheatham --days 1.5)
if [[ -z "${DISPLAY:-}" && -z "${WAYLAND_DISPLAY:-}" ]]; then
  xvfb-run -a -s "-screen 0 1280x720x24" "${run[@]}"
else
  "${run[@]}"
fi
test -s "$troops" && echo "PASS troops mode draws"
