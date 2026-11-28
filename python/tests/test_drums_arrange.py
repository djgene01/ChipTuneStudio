import unittest

from chiptune import DRUM_PIECES, DrumKit, Section, Song, consoles, pattern
from helpers import notes_of


def hits(track):
    s = track._song
    return [(n.step, s.instrument(n.instrument).name, n.volume) for n in track.notes]


class StudioKitTests(unittest.TestCase):
    def test_piece_mapping(self):
        s = Song("studio")
        kit = s.kit
        self.assertIsInstance(kit, DrumKit)
        self.assertEqual(set(DRUM_PIECES), set(kit.pieces))
        exp = {"kick": ("Kick", "Drums"), "snare": ("Snare", "Drums"), "clap": ("Clap", "Drums"), "rim": ("Rim", "Drums"),
               "tom_low": ("Tom Low", "Drums"), "tom_mid": ("Tom Mid", "Drums"), "tom_hi": ("Tom Hi", "Drums"),
               "crash": ("Crash", "Drums"), "hat": ("Hat", "Drums 2"), "open_hat": ("Open Hat", "Drums 2"),
               "ride": ("Ride", "Drums 2"), "shaker": ("Shaker", "Perc")}
        for piece, (inst, track) in exp.items():
            p = kit.piece(piece)
            self.assertEqual((p.instrument.name, p.track.name), (inst, track), piece)
            self.assertEqual(p.pitch, p.instrument.default_note)
        # every piece on a track has its own pitch, so a whole kit can share the track
        for tr in ("Drums", "Drums 2"):
            pitches = [p.pitch for p in kit.pieces.values() if p.track.name == tr]
            self.assertEqual(len(pitches), len(set(pitches)))
        self.assertIn("kick", kit.describe())

    def test_grid_writes_notes(self):
        s = Song("studio")
        s.drums(kick="x...x...x...x...", snare="....X.......o...", hat="x.x.x.x.x.x.x.x.")
        d = s["Drums"]
        self.assertEqual(hits(d), [(0, "Kick", 12), (4, "Kick", 12), (4, "Snare", 15), (8, "Kick", 12), (12, "Kick", 12), (12, "Snare", 6)])
        self.assertEqual(len(s["Drums 2"].notes), 8)
        self.assertTrue(all(n.pitch == 66 for n in s["Drums 2"].notes))
        self.assertEqual(s.kit.cursor, 16)
        self.assertEqual(s.check(), [])

    def test_bars_repeat_cursor_grid_volume(self):
        s = Song("studio")
        s.drums(kick="x...", bars=2)                           # tiled over 2 bars
        self.assertEqual([n.step for n in s["Drums"].notes], list(range(0, 32, 4)))
        s.drums(kick="x.......")                               # continues at the kit cursor
        self.assertEqual(s["Drums"].notes[-1].step, 32)
        s.drums(snare="x.", repeat=2, at=64)
        self.assertEqual([n.step for n in s["Drums"].notes if n.pitch == 62], [64, 66])
        t = Song("studio")
        t.drums(kick="x.x.", grid=4, volume=10)                # one char = one beat
        self.assertEqual([(n.step, n.volume) for n in t["Drums"].notes], [(0, 8), (8, 8)])
        u = Song("studio")
        u.drums(kick="x... x... | x... x...", snare="9...")
        self.assertEqual(len([n for n in u["Drums"].notes if n.pitch == 60]), 4)
        self.assertEqual([n.volume for n in u["Drums"].notes if n.pitch == 62], [9, 9, 9, 9])

    def test_aliases_instrument_names_and_errors(self):
        s = Song("studio")
        s.drums(bd="x...", sd="..x.", hh="xxxx", oh="...x", **{"Chip Kick": "x...", "tom": ".x.."})
        names = set(n for _, n, _ in hits(s["Drums"]))
        self.assertEqual(names, {"Kick", "Snare", "Chip Kick", "Tom Mid"})
        self.assertEqual(set(n for _, n, _ in hits(s["Drums 2"])), {"Hat", "Open Hat"})
        with self.assertRaises(ValueError) as cm:
            s.drums(cowbell="x...")
        self.assertIn("kick", str(cm.exception))
        with self.assertRaises(ValueError) as cm:
            s.drums(kick="x.z.")
        self.assertIn("accent", str(cm.exception))
        with self.assertRaises(ValueError):
            s.drums()
        with self.assertRaises(ValueError):
            s.drums(kick="x...", at=1.5)

    def test_hit_roll_and_map(self):
        s = Song("studio")
        s.drums(kick="x...x...x...x...")
        s.kit.hit("crash", at=0)
        self.assertEqual(s.kit.cursor, 16)                     # hit() does not move the grid cursor
        crash = [n for n in s["Drums"].notes if n.pitch == s.kit.piece("crash").pitch]
        self.assertEqual([(n.step, n.volume) for n in crash], [(0, 15)])
        s.kit.roll("snare", length=4, at=12, from_volume=4, to_volume=13)
        self.assertEqual([(n.step, n.volume) for n in s["Drums"].notes if n.pitch == 62], [(12, 4), (13, 7), (14, 10), (15, 13)])
        s.kit.map("zap", instrument="Laser", track="FX", pitch="C6")
        s.kit.map("kick", instrument="FM Kick")
        s.drums(zap="x...", kick="x...", at=32)
        self.assertEqual([(n.step, n.pitch) for n in s["FX"].notes], [(32, 84)])
        self.assertEqual(hits(s["Drums"])[-1][1], "FM Kick")
        with self.assertRaises(ValueError):
            s.kit.map("new piece")


