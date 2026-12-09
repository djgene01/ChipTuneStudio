import json
import os
import tempfile
import unittest

import chiptune
from chiptune import Chord, Instrument, Pattern, Song, console, consoles, pattern
from helpers import PIXEL_CRUSADE, cli, find_cli, notes_of


class CatalogTests(unittest.TestCase):
    def test_consoles(self):
        ids = [c.id for c in consoles()]
        for cid in ("nes", "vrc6", "gb", "sms", "smsfm", "atari2600", "ay", "c64", "pce", "genesis", "snes", "amiga", "adlib", "opl3", "x68000", "studio"):
            self.assertIn(cid, ids)
        nes = console("nes")
        self.assertEqual([c.name for c in nes.channels], ["Pulse 1", "Pulse 2", "Triangle", "Noise", "DPCM"])
        self.assertTrue(all(c.polyphony == 1 for c in nes.channels))
        self.assertFalse(nes.polyphonic)
        st = console("studio")
        self.assertEqual(len(st.channels), 12)
        self.assertTrue(all(c.polyphony == 8 for c in st.channels))
        self.assertTrue(st.polyphonic and st.echo and st.stereo)
        self.assertIn("Kick", st.instrument_names())
        self.assertIn("Pulse 1", nes.describe())
        self.assertIs(console(nes), nes)
        self.assertEqual(console("NES").id, "nes")
        with self.assertRaises(ValueError) as cm:
            console("playstation")
        self.assertIn("snes", str(cm.exception))

    def test_song_matches_catalog_for_every_console(self):
        for con in consoles():
            s = Song(con.id)
            self.assertEqual([t.name for t in s.tracks], [c.name for c in con.channels])
            self.assertEqual([i.id for i in s.instruments], list(range(1, len(con.instruments) + 1)))
            self.assertEqual([i.data for i in s.instruments], con.instruments)
            for t, c in zip(s.tracks, con.channels):
                self.assertEqual(t.instrument.name, c.default_instrument)
                self.assertEqual(t.pan, c.fixed_pan if c.fixed_pan is not None else c.default_pan)
                self.assertEqual(t.volume, 1.0)
            self.assertEqual(s.bpm, con.default_bpm)
            self.assertEqual(s.echo, con.echo)


class SongBasicsTests(unittest.TestCase):
    def test_time_helpers(self):
        s = Song("studio", bpm=120)
        self.assertEqual((s.steps_per_bar, s.bar(0), s.bar(2), s.bar(2, 1), s.bar(1, 2, 3)), (16, 0, 32, 36, 27))
        self.assertEqual((s.steps(bars=2), s.steps(beats=1.5), s.beats(2), s.steps(bars=1, beats=1, steps=1)), (32, 6, 8, 21))
        with self.assertRaises(ValueError):
            s.steps(beats=0.3)
        with self.assertRaises(ValueError):
            s.bar(-1)
        w = Song("gb", beats_per_bar=3, steps_per_beat=4)
        self.assertEqual((w.steps_per_bar, w.bar(2)), (12, 24))
        self.assertAlmostEqual(s.step_seconds, 0.125)

    def test_length_auto_extends_to_whole_bars(self):
        s = Song("studio")
        self.assertEqual(s.length_steps, 64)                    # empty default: 4 bars
        s.lead.note("C4", 4, at=0)
        self.assertEqual((s.length_steps, s.bars), (16, 1))
        s.lead.note("C4", 4, at=30)
        self.assertEqual((s.length_steps, s.bars), (48, 3))
        b = Song("studio", bars=8)
        self.assertEqual(b.length_steps, 128)
        b.lead.note("C4", 4, at=126)
        self.assertEqual(b.length_steps, 144)                   # grew by one whole bar
        self.assertEqual(b.check(), [])
        b.lead.clear()
        b.lead.note("C4", 4, at=0)
        self.assertEqual(b.length_steps, 128)
        self.assertEqual(b.fit().length_steps, 16)
        b.length_steps = 10
        self.assertEqual(b.to_dict()["lengthSteps"], 10)
        b.lead.note("C4", 4, at=12)
        self.assertTrue(any("past the end" in w for w in b.check()))

    def test_validation_of_arguments(self):
        with self.assertRaises(ValueError):
            Song("studio", bpm=5)
        with self.assertRaises(ValueError):
            Song("nope")
        with self.assertRaises(ValueError):
            Song("studio", mono="chord")
        s = Song("studio")
        for bad in (1.5, -1, "4", True):
            with self.assertRaises(ValueError):
                s.lead.note("C4", at=bad)
        with self.assertRaises(ValueError):
            s.lead.note("C4", volume=16)
        with self.assertRaises(ValueError):
            s.lead.note("C4", volume=0.5)


