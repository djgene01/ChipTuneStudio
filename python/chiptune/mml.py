"""Music Macro Language (MML) parser and exporter for the chiptune Python package.

Matches the C# ChipTuneStudio.Core.Mml dialect 1:1 so songs round-trip cleanly between Python,
the CLI, the desktop app and Claude's MCP tools.
"""

import math
import re

_SHARP_NAMES = ("c", "c+", "d", "d+", "e", "f", "f+", "g", "g+", "a", "a+", "b")
_LETTER_PC = {"c": 0, "d": 2, "e": 4, "f": 5, "g": 7, "a": 9, "b": 11}
_MAX_EXPANDED = 256 * 1024
_MAX_LOOP_DEPTH = 8
_MAX_NOTES = 65536


def _strip_comment(line):
    in_q = None
    for i, ch in enumerate(line):
        if in_q:
            if ch == in_q:
                in_q = None
            continue
        if ch in ('"', "'"):
            in_q = ch
            continue
        if ch == ";":
            return line[:i]
        if ch == "/" and i + 1 < len(line) and line[i + 1] == "/":
            return line[:i]
    return line


def _try_header(line, headers):
    if not line.startswith("#"):
        return False
    m = re.match(r"^#([^\s:]+)(?:[\s:]+(.*))?$", line)
    if not m:
        return False
    key = m.group(1).strip().lower()
    if key in ("track", "ch"):
        return False
    val = (m.group(2) or "true").strip()
    headers[key] = val
    return True


def _split_outside_quotes(text, sep=","):
    out, cur, in_q = [], [], None
    for ch in text:
        if in_q:
            cur.append(ch)
            if ch == in_q:
                in_q = None
            continue
        if ch in ('"', "'"):
            in_q = ch
            cur.append(ch)
            continue
        if ch == sep:
            out.append("".join(cur))
            cur = []
            continue
        cur.append(ch)
    out.append("".join(cur))
    return out


def _try_track_header(line):
    m = re.match(r"^(?:#?track\s*|ch)(\d+)\s*:?\s*(.*)$", line, re.I)
    if m and (line.lower().startswith(("#track", "track")) or re.match(r"^ch\d+(?:\s|:|$)", line, re.I)):
        return [int(m.group(1))], m.group(2).strip()
    return None


def _try_letter_prefix(line):
    i = 0
    while i < len(line) and "A" <= line[i] <= "Z":
        i += 1
    if i == 0 or i > 6 or i >= len(line):
        return None
    sep = line[i]
    if sep not in (" ", "\t", ":"):
        return None
    if sep == ":":
        return [ord(c) - ord("A") for c in line[:i]], line[i + 1 :].strip()
    after = line[i + 1 :].lstrip()
    if not after:
        return None
    definitely_track = i > 1 or line[0] > "G" or after[0].islower() or after[0] in "@[(><|"
    if not definitely_track:
        return None
    return [ord(c) - ord("A") for c in line[:i]], after


def _split_tracks(text, headers):
    tracks = {}

    def append(ch, s):
        tracks.setdefault(ch, []).append(s)

    trimmed = text.strip()
    if trimmed.lower().startswith("mml@"):
        body = trimmed[4:].strip().rstrip(";")
        for idx, part in enumerate(_split_outside_quotes(body, ",")):
            append(idx, part)
        return {k: " ".join(v) for k, v in tracks.items()}

    active = []
    any_explicit = False
    unlabelled = []
    for raw in text.replace("\r\n", "\n").split("\n"):
        line = _strip_comment(raw).strip()
        if not line:
            continue
        if _try_header(line, headers):
            continue
        th = _try_track_header(line)
        if th is not None:
            any_explicit = True
            active, rest = th
            if rest:
                for c in active:
                    append(c, rest)
            continue
        lp = _try_letter_prefix(line)
        if lp is not None:
            any_explicit = True
            active, rest = lp
            if rest:
                for c in active:
                    append(c, rest)
            continue
        if active:
            for c in active:
                append(c, line)
        else:
            unlabelled.append(line)

    if not any_explicit:
        all_text = " ".join(unlabelled).strip()
        if all_text:
            for idx, part in enumerate(_split_outside_quotes(all_text, ",")):
                append(idx, part)
    elif unlabelled:
        tracks[0] = unlabelled + tracks.get(0, [])
    return {k: " ".join(v) for k, v in tracks.items()}


