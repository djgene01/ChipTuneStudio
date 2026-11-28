import unittest

from chiptune import (SCALES, Chord, Progression, Scale, chord, detect_chord, detect_key, fit_range, freq, interval,
                      invert, note, note_name, pc_name, pitch_class, progression, roman, scale, transpose, voice_lead,
                      voicing)


class NoteTests(unittest.TestCase):
    def test_names_to_midi(self):
        self.assertEqual(note("C4"), 60)
        self.assertEqual(note("A4"), 69)
        self.assertEqual(note("C-1"), 0)
        self.assertEqual(note("G9"), 127)
        self.assertEqual(note("F#3"), 54)
        self.assertEqual(note("Gb3"), 54)
        self.assertEqual(note("Bb2"), 46)
        self.assertEqual(note("bb2"), 46)
        self.assertEqual(note("c#5"), 73)
        self.assertEqual(note("E#4"), note("F4"))
        self.assertEqual(note("Cb4"), 59)
        self.assertEqual(note("C##4"), 62)
        self.assertEqual(note(" D4 "), 62)

    def test_numbers(self):
        self.assertEqual(note(64), 64)
        self.assertEqual(note(64.0), 64)
        self.assertEqual(note("64"), 64)

    def test_errors(self):
        for bad in ("H4", "C", "", "4C", None, 3.5, "Csharp4"):
            with self.assertRaises((ValueError, TypeError)):
                note(bad)
        with self.assertRaises(ValueError) as cm:
            note("X9")
        self.assertIn("C4", str(cm.exception))
        with self.assertRaises(ValueError):
            note(128)
        with self.assertRaises(ValueError):
            note("C10")
        with self.assertRaises(TypeError):
            note(True)

    def test_note_name_roundtrip(self):
        for p in range(128):
            self.assertEqual(note(note_name(p)), p)
            self.assertEqual(note(note_name(p, flats=True)), p)
        self.assertEqual(note_name(61), "C#4")
        self.assertEqual(note_name(61, flats=True), "Db4")
        self.assertEqual(note_name(0), "C-1")

    def test_pitch_class_interval_misc(self):
        self.assertEqual(pitch_class("C"), 0)
        self.assertEqual(pitch_class("F#"), 6)
        self.assertEqual(pitch_class("Bb"), 10)
        self.assertEqual(pitch_class("A3"), 9)
        self.assertEqual(pitch_class(61), 1)
        self.assertEqual(pc_name(10), "A#")
        self.assertEqual(pc_name(10, flats=True), "Bb")
        self.assertEqual(interval("P5"), 7)
        self.assertEqual(interval("m3"), 3)
        self.assertEqual(interval("octave"), 12)
        with self.assertRaises(ValueError):
            interval("Z9")
        self.assertEqual(transpose("C4", 7), 67)
        self.assertEqual(transpose(["C4", "E4"], 12), [72, 76])
        self.assertAlmostEqual(freq("A4"), 440.0)
        self.assertAlmostEqual(freq("A5"), 880.0)


