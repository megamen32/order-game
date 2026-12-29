"""Draw the white control glyphs of the HUD into one icon atlas.

Every shape is drawn here from primitives, nothing is traced or downloaded.
Cells are 128 px, 8 per row, and their order must match the Icon enum in UiKit.cs.
Run: python Tools/draw_order_icons.py [--sheet preview.png]
"""
from math import atan2, cos, pi, sin
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
CELL, COLUMNS, K = 128, 8, 4

WHITE = (255, 255, 255, 255)


class Pen:
    """A supersampled 128-unit canvas with round joins and caps."""

    def __init__(self):
        self.image = Image.new('RGBA', (CELL * K, CELL * K), (0, 0, 0, 0))
        self.draw = ImageDraw.Draw(self.image)

    def dot(self, x, y, r, fill):
        self.draw.ellipse([(x - r) * K, (y - r) * K, (x + r) * K, (y + r) * K], fill=fill)

    def line(self, points, width=5, fill=WHITE, closed=False):
        points = list(points)
        if closed:
            points.append(points[0])
        for a, b in zip(points, points[1:]):
            self.draw.line([a[0] * K, a[1] * K, b[0] * K, b[1] * K], fill=fill, width=round(width * K))
        for x, y in points:
            self.dot(x, y, width / 2, fill)

    def shape(self, points, fill, outline=WHITE, width=5):
        self.draw.polygon([(x * K, y * K) for x, y in points], fill=fill)
        if outline:
            self.line(points, width, outline, closed=True)

    def disc(self, x, y, rx, ry, fill, outline=WHITE, width=5):
        self.shape(arc(x, y, rx, ry, 0, 360), fill, outline, width)

    def box(self, x, y, w, h, r, fill, outline=WHITE, width=5):
        corners = [(x + w - r, y + r, -90), (x + w - r, y + h - r, 0), (x + r, y + h - r, 90), (x + r, y + r, 180)]
        points = []
        for cx, cy, start in corners:
            points += arc(cx, cy, r, r, start, start + 90, 8)
        self.shape(points, fill, outline, width)

    def arrow(self, a, b, width=6, head=15, fill=WHITE):
        angle = atan2(b[1] - a[1], b[0] - a[0])
        base = (b[0] - head * .72 * cos(angle), b[1] - head * .72 * sin(angle))
        self.line([a, base], width, fill)
        side = head * .62
        self.shape([b, (base[0] - side * sin(angle), base[1] + side * cos(angle)),
                    (base[0] + side * sin(angle), base[1] - side * cos(angle))], fill, fill, 2)

    def clip(self, points, paint):
        """Paint a second layer only inside a polygon."""
        layer = Pen()
        paint(layer)
        mask = Image.new('L', self.image.size, 0)
        ImageDraw.Draw(mask).polygon([(x * K, y * K) for x, y in points], fill=255)
        layer.image.putalpha(ImageChops.multiply(layer.image.getchannel('A'), mask))
        self.image.alpha_composite(layer.image)
        self.draw = ImageDraw.Draw(self.image)

    def erase(self, paint):
        layer = Pen()
        paint(layer)
        alpha = ImageChops.subtract(self.image.getchannel('A'), layer.image.getchannel('A'))
        self.image.putalpha(alpha)
        self.draw = ImageDraw.Draw(self.image)


def arc(x, y, rx, ry, start, end, steps=48):
    return [(x + rx * cos((start + (end - start) * i / steps) * pi / 180),
             y + ry * sin((start + (end - start) * i / steps) * pi / 180)) for i in range(steps + 1)]


def bezier(a, b, c, d, steps=24):
    out = []
    for i in range(steps + 1):
        t = i / steps
        u = 1 - t
        out.append(tuple(u**3 * a[k] + 3 * u * u * t * b[k] + 3 * u * t * t * c[k] + t**3 * d[k] for k in (0, 1)))
    return out


def w(p, points, width=11, closed=False): p.line(points, width, WHITE, closed)
def ws(p, points): p.shape(points, WHITE, WHITE, 6)


def ui_play(p): ws(p, [(42, 28), (98, 64), (42, 100)])
def ui_pause(p): p.box(36, 28, 18, 72, 5, WHITE, None); p.box(74, 28, 18, 72, 5, WHITE, None)
def ui_step_back(p): p.box(28, 32, 13, 64, 5, WHITE, None); ws(p, [(94, 36), (52, 64), (94, 92)])
def ui_step_forward(p): p.box(87, 32, 13, 64, 5, WHITE, None); ws(p, [(34, 36), (76, 64), (34, 92)])


def ui_to_start(p):
    p.box(20, 32, 12, 64, 5, WHITE, None)
    ws(p, [(68, 38), (40, 64), (68, 90)])
    ws(p, [(106, 38), (78, 64), (106, 90)])


