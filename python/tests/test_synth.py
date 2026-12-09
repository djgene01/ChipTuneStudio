"""Synth features: filter / unison / DX instruments, effects and sends, sidechain, EQ, automation, note
velocity / pan, the check() warnings for them, the analyze request and the synthwave example."""
import copy
import hashlib
import json
import os
import re
import runpy
import tempfile
import unittest

import chiptune
from chiptune import Pattern, Song, console, dx_carriers, dx_op, dx_patch, pattern, studio
from helpers import API_MD, EXAMPLES_DIR, cli, find_cli, no_session, quiet, read_result, session

EXAMPLE_IDS = ["nes", "vrc6", "gb", "sms", "smsfm", "atari2600", "ay", "c64", "pce", "genesis", "snes", "amiga", "adlib", "opl3", "x68000", "studio", "studio-synth"]

# a hand-written project that uses every new field (plus fields this library does not know)
FULL = {
    "name": "Full", "consoleId": "studio", "bpm": 118, "stepsPerBeat": 4, "lengthSteps": 64, "loop": True, "echoEnabled": False,
    "channels": [
        {"name": "Lead", "instrument": 87, "volume": 1.1, "pan": 0.05, "muted": False, "reverbSend": 0.25, "delaySend": 0.35,
         "notes": [{"step": 0, "length": 4, "pitch": 69, "volume": 11, "velocity": 100, "pan": -0.5},
                   {"step": 4, "length": 4, "pitch": 72, "volume": 11, "instrument": 60, "velocity": 64}],
         "futureChannelField": {"a": 1}},
        {"name": "Pad", "instrument": 86, "volume": 0.6, "pan": 0.2, "muted": False, "reverbSend": 0.35, "chorusSend": 0.6,
         "duck": {"source": 0, "depth": 0.55, "attackMs": 4, "releaseMs": 170},
         "eq": {"lowCutHz": 140, "highCutHz": 0, "lowShelfDb": 0, "highShelfDb": 0, "lowShelfHz": 200, "highShelfHz": 4000},
         "automation": [{"param": "cutoff", "curve": "smooth", "points": [{"step": 0, "value": -30}, {"step": 32.5, "value": 0}]}],
         "notes": [{"step": 0, "length": 16, "pitch": 57, "volume": 8}]},
    ],
    "instruments": None,        # filled from the catalog in setUp
    "fx": {"reverb": {"enabled": True, "size": 0.7, "decaySeconds": 2.6, "damping": 0.5, "preDelayMs": 20, "lowCutHz": 180, "level": 0.5},
           "delay": {"enabled": True, "timeSteps": 3, "timeMs": 0, "feedback": 0.42, "pingPong": True, "lowCutHz": 250,
                     "highCutHz": 5000, "level": 0.55},
           "chorus": {"enabled": True, "rateHz": 0.5, "depthMs": 3, "voices": 2, "level": 0.6},
           "compressor": {"enabled": True, "thresholdDb": -18, "ratio": 2.5, "attackMs": 20, "releaseMs": 200, "makeupDb": 8},
           "limiter": {"enabled": True, "ceilingDb": -0.5, "releaseMs": 150}, "futureFx": {"x": 1}},
    "automation": [{"param": "master.volume", "curve": "linear", "points": [{"step": 0, "value": 1}, {"step": 64, "value": 0.5}]}],
    "futureSongField": [1, 2, 3],
}


def full_project():
    d = copy.deepcopy(FULL)
    d["instruments"] = copy.deepcopy(console("studio").instruments)
    d["channels"] += Song("studio").to_dict()["channels"][2:]                  # a studio project has all 12 channels
    d["instruments"][0]["futureInstrumentField"] = "kept"
    return d


def studio_song(**kw):
    return Song("studio", **kw)


def message(fn, exc=ValueError):
    try:
        fn()
    except exc as ex:
        return str(ex.args[0]) if ex.args else str(ex)
    raise AssertionError("no %s raised" % exc.__name__)


class RoundTripTests(unittest.TestCase):
    def test_full_project_round_trips_unchanged(self):
        d = full_project()
        s = Song.from_dict(d)
        out = s.to_dict()
        self.assertEqual(out, d)
        self.assertEqual(json.dumps(out), json.dumps(d))                      # same key order too
        self.assertEqual(Song.from_json(s.to_json()).to_dict(), d)
        self.assertEqual(s.copy().to_dict(), d)
        self.assertEqual(s.check(), [])
        # the loaded data is reachable through the API
        self.assertEqual(s.lead.sends, {"reverb": 0.25, "delay": 0.35, "chorus": 0})
        self.assertEqual(s.tracks[1].name, "Pad")
        self.assertEqual((s.lead.notes[0].velocity, s.lead.notes[0].pan, s.lead.notes[1].velocity, s.lead.notes[1].pan), (100, -0.5, 64, None))
        self.assertEqual(s.tracks[1].duck_settings["source"], 0)
        self.assertEqual(s.tracks[1].lane("cutoff"), [(0, -30), (32.5, 0)])
        self.assertEqual(s.lane("master.volume"), [(0, 1), (64, 0.5)])
        self.assertEqual(s.effects.active, ["reverb", "delay", "chorus", "compressor", "limiter"])
        self.assertEqual(s.effects.get("reverb")["decay"], 2.6)

    def test_keys_are_matched_case_insensitively(self):
        d = full_project()
        up = {"NAME": d["name"], "ConsoleID": "studio", "BPM": 118, "StepsPerBeat": 4, "LengthSteps": 64, "Loop": True, "EchoEnabled": False,
              "Channels": [{"Name": "Lead", "Instrument": 87, "Volume": 1.1, "Pan": 0.05, "Muted": False, "ReverbSend": 0.25, "DELAYSEND": 0.35,
                            "Notes": [{"Step": 0, "Length": 4, "Pitch": 69, "Volume": 11, "Velocity": 100, "Pan": -0.5}]},
                           {"Name": "Pad", "Instrument": 86, "Duck": {"Source": 0, "Depth": 0.5, "AttackMs": 4, "ReleaseMs": 170},
                            "EQ": {"LowCutHz": 140}, "Automation": [{"Param": "cutoff", "Curve": "smooth", "Points": [{"Step": 0, "Value": -3}]}],
                            "Notes": []}],
              "Instruments": [{"ID": 86, "Name": "P", "Filter": {"Type": "lowpass", "CutoffHz": 900}, "Unison": {"Voices": 3},
                               "SubLevel": 0.3, "GlideMs": 20,
                               "DX": {"Algorithm": 5, "Operators": [{"OutputLevel": 90, "Rates": [99, 99, 99, 99]}]}},
                              {"id": 87, "name": "L"}],
              "FX": {"Reverb": {"Enabled": True, "DecaySeconds": 3}, "Limiter": {"CeilingDb": -1}},
              "Automation": [{"Param": "master.volume", "Points": [{"Step": 0, "Value": 1}]}]}
        s = Song.from_dict(up)
        out = s.to_dict()
        ch = out["channels"]
        self.assertEqual((ch[0]["reverbSend"], ch[0]["delaySend"]), (0.25, 0.35))
        self.assertEqual(ch[0]["notes"][0], {"step": 0, "length": 4, "pitch": 69, "volume": 11, "velocity": 100, "pan": -0.5})
        self.assertEqual(ch[1]["duck"], {"source": 0, "depth": 0.5, "attackMs": 4, "releaseMs": 170})
        self.assertEqual(ch[1]["eq"], {"lowCutHz": 140})
        self.assertEqual(ch[1]["automation"], [{"param": "cutoff", "curve": "smooth", "points": [{"step": 0, "value": -3}]}])
        ins = out["instruments"][0]
        self.assertEqual(ins["filter"], {"type": "lowpass", "cutoffHz": 900})
        self.assertEqual((ins["unison"], ins["subLevel"], ins["glideMs"]), ({"voices": 3}, 0.3, 20))
        self.assertEqual(ins["dx"], {"algorithm": 5, "operators": [{"outputLevel": 90, "rates": [99, 99, 99, 99]}]})
        self.assertEqual(out["fx"], {"reverb": {"enabled": True, "decaySeconds": 3}, "limiter": {"ceilingDb": -1}})
        self.assertEqual(out["automation"], [{"param": "master.volume", "points": [{"step": 0, "value": 1}]}])
        self.assertTrue(s.effects.is_on("reverb") and s.effects.is_on("limiter"))

    def test_songs_without_new_features_serialise_as_before(self):
        s = studio_song()
        s.lead.seq("C5:4 E5:4")
        d = s.to_dict()
        self.assertEqual(list(d), ["name", "consoleId", "bpm", "stepsPerBeat", "lengthSteps", "loop", "echoEnabled", "channels", "instruments"])
        self.assertEqual(list(d["channels"][0]), ["name", "instrument", "volume", "pan", "muted", "notes"])
        self.assertEqual(d["channels"][0]["notes"][0], {"step": 0, "length": 4, "pitch": 72, "volume": 15})
        self.assertIsNone(s.effects.data)
        self.assertIsNone(s.automation)

    def test_zero_sends_and_null_blocks_are_dropped_like_the_studio_does(self):
        d = full_project()
        d["channels"][0].update(reverbSend=0, duck=None, eq=None, automation=None)
        d["channels"][0]["notes"][0].update(velocity=None, pan=None)
        out = Song.from_dict(d).to_dict()["channels"][0]
        for k in ("reverbSend", "duck", "eq", "automation"):
            self.assertNotIn(k, out)
        self.assertEqual(out["notes"][0], {"step": 0, "length": 4, "pitch": 69, "volume": 11})

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_all_builtin_examples_round_trip_exactly(self):
        with tempfile.TemporaryDirectory() as tmp:
            for ex in EXAMPLE_IDS:
                path = os.path.join(tmp, ex + ".chiptune.json")
                code, out, err = cli("example", ex, path)
                self.assertEqual(code, 0, err)
                with open(path, "r", encoding="utf-8-sig") as f:
                    d = json.load(f)
                s = Song.from_dict(d)
                again = s.to_dict()
                self.assertEqual(again, d, ex)
                self.assertEqual(json.dumps(again), json.dumps(d), ex)          # byte-exact, including the key order
                self.assertEqual(s.check(), [], ex)                             # no false positives on the built-in songs
                self.assertEqual(s.copy().to_dict(), d, ex)
            # the showcase really exercises the features
            self.assertEqual(sorted(d["fx"]), ["chorus", "compressor", "delay", "limiter", "reverb"])
            self.assertTrue(any("duck" in c for c in d["channels"]) and any("automation" in c for c in d["channels"]))

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_library_defaults_match_the_engine_showcase_layout(self):
        """Blocks written by the helpers have the same keys (and order) as the ones the studio writes."""
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "s.chiptune.json")
            self.assertEqual(cli("example", "studio-synth", path)[0], 0)
            with open(path, "r", encoding="utf-8-sig") as f:
                d = json.load(f)
        s = studio_song()
        s.effects.reverb().delay().chorus().compressor().limiter()
        for name in d["fx"]:
            self.assertEqual(list(s.effects.data[name]), list(d["fx"][name]), name)
        self.assertEqual(list(s.effects.data), list(d["fx"]))
        pad = next(c for c in d["channels"] if "duck" in c and "eq" in c)
        s.pad.duck("Drums").eq(low_cut_hz=140)
        self.assertEqual(list(s.pad.duck_settings), list(pad["duck"]))
        self.assertEqual(s.pad.eq_settings, pad["eq"])
        f = s.new_instrument("F", base="Saw Lead", filter=dict(cutoff=500)).filter
        ref = next(i for i in d["instruments"] if "filter" in i)
        self.assertEqual(list(f), list(ref["filter"]))
        dx = dx_patch(operators=[dx_op(ratio=1)])
        ref = next(i for i in d["instruments"] if "dx" in i)["dx"]
        self.assertEqual(list(dx), list(ref))
        self.assertEqual(list(dx["operators"][0]), list(ref["operators"][0]))


