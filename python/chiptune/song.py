"""Song, Track, Instrument, Note - the composing model that serialises to a ChipTune Studio project."""

import copy
import difflib
import json
import math
import os
import random

from . import catalog as _catalog
from . import samples as _samples
from . import synth as _synth
from .catalog import kind_ok, norm
from .pattern import Ev, Pattern, _pan, _velocity, _vol, grid_hits, parse_length, pattern as _parse_seq
from .theory import (Chord, Progression, Scale, _as_pitches, fit_range, note, note_name, voice_lead,
                     voicing as _voicing)

__all__ = ["Song", "Track", "Instrument", "Note", "Section", "INSTRUMENT_FIELDS", "FM_OPERATOR_FIELDS"]

# snake_case attribute -> project JSON field
INSTRUMENT_FIELDS = {
    "name": "name", "kind": "for", "default_note": "defaultNote",
    "attack_ms": "attackMs", "decay_ms": "decayMs", "sustain": "sustain", "release_ms": "releaseMs",
    "envelope_curve": "envelopeCurve",
    "duty": "duty", "duty_seq": "dutySeq", "arpeggio": "arpeggio",
    "vibrato_depth": "vibratoDepth", "vibrato_rate": "vibratoRate", "vibrato_delay_ms": "vibratoDelayMs",
    "slide": "slideSemisPerFrame", "wave": "wave", "wave_data": "waveData",
    "noise_short": "noiseShort", "noise_period": "noisePeriod",
    "pulse_width": "pulseWidth", "pwm_depth": "pwmDepth", "pwm_rate": "pwmRate", "fm": "fm",
    # synth features (studio console only)
    "filter": "filter", "distortion": "distortion", "unison": "unison", "sub_level": "subLevel", "glide_ms": "glideMs", "dx": "dx",
    "analog": "analog", "drum": "drum",
    # embedded user sample (studio console and the sample channels of snes / amiga / x68000 / nes)
    "sample": "sample",
}
_ALIASES = {"for_": "kind", "slide_semis_per_frame": "slide", "for": "kind", "sub": "sub_level", "glide": "glide_ms",
            "env_curve": "envelope_curve"}
_GET_DEFAULTS = {"subLevel": 0, "glideMs": 0, "envelopeCurve": "linear"}   # values the studio omits when they are the default
_CAMEL_TO_SNAKE = {v: k for k, v in INSTRUMENT_FIELDS.items()}
_INT_FIELDS = {"attackMs", "decayMs", "releaseMs", "duty", "vibratoDelayMs", "noisePeriod"}
_FLOAT_FIELDS = {"sustain", "vibratoDepth", "vibratoRate", "slideSemisPerFrame", "pulseWidth", "pwmDepth", "pwmRate"}
_LIST_FIELDS = {"dutySeq", "arpeggio", "waveData"}
_DEFAULTS = {"attackMs": 0, "decayMs": 0, "sustain": 1.0, "releaseMs": 0, "duty": 0, "vibratoDepth": 0,
             "vibratoRate": 6, "vibratoDelayMs": 0, "slideSemisPerFrame": 0, "noiseShort": False,
             "noisePeriod": 0, "pulseWidth": 0, "pwmDepth": 0, "pwmRate": 0}
FM_OPERATOR_FIELDS = {"multiple": "multiple", "level": "level", "attack_ms": "attackMs", "decay_ms": "decayMs",
                      "sustain": "sustain", "release_ms": "releaseMs", "detune_cents": "detuneCents",
                      "wave": "wave", "tremolo": "tremolo", "vibrato": "vibrato"}
# OPL-only operator fields (smsfm / adlib / opl3 consoles); the studio leaves them out of the JSON at their default
_FM_OP_OPTIONAL = {"wave": 0, "tremolo": False, "vibrato": False}
_FM_OP_DEFAULTS = {"multiple": 1, "level": 0, "attackMs": 0, "decayMs": 400, "sustain": 0.7, "releaseMs": 200, "detuneCents": 0}


def _num(v):
    """Whole floats become ints so the JSON matches what the studio writes."""
    if isinstance(v, float) and v.is_integer():
        return int(v)
    return v


# 0-based operators that are heard (carriers) per fm algorithm - the others only modulate
FM_CARRIERS = {0: (3,), 1: (3,), 2: (3,), 3: (3,), 4: (1, 3), 5: (1, 2, 3), 6: (1, 2, 3), 7: (0, 1, 2, 3)}


def _convert_fm(value, base=None):
    """fm dict (snake_case operator fields) -> project JSON patch.  base = the instrument's current patch:
    fields that are not given (algorithm, feedback, operators) keep their current value."""
    if value is None:
        return None
    if not isinstance(value, dict):
        raise ValueError("fm must be a dict: dict(algorithm=0..7, feedback=0..7, operators=[4 x dict(multiple=, level=, "
                         "attack_ms=, decay_ms=, sustain=, release_ms=, detune_cents=)]) - OPL consoles (smsfm, adlib, opl3): 2 "
                         "(or 4) operators that also take wave=0..7, tremolo=, vibrato=, and noise=True on the patch")
    out = {"algorithm": 0, "feedback": 0, "operators": []}
    if isinstance(base, dict):
        out = {"algorithm": int(base.get("algorithm", 0)), "feedback": int(base.get("feedback", 0)),
               "operators": copy.deepcopy(list(base.get("operators", [])))}
        if base.get("noise"):
            out["noise"] = True
    for k, v in value.items():
        if k == "algorithm":
            if not 0 <= int(v) <= 7:
                raise ValueError("fm algorithm must be 0..7, got %r" % (v,))
            out["algorithm"] = int(v)
        elif k == "feedback":
            if not 0 <= int(v) <= 7:
                raise ValueError("fm feedback must be 0..7, got %r" % (v,))
            out["feedback"] = int(v)
        elif k == "operators":
            if len(v) > 4:
                raise ValueError("an fm patch has 4 operators, got %d" % len(v))
            out["operators"] = []
            for op in v:
                o = dict(_FM_OP_DEFAULTS)
                for ok, ov in op.items():
                    camel = FM_OPERATOR_FIELDS.get(ok, ok if ok in _FM_OP_DEFAULTS else None)
                    if camel is None:
                        raise ValueError("unknown fm operator field %r. Valid: %s" % (ok, ", ".join(FM_OPERATOR_FIELDS)))
                    if camel in ("tremolo", "vibrato"):
                        if ov:
                            o[camel] = True
                        continue
                    if camel == "wave":
                        if isinstance(ov, bool) or not isinstance(ov, (int, float)) or int(ov) != ov or not 0 <= ov <= 7:
                            raise ValueError("fm operator wave is 0..7 (0 sine, 1 half sine, 2 absolute sine, 3 quarter sine; "
                                             "opl3 only: 4 alternating sine, 5 camel sine, 6 square, 7 log sawtooth), got %r" % (ov,))
                        if int(ov):
                            o[camel] = int(ov)
                        continue
                    o[camel] = int(round(ov)) if camel in ("level", "attackMs", "decayMs", "releaseMs") else _num(float(ov))
                if not 0 <= o["level"] <= 127:
                    raise ValueError("fm operator level is 0 (loudest) .. 127 (silent), got %r" % (o["level"],))
                for extra in _FM_OP_OPTIONAL:                      # same key order as the studio writes
                    if extra in o:
                        o[extra] = o.pop(extra)
                out["operators"].append(o)
        elif k == "noise":
            if v:
                out["noise"] = True
            else:
                out.pop("noise", None)
        else:
            raise ValueError("unknown fm field %r. Valid: algorithm, feedback, operators, noise" % (k,))
    return out


class Instrument:
    """An instrument of a song.  Attributes are the snake_case names in INSTRUMENT_FIELDS
    (attack_ms, decay_ms, sustain, release_ms, duty, duty_seq, arpeggio, vibrato_depth, vibrato_rate,
    vibrato_delay_ms, slide, wave, wave_data, noise_short, noise_period, pulse_width, pwm_depth, pwm_rate,
    fm, default_note, kind, name, and the studio-console synth fields filter, unison, sub_level, glide_ms,
    dx, analog, drum) plus the read-only id and family.  .data is the project-JSON dict."""

    def __init__(self, data):
        object.__setattr__(self, "data", data)

    @property
    def id(self):
        return self.data["id"]

    def __getattr__(self, name):
        if name.startswith("__"):
            raise AttributeError(name)
        key = _ALIASES.get(name, name)
        if key in INSTRUMENT_FIELDS:
            camel = INSTRUMENT_FIELDS[key]
            return self.data.get(camel, _DEFAULTS.get(camel, _GET_DEFAULTS.get(camel)))
        raise AttributeError("an Instrument has no field %r. Valid: id, family, %s" % (name, ", ".join(INSTRUMENT_FIELDS)))

    def __setattr__(self, name, value):
        key = _ALIASES.get(name, name)
        if key == "id":
            raise AttributeError("instrument ids are assigned by the song and cannot be changed")
        if key not in INSTRUMENT_FIELDS:
            close = difflib.get_close_matches(name, list(INSTRUMENT_FIELDS), 2)
            raise AttributeError("unknown instrument field %r%s. Valid: %s" % (
                name, " (did you mean %s?)" % " or ".join(close) if close else "", ", ".join(INSTRUMENT_FIELDS)))
        camel = INSTRUMENT_FIELDS[key]
        nullable = camel in _LIST_FIELDS or camel in ("wave", "fm", "defaultNote", "filter", "distortion", "unison", "dx", "analog", "drum",
                                                      "sample", "subLevel", "glideMs", "envelopeCurve")
        if value is None:
            if not nullable:
                raise ValueError("instrument field %s cannot be None" % name)
            self.data.pop(camel, None)
            return
        if camel == "filter":
            value = _synth.convert_filter(value, self.data.get("filter"))
        elif camel == "distortion":
            value = _synth.convert_distortion(value, self.data.get("distortion"))
        elif camel == "envelopeCurve":
            value = _synth.convert_envelope_curve(value)
            if value == "linear":
                self.data.pop(camel, None)                  # the studio omits the default
                return
        elif camel == "unison":
            value = _synth.convert_unison(value, self.data.get("unison"))
        elif camel == "dx":
            value = _synth.convert_dx(value, self.data.get("dx"))
        elif camel == "analog":
            value = _synth.convert_analog(value, self.data.get("analog"))
        elif camel == "drum":
            value = _synth.convert_drum(value, self.data.get("drum"))
        elif camel == "sample":
            value = _samples.convert_sample(value, self.data.get("sample"))
        elif camel == "subLevel":
            value = _synth._real("sub_level", value, 0, 1, " (level of the square sub-oscillator one octave below)")
        elif camel == "glideMs":
            value = _synth._whole("glide_ms", value, 0, 60000, " (portamento time in ms)")
        if camel in ("subLevel", "glideMs") and value == 0:
            self.data.pop(camel, None)                      # the studio omits them at 0
            return
        if camel in ("filter", "distortion", "envelopeCurve", "unison", "dx", "analog", "drum", "sample", "subLevel", "glideMs"):
            self.data[camel] = value
            return
        if camel == "defaultNote":
            value = note(value)
        elif camel in _INT_FIELDS:
            value = int(round(float(value)))
            if value < 0:
                raise ValueError("%s must be >= 0, got %r" % (name, value))
        elif camel in _FLOAT_FIELDS:
            value = _num(float(value))
            if camel == "sustain" and not 0 <= value <= 1:
                raise ValueError("sustain is a level 0..1 (fraction of full volume), got %r" % (value,))
        elif camel in _LIST_FIELDS:
            if isinstance(value, Chord) and camel == "arpeggio":
                value = value.arpeggio()
            value = [int(v) for v in value]
        elif camel == "noiseShort":
            value = bool(value)
        elif camel == "fm":
            value = _convert_fm(value, self.data.get("fm"))
        elif camel in ("name", "for", "wave"):
            value = str(value)
        self.data[camel] = value

    def update(self, **params):
        """Set several fields at once: inst.update(attack_ms=5, decay_ms=200, sustain=0.4).  Returns self."""
        for k, v in params.items():
            setattr(self, k, v)
        return self

    @property
    def is_drum(self):
        """True for one-shot percussion instruments (they carry a default_note)."""
        return self.data.get("defaultNote") is not None

    @property
    def family(self):
        """"dx" (DX7-style 6-operator FM), "analog" (multi-oscillator patch / filter / unison / supersaw /
        sub-oscillator), "drums" (one-shot percussion incl. the 808 / 909 drum machines), "fm" (4-operator FM),
        "sample" or "chip"."""
        return _synth.family_of(self.data)

    def __repr__(self):
        return "<Instrument %d %r for=%s>" % (self.id, self.data.get("name"), self.data.get("for"))

    def describe(self):
        return ", ".join("%s=%r" % (_CAMEL_TO_SNAKE.get(k, k), v) for k, v in self.data.items())