def _expand_loops(src, warnings):
    out = []
    out_len = [0]

    def expand(s, depth):
        i, n = 0, len(s)
        in_q = None
        while i < n:
            if out_len[0] > _MAX_EXPANDED:
                warnings.append("MML loop expansion hit the size limit and was truncated")
                return
            ch = s[i]
            if in_q:
                out.append(ch)
                out_len[0] += 1
                if ch == in_q:
                    in_q = None
                i += 1
                continue
            if ch in ('"', "'"):
                in_q = ch
                out.append(ch)
                out_len[0] += 1
                i += 1
                continue
            if ch == "[":
                if depth >= _MAX_LOOP_DEPTH:
                    warnings.append("MML loops nested deeper than %d were flattened" % _MAX_LOOP_DEPTH)
                    i += 1
                    continue
                i += 1
                head, tail = [], []
                seen_break = False
                nested = 0
                lq = None
                while i < n:
                    c = s[i]
                    i += 1
                    if lq:
                        (tail if seen_break else head).append(c)
                        if c == lq:
                            lq = None
                        continue
                    if c in ('"', "'"):
                        lq = c
                        (tail if seen_break else head).append(c)
                        continue
                    if c == "[":
                        nested += 1
                        (tail if seen_break else head).append(c)
                        continue
                    if c == "]":
                        if nested == 0:
                            break
                        nested -= 1
                        (tail if seen_break else head).append(c)
                        continue
                    if c == "|" and nested == 0 and not seen_break:
                        seen_break = True
                        continue
                    (tail if seen_break else head).append(c)
                num_start = i
                while i < n and s[i].isdigit():
                    i += 1
                count = min(128, int(s[num_start:i])) if i > num_start else 2
                head_s, tail_s = "".join(head), "".join(tail)
                for rep in range(count):
                    expand(head_s, depth + 1)
                    if seen_break and rep < count - 1:
                        expand(tail_s, depth + 1)
                continue
            out.append(ch)
            out_len[0] += 1
            i += 1

    expand(src, 0)
    return "".join(out)


def _find_instrument(song, name_or_id):
    if isinstance(name_or_id, int):
        return song._find_instrument(name_or_id)
    low = name_or_id.lower()
    for ins in song.instruments:
        if ins.name.lower() == low:
            return ins
    for ins in song.instruments:
        if low in ins.name.lower():
            return ins
    return None


