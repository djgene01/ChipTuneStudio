"""Regression tests for defects found in review (chord symbols that read as notes, loaded song length,
bass octave handling, fm patches, stale warnings, section overflow ...)."""
import json
import os
import re
import unittest

import chiptune
from chiptune import Chord, Ev, Pattern, Song, pattern, progression, roman, studio, voice_lead
from helpers import API_MD, REPO_DIR, no_session, quiet, read_result, session


def names(track):
    return [n.name for n in track.notes]


def uniq(track):
    out = []
    for n in track.notes:
        if n.pitch not in out:
            out.append(n.pitch)
    return out


class ChordSymbolTests(unittest.TestCase):
    def test_single_token_is_a_chord_symbol_first(self):
        s = Song("studio")
        for symbol, expected in (("E7", ["E4", "G#4", "B4", "D5"]), ("C6", ["C4", "E4", "G4", "A4"]),
                                 ("C5", ["C4", "G4"]), ("G7", ["G4", "B4", "D5", "F5"]), ("Am7", ["A4", "C5", "E5", "G5"])):
            s.keys.clear().chord(symbol, 4)
            self.assertEqual(names(s.keys), expected, symbol)
        self.assertEqual(len(s.keys.clear().chord("B13", 4).notes), 6)        # was an out-of-range note error

    def test_single_notes_and_note_lists_still_work(self):
        s = Song("studio")
        for one in ("C4", "A1", "C#4", "C2"):                                # not chord symbols: one note
            self.assertEqual(names(s.keys.clear().chord(one, 4)), [one])
        self.assertEqual(names(s.keys.clear().chord(["E7"], 4)), ["E7"])      # the list form is literal
        self.assertEqual(names(s.keys.clear().chord("C4 E4 G4", 4)), ["C4", "E4", "G4"])
        self.assertEqual(names(s.keys.clear().chord("C4+E7", 4)), ["C4", "E7"])
        with self.assertRaises(ValueError):
            s.keys.chord("Xyz", 4)

    def test_strum(self):
        s = Song("studio")
        s.keys.strum("A7")
        self.assertEqual(names(s.keys), ["A4", "C#5", "E5", "G5"])
        s.keys.clear().chord("E7", 8, strum=1)
        self.assertEqual([n.step for n in s.keys.notes], [0, 1, 2, 3])

    def test_voice_lead_symbols(self):
        self.assertEqual(voice_lead(["Dm7", "G7", "Cmaj7"]), progression("Dm7 G7 Cmaj7").voiced())
        self.assertEqual([len(v) for v in voice_lead(["C6", "F", "A7", "C5"])], [4, 3, 4, 2])
        self.assertEqual(voice_lead(["C4 E4 G4", "C4+E4"]), [[67, 72, 76], [72, 76]])   # explicit notes stay notes
        self.assertEqual(voice_lead(["C4"]), [[72]])                          # no chord symbol: one note
        self.assertEqual(voice_lead([[60, 64, 67], 60]), [[67, 72, 76], [72]])

    def test_roman_ascii_diminished(self):
        self.assertEqual(roman("viio7", "C major").pcs, Chord("Bdim7").pcs)
        self.assertEqual(roman("viio7", "C major").symbol, "Bdim7")
        self.assertEqual(roman("iio", "C minor").symbol, "Ddim")
        self.assertEqual(roman("viio7/V", "C major").symbol, "F#dim7")
        self.assertEqual(roman("VIIo7", "C major").pcs, Chord("Bdim7").pcs)
        self.assertEqual(progression("ii V viio7", key="C major").symbols, ["Dm", "G", "Bdim7"])
        self.assertEqual(roman("vii°7", "C major").symbol, "Bdim7")
        self.assertEqual(roman("iv6", "A minor").symbol, "Dm6")


