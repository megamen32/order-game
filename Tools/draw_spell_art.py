"""Paint the fantasy card pictures as separate layers, so the game can move them.

Solid things come from a small signed-distance ray marcher in numpy; arrows and
speed lines are brush strokes painted over them. Nothing is downloaded, traced or
produced by an image model, so the result has no third-party licence attached.

Run: python Tools/draw_spell_art.py [--only push,fire] [--sheet preview.png]
Writes Resources/OrderSpellArt.png and the generated table SpellArtLayout.cs.
Pieces are cached in the system temp folder, so --only repaints just the named cards.
The picture order is the order of SCENES and must match SpellArt.cs.
"""
from concurrent.futures import ProcessPoolExecutor
from math import cos, pi, sin, sqrt
from pathlib import Path
import sys
import tempfile

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import binary_dilation, distance_transform_edt, gaussian_filter, map_coordinates, uniform_filter
from scipy.spatial import cKDTree

ROOT = Path(__file__).resolve().parents[1]
CELL, GROUND_CELL, SS = 384, 288, 3        # SS: painted pixels per 1/192 of the picture
W = H = 192 * SS
GROUND = -1.08

# One background colour per family, so a hand can be read by colour.
CREATE, CHANGE, FORCE, HOLD = (.16, .62, .46), (.80, .50, .16), (.50, .32, .86), (.20, .46, .86)
EMBER, FROST, BOOK = (.92, .34, .10), (.34, .72, .88), (.78, .26, .56)


def v(*a): return np.array(a, dtype=np.float64)
def unit(a): return a / np.maximum(1e-9, np.linalg.norm(a, axis=-1, keepdims=True))
def dot(a, b): return np.sum(a * b, axis=-1)
def mix(a, b, t): return a + (b - a) * t
def sat(a): return np.clip(a, 0, 1)


def smooth(a, b, x):
    t = sat((x - a) / (b - a))
    return t * t * (3 - 2 * t)


# ------------------------------------------------------------------- textures
def hash3(p):
    n = p[..., 0].astype(np.int64) * 374761393 + p[..., 1].astype(np.int64) * 668265263 + p[..., 2].astype(np.int64) * 2147483647
    n = (n ^ (n >> 13)) * 1274126177 & 0x7fffffff
    return ((n ^ (n >> 16)) & 0xffff) / 65535.0


def noise(p):
    c = np.floor(p)
    f = p - c
    f = f * f * (3 - 2 * f)
    out = 0
    for i in (0, 1):
        for j in (0, 1):
            for k in (0, 1):
                w = (f[..., 0] if i else 1 - f[..., 0]) * (f[..., 1] if j else 1 - f[..., 1]) * (f[..., 2] if k else 1 - f[..., 2])
                out = out + w * hash3(c + v(i, j, k))
    return out


def fbm(p, octaves=4):
    out, a = 0, .5
    for _ in range(octaves):
        out = out + a * noise(p)
        p, a = p * 2.03 + 17.1, a * .5
    return out


RUNES = [  # strokes in a 0..1 box, an invented alphabet
    [[(.3, 0), (.3, 1)], [(.3, .1), (.75, .35), (.3, .6)]], [[(.3, 1), (.3, 0), (.75, .3)], [(.3, .4), (.75, .7)]],
    [[(.2, 0), (.8, 1)], [(.8, 0), (.2, 1)]], [[(.5, 0), (.5, 1)], [(.2, .3), (.5, 0), (.8, .3)]],
    [[(.25, 1), (.25, 0), (.75, .5), (.75, 1)]], [[(.5, 0), (.8, .5), (.5, 1), (.2, .5), (.5, 0)]],
    [[(.25, 0), (.25, 1)], [(.75, 0), (.75, 1)], [(.25, .35), (.75, .65)]], [[(.7, 0), (.3, .4), (.7, .6), (.3, 1)]],
    [[(.5, 0), (.5, 1)], [(.2, .55), (.8, .25)]], [[(.2, .1), (.5, .5), (.8, .1)], [(.5, .5), (.5, 1)]],
    [[(.25, 1), (.25, .1), (.75, .1), (.75, 1)], [(.25, .55), (.75, .55)]], [[(.3, 0), (.3, 1), (.75, 1)], [(.3, .45), (.7, .3)]],
]


def rune(d, which, cx, cy, size, angle, width, fill=255):
    c, s = cos(angle), sin(angle)
    for stroke in RUNES[which % len(RUNES)]:
        pts = []
        for x, y in stroke:
            x, y = (x - .5) * size * .8, (y - .5) * size
            pts.append((cx + x * c - y * s, cy + x * s + y * c))
        d.line(pts, fill=fill, width=width, joint='curve')


def circle_texture(points, seed):
    n = 1024
    im = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(im)
    m = n / 2

    def ring(r, w, fill=255): d.ellipse([m - r * m, m - r * m, m + r * m, m + r * m], outline=fill, width=w)
    ring(.97, 9); ring(.90, 4); ring(.70, 7); ring(.665, 3); ring(.30, 5)
    for i in range(24):
        a = i * 2 * pi / 24
        rune(d, i * 5 + seed, m + .80 * m * sin(a), m - .80 * m * cos(a), 66, a, 6)
    for turn in range(2):
        pts = [(m + .665 * m * sin(2 * pi * (k + turn * .5) / points), m - .665 * m * cos(2 * pi * (k + turn * .5) / points)) for k in range(points)]
        d.line(pts + pts[:2], fill=235, width=5)
    for k in range(points * 2):
        a = pi * k / points
        x, y = m + .665 * m * sin(a), m - .665 * m * cos(a)
        d.ellipse([x - 13, y - 13, x + 13, y + 13], fill=0, outline=255, width=5)
    return np.asarray(im, dtype=np.float64) / 255


def rune_face(which):
    n = 256
    im = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(im)
    d.ellipse([44, 44, 212, 212], outline=255, width=9)
    rune(d, which, 128, 128, 104, 0, 13)
    for i in range(4):
        a = pi / 4 + i * pi / 2
        d.ellipse([128 + 112 * cos(a) - 8, 128 + 112 * sin(a) - 8, 128 + 112 * cos(a) + 8, 128 + 112 * sin(a) + 8], fill=255)
    return np.asarray(im, dtype=np.float64) / 255


def sample(tex, u, w):
    n = tex.shape[0]
    inside = (np.abs(u - .5) < .5) & (np.abs(w - .5) < .5)
    return map_coordinates(tex, [np.clip(w, 0, 1) * (n - 1), np.clip(u, 0, 1) * (n - 1)], order=1) * inside


# ------------------------------------------------------------- distance fields
def rot(ax=0, ay=0, az=0):
    ax, ay, az = (a * pi / 180 for a in (ax, ay, az))
    x = np.array([[1, 0, 0], [0, cos(ax), -sin(ax)], [0, sin(ax), cos(ax)]])
    y = np.array([[cos(ay), 0, sin(ay)], [0, 1, 0], [-sin(ay), 0, cos(ay)]])
    z = np.array([[cos(az), -sin(az), 0], [sin(az), cos(az), 0], [0, 0, 1]])
    return y @ x @ z


def local(p, at=(0, 0, 0), m=None):
    q = p - v(*at)
    return q if m is None else q @ m     # the transpose of a rotation, applied to rows


def sphere(p, r): return np.linalg.norm(p, axis=-1) - r


def box(p, b, r=.0):
    q = np.abs(p) - v(*b) + r
    return np.linalg.norm(np.maximum(q, 0), axis=-1) + np.minimum(np.max(q, axis=-1), 0) - r


def torus(p, r, t, axis=1):
    others = [i for i in range(3) if i != axis]
    return np.hypot(np.hypot(p[..., others[0]], p[..., others[1]]) - r, p[..., axis]) - t


def cylinder(p, r, h, e=.0, axis=1):
    others = [i for i in range(3) if i != axis]
    a = np.hypot(p[..., others[0]], p[..., others[1]]) - r + e
    b = np.abs(p[..., axis]) - h + e
    return np.minimum(np.maximum(a, b), 0) + np.hypot(np.maximum(a, 0), np.maximum(b, 0)) - e


def cone(p, r0, r1, h, e=.03):
    """A capped cone along y, radius r0 at -h and r1 at +h."""
    a = np.hypot(p[..., 0], p[..., 2])
    t = np.clip((p[..., 1] + h) / (2 * h), 0, 1)
    slope = (r1 - r0) / (2 * h)
    side = (a - (r0 + (r1 - r0) * t)) / sqrt(1 + slope * slope) + e
    cap = np.abs(p[..., 1]) - h + e
    return np.minimum(np.maximum(side, cap), 0) + np.hypot(np.maximum(side, 0), np.maximum(cap, 0)) - e


