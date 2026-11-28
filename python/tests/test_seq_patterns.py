import unittest

from chiptune import Clip, Ev, Pattern, Song, grid_hits, parse_length, pattern, rng


def ev(p):
    return [(e.start, e.length, e.pitch) for e in p.events]


class SeqGrammarTests(unittest.TestCase):
    def test_notes_lengths_rests(self):
        p = pattern("E5:4 G5:2 R:2 C4")
        self.assertEqual(ev(p), [(0, 4, 76), (4, 2, 79), (8, 1, 60)])
        self.assertEqual(p.length, 9)
        for rest in ("R", "r", "-", ".", "_"):
            self.assertEqual(pattern("C4:2 %s:3 D4:2" % rest).events[1].start, 5)
        self.assertEqual(ev(pattern("60:2 62:2")), [(0, 2, 60), (2, 2, 62)])
        self.assertEqual(ev(pattern("C4 D4", length=3)), [(0, 3, 60), (3, 3, 62)])
        self.assertEqual(ev(pattern("Bb3:2 F#4:2 c#5:2")), [(0, 2, 58), (2, 2, 66), (4, 2, 73)])

    def test_modifiers_any_order(self):
        e = pattern("E5:4:v12:iPluck").events[0]
        self.assertEqual((e.length, e.volume, e.instrument), (4, 12, "Pluck"))
        e = pattern("E5:v9:i7:2").events[0]
        self.assertEqual((e.length, e.volume, e.instrument), (2, 9, 7))
        self.assertIsNone(pattern("E5:4").events[0].volume)
        self.assertEqual(pattern("E5:4", volume=11, instrument="Bass").events[0].volume, 11)
        self.assertEqual(pattern("E5:4", volume=11, instrument="Bass").events[0].instrument, "Bass")

    def test_length_units(self):
        self.assertEqual(ev(pattern("C4:1b D4:0.5b E4:1bar")), [(0, 4, 60), (4, 2, 62), (6, 16, 64)])
        self.assertEqual(ev(pattern("C4:1b D4:1bar", steps_per_beat=6, beats_per_bar=3)), [(0, 6, 60), (6, 18, 62)])
        self.assertEqual(parse_length("2b"), 8)
        self.assertEqual(parse_length(3), 3)
        self.assertEqual(parse_length("2bars", 4, 3), 24)
        for bad in ("0", "0.3b", "x", "-2", 0, 1.5):
            with self.assertRaises(ValueError):
                parse_length(bad)

    def test_chords(self):
        self.assertEqual(ev(pattern("[C4 E4 G4]:4")), [(0, 4, 60), (0, 4, 64), (0, 4, 67)])
        self.assertEqual(ev(pattern("C4+E4+G4:4")), [(0, 4, 60), (0, 4, 64), (0, 4, 67)])
        self.assertEqual(ev(pattern("Am7:8")), [(0, 8, 69), (0, 8, 72), (0, 8, 76), (0, 8, 79)])
        self.assertEqual(ev(pattern("Am@3:2")), [(0, 2, 57), (0, 2, 60), (0, 2, 64)])
        self.assertEqual(ev(pattern("F#m7b5:2", octave=3))[0], (0, 2, 54))
        self.assertEqual(ev(pattern("Bbmaj7/D:4"))[0], (0, 4, 62))
        self.assertEqual(ev(pattern("[C4 E4]:2:v9 G4:2")), [(0, 2, 60), (0, 2, 64), (2, 2, 67)])
        self.assertEqual(pattern("[C4 E4]:2:v9").events[1].volume, 9)
        # note-like tokens are notes, not chords
        self.assertEqual(ev(pattern("E7:2")), [(0, 2, 100)])
        self.assertEqual(len(pattern("E7@4:2")), 4)
        self.assertEqual(len(pattern("Edom7:2")), 4)

    def test_ties_directives_groups_bars(self):
        self.assertEqual(ev(pattern("C4:4 ~ ~:3")), [(0, 8, 60)])
        self.assertEqual(ev(pattern("[C4 E4]:2 ~:2")), [(0, 4, 60), (0, 4, 64)])
        self.assertEqual(ev(pattern("L2 C4 D4 L4 E4")), [(0, 2, 60), (2, 2, 62), (4, 4, 64)])
        self.assertEqual([e.volume for e in pattern("V9 C4 D4:v3 V12 E4")], [9, 3, 12])
        self.assertEqual(ev(pattern("(C4:2 E4:2)*2 G4:4")), [(0, 2, 60), (2, 2, 64), (4, 2, 60), (6, 2, 64), (8, 4, 67)])
        self.assertEqual(len(pattern("((C4 D4)*2 E4)*2")), 10)
        self.assertEqual(ev(pattern("(C4:2 E4:2) G4")), [(0, 2, 60), (2, 2, 64), (4, 1, 67)])
        p = pattern("C4:8 E4:8 | G4:8 | C5:8 |", check_bars=True)
        self.assertEqual(len(p.bar_errors), 1)
        self.assertIn("step 24", p.bar_errors[0])
        self.assertEqual(pattern("C4:16 | E4:16 |", check_bars=True).bar_errors, [])
        self.assertEqual(pattern("C4:8 | E4:8").length, 16)
        self.assertEqual(pattern("  C4:2\n   E4:2\n").length, 4)
        self.assertEqual(pattern("").length, 0)

    def test_error_messages(self):
        cases = {"H4:2": "not a note", "C4:x": "unknown modifier", "C4::2": "empty modifier", "~:2": "tie",
                 "[C4 E4:2": "missing ]", "C4:v99": "0..15", "(C4 E4": "parentheses", "C4:0": ">= 1",
                 "[]:2": "empty chord", "Am@x:2": "octave"}
        for text, needle in cases.items():
            with self.assertRaises(ValueError) as cm:
                pattern(text)
            self.assertIn(needle, str(cm.exception), text)
        with self.assertRaises(ValueError) as cm:
            pattern("C4:2 E4:2 Q9:2")
        self.assertIn("#3", str(cm.exception))            # which token
        self.assertIn("seq grammar", str(cm.exception))   # and what is valid
        with self.assertRaises(TypeError):
            pattern(42)


