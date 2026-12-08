"""Console catalog: the sound chips the studio emulates, their channels and default instruments.

Loaded from <CHIPTUNE_SESSION_DIR>/catalog.json when the script runs inside the studio (always matches
the running app), otherwise from the consoles.json snapshot bundled with this package.
"""

import json
import os
import re

__all__ = ["consoles", "console", "features", "ConsoleInfo", "ChannelInfo", "reload_catalog", "catalog_path"]

_cache = None
_path = None
_features = {}


def norm(text):
    """Normalise a name for forgiving lookups: 'Pulse 1' -> 'pulse1', 'FM E.Piano' -> 'fmepiano'."""
    return re.sub(r"[^a-z0-9%#+]+", "", str(text).lower())


def kind_ok(inst_for, channel_kind):
    """Is an instrument designed 'for' a kind usable on a channel of channel_kind?"""
    if not inst_for or not channel_kind or inst_for == channel_kind:
        return True
    return inst_for in channel_kind.split("+") or channel_kind in inst_for.split("+")


class ChannelInfo:
    """One channel of a console: index, name, kind, role, default_instrument, min_note, max_note,
    fixed_pan (None or a pan the hardware forces), default_pan, polyphony (max simultaneous notes)."""

    def __init__(self, d):
        self.index = d["index"]
        self.name = d["name"]
        self.kind = d["kind"]
        self.role = d.get("role", "none")
        self.default_instrument = d.get("defaultInstrument", "")
        self.min_note = d.get("minNote", 0)
        self.max_note = d.get("maxNote", 127)
        self.fixed_pan = d.get("fixedPan")
        self.default_pan = d.get("defaultPan", 0)
        self.polyphony = max(1, int(d.get("polyphony", 1) or 1))

    def __repr__(self):
        return "<Channel %d %r kind=%s role=%s polyphony=%d>" % (self.index, self.name, self.kind, self.role, self.polyphony)

    @classmethod
    def added(cls, index, name, role, model):
        """Spec of a track added to a studio song (beyond the console's own channels)."""
        role = (role or "extra").strip().lower()
        drums = role.startswith("drum") or role.startswith("perc")
        return cls({"index": index, "name": name, "kind": model.kind, "role": role, "defaultInstrument": model.default_instrument,
                    "minNote": 0 if drums else 12, "maxNote": 127 if drums else 120, "fixedPan": None, "defaultPan": 0,
                    "polyphony": model.polyphony})


class ConsoleInfo:
    """A console template: id, name, chip, era, year, description, tips, stereo, echo, default_bpm,
    synth_features (True on the studio console: instrument filter / unison / dx, note velocity / pan,
    cutoff / resonance / pitch-bend automation), channels (list of ChannelInfo) and instruments (list of
    project-JSON instrument dicts)."""

    def __init__(self, d):
        self.raw = d
        self.id = d["id"]
        self.name = d.get("name", self.id)
        self.chip = d.get("chip", "")
        self.era = d.get("era", "")
        self.year = d.get("year")
        self.description = d.get("description", "")
        self.tips = d.get("tips", "")
        self.stereo = bool(d.get("stereo"))
        self.echo = bool(d.get("echo"))
        self.synth_features = bool(d["synthFeatures"]) if "synthFeatures" in d else self.id == "studio"
        self.default_bpm = d.get("defaultBpm", 120)
        self.channels = [ChannelInfo(c) for c in d.get("channels", [])]
        self.instruments = d.get("instruments", [])

    def __repr__(self):
        return "<Console %s: %s, %d channels, %d instruments>" % (self.id, self.name, len(self.channels), len(self.instruments))

    @property
    def polyphonic(self):
        return any(c.polyphony > 1 for c in self.channels)

    def instrument_names(self):
        return [i["name"] for i in self.instruments]

    def describe(self):
        """Multi-line cheat sheet: channels, ranges, polyphony, instruments, tips."""
        from .theory import note_name
        out = ["%s - %s (%s, %s%s)" % (self.id, self.name, self.chip, self.era, ", %s" % self.year if self.year else ""),
               "  %s" % self.description,
               "  stereo: %s   echo: %s   synth features (filter / unison / DX / velocity): %s   default bpm: %s" % (
                   "yes" if self.stereo else "no", "yes" if self.echo else "no", "yes" if self.synth_features else "no",
                   self.default_bpm),
               "  channels:"]
        for c in self.channels:
            out.append("    %2d %-16s kind=%-10s role=%-8s range %s..%s  polyphony %d  default instrument: %s%s" % (
                c.index, c.name, c.kind, c.role, note_name(c.min_note), note_name(c.max_note), c.polyphony,
                c.default_instrument, "  (pan fixed %+.1f)" % c.fixed_pan if c.fixed_pan is not None else ""))
        out.append("  instruments (id name [for kind] (drum pitch)):")
        line = "   "
        for i in self.instruments:
            item = " %d %s [%s]%s;" % (i["id"], i["name"], i.get("for", ""),
                                       " (%s)" % note_name(i["defaultNote"]) if i.get("defaultNote") is not None else "")
            if len(line) + len(item) > 110:
                out.append(line)
                line = "   "
            line += item
        out.append(line)
        if self.tips:
            out.append("  tips: " + self.tips)
        return "\n".join(out)


def catalog_path():
    """The catalog file in use (session catalog.json if present, else the bundled consoles.json)."""
    sess = os.environ.get("CHIPTUNE_SESSION_DIR")
    if sess:
        p = os.path.join(sess, "catalog.json")
        if os.path.isfile(p):
            return p
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "consoles.json")


def _load():
    global _cache, _path, _features
    p = catalog_path()
    if _cache is None or _path != p:
        with open(p, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
        _cache = [ConsoleInfo(c) for c in data.get("consoles", [])]
        _features = data.get("features") or {}
        _path = p
    return _cache


def features():
    """The catalog's description of the synth / mixer features (field names and ranges of the project
    JSON, which features are studio-only, the 32 DX algorithms ...) as a dict; {} with an old catalog."""
    _load()
    return _features


def reload_catalog():
    """Forget the cached catalog (re-read on next use)."""
    global _cache
    _cache = None


def consoles():
    """All console templates (list of ConsoleInfo).  [c.id for c in consoles()] lists the ids."""
    return list(_load())


def console(console_id):
    """One console by id ("nes", "gb", "genesis", "snes", "studio" ...) or name."""
    if isinstance(console_id, ConsoleInfo):
        return console_id
    key = norm(console_id)
    for c in _load():
        if norm(c.id) == key or norm(c.name) == key:
            return c
    raise ValueError("unknown console %r. Valid ids: %s" % (console_id, ", ".join(c.id for c in _load())))
