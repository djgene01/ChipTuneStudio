"""MIDI export plumbing: song.export("x.mid") queues a "mid" export for the studio; the CLI converts both ways."""
import json
import os
import tempfile
import unittest

from chiptune import Song, studio
from helpers import API_MD, cli, find_cli, quiet, read_result, session


def small_song(name="Mini"):
    s = Song("studio", name=name)
    s.lead.seq("C5:4 E5:4 G5:8")
    s.drums(kick="x...x...x...x...", hat="..x...x...x...x.")
    return s


class MidiExportPlumbing(unittest.TestCase):
    def test_export_mid_is_queued(self):
        with session() as d, quiet():
            s = small_song()
            s.load()
            s.export("out/mini.mid")
            s.export("mini.midi")
            studio.export("named", song=s, format="mid")
            studio.export("loaded.mid")
            r = read_result(d)
            self.assertEqual([(e["path"], e["format"]) for e in r["exports"]],
                             [("out/mini.mid", "mid"), ("mini.midi", "mid"), ("named.mid", "mid"), ("loaded.mid", "mid")])
            self.assertEqual(r["exports"][0]["song"], s.to_dict())
            self.assertIsNone(r["exports"][3]["song"])

    def test_bad_formats_still_fail(self):
        with session(), quiet():
            s = small_song()
            for bad in (dict(path="x.ogg"), dict(path="x.mid", format="wav"), dict(path="x.wav", format="mid"), dict(path="x.kar")):
                with self.assertRaises(ValueError, msg=str(bad)):
                    s.export(**bad)
            with self.assertRaises(ValueError) as cm:
                s.export("x.ogg")
            self.assertIn(".mid", str(cm.exception))

    def test_api_md_documents_midi(self):
        with open(API_MD, encoding="utf-8") as f:
            text = f.read()
        self.assertIn('song.export("my_song.mid")', text)
        self.assertIn("import_midi", text)


@unittest.skipUnless(find_cli(), "chiptune-cli is not built")
class MidiCli(unittest.TestCase):
    def test_round_trip_through_the_cli(self):
        with tempfile.TemporaryDirectory() as d:
            s = small_song("Round Trip")
            project, mid, back = (os.path.join(d, n) for n in ("a.chiptune.json", "a.mid", "b.chiptune.json"))
            s.save(project)
            code, out, err = cli("midi", "--export", project, mid)
            self.assertEqual(code, 0, err)
            self.assertIn("drum hits", out)
            with open(mid, "rb") as f:
                self.assertEqual(f.read(4), b"MThd")
            code, out, err = cli("midi", mid, back, "--console", "studio", "--kit", "909")
            self.assertEqual(code, 0, err)
            self.assertIn("Imported", out)
            with open(back, encoding="utf-8") as f:
                song = json.load(f)
            lead = next(c for c in song["channels"] if c["name"] == "Lead")
            self.assertEqual([(n["step"], n["length"], n["pitch"]) for n in lead["notes"]], [(0, 4, 72), (4, 4, 76), (8, 8, 79)])
            names = {i["id"]: i["name"] for i in song["instruments"]}
            drums = {names[n["instrument"]] for c in song["channels"] for n in c["notes"] if n.get("instrument")}
            self.assertEqual(drums, {"909 Kick", "909 Hat"})
            self.assertEqual(song["bpm"], s.bpm)


if __name__ == "__main__":
    unittest.main()
