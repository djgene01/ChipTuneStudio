import glob
import json
import os
import re
import runpy
import subprocess
import sys
import tempfile
import unittest

import chiptune
from chiptune import Song, StudioError, studio
from helpers import (API_MD, EXAMPLES_DIR, PIXEL_CRUSADE, RUNNER, cli, find_cli, no_session, quiet, read_result,
                     session)


def small_song(name="Mini"):
    s = Song("nes", name=name)
    s["Pulse 1"].seq("C5:4 E5:4 G5:8")
    return s


class StudioProtocolTests(unittest.TestCase):
    def test_load_writes_result_json(self):
        with session() as d, quiet() as (out, err):
            self.assertTrue(studio.in_studio())
            self.assertEqual(studio.session_dir(), d)
            s = small_song()
            self.assertIs(s.load(), s)
            r = read_result(d)
            self.assertEqual(list(r), ["version", "song", "exports", "saves", "play", "warnings"])
            self.assertEqual((r["version"], r["exports"], r["saves"], r["play"], r["warnings"]), (1, [], [], False, []))
            self.assertEqual(r["song"], s.to_dict())
            self.assertIn("queued: open 'Mini'", out.getvalue())
            self.assertFalse(os.path.exists(os.path.join(d, "result.json.tmp")))   # atomic write
            small_song("Second").load()
            self.assertEqual(read_result(d)["song"]["name"], "Second")              # last load wins
            self.assertEqual(studio.result(), read_result(d))

    def test_script_source_is_attached(self):
        with session() as d, quiet():
            with open(os.path.join(d, "script.py"), "w", encoding="utf-8") as f:
                f.write("# the script \u266a\nprint('x')\n")
            s = small_song()
            s.load()
            self.assertEqual(read_result(d)["song"]["script"], "# the script \u266a\nprint('x')\n")
            self.assertIsNone(s.script)                        # the Song object itself is untouched
            s.script = "custom"
            s.load()
            self.assertEqual(read_result(d)["song"]["script"], "custom")

    def test_exports_saves_play_warn(self):
        with session() as d, quiet():
            s = small_song()
            s.load()
            s.export("out/mini.wav")
            s.export("mini.mp3", bitrate_kbps=128, loops=2, tail_seconds=3)
            studio.export("loaded.mp3")                        # song=None -> the loaded song
            other = small_song("Other")
            studio.export("C:\\abs\\other", song=other, format="wav")
            s.save_project("mini")
            studio.save_project("loaded.chiptune.json")
            studio.play()
            studio.warn("check bar 3")
            studio.warn("check bar 3")
            r = read_result(d)
            self.assertEqual(r["exports"][0], {"path": "out/mini.wav", "format": "wav", "song": s.to_dict(), "bitrateKbps": 192, "loops": 1, "tailSeconds": 1.5})
            self.assertEqual((r["exports"][1]["path"], r["exports"][1]["format"], r["exports"][1]["bitrateKbps"], r["exports"][1]["loops"], r["exports"][1]["tailSeconds"]),
                             ("mini.mp3", "mp3", 128, 2, 3.0))
            self.assertEqual((r["exports"][2]["path"], r["exports"][2]["song"]), ("loaded.mp3", None))
            self.assertEqual((r["exports"][3]["path"], r["exports"][3]["format"], r["exports"][3]["song"]["name"]), ("C:\\abs\\other.wav", "wav", "Other"))
            self.assertEqual(r["saves"], [{"path": "mini.chiptune.json", "song": s.to_dict()}, {"path": "loaded.chiptune.json", "song": None}])
            self.assertIs(r["play"], True)
            self.assertEqual(r["warnings"], ["check bar 3"])
            studio.play(False)
            self.assertIs(read_result(d)["play"], False)
            s.play()
            self.assertIs(read_result(d)["play"], True)
            studio.reset()
            self.assertEqual(read_result(d), {"version": 1, "song": None, "exports": [], "saves": [], "play": False, "warnings": []})

    def test_export_argument_errors(self):
        with session(), quiet():
            s = small_song()
            for bad in (dict(path="x.ogg"), dict(path="x"), dict(path="x.wav", format="mp3"), dict(path="x.mp3", bitrate_kbps=999),
                        dict(path="x.mp3", loops=0), dict(path="x.wav", tail_seconds=-1), dict(path="")):
                with self.assertRaises(ValueError):
                    s.export(**bad)
            with self.assertRaises(ValueError) as cm:
                studio.export("x.wav")                         # nothing loaded yet
            self.assertIn("load", str(cm.exception))
            with self.assertRaises(ValueError):
                studio.save_project("x")
            with self.assertRaises(TypeError):
                studio.load({"name": "dict"})

    def test_check_warnings_are_collected(self):
        with session() as d, quiet():
            s = small_song("Warny")
            s["Pulse 1"].note("C1", 4)                         # out of range
            s.load()
            w = read_result(d)["warnings"]
            self.assertEqual(len(w), 1)
            self.assertTrue(w[0].startswith("Warny: track 'Pulse 1'"))
            studio.warn("manual")
            self.assertEqual(len(read_result(d)["warnings"]), 2)

    def test_partial_result_survives_exception(self):
        with session() as d, quiet():
            try:
                small_song("Survivor").load()
                raise RuntimeError("later failure")
            except RuntimeError:
                pass
            self.assertEqual(read_result(d)["song"]["name"], "Survivor")

    def test_current_song(self):
        with open(PIXEL_CRUSADE, "r", encoding="utf-8-sig") as f:
            original = json.load(f)
        with session(input_song=original) as d, quiet():
            s = studio.current_song()
            self.assertEqual((s.name, s.note_count > 0), ("Pixel Crusade", True))
            s.name = "Pixel Crusade (edit)"
            s["Pulse 1"].fade(15, 5, s.bar(s.bars - 1), s.length_steps)
            s.load()
            r = read_result(d)
            self.assertEqual(r["song"]["name"], "Pixel Crusade (edit)")
            self.assertEqual(len(r["song"]["channels"]), 5)
        with session(), quiet():
            self.assertIsNone(studio.current_song())

    def test_session_catalog_overrides_bundled(self):
        with session() as d:
            with open(os.path.join(os.path.dirname(API_MD), "consoles.json"), "r", encoding="utf-8") as f:
                cat = json.load(f)
            cat["consoles"] = [c for c in cat["consoles"] if c["id"] == "nes"]
            cat["consoles"][0]["name"] = "Session NES"
            with open(os.path.join(d, "catalog.json"), "w", encoding="utf-8") as f:
                json.dump(cat, f)
            chiptune.catalog.reload_catalog()
            try:
                self.assertEqual([c.name for c in chiptune.consoles()], ["Session NES"])
                self.assertEqual(chiptune.catalog.catalog_path(), os.path.join(d, "catalog.json"))
            finally:
                chiptune.catalog.reload_catalog()
        chiptune.catalog.reload_catalog()
        self.assertEqual(len(chiptune.consoles()), 16)

    def test_outside_the_studio(self):
        with no_session(), quiet() as (out, err):
            self.assertFalse(studio.in_studio())
            self.assertIsNone(studio.current_song())
            s = small_song()
            s.load()
            self.assertIn("not running inside ChipTune Studio", err.getvalue())
            studio.play()
            studio.warn("hello")
            self.assertIn("warning: hello", err.getvalue())
            with self.assertRaises(StudioError) as cm:
                s.export("x.wav")
            self.assertIn("song.save", str(cm.exception))
            self.assertIn("run_python", str(cm.exception))
            with tempfile.TemporaryDirectory() as d:
                os.environ["CHIPTUNE_WORKSPACE"] = d
                try:
                    s.save_project("direct")
                finally:
                    del os.environ["CHIPTUNE_WORKSPACE"]
                path = os.path.join(d, "direct.chiptune.json")
                self.assertTrue(os.path.isfile(path))
                self.assertEqual(Song.from_file(path).to_dict(), s.to_dict())
                p2 = s.save(os.path.join(d, "plain.chiptune.json"))
                self.assertTrue(os.path.isfile(p2))


