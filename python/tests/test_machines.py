"""Analog multi-oscillator patches and the 808 / 909 drum machines."""
import copy
import os
import runpy
import unittest

import chiptune
from chiptune import Song, analog_osc, console, synth
from helpers import EXAMPLES_DIR, quiet, read_result, session


def studio_song(**kw):
    return Song("studio", **kw)


class AnalogBlockTests(unittest.TestCase):
    def test_analog_osc_defaults_and_validation(self):
        self.assertEqual(analog_osc(), {"wave": "saw", "octave": 0, "semitones": 0, "cents": 0, "level": 1, "pulseWidth": 50})
        self.assertEqual(analog_osc("Pulse", octave=-1, semitones=7, cents=-8.5, level=0.5, pulse_width=30),
                         {"wave": "pulse", "octave": -1, "semitones": 7, "cents": -8.5, "level": 0.5, "pulseWidth": 30})
        for bad in (dict(wave="supersaw"), dict(octave=5), dict(octave=0.5), dict(semitones=25), dict(cents=101),
                    dict(level=1.5), dict(pulse_width=2)):
            with self.assertRaises(ValueError, msg=bad):
                analog_osc(**bad)

    def test_convert_analog_shape_and_omitted_defaults(self):
        a = synth.convert_analog([analog_osc(), "pulse"])
        self.assertEqual(list(a), ["oscillators", "pitchEnvDecayMs", "pitchEnvTarget"])
        self.assertEqual((a["pitchEnvDecayMs"], a["pitchEnvTarget"], a["oscillators"][1]["wave"]), (200, "all", "pulse"))
        b = synth.convert_analog(dict(oscillators=[analog_osc(level=0), analog_osc(semitones=7)], sync=True, ring=0.5, noise=0.2,
                                      pitch_env=24, pitch_env_decay_ms=500, pitch_env_target="OSC2", drift=1))
        self.assertEqual(list(b), ["oscillators", "sync", "ringLevel", "noiseLevel", "pitchEnvAmount", "pitchEnvDecayMs",
                                   "pitchEnvTarget", "drift"])
        self.assertEqual((b["sync"], b["ringLevel"], b["noiseLevel"], b["pitchEnvAmount"], b["pitchEnvDecayMs"], b["pitchEnvTarget"], b["drift"]),
                         (True, 0.5, 0.2, 24, 500, "osc2", 1))
        # merge keeps what is not passed; switching a flag off drops the key again
        c = synth.convert_analog(dict(sync=False, drift=0.3), b)
        self.assertNotIn("sync", c)
        self.assertEqual((c["drift"], c["ringLevel"], len(c["oscillators"])), (0.3, 0.5, 2))
        self.assertIsNone(synth.convert_analog(None))

    def test_convert_analog_errors(self):
        for bad in ({}, dict(oscillators=[]), dict(oscillators=[analog_osc()] * 4), dict(oscillators=[analog_osc()], sync=True),
                    dict(oscillators=[analog_osc()], ring=0.5), dict(oscillators=[analog_osc()], nonsense=1),
                    dict(oscillators=[analog_osc()], pitch_env=49), dict(oscillators=[analog_osc()], pitch_env_decay_ms=0),
                    dict(oscillators=[analog_osc()], pitch_env_target="osc9"), dict(oscillators=[dict(wave="noise")]),
                    dict(oscillators=[analog_osc()], drift=2), "saw", 5):
            with self.assertRaises(ValueError, msg=repr(bad)):
                synth.convert_analog(bad)
        with self.assertRaises(ValueError) as cm:
            synth.convert_analog(dict(oscillators=[analog_osc(), dict(wave="saw", octave=9)]))
        self.assertIn("oscillator 2", str(cm.exception))

    def test_presets_round_trip_unchanged(self):
        st = console("studio")
        analogs = [i for i in st.instruments if i.get("analog") is not None]
        drums = [i for i in st.instruments if i.get("drum") is not None]
        self.assertEqual((len(analogs), len(drums)), (13, 61))
        for i in analogs:
            self.assertEqual(synth.convert_analog({}, i["analog"]), i["analog"], i["name"])
            self.assertEqual(synth.convert_analog(copy.deepcopy(i["analog"])), i["analog"], i["name"])
            self.assertIsNone(synth.analog_problem(i["analog"]), i["name"])
        for i in drums:
            self.assertEqual(synth.convert_drum({}, i["drum"]), i["drum"], i["name"])
            self.assertEqual(synth.convert_drum(copy.deepcopy(i["drum"])), i["drum"], i["name"])
            self.assertEqual(list(synth.convert_drum(copy.deepcopy(i["drum"]))), list(i["drum"]), i["name"])
            self.assertIsNone(synth.drum_problem(i["drum"]), i["name"])

    def test_song_json_round_trip(self):
        s = studio_song()
        s.lead.instrument = "Sync Sweep Lead"
        s.lead.seq("C4:4 E4:4")
        s.drums(kick="x...")
        d = s.to_dict()
        back = Song.from_dict(d)
        self.assertEqual(back.to_dict(), d)
        self.assertEqual(back.instrument("Sync Sweep Lead").analog["pitchEnvTarget"], "osc2")
        # loaded JSON with other key casing is canonicalised
        raw = copy.deepcopy(d)
        for i in raw["instruments"]:
            if i["name"] == "808 Hat":
                i["Drum"] = {"Type": "hat", "STYLE": "808", "chokegroup": 1}
                del i["drum"]
            if i["name"] == "Mono Bass":
                i["analog"] = {"Oscillators": [{"Wave": "saw", "PULSEWIDTH": 40}], "pitchenvdecayms": 100}
        again = Song.from_dict(raw)
        self.assertEqual(again.instrument("808 Hat").drum, {"type": "hat", "style": "808", "chokeGroup": 1})
        self.assertEqual(again.instrument("Mono Bass").analog, {"oscillators": [{"wave": "saw", "pulseWidth": 40}], "pitchEnvDecayMs": 100})


