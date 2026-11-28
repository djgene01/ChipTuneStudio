"""Patterns (clips) and the seq text notation.

A Pattern is a reusable list of note events with a length in steps.  Build one with pattern("..."),
transform it (every method returns a NEW pattern), then put it on tracks with track.place(p, at=...).
"""

import math
import random
import re

from .theory import Chord, Scale, is_note_name, note, note_name

__all__ = ["Ev", "Pattern", "Clip", "pattern", "parse_length", "rng", "grid_hits"]


def rng(seed=0):
    """A seeded random.Random - use it instead of the global random module so songs are reproducible."""
    return random.Random(seed)


class Ev:
    """One note event inside a Pattern: start, length (steps), pitch (MIDI), volume (0..15 or None =
    default), instrument (name / id or None = the track's instrument), velocity (0..127 or None =
    follows the volume) and pan (-1..1 offset to the track pan, or None) - the last two are studio-console
    features."""
    __slots__ = ("start", "length", "pitch", "volume", "instrument", "velocity", "pan")

    def __init__(self, start, length, pitch, volume=None, instrument=None, velocity=None, pan=None):
        self.start, self.length, self.pitch, self.volume, self.instrument = start, length, pitch, volume, instrument
        self.velocity, self.pan = velocity, pan

    def copy(self, **changes):
        e = Ev(self.start, self.length, self.pitch, self.volume, self.instrument, self.velocity, self.pan)
        for k, v in changes.items():
            setattr(e, k, v)
        return e

    @property
    def end(self):
        return self.start + self.length

    def __repr__(self):
        extra = (("" if self.volume is None else " v%d" % self.volume) + ("" if self.instrument is None else " i=%s" % self.instrument)
                 + ("" if self.velocity is None else " vel%d" % self.velocity) + ("" if self.pan is None else " pan%+g" % self.pan))
        return "<%s @%d len %d%s>" % (note_name(self.pitch), self.start, self.length, extra)

    def __eq__(self, other):
        return isinstance(other, Ev) and all(getattr(self, k) == getattr(other, k) for k in Ev.__slots__)

    def __hash__(self):
        return hash((self.start, self.length, self.pitch))


def parse_length(spec, steps_per_beat=4, beats_per_bar=4, what="length"):
    """Length spec -> whole steps.  12 or "12" = steps, "2b" = 2 beats, "0.5b" = half a beat, "1bar" = one bar."""
    if isinstance(spec, bool):
        raise ValueError("%s must be a number of steps, not a bool" % what)
    if isinstance(spec, (int, float)):
        v = float(spec)
    else:
        m = re.match(r"^(\d+(?:\.\d+)?|\.\d+)(bars|bar|b)?$", str(spec).strip().lower())
        if not m:
            raise ValueError("bad %s %r: use steps (4), beats (2b, 0.5b) or bars (1bar)" % (what, spec))
        v = float(m.group(1))
        if m.group(2) == "b":
            v *= steps_per_beat
        elif m.group(2):
            v *= steps_per_beat * beats_per_bar
    if abs(v - round(v)) > 1e-9 or round(v) < 1:
        raise ValueError("%s %r is %g steps - it must be a whole number of steps >= 1 (1 beat = %d steps)" % (what, spec, v, steps_per_beat))
    return int(round(v))


_GRID_REST = ".-_ "


def grid_hits(grid, levels=(15, 12, 6)):
    """Rhythm-grid string -> list of (index, volume, sustain_cells).

    One character per cell: X accent, x hit, o ghost (soft), 1-9 explicit volume, . rest,
    - or ~ after a hit holds it one more cell.  Spaces and | are ignored (use them for readability)."""
    cells = [c for c in str(grid) if c not in " |\t\n"]
    hits = []
    for i, c in enumerate(cells):
        if c == "X":
            v = levels[0]
        elif c == "x":
            v = levels[1]
        elif c == "o":
            v = levels[2]
        elif c.isdigit() and c != "0":
            v = int(c)
        elif c in "-~":
            if hits and hits[-1][0] + hits[-1][2] == i:
                hits[-1][2] += 1
            continue
        elif c in "._0":
            continue
        else:
            raise ValueError("bad character %r in rhythm grid %r. Use X (accent) x (hit) o (ghost) 1-9 (volume) "
                             ". (rest) - (hold); spaces and | are ignored." % (c, grid))
        hits.append([i, v, 1])
    return [tuple(h) for h in hits], len(cells)


