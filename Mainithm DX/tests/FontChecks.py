"""Verify generated SC faces, their source glyphs and Windows rendering.

Run with Python 3 + fontTools. No font is installed or written to the registry.
On Windows the test uses GDI's private in-memory font handle for each face.
"""

import argparse
import ctypes as ct
from ctypes import wintypes as win
import os
from pathlib import Path
import sys

from fontTools.ttLib import TTFont


ROOT = Path(__file__).resolve().parents[1]
FACES = (
    ("maimai-MaruDB.ttf", "MaiMaru", "Mainithm Mai Maru DB SC"),
    ("maimai-NewRodinEB.ttf", "MaiNewRodin", "Mainithm Mai NewRodin EB SC"),
    ("CHUNITHM-KakuDB.ttf", "ChuKaku", "Mainithm Chu Kaku DB SC"),
)
CJK = set(range(0x4E00, 0xA000))
SAMPLE = "舞萌中二联机店内招募确认取消已准备等待房主开始收到拼机邀请乐曲信息选择难度同步设置返回简体测试sølips"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def gb2312(lo, hi):
    text = b"".join(bytes((a, b)) for a in range(lo, hi + 1) for b in range(0xA1, 0xFF))
    return set(map(ord, text.decode("gb2312", errors="ignore")))


FIRST = gb2312(0xB0, 0xD7)
SECOND = gb2312(0xD8, 0xF7)
require((len(FIRST), len(SECOND)) == (3755, 3008), "Incorrect GB 2312 reference set")


def check_source(source, face, mapping):
    """Compare outline geometry, advances and bearings without matching glyph IDs."""
    old_map = source.getBestCmap()
    require(source["head"].unitsPerEm == face["head"].unitsPerEm, "Font em changed")
    old_glyf, new_glyf = source["glyf"], face["glyf"]
    for cp, old_name in old_map.items():
        new_name = mapping[cp]
        require(source["hmtx"][old_name] == face["hmtx"][new_name],
                f"Source metrics changed at U+{cp:04X}")
        old = old_glyf[old_name].getCoordinates(old_glyf)
        new = new_glyf[new_name].getCoordinates(new_glyf)
        require(old == new, f"Source outline changed at U+{cp:04X}")
    print(f"PASS source contours and metrics preserved for {len(old_map)} code points")


def check_gdi(path, family, face, mapping):
    gdi = ct.WinDLL("gdi32", use_last_error=True)

    def bind(name, restype, *args):
        f = getattr(gdi, name)
        f.argtypes, f.restype = args, restype
        return f

    add = bind("AddFontMemResourceEx", win.HANDLE, win.LPVOID, win.DWORD,
               win.LPVOID, ct.POINTER(win.DWORD))
    remove = bind("RemoveFontMemResourceEx", win.BOOL, win.HANDLE)
    make_dc = bind("CreateCompatibleDC", win.HDC, win.HDC)
    del_dc = bind("DeleteDC", win.BOOL, win.HDC)
    make_font = bind("CreateFontW", win.HANDLE, *([win.INT] * 5 + [win.DWORD] * 8 + [win.LPCWSTR]))
    delete = bind("DeleteObject", win.BOOL, win.HANDLE)
    select = bind("SelectObject", win.HANDLE, win.HDC, win.HANDLE)
    read_name = bind("GetTextFaceW", win.INT, win.HDC, win.INT, win.LPWSTR)
    indices = bind("GetGlyphIndicesW", win.DWORD, win.HDC, win.LPCWSTR, win.INT,
                   ct.POINTER(win.WORD), win.DWORD)
    outline = bind("GetGlyphOutlineW", win.DWORD, win.HDC, win.UINT, win.UINT,
                   win.LPVOID, win.DWORD, win.LPVOID, win.LPVOID)
    count = win.DWORD()
    data = path.read_bytes()
    resource = add(data, len(data), None, ct.byref(count))
    require(resource, "GDI rejected font data")
    dc = font = previous = None
    try:
        dc = make_dc(None)
        require(dc, "CreateCompatibleDC failed")
        font = make_font(-42, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4, 0, family)
        require(font, "CreateFontW failed")
        previous = select(dc, font)
        require(previous, "Could not select face")
        buf = ct.create_unicode_buffer(128)
        require(read_name(dc, len(buf), buf) and buf.value == family,
                f"Unexpected GDI substitution: {buf.value!r}")
        # Direct GDI lookups have one WORD per UTF-16 unit. Check BMP mappings
        # here and supplementary glyphs using fontTools in the structural pass.
        cps = sorted(k for k in mapping if k <= 0xFFFF)
        for offset in range(0, len(cps), 1024):
            points = cps[offset:offset + 1024]
            n = len(points)
            ids = (win.WORD * n)()
            require(indices(dc, "".join(map(chr, points)), n, ids, 1) == n,
                    "GetGlyphIndicesW failed")
            for cp, index in zip(points, ids):
                require(index == face.getGlyphID(mapping[cp]) and index not in (0, 0xFFFF),
                        f"Unexpected Windows glyph at U+{cp:04X}")
        # GGO_GRAY8_BITMAP, MAT2 identity in 16.16 fixed point.
        transform = (ct.c_int32 * 4)(65536, 0, 0, 65536)
        metrics = ct.create_string_buffer(32)
        pixels = ct.create_string_buffer(32768)
        raster = CJK.intersection(mapping) | set(map(ord, SAMPLE))
        for cp in sorted(raster):
            n = outline(dc, cp, 6, metrics, len(pixels), pixels, transform)
            require(0 < n <= len(pixels) and any(pixels.raw[:n]),
                    f"GDI rasterizer failed for U+{cp:04X}")
        print(f"PASS GDI private load, {len(cps)} BMP glyph indices and {len(raster)} raster samples")
    finally:
        if previous:
            select(dc, previous)
        if font:
            delete(font)
        if dc:
            del_dc(dc)
        require(remove(resource), "Private font cleanup failed")


