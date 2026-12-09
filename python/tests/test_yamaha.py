"""The Yamaha FM consoles: adlib (OPL2), opl3 (OPL3) and x68000 (OPM + ADPCM)."""
import json
import os
import unittest

import chiptune
from chiptune import Song
from helpers import cli, find_cli, session

NEW = ("smsfm", "adlib", "opl3", "x68000")


class YamahaConsoleTests(unittest.TestCase):
    def test_catalog(self):
        ids = [c.id for c in chiptune.consoles()]
        for cid in NEW:
            self.assertIn(cid, ids)
        self.assertEqual(ids[-1], "studio")
        self.assertEqual(len(ids), 16)
        smsfm, adlib, opl3, x68k = (chiptune.console(c) for c in NEW)
        self.assertEqual((len(smsfm.channels), smsfm.stereo), (13, False))
        self.assertEqual([c.kind for c in smsfm.channels], ["opll"] * 9 + ["square"] * 3 + ["noise"])
        self.assertEqual((len(adlib.channels), adlib.stereo), (9, False))
        self.assertEqual((len(opl3.channels), opl3.stereo), (12, True))
        self.assertEqual((len(x68k.channels), x68k.stereo), (9, True))
        self.assertEqual([c.kind for c in opl3.channels], ["opl2+opl4"] * 6 + ["opl2"] * 6)
        self.assertEqual([c.kind for c in x68k.channels], ["opm"] * 7 + ["opm+noise", "adpcm"])
        for con in (smsfm, adlib, opl3, x68k):
            self.assertFalse(con.polyphonic)
            self.assertFalse(con.synth_features)
            self.assertTrue(15 <= len(con.instruments) <= 32, con.id)
            self.assertIn("emulation in the style", con.description)

    def test_drum_kits_are_detected(self):
        expected = {"smsfm": ("FM Kick", "FM 8", "FM Hat", "FM 9"),
                    "adlib": ("Kick", "FM 8", "Hat", "FM 9"), "opl3": ("Kick", "FM 11", "Hat", "FM 12"),
                    "x68000": ("ADPCM Kick", "ADPCM", "FM Noise Hat", "FM 8 / Noise")}
        for cid, (kick, kick_track, hat, hat_track) in expected.items():
            kit = Song(cid).kit
            self.assertEqual((kit.piece("kick").instrument.name, kit.piece("kick").track.name), (kick, kick_track), cid)
            self.assertEqual((kit.piece("hat").instrument.name, kit.piece("hat").track.name), (hat, hat_track), cid)
            for piece in ("snare", "tom_low", "tom_mid", "tom_hi", "crash", "open_hat"):
                self.assertIn(piece, kit.pieces, (cid, piece))
            self.assertEqual(kit.piece("snare").track.name, kick_track, cid)

    def test_simple_song_is_clean_on_each_console(self):
        for cid in NEW:
            s = Song(cid, name="t", bpm=120)
            s.tracks[0].seq("C5:4 E5:4 G5:8 | A5:4 G5:4 E5:8")
            s.tracks[2].bass("C Am", style="octave")
            s.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=2)
            self.assertEqual(s.check(), [], cid)
            self.assertEqual(Song.from_dict(s.to_dict()).to_dict(), s.to_dict(), cid)

    def test_instrument_kinds_fit_their_default_channels(self):
        for cid in NEW:
            s = Song(cid)
            for t in s.tracks:
                self.assertTrue(chiptune.catalog.kind_ok(t.instrument.kind, t.kind), (cid, t.name))