def parse_into_track(mml_text, song, track_index, start_step=0, clear=False, octave_rev=False, bpm_locked=True):
    """Parse MML commands onto a single track of ``song``. Returns (notes_placed, warnings)."""
    track = song.tracks[track_index]
    if clear:
        track.clear()
    warnings = []
    s = _expand_loops(mml_text, warnings)
    whole_steps = max(1, song.steps_per_beat) * 4.0

    octave = 4
    default_len = whole_steps / 4.0
    volume = 13
    gate = 8
    cur_inst = None
    any_note = False
    cursor = float(max(0, start_step))
    placed = 0
    i, n = 0, len(s)

    def read_int():
        nonlocal i
        st = i
        if i < n and s[i] == "-":
            i += 1
        while i < n and s[i].isdigit():
            i += 1
        return int(s[st:i]) if i > st and s[st:i] != "-" else None

    def read_float():
        nonlocal i
        st = i
        if i < n and s[i] == "-":
            i += 1
        dot = False
        while i < n and (s[i].isdigit() or (not dot and s[i] == ".")):
            if s[i] == ".":
                dot = True
            i += 1
        txt = s[st:i]
        try:
            return float(txt) if txt and txt not in ("-", ".") else None
        except ValueError:
            return None

    def read_duration(fallback):
        nonlocal i
        dur = fallback
        if i < n and s[i] == "=":
            i += 1
            val = read_float()
            if val is not None and val > 0:
                dur = val
        elif i < n and s[i].isdigit():
            denom = read_int()
            if denom is not None and denom > 0:
                dur = whole_steps / denom
        add = dur * 0.5
        while i < n and s[i] == ".":
            dur += add
            add *= 0.5
            i += 1
        return dur

    def read_pitch(letter):
        nonlocal i
        pc = _LETTER_PC[letter]
        acc = 0
        while i < n and s[i] in ("+", "#", "-"):
            acc += -1 if s[i] == "-" else 1
            i += 1
        return max(0, min(127, (octave + 1) * 12 + pc + acc))

    def place(pitch, start, total_steps):
        nonlocal placed, any_note
        if placed >= _MAX_NOTES:
            return
        step = max(0, int(round(start)))
        length = max(1, int(round(total_steps * max(1, min(8, gate)) / 8.0)))
        track.note(pitch, length=length, at=step, volume=max(0, min(15, volume)), instrument=cur_inst)
        placed += 1
        any_note = True

    while i < n:
        c = s[i]
        if c.isspace() or c in ("|", ";"):
            i += 1
            continue
        lo = c.lower()

        if c == ">":
            octave = max(0, min(8, octave + (-1 if octave_rev else 1)))
            i += 1
            continue
        if c == "<":
            octave = max(0, min(8, octave + (1 if octave_rev else -1)))
            i += 1
            continue
        if lo == "o":
            i += 1
            val = read_int()
            if val is not None:
                octave = max(0, min(8, val))
            continue
        if lo == "l":
            i += 1
            default_len = read_duration(default_len)
            continue
        if lo == "t":
            i += 1
            val = read_float()
            if val is not None and 20 <= val <= 400:
                if not bpm_locked:
                    song.bpm = val
                    bpm_locked = True
                elif abs(song.bpm - val) > 0.5:
                    warnings.append("tempo change t%g ignored (song BPM is %g)" % (val, song.bpm))
            continue
        if lo == "v":
            i += 1
            val = read_int()
            if val is not None:
                volume = max(0, min(15, val))
            continue
        if lo == "q":
            i += 1
            val = read_int()
            if val is not None:
                gate = max(1, min(8, val))
            continue
        if c == "@":
            i += 1
            if i < n and s[i] in ('"', "'"):
                q = s[i]
                i += 1
                st = i
                while i < n and s[i] != q:
                    i += 1
                name = s[st:i]
                if i < n:
                    i += 1
                ins = _find_instrument(song, name)
                if ins is not None:
                    if not any_note:
                        track.instrument = ins
                        cur_inst = None
                    else:
                        cur_inst = None if ins.id == track._instrument else ins
                else:
                    warnings.append('unknown instrument @"%s"' % name)
            elif i < n and s[i].isdigit():
                iid = read_int()
                ins = _find_instrument(song, iid) if iid is not None else None
                if ins is not None:
                    if not any_note:
                        track.instrument = ins
                        cur_inst = None
                    else:
                        cur_inst = None if ins.id == track._instrument else ins
                else:
                    warnings.append("unknown instrument @%s" % iid)
            elif s[i : i + 3].lower() in ("vol", "pan"):
                attr = s[i : i + 3].lower()
                i += 3
                while i < n and s[i].isspace():
                    i += 1
                paren = i < n and s[i] == "("
                if paren:
                    i += 1
                while i < n and s[i].isspace():
                    i += 1
                val = read_float()
                if paren:
                    while i < n and s[i].isspace():
                        i += 1
                    if i < n and s[i] == ")":
                        i += 1
                if val is not None:
                    if attr == "vol":
                        track.volume = max(0.0, min(2.0, val))
                    else:
                        track.pan = max(-1.0, min(1.0, val))
            else:
                st = i
                while i < n and (s[i].isalnum() or s[i] == "_"):
                    i += 1
                if i > st:
                    name = s[st:i]
                    ins = _find_instrument(song, name)
                    if ins is not None:
                        if not any_note:
                            track.instrument = ins
                            cur_inst = None
                        else:
                            cur_inst = None if ins.id == track._instrument else ins
                    else:
                        warnings.append('unknown instrument @"%s"' % name)
            continue
        if lo == "r":
            i += 1
            dur = read_duration(default_len)
            while i < n and s[i] in ("&", "^"):
                i += 1
                if i < n and s[i].lower() == "r":
                    i += 1
                dur += read_duration(default_len)
            cursor += dur
            continue
        if lo == "n":
            i += 1
            midi = read_int()
            if midi is not None:
                dur = default_len
                if i < n and s[i] in (":", "="):
                    i += 1
                    val = read_float()
                    if val is not None and val > 0:
                        dur = val
                place(max(0, min(127, midi)), cursor, dur)
                cursor += dur
            continue
        if c == "(":
            i += 1
            pitches = []
            saved_oct = octave
            while i < n and s[i] != ")":
                cc = s[i]
                if cc.isspace():
                    i += 1
                    continue
                if cc == ">":
                    octave = max(0, min(8, octave + (-1 if octave_rev else 1)))
                    i += 1
                    continue
                if cc == "<":
                    octave = max(0, min(8, octave + (1 if octave_rev else -1)))
                    i += 1
                    continue
                if cc.lower() == "o":
                    i += 1
                    val = read_int()
                    if val is not None:
                        octave = max(0, min(8, val))
                    continue
                if cc.lower() in _LETTER_PC:
                    i += 1
                    pitches.append(read_pitch(cc.lower()))
                    continue
                i += 1
            if i < n and s[i] == ")":
                i += 1
            octave = saved_oct
            dur = read_duration(default_len)
            while i < n and s[i] in ("&", "^"):
                i += 1
                dur += read_duration(default_len)
            for p in dict.fromkeys(pitches):
                place(p, cursor, dur)
            cursor += dur
            continue
        if lo in _LETTER_PC:
            i += 1
            pitch = read_pitch(lo)
            dur = read_duration(default_len)
            while i < n:
                save = i
                while i < n and s[i].isspace():
                    i += 1
                if i >= n or s[i] not in ("&", "^"):
                    i = save
                    break
                i += 1
                while i < n and s[i].isspace():
                    i += 1
                if i < n and s[i].lower() in _LETTER_PC:
                    nxt = s[i].lower()
                    i += 1
                    nxt_pitch = read_pitch(nxt)
                    if nxt_pitch != pitch:
                        i = save + 1
                        break
                dur += read_duration(default_len)
            place(pitch, cursor, dur)
            cursor += dur
            continue
        i += 1

    return placed, warnings


