"""DrumKit: drum piece names -> (track, instrument, pitch), auto-detected from the console's instruments.

Works for the polyphonic studio console (pieces ring over each other on the drum tracks) and for real
consoles where drums share monophonic noise / DPCM / sample channels (pieces that land on the same
step of the same channel are merged by priority: kick > snare > clap > rim > toms > crash > open hat >
hat > ride > shaker).
"""

from .catalog import kind_ok, norm
from .pattern import _vol, grid_hits

__all__ = ["DrumKit", "DRUM_PIECES", "PERCUSSION"]

# priority order: earlier wins when two pieces hit the same step of a mono channel
DRUM_PIECES = ["kick", "snare", "clap", "rim", "tom_low", "tom_mid", "tom_hi", "crash", "open_hat", "hat", "ride", "shaker"]
_ALIASES = {
    "bd": "kick", "bassdrum": "kick", "k": "kick", "sd": "snare", "s": "snare", "sn": "snare", "cp": "clap",
    "rimshot": "rim", "hh": "hat", "h": "hat", "hihat": "hat", "closedhat": "hat", "ch": "hat",
    "oh": "open_hat", "openhat": "open_hat", "openhihat": "open_hat", "tom": "tom_mid", "tomlow": "tom_low",
    "lowtom": "tom_low", "tommid": "tom_mid", "midtom": "tom_mid", "tomhi": "tom_hi", "hitom": "tom_hi",
    "hightom": "tom_hi", "tomhigh": "tom_hi", "cymbal": "crash", "cr": "crash", "rd": "ride", "sh": "shaker",
}
_HINTS = {
    "kick": ("kick",), "snare": ("snare",), "clap": ("clap",), "rim": ("rim",), "tom_low": ("tomlow",),
    "tom_mid": ("tommid",), "tom_hi": ("tomhi",), "crash": ("crash",), "open_hat": ("openhat",),
    "hat": ("hat",), "ride": ("ride",), "shaker": ("shaker",),
}
# piece -> the word(s) after the kit name in the drum-machine instrument names ("808 Tom Low")
_KIT_LABELS = {"kick": "Kick", "snare": "Snare", "clap": "Clap", "rim": "Rim", "tom_low": "Tom Low", "tom_mid": "Tom Mid",
               "tom_hi": "Tom Hi", "crash": "Crash", "open_hat": "Open Hat", "hat": "Hat", "ride": "Ride", "shaker": "Shaker",
               "cowbell": "Cowbell", "clave": "Clave"}
_FALLBACK = {"clap": "snare", "rim": "snare", "ride": "hat", "shaker": "hat", "open_hat": "hat", "crash": "open_hat"}
_HAT_FAMILY = ("hat", "open_hat", "ride", "shaker")
# short names for the studio console's General MIDI percussion set ("GM ..." instruments): song.drums(conga="x..x..x.")
PERCUSSION = {
    "conga": "GM Conga Hi", "congahi": "GM Conga Hi", "congalow": "GM Conga Low", "congamute": "GM Conga Mute",
    "bongo": "GM Bongo Hi", "bongohi": "GM Bongo Hi", "bongolow": "GM Bongo Low", "timbale": "GM Timbale Hi",
    "timbalehi": "GM Timbale Hi", "timbalelow": "GM Timbale Low", "agogo": "GM Agogo Hi", "agogohi": "GM Agogo Hi",
    "agogolow": "GM Agogo Low", "cabasa": "GM Cabasa", "maracas": "GM Maracas", "tambourine": "GM Tambourine",
    "triangle": "GM Triangle Open", "triangleopen": "GM Triangle Open", "trianglemute": "GM Triangle Mute",
    "whistle": "GM Whistle Short", "whistlelong": "GM Whistle Long", "guiro": "GM Guiro Short", "guirolong": "GM Guiro Long",
    "claves": "GM Claves", "woodblock": "GM Wood Block Hi", "woodblockhi": "GM Wood Block Hi", "woodblocklow": "GM Wood Block Low",
    "cuica": "GM Cuica Open", "cuicamute": "GM Cuica Mute", "vibraslap": "GM Vibraslap", "splash": "GM Splash", "china": "GM China",
    "ridebell": "GM Ride Bell", "sticks": "GM Sticks", "jinglebell": "GM Jingle Bell", "belltree": "GM Bell Tree",
    "castanets": "GM Castanets", "surdo": "GM Surdo Open", "surdomute": "GM Surdo Mute", "pedalhat": "GM Pedal Hat",
}
_DEFAULT_LENGTH = {"crash": 4, "open_hat": 2, "ride": 2}