class LengthAndMeterTests(unittest.TestCase):
    def test_loaded_song_keeps_its_exact_length(self):
        w = Song("nes", beats_per_bar=3)
        w["Pulse 1"].seq("C4:12 D4:12 E4:12")
        d = w.to_dict()
        self.assertEqual(d["lengthSteps"], 36)
        d.pop("beatsPerBar")                                   # as it comes back from the studio (4/4 grid)
        again = Song.from_dict(d)
        self.assertEqual((again.beats_per_bar, again.to_dict()["lengthSteps"]), (4, 36))
        s = Song("studio")
        s.lead.note("C4", 4, at=50)
        s.length_steps = 60
        back = Song.from_dict(s.to_dict())
        self.assertEqual(back.to_dict()["lengthSteps"], 60)
        self.assertEqual(Song.from_dict(back.to_dict()).length_steps, 60)
        back.lead.note("D4", 4, at=60)                         # written past the end: grows to whole bars
        self.assertEqual(back.length_steps, 64)
        short = s.to_dict()
        short["lengthSteps"] = 32                              # notes reach past the stored end: grows as before
        self.assertEqual(Song.from_dict(short).length_steps, 64)

    def test_fresh_song_lengths_are_unchanged(self):
        s = Song("nes")
        s["Pulse 1"].note("C4", 4, at=30)
        self.assertEqual(s.length_steps, 48)
        b = Song("nes", bars=2)
        b["Pulse 1"].note("C4", 4, at=30)
        self.assertEqual(b.length_steps, 48)

    def test_meter_and_key_round_trip(self):
        w = Song("gb", steps_per_beat=3, beats_per_bar=3, key="G major", bars=4)
        w["Pulse 1"].seq("G4:9 | A4:9 | B4:9 | G4:9 |")
        d = w.to_dict()
        self.assertEqual((d["beatsPerBar"], d["key"], d["lengthSteps"]), (3, "G major", 36))
        back = Song.from_json(json.dumps(d))
        self.assertEqual((back.beats_per_bar, back.steps_per_bar, back.bars, back.key.name, back.bar(2)), (3, 9, 4, "G major", 18))
        self.assertEqual(back.to_dict(), d)
        self.assertEqual(back.progression("I IV").symbols, ["G", "C"])
        plain = Song("nes").to_dict()                          # 4/4 without a key: no extra keys in the project
        self.assertNotIn("beatsPerBar", plain)
        self.assertNotIn("key", plain)
        self.assertEqual(Song.from_dict(dict(d, beatsPerBar="x", key="no such key")).beats_per_bar, 4)
        self.assertIsNone(Song.from_dict(dict(d, key="no such key")).key)
        self.assertEqual(Song.from_dict(d, beats_per_bar=4).steps_per_bar, 12)       # explicit argument wins
        self.assertEqual(w.copy().to_dict(), d)

    def test_current_song_meter_and_key(self):
        w = Song("gb", steps_per_beat=3, beats_per_bar=3, key="G major", bars=4)
        w["Pulse 1"].seq("G4:9 | A4:9 | B4:9 | G4:9 |")
        stored = w.to_dict()
        del stored["beatsPerBar"], stored["key"]                # the studio's project format has neither
        with session(input_song=stored) as d, quiet():
            cur = studio.current_song()
            self.assertEqual((cur.beats_per_bar, cur.key, cur.length_steps), (4, None, 36))
            cur.load()                                          # an unmodified round trip keeps the loop length
            self.assertEqual(read_result(d)["song"]["lengthSteps"], 36)
            cur = studio.current_song(beats_per_bar=3, key="G major")
            self.assertEqual((cur.bars, cur.steps_per_bar, cur.bar(2), cur.key.name), (4, 9, 18, "G major"))
            cur["Pulse 1"].seq("G5:9 | A5:9 |", at=cur.bar(2))
            self.assertEqual((cur.check(), cur.length_steps), ([], 36))