class GridTests(unittest.TestCase):
    def test_grid_hits(self):
        hits, cells = grid_hits("X.xo")
        self.assertEqual((hits, cells), ([(0, 15, 1), (2, 12, 1), (3, 6, 1)], 4))
        hits, cells = grid_hits("x--. x-.. | 9...")
        self.assertEqual(cells, 12)
        self.assertEqual(hits, [(0, 12, 3), (4, 12, 2), (8, 9, 1)])
        self.assertEqual(grid_hits("....")[0], [])
        self.assertEqual(grid_hits(".-x")[0], [(2, 12, 1)])        # a hold without a hit is a rest
        with self.assertRaises(ValueError) as cm:
            grid_hits("x.q.")
        self.assertIn("accent", str(cm.exception))


class PatternTests(unittest.TestCase):
    def setUp(self):
        self.p = pattern("C4:2 E4:2 G4:4")

    def test_basic_properties(self):
        self.assertEqual(self.p.length, 8)
        self.assertEqual(len(self.p), 3)
        self.assertEqual(self.p.pitches(), [60, 64, 67])
        self.assertEqual(self.p.end, 8)
        self.assertIs(Clip, Pattern)
        self.assertEqual(Pattern("C4:2 E4:2 G4:4"), self.p)
        self.assertEqual(self.p.text(), "0:C4/2 2:E4/2 4:G4/4")
        self.assertEqual(Pattern.from_notes([(0, 2, "C4"), (2, 2, 64, 9)], length=8).events[1].volume, 9)
        self.assertEqual(Pattern([Ev(0, 4, 60)]).length, 4)

    def test_transforms_do_not_mutate(self):
        before = ev(self.p)
        self.p.transpose(3), self.p.reverse(), self.p.stretch(2), self.p.with_volume(3), self.p.shift(2), self.p * 2
        self.assertEqual(ev(self.p), before)
        self.assertTrue(all(e.volume is None for e in self.p))

    def test_pitch_transforms(self):
        self.assertEqual(self.p.transpose(2).pitches(), [62, 66, 69])
        self.assertEqual(self.p.octave(-1).pitches(), [48, 52, 55])
        self.assertEqual(self.p.diatonic("C major", 2).pitches(), [64, 67, 71])
        self.assertEqual(self.p.diatonic("C major", -2).pitches(), [57, 60, 64])
        self.assertEqual(pattern("C#4 F#4").snap("C major").pitches(), [60, 65])
        with self.assertRaises(ValueError):
            self.p.transpose(100)
        ch = pattern("[C4 E4 G4]:4 [D4 F4]:4")
        self.assertEqual(ch.top().pitches(), [67, 65])
        self.assertEqual(ch.bottom().pitches(), [60, 62])
        self.assertEqual([len(g) for _, g in ch.groups()], [3, 2])

    def test_time_transforms(self):
        self.assertEqual(ev(self.p.repeat(2))[3:], [(8, 2, 60), (10, 2, 64), (12, 4, 67)])
        self.assertEqual((self.p * 3).length, 24)
        self.assertEqual(self.p.repeat(0).length, 0)
        self.assertEqual(ev(self.p.reverse()), [(0, 4, 67), (4, 2, 64), (6, 2, 60)])
        self.assertEqual(ev(self.p.stretch(2)), [(0, 4, 60), (4, 4, 64), (8, 8, 67)])
        self.assertEqual(ev(self.p.stretch(0.5)), [(0, 1, 60), (1, 1, 64), (2, 2, 67)])
        self.assertEqual(ev(self.p.slice(2, 6)), [(0, 2, 64), (2, 2, 67)])       # G4 cut at the slice end
        self.assertEqual(self.p.slice(2, 6).length, 4)
        self.assertEqual(ev(self.p.shift(4))[0], (4, 2, 60))
        self.assertEqual(self.p.shift(4).length, 12)
        with self.assertRaises(ValueError):
            self.p.shift(-1)
        self.assertEqual(ev(self.p.gate(0.5)), [(0, 1, 60), (2, 1, 64), (4, 2, 67)])
        self.assertEqual(self.p.with_length(16).length, 16)
        self.assertEqual(ev(self.p.with_length(5)), [(0, 2, 60), (2, 2, 64), (4, 1, 67)])
        joined = self.p + pattern("A4:4")
        self.assertEqual((joined.length, ev(joined)[-1]), (12, (8, 4, 69)))
        over = self.p | pattern("C3:16")
        self.assertEqual((over.length, len(over)), (16, 4))
        self.assertEqual(self.p.then("A4:2").length, 10)

    def test_dynamics(self):
        self.assertEqual([e.volume for e in self.p.with_volume(9)], [9, 9, 9])
        self.assertEqual([e.volume for e in self.p.scale_volume(0.5)], [8, 8, 8])
        self.assertEqual([e.volume for e in self.p.fade(4, 12)], [4, 6, 8])
        self.assertEqual([e.volume for e in self.p.with_volume(10).accent(4)], [13, 10, 13])
        self.assertEqual([e.instrument for e in self.p.with_instrument("Bass")], ["Bass"] * 3)
        h1 = [e.volume for e in (self.p * 8).with_volume(10).humanize(2, seed=5)]
        h2 = [e.volume for e in (self.p * 8).with_volume(10).humanize(2, seed=5)]
        h3 = [e.volume for e in (self.p * 8).with_volume(10).humanize(2, seed=6)]
        self.assertEqual(h1, h2)                               # seeded = reproducible
        self.assertNotEqual(h1, h3)
        self.assertTrue(all(8 <= v <= 12 for v in h1))
        self.assertTrue(len(set(h1)) > 1)
        with self.assertRaises(ValueError) as cm:
            self.p.with_volume(0.8)
        self.assertIn("0..15", str(cm.exception))
        self.assertEqual(rng(3).random(), rng(3).random())