class CatalogTests(unittest.TestCase):
    def test_catalog_has_the_synth_presets_and_flags(self):
        st = console("studio")
        self.assertTrue(st.synth_features)
        self.assertEqual([c.id for c in chiptune.consoles() if c.synth_features], ["studio"])
        self.assertEqual(len(st.instruments), 177)
        self.assertIn("synth features", st.describe())
        s = studio_song()
        fam = s.families()
        self.assertEqual(list(fam), ["dx", "analog", "fm", "sample", "chip", "drums"])
        self.assertEqual((len(fam["dx"]), len(fam["analog"])), (24, 33))
        self.assertEqual(sum(len(v) for v in fam.values()), 177)
        self.assertEqual(s.instrument_names(family="dx")[:3], ["DX E.Piano", "DX Tine Piano", "DX Bell"])
        self.assertTrue(all(n.startswith("DX ") for n in fam["dx"]))
        for name in ("Analog Bass", "Acid Bass", "Juno Pad", "Supersaw Lead", "Sweep Pad", "Filter Pluck"):
            self.assertIn(name, fam["analog"])
        self.assertIn("Kick", fam["drums"])
        self.assertIn("FM E.Piano", fam["fm"])
        self.assertIn("Strings", fam["sample"])
        self.assertIn("Square Lead", fam["chip"])
        self.assertEqual((s.instrument("DX Bell").family, s.instrument("juno pad").family, s.instrument("Kick").family), ("dx", "analog", "drums"))
        self.assertEqual(s.instrument_names(kind="synth", family="analog"), fam["analog"])
        self.assertIn("dx, analog, fm, sample, chip, drums", message(lambda: s.instrument_names(family="synths")))
        self.assertEqual(Song("nes").families().get("dx"), None)

    def test_features_block_agrees_with_the_library_tables(self):
        f = chiptune.features()
        self.assertEqual(list(chiptune.DX_ALGORITHMS), f["dx"]["algorithms"])
        for n, text in enumerate(chiptune.DX_ALGORITHMS, 1):
            carriers = tuple(int(x) for x in re.match(r"carriers ([\d ]+)", text).group(1).split())
            self.assertEqual(chiptune.DX_CARRIERS[n], carriers, n)
            self.assertEqual(dx_carriers(n), carriers)
        self.assertEqual(list(chiptune.FILTER_TYPES), f["filter"]["types"])
        self.assertEqual(list(chiptune.DISTORTION_TYPES), f["distortion"]["types"])
        self.assertEqual(list(chiptune.ENVELOPE_CURVES), f["envelopeCurves"])
        self.assertEqual(list(chiptune.AUTOMATION_CURVES), f["automation"]["curves"])
        self.assertEqual(list(chiptune.TRACK_AUTOMATION), list(f["automation"]["channelParams"]))
        self.assertEqual(list(chiptune.SONG_AUTOMATION), list(f["automation"]["songParams"]))
        for camel in chiptune.FILTER_FIELDS.values():
            self.assertIn(camel, f["filter"]["fields"])
        for camel in list(chiptune.DX_FIELDS.values()):
            self.assertIn(camel, f["dx"]["patch"])
        for camel in chiptune.DX_OPERATOR_FIELDS.values():
            self.assertIn(camel, f["dx"]["operator"])
        self.assertEqual(f["channel"]["sends"], ["reverbSend", "delaySend", "chorusSend"])

    def test_old_catalog_without_the_flag(self):
        from chiptune.catalog import ConsoleInfo
        self.assertTrue(ConsoleInfo({"id": "studio"}).synth_features)
        self.assertFalse(ConsoleInfo({"id": "nes"}).synth_features)
        self.assertFalse(ConsoleInfo({"id": "studio", "synthFeatures": False}).synth_features)


class FilterUnisonTests(unittest.TestCase):
    def test_filter_field(self):
        s = studio_song()
        i = s.new_instrument("F", base="Saw Lead", filter=dict(cutoff_hz=800, resonance=0.5, env_amount=24))
        self.assertEqual(i.filter, {"type": "lowpass", "cutoffHz": 800, "resonance": 0.5, "envAmount": 24, "attackMs": 0,
                                    "decayMs": 300, "sustain": 0, "releaseMs": 200, "keyTrack": 0, "lfoRateHz": 0, "lfoDepth": 0,
                                    "drive": 0, "velocityAmount": 0})
        self.assertEqual(i.family, "analog")
        i.update(filter=dict(type="LowPass24", cutoff=300, res=0.7, env=-12, attack=5, decay=120, release=90, lfo_rate=4,
                             velocity=10, keytrack=0.5))                        # aliases, merge
        f = i.filter
        self.assertEqual((f["type"], f["cutoffHz"], f["resonance"], f["envAmount"], f["attackMs"], f["decayMs"], f["releaseMs"],
                          f["lfoRateHz"], f["velocityAmount"], f["keyTrack"]), ("lowpass24", 300, 0.7, -12, 5, 120, 90, 4, 10, 0.5))
        i.filter = dict(cutoffHz=1234)                                          # camelCase accepted, rest kept
        self.assertEqual((i.filter["cutoffHz"], i.filter["type"]), (1234, "lowpass24"))
        i.filter = 500                                                          # shortcut: cutoff
        i.filter = "bandpass"                                                   # shortcut: type
        self.assertEqual((i.filter["cutoffHz"], i.filter["type"]), (500, "bandpass"))
        i.filter = None
        self.assertNotIn("filter", i.data)
        i.filter = True
        self.assertEqual((i.filter["cutoffHz"], i.filter["type"]), (2000, "lowpass"))
        self.assertEqual(s.instrument("Saw Lead").filter, None)                 # the base is untouched
        json.dumps(s.to_dict())

    def test_filter_errors_list_what_is_valid(self):
        i = studio_song().instrument("Analog Bass")
        m = message(lambda: i.update(filter=dict(cutof=3)))
        self.assertIn("did you mean cutoff_hz", m)
        self.assertIn("velocity_amount", m)
        self.assertIn("lowpass, lowpass24, ladder, highpass, bandpass, notch", message(lambda: i.update(filter=dict(type="lp"))))
        self.assertIn("filter resonance must be 0..1", message(lambda: i.update(filter=dict(resonance=2))))
        self.assertIn("16..19800", message(lambda: i.update(filter=dict(cutoff_hz=5))))
        self.assertIn("-96..96", message(lambda: i.update(filter=dict(env_amount=200))))
        self.assertIn("must be a dict", message(lambda: i.update(filter=[1])))
        self.assertIn("number", message(lambda: i.update(filter=dict(cutoff_hz="low"))))
        self.assertEqual(i.filter["cutoffHz"], 140)                             # nothing was changed by the failed calls

    def test_ladder_filter(self):
        i = studio_song().new_instrument("L", base="Saw Lead", filter=dict(type="Ladder", cutoff=400, resonance=0.8, drive=0.5))
        self.assertEqual((i.filter["type"], i.filter["cutoffHz"], i.filter["drive"]), ("ladder", 400, 0.5))
        self.assertIn("ladder", chiptune.FILTER_TYPES)

    def test_distortion_field(self):
        s = studio_song()
        i = s.new_instrument("D", base="Saw Lead", distortion=dict(type="fold", amount=0.7))
        self.assertEqual(i.distortion, {"type": "fold", "amount": 0.7, "mix": 1, "crushBits": 0, "downsample": 1})
        self.assertEqual(i.family, "analog")
        i.update(distortion=dict(bits=4, downsample=8, mix=0.5))                  # aliases, merge
        self.assertEqual(i.distortion, {"type": "fold", "amount": 0.7, "mix": 0.5, "crushBits": 4, "downsample": 8})
        i.distortion = "Tube"                                                   # shortcut: type
        i.distortion = 0.3                                                      # shortcut: amount
        self.assertEqual((i.distortion["type"], i.distortion["amount"]), ("tube", 0.3))
        i.distortion = None
        self.assertNotIn("distortion", i.data)
        i.distortion = True
        self.assertEqual((i.distortion["type"], i.distortion["amount"]), ("soft", 0.5))
        self.assertIn("soft, hard, cubic", message(lambda: i.update(distortion=dict(type="fuzz"))))
        self.assertIn("1..64", message(lambda: i.update(distortion=dict(downsample=0))))
        self.assertIn("0..16", message(lambda: i.update(distortion=dict(crush_bits=20))))
        self.assertIn("did you mean", message(lambda: i.update(distortion=dict(amont=1))))
        self.assertEqual(i.distortion["type"], "soft")                          # failed calls changed nothing
        self.assertEqual(chiptune.DISTORTION_TYPES[0], "soft")
        json.dumps(s.to_dict())

    def test_envelope_curve(self):
        i = studio_song().new_instrument("E", base="Saw Lead", envelope_curve="exponential")
        self.assertEqual((i.envelope_curve, i.data["envelopeCurve"]), ("exponential", "exponential"))
        i.update(env_curve="exp")                                               # alias + short value
        self.assertEqual(i.envelope_curve, "exponential")
        i.envelope_curve = "linear"                                             # the default is not stored
        self.assertEqual(i.envelope_curve, "linear")
        self.assertNotIn("envelopeCurve", i.data)
        self.assertIn("linear, exponential", message(lambda: i.update(envelope_curve="log")))
        nes = Song("nes")                                                       # not a studio-only field
        n = nes.new_instrument("N", base=nes.instruments[0].name, envelope_curve="exponential")
        self.assertFalse(any("envelope" in w for w in nes.check()))
        self.assertEqual(n.envelope_curve, "exponential")

    def test_unison_sub_glide(self):
        s = studio_song()
        i = s.new_instrument("U", base="Saw Lead", unison=5, sub_level=0.4, glide_ms=50)
        self.assertEqual((i.unison, i.sub_level, i.glide_ms), ({"voices": 5, "detuneCents": 12, "spread": 0.5}, 0.4, 50))
        i.update(unison=dict(detune=25, spread=0.8))
        self.assertEqual(i.unison, {"voices": 5, "detuneCents": 25, "spread": 0.8})
        i.update(sub=0, glide=0, unison=None)                                   # aliases; zero = omitted like the studio does
        self.assertEqual((i.sub_level, i.glide_ms, i.unison), (0, 0, None))
        for k in ("subLevel", "glideMs", "unison"):
            self.assertNotIn(k, i.data)
        self.assertIn("1..7", message(lambda: i.update(unison=9)))
        self.assertIn("0..100", message(lambda: i.update(unison=dict(detune_cents=300))))
        self.assertIn("voices, detune_cents, spread", message(lambda: i.update(unison=dict(voice=3))))
        self.assertIn("0..1", message(lambda: i.update(sub_level=3)))
        self.assertIn("0..60000", message(lambda: i.update(glide_ms=-5)))
        self.assertIn("whole number", message(lambda: i.update(glide_ms=2.5)))
        self.assertEqual(studio_song().instrument("Analog Bass").sub_level, 0.5)
        self.assertEqual(studio_song().instrument("Square Lead").glide_ms, 0)

    def test_analog_helper(self):
        s = studio_song()
        b = s.analog("Bass", wave="saw", cutoff=150, resonance=0.3, env=42, filter_decay_ms=220, filter_sustain=0.15, key_track=0.4,
                     velocity=12, sub=0.5, glide_ms=30, decay_ms=300, sustain=0.8, release_ms=60, vibrato_depth=0.1)
        d = b.data
        self.assertEqual((d["for"], d["wave"], d["decayMs"], d["sustain"], d["releaseMs"], d["subLevel"], d["glideMs"], d["vibratoDepth"]),
                         ("synth", "saw", 300, 0.8, 60, 0.5, 30, 0.1))
        self.assertEqual(d["filter"], {"type": "lowpass24", "cutoffHz": 150, "resonance": 0.3, "envAmount": 42, "attackMs": 0,
                                       "decayMs": 220, "sustain": 0.15, "releaseMs": 200, "keyTrack": 0.4, "lfoRateHz": 0,
                                       "lfoDepth": 0, "drive": 0, "velocityAmount": 12})
        self.assertNotIn("unison", d)
        self.assertEqual(b.id, 178)
        lead = s.analog("Lead", wave="supersaw", unison=7, detune=22, spread=0.7)
        self.assertEqual(lead.unison, {"voices": 7, "detuneCents": 22, "spread": 0.7})
        self.assertEqual(s.analog("SS", wave="supersaw").unison["voices"], 7)   # supersaw defaults to 7 voices
        self.assertEqual(s.analog("Three", unison=3).unison["voices"], 3)
        s.bass.instrument = b
        s.bass.note("A1", 4)
        self.assertEqual(s.check(), [])
        self.assertIn("saw, square, pulse", message(lambda: s.analog("X", wave="sawtooth")))
        self.assertIn("needs the studio console", message(lambda: Song("nes").analog("X")))
        self.assertIn("already exists", message(lambda: s.analog("Bass")))
        self.assertIn("cutoff_hz must be 16..19800", message(lambda: s.analog("Y", cutoff=5)))
        self.assertIsNone(s._find_instrument("Y"))                              # a failed call leaves nothing behind