_SEQ_HELP = ("seq grammar: NOTE[:LEN][:vVOL][:iINSTRUMENT][:velVELOCITY][:panPAN] e.g. E5:4 G#4:2:v12 ; rests R - . ; chords [C4 E4 G4]:4 or "
             "C4+E4+G4:4 or a symbol Am7:8 (Am7@3:8 = root in octave 3) ; ~ ties/extends the previous note ; | bar line ; "
             "L4 / V12 set the default length / volume ; (C4 E4)*3 repeats ; LEN in steps, or 2b beats, 1bar bars.")
_TOKEN_RE = re.compile(r"\[[^\]]*\]\S*|\S+")
_REPEAT_RE = re.compile(r"\(([^()]*)\)\s*\*\s*(\d+)")
_PAREN_RE = re.compile(r"\(([^()]*)\)(?!\s*\*)")


def _expand_repeats(text):
    for _ in range(200):
        m = _REPEAT_RE.search(text)
        if m:
            text = text[:m.start()] + " " + " ".join([m.group(1)] * int(m.group(2))) + " " + text[m.end():]
            continue
        m = _PAREN_RE.search(text)
        if m:
            text = text[:m.start()] + " " + m.group(1) + " " + text[m.end():]
            continue
        break
    if "(" in text or ")" in text:
        raise ValueError("unbalanced parentheses in seq. Repeat groups look like (C4:2 E4:2)*3. " + _SEQ_HELP)
    return text


def _seq_error(token, index, why):
    return ValueError("seq token #%d %r: %s. %s" % (index, token, why, _SEQ_HELP))