class SongSeqTests(unittest.TestCase):
    def test_bar_line_warning_reaches_check(self):
        s = Song("studio")
        s.lead.seq("C4:8 E4:4 | G4:16")
        w = s.check()
        self.assertEqual(len(w), 1)
        self.assertIn("bar line #1 is at step 12", w[0])
        self.assertIn("Lead", w[0])
        ok = Song("studio")
        ok.lead.seq("C4:8 E4:8 | G4:16 |")
        self.assertEqual(ok.check(), [])

    def test_waltz_bar_lines(self):
        s = Song("gb", beats_per_bar=3)
        self.assertEqual(s.steps_per_bar, 12)
        s["Pulse 1"].seq("C5:8 E5:4 | G5:1bar |")
        self.assertEqual(s.check(), [])
        self.assertEqual(s.length_steps, 24)

    def test_seq_options(self):
        s = Song("studio")
        s.lead.seq("C4:4 E4:4", transpose=12, volume=9, repeat=2, gate=0.5)
        self.assertEqual([(n.step, n.length, n.pitch, n.volume) for n in s.lead.notes],
                         [(0, 2, 72, 9), (4, 2, 76, 9), (8, 2, 72, 9), (12, 2, 76, 9)])
        s.keys.seq("Am:4", octave=3)
        self.assertEqual([n.pitch for n in s.keys.notes], [57, 60, 64])
        s.bass.seq("C2:4:iSubBass E2:4:i33")
        self.assertEqual([n.instrument for n in s.bass.notes], [s.instrument("Sub Bass").id, 33])
        with self.assertRaises(KeyError) as cm:
            s.bass.seq("C2:4:iNope")
        self.assertIn("Pulse Bass", str(cm.exception))


if __name__ == "__main__":
    unittest.main()