class DrumBlockTests(unittest.TestCase):
    def test_convert_drum(self):
        self.assertEqual(synth.convert_drum("snare"), {"type": "snare", "style": "808", "tune": 0, "decay": 0.5, "tone": 0.5, "snap": 0.5})
        d = synth.convert_drum(dict(type="Open Hat", style=909, tune=-3, decay=1, tone=0, snap=0.25, drive=0.4, choke_group=2))
        self.assertEqual(d, {"type": "openhat", "style": "909", "tune": -3, "decay": 1, "tone": 0, "snap": 0.25, "drive": 0.4, "chokeGroup": 2})
        self.assertEqual(list(d), ["type", "style", "tune", "decay", "tone", "snap", "drive", "chokeGroup"])
        e = synth.convert_drum(dict(drive=0, choke=0, tone=0.9), d)
        self.assertEqual(e, {"type": "openhat", "style": "909", "tune": -3, "decay": 1, "tone": 0.9, "snap": 0.25})
        self.assertIsNone(synth.convert_drum(None))

    def test_convert_drum_errors(self):
        for bad in (dict(type="gong"), dict(style="707"), dict(style=606), dict(tune=25), dict(decay=1.1), dict(tone=-0.1),
                    dict(snap=2), dict(drive=3), dict(choke_group=17), dict(choke_group=1.5), dict(colour=1), 7):
            with self.assertRaises(ValueError, msg=repr(bad)):
                synth.convert_drum(bad)

    def test_constants(self):
        self.assertEqual(chiptune.DRUM_TYPES, ("kick", "snare", "clap", "rim", "hat", "openhat", "tom", "cowbell", "clave", "crash", "ride", "shaker",
                                               "conga", "timbale", "tambourine", "triangle", "whistle", "guiro", "cuica", "vibraslap"))
        self.assertEqual(chiptune.DRUM_STYLES, ("808", "909"))
        self.assertEqual(chiptune.ANALOG_WAVES, ("saw", "pulse", "square", "triangle", "sine"))
        self.assertEqual(set(synth.DRUM_NOTES), set(chiptune.DRUM_TYPES))
        feats = chiptune.features()
        self.assertEqual(tuple(feats["drum"]["types"]), chiptune.DRUM_TYPES)
        self.assertEqual(tuple(feats["drum"]["styles"]), chiptune.DRUM_STYLES)
        self.assertEqual(tuple(feats["analog"]["waves"]), chiptune.ANALOG_WAVES)
        self.assertEqual(tuple(feats["analog"]["pitchEnvTargets"]), synth.PITCH_ENV_TARGETS)