def ui_loop(p):
    w(p, arc(64, 64, 34, 34, 200, 340)); w(p, arc(64, 64, 34, 34, 20, 160))
    ws(p, [(110, 40), (100, 66), (82, 46)]); ws(p, [(18, 88), (28, 62), (46, 82)])


def ui_undo(p):
    w(p, bezier((38, 48), (76, 36), (106, 56), (92, 96)))
    ws(p, [(22, 50), (52, 28), (50, 68)])


def ui_redo(p):
    w(p, bezier((90, 48), (52, 36), (22, 56), (36, 96)))
    ws(p, [(106, 50), (76, 28), (78, 68)])


def ui_menu(p):
    for y in (38, 64, 90): w(p, [(32, y), (96, y)], 12)


def ui_gear(p):
    for i in range(8):
        a = i * pi / 4
        w(p, [(64 + 28 * cos(a), 64 + 28 * sin(a)), (64 + 41 * cos(a), 64 + 41 * sin(a))], 17)
    p.dot(64, 64, 33, WHITE)
    p.erase(lambda q: q.dot(64, 64, 14, WHITE))


def ui_help(p):
    w(p, bezier((44, 46), (44, 18), (88, 18), (88, 46)) + bezier((88, 46), (88, 64), (64, 62), (64, 80)), 13)
    p.dot(64, 102, 8.5, WHITE)


def ui_book(p):
    ws(p, bezier((22, 34), (38, 28), (52, 30), (59, 38)) + [(59, 100)] + bezier((59, 100), (50, 92), (36, 90), (22, 96)))
    ws(p, bezier((106, 34), (90, 28), (76, 30), (69, 38)) + [(69, 100)] + bezier((69, 100), (78, 92), (92, 90), (106, 96)))
    p.erase(lambda q: [q.line([(x, y), (x + 16, y + 2)], 5, WHITE) for x, y in ((32, 50), (32, 66), (80, 50), (80, 66))])


def ui_close(p): w(p, [(36, 36), (92, 92)], 13); w(p, [(92, 36), (36, 92)], 13)
def ui_check(p): w(p, [(30, 68), (54, 92), (100, 38)], 14)


def ui_lock(p):
    w(p, [(44, 62), (44, 48)] + arc(64, 48, 20, 20, 180, 360) + [(84, 62)], 11)
    p.box(32, 58, 64, 46, 9, WHITE, None)
    p.erase(lambda q: (q.dot(64, 77, 7, WHITE), q.line([(64, 78), (64, 91)], 6, WHITE)))


def ui_target(p):
    w(p, arc(64, 64, 32, 32, 0, 360), 9)
    p.dot(64, 64, 9, WHITE)
    for a in range(4):
        c, s = cos(a * pi / 2), sin(a * pi / 2)
        w(p, [(64 + 26 * c, 64 + 26 * s), (64 + 46 * c, 64 + 46 * s)], 9)


def ui_right(p): w(p, [(50, 34), (80, 64), (50, 94)], 14)
def ui_left(p): w(p, [(78, 34), (48, 64), (78, 94)], 14)
def ui_down(p): w(p, [(34, 50), (64, 80), (94, 50)], 14)
def ui_up(p): w(p, [(34, 78), (64, 48), (94, 78)], 14)
def ui_plus(p): w(p, [(64, 32), (64, 96)], 14); w(p, [(32, 64), (96, 64)], 14)


def ui_trash(p):
    w(p, [(32, 42), (96, 42)], 10)
    w(p, [(52, 40), (54, 28), (74, 28), (76, 40)], 8)
    ws(p, [(40, 54), (88, 54), (83, 102), (45, 102)])
    p.erase(lambda q: [q.line([(x, 62), (x, 92)], 5, WHITE) for x in (55, 73)])


def ui_camera(p):
    p.box(24, 42, 80, 54, 10, WHITE, None)
    p.box(48, 30, 32, 20, 6, WHITE, None)
    p.erase(lambda q: q.dot(64, 69, 19, WHITE))
    p.dot(64, 69, 11, WHITE)


def ui_cube(p):
    w(p, [(64, 24), (100, 44), (100, 84), (64, 104), (28, 84), (28, 44)], 9, True)
    w(p, [(28, 44), (64, 64), (100, 44)], 9); w(p, [(64, 64), (64, 104)], 9)


def ui_eye(p):
    w(p, bezier((18, 64), (42, 30), (86, 30), (110, 64)) + bezier((110, 64), (86, 98), (42, 98), (18, 64)), 9)
    p.dot(64, 64, 15, WHITE)


def ui_clock(p):
    w(p, arc(64, 64, 38, 38, 0, 360), 10)
    w(p, [(64, 42), (64, 66), (80, 76)], 9)


