"""Bridge to the ChipTune Studio app.

When a script is run by the studio (MCP tool run_python) the environment variable CHIPTUNE_SESSION_DIR
points at a session folder.  Everything here works by (re)writing <session>/result.json, which the
studio reads after the script exits:

    {"version": 1, "song": {...}|null, "exports": [...], "saves": [...], "play": bool, "warnings": [...]}

plus the optional key "analyze": true when the script asked for a mix analysis (analyze()); the key is
absent otherwise, so older hosts simply ignore it.

Songs are snapshotted at the moment load() / export() / save_project() is called, so call them after
the song is finished.  Outside the studio (plain python) load()/play() print a note and do nothing,
export() raises StudioError, and save_project() writes the file directly.
"""

import json
import os
import sys

__all__ = ["in_studio", "session_dir", "workspace_dir", "current_song", "load", "export", "save_project",
           "play", "analyze", "warn", "result", "reset", "StudioError"]

RESULT_VERSION = 1
_FORMATS = ("wav", "mp3", "mid")
# check: [(owner, message)] - check() warnings of the snapshots; owner "song" = the loaded song (replaced by
# the next load()), "queued" = an export / save snapshot (those are still written, so their warnings stay)
_state = {"song": None, "exports": [], "saves": [], "play": False, "warnings": [], "check": []}
# "analyze" is added to _state only when analyze() is called (the result key is optional)


class StudioError(RuntimeError):
    """Raised when something needs the studio but the script runs outside it."""


def session_dir():
    """The session folder, or None when not running inside the studio."""
    d = os.environ.get("CHIPTUNE_SESSION_DIR")
    return d if d and os.path.isdir(d) else None


def in_studio():
    """True when the script is run by ChipTune Studio."""
    return session_dir() is not None


def workspace_dir():
    """Folder that relative export/save paths resolve against (CHIPTUNE_WORKSPACE, else the cwd)."""
    return os.environ.get("CHIPTUNE_WORKSPACE") or os.getcwd()


def _note(msg):
    print("[chiptune] " + msg, file=sys.stderr)


def reset():
    """Forget everything queued so far (song, exports, saves, play, warnings)."""
    _state.update({"song": None, "exports": [], "saves": [], "play": False, "warnings": [], "check": []})
    _state.pop("analyze", None)
    _write()


def _script_source():
    d = session_dir()
    if not d:
        return None
    try:
        with open(os.path.join(d, "script.py"), "r", encoding="utf-8-sig") as f:
            return f.read()
    except OSError:
        return None


def _snapshot(song):
    """Song -> project JSON dict (with the generating script attached) and its check() warnings."""
    from .song import Song
    if not isinstance(song, Song):
        raise TypeError("expected a chiptune.Song, got %s" % type(song).__name__)
    d = song.to_dict()
    if "script" not in d:
        src = _script_source()
        if src:
            d["script"] = src
    return d, song.check()


def result():
    """The result object as it is written to result.json."""
    warnings = []
    for w in [m for _, m in _state["check"]] + _state["warnings"]:
        if w not in warnings:
            warnings.append(w)
    r = {"version": RESULT_VERSION, "song": _state["song"], "exports": list(_state["exports"]),
         "saves": list(_state["saves"]), "play": bool(_state["play"]), "warnings": warnings}
    if _state.get("analyze"):
        r["analyze"] = True
    return r


def _write():
    d = session_dir()
    if not d:
        return None
    path = os.path.join(d, "result.json")
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        json.dump(result(), f, ensure_ascii=False)
    os.replace(tmp, path)
    return path


def _add_check(song, warnings, owner="queued"):
    for w in warnings:
        item = (owner, "%s: %s" % (song.name, w))
        if item not in _state["check"]:
            _state["check"].append(item)


def current_song(beats_per_bar=None, key=None):
    """The song currently open in the studio as a Song (from <session>/input_song.json), or None when
    there is none / when running outside the studio.  Edit it and call .load() to send it back.

    The studio's project format stores neither the meter nor the key: the song comes back in 4/4 with
    no key and keeps its exact length.  For a song that is not in 4/4 pass beats_per_bar (and key for
    roman numerals), otherwise bar(), bars, "1bar" lengths and '|' checks count 4-beat bars."""
    d = session_dir()
    if not d:
        return None
    path = os.path.join(d, "input_song.json")
    if not os.path.isfile(path):
        return None
    from .song import Song
    with open(path, "r", encoding="utf-8-sig") as f:
        text = f.read()
    if not text.strip():
        return None
    return Song.from_dict(json.loads(text), beats_per_bar, key)


def load(song):
    """Queue a song to be opened in the studio when the script ends (the last load() wins)."""
    data, warnings = _snapshot(song)
    if not in_studio():
        _note("not running inside ChipTune Studio - load() does nothing here (use song.save(path) to write a project file)")
        return song
    _state["song"] = data
    _state["check"] = [c for c in _state["check"] if c[0] != "song"]     # the last load() wins, also for warnings
    _add_check(song, warnings, "song")
    _write()
    print("[chiptune] queued: open '%s' in the studio (%s, %d bars, %d notes%s)" % (
        song.name, song.console.id, song.bars, song.note_count, ", %d warning(s)" % len(warnings) if warnings else ""))
    return song


