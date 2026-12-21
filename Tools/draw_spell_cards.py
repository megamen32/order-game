"""Generate the original parchment face atlas used by Order's tabletop cards."""
from pathlib import Path
from random import Random
from math import cos, sin, tau
from PIL import Image, ImageDraw, ImageFont

root = Path(__file__).resolve().parents[1]
folder = Path('/System/Library/Fonts/Supplemental')
font = ImageFont.truetype(str(folder / 'Georgia Bold.ttf'), 26)
corner = ImageFont.truetype(str(folder / 'Georgia.ttf'), 15)
ink, brass = (62, 39, 27), (136, 88, 52)
width, height = 192, 256
names = ['Куб', 'Шар', 'Толкнуть', 'Разделить', 'Сжать',
         'Увеличить', 'Уменьшить', 'Утяжелить', 'Облегчить', 'Закрутить']
result = Image.new("RGB", (width * 5, height * 2))
random = Random(21)

def line(draw, pts, weight=4):
    draw.line(pts, fill=ink, width=weight, joint='curve')

def arrow(draw, a, b):
    line(draw, [a, b])
    angle = __import__('math').atan2(b[1] - a[1], b[0] - a[0])
    for phi in [-.63, .63]:
        line(draw, [b, (b[0] - 15*cos(angle + phi), b[1] - 15*sin(angle + phi))])

def diamond(draw, x, y, radius):
    line(draw, [(x, y-radius), (x+radius, y), (x, y+radius), (x-radius, y), (x, y-radius)], 3)

for n, title in enumerate(names):
    card = Image.new('RGB', (width,height))
    card.putdata([tuple(int(v * (.86 + .15 * min(x, width-x, y, height-y, 25) / 25) +
                                (r := random.randrange(-7, 8))) for v in (222,191,139))
                  for y in range(height) for x in range(width)])
    d = ImageDraw.Draw(card)
    d.rounded_rectangle((7, 7, width-8, height-8), radius=11, outline=ink, width=3)
    d.rounded_rectangle((13, 13, width-14, height-14), radius=8, outline=brass, width=2)
    d.text((24, 21), f'{n+1:02}', font=corner, fill=ink)
    d.line([(26, 176), (166, 176)], fill=brass, width=2)
    d.ellipse((41, 52, 151, 164), outline=brass, width=2)
    if n == 0:
        line(d, [(67,91),(96,76),(126,91),(126,127),(96,143),(67,127),(67,91),(96,108),(126,91)])
        line(d, [(96,108),(96,143)])
    elif n == 1:
        d.ellipse((64,77,128,141),outline=ink,width=4)
        d.ellipse((79,89,108,129),outline=brass,width=2)
        d.arc((64,92,128,124),0,180,fill=ink,width=2)
    elif n == 2:
        arrow(d,(65,109),(136,109)); line(d,[(63,92),(93,92)],2); line(d,[(61,127),(89,127)],2)
    elif n == 3:
        line(d,[(90,77),(65,109),(89,138),(90,77)])
        line(d,[(102,77),(128,109),(103,138),(102,77)])
    elif n == 4:
        arrow(d,(64,110),(89,110)); arrow(d,(128,110),(103,110))
        line(d,[(96,86),(96,132)],2)
    elif n in (5,6):
        diamond(d,96,109,29 if n==5 else 16)
        for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]:
            p=(96+dx*18,109+dy*18); q=(96+dx*44,109+dy*44)
            arrow(d,p,q) if n==5 else arrow(d,q,p)
    elif n in (7,8):
        if n==7: arrow(d,(96,76),(96,132))
        else: arrow(d,(96,132),(96,76))
        line(d,[(73,138),(119,138)],3)
    else:
        points = [(96+34*cos(a/36*tau),109+34*sin(a/36*tau)) for a in range(5,35)]
        line(d,points)
        arrow(d,points[-4],points[-1])
    d.text((width/2, 201), title, font=font, anchor='mm', fill=ink)
    diamond(d,96,229,5)
    result.paste(card, (n%5*width, n//5*height))
result.save(root / 'Assets/SpellDuel/Resources/SpellCardFaces.png', optimize=True)
