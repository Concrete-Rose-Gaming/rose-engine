#!/usr/bin/env python3
"""Draw the stand-in HUD icons and shapes into one atlas, and write where each one is for the game.

    python3 tools/ui/draw_icons.py games/CaravanWars/Content/Ui/icons.png games/CaravanWars/UiIcons.g.cs

Every icon is a 64x64 cell. Shapes (disc, ring, pill ends, row points, banner bottom) are white so they can be
tinted; icons are in colour. Replace icons.png with real art of the same layout and nothing else needs to change.
Needs cairocffi.
"""
import math, sys
import cairocffi as cairo

CELL, COLS = 64, 16
names = []
surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, CELL * COLS, CELL * 4)
cr = cairo.Context(surface)


def rgb(h, a=1.0):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)) + (a,)


def icon(name):
    """Decorator: draw into the next cell, in a 64x64 space."""
    def wrap(fn):
        i = len(names)
        names.append(name)
        cr.save()
        cr.translate((i % COLS) * CELL, (i // COLS) * CELL)
        cr.rectangle(0, 0, CELL, CELL)
        cr.clip()
        fn(cr)
        cr.restore()
        return fn
    return wrap


def fill(c, color, path):
    c.set_source_rgba(*rgb(color) if isinstance(color, str) else color)
    path()
    c.fill()


def outline(c, width=2.2, color='#1d2229'):
    c.set_line_width(width)
    c.set_source_rgba(*rgb(color))
    c.set_line_join(cairo.LINE_JOIN_ROUND)
    c.set_line_cap(cairo.LINE_CAP_ROUND)


def rounded(c, x, y, w, h, r):
    c.new_sub_path()
    c.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    c.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    c.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    c.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    c.close_path()


def star(c, cx, cy, r, inner=0.42, turn=-math.pi / 2):
    for k in range(10):
        a = turn + k * math.pi / 5
        rr = r if k % 2 == 0 else r * inner
        (c.move_to if k == 0 else c.line_to)(cx + rr * math.cos(a), cy + rr * math.sin(a))
    c.close_path()


# ---- Shapes, white, for tinting ----

@icon('Disc')
def _(c):
    c.arc(32, 32, 31, 0, 2 * math.pi)
    fill(c, '#ffffff', lambda: None)


@icon('Ring')
def _(c):
    c.arc(32, 32, 31, 0, 2 * math.pi)
    c.arc_negative(32, 32, 24, 2 * math.pi, 0)
    c.set_fill_rule(cairo.FILL_RULE_EVEN_ODD)
    fill(c, '#ffffff', lambda: None)


@icon('CapLeft')
def _(c):
    c.arc(64, 32, 31.5, math.pi / 2, 3 * math.pi / 2)
    c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('CapRight')
def _(c):
    c.arc(0, 32, 31.5, -math.pi / 2, math.pi / 2)
    c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('PointLeft')
def _(c):
    c.move_to(64, 0); c.line_to(64, 64); c.line_to(18, 64); c.line_to(0, 32); c.line_to(18, 0); c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('PointRight')
def _(c):
    c.move_to(0, 0); c.line_to(46, 0); c.line_to(64, 32); c.line_to(46, 64); c.line_to(0, 64); c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('Notch')
def _(c):
    # The bottom of a banner: full width at the top, a shallow point in the middle.
    c.move_to(0, 0); c.line_to(64, 0); c.line_to(64, 24); c.line_to(32, 64); c.line_to(0, 24); c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('Slant')
def _(c):
    # The bottom edge of the resource strip: higher on the right.
    c.move_to(0, 0); c.line_to(64, 0); c.line_to(64, 40); c.line_to(0, 64); c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('Play')
def _(c):
    c.move_to(20, 14); c.line_to(50, 32); c.line_to(20, 50); c.close_path()
    fill(c, '#ffffff', lambda: None)


@icon('Pause')
def _(c):
    c.rectangle(18, 14, 10, 36); c.rectangle(36, 14, 10, 36)
    fill(c, '#ffffff', lambda: None)


@icon('Dots')
def _(c):
    for x in (18, 32, 46):
        c.arc(x, 32, 5, 0, 2 * math.pi); c.close_path()
    fill(c, '#ffffff', lambda: None)


# ---- Resources ----

@icon('Food')
def _(c):
    # A tin can with a red label and a tomato.
    rounded(c, 18, 8, 28, 48, 5); fill(c, '#c9ced4', lambda: None)
    c.rectangle(18, 18, 28, 26); fill(c, '#d6262b', lambda: None)
    c.rectangle(18, 18, 28, 4); fill(c, '#f4f4f4', lambda: None)
    c.arc(32, 33, 6.5, 0, 2 * math.pi); fill(c, '#f04a2c', lambda: None)
    c.rectangle(30, 25, 4, 3); fill(c, '#2f8a3b', lambda: None)
    rounded(c, 18, 8, 28, 48, 5); outline(c); c.stroke()
    for y in (12, 52):
        c.move_to(19, y); c.line_to(45, y); outline(c, 1.4, '#7d858f'); c.stroke()


@icon('Fuel')
def _(c):
    # A red jerry can.
    c.move_to(14, 18); c.line_to(26, 8); c.line_to(48, 8); c.line_to(50, 10); c.line_to(50, 56); c.line_to(14, 56); c.close_path()
    fill(c, '#c51f25', lambda: None)
    c.move_to(14, 18); c.line_to(26, 8); c.line_to(48, 8); c.line_to(50, 10); c.line_to(50, 56); c.line_to(14, 56); c.close_path()
    outline(c); c.stroke()
    rounded(c, 30, 12, 14, 6, 3); fill(c, '#8f1418', lambda: None)
    c.move_to(20, 26); c.line_to(44, 50); c.move_to(44, 26); c.line_to(20, 50); outline(c, 3, '#8f1418'); c.stroke()
    c.move_to(14, 14); c.line_to(8, 6); outline(c, 3); c.stroke()


@icon('Scrap')
def _(c):
    # A steel I-beam, seen end on and along.
    c.move_to(6, 40); c.line_to(44, 18); c.line_to(58, 22); c.line_to(20, 44); c.close_path(); fill(c, '#7f97b5', lambda: None)
    c.move_to(6, 48); c.line_to(44, 26); c.line_to(58, 30); c.line_to(20, 52); c.close_path(); fill(c, '#4f6886', lambda: None)
    c.move_to(6, 40); c.line_to(20, 44); c.line_to(20, 52); c.line_to(6, 48); c.close_path(); fill(c, '#334659', lambda: None)
    c.move_to(6, 40); c.line_to(44, 18); c.line_to(58, 22); c.line_to(58, 30); c.line_to(20, 52); c.line_to(6, 48); c.close_path()
    outline(c, 1.8); c.stroke()


@icon('Recruits')
def _(c):
    # A camouflage helmet.
    c.move_to(6, 42); c.curve_to(8, 14, 56, 14, 58, 42); c.close_path(); fill(c, '#5b6b3a', lambda: None)
    for x, y, r, col in ((20, 30, 6, '#3c4826'), (38, 24, 5, '#7d8a52'), (46, 34, 5, '#3c4826'), (28, 38, 4, '#8e7a4f')):
        c.arc(x, y, r, 0, 2 * math.pi); fill(c, col, lambda: None)
    c.move_to(4, 42); c.line_to(60, 42); c.line_to(56, 48); c.line_to(8, 48); c.close_path(); fill(c, '#47552c', lambda: None)
    c.move_to(6, 42); c.curve_to(8, 14, 56, 14, 58, 42); c.line_to(60, 42); c.line_to(56, 48); c.line_to(8, 48); c.line_to(4, 42); c.close_path()
    outline(c); c.stroke()
    c.move_to(14, 48); c.curve_to(18, 58, 44, 58, 50, 48); outline(c, 1.6, '#3a2a18'); c.stroke()


# ---- Map modes, drawn to sit inside a blue disc ----

@icon('Terrain')
def _(c):
    c.move_to(4, 50); c.line_to(24, 18); c.line_to(36, 36); c.line_to(44, 26); c.line_to(60, 50); c.close_path(); fill(c, '#a9b4b8', lambda: None)
    c.move_to(24, 18); c.line_to(30, 28); c.line_to(26, 26); c.line_to(21, 30); c.line_to(18, 28); c.close_path(); fill(c, '#ffffff', lambda: None)
    c.move_to(44, 26); c.line_to(49, 34); c.line_to(44, 32); c.line_to(40, 32); c.close_path(); fill(c, '#ffffff', lambda: None)
    c.move_to(4, 50); c.line_to(60, 50); c.line_to(60, 54); c.line_to(4, 54); c.close_path(); fill(c, '#5e8b4a', lambda: None)


@icon('Roads')
def _(c):
    c.move_to(26, 12); c.line_to(38, 12); c.line_to(58, 54); c.line_to(6, 54); c.close_path(); fill(c, '#7b8189', lambda: None)
    for y0, y1 in ((16, 22), (27, 35), (40, 50)):
        c.move_to(32, y0); c.line_to(32, y1); outline(c, 2.5, '#ffffff'); c.stroke()
    c.move_to(26, 12); c.line_to(6, 54); c.move_to(38, 12); c.line_to(58, 54); outline(c, 1.6, '#e6e6e6'); c.stroke()


@icon('Factions')
def _(c):
    # Three stars in a ring, as on the Tennessee flag.
    c.arc(32, 32, 24, 0, 2 * math.pi); fill(c, '#ffffff', lambda: None)
    c.arc(32, 32, 20, 0, 2 * math.pi); fill(c, '#3758c9', lambda: None)
    for a in (-90, 30, 150):
        star(c, 32 + 10 * math.cos(math.radians(a)), 32 + 10 * math.sin(math.radians(a)), 8.5, turn=math.radians(a + 180))
        fill(c, '#ffffff', lambda: None)


@icon('People')
def _(c):
    for x, y, s, col in ((16, 24, 0.85, '#c9d3ea'), (48, 24, 0.85, '#c9d3ea'), (32, 20, 1.0, '#ffffff'), (23, 26, 0.9, '#ffffff'), (41, 26, 0.9, '#ffffff')):
        c.arc(x, y, 5.5 * s, 0, 2 * math.pi); fill(c, col, lambda: None)
        rounded(c, x - 8 * s, y + 7 * s, 16 * s, 22 * s, 5 * s); fill(c, col, lambda: None)


@icon('Trade')
def _(c):
    # A sack spilling grain.
    c.move_to(14, 54); c.curve_to(8, 30, 18, 20, 26, 16); c.line_to(40, 16); c.curve_to(52, 24, 56, 40, 50, 54); c.close_path()
    fill(c, '#b8925a', lambda: None)
    c.move_to(14, 54); c.curve_to(8, 30, 18, 20, 26, 16); c.line_to(40, 16); c.curve_to(52, 24, 56, 40, 50, 54); c.close_path()
    outline(c, 1.8, '#5d4423'); c.stroke()
    c.move_to(24, 16); c.line_to(42, 16); outline(c, 3, '#5d4423'); c.stroke()
    for x, y in ((48, 50), (54, 47), (51, 55), (57, 53), (44, 56)):
        c.arc(x, y, 2.3, 0, 2 * math.pi); fill(c, '#f0c84a', lambda: None)


@icon('Troops')
def _(c):
    for x0 in (14, 34):
        c.move_to(x0, 50); c.line_to(x0 + 16, 12); outline(c, 4, '#2a2f36'); c.stroke()
    c.move_to(10, 30); c.line_to(54, 30); outline(c, 3, '#ffffff'); c.stroke()
    star(c, 32, 46, 9); fill(c, '#ffffff', lambda: None)


@icon('Influence')
def _(c):
    # A loudhailer.
    c.move_to(12, 26); c.line_to(42, 12); c.line_to(42, 50); c.line_to(12, 38); c.close_path(); fill(c, '#ffffff', lambda: None)
    c.rectangle(6, 26, 8, 12); fill(c, '#d8dde6', lambda: None)
    for r in (8, 14):
        c.arc(42, 31, r, -0.7, 0.7); outline(c, 2.5, '#ffffff'); c.stroke()


@icon('Diplomacy')
def _(c):
    # Two flags crossed.
    for flip in (1, -1):
        c.save(); c.translate(32, 32); c.scale(flip, 1); c.translate(-32, -32)
        c.move_to(20, 56); c.line_to(36, 8); outline(c, 3, '#ffffff'); c.stroke()
        c.move_to(36, 8); c.line_to(54, 14); c.line_to(48, 26); c.line_to(31, 22); c.close_path()
        fill(c, '#ffffff' if flip > 0 else '#f2c94c', lambda: None)
        c.restore()


@icon('Wealth')
def _(c):
    for i, y in enumerate((48, 40, 32, 24)):
        c.save(); c.scale(1, 0.45)
        c.arc(32, y / 0.45, 16, 0, 2 * math.pi); c.restore()
        fill(c, '#e8b93a' if i % 2 == 0 else '#c99a25', lambda: None)
    c.save(); c.scale(1, 0.45); c.arc(32, 24 / 0.45, 16, 0, 2 * math.pi); c.restore(); outline(c, 1.6, '#7a5a12'); c.stroke()


@icon('Cultures')
def _(c):
    rounded(c, 6, 10, 32, 22, 6); fill(c, '#ffffff', lambda: None)
    c.move_to(14, 32); c.line_to(12, 40); c.line_to(22, 32); fill(c, '#ffffff', lambda: None)
    rounded(c, 26, 26, 32, 22, 6); fill(c, '#f2c94c', lambda: None)
    c.move_to(50, 48); c.line_to(52, 56); c.line_to(42, 48); fill(c, '#f2c94c', lambda: None)


@icon('Happiness')
def _(c):
    c.arc(32, 32, 22, 0, 2 * math.pi); fill(c, '#f2c94c', lambda: None)
    for x in (24, 40):
        c.arc(x, 27, 3, 0, 2 * math.pi); fill(c, '#2a2f36', lambda: None)
    c.arc(32, 32, 12, 0.35, math.pi - 0.35); outline(c, 3, '#2a2f36'); c.stroke()


@icon('Population')
def _(c):
    c.arc(32, 20, 9, 0, 2 * math.pi); fill(c, '#ffffff', lambda: None)
    rounded(c, 18, 31, 28, 26, 9); fill(c, '#ffffff', lambda: None)


# ---- Goods and things to build or raise, for the menus ----

@icon('Wares')
def _(c):
    c.rectangle(12, 20, 40, 34); fill(c, '#b88a4e', lambda: None)
    c.rectangle(12, 20, 40, 34); outline(c); c.stroke()
    c.move_to(12, 20); c.line_to(52, 54); c.move_to(52, 20); c.line_to(12, 54); outline(c, 2, '#6b4b22'); c.stroke()
    c.move_to(8, 20); c.line_to(20, 10); c.line_to(60, 10); c.line_to(52, 20); c.close_path(); fill(c, '#d3a76a', lambda: None)


@icon('Rifle')
def _(c):
    c.save(); c.translate(32, 32); c.rotate(-0.6); c.translate(-32, -32)
    rounded(c, 4, 28, 56, 7, 2); fill(c, '#23272d', lambda: None)
    c.move_to(14, 33); c.line_to(20, 33); c.line_to(16, 46); c.line_to(10, 46); c.close_path(); fill(c, '#23272d', lambda: None)
    c.move_to(30, 34); c.curve_to(32, 42, 38, 44, 40, 46); c.line_to(44, 44); c.curve_to(40, 40, 36, 36, 36, 34); fill(c, '#23272d', lambda: None)
    c.move_to(4, 30); c.line_to(0, 40); c.line_to(6, 40); c.line_to(12, 32); fill(c, '#5a3d22', lambda: None)
    c.restore()


@icon('Truck')
def _(c):
    rounded(c, 6, 24, 34, 18, 3); fill(c, '#c94a3a', lambda: None)
    c.move_to(40, 24); c.line_to(50, 24); c.line_to(58, 34); c.line_to(58, 42); c.line_to(40, 42); c.close_path(); fill(c, '#c94a3a', lambda: None)
    c.move_to(43, 27); c.line_to(49, 27); c.line_to(54, 34); c.line_to(43, 34); c.close_path(); fill(c, '#d7eaf5', lambda: None)
    for x in (18, 48):
        c.arc(x, 44, 7, 0, 2 * math.pi); fill(c, '#2a2f36', lambda: None)
        c.arc(x, 44, 3, 0, 2 * math.pi); fill(c, '#b8bec6', lambda: None)


@icon('Tank')
def _(c):
    rounded(c, 4, 34, 56, 16, 8); fill(c, '#4c5a34', lambda: None)
    for x in range(12, 56, 8):
        c.arc(x, 42, 3, 0, 2 * math.pi); fill(c, '#2a2f36', lambda: None)
    rounded(c, 18, 22, 26, 14, 5); fill(c, '#5e6e40', lambda: None)
    c.rectangle(42, 26, 20, 4); fill(c, '#3c4826', lambda: None)


@icon('Helicopter')
def _(c):
    c.move_to(6, 16); c.line_to(58, 16); outline(c, 3, '#2a2f36'); c.stroke()
    c.rectangle(31, 16, 3, 8); fill(c, '#2a2f36', lambda: None)
    c.save(); c.scale(1, 0.6); c.arc(28, 36 / 0.6 + 4, 16, 0, 2 * math.pi); c.restore(); fill(c, '#5c6a72', lambda: None)
    c.move_to(40, 38); c.line_to(60, 34); c.line_to(60, 38); c.line_to(42, 44); fill(c, '#5c6a72', lambda: None)
    c.move_to(14, 54); c.line_to(42, 54); outline(c, 2, '#2a2f36'); c.stroke()


@icon('Farm')
def _(c):
    c.move_to(10, 30); c.line_to(32, 12); c.line_to(54, 30); c.line_to(54, 54); c.line_to(10, 54); c.close_path(); fill(c, '#b3322b', lambda: None)
    c.rectangle(25, 36, 14, 18); fill(c, '#f4f4f4', lambda: None)
    c.move_to(25, 36); c.line_to(39, 54); c.move_to(39, 36); c.line_to(25, 54); outline(c, 1.6, '#b3322b'); c.stroke()


@icon('Factory')
def _(c):
    c.move_to(6, 54); c.line_to(6, 30); c.line_to(20, 38); c.line_to(20, 30); c.line_to(34, 38); c.line_to(34, 30); c.line_to(48, 38); c.line_to(48, 12)
    c.line_to(56, 12); c.line_to(56, 54); c.close_path(); fill(c, '#6f7a86', lambda: None)
    for x in (12, 26, 40):
        c.rectangle(x, 44, 6, 6); fill(c, '#f2c94c', lambda: None)


@icon('Fort')
def _(c):
    c.move_to(8, 54); c.line_to(8, 22); c.line_to(16, 22); c.line_to(16, 28); c.line_to(24, 28); c.line_to(24, 22); c.line_to(40, 22); c.line_to(40, 28)
    c.line_to(48, 28); c.line_to(48, 22); c.line_to(56, 22); c.line_to(56, 54); c.close_path(); fill(c, '#8b8f86', lambda: None)
    c.move_to(26, 54); c.line_to(26, 42); c.arc(32, 42, 6, math.pi, 0); c.line_to(38, 54); c.close_path(); fill(c, '#3a3d38', lambda: None)


@icon('Tower')
def _(c):
    c.move_to(32, 10); c.line_to(18, 56); c.move_to(32, 10); c.line_to(46, 56); c.move_to(24, 36); c.line_to(40, 36); c.move_to(21, 46); c.line_to(43, 46)
    outline(c, 2.6, '#c9ced4'); c.stroke()
    for r in (7, 13):
        c.arc(32, 10, r, -2.4, -0.7); outline(c, 2.2, '#f2c94c'); c.stroke()


@icon('Plane')
def _(c):
    rounded(c, 8, 28, 50, 8, 4); fill(c, '#d9dee4', lambda: None)
    c.move_to(26, 30); c.line_to(36, 10); c.line_to(42, 10); c.line_to(38, 30); fill(c, '#b9c0c8', lambda: None)
    c.move_to(26, 34); c.line_to(36, 54); c.line_to(42, 54); c.line_to(38, 34); fill(c, '#b9c0c8', lambda: None)
    c.move_to(8, 30); c.line_to(4, 20); c.line_to(10, 20); c.line_to(16, 30); fill(c, '#b9c0c8', lambda: None)


@icon('Relief')
def _(c):
    rounded(c, 10, 18, 44, 36, 4); fill(c, '#f4f4f4', lambda: None)
    c.rectangle(28, 24, 8, 24); c.rectangle(20, 32, 24, 8); fill(c, '#d6262b', lambda: None)


@icon('Restore')
def _(c):
    # A spanner.
    c.save(); c.translate(32, 32); c.rotate(0.8); c.translate(-32, -32)
    rounded(c, 28, 18, 8, 40, 3); fill(c, '#9aa4ae', lambda: None)
    c.arc(32, 14, 11, 0, 2 * math.pi); fill(c, '#9aa4ae', lambda: None)
    c.rectangle(28, 2, 8, 12); c.set_operator(cairo.OPERATOR_CLEAR); c.fill(); c.set_operator(cairo.OPERATOR_OVER)
    c.restore()


@icon('Army')
def _(c):
    c.move_to(18, 56); c.line_to(18, 10); outline(c, 3, '#2a2f36'); c.stroke()
    c.move_to(18, 10); c.line_to(50, 18); c.line_to(18, 28); c.close_path(); fill(c, '#ffffff', lambda: None)


@icon('Drone')
def _(c):
    # A quadcopter from above, rotors at the corners.
    for x, y in ((14, 14), (50, 14), (14, 50), (50, 50)):
        c.move_to(32, 32); c.line_to(x, y); outline(c, 4, '#2a2f36'); c.stroke()
        c.arc(x, y, 10, 0, 2 * math.pi); fill(c, (0.75, 0.78, 0.82, 0.75), lambda: None)
        c.arc(x, y, 3, 0, 2 * math.pi); fill(c, '#2a2f36', lambda: None)
    rounded(c, 23, 23, 18, 18, 5); fill(c, '#c94a3a', lambda: None)
    c.arc(32, 32, 4, 0, 2 * math.pi); fill(c, '#d7eaf5', lambda: None)


@icon('RobotDog')
def _(c):
    for x in (16, 24, 40, 48):
        c.move_to(x, 38); c.line_to(x + (3 if x < 32 else -3), 56); outline(c, 4, '#2a2f36'); c.stroke()
    rounded(c, 10, 28, 42, 13, 5); fill(c, '#5c6a72', lambda: None)
    rounded(c, 48, 22, 12, 11, 3); fill(c, '#2a2f36', lambda: None)
    c.rectangle(55, 25, 4, 3); fill(c, '#7fd3ff', lambda: None)
    rounded(c, 22, 18, 16, 11, 3); fill(c, '#c94a3a', lambda: None)
    c.rectangle(36, 21, 20, 3); fill(c, '#2a2f36', lambda: None)


@icon('Info')
def _(c):
    c.arc(32, 32, 26, 0, 2 * math.pi); fill(c, '#ffffff', lambda: None)
    c.arc(32, 20, 4, 0, 2 * math.pi); fill(c, '#3758c9', lambda: None)
    rounded(c, 28, 28, 8, 22, 3); fill(c, '#3758c9', lambda: None)


surface.write_to_png(sys.argv[1])
with open(sys.argv[2], 'w', newline='\n') as f:
    f.write('// <auto-generated> by tools/ui/draw_icons.py. Do not edit. </auto-generated>\n')
    f.write('namespace CaravanWars;\n\n')
    f.write('/// <summary>The cells of icons.png, in order: each is 64 by 64.</summary>\n')
    f.write('public enum Icon\n{\n' + ''.join(f'    {n},\n' for n in names) + '}\n\n')
    f.write('internal static class IconAtlas\n{\n')
    f.write(f'    public const int Cell = {CELL}, Columns = {COLS}, Width = {CELL * COLS}, Height = {CELL * 4};\n')
    f.write('}\n')
print(len(names), 'icons')