class Note:
    """A note on a track: step, length (steps), pitch (MIDI), volume (0..15), instrument (id or None),
    velocity (0..127 or None = follows the volume) and pan (-1..1 offset to the track pan, or None).
    velocity and pan are studio-console features."""
    __slots__ = ("step", "length", "pitch", "volume", "instrument", "velocity", "pan")

    def __init__(self, step, length, pitch, volume=15, instrument=None, velocity=None, pan=None):
        self.step, self.length, self.pitch, self.volume, self.instrument = step, length, pitch, volume, instrument
        self.velocity, self.pan = velocity, pan

    @property
    def end(self):
        return self.step + self.length

    @property
    def name(self):
        return note_name(self.pitch)

    def to_dict(self):
        d = {"step": int(self.step), "length": int(self.length), "pitch": int(self.pitch), "volume": int(self.volume)}
        if self.instrument is not None:
            d["instrument"] = int(self.instrument)
        if self.velocity is not None:
            d["velocity"] = int(self.velocity)
        if self.pan is not None:
            d["pan"] = _num(float(self.pan))
        return d

    def __repr__(self):
        return "<Note %s step %d len %d v%d%s%s%s>" % (
            self.name, self.step, self.length, self.volume, "" if self.instrument is None else " i%d" % self.instrument,
            "" if self.velocity is None else " vel%d" % self.velocity, "" if self.pan is None else " pan%+g" % self.pan)


_MONO_MODES = ("error", "arp", "top", "root")
_ARP_ORDERS = ("up", "down", "updown", "downup", "random")
_BASS_STYLES = ("root", "fifth", "octave", "walking", "arp")