def _format_of(path, fmt):
    ext = os.path.splitext(str(path))[1].lower().lstrip(".")
    fmt = (fmt or ext or "").lower().lstrip(".")
    if fmt == "midi":
        fmt = "mid"
    if fmt not in _FORMATS:
        raise ValueError("export format must be wav, mp3 or mid: give the path a .wav, .mp3 or .mid extension (got %r)" % (path,))
    if ext and ext != fmt and not (fmt == "mid" and ext == "midi"):
        raise ValueError("export path %r has extension .%s but format=%r" % (path, ext, fmt))
    return fmt, (str(path) if ext else "%s.%s" % (path, fmt))


def export(path, song=None, bitrate_kbps=192, loops=1, tail_seconds=1.5, format=None):
    """Queue an audio export, rendered by the studio after the script ends.

    path: .wav or .mp3 - or .mid for a Standard MIDI File of the notes (no audio is rendered; bitrate,
    loops and tail do not apply) (relative paths are resolved against the workspace folder).  song: a Song
    (default: the song queued with load()).  bitrate_kbps: MP3 bitrate 32..320.  loops: how many times
    the song plays.  tail_seconds: extra time for the last notes / echo to ring out."""
    if not str(path).strip():
        raise ValueError("export needs a file path like 'my_song.mp3'")
    fmt, path = _format_of(os.fspath(path), format)
    bitrate = int(bitrate_kbps)
    if not 32 <= bitrate <= 320:
        raise ValueError("bitrate_kbps must be 32..320, got %r" % (bitrate_kbps,))
    loops = int(loops)
    if not 1 <= loops <= 100:
        raise ValueError("loops must be 1..100, got %r" % (loops,))
    tail = float(tail_seconds)
    if not 0 <= tail <= 60:
        raise ValueError("tail_seconds must be 0..60, got %r" % (tail_seconds,))
    if not in_studio():
        raise StudioError(
            "export() needs ChipTune Studio: audio is rendered by the app after the script ends, and this script is "
            "not running inside it (CHIPTUNE_SESSION_DIR is not set). Run the script with the studio's run_python "
            "tool, or write the project with song.save('x.chiptune.json') and render that file in the studio.")
    data = None
    if song is not None:
        data, warnings = _snapshot(song)
        _add_check(song, warnings)
    elif _state["song"] is None:
        raise ValueError("export(path) without song= exports the loaded song, but no song was loaded yet: "
                         "call song.load() first or use song.export(path)")
    _state["exports"].append({"path": path, "format": fmt, "song": data, "bitrateKbps": bitrate, "loops": loops,
                              "tailSeconds": tail})
    _write()
    print("[chiptune] queued: export %s -> %s" % ("'%s'" % song.name if song is not None else "the loaded song", path))
    return path


def save_project(path, song=None):
    """Queue saving a song as a .chiptune.json project (done by the studio; relative = workspace folder).
    The file name always ends in .chiptune.json: the extension is added ("proj" and "proj.json" both
    become "proj.chiptune.json").  Returns the path that was queued.
    Outside the studio the file is written immediately instead."""
    path = os.fspath(path).strip()
    if not path:
        raise ValueError("save_project needs a file path like 'my_song.chiptune.json'")
    low = path.lower()
    if not low.endswith(".chiptune.json"):                  # the studio only accepts .chiptune.json
        if low.endswith(".json"):
            path = path[:-5]
        elif low.endswith(".chiptune"):
            path = path[:-9]
        path += ".chiptune.json"
    if not in_studio():
        if song is None:
            raise ValueError("save_project(path) outside the studio needs song=")
        full = song.save(os.path.join(workspace_dir(), path))
        _note("not running inside ChipTune Studio - wrote %s directly" % full)
        return full
    data = None
    if song is not None:
        data, warnings = _snapshot(song)
        _add_check(song, warnings)
    elif _state["song"] is None:
        raise ValueError("save_project(path) without song= saves the loaded song, but no song was loaded yet")
    _state["saves"].append({"path": path, "song": data})
    _write()
    print("[chiptune] queued: save project -> %s" % path)
    return path


def play(on=True):
    """Ask the studio to start playing the loaded song when the script ends."""
    if not in_studio():
        _note("not running inside ChipTune Studio - play() does nothing here")
        return
    _state["play"] = bool(on)
    _write()


def analyze(on=True):
    """Ask the studio to analyse the mix of the loaded song when the script ends.  The run_python result
    then contains an `analysis` object: loudness (lufs), peak / peakDb, rms, clippedSamples, limiterMode,
    limiterOverdriven, limiter / compressor gain reduction, an 8-band spectrum (sub .. air, percent of the
    energy per band), per-track levels (channels: peak / rms per track) and the engine's warnings.  Read
    it, adjust the mix (song.mix, sends, effects) and run the script again.  Call song.load() first (or
    use song.analyze(), which does both).  Outside the studio this does nothing."""
    if not in_studio():
        _note("not running inside ChipTune Studio - analyze() does nothing here (the mix is analysed by the app)")
        return
    if on and _state["song"] is None:
        raise ValueError("analyze() analyses the loaded song, but no song was loaded yet: call song.load() first or use "
                         "song.analyze()")
    if on:
        _state["analyze"] = True
    else:
        _state.pop("analyze", None)
    _write()
    if on:
        print("[chiptune] queued: mix analysis of the loaded song (returned as 'analysis' in the run result)")


def warn(message):
    """Add a warning to the result shown to whoever ran the script."""
    message = str(message)
    if message not in _state["warnings"]:
        _state["warnings"].append(message)
    if in_studio():
        _write()
    else:
        _note("warning: " + message)