def doc_blocks():
    with open(API_MD, "r", encoding="utf-8") as f:
        text = f.read()
    return text, re.findall(r"```python\n(.*?)```", text, re.S)


class ApiDocTests(unittest.TestCase):
    def test_every_code_block_runs(self):
        text, blocks = doc_blocks()
        self.assertGreaterEqual(len(blocks), 15)
        for n, code in enumerate(blocks, 1):
            with session(), quiet() as (out, err):
                try:
                    exec(compile(code, "API.md block %d" % n, "exec"), {"__name__": "__doc_block__"})
                except Exception as ex:                        # pragma: no cover - shown on failure
                    self.fail("API.md python block %d failed: %s: %s\n%s" % (n, type(ex).__name__, ex, code))

    def test_worked_examples_produce_clean_songs(self):
        text, blocks = doc_blocks()
        worked = [b for b in blocks if "assert song.check() == []" in b]
        self.assertEqual(len(worked), 2)
        for code in worked:
            with session() as d, quiet():
                exec(compile(code, "API.md worked example", "exec"), {"__name__": "__doc_block__"})
                r = read_result(d)
                self.assertEqual(r["warnings"], [])
                self.assertGreater(sum(len(c["notes"]) for c in r["song"]["channels"]), 200)

    def test_public_names_are_documented_and_exist(self):
        text, _ = doc_blocks()
        for name in chiptune.__all__:
            self.assertTrue(hasattr(chiptune, name), name)
            self.assertIn("`%s`" % name, text, "%s is exported but missing from API.md (Public names section)" % name)
        listed = re.findall(r"`(\w+)`", re.split(r"## \d+\. Public names", text)[1])
        for name in listed:
            self.assertTrue(hasattr(chiptune, name), "API.md lists %s but chiptune has no such name" % name)
        self.assertEqual(sorted(set(listed)), sorted(set(chiptune.__all__)))

    def test_documented_methods_exist(self):
        text, _ = doc_blocks()
        owners = {"song": Song("studio"), "track": Song("studio").lead, "kit": Song("studio").kit, "studio": studio,
                  "p": chiptune.pattern("C4"), "Scale": chiptune.Scale("C"), "Chord": chiptune.Chord("C"),
                  "instrument": Song("studio").instrument(1), "Song": Song, "Pattern": chiptune.Pattern,
                  "ConsoleInfo": chiptune.console("nes"), "sec": chiptune.Section(Song("studio"), "x", 1, 0, 0, 0),
                  "effects": Song("studio").effects, "fx": Song("studio").effects, "chiptune": chiptune}
        checked = 0
        for owner, member in re.findall(r"`(\w+)\.(\w+)[`(\s=]", text):
            if owner in owners:
                self.assertTrue(hasattr(owners[owner], member), "API.md mentions %s.%s which does not exist" % (owner, member))
                checked += 1
        self.assertGreater(checked, 80)

    def test_api_reference_function(self):
        self.assertIn("Quick start", chiptune.api_reference())

    def test_signatures_in_doc_match_code(self):
        import inspect
        text, _ = doc_blocks()
        targets = {"track.seq": chiptune.Track.seq, "track.comp": chiptune.Track.comp, "track.arp": chiptune.Track.arp,
                   "track.bass": chiptune.Track.bass, "track.note": chiptune.Track.note, "track.chord": chiptune.Track.chord,
                   "track.strum": chiptune.Track.strum, "track.place": chiptune.Track.place, "track.rhythm": chiptune.Track.rhythm,
                   "track.echo_of": chiptune.Track.echo_of, "track.double": chiptune.Track.double, "track.fade": chiptune.Track.fade,
                   "track.notes_at": chiptune.Track.notes_at, "song.drums": Song.drums, "song.comp_pattern": Song.comp_pattern,
                   "song.arp_instrument": Song.arp_instrument, "kit.hit": chiptune.DrumKit.hit, "kit.roll": chiptune.DrumKit.roll,
                   "kit.map": chiptune.DrumKit.map, "song.export": Song.export, "voice_lead": chiptune.voice_lead,
                   "Chord.pitches": chiptune.Chord.pitches, "pattern": chiptune.pattern, "song.spread": Song.spread,
                   "track.clip": chiptune.Track.clip, "track.clear": chiptune.Track.clear, "chord": chiptune.chord,
                   "song.arrange": Song.arrange, "Song": Song.__init__, "parse_length": chiptune.parse_length,
                   "kit.piece": chiptune.DrumKit.piece, "song.bar": Song.bar, "song.steps": Song.steps,
                   # synth features / effects / automation
                   "song.analog": Song.analog, "song.dx": Song.dx, "dx_op": chiptune.dx_op, "dx_patch": chiptune.dx_patch,
                   "effects.reverb": chiptune.Effects.reverb, "effects.delay": chiptune.Effects.delay,
                   "effects.chorus": chiptune.Effects.chorus, "effects.compressor": chiptune.Effects.compressor,
                   "effects.limiter": chiptune.Effects.limiter, "track.send": chiptune.Track.send,
                   "track.duck": chiptune.Track.duck, "track.eq": chiptune.Track.eq, "track.automate": chiptune.Track.automate,
                   "track.sweep": chiptune.Track.sweep, "track.fade_in": chiptune.Track.fade_in,
                   "track.fade_out": chiptune.Track.fade_out, "track.humanize": chiptune.Track.humanize,
                   "song.automate": Song.automate, "song.sweep": Song.sweep, "song.fade_in": Song.fade_in,
                   "song.fade_out": Song.fade_out, "p.humanize": chiptune.Pattern.humanize, "p.accent": chiptune.Pattern.accent,
                   "p.spread_pan": chiptune.Pattern.spread_pan, "studio.analyze": studio.analyze,
                   "song.instrument_names": Song.instrument_names}
        for name, fn in targets.items():
            actual = [p for p in inspect.signature(fn).parameters if p != "self" and not p.startswith("_")]
            found = []
            for args in re.findall(r"`%s\(([^`]*)\)`" % re.escape(name), text):
                found.append([a.strip().split("=")[0].strip("* ") for a in args.split(",") if a.strip()])
            self.assertIn(actual, found, "API.md has no up-to-date signature for %s%r" % (name, tuple(actual)))


