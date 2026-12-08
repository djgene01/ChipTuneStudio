"""Synth features of the studio console and the mixer: instrument filter / unison / DX7-style FM patches,
song effects (reverb, delay, chorus, compressor, limiter) and automation lanes.

Everything here converts friendly snake_case arguments into the project-JSON blocks the studio reads
(camelCase) and validates them: a wrong name or an out-of-range value raises a ValueError that lists
what is valid.
"""

import copy
import difflib
import math
import re

__all__ = ["FILTER_TYPES", "FILTER_FIELDS", "UNISON_FIELDS", "DX_FIELDS", "DX_OPERATOR_FIELDS", "DX_CARRIERS",
           "DX_ALGORITHMS", "DX_ENVELOPES", "DX_LFO_WAVES", "TRACK_AUTOMATION", "SONG_AUTOMATION", "AUTOMATION_CURVES",
           "FX_PRESETS", "INSTRUMENT_FAMILIES", "Effects", "dx_patch", "dx_op", "dx_carriers",
           "ANALOG_WAVES", "ANALOG_FIELDS", "ANALOG_OSC_FIELDS", "PITCH_ENV_TARGETS", "DRUM_TYPES", "DRUM_STYLES",
           "DRUM_FIELDS", "DRUM_NOTES", "analog_osc"]


def _num(v):
    """Whole floats become ints so the JSON matches what the studio writes."""
    if isinstance(v, float) and v.is_integer():
        return int(v)
    return v


def _is_number(v):
    return isinstance(v, (int, float)) and not isinstance(v, bool)


def _real(what, v, lo, hi, hint=""):
    if not _is_number(v) or not math.isfinite(v):
        raise ValueError("%s must be a number %s..%s, got %r%s" % (what, _fmt(lo), _fmt(hi), v, hint))
    if not lo <= v <= hi:
        raise ValueError("%s must be %s..%s, got %r%s" % (what, _fmt(lo), _fmt(hi), v, hint))
    return _num(float(v))


def _whole(what, v, lo, hi, hint=""):
    if not _is_number(v) or not math.isfinite(v) or abs(v - round(v)) > 1e-9:
        raise ValueError("%s must be a whole number %d..%d, got %r%s" % (what, lo, hi, v, hint))
    v = int(round(v))
    if not lo <= v <= hi:
        raise ValueError("%s must be %d..%d, got %r%s" % (what, lo, hi, v, hint))
    return v


def _fmt(x):
    return "%g" % x


def _unknown(what, name, valid):
    close = difflib.get_close_matches(str(name), list(valid), 2)
    return ValueError("unknown %s %r%s. Valid: %s" % (
        what, name, " (did you mean %s?)" % " or ".join(close) if close else "", ", ".join(valid)))


class _Block:
    """Description of one JSON settings block: snake_case names -> camelCase, defaults, value checks."""

    def __init__(self, what, fields, defaults, ranges, aliases=None, ints=(), bools=(), choices=None):
        self.what, self.fields, self.defaults, self.ranges = what, fields, defaults, ranges
        self.aliases, self.ints, self.bools, self.choices = aliases or {}, set(ints), set(bools), choices or {}
        self._lower = {c.lower(): c for c in defaults}
        self._back = {c: k for k, c in fields.items()}

    def camel(self, key):
        key = self.aliases.get(key, key)
        if key in self.fields:
            return self.fields[key]
        return self._lower.get(str(key).lower())

    def value(self, camel, v):
        what = "%s %s" % (self.what, self._back.get(camel, camel))
        if camel in self.bools:
            if not isinstance(v, (bool, int)):
                raise ValueError("%s must be True or False, got %r" % (what, v))
            return bool(v)
        if camel in self.choices:
            valid = self.choices[camel]
            s = str(v).lower()
            if s not in valid:
                raise _unknown(what, v, valid)
            return s
        lo, hi = self.ranges[camel]
        return _whole(what, v, lo, hi) if camel in self.ints else _real(what, v, lo, hi)

    def convert(self, value, base=None):
        """dict of snake_case (or camelCase) fields -> full JSON block.  Fields that are not given keep the
        value of `base` (the current block) or the engine default."""
        if value is None:
            return None
        if not isinstance(value, dict):
            raise ValueError("%s must be a dict with any of: %s" % (self.what, ", ".join(self.fields)))
        out = dict(self.defaults)
        if isinstance(base, dict):
            out.update(copy.deepcopy(base))
        for k, v in value.items():
            camel = self.camel(k)
            if camel is None:
                raise _unknown("%s field" % self.what, k, list(self.fields))
            if v is None:
                continue
            out[camel] = self.value(camel, v)
        return out

    def canon(self, d):
        """Loaded JSON block: known keys get their canonical spelling, everything else is kept as it is."""
        if not isinstance(d, dict):
            return d
        return {self._lower.get(str(k).lower(), k): v for k, v in d.items()}


# ---------------------------------------------------------------------------------------------- filter / unison
FILTER_TYPES = ("lowpass", "lowpass24", "ladder", "highpass", "bandpass", "notch")
FILTER_FIELDS = {"type": "type", "cutoff_hz": "cutoffHz", "resonance": "resonance", "env_amount": "envAmount",
                 "attack_ms": "attackMs", "decay_ms": "decayMs", "sustain": "sustain", "release_ms": "releaseMs",
                 "key_track": "keyTrack", "lfo_rate_hz": "lfoRateHz", "lfo_depth": "lfoDepth", "drive": "drive",
                 "velocity_amount": "velocityAmount"}
FILTER = _Block(
    "filter", FILTER_FIELDS,
    {"type": "lowpass", "cutoffHz": 2000, "resonance": 0.2, "envAmount": 0, "attackMs": 0, "decayMs": 300, "sustain": 0,
     "releaseMs": 200, "keyTrack": 0, "lfoRateHz": 0, "lfoDepth": 0, "drive": 0, "velocityAmount": 0},
    {"cutoffHz": (16, 19800), "resonance": (0, 1), "envAmount": (-96, 96), "attackMs": (0, 60000), "decayMs": (0, 60000),
     "sustain": (0, 1), "releaseMs": (0, 60000), "keyTrack": (0, 1), "lfoRateHz": (0, 50), "lfoDepth": (0, 48),
     "drive": (0, 1), "velocityAmount": (-96, 96)},
    aliases={"cutoff": "cutoff_hz", "env": "env_amount", "attack": "attack_ms", "decay": "decay_ms", "release": "release_ms",
             "lfo_rate": "lfo_rate_hz", "velocity": "velocity_amount", "keytrack": "key_track", "res": "resonance",
             "kind": "type"},
    ints=("attackMs", "decayMs", "releaseMs"), choices={"type": FILTER_TYPES})

UNISON_FIELDS = {"voices": "voices", "detune_cents": "detuneCents", "spread": "spread"}
UNISON = _Block("unison", UNISON_FIELDS, {"voices": 1, "detuneCents": 12, "spread": 0.5},
                {"voices": (1, 7), "detuneCents": (0, 100), "spread": (0, 1)},
                aliases={"detune": "detune_cents"}, ints=("voices",))


def convert_filter(value, base=None):
    if value is True:
        value = {}
    if _is_number(value):
        value = {"cutoff_hz": value}
    if isinstance(value, str):
        value = {"type": value}
    return FILTER.convert(value, base)


def convert_unison(value, base=None):
    if _is_number(value):
        value = {"voices": value}
    return UNISON.convert(value, base)


# ---------------------------------------------------------------------------------------------- distortion / envelope
DISTORTION_TYPES = ("soft", "hard", "cubic", "diode", "asym", "tube", "fold", "sinefold", "shape")
DISTORTION_FIELDS = {"type": "type", "amount": "amount", "mix": "mix", "crush_bits": "crushBits", "downsample": "downsample"}
DISTORTION = _Block(
    "distortion", DISTORTION_FIELDS,
    {"type": "soft", "amount": 0.5, "mix": 1, "crushBits": 0, "downsample": 1},
    {"amount": (0, 1), "mix": (0, 1), "crushBits": (0, 16), "downsample": (1, 64)},
    aliases={"drive": "amount", "bits": "crush_bits", "crush": "crush_bits", "kind": "type"},
    ints=("crushBits", "downsample"), choices={"type": DISTORTION_TYPES})