def parse_song(mml_text, song_cls, console=None, name=None, bpm=None, steps_per_beat=None):
    """Parse a full multi-track MML string into a ``Song``."""
    if not mml_text or not mml_text.strip():
        raise ValueError("MML text is empty")
    headers = {}
    tracks = _split_tracks(mml_text, headers)
    con_id = console or headers.get("console") or "nes"
    song_name = name or headers.get("title") or ("MML %s Song" % con_id)
    spb = steps_per_beat if steps_per_beat is not None else int(headers.get("stepsperbeat", "4"))
    song_bpm = bpm if bpm is not None else (float(headers["bpm"]) if "bpm" in headers else None)
    song = song_cls(con_id, name=song_name, bpm=song_bpm, steps_per_beat=max(1, min(48, spb)))
    if "loop" in headers:
        song.loop = headers["loop"].lower() not in ("false", "0")
    if "echo" in headers:
        song.echo = headers["echo"].lower() in ("true", "1")
    octave_rev = "octave-rev" in headers or "octaverev" in headers
    bpm_locked = bpm is not None or "bpm" in headers

    max_ch = 32 if song.console.synth_features else len(song.console.channels)
    for ch_idx in sorted(tracks):
        if ch_idx < 0:
            continue
        if ch_idx >= max_ch:
            continue
        while len(song.tracks) <= ch_idx:
            song.add_track("Track %d" % (len(song.tracks) + 1))
        parse_into_track(tracks[ch_idx], song, ch_idx, 0, False, octave_rev, bpm_locked)
        if not bpm_locked:
            bpm_locked = True
    return song


def _format_length(steps, bar_steps):
    if steps <= 0:
        return "=1"
    if bar_steps % steps == 0:
        denom = bar_steps // steps
        if denom in (1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64):
            return str(denom)
    if (steps * 2) % 3 == 0:
        base = (steps * 2) // 3
        if base > 0 and bar_steps % base == 0:
            denom = bar_steps // base
            if denom in (1, 2, 4, 8, 16, 32):
                return "%d." % denom
    return "=%d" % steps


