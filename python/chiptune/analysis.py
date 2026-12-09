"""Inspection for composers without ears: stats, ASCII piano rolls, harmony / key detection, validation."""

from .catalog import kind_ok
from .theory import detect_chord, detect_key, note_name

__all__ = ["track_stats", "track_ascii", "song_harmony", "song_key", "song_summary", "check_song"]


def _inst_of(track, n):
    return track._song._find_instrument(n.instrument if n.instrument is not None else track._instrument)


def is_drum_note(track, n):
    inst = _inst_of(track, n)
    return (inst is not None and inst.is_drum) or track.kind in ("noise", "dpcm", "adpcm")


def max_voices(notes):
    """(max simultaneous notes, step where it first happens)."""
    events = []
    for n in notes:
        events.append((n.step, 1))
        events.append((n.end, -1))
    events.sort(key=lambda e: (e[0], e[1]))
    cur = best = 0
    where = 0
    for step, d in events:
        cur += d
        if cur > best:
            best, where = cur, step
    return best, where


def track_stats(track):
    notes = track.notes
    if not notes:
        return {"notes": 0, "lowest": None, "highest": None, "max_voices": 0, "first_step": None, "last_step": None, "busy": 0.0}
    covered = set()
    for n in notes:
        covered.update(range(n.step, n.end))
    total = max(1, track._song.length_steps)
    return {"notes": len(notes), "lowest": min(n.pitch for n in notes), "highest": max(n.pitch for n in notes),
            "max_voices": max_voices(notes)[0], "first_step": min(n.step for n in notes),
            "last_step": max(n.end for n in notes), "busy": round(min(1.0, len(covered) / float(total)), 3)}


def track_ascii(track, bars=None, start_bar=0, width=None):
    song = track._song
    bar = song.steps_per_bar
    total_bars = song.bars
    start_bar = max(0, int(start_bar))
    if bars is None:
        bars = min(8, max(1, total_bars - start_bar))
    a, b = start_bar * bar, (start_bar + int(bars)) * bar
    inst = song._find_instrument(track._instrument)
    head = "%s [%s] bars %d-%d  (1 char = 1 step, # = note start, = = held, bar numbers are 0-based)" % (
        track.name, inst.name if inst else "?", start_bar, start_bar + int(bars) - 1)
    notes = [n for n in track.notes if n.step < b and n.end > a]
    if not notes:
        return head + "\n  (no notes in these bars)"
    rows = {}
    for n in notes:
        if is_drum_note(track, n):
            i = _inst_of(track, n)
            key = (1, -n.pitch, "%s %s" % ((i.name if i else "?")[:12], note_name(n.pitch)))
        else:
            key = (0, -n.pitch, note_name(n.pitch))
        row = rows.setdefault(key, ["."] * (b - a))
        for s in range(max(n.step, a), min(n.end, b)):
            row[s - a] = "#" if s == n.step else "="
    label_w = max(len(k[2]) for k in rows) + 1
    ruler = " " * label_w
    for k in range(int(bars)):
        ruler += "|" + str(start_bar + k).ljust(bar)[:bar]
    out = [head, ruler + "|"]
    for key in sorted(rows):
        cells = rows[key]
        line = key[2].ljust(label_w)
        for k in range(int(bars)):
            line += "|" + "".join(cells[k * bar:(k + 1) * bar])
        out.append(line + "|")
    return "\n".join(out)


def _pitched_weights(song, a, b, tracks=None):
    """{pc: sounding steps} of pitched notes inside [a, b) and the lowest clearly sounding pitch."""
    weights, lows = {}, {}
    for t in (song.tracks if tracks is None else [song.track(x) for x in tracks]):
        if t.muted:
            continue
        for n in t.notes:
            ov = min(n.end, b) - max(n.step, a)
            if ov <= 0 or is_drum_note(t, n):
                continue
            inst = _inst_of(t, n)
            offs = sorted(set(inst.arpeggio or [0])) if inst is not None else [0]
            if not offs or max(offs) - min(offs) > 24:
                offs = [0]
            for o in offs:
                pc = (n.pitch + o) % 12
                weights[pc] = weights.get(pc, 0.0) + ov / float(len(offs))
            lows[n.pitch + min(offs)] = lows.get(n.pitch + min(offs), 0) + ov
    bass = None
    if lows:
        strong = [p for p, w in lows.items() if w >= 0.12 * (b - a)]
        bass = min(strong) if strong else min(lows)
        if bass >= 55:
            bass = None             # nothing in a bass register: do not label upper-voice inversions as slash chords
    return weights, bass