class DrumPiece:
    """One kit piece: name, track (Track), instrument (Instrument), pitch (MIDI), note (how it was chosen)."""

    def __init__(self, name, track, instrument, pitch, note=""):
        self.name, self.track, self.instrument, self.pitch, self.note = name, track, instrument, pitch, note

    def __repr__(self):
        return "<DrumPiece %s: %s on '%s' pitch %d>" % (self.name, self.instrument.name, self.track.name, self.pitch)


class DrumKit:
    """song.kit - maps kit piece names to the console's drum instruments.

    Pieces: kick snare clap rim tom_low tom_mid tom_hi crash open_hat hat ride shaker (aliases: bd sd hh
    oh tom cymbal ...).  Any drum instrument name of the song also works as a piece name
    (song.drums(**{"Chip Kick": "x..."})).  Pieces the console lacks fall back to the nearest one
    (clap/rim -> snare, open_hat/ride/shaker -> hat, crash -> open_hat, toms -> re-pitched tom or snare).
    DrumKit(song, track="Noise") forces every piece onto one track.

    Studio console: kit.use("808") / kit.use("909") switches every piece to the synthesised drum machine
    of that name ("808 Kick", "909 Open Hat" ...; adds the pieces cowbell and clave when the kit has
    them), kit.use("default") goes back to the sampled kit.  Pieces a kit lacks keep their mapping."""

    def __init__(self, song, track=None):
        self.song = song
        self.cursor = 0
        self.pieces = {}
        self._forced = None if track is None else song.track(track)
        self._detect()

    # ---- detection
    def _drum_instruments(self):
        return [i for i in self.song.instruments if i.is_drum]

    def _channels_for(self, inst):
        """[(rank, track)] where the instrument can live; lower rank = better home."""
        out = []
        song = self.song
        for t in song.tracks:
            if not kind_ok(inst.kind, t.kind):
                continue
            if self._forced is not None:
                if t is self._forced:
                    out.append((1, t))
                continue
            default = song._find_instrument(t.spec.default_instrument)
            drum_default = default is not None and default.is_drum
            drum_role = t.role.startswith("drum") or t.role.startswith("perc")
            if norm(t.spec.default_instrument) == norm(inst.name) and (drum_default or drum_role):
                out.append((1, t))
            elif drum_role:
                out.append((2, t))
            elif drum_default:
                out.append((3, t))
        return out

    def _candidates(self, piece):
        hints = _HINTS[piece]
        out = []
        for i in self._drum_instruments():
            n = norm(i.name)
            if not any(h in n for h in hints) or i.name.startswith("GM "):      # the "GM ..." percussion set belongs to no kit
                continue
            if piece == "hat" and "open" in n:
                continue
            out.append(i)
        return out

    def _pick(self, piece, hat_track, head_track):
        best = None
        for order, inst in enumerate(self._candidates(piece)):
            exact = norm(inst.name) in _HINTS[piece]
            for rank, t in self._channels_for(inst):
                score = rank * 10 + (0 if exact else 0.5) + order * 0.01
                if piece not in _HAT_FAMILY and hat_track is not None and t is hat_track:
                    score += 15
                if head_track is not None and t is not head_track:
                    score += 1
                if piece in ("kick", "snare", "tom_low", "tom_mid", "tom_hi") and t.kind == "noise" and rank > 1:
                    score += 2
                if best is None or score < best[0]:
                    best = (score, inst, t)
        if best is None:
            return None
        _, inst, t = best
        return DrumPiece(piece, t, inst, self._clamp(t, inst.default_note))

    @staticmethod
    def _clamp(track, pitch):
        return max(track.min_note, min(track.max_note, int(pitch)))

    def _detect(self):
        p = self.pieces = {}
        hat = self._pick("hat", None, None)
        hat_track = hat.track if hat else None
        kick = self._pick("kick", hat_track, None)
        if kick:
            p["kick"] = kick
        head = kick.track if kick else None
        for name in ("snare", "clap", "rim", "tom_low", "tom_mid", "tom_hi", "crash"):
            got = self._pick(name, hat_track, head)
            if got:
                p[name] = got
        if hat:
            p["hat"] = hat
        for name in ("open_hat", "ride", "shaker"):
            got = self._pick(name, None, hat_track)
            if got:
                p[name] = got
        # generic single "Tom" instrument -> three pitches
        missing_toms = [n for n in ("tom_low", "tom_mid", "tom_hi") if n not in p]
        if missing_toms:
            generic = None
            for inst in self._drum_instruments():
                if "tom" in norm(inst.name):
                    homes = sorted(self._channels_for(inst), key=lambda rt: (rt[0] + (15 if rt[1] is hat_track else 0), rt[1] is not head))
                    if homes:
                        generic = (inst, homes[0][1])
                        break
            if generic:
                inst, t = generic
                dn = inst.default_note
                offs = (-5, 0, 4) if dn + 4 <= t.max_note else (-7, -3, 0)
                for name, o in zip(("tom_low", "tom_mid", "tom_hi"), offs):
                    if name not in p:
                        p[name] = DrumPiece(name, t, inst, self._clamp(t, dn + o), "re-pitched %s" % inst.name)
            elif "snare" in p:
                sn = p["snare"]
                for name, o in zip(("tom_low", "tom_mid", "tom_hi"), (-9, -6, -3)):
                    if name not in p:
                        p[name] = DrumPiece(name, sn.track, sn.instrument, self._clamp(sn.track, sn.pitch + o), "no tom here: lower-pitched %s" % sn.instrument.name)
        for _ in range(3):
            for name, fb in _FALLBACK.items():
                if name not in p and fb in p:
                    src = p[fb]
                    p[name] = DrumPiece(name, src.track, src.instrument, src.pitch, "no %s here: uses %s" % (name.replace("_", " "), src.instrument.name))

    # ---- configuration
    def map(self, piece, instrument=None, track=None, pitch=None):
        """(Re)define a piece: kit.map("kick", instrument="Tri Kick", track="Triangle", pitch="C4").
        New piece names are allowed (kit.map("zap", instrument="Laser", track="FX", pitch="C6"))."""
        key = self._key(piece, allow_new=True)
        old = self.pieces.get(key)
        inst = self.song.instrument(instrument) if instrument is not None else (old.instrument if old else None)
        if inst is None:
            raise ValueError("kit.map(%r) needs instrument= (one of: %s)" % (piece, ", ".join(i.name for i in self._drum_instruments())))
        if track is not None:
            t = self.song.track(track)
        elif old is not None and (instrument is None or (inst.data.get("drum") is not None and kind_ok(inst.kind, old.track.kind))):
            t = old.track                              # a drum-machine voice replaces the piece where it is (keeps hat chokes)
        else:
            homes = sorted(self._channels_for(inst), key=lambda rt: rt[0])
            if not homes:
                raise ValueError("no drum channel found for instrument '%s' (for kind '%s') - pass track=" % (inst.name, inst.kind))
            t = homes[0][1]
        if pitch is None:
            pitch = old.pitch if (old is not None and instrument is None) else (inst.default_note if inst.default_note is not None else 60)
        from .theory import note
        self.pieces[key] = DrumPiece(key, t, inst, note(pitch), "mapped by script")
        return self

    def use(self, kit):
        """Switch the kit: "808" or "909" (the synthesised drum machines of the studio console) or
        "default" (the kit detected from the console).  Every piece is mapped to the instrument
        "<kit> <Piece>" ("808 Kick", "808 Tom Low" ...); a piece the kit lacks keeps its current mapping
        (the 909 has no shaker / cowbell / clave, the 808 no ride).  Pieces stay on the track they are on
        (a kit.map(piece, track=...) made before is kept); the open hat moves to the closed hat's track so
        the closed hat can choke it.  Instruments you created with that name prefix count too.  Returns self."""
        k = str(kit).strip().lower()
        tracks = dict((name, dp.track) for name, dp in self.pieces.items())
        if k in ("default", "standard", "sampled", "samples"):
            self._detect()
            for name, dp in self.pieces.items():
                if name in tracks and kind_ok(dp.instrument.kind, tracks[name].kind):
                    dp.track = tracks[name]
                    dp.pitch = self._clamp(dp.track, dp.pitch)
            return self
        prefix = norm(k)
        found = {}
        for piece, label in _KIT_LABELS.items():
            inst = self.song._find_instrument("%s %s" % (k, label))
            if inst is None:
                for cand in self.song.instruments:
                    if norm(cand.name) == prefix + norm(label):
                        inst = cand
                        break
            if inst is not None:
                found[piece] = inst
        if not found:
            kits = sorted(set(i.name.split(" ")[0] for i in self.song.instruments
                              if i.data.get("drum") is not None and " " in i.name))
            raise ValueError("no drum kit %r on console '%s' (no instruments named '%s Kick', '%s Snare' ...). Kits: %s" % (
                kit, self.song.console.id, kit, kit, ", ".join(kits + ["default"]) if kits else
                "default only - the drum machines need the studio console (Song('studio'))"))
        anchor = self.pieces.get("kick") or self.pieces.get("snare")
        for piece, inst in found.items():
            if piece in self.pieces and kind_ok(inst.kind, self.pieces[piece].track.kind):
                t = self.pieces[piece].track
            elif anchor is not None and kind_ok(inst.kind, anchor.track.kind):
                t = anchor.track
            else:
                homes = sorted(self._channels_for(inst), key=lambda rt: rt[0])
                if not homes:
                    continue
                t = homes[0][1]
            dn = inst.default_note
            self.pieces[piece] = DrumPiece(piece, t, inst, self._clamp(t, dn if dn is not None else 60), "%s kit" % k)
        if "hat" in found and "open_hat" in found:
            oh, hat = self.pieces["open_hat"], self.pieces["hat"]
            oh.track = hat.track
            oh.pitch = self._clamp(oh.track, oh.pitch)
        return self

    def _key(self, name, allow_new=False):
        k = norm(name)
        for piece in list(self.pieces) + DRUM_PIECES:
            if norm(piece) == k:
                return piece
        if k in _ALIASES:
            return _ALIASES[k]
        return name if allow_new else None

    def piece(self, name):
        """Resolve a piece or drum-instrument name to a DrumPiece."""
        key = self._key(name)
        if key in self.pieces:
            return self.pieces[key]
        inst = self.song._find_instrument(name) if key is None else None
        if inst is None and key is None and norm(name) in PERCUSSION:
            inst = self.song._find_instrument(PERCUSSION[norm(name)])          # hand percussion by a short name ("conga", "tambourine")
        if inst is not None:
            homes = sorted(self._channels_for(inst), key=lambda rt: rt[0])
            if not homes:
                raise ValueError("instrument '%s' (for kind '%s') has no drum channel on console '%s'; map it: "
                                 "song.kit.map(%r, instrument=%r, track=...)" % (inst.name, inst.kind, self.song.console.id, name, inst.name))
            t = homes[0][1]
            dp = DrumPiece(inst.name, t, inst, self._clamp(t, inst.default_note if inst.default_note is not None else 60), "instrument name")
            self.pieces[inst.name] = dp
            return dp
        if key is not None:
            raise ValueError(
                "console '%s' has no usable '%s' drum (no matching drum instrument / drum channel). Available pieces: %s. "
                "Map it yourself: song.kit.map(%r, instrument=..., track=...); drum instruments: %s"
                % (self.song.console.id, key, ", ".join(self.pieces) or "(none)", key,
                   ", ".join(i.name for i in self._drum_instruments()) or "(none)"))
        raise ValueError("unknown drum piece %r. Pieces: %s (aliases bd sd hh oh tom cymbal ...); or a drum instrument name: %s"
                         % (name, ", ".join(self.pieces) or ", ".join(DRUM_PIECES), ", ".join(i.name for i in self._drum_instruments())))

    def describe(self):
        """Text table: piece -> instrument, track, pitch."""
        from .theory import note_name
        rows = ["drum kit for %s:" % self.song.console.id]
        for name in list(DRUM_PIECES) + [k for k in self.pieces if k not in DRUM_PIECES]:
            if name in self.pieces:
                d = self.pieces[name]
                rows.append("  %-9s %-16s on '%s' (%s) at %s%s" % (name, d.instrument.name, d.track.name,
                            "poly" if d.track.polyphony > 1 else "mono", note_name(d.pitch), "   [%s]" % d.note if d.note else ""))
            else:
                rows.append("  %-9s (not available)" % name)
        return "\n".join(rows)

    # ---- writing
    def _abs(self, at):
        if at is None:
            return self.cursor
        if isinstance(at, bool) or not isinstance(at, (int, float)) or int(at) != at or at < 0:
            raise ValueError("at= must be a whole, non-negative step number (use song.bar(n)), got %r" % (at,))
        return self.song._origin + int(at)

    def pattern(self, at=None, bars=None, repeat=1, grid=1, length=1, volume=None, **pieces):
        """Write drum grids, one string per piece; each character is `grid` steps:
        X accent (100%), x hit (80%), o ghost (40%), 1-9 explicit volume, . rest; spaces and | are ignored.

            song.drums(kick="x...x...x...x.x.", snare="....X.......X...", hat="x.x.x.x.x.x.x.xo", bars=4)

        Without bars the longest grid is played once; with bars every grid is tiled over that many bars.
        repeat repeats the whole thing.  at = start step (default: right after the previous drums() call).
        volume = loudness of X (0..15, default 15).  length = hit length in steps."""
        if not pieces:
            raise ValueError("drums() needs at least one grid, e.g. kick=\"x...x...x...x...\". Pieces: %s" % ", ".join(self.pieces))
        song = self.song
        g = song._len(grid, "grid")
        base_vol = 15 if volume is None else _vol(volume)
        parsed = []
        for name, text in pieces.items():
            dp = self.piece(name)
            hits, cells = grid_hits(text)
            if cells == 0:
                raise ValueError("drum grid for %r is empty" % name)
            parsed.append((dp, hits, cells))
        span = max(c for _, _, c in parsed) * g if bars is None else int(bars) * song.steps_per_bar
        start = self._abs(at)
        total = span * int(repeat)
        per_track = {}
        for dp, hits, cells in parsed:
            key = self._key(dp.name) or dp.name
            prio = DRUM_PIECES.index(key) if key in DRUM_PIECES else len(DRUM_PIECES)
            want = song._len(length) if length != 1 else _DEFAULT_LENGTH.get(key, 1)
            period = cells * g
            pos = 0
            while pos < total:
                for i, level, sustain in hits:
                    s = pos + i * g
                    if s >= total:
                        break
                    vol = max(1, min(15, int(round(base_vol * level / 15.0))))
                    per_track.setdefault(dp.track.index, []).append((s, prio, dp, vol, min(max(want, sustain * g), total - s)))
                pos += period
        for idx, items in per_track.items():
            t = song.tracks[idx]
            items.sort(key=lambda it: (it[0], it[1]))
            if t.polyphony == 1:
                merged = []
                for it in items:
                    if merged and merged[-1][0] == it[0]:
                        continue                       # a higher-priority piece already owns this step
                    merged.append(it)
                for k, (s, prio, dp, vol, want) in enumerate(merged):
                    nxt = merged[k + 1][0] if k + 1 < len(merged) else total
                    t._put(start + s, max(1, min(want, nxt - s)), dp.pitch, vol, dp.instrument.id)
            else:
                for s, prio, dp, vol, want in items:
                    t._put(start + s, want, dp.pitch, vol, dp.instrument.id)
        self.cursor = start + total
        return self

    def hit(self, piece, at=None, volume=15, length=None):
        """One drum hit: kit.hit("crash", at=song.bar(8)).  at defaults to the drums() cursor (where the
        next drums() call will start); hit() and roll() never move that cursor."""
        dp = self.piece(piece)
        key = self._key(dp.name) or dp.name
        s = self._abs(at)
        ln = self.song._len(length) if length is not None else _DEFAULT_LENGTH.get(key, 1)
        dp.track._put(s, ln, dp.pitch, _vol(volume), dp.instrument.id)
        return self

    def roll(self, piece="snare", length=4, at=None, rate=1, from_volume=6, to_volume=15):
        """A roll / fill: repeated hits every `rate` steps with a volume ramp (default crescendo)."""
        dp = self.piece(piece)
        s = self._abs(at)
        ln = self.song._len(length)
        rate = self.song._len(rate, "rate")
        n = max(1, ln // rate)
        a, b = _vol(from_volume), _vol(to_volume)
        for k in range(n):
            v = int(round(a + (b - a) * (k / float(max(1, n - 1)))))
            dp.track._put(s + k * rate, rate, dp.pitch, max(1, v), dp.instrument.id)
        return self