def capsule(p, a, b, r):
    a, b = v(*a), v(*b)
    pa, ba = p - a, b - a
    t = np.clip(dot(pa, ba) / np.dot(ba, ba), 0, 1)
    return np.linalg.norm(pa - ba * t[..., None], axis=-1) - r


def crystal(p, r, h, tip):
    """A six-sided column along y ending in a point."""
    q = np.abs(p[..., [0, 2]])
    hexa = np.maximum(q[..., 0] * .866 + q[..., 1] * .5, q[..., 1]) - r
    point = hexa * .8 + (p[..., 1] - h) * (r / tip) * .8
    return np.maximum(np.maximum(hexa, point), -p[..., 1] - h)


def smin(a, b, k):
    h = sat(.5 + .5 * (b - a) / k)
    return mix(b, a, h) - k * h * (1 - h)


def union(*parts):
    d, m = parts[0]
    m = np.full(d.shape, m)
    for e, n in parts[1:]:
        m = np.where(e < d, n, m)
        d = np.minimum(d, e)
    return d, m


# ------------------------------------------------------------------- materials
class Look:
    def __init__(self, albedo, metal=0., gloss=.25, power=26, glow=None):
        self.albedo, self.metal, self.gloss, self.power, self.glow = albedo, metal, gloss, power, glow


def tone(c): return lambda p, n: np.broadcast_to(v(*c), p.shape)


def wood(space=lambda p: p, dark=1.):
    def paint(p, n):
        q = space(p)
        rings = fbm(q * v(1.4, 7, 7) + 3, 3)
        band = .5 + .5 * np.sin((np.hypot(q[..., 1] + .35, q[..., 2] + .2) + rings * .16) * 46)
        base = mix(v(.34, .17, .075), v(.66, .39, .19), sat(.25 + .55 * rings + .3 * band)[..., None])
        return base * dark * (.82 + .36 * noise(q * v(3, 60, 60)))[..., None]
    return paint


def rock(c, scale=4., contrast=.7):
    return lambda p, n: v(*c) * (1 - contrast * .5 + contrast * fbm(p * scale + 9, 4))[..., None]


def marble(p, n):
    f = fbm(p * 2.6 + 5, 4)
    vein = 1 - smooth(.0, .16, np.abs(np.sin(p[..., 0] * 2.2 + p[..., 1] * 1.8 + f * 9)))
    return mix(v(.70, .67, .66), v(.20, .17, .26), vein[..., None] * .85) * (.8 + .4 * f)[..., None]


def carved(space, half, which, paint, glow):
    face = rune_face(which)

    def shade(p, n):
        q = space(p) / half * .5 + .5
        m = np.abs(space(p) / half)
        axis = np.argmax(m, axis=-1)
        u = np.where(axis == 0, q[..., 2], q[..., 0])
        w = np.where(axis == 1, q[..., 2], 1 - q[..., 1])
        return paint(p, n) * (1 - .62 * sample(face, u, w))[..., None]
    def ember(p, n):
        lit = 1 - shade_mask(p)
        return v(*glow) * (lit * .62)[..., None]

    def shade_mask(p):
        q, m = space(p) / half * .5 + .5, np.abs(space(p) / half)
        axis = np.argmax(m, axis=-1)
        return 1 - sample(face, np.where(axis == 0, q[..., 2], q[..., 0]), np.where(axis == 1, q[..., 2], 1 - q[..., 1]))
    return shade, ember


def seams(colour, scale=3.2, power=1.6, width=.05):
    def shine(p, n):
        f = np.abs(fbm(p * scale + 31, 3) - .44)
        return (1 - smooth(0, width, f))[..., None] * v(*colour) * power
    return shine


IRON = Look(rock((.27, .28, .33), 7, .5), .75, .7, 34)
STEEL = Look(rock((.55, .60, .70), 5, .3), .9, 1., 60)
BRASS = Look(rock((.86, .56, .20), 8, .35), .9, 1., 46)
MARBLE = Look(marble, 0, .55, 50)
GRANITE = Look(rock((.36, .33, .37), 5, .9), 0, .15, 14)
PARCHMENT = Look(rock((.86, .70, .45), 3, .35), 0, .08, 10)
LEATHER = Look(rock((.38, .10, .10), 12, .5), 0, .3, 18)


def ice_look(colour=(.42, .78, .95), power=.35):
    return Look(lambda p, n: mix(v(*colour) * .55, v(.93, .99, 1), sat(fbm(p * 3 + 2, 3) * 1.5 - .3)[..., None]), .25, 1.3, 70,
                lambda p, n: v(*colour) * (power * (.4 + .9 * fbm(p * 2.2 + 8, 3)))[..., None])


# -------------------------------------------------------------------- renderer
EYE, TARGET, ZOOM = v(0, 1.75, 6.6), v(0, -.04, 0), 4.62
FORWARD = unit(TARGET - EYE)
RIGHT = unit(np.cross(FORWARD, v(0, 1, 0)))
UP = np.cross(RIGHT, FORWARD)
XS, YS = np.meshgrid((np.arange(W) + .5 - W / 2) / H, (H / 2 - np.arange(H) - .5) / H)
RAYS = unit(FORWARD * ZOOM / 2 * .95 + (XS[..., None] * RIGHT + YS[..., None] * UP))


def project(p):
    q = np.asarray(p, dtype=np.float64) - EYE
    z = q @ FORWARD
    k = ZOOM / 2 * .95 / z
    return np.stack([(q @ RIGHT) * k * H + W / 2, H / 2 - (q @ UP) * k * H], -1), np.linalg.norm(q, axis=-1)