ENVELOPE_CURVES = ("linear", "exponential")


def convert_distortion(value, base=None):
    """dict, a type name ("fold"), a drive amount (0.6) or True (soft, 0.5)."""
    if value is True:
        value = {}
    if _is_number(value):
        value = {"amount": value}
    if isinstance(value, str):
        value = {"type": value}
    return DISTORTION.convert(value, base)


def convert_envelope_curve(value):
    s = str(value).lower()
    if s == "exp":
        s = "exponential"
    if s not in ENVELOPE_CURVES:
        raise _unknown("envelope_curve", value, ENVELOPE_CURVES)
    return s


# ---------------------------------------------------------------------------------------------- DX7-style FM
DX_FIELDS = {"algorithm": "algorithm", "feedback": "feedback", "osc_key_sync": "oscKeySync", "transpose": "transpose",
             "pitch_rates": "pitchRates", "pitch_levels": "pitchLevels", "lfo_speed": "lfoSpeed", "lfo_delay": "lfoDelay",
             "lfo_pmd": "lfoPmd", "lfo_amd": "lfoAmd", "lfo_sync": "lfoSync", "lfo_wave": "lfoWave",
             "pitch_mod_sens": "pitchModSens", "operators": "operators"}
DX_OPERATOR_FIELDS = {"rates": "rates", "levels": "levels", "output_level": "outputLevel", "mode": "mode", "coarse": "coarse",
                      "fine": "fine", "detune": "detune", "velocity_sens": "velocitySens", "rate_scaling": "rateScaling",
                      "amp_mod_sens": "ampModSens", "break_point": "breakPoint", "left_depth": "leftDepth",
                      "right_depth": "rightDepth", "left_curve": "leftCurve", "right_curve": "rightCurve"}
DX_LFO_WAVES = ("triangle", "saw_down", "saw_up", "square", "sine", "sample_hold")
_DX_DEFAULTS = {"algorithm": 1, "feedback": 0, "oscKeySync": True, "transpose": 24, "pitchRates": [99, 99, 99, 99],
                "pitchLevels": [50, 50, 50, 50], "lfoSpeed": 35, "lfoDelay": 0, "lfoPmd": 0, "lfoAmd": 0, "lfoSync": True,
                "lfoWave": 0, "pitchModSens": 3, "operators": []}
_DX_RANGES = {"algorithm": (1, 32), "feedback": (0, 7), "transpose": (0, 48), "lfoSpeed": (0, 99), "lfoDelay": (0, 99),
              "lfoPmd": (0, 99), "lfoAmd": (0, 99), "lfoWave": (0, 5), "pitchModSens": (0, 7)}
_DX_OP_DEFAULTS = {"rates": [99, 99, 99, 99], "levels": [99, 99, 99, 0], "outputLevel": 0, "mode": 0, "coarse": 1, "fine": 0,
                   "detune": 0, "velocitySens": 0, "rateScaling": 0, "ampModSens": 0, "breakPoint": 39, "leftDepth": 0,
                   "rightDepth": 0, "leftCurve": 0, "rightCurve": 0}
_DX_OP_RANGES = {"outputLevel": (0, 99), "mode": (0, 1), "coarse": (0, 31), "fine": (0, 99), "detune": (-7, 7),
                 "velocitySens": (0, 7), "rateScaling": (0, 7), "ampModSens": (0, 3), "breakPoint": (0, 99),
                 "leftDepth": (0, 99), "rightDepth": (0, 99), "leftCurve": (0, 3), "rightCurve": (0, 3)}
_DX_OP_ALIASES = {"level": "output_level", "velocity": "velocity_sens", "amp_mod": "amp_mod_sens"}
_DX_OP_SHORTHAND = ("ratio", "fixed_hz", "env", "attack", "decay", "sustain", "release")
_DX_LOWER = {k.lower(): k for k in _DX_DEFAULTS}
_DX_OP_LOWER = {k.lower(): k for k in _DX_OP_DEFAULTS}

# carriers (operators that are heard, 1-based) of the 32 DX7 algorithms; the others only modulate
DX_CARRIERS = {
    1: (1, 3), 2: (1, 3), 3: (1, 4), 4: (1, 4), 5: (1, 3, 5), 6: (1, 3, 5), 7: (1, 3), 8: (1, 3), 9: (1, 3), 10: (1, 4),
    11: (1, 4), 12: (1, 3), 13: (1, 3), 14: (1, 3), 15: (1, 3), 16: (1,), 17: (1,), 18: (1,), 19: (1, 4, 5),
    20: (1, 2, 4), 21: (1, 2, 4, 5), 22: (1, 3, 4, 5), 23: (1, 2, 4, 5), 24: (1, 2, 3, 4, 5), 25: (1, 2, 3, 4, 5),
    26: (1, 2, 4), 27: (1, 2, 4), 28: (1, 3, 6), 29: (1, 2, 3, 5), 30: (1, 2, 3, 6), 31: (1, 2, 3, 4, 5),
    32: (1, 2, 3, 4, 5, 6)}
# routing of each algorithm: "carriers ...; modulator>target ...; feedback operator" (index 0 = algorithm 1)
DX_ALGORITHMS = (
    "carriers 1 3; 2>1 6>5 5>4 4>3; feedback 6", "carriers 1 3; 2>1 6>5 5>4 4>3; feedback 2",
    "carriers 1 4; 3>2 2>1 6>5 5>4; feedback 6", "carriers 1 4; 3>2 2>1 6>5 5>4; feedback 4>6",
    "carriers 1 3 5; 2>1 4>3 6>5; feedback 6", "carriers 1 3 5; 2>1 4>3 6>5; feedback 5>6",
    "carriers 1 3; 2>1 4>3 5>3 6>5; feedback 6", "carriers 1 3; 2>1 4>3 5>3 6>5; feedback 4",
    "carriers 1 3; 2>1 4>3 5>3 6>5; feedback 2", "carriers 1 4; 3>2 2>1 5>4 6>4; feedback 3",
    "carriers 1 4; 3>2 2>1 5>4 6>4; feedback 6", "carriers 1 3; 2>1 4>3 5>3 6>3; feedback 2",
    "carriers 1 3; 2>1 4>3 5>3 6>3; feedback 6", "carriers 1 3; 2>1 4>3 5>4 6>4; feedback 6",
    "carriers 1 3; 2>1 4>3 5>4 6>4; feedback 2", "carriers 1; 2>1 3>1 5>1 4>3 6>5; feedback 6",
    "carriers 1; 2>1 3>1 5>1 4>3 6>5; feedback 2", "carriers 1; 2>1 3>1 4>1 5>4 6>5; feedback 3",
    "carriers 1 4 5; 3>2 2>1 6>4 6>5; feedback 6", "carriers 1 2 4; 3>1 3>2 5>4 6>4; feedback 3",
    "carriers 1 2 4 5; 3>1 3>2 6>4 6>5; feedback 3", "carriers 1 3 4 5; 2>1 6>3 6>4 6>5; feedback 6",
    "carriers 1 2 4 5; 3>2 6>4 6>5; feedback 6", "carriers 1 2 3 4 5; 6>3 6>4 6>5; feedback 6",
    "carriers 1 2 3 4 5; 6>4 6>5; feedback 6", "carriers 1 2 4; 3>2 5>4 6>4; feedback 6",
    "carriers 1 2 4; 3>2 5>4 6>4; feedback 3", "carriers 1 3 6; 2>1 5>4 4>3; feedback 5",
    "carriers 1 2 3 5; 4>3 6>5; feedback 6", "carriers 1 2 3 6; 5>4 4>3; feedback 5",
    "carriers 1 2 3 4 5; 6>5; feedback 6", "carriers 1 2 3 4 5 6; feedback 6")