class TrackTests(unittest.TestCase):
    def test_lookup(self):
        s = Song("nes")
        self.assertIs(s["Pulse 1"], s.tracks[0])
        self.assertIs(s["pulse1"], s.tracks[0])
        self.assertIs(s.track(2), s.tracks[2])
        self.assertIs(s.track(-1), s.tracks[4])
        self.assertIs(s.track("lead"), s.tracks[0])
        self.assertIs(s.lead, s.tracks[0])
        self.assertIs(s.triangle, s.tracks[2])
        self.assertIs(s.bass, s.tracks[2])
        self.assertIs(s.pulse_2, s.tracks[1])
        self.assertIs(s["harmony"], s.tracks[1])
        self.assertIs(s.track(s.tracks[3]), s.tracks[3])
        with self.assertRaises(KeyError) as cm:
            s.track("drums")                                  # Noise and DPCM share the role
        self.assertIn("Noise", str(cm.exception))
        self.assertIn("DPCM", str(cm.exception))
        with self.assertRaises(KeyError) as cm:
            s.track("Strings")
        self.assertIn("Pulse 1", str(cm.exception))
        with self.assertRaises(IndexError):
            s.track(9)
        with self.assertRaises(AttributeError):
            s.nonexistent_thing
        st = Song("studio")
        self.assertEqual(st["Drums"].name, "Drums")
        self.assertEqual(st["Lead 2"].name, "Lead 2")
        self.assertEqual(st.lead_2.name, "Lead 2")
        self.assertEqual(st.pad.polyphony, 8)
        self.assertTrue(callable(st.drums))                    # the drum-grid method, not the track

    def test_mix_properties(self):
        s = Song("studio")
        t = s.lead
        t.instrument = "Saw Lead"
        self.assertEqual(t.instrument.name, "Saw Lead")
        t.instrument = 7
        self.assertEqual(t.instrument.name, "Whistle")
        t.instrument = s.instrument("fm lead")
        self.assertEqual(t.instrument.id, 10)
        with self.assertRaises(KeyError) as cm:
            t.instrument = "Sqare Lead"
        self.assertIn("Square Lead", str(cm.exception))        # suggestion + full list
        t.volume, t.pan = 0.5, -0.25
        self.assertEqual((t.volume, t.pan), (0.5, -0.25))
        t.volume = 1.5                                         # above 1 = boost (meant for mixes with the limiter on)
        self.assertEqual(t.volume, 1.5)
        for bad in (4.5, -0.1, 12):
            with self.assertRaises(ValueError):
                t.volume = bad
        with self.assertRaises(ValueError):
            t.pan = 2
        t.set(instrument="Flute", volume=0.7, pan=0.1, note_volume=11).mute()
        self.assertEqual((t.instrument.name, t.volume, t.pan, t.note_volume, t.muted), ("Flute", 0.7, 0.1, 11, True))
        s.mix(lead=0.3, lead_2=0.4, drums=0.9)
        self.assertEqual((s.lead.volume, s["Lead 2"].volume, s["Drums"].volume), (0.3, 0.4, 0.9))
        g = Song("genesis")
        g["PSG 1"].pan = 0.5                                   # hard-wired centre: ignored with a warning
        self.assertEqual(g["PSG 1"].pan, 0)
        self.assertTrue(any("hard-wired" in w for w in g.check()))

    def test_cursor_and_chaining(self):
        s = Song("studio")
        t = s.lead
        self.assertIs(t.seq("C4:4 E4:4"), t)
        self.assertEqual(t.cursor, 8)
        t.seq("G4:8").note("C5", 4).rest(4).chord("C", 4)
        self.assertEqual(sorted(set(n.step for n in t.notes)), [0, 4, 8, 16, 24])
        t.goto(s.bar(4)).note("C4")
        self.assertEqual(t.notes[-1].step, 64)
        t.note("D4", at=0)
        self.assertEqual(t.cursor, 1)
        self.assertEqual(s.bass.cursor, 0)                     # cursors are per track

    def test_explicit_placement(self):
        s = Song("studio")
        s.keys.chord("Am7", "1bar")
        self.assertEqual(notes_of(s.keys), [(0, 16, 69), (0, 16, 72), (0, 16, 76), (0, 16, 79)])
        s.keys.clear()
        s.keys.chord(["C4", "E4", "G4"], 8).chord("C4 E4 G4", 8).chord("C4+E4+G4", 8).chord(Chord("C"), 8)
        self.assertEqual(len(s.keys.notes), 12)
        self.assertEqual(sorted(set(n.pitch for n in s.keys.notes)), [60, 64, 67])
        s.keys.clear().chord("C", 8, inversion=1, octave=3)
        self.assertEqual([n.pitch for n in s.keys.notes], [52, 55, 60])
        s.keys.clear().strum("C", 8, delay=2)
        self.assertEqual(notes_of(s.keys), [(0, 8, 60), (2, 6, 64), (4, 4, 67)])
        s.keys.clear().strum("C", 8, direction="down")
        self.assertEqual(notes_of(s.keys), [(0, 8, 67), (1, 7, 64), (2, 6, 60)])
        s.bass.notes_at([(0, "C2", 4), (4, "G2", 4, 12), {"step": 8, "pitch": 36, "length": 2, "volume": 9}], at=16)
        self.assertEqual([(n.step, n.pitch, n.length, n.volume) for n in s.bass.notes], [(16, 36, 4, 15), (20, 43, 4, 12), (24, 36, 2, 9)])
        with self.assertRaises(ValueError):
            s.bass.notes_at([{"step": 0, "pitch": 36, "len": 2}])
        k = Song("studio", key="A minor")
        k.keys.chord("VI", 4)
        self.assertEqual([n.pitch % 12 for n in k.keys.notes], [5, 9, 0])

    def test_clip_clear_fade_echo_double(self):
        s = Song("nes")
        p1, p2 = s["Pulse 1"], s["Pulse 2"]
        p1.seq("C5:4 E5:4 G5:4 C6:4", volume=12)
        p2.echo_of(p1, delay=3, volume=0.5)
        self.assertEqual([(n.step, n.length, n.pitch, n.volume) for n in p2.notes],
                         [(3, 4, 72, 6), (7, 4, 76, 6), (11, 4, 79, 6), (15, 4, 84, 6)])
        p2.clear().echo_of(p1, delay=3, volume=0.5, start=0, end=16)
        self.assertEqual(p2.notes[-1].end, 16)                 # never spills past `end`
        p2.clear().double(p1, semitones=-12, volume=0.75)
        self.assertEqual([(n.step, n.pitch, n.volume) for n in p2.notes], [(0, 60, 9), (4, 64, 9), (8, 67, 9), (12, 72, 9)])
        p1.fade(4, 12, 0, 16)
        self.assertEqual([n.volume for n in p1.notes], [4, 6, 8, 10])
        clip = p1.clip(4, 12)
        self.assertIsInstance(clip, Pattern)
        self.assertEqual([(e.start, e.pitch) for e in clip], [(0, 76), (4, 79)])
        p1.clear(4, 12)
        self.assertEqual([n.pitch for n in p1.notes], [72, 84])
        p1.clear()
        self.assertEqual(p1.notes, [])

    def test_rhythm(self):
        s = Song("studio")
        s.bass.rhythm("x-x-..X.", "A1")
        self.assertEqual([(n.step, n.length, n.pitch, n.volume) for n in s.bass.notes], [(0, 2, 33, 12), (2, 2, 33, 12), (6, 1, 33, 15)])
        s["Drums"].rhythm("x...", bars=1)
        self.assertEqual([(n.step, n.pitch) for n in s["Drums"].notes], [(0, 60), (4, 60), (8, 60), (12, 60)])


