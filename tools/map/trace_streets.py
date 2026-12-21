#!/usr/bin/env python3
"""Trace a street map picture into the line files build_streets.py reads.

    pip install shapely scikit-image opencv-python-headless
    python3 tools/map/trace_streets.py PICTURES_DIR

PICTURES_DIR holds one <county code>-<zone>.jpg per town: 980 pixels or more showing 2000 x 2000 m, north up, streets
light on grey and main roads orange. That is what the export page of the US Census Bureau's TIGERweb service
(Transportation/MapServer, public domain) draws from its layers 8 and 6 with the labels off; street_pictures.txt lists
the places.
A frame around the map (the screenshot of a browser window) is cut away. Lines are good to about 2 m.
"""
import math, pathlib, sys
from collections import defaultdict
import cv2
import numpy as np
from shapely.geometry import LineString, Point, Polygon
from shapely.ops import unary_union
from skimage.morphology import skeletonize

HERE = pathlib.Path(__file__).parent
ZONES = HERE.parent.parent / 'games/CaravanWars.Sim/Maps/tennessee.zones'
ACROSS = 2000     # metres a picture shows
KEEP = 600        # metres around the middle that go into the file; a capital needs all there is, so its picture has to be centred well
CAPITALS = ('47157', '47037', '47093', '47065', '47149')
SEARCH = 460      # how far the middle may move to find the old town


def skeleton(picture):
    """One pixel wide streets, and which pixels are main roads."""
    p = picture.astype(int)
    grey = p.mean(axis=2)
    inside = np.argwhere(grey > 150)
    (top, left), (bottom, right) = inside.min(axis=0), inside.max(axis=0)
    p, grey = p[top:bottom + 1, left:right + 1], grey[top:bottom + 1, left:right + 1]
    main = (p[..., 2] - p[..., 0] > 45).astype(np.uint8)
    street = ((grey > 200.5) | (main > 0)).astype(np.uint8)
    street = cv2.medianBlur(street, 3)
    # Two carriageways of one road become one line.
    ground = np.pad(street, 12)
    ground = cv2.morphologyEx(ground, cv2.MORPH_CLOSE, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (13, 13)))[12:-12, 12:-12]
    return skeletonize(ground > 0), cv2.dilate(main, np.ones((5, 5), np.uint8)) > 0


def edges(thin):
    """The skeleton as lines between crossings and ends."""
    on = {(int(y), int(x)) for y, x in np.argwhere(thin)}
    def around(p):
        y, x = p
        out = [(y + a, x + b) for a, b in ((0, 1), (1, 0), (0, -1), (-1, 0)) if (y + a, x + b) in on]
        # A diagonal step only where no straight one leads to the same pixel.
        for a, b in ((1, 1), (1, -1), (-1, 1), (-1, -1)):
            if (y + a, x + b) in on and (y + a, x) not in on and (y, x + b) not in on:
                out.append((y + a, x + b))
        return out
    near = {p: around(p) for p in on}
    crossing, node = {p for p in on if len(near[p]) > 2}, {}
    middles = []
    for p in sorted(crossing):
        if p in node:
            continue
        stack, group = [p], []
        node[p] = len(middles)
        while stack:
            q = stack.pop()
            group.append(q)
            for r in near[q]:
                if r in crossing and r not in node:
                    node[r] = len(middles)
                    stack.append(r)
        middles.append(tuple(np.mean(group, axis=0)))
    for p in sorted(on):
        if len(near[p]) == 1:
            node[p] = len(middles)
            middles.append(p)
    out, used = [], set()
    for start in sorted(node):
        for step in near[start]:
            if node.get(step) == node[start] or (start, step) in used:
                continue
            path, before, here = [start], start, step
            while here not in node:
                path.append(here)
                before, here = here, next((q for q in near[here] if q != before), None)
                if here is None:
                    break
            if here is None:
                continue
            path.append(here)
            used.add((here, before))
            out.append((node[start], node[here], [middles[node[start]], *path[1:-1], middles[node[here]]]))
    return out, len(middles)