class DxTests(unittest.TestCase):
    def test_dx_op_shorthand(self):
        def conv(**kw):
            return dx_patch(algorithm=1, operators=[dx_op(**kw)])["operators"][0]
        self.assertEqual(dx_op(ratio=3.5, level=60, env="bell"), {"ratio": 3.5, "level": 60, "env": "bell"})
        for ratio, coarse, fine in ((1, 1, 0), (2, 2, 0), (0.5, 0, 0), (3.5, 2, 75), (14, 14, 0), (1.5, 1, 50), (7.07, 7, 1), (0.75, 0, 50)):
            op = conv(ratio=ratio)
            self.assertEqual((op["mode"], op["coarse"], op["fine"]), (0, coarse, fine), ratio)
        op = conv(fixed_hz=440)
        self.assertEqual((op["mode"], op["coarse"], op["fine"]), (1, 2, 64))
        self.assertEqual((conv(fixed_hz=1)["coarse"], conv(fixed_hz=1)["fine"], conv(fixed_hz=1000)["coarse"]), (0, 0, 3))
        op = conv(ratio=1, env="piano")
        self.assertEqual((op["rates"], op["levels"]), ([96, 40, 25, 60], [99, 85, 0, 0]))
        op = conv(env=(90, 50, 70, 40))
        self.assertEqual((op["rates"], op["levels"]), ([90, 50, 50, 40], [99, 70, 70, 0]))
        op = conv(env="organ", attack=60, decay=30, sustain=50, release=20)
        self.assertEqual((op["rates"], op["levels"]), ([60, 30, 30, 20], [99, 50, 50, 0]))
        op = conv(rates=[1, 2, 3, 4], levels=[9, 8, 7, 6], detune=-3, velocity=5, rate_scaling=2, amp_mod=1, break_point=40,
                  left_depth=10, right_depth=20, left_curve=1, right_curve=3, output_level=77)
        self.assertEqual(op, {"rates": [1, 2, 3, 4], "levels": [9, 8, 7, 6], "outputLevel": 77, "mode": 0, "coarse": 1, "fine": 0,
                              "detune": -3, "velocitySens": 5, "rateScaling": 2, "ampModSens": 1, "breakPoint": 40, "leftDepth": 10,
                              "rightDepth": 20, "leftCurve": 1, "rightCurve": 3})
        self.assertEqual(sorted(chiptune.DX_ENVELOPES), ["bell", "brass", "organ", "pad", "perc", "piano", "pluck", "strings"])

    def test_dx_patch_builder(self):
        p = dx_patch(algorithm=5, feedback=3, operators=[dx_op(ratio=1), dx_op(ratio=14), dx_op(ratio=1, level=80)], lfo_pmd=10,
                     lfo_wave="sine", transpose=12, osc_key_sync=False)
        self.assertEqual(len(p["operators"]), 6)                                 # always six; the missing ones are silent
        self.assertEqual([o["outputLevel"] for o in p["operators"]], [99, 65, 80, 0, 0, 0])   # carrier 99, modulator 65
        self.assertEqual((p["algorithm"], p["feedback"], p["lfoPmd"], p["lfoWave"], p["transpose"], p["oscKeySync"], p["lfoSync"]),
                         (5, 3, 10, 4, 12, False, True))
        self.assertEqual((p["pitchRates"], p["pitchLevels"], p["lfoSpeed"], p["pitchModSens"]), ([99] * 4, [50] * 4, 35, 3))
        self.assertEqual(dx_patch(operators=[{"ratio": 2, "level": 50}])["operators"][0]["coarse"], 2)      # plain dicts work
        self.assertEqual(dx_patch(algorithm=32, operators=[dx_op()] * 6)["operators"][5]["outputLevel"], 99)  # all carriers
        self.assertEqual(dx_carriers(5), (1, 3, 5))
        self.assertEqual(dx_carriers(32), (1, 2, 3, 4, 5, 6))

    def test_dx_errors_list_what_is_valid(self):
        self.assertIn("1..32", message(lambda: dx_patch(algorithm=33)))
        self.assertIn("DX_ALGORITHMS", message(lambda: dx_patch(algorithm=0)))
        self.assertIn("0..7", message(lambda: dx_patch(feedback=9)))
        self.assertIn("6 operators", message(lambda: dx_patch(operators=[{}] * 7)))
        self.assertIn("did you mean bell", message(lambda: dx_op(env="bel")))
        self.assertIn("organ, piano, pluck, bell", message(lambda: dx_op(env="xx")))
        self.assertIn("cannot be reached", message(lambda: dx_op(ratio=100)))
        self.assertIn("positive", message(lambda: dx_op(ratio=0)))
        self.assertIn("output_level must be 0..99", message(lambda: dx_op(level=120)))
        self.assertIn("ratio, fixed_hz, env", message(lambda: dx_op(foo=1)))
        self.assertIn("not both", message(lambda: dx_op(ratio=1, fixed_hz=100)))
        self.assertIn("-7..7", message(lambda: dx_op(detune=9)))
        self.assertIn("4 numbers", message(lambda: dx_op(rates=[1, 2, 3])))
        self.assertIn("(attack, decay, sustain, release)", message(lambda: dx_op(env=(1, 2))))
        self.assertIn("triangle, saw_down", message(lambda: dx_patch(lfo_wave="wobble")))
        self.assertIn("algorithm, feedback", message(lambda: dx_patch(alg=3)))
        self.assertIn("operator 2", message(lambda: dx_patch(operators=[dx_op(), {"level": 500}])))
        self.assertIn("must be a dict", message(lambda: studio_song().instrument("DX Bell").update(dx=5)))
        with self.assertRaises(ValueError):
            dx_carriers(40)

    def test_song_dx_and_merge(self):
        s = studio_song()
        bell = s.dx("My Bell", algorithm=5, feedback=3, operators=[dx_op(ratio=1, level=96, env="bell"),
                                                                    dx_op(ratio=3.5, level=66, env="pluck", velocity=5)],
                    lfo_pmd=4, release_ms=50)
        self.assertEqual((bell.family, bell.kind, bell.id, bell.release_ms), ("dx", "synth", 178, 50))
        self.assertEqual((bell.dx["algorithm"], bell.dx["feedback"], bell.dx["lfoPmd"], len(bell.dx["operators"])), (5, 3, 4, 6))
        bell.update(dx=dict(feedback=6))                                          # merge keeps the operators
        self.assertEqual((bell.dx["feedback"], bell.dx["operators"][1]["velocitySens"], bell.dx["algorithm"]), (6, 5, 5))
        bell.update(dx=dict(operators=[dx_op(ratio=2)]))                          # operators= replaces all six
        self.assertEqual([o["outputLevel"] for o in bell.dx["operators"]], [99, 0, 0, 0, 0, 0])
        soft = s.dx("Soft EP", base="DX E.Piano", feedback=1, lfo_pmd=6)
        ref = s.instrument("DX E.Piano").dx
        self.assertEqual((soft.dx["feedback"], soft.dx["lfoPmd"], soft.dx["operators"], soft.dx["algorithm"]),
                         (1, 6, ref["operators"], ref["algorithm"]))
        self.assertNotEqual(ref["feedback"], 1)                                   # the preset itself is untouched
        raw = s.new_instrument("Raw", kind="synth", dx=dx_patch(algorithm=2, operators=[dx_op(ratio=1)]))
        self.assertEqual(raw.dx["algorithm"], 2)
        raw.dx = None
        self.assertNotIn("dx", raw.data)
        s.keys.instrument = bell
        s.keys.note("C4", 4)
        self.assertEqual(s.check(), [])
        self.assertIn("needs operators", message(lambda: s.dx("X")))
        self.assertIn("DX E.Piano", message(lambda: s.dx("X")))
        self.assertIn("has no dx patch", message(lambda: s.dx("X", base="Saw Lead", feedback=2)))
        self.assertIn("needs the studio console", message(lambda: Song("genesis").dx("X", operators=[dx_op()])))

    def test_every_dx_preset_is_valid_for_the_checker(self):
        from chiptune.synth import dx_problem
        s = studio_song()
        for name in s.instrument_names(family="dx"):
            self.assertIsNone(dx_problem(s.instrument(name).dx), name)
        self.assertIn("silent", dx_problem(dx_patch(algorithm=1, operators=[dx_op(level=0), dx_op(level=99)])))
        self.assertIn("6 entries", dx_problem({"algorithm": 1, "operators": [{}]}))
        self.assertIn("outside 1..32", dx_problem({"algorithm": 40, "operators": []}))