def ui_share(p):
    w(p, [(38, 62), (38, 100), (90, 100), (90, 62)], 10)
    w(p, [(64, 80), (64, 36)], 10); ws(p, [(64, 20), (82, 44), (46, 44)])


def ui_shield(p):
    ws(p, [(64, 22)] + bezier((64, 22), (76, 32), (88, 34), (100, 32)) + bezier((100, 32), (102, 72), (84, 96), (64, 106)) +
       bezier((64, 106), (44, 96), (26, 72), (28, 32)) + bezier((28, 32), (40, 34), (52, 32), (64, 22)))


def ui_sword(p):
    ws(p, [(100, 24), (104, 28), (100, 46), (60, 82), (46, 68), (82, 28)])
    w(p, [(34, 62), (66, 94)], 10); w(p, [(46, 82), (28, 100)], 12)


def ui_robot(p):
    p.box(28, 42, 72, 56, 13, WHITE, None)
    w(p, [(64, 42), (64, 28)], 8); p.dot(64, 24, 8, WHITE)
    w(p, [(18, 62), (18, 80)], 9); w(p, [(110, 62), (110, 80)], 9)
    p.erase(lambda q: (q.dot(48, 66, 8, WHITE), q.dot(80, 66, 8, WHITE), q.line([(50, 85), (78, 85)], 6, WHITE)))


def ui_people(p):
    for x, y, r, fill in ((84, 46, 13, WHITE), (46, 42, 16, WHITE)):
        p.dot(x, y, r, fill)
    ws(p, bezier((62, 98), (62, 68), (106, 62), (110, 94)) + [(110, 98)])
    p.erase(lambda q: q.shape(bezier((12, 106), (12, 56), (82, 56), (82, 106)), WHITE, WHITE, 4))
    ws(p, bezier((18, 102), (18, 62), (74, 62), (74, 102)))


def ui_globe(p):
    w(p, arc(64, 64, 40, 40, 0, 360), 8); w(p, arc(64, 64, 18, 40, 0, 360), 7)
    w(p, [(26, 50), (102, 50)], 7); w(p, [(26, 78), (102, 78)], 7)


def ui_folder(p): ws(p, [(24, 36), (52, 36), (62, 48), (104, 48), (104, 96), (24, 96)])


def ui_save(p):
    ws(p, [(30, 30), (86, 30), (98, 42), (98, 98), (30, 98)])
    p.erase(lambda q: (q.box(46, 27, 34, 23, 2, WHITE, None), q.box(42, 66, 44, 34, 3, WHITE, None)))
    p.box(66, 30, 8, 16, 2, WHITE, None)
    w(p, [(50, 78), (78, 78)], 5); w(p, [(50, 90), (78, 90)], 5)


def ui_hand(p):
    for x, top in ((52, 24), (67, 52), (81, 56), (94, 62)):
        w(p, [(x, top), (x, 84)], 13)
    ws(p, [(48, 72), (98, 72), (96, 96), (84, 108), (58, 108), (46, 92)])
    w(p, [(28, 68), (50, 92)], 13)


def vial(p):
    w(p, [(54, 26), (54, 48)] + arc(64, 78, 30, 28, 245, -65)[0:0], 9)
    w(p, [(74, 26), (74, 48)], 9)
    w(p, [(46, 24), (82, 24)], 11)
    w(p, arc(64, 76, 29, 29, -68, 248), 9)


def ui_vial(p):
    vial(p)
    ws(p, arc(64, 76, 18, 18, 0, 180))


def ui_broken(p):
    vial(p)
    p.erase(lambda q: q.line([(84, 34), (62, 60), (76, 74), (54, 110)], 13, WHITE))
    w(p, [(100, 40), (110, 32)], 7); w(p, [(104, 58), (116, 58)], 7); w(p, [(26, 46), (16, 38)], 7)


def ui_trophy(p):
    ws(p, [(42, 26), (86, 26)] + bezier((86, 26), (86, 62), (76, 72), (64, 74)) + bezier((64, 74), (52, 72), (42, 62), (42, 26)))
    w(p, bezier((40, 34), (18, 32), (22, 60), (46, 60)), 7); w(p, bezier((88, 34), (110, 32), (106, 60), (82, 60)), 7)
    w(p, [(64, 74), (64, 92)], 11); w(p, [(44, 100), (84, 100)], 12)


def ui_speed(p):
    w(p, arc(64, 76, 40, 40, 180, 360), 10)
    w(p, [(64, 76), (86, 50)], 9); p.dot(64, 76, 10, WHITE)


def ui_grip(p):
    for x in (52, 76):
        for y in (40, 64, 88): p.dot(x, y, 7.5, WHITE)


def ui_corner(p):
    for d in (0, 24, 48): w(p, [(40 + d, 92), (92, 40 + d)], 8)