class ScaleTests(unittest.TestCase):
    def test_construction_forms(self):
        self.assertEqual(Scale("A", "minor"), Scale("A minor"))
        self.assertEqual(Scale("Am"), Scale("A minor"))
        self.assertEqual(Scale("C"), Scale("C major"))
        self.assertEqual(scale("F# dorian").root, 6)
        self.assertEqual(Scale("D", "harmonic minor").intervals, SCALES["harmonic_minor"])
        self.assertEqual(Scale("C ionian"), Scale("C major"))
        self.assertEqual(Scale("A aeolian"), Scale("A minor"))
        self.assertEqual(Scale("Bb major").name, "Bb major")
        with self.assertRaises(ValueError) as cm:
            Scale("C", "bogus")
        self.assertIn("dorian", str(cm.exception))

    def test_all_required_modes_exist(self):
        for m in ("major", "minor", "harmonic_minor", "melodic_minor", "dorian", "phrygian", "lydian", "mixolydian",
                  "locrian", "major_pentatonic", "minor_pentatonic", "blues", "whole_tone", "chromatic"):
            self.assertIn(m, SCALES)
            self.assertEqual(SCALES[m][0], 0)
            self.assertEqual(sorted(set(SCALES[m])), SCALES[m])

    def test_degrees(self):
        c = Scale("C major")
        self.assertEqual([c.degree(d) for d in range(1, 9)], [60, 62, 64, 65, 67, 69, 71, 72])
        self.assertEqual(c.degree(0), 59)
        self.assertEqual(c.degree(-6), 48)
        self.assertEqual(c.degree(15), 84)
        self.assertEqual(c.degree(1, octave=2), 36)
        self.assertEqual(c.degree("b3"), 63)
        self.assertEqual(c.degree("#4"), 66)
        self.assertEqual(c.degrees("1 3 5 8"), [60, 64, 67, 72])
        am = Scale("A minor")
        self.assertEqual(am.degree(1), 69)
        self.assertEqual(am.degree(3), 72)
        penta = Scale("A minor pentatonic")
        self.assertEqual([penta.degree(d) for d in range(1, 7)], [69, 72, 74, 76, 79, 81])

    def test_contains_snap_step(self):
        c = Scale("C major")
        self.assertTrue(c.contains("E4"))
        self.assertFalse(c.contains("Eb4"))
        self.assertIn(64, c)
        self.assertEqual(c.snap(61), 60)              # tie goes down
        self.assertEqual(c.snap(61, "up"), 62)
        self.assertEqual(c.snap(66, "down"), 65)
        self.assertEqual(c.snap(64), 64)
        self.assertEqual(c.step(60, 2), 64)
        self.assertEqual(c.step(64, 2), 67)
        self.assertEqual(c.step(60, -1), 59)
        self.assertEqual(c.step(71, 1), 72)
        self.assertEqual(c.step([60, 64, 67], 1), [62, 65, 69])
        self.assertEqual(c.pitches("C4", "C5"), [60, 62, 64, 65, 67, 69, 71, 72])
        for p in range(24, 100):
            if c.contains(p):
                self.assertEqual(c.from_index(c.index(p)), p)

    def test_diatonic_chords_and_relative(self):
        c = Scale("C major")
        self.assertEqual(c.chord(1), [60, 64, 67])
        self.assertEqual(c.chord(2), [62, 65, 69])
        self.assertEqual(c.chord(5, size=4), [67, 71, 74, 77])
        self.assertEqual([c.chord_name(d) for d in range(1, 8)], ["C", "Dm", "Em", "F", "G", "Am", "Bdim"])
        self.assertEqual(c.chord_name(5, 4), "G7")
        self.assertEqual(c.relative(), Scale("A minor"))
        self.assertEqual(Scale("A minor").relative(), Scale("C major"))
        self.assertEqual(Scale("C major").note_names(), ["C", "D", "E", "F", "G", "A", "B"])
        self.assertEqual(Scale("F major").note_names()[3], "Bb")