# envelope shorthands for dx_op(env=...): (rates R1..R4, levels L1..L4), 99 = fastest / loudest
DX_ENVELOPES = {
    "organ": ([99, 99, 99, 80], [99, 99, 99, 0]),       # instant on, full sustain, quick off
    "piano": ([96, 40, 25, 60], [99, 85, 0, 0]),        # struck, slowly dying away while held
    "pluck": ([99, 60, 40, 65], [99, 60, 0, 0]),        # short plucked decay
    "bell": ([99, 45, 25, 40], [99, 80, 0, 0]),         # long ring, long release
    "perc": ([99, 75, 60, 75], [99, 0, 0, 0]),          # very short hit (mallets, modulator "click")
    "pad": ([45, 50, 30, 40], [99, 95, 90, 0]),         # slow attack, sustained, slow release
    "strings": ([55, 50, 35, 45], [99, 96, 92, 0]),
    "brass": ([70, 60, 40, 60], [99, 90, 85, 0]),
}
_MOD_LEVEL = 65     # default output level of a listed modulator (carriers: 99)


def dx_carriers(algorithm):
    """The operators (1..6) that are heard in a DX algorithm (1..32); the others modulate them."""
    return DX_CARRIERS[_whole("dx algorithm", algorithm, 1, 32, " (the 32 DX7 algorithms, see chiptune.DX_ALGORITHMS)")]


def _four(what, v):
    try:
        vals = list(v)
    except TypeError:
        vals = None
    if vals is None or len(vals) != 4:
        raise ValueError("%s must be 4 numbers 0..99, got %r" % (what, v))
    return [_whole(what, x, 0, 99) for x in vals]


def _ratio_fields(ratio, what):
    """Frequency ratio -> (coarse, fine).  Ratio = coarse * (1 + fine/100), coarse 0 = 0.5."""
    if not _is_number(ratio) or ratio <= 0:
        raise ValueError("%s ratio must be a positive number (0.5, 1, 2, 3.5, 14 ...), got %r" % (what, ratio))
    best = None
    for coarse in range(0, 32):
        base = 0.5 if coarse == 0 else float(coarse)
        fine = int(round((ratio / base - 1) * 100))
        if 0 <= fine <= 99:
            cand = (round(abs(base * (1 + fine / 100.0) - ratio), 9), fine, coarse)     # exact first, then the plainest
            if best is None or cand < best:
                best = cand
    if best is not None:
        best = (best[0], best[2], best[1])
    if best is None or best[0] > 0.02 * ratio:
        raise ValueError("%s ratio %r cannot be reached: ratios run from 0.5 to about 61.7 (coarse 0..31 x fine 1.00..1.99)" % (what, ratio))
    return best[1], best[2]


def _fixed_fields(hz, what):
    if not _is_number(hz) or not 1 <= hz <= 9772:
        raise ValueError("%s fixed_hz must be 1..9772 Hz, got %r" % (what, hz))
    coarse = min(3, int(math.floor(math.log10(hz))))
    fine = int(round((math.log10(hz) - coarse) * 100))
    if fine > 99:
        coarse, fine = min(3, coarse + 1), 0 if coarse < 3 else 99
    return coarse, fine


def _envelope(spec, what):
    if isinstance(spec, str):
        if spec.lower() not in DX_ENVELOPES:
            raise _unknown("%s env" % what, spec, list(DX_ENVELOPES))
        r, lv = DX_ENVELOPES[spec.lower()]
        return list(r), list(lv)
    try:
        a, d, s, r = spec
    except (TypeError, ValueError):
        raise ValueError("%s env must be a name (%s) or (attack, decay, sustain, release) - rates 0..99 (99 = fastest) "
                         "and a sustain level 0..99, got %r" % (what, ", ".join(DX_ENVELOPES), spec)) from None
    return _adsr(a, d, s, r, what)


def _adsr(a, d, s, r, what):
    a, d, r = [_whole("%s %s rate" % (what, n), x, 0, 99, " (99 = fastest)") for n, x in (("attack", a), ("decay", d), ("release", r))]
    s = _whole("%s sustain level" % what, s, 0, 99)
    return [a, d, d, r], [99, s, s, 0]


def dx_op(ratio=None, level=None, env=None, attack=None, decay=None, sustain=None, release=None, fixed_hz=None,
          detune=None, velocity=None, **fields):
    """One DX operator as a dict for dx_patch(operators=[...]) / song.dx(...).

    ratio: frequency ratio to the note (1 = the note, 2 = an octave up, 14 = bell partial ...);
    fixed_hz: a fixed frequency instead.  level: output level 0..99 (carrier: loudness, modulator:
    brightness; default 99 for carriers, 65 for modulators).  env: an envelope name from DX_ENVELOPES
    ("piano", "pluck", "bell", "organ", "pad", "strings", "brass", "perc") or (attack, decay, sustain,
    release) with DX rates 0..99 (99 = fastest) and a sustain level 0..99; attack / decay / sustain /
    release change single values.  detune -7..7, velocity (sensitivity 0..7).  Other fields: the
    snake_case names in DX_OPERATOR_FIELDS (rates=[4], levels=[4], rate_scaling, amp_mod_sens, ...)."""
    d = dict(fields)
    for k, v in (("ratio", ratio), ("level", level), ("env", env), ("attack", attack), ("decay", decay), ("sustain", sustain),
                 ("release", release), ("fixed_hz", fixed_hz), ("detune", detune), ("velocity", velocity)):
        if v is not None:
            d[k] = v
    _convert_dx_op(d, 1, None)          # validate now so the error points at this call
    return d


def _convert_dx_op(op, number, carrier):
    """Operator dict (snake_case, camelCase or shorthand) -> JSON operator.  carrier: True / False (for
    the default level) or None (validation only)."""
    what = "dx operator %d" % number
    if not isinstance(op, dict):
        raise ValueError("%s must be a dict (see chiptune.dx_op), got %r" % (what, op))
    out = copy.deepcopy(_DX_OP_DEFAULTS)
    has_level = False
    short = {}
    for k, v in op.items():
        if v is None:
            continue
        if k in _DX_OP_SHORTHAND:
            short[k] = v
            continue
        key = _DX_OP_ALIASES.get(k, k)
        camel = DX_OPERATOR_FIELDS.get(key) or _DX_OP_LOWER.get(str(key).lower())
        if camel is None:
            raise _unknown("%s field" % what, k, list(DX_OPERATOR_FIELDS) + list(_DX_OP_SHORTHAND) + ["level", "velocity"])
        if camel in ("rates", "levels"):
            out[camel] = _four("%s %s" % (what, _snake(camel)), v)
        else:
            lo, hi = _DX_OP_RANGES[camel]
            out[camel] = _whole("%s %s" % (what, _snake(camel)), v, lo, hi)
            has_level = has_level or camel == "outputLevel"
    if "ratio" in short and "fixed_hz" in short:
        raise ValueError("%s: give ratio or fixed_hz, not both" % what)
    if "ratio" in short:
        out["mode"] = 0
        out["coarse"], out["fine"] = _ratio_fields(short["ratio"], what)
    if "fixed_hz" in short:
        out["mode"] = 1
        out["coarse"], out["fine"] = _fixed_fields(short["fixed_hz"], what)
    if "env" in short:
        out["rates"], out["levels"] = _envelope(short["env"], what)
    for i, name in ((0, "attack"), (1, "decay"), (3, "release")):
        if name in short:
            rate = _whole("%s %s rate" % (what, name), short[name], 0, 99, " (99 = fastest)")
            out["rates"][i] = rate
            if name == "decay":
                out["rates"][2] = rate
    if "sustain" in short:
        s = _whole("%s sustain level" % what, short["sustain"], 0, 99)
        out["levels"][1] = out["levels"][2] = s
    if not has_level and carrier is not None:
        out["outputLevel"] = 99 if carrier else _MOD_LEVEL
    return out