class BassTests(unittest.TestCase):
    LINE = "C D E F G A B"

    def test_octave_is_honoured_and_the_line_moves_as_a_whole(self):
        s = Song("studio")
        s.bass.bass(self.LINE, octave=3, each=4)
        self.assertEqual(uniq(s.bass), [48, 50, 52, 53, 55, 57, 59])
        s.bass.clear().bass(self.LINE, octave=4, each=4, at=0)
        self.assertEqual(uniq(s.bass), [60, 62, 64, 65, 67, 69, 71])
        s.bass.clear().bass(self.LINE, each=4, at=0)
        self.assertEqual(uniq(s.bass), [36, 38, 40, 41, 43, 45, 47])          # the default is unchanged
        g = Song("genesis")
        g["FM 3"].bass(self.LINE, octave=3)
        self.assertEqual(uniq(g["FM 3"]), [48, 50, 52, 53, 55, 57, 59])
        n = Song("nes")
        n["Triangle"].bass(self.LINE, octave=3)
        self.assertEqual(uniq(n["Triangle"]), [48, 50, 52, 53, 55, 57, 59])
        m = Song("sms")
        m["Square 3"].bass(self.LINE)                                         # below the range: lifted together
        ps = uniq(m["Square 3"])
        self.assertEqual(ps, sorted(ps))
        self.assertEqual(ps, [48, 50, 52, 53, 55, 57, 59])
        m["Square 3"].clear().bass("Am F C G", at=0)
        self.assertEqual(uniq(m["Square 3"]), [57, 53, 48, 55])
        self.assertEqual(s.warnings + g.warnings + n.warnings + m.warnings, [])

    def test_styles_stay_inside_the_range(self):
        for style in ("root", "fifth", "octave", "arp", "walking"):
            s = Song("studio")
            s.bass.bass(self.LINE, style=style, octave=5)
            self.assertTrue(all(s.bass.min_note <= n.pitch <= s.bass.max_note for n in s.bass.notes), style)
            self.assertEqual(s.check(), [], style)
        s = Song("studio")
        s.bass.bass("B", style="octave", octave=4)
        self.assertEqual(uniq(s.bass), [71, 83])

    def test_line_wider_than_the_range_warns(self):
        s = Song("nes")
        s["DPCM"].bass(self.LINE, style="octave")                             # A2..C4 cannot hold the line + octaves
        self.assertEqual(len(s.warnings), 1)
        self.assertIn("wider than the track's range", s.warnings[0])
        self.assertIn(s.warnings[0], s.check())


class FmTests(unittest.TestCase):
    OPS = [dict(multiple=1, level=30), dict(multiple=2, level=20), dict(multiple=1, level=40), dict(multiple=1, level=0)]

    def test_partial_update_keeps_the_patch(self):
        s = Song("genesis")
        base = s.instrument("FM Brass")
        before = json.loads(json.dumps(base.data["fm"]))
        self.assertEqual(len(before["operators"]), 4)
        i = s.new_instrument("Fat Brass", base="FM Brass").update(fm=dict(algorithm=5, feedback=6))
        self.assertEqual((i.fm["algorithm"], i.fm["feedback"]), (5, 6))
        self.assertEqual(i.fm["operators"], before["operators"])
        i.fm = dict(feedback=1)
        self.assertEqual((i.fm["algorithm"], i.fm["feedback"], len(i.fm["operators"])), (5, 1, 4))
        i.fm = dict(operators=self.OPS)
        self.assertEqual((i.fm["algorithm"], [o["level"] for o in i.fm["operators"]]), (5, [30, 20, 40, 0]))
        i.fm["operators"][0]["level"] = 99
        self.assertEqual(base.data["fm"], before)                             # the base patch is not shared
        i.fm = None
        self.assertIsNone(i.fm)
        i.fm = dict(algorithm=2)                                              # no patch to merge into: from scratch
        self.assertEqual(i.fm, {"algorithm": 2, "feedback": 0, "operators": []})

    def test_check_reports_patches_that_cannot_sound(self):
        s = Song("genesis")
        one = s.new_instrument("OneOp", kind="fm", fm=dict(algorithm=0, feedback=2, operators=[dict(multiple=1, level=0)]))
        s["FM 1"].seq("A4:8 C5:8 E5:16", instrument=one)
        w = [x for x in s.check() if "OneOp" in x]
        self.assertEqual(len(w), 1)
        self.assertIn("silent", w[0])
        self.assertIn("operator 4", w[0])
        self.assertIn("warnings: 1", s.summary())
        one.fm = dict(algorithm=7)                                            # operator 1 is a carrier there
        self.assertEqual(s.check(), [])
        one.fm = dict(algorithm=4, operators=self.OPS[:2])                    # carriers 2+4: operator 2 sounds
        self.assertEqual(s.check(), [])
        one.fm = dict(algorithm=5, operators=[dict(level=0), dict(level=127), dict(level=127), dict(level=127)])
        self.assertIn("silent", s.check()[0])
        one.fm = dict(algorithm=5, feedback=6, operators=[])
        self.assertIn("default patch", s.check()[0])
        t = Song("genesis")
        t["FM 1"].seq("A4:8", instrument="FM Brass")
        t["FM 2"].seq("A3:8")
        self.assertEqual(t.check(), [])                                       # the factory patches are fine

    def test_loading_short_patches_is_lenient(self):
        s = Song("genesis")
        s.new_instrument("Two", kind="fm", fm=dict(algorithm=0, operators=self.OPS[:2]))
        again = Song.from_dict(s.to_dict())
        self.assertEqual(len(again.instrument("Two").fm["operators"]), 2)


