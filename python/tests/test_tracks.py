"""Added tracks, per-track voices and the General MIDI percussion set of the studio console."""
import unittest

import helpers  # noqa: F401  (the test runner puts the package on sys.path)

import chiptune
from chiptune import Song
from chiptune import drums as drums_mod
from chiptune import synth


class AddTrackTests(unittest.TestCase):
    def test_add_track_defaults(self):
        s = Song("studio")
        self.assertEqual(len(s.tracks), 12)
        t = s.add_track()
        self.assertEqual((t.index, t.name, t.polyphony, t.kind, t.is_added), (12, "Track 13", 8, "synth", True))
        self.assertFalse(s.tracks[0].is_added)
        self.assertIs(s.track("Track 13"), t)

    def test_names_are_unique_and_roles_work(self):
        s = Song("studio")
        a = s.add_track("Strings", instrument="Strings", role="strings", polyphony=12)
        b = s.add_track("Strings")
        self.assertEqual((a.name, b.name), ("Strings", "Strings 2"))
        self.assertEqual(a.instrument.name, "Strings")
        self.assertIs(s.track("strings"), a)            # by name / role
        self.assertEqual(a.polyphony, 12)

    def test_json_shape_and_round_trip(self):
        s = Song("studio")
        t = s.add_track("Brass", role="lead", polyphony=4, volume=0.8, pan=-0.5)
        t.note("C4", 4, at=0)
        s.keys.polyphony = 16
        d = s.to_dict()
        self.assertEqual(len(d["channels"]), 13)
        extra = d["channels"][12]
        self.assertEqual((extra["name"], extra["role"], extra["polyphony"], extra["volume"], extra["pan"]), ("Brass", "lead", 4, 0.8, -0.5))
        self.assertEqual(list(extra)[:7], ["name", "instrument", "volume", "pan", "muted", "role", "polyphony"])
        keys = d["channels"][s.keys.index]
        self.assertEqual(keys["polyphony"], 16)
        self.assertNotIn("role", keys)
        self.assertNotIn("polyphony", d["channels"][0])
        back = Song.from_dict(d)
        self.assertEqual(len(back.tracks), 13)
        self.assertEqual((back.tracks[12].polyphony, back.tracks[12].role, back.keys.polyphony), (4, "lead", 16))
        self.assertEqual(back.to_dict(), d)

    def test_plain_song_has_no_new_fields(self):
        d = Song("studio").to_dict()
        self.assertTrue(all("polyphony" not in c and "role" not in c for c in d["channels"]))

    def test_limit_and_classic_consoles(self):
        s = Song("studio")
        while len(s.tracks) < 32:
            s.add_track()
        with self.assertRaisesRegex(ValueError, "at most 32"):
            s.add_track()
        with self.assertRaisesRegex(ValueError, "studio console"):
            Song("nes").add_track("x")
        with self.assertRaisesRegex(ValueError, "studio console"):
            Song("nes").tracks[0].polyphony = 4

    def test_remove_track(self):
        s = Song("studio")
        a = s.add_track("A")
        b = s.add_track("B")
        b.duck("A")
        s.lead.duck("B")
        with self.assertRaisesRegex(ValueError, "cannot be removed"):
            s.remove_track("Lead")
        s.remove_track(a)
        self.assertEqual(len(s.tracks), 13)
        self.assertEqual(b.index, 12)
        self.assertIsNone(b.duck_settings)
        self.assertEqual(s.lead.duck_settings["source"], 12)

    def test_polyphony_values(self):
        s = Song("studio")
        s.pad.polyphony = 32
        self.assertEqual(s.pad.polyphony, 32)
        s.pad.polyphony = 8                         # the usual value stores nothing
        self.assertNotIn("polyphony", s.to_dict()["channels"][s.pad.index])
        for bad in (0, 33, 2.5, True, "8"):
            with self.assertRaises(ValueError):
                s.pad.polyphony = bad

    def test_big_chord_needs_voices(self):
        s = Song("studio")
        notes = ["C2", "E2", "G2", "B2", "D3", "F3", "A3", "C4", "E4", "G4", "B4", "D5"]
        s.pad.chord(notes, 16, at=0)
        self.assertTrue(any("12" in p for p in s.check()))      # 12 notes on an 8-voice track
        s.pad.polyphony = 12
        self.assertEqual(s.check(), [])

    def test_too_many_channels_on_a_classic_console(self):
        d = Song("nes").to_dict()
        d["channels"].append(dict(d["channels"][0]))
        with self.assertRaisesRegex(ValueError, "channels"):
            Song.from_dict(d)


class PercussionTests(unittest.TestCase):
    def test_catalog_matches_the_package(self):
        feats = chiptune.catalog.features()
        self.assertEqual(tuple(feats["drum"]["types"]), synth.DRUM_TYPES)
        self.assertEqual(set(synth.DRUM_NOTES), set(synth.DRUM_TYPES))
        names = set(Song("studio").instrument_names())
        for short, name in drums_mod.PERCUSSION.items():
            self.assertIn(name, names, short)

    def test_gm_set_is_appended(self):
        s = Song("studio")
        self.assertEqual(s.instrument("909 Ride").id, 141)
        gm = [i for i in s.instruments if i.name.startswith("GM ")]
        self.assertGreaterEqual(len(gm), 30)
        self.assertEqual(min(i.id for i in gm), 142)
        self.assertTrue(all(i.is_drum and i.family == "drums" and i.drum is not None for i in gm))
        self.assertEqual(s.instrument("GM Conga Hi").default_note, 63)

    def test_default_kit_is_unchanged(self):
        kit = Song("studio").kit
        expect = {"kick": "Kick", "snare": "Snare", "clap": "Clap", "rim": "Rim", "hat": "Hat", "open_hat": "Open Hat",
                  "crash": "Crash", "ride": "Ride", "shaker": "Shaker", "tom_low": "Tom Low", "tom_mid": "Tom Mid", "tom_hi": "Tom Hi"}
        for piece, name in expect.items():
            self.assertEqual(kit.piece(piece).instrument.name, name, piece)
        for k in ("808", "909"):
            kit2 = Song("studio").kit.use(k)
            self.assertTrue(all(not dp.instrument.name.startswith("GM ") for dp in kit2.pieces.values()))

    def test_short_names_in_drums(self):
        s = Song("studio")
        s.drums(kick="x...x...x...x...", conga="..x...x...x...x.", tambourine="x.x.x.x.x.x.x.x.", triangle="....x.......x...")
        used = set(s.instrument(n.instrument).name for t in s.tracks for n in t.notes)
        self.assertEqual(used, {"Kick", "GM Conga Hi", "GM Tambourine", "GM Triangle Open"})
        conga = [n for t in s.tracks for n in t.notes if s.instrument(n.instrument).name == "GM Conga Hi"]
        self.assertTrue(all(n.pitch == 63 for n in conga))
        self.assertEqual(s.check(), [])

    def test_drum_machine_with_new_type(self):
        s = Song("studio")
        inst = s.drum_machine("My Conga", "conga", tune=3, decay=0.4)
        self.assertEqual((inst.drum["type"], inst.default_note), ("conga", 63))
        with self.assertRaises(ValueError):
            s.drum_machine("Bad", "gong")

    def test_short_names_fail_clearly_elsewhere(self):
        with self.assertRaises(ValueError):
            Song("nes").drums(conga="x...")


if __name__ == "__main__":
    unittest.main()