class Pattern:
    """A list of note events (Ev) plus a length in steps.  All transforms return a new Pattern.

    Pattern("C4:4 E4:4")  is the same as pattern("C4:4 E4:4").  p + q joins, p * 3 repeats, p | q overlays.
    """

    def __init__(self, events=(), length=None, **seq_options):
        self.bar_errors = []
        if isinstance(events, str):
            p = pattern(events, **seq_options)
            self.events, self.length, self.bar_errors = p.events, p.length, p.bar_errors
            return
        if isinstance(events, Pattern):
            events, length = events.events, events.length if length is None else length
        self.events = sorted((e.copy() for e in events), key=lambda e: (e.start, e.pitch))
        self.length = int(length) if length is not None else max([e.end for e in self.events] or [0])

    # ---- basics
    def __repr__(self):
        return "<Pattern %d notes, %d steps>" % (len(self.events), self.length)

    def __len__(self):
        return len(self.events)

    def __iter__(self):
        return iter(self.events)

    def __eq__(self, other):
        return isinstance(other, Pattern) and self.length == other.length and self.events == other.events

    def __hash__(self):
        return id(self)

    @classmethod
    def from_notes(cls, notes, length=None):
        """From tuples (start, length, pitch[, volume[, instrument[, velocity[, pan]]]])."""
        return cls([Ev(int(n[0]), int(n[1]), note(n[2]), *n[3:7]) for n in notes], length)

    def copy(self):
        return Pattern(self.events, self.length)

    def _map(self, fn, length=None):
        return Pattern([fn(e.copy()) for e in self.events], self.length if length is None else length)

    @property
    def end(self):
        """Step where the last note ends (<= length)."""
        return max([e.end for e in self.events] or [0])

    def pitches(self):
        return [e.pitch for e in self.events]

    def groups(self):
        """Events grouped by start step: [(start, [Ev, ...]), ...] - a group of 2+ is a chord."""
        out = []
        for e in self.events:
            if out and out[-1][0] == e.start:
                out[-1][1].append(e)
            else:
                out.append((e.start, [e]))
        return out

    def text(self):
        """Compact one-line description, e.g. "0:E5/4 4:[C4 E4 G4]/4"."""
        parts = []
        for s, evs in self.groups():
            names = " ".join(note_name(e.pitch) for e in evs)
            parts.append("%d:%s/%d" % (s, names if len(evs) == 1 else "[%s]" % names, max(e.length for e in evs)))
        return " ".join(parts)

    # ---- pitch
    def transpose(self, semitones):
        """Shift every pitch by semitones."""
        def f(e):
            e.pitch += int(semitones)
            if not 0 <= e.pitch <= 127:
                raise ValueError("transpose(%d) moves a note outside MIDI range 0..127" % semitones)
            return e
        return self._map(f)

    def octave(self, octaves):
        """Shift by whole octaves (+1 = an octave up)."""
        return self.transpose(12 * int(octaves))

    def diatonic(self, scale, steps):
        """Transpose inside a scale by scale steps (2 = a third up), keeping every note in the key."""
        sc = scale if isinstance(scale, Scale) else Scale(scale)
        return self._map(lambda e: e.copy(pitch=sc.step(e.pitch, steps)))

    def snap(self, scale):
        """Move every pitch to the nearest note of a scale."""
        sc = scale if isinstance(scale, Scale) else Scale(scale)
        return self._map(lambda e: e.copy(pitch=sc.snap(e.pitch)))

    def top(self):
        """Only the highest note of every chord (a monophonic melody line)."""
        return Pattern([max(evs, key=lambda e: e.pitch) for _, evs in self.groups()], self.length)

    def bottom(self):
        """Only the lowest note of every chord."""
        return Pattern([min(evs, key=lambda e: e.pitch) for _, evs in self.groups()], self.length)

    # ---- time
    def repeat(self, times):
        """Play the pattern `times` times in a row."""
        times = int(times)
        if times < 0:
            raise ValueError("repeat count must be >= 0")
        return Pattern([e.copy(start=e.start + k * self.length) for k in range(times) for e in self.events], self.length * times)

    def __mul__(self, times):
        return self.repeat(times)

    def __add__(self, other):
        other = other if isinstance(other, Pattern) else Pattern(other)
        return Pattern(self.events + [e.copy(start=e.start + self.length) for e in other.events], self.length + other.length)

    then = __add__

    def __or__(self, other):
        other = other if isinstance(other, Pattern) else Pattern(other)
        return Pattern(self.events + other.events, max(self.length, other.length))

    overlay = __or__

    def reverse(self):
        """Play backwards (each note keeps its length)."""
        span = max([self.length] + [e.end for e in self.events])     # notes ringing past the end still fit
        return self._map(lambda e: e.copy(start=span - e.end))

    def stretch(self, factor):
        """Multiply all times by factor (2 = half speed, 0.5 = double speed).  Note starts and ends are
        rounded to the nearest step (halves up), so the result stays as even as the grid allows; notes that
        land on the same step (e.g. 1-step notes at 0.5) end up stacked."""
        if factor <= 0:
            raise ValueError("stretch factor must be > 0")

        def r(x):
            return int(math.floor(x * factor + 0.5))
        return Pattern([e.copy(start=r(e.start), length=max(1, r(e.end) - r(e.start))) for e in self.events],
                       max(1, r(self.length)))

    def slice(self, start, end=None):
        """The part between two steps, re-based to start at 0; notes crossing `end` are cut there."""
        end = self.length if end is None else int(end)
        start = int(start)
        if not 0 <= start < end:
            raise ValueError("slice(start, end) needs 0 <= start < end (got %d, %d)" % (start, end))
        evs = [e.copy(start=e.start - start, length=min(e.end, end) - e.start) for e in self.events if start <= e.start < end]
        return Pattern(evs, end - start)

    def shift(self, steps):
        """Delay everything by steps (the pattern grows); negative moves earlier (notes must stay >= 0)."""
        steps = int(steps)
        if any(e.start + steps < 0 for e in self.events):
            raise ValueError("shift(%d) would move a note before step 0" % steps)
        return Pattern([e.copy(start=e.start + steps) for e in self.events], max(0, self.length + steps))

    def with_length(self, length):
        """Same notes, different total length (pads with silence or cuts notes at the new end)."""
        length = int(length)
        evs = [e.copy(length=min(e.end, length) - e.start) for e in self.events if e.start < length]
        return Pattern(evs, length)

    def gate(self, fraction):
        """Shorten (or lengthen) every note to fraction of its length (0.5 = staccato); minimum 1 step."""
        return self._map(lambda e: e.copy(length=max(1, int(round(e.length * fraction)))))

    # ---- dynamics / instrument
    def with_volume(self, volume):
        """Set every note's volume (0..15)."""
        v = _vol(volume)
        return self._map(lambda e: e.copy(volume=v))

    def scale_volume(self, factor):
        """Multiply every note's volume (unset volumes count as 15)."""
        return self._map(lambda e: e.copy(volume=_vol(round((15 if e.volume is None else e.volume) * factor), clamp=True)))

    def fade(self, start_volume, end_volume):
        """Linear volume ramp over the pattern (crescendo / decrescendo)."""
        a, b = _vol(start_volume), _vol(end_volume)
        span = max(1, self.length)
        return self._map(lambda e: e.copy(volume=_vol(round(a + (b - a) * e.start / span), clamp=True)))

    def humanize(self, amount=2, seed=0, velocity=0):
        """Random volume variation of up to +-amount (seeded, reproducible); volumes stay within 1..15.
        velocity = also vary the key velocity by up to +-velocity (0..127 scale; notes without a velocity
        start from the one their volume implies).  humanize(0, velocity=12) varies only the velocity -
        the brightness of DX / filtered instruments - and leaves the loudness alone."""
        r = random.Random(seed)
        amount, velocity = int(amount), int(velocity)

        def f(e):
            vol = 15 if e.volume is None else e.volume
            if amount or not velocity:
                e.volume = max(1, min(15, vol + r.randint(-amount, amount)))
            if velocity:
                base = e.velocity if e.velocity is not None else int(round(vol / 15.0 * 127))
                e.velocity = max(1, min(127, base + r.randint(-velocity, velocity)))
            return e
        return self._map(f)

    def with_velocity(self, velocity):
        """Set every note's key velocity (0..127; None = follow the volume again).  Velocity does not
        change the loudness: it makes DX patches and filters with velocity_amount brighter (studio console)."""
        v = None if velocity is None else _velocity(velocity)
        return self._map(lambda e: e.copy(velocity=v))

    def with_pan(self, pan):
        """Set every note's pan offset (-1 left .. 1 right, added to the track pan; None = none).  Studio console."""
        p = None if pan is None else _pan(pan)
        return self._map(lambda e: e.copy(pan=p))

    def spread_pan(self, width=0.6):
        """Pan the notes by pitch: the lowest note of the pattern at -width, the highest at +width
        (wide arpeggios / chords).  Studio console."""
        width = _pan(width)
        if not self.events:
            return self.copy()
        lo, hi = min(e.pitch for e in self.events), max(e.pitch for e in self.events)
        span = float(max(1, hi - lo))
        return self._map(lambda e: e.copy(pan=round(-width + 2 * width * (e.pitch - lo) / span, 3)))

    def with_instrument(self, instrument):
        """Play every note with an instrument (name or id) instead of the track's instrument."""
        return self._map(lambda e: e.copy(instrument=instrument))

    def accent(self, every, boost=3, offset=0, velocity=None):
        """Raise the volume of notes that start on every Nth step (e.g. every beat).  velocity = also
        give those notes this key velocity (0..127) - with boost=0 an accent of brightness only."""
        vel = None if velocity is None else _velocity(velocity)

        def f(e):
            if (e.start - offset) % every:
                return e
            e = e.copy(volume=_vol((15 if e.volume is None else e.volume) + boost, clamp=True))
            return e if vel is None else e.copy(velocity=vel)
        return self._map(f)