class StudioBridgeTests(unittest.TestCase):
    def test_last_load_wins_for_warnings_too(self):
        with session() as d, quiet():
            s = Song("nes", name="W")
            s.load()
            self.assertEqual(read_result(d)["warnings"], ["W: the song has no notes"])
            s["Pulse 1"].seq("C4:4 D4:4 E4:4 F4:4")
            s.load()
            self.assertEqual(read_result(d)["warnings"], [])
            self.assertEqual(len(read_result(d)["song"]["channels"][0]["notes"]), 4)

    def test_export_and_save_snapshots_keep_their_warnings(self):
        with session() as d, quiet():
            empty = Song("nes", name="Empty")
            empty.export("empty.wav")
            empty.save_project("empty")
            studio.warn("mine")
            s = Song("nes", name="W")
            s.load()
            s["Pulse 1"].seq("C4:4")
            s.load()
            r = read_result(d)
            self.assertEqual(r["warnings"], ["Empty: the song has no notes", "mine"])
            self.assertEqual(set(r["exports"][0]), {"path", "format", "song", "bitrateKbps", "loops", "tailSeconds"})
            self.assertEqual(set(r["saves"][0]), {"path", "song"})
            studio.reset()
            self.assertEqual(read_result(d)["warnings"], [])

    def test_save_project_extension(self):
        with session() as d, quiet():
            s = Song("nes", name="X")
            s["Pulse 1"].seq("C4:4")
            for given, queued in (("proj", "proj.chiptune.json"), ("proj.json", "proj.chiptune.json"),
                                  ("proj.chiptune.json", "proj.chiptune.json"), ("PROJ.CHIPTUNE.JSON", "PROJ.CHIPTUNE.JSON"),
                                  ("z.chiptune", "z.chiptune.json"), (" spaced.chiptune.json ", "spaced.chiptune.json"),
                                  ("sub/v1.2", "sub/v1.2.chiptune.json")):
                self.assertEqual(studio.save_project(given, song=s), queued)
            self.assertEqual([x["path"] for x in read_result(d)["saves"]][:2], ["proj.chiptune.json"] * 2)
            with self.assertRaises(ValueError):
                studio.save_project("  ", song=s)
        with no_session(), quiet():
            import tempfile
            ws = tempfile.mkdtemp(prefix="chiptune_test_ws_")
            os.environ["CHIPTUNE_WORKSPACE"] = ws
            try:
                full = studio.save_project("direct.json", song=s)
                self.assertTrue(full.endswith("direct.chiptune.json") and os.path.isfile(full))
            finally:
                os.environ.pop("CHIPTUNE_WORKSPACE", None)
                import shutil
                shutil.rmtree(ws, ignore_errors=True)