class MonoPolyTests(unittest.TestCase):
    def test_mono_trims_like_the_studio(self):
        s = Song("nes")
        t = s["Pulse 1"]
        t.note("C5", 8, at=0)
        t.note("E5", 4, at=4)                                  # cuts the earlier note
        self.assertEqual(notes_of(t), [(0, 4, 72), (4, 4, 76)])
        t.note("G5", 8, at=2)                                  # swallows the note that starts inside it
        self.assertEqual(notes_of(t), [(0, 2, 72), (2, 8, 79)])
        t.note("A5", 2, at=2)                                  # same start: replaced
        self.assertEqual(notes_of(t), [(0, 2, 72), (2, 2, 81)])

    def test_poly_keeps_overlaps_but_replaces_same_pitch(self):
        s = Song("studio")
        t = s.keys
        t.note("C4", 8, at=0).note("E4", 8, at=2).note("G4", 8, at=4)
        self.assertEqual(notes_of(t), [(0, 8, 60), (2, 8, 64), (4, 8, 67)])
        t.note("C4", 4, at=4)                                  # same pitch overlapping: earlier one is cut
        self.assertEqual(notes_of(t), [(0, 4, 60), (2, 8, 64), (4, 4, 60), (4, 8, 67)])
        t.note("E4", 16, at=0)                                 # same pitch starting inside: replaced
        self.assertEqual(notes_of(t), [(0, 4, 60), (0, 16, 64), (4, 4, 60), (4, 8, 67)])
        self.assertEqual(s.check(), [])

    def test_voice_overflow_warning(self):
        s = Song("studio")
        s.keys.chord([60, 62, 64, 65, 67, 69, 71, 72], 4)
        self.assertEqual(s.check(), [])
        s.keys.note(74, 4, at=0)
        w = s.check()
        self.assertEqual(len(w), 1)
        self.assertIn("9 notes sound at once", w[0])
        self.assertIn("8 voices", w[0])

    def test_chord_on_mono_channel(self):
        s = Song("nes")
        t = s["Pulse 1"]
        with self.assertRaises(ValueError) as cm:
            t.chord("C", 4)
        msg = str(cm.exception)
        for needle in ("monophonic", "mono='arp'", "mono='top'", "mono='root'", "spread", "C4 E4 G4"):
            self.assertIn(needle, msg)
        t.chord("C", 4, mono="top")
        self.assertEqual(notes_of(t), [(0, 4, 67)])
        t.clear().seq("[C4 E4 G4]:4 Am:4", mono="root")
        self.assertEqual(notes_of(t), [(0, 4, 60), (4, 4, 69)])
        t.clear()
        t.mono = "arp"
        t.seq("[C4 E4 G4]:4 [D4 F#4 A4]:4 [A3 C4 E4]:4")
        self.assertEqual(notes_of(t), [(0, 4, 60), (4, 4, 62), (8, 4, 57)])
        major, minor = s.instrument(t.notes[0].instrument), s.instrument(t.notes[2].instrument)
        self.assertEqual(t.notes[1].instrument, major.id)      # same chord shape -> same instrument
        self.assertEqual(major.arpeggio, [0, 0, 4, 4, 7, 7])
        self.assertEqual(minor.arpeggio, [0, 0, 3, 3, 7, 7])
        self.assertEqual(major.name, "Lead arp 0-4-7")
        self.assertEqual(major.duty, s.instrument("Lead").duty)
        self.assertEqual(s.check(), [])
        d = Song("nes", mono="top")                            # song-wide default
        d["Pulse 2"].chord("C", 4)
        self.assertEqual(notes_of(d["Pulse 2"]), [(0, 4, 67)])
        with self.assertRaises(ValueError):
            t.set(mono="nope")

    def test_spread_over_mono_tracks(self):
        s = Song("nes")
        s.spread("[C4 E4 G4]:4 [D4 F4]:4", ["Pulse 1", "Pulse 2", "Triangle"])
        self.assertEqual(notes_of(s["Pulse 1"]), [(0, 4, 67), (4, 4, 65)])
        self.assertEqual(notes_of(s["Pulse 2"]), [(0, 4, 64), (4, 4, 62)])
        self.assertEqual(notes_of(s["Triangle"]), [(0, 4, 60)])
        self.assertEqual(s["Pulse 1"].cursor, 8)