class FamilyTests(unittest.TestCase):
    def test_family_of(self):
        f = synth.family_of
        self.assertEqual(f({"drum": {"type": "kick"}, "defaultNote": 36}), "drums")
        self.assertEqual(f({"drum": {"type": "kick"}, "filter": {}}), "drums")
        self.assertEqual(f({"analog": {"oscillators": []}}), "analog")
        self.assertEqual(f({"analog": {}, "defaultNote": 48}), "analog")
        self.assertEqual(f({"dx": {}, "drum": {}, "analog": {}}), "dx")
        self.assertEqual(f({"defaultNote": 60, "wave": "kick"}), "drums")
        self.assertEqual(f({"wave": "saw"}), "chip")

    def test_preset_families(self):
        s = studio_song()
        self.assertEqual(s.instrument("808 Kick").family, "drums")
        self.assertTrue(s.instrument("909 Ride").is_drum)
        self.assertEqual(s.instrument("Mono Bass").family, "analog")
        self.assertEqual(s.instrument("Zap Tom").family, "analog")
        fam = s.families()
        for name in ("808 Kick", "808 Long Kick", "909 Open Hat", "909 Crash", "Kick", "Shaker"):
            self.assertIn(name, fam["drums"])
        for name in ("Mono Bass", "Sync Sweep Lead", "Prophet Brass", "PWM Strings", "Ring Bell", "Drift Pad", "Organ Stack"):
            self.assertIn(name, fam["analog"])
        self.assertEqual(s.instrument("Soft Keys").id, 103)
        self.assertEqual((s.instrument("Mono Bass").id, s.instrument("808 Kick").id, s.instrument("909 Ride").id), (104, 117, 141))