class Track:
    """One channel of the song.  Get it with song["Lead"], song.track(0) or song.lead (role / name).

    Writing methods take `at` = start step relative to the current section (default: where the previous
    write on this track ended, see .cursor) and return the track, so calls can be chained."""

    def __init__(self, song, spec, data=None):
        self._song = song
        self.spec = spec
        data = data or {}
        self.name = data.get("name") or spec.name
        self._instrument = int(data.get("instrument", 0) or 0)
        self._volume = float(data.get("volume", 1.0))
        self._pan = float(data.get("pan", spec.fixed_pan if spec.fixed_pan is not None else spec.default_pan))
        self.muted = bool(data.get("muted", False))
        self._role = data.get("role") or None           # studio console: role of an added track
        self._polyphony = data.get("polyphony")         # studio console: voices override (None = the console's 8)
        self.notes = [Note(int(n["step"]), max(1, int(n.get("length", 1))), int(n.get("pitch", 60)),
                           int(n.get("volume", 15)), n.get("instrument"), n.get("velocity"), n.get("pan"))
                      for n in data.get("notes", [])]
        self.notes.sort(key=lambda n: (n.step, n.pitch))
        self.cursor = 0                 # absolute step where the next write without at= goes
        self.mono = None                # chord handling on a mono channel (None = the song default)
        self.note_volume = 15           # default note volume for writes without volume=
        # mixer / synth extras (project JSON blocks; None / empty = not used)
        self._sends = {k: float(data.get(k) or 0) for k in ("reverbSend", "delaySend", "chorusSend")}
        self.duck_settings = data.get("duck")           # {"source", "depth", "attackMs", "releaseMs"} or None
        self.eq_settings = data.get("eq")               # {"lowCutHz", "highCutHz", "lowShelfDb", ...} or None
        self.automation = data.get("automation")        # [{"param", "curve", "points": [{"step", "value"}]}] or None
        self._extra = data.get("_extra") or {}          # unknown channel fields of a loaded project (kept as they are)

    # ---- identity
    index = property(lambda self: self.spec.index)
    kind = property(lambda self: self.spec.kind)
    role = property(lambda self: self.spec.role)

    @property
    def polyphony(self):
        """Notes this track can play at once.  On the studio console it can be set (1..32, None = the
        usual 8): song.keys.polyphony = 16.  The classic consoles have what their chip has."""
        if self._polyphony is not None and self._song.console.synth_features:
            return max(1, min(MAX_POLYPHONY, int(self._polyphony)))
        return self.spec.polyphony

    @polyphony.setter
    def polyphony(self, value):
        if not self._song.console.synth_features:
            raise ValueError("track polyphony can only be changed on the studio console: '%s' on '%s' plays %d note%s at a time" % (
                self.name, self._song.console.id, self.spec.polyphony, "" if self.spec.polyphony == 1 else "s"))
        if value is None or value == self.spec.polyphony:
            self._polyphony = None
            return
        if isinstance(value, bool) or not isinstance(value, int) or not 1 <= value <= MAX_POLYPHONY:
            raise ValueError("polyphony must be a whole number 1..%d (or None for the usual %d), got %r" % (MAX_POLYPHONY, self.spec.polyphony, value))
        self._polyphony = value

    is_added = property(lambda self: self.index >= len(self._song.console.channels),
                        doc="True for a track added to the song (studio console), False for the console's own channels.")
    min_note = property(lambda self: self.spec.min_note)
    max_note = property(lambda self: self.spec.max_note)

    def __repr__(self):
        inst = self._song._find_instrument(self._instrument)
        return "<Track %d %r kind=%s role=%s polyphony=%d instrument=%r notes=%d>" % (
            self.index, self.name, self.kind, self.role, self.polyphony, inst.name if inst else self._instrument, len(self.notes))

    def __len__(self):
        return len(self.notes)

    def __getattr__(self, name):
        if name in ("reverb", "delay", "chorus", "compressor", "limiter", "preset"):
            raise AttributeError("track '%s' has no attribute %r: on the studio console song.fx is the FX *track*. The song "
                                 "effects are song.effects (song.effects.%s(...)); a track feeds them with "
                                 "track.send(reverb=..., delay=..., chorus=...)" % (self.__dict__.get("name", "?"), name, name))
        raise AttributeError("'Track' object has no attribute %r" % (name,))

    # ---- mix
    @property
    def instrument(self):
        """The track's instrument (Instrument object).  Assign a name, id or Instrument."""
        return self._song.instrument(self._instrument)

    @instrument.setter
    def instrument(self, value):
        self._instrument = self._song.instrument(value).id

    @property
    def volume(self):
        """Channel mix level: 0..1 is the normal range, up to 4 boosts (use the limiter then).  Note
        volumes are 0..15."""
        return self._volume

    @volume.setter
    def volume(self, v):
        v = float(v)
        if not 0 <= v <= 4:
            raise ValueError("track.volume is the mix level 0..1 (up to 4 = boost), got %r (note volumes are 0..15: use "
                             "volume= on the note)" % (v,))
        self._volume = v

    @property
    def pan(self):
        """Stereo position -1 (left) .. 1 (right).  Ignored on mono consoles; some channels are hard-panned."""
        return self._pan

    @pan.setter
    def pan(self, v):
        v = float(v)
        if not -1 <= v <= 1:
            raise ValueError("track.pan must be -1 (left) .. 1 (right), got %r" % (v,))
        if self.spec.fixed_pan is not None and abs(v - self.spec.fixed_pan) > 1e-9:
            self._song._warn("track '%s' is hard-wired to pan %+.1f on this console; pan %+.2f is ignored" % (self.name, self.spec.fixed_pan, v))
            return
        self._pan = v

    def mute(self, on=True):
        self.muted = bool(on)
        return self

    def set(self, instrument=None, volume=None, pan=None, mono=None, note_volume=None):
        """Set several track properties at once; returns the track."""
        if instrument is not None:
            self.instrument = instrument
        if volume is not None:
            self.volume = volume
        if pan is not None:
            self.pan = pan
        if mono is not None:
            self.mono = _check_mono(mono)
        if note_volume is not None:
            self.note_volume = _vol(note_volume)
        return self

    # ---- sends / sidechain / eq
    @property
    def sends(self):
        """The track's send levels as a dict: {"reverb": 0..1, "delay": 0..1, "chorus": 0..1}."""
        return {k: _num(self._sends[c]) for k, c in _synth.SENDS.items()}

    def send(self, reverb=None, delay=None, chorus=None):
        """Feed the song effects from this track (post-fader, 0..1 each; 0 = off):
        track.send(reverb=0.3, delay=0.2).  An effect that was never set up is switched on with its
        default settings (song.effects.reverb() ...); shape it with song.effects.  Returns the track."""
        for name, v in (("reverb", reverb), ("delay", delay), ("chorus", chorus)):
            if v is None:
                continue
            v = _synth._real("%s send" % name, v, 0, 1, " (0 = dry, 1 = the full track level into the effect)")
            self._sends[_synth.SENDS[name]] = float(v)
            fx = self._song.effects
            if v > 0 and (fx.data is None or name not in fx.data):
                getattr(fx, name)()
        return self

    reverb_send = property(lambda self: _num(self._sends["reverbSend"]), lambda self, v: self.send(reverb=v) and None,
                           doc="Send level 0..1 into the song reverb.")
    delay_send = property(lambda self: _num(self._sends["delaySend"]), lambda self, v: self.send(delay=v) and None,
                          doc="Send level 0..1 into the song delay.")
    chorus_send = property(lambda self: _num(self._sends["chorusSend"]), lambda self, v: self.send(chorus=v) and None,
                           doc="Send level 0..1 into the song chorus.")

    def duck(self, source="kick", depth=0.6, attack_ms=5, release_ms=180):
        """Sidechain ducking ("pumping"): this track's level dips whenever the source track plays.

        source: a track (object, name, role or index); the default "kick" is the track the drum kit puts
        the kick on (or a track named Kick).  The WHOLE source track triggers the ducking, so give the kick
        its own track when snares / claps share it (song.kit.map("kick", track=...)).  The source's
        pre-fader signal is used: a source with track volume 0 still triggers (a silent "ghost kick"), a
        muted one does not.  depth 0..1 = gain reduction at full source level (0.6 dips to 40 %),
        attack_ms / release_ms = how fast it dips / recovers.  source=None removes the ducking."""
        if source is None or source is False:
            self.duck_settings = None
            return self
        src = None
        if isinstance(source, str) and norm(source) == "kick":
            try:
                src = self._song.track(source)
            except KeyError:
                try:
                    src = self._song.kit.piece("kick").track
                except (KeyError, ValueError):
                    raise ValueError("duck: this console's drum kit has no kick; name the source track: "
                                     "track.duck(source=...). Tracks: %s" % self._song._track_list()) from None
        else:
            src = self._song.track(source)
        if src is self:
            raise ValueError("track '%s' cannot duck itself: the source must be another track (e.g. the kick's track)" % self.name)
        self.duck_settings = _synth.DUCK.convert(dict(source=src.index, depth=depth, attack_ms=attack_ms, release_ms=release_ms),
                                                 self.duck_settings)
        return self

    def eq(self, low_cut_hz=None, high_cut_hz=None, low_shelf_db=None, high_shelf_db=None, low_shelf_hz=None,
           high_shelf_hz=None):
        """Track equaliser; only the values you pass change.  low_cut_hz = high-pass corner (remove
        rumble / make room for the bass; 0 = off), high_cut_hz = low-pass corner (0 = off), low_shelf_db /
        high_shelf_db = -24..24 dB below low_shelf_hz (200) / above high_shelf_hz (4000).
        track.eq_settings = None removes the equaliser."""
        self.eq_settings = _synth.EQ.convert(dict(low_cut_hz=low_cut_hz, high_cut_hz=high_cut_hz, low_shelf_db=low_shelf_db,
                                                  high_shelf_db=high_shelf_db, low_shelf_hz=low_shelf_hz,
                                                  high_shelf_hz=high_shelf_hz), self.eq_settings)
        return self

    # ---- automation
    def automate(self, param, points, curve=None, replace=False):
        """Automate a track parameter over time: track.automate("cutoff", [(0, -24), (song.bar(4), 0)]).

        param: volume (absolute level 0..2, replaces track.volume while the lane exists), pan (-1..1),
        cutoff (semitones added to the instrument's filter cutoff, -96..96), resonance (0..1),
        pitch_bend (semitones, -48..48), reverb_send / delay_send / chorus_send (0..1).
        points: (step, value) pairs (or a dict {step: value}); steps are relative to the current section
        (use song.bar(n) / sec.bar(n)), fractions allowed.  Before the first point of a lane its first value
        holds, after the last point the last value.  curve: "linear", "smooth" (ease in / out) or "step"
        (hold each value until the next point).  A parameter has ONE curve: None keeps the lane's curve
        (linear for a new lane), a name sets it for the whole lane.
        A track has one lane per parameter: a call with several points rewrites the stretch between its
        first and last step and leaves the lane before and after it sounding exactly as it did (where the
        values do not meet there is an instant jump = two points on one step), so every section can write
        its own stretch.  A call with a single point just adds that point.  replace=True deletes the
        parameter's earlier points first."""
        name = _synth.track_param(param)
        lo, hi = _synth.TRACK_AUTOMATION[name]
        pts, curve = _auto_points(self._song, points, name, lo, hi), _synth.check_curve(curve)
        if self.automation is None:
            self.automation = []
        _synth.set_points(self.automation, name, pts, curve, replace)
        return self

    def sweep(self, param, start, end, at=0, to=None, length=None, curve=None, then=None):
        """Ramp a parameter from `start` to `end`: track.sweep("cutoff", -30, 0, at=0, to=song.bar(4)).
        The ramp runs from step `at` to step `to` (or for `length`, e.g. "2bar"); without both it runs to
        the end of the current section (outside sections: the end of the song).  Afterwards the value
        stays at `end` - pass then=VALUE to jump to another value right after the ramp."""
        name = _synth.track_param(param)
        a, b = _auto_span(self._song, at, to, length)
        pts = [(a, start), (b, end)] + ([] if then is None else [(b, then)])
        lo, hi = _synth.TRACK_AUTOMATION[name]
        pts, curve = _auto_points(self._song, pts, name, lo, hi, absolute=True), _synth.check_curve(curve)
        if self.automation is None:
            self.automation = []
        _synth.set_points(self.automation, name, pts, curve)
        return self

    def fade_in(self, length="1bar", at=0, level=None, curve=None):
        """Fade the track in with volume automation: silent at `at`, at `level` (default: track.volume)
        after `length`.  Set track.volume / song.mix() BEFORE fading: a volume lane replaces the track volume."""
        return self.sweep("volume", 0, self._volume if level is None else level, at=at, length=length, curve=curve)

    def fade_out(self, length="1bar", at=None, level=None, curve=None, restore=False):
        """Fade the track out with volume automation over `length`, starting at `at` (default: so that it
        ends with the current section, or with the song).  The track then stays silent; restore=True jumps
        back to the level when the fade is over (a fade-out in the middle of a song)."""
        level = self._volume if level is None else level
        ln = self._len(length, "fade length")
        if at is None:
            end = self._song._span_end()
            at = max(0, end - self._song._origin - ln)
        return self.sweep("volume", level, 0, at=at, length=ln, curve=curve, then=level if restore else None)

    def lane(self, param):
        """The automation points of a parameter as [(step, value)] (absolute steps; [] when not automated)."""
        lane = _synth.find_lane(self.automation or [], _synth.track_param(param))
        return [] if lane is None else _synth.lane_points(lane)

    def automation_value(self, param, step):
        """The automated value of a parameter at an absolute step (None when it is not automated)."""
        lane = _synth.find_lane(self.automation or [], _synth.track_param(param))
        return None if lane is None else _synth.lane_value(lane, step)

    def clear_automation(self, param=None):
        """Delete the automation of one parameter (or all of the track's automation)."""
        if param is None:
            self.automation = None
        elif self.automation:
            name = _synth.track_param(param)
            self.automation = [ln for ln in self.automation if not (isinstance(ln, dict) and str(ln.get("param", "")).lower() == name.lower())] or None
        return self

    def humanize(self, volume=0, velocity=0, seed=0, start=None, end=None):
        """Seeded random variation of the notes already written between start and end: note volume by up
        to +-volume (0..15 scale) and key velocity by up to +-velocity (0..127 scale; studio console -
        velocity changes the brightness of DX / filtered instruments, not the loudness)."""
        a = self._abs(0 if start is None else start)
        b = self._abs(end) if end is not None else float("inf")
        r = random.Random(seed)
        volume, velocity = int(volume), int(velocity)
        for n in sorted(self.notes, key=lambda n: (n.step, n.pitch)):
            if not a <= n.step < b:
                continue
            base = n.velocity if n.velocity is not None else int(round(n.volume / 15.0 * 127))
            if volume:
                n.volume = max(1, min(15, n.volume + r.randint(-volume, volume)))
            if velocity:
                n.velocity = max(1, min(127, base + r.randint(-velocity, velocity)))
        return self

    # ---- helpers
    def _abs(self, at):
        if at is None:
            return self.cursor
        if isinstance(at, bool) or (isinstance(at, float) and not at.is_integer()) or not isinstance(at, (int, float)):
            raise ValueError("at= must be a whole step number (use song.bar(n) or song.bar(n, beat) for bar positions), got %r" % (at,))
        if at < 0:
            raise ValueError("at= cannot be negative (got %r)" % (at,))
        return self._song._origin + int(at)

    def _len(self, spec, what="length"):
        return self._song._len(spec, what)

    def _put(self, step, length, pitch, volume, inst_id, velocity=None, pan=None):
        """Insert one note exactly like the studio's Channel.Place."""
        if not 0 <= pitch <= 127:
            raise ValueError("pitch %d on track '%s' is outside MIDI range 0..127" % (pitch, self.name))
        if int(step) < 0:
            raise ValueError("note at step %d on track '%s' is before the start of the song (step 0)" % (int(step), self.name))
        n = Note(int(step), max(1, int(length)), int(pitch), int(volume), inst_id,
                 None if velocity is None else _velocity(velocity), None if pan is None else _pan(pan))
        poly = self.polyphony > 1
        keep = []
        for e in self.notes:
            if poly and e.pitch != n.pitch:
                keep.append(e)
            elif n.step <= e.step < n.end:
                continue                                    # starts inside the new note: replaced
            else:
                if e.step < n.step < e.end:
                    e.length = n.step - e.step              # earlier note is cut where the new one starts
                keep.append(e)
        keep.append(n)
        keep.sort(key=lambda x: (x.step, x.pitch))
        self.notes = keep
        return n

    def _inst_id(self, instrument):
        return None if instrument is None else self._song.instrument(instrument).id

    def _vol_of(self, ev_volume, volume):
        if ev_volume is not None:
            return _vol(ev_volume)
        return self.note_volume if volume is None else _vol(volume)

    def _reduce(self, evs, mono, step, base_inst):
        mode = _check_mono(mono or self.mono or self._song.mono)
        names = " ".join(note_name(e.pitch) for e in evs)
        if mode == "error":
            raise ValueError(
                "track '%s' is monophonic (polyphony 1) and cannot play the %d-note chord [%s] at step %d. "
                "Choose how to reduce chords with mono='arp' (fast-arpeggio instrument - the classic chiptune fake chord), "
                "mono='top' (keep the highest note) or mono='root' (keep the lowest note), per call or as "
                "track.mono = 'arp' / Song(mono='arp'); or split the notes over several tracks with song.spread(...)."
                % (self.name, len(evs), names, step))
        low = min(evs, key=lambda e: e.pitch)
        length = max(e.length for e in evs)
        if mode == "top":
            return [max(evs, key=lambda e: e.pitch).copy(length=length)]
        if mode == "root":
            return [low.copy(length=length)]
        base = self._song.instrument(low.instrument if low.instrument is not None else (base_inst if base_inst is not None else self._instrument))
        arp = self._song.arp_instrument([e.pitch for e in evs], base=base)
        return [low.copy(length=length, instrument=arp.id)]

    # ---- writing
    def place(self, pattern, at=None, repeat=1, transpose=0, volume=None, instrument=None, mono=None, velocity=None,
              pan=None):
        """Put a Pattern (or seq text) on the track.  volume / instrument / velocity / pan apply to notes
        that do not set their own; mono = how to reduce chords on a monophonic channel ("error" | "arp" |
        "top" | "root").  velocity (0..127) and pan (-1..1, added to the track pan) are studio-console
        features."""
        pat = pattern
        if not isinstance(pat, Pattern):
            pat = self._song._parse(pat, self)
        start = self._abs(at)
        if repeat != 1:
            pat = pat.repeat(repeat)
        default_inst = self._inst_id(instrument)
        for s, evs in pat.groups():
            uniq = {}
            for e in evs:
                uniq[e.pitch] = e
            evs = [uniq[p] for p in sorted(uniq)]
            if self.polyphony == 1 and len(evs) > 1:
                evs = self._reduce(evs, mono, start + s, default_inst)
            for e in evs:
                iid = self._inst_id(e.instrument) if e.instrument is not None else default_inst
                self._put(start + s, e.length, e.pitch + int(transpose), self._vol_of(e.volume, volume), iid,
                          e.velocity if e.velocity is not None else velocity, e.pan if e.pan is not None else pan)
        self.cursor = start + pat.length
        return self

    def seq(self, text, at=None, repeat=1, transpose=0, volume=None, instrument=None, length=1, octave=4, gate=None, mono=None,
            velocity=None, pan=None):
        """Write notes in seq notation: track.seq("E5:4 G5:2 [C4 E4 G4]:4 R:2 Am7:8").

        length = default note length (steps), octave = root octave of chord symbols, gate = shorten every
        note to this fraction of its length (0.5 = staccato).  A '|' that is not on a bar line is reported
        as a warning (song.warnings / song.check()).  velocity / pan: defaults for notes without :velN / :panX."""
        pat = self._song._parse(text, self, length=length, octave=octave)
        if gate is not None:
            pat = pat.gate(gate)
        return self.place(pat, at, repeat, transpose, volume, instrument, mono, velocity, pan)

    def note(self, pitch, length=1, at=None, volume=None, instrument=None, velocity=None, pan=None):
        """One note: track.note("E5", 4) or track.note(76, length="1b", at=song.bar(2)).
        velocity 0..127 / pan -1..1 (offset to the track pan): studio console."""
        start = self._abs(at)
        ln = self._len(length)
        self._put(start, ln, note(pitch), self._vol_of(None, volume), self._inst_id(instrument), velocity, pan)
        self.cursor = start + ln
        return self

    def rest(self, length=1):
        """Advance the write cursor without writing (a silence)."""
        self.cursor += self._len(length)
        return self

    def goto(self, at):
        """Move the write cursor (relative to the current section): track.goto(song.bar(4))."""
        self.cursor = self._abs(at)
        return self

    def mml(self, text, at=None, clear=False):
        """Write notes onto this track using Music Macro Language (MML), e.g. track.mml("o4 l8 [c d e f]2 g4")."""
        from . import mml as _mml
        start = self._abs(at) if at is not None else self.cursor
        _mml.parse_into_track(text, self._song, self.index, start_step=start, clear=clear)
        return self

    def chord(self, chord, length=4, at=None, volume=None, instrument=None, octave=4, inversion=0, voicing="close",
              lo=None, hi=None, strum=0, mono=None, velocity=None, pan=None):
        """A chord: symbol ("Am7", "E7"), roman numeral, Chord, or pitches (["C4", "E4", "G4"] or "C4 E4 G4").
        A single string is always read as a chord symbol first ("E7" and "C6" are chords here; for that one
        note use track.note() or ["E7"]).  strum = steps between note starts."""
        ps = self._chord_pitches(chord, octave, inversion, voicing, lo, hi)
        ln = self._len(length)
        if strum:
            return self.strum(ps, ln, at, delay=strum, volume=volume, instrument=instrument, velocity=velocity, pan=pan)
        return self.place(Pattern([Ev(0, ln, p) for p in ps], ln), at, volume=volume, instrument=instrument, mono=mono,
                          velocity=velocity, pan=pan)

    def _chord_pitches(self, chord, octave=4, inversion=0, voicing="close", lo=None, hi=None):
        from .theory import invert, is_note_name, is_roman
        c = chord if isinstance(chord, Chord) else None
        if isinstance(chord, str):
            s = chord.strip()
            parts = [t for t in s.replace("+", " ").replace(",", " ").split() if t]
            if len(parts) >= 2 and all(is_note_name(t) for t in parts):
                chord = parts                                  # "C4 E4 G4" or "C4+E4+G4"
            elif is_roman(s):
                c = self._song._prog(s).chords[0]
            else:
                try:
                    c = Chord(s)                               # one token is a chord symbol first: "E7", "C6", "C5"
                except ValueError:
                    if len(parts) == 1 and is_note_name(parts[0]):
                        chord = parts                          # ... and one note only when it is no chord ("C4")
                    else:
                        raise
        if c is not None:
            return c.pitches(octave, inversion, voicing, lo, hi)
        ps = sorted(set(note(p) for p in chord))
        if not ps:
            raise ValueError("empty chord")
        if voicing != "close":
            ps = _voicing(ps, voicing)
        if inversion:
            ps = invert(ps, inversion)
        if lo is not None or hi is not None:
            ps = fit_range(ps, 0 if lo is None else lo, 127 if hi is None else hi)
        return sorted(ps)

    def notes_at(self, items, at=None, volume=None, instrument=None, velocity=None, pan=None):
        """Explicit placement of many notes: items = (step, pitch, length[, volume[, instrument[,
        velocity[, pan]]]]) tuples or dicts with those keys; steps are relative to `at` (default: the
        section start)."""
        base = self._abs(0 if at is None else at)
        end = base
        for it in items:
            if isinstance(it, dict):
                unknown = set(it) - {"step", "pitch", "length", "volume", "instrument", "velocity", "pan"}
                if unknown:
                    raise ValueError("unknown note field(s) %s. Valid: step, pitch, length, volume, instrument, velocity, pan" % sorted(unknown))
                s, p, ln, v, i = it.get("step", 0), it["pitch"], it.get("length", 1), it.get("volume"), it.get("instrument")
                vel, pn = it.get("velocity"), it.get("pan")
            else:
                it = tuple(it)
                if not 2 <= len(it) <= 7:
                    raise ValueError("a note tuple is (step, pitch, length[, volume[, instrument[, velocity[, pan]]]]), got %r" % (it,))
                s, p = it[0], it[1]
                ln = it[2] if len(it) > 2 else 1
                v = it[3] if len(it) > 3 else None
                i = it[4] if len(it) > 4 else None
                vel = it[5] if len(it) > 5 else None
                pn = it[6] if len(it) > 6 else None
            ln = self._len(ln)
            self._put(base + int(s), ln, note(p), self._vol_of(v, volume), self._inst_id(i if i is not None else instrument),
                      vel if vel is not None else velocity, pn if pn is not None else pan)
            end = max(end, base + int(s) + ln)
        self.cursor = end
        return self

    def strum(self, chord, length=4, at=None, delay=1, direction="up", volume=None, instrument=None, octave=4,
              velocity=None, pan=None):
        """A strummed chord: notes start `delay` steps apart (direction "up" = low to high) and end together."""
        if direction not in ("up", "down"):
            raise ValueError("strum direction must be 'up' or 'down'")
        ps = self._chord_pitches(chord, octave)
        if direction == "down":
            ps = ps[::-1]
        ln = self._len(length)
        delay = int(delay)
        evs = [Ev(min(i * delay, ln - 1), max(1, ln - i * delay), p) for i, p in enumerate(ps)]
        if self.polyphony == 1:
            evs = [Ev(e.start, 1 if k < len(evs) - 1 else e.length, e.pitch) for k, e in enumerate(evs)]
        return self.place(Pattern(evs, ln), at, volume=volume, instrument=instrument, velocity=velocity, pan=pan)

    def _spans(self, prog, each):
        """Progression -> [(Chord, offset, length)] plus total length."""
        prog = self._song._prog(prog)
        default = self._len(each if each is not None else (prog.each if prog.each is not None else self._song.steps_per_bar), "each")
        out, pos = [], 0
        for c, ln in prog.items:
            ln = default if ln is None else self._len(ln, "chord length")
            out.append((c, pos, ln))
            pos += ln
        return out, pos

    def _hit_volume(self, level, volume):
        base = self.note_volume if volume is None else _vol(volume)
        return max(1, min(15, int(round(base * level / 15.0))))

    def _grid_events(self, rhythm, span, grid, gate):
        """Tile a rhythm grid over span steps -> [(offset, length, level)]."""
        hits, cells = grid_hits(rhythm)
        if cells == 0:
            raise ValueError("empty rhythm grid")
        grid = self._len(grid, "grid")
        out, period = [], cells * grid
        base = 0
        while base < span:
            for i, level, sustain in hits:
                s = base + i * grid
                if s >= span:
                    break
                ln = max(1, int(round(sustain * grid * gate)))
                out.append((s, min(ln, span - s), level))
            base += period
        return out

    def comp(self, prog, rhythm=None, each=None, at=None, octave=4, voicing="lead", lo=None, hi=None, grid=1,
             gate=1.0, volume=None, instrument=None, repeat=1, mono=None, velocity=None, pan=None):
        """Play a chord progression with a rhythm.

        prog: "Am F C G", roman numerals (needs Song(key=...) or a Progression with key), or a Progression;
        "Am:8 F:8" sets per-chord lengths, otherwise every chord lasts `each` (default one bar).
        rhythm: grid string, one char per `grid` steps - X accent, x hit, o ghost, . rest, - hold
        ("x--x--x-"); None = one sustained chord per span.  The grid restarts on every chord.
        voicing: "lead" (smooth voice-leading inside lo..hi, default G3..D5 around `octave`) or
        "close" | "open" | "drop2" | "drop3" | "shell" | "power" (root in `octave`).
        On mono channels chords follow the mono rule (mono="arp" gives classic arpeggio chords)."""
        pat = self._comp_pattern(prog, rhythm, each, octave, voicing, lo, hi, grid, gate, volume)
        return self.place(pat, at, repeat=repeat, instrument=instrument, mono=mono, velocity=velocity, pan=pan)

    def _comp_pattern(self, prog, rhythm, each, octave, voicing, lo, hi, grid, gate, volume):
        spans, total = self._spans(prog, each)
        chords = [c for c, _, _ in spans]
        if voicing == "lead":
            vlo = note(lo) if lo is not None else max(self.min_note, 12 * (octave + 1) - 5)
            vhi = note(hi) if hi is not None else min(self.max_note, vlo + 19)
            voiced = voice_lead(chords, vlo, vhi)
        else:
            voiced = [c.pitches(octave, 0, voicing, lo, hi) for c in chords]
        evs = []
        for (c, pos, ln), ps in zip(spans, voiced):
            if rhythm is None:
                hits = [(0, max(1, int(round(ln * gate))), 15)]
            else:
                hits = self._grid_events(rhythm, ln, grid, gate)
            for s, hl, level in hits:
                v = self._hit_volume(level, volume)
                evs += [Ev(pos + s, hl, p, v) for p in ps]
        return Pattern(evs, total)

    def arp(self, prog, pattern="up", rate=1, each=None, at=None, octave=4, octaves=1, gate=1.0, length=None,
            volume=None, instrument=None, repeat=1, seed=0, voicing="close", lo=None, hi=None, velocity=None, pan=None):
        """Arpeggiate a chord or progression: one chord tone every `rate` steps.

        pattern: "up" | "down" | "updown" | "downup" | "random" (seeded) or a list of indices into the
        chord tones (0 = root, 1 = next tone ...; indices past the chord continue an octave higher).
        octaves = how many octaves the tone pool spans; length = note length in steps (default rate*gate;
        longer lengths let notes ring over each other on polyphonic tracks).
        voicing="lead" picks smoothly voice-led inversions inside lo..hi (default G(octave-1)..D(octave+1))
        instead of root position, so the figure does not jump around from chord to chord."""
        spans, total = self._spans(prog, each)
        rate = self._len(rate, "rate")
        nl = self._len(length) if length is not None else max(1, int(round(rate * gate)))
        r = random.Random(seed)
        if isinstance(pattern, str) and pattern not in _ARP_ORDERS:
            raise ValueError("unknown arp pattern %r. Valid: %s, or a list of chord-tone indices like [0, 2, 1, 2]" % (pattern, ", ".join(_ARP_ORDERS)))
        if voicing not in ("close", "lead"):
            raise ValueError("arp voicing must be 'close' or 'lead', got %r" % (voicing,))
        led = None
        if voicing == "lead":
            vlo = note(lo) if lo is not None else max(self.min_note, 12 * (octave + 1) - 5)
            led = voice_lead([c for c, _, _ in spans], vlo, note(hi) if hi is not None else min(self.max_note, vlo + 19))
        evs = []
        for n, (c, pos, ln) in enumerate(spans):
            base = led[n] if led is not None else c.pitches(octave)
            pool = [p + 12 * o for o in range(max(1, int(octaves))) for p in base]
            if isinstance(pattern, str):
                order = {"up": pool, "down": pool[::-1], "updown": pool + pool[-2:0:-1],
                         "downup": pool[::-1] + pool[1:-1], "random": None}[pattern]
            else:
                order = [base[int(i) % len(base)] + 12 * (int(i) // len(base)) for i in pattern]
                if not order:
                    raise ValueError("arp pattern list is empty")
            k = 0
            for s in range(0, ln, rate):
                p = r.choice(pool) if order is None else order[k % len(order)]
                evs.append(Ev(pos + s, min(nl, total - pos - s), p))     # never ring past the end of the arp
                k += 1
        return self.place(Pattern(evs, total), at, repeat=repeat, volume=volume, instrument=instrument, velocity=velocity,
                          pan=pan)

    def bass(self, prog, style="root", rhythm=None, each=None, at=None, octave=2, grid=1, gate=1.0, volume=None,
             instrument=None, repeat=1, velocity=None):
        """A bass line from a progression.

        style: "root" (roots), "fifth" (root / fifth alternating), "octave" (root / octave alternating),
        "arp" (root, fifth, octave, fifth) or "walking" (one note per beat: root, third, fifth, then a
        chromatic approach into the next chord).  rhythm = grid string as in comp (default: sustained root
        for "root", one note per beat for "fifth"/"arp", eighth notes for "octave"); ignored for "walking".
        Slash chords (C/E) use the slash bass.  Roots are in `octave`; when the line does not fit the
        track's range the whole line is moved by octaves (never single notes, so the contour is kept)."""
        if style not in _BASS_STYLES:
            raise ValueError("unknown bass style %r. Valid: %s" % (style, ", ".join(_BASS_STYLES)))
        spans, total = self._spans(prog, each)
        spb = self._song.steps_per_beat
        lo, hi = self.min_note, self.max_note
        raw = [c.root_pitch(octave) for c, _, _ in spans]
        top = 12 if style in ("octave", "arp") else (8 if style in ("fifth", "walking") else 0)   # headroom above the root
        shift = 0
        while min(raw) + shift < lo:
            shift += 12
        while max(raw) + top + shift > hi and min(raw) + shift - 12 >= lo:
            shift -= 12
        folded = [0]

        def root_of(c):
            p = c.root_pitch(octave) + shift
            while p + top > hi and p - 12 >= lo:            # last resort: the line is wider than the track's range
                p -= 12
                folded[0] += 1
            return p

        if rhythm is None and style in ("fifth", "arp"):
            rhythm = "x" + "-" * (spb - 1)
        elif rhythm is None and style == "octave":
            half = max(1, spb // 2)
            rhythm = "x" + "-" * (half - 1)
        evs = []
        for n, (c, pos, ln) in enumerate(spans):
            root = root_of(c)
            fifth = root + (7 if 7 in c.intervals else (6 if 6 in c.intervals else (8 if 8 in c.intervals else 7)))
            third = root + next((i for i in c.intervals if i in (3, 4)), next((i for i in c.intervals if i in (2, 5)), 7))
            if style == "walking":
                nxt = root_of(spans[(n + 1) % len(spans)][0])
                beats = max(1, ln // spb)
                tones = [root, third, fifth, third]
                for b in range(beats):
                    p = tones[b % 4]
                    if b == beats - 1 and beats >= 2:
                        prev = tones[(b - 1) % 4]
                        p = nxt - 1 if prev <= nxt else nxt + 1
                        if p == prev:
                            p = nxt + 1 if p < nxt else nxt - 1
                    s = b * spb
                    evs.append(Ev(pos + s, max(1, int(round(min(spb, ln - s) * gate))), max(lo, min(hi, p)), self._hit_volume(15, volume)))
                continue
            cycle = {"root": [root], "fifth": [root, fifth], "octave": [root, root + 12], "arp": [root, fifth, root + 12, fifth]}[style]
            hits = [(0, max(1, int(round(ln * gate))), 15)] if rhythm is None else self._grid_events(rhythm, ln, grid, gate)
            for k, (s, hl, level) in enumerate(hits):
                evs.append(Ev(pos + s, hl, cycle[k % len(cycle)], self._hit_volume(level, volume)))
        if folded[0]:
            self._song._warn("bass on track '%s': the line is wider than the track's range %s..%s, so some roots were "
                             "moved down an octave (the contour changed)" % (self.name, note_name(lo), note_name(hi)))
        return self.place(Pattern(evs, total), at, repeat=repeat, instrument=instrument, velocity=velocity)

    def rhythm(self, grid_text, pitch=None, at=None, bars=None, repeat=1, grid=1, gate=1.0, volume=None, instrument=None,
               velocity=None, pan=None):
        """One pitch on a rhythm grid: track.rhythm("x-x-x-xx", "A2").  pitch defaults to the instrument's
        default_note (drums) or C4.  bars = tile the grid over that many bars (default: play it once)."""
        inst = self._song.instrument(instrument) if instrument is not None else self._song._find_instrument(self._instrument)
        if pitch is None:
            pitch = inst.default_note if inst is not None and inst.default_note is not None else 60
        p = note(pitch)
        _, cells = grid_hits(grid_text)
        g = self._len(grid, "grid")
        span = cells * g if bars is None else int(bars) * self._song.steps_per_bar
        evs = [Ev(s, ln, p, self._hit_volume(level, volume)) for s, ln, level in self._grid_events(grid_text, span, grid, gate)]
        return self.place(Pattern(evs, span), at, repeat=repeat, instrument=instrument, velocity=velocity, pan=pan)

    # ---- classic tricks / editing
    def echo_of(self, source, delay=2, volume=0.5, transpose=0, start=None, end=None, instrument=None):
        """The classic echo trick: copy another track's notes onto this track `delay` steps later and
        quieter (volume = factor).  start/end limit the region (steps, section-relative): only source notes
        starting inside it are copied and nothing is written at or after `end`."""
        src = self._song.track(source)
        a = self._abs(0 if start is None else start)
        b = None if end is None else self._abs(end)
        iid = self._inst_id(instrument)
        delay = int(delay)
        for n in sorted(src.notes, key=lambda n: (n.step, n.pitch)):
            if n.step < a or (b is not None and n.step >= b):
                continue
            s, ln = n.step + delay, n.length
            if b is not None:
                if s >= b:
                    continue
                ln = min(ln, b - s)                         # the copy never spills past `end`
            self._put(s, ln, n.pitch + int(transpose), max(1, min(15, int(round(n.volume * volume)))), iid, n.velocity, n.pan)
        return self

    def double(self, source, semitones=12, volume=1.0, start=None, end=None, instrument=None):
        """Octave doubling: copy another track's notes transposed (default one octave up), same timing."""
        return self.echo_of(source, 0, volume, semitones, start, end, instrument)

    def fade(self, from_volume, to_volume, start=None, end=None):
        """Ramp the volume of the notes already written between start and end (crescendo / fade-out)."""
        a = self._abs(0 if start is None else start)
        b = self._abs(end) if end is not None else max([n.end for n in self.notes] or [a + 1])
        f, t = _vol(from_volume), _vol(to_volume)
        for n in self.notes:
            if a <= n.step < b:
                n.volume = max(0, min(15, int(round(f + (t - f) * (n.step - a) / max(1, b - a)))))
        return self

    crescendo = fade

    def clear(self, start=None, end=None):
        """Delete the notes that start between start and end.  Without arguments: delete everything
        (inside a section: everything from the section start on, earlier sections are kept) and move the
        write cursor back to the start (of the song, or of the current section)."""
        if start is None and end is None:
            a = self._abs(0)
            self.notes = [n for n in self.notes if n.step < a]
            self.cursor = self._song._cursor0
            return self
        a = self._abs(0 if start is None else start)
        b = self._abs(end) if end is not None else float("inf")
        self.notes = [n for n in self.notes if not a <= n.step < b]
        return self

    def clip(self, start=0, end=None):
        """The notes between start and end as a Pattern (re-based to 0) - copy it elsewhere with place()."""
        a = self._abs(start)
        b = self._abs(end) if end is not None else max([n.end for n in self.notes] or [a])
        evs = [Ev(n.step - a, min(n.end, b) - n.step, n.pitch, n.volume, n.instrument, n.velocity, n.pan)
               for n in self.notes if a <= n.step < b]
        return Pattern(evs, max(0, b - a))

    def _to_dict(self):
        """The channel as a project-JSON object (same field order as the studio writes)."""
        d = {"name": self.name, "instrument": int(self._instrument), "volume": _num(float(self._volume)),
             "pan": _num(float(self._pan)), "muted": bool(self.muted)}
        if self.is_added and self.spec.role not in ("", "extra", "none"):
            d["role"] = self.spec.role
        if self._polyphony is not None and self._song.console.synth_features:
            d["polyphony"] = int(self._polyphony)
        for k in ("reverbSend", "delaySend", "chorusSend"):
            if self._sends[k]:
                d[k] = _num(float(self._sends[k]))
        if self.duck_settings is not None:
            d["duck"] = copy.deepcopy(self.duck_settings)
        if self.eq_settings is not None:
            d["eq"] = copy.deepcopy(self.eq_settings)
        if self.automation is not None:
            d["automation"] = copy.deepcopy(self.automation)
        d["notes"] = [n.to_dict() for n in sorted(self.notes, key=lambda n: (n.step, n.pitch))]
        for k, v in self._extra.items():
            d.setdefault(k, copy.deepcopy(v))
        return d

    # ---- inspection
    def stats(self):
        """dict: notes, lowest, highest (MIDI or None), max_voices, first_step, last_step, busy (0..1)."""
        from .analysis import track_stats
        return track_stats(self)

    def ascii(self, bars=None, start_bar=0, width=None):
        """Text piano roll / drum grid of the track (# = note start, = = held).  bars = how many bars to
        draw (default: up to 8 from start_bar)."""
        from .analysis import track_ascii
        return track_ascii(self, bars, start_bar, width)


def _check_mono(mode):
    if mode not in _MONO_MODES:
        raise ValueError("mono must be one of %s, got %r" % (", ".join(repr(m) for m in _MONO_MODES), mode))
    return mode


def _auto_step(song, at, what="automation step", absolute=False):
    """Automation position -> absolute step (fractions allowed); relative to the current section."""
    if isinstance(at, bool) or not isinstance(at, (int, float)) or not math.isfinite(at):
        raise ValueError("%s must be a step number (use song.bar(n) / song.bar(n, beat) for bar positions), got %r" % (what, at))
    if at < 0:
        raise ValueError("%s cannot be negative (got %r)" % (what, at))
    return _num(float(at if absolute else song._origin + at))


def _auto_points(song, points, name, lo, hi, absolute=False):
    """(step, value) pairs / {step: value} -> validated [(absolute step, value)]."""
    if isinstance(points, dict):
        points = list(points.items())
    try:
        pts = [tuple(p) for p in points]
    except TypeError:
        pts = None
    if not pts or any(len(p) != 2 for p in pts):
        raise ValueError("automation points must be a non-empty list of (step, value) pairs, e.g. [(0, -24), (song.bar(4), 0)], "
                         "got %r" % (points,))
    out = []
    for st, v in pts:
        v = _synth._real("%s automation value" % _synth._snake(name), v, lo, hi)
        out.append((_auto_step(song, st, absolute=absolute), v))
    return out


def _auto_span(song, at, to, length):
    """(absolute start, absolute end) of a ramp."""
    a = _auto_step(song, at, "at")
    if to is not None and length is not None:
        raise ValueError("give to= (end step) or length=, not both")
    if to is not None:
        b = _auto_step(song, to, "to")
    elif length is not None:
        b = a + song._len(length, "length")
    else:
        b = song._span_end()
    if not b > a:
        raise ValueError("the ramp must end after it starts (starts at step %g, ends at step %g)" % (a, b))
    return a, _num(float(b))


class Section:
    """Passed to section functions by song.arrange().  Inside the function all positions are relative to
    the section start: sec.lead.seq(...) starts at the section's first step, sec.bar(2) is its third bar.
    Attributes: name, bars, length (steps), start (absolute step), index (0 for the first time this
    section plays, 1 for the second ...), number (position in the arrangement), song.  Everything else
    (tracks by role/name, drums(), kit, bar(), steps() ...) is forwarded to the song."""

    def __init__(self, song, name, bars, start, index, number):
        self.song, self.name, self.bars, self.start, self.index, self.number = song, name, bars, start, index, number
        self.length = bars * song.steps_per_bar

    def __getattr__(self, name):
        if name.startswith("__"):
            raise AttributeError(name)
        return getattr(self.song, name)

    def __getitem__(self, key):
        return self.song[key]

    def __repr__(self):
        return "<Section %r #%d bars=%d start=%d>" % (self.name, self.index, self.bars, self.start)


class Song:
    """A song for one console.

    Song("studio", name="My Tune", bpm=120, bars=16, key="A minor")   polyphonic 12-track studio
    Song("nes", bpm=150)                                              authentic 2A03, 5 mono channels

    console: id from chiptune.consoles().  bpm: default = the console's.  steps_per_beat: grid resolution
    (4 = 16th notes).  bars: minimum length; the song grows to whole bars when notes go past the end.
    beats_per_bar: 4 (use 3 for 3/4).  echo: None = on when the console has an echo unit.
    key: optional ("A minor") - used for roman-numeral progressions.  mono: default chord handling on
    monophonic channels ("error" | "arp" | "top" | "root").

    song.effects = reverb / delay / chorus / compressor / limiter (Effects); song.automation = the
    song-level automation lanes (project JSON, or None)."""

    def __init__(self, console="studio", name="Untitled", bpm=None, steps_per_beat=4, bars=None, beats_per_bar=4,
                 loop=True, echo=None, key=None, mono="error", _data=None):
        self.console = _catalog.console(console)
        self.name = str(name)
        self.bpm = float(bpm) if bpm is not None else float(self.console.default_bpm)
        if not 20 <= self.bpm <= 999:
            raise ValueError("bpm must be between 20 and 999, got %r" % (bpm,))
        self.steps_per_beat = int(steps_per_beat)
        self.beats_per_bar = int(beats_per_bar)
        if not 1 <= self.steps_per_beat <= 48 or not 1 <= self.beats_per_bar <= 32:
            raise ValueError("steps_per_beat must be 1..48 and beats_per_bar 1..32")
        self.loop = bool(loop)
        self.echo = self.console.echo if echo is None else bool(echo)
        self.key = None if key is None else (key if isinstance(key, Scale) else Scale(key))
        self.mono = _check_mono(mono)
        self.script = None
        self.auto_extend = True
        self.warnings = []
        self.structure = []             # [(section name, start bar, bars)] filled by arrange()
        self._sections = {}
        self._origin = 0
        self._cursor0 = 0               # where fresh cursors start (the current section start)
        self._kit = None
        self._section_end = None        # absolute end step of the section being written by arrange()
        self._echo_auto_off = False     # the legacy echo was switched off because fx reverb / delay is used
        self.effects = _synth.Effects(self, None if _data is None else _data.get("fx"))
        self.automation = None if _data is None else _data.get("automation")
        self._extra = {} if _data is None else (_data.get("_extra") or {})
        self._min_length = 0 if bars is None else int(bars) * self.steps_per_bar
        self._explicit_length = bars is not None
        if _data is None:
            self._instruments = [Instrument(copy.deepcopy(d)) for d in self.console.instruments]
            self.tracks = []
            for spec in self.console.channels:
                t = Track(self, spec)
                found = self._find_instrument(spec.default_instrument)
                t._instrument = found.id if found else (self._instruments[0].id if self._instruments else 1)
                self.tracks.append(t)
        else:
            self._instruments = [Instrument(copy.deepcopy(d)) for d in _data.get("instruments", [])]
            chans = _data.get("channels", [])
            limit = MAX_TRACKS if self.console.synth_features else len(self.console.channels)
            if len(chans) > limit:
                raise ValueError("project has %d channels but console '%s' has only %d" % (len(chans), self.console.id, limit))
            self.tracks = [Track(self, spec, chans[i] if i < len(chans) else None) for i, spec in enumerate(self.console.channels)]
            for i in range(len(self.console.channels), len(chans)):
                c = chans[i] or {}
                spec = _catalog.ChannelInfo.added(i, c.get("name") or "Track %d" % (i + 1), c.get("role"), self.console.channels[0])
                self.tracks.append(Track(self, spec, c))
            for t in self.tracks[len(chans):]:
                found = self._find_instrument(t.spec.default_instrument)
                t._instrument = found.id if found else 1

    # ---- time
    @property
    def steps_per_bar(self):
        return self.steps_per_beat * self.beats_per_bar

    @property
    def step_seconds(self):
        return 60.0 / self.bpm / self.steps_per_beat

    def bar(self, n, beat=0, step=0):
        """Step position of bar n (0 = first bar), optionally + beats (0-based) + steps.
        song.bar(2) == 32 and song.bar(2, 1) == 36 with 4 beats of 4 steps."""
        if n < 0 or beat < 0 or step < 0:
            raise ValueError("bar/beat/step are 0-based and cannot be negative")
        v = n * self.steps_per_bar + beat * self.steps_per_beat + step
        if abs(v - round(v)) > 1e-9:
            raise ValueError("bar(%r, %r, %r) is not a whole step" % (n, beat, step))
        return int(round(v))

    def steps(self, bars=0, beats=0, steps=0):
        """Duration in steps: song.steps(bars=2), song.steps(beats=1.5)."""
        v = bars * self.steps_per_bar + beats * self.steps_per_beat + steps
        if abs(v - round(v)) > 1e-9:
            raise ValueError("steps(bars=%r, beats=%r, steps=%r) is not a whole number of steps (1 beat = %d steps)" % (bars, beats, steps, self.steps_per_beat))
        return int(round(v))

    def beats(self, n):
        """n beats in steps."""
        return self.steps(beats=n)

    def _len(self, spec, what="length"):
        return parse_length(spec, self.steps_per_beat, self.beats_per_bar, what)

    @property
    def last_step(self):
        """Step where the last note ends."""
        return max([n.end for t in self.tracks for n in t.notes] or [0])

    @property
    def length_steps(self):
        """Song length in steps: at least `bars` (or the length a loaded song had), grown to whole bars
        when notes go past that."""
        bar = self.steps_per_bar
        last = self.last_step
        need = int(math.ceil(last / float(bar))) * bar if (self.auto_extend and last > self._min_length) else 0
        n = max(self._min_length, need)
        return n if n > 0 else 4 * bar

    @length_steps.setter
    def length_steps(self, steps):
        steps = int(steps)
        if steps < 1:
            raise ValueError("length_steps must be >= 1")
        self._min_length = steps
        self._explicit_length = True
        self.auto_extend = False

    @property
    def bars(self):
        """Song length in bars (rounded up)."""
        return int(math.ceil(self.length_steps / float(self.steps_per_bar)))

    @property
    def seconds(self):
        return self.length_steps * self.step_seconds

    def fit(self):
        """Set the length to exactly the bars that contain notes (drops trailing empty bars).  Returns self."""
        self._min_length = 0
        self.auto_extend = True
        return self

    # ---- tracks
    def add_track(self, name=None, instrument=None, role=None, polyphony=None, volume=None, pan=None):
        """Studio console only: add a track (the console starts with 12; up to 32) and return it.

            strings = song.add_track("Strings", instrument="Strings", role="pad", polyphony=12)
            strings.comp("Am F C G")

        name is made unique ("Strings 2"); role is free text ("lead", "pad", "bass", "drums", "perc" ...) and
        makes the track reachable as song.track(role) when no other track has it; polyphony = notes at once,
        1..32 (default 8).  Classic consoles have the fixed channels of their chip and raise a ValueError."""
        if not self.console.synth_features:
            raise ValueError("add_track() needs the studio console (Song('studio')): console '%s' has the %d fixed channels of its sound chip" % (
                self.console.id, len(self.console.channels)))
        if len(self.tracks) >= MAX_TRACKS:
            raise ValueError("the song already has %d tracks; the studio console plays at most %d" % (len(self.tracks), MAX_TRACKS))
        label = (str(name).strip() if name is not None else "") or "Track %d" % (len(self.tracks) + 1)
        label = label[:32].rstrip()
        unique, k = label, 2
        taken = set(norm(t.name) for t in self.tracks)
        while norm(unique) in taken:
            unique, k = "%s %d" % (label, k), k + 1
        r = (str(role).strip().lower() if role else "")
        spec = _catalog.ChannelInfo.added(len(self.tracks), unique, r, self.console.channels[0])
        t = Track(self, spec, {"name": unique, "role": r or None})
        if instrument is not None:
            t._instrument = self.instrument(instrument).id
        else:
            found = self._find_instrument("Kick" if r.startswith(("drum", "perc")) else spec.default_instrument)
            t._instrument = found.id if found else (self._instruments[0].id if self._instruments else 1)
        if polyphony is not None:
            t.polyphony = polyphony
        if volume is not None:
            t.volume = volume
        if pan is not None:
            t.pan = pan
        self.tracks.append(t)
        return t

    def remove_track(self, key):
        """Studio console only: remove a track that was added with add_track() (or by a MIDI import), with its
        notes.  The console's own 12 channels cannot be removed."""
        t = self.track(key)
        if not t.is_added:
            raise ValueError("'%s' is one of the console's own channels and cannot be removed (only added tracks can)" % t.name)
        at = t.index
        self.tracks.remove(t)
        for later in self.tracks[at:]:
            later.spec.index -= 1
        for other in self.tracks:
            d = other.duck_settings
            if d and d.get("source") is not None:
                if d["source"] == at:
                    other.duck_settings = None
                elif d["source"] > at:
                    d["source"] -= 1
        return self

    def track(self, key):
        """Track by index, name ("Pulse 1", case/space-insensitive) or role ("lead", "bass", "drums" ...)."""
        if isinstance(key, Track):
            return key
        if isinstance(key, int) and not isinstance(key, bool):
            if not -len(self.tracks) <= key < len(self.tracks):
                raise IndexError("track index %d is out of range: console '%s' has tracks 0..%d (%s)" % (
                    key, self.console.id, len(self.tracks) - 1, self._track_list()))
            return self.tracks[key]
        k = norm(key)
        hits = [t for t in self.tracks if norm(t.name) == k] or [t for t in self.tracks if norm(t.spec.name) == k]
        if not hits:
            hits = [t for t in self.tracks if norm(t.role) == k and t.role != "none"]
            if len(hits) > 1:
                raise KeyError("role %r is shared by %d tracks on '%s' (%s) - use the track name instead" % (
                    key, len(hits), self.console.id, ", ".join("'%s'" % t.name for t in hits)))
        if not hits:
            raise KeyError("no track %r on console '%s'. Tracks: %s" % (key, self.console.id, self._track_list()))
        return hits[0]

    def _track_list(self):
        return ", ".join("%d '%s' (role %s)" % (t.index, t.name, t.role) for t in self.tracks)

    __getitem__ = track

    def __getattr__(self, name):
        if name.startswith("_") or "tracks" not in self.__dict__:
            raise AttributeError(name)
        try:
            return self.track(name)
        except (KeyError, IndexError) as ex:
            hint = "The song effects (reverb, delay, chorus, compressor, limiter) are song.effects. " if name == "fx" else ""
            raise AttributeError("Song has no attribute or track %r. %s%s" % (name, hint, ex.args[0] if ex.args else "")) from None

    def __iter__(self):
        return iter(self.tracks)

    def __repr__(self):
        return "<Song %r console=%s bpm=%g bars=%d notes=%d>" % (self.name, self.console.id, self.bpm, self.bars, self.note_count)

    @property
    def note_count(self):
        return sum(len(t.notes) for t in self.tracks)

    # ---- instruments
    @property
    def instruments(self):
        """All instruments of the song (list of Instrument)."""
        return list(self._instruments)

    def _find_instrument(self, key):
        if isinstance(key, Instrument):
            return key
        if isinstance(key, bool):
            return None
        if isinstance(key, int):
            for i in self._instruments:
                if i.id == key:
                    return i
            return None
        k = norm(key)
        for i in self._instruments:
            if norm(i.data.get("name", "")) == k:
                return i
        return None

    def instrument(self, key):
        """Instrument by name (case/space/punctuation-insensitive) or id."""
        found = self._find_instrument(key)
        if found is None:
            names = [i.data.get("name", "") for i in self._instruments]
            close = difflib.get_close_matches(str(key), names, 3, 0.5) if isinstance(key, str) else []
            raise KeyError("no instrument %r in this song%s. Instruments: %s" % (
                key, " (did you mean %s?)" % " / ".join("'%s'" % c for c in close) if close else "",
                "; ".join("%d %s" % (i.id, i.data.get("name", "")) for i in self._instruments)))
        return found

    def instrument_names(self, kind=None, family=None):
        """Names of the instruments, optionally only those usable on a channel kind ("pulse", "noise" ...)
        and / or of one family: "dx" (DX7-style FM presets), "analog" (filter / unison / multi-oscillator synths), "fm",
        "sample", "chip", "drums"."""
        if family is not None and family not in _synth.INSTRUMENT_FAMILIES:
            raise ValueError("unknown instrument family %r. Valid: %s" % (family, ", ".join(_synth.INSTRUMENT_FAMILIES)))
        return [i.name for i in self._instruments if (kind is None or kind_ok(i.kind, kind)) and (family is None or i.family == family)]

    def families(self):
        """The instruments grouped by family: {"dx": [names], "analog": [...], "fm": [...], "sample": [...],
        "chip": [...], "drums": [...]} (families without instruments are left out)."""
        out = {}
        for fam in _synth.INSTRUMENT_FAMILIES:
            names = [i.name for i in self._instruments if i.family == fam]
            if names:
                out[fam] = names
        return out

    def _need_synth(self, what):
        if not self.console.synth_features:
            raise ValueError("%s needs the studio console (Song('studio')): console '%s' has no filter / unison / DX synth "
                             "features" % (what, self.console.id))

    def analog(self, name, wave="saw", cutoff=2000, resonance=0.2, env=0, filter_type="lowpass24", unison=1, detune=12,
               spread=0.5, sub=0, glide_ms=0, attack_ms=2, decay_ms=0, sustain=1.0, release_ms=120, filter_attack_ms=0,
               filter_decay_ms=300, filter_sustain=0, filter_release_ms=200, key_track=0.3, drive=0, velocity=0, lfo_rate=0,
               lfo_depth=0, oscillators=None, sync=False, ring=0, noise=0, pitch_env=0, pitch_env_decay_ms=200,
               pitch_env_target="all", drift=0, **fields):
        """Create a subtractive ("analog") synth instrument for the studio console.

        wave: saw, square, pulse, pulse25, pulse12, triangle, sine, supersaw or noise.
        cutoff (Hz), resonance (0..1), filter_type (lowpass24, lowpass, highpass, bandpass, notch).
        env = how far the filter envelope opens the cutoff, in semitones (e.g. 36 = three octaves; negative
        closes); filter_attack_ms / filter_decay_ms / filter_sustain / filter_release_ms shape it.
        key_track 0..1 (cutoff follows the pitch), drive 0..1 (saturation), velocity = semitones of extra
        cutoff at full key velocity, lfo_rate (Hz) / lfo_depth (semitones) = filter wobble.
        unison = stacked detuned oscillators 1..7 with detune (cents) and stereo spread; sub = level
        0..1 of a square sub-oscillator one octave below; glide_ms = portamento.
        attack_ms / decay_ms / sustain / release_ms = the volume envelope; **fields = any other instrument
        field (vibrato_depth, pulse_width, pwm_depth ...).  Returns the Instrument.

        Multi-oscillator patch: oscillators=[analog_osc("saw"), analog_osc("pulse", octave=-1, level=0.8)]
        (1..3 of them; `wave` is then not used) plus sync (osc 2 hard-synced to osc 1), ring (level of
        osc1 x osc2), noise (white noise level), pitch_env (semitones the pitch starts off the note) with
        pitch_env_decay_ms and pitch_env_target ("all", "osc2" for sync sweeps, "osc3"), drift 0..1.
        sub is not available together with oscillators (add a low oscillator instead)."""
        self._need_synth("song.analog()")
        extra = dict(sync=sync, ring_level=ring, noise_level=noise, pitch_env_amount=pitch_env, drift=drift)
        if oscillators is None and (any(extra.values()) or pitch_env_target != "all"):
            raise ValueError("song.analog(): sync / ring / noise / pitch_env / drift need oscillators=[analog_osc(...), ...]")
        waves = ("saw", "square", "pulse", "pulse25", "pulse12", "triangle", "sine", "supersaw", "noise")
        if oscillators is None and str(wave).lower() not in waves:
            raise ValueError("analog wave must be one of %s, got %r" % (", ".join(waves), wave))
        if oscillators is not None:
            if sub:
                raise ValueError("song.analog(): sub= does not apply to a multi-oscillator patch - add an oscillator one octave down "
                                 "(analog_osc('pulse', octave=-1))")
            extra.update(oscillators=oscillators, pitch_env_decay_ms=pitch_env_decay_ms, pitch_env_target=pitch_env_target)
            fields = dict(fields, analog=extra)
            wave = "saw"
        params = dict(kind="synth", wave=str(wave).lower(), attack_ms=attack_ms, decay_ms=decay_ms, sustain=sustain, release_ms=release_ms,
                      filter=dict(type=filter_type, cutoff_hz=cutoff, resonance=resonance, env_amount=env, attack_ms=filter_attack_ms,
                                  decay_ms=filter_decay_ms, sustain=filter_sustain, release_ms=filter_release_ms, key_track=key_track,
                                  drive=drive, velocity_amount=velocity, lfo_rate_hz=lfo_rate, lfo_depth=lfo_depth))
        if int(unison) != 1 or str(wave).lower() == "supersaw":
            params["unison"] = dict(voices=7 if (int(unison) == 1 and str(wave).lower() == "supersaw") else unison,
                                    detune_cents=detune, spread=spread)
        if sub:
            params["sub_level"] = sub
        if glide_ms:
            params["glide_ms"] = glide_ms
        params.update(fields)
        if oscillators is not None:
            params.pop("wave", None)
        return self.new_instrument(name, **params)

    def sample(self, name, path, root=None, loop=None, drum=False, normalize=True, trim=True, **fields):
        """Create an instrument that plays your own WAV file (the audio is embedded in the project).

            cello = song.sample("Cello", "C:/samples/cello-C3.wav", root="C3", loop=True, attack_ms=40, release_ms=300)
            song.sample("My Kick", "kick.wav", drum=True)          # then: song.kit.map("kick", instrument="My Kick")

        path = a WAV file (PCM 8/16/24/32-bit or float, mono or stereo - mixed to mono; relative paths are
        relative to the working directory, i.e. the studio workspace).  root = the note the recording was
        played at (default: the file's root key if it stores one, else C4); other notes re-pitch it.
        loop: None = the file's own loop points if it has them, else one-shot; True = loop; False = one-shot;
        (start, end) = loop points in frames (end 0 = the end).  A one-shot ends the note when it has played,
        a looped sample sustains for the note length.  drum=True gives it default_note = root, so it works as
        a kit piece.  normalize scales the peak to 90 %; trim removes trailing silence of a one-shot.
        At most about 24 s per sample (longer files are cut).  **fields = other instrument fields
        (attack_ms, release_ms, filter=...).  Works on the studio console (any track) and on the sample
        channels of snes, amiga, x68000 (ADPCM) and nes (DPCM).  Returns the Instrument; what the import
        changed (resampling, trimming ...) is in inst.sample_notes."""
        kinds = [c.kind for c in self.console.channels if c.kind in _samples.SAMPLE_KINDS]
        if not kinds:
            raise ValueError("console '%s' has no sample channel: samples play on studio, snes, amiga, x68000 (ADPCM) and nes (DPCM)" % self.console.id)
        root_note = None if root is None else note(root)
        notes = []
        block = _samples.load_sample(path, root_note, loop, normalize, trim, notes)
        params = dict(fields)
        params.setdefault("kind", kinds[0])
        params.setdefault("release_ms", 120 if block["loopStart"] >= 0 else 300)
        if drum:
            params.setdefault("default_note", block["rootNote"])
        inst = self.new_instrument(name, **params)
        inst.data["sample"] = block
        object.__setattr__(inst, "sample_notes", notes)
        return inst

    def drum_machine(self, name, type=None, style=None, tune=None, decay=None, tone=None, snap=None, drive=None,
                     choke_group=None, note=None, base=None, **fields):
        """Create a synthesised drum-machine instrument for the studio console.

            kick = song.drum_machine("Deep Kick", "kick", style="808", tune=-2, decay=0.8)
            song.drum_machine("Tight Hat", base="909 Hat", decay=0.2)

        type: kick snare clap rim hat openhat tom cowbell clave crash ride shaker; style "808" (round, boomy)
        or "909" (punchy, bright).  tune = semitones -24..24, decay / tone / snap / drive = 0..1 (defaults
        0.5 / 0.5 / 0.5 / 0), choke_group 0..16 (a hit cuts ringing drums of the same group on its track).
        note = default_note (default: the General MIDI note of the type, chiptune.synth.DRUM_NOTES).
        base = a drum-machine instrument to start from: then only what you pass changes.
        **fields = other instrument fields (filter=...).  Hits are one-shots: the note length does not
        matter, the note volume is the accent, a pitch above / below default_note re-tunes the drum.
        Returns the Instrument (use it with song.kit.map(piece, instrument=...) or by name in song.drums)."""
        self._need_synth("song.drum_machine()")
        patch = {k: v for k, v in (("type", type), ("style", style), ("tune", tune), ("decay", decay), ("tone", tone),
                                   ("snap", snap), ("drive", drive), ("choke_group", choke_group)) if v is not None}
        if base is not None:
            if self.instrument(base).drum is None:
                raise ValueError("song.drum_machine(base=%r): that instrument has no drum patch. Drum machines: %s" % (
                    base, ", ".join(i.name for i in self._instruments if i.data.get("drum") is not None)))
            params = dict(fields, drum=patch)
            if note is not None:
                params["default_note"] = note
            return self.new_instrument(name, base=base, **params)
        if type is None:
            raise ValueError("song.drum_machine() needs a type (%s) or base= an existing drum-machine instrument" % ", ".join(_synth.DRUM_TYPES))
        block = _synth.convert_drum(patch)
        return self.new_instrument(name, kind="synth", drum=block,
                                   default_note=_synth.DRUM_NOTES[block["type"]] if note is None else note, **fields)

    def dx(self, name, algorithm=None, feedback=None, operators=None, base=None, **fields):
        """Create a DX7-style 6-operator FM instrument for the studio console.

            bell = song.dx("My Bell", algorithm=5, feedback=2, operators=[
                dx_op(ratio=1, level=99, env="bell"), dx_op(ratio=3.5, level=72, env="bell"),     # OP1 <- OP2
                dx_op(ratio=1, level=90, env="bell", detune=3), dx_op(ratio=14, level=60, env="perc")])

        algorithm 1..32 (chiptune.DX_ALGORITHMS, dx_carriers(n)), feedback 0..7, operators = up to 6
        dicts / dx_op(...) for OP1..OP6 (see dx_op; operators left out are silent).
        base = a DX instrument to start from ("DX E.Piano"): then only what you pass changes.
        **fields: patch fields (transpose, lfo_speed, lfo_delay, lfo_pmd, lfo_amd, lfo_wave, lfo_sync,
        pitch_mod_sens, pitch_rates, pitch_levels, osc_key_sync) or instrument fields.  Returns the Instrument."""
        self._need_synth("song.dx()")
        patch = {k: fields.pop(k) for k in list(fields) if k in _synth.DX_FIELDS}
        for k, v in (("algorithm", algorithm), ("feedback", feedback), ("operators", operators)):
            if v is not None:
                patch[k] = v
        if base is None:
            if not patch.get("operators"):
                raise ValueError("song.dx() needs operators=[...] (up to 6 dx_op(...) dicts for OP1..OP6) or base= an existing "
                                 "DX instrument (%s ...)" % ", ".join(self.instrument_names(family="dx")[:6]))
            patch.setdefault("algorithm", 1)
            return self.new_instrument(name, kind="synth", dx=patch, **fields)
        if self.instrument(base).dx is None:
            raise ValueError("song.dx(base=%r): that instrument has no dx patch. DX instruments: %s" % (
                base, ", ".join(self.instrument_names(family="dx"))))
        return self.new_instrument(name, base=base, dx=patch, **fields)

    def new_instrument(self, name, base=None, **params):
        """Create an instrument: a copy of `base` (name/id) with changed fields, or from scratch (then pass
        kind="pulse" etc.).  Fields: see Instrument.  Returns the Instrument (use it by name or object)."""
        if self._find_instrument(name) is not None:
            raise ValueError("an instrument named %r already exists (id %d): choose another name, or modify it with "
                             "song.instrument(%r).update(...)" % (name, self._find_instrument(name).id, name))
        data = copy.deepcopy(self.instrument(base).data) if base is not None else dict(_DEFAULTS)
        new = {"id": max([i.id for i in self._instruments] or [0]) + 1, "name": str(name), "for": data.get("for", "")}
        for k, v in data.items():
            if k not in new:
                new[k] = v
        inst = Instrument(new)
        try:
            inst.update(**params)
        except AttributeError as ex:
            raise ValueError(str(ex)) from None
        self._instruments.append(inst)
        return inst

    def arp_instrument(self, chord, base, name=None, frames=2):
        """The classic fake-chord trick: an instrument whose arpeggio cycles through a chord's notes
        (`frames` 60 Hz frames per note), so one mono channel sounds like a chord.  Play the chord's
        LOWEST note with it.  chord = symbol / Chord / pitches; base = instrument to copy (required).
        Calling it again with the same chord shape, base and frames returns the same instrument
        (named "<base> arp <offsets>", plus " x<frames>" when frames is not 2)."""
        if isinstance(chord, str) and not isinstance(chord, Chord) and " " not in chord and "+" not in chord:
            offs = list(Chord(chord).intervals)
        elif isinstance(chord, Chord):
            offs = list(chord.intervals)
        else:
            ps = sorted(set(_as_pitches(chord)))
            offs = [p - ps[0] for p in ps]
        b = self.instrument(base) if base is not None else None
        if b is None:
            raise ValueError("arp_instrument needs base= (the instrument to copy, e.g. base='Lead')")
        fr = max(1, int(frames))
        arp = [o for o in offs for _ in range(fr)]
        nm = name or "%s arp %s%s" % (b.name, "-".join(str(o) for o in offs), "" if fr == 2 else " x%d" % fr)
        found = self._find_instrument(nm)
        if found is not None:
            if list(found.arpeggio or []) != arp:
                self._warn("arp_instrument: instrument '%s' already exists with another arpeggio (%s) and was returned "
                           "unchanged; pass a different name= to get %s" % (found.name, list(found.arpeggio or []), arp))
            return found
        return self.new_instrument(nm, base=b, arpeggio=arp)

    # ---- parsing helpers
    def _prog(self, prog):
        if isinstance(prog, Progression):
            return prog if prog.key is not None or self.key is None else Progression(prog, key=self.key)
        if isinstance(prog, Chord):
            return Progression([prog])
        return Progression(prog, key=self.key)

    def progression(self, spec, each=None):
        """A Progression in the song's key: song.progression("i VI III VII")."""
        return Progression(spec, key=self.key, each=each)

    def pattern(self, text, **options):
        """Parse seq text into a Pattern using this song's steps_per_beat / beats_per_bar."""
        return self._parse(text, None, **options)

    def _parse(self, text, track, **options):
        if isinstance(text, Pattern):
            return text
        p = _parse_seq(text, steps_per_beat=self.steps_per_beat, beats_per_bar=self.beats_per_bar, check_bars=True, **options)
        for err in p.bar_errors:
            self._warn("seq%s: %s  [%s]" % (" on '%s'" % track.name if track is not None else "", err,
                                              text.strip()[:50] + ("..." if len(text.strip()) > 50 else "")))
        return p

    def _warn(self, message):
        if message not in self.warnings:
            self.warnings.append(message)

    # ---- drums
    @property
    def kit(self):
        """The song's DrumKit (drum piece name -> track / instrument / pitch, auto-detected)."""
        if self._kit is None:
            from .drums import DrumKit
            self._kit = DrumKit(self)
            self._kit.cursor = self._cursor0
        return self._kit

    def drums(self, at=None, bars=None, repeat=1, grid=1, length=1, volume=None, **pieces):
        """Drum grids: song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4).
        See DrumKit.pattern."""
        return self.kit.pattern(at=at, bars=bars, repeat=repeat, grid=grid, length=length, volume=volume, **pieces)

    def comp_pattern(self, prog, rhythm=None, each=None, octave=4, voicing="lead", lo=None, hi=None, grid=1,
                     gate=1.0, volume=None, track=None):
        """The chords track.comp() would write, as a Pattern (same arguments) - e.g. to split them over
        mono channels with song.spread(), or to transform them first.  track = whose range limits to use."""
        t = self.track(track) if track is not None else self.tracks[0]
        return t._comp_pattern(prog, rhythm, each, octave, voicing, lo, hi, grid, gate, volume)

    def mix(self, **levels):
        """Set track volumes (0..1) by role / name: song.mix(lead=0.8, pad=0.5, bass=0.75, drums=0.9).
        Names with spaces: song.mix(**{"Lead 2": 0.5}) or use underscores (lead_2=0.5).  Returns self."""
        for key, v in levels.items():
            self.track(key).volume = v
        return self

    def spread(self, pattern, tracks, at=None, volume=None):
        """Split chords over several (mono) tracks: the highest note of each chord goes to tracks[0], the
        next to tracks[1] ...; extra notes are dropped.  pattern = Pattern or seq text."""
        pat = pattern
        trs = [self.track(t) for t in tracks]
        if not trs:
            raise ValueError("spread needs at least one track")
        pat = self._parse(pat, trs[0])
        start = trs[0]._abs(at)
        for s, evs in pat.groups():
            for t, e in zip(trs, sorted(evs, key=lambda e: -e.pitch)):
                t._put(start + s, e.length, e.pitch, t._vol_of(e.volume, volume), t._inst_id(e.instrument))
        for t in trs:
            t.cursor = start + pat.length
        return self

    # ---- arrangement
    def section(self, name=None, bars=4):
        """Decorator registering a section function:  @song.section("verse", bars=8)  def verse(sec): ..."""
        if callable(name):
            raise TypeError("use @song.section('name', bars=N) - with parentheses")

        def deco(fn):
            self._sections[name or fn.__name__] = (fn, int(bars))
            return fn
        return deco

    def arrange(self, order, at=None):
        """Lay sections out one after another.

        order: "intro verse chorus verse*2 outro" (names registered with @song.section) or a list of
        names / (name, bars) / (function_or_clips, bars) / (name, function_or_clips, bars).
        A section body is a function taking a Section, or a dict {track: Pattern or seq text}, or None
        (silence).  Returns the structure [(name, start_bar, bars)]."""
        items = order.split() if isinstance(order, str) else list(order)
        cursors = [t.cursor for t in self.tracks] + [0]
        if self._kit is not None:
            cursors.append(self._kit.cursor)                # a drum-only intro counts as "already written" too
        pos = self._origin + int(at) if at is not None else max(cursors)
        pos = int(math.ceil(pos / float(self.steps_per_bar))) * self.steps_per_bar
        counts = {}
        saved_origin = self._origin
        for number, item in enumerate(items):
            times = 1
            if isinstance(item, str):
                nm, _, rep = item.partition("*")
                times = int(rep) if rep else 1
                if nm not in self._sections:
                    raise KeyError("no section named %r. Registered sections: %s" % (nm, ", ".join(self._sections) or "(none)"))
                body, bars = self._sections[nm]
            elif isinstance(item, (tuple, list)) and len(item) == 2 and isinstance(item[0], str) and item[0] in self._sections:
                nm, bars = item
                body = self._sections[nm][0]
            elif isinstance(item, (tuple, list)) and len(item) == 2:
                body, bars = item
                nm = getattr(body, "__name__", "section%d" % number)
            elif isinstance(item, (tuple, list)) and len(item) == 3:
                nm, body, bars = item
            else:
                raise ValueError("arrange item %r must be a section name, (name, bars), (function, bars) or (name, function, bars)" % (item,))
            for _ in range(times):
                idx = counts.get(nm, 0)
                counts[nm] = idx + 1
                self._origin = self._cursor0 = pos
                self._section_end = pos + int(bars) * self.steps_per_bar
                for t in self.tracks:
                    t.cursor = pos
                if self._kit is not None:
                    self._kit.cursor = pos
                sec = Section(self, nm, int(bars), pos, idx, len(self.structure))
                before = [(t, list(t.notes)) for t in self.tracks]
                try:
                    if callable(body):
                        body(sec)
                    elif isinstance(body, dict):
                        for tk, p in body.items():
                            self.track(tk).place(p, at=0)
                    elif body is not None:
                        raise ValueError("section %r body must be a function, a dict {track: pattern} or None" % (nm,))
                finally:
                    self._origin = saved_origin
                    self._section_end = None
                end = pos + int(bars) * self.steps_per_bar
                for t, old in before:
                    seen = set(id(n) for n in old)
                    over = [n for n in t.notes if id(n) not in seen and n.step >= end]
                    if over:
                        self._warn("section '%s' (%d bar%s, at bar %d) wrote %d note(s) on track '%s' that start after its end "
                                   "(up to bar %d); they overlap what follows" % (
                                       nm, int(bars), "" if int(bars) == 1 else "s", pos // self.steps_per_bar, len(over), t.name,
                                       max(n.step for n in over) // self.steps_per_bar))
                del before
                self.structure.append((nm, pos // self.steps_per_bar, int(bars)))
                pos += int(bars) * self.steps_per_bar
        self._cursor0 = pos
        for t in self.tracks:
            t.cursor = pos
        if self._kit is not None:
            self._kit.cursor = pos
        self._min_length = max(self._min_length, pos)
        return list(self.structure)

    # ---- effects / automation
    def _echo_off_for_fx(self):
        """fx reverb / delay and the console's legacy echo smear each other: the echo is switched off."""
        if self.echo:
            self.echo = False
            self._echo_auto_off = True

    def _span_end(self):
        """Absolute end step of the current section (inside arrange) or of the song."""
        return self._section_end if self._section_end is not None else self.length_steps

    def automate(self, param, points, curve=None, replace=False):
        """Automate a song parameter: song.automate("master.volume", [(0, 1), (song.bar(8), 0.6)]).
        param: master.volume (0..2, before compressor / limiter), fx.reverb.level, fx.delay.level,
        fx.chorus.level (0..2) or fx.delay.feedback (0..0.95) - also accepted as master_volume,
        reverb_level, delay_feedback ...  points / curve / replace: exactly as track.automate()."""
        name = _synth.song_param(param)
        lo, hi = _synth.SONG_AUTOMATION[name]
        pts, curve = _auto_points(self, points, name, lo, hi), _synth.check_curve(curve)
        if self.automation is None:
            self.automation = []
        _synth.set_points(self.automation, name, pts, curve, replace)
        return self

    def sweep(self, param, start, end, at=0, to=None, length=None, curve=None, then=None):
        """Ramp a song parameter (see track.sweep): song.sweep("fx.delay.feedback", 0.3, 0.8, at=song.bar(7), length="1bar")."""
        name = _synth.song_param(param)
        a, b = _auto_span(self, at, to, length)
        pts = [(a, start), (b, end)] + ([] if then is None else [(b, then)])
        lo, hi = _synth.SONG_AUTOMATION[name]
        pts, curve = _auto_points(self, pts, name, lo, hi, absolute=True), _synth.check_curve(curve)
        if self.automation is None:
            self.automation = []
        _synth.set_points(self.automation, name, pts, curve)
        return self

    def fade_in(self, length="1bar", at=0, level=1.0, curve=None):
        """Fade the whole mix in (master.volume automation) over `length` starting at step `at`."""
        return self.sweep("master.volume", 0, level, at=at, length=length, curve=curve)

    def fade_out(self, length="1bar", at=None, level=1.0, curve=None):
        """Fade the whole mix out (master.volume automation) over `length`; default: the last `length` of
        the song (call it after the notes are written), or of the current section."""
        ln = self._len(length, "fade length")
        if at is None:
            at = max(0, self._span_end() - self._origin - ln)
        return self.sweep("master.volume", level, 0, at=at, length=ln, curve=curve)

    def lane(self, param):
        """The points of a song automation parameter as [(step, value)] ([] when not automated)."""
        lane = _synth.find_lane(self.automation or [], _synth.song_param(param))
        return [] if lane is None else _synth.lane_points(lane)

    # ---- serialisation
    def to_dict(self):
        """The project JSON object (the .chiptune.json layout the studio reads).  Two optional keys are
        only read back by this library (the studio ignores and drops them): "beatsPerBar" (written when it
        is not 4) and "key" (written when the song has one)."""
        d = {"name": self.name, "consoleId": self.console.id, "bpm": _num(float(self.bpm)),
             "stepsPerBeat": self.steps_per_beat, "lengthSteps": int(self.length_steps),
             "loop": self.loop, "echoEnabled": bool(self.echo)}
        if self.beats_per_bar != 4:
            d["beatsPerBar"] = int(self.beats_per_bar)
        if self.key is not None:
            d["key"] = self.key.name
        if self.script:
            d["script"] = self.script
        d["channels"] = [t._to_dict() for t in self.tracks]
        d["instruments"] = [copy.deepcopy(i.data) for i in self._instruments]
        if self.effects.data is not None:
            d["fx"] = copy.deepcopy(self.effects.data)
        if self.automation is not None:
            d["automation"] = copy.deepcopy(self.automation)
        for k, v in self._extra.items():                    # unknown fields of a loaded project
            d.setdefault(k, copy.deepcopy(v))
        return d

    def to_json(self, indent=2):
        return json.dumps(self.to_dict(), indent=indent, ensure_ascii=False)

    def save(self, path):
        """Write the project file directly (works with or without the studio).  Returns the absolute path."""
        path = os.path.abspath(os.fspath(path))
        folder = os.path.dirname(path)
        if folder:
            os.makedirs(folder, exist_ok=True)
        tmp = path + ".tmp"
        with open(tmp, "w", encoding="utf-8", newline="\n") as f:
            f.write(self.to_json())
        os.replace(tmp, path)
        return path

    @classmethod
    def from_dict(cls, data, beats_per_bar=None, key=None):
        """Song from a project JSON object (keys are matched case-insensitively like the studio does).

        The loaded song keeps its exact length until notes are written past its end (then it grows to
        whole bars).  beats_per_bar / key: the meter and key of the song - default: the project's
        "beatsPerBar" / "key" when it has them (files written by song.save()), else 4 and no key.  Projects
        that went through the studio do not carry them, so pass them (or assign song.beats_per_bar /
        song.key) before using bar(), "1bar" lengths, '|' or roman numerals on a song that is not in 4/4."""
        if not isinstance(data, dict):
            raise ValueError("a project must be a JSON object, got %s" % type(data).__name__)
        d = _lower_keys(data)
        con = d.get("consoleid", "nes")
        if beats_per_bar is None:
            try:
                beats_per_bar = max(1, min(32, int(d.get("beatsperbar") or 4)))
            except (TypeError, ValueError):
                beats_per_bar = 4
        if key is None and d.get("key"):
            try:
                key = Scale(str(d["key"]))
            except (ValueError, KeyError):
                key = None
        known = ("name", "consoleid", "bpm", "stepsperbeat", "lengthsteps", "loop", "echoenabled", "script", "channels",
                 "instruments", "fx", "automation", "beatsperbar", "key")
        s = cls(con, name=d.get("name", "Untitled"), bpm=float(d.get("bpm", 150)), steps_per_beat=int(d.get("stepsperbeat", 4)),
                beats_per_bar=beats_per_bar, loop=bool(d.get("loop", True)), echo=bool(d.get("echoenabled", True)), key=key,
                _data={"channels": [_canon_channel(c) for c in d.get("channels", [])],
                       "instruments": [_canon_instrument(i) for i in d.get("instruments", [])],
                       "fx": copy.deepcopy(_synth.canon_fx(d.get("fx"))),
                       "automation": copy.deepcopy(_synth.canon_lanes(d.get("automation"))),
                       "_extra": {k: copy.deepcopy(v) for k, v in data.items() if str(k).lower() not in known}})
        s._min_length = int(d.get("lengthsteps", 64))
        s._explicit_length = True
        s.script = d.get("script")
        return s

    @classmethod
    def from_json(cls, text, beats_per_bar=None, key=None):
        return cls.from_dict(json.loads(text), beats_per_bar, key)

    @classmethod
    def from_file(cls, path, beats_per_bar=None, key=None):
        """Load a .chiptune.json project (beats_per_bar / key: see from_dict)."""
        with open(path, "r", encoding="utf-8-sig") as f:
            return cls.from_dict(json.load(f), beats_per_bar, key)

    def copy(self):
        """An independent copy of the song."""
        s = Song.from_dict(self.to_dict(), self.beats_per_bar)
        s.key, s.mono, s.auto_extend, s._min_length = self.key, self.mono, self.auto_extend, self._min_length
        s.structure = list(self.structure)
        s._echo_auto_off = self._echo_auto_off
        return s

    # ---- validation / inspection
    def check(self):
        """List of warnings (empty = all good): pitches outside a channel's range, more simultaneous notes
        than a channel has voices, notes past the end or before step 0, unknown instruments, instruments made
        for another channel kind, fm patches that cannot sound, section content past the section's bars,
        empty song, misplaced bar lines."""
        from .analysis import check_song
        return check_song(self)

    def summary(self):
        """Multi-line text overview: length, key guess, sections, per-track stats, chords per bar, warnings."""
        from .analysis import song_summary
        return song_summary(self)

    def harmony(self, per="bar", tracks=None):
        """What chord sounds in every bar (per="bar"), beat (per="beat") or N steps (per=N), detected from
        the notes of all pitched tracks: [(step, "Am7" or None), ...]."""
        from .analysis import song_harmony
        return song_harmony(self, per, tracks)

    def detect_key(self):
        """Key guess from the notes: (name, confidence 0..1), e.g. ("A minor", 0.86)."""
        from .analysis import song_key
        return song_key(self)

    def ascii(self, bars=None, start_bar=0):
        """ASCII piano rolls of every track that has notes."""
        return "\n\n".join(t.ascii(bars, start_bar) for t in self.tracks if t.notes)

    # ---- studio bridge
    def load(self):
        """Open this song in the studio when the script ends (no-op with a note outside the studio)."""
        from . import studio
        studio.load(self)
        return self

    def export(self, path, bitrate_kbps=192, loops=1, tail_seconds=1.5, format=None):
        """Ask the studio to render this song to a .wav or .mp3 file after the script ends.  A path ending
        in .mid writes a Standard MIDI File of the notes instead (General MIDI programs are guessed from the
        instrument names, drums go to MIDI channel 10; sounds, effects and automation are not in a MIDI file)."""
        from . import studio
        studio.export(path, song=self, bitrate_kbps=bitrate_kbps, loops=loops, tail_seconds=tail_seconds, format=format)
        return self

    def save_project(self, path):
        """Ask the studio to save this song as a .chiptune.json project (relative paths: the workspace)."""
        from . import studio
        studio.save_project(path, song=self)
        return self

    def play(self):
        """Load the song and start playback in the studio."""
        from . import studio
        studio.load(self)
        studio.play()
        return self

    def analyze(self):
        """Load the song and ask the studio for a mix analysis of it: the run_python result then carries
        an `analysis` object (loudness in LUFS, peak, clipping, limiter / compressor gain reduction, an
        8-band spectrum, per-track levels, engine warnings).  No-op with a note outside the studio."""
        from . import studio
        studio.load(self)
        studio.analyze()
        return self

    @classmethod
    def from_mml(cls, text, console=None, name=None, bpm=None, steps_per_beat=None):
        """Create a Song from Music Macro Language (MML) text."""
        from . import mml as _mml
        return _mml.parse_song(text, cls, console=console, name=name, bpm=bpm, steps_per_beat=steps_per_beat)

    def to_mml(self, channel=None):
        """Export this song (or one 0-based channel index) as clean, lossless MML text."""
        from . import mml as _mml
        return _mml.export_song(self, channel=channel)


def _lower_keys(d):
    return {str(k).lower(): v for k, v in d.items()}


_INST_CANON = {k.lower(): k for k in list(_CAMEL_TO_SNAKE) + ["id"]}
MAX_TRACKS = 32          # most tracks of a studio song (the console starts with 12)
MAX_POLYPHONY = 32       # most voices of one studio track
_CHANNEL_KNOWN = ("name", "instrument", "volume", "pan", "muted", "role", "polyphony", "reverbsend", "delaysend", "chorussend", "duck", "eq",
                  "automation", "notes")
_OP_CANON = {k.lower(): k for k in _FM_OP_DEFAULTS}


def _canon_instrument(i):
    out = {}
    for k, v in i.items():
        if v is None:
            continue
        ck = _INST_CANON.get(str(k).lower(), k)
        if ck == "fm" and isinstance(v, dict):
            fm = _lower_keys(v)
            v = {"algorithm": int(fm.get("algorithm", 0)), "feedback": int(fm.get("feedback", 0)),
                 "operators": [{_OP_CANON.get(str(ok).lower(), ok): ov for ok, ov in op.items()} for op in fm.get("operators", [])]}
            if fm.get("noise"):
                v["noise"] = True
        elif ck == "filter":
            v = _synth.FILTER.canon(v)
        elif ck == "distortion":
            v = _synth.DISTORTION.canon(v)
        elif ck == "unison":
            v = _synth.UNISON.canon(v)
        elif ck == "dx":
            v = _synth.canon_dx(v)
        elif ck == "analog":
            v = _synth.canon_analog(v)
        elif ck == "drum":
            v = _synth.DRUM.canon(v)
        elif ck == "sample":
            v = _samples.canon_sample(v)
        out[ck] = copy.deepcopy(v)
    out.setdefault("id", 0)
    out.setdefault("name", "")
    return out


def _canon_channel(c):
    raw = c
    c = _lower_keys(c)
    out = {k: c[k] for k in ("name", "instrument", "volume", "pan", "muted") if k in c}
    for k in ("role", "polyphony"):
        if c.get(k) is not None:
            out[k] = c[k]
    for low, camel in (("reverbsend", "reverbSend"), ("delaysend", "delaySend"), ("chorussend", "chorusSend")):
        if c.get(low):
            out[camel] = c[low]
    if c.get("duck") is not None:
        out["duck"] = copy.deepcopy(_synth.DUCK.canon(c["duck"]))
    if c.get("eq") is not None:
        out["eq"] = copy.deepcopy(_synth.EQ.canon(c["eq"]))
    if c.get("automation") is not None:
        out["automation"] = copy.deepcopy(_synth.canon_lanes(c["automation"]))
    out["_extra"] = {k: copy.deepcopy(v) for k, v in raw.items() if str(k).lower() not in _CHANNEL_KNOWN}
    out["notes"] = [_lower_keys(n) for n in c.get("notes", [])]
    for n in out["notes"]:
        for k in ("instrument", "velocity", "pan"):
            if n.get(k) is None:
                n.pop(k, None)
    return out