class ChordTests(unittest.TestCase):
    CASES = {
        "C": [0, 4, 7], "Cm": [0, 3, 7], "Cmin": [0, 3, 7], "C-": [0, 3, 7], "Cmaj": [0, 4, 7], "CM": [0, 4, 7],
        "C7": [0, 4, 7, 10], "Cmaj7": [0, 4, 7, 11], "CM7": [0, 4, 7, 11], "Cm7": [0, 3, 7, 10],
        "Cdim": [0, 3, 6], "C°": [0, 3, 6], "Cdim7": [0, 3, 6, 9], "Cm7b5": [0, 3, 6, 10], "Cø": [0, 3, 6, 10],
        "Caug": [0, 4, 8], "C+": [0, 4, 8], "Csus4": [0, 5, 7], "Csus2": [0, 2, 7], "Csus": [0, 5, 7],
        "C5": [0, 7], "C6": [0, 4, 7, 9], "Cm6": [0, 3, 7, 9], "C9": [0, 4, 7, 10, 14], "Cm9": [0, 3, 7, 10, 14],
        "Cmaj9": [0, 4, 7, 11, 14], "C11": [0, 4, 7, 10, 14, 17], "C13": [0, 4, 7, 10, 14, 21],
        "Cadd9": [0, 4, 7, 14], "Cmadd9": [0, 3, 7, 14], "C6/9": [0, 4, 7, 9, 14], "C69": [0, 4, 7, 9, 14],
        "C7sus4": [0, 5, 7, 10], "C7b9": [0, 4, 7, 10, 13], "C7#9": [0, 4, 7, 10, 15], "C7#11": [0, 4, 7, 10, 18],
        "C7b5": [0, 4, 6, 10], "C7#5": [0, 4, 8, 10], "CmMaj7": [0, 3, 7, 11], "Cm(maj7)": [0, 3, 7, 11],
        "Cdom7": [0, 4, 7, 10], "C7no5": [0, 4, 10], "Cadd11": [0, 4, 7, 17], "Cmaj7#11": [0, 4, 7, 11, 18],
    }

    def test_qualities(self):
        for sym, ivs in self.CASES.items():
            self.assertEqual(list(Chord(sym).intervals), ivs, sym)

    def test_roots_and_examples_from_spec(self):
        self.assertEqual(chord("C"), [60, 64, 67])
        self.assertEqual(chord("Am7"), [69, 72, 76, 79])
        self.assertEqual(chord("F#m7b5"), [66, 69, 72, 76])
        self.assertEqual(chord("Gsus4"), [67, 72, 74])
        self.assertEqual(chord("Dadd9"), [62, 66, 69, 76])
        self.assertEqual(chord("Bbmaj7/D"), [62, 70, 77, 81])
        self.assertEqual(chord("C5"), [60, 67])
        self.assertEqual(Chord("Bb").root, 10)
        self.assertEqual(Chord("Ebm").root, 3)
        self.assertEqual(Chord("C#m7").pcs, [1, 4, 8, 11])
        self.assertEqual(chord("C", octave=2), [36, 40, 43])

    def test_slash_bass(self):
        self.assertEqual(Chord("C/E").bass, 4)
        self.assertEqual(chord("C/E"), [52, 60, 67])           # E moved below, not doubled
        self.assertEqual(chord("C/Bb"), [58, 60, 64, 67])      # non-chord bass is added
        self.assertEqual(Chord("C/E").root_pitch(2), 40)
        self.assertEqual(Chord("C").root_pitch(2), 36)
        self.assertEqual(Chord("C6/9").bass, None)

    def test_inversions_and_voicings(self):
        self.assertEqual(chord("C", inversion=1), [64, 67, 72])
        self.assertEqual(chord("C", inversion=2), [67, 72, 76])
        self.assertEqual(chord("C", inversion=-1), [55, 60, 64])
        self.assertEqual(invert([60, 64, 67], 3), [72, 76, 79])
        self.assertEqual(chord("C", voicing="open"), [60, 67, 76])
        self.assertEqual(chord("Cmaj7", voicing="drop2"), [55, 60, 64, 71])
        self.assertEqual(chord("Cmaj7", voicing="drop3"), [52, 60, 67, 71])
        self.assertEqual(chord("Cmaj7", voicing="shell"), [60, 64, 71])
        self.assertEqual(chord("C", voicing="power"), [60, 67, 72])
        self.assertEqual(voicing([60, 64, 67], "spread"), [60, 67, 76])
        with self.assertRaises(ValueError) as cm:
            chord("C", voicing="weird")
        self.assertIn("drop2", str(cm.exception))

    def test_fit_range(self):
        self.assertEqual(fit_range([36, 40, 43], 60, 72), [60, 64, 67])
        self.assertEqual(fit_range([84, 88, 91], 48, 67), [60, 64, 67])
        self.assertEqual(chord("C", lo="C5", hi="C6"), [72, 76, 79])
        for p in fit_range(chord("Cmaj9"), 55, 67):
            self.assertTrue(55 <= p <= 67)
        with self.assertRaises(ValueError):
            fit_range([60, 64], 60, 65)

    def test_tone_transpose_arpeggio_equality(self):
        c = Chord("Dm7")
        self.assertEqual([c.tone(k, 2) for k in range(5)], [38, 41, 45, 48, 50])
        self.assertEqual(c.transpose(2).symbol, "Em7")
        self.assertEqual(Chord("Bb/D").transpose(2).symbol, "C/E")
        self.assertEqual(Chord("Am").arpeggio(), [0, 0, 3, 3, 7, 7])
        self.assertEqual(Chord("C").arpeggio(frames=1, octave_up=True), [0, 4, 7, 12])
        self.assertEqual(Chord("Am"), Chord("Amin"))
        self.assertTrue(Chord("Am").is_minor)
        self.assertFalse(Chord("A7").is_minor)
        self.assertEqual(str(Chord("G7")), "G7")

    def test_errors_explain(self):
        for bad in ("Hm", "Cxyz", "", "C7b", "m7"):
            with self.assertRaises(ValueError) as cm:
                Chord(bad)
            self.assertIn("Am", str(cm.exception))