Clip = Pattern


def _vol(v, clamp=False):
    if isinstance(v, float) and 0 < v < 1:
        raise ValueError("note volume is 0..15 (tracker style), got %r - did you mean %d? (track.volume is the 0..1 mix level)" % (v, round(v * 15)))
    v = int(round(v))
    if clamp:
        return max(0, min(15, v))
    if not 0 <= v <= 15:
        raise ValueError("note volume must be 0..15, got %r" % (v,))
    return v


def _velocity(v):
    """Key velocity 0..127."""
    if isinstance(v, bool) or not isinstance(v, (int, float)):
        raise ValueError("velocity must be a number 0..127, got %r" % (v,))
    if isinstance(v, float) and 0 < v < 1:
        raise ValueError("velocity is 0..127 (MIDI style), got %r - did you mean %d?" % (v, round(v * 127)))
    v = int(round(v))
    if not 0 <= v <= 127:
        raise ValueError("velocity must be 0..127, got %r" % (v,))
    return v


def _pan(v):
    """Pan -1 (left) .. 1 (right)."""
    if isinstance(v, bool) or not isinstance(v, (int, float)) or not -1 <= v <= 1:
        raise ValueError("pan must be a number -1 (left) .. 1 (right), got %r" % (v,))
    return int(v) if float(v).is_integer() else float(v)