class HarmonyHelpersTests(unittest.TestCase):
    def test_comp_sustained_and_voice_led(self):
        s = Song("studio")
        s.pad.comp("Am F C G")
        self.assertEqual(len(s.pad.notes), 12)
        self.assertEqual(sorted(set(n.step for n in s.pad.notes)), [0, 16, 32, 48])
        self.assertTrue(all(n.length == 16 for n in s.pad.notes))
        self.assertEqual([c for _, c in s.harmony()], ["Am", "F", "C", "G"])
        spans = [max(n.pitch for n in s.pad.notes if n.step == st) - min(n.pitch for n in s.pad.notes if n.step == st) for st in (0, 16, 32, 48)]
        self.assertTrue(all(sp <= 12 for sp in spans))
        self.assertEqual(s.pad.cursor, 64)

    def test_comp_rhythm_lengths_and_volumes(self):
        s = Song("studio")
        s.chords.comp("C:8 G:8", rhythm="X-.o", volume=10, voicing="close")
        got = sorted(set((n.step, n.length, n.volume) for n in s.chords.notes))
        self.assertEqual(got, [(0, 2, 10), (3, 1, 4), (4, 2, 10), (7, 1, 4), (8, 2, 10), (11, 1, 4), (12, 2, 10), (15, 1, 4)])
        self.assertEqual(sorted(set(n.pitch for n in s.chords.notes if n.step < 8)), [60, 64, 67])
        self.assertEqual(sorted(set(n.pitch for n in s.chords.notes if n.step >= 8)), [67, 71, 74])
        s.keys.comp("Cmaj7", each="2bar", voicing="drop2", octave=4)
        self.assertEqual(notes_of(s.keys), [(0, 32, 55), (0, 32, 60), (0, 32, 64), (0, 32, 71)])
        s.pad.comp("C G", each=8, repeat=2, gate=0.5)
        self.assertEqual(sorted(set((n.step, n.length) for n in s.pad.notes)), [(0, 4), (8, 4), (16, 4), (24, 4)])

    def test_comp_roman_needs_key(self):
        s = Song("studio")
        with self.assertRaises(ValueError) as cm:
            s.pad.comp("I V vi IV")
        self.assertIn("key", str(cm.exception))
        k = Song("studio", key="G major")
        k.pad.comp("I V vi IV")
        self.assertEqual([c for _, c in k.harmony()], ["G", "D", "Em", "C"])
        self.assertEqual(k.progression("ii V I").symbols, ["Am", "D", "G"])

    def test_comp_pattern_matches_comp(self):
        s = Song("studio")
        p = s.comp_pattern("Am F", rhythm="x--x--x-", track="Chords")
        s.chords.comp("Am F", rhythm="x--x--x-")
        self.assertEqual([(e.start, e.length, e.pitch) for e in p], notes_of(s.chords))

    def test_arp_patterns(self):
        s = Song("studio")
        t = s.arp
        t.arp("C", pattern="up", rate=2, each=8)
        self.assertEqual(notes_of(t), [(0, 2, 60), (2, 2, 64), (4, 2, 67), (6, 2, 60)])
        t.clear().arp("C", pattern="down", rate=2, each=8, at=0)
        self.assertEqual([n.pitch for n in t.notes], [67, 64, 60, 67])
        t.clear().arp("C", pattern="updown", rate=1, each=8, at=0, octaves=2)
        self.assertEqual([n.pitch for n in t.notes], [60, 64, 67, 72, 76, 79, 76, 72])
        t.clear().arp("C", pattern=[0, 2, 1, 3], rate=2, each=8, at=0)
        self.assertEqual([n.pitch for n in t.notes], [60, 67, 64, 72])
        t.clear().arp("C G", pattern="up", rate=4, each=8, at=0, gate=0.5, octave=5)
        self.assertEqual(notes_of(t), [(0, 2, 72), (4, 2, 76), (8, 2, 79), (12, 2, 83)])
        t.clear().arp("C", pattern="random", rate=1, each=16, at=0, seed=3)
        first = [n.pitch for n in t.notes]
        t.clear().arp("C", pattern="random", rate=1, each=16, at=0, seed=3)
        self.assertEqual(first, [n.pitch for n in t.notes])
        self.assertTrue(set(first) <= {60, 64, 67})
        t.clear().arp("C", rate=2, each=16, at=0, length=6)   # ringing notes are cut at the end of the arp
        self.assertEqual(max(n.end for n in t.notes), 16)
        self.assertEqual(t.notes[0].length, 6)
        t.clear().arp("C F", rate=4, each=8, at=0, voicing="lead", lo="C4", hi="A4")
        self.assertEqual([n.pitch for n in t.notes], [60, 64, 60, 65])
        with self.assertRaises(ValueError) as cm:
            t.arp("C", pattern="sideways")
        self.assertIn("updown", str(cm.exception))

    def test_bass_styles(self):
        s = Song("studio")
        b = s.bass
        b.bass("C G")
        self.assertEqual(notes_of(b), [(0, 16, 36), (16, 16, 43)])
        b.clear().bass("C", style="octave", at=0)
        self.assertEqual(notes_of(b), [(k * 2, 2, 36 + 12 * (k % 2)) for k in range(8)])
        b.clear().bass("C", style="fifth", at=0)
        self.assertEqual(notes_of(b), [(0, 4, 36), (4, 4, 43), (8, 4, 36), (12, 4, 43)])
        b.clear().bass("Am", style="arp", at=0)
        self.assertEqual([n.pitch for n in b.notes], [45, 52, 57, 52])
        b.clear().bass("C F", style="walking", at=0)
        self.assertEqual([n.pitch for n in b.notes], [36, 40, 43, 42, 41, 45, 48, 37])        # chromatic approach notes on beat 4
        self.assertEqual([n.step for n in b.notes], list(range(0, 32, 4)))
        b.clear().bass("C/E Bdim", style="fifth", at=0, rhythm="x-------")
        self.assertEqual([n.pitch for n in b.notes], [40, 47, 47, 53])     # slash bass; diminished fifth
        b.clear().bass("C", rhythm="x--x--x-", at=0, each=8, volume=10)
        self.assertEqual([(n.step, n.length, n.volume) for n in b.notes], [(0, 3, 8), (3, 3, 8), (6, 2, 8)])
        with self.assertRaises(ValueError) as cm:
            b.bass("C", style="funky")
        self.assertIn("walking", str(cm.exception))
        n = Song("nes")
        n["Pulse 1"].bass("C", octave=1)                       # below the pulse range: lifted into it
        self.assertGreaterEqual(n["Pulse 1"].notes[0].pitch, 33)
        self.assertEqual(n.check(), [])