def through(parts):
    """Join pieces that run straight on over a crossing, so that a street is one line."""
    ends = defaultdict(list)
    for i, (a, b, main, line) in enumerate(parts):
        ends[a].append((i, 0))
        ends[b].append((i, 1))
    def way(i, end):
        line = parts[i][3] if end == 0 else parts[i][3][::-1]
        far = next((q for q in line if math.dist(q, line[0]) > 18), line[-1])
        return math.atan2(far[1] - line[0][1], far[0] - line[0][0])
    partner = {}
    for touching in ends.values():
        pairs = []
        for n, a in enumerate(touching):
            for b in touching[n + 1:]:
                bend = abs(math.remainder(way(*a) - way(*b) - math.pi, 2 * math.pi))
                if a[0] != b[0] and bend < 0.6 and parts[a[0]][2] == parts[b[0]][2]:
                    pairs.append((bend, a, b))
        for _, a, b in sorted(pairs):
            if a not in partner and b not in partner:
                partner[a], partner[b] = b, a
    done, out = set(), []
    for i in range(len(parts)):
        if i in done:
            continue
        at, seen = (i, 0), {i}
        while at in partner and partner[at][0] not in seen:
            at = (partner[at][0], 1 - partner[at][1])
            seen.add(at[0])
        line, (k, end) = [], at
        while k not in done:
            done.add(k)
            piece = parts[k][3] if end == 0 else parts[k][3][::-1]
            line += piece[1 if line else 0:]
            if (k, 1 - end) not in partner:
                break
            k, end = partner[(k, 1 - end)]
        out.append((parts[i][2], line))
    return out


def trace(picture):
    thin, main = skeleton(picture)
    size = thin.shape[0]
    metre = ACROSS / size
    place = lambda p: ((p[1] + 0.5) * metre - ACROSS / 2, ACROSS / 2 - (p[0] + 0.5) * metre)
    found, count = edges(thin)
    degree = defaultdict(int)
    for a, b, _ in found:
        degree[a] += 1
        degree[b] += 1
    parts = []
    for a, b, path in found:
        line = [place(p) for p in path]
        if min(degree[a], degree[b]) == 1 and LineString(line).length < 30:
            continue  # a driveway, or a hair of the skeleton
        share = np.mean([main[min(size - 1, int(y)), min(main.shape[1] - 1, int(x))] for y, x in path])
        parts.append((a, b, share > 0.5, line))
    return [(m, list(LineString(l).simplify(2.5).coords)) for m, l in through(parts) if LineString(l).length > 25]


def middle(lines):
    """Where the most city blocks are: the old town rather than wherever the point on the map fell."""
    paved = unary_union([LineString(l).buffer(9) for _, l in lines])
    faces = [Polygon(h) for g in getattr(paved, 'geoms', [paved]) for h in g.interiors]
    spots = [(f.centroid.x, f.centroid.y, 1 if f.area > 4000 else 0.6) for f in faces if 1500 < f.area < 30000]
    streets = unary_union([LineString(l) for _, l in lines])
    best = (-1, 0, 0)
    for x in range(-SEARCH, SEARCH + 1, 20):
        for y in range(-SEARCH, SEARCH + 1, 20):
            off = math.hypot(x, y)
            if off > SEARCH:
                continue
            worth = sum(w * max(0, 1 - math.hypot(a - x, b - y) / 420) for a, b, w in spots)
            worth += streets.intersection(Point(x, y).buffer(300, 8)).length / 1200
            worth += streets.intersection(Point(x, y).buffer(120, 8)).length / 250  # on a crossing, not in a field
            best = max(best, (worth * (1 - off / 2500), x, y))
    return best[1], best[2]


def main():
    pictures = pathlib.Path(sys.argv[1])
    for line in ZONES.read_text().splitlines():
        if not line or line[0] == '#':
            continue
        code, name, rest = [s.strip() for s in line.split('|')]
        names = [name] + [s.strip().rsplit(' ', 1)[0].removesuffix(' near') for s in rest.split(',')]
        for zone, town in enumerate(names):
            file = pictures / f'{code}-{zone}.jpg'
            if not file.exists():
                continue
            lines = trace(cv2.imread(str(file)))
            capital = zone == 0 and code in CAPITALS
            x, y = (0, 0) if capital else middle(lines)
            around = Point(x, y).buffer(ACROSS / 2 if capital else KEEP)
            out = [f'# {town}. US Census Bureau, TIGERweb, public domain. Traced from the map by trace_streets.py, metres. "!" marks a main street.', f'center {x} {y}']
            for m, l in lines:
                cut = LineString(l).intersection(around)
                for g in getattr(cut, 'geoms', [cut]):
                    if g.length > 25:
                        out.append(('!' if m else '') + 'street|' + ' '.join(f'{a:.0f} {b:.0f}' for a, b in g.coords))
            (HERE / 'streets' / (f'{code}.txt' if zone == 0 else f'{code}-{zone}.txt')).write_text('\n'.join(out) + '\n')
            print(code, zone, town, 'middle', x, y, 'lines', len(out) - 2)


main()
