#!/usr/bin/env python3
"""Cut city blocks out of real street maps for the battles in towns.

    pip install shapely
    python3 tools/map/build_streets.py > games/CaravanWars.Sim/Maps/tennessee.streets

Streets come from streets/<county code>.txt for the middle of a county and <county code>-<zone>.txt for its other
zones, all as the US Census Bureau maps them (TIGERweb, public domain). Traced by
trace_streets.py. Output, in field metres with north up:

    zone <county code> <zone>
    street <width> x,y x,y ...
    block x,y x,y ...
"""
import math, pathlib, sys
from shapely.geometry import LineString, Point, Polygon
from shapely.ops import substring, unary_union

HERE = pathlib.Path(__file__).parent
ZONES = HERE.parent.parent / 'games/CaravanWars.Sim/Maps/tennessee.zones'
SCALE = 1.6      # squads are drawn larger than life, so cities have to be as well
REACH = 660      # a field can lie in any direction, so keep a full circle
CAPITAL = 1420   # the same for the five capitals, whose fields are twice as wide and deep
MAIN, SIDE = 40, 30
OPEN = 75000     # ground between streets that is larger than this is fields and yards, not a block
CAPITALS = ('47157', '47037', '47093', '47065', '47149')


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


def pave(lines):
    return unary_union([l.buffer(w / 2, join_style=2, cap_style=2) for w, l in lines])


def blocks(paved, largest=math.inf):
    faces = []
    for part in getattr(paved, 'geoms', [paved]):
        faces += [Polygon(hole) for hole in part.interiors]
    out = []
    for f in faces:
        if f.area > largest:
            continue
        # Nothing narrower than a house: slivers between two carriageways are just street.
        f = f.buffer(-11, join_style=2).buffer(11, join_style=2).simplify(4)
        for p in getattr(f, 'geoms', [f]):
            p = Polygon(p.exterior) if not p.is_empty else p
            if p.area < 3200 or not p.is_valid:
                continue
            out += split(p)
    return out


def rows(lines, paved, built, long=105, deep=62):
    """Houses along the roads where no streets close a block: how most of a small town or suburb looks."""
    taken, out = unary_union([paved, *[b.buffer(16) for b in built]]), []
    for w, l in sorted(lines, key=lambda s: (-s[0], -s[1].length)):
        count = int(l.length // (long + 14))
        if count == 0:
            continue
        step = l.length / count
        for i in range(count):
            piece = substring(l, i * step + 7, (i + 1) * step - 7)
            for side in (1, -1):
                lot = piece.buffer(side * (w / 2 + deep), single_sided=True, join_style=2).buffer(0)
                # Clear of every street and of what stands there already.
                lot = lot.difference(taken).buffer(-14, join_style=2).buffer(14, join_style=2)
                lot = max(getattr(lot, 'geoms', [lot]), key=lambda g: g.area)
                if lot.is_empty or lot.area < 0.55 * long * deep:
                    continue
                lot = Polygon(lot.exterior).simplify(4)
                if not lot.is_valid or lot.area / lot.minimum_rotated_rectangle.area < 0.6:
                    continue
                out.append(lot)
                taken = taken.union(lot.buffer(16))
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
    print('# From US Census Bureau street maps (TIGERweb, public domain).')
    for line in ZONES.read_text().splitlines():
        if not line or line[0] == '#':
            continue
        code, _, rest = [s.strip() for s in line.split('|')]
        count = 1 + len(rest.split(','))
        for zone in range(count):
            reach = CAPITAL if zone == 0 and code in CAPITALS else REACH
            disc = Point(0, 0).buffer(reach)
            lines = read(HERE / 'streets' / (f'{code}.txt' if zone == 0 else f'{code}-{zone}.txt'))
            print('zone', code, zone)
            text = lambda points: ' '.join(f'{x:.0f},{y:.0f}' for x, y in points)
            for w, l in lines:
                cut = l.intersection(disc)
                for g in getattr(cut, 'geoms', [cut]):
                    if g.length > 25:
                        print('street', w, text(g.coords))
            paved = pave(lines)
            built = blocks(paved, OPEN)
            near = [(w, l.intersection(disc.buffer(150))) for w, l in lines]
            near = [(w, g) for w, l in near for g in getattr(l, 'geoms', [l]) if g.length > 0]
            built += rows(near, paved, built)
            for b in built:
                if b.centroid.distance(Point(0, 0)) < reach:
                    print('block', text(list(b.exterior.coords)[:-1]))


main()