def convert_dx(value, base=None):
    """dx dict (snake_case / shorthand operators) -> project JSON patch with exactly 6 operators.  base =
    the instrument's current patch: fields that are not given keep their value; operators= replaces
    all operators (missing ones are silent)."""
    if value is None:
        return None
    if not isinstance(value, dict):
        raise ValueError("dx must be a dict: dict(algorithm=1..32, feedback=0..7, operators=[up to 6 x dx_op(...)], ...) "
                         "- see chiptune.dx_patch")
    out = copy.deepcopy(_DX_DEFAULTS)
    if isinstance(base, dict):
        out.update(copy.deepcopy(base))
    ops = None
    for k, v in value.items():
        camel = DX_FIELDS.get(k) or _DX_LOWER.get(str(k).lower())
        if camel is None:
            raise _unknown("dx field", k, list(DX_FIELDS))
        if v is None:
            continue
        if camel == "operators":
            ops = list(v)
        elif camel in ("oscKeySync", "lfoSync"):
            out[camel] = bool(v)
        elif camel in ("pitchRates", "pitchLevels"):
            out[camel] = _four("dx %s" % _snake(camel), v)
        elif camel == "lfoWave" and isinstance(v, str):
            name = v.lower().replace(" ", "_").replace("&", "_").replace("-", "_")
            name = {"s_h": "sample_hold", "sample_and_hold": "sample_hold", "sawdown": "saw_down", "sawup": "saw_up"}.get(name, name)
            if name not in DX_LFO_WAVES:
                raise _unknown("dx lfo_wave", v, list(DX_LFO_WAVES))
            out[camel] = DX_LFO_WAVES.index(name)
        else:
            lo, hi = _DX_RANGES[camel]
            hint = " (the 32 DX7 algorithms; chiptune.DX_ALGORITHMS lists their routing)" if camel == "algorithm" else ""
            out[camel] = _whole("dx %s" % _snake(camel), v, lo, hi, hint)
    if ops is not None:
        if len(ops) > 6:
            raise ValueError("a dx patch has 6 operators (OP1..OP6), got %d" % len(ops))
        carriers = DX_CARRIERS[out["algorithm"]]
        done = [_convert_dx_op(op, i + 1, (i + 1) in carriers) for i, op in enumerate(ops)]
        while len(done) < 6:
            done.append(copy.deepcopy(_DX_OP_DEFAULTS))             # silent (outputLevel 0)
        out["operators"] = done
    elif len(out.get("operators") or []) != 6:
        cur = [o for o in (out.get("operators") or [])][:6]
        while len(cur) < 6:
            cur.append(copy.deepcopy(_DX_OP_DEFAULTS))
        out["operators"] = cur
    return out


def dx_patch(algorithm=1, feedback=0, operators=(), **fields):
    """A DX7-style 6-operator FM patch (the value of an instrument's `dx` field).

    algorithm 1..32 (chiptune.DX_ALGORITHMS[n - 1] describes the routing, dx_carriers(n) lists the
    operators that are heard), feedback 0..7, operators = up to 6 dicts / dx_op(...) for OP1..OP6
    (operators you leave out are silent).  Other fields: transpose (24 = none), lfo_speed, lfo_delay,
    lfo_pmd (vibrato), lfo_amd (tremolo), lfo_wave, lfo_sync, pitch_mod_sens, pitch_rates, pitch_levels,
    osc_key_sync."""
    d = dict(fields)
    d.update(algorithm=algorithm, feedback=feedback, operators=list(operators))
    return convert_dx(d)


def dx_problem(dx):
    """Why a dx patch does not sound as written (None = fine).  Mirrors the engine's own checks."""
    if not isinstance(dx, dict):
        return None
    alg = dx.get("algorithm", 1)
    if not _is_number(alg) or not 1 <= alg <= 32:
        return "dx.algorithm %r is outside 1..32 (the engine clamps it)" % (alg,)
    ops = dx.get("operators")
    if not isinstance(ops, list) or len(ops) != 6:
        return ("dx.operators should have exactly 6 entries (OP1..OP6), it has %d; missing ones are silent, extra ones "
                "ignored" % (len(ops) if isinstance(ops, list) else 0))
    carriers = DX_CARRIERS[int(alg)]
    if not any(isinstance(ops[c - 1], dict) and (ops[c - 1].get("outputLevel") or 0) > 0 for c in carriers):
        return ("is silent: no carrier operator of dx algorithm %d (operator%s %s) has an output level above 0" % (
            int(alg), "" if len(carriers) == 1 else "s", ", ".join(str(c) for c in carriers)))
    return None


def canon_dx(d):
    if not isinstance(d, dict):
        return d
    out = {_DX_LOWER.get(str(k).lower(), k): v for k, v in d.items()}
    if isinstance(out.get("operators"), list):
        out["operators"] = [{_DX_OP_LOWER.get(str(k).lower(), k): v for k, v in op.items()} if isinstance(op, dict) else op
                            for op in out["operators"]]
    return out


# ---------------------------------------------------------------------------------------------- analog oscillators
ANALOG_WAVES = ("saw", "pulse", "square", "triangle", "sine")
PITCH_ENV_TARGETS = ("all", "osc2", "osc3")
ANALOG_OSC_FIELDS = {"wave": "wave", "octave": "octave", "semitones": "semitones", "cents": "cents", "level": "level",
                     "pulse_width": "pulseWidth"}
ANALOG_OSC = _Block("analog oscillator", ANALOG_OSC_FIELDS,
                    {"wave": "saw", "octave": 0, "semitones": 0, "cents": 0, "level": 1, "pulseWidth": 50},
                    {"octave": (-4, 4), "semitones": (-24, 24), "cents": (-100, 100), "level": (0, 1), "pulseWidth": (5, 95)},
                    aliases={"semis": "semitones", "detune": "cents", "pw": "pulse_width", "width": "pulse_width"},
                    ints=("octave", "semitones"), choices={"wave": ANALOG_WAVES})
ANALOG_FIELDS = {"oscillators": "oscillators", "sync": "sync", "ring_level": "ringLevel", "noise_level": "noiseLevel",
                 "pitch_env_amount": "pitchEnvAmount", "pitch_env_decay_ms": "pitchEnvDecayMs",
                 "pitch_env_target": "pitchEnvTarget", "drift": "drift"}
_ANALOG_ALIASES = {"ring": "ring_level", "noise": "noise_level", "pitch_env": "pitch_env_amount", "oscs": "oscillators"}
_ANALOG_RANGES = {"ringLevel": (0, 1), "noiseLevel": (0, 1), "pitchEnvAmount": (-48, 48), "drift": (0, 1)}
_ANALOG_OMIT = ("sync", "ringLevel", "noiseLevel", "pitchEnvAmount", "drift")     # the studio omits these at false / 0
_ANALOG_ORDER = ("oscillators", "sync", "ringLevel", "noiseLevel", "pitchEnvAmount", "pitchEnvDecayMs", "pitchEnvTarget", "drift")
_ANALOG_LOWER = {c.lower(): c for c in ANALOG_FIELDS.values()}


def analog_osc(wave="saw", octave=0, semitones=0, cents=0, level=1, pulse_width=50):
    """One oscillator of an analog patch: wave (saw, pulse, square, triangle, sine), octave -4..4,
    semitones -24..24, cents -100..100 (fine detune), level 0..1, pulse_width 5..95 percent."""
    return ANALOG_OSC.convert(dict(wave=wave, octave=octave, semitones=semitones, cents=cents, level=level,
                                   pulse_width=pulse_width))


def _analog_key(k):
    k2 = _ANALOG_ALIASES.get(k, k)
    if k2 in ANALOG_FIELDS:
        return ANALOG_FIELDS[k2]
    return _ANALOG_LOWER.get(str(k).lower())