class ArrangeTests(unittest.TestCase):
    def test_arrange_starts_after_a_drum_intro(self):
        s = Song("studio")
        s.drums(kick="x...", bars=2)
        self.assertEqual(s.arrange([("x", {"lead": "C5:4"}, 1)]), [("x", 2, 1)])
        self.assertEqual([n.step for n in s.lead.notes], [32])
        n = Song("nes")
        n.drums(kick="x...", bars=2)
        kicks = [(x.step, x.pitch) for x in n["DPCM"].notes]
        n.arrange([("x", {"DPCM": "C3:4"}, 1)])
        self.assertEqual(n.structure, [("x", 2, 1)])
        self.assertEqual([(x.step, x.pitch) for x in n["DPCM"].notes][:len(kicks)], kicks)   # the intro is intact
        o = Song("studio")
        o.drums(kick="x...", bars=2)
        self.assertEqual(o.arrange([("x", {"lead": "C5:4"}, 1)], at=0), [("x", 0, 1)])       # at= still overlays

    def test_clear_inside_a_section_keeps_earlier_sections(self):
        s = Song("nes")
        p2 = s["Pulse 2"]
        seen = {}

        @s.section("a", bars=1)
        def a(sec):
            p2.seq("C4:8 E4:8")

        @s.section("c", bars=1)
        def c(sec):
            p2.seq("G4:8 A4:8")
            p2.clear()
            seen["notes"] = [(n.step, n.name) for n in p2.notes]
            seen["cursor"] = p2.cursor
            p2.seq("B4:16")

        s.arrange("a c a c")
        self.assertEqual(seen, {"notes": [(0, "C4"), (8, "E4"), (16, "B4"), (32, "C4"), (40, "E4")], "cursor": 48})
        self.assertEqual([(n.step, n.name) for n in p2.notes],
                         [(0, "C4"), (8, "E4"), (16, "B4"), (32, "C4"), (40, "E4"), (48, "B4")])
        p2.clear()                                                            # outside a section: everything
        self.assertEqual(p2.notes, [])

    def test_section_overflow_is_reported(self):
        s = Song("studio", key="C major")

        @s.section("v", bars=2)
        def v(sec):
            sec.pad.comp("I IV V I")                                          # 4 bars of chords in a 2-bar section

        s.arrange("v v")
        w = [x for x in s.check() if "section 'v'" in x]
        self.assertEqual(len(w), 2)                                           # one per place it happened
        self.assertIn("(2 bars, at bar 0)", w[0])
        self.assertIn("track 'Pad'", w[0])
        self.assertIn("up to bar 3", w[0])
        self.assertIn("at bar 2", w[1])

    def test_exact_fit_and_ringing_notes_are_not_reported(self):
        s = Song("studio", key="C major")

        @s.section("fit", bars=2)
        def fit(sec):
            sec.pad.comp("I IV")
            sec.lead.seq("C5:16 D5:16")
            sec.drums(kick="x...x...x...x...", bars=2)

        @s.section("ring", bars=1)
        def ring(sec):
            sec.pad.chord("C", 24)                                            # starts inside, rings into the next section
            sec.lead.note("G5", 4, at=12)

        s.arrange("fit ring fit")
        self.assertEqual([x for x in s.check() if "section" in x], [])
        d = Song("studio")
        d.arrange([("d", lambda sec: sec.drums(kick="x...", bars=2), 1), ("e", None, 1)])
        self.assertEqual(len([x for x in d.check() if "section 'd'" in x and "Drums" in x]), 1)


