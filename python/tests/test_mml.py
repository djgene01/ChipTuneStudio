"""Music Macro Language (MML) reading, writing, exporting, and CLI round-trip tests."""
import os
import tempfile
import unittest

from chiptune import Song
from helpers import cli, find_cli


SAMPLE_MML = """
#title Pixel March
#console nes
#bpm 150
; Classic two-track MML with loop, escape, tie and named instruments
A @"Lead" o5 l8 v14 [c d e f | g4]2 c4.&c8 r4
C @"Triangle Bass" o3 l4 v15 [c g]2 c2
"""


class MmlTests(unittest.TestCase):
    def test_from_mml_and_round_trip(self):
        s = Song.from_mml(SAMPLE_MML)
        self.assertEqual(s.name, "Pixel March")
        self.assertEqual(s.console.id, "nes")
        self.assertEqual(s.bpm, 150)
        self.assertEqual(s.check(), [])
        # Channel A: 2 passes of [c d e f | g4] -> c d e f g4 c d e f, plus c4.&c8 (length 8) = 10 notes
        a_notes = sorted(s.tracks[0].notes, key=lambda n: n.step)
        self.assertEqual(len(a_notes), 10)
        self.assertEqual(a_notes[0].pitch, 72)
        self.assertEqual(a_notes[4].pitch, 79)
        self.assertEqual(a_notes[4].length, 4)
        self.assertEqual(a_notes[9].pitch, 72)
        self.assertEqual(a_notes[9].length, 8)
        # Export -> parse round-trip preserves every note
        text = s.to_mml()
        s2 = Song.from_mml(text)
        self.assertEqual(s2.console.id, s.console.id)
        self.assertEqual(s2.bpm, s.bpm)
        for t1, t2 in zip(s.tracks, s2.tracks):
            n1 = [(n.step, n.pitch, n.length, n.volume) for n in sorted(t1.notes, key=lambda x: (x.step, x.pitch))]
            n2 = [(n.step, n.pitch, n.length, n.volume) for n in sorted(t2.notes, key=lambda x: (x.step, x.pitch))]
            self.assertEqual(n1, n2)

    def test_track_mml_and_chords(self):
        s = Song("studio", name="Chord Test", bpm=120)
        s.tracks[0].mml('@"Piano" o4 v12 (c e g)4 (f a > c <)4')
        self.assertEqual(len(s.tracks[0].notes), 6)
        self.assertEqual(s.check(), [])
        exported = s.to_mml(channel=0)
        self.assertIn("(c e g)4", exported)

    def test_cli_mml_import_and_export(self):
        if find_cli() is None:
            self.skipTest("chiptune-cli not built")
        with tempfile.TemporaryDirectory() as td:
            mml_in = os.path.join(td, "in.mml")
            proj = os.path.join(td, "out.chiptune.json")
            mml_out = os.path.join(td, "out.mml")
            with open(mml_in, "w", encoding="utf-8") as f:
                f.write(SAMPLE_MML)
            rc1, _, err1 = cli("mml", mml_in, proj)
            self.assertEqual(rc1, 0, err1)
            rc2, _, err2 = cli("mml", "--export", proj, mml_out)
            self.assertEqual(rc2, 0, err2)
            with open(mml_out, "r", encoding="utf-8") as f:
                text = f.read()
            self.assertIn("#console nes", text)
            self.assertIn("#bpm 150", text)


if __name__ == "__main__":
    unittest.main()