def convert_analog(value, base=None):
    """dict (snake_case) or a list of 1..3 oscillators -> the instrument's "analog" JSON block.
    Fields that are not given keep the value of `base` (the current block)."""
    if value is None:
        return None
    if isinstance(value, (list, tuple)):
        value = {"oscillators": list(value)}
    if not isinstance(value, dict):
        raise ValueError("analog must be a dict with any of: %s (or a list of 1..3 analog_osc(...))" % ", ".join(ANALOG_FIELDS))
    out = {"pitchEnvDecayMs": 200, "pitchEnvTarget": "all"}
    if isinstance(base, dict):
        out.update(copy.deepcopy(canon_analog(base)))
    for k, v in value.items():
        camel = _analog_key(k)
        if camel is None:
            raise _unknown("analog field", k, list(ANALOG_FIELDS))
        if v is None:
            continue
        if camel == "oscillators":
            if isinstance(v, (dict, str)):
                v = [v]
            if not isinstance(v, (list, tuple)) or not 1 <= len(v) <= 3:
                raise ValueError("analog oscillators must be a list of 1..3 analog_osc(...) dicts, got %r" % (v,))
            oscs = []
            for n, o in enumerate(v):
                if isinstance(o, str):
                    o = {"wave": o}
                try:
                    oscs.append(ANALOG_OSC.convert(o))
                except ValueError as e:
                    raise ValueError("analog oscillator %d: %s" % (n + 1, e))
            out[camel] = oscs
        elif camel == "sync":
            if not isinstance(v, (bool, int)):
                raise ValueError("analog sync must be True or False, got %r" % (v,))
            out[camel] = bool(v)
        elif camel == "pitchEnvDecayMs":
            out[camel] = _whole("analog pitch_env_decay_ms", v, 1, 10000)
        elif camel == "pitchEnvTarget":
            s = str(v).lower()
            if s not in PITCH_ENV_TARGETS:
                raise _unknown("analog pitch_env_target", v, PITCH_ENV_TARGETS)
            out[camel] = s
        else:
            lo, hi = _ANALOG_RANGES[camel]
            out[camel] = _real("analog %s" % _snake_name(camel), v, lo, hi)
    oscs = out.get("oscillators")
    if not oscs:
        raise ValueError("analog needs oscillators=[analog_osc(...), ...] (1..3 of them)")
    if (out.get("sync") or out.get("ringLevel")) and len(oscs) < 2:
        raise ValueError("analog sync / ring_level need at least 2 oscillators (oscillator 2 is synced to / multiplied with oscillator 1)")
    for k in _ANALOG_OMIT:
        if not out.get(k):
            out.pop(k, None)
    return {k: out[k] for k in _ANALOG_ORDER if k in out}


def _snake_name(camel):
    return re.sub(r"([A-Z])", lambda m: "_" + m.group(1).lower(), camel)


def canon_analog(d):
    if not isinstance(d, dict):
        return d
    out = {_ANALOG_LOWER.get(str(k).lower(), k): v for k, v in d.items()}
    if isinstance(out.get("oscillators"), list):
        out["oscillators"] = [ANALOG_OSC.canon(o) for o in out["oscillators"]]
    return out


def analog_problem(a):
    """Text describing why a loaded analog block is ignored / silent / partly unknown, or None."""
    if a is None:
        return None
    if not isinstance(a, dict):
        return "analog must be an object"
    oscs = a.get("oscillators")
    if not isinstance(oscs, list) or not oscs:
        return "analog.oscillators is empty (the analog patch is ignored)"
    for n, o in enumerate(oscs[:3]):
        if isinstance(o, dict) and str(o.get("wave", "saw")).lower() not in ANALOG_WAVES:
            return "analog oscillator %d has unknown wave %r (the engine uses saw). Valid: %s" % (n + 1, o.get("wave"), ", ".join(ANALOG_WAVES))
    if len(oscs) > 3:
        return "analog.oscillators has %d entries; only the first 3 are used" % len(oscs)
    if (all(not (isinstance(o, dict) and (o.get("level", 1) or 0) > 0) for o in oscs[:3])
            and not (a.get("noiseLevel") or 0) > 0 and not (a.get("ringLevel") or 0) > 0):
        return "every analog oscillator level is 0 and there is no noise / ring - the patch is silent"
    if str(a.get("pitchEnvTarget", "all")).lower() not in PITCH_ENV_TARGETS:
        return "unknown analog.pitchEnvTarget %r (the engine uses all). Valid: %s" % (a.get("pitchEnvTarget"), ", ".join(PITCH_ENV_TARGETS))
    return None


# ---------------------------------------------------------------------------------------------- drum machines
DRUM_TYPES = ("kick", "snare", "clap", "rim", "hat", "openhat", "tom", "cowbell", "clave", "crash", "ride", "shaker",
              "conga", "timbale", "tambourine", "triangle", "whistle", "guiro", "cuica", "vibraslap")
DRUM_STYLES = ("808", "909")
DRUM_FIELDS = {"type": "type", "style": "style", "tune": "tune", "decay": "decay", "tone": "tone", "snap": "snap",
               "drive": "drive", "choke_group": "chokeGroup"}
# General MIDI drum notes used as default_note of the drum-machine instruments
DRUM_NOTES = {"kick": 36, "rim": 37, "snare": 38, "clap": 39, "tom": 45, "hat": 42, "openhat": 46, "crash": 49,
              "ride": 51, "cowbell": 56, "shaker": 70, "clave": 75, "conga": 63, "timbale": 65, "tambourine": 54,
              "triangle": 81, "whistle": 71, "guiro": 73, "cuica": 79, "vibraslap": 58}
_DRUM_TYPE_ALIASES = {"open_hat": "openhat", "open hat": "openhat", "hihat": "hat", "closedhat": "hat", "bd": "kick",
                      "sd": "snare", "cymbal": "crash", "maracas": "shaker", "rimshot": "rim"}
DRUM = _Block("drum", DRUM_FIELDS,
              {"type": "kick", "style": "808", "tune": 0, "decay": 0.5, "tone": 0.5, "snap": 0.5, "drive": 0, "chokeGroup": 0},
              {"tune": (-24, 24), "decay": (0, 1), "tone": (0, 1), "snap": (0, 1), "drive": (0, 1), "chokeGroup": (0, 16)},
              aliases={"kind": "type", "choke": "choke_group", "kit": "style"}, ints=("chokeGroup",),
              choices={"type": DRUM_TYPES, "style": DRUM_STYLES})
_DRUM_ORDER = ("type", "style", "tune", "decay", "tone", "snap", "drive", "chokeGroup")


def convert_drum(value, base=None):
    """dict (snake_case) or a bare type name -> the instrument's "drum" JSON block."""
    if value is None:
        return None
    if isinstance(value, str):
        value = {"type": value}
    if isinstance(value, dict):
        value = dict(value)
        for k in list(value):
            if DRUM.camel(k) == "style" and _is_number(value[k]):
                value[k] = str(int(value[k]))
            if DRUM.camel(k) == "type" and isinstance(value[k], str):
                t = value[k].strip().lower()
                value[k] = _DRUM_TYPE_ALIASES.get(t, t)
    out = DRUM.convert(value, DRUM.canon(base) if isinstance(base, dict) else None)
    for k in ("drive", "chokeGroup"):
        if not out.get(k):
            out.pop(k, None)
    return {k: out[k] for k in list(_DRUM_ORDER) + [k for k in out if k not in _DRUM_ORDER] if k in out}


def drum_problem(d):
    """Text describing an unknown type / style of a loaded drum block, or None."""
    if d is None:
        return None
    if not isinstance(d, dict):
        return "drum must be an object"
    if str(d.get("type", "kick")).lower() not in DRUM_TYPES:
        return "unknown drum.type %r (the engine uses kick). Valid: %s" % (d.get("type"), ", ".join(DRUM_TYPES))
    if str(d.get("style", "808")).lower() not in DRUM_STYLES:
        return "unknown drum.style %r (the engine uses 808). Valid: %s" % (d.get("style"), ", ".join(DRUM_STYLES))
    return None


# ---------------------------------------------------------------------------------------------- families
INSTRUMENT_FAMILIES = ("dx", "analog", "fm", "sample", "chip", "drums")
_SAMPLE_WAVES = {"strings", "piano", "flute", "brass", "organ", "choir", "bell", "bass", "kick", "snare", "hihat", "openhat",
                 "tom", "crash", "clap", "rim"}


