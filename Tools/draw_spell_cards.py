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
          'Увеличить', 'Уменьшить', 'Утяжелить', 'Облегчить', 'Закрутить', 'Пауза',
         'Притянуть', 'Заморозить', 'Связать', 'Волна', 'Якорь', 'Отражение', 'Оттолкнуть', 'Функция']
columns = 7
result = Image.new("RGB", (width * columns, height * 3), (222,191,139))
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
    if n == 0:
        d.rectangle((63,76,129,142),outline=ink,width=5)
    elif n == 1:
        d.ellipse((63,76,129,142),outline=ink,width=5)
    elif n == 2:
        arrow(d,(55,109),(137,109))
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
    elif n == 9:
        points = [(96+34*cos(a/36*tau),109+34*sin(a/36*tau)) for a in range(5,35)]
        line(d,points)
        arrow(d,points[-4],points[-1])
    elif n == 10:
        d.rectangle((75,76,86,142),fill=ink)
        d.rectangle((106,76,117,142),fill=ink)
    elif n == 11:
        d.ellipse((87,100,105,118),outline=ink,width=4)
        for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]:
            arrow(d,(96+dx*44,109+dy*44),(96+dx*17,109+dy*17))
    elif n == 12:
        for i in range(6):
            a=i*tau/6
            b=(96+37*cos(a),109+37*sin(a))
            line(d,[(96,109),b])
        d.ellipse((89,102,103,116),outline=ink,width=3)
    elif n == 13:
        d.ellipse((53,89,101,129),outline=ink,width=5)
        d.ellipse((91,89,139,129),outline=ink,width=5)
    elif n == 14:
        for r in (12,24,36):
            d.ellipse((96-r,109-r,96+r,109+r),outline=ink,width=3)
    elif n == 15:
        d.ellipse((88,76,104,92),outline=ink,width=3)
        line(d,[(96,92),(96,140)])
        line(d,[(74,106),(118,106)])
        line(d,[(62,120),(68,135),(96,140),(124,135),(130,120)])
    elif n == 18:
        d.text((96,109),"ƒ",font=ImageFont.truetype(str(folder / "Georgia Bold.ttf"),66),anchor="mm",fill=ink)
    elif n == 17:
        d.ellipse((88,101,104,117),outline=ink,width=4)
        for dx,dy in [(1,0),(-1,0),(0,1),(0,-1)]:
            arrow(d,(96+dx*18,109+dy*18),(96+dx*44,109+dy*44))
    else:
        line(d,[(96,73),(96,145)])
        arrow(d,(55,123),(89,109))
        arrow(d,(89,109),(55,91))
    title_font = font
    for size in range(26, 17, -1):
        title_font = ImageFont.truetype(str(folder / 'Georgia Bold.ttf'), size)
        if d.textlength(title, font=title_font) <= 162:
            break
    d.text((width/2, 201), title, font=title_font, anchor='mm', fill=ink)
    diamond(d,96,229,5)
    result.paste(card, (n%columns*width, n//columns*height))
result.save(root / 'Assets/SpellDuel/Resources/SpellCardFaces.png', optimize=True)