class EffectsTests(unittest.TestCase):
    def test_methods_set_merge_and_chain(self):
        s = studio_song()
        fx = s.effects
        self.assertFalse(fx)
        self.assertEqual((fx.data, fx.active, repr(fx)), (None, [], "<Effects none>"))
        self.assertIs(fx.reverb(size=0.7, decay=2.6, damping=0.4, pre_delay_ms=20, low_cut_hz=180, level=0.5), fx)
        self.assertEqual(fx.data, {"reverb": {"enabled": True, "size": 0.7, "decaySeconds": 2.6, "damping": 0.4, "preDelayMs": 20,
                                              "lowCutHz": 180, "level": 0.5}})
        fx.reverb(level=0.3)                                                      # only what is passed changes
        self.assertEqual((fx.data["reverb"]["level"], fx.data["reverb"]["size"]), (0.3, 0.7))
        fx.limiter().compressor(threshold_db=-18, ratio=2.5, attack_ms=20, release_ms=200, makeup_db=8).chorus(rate_hz=0.5, depth_ms=3, voices=3, level=0.6)
        fx.delay(3, feedback=0.42, ping_pong=False, low_cut_hz=250, high_cut_hz=5000, level=0.55)
        self.assertEqual(list(fx.data), ["reverb", "delay", "chorus", "compressor", "limiter"])     # the studio's order
        self.assertEqual(fx.data["delay"], {"enabled": True, "timeSteps": 3, "timeMs": 0, "feedback": 0.42, "pingPong": False,
                                            "lowCutHz": 250, "highCutHz": 5000, "level": 0.55})
        self.assertEqual(fx.data["chorus"], {"enabled": True, "rateHz": 0.5, "depthMs": 3, "voices": 3, "level": 0.6})
        self.assertEqual(fx.data["compressor"], {"enabled": True, "thresholdDb": -18, "ratio": 2.5, "attackMs": 20, "releaseMs": 200, "makeupDb": 8})
        self.assertEqual(fx.data["limiter"], {"enabled": True, "ceilingDb": -0.3, "releaseMs": 120})
        self.assertEqual(fx.get("limiter"), {"enabled": True, "ceiling_db": -0.3, "release_ms": 120})
        self.assertEqual(fx.get("reverb")["decay"], 2.6)
        self.assertTrue(fx and fx.is_on("delay"))
        self.assertEqual(fx.active, ["reverb", "delay", "chorus", "compressor", "limiter"])
        self.assertIn("limiter(ceiling_db=-0.3", fx.describe())
        fx.off("delay")
        self.assertEqual((fx.is_on("delay"), fx.data["delay"]["feedback"]), (False, 0.42))
        fx.delay()                                                                # calling it switches it on again
        self.assertTrue(fx.is_on("delay"))
        fx.delay(enabled=False)
        self.assertFalse(fx.is_on("delay"))
        fx.remove("chorus")
        self.assertNotIn("chorus", fx.data)
        self.assertIsNone(fx.get("chorus"))
        fx.off()
        self.assertEqual(fx.active, [])
        fx.remove()
        self.assertIsNone(fx.data)
        self.assertNotIn("fx", s.to_dict())
        self.assertIs(s.effects, fx)
        self.assertEqual(s.to_dict()["instruments"], Song("studio").to_dict()["instruments"])

    def test_delay_times(self):
        s = studio_song()
        for time, steps in (("1/8", 2), ("1/8.", 3), ("1/8d", 3), ("1/8t", 1.333333), ("1/4", 4), ("1/16", 1), ("1/4.", 6), ("1/2", 8),
                            (3, 3), (2.5, 2.5), ("0.75b", 3), ("1bar", 16), ("5", 5)):
            s.effects.delay(time)
            self.assertEqual(s.effects.get("delay")["time_steps"], steps, time)
        s6 = Song("studio", steps_per_beat=6)
        self.assertEqual(s6.effects.delay("1/8t").get("delay")["time_steps"], 2)
        self.assertEqual(s6.effects.delay("1/8.").get("delay")["time_steps"], 4.5)
        s.effects.delay(time_ms=120)
        self.assertEqual(s.effects.get("delay")["time_ms"], 120)
        s.effects.delay("1/8")                                                    # a step time clears the ms time again
        self.assertEqual((s.effects.get("delay")["time_ms"], s.effects.get("delay")["time_steps"]), (0, 2))
        self.assertIn("'1/8.' dotted", message(lambda: s.effects.delay("eighth")))
        self.assertIn("not both", message(lambda: s.effects.delay(3, time_ms=100)))
        self.assertIn("more than 0", message(lambda: s.effects.delay(0)))
        self.assertIn("1..4000", message(lambda: s.effects.delay(time_ms=9000)))

    def test_validation(self):
        fx = studio_song().effects
        self.assertIn("delay feedback must be 0..0.95", message(lambda: fx.delay(feedback=1)))
        self.assertIn("reverb decay must be 0.1..20", message(lambda: fx.reverb(decay=30)))
        self.assertIn("0..1", message(lambda: fx.reverb(size=2)))
        self.assertIn("1..4", message(lambda: fx.chorus(voices=9)))
        self.assertIn("-60..0", message(lambda: fx.compressor(threshold_db=3)))
        self.assertIn("1..20", message(lambda: fx.compressor(ratio=0.5)))
        self.assertIn("-12..0", message(lambda: fx.limiter(ceiling_db=1)))
        self.assertIn("did you mean hall", message(lambda: fx.preset("halll")))
        self.assertIn("room, plate, hall", message(lambda: fx.preset()))
        self.assertIn("reverb, delay, chorus, compressor, limiter", message(lambda: fx.off("flanger")))
        self.assertIn("reverb, delay, chorus, compressor, limiter", message(lambda: fx.get("echo")))
        self.assertIsNone(fx.data)                                                # failed calls created nothing ...
        fx.reverb()
        message(lambda: fx.reverb(size=5))
        self.assertEqual(fx.data["reverb"]["size"], 0.6)                          # ... and changed nothing

    def test_presets(self):
        self.assertEqual(sorted(chiptune.FX_PRESETS), ["ambient", "cathedral", "dub", "glue", "hall", "limiter", "master", "ping_pong",
                                                       "plate", "room", "slapback", "synthwave"])
        for name, blocks in chiptune.FX_PRESETS.items():
            s = studio_song()
            self.assertIs(s.effects.preset(name), s.effects)
            self.assertEqual(sorted(s.effects.active), sorted(blocks), name)
            s.lead.note("C5", 4)
            self.assertEqual(s.check(), [], name)
        s = studio_song()
        s.effects.preset("hall", "master")
        self.assertEqual(s.effects.active, ["reverb", "compressor", "limiter"])
        self.assertEqual((s.effects.get("reverb")["decay"], s.effects.get("compressor")["makeup_db"]), (3.2, 3))
        s.effects.reverb(level=0.9).preset("room")                                # a preset resets its own effects completely
        self.assertEqual((s.effects.get("reverb")["level"], s.effects.get("reverb")["decay"]), (0.4, 0.8))
        self.assertEqual(s.effects.active, ["reverb", "compressor", "limiter"])   # ... and leaves the others alone
        s.effects.preset("Ping Pong")
        self.assertEqual(s.effects.get("delay")["time_steps"], 3)
        sw = studio_song().effects.preset("synthwave")
        self.assertEqual(sw.active, ["reverb", "delay", "chorus", "compressor", "limiter"])

    def test_legacy_echo_is_switched_off_visibly(self):
        s = studio_song()
        self.assertTrue(s.echo)
        s.effects.chorus().limiter().compressor()
        self.assertTrue(s.echo)                                                   # only reverb / delay touch the echo
        s.effects.reverb()
        self.assertFalse(s.echo)
        self.assertFalse(s.to_dict()["echoEnabled"])
        s.lead.note("C5", 4)
        self.assertIn("legacy echo (song.echo) was switched off", s.summary())
        self.assertEqual(s.check(), [])
        s.echo = True                                                             # insisting on both is allowed but reported
        self.assertIn("legacy echo", " ".join(s.check()))
        s2 = studio_song()
        s2.effects.delay(enabled=False)
        self.assertTrue(s2.echo)                                                  # a disabled delay leaves the echo alone
        s3 = studio_song()
        s3.lead.send(delay=0.3)                                                   # a send that creates the effect counts too
        self.assertFalse(s3.echo)
        n = Song("nes")
        n.effects.reverb()
        n["Pulse 1"].note("C5", 4)
        self.assertNotIn("legacy echo", n.summary())                              # the NES never had the echo on
        self.assertEqual(n.check(), [])                                           # fx work on every console

    def test_song_fx_is_the_fx_track_and_says_so(self):
        s = studio_song()
        self.assertEqual(s.fx.name, "FX")
        m = message(lambda: s.fx.reverb(size=1), AttributeError)
        self.assertIn("song.effects.reverb", m)
        self.assertIn("track.send", m)
        self.assertIn("song.effects", message(lambda: Song("nes").fx, AttributeError))
        with self.assertRaises(AttributeError):
            s.lead.nonsense
        self.assertFalse(hasattr(s.lead, "limiter"))
        copy.deepcopy(s.lead.notes)

    def test_summary_lists_the_mix(self):
        s = studio_song()
        s.lead.note("C5", 4)
        base = s.summary()
        for word in ("effects:", "sends:", "sidechain:", "eq:", "automation:"):
            self.assertNotIn(word, base)
        s.effects.preset("synthwave")
        s.lead.send(reverb=0.25, delay=0.35)
        s.pad.duck("Drums", depth=0.5).eq(low_cut_hz=140, high_shelf_db=-2)
        s.pad.sweep("cutoff", -24, 0, at=0, to=16)
        s.fade_out("1bar")
        text = s.summary()
        self.assertIn("effects:\n  reverb(size=0.75", text)
        self.assertIn("sends: Lead (reverb 0.25, delay 0.35)", text)
        self.assertIn("sidechain: Pad <- Drums (depth 0.5, release 180 ms)", text)
        self.assertIn("eq: Pad (low cut 140 Hz, high shelf -2 dB)", text)
        self.assertIn("automation: Pad cutoff linear (2 points, steps 0-16, values -24..0); song master.volume linear", text)


class SendDuckEqTests(unittest.TestCase):
    def test_sends(self):
        s = studio_song()
        t = s.lead
        self.assertEqual(t.sends, {"reverb": 0, "delay": 0, "chorus": 0})
        self.assertIs(t.send(reverb=0.3, delay=0.2), t)
        self.assertEqual((t.reverb_send, t.delay_send, t.chorus_send), (0.3, 0.2, 0))
        self.assertEqual(s.effects.active, ["reverb", "delay"])                   # missing effects are created with defaults
        self.assertEqual(s.effects.get("reverb")["decay"], 2.2)
        t.chorus_send = 0.5
        self.assertTrue(s.effects.is_on("chorus"))
        ch = s.to_dict()["channels"][0]
        self.assertEqual(list(ch), ["name", "instrument", "volume", "pan", "muted", "reverbSend", "delaySend", "chorusSend", "notes"])
        t.send(delay=0)
        self.assertNotIn("delaySend", s.to_dict()["channels"][0])
        s.effects.reverb(decay=4)
        t.send(reverb=0.6)                                                        # an existing effect is not reset
        self.assertEqual(s.effects.get("reverb")["decay"], 4)
        s.effects.off("reverb")
        t.send(reverb=0.4)                                                        # ... and one that was switched off stays off
        self.assertFalse(s.effects.is_on("reverb"))
        self.assertIn("0..1", message(lambda: t.send(reverb=2)))
        self.assertIn("0..1", message(lambda: t.send(chorus=-0.1)))
        self.assertIn("number", message(lambda: t.send(delay="lots")))

    def test_duck(self):
        s = studio_song()
        self.assertIsNone(s.pad.duck_settings)
        self.assertIs(s.pad.duck(), s.pad)                                        # default source: the kit's kick track
        self.assertEqual(s.pad.duck_settings, {"source": 9, "depth": 0.6, "attackMs": 5, "releaseMs": 180})
        s.bass.duck("Drums 2", depth=0.4, attack_ms=2, release_ms=90)
        self.assertEqual(s.bass.duck_settings, {"source": 10, "depth": 0.4, "attackMs": 2, "releaseMs": 90})
        s.keys.duck(s["Drums"], 0.2)
        s.arp.duck(9)
        self.assertEqual((s.keys.duck_settings["source"], s.keys.duck_settings["depth"], s.arp.duck_settings["source"]), (9, 0.2, 9))
        s.sub.name = "Kick"                                                       # a track named Kick wins over the kit lookup
        s.lead.duck()
        self.assertEqual(s.lead.duck_settings["source"], 7)
        self.assertEqual(list(s.to_dict()["channels"][3]), ["name", "instrument", "volume", "pan", "muted", "duck", "notes"])
        s.pad.duck(None)
        self.assertIsNone(s.pad.duck_settings)
        self.assertNotIn("duck", s.to_dict()["channels"][3])
        s.bass.duck_settings = None
        self.assertNotIn("duck", s.to_dict()["channels"][6])
        self.assertIn("cannot duck itself", message(lambda: s.pad.duck(s.pad)))
        self.assertIn("cannot duck itself", message(lambda: s["Drums"].duck("drums")))
        self.assertIn("no track 'nope'", message(lambda: s.pad.duck("nope"), KeyError))
        self.assertIn("duck depth must be 0..1", message(lambda: s.pad.duck("Drums", depth=2)))
        nes = Song("nes")
        nes["Pulse 1"].duck()                                                     # works on classic consoles: the kick's channel
        self.assertEqual(nes["Pulse 1"].duck_settings["source"], nes.kit.piece("kick").track.index)
        self.assertIn("no kick", message(lambda: Song("atari2600")["Channel 0"].duck()))

    def test_eq(self):
        s = studio_song()
        self.assertIs(s.pad.eq(low_cut_hz=140), s.pad)
        self.assertEqual(s.pad.eq_settings, {"lowCutHz": 140, "highCutHz": 0, "lowShelfDb": 0, "highShelfDb": 0, "lowShelfHz": 200, "highShelfHz": 4000})
        s.pad.eq(high_shelf_db=-3, high_shelf_hz=6000)                            # merge
        self.assertEqual((s.pad.eq_settings["lowCutHz"], s.pad.eq_settings["highShelfDb"], s.pad.eq_settings["highShelfHz"]), (140, -3, 6000))
        s.pad.eq(low_cut_hz=0, high_cut_hz=8000, low_shelf_db=2, low_shelf_hz=120)
        self.assertEqual(s.pad.eq_settings, {"lowCutHz": 0, "highCutHz": 8000, "lowShelfDb": 2, "highShelfDb": -3, "lowShelfHz": 120, "highShelfHz": 6000})
        self.assertEqual(s.to_dict()["channels"][3]["eq"], s.pad.eq_settings)
        s.pad.eq_settings = None
        self.assertNotIn("eq", s.to_dict()["channels"][3])
        self.assertIn("-24..24", message(lambda: s.pad.eq(low_shelf_db=40)))
        self.assertIn("0..20000", message(lambda: s.pad.eq(low_cut_hz=-5)))