def family_of(data):
    """Family of an instrument JSON dict: "dx" (6-operator FM), "analog" (multi-oscillator patch / filter / unison /
    supersaw / sub-oscillator), "drums" (one-shot percussion incl. the drum machines), "fm" (4-operator FM), "sample" or "chip"."""
    if data.get("dx") is not None:
        return "dx"
    if data.get("drum") is not None:
        return "drums"
    if data.get("sample") is not None and data.get("analog") is None:
        return "drums" if data.get("defaultNote") is not None else "sample"
    if (data.get("analog") is not None or data.get("filter") is not None or data.get("distortion") is not None
            or data.get("unison") is not None or data.get("subLevel")
            or str(data.get("wave") or "").lower() == "supersaw"):
        return "analog"
    if data.get("defaultNote") is not None:
        return "drums"
    if data.get("fm") is not None:
        return "fm"
    if str(data.get("wave") or "").lower() in _SAMPLE_WAVES:
        return "sample"
    return "chip"


# ---------------------------------------------------------------------------------------------- channel blocks
DUCK = _Block("duck", {"source": "source", "depth": "depth", "attack_ms": "attackMs", "release_ms": "releaseMs"},
              {"source": 0, "depth": 0.6, "attackMs": 5, "releaseMs": 180},
              {"source": (0, 255), "depth": (0, 1), "attackMs": (0, 5000), "releaseMs": (0, 10000)}, ints=("source",))
EQ = _Block("eq", {"low_cut_hz": "lowCutHz", "high_cut_hz": "highCutHz", "low_shelf_db": "lowShelfDb",
                   "high_shelf_db": "highShelfDb", "low_shelf_hz": "lowShelfHz", "high_shelf_hz": "highShelfHz"},
            {"lowCutHz": 0, "highCutHz": 0, "lowShelfDb": 0, "highShelfDb": 0, "lowShelfHz": 200, "highShelfHz": 4000},
            {"lowCutHz": (0, 20000), "highCutHz": (0, 20000), "lowShelfDb": (-24, 24), "highShelfDb": (-24, 24),
             "lowShelfHz": (20, 20000), "highShelfHz": (20, 20000)},
            aliases={"low_cut": "low_cut_hz", "high_cut": "high_cut_hz", "low_shelf": "low_shelf_db", "high_shelf": "high_shelf_db"})
SENDS = {"reverb": "reverbSend", "delay": "delaySend", "chorus": "chorusSend"}

# ---------------------------------------------------------------------------------------------- automation
AUTOMATION_CURVES = ("linear", "step", "smooth")
# param -> (lowest, highest) value
TRACK_AUTOMATION = {"volume": (0, 2), "pan": (-1, 1), "cutoff": (-96, 96), "resonance": (0, 1), "pitchBend": (-48, 48),
                    "reverbSend": (0, 1), "delaySend": (0, 1), "chorusSend": (0, 1)}
SONG_AUTOMATION = {"master.volume": (0, 2), "fx.reverb.level": (0, 2), "fx.delay.level": (0, 2),
                   "fx.delay.feedback": (0, 0.95), "fx.chorus.level": (0, 2)}
STUDIO_ONLY_LANES = ("cutoff", "resonance", "pitchBend")
_TRACK_PARAM_ALIASES = {"pitchbend": "pitchBend", "bend": "pitchBend", "pitch": "pitchBend", "reverbsend": "reverbSend",
                        "reverb": "reverbSend", "delaysend": "delaySend", "delay": "delaySend", "chorussend": "chorusSend",
                        "chorus": "chorusSend", "vol": "volume", "filter": "cutoff", "res": "resonance"}
_SONG_PARAM_ALIASES = {"mastervolume": "master.volume", "master": "master.volume", "volume": "master.volume",
                       "reverblevel": "fx.reverb.level", "reverb": "fx.reverb.level", "delaylevel": "fx.delay.level",
                       "delay": "fx.delay.level", "delayfeedback": "fx.delay.feedback", "feedback": "fx.delay.feedback",
                       "choruslevel": "fx.chorus.level", "chorus": "fx.chorus.level"}
_PARAM_HINTS = {"volume": "absolute track level 0..2, replaces track.volume", "pan": "-1 left .. 1 right",
                "cutoff": "semitones added to the instrument's filter cutoff, -96..96",
                "resonance": "absolute 0..1, replaces the filter's resonance", "pitchBend": "semitones -48..48",
                "reverbSend": "0..1", "delaySend": "0..1", "chorusSend": "0..1"}


def track_param(name):
    """Normalise a track automation param name ("pitch_bend", "reverb" ...) or raise listing the valid ones."""
    key = re.sub(r"[^a-z]", "", str(name).lower())
    for p in TRACK_AUTOMATION:
        if p.lower() == key:
            return p
    if key in _TRACK_PARAM_ALIASES:
        return _TRACK_PARAM_ALIASES[key]
    raise ValueError("unknown track automation param %r. Valid: %s" % (
        name, "; ".join("%s (%s)" % (_snake(p), _PARAM_HINTS[p]) for p in TRACK_AUTOMATION)))


def song_param(name):
    """Normalise a song automation param name ("master.volume", "delay_feedback" ...)."""
    low = str(name).lower().strip()
    for p in SONG_AUTOMATION:
        if p == low:
            return p
    key = re.sub(r"[^a-z]", "", low)
    if key.startswith("fx"):
        key = key[2:]
    if key in _SONG_PARAM_ALIASES:
        return _SONG_PARAM_ALIASES[key]
    raise ValueError("unknown song automation param %r. Valid: %s (track params such as cutoff or pan are automated with "
                     "track.automate)" % (name, ", ".join(SONG_AUTOMATION)))


def _snake(camel):
    return re.sub(r"([A-Z])", lambda m: "_" + m.group(1).lower(), camel)


def check_curve(curve):
    """Curve name -> canonical name; None (keep the lane's curve) passes through."""
    if curve is None:
        return None
    c = str(curve).lower()
    if c not in AUTOMATION_CURVES:
        raise _unknown("automation curve", curve, list(AUTOMATION_CURVES))
    return c


def find_lane(lanes, param):
    for lane in lanes:
        if isinstance(lane, dict) and str(lane.get("param", "")).lower() == param.lower():
            return lane
    return None


def lane_points(lane):
    """[(step, value)] of a lane, sorted by step (stable)."""
    pts = [(p.get("step", 0), p.get("value", 0)) for p in (lane.get("points") or []) if isinstance(p, dict)]
    return sorted(pts, key=lambda p: p[0])


def set_points(lanes, param, points, curve=None, replace=False):
    """Merge [(absolute step, value)] into the lane of `param` (created when missing).  Several points
    rewrite the stretch between their first and last step; the lane before and after it keeps its values
    (two points on one step = an instant jump).  A single point is just added."""
    new = sorted(((_num(float(s)), _num(float(v))) for s, v in points), key=lambda p: p[0])
    lane = find_lane(lanes, param)
    if lane is None:
        lane = {"param": param, "curve": curve or "linear", "points": []}
        lanes.append(lane)
    elif curve is not None:
        lane["curve"] = curve
    old = [] if replace else lane_points(lane)
    a, b = new[0][0], new[-1][0]
    left, right = [p for p in old if p[0] < a], [p for p in old if p[0] > b]
    if a == b:                          # a single point is simply added (it replaces a point on the same step)
        merged = left + new + right
    else:
        # outside [a, b] the lane keeps sounding exactly as before: the earlier stretch still ends on its own
        # value at a, the later one still starts from its own value at b (anchor points are added when needed)
        was = {"curve": lane.get("curve", "linear"), "points": [{"step": s, "value": v} for s, v in old]}
        at_a, at_b = [p for p in old if p[0] == a], [p for p in old if p[0] == b]
        pre = left + ((at_a[:1] or [(a, _num(round(lane_value(was, a), 6)))]) if left else [])
        post = ((at_b[-1:] or [(b, _num(round(lane_value(was, b), 6)))]) if right else []) + right
        merged = pre + new + post
    out = []
    for p in merged:                    # at most two points per step (first + last); equal values collapse
        same = [q for q in out if q[0] == p[0]]
        if len(same) >= 2:
            out[-1] = p
        elif same and same[0][1] == p[1]:
            continue
        else:
            out.append(p)
    lane["points"] = [{"step": s, "value": v} for s, v in out]
    return lane