class SongHelperTests(unittest.TestCase):
    def test_analog_with_oscillators(self):
        s = studio_song()
        i = s.analog("Fat", oscillators=[analog_osc("saw", cents=-8), analog_osc("saw", cents=8), "pulse"], cutoff=300, env=36,
                     drift=0.4, unison=3)
        self.assertEqual((i.family, i.kind, i.id), ("analog", "synth", 178))
        self.assertNotIn("wave", i.data)
        self.assertEqual(len(i.analog["oscillators"]), 3)
        self.assertEqual((i.analog["drift"], i.filter["cutoffHz"], i.unison["voices"]), (0.4, 300, 3))
        sync = s.analog("Sync", oscillators=[analog_osc(level=0), analog_osc(semitones=7)], sync=True, pitch_env=24,
                        pitch_env_decay_ms=500, pitch_env_target="osc2", ring=0.2, noise=0.1)
        self.assertEqual((sync.analog["sync"], sync.analog["pitchEnvAmount"], sync.analog["pitchEnvDecayMs"], sync.analog["pitchEnvTarget"],
                          sync.analog["ringLevel"], sync.analog["noiseLevel"]), (True, 24, 500, "osc2", 0.2, 0.1))
        sync.update(analog=dict(drift=0.5))
        self.assertEqual((sync.analog["drift"], sync.analog["sync"], len(sync.analog["oscillators"])), (0.5, True, 2))
        sync.analog = [analog_osc("sine"), analog_osc("sine", octave=1)]     # a list replaces the oscillators, keeps the rest
        self.assertEqual((sync.analog["oscillators"][1]["octave"], sync.analog["sync"]), (1, True))
        with self.assertRaises(ValueError):
            sync.analog = [analog_osc("sine")]                   # sync needs two oscillators
        sync.analog = None
        self.assertIsNone(sync.analog)
        s.lead.instrument = i
        s.lead.seq("C4:4 E4:4")
        self.assertEqual(s.check(), [])

    def test_analog_argument_errors(self):
        s = studio_song()
        with self.assertRaises(ValueError):
            s.analog("a", sync=True)                             # needs oscillators
        with self.assertRaises(ValueError):
            s.analog("b", oscillators=[analog_osc()], sub=0.5)
        with self.assertRaises(ValueError):
            s.analog("c", oscillators=[analog_osc()], sync=True)
        with self.assertRaises(ValueError):
            Song("nes").analog("d", oscillators=[analog_osc()])
        old = s.analog("Plain", wave="square", cutoff=900)       # the single-wave form still works
        self.assertEqual((old.wave, old.analog), ("square", None))

    def test_drum_machine(self):
        s = studio_song()
        k = s.drum_machine("Boom", "kick", style=808, tune=-3, decay=0.85, snap=0.3)
        self.assertEqual((k.family, k.kind, k.default_note, k.is_drum), ("drums", "synth", 36, True))
        self.assertEqual(k.drum, {"type": "kick", "style": "808", "tune": -3, "decay": 0.85, "tone": 0.5, "snap": 0.3})
        for t, n in synth.DRUM_NOTES.items():
            self.assertEqual(s.drum_machine("x " + t, t).default_note, n)
        h = s.drum_machine("Tight", base="909 Hat", decay=0.15, tone=0.8)
        self.assertEqual(h.drum, {"type": "hat", "style": "909", "tune": 0, "decay": 0.15, "tone": 0.8, "snap": 0.6, "chokeGroup": 1})
        self.assertEqual(h.default_note, 42)
        c = s.drum_machine("Cow", "cowbell", note="C5", filter=dict(type="highpass", cutoff_hz=500), drive=0.3, choke_group=3)
        self.assertEqual((c.default_note, c.drum["drive"], c.drum["chokeGroup"], c.filter["type"]), (72, 0.3, 3, "highpass"))
        s.instrument("808 Snare").update(drum=dict(snap=0.8, tune=2))
        self.assertEqual((s.instrument("808 Snare").drum["snap"], s.instrument("808 Snare").drum["type"]), (0.8, "snare"))
        for bad in (lambda: s.drum_machine("n1"), lambda: s.drum_machine("n2", "gong"), lambda: s.drum_machine("n3", base="Kick"),
                    lambda: s.drum_machine("n4", "kick", decay=2), lambda: Song("nes").drum_machine("n5", "kick")):
            with self.assertRaises(ValueError):
                bad()
        s.kit.map("kick", instrument=k)
        s.drums(kick="x...x...")
        self.assertEqual(s.check(), [])


