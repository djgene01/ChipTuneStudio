"""User samples: WAV reading, the instrument "sample" block, song.sample(), check() warnings."""
import base64
import math
import os
import struct
import tempfile
import unittest

import chiptune
from chiptune import Song, samples, synth, write_wav
from helpers import find_cli, cli


def sine(hz, rate, frames, amp=0.8):
    return [amp * math.sin(2 * math.pi * hz * i / rate) for i in range(frames)]


def wav_bytes(mono, rate, bits=16, channels=1, is_float=False, loop=None, root=None, extensible=False):
    bytes_per = bits // 8
    frame = bytes_per * channels
    fmt = struct.pack("<HHIIHH", 0xFFFE if extensible else (3 if is_float else 1), channels, rate, rate * frame, frame, bits)
    if extensible:
        fmt += struct.pack("<HHIH", 22, bits, 0, 3 if is_float else 1) + b"\0" * 14
    out = b"WAVEfmt " + struct.pack("<I", len(fmt)) + fmt + b"LIST" + struct.pack("<I", 5) + b"\0" * 6
    if loop is not None or root is not None:
        body = struct.pack("<9I", 0, 0, 0, 60 if root is None else root, 0, 0, 0, 1 if loop else 0, 0)
        if loop:
            body += struct.pack("<6I", 0, 0, loop[0], loop[1] - 1, 0, 0)
        out += b"smpl" + struct.pack("<I", len(body)) + body
    data = bytearray()
    for v in mono:
        for c in range(channels):
            s = v if c == 0 else v * 0.5
            if is_float:
                data += struct.pack("<f" if bits == 32 else "<d", s)
            elif bits == 8:
                data.append(max(0, min(255, int(round(s * 127 + 128)))))
            elif bits == 16:
                data += struct.pack("<h", int(round(s * 32767)))
            elif bits == 24:
                data += int(round(s * 8388607)).to_bytes(3, "little", signed=True)
            else:
                data += struct.pack("<i", int(round(s * 2147483647)))
    out += b"data" + struct.pack("<I", len(data)) + bytes(data)
    return b"RIFF" + struct.pack("<I", len(out)) + out


class Tmp(unittest.TestCase):
    def setUp(self):
        self._dir = tempfile.TemporaryDirectory()
        self.dir = self._dir.name

    def tearDown(self):
        self._dir.cleanup()

    def wav(self, name, mono, rate=22050, **kw):
        path = os.path.join(self.dir, name)
        with open(path, "wb") as f:
            f.write(wav_bytes(mono, rate, **kw))
        return path


class WavReaderTests(Tmp):
    def test_all_formats_decode_to_the_same_signal(self):
        sig = sine(441, 22050, 600)
        for bits, is_float, ch, ext in ((8, False, 1, False), (16, False, 1, False), (24, False, 1, False), (32, False, 1, False),
                                        (32, True, 1, False), (64, True, 1, False), (16, False, 2, False), (24, False, 2, True)):
            w = samples.read_wav(self.wav("a.wav", sig, bits=bits, channels=ch, is_float=is_float, extensible=ext))
            scale = 0.75 if ch == 2 else 1
            err = max(abs(a - b * scale) for a, b in zip(w["mono"], sig))
            self.assertEqual((len(w["mono"]), w["rate"], w["channels"], w["bits"]), (600, 22050, ch, bits))
            self.assertLess(err, 0.01 if bits == 8 else 1e-4, (bits, is_float, ch))

    def test_smpl_chunk_loop_and_root(self):
        w = samples.read_wav(self.wav("a.wav", sine(441, 22050, 2000), loop=(100, 1900), root=69))
        self.assertEqual((w["loop_start"], w["loop_end"], w["root_note"]), (100, 1900, 69))
        plain = samples.read_wav(self.wav("b.wav", sine(441, 22050, 2000)))
        self.assertEqual((plain["loop_start"], plain["root_note"]), (-1, None))

    def test_bad_files_raise_value_errors(self):
        p = os.path.join(self.dir, "x.wav")
        for content, word in ((b"hello", "not a WAV"), (b"RIFF\0\0\0\0WAVE", "fmt")):
            with open(p, "wb") as f:
                f.write(content)
            with self.assertRaisesRegex(ValueError, word):
                samples.read_wav(p)
        b = bytearray(wav_bytes(sine(441, 22050, 100), 22050))
        b[20] = 0x55
        with open(p, "wb") as f:
            f.write(b)
        with self.assertRaisesRegex(ValueError, "compressed"):
            samples.read_wav(p)

    def test_write_wav_round_trip(self):
        sig = sine(300, 11025, 500)
        w = samples.read_wav(write_wav(os.path.join(self.dir, "w.wav"), sig, 11025))
        self.assertEqual((w["rate"], len(w["mono"])), (11025, 500))
        self.assertLess(max(abs(a - b) for a, b in zip(w["mono"], sig)), 1e-4)


