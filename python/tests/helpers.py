"""Shared helpers for the tests."""
import contextlib
import glob
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile

TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
PYTHON_DIR = os.path.dirname(TESTS_DIR)                     # the folder that contains the chiptune package
REPO_DIR = os.path.dirname(PYTHON_DIR)
EXAMPLES_DIR = os.path.join(PYTHON_DIR, "examples")
RUNNER = os.path.join(PYTHON_DIR, "chiptune_runner.py")
API_MD = os.path.join(PYTHON_DIR, "chiptune", "API.md")
PIXEL_CRUSADE = os.path.join(REPO_DIR, "songs", "Pixel Crusade.chiptune.json")


def find_cli():
    """The chiptune-cli executable (repo build output or next to the app), or None."""
    env = os.environ.get("CHIPTUNE_CLI")
    if env and os.path.isfile(env):
        return env
    pats = [os.path.join(REPO_DIR, "src", "ChipTuneStudio.Cli", "bin", "*", "net*", "chiptune-cli.exe"),
            os.path.join(REPO_DIR, "chiptune-cli.exe")]
    hits = [h for p in pats for h in glob.glob(p)]
    return max(hits, key=os.path.getmtime) if hits else None


_local_cli = None


def cli(*args):
    """Run chiptune-cli; returns (exit code, stdout, stderr).  The exe is copied to local temp once
    because starting it from a network share is slow."""
    global _local_cli
    exe = find_cli()
    if exe is None:
        raise RuntimeError("chiptune-cli not found")
    if _local_cli is None:
        dst = os.path.join(tempfile.gettempdir(), "chiptune_cli_test_copy")
        try:
            shutil.rmtree(dst, ignore_errors=True)
            shutil.copytree(os.path.dirname(exe), dst)
            _local_cli = os.path.join(dst, os.path.basename(exe))
        except OSError:
            _local_cli = exe
    p = subprocess.run([_local_cli] + [str(a) for a in args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return p.returncode, p.stdout, p.stderr


@contextlib.contextmanager
def session(input_song=None, catalog=False):
    """A temporary studio session: sets CHIPTUNE_SESSION_DIR / CHIPTUNE_WORKSPACE, resets the bridge."""
    from chiptune import studio
    d = tempfile.mkdtemp(prefix="chiptune_test_session_")
    ws = os.path.join(d, "workspace")
    os.makedirs(ws)
    if input_song is not None:
        with open(os.path.join(d, "input_song.json"), "w", encoding="utf-8") as f:
            json.dump(input_song, f)
    old = {k: os.environ.get(k) for k in ("CHIPTUNE_SESSION_DIR", "CHIPTUNE_WORKSPACE")}
    os.environ["CHIPTUNE_SESSION_DIR"] = d
    os.environ["CHIPTUNE_WORKSPACE"] = ws
    studio._state.update({"song": None, "exports": [], "saves": [], "play": False, "warnings": [], "check": []})
    studio._state.pop("analyze", None)
    try:
        yield d
    finally:
        for k, v in old.items():
            if v is None:
                os.environ.pop(k, None)
            else:
                os.environ[k] = v
        studio._state.update({"song": None, "exports": [], "saves": [], "play": False, "warnings": [], "check": []})
        studio._state.pop("analyze", None)
        shutil.rmtree(d, ignore_errors=True)


@contextlib.contextmanager
def no_session():
    from chiptune import studio
    old = {k: os.environ.pop(k, None) for k in ("CHIPTUNE_SESSION_DIR", "CHIPTUNE_WORKSPACE")}
    studio._state.update({"song": None, "exports": [], "saves": [], "play": False, "warnings": [], "check": []})
    studio._state.pop("analyze", None)
    try:
        yield
    finally:
        for k, v in old.items():
            if v is not None:
                os.environ[k] = v


@contextlib.contextmanager
def quiet():
    """Capture stdout/stderr; yields (out, err) StringIO objects."""
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        yield out, err


def read_result(session_dir):
    with open(os.path.join(session_dir, "result.json"), "r", encoding="utf-8") as f:
        return json.load(f)


def notes_of(track):
    return [(n.step, n.length, n.pitch) for n in track.notes]
