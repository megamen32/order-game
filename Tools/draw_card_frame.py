"""Paint the card frame, name plate and back (Resources/OrderCardFrame.png).

Metal and leather are computed from distance fields; no image is downloaded.
Run: python Tools/draw_card_frame.py. The cell layout must match SpellArt.cs.
"""
from pathlib import Path

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter

from draw_spell_art import circle_texture, fbm, mix, noise, sat, smooth, v

ROOT = Path(__file__).resolve().parents[1]
CARD, PLATE, GAP, S = (400, 506), (400, 128), 8, 2       # a card is 68:86, like CardWidth:CardHeight
WIDTH, HEIGHT = 4 * CARD[0] + 3 * GAP, CARD[1] + GAP + PLATE[1]

# metal and leather for: no side, blue, amber
SIDES = [((.78, .56, .28), (.135, .088, .072)),
         ((.52, .66, .82), (.055, .130, .210)),
         ((.92, .60, .22), (.235, .118, .045))]


def grid(size):
    w, h = size[0] * S, size[1] * S
    y, x = np.mgrid[0:h, 0:w]
    return (x + .5) / S, (y + .5) / S, w, h


def rounded(x, y, x0, y0, x1, y1, r):
    dx, dy = np.abs(x - (x0 + x1) / 2) - (x1 - x0) / 2 + r, np.abs(y - (y0 + y1) / 2) - (y1 - y0) / 2 + r
    return np.hypot(np.maximum(dx, 0), np.maximum(dy, 0)) + np.minimum(np.maximum(dx, dy), 0) - r


def texture(x, y, scale, seed): return fbm(np.stack([x * scale, y * scale, np.full(x.shape, seed)], -1), 4)


def relief(height, tint, x, y, seed):
    """Light a height map from the upper left like cast metal."""
    gy, gx = np.gradient(gaussian_filter(height, .8 * S))
    n = np.stack([-gx * 1.5, -gy * 1.5, np.ones_like(gx)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    light = np.array([-.50, -.66, .56])
    diffuse, shine = sat(n @ light), sat(n @ (light + v(0, 0, 1)) / np.linalg.norm(light + v(0, 0, 1))) ** 28
    wear = .78 + .44 * texture(x, y, .05, seed)
    return v(*tint) * ((.24 + .95 * diffuse) * wear)[..., None] + v(1, .93, .78) * (shine * .55)[..., None]


def frame(tint):
    """A slim cast frame. The opening is rounder than the rim, so the corners thicken smoothly by themselves."""
    x, y, w, h = grid(CARD)
    W, H = CARD
    outer = rounded(x, y, 1, 1, W - 1, H - 1, 30)
    inner = rounded(x, y, 17, 17, W - 17, H - 17, 34)
    d = np.minimum(-outer, inner)
    rail = smooth(0, 5, d) * 8                          # a rounded bar with a bright bead along the opening
    bead = np.exp(-((inner - 4.2) / 1.7) ** 2) * 3.2
    groove = np.exp(-((inner - 8.6) / 1.1) ** 2) * 3.0
    height = rail + bead - groove + 1.0 * texture(x, y, .10, 3)
    picture = relief(height, tint, x, y, 1)
    dark = smooth(2.0, .3, d)                           # ink contour on both edges
    picture = picture * (1 - .8 * dark)[..., None]
    alpha = smooth(-.5, .5, d)
    inside = np.where(inner < 0, .58 * smooth(-13, -.5, inner) ** 1.4, 0)      # the frame casts a shadow on the picture
    picture = np.where((alpha > .01)[..., None], picture, 0)
    alpha = np.maximum(alpha, inside * (outer < 0))
    return np.concatenate([sat(picture), alpha[..., None]], -1)


def plate(tint, leather):
    x, y, w, h = grid(PLATE)
    W, H = PLATE
    hide = v(*leather) * (.80 + .50 * texture(x, y, .035, 7) + .14 * texture(x, y, .5, 9))[..., None]
    hide = hide * (1.30 - .55 * y / H)[..., None]
    lip = np.abs(y - 6)
    metal = relief(6 * smooth(6, 0, lip), tint, x, y, 5)
    picture = mix(hide, metal, smooth(5.6, 4.4, lip)[..., None])
    picture = picture * (1 - .6 * smooth(4.5, 0, np.abs(y - 12.5)))[..., None]
    alpha = smooth(.2, 1.4, y)
    return np.concatenate([sat(picture), alpha[..., None]], -1)


def back(tint, leather):
    x, y, w, h = grid(CARD)
    W, H = CARD
    outer = rounded(x, y, 1, 1, W - 1, H - 1, 30)
    hide = v(*leather) * (.72 + .55 * texture(x, y, .03, 17) + .16 * texture(x, y, .45, 19))[..., None]
    u, t = (x - W / 2) / 330 + .5, (y - H / 2) / 330 + .5
    ring = circle_texture(6, 4)
    n = ring.shape[0]
    mark = ring[np.clip(t * n, 0, n - 1).astype(int), np.clip(u * n, 0, n - 1).astype(int)] * (np.abs(u - .5) < .5) * (np.abs(t - .5) < .5)
    hide = hide + v(*tint) * (gaussian_filter(mark, 1.2) * .055)[..., None]     # kept faint: text goes on top
    hide = hide * (1 - .35 * smooth(150, 300, np.hypot(x - W / 2, (y - H / 2) * .8)))[..., None]
    trim = np.abs(rounded(x, y, 30, 30, W - 30, H - 30, 12))
    hide = mix(hide, v(*tint) * .62, (smooth(1.6, .6, trim) * .75)[..., None])
    return np.concatenate([sat(hide), smooth(.5, -.5, outer)[..., None]], -1)


def shrink(image):
    a = image[..., 3:]
    pre = np.concatenate([image[..., :3] * a, a], -1)
    h, w = pre.shape[0] // S, pre.shape[1] // S
    pre = pre.reshape(h, S, w, S, 4).mean((1, 3))
    alpha = pre[..., 3:]
    colour = np.where(alpha > 1e-3, pre[..., :3] / np.maximum(1e-3, alpha), 0)
    return (np.concatenate([sat(colour), alpha], -1) * 255 + .5).astype(np.uint8)


def main():
    sheet = np.zeros((HEIGHT, WIDTH, 4), np.uint8)
    step = CARD[0] + GAP
    for i, (tint, leather) in enumerate(SIDES):
        sheet[:CARD[1], i * step:i * step + CARD[0]] = shrink(frame(tint))
        sheet[CARD[1] + GAP:, i * step:i * step + CARD[0]] = shrink(plate(tint, leather))
    sheet[:CARD[1], 3 * step:] = shrink(back(*SIDES[0]))
    Image.fromarray(sheet).save(ROOT / 'Assets/SpellDuel/Resources/OrderCardFrame.png', optimize=True)
    print(sheet.shape[1], 'x', sheet.shape[0])


if __name__ == '__main__':
    main()