class ExampleTests(unittest.TestCase):
    EXAMPLES = sorted(glob.glob(os.path.join(EXAMPLES_DIR, "*.py")))

    def test_required_examples_exist(self):
        names = [os.path.basename(p) for p in self.EXAMPLES]
        for required in ("studio_polyphonic_anthem.py", "nes_adventure.py", "genesis_fm_groove.py", "gameboy_lullaby.py",
                         "studio_synthwave.py", "smsfm_graveyard_gauntlet.py", "adlib_dos_shooter.py", "opl3_soundblaster_theme.py", "x68000_arcade_run.py"):
            self.assertIn(required, names)

    def test_examples_run_clean_and_render(self):
        have_cli = find_cli() is not None
        for path in self.EXAMPLES:
            name = os.path.basename(path)
            with session() as d, quiet() as (out, err):
                runpy.run_path(path, run_name="__main__")
                r = read_result(d)
                self.assertIsNotNone(r["song"], name)                         # ends with song.load()
                self.assertEqual(r["warnings"], [], name)
                song = Song.from_dict(r["song"])
                self.assertEqual(song.check(), [], name)
                self.assertGreaterEqual(song.bars, 16, name)
                self.assertGreater(song.note_count, 300, name)
                self.assertEqual(song.length_steps % song.steps_per_bar, 0)
                self.assertEqual(song.last_step <= song.length_steps, True)
                self.assertIn("warnings: none", out.getvalue(), name)
                if have_cli:
                    proj = os.path.join(d, "song.chiptune.json")
                    with open(proj, "w", encoding="utf-8") as f:
                        json.dump(r["song"], f)
                    code, text, errtext = cli("info", proj)
                    self.assertEqual(code, 0, errtext)
                    info = json.loads(text)
                    self.assertTrue(info["render"]["allSamplesFinite"], name)
                    self.assertTrue(0.2 < info["render"]["peak"] < 0.98, (name, info["render"]))
                    self.assertTrue(0.04 < info["render"]["rms"] < 0.4, (name, info["render"]))
                    self.assertEqual(info["noteCount"], song.note_count)

    def test_examples_are_deterministic(self):
        path = os.path.join(EXAMPLES_DIR, "studio_polyphonic_anthem.py")
        results = []
        for _ in range(2):
            with session() as d, quiet():
                runpy.run_path(path, run_name="__main__")
                results.append(read_result(d))
        self.assertEqual(results[0], results[1])

    def test_example_through_the_runner_like_the_host(self):
        """python -X utf8 -u chiptune_runner.py <session>/script.py with the session environment."""
        if not os.path.isfile(RUNNER):
            self.skipTest("chiptune_runner.py not present")
        with session() as d:
            script = os.path.join(d, "script.py")
            with open(os.path.join(EXAMPLES_DIR, "gameboy_lullaby.py"), "r", encoding="utf-8") as f:
                source = f.read() + "\nsong.export('lullaby.mp3', bitrate_kbps=160)\n"
            with open(script, "w", encoding="utf-8") as f:
                f.write(source)
            env = dict(os.environ, CHIPTUNE_SESSION_DIR=d, CHIPTUNE_WORKSPACE=os.path.join(d, "workspace"), PYTHONDONTWRITEBYTECODE="1")
            p = subprocess.run([sys.executable, "-X", "utf8", "-u", RUNNER, script], capture_output=True, text=True,
                               encoding="utf-8", errors="replace", env=env, cwd=os.path.join(d, "workspace"))
            self.assertEqual(p.returncode, 0, p.stderr)
            self.assertIn("Paper Moon Lullaby", p.stdout)
            self.assertIn("queued: export", p.stdout)
            r = read_result(d)
            self.assertEqual(r["song"]["name"], "Paper Moon Lullaby")
            self.assertEqual(r["song"]["script"], source)
            self.assertEqual((r["exports"][0]["path"], r["exports"][0]["format"], r["exports"][0]["bitrateKbps"]), ("lullaby.mp3", "mp3", 160))
            self.assertEqual(r["warnings"], [])

    def test_script_error_through_the_runner(self):
        if not os.path.isfile(RUNNER):
            self.skipTest("chiptune_runner.py not present")
        with session() as d:
            script = os.path.join(d, "script.py")
            with open(script, "w", encoding="utf-8") as f:
                f.write("from chiptune import Song\ns = Song('nes')\ns['Pulse 1'].seq('C5:4')\ns.load()\ns['Pulse 1'].chord('C', 4)\n")
            env = dict(os.environ, CHIPTUNE_SESSION_DIR=d, CHIPTUNE_WORKSPACE=d, PYTHONDONTWRITEBYTECODE="1")
            p = subprocess.run([sys.executable, "-X", "utf8", "-u", RUNNER, script], capture_output=True, text=True,
                               encoding="utf-8", errors="replace", env=env)
            self.assertEqual(p.returncode, 1)
            self.assertIn("monophonic", p.stderr)
            self.assertIn('File "script.py", line 5', p.stderr)
            self.assertIsNotNone(read_result(d)["song"])       # the earlier load() survived


if __name__ == "__main__":
    unittest.main()