def pattern(text, length=1, volume=None, instrument=None, octave=4, steps_per_beat=4, beats_per_bar=4, check_bars=False):
    """Parse seq notation into a Pattern (see the grammar in API.md).

    length = default note length in steps, volume / instrument = defaults for notes without :v / :i,
    octave = root octave for chord symbols.  With check_bars=True, pattern.bar_errors lists every '|'
    that does not fall on a bar boundary."""
    if isinstance(text, Pattern):
        return text.copy()
    if not isinstance(text, str):
        raise TypeError("seq text must be a string, got %s. %s" % (type(text).__name__, _SEQ_HELP))
    bar = steps_per_beat * beats_per_bar

    def plen(spec, tok, idx):
        try:
            return parse_length(spec, steps_per_beat, beats_per_bar)
        except ValueError as ex:
            raise _seq_error(tok, idx, str(ex)) from None

    default_len = parse_length(length, steps_per_beat, beats_per_bar, "default length")
    default_vol = None if volume is None else _vol(volume)
    events, cursor, last, bar_errors, bar_count = [], 0, [], [], 0
    tokens = _TOKEN_RE.findall(_expand_repeats(text))
    for idx, tok in enumerate(tokens, 1):
        if set(tok) <= set("|"):
            bar_count += 1
            if cursor % bar:
                bar_errors.append("bar line #%d is at step %d (bar %d + %d steps), not on a bar boundary (1 bar = %d steps)"
                                  % (bar_count, cursor, cursor // bar, cursor % bar, bar))
            continue
        if tok.startswith("["):
            close = tok.find("]")
            if close < 0:
                raise _seq_error(tok, idx, "missing ]")
            head, mods = tok[:close + 1], tok[close + 1:]
            if mods and not mods.startswith(":"):
                raise _seq_error(tok, idx, "expected ':' after ]")
            mods = mods[1:].split(":") if mods else []
        else:
            parts = tok.split(":")
            head, mods = parts[0], parts[1:]
        # directives
        m = re.match(r"^[Ll](\d+(?:\.\d+)?(?:bars|bar|b)?)$", head)
        if m and not mods:
            default_len = plen(m.group(1), tok, idx)
            continue
        m = re.match(r"^[Vv](\d+)$", head)
        if m and not mods:
            default_vol = _vol(int(m.group(1)))
            continue
        ln, vol, inst, vel, pan = default_len, default_vol, instrument, None, None
        for mod in mods:
            if not mod:
                raise _seq_error(tok, idx, "empty modifier (stray ':')")
            low = mod.lower()
            if low.startswith("vel") or low.startswith("pan"):
                try:
                    if low.startswith("vel"):
                        if not low[3:].isdigit():
                            raise ValueError("bad")
                        vel = _velocity(int(low[3:]))
                    else:
                        pan = _pan({"l": -1.0, "r": 1.0, "c": 0.0}[low[3:]] if low[3:] in ("l", "r", "c") else float(low[3:]))
                except ValueError as ex:
                    why = str(ex) if "must be" in str(ex) else (
                        "bad modifier %r: velocity is :vel0 .. :vel127, pan is :pan-1 .. :pan1 (e.g. :pan-0.5, :panL, :panR)" % mod)
                    raise _seq_error(tok, idx, why) from None
            elif re.match(r"^[vV]\d+$", mod):
                try:
                    vol = _vol(int(mod[1:]))
                except ValueError as ex:
                    raise _seq_error(tok, idx, str(ex)) from None
            elif mod[0] in "iI" and len(mod) > 1:
                inst = int(mod[1:]) if mod[1:].isdigit() else mod[1:]
            elif re.match(r"^[\d.]", mod):
                ln = plen(mod, tok, idx)
            else:
                raise _seq_error(tok, idx, "unknown modifier %r (use a length, vVOL, iINSTRUMENT, velVELOCITY or panPAN)" % mod)
        # what is it?
        if head in ("R", "r", "-", ".", "_"):
            cursor += ln
            last = []
            continue
        if head == "~":
            if not last:
                raise _seq_error(tok, idx, "a tie (~) needs a note or chord before it")
            for e in last:
                e.length += ln
            cursor += ln
            continue
        if head.startswith("["):
            names = head[1:-1].replace(",", " ").split()
            if not names:
                raise _seq_error(tok, idx, "empty chord brackets")
            try:
                pitches = [note(n) for n in names]
            except ValueError as ex:
                raise _seq_error(tok, idx, str(ex)) from None
        elif is_note_name(head) or head.isdigit():
            try:
                pitches = [note(head)]
            except ValueError as ex:
                raise _seq_error(tok, idx, str(ex)) from None
        elif "+" in head and all(is_note_name(t) for t in head.split("+")):
            pitches = [note(t) for t in head.split("+")]
        else:
            sym, _, oct_text = head.partition("@")
            if oct_text and not re.match(r"^-?\d+$", oct_text):
                raise _seq_error(tok, idx, "the octave after @ must be a number")
            try:
                pitches = Chord(sym).pitches(int(oct_text) if oct_text else octave)
            except ValueError as ex:
                raise _seq_error(tok, idx, "not a note, rest or chord (%s)" % ex) from None
            if any(not 0 <= p <= 127 for p in pitches):
                raise _seq_error(tok, idx, "chord is outside the MIDI range 0..127")
        last = [Ev(cursor, ln, p, vol, inst, vel, pan) for p in sorted(set(pitches))]
        events += last
        cursor += ln
    p = Pattern(events, cursor)
    p.bar_errors = bar_errors if check_bars else []
    return p