def export_song(song, channel=None):
    """Export a ``Song`` (or a single channel index) as clean, lossless MML."""
    spb = max(1, song.steps_per_beat)
    bar_steps = spb * 4
    lines = [
        "#title %s" % song.name,
        "#console %s" % song.console.id,
        "#bpm %g" % song.bpm,
    ]
    if spb != 4:
        lines.append("#stepsPerBeat %d" % spb)
    if not song.loop:
        lines.append("#loop false")
    if song.echo:
        lines.append("#echo true")
    lines.append("")

    indices = [channel] if channel is not None else list(range(len(song.tracks)))
    for c in indices:
        tr = song.tracks[c]
        if channel is None and not tr.notes:
            continue
        def_inst = song._find_instrument(tr._instrument)
        ch_tag = chr(ord("A") + c) if c < 26 else ("ch%d:" % c)
        lines.append("; Channel %d: %s (%s)" % (c, tr.name, def_inst.name if def_inst else ("#%d" % tr._instrument)))
        tokens = []
        if def_inst:
            tokens.append('@"%s"' % def_inst.name)
        if abs(tr.volume - 1.0) > 0.01:
            tokens.append("@vol(%g)" % round(tr.volume, 2))
        if abs(tr.pan) > 0.01:
            tokens.append("@pan(%g)" % round(tr.pan, 2))

        cur_oct, cur_vol, cur_inst = -1, -1, tr._instrument
        pos = 0
        grouped = {}
        for n in sorted(tr.notes, key=lambda x: (x.step, x.pitch)):
            grouped.setdefault(n.step, []).append(n)
        steps_list = sorted(grouped)
        for idx, step in enumerate(steps_list):
            grp = grouped[step]
            if step > pos:
                rem = step - pos
                while rem > 0:
                    take = min(rem, bar_steps)
                    tokens.append("r" + _format_length(take, bar_steps))
                    rem -= take
                pos = step
            next_step = steps_list[idx + 1] if idx + 1 < len(steps_list) else 10**9
            n0 = grp[0]
            ni = n0.instrument if n0.instrument is not None else tr._instrument
            if ni != cur_inst:
                ins = song._find_instrument(ni)
                tokens.append(('@"%s"' % ins.name) if ins else ("@%d" % ni))
                cur_inst = ni
            vol = max(0, min(15, n0.volume))
            if vol != cur_vol:
                tokens.append("v%d" % vol)
                cur_vol = vol
            dur = max(1, n0.length)
            if next_step < step + dur:
                dur = max(1, next_step - step)
            if len(grp) == 1:
                octv = n0.pitch // 12 - 1
                if octv != cur_oct:
                    tokens.append("o%d" % octv)
                    cur_oct = octv
                tokens.append(_SHARP_NAMES[n0.pitch % 12] + _format_length(dur, bar_steps))
            else:
                parts = []
                local_oct = cur_oct
                for k, note_obj in enumerate(grp):
                    octv = note_obj.pitch // 12 - 1
                    prefix = ""
                    if local_oct < 0:
                        tokens.append("o%d" % octv)
                        cur_oct = local_oct = octv
                    else:
                        while local_oct < octv:
                            prefix += ">"
                            local_oct += 1
                        while local_oct > octv:
                            prefix += "<"
                            local_oct -= 1
                    parts.append(prefix + _SHARP_NAMES[note_obj.pitch % 12])
                tokens.append("(" + " ".join(parts) + ")" + _format_length(dur, bar_steps))
            pos = step + dur
            if pos % bar_steps == 0 and idx + 1 < len(steps_list):
                tokens.append("|")

        cur_line = [ch_tag]
        cnt = 0
        for tok in tokens:
            if tok == "|":
                cur_line.append("|")
                if cnt >= 12:
                    lines.append(" ".join(cur_line))
                    cur_line = [ch_tag]
                    cnt = 0
                continue
            cur_line.append(tok)
            cnt += 1
            if cnt >= 20:
                lines.append(" ".join(cur_line))
                cur_line = [ch_tag]
                cnt = 0
        if cnt > 0:
            lines.append(" ".join(cur_line))
        lines.append("")

    return "\n".join(lines)