class MiscTests(unittest.TestCase):
    def test_stretch_rounds_half_up(self):
        run = pattern("C4 D4 E4 F4 G4 A4 B4 C5")
        self.assertEqual([e.start for e in run.stretch(0.5).events], [0, 1, 1, 2, 2, 3, 3, 4])
        self.assertEqual(run.stretch(0.5).length, 4)
        fast = run.stretch(1.5)
        self.assertEqual([(e.start, e.length) for e in fast.events],
                         [(0, 2), (2, 1), (3, 2), (5, 1), (6, 2), (8, 1), (9, 2), (11, 1)])   # contiguous, no overlaps
        self.assertEqual(fast.length, 12)
        self.assertEqual([(e.start, e.length) for e in run.stretch(2).events], [(2 * i, 2) for i in range(8)])
        self.assertEqual([(e.start, e.length) for e in run.stretch(3).events], [(3 * i, 3) for i in range(8)])

    def test_no_notes_before_step_zero(self):
        s = Song("studio")
        with self.assertRaises(ValueError) as cm:
            s.lead.notes_at([(-4, "C4", 2)])
        self.assertIn("before the start", str(cm.exception))
        s.lead.note("C4", 2)
        with self.assertRaises(ValueError):
            s.keys.echo_of(s.lead, delay=-3)
        self.assertEqual(s.keys.notes, [])
        over = Pattern([Ev(0, 4, 60)], 2)                                     # the note rings past the pattern end
        self.assertEqual([(e.start, e.length) for e in over.reverse().events], [(0, 4)])
        s.keys.place(over.reverse(), at=0)
        self.assertEqual([n.step for n in s.keys.notes], [0])
        p = pattern("C4:2 E4:2 G4:4")
        self.assertEqual([(e.start, e.pitch) for e in p.reverse().events], [(0, 67), (4, 64), (6, 60)])
        loaded = Song.from_dict({"consoleId": "nes", "channels": [{"notes": [{"step": -2, "pitch": 60}]}], "instruments": []})
        self.assertTrue(any("before step 0" in w for w in loaded.check()))    # loading stays lenient, check() tells

    def test_arp_instrument_frames(self):
        s = Song("nes")
        a = s.arp_instrument("Am", base="Pluck", frames=1)
        b = s.arp_instrument("Am", base="Pluck", frames=4)
        self.assertIsNot(a, b)
        self.assertEqual((a.name, a.arpeggio), ("Pluck arp 0-3-7 x1", [0, 3, 7]))
        self.assertEqual((b.name, b.arpeggio), ("Pluck arp 0-3-7 x4", [0, 0, 0, 0, 3, 3, 3, 3, 7, 7, 7, 7]))
        d = s.arp_instrument("Am", base="Pluck")
        self.assertEqual((d.name, d.arpeggio), ("Pluck arp 0-3-7", [0, 0, 3, 3, 7, 7]))      # the default name is unchanged
        self.assertIs(s.arp_instrument("Dm", base="Pluck"), d)
        self.assertIs(s.arp_instrument("Am", base="Pluck", frames=4), b)
        self.assertEqual(s.warnings, [])
        m = s.arp_instrument("C", base="Lead", name="Maj")
        self.assertIs(s.arp_instrument("C", base="Lead", name="Maj", frames=6), m)           # same name, other speed
        self.assertEqual(m.arpeggio, [0, 0, 4, 4, 7, 7])
        self.assertTrue(len(s.warnings) == 1 and "'Maj' already exists" in s.warnings[0])
        with self.assertRaises(ValueError):
            s.arp_instrument("C", base=None)
        with self.assertRaises(TypeError):
            s.arp_instrument("C")

    def test_version_matches_the_app(self):
        csproj = os.path.join(REPO_DIR, "src", "ChipTuneStudio.App", "ChipTuneStudio.App.csproj")
        if not os.path.isfile(csproj):
            self.skipTest("app project not present")
        with open(csproj, "r", encoding="utf-8-sig") as f:
            m = re.search(r"<Version>([^<]+)</Version>", f.read())
        if m is None:
            self.skipTest("the app project has no <Version>")
        self.assertEqual(chiptune.__version__, m.group(1).strip())

    def test_detect_key_example_of_the_doc(self):
        with open(API_MD, "r", encoding="utf-8") as f:
            text = f.read()
        block = text.split("## 12. Checking your work without ears")[1].split("```python\n")[1].split("```")[0]
        stated = re.search(r"print\(song\.detect_key\(\)\)\s*#\s*\('([^']+)', ([0-9.]+)\)", block)
        self.assertIsNotNone(stated)
        scope = {}
        with quiet():
            exec(compile(block, "API.md section 12", "exec"), scope)
        key, conf = scope["song"].detect_key()
        self.assertEqual((key, round(conf, 2)), (stated.group(1), float(stated.group(2))))
        self.assertEqual(key, scope["song"].key.name)                         # the example agrees with its declared key


if __name__ == "__main__":
    unittest.main()