class KitTests(unittest.TestCase):
    def test_default_kit_is_unchanged_by_the_new_instruments(self):
        s = studio_song()
        got = {n: (p.instrument.name, p.track.name) for n, p in s.kit.pieces.items()}
        self.assertEqual(got["kick"], ("Kick", "Drums"))
        self.assertEqual(got["snare"], ("Snare", "Drums"))
        self.assertEqual(got["hat"], ("Hat", "Drums 2"))
        self.assertEqual(got["open_hat"][0], "Open Hat")
        self.assertEqual(got["crash"][0], "Crash")
        self.assertEqual(got["shaker"], ("Shaker", "Perc"))
        self.assertEqual((got["tom_low"][0], got["tom_mid"][0], got["tom_hi"][0]), ("Tom Low", "Tom Mid", "Tom Hi"))
        self.assertTrue(all(p.instrument.data.get("drum") is None for p in s.kit.pieces.values()))

    def test_use_808_and_909(self):
        s = studio_song()
        before = {n: p.track.name for n, p in s.kit.pieces.items()}
        self.assertIs(s.kit.use("808"), s.kit)
        p = s.kit.pieces
        for piece, label in (("kick", "Kick"), ("snare", "Snare"), ("clap", "Clap"), ("rim", "Rim"), ("tom_low", "Tom Low"),
                             ("tom_mid", "Tom Mid"), ("tom_hi", "Tom Hi"), ("crash", "Crash"), ("open_hat", "Open Hat"),
                             ("hat", "Hat"), ("shaker", "Shaker"), ("cowbell", "Cowbell"), ("clave", "Clave")):
            self.assertEqual(p[piece].instrument.name, "808 " + label)
            self.assertEqual(p[piece].pitch, p[piece].instrument.default_note)
        self.assertEqual(p["ride"].instrument.name, "Ride")                    # the 808 has no ride: kept
        self.assertEqual(p["kick"].track.name, before["kick"])
        self.assertEqual(p["shaker"].track.name, before["shaker"])
        self.assertIs(p["open_hat"].track, p["hat"].track)                     # so the closed hat can choke it
        self.assertEqual(p["cowbell"].track.name, p["kick"].track.name)
        s.kit.use(909)
        p = s.kit.pieces
        self.assertEqual((p["kick"].instrument.name, p["ride"].instrument.name, p["hat"].instrument.name),
                         ("909 Kick", "909 Ride", "909 Hat"))
        self.assertEqual((p["shaker"].instrument.name, p["cowbell"].instrument.name, p["clave"].instrument.name),
                         ("808 Shaker", "808 Cowbell", "808 Clave"))           # the 909 lacks them: previous mapping kept
        s.kit.use("default")
        p = s.kit.pieces
        self.assertEqual((p["kick"].instrument.name, p["hat"].instrument.name, p["ride"].instrument.name), ("Kick", "Hat", "Ride"))
        self.assertNotIn("cowbell", p)
        self.assertEqual({n: q.track.name for n, q in p.items()}, before)

    def test_use_keeps_track_routing(self):
        s = studio_song()
        s.sub.name = "Kick"
        s.kit.map("kick", track="Kick")
        s.kit.use("909")
        self.assertEqual((s.kit.piece("kick").instrument.name, s.kit.piece("kick").track.name), ("909 Kick", "Kick"))
        s.kit.use("808").map("snare", track="Perc")
        self.assertEqual((s.kit.piece("snare").instrument.name, s.kit.piece("snare").track.name), ("808 Snare", "Perc"))
        s.kit.use("default")
        self.assertEqual((s.kit.piece("kick").instrument.name, s.kit.piece("kick").track.name), ("Kick", "Kick"))
        # replacing a piece with a drum-machine voice keeps its track (hat chokes keep working)
        s.kit.use("909")
        tight = s.drum_machine("Tight", base="909 Hat", decay=0.2)
        s.kit.map("hat", instrument=tight)
        self.assertIs(s.kit.piece("hat").track, s.kit.piece("open_hat").track)

    def test_use_errors(self):
        with self.assertRaises(ValueError) as cm:
            studio_song().kit.use("707")
        self.assertIn("808", str(cm.exception))
        with self.assertRaises(ValueError) as cm:
            Song("nes").kit.use("808")
        self.assertIn("studio", str(cm.exception))
        Song("nes").kit.use("default")

    def test_own_kit_prefix(self):
        s = studio_song()
        s.drum_machine("Lab Kick", "kick", style="909", tune=2)
        s.drum_machine("Lab Snare", "snare")
        s.kit.use("Lab")
        self.assertEqual((s.kit.piece("kick").instrument.name, s.kit.piece("snare").instrument.name, s.kit.piece("hat").instrument.name),
                         ("Lab Kick", "Lab Snare", "Hat"))

    def test_drums_with_the_machines(self):
        s = studio_song()
        with self.assertRaises(ValueError):
            s.drums(cowbell="x...")                               # not a piece of the default kit
        s.kit.use("808")
        s.drums(kick="x...x...x...x...", snare="....X.......X...", hat="x.x.x.x.x.x.x.x.", open_hat="......x.......x.",
                cowbell="..x.....x.......", clave="...x............", bars=2)
        kick, hat, oh = s.instrument("808 Kick"), s.instrument("808 Hat"), s.instrument("808 Open Hat")
        drums = s.kit.piece("kick").track.notes
        self.assertEqual(sum(1 for n in drums if n.instrument == kick.id and n.pitch == 36), 8)
        self.assertEqual(sum(1 for n in drums if n.instrument == s.instrument("808 Cowbell").id and n.pitch == 56), 4)
        hats = s.kit.piece("hat").track.notes
        self.assertEqual(sum(1 for n in hats if n.instrument == hat.id and n.pitch == 42), 16)
        self.assertEqual(sum(1 for n in hats if n.instrument == oh.id and n.pitch == 46), 4)
        self.assertEqual(sorted(n.volume for n in drums if n.instrument == s.instrument("808 Snare").id), [15] * 4)
        s.kit.hit("crash", at=0)
        s.kit.roll("snare", length=4, at=28)
        self.assertEqual(s.check(), [])
        self.assertIn("808 Cowbell", s.kit.describe())

    def test_tuned_808_bass(self):
        s = studio_song()
        s.sub.instrument = "808 Long Kick"
        s.sub.seq("C2:6 C2:2 Eb2:4 G1:4")
        self.assertEqual([n.pitch for n in s.sub.notes], [36, 36, 39, 31])
        self.assertEqual(s.check(), [])


