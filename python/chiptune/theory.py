"""Music theory helpers: notes, intervals, scales, chords, voicings, progressions, analysis.

Pitches are MIDI note numbers everywhere (C4 = 60, A4 = 69).  Functions that take a
pitch also accept a note name ("C4", "F#3", "Bb2").
"""

import re

__all__ = [
    "note", "note_name", "pitch_class", "pc_name", "interval", "freq", "transpose",
    "SCALES", "Scale", "scale", "Chord", "chord", "roman", "Progression", "progression",
    "invert", "voicing", "fit_range", "voice_lead", "detect_chord", "detect_key",
]

_SHARP = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]
_FLAT = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"]
_LETTER = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}
_NOTE_RE = re.compile(r"^([A-Ga-g])([#b]*)(-?\d+)$")
_PC_RE = re.compile(r"^([A-Ga-g])([#b]*)$")


def _acc(s):
    return s.count("#") - s.count("b")


def is_note_name(text):
    """True when text looks like a note name with octave (C4, F#3, Bb-1)."""
    return isinstance(text, str) and _NOTE_RE.match(text.strip()) is not None


def note(x):
    """Note name or MIDI number -> MIDI number.  note("C4") == 60, note("Bb2") == 46, note(64) == 64."""
    if isinstance(x, bool):
        raise TypeError("a note must be a name like 'C4' or a MIDI number, not a bool")
    if isinstance(x, float) and x.is_integer():
        x = int(x)
    if isinstance(x, int):
        if not 0 <= x <= 127:
            raise ValueError("MIDI pitch %d is out of range 0..127" % x)
        return x
    if isinstance(x, str):
        s = x.strip()
        m = _NOTE_RE.match(s)
        if m:
            p = (int(m.group(3)) + 1) * 12 + _LETTER[m.group(1).upper()] + _acc(m.group(2))
            if not 0 <= p <= 127:
                raise ValueError("note '%s' (MIDI %d) is out of range 0..127 (C-1..G9)" % (x, p))
            return p
        if re.match(r"^\d+$", s):
            return note(int(s))
    raise ValueError(
        "%r is not a note. Use a letter A-G, optional # or b, and an octave - e.g. C4 (= 60), "
        "F#3, Bb2 - or a MIDI number 0..127." % (x,))