class AutomationTests(unittest.TestCase):
    def test_automate_points_and_params(self):
        s = studio_song()
        t = s.pad
        self.assertEqual((t.automation, t.lane("cutoff"), t.automation_value("cutoff", 5)), (None, [], None))
        self.assertIs(t.automate("cutoff", [(0, -24), (s.bar(4), 0), (s.bar(2), -6.5)]), t)       # sorted by step
        self.assertEqual(t.automation, [{"param": "cutoff", "curve": "linear", "points": [
            {"step": 0, "value": -24}, {"step": 32, "value": -6.5}, {"step": 64, "value": 0}]}])
        self.assertEqual(t.lane("cutoff"), [(0, -24), (32, -6.5), (64, 0)])
        t.automate("pitch_bend", {0: 0, 8.5: 2}, curve="smooth")                     # dict + fractional steps
        t.automate("reverb", [(0, 0.5)])                                             # alias of reverb_send
        t.automate("pitchBend", [(16, -1)])                                          # camelCase accepted
        self.assertEqual([ln["param"] for ln in t.automation], ["cutoff", "pitchBend", "reverbSend"])
        self.assertEqual(t.lane("pitch_bend"), [(0, 0), (8.5, 2), (16, -1)])
        self.assertEqual(t.automation[1]["curve"], "smooth")                         # curve=None kept the lane's curve
        for name, canon in (("volume", "volume"), ("pan", "pan"), ("resonance", "resonance"), ("delay_send", "delaySend"),
                            ("chorus_send", "chorusSend"), ("Cutoff", "cutoff"), ("bend", "pitchBend")):
            x = studio_song().lead.automate(name, [(0, 0.5)])
            self.assertEqual(x.automation[0]["param"], canon)
        self.assertEqual(list(s.to_dict()["channels"][3]), ["name", "instrument", "volume", "pan", "muted", "automation", "notes"])
        t.clear_automation("cutoff")
        self.assertEqual([ln["param"] for ln in t.automation], ["pitchBend", "reverbSend"])
        t.clear_automation()
        self.assertIsNone(t.automation)
        self.assertNotIn("automation", s.to_dict()["channels"][3])

    def test_errors_list_valid_values(self):
        s = studio_song()
        t = s.pad
        m = message(lambda: t.automate("cutof", [(0, 1)]))
        for word in ("volume", "pan", "cutoff", "resonance", "pitch_bend", "reverb_send", "delay_send", "chorus_send", "semitones"):
            self.assertIn(word, m)
        for param, value, rng in (("cutoff", 200, "-96..96"), ("volume", 3, "0..2"), ("pan", -2, "-1..1"), ("resonance", 1.5, "0..1"),
                                  ("pitch_bend", 60, "-48..48"), ("reverb_send", 2, "0..1")):
            self.assertIn(rng, message(lambda: t.automate(param, [(0, value)])), param)
        self.assertIn("non-empty list of (step, value)", message(lambda: t.automate("cutoff", [])))
        self.assertIn("(step, value)", message(lambda: t.automate("cutoff", [(0, 1, 2)])))
        self.assertIn("(step, value)", message(lambda: t.automate("cutoff", 5)))
        self.assertIn("linear, step, smooth", message(lambda: t.automate("cutoff", [(0, 1)], curve="bezier")))
        self.assertIn("cannot be negative", message(lambda: t.automate("cutoff", [(-1, 1)])))
        self.assertIn("song.bar", message(lambda: t.automate("cutoff", [("bar 2", 1)])))
        self.assertIn("number", message(lambda: t.automate("cutoff", [(0, "open")])))
        self.assertIn("track.automate", message(lambda: s.automate("cutoff", [(0, 1)])))
        self.assertIn("master.volume, fx.reverb.level, fx.delay.level, fx.delay.feedback, fx.chorus.level", message(lambda: s.automate("x", [(0, 1)])))
        self.assertIn("0..0.95", message(lambda: s.automate("fx.delay.feedback", [(0, 1)])))
        self.assertIn("must end after it starts", message(lambda: t.sweep("cutoff", 0, 1, at=4, to=4)))
        self.assertIn("not both", message(lambda: t.sweep("cutoff", 0, 1, at=0, to=4, length=4)))
        self.assertIsNone(t.automation)
        self.assertIsNone(s.automation)

    def test_merging_keeps_other_stretches(self):
        t = studio_song().pad
        t.automate("cutoff", [(0, -30), (64, 0)])
        t.automate("cutoff", [(64, 5), (128, 22)])                                   # next stretch: jump at 64
        self.assertEqual(t.lane("cutoff"), [(0, -30), (64, 0), (64, 5), (128, 22)])
        self.assertAlmostEqual(t.automation_value("cutoff", 32), -15)
        self.assertEqual((t.automation_value("cutoff", 63.999) < 0, t.automation_value("cutoff", 64), t.automation_value("cutoff", 500)), (True, 5, 22))
        before = [t.automation_value("cutoff", x) for x in (0, 8, 15.99, 48.01, 56, 64, 100, 128)]
        t.automate("cutoff", [(16, -10), (48, -10)])                                 # rewrites only its own range ...
        self.assertEqual(t.lane("cutoff"), [(0, -30), (16, -22.5), (16, -10), (48, -10), (48, -7.5), (64, 0), (64, 5), (128, 22)])
        after = [t.automation_value("cutoff", x) for x in (0, 8, 15.99, 48.01, 56, 64, 100, 128)]
        for x, y in zip(before, after):                                              # ... the rest sounds exactly as before
            self.assertAlmostEqual(x, y)
        self.assertEqual([t.automation_value("cutoff", x) for x in (16, 30, 47.9)], [-10, -10, -10])
        t.automate("cutoff", [(0, -20), (64, 1)])                                    # rewriting the first stretch
        self.assertEqual(t.lane("cutoff"), [(0, -20), (64, 1), (64, 5), (128, 22)])
        self.assertEqual(t.automation_value("cutoff", 0), -20)
        t.automate("cutoff", [(64, 5), (128, 22)])                                   # writing the same stretch twice adds nothing
        self.assertEqual(t.lane("cutoff"), [(0, -20), (64, 1), (64, 5), (128, 22)])
        t.automate("cutoff", [(0, -20), (128, 9)])                                   # rewriting everything leaves no stale points
        self.assertEqual(t.lane("cutoff"), [(0, -20), (128, 9)])
        h = studio_song().pad                                                        # a later stretch does not bend the earlier one:
        h.sweep("cutoff", 12, 0, at=64, to=80)                                       # the value holds at 0 from 80 on ...
        h.sweep("cutoff", -30, 12, at=96, to=160)                                    # ... and jumps (not ramps) to -30 at 96
        self.assertEqual(h.lane("cutoff"), [(64, 12), (80, 0), (96, 0), (96, -30), (160, 12)])
        self.assertEqual((h.automation_value("cutoff", 90), h.automation_value("cutoff", 95.99), h.automation_value("cutoff", 96)), (0, 0, -30))
        t.automate("cutoff", [(200, 3)])                                             # a single point just lands
        t.automate("cutoff", [(200, 4)])
        self.assertEqual(t.lane("cutoff")[-1], (200, 4))
        t.automate("cutoff", [(8, 1)], replace=True)
        self.assertEqual(t.lane("cutoff"), [(8, 1)])

    def test_value_interpolation_matches_the_engine_rules(self):
        t = studio_song().pad
        t.automate("cutoff", [(10, 0), (20, 10)])
        self.assertEqual([t.automation_value("cutoff", x) for x in (0, 10, 15, 20, 99)], [0, 0, 5, 10, 10])   # holds before / after
        t.automate("cutoff", [(10, 0), (20, 10)], curve="step")
        self.assertEqual([t.automation_value("cutoff", x) for x in (10, 19.9, 20)], [0, 0, 10])
        t.automate("cutoff", [(10, 0), (20, 10)], curve="smooth")
        self.assertEqual([t.automation_value("cutoff", x) for x in (10, 15, 20)], [0, 5, 10])
        self.assertAlmostEqual(t.automation_value("cutoff", 12.5), 10 * (0.25 * 0.25 * (3 - 0.5)))
        self.assertEqual(t.automation[0]["curve"], "smooth")

    def test_sweep_and_fades(self):
        s = studio_song(bars=8)
        t = s.pad
        t.volume = 0.6
        t.sweep("cutoff", -30, 0, at=0, to=s.bar(4), curve="smooth")
        t.sweep("cutoff", 0, 12, at=s.bar(4), length="2bar", then=-3)
        self.assertEqual(t.lane("cutoff"), [(0, -30), (64, 0), (96, 12), (96, -3)])
        self.assertEqual(t.automation[0]["curve"], "smooth")
        t.sweep("pan", -1, 1)                                                        # no to / length: to the end of the song
        self.assertEqual(t.lane("pan"), [(0, -1), (128, 1)])
        t.fade_in("2bar")
        self.assertEqual(t.lane("volume"), [(0, 0), (32, 0.6)])
        t.fade_out("1bar")                                                           # ends with the song
        self.assertEqual(t.lane("volume"), [(0, 0), (32, 0.6), (112, 0.6), (128, 0)])
        u = s.lead
        u.fade_in(8, at=16, level=0.9)
        u.fade_out("2b", at=64, restore=True)
        self.assertEqual(u.lane("volume"), [(16, 0), (24, 0.9), (64, 0.9), (64, 1), (72, 0), (72, 1)])
        self.assertEqual(u.automation_value("volume", 80), 1)

    def test_song_level_automation(self):
        s = studio_song(bars=8)
        self.assertIs(s.automate("master.volume", [(0, 1), (s.bar(8), 0.6)]), s)
        s.automate("delay_feedback", [(0, 0.3)])
        s.automate("fx.reverb.level", [(0, 0.2), (16, 0.8)], curve="step")
        s.sweep("chorus_level", 0, 1.5, at=16, length="1bar", then=0.7)
        self.assertEqual([ln["param"] for ln in s.automation], ["master.volume", "fx.delay.feedback", "fx.reverb.level", "fx.chorus.level"])
        self.assertEqual(s.lane("fx.chorus.level"), [(16, 0), (32, 1.5), (32, 0.7)])
        self.assertEqual(s.lane("master_volume"), [(0, 1), (128, 0.6)])
        self.assertEqual(s.to_dict()["automation"], s.automation)
        self.assertEqual(list(s.to_dict())[-1], "automation")
        f = studio_song(bars=4)
        f.fade_in("1bar").fade_out("2bar")
        self.assertEqual(f.lane("master.volume"), [(0, 0), (16, 1), (32, 1), (64, 0)])
        g = studio_song()
        g.lead.seq("C5:16 | D5:16 | E5:16 | F5:16 | G5:16 | A5:16")                # fade_out follows the real length
        g.fade_out("1bar", level=0.8)
        self.assertEqual(g.lane("master.volume"), [(80, 0.8), (96, 0)])

    def test_automation_is_section_relative_and_repeats_with_the_section(self):
        s = studio_song()
        s.pad.instrument = "Juno Pad"

        @s.section("build", bars=4)
        def build(sec):
            sec.pad.comp("Am F C G")
            sec.pad.sweep("cutoff", -30, 12, curve="smooth")                         # no to / length: the whole section
            sec.pad.automate("resonance", [(sec.bar(2), 0.3), (sec.bar(3, 2), 0.6)])
            if sec.index == 0:
                sec.pad.fade_in("1bar")
            sec.sweep("fx.delay.feedback", 0.3, 0.7, at=sec.bar(3), then=0.3)        # song automation, also relative

        @s.section("drop", bars=2)
        def drop(sec):
            sec.pad.comp("F G")
            sec.pad.sweep("cutoff", 12, 0, length="1bar")
            sec.lead.note("C5", 8)
            sec.lead.fade_out("1bar", restore=True)                                  # ends with the section

        s.arrange("build drop build drop")
        self.assertEqual(s.pad.lane("cutoff"), [(0, -30), (64, 12), (80, 0), (96, 0), (96, -30), (160, 12), (176, 0)])
        self.assertEqual(s.pad.lane("resonance"), [(32, 0.3), (56, 0.6), (128, 0.6), (128, 0.3), (152, 0.6)])     # held, then a jump
        self.assertEqual(s.pad.lane("volume"), [(0, 0), (16, 1)])
        self.assertEqual(s.lane("fx.delay.feedback"), [(48, 0.3), (64, 0.7), (64, 0.3), (144, 0.3), (160, 0.7), (160, 0.3)])
        self.assertEqual(s.lead.lane("volume"), [(80, 1), (96, 0), (96, 1), (176, 1), (192, 0), (192, 1)])
        self.assertEqual(s._section_end, None)
        s.pad.sweep("pan", 0, 1)                                                     # outside sections again: to the song end
        self.assertEqual(s.pad.lane("pan"), [(0, 0), (192, 1)])
        self.assertEqual([w for w in s.check() if "automation" in w], ["song: fx.delay.feedback automation is set but the delay effect is not enabled (song.effects.delay(...))"])