def lane_value(lane, step):
    """Value of a lane at a step - the same interpolation the engine uses (None for an empty lane)."""
    pts = [(p.get("step", 0), p.get("value", 0)) for p in (lane.get("points") or []) if isinstance(p, dict)]
    if not pts:
        return None
    before = after = None
    for p in pts:
        if p[0] <= step:
            if before is None or p[0] >= before[0]:
                before = p
        elif after is None or p[0] < after[0]:
            after = p
    if before is None:
        return after[1]
    if after is None:
        return before[1]
    span = after[0] - before[0]
    if not span > 0:
        return after[1]
    t = (step - before[0]) / float(span)
    curve = str(lane.get("curve", "linear")).lower()
    if curve == "step":
        return before[1]
    if curve == "smooth":
        t = t * t * (3 - 2 * t)
    return before[1] + (after[1] - before[1]) * t


def canon_lanes(lanes):
    if not isinstance(lanes, list):
        return lanes
    out = []
    for lane in lanes:
        if not isinstance(lane, dict):
            out.append(lane)
            continue
        ln = {{"param": "param", "curve": "curve", "points": "points"}.get(str(k).lower(), k): v for k, v in lane.items()}
        if isinstance(ln.get("points"), list):
            ln["points"] = [{{"step": "step", "value": "value"}.get(str(k).lower(), k): v for k, v in p.items()}
                            if isinstance(p, dict) else p for p in ln["points"]]
        out.append(ln)
    return out


# ---------------------------------------------------------------------------------------------- song effects
_FX = {
    "reverb": _Block("reverb", {"enabled": "enabled", "size": "size", "decay": "decaySeconds", "damping": "damping",
                                "pre_delay_ms": "preDelayMs", "low_cut_hz": "lowCutHz", "level": "level"},
                     {"enabled": True, "size": 0.6, "decaySeconds": 2.2, "damping": 0.5, "preDelayMs": 15, "lowCutHz": 150, "level": 0.5},
                     {"size": (0, 1), "decaySeconds": (0.1, 20), "damping": (0, 1), "preDelayMs": (0, 250), "lowCutHz": (0, 20000),
                      "level": (0, 2)},
                     aliases={"decay_seconds": "decay", "pre_delay": "pre_delay_ms", "low_cut": "low_cut_hz"}, bools=("enabled",)),
    "delay": _Block("delay", {"enabled": "enabled", "time_steps": "timeSteps", "time_ms": "timeMs", "feedback": "feedback",
                              "ping_pong": "pingPong", "low_cut_hz": "lowCutHz", "high_cut_hz": "highCutHz", "level": "level"},
                    {"enabled": True, "timeSteps": 3, "timeMs": 0, "feedback": 0.4, "pingPong": True, "lowCutHz": 200,
                     "highCutHz": 6000, "level": 0.6},
                    {"timeSteps": (0.01, 1024), "timeMs": (0, 4000), "feedback": (0, 0.95), "lowCutHz": (0, 20000),
                     "highCutHz": (0, 20000), "level": (0, 2)},
                    aliases={"low_cut": "low_cut_hz", "high_cut": "high_cut_hz"}, bools=("enabled", "pingPong")),
    "chorus": _Block("chorus", {"enabled": "enabled", "rate_hz": "rateHz", "depth_ms": "depthMs", "voices": "voices", "level": "level"},
                     {"enabled": True, "rateHz": 0.6, "depthMs": 3, "voices": 2, "level": 0.7},
                     {"rateHz": (0.01, 10), "depthMs": (0, 10), "voices": (1, 4), "level": (0, 2)},
                     aliases={"rate": "rate_hz", "depth": "depth_ms"}, ints=("voices",), bools=("enabled",)),
    "compressor": _Block("compressor", {"enabled": "enabled", "threshold_db": "thresholdDb", "ratio": "ratio",
                                        "attack_ms": "attackMs", "release_ms": "releaseMs", "makeup_db": "makeupDb"},
                         {"enabled": True, "thresholdDb": -14, "ratio": 3, "attackMs": 15, "releaseMs": 180, "makeupDb": 0},
                         {"thresholdDb": (-60, 0), "ratio": (1, 20), "attackMs": (0, 1000), "releaseMs": (1, 5000), "makeupDb": (-12, 24)},
                         aliases={"threshold": "threshold_db", "makeup": "makeup_db"}, bools=("enabled",)),
    "limiter": _Block("limiter", {"enabled": "enabled", "ceiling_db": "ceilingDb", "release_ms": "releaseMs"},
                      {"enabled": True, "ceilingDb": -0.3, "releaseMs": 120},
                      {"ceilingDb": (-12, 0), "releaseMs": (10, 2000)}, aliases={"ceiling": "ceiling_db"}, bools=("enabled",)),
}
FX_NAMES = tuple(_FX)

# one-line effect setups: name -> {effect: settings}; song.effects.preset("hall", "master")
FX_PRESETS = {
    "room": {"reverb": dict(size=0.3, decay=0.8, damping=0.6, pre_delay_ms=5, level=0.4)},
    "plate": {"reverb": dict(size=0.5, decay=1.6, damping=0.3, pre_delay_ms=10, level=0.45)},
    "hall": {"reverb": dict(size=0.8, decay=3.2, damping=0.5, pre_delay_ms=25, level=0.5)},
    "cathedral": {"reverb": dict(size=0.95, decay=6.0, damping=0.6, pre_delay_ms=40, level=0.5)},
    "slapback": {"delay": dict(time_ms=110, feedback=0.15, ping_pong=False, level=0.5)},
    "ping_pong": {"delay": dict(time="1/8.", feedback=0.42, ping_pong=True, level=0.55)},
    "dub": {"delay": dict(time="1/8.", feedback=0.65, ping_pong=True, high_cut_hz=3000, level=0.7),
            "reverb": dict(size=0.4, decay=1.2, damping=0.6, level=0.35)},
    "ambient": {"reverb": dict(size=0.9, decay=4.5, damping=0.45, pre_delay_ms=30, level=0.55),
                "delay": dict(time="1/4", feedback=0.5, ping_pong=True, level=0.4),
                "chorus": dict(rate_hz=0.3, depth_ms=4, voices=3, level=0.6)},
    "synthwave": {"reverb": dict(size=0.75, decay=2.8, damping=0.5, pre_delay_ms=20, low_cut_hz=180, level=0.5),
                  "delay": dict(time="1/8.", feedback=0.42, ping_pong=True, low_cut_hz=250, high_cut_hz=5000, level=0.55),
                  "chorus": dict(rate_hz=0.5, depth_ms=3, voices=2, level=0.6),
                  "compressor": dict(threshold_db=-18, ratio=2.5, attack_ms=20, release_ms=200, makeup_db=4),
                  "limiter": dict(ceiling_db=-0.5, release_ms=150)},
    "glue": {"compressor": dict(threshold_db=-16, ratio=2, attack_ms=25, release_ms=200, makeup_db=2)},
    "master": {"compressor": dict(threshold_db=-16, ratio=3, attack_ms=15, release_ms=180, makeup_db=3),
               "limiter": dict(ceiling_db=-0.3, release_ms=120)},
    "limiter": {"limiter": dict(ceiling_db=-0.3, release_ms=120)},
}


def delay_steps(song, time):
    """Delay time -> steps (fractions allowed): a number of steps, a note value "1/8", "1/8." (dotted),
    "1/8t" (triplet), "1/4", "1/16" ... or beats / bars like "0.75b", "1bar"."""
    if _is_number(time):
        v = float(time)
    else:
        s = str(time).strip().lower()
        m = re.match(r"^1/(\d+)\s*(\.|d|t)?$", s)
        m2 = re.match(r"^(\d+(?:\.\d+)?|\.\d+)\s*(bars|bar|b)?$", s)
        if m and int(m.group(1)) > 0:
            v = 4.0 * song.steps_per_beat / int(m.group(1))
            v *= {".": 1.5, "d": 1.5, "t": 2.0 / 3.0}.get(m.group(2), 1.0)
        elif m2:
            v = float(m2.group(1))
            if m2.group(2) == "b":
                v *= song.steps_per_beat
            elif m2.group(2):
                v *= song.steps_per_bar
        else:
            raise ValueError("bad delay time %r: use steps (3), a note value ('1/8', '1/8.' dotted, '1/8t' triplet, '1/4', "
                             "'1/16'), beats ('0.75b') or bars ('1bar')" % (time,))
    if not v > 0:
        raise ValueError("delay time must be more than 0 steps, got %r" % (time,))
    return _num(round(v, 6))


