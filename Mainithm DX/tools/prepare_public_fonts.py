"""Generate OFL substitutes for the three legacy SC font slots. No font installation."""
import io
from pathlib import Path
from fontTools.ttLib import TTFont

FONTS = Path(__file__).resolve().parents[1] / "fonts"
FACES = [
    ("MaiMaru", "Mainithm Mai Maru DB SC", "Mainithm-Round.ttf"),
    ("MaiNewRodin", "Mainithm Mai NewRodin EB SC", "Mainithm-Round-Bold.ttf"),
    ("ChuKaku", "Mainithm Chu Kaku DB SC", "Mainithm-Round-Bold.ttf"),
]


def prepare(slot, family, source):
    dest = FONTS / f"Mainithm-{slot}-SC.ttf"
    if dest.exists():
        print(f"Keeping {dest.name}")
        return
    with TTFont(FONTS / source, recalcTimestamp=False) as font:
        names = font["name"]
        if names.getDebugName(1) != "Mainithm Round":
            raise ValueError(f"Expected Mainithm Round in {source}")
        # The skin format addresses these exact family names in the regular style.
        ps = "MainithmDX-" + slot + "-Round"
        labels = {1: family, 2: "Regular", 3: ps + " 2.0", 4: family, 6: ps,
                  10: "OFL substitute derived from Mainithm Round 2.0 for Mainithm DX."}
        for tag in (*labels, 16, 17, 18, 21, 22, 25):
            names.removeNames(nameID=tag)
        for tag, value in labels.items():
            names.setName(value, tag, 3, 1, 0x409)
            names.setName(value, tag, 1, 0, 0)
        font["OS/2"].fsSelection = (font["OS/2"].fsSelection & ~0x61) | 0x40
        font["OS/2"].usWeightClass = 400
        font["head"].macStyle &= ~3
        output = io.BytesIO()
        font.save(output)
    with dest.open("xb") as stream:
        stream.write(output.getvalue())
    print(f"{dest.name} from {source}")


if __name__ == "__main__":
    for face in FACES:
        prepare(*face)