class InstrumentTests(unittest.TestCase):
    def test_lookup(self):
        s = Song("nes")
        self.assertEqual(s.instrument("Lead").id, 1)
        self.assertEqual(s.instrument("lead 25%").id, 2)
        self.assertEqual(s.instrument("NoiseHat").name, "Noise Hat")
        self.assertEqual(s.instrument(9).name, "Triangle Bass")
        self.assertIsInstance(s.instrument(1), Instrument)
        with self.assertRaises(KeyError) as cm:
            s.instrument("Strings")
        self.assertIn("Triangle Bass", str(cm.exception))
        with self.assertRaises(KeyError):
            s.instrument(99)
        self.assertIn("Noise Kick", s.instrument_names("noise"))
        self.assertNotIn("Lead", s.instrument_names("noise"))

    def test_new_instrument_fields_map_to_json(self):
        s = Song("nes")
        i = s.new_instrument("Mine", base="Lead", attack_ms=5, decay_ms=200, sustain=0.4, release_ms=90, duty=1,
                             duty_seq=[0, 1, 2], arpeggio=[0, 4, 7], vibrato_depth=0.5, vibrato_rate=7,
                             vibrato_delay_ms=100, slide=-1.5, noise_short=True, pulse_width=30, pwm_depth=10,
                             pwm_rate=0.5, default_note="C5", wave="saw", wave_data=[0, 15, 0, 15])
        self.assertEqual(i.id, 21)
        d = i.data
        exp = {"name": "Mine", "for": "pulse", "attackMs": 5, "decayMs": 200, "sustain": 0.4, "releaseMs": 90, "duty": 1,
               "dutySeq": [0, 1, 2], "arpeggio": [0, 4, 7], "vibratoDepth": 0.5, "vibratoRate": 7, "vibratoDelayMs": 100,
               "slideSemisPerFrame": -1.5, "noiseShort": True, "pulseWidth": 30, "pwmDepth": 10, "pwmRate": 0.5,
               "defaultNote": 72, "wave": "saw", "waveData": [0, 15, 0, 15]}
        for k, v in exp.items():
            self.assertEqual(d[k], v, k)
        self.assertEqual((i.attack_ms, i.slide, i.default_note, i.kind), (5, -1.5, 72, "pulse"))
        self.assertEqual(s.instrument("Lead").data, console("nes").instruments[0])     # base untouched
        self.assertIs(s.instrument("Mine"), i)
        self.assertEqual(set(chiptune.INSTRUMENT_FIELDS.values()) - set(d),
                         {"noisePeriod", "fm", "filter", "distortion", "envelopeCurve", "unison", "subLevel", "glideMs", "dx", "analog",
                          "drum", "sample"} - set(d))
        json.dumps(s.to_dict())

    def test_int_fields_stay_ints(self):
        s = Song("nes")
        i = s.new_instrument("X", base="Lead", attack_ms=5.0, decay_ms=10.4, duty=2.0, sustain=1)
        self.assertIs(type(i.data["attackMs"]), int)
        self.assertEqual(i.data["decayMs"], 10)
        self.assertIs(type(i.data["duty"]), int)

    def test_fm_patch(self):
        s = Song("genesis")
        i = s.new_instrument("Bell 2", base="FM Bell", fm=dict(algorithm=4, feedback=3, operators=[
            dict(multiple=1, level=20, attack_ms=0, decay_ms=500, sustain=0.2, release_ms=300, detune_cents=3),
            dict(multiple=3.5, level=0)]))
        fm = i.data["fm"]
        self.assertEqual((fm["algorithm"], fm["feedback"], len(fm["operators"])), (4, 3, 2))
        self.assertEqual(fm["operators"][0], {"multiple": 1, "level": 20, "attackMs": 0, "decayMs": 500, "sustain": 0.2,
                                              "releaseMs": 300, "detuneCents": 3})
        self.assertEqual(fm["operators"][1]["multiple"], 3.5)
        self.assertEqual(fm["operators"][1]["decayMs"], 400)   # studio default
        for bad in (dict(algorithm=9), dict(feedback=8), dict(colour=1), dict(operators=[dict(volume=1)]),
                    dict(operators=[{}] * 5), dict(operators=[dict(level=200)]), "x"):
            with self.assertRaises(ValueError):
                s.new_instrument("Bad %r" % (bad,), base="FM Bell", fm=bad)

    def test_errors(self):
        s = Song("nes")
        with self.assertRaises(ValueError) as cm:
            s.new_instrument("Y", base="Lead", atack_ms=5)
        self.assertIn("attack_ms", str(cm.exception))          # did-you-mean + valid list
        self.assertIn("vibrato_depth", str(cm.exception))
        self.assertIsNone(s._find_instrument("Y"))             # nothing half-created
        with self.assertRaises(ValueError) as cm:
            s.new_instrument("Lead", base="Lead")
        self.assertIn("already exists", str(cm.exception))
        with self.assertRaises(KeyError):
            s.new_instrument("Z", base="Nope")
        with self.assertRaises(ValueError):
            s.new_instrument("Z", base="Lead", sustain=2)
        with self.assertRaises(AttributeError):
            s.instrument("Lead").id = 5
        with self.assertRaises(AttributeError):
            s.instrument("Lead").colour
        i = s.instrument("Lead")
        i.update(decay_ms=99, arpeggio=None)
        self.assertEqual(i.decay_ms, 99)
        i.arpeggio = Chord("Am")
        self.assertEqual(i.arpeggio, [0, 0, 3, 3, 7, 7])
        scratch = s.new_instrument("Scratch", kind="noise", decay_ms=50, sustain=0, default_note=90)
        self.assertEqual((scratch.kind, scratch.is_drum), ("noise", True))

    def test_arp_instrument(self):
        s = Song("nes")
        a = s.arp_instrument("Am", base="Pluck")
        self.assertEqual((a.name, a.arpeggio, a.kind), ("Pluck arp 0-3-7", [0, 0, 3, 3, 7, 7], "pulse"))
        self.assertIs(s.arp_instrument("Dm", base="Pluck"), a)
        self.assertEqual(s.arp_instrument(["C4", "E4", "G4", "C5"], base="Lead", frames=1).arpeggio, [0, 4, 7, 12])
        self.assertEqual(s.arp_instrument("C", base="Lead", name="Maj").name, "Maj")
        with self.assertRaises(ValueError):
            s.arp_instrument("C", base=None)
        with self.assertRaises(TypeError):                     # base is required
            s.arp_instrument("C")