class VelocityPanTests(unittest.TestCase):
    def test_note_methods_take_velocity_and_pan(self):
        s = studio_song()
        t = s.keys
        t.note("C4", 4, velocity=100, pan=-0.5)
        t.chord("Am", 4, velocity=90, pan=0.25)
        t.strum("Dm", 4, velocity=80, pan=0.1)
        t.chord("G", 4, strum=1, velocity=70)
        t.seq("C5:2 E5:2:vel50 G5:2:pan0.5", velocity=110, pan=-1)
        t.comp("Am F", rhythm="x---", each=4, velocity=60, pan=0.3)
        t.arp("Am", rate=2, each=8, velocity=55, pan=-0.2)
        t.rhythm("x.x.", "C3", velocity=44, pan=1)
        t.notes_at([(0, "C6", 2), (2, "D6", 2, 12, None, 99, -0.75), {"step": 4, "pitch": "E6", "velocity": 33, "pan": 0.5}], at=64, velocity=77)
        t.place(pattern("C2:4"), velocity=66, pan=0)
        s.bass.bass("Am", each=4, velocity=101)
        by_pitch = {}
        for n in t.notes:
            by_pitch.setdefault((n.step, n.pitch), n)
        first = t.notes[0]
        self.assertEqual((first.velocity, first.pan), (100, -0.5))
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 4 <= n.step < 8}, {(90, 0.25)})
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 8 <= n.step < 12}, {(80, 0.1)})
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 12 <= n.step < 16}, {(70, None)})
        seq = [(n.velocity, n.pan) for n in t.notes if 16 <= n.step < 22]
        self.assertEqual(seq, [(110, -1), (50, -1), (110, 0.5)])                     # per-note modifiers win over the defaults
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 22 <= n.step < 30}, {(60, 0.3)})
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 30 <= n.step < 38}, {(55, -0.2)})
        self.assertEqual({(n.velocity, n.pan) for n in t.notes if 38 <= n.step < 42}, {(44, 1)})
        self.assertEqual([(n.velocity, n.pan) for n in t.notes if 64 <= n.step < 69], [(77, None), (99, -0.75), (33, 0.5)])
        self.assertEqual((t.notes[-1].velocity, t.notes[-1].pan), (66, 0))
        self.assertEqual({n.velocity for n in s.bass.notes}, {101})
        d = s.to_dict()["channels"][4]["notes"]
        self.assertEqual(d[0], {"step": 0, "length": 4, "pitch": 60, "volume": 15, "velocity": 100, "pan": -0.5})
        self.assertEqual(list(d[0]), ["step", "length", "pitch", "volume", "velocity", "pan"])
        self.assertIn("vel100", repr(first))
        self.assertIn("pan-0.5", repr(first))
        self.assertEqual(s.check(), [])
        self.assertEqual(Song.from_dict(s.to_dict()).to_dict(), s.to_dict())

    def test_plain_writes_do_not_add_velocity_or_pan(self):
        s = studio_song()
        s.keys.seq("C4:4 [E4 G4]:4").chord("Am", 4).comp("F", each=4)
        s.drums(kick="x...x...")
        for ch in s.to_dict()["channels"]:
            for n in ch["notes"]:
                self.assertNotIn("velocity", n)
                self.assertNotIn("pan", n)

    def test_seq_modifiers(self):
        p = pattern("C4:4:vel90 E4:vel1:2 G4:v12:vel127:pan-0.5 [C4 E4]:4:panL A4:panR B4:panC C5:pan0.25 D5:VEL64:PAN1")
        got = [(e.pitch, e.length, e.volume, e.velocity, e.pan) for e in p.events]
        self.assertEqual(got, [(60, 4, None, 90, None), (64, 2, None, 1, None), (67, 1, 12, 127, -0.5), (60, 4, None, None, -1),
                               (64, 4, None, None, -1), (69, 1, None, None, 1), (71, 1, None, None, 0), (72, 1, None, None, 0.25),
                               (74, 1, None, 64, 1)])
        self.assertEqual(pattern("C4:v13").events[0].volume, 13)                     # :v is still the volume ...
        self.assertEqual(pattern("C4:V13").events[0].volume, 13)
        self.assertIsNone(pattern("C4:v13").events[0].velocity)                      # ... and never the velocity
        self.assertEqual(pattern("C4:vel0").events[0].velocity, 0)
        self.assertEqual(pattern("V12 C4:vel70").events[0].volume, 12)               # the V directive is the default volume
        self.assertIn("velocity must be 0..127", message(lambda: pattern("C4:vel200")))
        self.assertIn(":vel0 .. :vel127", message(lambda: pattern("C4:velx")))
        self.assertIn(":vel0 .. :vel127", message(lambda: pattern("C4:vel")))
        self.assertIn("pan must be", message(lambda: pattern("C4:pan3")))
        self.assertIn(":panL", message(lambda: pattern("C4:panx")))
        self.assertIn("velVELOCITY", message(lambda: pattern("C4:q5")))
        self.assertIn("vel90", repr(p.events[0]))
        t = studio_song().lead
        t.seq("C4:4:vel90 R:4 E4:4 ~:4")                                             # ties keep the modifiers
        self.assertEqual([(n.length, n.velocity) for n in t.notes], [(4, 90), (8, None)])

    def test_validation(self):
        t = studio_song().lead
        self.assertIn("0..127", message(lambda: t.note("C4", velocity=200)))
        self.assertIn("did you mean 64", message(lambda: t.note("C4", velocity=0.5)))
        self.assertIn("0..127", message(lambda: t.note("C4", velocity=-1)))
        self.assertIn("number", message(lambda: t.note("C4", velocity="hard")))
        self.assertIn("-1 (left) .. 1 (right)", message(lambda: t.note("C4", pan=2)))
        self.assertIn("-1 (left) .. 1 (right)", message(lambda: t.seq("C4 E4", pan=-3)))
        self.assertIn("velocity, pan", message(lambda: t.notes_at([{"pitch": "C4", "vel": 3}])))
        self.assertIn("velocity[, pan]", message(lambda: t.notes_at([(0, "C4", 1, 2, 3, 4, 5, 6)])))
        self.assertEqual(t.notes, [])
        self.assertIn("0..127", message(lambda: pattern("C4").with_velocity(300)))
        self.assertIn("pan must be", message(lambda: pattern("C4").with_pan(5)))

    def test_pattern_helpers(self):
        p = pattern("C4:2 E4:2 G4:2 C5:2 E5:2 G5:2 C6:2 E6:2")
        v = p.with_velocity(72)
        self.assertEqual({e.velocity for e in v}, {72})
        self.assertEqual({e.velocity for e in p}, {None})                             # transforms return new patterns
        self.assertEqual({e.velocity for e in v.with_velocity(None)}, {None})
        acc = v.accent(4, boost=0, velocity=120)
        self.assertEqual([e.velocity for e in acc], [120, 72, 120, 72, 120, 72, 120, 72])
        self.assertEqual([e.volume for e in acc], [15, None, 15, None, 15, None, 15, None])
        self.assertEqual([e.volume for e in p.with_volume(10).accent(8)], [13, 10, 10, 10, 13, 10, 10, 10])   # unchanged behaviour
        self.assertEqual({e.velocity for e in p.with_volume(10).accent(8)}, {None})
        pan = p.spread_pan(0.6)
        self.assertEqual((pan.events[0].pan, pan.events[-1].pan), (-0.6, 0.6))
        self.assertEqual([e.pan for e in pan], sorted(e.pan for e in pan))
        self.assertEqual({e.pan for e in p.with_pan(-0.25)}, {-0.25})
        self.assertEqual({e.pan for e in p.with_pan(-0.25).with_pan(None)}, {None})
        self.assertEqual(Pattern([]).spread_pan().events, [])
        h1, h2 = v.humanize(0, velocity=10, seed=3), v.humanize(0, velocity=10, seed=3)
        self.assertEqual(h1, h2)                                                      # seeded
        self.assertTrue(all(62 <= e.velocity <= 82 for e in h1) and len({e.velocity for e in h1}) > 2)
        self.assertEqual({e.volume for e in h1}, {None})                              # volume untouched with amount=0
        h3 = p.with_volume(15).humanize(2, seed=1, velocity=5)                        # velocity starts from the volume's
        self.assertTrue(all(117 <= e.velocity <= 127 for e in h3))
        self.assertEqual(p.humanize(2, seed=5), p.humanize(2, seed=5, velocity=0))
        self.assertEqual({e.velocity for e in p.humanize(2, seed=5)}, {None})         # old behaviour: no velocity appears
        # velocity / pan survive every transform and the track round trip
        full = Pattern.from_notes([(0, 2, "C4", 12, None, 90, -0.5), (2, 2, "E4", None, 5)], length=8)
        self.assertEqual([(e.velocity, e.pan) for e in full], [(90, -0.5), (None, None)])
        for q in (full.transpose(2), full.repeat(2), full + full, full | full, full.reverse(), full.stretch(2), full.slice(0, 4),
                  full.shift(2), full.gate(0.5), full.with_volume(3), full.fade(2, 9), full.top(), full.copy(), full * 2,
                  full.with_instrument(7), full.diatonic("C major", 2)):
            self.assertIn((90, -0.5), {(e.velocity, e.pan) for e in q})
            self.assertIn((None, None), {(e.velocity, e.pan) for e in q if e.pitch != q.events[0].pitch} | {(None, None)})
        t = studio_song().lead
        t.place(full)
        self.assertEqual([(e.velocity, e.pan) for e in t.clip(0, 8)], [(90, -0.5), (None, None)])
        u = t._song["Lead 2"]
        u.echo_of(t, delay=2)
        self.assertEqual([(n.velocity, n.pan) for n in u.notes], [(90, -0.5), (None, None)])
        self.assertNotEqual(chiptune.Ev(0, 1, 60, velocity=5), chiptune.Ev(0, 1, 60))

    def test_track_humanize(self):
        def make():
            s = studio_song()
            s.keys.seq("C4:2 E4:2 G4:2 C5:2 E5:2 G5:2 C6:2 E6:2", volume=12)
            return s
        a, b = make(), make()
        self.assertIs(a.keys.humanize(velocity=10, seed=4), a.keys)
        b.keys.humanize(velocity=10, seed=4)
        self.assertEqual(a.to_dict(), b.to_dict())
        self.assertEqual({n.volume for n in a.keys.notes}, {12})
        self.assertTrue(all(92 <= n.velocity <= 112 for n in a.keys.notes))            # around 12 / 15 * 127 = 102
        c = make()
        c.keys.humanize(volume=2, seed=1, start=4, end=8)
        self.assertEqual([n.volume for n in c.keys.notes if not 4 <= n.step < 8], [12] * 6)
        self.assertEqual({n.velocity for n in c.keys.notes}, {None})
        d = make()
        d.keys.humanize()
        self.assertEqual(d.to_dict(), make().to_dict())


