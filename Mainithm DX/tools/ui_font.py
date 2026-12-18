"""Build the private desktop and web families from an upstream font directory."""
import hashlib
import sys
from pathlib import Path

from fontTools import subset
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont
from fontTools.ttLib.scaleUpem import scale_upem
from fontTools.varLib.instancer import instantiateVariableFont

ROOT = Path(__file__).resolve().parents[1]
SOURCES = {
    "ResourceHanRoundedSC-Regular.ttf": "f9f73ef18b8c84ff8261b37790c95216153e950b1869460c16d73b0b20de3a8c",
    "ResourceHanRoundedSC-Bold.ttf": "085a738ec5b4020607867b1dc9a65fd32b0465a74ac2a849ed4c579169e8bd28",
    "Inter.ttf": "29160a80ff49ddcab2c97711247e08b1fab27a484a329ce8b813d820dc559031",
}


def characters(patterns):
    return {ord(c) for pattern in patterns for path in sorted(ROOT.glob(pattern))
            for c in path.read_text("utf-8-sig") if ord(c) >= 32}


def subset_font(font, chars):
    options = subset.Options()
    options.name_IDs += [13, 14]
    options.layout_features = []
    options.drop_tables += ["BASE", "GSUB", "GPOS", "GDEF", "vhea", "vmtx", "VORG"]
    sub = subset.Subsetter(options=options)
    sub.populate(unicodes=chars)
    sub.subset(font)


def set_latin(font, path, weight):
    latin = TTFont(path, recalcTimestamp=False)
    subset_font(latin, range(32, 127))
    instantiateVariableFont(latin, {"wght": weight, "opsz": 14}, inplace=True)
    scale_upem(latin, font["head"].unitsPerEm)
    source, dest = latin.getBestCmap(), font.getBestCmap()
    shapes = latin.getGlyphSet()
    # Keep numeric columns steady across codes, timers and live counters.
    digit_width = max(latin["hmtx"][source[n]][0] for n in range(48, 58))
    for n in range(32, 127):
        src, dst = source[n], dest[n]
        draw = DecomposingRecordingPen(shapes)
        shapes[src].draw(draw)
        pen = TTGlyphPen(None)
        draw.replay(pen)
        glyph = pen.glyph()
        width, bearing = latin["hmtx"][src]
        if 48 <= n <= 57:
            offset = round((digit_width - width) / 2)
            glyph.coordinates.translate((offset, 0))
            width, bearing = digit_width, bearing + offset
        font["glyf"][dst] = glyph
        font["hmtx"][dst] = (width, bearing)


def name_family(font, style):
    table = font["name"]
    notice = table.getDebugName(0) + " Copyright 2020 The Inter Project Authors (https://github.com/rsms/inter)"
    for i in (*range(7), 16, 17, 18, 21, 22, 25):
        table.removeNames(nameID=i)
    for i, value in enumerate([notice, "Mainithm Round", style, "Mainithm Round 2.0 " + style,
                               "Mainithm Round " + style, "Version 2.000", "MainithmRound-" + style]):
        table.setName(value, i, 3, 1, 0x409)
        table.setName(value, i, 1, 0, 0)
    bold = style == "Bold"
    os2 = font["OS/2"]
    os2.usWeightClass = 700 if bold else 400
    os2.fsSelection = (os2.fsSelection & ~0x61) | (0x20 if bold else 0x40)
    font["head"].macStyle = (font["head"].macStyle & ~3) | int(bold)
    font["head"].fontRevision = 2.0
    font["hhea"].ascent = os2.sTypoAscender = os2.usWinAscent = 940
    font["hhea"].descent = os2.sTypoDescender = -180
    os2.usWinDescent = 180
    font["hhea"].lineGap = os2.sTypoLineGap = 0


def build(folder):
    for file, digest in SOURCES.items():
        if hashlib.sha256((folder / file).read_bytes()).hexdigest() != digest:
            raise ValueError("Unexpected font revision: " + file)
    web = set(range(32, 256)) | characters(["web/*.html", "launcher/*.cs"])
    desktop = web | characters(["editor/*.cs", "skins/*.cs", "songs.tsv", "aliases.builtin.tsv"])
    for encoding in ("gb2312", "euc_jp"):
        for lead in range(161, 255):
            for trail in range(161, 255):
                desktop.update(map(ord, bytes((lead, trail)).decode(encoding, "ignore")))
    for style, weight in [("Regular", 440), ("Bold", 660)]:
        font = TTFont(folder / ("ResourceHanRoundedSC-" + style + ".ttf"), recalcTimestamp=False)
        subset_font(font, desktop)
        set_latin(font, folder / "Inter.ttf", weight)
        name_family(font, style)
        required = characters(["web/*.html", "launcher/*.cs", "editor/*.cs", "skins/*.cs"])
        for n in sorted(required - font.getBestCmap().keys()):
            if 0x3400 <= n <= 0x9fff:
                raise ValueError(f"Missing UI glyph U+{n:04X}")
        out = ROOT / "fonts" / ("Mainithm-Round" + ("-Bold" if style == "Bold" else ""))
        font.save(out.with_suffix(".ttf"))
        print(out.name, len(font.getBestCmap()), "desktop characters")
        subset_font(font, web)
        font.flavor = "woff2"
        font.save(out.with_suffix(".woff2"))
        print(out.name, len(font.getBestCmap()), "web characters")


if __name__ == "__main__":
    build(Path(sys.argv[1]))