class Effects:
    """song.effects - the song's send effects and master dynamics.

        song.effects.reverb(size=0.7, decay=2.5, level=0.5)        # fed by track.send(reverb=...)
        song.effects.delay("1/8.", feedback=0.4, ping_pong=True)   # fed by track.send(delay=...)
        song.effects.chorus(rate_hz=0.5, depth_ms=3)               # fed by track.send(chorus=...)
        song.effects.compressor(threshold_db=-16, ratio=3, makeup_db=3)
        song.effects.limiter(ceiling_db=-0.3)                      # clean look-ahead limiter on the master
        song.effects.preset("synthwave")                           # all of the above in one line

    Every method changes only the values you pass (the rest keeps its current value or the default),
    switches that effect on and returns the Effects object, so calls can be chained.  Using reverb or
    delay switches the console's legacy echo (song.echo) off, because both at once smear the mix.
    .data is the project-JSON "fx" object (None while no effect was ever set)."""

    def __init__(self, song, data=None):
        self._song = song
        self.data = data

    # ---- plumbing
    def _set(self, name, values, enabled=True):
        block = _FX[name]
        cur = (self.data or {}).get(name)
        new = block.convert(values, cur if isinstance(cur, dict) else None)       # validates before anything changes
        if self.data is None:
            self.data = {}
        if enabled is not None:
            new["enabled"] = bool(enabled)
        ordered = {}
        for k in FX_NAMES:                                  # reverb, delay, chorus, compressor, limiter, then extras
            if k == name:
                ordered[k] = new
            elif k in self.data:
                ordered[k] = self.data[k]
        for k, v in self.data.items():
            ordered.setdefault(k, v)
        self.data = ordered
        if name in ("reverb", "delay") and new["enabled"]:
            self._song._echo_off_for_fx()
        return self

    def reverb(self, size=None, decay=None, damping=None, pre_delay_ms=None, low_cut_hz=None, level=None, enabled=True):
        """Reverb (fed by track.send(reverb=...)).  size 0..1 (room size), decay = tail length in
        seconds (0.1..20), damping 0..1 (higher = darker tail), pre_delay_ms 0..250, low_cut_hz = high-pass
        on the reverb input (keeps bass out of the tail), level = return level 0..2."""
        return self._set("reverb", dict(size=size, decay=decay, damping=damping, pre_delay_ms=pre_delay_ms,
                                        low_cut_hz=low_cut_hz, level=level), enabled)

    def delay(self, time=None, feedback=None, ping_pong=None, low_cut_hz=None, high_cut_hz=None, level=None, time_ms=None,
              enabled=True):
        """Tempo-synced stereo delay (fed by track.send(delay=...)).  time = steps (3 = a dotted eighth
        at 4 steps per beat), a note value "1/8", "1/8." (dotted), "1/8t" (triplet), "1/4", "1/16", or
        beats "0.75b"; time_ms = a fixed time in ms instead.  feedback 0..0.95 (how long it repeats),
        ping_pong = repeats alternate left / right, low_cut_hz / high_cut_hz filter the repeats,
        level = return level 0..2."""
        values = dict(feedback=feedback, ping_pong=ping_pong, low_cut_hz=low_cut_hz, high_cut_hz=high_cut_hz, level=level)
        if time is not None and time_ms is not None:
            raise ValueError("delay: give time (steps / note value) or time_ms, not both")
        if time is not None:
            values.update(time_steps=delay_steps(self._song, time), time_ms=0)
        if time_ms is not None:
            values["time_ms"] = _real("delay time_ms", time_ms, 1, 4000)
        return self._set("delay", values, enabled)

    def chorus(self, rate_hz=None, depth_ms=None, voices=None, level=None, enabled=True):
        """Stereo chorus (fed by track.send(chorus=...); the dry signal stays in the mix).  rate_hz
        0.01..10, depth_ms 0..10, voices 1..4 taps per side, level = return level 0..2."""
        return self._set("chorus", dict(rate_hz=rate_hz, depth_ms=depth_ms, voices=voices, level=level), enabled)

    def compressor(self, threshold_db=None, ratio=None, attack_ms=None, release_ms=None, makeup_db=None, enabled=True):
        """Master bus compressor ("glue").  threshold_db -60..0, ratio 1..20, makeup_db -12..24 (gain
        after compression - this is what makes the mix louder; use it together with the limiter)."""
        return self._set("compressor", dict(threshold_db=threshold_db, ratio=ratio, attack_ms=attack_ms,
                                            release_ms=release_ms, makeup_db=makeup_db), enabled)

    def limiter(self, ceiling_db=None, release_ms=None, enabled=True):
        """Look-ahead brick-wall limiter on the master: peaks never pass ceiling_db (-12..0 dBFS).
        It replaces the output soft clipper, so a hot mix stays clean instead of distorting."""
        return self._set("limiter", dict(ceiling_db=ceiling_db, release_ms=release_ms), enabled)

    def preset(self, *names):
        """Apply one or more ready-made setups (chiptune.FX_PRESETS): "room", "plate", "hall",
        "cathedral" (reverbs), "slapback", "ping_pong" (delays), "dub", "ambient", "synthwave" (full
        chains), "glue" (compressor), "limiter", "master" (compressor + limiter).  Each preset sets its
        effects completely (from the defaults); effects it does not mention are left alone."""
        if not names:
            raise ValueError("preset needs a name. Valid: %s" % ", ".join(FX_PRESETS))
        for name in names:
            key = re.sub(r"[^a-z0-9]+", "_", str(name).lower()).strip("_")
            if key not in FX_PRESETS:
                raise _unknown("effects preset", name, list(FX_PRESETS))
            for fx, values in FX_PRESETS[key].items():
                if self.data is not None:
                    self.data.pop(fx, None)
                getattr(self, fx)(**values)
        return self

    def off(self, *names):
        """Switch effects off (keeps their settings): effects.off("delay"); no names = all of them."""
        for name in (names or FX_NAMES):
            name = self._name(name)
            if self.data and isinstance(self.data.get(name), dict):
                self.data[name]["enabled"] = False
        return self

    def remove(self, *names):
        """Delete effect settings entirely; no names = remove the whole fx block."""
        if not names:
            self.data = None
            return self
        for name in names:
            if self.data:
                self.data.pop(self._name(name), None)
        return self

    @staticmethod
    def _name(name):
        key = str(name).lower()
        if key not in _FX:
            raise _unknown("effect", name, list(FX_NAMES))
        return key

    # ---- reading
    def get(self, name):
        """The settings of one effect as a snake_case dict (None when it was never set)."""
        name = self._name(name)
        cur = (self.data or {}).get(name)
        if not isinstance(cur, dict):
            return None
        back = {v: k for k, v in _FX[name].fields.items()}
        return {back.get(k, k): v for k, v in cur.items()}

    def is_on(self, name):
        """True when the effect exists and is enabled."""
        cur = (self.data or {}).get(self._name(name))
        return isinstance(cur, dict) and bool(cur.get("enabled", True))

    @property
    def active(self):
        """Names of the enabled effects."""
        return [n for n in FX_NAMES if self.is_on(n)]

    def __bool__(self):
        return bool(self.active)

    def __repr__(self):
        return "<Effects %s>" % (", ".join(self.active) or "none")

    def describe(self):
        """One line per enabled effect."""
        out = []
        for n in self.active:
            d = self.get(n)
            out.append("%s(%s)" % (n, ", ".join("%s=%s" % (k, _fmt(v) if _is_number(v) else v) for k, v in d.items() if k != "enabled")))
        return "\n".join(out)


def canon_fx(d):
    if not isinstance(d, dict):
        return d
    out = {}
    for k, v in d.items():
        key = str(k).lower()
        if key in _FX:
            out[key] = _FX[key].canon(v)
        else:
            out[k] = v
    return out
