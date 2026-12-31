#!/usr/bin/env python3
"""Pixel checks on frames captured by the smoke tests: check-frame.py (sandbox|tools|models|editor2d|game2d|game3d|menu|adventure) FRAME.png ...
"tools" (the Sandbox with F1 open) is compared with the plain frame, so pass "sandbox" before it."""
import sys
from png import read_png


def near(c, ref, tol=40): return all(abs(a - b) <= tol for a, b in zip(c, ref))


def sandbox(px, frames):
    return {
        'ground in the yard': near(px(80, 80), (60, 52, 70)),
        'the wall around the yard is darker than the ground': sum(px(20, 300)) < sum(px(80, 80)) * 0.8,
        'the bridge deck is planks (warm, brighter than the ground)': px(1096, 300)[0] > px(80, 80)[0] + 30 and px(1096, 300)[0] > px(1096, 300)[2],
        'hero belly pink below centre': near(px(640, 390), (240, 150, 160)),
        'hero is upright (crest above eyes is red)': px(640, 320)[0] > 150 and px(640, 320)[2] < 120,
        'an orbiter on the right edge of the ring': any(max(px(x, 360)) - min(px(x, 360)) > 80 for x in range(870, 920)),
        'a budling (green, from the shared atlas page) in the ring': any(px(x, y)[1] > px(x, y)[0] + 60 for y in range(180, 540, 3) for x in range(350, 940, 3)),
    }


def tools(px, frames):
    def dark(c): return max(c) < 45
    return {
        'tools: menu bar across the top': all(dark(px(x, 8)) for x in range(200, 1200, 50)) and not dark(frames['sandbox'](600, 8)),
        'tools: entities window with text (light pixels inside a dark panel)': sum(1 for x in range(30, 230) for y in range(285, 300) if min(px(x, y)) > 150) > 20,
        'tools: the game still draws beside the windows': near(px(640, 390), (240, 150, 160)),
    }


def models(px, frames):
    def count(test, x0, x1, y0, y1): return sum(1 for x in range(x0, x1, 4) for y in range(y0, y1, 4) if test(px(x, y)))
    def purple(c): return c[2] > c[1] + 60 and c[2] > 90
    return {
        'sky at the top': near(px(100, 20), (158, 184, 209)),
        'sunlit ground': near(px(1100, 650), (176, 191, 154)),
        'the character stands in front (purple limbs)': count(purple, 640, 840, 370, 560) > 100,
        'its face is textured (yellow)': near(px(745, 520), (190, 145, 50), 50),
        'it casts a shadow on the ground': near(px(700, 595), (88, 122, 110)),
        'the crowd is behind it': count(purple, 280, 920, 170, 370) > 300,
    }


def editor2d(px, frames):
    return {
        'editor: Stop button lit while playing': any(near(px(x, 40), (204, 77, 107), 15) for x in range(560, 720, 2)),
        'editor: the game draws between the panels': any(near(px(x, y), (115, 184, 107)) for x in range(300, 800, 10) for y in range(200, 480, 2)),
        'editor: panels on both sides': all(sum(1 for x in xs if max(px(x, 640)) < 60) > 40 for xs in (range(20, 200, 2), range(920, 1270, 2))),
    }


def game2d(px, frames):
    def count(ref, tol=12): return sum(1 for x in range(0, 1280, 4) for y in range(0, 720, 4) if near(px(x, y), ref, tol))
    return {
        'game: background': near(px(20, 20), (41, 36, 61), 6),
        'game: the coin counter (white letters)': 200 < sum(1 for x in range(20, 220) for y in range(20, 75) if min(px(x, y)) > 200) < 4000,
        'game: grass': count((115, 184, 107)) > 100,
        'game: gold coins (sprites came along)': sum(1 for x in range(0, 1280, 2) for y in range(0, 720, 2) if near(px(x, y), (250, 205, 80), 30)) > 30,
        'game: the sign over the player (white letters, dark between them)': 300 < sum(1 for x in range(450, 830) for y in range(100, 165) if min(px(x, y)) > 200) < 5000,
        'game: the player stands in the middle': any(near(px(x, y), (214, 60, 100), 40) for x in range(600, 680, 4) for y in range(300, 420, 4)),
    }


def game3d(px, frames):
    def count(test): return sum(1 for x in range(0, 1280, 4) for y in range(0, 720, 4) if test(px(x, y)))
    return {
        'game: sky': near(px(20, 20), (158, 199, 230), 15),
        'game: lit ground': count(lambda c: c[1] > c[0] + 40 and c[1] > c[2] + 40) > 10000,
        'game: the character (purple limbs)': count(lambda c: c[2] > c[1] + 60 and c[2] > 90) > 30,
        'game: the sign on the ground (dark letters)': 300 < sum(1 for x in range(350, 930) for y in range(430, 620) if max(px(x, y)) < 90) < 8000,
        'game: the coin counter (dark letters)': 200 < sum(1 for x in range(20, 220) for y in range(20, 75) if max(px(x, y)) < 90) < 4000,
        'game: gold coins': count(lambda c: c[0] > c[2] + 90 and c[1] > c[2] + 50) > 20,
    }


def adventure(px, frames):
    def count(test, xs=range(0, 1280, 4), ys=range(0, 720, 4)): return sum(1 for x in xs for y in ys if test(px(x, y)))
    return {
        'adventure: the title (pale gold letters)': count(lambda c: near(c, (255, 217, 160), 12), range(280, 1000, 2), range(130, 215, 2)) > 1200,
        'adventure: the first button is lit': near(px(500, 340), (200, 85, 61), 10),
        'adventure: a night sky': px(640, 20)[2] > px(640, 20)[0] + 15 and max(px(640, 20)) < 110,
        'adventure: light in the windows and lamps': count(lambda c: c[0] > 180 and c[1] > 130 and c[2] < 130, ys=range(260, 560, 4)) > 40,
    }


def menu(px, frames):
    # The mouse, wherever it is, may have lit one of the buttons.
    def button(y): return near(px(520, y), (74, 64, 102), 8) or near(px(520, y), (204, 77, 107), 8)
    return {
        'menu: the game is darker behind it': max(px(20, 700)) < 110 and max(px(1260, 20)) < 110,
        'menu: five buttons to press': all(button(y) for y in (180, 250, 390, 460, 530)),
        'menu: the one that loads a game is faint, because none is saved': not button(320) and px(540, 320)[2] > px(540, 285)[2] + 8,
        'menu: nothing between them': not any(button(y) for y in (215, 285, 355, 425, 495)),
        'menu: white letters on the first': sum(1 for x in range(560, 720) for y in range(162, 200) if min(px(x, y)) > 200) > 150,
        'menu: a full volume slider': all(near(px(x, 615), (242, 199, 89), 8) or near(px(x, 615), (204, 77, 107), 8) for x in (520, 640, 760)),
    }


passed = True
frames = {}
for kind, path in zip(sys.argv[1::2], sys.argv[2::2], strict=True):
    w, h, px = read_png(path)
    assert (w, h) == (1280, 720), f'{path}: unexpected size {w}x{h}'
    frames[kind] = px
    for name, ok in {'sandbox': sandbox, 'tools': tools, 'models': models, 'editor2d': editor2d, 'game2d': game2d, 'game3d': game3d, 'menu': menu, 'adventure': adventure}[kind](px, frames).items():
        print(('PASS ' if ok else 'FAIL ') + name)
        passed &= ok
sys.exit(0 if passed else 1)