class SerialisationTests(unittest.TestCase):
    def test_to_dict_shape(self):
        s = Song("nes", name="T", bpm=140)
        s["Pulse 1"].seq("C5:4 E5:4:v9:iPluck")
        d = s.to_dict()
        self.assertEqual(list(d), ["name", "consoleId", "bpm", "stepsPerBeat", "lengthSteps", "loop", "echoEnabled", "channels", "instruments"])
        self.assertEqual((d["name"], d["consoleId"], d["bpm"], d["stepsPerBeat"], d["lengthSteps"], d["loop"], d["echoEnabled"]),
                         ("T", "nes", 140, 4, 16, True, False))
        self.assertIs(type(d["bpm"]), int)
        self.assertEqual(len(d["channels"]), 5)
        ch = d["channels"][0]
        self.assertEqual(list(ch), ["name", "instrument", "volume", "pan", "muted", "notes"])
        self.assertEqual(ch["notes"], [{"step": 0, "length": 4, "pitch": 72, "volume": 15},
                                       {"step": 4, "length": 4, "pitch": 76, "volume": 9, "instrument": 4}])
        self.assertEqual(d["instruments"], console("nes").instruments)
        s.script = "print('hi')"
        self.assertEqual(s.to_dict()["script"], "print('hi')")
        self.assertEqual(json.loads(s.to_json()), s.to_dict())

    def test_roundtrip_own_song(self):
        s = Song("studio", name="RT", bpm=97.5, key="A minor")
        s.pad.comp("Am F C G")
        s.drums(kick="x...x...", hat="x.x.x.x.", bars=4)
        s.new_instrument("Mine", base="Kick", slide=-3)
        s.lead.set(volume=0.5, pan=-0.3)
        again = Song.from_dict(json.loads(s.to_json()))
        self.assertEqual(again.to_dict(), s.to_dict())
        self.assertEqual(again.bpm, 97.5)
        self.assertEqual(s.copy().to_dict(), s.to_dict())
        c = s.copy()
        c.lead.note("C4")
        self.assertEqual(len(s.lead.notes), 0)

    def test_roundtrip_pixel_crusade(self):
        if not os.path.isfile(PIXEL_CRUSADE):
            self.skipTest("songs/Pixel Crusade.chiptune.json not present")
        with open(PIXEL_CRUSADE, "r", encoding="utf-8-sig") as f:
            original = json.load(f)
        s = Song.from_file(PIXEL_CRUSADE)
        self.assertEqual(s.to_dict(), original)
        self.assertEqual((s.name, s.console.id, s.length_steps), ("Pixel Crusade", "nes", original["lengthSteps"]))
        self.assertEqual(s.note_count, sum(len(c["notes"]) for c in original["channels"]))
        self.assertEqual(s.check(), [])
        self.assertIn("Pixel Crusade", s.summary())

    def test_roundtrip_cli_examples_for_every_console(self):
        if find_cli() is None:
            self.skipTest("chiptune-cli not built")
        with tempfile.TemporaryDirectory() as d:
            for con in consoles():
                path = os.path.join(d, con.id + ".chiptune.json")
                code, out, err = cli("example", con.id, path)
                self.assertEqual(code, 0, err)
                with open(path, "r", encoding="utf-8-sig") as f:
                    original = json.load(f)
                s = Song.from_file(path)
                self.assertEqual(s.to_dict(), original, con.id)
                self.assertEqual(s.check(), [], con.id)

    def test_save_and_cli_render(self):
        s = Song("studio", name="Render Me")
        s.pad.comp("Am F")
        s.drums(kick="x...x...x...x...", snare="....x.......x...", bars=2)
        with tempfile.TemporaryDirectory() as d:
            path = s.save(os.path.join(d, "sub", "x.chiptune.json"))
            self.assertTrue(os.path.isfile(path))
            self.assertEqual(Song.from_file(path).to_dict(), s.to_dict())
            if find_cli() is None:
                self.skipTest("chiptune-cli not built")
            code, out, err = cli("info", path)
            self.assertEqual(code, 0, err)
            info = json.loads(out)
            self.assertEqual((info["name"], info["noteCount"], info["consoleId"]), ("Render Me", s.note_count, "studio"))
            self.assertTrue(info["render"]["allSamplesFinite"])
            self.assertGreater(info["render"]["peak"], 0.02)
            wav = os.path.join(d, "x.wav")
            code, out, err = cli("render", path, wav)
            self.assertEqual(code, 0, err)
            self.assertGreater(os.path.getsize(wav), 100000)

    def test_from_dict_is_forgiving(self):
        d = {"Name": "Caps", "ConsoleId": "gb", "Bpm": 100, "Channels": [{"Name": "Pulse 1", "Instrument": 1, "Notes": [{"Step": 0, "Pitch": 60}]}],
             "Instruments": [{"Id": 1, "Name": "Lead", "For": "pulse", "AttackMs": 3, "fm": None}]}
        s = Song.from_dict(d)
        self.assertEqual((s.name, s.console.id, s.bpm, len(s.tracks)), ("Caps", "gb", 100, 4))
        self.assertEqual(notes_of(s.tracks[0]), [(0, 1, 60)])
        self.assertEqual(s.instrument("Lead").attack_ms, 3)
        self.assertEqual(s.to_dict()["instruments"][0], {"id": 1, "name": "Lead", "for": "pulse", "attackMs": 3})
        self.assertEqual(s.length_steps, 64)
        with self.assertRaises(ValueError):
            Song.from_dict([1, 2])
        with self.assertRaises(ValueError):
            Song.from_dict({"consoleId": "gb", "channels": [{}] * 9})