class CheckTests(unittest.TestCase):
    def one(self, song, needle):
        hits = [w for w in song.check() if needle in w]
        self.assertEqual(len(hits), 1, (needle, song.check()))
        return hits[0]

    def test_studio_only_features_on_a_classic_console(self):
        n = Song("nes")
        p = n["Pulse 1"]
        p.seq("C5:4 E5:4")
        self.assertEqual(n.check(), [])
        p.instrument.update(filter=dict(cutoff=500))
        w = self.one(n, "ignored on console 'nes'")
        self.assertIn("instrument 'Lead': filter / distortion / unison / sub_level / glide_ms / dx", w)
        p.instrument.filter = None
        for field, value in (("distortion", "fold"), ("unison", 3),("sub_level", 0.5), ("glide_ms", 30), ("dx", dx_patch(operators=[dx_op()]))):
            p.instrument.update(**{field: value})
            self.one(n, "ignored on console 'nes'")
            setattr(p.instrument, field, None)
        self.assertEqual(n.check(), [])
        p.note("G5", 4, velocity=90)
        self.assertIn("track 'Pulse 1': note velocity / pan are ignored", self.one(n, "velocity / pan"))
        p.clear()
        p.note("G5", 4, pan=0.5)
        self.one(n, "velocity / pan")
        p.clear()
        p.seq("C5:4")
        for param in ("cutoff", "resonance", "pitch_bend"):
            p.automate(param, [(0, 0.5)])
            self.assertIn("studio console only", self.one(n, "automation is ignored on console 'nes'"))
            p.clear_automation()
        p.instrument.wave = "supersaw"
        self.one(n, "'supersaw' only exists on the studio console")
        p.instrument.wave = None
        # mixer features are fine everywhere
        n.effects.preset("hall", "master")
        p.send(reverb=0.3).eq(low_cut_hz=100).duck("Noise")
        n["Noise"].note("C4", 1)
        p.automate("volume", [(0, 0.5), (16, 1)]).automate("pan", [(0, 0)]).automate("reverb_send", [(0, 0.2)])
        n.automate("master.volume", [(0, 1)])
        self.assertEqual(n.check(), [])

    def test_sends_need_their_effect(self):
        s = studio_song()
        s.lead.note("C5", 4).send(reverb=0.3, delay=0.2, chorus=0.1)
        self.assertEqual(s.check(), [])
        s.effects.off("reverb")
        self.assertIn("track 'Lead': reverb send is set but the song has no enabled reverb effect", self.one(s, "reverb send"))
        s.effects.remove("delay", "chorus")
        self.assertEqual(len([w for w in s.check() if "send is set" in w]), 3)
        s.effects.reverb().delay().chorus()
        self.assertEqual(s.check(), [])
        t = studio_song()
        t.lead.note("C5", 4)
        t.lead.automate("delay_send", [(0, 0), (8, 0.5)])                             # an automated send needs the effect too
        self.one(t, "delay send automation is set")
        t.effects.delay()
        self.assertEqual(t.check(), [])
        t.automate("fx.reverb.level", [(0, 1)])
        self.one(t, "fx.reverb.level automation is set but the reverb effect is not enabled")

    def test_duck_source_problems(self):
        s = studio_song()
        s.pad.comp("Am")
        s.pad.duck("Drums")
        self.assertIn("track 'Pad': is ducked by track 'Drums', which has no notes", self.one(s, "ducked"))
        s.drums(kick="x...x...x...x...")
        self.assertEqual(s.check(), [])
        s["Drums"].mute()
        self.assertIn("muted", self.one(s, "ducked"))
        s["Drums"].mute(False)
        s["Drums"].volume = 0                                                         # a silent ghost trigger is fine
        self.assertEqual(s.check(), [])
        s["Drums"].volume = 1
        for bad in (3, 99, -1, "x"):                                                   # 3 = the pad itself
            s.pad.duck_settings["source"] = bad
            self.assertIn("is not another track of this song", self.one(s, "duck source"))
        s.pad.duck_settings = None
        self.assertEqual(s.check(), [])

    def test_dx_patch_problems(self):
        s = studio_song()
        i = s.dx("Quiet", algorithm=1, operators=[dx_op(level=0), dx_op(level=90), dx_op(level=0)])
        s.keys.instrument = i
        s.keys.note("C4", 4)
        w = self.one(s, "Quiet")
        self.assertIn("is silent: no carrier operator of dx algorithm 1 (operators 1, 3) has an output level above 0", w)
        i.update(dx=dict(algorithm=16))
        self.assertIn("(operator 1)", self.one(s, "Quiet"))
        i.dx["operators"][0]["outputLevel"] = 80
        self.assertEqual(s.check(), [])
        i.dx["operators"] = i.dx["operators"][:4]
        self.assertIn("exactly 6 entries (OP1..OP6), it has 4", self.one(s, "Quiet"))
        i.update(dx=dict(feedback=1))                                                  # any update pads it back to six
        self.assertEqual(s.check(), [])
        i.dx["algorithm"] = 40
        self.assertIn("outside 1..32", self.one(s, "Quiet"))

    def test_filter_lanes_need_a_filter(self):
        s = studio_song()
        s.pad.comp("Am")
        s.pad.sweep("cutoff", -24, 0, at=0, to=16)
        w = self.one(s, "has cutoff automation")
        self.assertIn("track 'Pad': has cutoff automation but its instrument ('PWM Pad') has no filter", w)
        self.assertIn("family='analog'", w)
        s.pad.instrument = "Juno Pad"
        self.assertEqual(s.check(), [])
        s.pad.instrument = "Saw Pad"
        s.pad.clear_automation()
        s.pad.automate("resonance", [(0, 0.5)])
        self.one(s, "has resonance automation")
        s.instrument("Saw Pad").update(filter=dict(cutoff=900))
        self.assertEqual(s.check(), [])
        m = studio_song()                                                              # one filtered instrument on the track is enough
        m.keys.seq("C4:4 E4:4:iJunoPad")
        m.keys.sweep("cutoff", 0, 5, at=0, to=8)
        self.assertEqual(m.check(), [])
        e = studio_song()                                                              # nothing to say about a lane on an empty track
        e.lead.note("C5", 4)
        e.pad.sweep("cutoff", 0, 5, at=0, to=8)
        self.assertEqual(e.check(), [])
        b = studio_song()
        b.lead.note("C5", 4).automate("pitch_bend", [(0, 0), (4, 2)])                  # bend / pan / volume need no filter
        self.assertEqual(b.check(), [])

    def test_hot_mix_without_limiter(self):
        s = studio_song()
        s.lead.note("C5", 4)
        s.lead.volume = 1.5
        w = self.one(s, "likely hot")
        self.assertIn("track volume above 1 ('Lead')", w)
        self.assertIn("song.effects.limiter()", w)
        s.effects.limiter()
        self.assertEqual(s.check(), [])
        s.effects.off("limiter")
        self.one(s, "likely hot")
        s.lead.volume = 1.0
        self.assertEqual(s.check(), [])
        s.effects.compressor(makeup_db=6)
        self.assertIn("compressor make-up gain +6 dB", self.one(s, "likely hot"))
        s.effects.compressor(makeup_db=0)
        s.automate("master.volume", [(0, 1.4)])
        self.assertIn("master volume automation above 1", self.one(s, "likely hot"))
        s.effects.limiter()
        self.assertEqual(s.check(), [])
        q = studio_song()                                                              # a boosted track without notes / muted is no reason
        q.lead.note("C5", 4)
        q.pad.volume = 2
        q.bass.note("C2", 4)
        q.bass.volume = 2
        q.bass.mute()
        self.assertEqual(q.check(), [])

    def test_hand_written_lane_problems(self):
        d = full_project()
        d["channels"][1]["automation"] = [{"param": "wobble", "curve": "linear", "points": [{"step": 0, "value": 1}]},
                                          {"param": "pan", "curve": "bezier", "points": [{"step": 0, "value": 0}]},
                                          {"param": "volume", "curve": "linear", "points": []}]
        d["automation"] = [{"param": "cutoff", "curve": "linear", "points": [{"step": 0, "value": 1}]}]
        d["instruments"][85]["filter"]["type"] = "comb"
        s = Song.from_dict(d)
        self.assertEqual(s.to_dict(), d)                                               # still kept as written
        ws = s.check()
        self.assertEqual(len(ws), 5, ws)
        self.assertIn("unknown automation param 'wobble'", self.one(s, "wobble"))
        self.assertIn("volume, pan, cutoff", self.one(s, "wobble"))
        self.assertIn("unknown automation curve 'bezier'", self.one(s, "bezier"))
        self.one(s, "automation lane 'volume' has no points")
        self.assertIn("song: unknown automation param 'cutoff'", self.one(s, "song: unknown"))
        self.assertIn("unknown filter type 'comb'", self.one(s, "comb"))

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_engine_reports_the_same_conditions(self):
        """Every condition check() derives from the engine is one the engine's own analysis warns about."""
        cases = []
        s = Song("nes")
        s["Pulse 1"].seq("C5:4:vel90 E5:4").automate("cutoff", [(0, 1)])
        s["Pulse 1"].instrument.update(filter=dict(cutoff=500))
        cases.append((s, ["studio console only", "note velocity / pan", "automation param 'cutoff'"], 3))
        s = studio_song()
        s.lead.note("C5", 4).send(reverb=0.3)
        s.effects.off("reverb")
        s.pad.note("C4", 4)
        s.pad.duck("Drums")
        s.pad.duck_settings["source"] = 3
        s.keys.instrument = s.dx("Quiet", algorithm=1, operators=[dx_op(level=0), dx_op(level=90)])
        s.keys.note("C4", 4)
        cases.append((s, ["reverbSend is set", "duck.source 3", "the patch is silent"], 3))
        with tempfile.TemporaryDirectory() as tmp:
            for n, (song, needles, count) in enumerate(cases):
                mine = song.check()
                self.assertEqual(len(mine), count, mine)
                path = song.save(os.path.join(tmp, "c%d.chiptune.json" % n))
                code, out, err = cli("analyze", path)
                self.assertEqual(code, 0, err)
                engine = json.loads(out)["warnings"]
                self.assertEqual(len(engine), count, engine)
                for needle in needles:
                    self.assertTrue(any(needle in w for w in engine), (needle, engine))
            ok = studio_song()                                                         # and a clean song is clean for both
            ok.effects.preset("synthwave")
            ok.pad.instrument = "Juno Pad"
            ok.pad.comp("Am F").send(reverb=0.4, chorus=0.5).duck("Drums").eq(low_cut_hz=140).sweep("cutoff", -20, 0)
            ok.keys.instrument = "DX E.Piano"
            ok.keys.comp("Am F", rhythm="x--x--x-", velocity=100, pan=-0.2)
            ok.drums(kick="x...x...x...x...", bars=2)
            ok.fade_out("1bar")
            self.assertEqual(ok.check(), [])
            code, out, err = cli("analyze", ok.save(os.path.join(tmp, "ok.chiptune.json")))
            a = json.loads(out)
            self.assertEqual((a["warnings"], a["clippedSamples"], a["limiterMode"]), ([], 0, "lookahead"))