def note_name(pitch, flats=False):
    """MIDI number -> name.  note_name(61) == "C#4", note_name(61, flats=True) == "Db4"."""
    pitch = int(pitch)
    return (_FLAT if flats else _SHARP)[pitch % 12] + str(pitch // 12 - 1)


def pitch_class(x):
    """Pitch class 0..11 of a name ("C", "F#", "Bb", "A3") or number."""
    if isinstance(x, int) and not isinstance(x, bool):
        return x % 12
    if isinstance(x, str):
        s = x.strip()
        m = _PC_RE.match(s)
        if m:
            return (_LETTER[m.group(1).upper()] + _acc(m.group(2))) % 12
        if _NOTE_RE.match(s):
            return note(s) % 12
    raise ValueError("%r is not a pitch class. Use C, C#, Db, D ... B (or a note / MIDI number)." % (x,))


def pc_name(pc, flats=False):
    """Pitch class number -> name ("C#" or "Db")."""
    return (_FLAT if flats else _SHARP)[int(pc) % 12]


_INTERVALS = {
    "P1": 0, "m2": 1, "M2": 2, "m3": 3, "M3": 4, "P4": 5, "A4": 6, "d5": 6, "TT": 6, "P5": 7,
    "A5": 8, "m6": 8, "M6": 9, "d7": 9, "m7": 10, "M7": 11, "P8": 12, "m9": 13, "M9": 14,
    "m10": 15, "M10": 16, "P11": 17, "A11": 18, "P12": 19, "m13": 20, "M13": 21,
    "unison": 0, "octave": 12, "fifth": 7, "fourth": 5, "tritone": 6,
}


def interval(name):
    """Interval name -> semitones.  interval("P5") == 7, interval("m3") == 3, interval("octave") == 12."""
    if isinstance(name, int) and not isinstance(name, bool):
        return name
    if name in _INTERVALS:
        return _INTERVALS[name]
    raise ValueError("unknown interval %r. Valid: %s" % (name, ", ".join(_INTERVALS)))


def freq(pitch):
    """Frequency in Hz of a MIDI pitch (A4 = 440)."""
    return 440.0 * 2 ** ((note(pitch) - 69) / 12.0)


def transpose(x, semitones):
    """Transpose a pitch / note name / list of them by semitones; returns MIDI number(s)."""
    if isinstance(x, (list, tuple)):
        return [transpose(p, semitones) for p in x]
    return note(x) + int(semitones)


# ----------------------------------------------------------------------------- scales

SCALES = {
    "major": [0, 2, 4, 5, 7, 9, 11],
    "minor": [0, 2, 3, 5, 7, 8, 10],
    "harmonic_minor": [0, 2, 3, 5, 7, 8, 11],
    "melodic_minor": [0, 2, 3, 5, 7, 9, 11],
    "dorian": [0, 2, 3, 5, 7, 9, 10],
    "phrygian": [0, 1, 3, 5, 7, 8, 10],
    "lydian": [0, 2, 4, 6, 7, 9, 11],
    "mixolydian": [0, 2, 4, 5, 7, 9, 10],
    "locrian": [0, 1, 3, 5, 6, 8, 10],
    "major_pentatonic": [0, 2, 4, 7, 9],
    "minor_pentatonic": [0, 3, 5, 7, 10],
    "blues": [0, 3, 5, 6, 7, 10],
    "whole_tone": [0, 2, 4, 6, 8, 10],
    "chromatic": list(range(12)),
    "phrygian_dominant": [0, 1, 4, 5, 7, 8, 10],
    "hungarian_minor": [0, 2, 3, 6, 7, 8, 11],
    "diminished": [0, 2, 3, 5, 6, 8, 9, 11],
    "in_sen": [0, 1, 5, 7, 10],
    "hirajoshi": [0, 2, 3, 7, 8],
}
_SCALE_ALIASES = {
    "maj": "major", "ionian": "major", "min": "minor", "aeolian": "minor", "natural_minor": "minor",
    "pentatonic": "major_pentatonic", "pentatonic_major": "major_pentatonic",
    "pentatonic_minor": "minor_pentatonic", "wholetone": "whole_tone", "harmonic": "harmonic_minor",
    "melodic": "melodic_minor",
}


def _scale_key(mode):
    k = re.sub(r"[\s\-]+", "_", str(mode).strip().lower())
    k = _SCALE_ALIASES.get(k, k)
    if k not in SCALES:
        raise ValueError("unknown scale/mode %r. Valid: %s" % (mode, ", ".join(SCALES)))
    return k


class Scale:
    """A scale: Scale("A", "minor"), Scale("A minor"), Scale("F# dorian"), Scale("C") (major).

    Degrees are 1-based (1 = tonic); degree 8 is the tonic an octave up, 0 and negatives go below.
    """

    def __init__(self, root="C", mode=None):
        if isinstance(root, Scale):
            self.root, self.mode = root.root, root.mode
            if mode is not None:
                self.mode = _scale_key(mode)
        else:
            if isinstance(root, str) and mode is None:
                parts = root.strip().split(None, 1)
                root = parts[0] if parts else "C"
                mode = parts[1] if len(parts) > 1 else "major"
                if len(root) > 1 and root.endswith("m") and _PC_RE.match(root[:-1]) and len(parts) == 1:
                    root, mode = root[:-1], "minor"       # "Am" -> A minor
            self.root = pitch_class(root)
            self.mode = _scale_key(mode or "major")
        self.intervals = list(SCALES[self.mode])
        self._flats = self.root in (5, 10, 3, 8, 1) or (self.is_minor and self.root in (2, 7, 0, 5, 10, 3))

    @property
    def is_minor(self):
        return 3 in SCALES[self.mode] and 4 not in SCALES[self.mode]

    @property
    def name(self):
        return "%s %s" % (pc_name(self.root, self._flats), self.mode.replace("_", " "))

    def __repr__(self):
        return "Scale(%r)" % self.name

    def __eq__(self, other):
        return isinstance(other, Scale) and (self.root, self.mode) == (other.root, other.mode)

    def __hash__(self):
        return hash((self.root, self.mode))

    def __len__(self):
        return len(self.intervals)

    @property
    def pcs(self):
        """Pitch classes of the scale, tonic first."""
        return [(self.root + i) % 12 for i in self.intervals]

    def note_names(self):
        return [pc_name(p, self._flats) for p in self.pcs]

    def degree(self, n, octave=4):
        """Pitch of scale degree n (1 = tonic in the given octave; 8 = tonic above; 0 = 7th below)."""
        if isinstance(n, str):
            m = re.match(r"^([b#]*)(-?\d+)$", n.strip())
            if not m:
                raise ValueError("scale degree %r must be a number like 1, 5, 8 or 'b3', '#4'" % (n,))
            return self.degree(int(m.group(2)), octave) + _acc(m.group(1))
        o, i = divmod(int(n) - 1, len(self.intervals))
        return 12 * (octave + 1) + self.root + self.intervals[i] + 12 * o

    def degrees(self, spec, octave=4):
        """Several degrees at once: scale.degrees("1 3 5 8") or scale.degrees([1, 3, 5])."""
        items = spec.split() if isinstance(spec, str) else spec
        return [self.degree(d, octave) for d in items]

    def contains(self, pitch):
        return (note(pitch) - self.root) % 12 in self.intervals

    __contains__ = contains

    def pitches(self, lo, hi):
        """All scale pitches from lo to hi inclusive."""
        return [p for p in range(note(lo), note(hi) + 1) if self.contains(p)]

    def snap(self, pitch, direction="nearest"):
        """Move a pitch onto the scale ("nearest" (ties go down), "up" or "down")."""
        p = note(pitch)
        if direction not in ("nearest", "up", "down"):
            raise ValueError("direction must be 'nearest', 'up' or 'down'")
        for d in range(12):
            if direction != "up" and self.contains(p - d):
                return p - d
            if direction != "down" and self.contains(p + d):
                return p + d
        return p

    def index(self, pitch):
        """Absolute scale-step index of a pitch (snapped down to the scale); inverse of from_index."""
        p = self.snap(pitch, "down")
        o, r = divmod(p - self.root, 12)
        return o * len(self.intervals) + self.intervals.index(r)

    def from_index(self, idx):
        o, i = divmod(int(idx), len(self.intervals))
        return self.root + 12 * o + self.intervals[i]

    def step(self, pitch, steps):
        """Diatonic transpose: move a pitch (or list) by a number of scale steps (2 = a third up)."""
        if isinstance(pitch, (list, tuple)):
            return [self.step(p, steps) for p in pitch]
        return self.from_index(self.index(self.snap(pitch)) + int(steps))

    def chord(self, degree, size=3, octave=4):
        """Diatonic chord built in thirds on a degree: scale.chord(5, size=4) -> pitches of V7."""
        base = self.index(self.degree(degree, octave))
        return [self.from_index(base + 2 * k) for k in range(size)]

    def chord_name(self, degree, size=3):
        return detect_chord(self.chord(degree, size))

    def relative(self):
        """Relative minor of a major scale / relative major of a minor scale."""
        if self.is_minor:
            return Scale(pc_name((self.root + 3) % 12), "major")
        return Scale(pc_name((self.root + 9) % 12), "minor")


def scale(root="C", mode=None):
    """Shortcut for Scale(...): scale("A minor"), scale("D", "dorian")."""
    return Scale(root, mode)


# ----------------------------------------------------------------------------- chords

_CHORD_RE = re.compile(r"^([A-G])([#b]*)(.*)$")
_BASS_RE = re.compile(r"^(.*)/([A-G][#b]*)$")
_ADD = {2: 2, 4: 5, 6: 9, 9: 14, 11: 17, 13: 21}
_CHORD_HELP = ("Examples: C, Am, G7, Fmaj7, Dm7, F#m7b5, Bdim, Caug, Gsus4, Dsus2, Dadd9, C6, Am9, "
               "C5 (power), E7#9, Bbmaj7/D (slash bass).")


def _parse_quality(q, symbol):
    q = q.replace("(", "").replace(")", "").replace(" ", "").replace(",", "")
    state = {"q": q}

    def eat(*opts):
        for o in sorted(opts, key=len, reverse=True):
            if state["q"].startswith(o):
                state["q"] = state["q"][len(o):]
                return o
        return None

    third, fifth, seventh, adds = 4, 7, None, []
    major7 = dim = False
    if eat("maj", "Maj", "MAJ", "M", "Δ", "^"):
        major7 = True
    elif eat("min", "mi", "m", "-"):
        third = 3
        if eat("maj", "Maj", "M", "Δ"):
            major7 = True
    elif eat("dim", "°", "o"):
        third, fifth, dim = 3, 6, True
    elif eat("ø"):
        third, fifth, seventh = 3, 6, 10
        eat("7")
    elif eat("aug", "+"):
        fifth = 8
    else:
        eat("dom")
    num = eat("6/9", "69", "13", "11", "9", "7", "6", "5")
    sev = 11 if major7 else (9 if dim else 10)
    if num == "5":
        third = None
    elif num == "6":
        adds.append(9)
    elif num in ("69", "6/9"):
        adds += [9, 14]
    elif num == "7":
        seventh = sev
    elif num == "9":
        seventh = sev
        adds.append(14)
    elif num == "11":
        seventh = sev
        adds += [14, 17]
    elif num == "13":
        seventh = sev
        adds += [14, 21]
    while state["q"]:
        if eat("sus2"):
            third = 2
        elif eat("sus4", "sus"):
            third = 5
        elif eat("no3", "omit3"):
            third = None
        elif eat("no5", "omit5"):
            fifth = None
        elif eat("maj7", "M7"):
            seventh = 11
        else:
            m = re.match(r"^add(\d+)", state["q"])
            if m and int(m.group(1)) in _ADD:
                adds.append(_ADD[int(m.group(1))])
                state["q"] = state["q"][m.end():]
                continue
            m = re.match(r"^([b#+\-])(5|9|11|13)", state["q"])
            if m:
                up = m.group(1) in "#+"
                n = int(m.group(2))
                if n == 5:
                    fifth = 8 if up else 6
                else:
                    adds.append({9: 14, 11: 17, 13: 21}[n] + (1 if up else -1))
                state["q"] = state["q"][m.end():]
                continue
            raise ValueError("cannot parse chord symbol %r (stuck at %r). %s" % (symbol, state["q"], _CHORD_HELP))
    out = {0}
    for v in [third, fifth, seventh] + adds:
        if v is not None:
            out.add(v)
    return tuple(sorted(out))


class Chord:
    """A chord symbol: Chord("Am7"), Chord("F#m7b5"), Chord("Bbmaj7/D"), Chord("C5").

    .root / .bass are pitch classes, .intervals semitones above the root, .symbol the text.
    .pitches(octave) gives MIDI pitches with the root in that octave (Chord("C").pitches(4) == [60, 64, 67]).
    """

    def __init__(self, symbol, intervals=None, bass=None):
        if isinstance(symbol, Chord):
            self.root, self.intervals, self.bass, self.symbol = symbol.root, symbol.intervals, symbol.bass, symbol.symbol
            return
        if intervals is not None:                      # Chord(root, intervals)
            self.root = pitch_class(symbol)
            self.intervals = tuple(sorted(set(int(i) for i in intervals)))
            self.bass = None if bass is None else pitch_class(bass)
            self.symbol = detect_chord([self.root + i for i in self.intervals]) or pc_name(self.root)
            return
        if not isinstance(symbol, str) or not symbol.strip():
            raise ValueError("a chord must be a symbol string such as 'Am7'. " + _CHORD_HELP)
        s = symbol.strip()
        body, b = s, None
        m = _BASS_RE.match(s)
        if m:
            body, b = m.group(1), pitch_class(m.group(2))
        m = _CHORD_RE.match(body)
        if not m:
            raise ValueError("cannot parse chord symbol %r: it must start with a root A-G. %s" % (symbol, _CHORD_HELP))
        self.root = (_LETTER[m.group(1)] + _acc(m.group(2))) % 12
        self.intervals = _parse_quality(m.group(3), symbol)
        self.bass = b
        self.symbol = s

    def __repr__(self):
        return "Chord(%r)" % self.symbol

    def __str__(self):
        return self.symbol

    def __eq__(self, other):
        return isinstance(other, Chord) and (self.root, self.intervals, self.bass) == (other.root, other.intervals, other.bass)

    def __hash__(self):
        return hash((self.root, self.intervals, self.bass))

    @property
    def name(self):
        return self.symbol

    @property
    def pcs(self):
        """Pitch classes, root first."""
        out = []
        for i in self.intervals:
            if (self.root + i) % 12 not in out:
                out.append((self.root + i) % 12)
        return out

    @property
    def is_minor(self):
        return 3 in self.intervals and 4 not in self.intervals

    @property
    def bass_pc(self):
        """Pitch class of the lowest note (slash bass, else the root)."""
        return self.root if self.bass is None else self.bass

    def root_pitch(self, octave=2):
        """The bass note (slash bass or root) in an octave."""
        return 12 * (octave + 1) + self.bass_pc

    def tone(self, k, octave=4):
        """k-th chord tone (0 = root, 1 = third, 2 = fifth ...), wrapping upward by octaves."""
        o, i = divmod(int(k), len(self.intervals))
        return 12 * (octave + 1) + self.root + self.intervals[i] + 12 * o

    def pitches(self, octave=4, inversion=0, voicing="close", lo=None, hi=None):
        """MIDI pitches.  octave = octave of the root; inversion 1 = first inversion ...;
        voicing "close" | "open" | "drop2" | "drop3" | "shell" | "power"; lo/hi squeeze into a range."""
        ps = [12 * (octave + 1) + self.root + i for i in self.intervals]
        ps = globals()["voicing"](ps, voicing)
        ps = invert(ps, inversion)
        if self.bass is not None:
            upper = [p for p in ps if p % 12 != self.bass] or ps
            low = min(upper)
            ps = [low - ((low - self.bass) % 12 or 12)] + upper
        if lo is not None or hi is not None:
            ps = fit_range(ps, 0 if lo is None else lo, 127 if hi is None else hi)
        return sorted(ps)

    def transpose(self, semitones):
        c = Chord(self)
        c.root = (self.root + semitones) % 12
        c.bass = None if self.bass is None else (self.bass + semitones) % 12
        c.symbol = _retitle(self.symbol, semitones)
        return c

    def arpeggio(self, frames=2, octave_up=False):
        """Semitone offsets for an instrument 'arpeggio' array (the classic fake-chord trick):
        Chord("Am").arpeggio() == [0, 0, 3, 3, 7, 7]."""
        offs = list(self.intervals) + ([12] if octave_up else [])
        return [o for o in offs for _ in range(max(1, int(frames)))]


def _retitle(symbol, semitones):
    def sub(m):
        pc = (_LETTER[m.group(1)] + _acc(m.group(2)) + semitones) % 12
        return pc_name(pc, "b" in m.group(2))
    m = _BASS_RE.match(symbol)
    if m:
        return _retitle(m.group(1), semitones) + "/" + re.sub(r"^([A-G])([#b]*)", sub, m.group(2))
    return re.sub(r"^([A-G])([#b]*)", sub, symbol)


def _as_pitches(x, octave=4):
    """Chord / symbol / pitch list -> list of MIDI pitches."""
    if isinstance(x, Chord):
        return x.pitches(octave)
    if isinstance(x, str):
        s = x.strip()
        if is_note_name(s):
            return [note(s)]
        if " " in s or ("+" in s and all(is_note_name(t) for t in s.split("+"))):
            return [note(t) for t in re.split(r"[\s+]+", s) if t]
        return Chord(s).pitches(octave)
    if isinstance(x, int) and not isinstance(x, bool):
        return [note(x)]
    return [note(p) for p in x]


def chord(symbol, octave=4, inversion=0, voicing="close", lo=None, hi=None):
    """Chord symbol -> MIDI pitches.  chord("Am7") == [69, 72, 76, 79]; chord("C", 3, inversion=1)."""
    return Chord(symbol).pitches(octave, inversion, voicing, lo, hi)


def invert(pitches, n=1):
    """Inversion: move the lowest n notes up an octave (negative n: the highest notes down)."""
    ps = sorted(note(p) for p in pitches)
    for _ in range(abs(int(n))):
        if n > 0:
            ps = sorted(ps[1:] + [ps[0] + 12])
        else:
            ps = sorted([ps[-1] - 12] + ps[:-1])
    return ps


_VOICINGS = ("close", "open", "spread", "drop2", "drop3", "shell", "power")


def voicing(pitches, style="close"):
    """Re-voice a close-position chord: "close", "open"/"spread" (every 2nd note up an octave),
    "drop2", "drop3" (2nd/3rd from the top down an octave), "shell" (root, 3rd, 7th), "power" (root, 5th, octave)."""
    ps = sorted(note(p) for p in pitches)
    if style == "close" or len(ps) < 2:
        if style not in _VOICINGS:
            raise ValueError("unknown voicing %r. Valid: %s" % (style, ", ".join(_VOICINGS)))
        return ps
    if style in ("open", "spread"):
        return sorted(p + 12 if i % 2 == 1 else p for i, p in enumerate(ps))
    if style in ("drop2", "drop3"):
        k = 2 if style == "drop2" else 3
        if len(ps) < k:
            return ps
        ps[-k] -= 12
        return sorted(ps)
    if style == "shell":
        return [ps[0], ps[1], ps[3]] if len(ps) >= 4 else ps[:3]
    if style == "power":
        fifth = [p for p in ps if (p - ps[0]) % 12 == 7]
        return [ps[0], fifth[0] if fifth else ps[0] + 7, ps[0] + 12]
    raise ValueError("unknown voicing %r. Valid: %s" % (style, ", ".join(_VOICINGS)))


def fit_range(pitches, lo, hi):
    """Octave-shift a chord (then single stragglers) so every pitch lies in lo..hi."""
    lo, hi = note(lo), note(hi)
    ps = sorted(note(p) for p in pitches)
    if not ps:
        return ps
    if hi - lo < 11:
        raise ValueError("fit_range needs a range of at least an octave (got %s..%s)" % (note_name(lo), note_name(hi)))
    while ps[0] < lo:
        ps = [p + 12 for p in ps]
    while ps[-1] > hi and ps[0] - 12 >= lo:
        ps = [p - 12 for p in ps]
    out = []
    for p in ps:
        while p > hi:
            p -= 12
        while p < lo:
            p += 12
        if p not in out:
            out.append(p)
    return sorted(out)


def _move_cost(a, b):
    return (sum(min(abs(x - y) for y in a) for x in b) + sum(min(abs(x - y) for y in b) for x in a))


def voice_lead(chords, lo="C4", hi="C6", start=None, octave=4):
    """Voice a chord sequence smoothly: each chord uses the inversion/octave closest to the previous one.

    chords: list of Chord / symbols / pitch lists (or a Progression).  A string without spaces is a
    chord symbol ("G7", "C6" are chords here, not notes); "C4 E4 G4" / "C4+E4+G4" are explicit notes.
    Returns a list of pitch lists inside lo..hi.  start = pitches of the first chord (default: the
    voicing nearest the middle of the range)."""
    lo, hi = note(lo), note(hi)
    if isinstance(chords, Progression):
        chords = chords.chords
    result, prev = [], [note(p) for p in start] if start else None
    for ch in chords:
        base = None
        if isinstance(ch, str) and not re.search(r"[\s+]", ch.strip()):
            try:
                base = sorted(Chord(ch.strip()).pitches(octave))     # one token: a chord symbol first ("G7", "C6")
            except ValueError:
                base = None
        if base is None:
            base = sorted(_as_pitches(ch, octave))
        n = len(base)
        cands = []
        for inv in range(n):
            v = invert(base, inv)
            for shift in range(-5, 6):
                c = [p + 12 * shift for p in v]
                if c[0] >= lo and c[-1] <= hi:
                    cands.append(c)
        if not cands:
            cands = [fit_range(base, lo, hi)]
        if prev is None:
            mid = (lo + hi) / 2.0
            best = min(cands, key=lambda c: (abs(sum(c) / len(c) - mid), c[0]))
        else:
            pm = sum(prev) / len(prev)
            best = min(cands, key=lambda c: (_move_cost(prev, c), abs(sum(c) / len(c) - pm), c[0]))
        result.append(best)
        prev = best
    return result


# ----------------------------------------------------------------------------- progressions

_ROMAN_RE = re.compile(r"^([b#]*)(VII|VI|IV|V|III|II|I|vii|vi|iv|v|iii|ii|i)(.*)$")
_ROMAN_NUM = {"i": 1, "ii": 2, "iii": 3, "iv": 4, "v": 5, "vi": 6, "vii": 7}


def is_roman(token):
    return isinstance(token, str) and _ROMAN_RE.match(token.strip()) is not None


def roman(numeral, key="C major"):
    """Roman numeral -> Chord in a key.  roman("V7", "C major") == Chord("G7"); roman("bVII", "A minor").

    Upper case = major, lower case = minor; suffixes as in chord symbols (7, maj7, dim/°/o, ø, +, sus4, 6, 9 ...).
    Degrees are counted in the major scale for major-type keys and in the natural minor scale for
    minor-type keys (so in A minor: III = C, VI = F, VII = G; bIII / bVI / bVII are accepted as the
    same chords).  Otherwise b / # prefixes lower / raise the root (bII, #IV, and bVII in a major key).
    "V7/V" is a secondary dominant (V7 of the key of V)."""
    key = key if isinstance(key, Scale) else Scale(key)
    s = numeral.strip()
    if "/" in s:
        left, right = s.rsplit("/", 1)
        if _ROMAN_RE.match(right):
            target = roman(right, key)
            return roman(left, Scale(pc_name(target.root), "major"))
    m = _ROMAN_RE.match(s)
    if not m:
        raise ValueError("%r is not a roman numeral chord. Examples: I, V7, vi, ii7, bVII, iv6, vii° (or viio, viidim), Imaj7, V7/V" % (numeral,))
    acc, num, suffix = m.groups()
    base = SCALES["minor"] if key.is_minor else SCALES["major"]
    if key.is_minor and acc == "b" and num.lower() in ("iii", "vi", "vii"):
        acc = ""                # bIII / bVI / bVII in a minor key = the (already flat) III / VI / VII
    root = (key.root + base[_ROMAN_NUM[num.lower()] - 1] + _acc(acc)) % 12
    suffix = suffix.replace("°", "dim").replace("ø7", "m7b5").replace("ø", "m7b5")
    suffix = re.sub(r"^o(?![a-z])", "dim", suffix)          # ASCII diminished: viio, viio7
    minor = num.islower() and not suffix.startswith(("dim", "m7b5", "+", "aug"))
    name = pc_name(root, "b" in acc or key._flats) + ("m" if minor else "") + suffix
    return Chord(name)


class Progression:
    """A chord sequence with optional per-chord lengths.

    progression("Am F C G"), progression("i VI III VII", key="A minor"), progression("Am:8 F:8 C:16").
    Lengths are steps (or 2b = beats, 1bar = bars); chords without a length use `each` (default one bar)
    of the method that plays them.  '|' separators are ignored.
    """

    def __init__(self, spec, key=None, each=None):
        self.key = None if key is None else (key if isinstance(key, Scale) else Scale(key))
        self.each = each
        self.items = []                       # [(Chord, length spec or None)]
        if isinstance(spec, Progression):
            self.items = list(spec.items)
            self.key = self.key or spec.key
            self.each = each if each is not None else spec.each
            return
        tokens = spec.replace("|", " ").split() if isinstance(spec, str) else list(spec)
        if not tokens:
            raise ValueError("empty chord progression")
        for tok in tokens:
            length = None
            if isinstance(tok, (tuple, list)) and len(tok) == 2 and isinstance(tok[0], (str, Chord)):
                tok, length = tok
            if isinstance(tok, str) and ":" in tok:
                tok, length = tok.split(":", 1)
            self.items.append((self._chord(tok), length))

    def _chord(self, tok):
        if isinstance(tok, Chord):
            return tok
        if isinstance(tok, str):
            if is_roman(tok):
                if self.key is None:
                    raise ValueError("roman numeral %r needs a key: progression(%r, key='A minor') or Song(key=...)" % (tok, tok))
                return roman(tok, self.key)
            return Chord(tok)
        ps = sorted(note(p) for p in tok)
        return Chord(pc_name(ps[0]), [p - ps[0] for p in ps])

    @property
    def chords(self):
        return [c for c, _ in self.items]

    @property
    def symbols(self):
        return [c.symbol for c, _ in self.items]

    def __len__(self):
        return len(self.items)

    def __iter__(self):
        return iter(self.chords)

    def __getitem__(self, i):
        return self.chords[i]

    def __repr__(self):
        return "Progression(%r)" % " ".join(c.symbol + (":%s" % l if l is not None else "") for c, l in self.items)

    def transpose(self, semitones):
        p = Progression(self)
        p.items = [(c.transpose(semitones), l) for c, l in self.items]
        return p

    def voiced(self, lo="C4", hi="C6", start=None):
        """Smoothly voice-led pitches for every chord (see voice_lead)."""
        return voice_lead(self.chords, lo, hi, start)


def progression(spec, key=None, each=None):
    """Build a Progression from chord symbols and/or roman numerals (roman numerals need key=)."""
    return Progression(spec, key, each)


# ----------------------------------------------------------------------------- analysis

_TEMPLATES = [
    ("", (0, 4, 7)), ("m", (0, 3, 7)), ("7", (0, 4, 7, 10)), ("maj7", (0, 4, 7, 11)), ("m7", (0, 3, 7, 10)),
    ("dim", (0, 3, 6)), ("aug", (0, 4, 8)), ("sus4", (0, 5, 7)), ("sus2", (0, 2, 7)), ("m7b5", (0, 3, 6, 10)),
    ("dim7", (0, 3, 6, 9)), ("6", (0, 4, 7, 9)), ("m6", (0, 3, 7, 9)), ("add9", (0, 2, 4, 7)),
    ("madd9", (0, 2, 3, 7)), ("9", (0, 2, 4, 7, 10)), ("maj9", (0, 2, 4, 7, 11)), ("m9", (0, 2, 3, 7, 10)),
    ("mMaj7", (0, 3, 7, 11)), ("7sus4", (0, 5, 7, 10)), ("5", (0, 7)), ("", (0, 4)), ("m", (0, 3)),
]
_CHORD_ROOTS = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"]     # usual chord-root spelling


def detect_chord(pitches, bass=None):
    """Name the chord formed by some pitches (or a {pitch_class: weight} dict).  Returns e.g. "Am7",
    "F/A", "Bb", "C5", a single note name for one pitch class, or None when nothing fits / no notes.
    Roots are spelled C C# D Eb E F F# G Ab A Bb B."""
    if isinstance(pitches, dict):
        weights = {int(k) % 12: float(v) for k, v in pitches.items() if v > 0}
    else:
        ps = [note(p) for p in pitches]
        weights = {}
        for p in ps:
            weights[p % 12] = weights.get(p % 12, 0) + 1.0
        if bass is None and ps:
            bass = min(ps)
    if not weights:
        return None
    top = max(weights.values())
    pcs = {pc for pc, w in weights.items() if w >= 0.08 * top}
    bass_pc = None if bass is None else int(bass) % 12
    if len(pcs) == 1:
        return _CHORD_ROOTS[next(iter(pcs))]
    best = None
    for root in range(12):
        if root not in pcs:
            continue
        rel = {(pc - root) % 12 for pc in pcs}
        for order, (name, tpl) in enumerate(_TEMPLATES):
            t = set(tpl)
            missing, extra = t - rel, rel - t
            if missing and not (missing == {7} and len(t) > 3):
                continue
            score = 2.0 * len(t & rel) - 1.5 * len(missing) - 2.2 * len(extra)
            score += 0.6 if root == bass_pc else 0.0
            score += 0.3 * weights.get(root, 0) / top - 0.01 * order
            if best is None or score > best[0]:
                best = (score, root, name, tpl, extra)
    if best is None or len(best[4]) > 1:
        return None
    _, root, name, tpl, _ = best
    out = _CHORD_ROOTS[root] + name
    if bass_pc is not None and bass_pc != root and (bass_pc - root) % 12 in tpl:
        out += "/" + _CHORD_ROOTS[bass_pc]
    return out


_KS_MAJOR = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88]
_KS_MINOR = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17]


def _corr(a, b):
    n = len(a)
    ma, mb = sum(a) / n, sum(b) / n
    num = sum((x - ma) * (y - mb) for x, y in zip(a, b))
    den = (sum((x - ma) ** 2 for x in a) * sum((y - mb) ** 2 for y in b)) ** 0.5
    return num / den if den else 0.0


def detect_key(pitches):
    """Guess the key from pitches (list, weights ignored) or a {pitch_class: weight} dict.
    Returns (name, confidence 0..1), e.g. ("A minor", 0.83); (None, 0.0) without notes."""
    hist = [0.0] * 12
    if isinstance(pitches, dict):
        for k, v in pitches.items():
            hist[int(k) % 12] += float(v)
    else:
        for p in pitches:
            hist[note(p) % 12] += 1.0
    if not any(hist):
        return (None, 0.0)
    best = None
    for root in range(12):
        rot = hist[root:] + hist[:root]
        for mode, prof in (("major", _KS_MAJOR), ("minor", _KS_MINOR)):
            c = _corr(rot, prof)
            if best is None or c > best[0]:
                best = (c, root, mode)
    c, root, mode = best
    return (Scale(pc_name(root), mode).name, round(max(0.0, c), 2))