def check(old_file, new_file, family):
    print(f"Checking {new_file.name}", flush=True)
    with TTFont(old_file, checkChecksums=2) as old, TTFont(new_file, checkChecksums=2) as face:
        mapping = face.getBestCmap()
        old_map = old.getBestCmap()
        require(face["name"].getDebugName(1) == family, "Family name mismatch")
        missing = (FIRST | SECOND | set(old_map) | set(map(ord, SAMPLE))) - mapping.keys()
        require(not missing, f"{len(missing)} code points missing: {sorted(missing)[:12]}")
        check_source(old, face, mapping)
        glyf = face["glyf"]
        chinese = CJK.intersection(mapping)
        for cp in chinese:
            name = mapping[cp]
            glyph = glyf[name]
            require(name != ".notdef" and glyph.numberOfContours != 0 and
                    glyph.xMax > glyph.xMin and glyph.yMax > glyph.yMin and face["hmtx"][name][0] > 0,
                    f"Missing outline or invalid bounds at U+{cp:04X}")
        print(f"PASS GB 2312 level 1: {len(FIRST)}/3755, level 2: {len(SECOND)}/3008")
        print(f"CJK U+4E00..9FFF: {len(chinese)}/{len(CJK)}, "
              f"added {len(chinese - old_map.keys())} Chinese, {len(mapping)} total code points")
        catalog = ROOT / "songs.tsv"
        if catalog.exists():
            titles = [row.split("\t")[0] for row in catalog.read_text(encoding="utf-8-sig").splitlines()]
            uncovered = {ord(ch) for title in titles for ch in title} - mapping.keys()
            print(f"Song title character coverage, {len(titles)} rows: "
                  f"{len(uncovered)} missing", *(f"U+{x:04X}" for x in sorted(uncovered)))
        if os.name == "nt":
            check_gdi(new_file, family, face, mapping)
        else:
            print("SKIP GDI verification requires Windows")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--originals", type=Path, default=ROOT.parents[1] / "Mainithm-Fonts")
    parser.add_argument("--fonts", type=Path, default=ROOT / "fonts")
    parser.add_argument("--face", choices=[item[1] for item in FACES])
    args = parser.parse_args()
    for original, stem, name in FACES:
        if not args.face or stem == args.face:
            check(args.originals / original, args.fonts / ("Mainithm-" + stem + "-SC.ttf"), name)