class CheckAndInspectTests(unittest.TestCase):
    def test_empty_song(self):
        self.assertEqual(Song("nes").check(), ["the song has no notes"])

    def test_range_warning(self):
        s = Song("nes")
        s["Pulse 1"].note("C1", 4)
        s["Pulse 1"].note("C5", 4)
        w = s.check()
        self.assertEqual(len(w), 1)
        for needle in ("Pulse 1", "1 note(s) outside", "A1..C8", "C1 at step 0"):
            self.assertIn(needle, w[0])

    def test_instrument_warnings(self):
        s = Song("nes")
        s["Pulse 1"].note("C5", 4, instrument="Noise Hat")
        w = s.check()
        self.assertEqual(len(w), 1)
        self.assertIn("designed for 'noise'", w[0])
        self.assertIn("Lead 25%", w[0])                        # lists what fits
        t = Song("nes")
        t["Triangle"].instrument = "Lead"
        self.assertEqual(t.check(), ["the song has no notes"])   # no notes: nothing to complain about
        t["Triangle"].note("C3", 4)
        self.assertIn("designed for 'pulse'", t.check()[0])
        u = Song.from_dict({"consoleId": "nes", "channels": [{"instrument": 77, "notes": [{"step": 0, "pitch": 60}]}], "instruments": []})
        self.assertIn("instrument id 77", u.check()[0])
        st = Song("studio")
        st.lead.note("C5", 4, instrument="Kick")               # studio: any instrument on any track
        self.assertEqual(st.check(), [])

    def test_silent_warnings(self):
        s = Song("studio")
        s.lead.note("C5", 4, volume=0)
        s.bass.note("C2", 4)
        s.bass.volume = 0
        w = s.check()
        self.assertTrue(any("volume 0 (silent)" in x for x in w))
        self.assertTrue(any("track volume is 0" in x for x in w))

    def test_stats_summary_ascii(self):
        s = Song("studio", name="Look", key="C major")
        s.lead.seq("C5:4 E5:4 G5:8")
        s.keys.chord("C", 16)
        s.drums(kick="x...x...x...x...", hat="..x...x...x...x.")
        st = s.lead.stats()
        self.assertEqual((st["notes"], st["lowest"], st["highest"], st["max_voices"], st["first_step"], st["last_step"], st["busy"]),
                         (3, 72, 79, 1, 0, 16, 1.0))
        self.assertEqual(s.keys.stats()["max_voices"], 3)
        self.assertEqual(s.pad.stats()["notes"], 0)
        text = s.summary()
        for needle in ('"Look"', "studio", "120 bpm", "1 bars", "Lead", "C5..G5", "3/8", "chords per bar", "| C ", "warnings: none", "declared: C major"):
            self.assertIn(needle, text)
        roll = s.lead.ascii()
        self.assertIn("G5 |........#=======|", roll)
        self.assertIn("C5 |#===............|", roll)
        self.assertLess(roll.index("G5 |"), roll.index("C5 |"))   # high notes on top
        grid = s["Drums"].ascii()
        self.assertIn("Kick C4 |#...#...#...#...|", grid)
        self.assertIn("no notes", s.pad.ascii())
        self.assertIn("Lead", s.ascii())
        self.assertIn("bars 2-3", Song("studio", bars=8).lead.ascii(bars=2, start_bar=2))

    def test_harmony_and_key(self):
        s = Song("studio")
        s.pad.comp("Am F C G Dm7:8 G7:8 Cmaj7")
        s.bass.bass("Am F C G Dm7:8 G7:8 Cmaj7")
        chords = [c for _, c in s.harmony()]
        self.assertEqual(chords[:4] + chords[5:], ["Am", "F", "C", "G", "Cmaj7"])
        self.assertEqual([c for _, c in s.harmony(per=8)][8:10], ["Dm7", "G7"])
        self.assertEqual(s.harmony(per="beat")[0], (0, "Am"))
        self.assertEqual(s.harmony(tracks=["Bass"])[0][1], "A")
        self.assertIn(s.detect_key()[0], ("C major", "A minor"))
        self.assertEqual(Song("studio").harmony()[0], (0, None))
        n = Song("nes")
        n["Pulse 2"].set(mono="arp").comp("C Am")              # arpeggio instruments count as chords
        n["Noise"].rhythm("x.x.x.x.", bars=2)                  # drums are ignored
        self.assertEqual([c for _, c in n.harmony()], ["C", "Am"])
        with self.assertRaises(ValueError):
            s.harmony(per=0)


if __name__ == "__main__":
    unittest.main()
