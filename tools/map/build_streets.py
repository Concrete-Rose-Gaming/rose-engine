#!/usr/bin/env python3
"""Cut city blocks out of real street maps for the battles in towns.

    pip install shapely
    python3 tools/map/build_streets.py > games/CaravanWars.Sim/Maps/tennessee.streets

Streets come from streets/<county code>.txt, which hold the middle of a capital as the US Census Bureau maps it
(TIGERweb, public domain). Zones without such a file get an invented small-town grid; add "<code>-<zone>.txt" to
replace one, zone 0 being the middle of the county. Output, in field metres with north up:

    zone <county code> <zone>
    street <width> x,y x,y ...
    block x,y x,y ...
"""
import math, pathlib, random, sys
from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import unary_union
from shapely import affinity

HERE = pathlib.Path(__file__).parent
ZONES = HERE.parent.parent / 'games/CaravanWars.Sim/Maps/tennessee.zones'
SCALE = 1.6      # squads are drawn larger than life, so cities have to be as well
REACH = 660      # a field can lie in any direction, so keep a full circle
MAIN, SIDE = 40, 30


def read(path):
    center, lines = None, []
    for line in path.read_text().splitlines():
        if not line or line[0] == '#':
            continue
        if line.startswith('center'):
            center = tuple(map(float, line.split()[1:]))
            continue
        name, points = line.split('|')
        n = list(map(float, points.split()))
        lines.append((MAIN if name[0] == '!' else SIDE, LineString([((x - center[0]) * SCALE, (y - center[1]) * SCALE) for x, y in zip(n[::2], n[1::2])])))
    return lines


def invent(seed, count):
    """Main street, a few parallels and crossings, none quite regular."""
    r = random.Random(seed)
    out, reach = [], 300 if count <= 2 else 420
    for across in (False, True):
        at = -reach + r.uniform(0, 60)
        while at < reach:
            main = abs(at) < 75 and not across
            ends = [-reach - r.uniform(0, 50), reach + r.uniform(0, 50)]
            mid = at + r.uniform(-14, 14)
            line = [(at, ends[0]), (mid, 0), (at + r.uniform(-14, 14), ends[1])]
            out.append((MAIN if main else SIDE, LineString([(y, x) for x, y in line] if across else line)))
            at += r.uniform(125, 185)
    turn = r.uniform(-40, 40)
    return [(w, affinity.rotate(l, turn, origin=(0, 0))) for w, l in out]


def blocks(lines):
    paved = unary_union([l.buffer(w / 2, join_style=2, cap_style=2) for w, l in lines])
    faces = []
    for part in getattr(paved, 'geoms', [paved]):
        faces += [Polygon(hole) for hole in part.interiors]
    out = []
    for f in faces:
        # Nothing narrower than a house: slivers between two carriageways are just street.
        f = f.buffer(-11, join_style=2).buffer(11, join_style=2).simplify(4)
        for p in getattr(f, 'geoms', [f]):
            p = Polygon(p.exterior) if not p.is_empty else p
            if p.area < 3200 or not p.is_valid:
                continue
            out += split(p)
    return out


def split(p):
    """Very large blocks are cut by an alley, so that no squad holds half a district."""
    if p.area < 42000:
        return [p]
    r = list(p.minimum_rotated_rectangle.exterior.coords)
    a, b, c = r[0], r[1], r[2]
    if math.dist(a, b) < math.dist(b, c):
        a, b, c = b, c, r[3]
    (mx, my), (dx, dy) = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2), ((c[0] - b[0]), (c[1] - b[1]))
    cut = LineString([(mx - dx, my - dy), (mx + 2 * dx, my + 2 * dy)]).buffer(11, cap_style=2)
    rest = p.difference(cut)
    return [s for g in getattr(rest, 'geoms', [rest]) if g.area > 3200 for s in split(Polygon(g.exterior))]


def main():
    print('# City blocks and streets for battles in towns, in field metres, north up. Made by tools/map/build_streets.py.')
    print('# The five capitals follow US Census Bureau street maps (TIGERweb, public domain). The other towns are invented.')
    disc = Point(0, 0).buffer(REACH)
    for line in ZONES.read_text().splitlines():
        if not line or line[0] == '#':
            continue
        code, _, rest = [s.strip() for s in line.split('|')]
        count = 1 + len(rest.split(','))
        for zone in range(count):
            file = HERE / 'streets' / (f'{code}.txt' if zone == 0 else f'{code}-{zone}.txt')
            if not file.exists() and zone == 0:
                file = HERE / 'streets' / f'{code}-0.txt'
            lines = read(file) if file.exists() else invent(int(code) * 10 + zone, count)
            print('zone', code, zone)
            text = lambda points: ' '.join(f'{x:.0f},{y:.0f}' for x, y in points)
            for w, l in lines:
                cut = l.intersection(disc)
                for g in getattr(cut, 'geoms', [cut]):
                    if g.length > 25:
                        print('street', w, text(g.coords))
            for b in blocks(lines):
                if b.centroid.distance(Point(0, 0)) < REACH:
                    print('block', text(list(b.exterior.coords)[:-1]))


main()