def ui_exit(p):
    w(p, [(72, 30), (34, 30), (34, 98), (72, 98)], 10)
    w(p, [(54, 64), (92, 64)], 10); ws(p, [(108, 64), (86, 46), (86, 82)])


def ui_bulb(p):
    ws(p, arc(64, 54, 29, 29, 128, 412) + [(76, 86), (52, 86)])
    w(p, [(53, 98), (75, 98)], 9); w(p, [(58, 109), (70, 109)], 7)


def ui_star(p):
    ws(p, [(64 + (40 if i % 2 == 0 else 17) * sin(i * pi / 5), 66 - (40 if i % 2 == 0 else 17) * cos(i * pi / 5)) for i in range(10)])


def ui_dot(p): p.dot(64, 64, 26, WHITE)


def ui_minus(p): w(p, [(32, 64), (96, 64)], 14)


def ui_flip(p):
    p.box(44, 30, 40, 68, 8, None, WHITE, 9)
    for s in (-1, 1):
        x = 64 + s * 44
        w(p, [(x, 44), (x + s * 8, 64), (x, 84)], 9)


def ui_mouse(p):
    """A mouse with its right button filled."""
    p.box(38, 22, 52, 84, 24, None, WHITE, 8)
    p.shape([(66, 26)] + arc(66, 46, 20, 20, -90, 0, 12) + [(86, 58), (66, 58)], WHITE, WHITE, 3)
    w(p, [(64, 24), (64, 58)], 6)
    w(p, [(40, 58), (88, 58)], 6)


GLYPHS = [ui_play, ui_pause, ui_step_back, ui_step_forward, ui_to_start, ui_loop, ui_undo, ui_redo,
          ui_menu, ui_gear, ui_help, ui_book, ui_close, ui_check, ui_lock, ui_target,
          ui_right, ui_left, ui_down, ui_up, ui_plus, ui_trash, ui_camera, ui_cube,
          ui_eye, ui_clock, ui_share, ui_shield, ui_sword, ui_robot, ui_people, ui_globe,
          ui_folder, ui_save, ui_hand, ui_vial, ui_broken, ui_trophy, ui_speed, ui_grip, ui_corner, ui_exit, ui_bulb, ui_star,
          ui_dot, ui_minus, ui_flip, ui_mouse]


def noise(random, cells):
    """Smooth noise in -1..1 over the whole supersampled canvas."""
    grid = Image.fromarray((random.random((cells, cells)) * 255).astype('uint8'))
    return np.asarray(grid.resize((CELL * K, CELL * K), Image.BICUBIC), float) / 127.5 - 1


def carve(alpha, seed):
    """Lets the outline wander a little and chips it, as if the sign were cut by hand."""
    random = np.random.default_rng(seed)
    y, x = np.mgrid[0:CELL * K, 0:CELL * K].astype(float)
    x += (noise(random, 12) * 1.7 + noise(random, 34) * .8) * K
    y += (noise(random, 12) * 1.7 + noise(random, 34) * .8) * K
    last = CELL * K - 1
    ink = np.asarray(alpha, float)[np.clip(y, 0, last).astype(int), np.clip(x, 0, last).astype(int)]
    soft = np.asarray(Image.fromarray(ink.astype('uint8')).filter(ImageFilter.GaussianBlur(1.5 * K)), float) / 255
    shape = np.clip((soft - .5 - noise(random, 40) * .13) * 7 + .5, 0, 1)
    return Image.fromarray((shape * 255).astype('uint8'))


def render(paint, seed=0):
    """White everywhere, shape in alpha: no dark rim under bilinear sampling."""
    pen = Pen()
    paint(pen)
    out = Image.new('RGBA', (CELL, CELL), (255, 255, 255, 0))
    out.putalpha(carve(pen.image.getchannel('A'), seed).resize((CELL, CELL), Image.LANCZOS))
    return out


def main():
    rows = (len(GLYPHS) + COLUMNS - 1) // COLUMNS
    atlas = Image.new('RGBA', (CELL * COLUMNS, CELL * rows), (255, 255, 255, 0))
    for i, paint in enumerate(GLYPHS):
        atlas.paste(render(paint, i + 7), (i % COLUMNS * CELL, i // COLUMNS * CELL))
    target = ROOT / 'Assets/SpellDuel/Resources/OrderIcons.png'
    atlas.save(target, optimize=True)
    print(target, atlas.size, len(GLYPHS), 'icons')
    if '--sheet' in sys.argv:
        sheet = Image.new('RGBA', atlas.size, (43, 31, 24, 255))
        sheet.alpha_composite(atlas)
        sheet.convert('RGB').save(sys.argv[sys.argv.index('--sheet') + 1])


if __name__ == '__main__':
    main()
