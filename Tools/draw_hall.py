"""Paint the hall behind the duelling table and the rug under it.

Everything is a small relief: a colour, a height and a glow per pixel, lit by the
sconces, the fireplace and the windows. Nothing is downloaded, traced or produced
by an image model, so the result has no third-party licence attached.

Run: python Tools/draw_hall.py [wall] [rug]
Writes Resources/OrderHallWall.jpg (16 x 4 metres) and OrderRug.jpg (19 x 9 metres).
"""
from pathlib import Path
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'Assets' / 'SpellDuel' / 'Resources'
rng = np.random.default_rng(7)


def sat(a): return np.clip(a, 0, 1)
def smooth(a, b, x):
    t = sat((x - a) / (b - a)); return t * t * (3 - 2 * t)


def grain(shape, cell, octaves=4, seed=1):
    """Smooth value noise in 0..1; cell is the size of the coarsest spot in pixels."""
    source, total, weight = np.random.default_rng(seed), np.zeros(shape), 0.
    for i in range(octaves):
        size = max(1., cell / 2 ** i)
        small = source.random((int(shape[0] / size) + 3, int(shape[1] / size) + 3))
        y, x = np.arange(shape[0]) / size, np.arange(shape[1]) / size
        yi, xi = y.astype(int), x.astype(int)
        fy, fx = (y - yi)[:, None], (x - xi)[None]
        fy, fx = fy * fy * (3 - 2 * fy), fx * fx * (3 - 2 * fx)
        a, b = small[yi][:, xi], small[yi][:, xi + 1]
        c, d = small[yi + 1][:, xi], small[yi + 1][:, xi + 1]
        total += ((a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy) * .5 ** i
        weight += .5 ** i
    return total / weight


class Relief:
    def __init__(self, wide, tall, scale, left=0.):
        self.s, self.h, self.w = scale, int(tall * scale), int(wide * scale)
        self.x = (np.arange(self.w) + .5) / scale + left
        self.y = tall - (np.arange(self.h) + .5) / scale
        self.X, self.Y = np.meshgrid(self.x, self.y)
        self.colour, self.height, self.glow = np.zeros((self.h, self.w, 3)), np.zeros((self.h, self.w)), np.zeros((self.h, self.w, 3))

    def window(self, x0, x1, y0, y1):
        a, b = np.searchsorted(self.x, [x0, x1]); c, d = np.searchsorted(-self.y, [-y1, -y0])
        return slice(max(0, c), max(0, d)), slice(max(0, a), max(0, b))

    def put(self, where, mask, colour=None, height=None, add=None, glow=None):
        m = mask[..., None]
        if colour is not None: self.colour[where] = self.colour[where] * (1 - m) + np.asarray(colour) * m
        if height is not None: self.height[where] = self.height[where] * (1 - mask) + height * mask
        if add is not None: self.height[where] += add * mask
        if glow is not None: self.glow[where] = self.glow[where] * (1 - m) + np.asarray(glow) * m

    def edge(self, d): return sat(.5 - d * self.s)

    def box(self, x0, x1, y0, y1, colour, height, bevel=.02, glow=None, wear=None):
        pad = 2 / self.s; w = self.window(x0 - pad, x1 + pad, y0 - pad, y1 + pad); X, Y = self.X[w], self.Y[w]
        if X.size == 0: return
        d = np.maximum(np.maximum(x0 - X, X - x1), np.maximum(y0 - Y, Y - y1))
        shape = height - bevel * (1 - smooth(0, bevel * 1.4, -d))
        c = np.asarray(colour, float)
        if wear is not None: c = c * (.80 + .40 * wear[w][..., None])
        self.put(w, self.edge(d), c, shape, glow=(0, 0, 0) if glow is None else glow)

    def disc(self, cx, cy, r, colour, height, dome=0., glow=None, squash=1.):
        w = self.window(cx - r - .02, cx + r + .02, cy - r * squash - .02, cy + r * squash + .02); X, Y = self.X[w], self.Y[w]
        d = np.hypot(X - cx, (Y - cy) / squash) - r
        self.put(w, self.edge(d), colour, height + dome * np.sqrt(sat(1 - (np.hypot(X - cx, (Y - cy) / squash) / r) ** 2)), glow=(0, 0, 0) if glow is None else glow)


def lit(r, lights, ambient, bump=1., occlusion=.09):
    """Relief shading: normals from the height, soft darkness in the hollows, point lights in front of the wall."""
    gy, gx = np.gradient(gaussian_filter(r.height, .7), 1 / r.s)
    n = np.dstack([-gx * bump, gy * bump, np.ones_like(gx)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    hollow = 1.
    for size, power in ((.03, 6.), (occlusion, 3.4), (occlusion * 3, 1.5)):
        hollow = hollow * np.exp(-power * np.maximum(0, gaussian_filter(r.height, size * r.s) - r.height))
    light = np.asarray(ambient) * hollow[..., None]
    for (x, y, z), colour, reach in lights:
        d = np.dstack([x - r.X, y - r.Y, z - r.height]); far = np.linalg.norm(d, axis=2)
        fall = sat(1 - (far / reach) ** 2) ** 2 / (1 + .9 * far * far)
        light += np.asarray(colour) * (sat((n * d).sum(2) / far) * fall * (.35 + .65 * hollow))[..., None]
    return r.colour * light + r.glow


def finish(image, factor, path, quality=90):
    h, w = image.shape[0] // factor, image.shape[1] // factor
    image = image[:h * factor, :w * factor].reshape(h, factor, w, factor, 3).mean((1, 3))
    image = 1 - np.exp(-1.35 * np.maximum(0, image))                    # soft shoulder instead of clipped lamps
    Image.fromarray((sat(image) ** (1 / 2.2) * 255 + .5).astype('uint8')).save(path, quality=quality, subsampling=0)
    print(path.name, w, h, path.stat().st_size // 1024, 'KB')


BLUE, AMBER = np.array([.10, .30, .55]), np.array([.62, .30, .07])
GOLD, OAK, STONE = np.array([.62, .42, .14]), np.array([.20, .100, .046]), np.array([.30, .262, .222])


def stones(r):
    tall, y, row = .40, 0., 0
    r.colour[:] = STONE * .30; r.height[:] = -.035
    rough = grain((r.h, r.w), 60, 5, 3)
    while y < 4:
        x = -8.3 + (row % 2) * .35
        while x < 8:
            wide = rng.uniform(.55, .95)
            shade = rng.uniform(.78, 1.18) * (np.array([1, .985, .95]) if rng.random() < .7 else np.array([1.06, .96, .84]))
            r.box(x + .010, x + wide - .010, y + .010, y + tall - .010, STONE * shade, rng.uniform(-.008, .012), .026, wear=rough)
            x += wide
        y += tall; row += 1
    r.height += (grain((r.h, r.w), 16, 3, 5) - .5) * .020
    r.box(-8, 8, 0, .20, STONE * .86, .10, .03, wear=rough); r.box(-8, 8, .20, .255, STONE * .70, .055, .02, wear=rough)


def arch(r, cx, half, spring, side, inside):
    """A recessed niche with a ring of wedge stones."""
    w = r.window(cx - half - .4, cx + half + .4, 0, 4); X, Y = r.X[w] - cx, r.Y[w]
    d = np.where(Y > spring, np.hypot(X, Y - spring) - half, np.abs(X) - half)
    turn = np.where(Y > spring, np.arctan2(Y - spring, X) * half, np.sign(X + 1e-9) * (Y - spring) + (X < 0) * np.pi * half)
    wedge = np.abs((turn / .30) % 1 - .5) * .30
    ring = r.edge(np.maximum(-d - .012, d - .19))
    tint = .85 + .25 * np.sin(np.floor(turn / .30) * 12.9898 + cx * 7) ** 2
    r.put(w, ring, (STONE * 1.12) * tint[..., None], .10 - .05 * smooth(.135, .15, wedge) - .03 * smooth(.14, .19, d) - .03 * smooth(-.012, .02, .02 - d))
    hole = r.edge(d)
    r.put(w, hole, inside, -.42)
    return w, d


def shelves(r, cx, half, spring, side):
    w, _ = arch(r, cx, half, spring, side, OAK * .42)
    plank = grain((r.h, r.w), 40, 4, 11)
    clip = lambda X, Y: np.where(Y > spring, np.hypot(X - cx, Y - spring) - half, np.abs(X - cx) - half)
    kept = (r.colour.copy(), r.height.copy(), r.glow.copy())
    cool = [(.055, .13, .26), (.05, .19, .22), (.10, .10, .25), (.06, .20, .12), (.22, .17, .10), (.27, .22, .15)]
    warm = [(.30, .07, .045), (.36, .15, .04), (.24, .05, .10), (.33, .21, .06), (.16, .10, .06), (.27, .22, .15)]
    colours = cool if side < 0 else warm
    base = .22
    while base < spring + half:
        r.box(cx - half, cx + half, base, base + .045, OAK * 1.25, -.10, .012, wear=plank)
        x, top = cx - half + .02, base + .045
        while x < cx + half - .03:
            pick = rng.random()
            if pick < .10:                                             # a gap with a bottle
                tint = np.array([.10, .55, .85]) if side < 0 else np.array([.95, .50, .10])
                tint = tint if rng.random() < .7 else np.array([.35, .75, .30])
                size = rng.uniform(.055, .075)
                r.box(x + size * .75, x + size * 1.35, top + size * 1.6, top + size * 2.7, (.30, .30, .28), -.16, .01)
                r.disc(x + size * 1.05, top + size, size, tint * .5, -.20, size * 1.3, glow=tint * .42)
                r.box(x + size * .85, x + size * 1.25, top + size * 2.6, top + size * 3.1, (.30, .17, .08), -.15, .01)
                x += size * 2.3 + .03; continue
            if pick < .16:                                             # books lying flat
                wide, y = rng.uniform(.24, .32), top
                for _ in range(rng.integers(2, 4)):
                    t = rng.uniform(.045, .065); c = np.array(colours[rng.integers(len(colours))]) * rng.uniform(.8, 1.3)
                    r.box(x + rng.uniform(0, .03), x + wide - rng.uniform(0, .03), y, y + t, c, -.13, .02); y += t + .003
                x += wide + .02; continue
            t, tall = rng.uniform(.042, .085), rng.uniform(.24, .37)
            c = np.array(colours[rng.integers(len(colours))]) * rng.uniform(.75, 1.35)
            back = -.15 - rng.uniform(0, .05)
            r.box(x, x + t - .004, top, top + tall, c, back, t * .42)
            if t > .055:
                for k in (.16, .80): r.box(x + .003, x + t - .007, top + tall * k, top + tall * k + .013, GOLD * .85, back + .004, .004)
            x += t
        base += .47
    X, Y = r.X, r.Y
    out = sat(.5 + clip(X, Y) * r.s) * (np.abs(X - cx) < half + .4)
    outside = (np.abs(X - cx) >= half + .4) | (out > 0)
    m = np.where(outside, np.where(np.abs(X - cx) >= half + .4, 1., out), 0.)
    r.colour = r.colour * (1 - m[..., None]) + kept[0] * m[..., None]; r.height = r.height * (1 - m) + kept[1] * m
    r.glow = r.glow * (1 - m[..., None]) + kept[2] * m[..., None]


def glass(r, cx, half, spring, side):
    w, d = arch(r, cx, half, spring, side, (.02, .03, .05))
    X, Y = r.X[w] - cx, r.Y[w]
    sill = .62
    r.box(cx - half, cx + half, 0, sill, STONE * .8, -.05, .03); r.box(cx - half - .12, cx + half + .12, sill, sill + .09, STONE * 1.15, .12, .03)
    inside = sat(.5 - (np.maximum(d + .06, sill + .09 - Y)) * r.s)
    a, b = (X + Y) / .30, (X - Y) / .30
    fa, fb = np.abs(a - np.round(a)), np.abs(b - np.round(b))
    cells = np.sin(np.round(a - .5) * 91.7 + np.round(b - .5) * 47.3) * 43758.5; cells -= np.floor(cells)
    night = np.array([.10, .24, .50]) if side < 0 else np.array([.13, .22, .42])
    accent = np.array([.10, .50, .72]) if side < 0 else np.array([.75, .36, .08])
    pane = night[None, None] * (.55 + .8 * cells[..., None]); pane = np.where((cells > .80)[..., None], accent * .9, pane)
    moon = np.exp(-((X + .25 * side) ** 2 + (Y - 2.15) ** 2) / .9)[..., None]
    lead = smooth(.045, .075, np.minimum(fa, fb) * .30 / .30)[..., None]
    bar = smooth(.030, .045, np.minimum(np.abs(X), np.abs(Y - 1.75)))[..., None]
    light = pane * (.42 + 1.05 * moon) * lead * bar
    r.put(w, inside, light * .25, -.30 + .05 * (1 - lead[..., 0]) + .09 * (1 - bar[..., 0]), glow=light)


def banner(r, cx, side):
    top, low, half = 3.55, 1.02, .40
    w = r.window(cx - .55, cx + .55, low - .1, top + .2); X, Y = r.X[w] - cx, r.Y[w]
    tail = low + .24 * (1 - np.abs(X) / half)
    d = np.maximum(np.abs(X) - half, np.maximum(tail - Y, Y - top))
    tint = BLUE if side < 0 else AMBER
    weave = grain((r.h, r.w), 5, 2, 21)[w]
    fold = .022 * np.sin(X * 17 + np.sin(Y * 1.7) * .9)
    cloth = tint * (.75 + .35 * weave)[..., None]
    trim = smooth(.045, .055, -d) * (1 - smooth(.085, .095, -d)); cloth = cloth * (1 - trim[..., None]) + GOLD * trim[..., None]
    # The prize of the duel as an emblem: a flask inside a ring.
    ey = Y - 2.05
    ring = np.abs(np.hypot(X, ey) - .255) - .012
    flask = np.minimum(np.hypot(X, ey + .045) - .125, np.maximum(np.abs(X) - .042, np.abs(ey - .10) - .085))
    flask = np.minimum(flask, np.maximum(np.abs(X) - .066, np.abs(ey - .175) - .014))
    star = np.minimum(np.abs(X) + np.abs(Y - 1.55), 9) - .055
    mark = np.maximum(r.edge(ring), np.maximum(r.edge(flask), r.edge(star)))[..., None]
    cloth = cloth * (1 - mark) + GOLD * 1.15 * mark
    r.put(w, r.edge(d), cloth, .20 + fold + .008 * mark[..., 0], glow=(0, 0, 0))
    r.box(cx - .50, cx + .50, top - .01, top + .045, OAK * 1.5, .25, .02)
    for k in (-1, 1): r.disc(cx + k * .52, top + .018, .045, GOLD, .24, .05)


def pillar(r, cx, half=.26):
    w = r.window(cx - half - .02, cx + half + .02, 0, 4); X, Y = r.X[w] - cx, r.Y[w]
    round_ = np.sqrt(sat(1 - (X / half) ** 2))
    joint = np.abs(((Y + .1) / .62) % 1 - .5) * .62
    rough = grain((r.h, r.w), 26, 4, 31)[w]
    r.put(w, r.edge(np.abs(X) - half), STONE * 1.10 * (.82 + .36 * rough)[..., None], .06 + .16 * round_ - .025 * smooth(.292, .306, joint))
    r.box(cx - half - .07, cx + half + .07, 0, .34, STONE * .95, .26, .04); r.box(cx - half - .035, cx + half + .035, .34, .42, STONE * 1.1, .24, .03)


def sconce(r, cx, y):
    r.box(cx - .11, cx + .11, y - .20, y - .155, GOLD * .9, .36, .02); r.box(cx - .022, cx + .022, y - .40, y - .18, GOLD * .7, .33, .02)
    r.disc(cx, y - .42, .05, GOLD * .9, .33, .05)
    r.box(cx - .035, cx + .035, y - .155, y + .10, (.75, .62, .42), .38, .03, glow=(.16, .085, .030))
    w = r.window(cx - .5, cx + .5, y - .4, y + .8); X, Y = r.X[w] - cx, r.Y[w] - y - .19
    r.glow[w] += np.exp(-(X * X + Y * Y) / .035)[..., None] * np.array([.34, .15, .035])
    flame = np.hypot(X / (.042 * (1 - .55 * sat(Y / .11 + .3))), Y / .095) - 1
    m = sat(.5 - flame * 6)[..., None]
    r.glow[w] = r.glow[w] * (1 - m) + (np.array([1.9, .95, .26]) + np.exp(-(X * X + (Y + .025) ** 2) / .0009)[..., None] * np.array([1.2, 1.4, .9])) * m


def hearth(r):
    rough = grain((r.h, r.w), 34, 4, 41)
    warm = np.array([1.12, 1.0, .88])
    for k in (-1, 1): r.box(k * .98 - .24, k * .98 + .24, 0, 1.32, STONE * warm, .30, .04, wear=rough); r.box(k * .98 - .29, k * .98 + .29, 0, .22, STONE * .9, .36, .04, wear=rough)
    r.box(-1.22, 1.22, 1.14, 1.42, STONE * 1.05 * warm, .32, .04, wear=rough); r.box(-1.40, 1.40, 1.42, 1.54, OAK * 1.8, .44, .03, wear=rough)
    w = r.window(-.8, .8, 0, 1.3); X, Y = r.X[w], r.Y[w]
    d = np.maximum(np.abs(X) - .74, np.where(Y > .80, np.hypot(X / .74, (Y - .80) / .34) - 1, -1) * .3)
    soot = r.edge(d)
    r.put(w, soot, (.05, .028, .018), -.50)
    for k, (a, y) in enumerate(((-.42, .10), (.10, .10), (-.18, .21))):
        r.box(a, a + .46, y, y + .115, (.12, .055, .028), -.20 + .02 * k, .05)
    ember = np.exp(-((X / .52) ** 2 + ((Y - .12) / .13) ** 2)); speck = grain((r.h, r.w), 7, 2, 43)[w]
    r.glow[w] += (ember * smooth(.45, .75, speck) * soot)[..., None] * np.array([1.5, .42, .06])
    licks = np.zeros_like(X)
    for i in range(9):
        x, tall, wide = -.44 + i * .11, .36 + .34 * np.exp(-((i - 4) / 2.6) ** 2) + rng.uniform(-.07, .07), rng.uniform(.085, .125)
        up = (Y - .12) / tall; bend = .045 * np.sin(up * 4.5 + i * 2.1) * up
        lick = sat(1 - np.abs(X - x - bend) / (wide * np.maximum(.02, 1 - up) ** .75)) * (up > 0) * (up < 1) * (1 - up * .55)
        licks = np.maximum(licks, lick)
    f = (licks * soot)[..., None]
    r.glow[w] += np.array([1.7, .40, .035]) * smooth(.02, .45, f) + np.array([1.1, .95, .30]) * smooth(.45, .95, f)
    r.glow[w] += (np.exp(-((X / .62) ** 2 + ((Y - .35) / .42) ** 2)) * soot)[..., None] * np.array([.30, .075, .010])
    # On the mantel: books, two bottles in the colours of the sides, a clock.
    top = 1.54
    for k, tint in ((-1, np.array([.10, .55, .90])), (1, np.array([1.0, .50, .09]))):
        x = k * .82; r.disc(x, top + .10, .105, tint * .45, .40, .10, glow=tint * .48); r.box(x - .036, x + .036, top + .18, top + .31, (.36, .36, .33), .44, .02); r.box(x - .045, x + .045, top + .30, top + .345, (.34, .19, .09), .45, .02)
        for i in range(4): r.box(k * .52 + i * .058 - .11, k * .52 + i * .058 - .058, top, top + rng.uniform(.17, .25), np.array([(.26, .06, .05), (.06, .13, .25), (.08, .18, .11), (.28, .19, .07)][i]), .40, .02)
    r.disc(0, top + .22, .215, GOLD * .95, .40, .03); r.disc(0, top + .22, .17, (.72, .66, .52), .43)
    r.box(-.012, .012, top + .22, top + .35, (.06, .04, .03), .445, .004); r.box(0, .10, top + .21, top + .232, (.06, .04, .03), .445, .004)
    r.box(-.20, .20, top, top + .05, GOLD * .8, .42, .02)
    # A round shield with the compass of the table above the mantel.
    r.disc(0, 2.78, .62, OAK * 1.6, .16, .10); w = r.window(-.7, .7, 2.1, 3.5); X, Y = r.X[w], r.Y[w] - 2.78; far, turn = np.hypot(X, Y), np.arctan2(X, Y)
    rays = far * np.abs(np.sin(turn * 4)) - .075 * (1 - far / .50); short = far * np.abs(np.sin(turn * 4 + np.pi / 2)) - .045 * (1 - far / .34)
    m = np.maximum(r.edge(np.abs(far - .56) - .030), np.maximum(r.edge(np.maximum(rays, far - .50)), r.edge(np.maximum(short, far - .34))))
    r.put(w, m, GOLD, .29)


def wall():
    r = Relief(16, 4, 256, -8.)
    stones(r)
    for side in (-1, 1):
        shelves(r, side * 2.75, .98, 1.75, side)
        glass(r, side * 6.35, .92, 1.75, side)
    for x in (-7.88, -4.55, 4.55, 7.88): pillar(r, x)
    hearth(r)
    for side in (-1, 1):
        banner(r, side * 4.55, side)
        for x in (1.55, 7.88): sconce(r, side * x, 2.02)
    fire, moon = (3.0, 1.45, .48), (.30, .55, 1.05)
    lights = [((0, .55, .75), (4.6, 1.75, .42), 3.6), ((0, 2.2, 1.6), (.9, .55, .30), 4.5)]
    for side in (-1, 1):
        lights += [((side * 1.55, 2.2, .75), fire, 3.4), ((side * 7.88, 2.2, .75), fire, 3.0), ((side * 6.35, 1.9, .8), moon, 2.6),
                   ((side * 3.6, 1.6, 2.2), (1.15, .78, .50), 4.4), ((side * 4.55, 2.6, 1.3), (1.3, .95, .65), 2.6)]
    finish(lit(r, lights, (.20, .185, .20)), 2, OUT / 'OrderHallWall.jpg')


def rug():
    wide, tall = 19., 9.
    r = Relief(wide, tall, 170, -wide / 2); X, Y = r.X, r.Y - tall / 2
    d = np.minimum(wide / 2 - np.abs(X), tall / 2 - np.abs(Y))           # metres from the nearest edge
    along = np.where(wide / 2 - np.abs(X) < tall / 2 - np.abs(Y), Y, X)
    wine, night, sand = np.array([.205, .040, .036]), np.array([.045, .060, .110]), np.array([.50, .34, .15])
    c = np.broadcast_to(wine, r.colour.shape).copy()
    cx, cy = wide / 2 - np.abs(X) - .62, tall / 2 - np.abs(Y) - .62        # a square ornament closes every corner
    corner = np.maximum(np.abs(cx), np.abs(cy)) < .36
    far, turn = np.hypot(cx, cy), np.arctan2(cy, cx)
    def paint(mask, colour):
        nonlocal c
        c = c * (1 - mask[..., None]) + np.asarray(colour) * mask[..., None]
    line = lambda at, half: r.edge(np.abs(d - at) - half)
    paint(r.edge(np.abs(d - .62) - .36), night)
    for at, half in ((.10, .020), (.26, .022), (.98, .022), (1.06, .010), (1.34, .012)): paint(line(at, half), sand)
    step = .56; cell = along / step - np.floor(along / step) - .5; u, t = cell * step, d - .62
    paint(r.edge(np.abs(np.abs(u) + np.abs(t) * .95 - .205) - .014), sand)
    paint(r.edge(np.abs(u) + np.abs(t) - .085), np.array([.42, .10, .06]))
    paint(r.edge(np.hypot(np.abs(u) - .28, np.abs(t) - .17) - .030), sand)
    leaf = np.abs(t - .0) + np.abs(np.abs(u) - .28) * 1.6 - .070
    paint(r.edge(leaf), np.array([.13, .22, .30]))
    c[corner] = night
    paint(r.edge(np.abs(np.maximum(np.abs(cx), np.abs(cy)) - .345) - .012) * corner, sand)
    paint(r.edge(far * (1 + .38 * np.cos(turn * 8)) - .225) * corner, sand)
    paint(r.edge(far * (1 + .38 * np.cos(turn * 8)) - .185) * corner, np.array([.42, .10, .06]))
    paint(r.edge(far - .060) * corner, sand)
    small = along / .28 - np.floor(along / .28) - .5
    paint(r.edge(np.abs(small) * .28 + np.abs(d - 1.20) - .055), sand * .8)
    field = d > 1.36
    a, b = X / .95, Y / .95
    ca, cb = (a + b) - np.round(a + b), (a - b) - np.round(a - b)
    paint(r.edge((np.hypot(ca, cb) - .11) * .67) * field, sand * .62)
    paint(r.edge((np.abs(np.hypot(ca, cb) - .22) - .018) * .67) * field, sand * .5)
    weave = grain((r.h, r.w), 4, 2, 51); worn = grain((r.h, r.w), 170, 4, 52)
    threads = .90 + .10 * np.sin(r.Y * 2 * np.pi * 26) * np.sin(X * 2 * np.pi * 26)
    c = c * ((.72 + .42 * weave) * (.80 + .36 * worn) * threads)[..., None]
    fringe = d < .055
    c[fringe] = (sand * .9 * (.45 + .55 * (np.sin(along * 2 * np.pi * 22) > 0))[..., None])[fringe]
    finish(c * 1.25, 2, OUT / 'OrderRug.jpg', 88)


if __name__ == '__main__':
    asked = sys.argv[1:] or ['wall', 'rug']
    for name in asked: globals()[name]()