class OplPatchTests(unittest.TestCase):
    def test_operator_fields_and_noise(self):
        s = Song("opl3")
        inst = s.new_instrument("Mine", kind="opl2", fm=dict(algorithm=1, feedback=2, noise=True, operators=[
            dict(multiple=1, level=10, wave=6, tremolo=True), dict(multiple=2, level=0, wave=7, vibrato=True)]))
        fm = inst.data["fm"]
        self.assertEqual(fm["noise"], True)
        self.assertEqual([(o.get("wave"), o.get("tremolo"), o.get("vibrato")) for o in fm["operators"]],
                         [(6, True, None), (7, None, True)])
        plain = s.new_instrument("Plain", kind="opl2", fm=dict(operators=[dict(level=20, wave=0, tremolo=False), dict()]))
        self.assertNotIn("noise", plain.data["fm"])
        for op in plain.data["fm"]["operators"]:                 # defaults are left out, like the studio writes them
            self.assertFalse({"wave", "tremolo", "vibrato"} & set(op))
        inst.fm = dict(noise=False)
        self.assertNotIn("noise", inst.data["fm"])
        self.assertEqual(len(inst.data["fm"]["operators"]), 2)   # merge keeps the operators

    def test_catalog_presets_round_trip(self):
        for cid in NEW:
            s = Song(cid)
            for inst in s.instruments:
                fm = inst.data.get("fm")
                if fm is None:
                    continue
                copy_ = s.new_instrument(inst.name + " 2", kind=inst.kind, fm=dict(
                    algorithm=fm["algorithm"], feedback=fm["feedback"], noise=fm.get("noise", False), operators=fm["operators"]))
                self.assertEqual(copy_.data["fm"], fm, (cid, inst.name))

    def test_bad_wave_is_rejected(self):
        s = Song("adlib")
        for bad in (8, -1, 1.5, "sine", True):
            with self.assertRaises(ValueError):
                s.new_instrument("Bad %r" % (bad,), kind="opl2", fm=dict(operators=[dict(wave=bad), dict()]))
        with self.assertRaises(ValueError):
            s.new_instrument("Bad field", kind="opl2", fm=dict(sparkle=1))

    def test_check_reports_what_a_channel_cannot_play(self):
        s = Song("opl3")
        s["FM 7"].seq("C4:4", instrument="4-Op Lead")
        self.assertTrue(any("4-operator patch on a 2-operator channel" in w for w in s.check()), s.check())
        s = Song("opl3")
        s["4-Op 1"].seq("C4:4", instrument="4-Op Lead")
        s["4-Op 2"].seq("C4:4", instrument="Pluck")              # 2-operator patches are fine on 4-op channels
        self.assertEqual(s.check(), [])

        s = Song("adlib")
        s.new_instrument("Sq", kind="opl2", fm=dict(algorithm=1, operators=[dict(level=127), dict(wave=6)]))
        s["FM 1"].seq("C4:4", instrument="Sq")
        self.assertTrue(any("waveforms above 3" in w for w in s.check()), s.check())

        s = Song("smsfm")
        s.new_instrument("Abs", kind="opll", fm=dict(algorithm=1, operators=[dict(level=127), dict(wave=2)]))
        s["FM 1"].seq("C4:4", instrument="Abs")
        self.assertTrue(any("waveforms above 1" in w for w in s.check()), s.check())

        s = Song("x68000")
        s["FM 1"].seq("C7:2", instrument="FM Noise Hat")
        self.assertTrue(any("noise generator" in w for w in s.check()), s.check())
        s = Song("x68000")
        s["FM 8 / Noise"].seq("C7:2", instrument="FM Noise Hat")
        self.assertEqual(s.check(), [])

    def test_silent_patch_is_reported_per_chip(self):
        s = Song("adlib")
        s.new_instrument("Mute", kind="opl2", fm=dict(algorithm=0, operators=[dict(level=0), dict(level=127)]))
        s["FM 1"].seq("C4:4", instrument="Mute")
        self.assertTrue(any("is silent" in w and "of 2 operators" in w for w in s.check()), s.check())
        s = Song("adlib")
        s.new_instrument("Additive", kind="opl2", fm=dict(algorithm=1, operators=[dict(level=0), dict(level=127)]))
        s["FM 1"].seq("C4:4", instrument="Additive")           # additive: operator 1 is heard
        self.assertEqual(s.check(), [])


@unittest.skipIf(find_cli() is None, "chiptune-cli not built")
class YamahaRenderTests(unittest.TestCase):
    def test_built_in_examples_render(self):
        for cid in NEW:
            with session() as d:
                proj = os.path.join(d, cid + ".chiptune.json")
                code, _, err = cli("example", cid, proj)
                self.assertEqual(code, 0, err)
                code, text, err = cli("info", proj)
                self.assertEqual(code, 0, err)
                info = json.loads(text)
                self.assertTrue(info["render"]["allSamplesFinite"], cid)
                self.assertTrue(0.2 < info["render"]["peak"] < 0.98, (cid, info["render"]))
                self.assertEqual(info["analysis"]["warnings"], [], cid)
                with open(proj, encoding="utf-8") as f:
                    song = Song.from_dict(json.load(f))
                self.assertEqual(song.check(), [], cid)


if __name__ == "__main__":
    unittest.main()