class AnalyzeBridgeTests(unittest.TestCase):
    def song(self):
        s = studio_song(name="Mini")
        s.lead.seq("C5:4 E5:4 G5:8")
        return s

    def test_analyze_flag_is_optional_and_additive(self):
        with session() as d, quiet() as (out, err):
            s = self.song()
            s.load()
            r = read_result(d)
            self.assertEqual(list(r), ["version", "song", "exports", "saves", "play", "warnings"])      # no key unless asked
            self.assertNotIn("analyze", studio.result())
            studio.analyze()
            r = read_result(d)
            self.assertEqual(list(r), ["version", "song", "exports", "saves", "play", "warnings", "analyze"])
            self.assertIs(r["analyze"], True)
            self.assertEqual(r["version"], 1)
            self.assertEqual(r["song"], s.to_dict())
            self.assertIn("queued: mix analysis", out.getvalue())
            studio.analyze(False)
            self.assertNotIn("analyze", read_result(d))
            studio.analyze()
            studio.reset()
            self.assertEqual(read_result(d), {"version": 1, "song": None, "exports": [], "saves": [], "play": False, "warnings": []})

    def test_song_analyze_loads_and_requests(self):
        with session() as d, quiet():
            s = self.song()
            self.assertIs(s.analyze(), s)
            r = read_result(d)
            self.assertEqual((r["song"]["name"], r["analyze"], r["play"]), ("Mini", True, False))
            s.export("mini.wav")                                                       # later calls keep the flag
            self.assertIs(read_result(d)["analyze"], True)
        with session() as d, quiet():
            self.assertIn("call song.load() first", message(studio.analyze))
            self.assertFalse(os.path.exists(os.path.join(d, "result.json")))
            studio.analyze(False)                                                      # switching it off needs no song
        with session() as d, quiet():                                                  # the flag does not leak between sessions
            self.song().load()
            self.assertNotIn("analyze", read_result(d))

    def test_outside_the_studio(self):
        with no_session(), quiet() as (out, err):
            s = self.song()
            self.assertIs(s.analyze(), s)
            studio.analyze()
            self.assertIn("analyze() does nothing here", err.getvalue())
            self.assertNotIn("analyze", studio.result())

    def test_new_fields_travel_in_the_result(self):
        with session() as d, quiet():
            s = self.song()
            s.effects.preset("synthwave")
            s.lead.send(delay=0.3).automate("pan", [(0, -1), (16, 1)])
            s.lead.note("C6", 4, at=16, velocity=99, pan=0.5)
            s.pad.note("C4", 4, instrument="Juno Pad")
            s.pad.duck("Lead")
            s.load()
            r = read_result(d)
            self.assertEqual(r["song"], s.to_dict())
            self.assertEqual(sorted(r["song"]["fx"]), ["chorus", "compressor", "delay", "limiter", "reverb"])
            self.assertEqual(r["song"]["channels"][0]["notes"][-1]["velocity"], 99)
            self.assertFalse(r["song"]["echoEnabled"])
            self.assertEqual(r["warnings"], [])
            s.lead.volume = 1.8
            s.effects.off("limiter")
            s.load()
            self.assertEqual(len(read_result(d)["warnings"]), 1)
            self.assertIn("likely hot", read_result(d)["warnings"][0])


class SynthExampleTests(unittest.TestCase):
    PATH = os.path.join(EXAMPLES_DIR, "studio_synthwave.py")
    # (step, length, pitch, volume, instrument) of every note - a later library change must not move notes
    NOTE_HASHES = {"gameboy_lullaby.py": ("47b24464b6e4c296", 366), "genesis_fm_groove.py": ("d42ba4bb09cae6f4", 1226),
                   "nes_adventure.py": ("9f47f9561af12815", 772), "studio_polyphonic_anthem.py": ("deed733d988f16c9", 3144)}

    def run_example(self, path):
        with session() as d, quiet() as (out, err):
            runpy.run_path(path, run_name="__main__")
            return read_result(d), out.getvalue()

    def test_older_examples_still_write_the_same_notes(self):
        for name, (digest, count) in self.NOTE_HASHES.items():
            r, _ = self.run_example(os.path.join(EXAMPLES_DIR, name))
            s = r["song"]
            notes = [[(n["step"], n["length"], n["pitch"], n["volume"], n.get("instrument")) for n in c["notes"]] for c in s["channels"]]
            self.assertEqual(sum(len(x) for x in notes), count, name)
            self.assertEqual(hashlib.sha256(json.dumps(notes).encode()).hexdigest()[:16], digest, name)
            self.assertEqual({k for c in s["channels"] for n in c["notes"] for k in n} - {"step", "length", "pitch", "volume", "instrument"}, set(), name)
            self.assertEqual({k for c in s["channels"] for k in c}, {"name", "instrument", "volume", "pan", "muted", "notes"}, name)
            self.assertNotIn("fx", s)
            self.assertNotIn("automation", s)

    def test_example_uses_the_features(self):
        r, out = self.run_example(self.PATH)
        d = r["song"]
        self.assertEqual(r["warnings"], [])
        self.assertIn("warnings: none", out)
        s = Song.from_dict(d)
        self.assertEqual(s.check(), [])
        self.assertEqual((s.bars, d["echoEnabled"], d["loop"]), (44, False, False))
        self.assertEqual(sorted(d["fx"]), ["chorus", "compressor", "delay", "limiter", "reverb"])
        self.assertTrue(d["fx"]["limiter"]["enabled"] and d["fx"]["delay"]["pingPong"])
        used = {s.instrument(n.instrument if n.instrument is not None else t._instrument).name for t in s.tracks for n in t.notes}
        for name in ("DX E.Piano", "Tide Bell", "Tide Bass", "Juno Pad", "Supersaw Lead"):
            self.assertIn(name, used)
        self.assertEqual((s.instrument("Tide Bell").family, s.instrument("Tide Bass").family), ("dx", "analog"))
        kick = s.track("Kick")
        self.assertEqual((s.bass.duck_settings["source"], s.pad.duck_settings["source"]), (kick.index, kick.index))
        self.assertEqual({n.pitch for n in kick.notes}, {60})                           # only the kick lives on the trigger track
        self.assertGreater(len(s.pad.lane("cutoff")), 6)
        self.assertEqual(s.lane("master.volume"), [(672, 1), (704, 0)])
        self.assertTrue(any(n.velocity is not None for n in s.keys.notes))
        self.assertGreater(len({n.velocity for n in s.keys.notes}), 5)
        self.assertTrue(all(sum(t.sends.values()) > 0 for t in (s.lead, s.keys, s.arp, s.pad)))
        self.assertEqual(sum(s.bass.sends.values()) + sum(kick.sends.values()), 0)      # bass and kick stay dry
        self.assertEqual(self.run_example(self.PATH)[0], r)                             # deterministic

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_example_mix_measures_well(self):
        r, _ = self.run_example(self.PATH)
        with tempfile.TemporaryDirectory() as tmp:
            proj = os.path.join(tmp, "song.chiptune.json")
            with open(proj, "w", encoding="utf-8") as f:
                json.dump(r["song"], f)
            code, out, err = cli("analyze", proj, "--tail", "2")
            self.assertEqual(code, 0, err)
        a = json.loads(out)
        self.assertEqual(a["warnings"], [])
        self.assertEqual((a["clippedSamples"], a["allSamplesFinite"], a["limiterMode"], a["limiterOverdriven"]), (0, True, "lookahead", False))
        self.assertTrue(-16 <= a["lufs"] <= -11, a["lufs"])
        self.assertLessEqual(a["peakDb"], -0.3)
        self.assertLess(a["limiterGainReductionDb"], 4.5)
        self.assertGreater(a["stereoWidth"], 0.1)
        bands = {b["name"]: b["percent"] for b in a["spectrum"]}
        self.assertLess(max(bands.values()), 45, bands)                                 # no band dominates
        self.assertTrue(20 <= bands["sub"] + bands["bass"] <= 45, bands)
        self.assertGreater(bands["highMid"] + bands["presence"] + bands["brilliance"], 8, bands)
        for ch in a["channels"]:
            if ch["notes"]:
                self.assertGreater(ch["rms"], 0.0005, ch)                               # every used track is audible
                self.assertGreater(ch["peakDb"], -32, ch)

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_doc_synth_example_is_clean_for_the_engine(self):
        with open(API_MD, "r", encoding="utf-8") as f:
            blocks = re.findall(r"```python\n(.*?)```", f.read(), re.S)
        code = next(b for b in blocks if "Night Drive" in b)
        with session() as d, quiet():
            exec(compile(code, "API.md Night Drive", "exec"), {"__name__": "__doc_block__"})
            r = read_result(d)
        self.assertEqual((r["warnings"], r["analyze"]), ([], True))
        self.assertGreater(sum(len(c["notes"]) for c in r["song"]["channels"]), 1000)
        with tempfile.TemporaryDirectory() as tmp:
            proj = os.path.join(tmp, "song.chiptune.json")
            with open(proj, "w", encoding="utf-8") as f:
                json.dump(r["song"], f)
            code_, out, err = cli("analyze", proj)
        a = json.loads(out)
        self.assertEqual((a["warnings"], a["clippedSamples"]), ([], 0))
        self.assertTrue(-17 <= a["lufs"] <= -10, a["lufs"])


if __name__ == "__main__":
    unittest.main()
