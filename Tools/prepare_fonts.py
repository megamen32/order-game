"""Prepares the interface fonts from the original Google Fonts files (SIL Open Font License).

    python -I Tools/prepare_fonts.py <folder with the originals>

Originals: RuslanDisplay-Regular.ttf, AlegreyaSC-ExtraBold.ttf, AlegreyaSans-Medium.ttf, AlegreyaSans-ExtraBold.ttf.
Letters are not redrawn. The script only evens out the size and the line height, makes the full-height
figures the usual ones and gives the changed fonts their own names, as the licence asks.
"""
import sys
from pathlib import Path

from fontTools.ttLib import TTFont

FONTS = Path(__file__).resolve().parents[1] / "Assets/SpellDuel/Resources/Fonts"
# original, result, new name, size factor, figures
JOBS = (
    ("RuslanDisplay-Regular.ttf", "OrderLogo.ttf", "Order Logo", 1.42, None),
    ("AlegreyaSC-ExtraBold.ttf", "OrderTitle.ttf", "Order Title", 1.13, ".lf"),
    ("AlegreyaSans-Medium.ttf", "OrderText.ttf", "Order Text", 1.12, ".tf"),
    ("AlegreyaSans-ExtraBold.ttf", "OrderTextBold.ttf", "Order Text Bold", 1.10, ".tf"),
)
FIGURES = "zero one two three four five six seven eight nine".split()
ASCENT, DESCENT, GAP = .915, -.215, .03


def prepare(source, result, name, factor, figures):
    font = TTFont(source)
    em = round(font["head"].unitsPerEm / factor)
    font["head"].unitsPerEm = em
    glyphs = set(font.getGlyphOrder())
    if figures:
        for table in font["cmap"].tables:
            if table.isUnicode():
                for figure, word in enumerate(FIGURES):
                    if word + figures not in glyphs:
                        raise SystemExit(f"{source}: no figure {word + figures}")
                    table.cmap[ord("0") + figure] = word + figures
    lines, system = font["hhea"], font["OS/2"]
    lines.ascent = system.sTypoAscender = round(ASCENT * em)
    lines.descent = system.sTypoDescender = round(DESCENT * em)
    lines.lineGap = system.sTypoLineGap = round(GAP * em)
    system.usWinAscent, system.usWinDescent = lines.ascent, -lines.descent
    for record in list(font["name"].names):
        if record.nameID in (1, 4, 16, 18):
            record.string = name
        elif record.nameID == 3:
            record.string = f"{name}; changed for the game Order"
        elif record.nameID == 6:
            record.string = name.replace(" ", "")
        elif record.nameID in (2, 17):
            record.string = "Regular"
    font.save(FONTS / result)
    print(f"{result}: em {em}, {(FONTS / result).stat().st_size} bytes")


if __name__ == "__main__":
    folder = Path(sys.argv[1])
    for original, *job in JOBS:
        prepare(folder / original, *job)