class SampleBlockTests(Tmp):
    def test_load_sample_block_shape(self):
        notes = []
        b = samples.load_sample(self.wav("tone.wav", sine(441, 22050, 2000), loop=(100, 1900), root=69), notes=notes)
        self.assertEqual(list(b), ["name", "rate", "rootNote", "loopStart", "data"])
        self.assertEqual((b["name"], b["rate"], b["rootNote"], b["loopStart"]), ("tone.wav", 22050, 69, 100))
        self.assertEqual(samples.sample_frames(b), 1900)                 # nothing after the loop is kept
        self.assertAlmostEqual(samples.sample_seconds(b), 1900 / 22050.0)
        self.assertAlmostEqual(max(abs(v) for v in samples.decode_sample(b)), 0.9, 2)       # normalised
        self.assertIsNone(samples.sample_problem(b))

    def test_loop_argument_forms(self):
        p = self.wav("tone.wav", sine(441, 22050, 2000))
        self.assertEqual(samples.load_sample(p)["loopStart"], -1)
        self.assertEqual(samples.load_sample(p, loop=True)["loopStart"], 0)
        b = samples.load_sample(p, loop=(200, 1000))
        self.assertEqual((b["loopStart"], samples.sample_frames(b)), (200, 1000))
        self.assertEqual(samples.load_sample(self.wav("l.wav", sine(441, 22050, 2000), loop=(5, 900)), loop=False)["loopStart"], -1)
        for bad in ((5,), (-1, 3), "yes", (5000, 0)):
            with self.assertRaises(ValueError, msg=bad):
                samples.load_sample(p, loop=bad)

    def test_trim_resample_and_cut(self):
        notes = []
        b = samples.load_sample(self.wav("s.wav", sine(441, 22050, 1000) + [0.0] * 22050), notes=notes)
        self.assertLess(samples.sample_frames(b), 1400)
        self.assertTrue(any("trimmed" in n for n in notes))
        notes = []
        b = samples.load_sample(self.wav("hi.wav", sine(1000, 96000, 9600), rate=96000), notes=notes)
        self.assertEqual(b["rate"], 44100)
        self.assertLessEqual(abs(samples.sample_frames(b) - 4410), 2)
        self.assertTrue(any("resampled" in n for n in notes))
        notes = []
        b = samples.make_sample([0.5, -0.5] * (samples.MAX_SAMPLE_FRAMES // 2 + 500), 44100, loop_start=0, notes=notes, normalize=False)
        self.assertEqual(samples.sample_frames(b), samples.MAX_SAMPLE_FRAMES)
        self.assertTrue(any("cut to" in n for n in notes))

    def test_convert_sample_merge_and_validation(self):
        b = samples.load_sample(self.wav("tone.wav", sine(441, 22050, 500)))
        c = samples.convert_sample(dict(root="A4", fine_tune=12.5, loop_start=10, loop_end=400), b)
        self.assertEqual(list(c), ["name", "rate", "rootNote", "fineTuneCents", "loopStart", "loopEnd", "data"])
        self.assertEqual((c["rootNote"], c["fineTuneCents"], c["loopStart"], c["loopEnd"], c["data"]), (69, 12.5, 10, 400, b["data"]))
        d = samples.convert_sample(dict(fine_tune_cents=0, loop_end=0), c)
        self.assertNotIn("fineTuneCents", d)
        self.assertNotIn("loopEnd", d)
        for bad in (dict(root_note=200), dict(rate=5), dict(volume=1), dict(fine_tune=5000), dict(loop_start=1.5)):
            with self.assertRaises(ValueError, msg=bad):
                samples.convert_sample(bad, b)
        with self.assertRaisesRegex(ValueError, "needs audio"):
            samples.convert_sample(dict(root_note=60))
        self.assertEqual(samples.canon_sample({"ROOTNOTE": 5, "Data": "x", "extra": 1}), {"rootNote": 5, "data": "x", "extra": 1})

    def test_sample_problem_messages(self):
        good = base64.b64encode(b"\0\0" * 100).decode()
        cases = [({"data": ""}, "empty"), ({"data": "!!!"}, "base64"), ({"data": "<200 bytes>"}, "placeholder"),
                 ({"data": good, "rate": 5}, "rate"), ({"data": good, "rootNote": 300}, "rootNote"),
                 ({"data": good, "loopStart": 100}, "beyond"), ({"data": good, "loopStart": 5, "loopEnd": 900}, "loopEnd"),
                 ({"data": good, "loopStart": 5, "loopEnd": 6}, "one-shot")]
        for block, word in cases:
            self.assertIn(word, samples.sample_problem(block), block)
        self.assertIsNone(samples.sample_problem({"data": good, "loopStart": 5, "loopEnd": 50}))
        self.assertIsNone(samples.sample_problem(None))


class SongSampleTests(Tmp):
    def test_song_sample_creates_an_instrument(self):
        song = Song("studio")
        inst = song.sample("Tone", self.wav("tone.wav", sine(441, 22050, 2000)), root="A4", loop=True, attack_ms=30,
                           filter=dict(cutoff_hz=3000))
        self.assertEqual((inst.name, inst.kind, inst.family, inst.attack_ms, inst.release_ms), ("Tone", "synth", "sample", 30, 120))
        self.assertEqual((inst.sample["rootNote"], inst.sample["loopStart"], inst.filter["cutoffHz"]), (69, 0, 3000))
        self.assertEqual(inst.sample_notes, [])
        self.assertIn("Tone", song.instrument_names(family="sample"))
        song.lead.instrument = inst
        song.lead.seq("A4:4 C5:4 E5:8")
        self.assertEqual(song.check(), [])
        self.assertNotIn(inst.sample["data"][:60], song.summary())            # the audio is never printed
        again = Song.from_dict(song.to_dict())
        self.assertEqual(again.instrument("Tone").sample, inst.sample)
        self.assertEqual(again.to_dict(), song.to_dict())

    def test_drum_sample_joins_the_kit(self):
        song = Song("studio")
        hit = song.sample("Thump", self.wav("thump.wav", sine(80, 22050, 3000)), drum=True)
        self.assertEqual((hit.default_note, hit.family, hit.is_drum, hit.release_ms, hit.sample["loopStart"]), (60, "drums", True, 300, -1))
        song.kit.map("kick", instrument="Thump")
        song.drums(kick="x...x...x...x...")
        self.assertEqual({n.instrument for n in song.kit.piece("kick").track.notes}, {hit.id})
        self.assertEqual(song.check(), [])

    def test_instrument_sample_setter(self):
        song = Song("studio")
        inst = song.new_instrument("S", kind="synth")
        inst.sample = self.wav("tone.wav", sine(441, 22050, 500))
        self.assertEqual(inst.family, "sample")
        inst.sample = dict(root="C3")
        self.assertEqual(inst.sample["rootNote"], 48)
        inst.sample = None
        self.assertIsNone(inst.sample)
        self.assertEqual(inst.family, "chip")
        with self.assertRaises(ValueError):
            inst.sample = 5

    def test_sample_consoles_and_warnings(self):
        path = self.wav("tone.wav", sine(441, 22050, 2000))
        for con, kind in (("snes", "sample"), ("amiga", "sample"), ("nes", "dpcm"), ("x68000", "adpcm")):
            song = Song(con)
            self.assertEqual(song.sample("Mine", path).kind, kind, con)
        with self.assertRaisesRegex(ValueError, "no sample channel"):
            Song("gb").sample("Mine", path)
        gb = Song("gb")
        gb.instruments[0].data["sample"] = samples.load_sample(path)
        self.assertTrue(any("no sample channel" in w for w in gb.check()))
        song = Song("studio")
        inst = song.sample("Mine", path)
        inst.drum = "kick"
        self.assertTrue(any("sample is ignored because" in w and "drum" in w for w in song.check()))
        inst.drum = None
        inst.data["sample"]["data"] = "<4000 bytes>"
        self.assertTrue(any("placeholder" in w for w in song.check()))

    def test_family_of(self):
        self.assertEqual(synth.family_of({"sample": {"data": "x"}}), "sample")
        self.assertEqual(synth.family_of({"sample": {"data": "x"}, "defaultNote": 36}), "drums")
        self.assertEqual(synth.family_of({"sample": {"data": "x"}, "filter": {}}), "sample")
        self.assertEqual(synth.family_of({"sample": {"data": "x"}, "dx": {}}), "dx")

    @unittest.skipUnless(find_cli(), "chiptune-cli not built")
    def test_engine_plays_the_python_made_sample(self):
        import json
        song = Song("studio", bpm=120)
        inst = song.sample("Tone", self.wav("tone.wav", sine(440, 22050, 2205)), root="A4", loop=True)
        song.lead.instrument = inst
        song.lead.seq("A4:8 A5:8")
        proj = os.path.join(self.dir, "s.chiptune.json")
        with open(proj, "w", encoding="utf-8") as f:
            json.dump(song.to_dict(), f)
        code, text, err = cli("info", proj)
        self.assertEqual(code, 0, err)
        info = json.loads(text)
        self.assertTrue(info["render"]["allSamplesFinite"])
        self.assertGreater(info["render"]["peak"], 0.05)
        self.assertEqual(info["analysis"]["warnings"], [])

    def test_exports(self):
        for name in ("load_sample", "read_wav", "write_wav"):
            self.assertIn(name, chiptune.__all__)


if __name__ == "__main__":
    unittest.main()