class ConsoleKitTests(unittest.TestCase):
    def test_nes_layout_and_priority_merge(self):
        s = Song("nes")
        kit = s.kit
        self.assertEqual((kit.piece("kick").instrument.name, kit.piece("kick").track.name), ("DPCM Kick", "DPCM"))
        self.assertEqual((kit.piece("snare").instrument.name, kit.piece("snare").track.name), ("DPCM Snare", "DPCM"))
        self.assertEqual((kit.piece("hat").instrument.name, kit.piece("hat").track.name), ("Noise Hat", "Noise"))
        self.assertEqual(kit.piece("clap").instrument.name, "DPCM Snare")       # fallback
        self.assertEqual(kit.piece("tom_low").instrument.name, "DPCM Tom")
        self.assertLess(kit.piece("tom_low").pitch, kit.piece("tom_hi").pitch)
        s.drums(kick="x...x...", snare="x...x..x", hat="xxxxxxxx", open_hat="x.......", crash="x...")
        self.assertEqual(hits(s["DPCM"]), [(0, "DPCM Kick", 12), (4, "DPCM Kick", 12), (7, "DPCM Snare", 12)])   # kick beats snare
        noise = hits(s["Noise"])
        self.assertEqual(noise[0][1], "Noise Crash")           # crash > open hat > hat on the same step
        self.assertEqual(noise[1][1], "Noise Hat")
        self.assertEqual(len(noise), 8)
        for t in (s["DPCM"], s["Noise"]):                      # mono: no overlaps
            for a, b in zip(t.notes, t.notes[1:]):
                self.assertLessEqual(a.end, b.step)
        self.assertEqual(s["Noise"].notes[0].length, 1)        # long crash is cut by the next hit
        self.assertEqual(s.check(), [])

    def test_every_console_kit_is_playable_and_in_range(self):
        for con in consoles():
            s = Song(con.id)
            kit = s.kit
            if con.id == "atari2600":
                self.assertEqual(kit.pieces, {})
                with self.assertRaises(ValueError) as cm:
                    s.drums(kick="x...")
                self.assertIn("kit.map", str(cm.exception))
                kit.map("kick", instrument="Kick", track="Channel 1")
                kit.map("snare", instrument="Noise Snare", track="Channel 1")
                s.drums(kick="x...x...", snare="..x...x.")
                self.assertEqual(len(s["Channel 1"].notes), 4)
                self.assertEqual(s.check(), [])
                continue
            self.assertEqual(set(kit.pieces), set(DRUM_PIECES), con.id)
            s.drums(**{p: "x..." for p in DRUM_PIECES}, bars=1)
            s.drums(kick="x.......x.......", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", tom_hi="..............x.")
            self.assertEqual(s.check(), [], con.id)
            for p in kit.pieces.values():
                self.assertTrue(p.track.min_note <= p.pitch <= p.track.max_note, (con.id, p))
            self.assertGreater(s.note_count, 8)

    def test_genesis_and_snes_layout(self):
        g = Song("genesis").kit
        self.assertEqual((g.piece("kick").instrument.name, g.piece("kick").track.name), ("FM Kick", "FM 6"))
        self.assertEqual(g.piece("snare").track.name, "PSG Noise")
        self.assertEqual(g.piece("tom_mid").instrument.name, "FM Tom")
        sn = Song("snes").kit
        self.assertNotEqual(sn.piece("kick").track.name, sn.piece("hat").track.name)

    def test_forced_track(self):
        s = Song("gb")
        kit = DrumKit(s, track="Noise")
        self.assertTrue(all(p.track.name == "Noise" for p in kit.pieces.values()))


class ArrangeTests(unittest.TestCase):
    def build(self):
        s = Song("studio", bpm=120)
        calls = []

        @s.section("intro", bars=2)
        def intro(sec):
            calls.append((sec.name, sec.start, sec.index, sec.bars, sec.length))
            sec.pad.chord("Am", "2bar")

        @s.section("verse", bars=4)
        def verse(sec):
            calls.append((sec.name, sec.start, sec.index, sec.bars, sec.length))
            sec.lead.seq("C5:8 E5:8")                          # no at=: starts at the section
            sec.lead.note("G5", 4, at=sec.bar(1))
            sec.drums(kick="x...", bars=1)
            if sec.index == 1:
                sec.bass.note("A1", 16, at=sec.bar(3))
        return s, calls

    def test_sections_are_placed_in_order(self):
        s, calls = self.build()
        structure = s.arrange("intro verse verse")
        self.assertEqual(structure, [("intro", 0, 2), ("verse", 2, 4), ("verse", 6, 4)])
        self.assertEqual(s.structure, structure)
        self.assertEqual(calls, [("intro", 0, 0, 2, 32), ("verse", 32, 0, 4, 64), ("verse", 96, 1, 4, 64)])
        self.assertEqual([(n.step, n.pitch) for n in s.lead.notes], [(32, 72), (40, 76), (48, 79), (96, 72), (104, 76), (112, 79)])
        self.assertEqual([n.step for n in s["Drums"].notes], [32, 36, 40, 44, 96, 100, 104, 108])
        self.assertEqual([n.step for n in s.bass.notes], [144])
        self.assertEqual((s.bars, s.length_steps), (10, 160))
        self.assertEqual(s._origin, 0)
        self.assertEqual(s.lead.cursor, 160)
        self.assertIn("sections: intro 0-1 | verse 2-5 | verse 6-9", s.summary())

    def test_repeat_syntax_list_forms_and_clips(self):
        s, calls = self.build()
        s.arrange("verse*2")
        self.assertEqual([c[1] for c in calls], [0, 64])
        s2, calls2 = self.build()

        def outro(sec):
            sec.pad.chord("C", "1bar")
        riff = pattern("C4:4 E4:4 G4:8")
        structure = s2.arrange(["intro", ("verse", 2), (outro, 1), ("clips", {"Lead": riff, "bass": "C2:16"}, 1), ("gap", None, 2)])
        self.assertEqual(structure, [("intro", 0, 2), ("verse", 2, 2), ("outro", 4, 1), ("clips", 5, 1), ("gap", 6, 2)])
        self.assertEqual([n.step for n in s2.lead.notes][-3:], [80, 84, 88])
        self.assertEqual(notes_of(s2.bass), [(80, 16, 36)])
        self.assertEqual(s2.length_steps, 128)                 # the silent section still counts
        self.assertEqual(s2.arrange("intro")[-1], ("intro", 8, 2))   # appended after what exists

    def test_section_object_and_errors(self):
        s, _ = self.build()
        seen = {}

        def body(sec):
            seen["sec"] = sec
            self.assertIsInstance(sec, Section)
            self.assertIs(sec["Lead"], s.lead)
            self.assertIs(sec.song, s)
            self.assertEqual(sec.bar(1), 16)
            self.assertIs(sec.kit, s.kit)
            s.lead.note("C4", at=0)                            # using the song directly is also section-relative
        s.arrange([("x", body, 1)], at=s.bar(3))
        self.assertEqual(s.lead.notes[0].step, 48)
        self.assertEqual(seen["sec"].start, 48)
        with self.assertRaises(KeyError) as cm:
            s.arrange("intro chorus")
        self.assertIn("verse", str(cm.exception))
        with self.assertRaises(TypeError):
            s.section(body)
        with self.assertRaises(ValueError):
            s.arrange([("a", "b", "c", "d")])

        def broken(sec):
            raise RuntimeError("boom")
        with self.assertRaises(RuntimeError):
            s.arrange([(broken, 1)])
        self.assertEqual(s._origin, 0)                         # origin is restored after an error

    def test_arrange_after_manual_writing(self):
        s, _ = self.build()
        s.lead.seq("C5:16 | E5:16")                            # two bars written by hand first
        self.assertEqual(s.arrange("intro"), [("intro", 2, 2)])


if __name__ == "__main__":
    unittest.main()