def march(field, start=3., end=11., steps=90):
    """Trace a coarse grid first, then only the pixels whose neighbourhood came close."""
    cell = 8
    rays = RAYS[cell // 2::cell, cell // 2::cell]
    d, t, near = rays.reshape(-1, 3), np.full(rays.shape[0] * rays.shape[1], start), np.full(rays.shape[0] * rays.shape[1], 9.)
    for _ in range(46):
        s = field(EYE + d * t[:, None])[0]
        near = np.minimum(near, s / t)
        t = np.minimum(t + np.maximum(s, .004) * .82, end)
    close = binary_dilation((near < .022).reshape(rays.shape[:2]), iterations=1)
    live = np.flatnonzero(np.kron(close, np.ones((cell, cell), bool)))
    d = RAYS.reshape(-1, 3)
    t, hit = np.full(H * W, start), np.zeros(H * W, bool)
    for _ in range(steps):
        s = field(EYE + d[live] * t[live, None])[0]
        t[live] += s * .82
        done = s < .0022
        hit[live[done]] = True
        live = live[~done & (t[live] < end)]
        if len(live) == 0:
            break
    return t, hit


def normals(field, p):
    e, out = .0035, []
    for i in range(3):
        o = np.zeros(3)
        o[i] = e
        out.append(field(p + o)[0] - field(p - o)[0])
    return unit(np.stack(out, -1))


def shadow(field, p, light, reach=3.2):
    t, k = np.full(len(p), .06), np.ones(len(p))
    for _ in range(18):
        s = field(p + light * t[:, None])[0]
        k = np.minimum(k, 9 * s / t)
        t += np.clip(s, .04, .3)
    return sat(np.where(t > reach + 9, 1, k))


KEY, RIM = unit(v(-.62, .95, .72)), unit(v(.75, .42, -.80))


def environment(r, accent):
    sky = smooth(-.1, .9, r[..., 1])[..., None] * v(1.0, .86, .66) * .9
    window = smooth(.90, .97, dot(r, unit(v(-.5, .55, .68))))[..., None] * v(1.5, 1.35, 1.1)
    tint = mix(v(*accent), v(.8, .8, .9), .6)
    side = smooth(.2, .95, r[..., 0])[..., None] * tint * .55
    low = smooth(.1, 1, -r[..., 1])[..., None] * tint * .30
    return .05 + sky + window + side + low


def kuwahara(image, r=2):
    """Pick the calmest neighbouring quadrant: flat, brush-like colour patches."""
    pad = r * 2
    image = np.pad(image, ((pad, pad), (pad, pad), (0, 0)), mode='edge')   # np.roll wraps around
    size = r + 1
    mean = np.stack([uniform_filter(image[..., c], size) for c in range(3)], -1)
    grey = image.mean(-1)
    var = uniform_filter(grey * grey, size) - uniform_filter(grey, size) ** 2
    best, out = None, None
    for dy in (-r // 2 - r % 2, r // 2 + r % 2):
        for dx in (-r // 2 - r % 2, r // 2 + r % 2):
            m, s = np.roll(mean, (dy, dx), (0, 1)), np.roll(var, (dy, dx), (0, 1))
            if best is None:
                best, out = s, m
            else:
                pick = s < best
                best, out = np.where(pick, s, best), np.where(pick[..., None], m, out)
    return out[pad:-pad, pad:-pad]


def finish(image, glow):
    """Brush patches, a little bloom, a vignette and the shared tone curve."""
    image = kuwahara(image, 3)
    bloom = sum(np.stack([gaussian_filter(glow[..., c], s * SS) for c in range(3)], -1) * k for s, k in ((1.2, .22), (4, .16), (10, .12)))
    image = image * 1.12 + glow * .75 + bloom
    image = image * (1 - .55 * smooth(.40, .80, np.hypot(XS, YS)) * .8)[..., None]
    image = 1 - np.exp(-image * 1.25)
    grey = image.mean(-1, keepdims=True)
    return sat(grey + (image - grey) * 1.22) ** (1 / 1.32)


def shade(scene, field, idx, t):
    """Light the hit pixels. The whole scene casts shadows, also from other layers."""
    accent, whole, looks = scene['accent'], scene['field'], scene['looks']
    d = RAYS.reshape(-1, 3)
    p = EYE + d[idx] * t[idx, None]
    n, ids, view = normals(field, p), field(p)[1], -d[idx]
    ao = np.ones(len(p))
    for k in (.05, .12, .24):
        ao *= sat(.35 + .65 * whole(p + n * k)[0] / k)
    lit = shadow(whole, p + n * .015, KEY)
    diffuse, back = sat(dot(n, KEY)) * lit, sat(dot(n, RIM))
    under = sat(-n[:, 1] * .7 + .3) * np.exp(-(p[:, 1] - GROUND) * .9)
    fresnel = (1 - sat(dot(n, view))) ** 3
    half = unit(KEY + view)
    reflect = 2 * dot(n, view)[:, None] * n - view
    out, glow = np.zeros((len(idx), 3)), np.zeros((len(idx), 3))
    for m in np.unique(ids):
        look, s = looks[int(m)], ids == m
        alb = look.albedo(p[s], n[s])
        light = v(1.62, 1.46, 1.22) * diffuse[s, None] + (.27 + .13 * n[s, 1:2]) * v(.92, .92, 1) + \
            mix(v(*accent), v(1, 1, 1), .35) * (.55 * back[s] + .22 * under[s])[:, None]
        colour = alb * light * ao[s, None] * (1 - .45 * look.metal)
        colour += environment(reflect[s], accent) * mix(np.broadcast_to(v(1, 1, 1), alb.shape), alb, look.metal) * \
            (look.gloss * (.10 + .75 * look.metal) * ao[s] + fresnel[s] * look.gloss * .5)[:, None]
        colour += v(1.4, 1.22, .95) * (sat(dot(n[s], half[s])) ** look.power * look.gloss * lit[s])[:, None]
        out[s] = colour + mix(v(*accent), v(1, 1, 1), .4) * (fresnel[s] * .22)[:, None]
        if look.glow:
            glow[s] = look.glow(p[s], n[s])
    return out, glow


def outline(t, hit):
    """A dark contour where the depth jumps keeps a figure readable at 60 px."""
    depth = np.minimum(np.where(hit, t, 12), 12).reshape(H, W)
    jump = np.maximum(np.abs(np.gradient(depth, axis=0)), np.abs(np.gradient(depth, axis=1)))
    return (1 - .72 * sat(gaussian_filter(smooth(.12, .5, jump), .4 * SS) * 1.4))[..., None]


def solid(scene, group):
    """One group of parts as (linear colour, glow, mask), colours spread past the edge."""
    field = scene_of(group)
    t, hit = march(field)
    out, glow, idx = np.zeros((H * W, 3)), np.zeros((H * W, 3)), np.flatnonzero(hit)
    out[idx], glow[idx] = shade(scene, field, idx, t)
    mask = hit.reshape(H, W)
    out, glow = out.reshape(H, W, 3) * outline(t, hit), glow.reshape(H, W, 3)
    return out, glow, mask


def layer(image, glow, mask, alpha=None):
    """Straight-alpha RGBA. The colour continues outside the mask, so edges never go grey."""
    _, (yy, xx) = distance_transform_edt(~mask, return_indices=True)
    colour = finish(image[yy, xx], glow)
    return np.concatenate([colour, (mask * 1.0 if alpha is None else alpha)[..., None]], -1)


def backdrop(scene):
    """Coloured dusk, stone floor with the inlaid circle and the shadow of the whole scene."""
    accent, field = scene['accent'], scene['field']
    d = RAYS.reshape(-1, 3)
    glow = np.zeros((H * W, 3))
    q = np.stack([XS.ravel() * 2.6, YS.ravel() * 3.2, np.full(H * W, scene.get('seed', 0) * 3.7)], -1)
    smoke = fbm(q + fbm(q * 1.3 + 4, 3)[..., None] * 1.5, 4)
    centre = np.exp(-((XS.ravel() * 1.05) ** 2 + (YS.ravel() - .04) ** 2) / .15)
    out = v(*accent) * (.10 + .34 * centre + .07 * smoke * centre)[:, None] + v(.016, .013, .022)
    if 'terrain' in scene:
        image, light, mask = solid(scene, scene['terrain'])
        out = np.where(mask.reshape(-1, 1), image.reshape(-1, 3), out)
        return out.reshape(H, W, 3), light
    down = d[:, 1] < -1e-4
    tg = np.where(down, (GROUND - EYE[1]) / np.where(down, d[:, 1], -1), 1e9)
    floor = down & (tg < 13)
    p = EYE + d[floor] * tg[floor, None]
    reach = np.hypot(p[:, 0], p[:, 2] - .1)
    near = 1 - smooth(1.4, 4.4, reach)
    slabs = .75 + .45 * fbm(p * v(2, 1, 2) + 40, 4)
    joint = np.minimum(np.abs((p[:, 0] * .8 + .5) % 1 - .5), np.abs((p[:, 2] * .8 + .5) % 1 - .5))
    slabs = slabs * mix(.45, 1, smooth(.0, .03, joint))
    occl = np.clip(field(p + v(0, .02, 0))[0] * 1.5, 0, 1)
    lit = shadow(field, p + v(0, .01, 0), KEY)
    r = 1.5
    mark = sample(circle_texture(scene.get('points', 3), scene.get('seed', 0)), p[:, 0] / r * .5 + .5, (p[:, 2] - .1) / r * .5 + .5)
    base = v(.17, .13, .15) * slabs[:, None] * ((.18 + .75 * lit) * (.35 + .65 * occl))[:, None]
    base = base * 1.25 + v(*accent) * (.16 * np.exp(-reach ** 2 / 1.7) * (.35 + .65 * occl))[:, None]
    base = base + mix(v(*accent), v(1, 1, 1), .25) * (mark * .26 * (.4 + .6 * occl))[:, None]
    out[floor] = mix(out[floor], base, near[:, None])
    glow[floor] = v(*accent) * (mark * near * .30)[:, None]     # a warm inlay, not a lamp
    image = out.reshape(H, W, 3)
    if 'scar' in scene:
        image = scene['scar'](image)
    return image, glow.reshape(H, W, 3)


def glass(field, colour, body=.10, rim=.8):
    """A transparent shell as (added light, how much it dims what is behind, mask)."""
    t, hit = march(field)
    idx = np.flatnonzero(hit)
    p = EYE + RAYS.reshape(-1, 3)[idx] * t[idx, None]
    n, view = normals(field, p), -RAYS.reshape(-1, 3)[idx]
    f = (1 - sat(dot(n, view))) ** 2.2
    reflect = 2 * dot(n, view)[:, None] * n - view
    light, dim = np.zeros((H * W, 3)), np.zeros(H * W)
    light[idx] = v(*colour) * ((body + rim * f) * .7)[:, None] + (smooth(.93, .985, dot(reflect, unit(v(-.5, .6, .62)))) * .8)[:, None]
    dim[idx] = .35 * f
    return light.reshape(H, W, 3), dim.reshape(H, W), hit.reshape(H, W)


# --------------------------------------------------------------- painted strokes
def flat_point(p):
    """A point of the scene as picture coordinates in painted pixels."""
    return project([p])[0][0]


def bow(a, b, bend=.08, n=60):
    """A slightly bent hand movement between two scene points."""
    a, b = flat_point(a), flat_point(b)
    k = np.linspace(0, 1, n)[:, None]
    side = np.array([-(b - a)[1], (b - a)[0]])
    return a + (b - a) * k + side * bend * 4 * k * (1 - k)


def brush(canvas, points, width, seed, taper=True, dry=.55, colour=(1.0, .91, .70), ink=True, power=1.):
    """One stroke of a flat brush: ragged edge, bristle streaks, paint running out at the tail."""
    points = np.asarray(points, dtype=np.float64)
    step = np.hypot(*np.diff(points, axis=0).T)
    along = np.concatenate([[0], np.cumsum(step)])
    fine = np.linspace(0, along[-1], max(24, int(along[-1] / 1.5)))
    line = np.stack([np.interp(fine, along, points[:, c]) for c in (0, 1)], -1)
    tangent = unit(np.gradient(line, axis=0))
    reach = width * SS + 5 * SS
    x0, y0 = np.maximum(0, np.floor(line.min(0) - reach)).astype(int)
    x1, y1 = np.minimum(W, np.ceil(line.max(0) + reach)).astype(int)
    if x1 <= x0 or y1 <= y0:
        return
    yy, xx = np.mgrid[y0:y1, x0:x1]
    pixels = np.stack([xx.ravel(), yy.ravel()], -1) + .5
    _, i = cKDTree(line).query(pixels)
    offset = pixels - line[i]
    across = offset[:, 0] * -tangent[i][:, 1] + offset[:, 1] * tangent[i][:, 0]
    beyond = np.abs(dot(offset, tangent[i]))
    s = fine[i]
    k = s / max(1e-6, fine[-1])
    def grain(u, w): return noise(np.stack([u, w, np.full(u.shape, seed * 7.3)], -1))
    half = width * SS * .5 * (mix(.45, 1, smooth(0, .35, k)) if taper else 1) * (.86 + .28 * grain(s / (22 * SS), s * 0))
    edge = half + (grain(pixels[:, 0] / (1.6 * SS), pixels[:, 1] / (1.6 * SS)) - .5) * 1.8 * SS
    far = np.hypot(across, beyond)
    paint = smooth(.5, -.5, (far - edge) / SS * 1.6)
    bristle = grain(across / (.9 * SS), s / (26 * SS))
    if dry:
        paint = paint * mix(1, smooth(.20, .55, bristle + k * 1.3), dry)
    tone_ = v(*colour) * (.80 + .30 * bristle)[:, None]
    region = canvas[y0:y1, x0:x1].reshape(-1, 4)
    if ink:
        dark = smooth(.5, -.5, (far - edge - 1.9 * SS) / SS) * .78 * power
        over(region, v(.10, .065, .06), dark)
    over(region, tone_, paint * power)
    canvas[y0:y1, x0:x1] = region.reshape(y1 - y0, x1 - x0, 4)


def over(region, colour, alpha):
    a = alpha + region[:, 3] * (1 - alpha)
    region[:, :3] = (colour * alpha[:, None] + region[:, :3] * (region[:, 3] * (1 - alpha))[:, None]) / np.maximum(1e-6, a)[:, None]
    region[:, 3] = a


def drawn_arrow(canvas, points, width=7.5, seed=1, head=22):
    """An arrow as a hand draws it: one stroke, then two short ones for the head."""
    points = np.asarray(points, dtype=np.float64)
    tip = points[-1]
    d = unit(tip - points[-max(2, len(points) // 5)])
    wings = []
    for sign in (-1, 1):
        c, s_ = cos(sign * .62), sin(sign * .62)
        back = np.array([-d[0] * c + d[1] * s_, -d[0] * s_ - d[1] * c])
        k = np.linspace(0, 1, 20)[:, None]
        wings.append((tip + d * 1.5 * SS + back * head * SS * k + d * (3 * SS) * k * (1 - k))[::-1])
    # Ink first for all three strokes, so no outline crosses the paint.
    strokes = [(points, width, True, .5)] + [(w, width * .95, False, .25) for w in wings]
    for i, (pts, w, taper, dry) in enumerate(strokes):
        brush(canvas, pts, w + 3.6, seed + i, taper, 0, (.10, .065, .06), False, .82)
    for i, (pts, w, taper, dry) in enumerate(strokes):
        brush(canvas, pts, w, seed + i, taper, dry, ink=False)


def canvas(): return np.zeros((H, W, 4))


def painted(*arrows, lines=()):
    """A layer of arrows given as (from, to, bend) in the scene, plus thin speed lines."""
    c = canvas()
    for i, (a, b) in enumerate(lines):
        brush(c, bow(a, b, .02), 2.6, 60 + i, True, .75, (1, .94, .82), False, .75)
    for i, (a, b, bend) in enumerate(arrows):
        drawn_arrow(c, bow(a, b, bend), seed=3 + i * 5)
    return c


# ---------------------------------------------------------------------- scenes
# A scene lists its layers from back to front. Each layer is a list of frames.
STONE = Look(marble, 0, .5, 50)


def crate(at=(0, 0, 0), half=.72, turn=(0, 32, 0), which=3, base=0, squash=1., glow=CREATE):
    """A wooden block with brass corners and a carved rune: the game's cube."""
    m = rot(*turn)
    b = v(half, half * squash, half)

    def space(p): return local(p, at, m)

    def field(p):
        q = space(p)
        inner = np.sort(np.abs(q) / b, axis=-1)
        corners = np.maximum(box(q, b + .035, .05), (.62 - inner[..., 0]) * half * .8)
        return [(box(q, b, .07), base), (corners, base + 1)]
    engraved, ember = carved(space, b, which, wood(space, 1.12), glow)
    return field, {base: Look(engraved, 0, .2, 20, ember), base + 1: BRASS}


def ball(at, r, turn=(18, 25, 20), rings=1, base=0):
    m = rot(*turn)

    def field(p):
        q = local(p, at, m)
        return [(sphere(q, r), base), (torus(q, r, .06), base + 1)] + ([(torus(q, r, .06, 0), base + 1)] if rings > 1 else [])
    return field, {base: STONE, base + 1: BRASS}


def scene_of(*groups):
    def field(p):
        parts = []
        for f in groups:
            parts += f(p)
        return union(*parts)
    return field


def picture(accent, groups, looks, layers, seed=0, points=4, **extra):
    """layers: a group number, or a function of the scene returning a list of RGBA frames."""
    return dict(accent=accent, groups=groups, field=scene_of(*groups), looks=looks, layers=layers, seed=seed, points=points, **extra)


def s_cube():
    f, looks = crate((0, -.14, 0), .86, (0, 34, 0), 3)
    return picture(CREATE, [f], looks, [0], 3)


def s_sphere():
    f, looks = ball((0, -.10, 0), .96, rings=2)
    return picture(CREATE, [f], looks, [0], 8, 3)


def s_push():
    f, looks = crate((.60, -.18, 0), .60, (8, 30, -13), 9, glow=FORCE)
    return picture(FORCE, [f], looks, [0, lambda s: [painted(((-1.42, .02, .25), (-.20, -.10, .25), -.10),
                   lines=(((-1.30, .58, 0), (-.20, .56, 0)), ((-1.05, .82, 0), (-.05, .80, 0)), ((-1.20, -.52, .4), (-.15, -.55, .4)), ((-.95, -.80, .2), (-.10, -.82, .2))))]], 5, 3)


def s_split():
    m = rot(0, 28, 0)

    def space(p): return local(p, (0, -.30, 0), m)

    def half(side):
        def f(p):
            q = space(p) - v(side * .36, 0, 0)
            piece = np.maximum(box(q, (.74, .74, .74), .05), -side * q[..., 0] + .012 * np.sin(q[..., 1] * 17 + q[..., 2] * 9))
            inner = np.sort(np.abs(q) / .74, axis=-1)
            corner = np.maximum(np.maximum(box(q, (.775, .775, .775), .05), (.62 - inner[..., 0]) * .55), -side * q[..., 0])
            return [(piece, 0), (corner, 1)]
        return f

    def sword(p):
        q = space(p) - v(0, .34, .30)
        taper = np.maximum(np.abs(q[..., 2]) - .20 * np.clip((q[..., 1] + 1.12) / .35, 0, 1), np.abs(q[..., 1] + .20) - .92)
        blade = np.maximum(taper, np.abs(q[..., 0]) - .055 * (1 - np.abs(q[..., 2]) / .30)) * .8
        return [(blade, 2), (box(q - v(0, .74, 0), (.10, .07, .40), .03), 1), (capsule(q, (0, .80, 0), (0, 1.12, 0), .07), 3), (sphere(q - v(0, 1.20, 0), .11), 1)]

    def cut(p, n):
        fresh = np.abs(space(p)[..., 0]) < .375
        return np.where(fresh[..., None], v(.98, .74, .42) * (.8 + .4 * noise(space(p) * v(1, 5, 24)))[..., None], wood(space, 1.12)(p, n))
    return picture(CHANGE, [half(-1), half(1), sword], {0: Look(cut, 0, .2, 20), 1: BRASS, 2: STEEL, 3: LEATHER}, [0, 1, 2], 2)


def s_compress():
    f, looks = crate((0, -.20, 0), .74, (0, 34, 0), 5, 2, .40, CHANGE)

    def slab(y):
        m = rot(0, 20, 0)
        return lambda p: [(box(local(p, (0, y, 0), m), (1.05, .13, .84), .05), 0)]
    looks[0] = Look(rock((.50, .48, .54), 5, .7), 0, .2, 16)
    return picture(CHANGE, [slab(-.74), f, slab(.34)], looks,
                   [0, 1, 2, lambda s: [painted(((-.50, 1.42, .1), (-.50, .62, .1), .06), ((.50, 1.42, .1), (.50, .62, .1), -.06))]], 6)


def two_sizes(small, big, tail, tip, bend, seed):
    f, looks = crate((small, GROUND + .30, .55), .28, (0, 34, 0), 2, glow=CHANGE)
    g, more = crate((big, GROUND + .68, -.25), .64, (0, 34, 0), 3, 2, glow=CHANGE)
    looks.update(more)
    return picture(CHANGE, [g, f], looks, [0, 1, lambda s: [painted((tail, tip, bend))]], seed, 5)


def s_grow(): return two_sizes(-.88, .42, (-1.02, -.36, .55), (-.40, .98, .1), .22, 4)


def s_shrink(): return two_sizes(.88, -.42, (.40, .98, .1), (1.04, -.34, .55), .22, 7)


def s_heavier():
    m = rot(0, -24, 0)
    face = rune_face(6)

    def f(p):
        q = local(p, (0, -.40, 0), m)
        return [(cone(q, 1.02, .66, .66, .10), 0), (torus(local(q, (0, .90, 0)), .36, .115, 2), 0),
                (torus(q - v(0, -.50, 0), 1.01, .06), 1), (torus(q - v(0, .56, 0), .70, .055), 1)]

    def iron(p, n):
        q = local(p, (0, -.40, 0), m)
        mark = sample(face, q[..., 0] / 1.0 + .5, .5 - q[..., 1] / 1.0) * (q[..., 2] > 0)
        return mix(rock((.34, .36, .43), 7, .5)(p, n), v(.95, .72, .34), mark[..., None])

    def cracks(image):
        rng, im = np.random.default_rng(5), Image.new('L', (W, H), 0)
        d = ImageDraw.Draw(im)
        for i in range(11):
            a, pts = i * 2 * pi / 11 + rng.uniform(-.2, .2), []
            for k in np.linspace(0, 1, 7):
                r = .85 + k * rng.uniform(.5, .8)
                pts.append((r * cos(a) + rng.uniform(-.05, .05), GROUND + .01, r * sin(a) + rng.uniform(-.05, .05)))
            xy, _ = project(pts)
            for k in range(6):
                d.line([tuple(xy[k]), tuple(xy[k + 1])], fill=255, width=max(1, round((3.0 - .4 * k) * SS)))
        return image * (1 - .85 * np.asarray(im, dtype=np.float64)[..., None] / 255)
    return picture(CHANGE, [f], {0: Look(iron, .45, .7, 30), 1: BRASS}, [0], 1, 3, scar=cracks)


def s_lighter():
    def feather(scene):
        k = np.linspace(0, 1, 420)
        spine = np.stack([-1.02 + 2.0 * k + .10 * np.sin(k * 3), -.98 + 1.95 * k + .30 * np.sin(k * pi), 0 * k], -1)
        rng = np.random.default_rng(7)
        im = Image.new('RGBA', (W, H), (0, 0, 0, 0))
        d = ImageDraw.Draw(im)

        def line(pts, colour, width):
            xy, _ = project(pts)
            d.line([tuple(q) for q in xy], fill=tuple(int(255 * c) for c in sat(v(*colour))) + (255,), width=width, joint='curve')
        for ink in (True, False):       # a dark contour first, then hundreds of separate barbs
            for i in range(44, 416):
                t = i / 420
                along = unit(spine[min(419, i + 1)] - spine[i - 1])
                side = np.array([-along[1], along[0], 0])
                width = .62 * sin(min(1, (t - .08) * 1.35) * pi * .60) ** .8 * (1 - max(0, t - .80) * 3.4)
                if width <= .02:
                    continue
                for sgn in (-1, 1):
                    notch = .66 if (i // 15 + (sgn > 0)) % 6 == 0 else 1
                    w = width * notch * (.97 + .03 * sin(i * 1.7)) * (.80 if sgn < 0 else 1)
                    pts = np.array([spine[i] + (side * sgn * w * u + along * (.42 * w * u + .20 * w * u * u)) for u in np.linspace(0, 1, 7)])
                    if ink:
                        line(pts, (.16, .11, .10), 9)
                    else:
                        colour = (v(1, .96, .88) if sgn > 0 else v(.76, .73, .84)) * (.86 + .14 * sin(i * .8) * rng.uniform(.4, 1))
                        line(pts, colour, 3)
        line(spine[4:416], (.16, .11, .10), 11)
        line(spine[4:416], (1, .82, .50), 6)
        return [np.asarray(im, dtype=np.float64) / 255]
    return picture(CHANGE, [lambda p: [(sphere(p - v(0, -30, 0), .1), 0)]], {0: STONE},
                   [feather, lambda s: [painted(((1.02, -.70, 0), (1.02, .02, 0), .10))]], 9, 3)


def s_spin():
    f, looks = ball((0, -.10, 0), .70, (10, 40, 0))

    def around(scene):
        """The stroke circles the ball: its far half goes behind."""
        c, frames = v(0, -.10, 0), []
        tilt = rot(16, 0, -10)
        for k in range(8):
            a = k * 2 * pi / 8 + np.linspace(-3.05, 1.55, 160)
            ring = np.stack([np.cos(a), 0 * a, np.sin(a)], -1) * 1.15 @ tilt.T + c
            xy, z = project(ring)
            front = np.sin(a) > -.12
            sheet = canvas()
            drawn_arrow(sheet, xy, 7, 11)
            # Hide what lies behind the ball.
            _, near = cKDTree(xy).query(np.stack(np.meshgrid(np.arange(W), np.arange(H)), -1).reshape(-1, 2) + .5)
            centre, edge = project([c])[0][0], project([c + UP * .70])[0][0]
            yy, xx = np.mgrid[0:H, 0:W]
            covered = smooth(1.0, .985, np.hypot(xx + .5 - centre[0], yy + .5 - centre[1]) / np.hypot(*(edge - centre)))
            sheet[..., 3] *= 1 - covered * (~front[near]).reshape(H, W)
            frames.append(sheet)
        return frames
    return picture(FORCE, [f], looks, [0, around], 4, 6)


def bulb(p, shell=0.):
    y = np.abs(p[..., 1])
    r = .075 + .56 * smooth(.02, .60, y) * (1 - .18 * smooth(.6, .95, y))
    return np.maximum((np.hypot(p[..., 0], p[..., 2]) - r - shell) * .62, y - .93)


def s_pause(run=.25):
    def f(p):
        parts = []
        for s in (-1, 1):
            parts += [(cylinder(p - v(0, s * 1.0, 0), .82, .095, .03), 0), (torus(p - v(0, s * .89, 0), .74, .05), 1)]
        for i in range(4):
            a = pi / 4 + i * pi / 2 + .35
            parts.append((capsule(p, (.71 * cos(a), -.95, .71 * sin(a)), (.71 * cos(a), .95, .71 * sin(a)), .055), 1))
        inside, rim = bulb(p, -.05), np.hypot(p[..., 0], p[..., 2])
        top = np.maximum(inside, np.maximum(p[..., 1] - (.66 - .60 * run) - .22 * rim, -p[..., 1]))
        low = np.maximum(inside, p[..., 1] + (.90 - .52 * run) + .55 * rim)
        stream = np.maximum(rim - .026, np.abs(p[..., 1] + .34) - .46)
        return parts + [(np.minimum(np.minimum(top, low), stream), 2)]
    sand = Look(rock((1.0, .76, .32), 26, .4), 0, .1, 10, lambda p, n: v(1, .70, .26) * .20 * np.ones(p.shape[:-1])[..., None])

    def running(scene):
        frames = []
        behind, light = backdrop(scene)
        for k in range(6):
            step = s_pause(k / 5)
            image, glow, mask = solid(step, step['groups'][0])
            added, dim, shell = glass(lambda p: (bulb(p), None), (.62, .82, 1), .07)
            seen = np.where(mask[..., None], image, behind)
            frames.append(layer(seen * (1 - dim)[..., None] + added, np.where(mask[..., None], glow, light), mask | shell))
        return frames
    return picture(HOLD, [f], {0: Look(wood(), 0, .3, 22), 1: BRASS, 2: sand}, [running], 7)


def s_attract():
    m = rot(8, -16, 20)

    def magnet(p):
        q = local(p, (-.52, .02, 0), m)
        square = np.stack([np.hypot(q[..., 0], q[..., 1]) - .56, q[..., 2]], -1)
        bend = np.maximum(np.max(np.abs(square), -1) - .20, q[..., 0]) - .02
        bars = np.minimum(box(q - v(.26, .56, 0), (.27, .21, .21), .03), box(q - v(.26, -.56, 0), (.27, .21, .21), .03))
        tips = np.minimum(box(q - v(.62, .56, 0), (.12, .22, .22), .03), box(q - v(.62, -.56, 0), (.12, .22, .22), .03))
        return [(np.minimum(bend, bars) * .9, 0), (tips, 1)]
    f, looks = ball((1.02, -.40, .1), .38, (20, 0, 25), 1, 2)
    looks.update({0: Look(rock((.80, .10, .08), 6, .25), 0, .7, 40), 1: STEEL})
    return picture(FORCE, [magnet, f], looks, [0, 1, lambda s: [painted(((1.18, .22, .2), (.24, .34, .2), .20))]], 2, 5)


def s_repel():
    c = v(0, -.02, 0)
    f, looks = ball(tuple(c), .36, (60, 0, 20), 2)
    looks[0] = Look(rock((.62, .42, 1.0), 5, .4), 0, .9, 40, lambda p, n: v(.55, .35, 1) * .45 * np.ones(p.shape[:-1])[..., None])

    def outward(scene):
        arrows = []
        for i in range(6):
            a = pi / 6 + i * pi / 3
            d = v(cos(a), sin(a) * .92, 0)
            arrows.append((c + d * .58, c + d * 1.28, .05 * (-1) ** i))
        return [painted(*arrows)]
    return picture(FORCE, [f], looks, [0, outward], 11)


def s_freeze():
    f, looks = crate((0, .02, 0), .54, (0, 34, 0), 2, glow=HOLD)
    m = rot(0, 34, 0)

    def block(p):
        q = local(p, (0, .02, 0), m)
        return box(q, (.86, .86, .86), .03) + .035 * (fbm(q * 2.4 + 6, 3) - .5)

    def ice(scene):
        added, dim, mask = glass(lambda p: (block(p), None), (.60, .84, 1), .20, .9)
        im = Image.new('L', (W, H), 0)
        d = ImageDraw.Draw(im)
        c = np.array([[x, y, z] for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]) * .86 @ m.T + v(0, .02, 0)
        for i in range(8):
            for j in range(i + 1, 8):
                if bin(i ^ j).count('1') == 1:
                    d.line([tuple(q) for q in project([c[i], c[j]])[0]], fill=255, width=round(1.6 * SS))
        edges = gaussian_filter(np.asarray(im, dtype=np.float64) / 255, .5)
        rng = np.random.default_rng(4)      # frost ferns painted on the near faces
        sheet = canvas()
        for x, y, a in ((-.62, .70, -.8), (.70, .66, -2.3), (-.60, -.62, .9), (.56, -.70, 2.3)):
            start = flat_point((x, y + .02, .8))
            for k in range(4):
                b = a + rng.uniform(-.5, .5)
                brush(sheet, [start, start + np.array([cos(b), -sin(b)]) * -rng.uniform(10, 20) * SS * v(1, -1)[:2]], 1.6, 30 + k, True, .4, (.92, .98, 1), False, .8)
        light = finish(added, added * 0)
        alpha = sat(np.max(light, -1) * .62 + dim * .5 + .10) * mask
        colour = mix(light / np.maximum(.35, np.max(light, -1, keepdims=True)), v(.93, .98, 1), (edges * .8)[..., None])
        base = np.concatenate([sat(colour), np.maximum(alpha, edges * .85)[..., None]], -1).reshape(-1, 4)
        over(base, sheet.reshape(-1, 4)[:, :3], sheet[..., 3].ravel())
        return [base.reshape(H, W, 4)]
    return picture(HOLD, [f], looks, [0, ice], 5, 6)


def s_link():
    a0, b0 = v(-.74, .50, 0), v(.74, -.52, .1)
    f, looks = ball(tuple(a0), .55, (0, 30, 40))
    g, _ = ball(tuple(b0), .55, (0, -30, 40))
    d = unit(b0 - a0)
    tilt = np.arctan2(d[1], d[0]) * 180 / pi

    def chain(p):
        parts = []
        for i in range(4):
            q = local(p, mix(a0, b0, .5) + d * (i - 1.5) * .29 + v(0, 0, .12), rot(0, 0, tilt) @ rot(70 * (i % 2) + 10, 0, 0))
            q[..., 0] = np.sign(q[..., 0]) * np.maximum(np.abs(q[..., 0]) - .09, 0)
            parts.append((torus(q, .15, .058, 2), 2))
        return parts
    looks[2] = Look(STEEL.albedo, .7, .9, 40)
    return picture(HOLD, [f, g, chain], looks, [0, 1, 2], 6, 5)


def s_wave():
    places = [(1.12, .70, .30, .13), (-1.10, .62, .42, .15), (-.62, 1.08, -.4, .11), (.66, 1.12, -.3, .14), (.98, .16, .9, .10), (-.98, .06, .9, .11)]

    def terrain(p):
        r = np.hypot(p[..., 0], p[..., 2] - .1)
        height = sum(a * np.exp(-((r - c) / w) ** 2) for a, c, w in ((.40, .62, .13), (.28, 1.10, .13), (.17, 1.55, .13)))
        return [((p[..., 1] - GROUND - height - .04 * fbm(p * 7, 3) + .03) * .5, 0)]

    def core(p): return [(sphere(p - v(0, -.46, .1), .27), 1)]

    def rocks(p): return [(box(local(p, (x, y, z), rot(i * 40, i * 70, 20)), (s, s * .8, s * .9), .03), 2) for i, (x, y, z, s) in enumerate(places)]

    def ground(p, n):
        r = np.hypot(p[..., 0], p[..., 2] - .1)
        k = sum(np.exp(-((r - c) / .09) ** 2) for c in (.62, 1.10, 1.55))
        return mix(rock((.36, .32, .42), 5, .7)(p, n), v(.78, .66, 1), (k * .75)[..., None])
    orb = Look(rock((.62, .42, 1.0), 5, .4), 0, .9, 40, lambda p, n: v(.55, .35, 1) * .45 * np.ones(p.shape[:-1])[..., None])
    push = lambda s: [painted(((.34, -.12, .3), (1.04, .16, .3), .08), ((-.34, -.12, .3), (-1.04, .16, .3), -.08), ((0, .06, .2), (0, .92, .1), .05))]
    return picture(FORCE, [core, rocks, terrain], {0: Look(ground, 0, .15, 14), 1: orb, 2: GRANITE}, [0, 1, push], 3, 6, terrain=terrain)


def s_anchor():
    m = rot(4, -20, 6)

    def f(p):
        q = local(p, (0, .10, 0), m)
        arc = np.hypot(np.hypot(q[..., 0], q[..., 1] + .02) - .90, q[..., 2]) - .135
        iron = np.minimum(cylinder(q - v(0, .06, 0), .145, .92, .05), np.minimum(np.maximum(arc, q[..., 1] + .26) * .9, torus(q - v(0, 1.10, 0), .20, .07, 2)))
        parts = [(cylinder(q - v(0, .56, 0), .105, .62, .05, 0), 1), (torus(q - v(0, .56, 0), .16, .06), 1)]
        for s in (-1, 1):
            fluke = local(q, (s * .88, -.10, 0), rot(0, 0, s * 14)) * v(1, 1, 1.5)
            iron = np.minimum(iron, cone(fluke, .32, .012, .32, .012) * .6)
            parts.append((sphere(q - v(s * .64, .56, 0), .145), 1))
        return parts + [(iron, 0)]
    return picture(HOLD, [f], {0: Look(rock((.56, .62, .74), 6, .45), .5, .8, 40), 1: BRASS}, [0], 10)


REFLECT_PATH = ((-1.28, 1.02, .5), (-.12, .14, .62), (-1.26, -.62, .7))


def s_reflect():
    m = rot(0, -30, 0)

    def edge(q):
        x, y = np.abs(q[..., 0]), q[..., 1]
        top = y - .92 + .10 * np.cos(x * 3.0)
        side = np.hypot(x + .78, np.minimum(y - .30, 0) * .92) - 1.58
        return np.maximum(np.maximum(top, side), x - .80)

    def shield(p):
        q = local(p, (.42, -.02, -.1), m)
        bend = q[..., 2] + .32 * q[..., 0] ** 2 + .10 * q[..., 1] ** 2
        e = edge(q)
        cross = np.maximum(np.minimum(np.abs(q[..., 0]) - .05, np.abs(q[..., 1] - .10) - .05), np.maximum(e, np.abs(bend - .03) - .06)) * .75
        return [(np.maximum(e, np.abs(bend) - .055) * .75, 0), ((np.hypot(e, bend) - .085) * .75, 1), (sphere(q - v(0, .10, .02), .22), 1), (cross, 1)]

    def path(scene):
        sheet = canvas()
        a, b, c = REFLECT_PATH
        brush(sheet, bow(a, b, .03), 6.2, 21, True, .75, (.80, .90, 1.0))
        drawn_arrow(sheet, bow(b, c, .03), 7.5, 24)
        return [sheet]

    def stone(scene):       # the game flies this one along the drawn path
        f, looks = ball(REFLECT_PATH[1], .17, (20, 0, 30))
        alone = dict(scene, field=scene_of(f), looks=looks)
        return [layer(*solid(alone, f))]
    return picture(HOLD, [shield], {0: Look(rock((.16, .34, .66), 5, .35), .2, .7, 40), 1: BRASS}, [0, path, stone], 12)


def flame(base, height, width, seed, hot, cool):
    (xy0, xy1, xy2), _ = project([(0, base, 0), (0, base + height, 0), (width, base, 0)])
    yy, xx = np.mgrid[0:H, 0:W]
    y = (xy0[1] - yy) / (xy0[1] - xy1[1])
    x = (xx - xy0[0]) / (xy2[0] - xy0[0])
    # The noise is a circle in its own space, so the last frame runs into the first.
    turn = seed * 2 * pi
    q = np.stack([x * 1.5 + .55 * cos(turn), y * 2.2 + .55 * sin(turn), np.full(x.shape, 2.3)], -1)
    warp = fbm(q, 4) - .47
    x = x + warp * 2.0 * sat(y * 1.4 + .1)
    edge = 1.05 * np.sqrt(sat(1 - y)) * (.55 + .75 * smooth(-.12, .28, y) - .35 * smooth(.2, 1, y))
    body = smooth(0, .16, edge - np.abs(x)) * smooth(-.10, .02, y)
    core = smooth(.10, .85, edge * (1.05 - .55 * y) - np.abs(x) * 1.25 + warp * .5)
    colour = mix(v(*cool), v(*hot), core[..., None])
    return np.concatenate([sat(colour), (body * (.90 + .1 * core))[..., None]], -1)


def s_fire():
    def f(p):
        bowl = np.maximum(sphere(p - v(0, -.55, 0), .80), p[..., 1] + .62)
        bowl = np.maximum(bowl, -sphere(p - v(0, -.50, 0), .68))
        parts = [(bowl, 0), (torus(p - v(0, -.62, 0), .79, .065), 1), (cone(p - v(0, -1.04, 0), .46, .18, .10, .03), 0)]
        for i in range(7):
            a = i * .9
            parts.append((sphere(p - v(.44 * cos(a), -.70 + .05 * sin(i * 3), .44 * sin(a)), .20), 2))
        return parts
    coal = Look(rock((.08, .05, .05), 9, .8), 0, .1, 10, seams((1, .32, .05), 3.6, 1.2, .10))
    return picture(EMBER, [f], {0: IRON, 1: BRASS, 2: coal},
                   [0, lambda s: [flame(-.62, 1.95, .74, k / 8, (1.0, .90, .42), (.96, .34, .06)) for k in range(8)]], 1, 3)


def s_chill():
    m = rot(6, -18, 0)

    def f(p):
        q = local(p, (0, .04, 0), m)
        a, r = np.arctan2(q[..., 0], q[..., 1]), np.hypot(q[..., 0], q[..., 1])
        a = np.abs((a + pi / 6) % (pi / 3) - pi / 6)
        x, y = r * np.sin(a), r * np.cos(a)
        fold = np.stack([x, y, q[..., 2]], -1)
        d = capsule(fold, (0, 0, 0), (0, 1.14, 0), .085)
        for at, size in ((.46, .30), (.80, .27)):
            d = np.minimum(d, capsule(fold, (0, at, 0), (size * .80, at + size * .62, 0), .065))
        return [(np.minimum(d, np.maximum(np.maximum(x * .5 + y * .866, y) - .28, np.abs(q[..., 2]) - .09)), 0)]
    return picture(FROST, [f], {0: ice_look((.55, .86, 1), .16)}, [0], 8, 6)


def s_water():
    def drop(p):
        q = p - v(0, -.22, 0)
        r = np.hypot(q[..., 0], q[..., 2])
        slope = (.72 - .02) / 1.42              # a ball and a point joined by their common tangent
        across = sqrt(1 - slope * slope)
        k = q[..., 1] * across - r * slope
        d = np.where(k < 0, sphere(q, .72), np.where(k > across * 1.42, sphere(q - v(0, 1.42, 0), .02), r * across + q[..., 1] * slope - .72))
        return [(d, 0)]

    def splash(p):
        a = np.arctan2(p[..., 2], p[..., 0])
        parts = [(torus(p - v(0, GROUND + .03, 0), 1.12, .085 + .035 * np.cos(a * 9)) * .8, 0)]
        for x, yy, z, s in ((-1.05, -.52, .5, .11), (1.08, -.42, .4, .13), (-.82, -.16, -.3, .08), (.88, -.02, -.2, .08)):
            parts.append((sphere(p - v(x, yy, z), s), 0))
        return parts

    def body(p, n): return mix(v(.04, .22, .52), v(.20, .66, .92), smooth(-.9, 1.0, p[..., 1])[..., None])
    def shine(p, n): return v(.45, .85, 1) * (.30 * (1 - sat(n[..., 2])) ** 2.2)[..., None]
    return picture(CREATE, [splash, drop], {0: Look(body, .05, 1.2, 80, shine)}, [0, 1], 13, 3)


def s_ice():
    def f(p):
        parts = []
        for i, (x, z, r, h, lean, pitch) in enumerate(((0, -.05, .38, 1.04, 0, 0), (-.52, .10, .26, .74, 17, 4), (.53, .08, .28, .80, -16, 2),
                                                      (-.88, .30, .17, .42, 28, 8), (.90, .32, .18, .44, -28, 8), (.24, .52, .18, .42, -9, 18), (-.24, .55, .16, .34, 10, 22))):
            parts.append((crystal(local(p, (x, GROUND + h * .80, z), rot(pitch, i * 17, lean)), r, h * .62, r * 1.9), 0))
        return parts
    return picture(CREATE, [f], {0: ice_look((.46, .78, 1), .10)}, [0], 9, 6)


def s_function():
    m = rot(-8, -24, 0)
    font = ImageFont.truetype(str(ROOT / 'Assets/SpellDuel/Resources/Fonts/OrderUIFont.ttf'), 400)
    im = Image.new('L', (512, 512), 0)
    ImageDraw.Draw(im).text((256, 256), 'ƒ', font=font, anchor='mm', fill=255, stroke_width=12, stroke_fill=255)
    letter = np.asarray(im, dtype=np.float64) / 255

    def space(p): return local(p, (0, .02, 0), m)

    def f(p):
        q = space(p)
        cover = np.minimum(box(q - v(0, 0, .22), (.80, 1.05, .045), .03), box(q - v(0, 0, -.22), (.80, 1.05, .045), .03))
        cover = np.minimum(cover, np.maximum(cylinder(q - v(-.78, 0, 0), .265, 1.05, .02), q[..., 0] + .74))
        pages = box(q - v(.0, 0, 0), (.74, .98, .19), .01)
        trims = np.full(q.shape[:-1], 9.)
        for sx in (-1, 1):
            for sy in (-1, 1):
                trims = np.minimum(trims, box(q - v(sx * .66, sy * .91, .23), (.17, .17, .055), .02))
        clasp = box(q - v(.80, 0, 0), (.05, .13, .27), .02)
        frame = np.maximum(np.abs(box(q, (.56, .78, 9))) - .022, np.abs(q[..., 2] - .265) - .02)
        return [(cover, 0), (pages, 1), (np.minimum(np.minimum(trims, clasp), frame), 2)]

    def leather(p, n):
        q = space(p)
        mark = sample(letter, q[..., 0] / 1.35 + .5, .5 - q[..., 1] / 1.35) * (q[..., 2] > .2)
        return mix(rock((.36, .07, .17), 12, .4)(p, n), v(1.0, .80, .40), mark[..., None])
    return picture(BOOK, [f], {0: Look(leather, 0, .35, 22), 1: PARCHMENT, 2: BRASS}, [0], 14, 5)


SCENES = [('cube', s_cube), ('sphere', s_sphere), ('push', s_push), ('split', s_split), ('compress', s_compress), ('grow', s_grow),
          ('shrink', s_shrink), ('heavier', s_heavier), ('lighter', s_lighter), ('spin', s_spin), ('pause', s_pause), ('attract', s_attract),
          ('freeze', s_freeze), ('link', s_link), ('wave', s_wave), ('anchor', s_anchor), ('reflect', s_reflect), ('repel', s_repel),
          ('fire', s_fire), ('chill', s_chill), ('water', s_water), ('ice', s_ice), ('function', s_function)]


# ---------------------------------------------------------------- atlas and table
def small(rgba, size):
    """Shrink with premultiplied alpha, so transparent pixels never bleed into the edge."""
    a = rgba[..., 3:]
    planes = [np.asarray(Image.fromarray(plane.astype(np.float32), 'F').resize((size, size), Image.LANCZOS))
              for plane in np.moveaxis(np.concatenate([rgba[..., :3] * a, a], -1), -1, 0)]
    out = np.stack(planes, -1)
    alpha = sat(out[..., 3:])
    return np.concatenate([sat(out[..., :3] / np.maximum(1e-4, alpha)), alpha], -1)


def spread(image):
    """Give fully transparent pixels the colour of their nearest neighbour for clean mipmaps."""
    _, (yy, xx) = distance_transform_edt(image[..., 3] < .02, return_indices=True)
    out = image.copy()
    out[..., :3] = image[yy, xx, :3]
    return (out * 255 + .5).astype(np.uint8)


def job(name):
    np.seterr(all='ignore')
    scene = dict(SCENES)[name]()
    image, glow = backdrop(scene)
    ground = np.concatenate([finish(image, glow), np.ones((H, W, 1))], -1)
    pieces = {'ground': spread(small(ground, GROUND_CELL))}
    for i, item in enumerate(scene['layers']):
        frames = [layer(*solid(scene, scene['groups'][item]))] if isinstance(item, int) else item(scene)
        frames = [small(f, CELL) for f in frames]
        seen = np.max([f[..., 3] for f in frames], axis=0) > .02
        ys, xs = np.flatnonzero(seen.any(1)), np.flatnonzero(seen.any(0))
        x0, y0, x1, y1 = max(0, xs[0] - 2), max(0, ys[0] - 2), min(CELL, xs[-1] + 3), min(CELL, ys[-1] + 3)
        pieces[f'box{i}'] = np.array([x0, y0, x1, y1])
        for k, f in enumerate(frames):
            pieces[f'layer{i}.{k}'] = spread(f)[y0:y1, x0:x1]
    np.savez_compressed(CACHE / f'{name}.npz', **pieces)
    return name


CACHE = Path(tempfile.gettempdir()) / 'order-spell-art'     # Unity wipes its own Temp folder


def pack(items, width=2048, gap=10):
    """Shelves from tall to short; returns places and the used height."""
    x = y = shelf = 0
    places = {}
    for key, image in sorted(items.items(), key=lambda kv: (-kv[1].shape[0], kv[0])):
        h, w = image.shape[:2]
        if x + w > width:
            x, y, shelf = 0, y + shelf + gap, 0
        places[key] = (x, y, w, h)
        x, shelf = x + w + gap, max(shelf, h)
    return places, y + shelf


def main():
    names = [n for n, _ in SCENES]
    CACHE.mkdir(parents=True, exist_ok=True)
    chosen = sys.argv[sys.argv.index('--only') + 1].split(',') if '--only' in sys.argv else names
    if chosen != ['none']:
        with ProcessPoolExecutor(6) as pool:
            for name in pool.map(job, chosen):
                print('painted', name, flush=True)
    cards = [dict(np.load(CACHE / f'{n}.npz')) for n in names]
    items = {(c, key): image for c, card in enumerate(cards) for key, image in card.items() if not key.startswith('box')}
    places, height = pack(items)
    height = (height + 3) // 4 * 4
    atlas = np.zeros((height, 2048, 4), np.uint8)
    for key, (x, y, w, h) in places.items():
        atlas[y:y + h, x:x + w] = items[key]
    target = ROOT / 'Assets/SpellDuel/Resources/OrderSpellArt.png'
    Image.fromarray(atlas).save(target, optimize=True)

    def uv(key):
        x, y, w, h = places[key]
        return f'U({x},{y},{w},{h})'
    lines = []
    for c, card in enumerate(cards):
        layers = []
        for i in range(sum(k.startswith('box') for k in card)):
            x0, y0, x1, y1 = card[f'box{i}']
            frames = sorted((k for k in card if k.startswith(f'layer{i}.')), key=lambda k: int(k.split('.')[1]))
            layers.append(f'L({x0},{y0},{x1 - x0},{y1 - y0},' + ','.join(uv((c, k)) for k in frames) + ')')
        lines.append(f'            /* {names[c]} */ new(' + uv((c, 'ground')) + ',\n                ' + ',\n                '.join(layers) + '),')
    path = ', '.join(f'new({x / W:.4f}f, {y / H:.4f}f)' for x, y in (project([p])[0][0] for p in REFLECT_PATH))
    (ROOT / 'Assets/SpellDuel/SpellArtLayout.cs').write_text(f"""// Generated by Tools/draw_spell_art.py. Do not edit by hand.
using UnityEngine;

namespace SpellDuel
{{
    /// <summary>Where every painted piece of a card picture lies in OrderSpellArt.</summary>
    internal static class SpellArtLayout
    {{
        internal const int Width = 2048, Height = {height}, Cell = {CELL};

        private static Rect U(int x, int y, int w, int h) =>
            new((float)x / Width, 1f - (float)(y + h) / Height, (float)w / Width, (float)h / Height);
        private static SpellArtLayer L(int x, int y, int w, int h, params Rect[] frames) =>
            new(new Rect((float)x / Cell, (float)y / Cell, (float)w / Cell, (float)h / Cell), frames);

        // Three points of the painted path on the card that reflects a hit.
        internal static readonly Vector2[] ReflectPath = {{ {path} }};

        internal static readonly SpellPicture[] Pictures =
        {{
""" + '\n'.join(lines) + """
        };
    }
}
""", encoding='utf-8', newline='\n')
    print('atlas', atlas.shape[1], 'x', height, len(places), 'pieces')
    if '--sheet' in sys.argv:
        sheet = Image.new('RGB', (6 * 300, 4 * 300), (20, 16, 24))
        for c, card in enumerate(cards):
            whole = Image.fromarray(card['ground']).resize((CELL, CELL), Image.LANCZOS).convert('RGBA')
            for i in range(sum(k.startswith('box') for k in card)):
                whole.alpha_composite(Image.fromarray(card[f'layer{i}.0']), tuple(int(k) for k in card[f'box{i}'][:2]))
            sheet.paste(whole.convert('RGB').resize((296, 296), Image.LANCZOS), (c % 6 * 300, c // 6 * 300))
        sheet.save(sys.argv[sys.argv.index('--sheet') + 1])


if __name__ == '__main__':
    main()