class ProgressionTests(unittest.TestCase):
    def test_roman_major(self):
        exp = {"I": "C", "ii": "Dm", "iii": "Em", "IV": "F", "V": "G", "vi": "Am", "vii°": "Bdim", "V7": "G7",
               "ii7": "Dm7", "Imaj7": "Cmaj7", "bVII": "Bb", "bIII": "Eb", "iv": "Fm", "IVsus4": "Fsus4",
               "viiø7": "Bm7b5", "V7/V": "D7", "V/vi": "E", "#iv°": "F#dim", "III+": "Eaug", "bII": "Db"}
        for num, sym in exp.items():
            self.assertEqual(roman(num, "C major"), Chord(sym), num)

    def test_roman_minor(self):
        exp = {"i": "Am", "iv": "Dm", "v": "Em", "V": "E", "V7": "E7", "III": "C", "VI": "F", "VII": "G",
               "bVII": "G", "bVI": "F", "bIII": "C", "ii°": "Bdim", "bII": "Bb", "i7": "Am7"}
        for num, sym in exp.items():
            self.assertEqual(roman(num, "A minor"), Chord(sym), num)

    def test_roman_other_keys(self):
        self.assertEqual(roman("IV", "G major").symbol, "C")
        self.assertEqual(roman("V", "F major").symbol, "C")
        self.assertEqual(roman("IV", "F major").symbol, "Bb")
        self.assertEqual(roman("VI", "E minor").symbol, "C")
        with self.assertRaises(ValueError):
            roman("X", "C major")

    def test_progression_parsing(self):
        p = progression("I V vi IV", key="C major")
        self.assertEqual(p.symbols, ["C", "G", "Am", "F"])
        self.assertEqual(len(p), 4)
        self.assertEqual(progression("Am | F | C G").symbols, ["Am", "F", "C", "G"])
        mixed = progression("i VI Bb V7", key="A minor")
        self.assertEqual(mixed.symbols, ["Am", "F", "Bb", "E7"])
        timed = progression("Am:8 F:8 C:1bar G")
        self.assertEqual([l for _, l in timed.items], ["8", "8", "1bar", None])
        self.assertEqual(progression(["Am", Chord("F")]).symbols, ["Am", "F"])
        self.assertEqual(progression("Am F").transpose(2).symbols, ["Bm", "G"])
        self.assertIsInstance(p, Progression)
        with self.assertRaises(ValueError) as cm:
            progression("I IV V")
        self.assertIn("key", str(cm.exception))
        with self.assertRaises(ValueError):
            progression("")

    def test_voice_leading_is_smooth(self):
        v = voice_lead(["Am", "F", "C", "G"])
        self.assertEqual(v, [[69, 72, 76], [69, 72, 77], [67, 72, 76], [67, 71, 74]])
        for a, b in zip(v, v[1:]):
            self.assertLessEqual(max(abs(x - y) for x, y in zip(a, b)), 3)
        wide = voice_lead(["C", "F", "G", "C"], lo="C3", hi="C5")
        for ps in wide:
            self.assertTrue(all(48 <= p <= 72 for p in ps))
        self.assertEqual(voice_lead(["C"], start=[64, 67, 72])[0], [64, 67, 72])
        self.assertEqual(progression("Am F").voiced("C4", "C6"), voice_lead(["Am", "F"], "C4", "C6"))
        # pitch classes are preserved
        for sym, ps in zip(["Am", "F", "C", "G"], v):
            self.assertEqual(sorted(set(p % 12 for p in ps)), sorted(Chord(sym).pcs))


class DetectTests(unittest.TestCase):
    def test_detect_chord(self):
        cases = {"C": [60, 64, 67], "Am": [57, 60, 64], "G7": [55, 59, 62, 65], "Am7": [57, 60, 64, 67],
                 "Cmaj7": [60, 64, 67, 71], "Bdim": [59, 62, 65], "Csus4": [60, 65, 67], "C5": [48, 55],
                 "F/A": [57, 60, 65], "Dm7": [50, 53, 57, 60], "Bb": [58, 62, 65]}
        for name, ps in cases.items():
            self.assertEqual(detect_chord(ps), name)
        self.assertEqual(detect_chord([60, 72]), "C")
        self.assertIsNone(detect_chord([]))
        self.assertEqual(detect_chord({0: 4.0, 4: 4.0, 7: 4.0, 1: 0.1}), "C")       # weak passing tone ignored
        for sym in ("C", "Dm", "E7", "Fmaj7", "Gsus4", "Am7", "Bm7b5"):
            self.assertEqual(detect_chord(chord(sym)), sym)

    def test_detect_key(self):
        self.assertEqual(detect_key(Scale("C major").pitches(48, 84) + [60, 67, 60])[0], "C major")
        self.assertEqual(detect_key(Scale("A", "harmonic_minor").pitches(57, 81) + [57, 57, 64])[0], "A minor")
        self.assertEqual(detect_key(Scale("Eb major").pitches(48, 84) + [63, 63, 70])[0], "Eb major")
        self.assertEqual(detect_key([]), (None, 0.0))
        name, conf = detect_key({0: 5, 2: 2, 4: 3, 5: 2, 7: 4, 9: 2, 11: 1})
        self.assertEqual(name, "C major")
        self.assertTrue(0 < conf <= 1)


if __name__ == "__main__":
    unittest.main()
