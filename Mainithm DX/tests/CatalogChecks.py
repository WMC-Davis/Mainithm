"""Regression checks for the offline SDEZ/MATE catalog updater. No game files needed."""

from concurrent.futures import ThreadPoolExecutor
from dataclasses import replace
from pathlib import Path
import struct
import sys
from tempfile import TemporaryDirectory
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT/'tools'))
import catalog as cat


class CatalogChecks(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.mai = cat.Track(11379, "sølips", "rintaro soma", True, True, 1379,
                             self.root, Path("m.ma2"), True)
        self.chu = replace(self.mai, number=2477, mai=False, cue=2477)

    def make_chu(self, pack, number, special=False, disabled=False, chart=True):
        base = self.root/pack/'music'/f'music{number:06d}'
        base.mkdir(parents=True)
        (base/'Music.xml').write_text(
            f"<Music><name><id>{number}</id><str>sølips</str></name>"
            f"<disableFlag>{int(disabled)}</disableFlag><exType>{2 if special else 0}</exType>"
            "<artistName><str>rintaro soma</str></artistName>"
            "<cueFileName><id>2477</id></cueFileName>"
            "<fumens><MusicFumenData><enable>true</enable><file><path>master.c2s</path>"
            "</file></MusicFumenData></fumens></Music>", encoding='utf-8')
        if chart:
            (base/'master.c2s').touch()

    def scan(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            return cat.group(cat.scan(cat.packs(self.root), False, pool))

    def test_variants(self):
        self.make_chu("A000", 2477)
        self.make_chu("A000", 8314, special=True)
        ms, c = cat.match([self.mai], self.scan()["sølips"])
        self.assertEqual(cat.tsv({"sølips": (ms, c)}), "sølips\t11379\t2477\n")

    def test_later_disables_win_and_missing_charts_are_not_playable(self):
        self.make_chu("A000", 2477)
        self.make_chu("A010", 2477, disabled=True)
        self.make_chu("A020", 8314, special=True)
        self.make_chu("A030", 33, chart=False)
        self.assertFalse(self.scan())

    def test_same_name_different_artist_and_ambiguous_ids(self):
        other = replace(self.chu, number=1234, artist="Another author")
        self.assertIsNone(cat.match([self.mai], [other]))
        self.assertEqual(cat.match([self.mai], [other, self.chu]), ([self.mai], self.chu))
        self.assertIsNone(cat.match([self.mai], [self.chu, replace(self.chu, number=5)]))
        self.assertNotEqual(cat.key("GO!!!"), cat.key("GO"))
        self.assertNotEqual(cat.key("Tachy∅n"), cat.key("TACHYON"))

    def test_dual_charts_and_duplicate_id_guard(self):
        std = replace(self.mai, number=1379)
        pair = cat.match([self.mai, std], [self.chu])
        self.assertEqual(cat.tsv({"entry": pair}), "sølips\t1379,11379\t2477\n")
        with self.assertRaises(ValueError):
            cat.tsv({"entry": pair, "other": pair})
        with self.assertRaises(ValueError):
            cat.tsv({})

    def test_awb_sanity(self):
        acb = self.root/'music001379.acb'
        awb = self.root/'music001379.awb'
        acb.touch()
        index = ({p.name:p for p in (acb, awb)}, {})
        self.assertIn("AWB", cat.sound(self.mai, index)[0])
        head = struct.pack('<4sBBBBIHHHII', b'AFS2', 2, 4, 2, 0, 1, 32, 0, 0, 26, 56)
        stream = struct.pack('>4sI4sIIHH', b'HCA\0', 0, b'fmt\0', 48000, 47, 128, 0)
        awb.write_bytes(head.ljust(32, b'\0')+stream)
        self.assertEqual(cat.sound(self.mai, index), ('', 1.0))
        awb.write_bytes(head)
        self.assertIn("声明", cat.sound(self.mai, index)[0])


if __name__ == "__main__":
    unittest.main()