class CheckTests(unittest.TestCase):
    def test_ignored_on_authentic_consoles(self):
        s = Song("nes")
        s.instruments[0].data["drum"] = {"type": "kick", "style": "808"}
        s.instruments[1].data["analog"] = {"oscillators": [analog_osc()]}
        text = "\n".join(s.check())
        self.assertEqual(text.count("analog / drum are ignored on console 'nes'"), 2)

    def test_loaded_json_problems(self):
        s = studio_song()
        s.instrument("808 Kick").data["drum"]["type"] = "gong"
        s.instrument("808 Snare").data["drum"]["style"] = "707"
        s.instrument("Mono Bass").data["analog"]["oscillators"][0]["wave"] = "noise"
        s.instrument("Ring Bell").data["analog"]["ringLevel"] = 0
        s.instrument("Ring Bell").data["analog"]["oscillators"][0]["level"] = 0
        s.instrument("Drift Pad").data["analog"]["oscillators"] = []
        s.instrument("Organ Stack").data["analog"]["pitchEnvTarget"] = "osc7"
        s.instrument("Zap Tom").data["drum"] = {"type": "tom", "style": "808"}
        text = "\n".join(s.check())
        for part in ("unknown drum.type 'gong'", "unknown drum.style '707'", "oscillator 1 has unknown wave 'noise'",
                     "the patch is silent", "analog.oscillators is empty", "unknown analog.pitchEnvTarget 'osc7'",
                     "'Zap Tom': analog is ignored because the instrument also has a drum patch"):
            self.assertIn(part, text)

    def test_setting_the_fields_validates(self):
        s = studio_song()
        with self.assertRaises(ValueError):
            s.instrument("808 Kick").drum = dict(type="gong")
        with self.assertRaises(ValueError):
            s.instrument("Mono Bass").analog = dict(drift=3)
        s.instrument("808 Kick").drum = None
        self.assertEqual(s.instrument("808 Kick").family, "drums")           # still a one-shot (default_note)
        self.assertIn("analog", chiptune.INSTRUMENT_FIELDS)
        self.assertIn("drum", chiptune.INSTRUMENT_FIELDS)


class ExampleTests(unittest.TestCase):
    def test_drum_machine_example(self):
        path = os.path.join(EXAMPLES_DIR, "studio_drum_machine.py")
        self.assertTrue(os.path.isfile(path))
        with session() as d, quiet() as (out, err):
            runpy.run_path(path, run_name="__main__")
            r = read_result(d)
        song = Song.from_dict(r["song"])
        self.assertEqual(song.check(), [])
        self.assertEqual(r["warnings"], [])
        used = set()
        for t in song.tracks:
            for n in t.notes:
                used.add(song.instrument(n.instrument if n.instrument is not None else t.instrument.id).name)
        for name in ("909 Kick", "909 Clap", "909 Open Hat", "Avenue Hat", "808 Cowbell", "808 Long Kick", "Sync Sweep Lead",
                     "PWM Strings", "Avenue Stab", "Mono Bass"):
            self.assertIn(name, used)
        hat_tracks = {t.name for t in song.tracks for n in t.notes
                      if n.instrument in (song.instrument("Avenue Hat").id, song.instrument("909 Open Hat").id)}
        self.assertEqual(len(hat_tracks), 1)                                   # same track: the closed hat chokes the open hat


if __name__ == "__main__":
    unittest.main()