def song_harmony(song, per="bar", tracks=None):
    if per == "bar":
        size = song.steps_per_bar
    elif per == "beat":
        size = song.steps_per_beat
    else:
        size = int(per)
        if size < 1:
            raise ValueError("harmony(per=...) must be 'bar', 'beat' or a number of steps >= 1")
    out = []
    for a in range(0, song.length_steps, size):
        w, bass = _pitched_weights(song, a, a + size, tracks)
        out.append((a, detect_chord(w, bass) if w else None))
    return out


def song_key(song):
    w, _ = _pitched_weights(song, 0, max(song.length_steps, song.last_step))
    return detect_key(w)


def check_song(song):
    out = []
    bar = song.steps_per_bar
    if song.note_count == 0:
        out.append("the song has no notes")
    length = song.length_steps
    for t in song.tracks:
        if not t.notes:
            continue
        where = "track '%s'" % t.name
        bad = [n for n in t.notes if not t.min_note <= n.pitch <= t.max_note]
        if bad:
            n = bad[0]
            out.append("%s: %d note(s) outside the channel range %s..%s (e.g. %s at step %d, bar %d)" % (
                where, len(bad), note_name(t.min_note), note_name(t.max_note), n.name, n.step, n.step // bar))
        mv, at = max_voices(t.notes)
        if mv > t.polyphony:
            out.append("%s: up to %d notes sound at once (first at step %d, bar %d) but the channel has %d voice%s - extra notes steal voices" % (
                where, mv, at, at // bar, t.polyphony, "" if t.polyphony == 1 else "s"))
        early = [n for n in t.notes if n.step < 0]
        if early:
            out.append("%s: %d note(s) start before step 0 (e.g. %s at step %d); the studio drops them" % (
                where, len(early), early[0].name, early[0].step))
        late = [n for n in t.notes if n.end > length]
        if late:
            out.append("%s: %d note(s) reach past the end of the song (%d steps = %d bars), e.g. %s at step %d" % (
                where, len(late), length, length // bar, late[0].name, late[0].step))
        ids = set(n.instrument for n in t.notes if n.instrument is not None)
        if any(n.instrument is None for n in t.notes):
            ids.add(t._instrument)
        for iid in sorted(ids):
            inst = song._find_instrument(iid)
            if inst is None:
                out.append("%s: uses instrument id %d which does not exist in the song" % (where, iid))
            elif not kind_ok(inst.kind, t.kind):
                usable = [i.name for i in song.instruments if kind_ok(i.kind, t.kind)]
                out.append("%s (kind '%s'): instrument '%s' is designed for '%s' channels and may sound wrong here. Instruments for this channel: %s" % (
                    where, t.kind, inst.name, inst.kind, ", ".join(usable[:14]) + (" ..." if len(usable) > 14 else "")))
            if inst is not None and t.kind in _FM_KINDS:
                problem = _fm_problem(inst.data.get("fm"), t.kind)
                if problem:
                    out.append("%s: instrument '%s' %s" % (where, inst.name, problem))
                out.extend("%s: instrument '%s' %s" % (where, inst.name, note)
                           for note in _yamaha_notes(song.console.id, t.kind, inst.data.get("fm")))
        silent = [n for n in t.notes if n.volume <= 0]
        if silent:
            out.append("%s: %d note(s) have volume 0 (silent)" % (where, len(silent)))
        if t.volume <= 0 and not _is_ghost_trigger(song, t):
            out.append("%s: has notes but its track volume is 0" % where)
    out += _synth_warnings(song)
    for w in song.warnings:
        if w not in out:
            out.append(w)
    return out


def _is_ghost_trigger(song, t):
    """A silent track (volume 0) that another track uses as its sidechain source, or whose volume is automated."""
    if any(isinstance(o.duck_settings, dict) and o.duck_settings.get("source") == t.index for o in song.tracks if o is not t):
        return True
    return any(isinstance(ln, dict) and str(ln.get("param", "")).lower() == "volume" for ln in (t.automation or []))


def _used_instruments(song, t):
    ids = set(n.instrument for n in t.notes if n.instrument is not None)
    if any(n.instrument is None for n in t.notes):
        ids.add(t._instrument)
    return [i for i in (song._find_instrument(x) for x in sorted(ids)) if i is not None]


def _synth_warnings(song):
    """Warnings about the synth / mixer features: things the engine ignores, clamps or renders silent
    (the same conditions the studio's own analysis reports) plus a few mixing traps."""
    from . import synth
    out = []
    con = song.console
    studio = con.synth_features
    fx = song.effects
    # ---- instruments
    for inst in song.instruments:
        d = inst.data
        who = "instrument '%s'" % inst.name
        if not studio and (d.get("filter") is not None or d.get("distortion") is not None or d.get("unison") is not None
                           or d.get("dx") is not None or d.get("analog") is not None or d.get("drum") is not None
                           or d.get("subLevel") or d.get("glideMs")):
            out.append("%s: filter / distortion / unison / sub_level / glide_ms / dx / analog / drum are ignored on console '%s' (studio console only)" % (who, con.id))
        for problem in (synth.analog_problem(d.get("analog")), synth.drum_problem(d.get("drum"))):
            if problem:
                out.append("%s: %s" % (who, problem))
        if d.get("analog") is not None and (d.get("dx") is not None or d.get("drum") is not None):
            out.append("%s: analog is ignored because the instrument also has a %s patch" % (who, "dx" if d.get("dx") is not None else "drum"))
        if d.get("drum") is not None and d.get("dx") is not None:
            out.append("%s: drum is ignored because the instrument also has a dx patch" % who)
        if d.get("sample") is not None:
            from . import samples
            problem = samples.sample_problem(d.get("sample"))
            if problem:
                out.append("%s: %s" % (who, problem))
            if not any(c.kind in samples.SAMPLE_KINDS for c in con.channels):
                out.append("%s: sample is ignored on console '%s' (it has no sample channel; samples play on studio, snes, amiga, "
                           "x68000 ADPCM and NES DPCM)" % (who, con.id))
            elif d.get("dx") is not None or d.get("drum") is not None or (d.get("analog") or {}).get("oscillators"):
                out.append("%s: sample is ignored because the instrument also has a %s patch" % (
                    who, "dx" if d.get("dx") is not None else "drum" if d.get("drum") is not None else "analog"))
        f = d.get("filter")
        if isinstance(f, dict) and str(f.get("type", "lowpass")).lower() not in synth.FILTER_TYPES:
            out.append("%s: unknown filter type %r (the engine uses lowpass). Valid: %s" % (who, f.get("type"), ", ".join(synth.FILTER_TYPES)))
        problem = synth.dx_problem(d.get("dx"))
        if problem:
            out.append("%s: %s" % (who, problem if problem.startswith("dx.") else "its dx patch " + problem))
    # ---- tracks
    n_tracks = len(song.tracks)
    for t in song.tracks:
        where = "track '%s'" % t.name
        used = _used_instruments(song, t) if t.notes else []
        if not studio:
            if any(n.velocity is not None or n.pan is not None for n in t.notes):
                out.append("%s: note velocity / pan are ignored on console '%s' (studio console only)" % (where, con.id))
            if any(str(i.data.get("wave") or "").lower() == "supersaw" for i in used):
                out.append("%s: wave 'supersaw' only exists on the studio console" % where)
        for name, key in synth.SENDS.items():
            if t._sends[key] > 0 and not fx.is_on(name):
                out.append("%s: %s send is set but the song has no enabled %s effect (song.effects.%s(...))" % (where, name, name, name))
        duck = t.duck_settings
        if isinstance(duck, dict):
            src = duck.get("source", 0)
            if not isinstance(src, int) or isinstance(src, bool) or not 0 <= src < n_tracks or src == t.index:
                out.append("%s: duck source %r is not another track of this song (ducking is ignored)" % (where, src))
            else:
                st = song.tracks[src]
                if st.muted:
                    out.append("%s: is ducked by track '%s', which is muted - a muted source does not trigger (use track "
                               "volume 0 for a silent ghost trigger)" % (where, st.name))
                elif not st.notes and song.note_count:
                    out.append("%s: is ducked by track '%s', which has no notes - nothing triggers the ducking" % (where, st.name))
        lanes = t.automation or []
        out += _lane_warnings(lanes, where, synth.TRACK_AUTOMATION)
        for lane in lanes:
            if not isinstance(lane, dict):
                continue
            param = str(lane.get("param", ""))
            low = param.lower()
            if low in ("cutoff", "resonance", "pitchbend") and not studio:
                out.append("%s: %s automation is ignored on console '%s' (studio console only)" % (where, param, con.id))
            elif low in ("cutoff", "resonance") and used and not any(i.data.get("filter") is not None for i in used):
                out.append("%s: has %s automation but its instrument%s (%s) ha%s no filter, so it does nothing - use a "
                           "filtered instrument (song.instrument_names(family='analog'), song.analog(...)) or give it "
                           "filter=dict(cutoff_hz=...)" % (where, low, "" if len(used) == 1 else "s",
                                                             ", ".join("'%s'" % i.name for i in used[:4]), "s" if len(used) == 1 else "ve"))
            for name, key in synth.SENDS.items():
                if low == key.lower() and not fx.is_on(name) and any((p.get("value") or 0) > 0 for p in lane.get("points") or [] if isinstance(p, dict)):
                    if t._sends[key] <= 0:      # (a static send already reported it)
                        out.append("%s: %s send automation is set but the song has no enabled %s effect (song.effects.%s(...))" % (where, name, name, name))
    # ---- song
    out += _lane_warnings(song.automation or [], "song", synth.SONG_AUTOMATION)
    for lane in song.automation or []:
        if isinstance(lane, dict):
            low = str(lane.get("param", "")).lower()
            for name in ("reverb", "delay", "chorus"):
                if low.startswith("fx.%s." % name) and not fx.is_on(name):
                    out.append("song: %s automation is set but the %s effect is not enabled (song.effects.%s(...))" % (low, name, name))
    if con.echo and song.echo and (fx.is_on("reverb") or fx.is_on("delay")):
        out.append("the console's legacy echo (song.echo) is on together with the fx %s: both at once smear the mix - set "
                   "song.echo = False" % " and ".join(n for n in ("reverb", "delay") if fx.is_on(n)))
    if not fx.is_on("limiter"):
        hot = []
        boosted = [t.name for t in song.tracks if t.notes and not t.muted and t.volume > 1.0]
        if boosted:
            hot.append("track volume above 1 (%s)" % ", ".join("'%s'" % n for n in boosted[:4]))
        comp = (fx.data or {}).get("compressor")
        if fx.is_on("compressor") and isinstance(comp, dict) and (comp.get("makeupDb") or 0) > 3:
            hot.append("compressor make-up gain +%g dB" % comp.get("makeupDb"))
        lane = synth.find_lane([ln for ln in (song.automation or []) if isinstance(ln, dict)], "master.volume")
        if lane is not None and any((p.get("value") or 0) > 1 for p in lane.get("points") or [] if isinstance(p, dict)):
            hot.append("master volume automation above 1")
        if hot:
            out.append("the mix is likely hot (%s) and no limiter is on: without song.effects.limiter() the output soft "
                       "clipper squashes the peaks - add song.effects.limiter() or lower the levels" % "; ".join(hot))
    return out


def _lane_warnings(lanes, where, valid):
    """Problems of loaded / hand-written automation lanes (track.automate / song.automate never create these)."""
    from . import synth
    out = []
    names = {k.lower(): k for k in valid}
    for lane in lanes:
        if not isinstance(lane, dict):
            continue
        param = str(lane.get("param", ""))
        if param.lower() not in names:
            out.append("%s: unknown automation param %r (ignored by the engine). Valid: %s" % (where, param, ", ".join(valid)))
        if str(lane.get("curve", "linear") or "").lower() not in synth.AUTOMATION_CURVES:
            out.append("%s: unknown automation curve %r on %r (the engine uses linear). Valid: %s" % (
                where, lane.get("curve"), param, ", ".join(synth.AUTOMATION_CURVES)))
        if not lane.get("points"):
            out.append("%s: automation lane %r has no points (ignored)" % (where, param))
    return out


def mix_overview(song):
    """Lines describing the effects, sends, sidechains and automation of a song (empty when none are used)."""
    from . import synth
    lines = []
    fx = song.effects
    if fx.active:
        lines.append("effects:")
        lines += ["  " + ln for ln in fx.describe().split("\n")]
    if song._echo_auto_off:
        lines.append("note: the legacy echo (song.echo) was switched off because the fx reverb / delay is used")
    sends = []
    for t in song.tracks:
        parts = ["%s %g" % (n, t._sends[k]) for n, k in synth.SENDS.items() if t._sends[k] > 0]
        if parts:
            sends.append("%s (%s)" % (t.name, ", ".join(parts)))
    if sends:
        lines.append("sends: " + "; ".join(sends))
    ducks = []
    for t in song.tracks:
        d = t.duck_settings
        if isinstance(d, dict):
            src = d.get("source", -1)
            ducks.append("%s <- %s (depth %g, release %g ms)" % (
                t.name, song.tracks[src].name if isinstance(src, int) and 0 <= src < len(song.tracks) else "?",
                d.get("depth", 0), d.get("releaseMs", 0)))
    if ducks:
        lines.append("sidechain: " + "; ".join(ducks))
    eqs = []
    for t in song.tracks:
        e = t.eq_settings
        if isinstance(e, dict):
            parts = (["low cut %g Hz" % e["lowCutHz"]] if e.get("lowCutHz") else []) + (["high cut %g Hz" % e["highCutHz"]] if e.get("highCutHz") else [])
            parts += ["low shelf %+g dB" % e["lowShelfDb"]] if e.get("lowShelfDb") else []
            parts += ["high shelf %+g dB" % e["highShelfDb"]] if e.get("highShelfDb") else []
            eqs.append("%s (%s)" % (t.name, ", ".join(parts) or "flat"))
    if eqs:
        lines.append("eq: " + "; ".join(eqs))
    autos = []
    for owner, lanes in [(t.name, t.automation) for t in song.tracks] + [("song", song.automation)]:
        for lane in lanes or []:
            if isinstance(lane, dict) and lane.get("points"):
                pts = synth.lane_points(lane)
                autos.append("%s %s %s (%d points, steps %g-%g, values %g..%g)" % (
                    owner, lane.get("param"), lane.get("curve", "linear"), len(pts), pts[0][0], pts[-1][0],
                    min(v for _, v in pts), max(v for _, v in pts)))
    if autos:
        lines.append("automation: " + "; ".join(autos))
    return lines


_FM_KINDS = ("fm", "opm", "opm+noise", "opll", "opl2", "opl2+opl4")
_OPL4_CARRIERS = {0: (3,), 1: (0, 3), 2: (1, 3), 3: (0, 2, 3)}


def _fm_problem(fm, kind="fm"):
    """Why an fm patch does not sound as written (None = fine).  Mirrors the engine: operators that are
    left out are silent, and a patch without operators is replaced by the engine's default patch.
    kind = the channel kind: OPL channels ("opl2", "opl2+opl4") play 2 operators (4 on a 4-op channel)."""
    if not isinstance(fm, dict):
        return None
    from .song import FM_CARRIERS
    ops = fm.get("operators") or []
    alg = int(fm.get("algorithm", 0) or 0)
    opl = kind.startswith("opl")
    if opl and "opl4" in kind and len(ops) >= 4:
        total, carriers = 4, _OPL4_CARRIERS.get(max(0, min(3, alg)), (3,))
    elif opl:
        total, carriers = 2, ((1,) if alg % 2 == 0 else (0, 1))
    else:
        total, carriers = 4, FM_CARRIERS.get(alg, (3,))
    if not ops:
        return ("has an fm patch without operators: the engine plays its default patch instead and ignores algorithm %d / "
                "feedback %d - give it %d operators" % (alg, int(fm.get("feedback", 0) or 0), total))
    if all(i >= len(ops) or int(ops[i].get("level", 0) or 0) >= 127 for i in carriers):
        return ("is silent: its fm patch has %d of %d operators and algorithm %d is only heard through operator%s %s "
                "(missing operators are silent; level 127 is silent)" % (
                    min(len(ops), total), total, alg, "" if len(carriers) == 1 else "s", ", ".join(str(i + 1) for i in carriers)))
    return None


def _yamaha_notes(console_id, kind, fm):
    """FM patch features a channel of the Yamaha consoles cannot play (the engine falls back silently)."""
    if not isinstance(fm, dict):
        return []
    ops = [o for o in (fm.get("operators") or []) if isinstance(o, dict)]
    out = []
    if kind in ("opl2", "opll") and len(ops) > 2:
        out.append("is a 4-operator patch on a 2-operator channel - only its first two operators play%s"
                   % (" (use a '4-Op' channel)" if console_id == "opl3" else ""))
    if console_id == "smsfm" and any(int(o.get("wave", 0) or 0) > 1 for o in ops):
        out.append("uses operator waveforms above 1, which the YM2413 (OPLL) does not have - it plays wave & 1 (sine / half-sine)")
    if console_id == "adlib" and any(int(o.get("wave", 0) or 0) > 3 for o in ops):
        out.append("uses operator waveforms above 3, which need the OPL3 (opl3 console) - the OPL2 plays wave & 3")
    if kind == "opm" and fm.get("noise"):
        out.append("has noise switched on, but only channel 'FM 8 / Noise' has the noise generator - it plays as a tone here")
    return out


def song_summary(song):
    con = song.console
    lines = ['"%s" - %s (%s) | %g bpm | %d bars x %d steps = %d steps (%.1f s) | loop %s | echo %s' % (
        song.name, con.id, con.name, song.bpm, song.bars, song.steps_per_bar, song.length_steps, song.seconds,
        "on" if song.loop else "off", "on" if song.echo else "off")]
    key, conf = song_key(song)
    if key:
        lines.append("key (guess from the notes): %s (confidence %.2f)%s" % (key, conf, "   declared: %s" % song.key.name if song.key else ""))
    if song.structure:
        lines.append("sections: " + " | ".join("%s %d-%d" % (n, s, s + b - 1) for n, s, b in song.structure))
    lines.append(" #  %-16s %-18s %5s  %-9s %-6s %-5s %-5s %s" % ("track", "instrument", "notes", "range", "voices", "busy", "vol", "pan"))
    for t in song.tracks:
        st = track_stats(t)
        inst = song._find_instrument(t._instrument)
        rng = "%s..%s" % (note_name(st["lowest"]), note_name(st["highest"])) if st["notes"] else "-"
        lines.append("%2d  %-16s %-18s %5d  %-9s %-6s %-5s %-5s %+.2f%s" % (
            t.index, t.name[:16], (inst.name if inst else "?")[:18], st["notes"], rng,
            "%d/%d" % (st["max_voices"], t.polyphony), "%d%%" % round(st["busy"] * 100), "%.2f" % t.volume, t.pan,
            "  (muted)" if t.muted else ""))
    lines += mix_overview(song)
    chords = song_harmony(song, "bar")
    if any(c for _, c in chords):
        lines.append("chords per bar (detected):")
        for i in range(0, len(chords), 8):
            lines.append("  bar %3d: | %s |" % (i, " | ".join((c or "-").ljust(6) for _, c in chords[i:i + 8])))
    warns = check_song(song)
    lines.append("warnings: " + ("none" if not warns else str(len(warns))))
    lines += ["  - " + w for w in warns]
    return "\n".join(lines)
