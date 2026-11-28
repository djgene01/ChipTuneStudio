"""User samples: read a WAV file (pure standard library) and embed it in an instrument.

An instrument's "sample" block holds 16-bit mono PCM as base64, so the project file is self-contained:

    {"name": "cello.wav", "rate": 44100, "rootNote": 48, "loopStart": -1, "data": "<base64>"}

It plays on every track of the studio console (through the instrument's envelope, filter, glide, vibrato) and
on the sample channels of snes, amiga, x68000 (ADPCM) and nes (DPCM).  SoundFont (.sf2) files are imported by
the studio itself (IMPORT button, the import_soundfont tool, or `chiptune-cli sf2`), not by this module.
"""

import array
import base64
import math
import os
import struct
import sys

__all__ = ["SAMPLE_FIELDS", "SAMPLE_KINDS", "MAX_SAMPLE_FRAMES", "MAX_PROJECT_SAMPLE_FRAMES", "read_wav", "make_sample",
           "load_sample", "convert_sample", "canon_sample", "sample_problem", "sample_frames", "sample_seconds",
           "decode_sample", "write_wav"]

MAX_SAMPLE_FRAMES = 1 << 20            # about 23.8 s at 44.1 kHz
MAX_PROJECT_SAMPLE_FRAMES = 8 << 20
MIN_RATE, MAX_RATE = 1000, 192000
SAMPLE_KINDS = ("synth", "sample", "dpcm", "adpcm")     # channel kinds that can play a sample
SAMPLE_FIELDS = {"name": "name", "rate": "rate", "root_note": "rootNote", "fine_tune_cents": "fineTuneCents",
                 "loop_start": "loopStart", "loop_end": "loopEnd", "data": "data"}
_ALIASES = {"root": "root_note", "fine_tune": "fine_tune_cents", "fine": "fine_tune_cents"}
_LOWER = {c.lower(): c for c in SAMPLE_FIELDS.values()}


def _u32(b, o):
    return struct.unpack_from("<I", b, o)[0]


def _u16(b, o):
    return struct.unpack_from("<H", b, o)[0]


def read_wav(path):
    """Read a WAV file -> dict(mono=[floats -1..1], rate, channels, bits, float, loop_start, loop_end, root_note).
    PCM 8 / 16 / 24 / 32-bit and 32 / 64-bit float, any channel count (mixed to mono).  loop_start is -1 and
    root_note None unless the file has a 'smpl' chunk.  Raises ValueError for anything else."""
    with open(path, "rb") as f:
        b = f.read()
    return parse_wav(b, os.path.basename(str(path)))


def parse_wav(b, what="the data"):
    if len(b) < 12 or b[0:4] != b"RIFF" or b[8:12] != b"WAVE":
        raise ValueError("%s is not a WAV file (no RIFF / WAVE header)" % what)
    fmt = channels = rate = bits = align = 0
    data_at, data_len = -1, 0
    loop_start, loop_end, root = -1, 0, None
    pos = 12
    while pos + 8 <= len(b):
        size = _u32(b, pos + 4)
        body = pos + 8
        avail = min(size, len(b) - body)
        cid = b[pos:pos + 4]
        if cid == b"fmt " and avail >= 16:
            fmt, channels, rate = _u16(b, body), _u16(b, body + 2), _u32(b, body + 4)
            align, bits = _u16(b, body + 12), _u16(b, body + 14)
            if fmt == 0xFFFE and avail >= 26:
                fmt = _u16(b, body + 24)
        elif cid == b"data" and data_at < 0:
            data_at, data_len = body, avail
        elif cid == b"smpl" and avail >= 36:
            r = _u32(b, body + 12)
            if r <= 127:
                root = r
            if _u32(b, body + 28) > 0 and avail >= 60:
                ls, le = _u32(b, body + 44), _u32(b, body + 48) + 1
                if ls < le:
                    loop_start, loop_end = ls, le
        pos = body + size + (size & 1)
    if channels < 1 or rate < 1:
        raise ValueError("%s has no usable 'fmt ' chunk" % what)
    if data_at < 0:
        raise ValueError("%s has no 'data' chunk" % what)
    is_float = fmt == 3
    if fmt not in (1, 3):
        raise ValueError("%s is a compressed WAV file (format tag %d), which is not supported; save it as 16-bit PCM" % (what, fmt))
    if (is_float and bits not in (32, 64)) or (not is_float and bits not in (8, 16, 24, 32)):
        raise ValueError("%s has an unsupported sample size: %d bits%s" % (what, bits, " float" if is_float else ""))
    if channels > 64:
        raise ValueError("%s has an unsupported channel count: %d" % (what, channels))
    bytes_per = bits // 8
    frame = bytes_per * channels
    if frame <= align < 4096 and align % bytes_per == 0 and align != frame:
        raise ValueError("%s uses padded frames, which is not supported" % what)
    frames = data_len // frame
    raw = b[data_at:data_at + frames * frame]
    if is_float:
        vals = array.array("f" if bits == 32 else "d")
        vals.frombytes(raw)
        if sys.byteorder == "big":
            vals.byteswap()
        scale = 1.0
        vals = [v if math.isfinite(v) else 0.0 for v in vals]
    elif bits == 8:
        vals = [v - 128 for v in raw]
        scale = 1 / 128.0
    elif bits == 24:
        vals = [int.from_bytes(raw[i:i + 3], "little", signed=True) for i in range(0, len(raw), 3)]
        scale = 1 / 8388608.0
    else:
        vals = array.array("h" if bits == 16 else "i")
        if vals.itemsize != bytes_per:                      # platforms where "i" is not 32 bits
            vals = array.array("l")
        vals.frombytes(raw)
        if sys.byteorder == "big":
            vals.byteswap()
        scale = 1 / (32768.0 if bits == 16 else 2147483648.0)
    if channels == 1:
        mono = [v * scale for v in vals]
    else:
        k = scale / channels
        mono = [sum(vals[i:i + channels]) * k for i in range(0, frames * channels, channels)]
    if loop_end > frames:
        loop_end = frames
    if loop_start >= frames - 1 or loop_end - loop_start < 2:
        loop_start, loop_end = -1, 0
    return {"mono": mono, "rate": rate, "channels": channels, "bits": bits, "float": is_float,
            "loop_start": loop_start, "loop_end": loop_end, "root_note": root}


def encode(mono):
    """[floats -1..1] -> base64 of 16-bit little-endian PCM."""
    a = array.array("h", [int(round(max(-1.0, min(1.0, v)) * 32767)) for v in mono])
    if sys.byteorder == "big":
        a.byteswap()
    return base64.b64encode(a.tobytes()).decode("ascii")


def decode_sample(block):
    """The audio of a sample block as a list of floats -1..1 (empty if there is none)."""
    try:
        raw = base64.b64decode((block or {}).get("data") or "", validate=True)
    except (ValueError, TypeError):
        return []
    a = array.array("h")
    a.frombytes(raw[:len(raw) // 2 * 2])
    if sys.byteorder == "big":
        a.byteswap()
    return [v / 32768.0 for v in a[:MAX_SAMPLE_FRAMES]]


def sample_frames(block):
    """Number of frames of a sample block (0 if the data is missing or not base64)."""
    data = (block or {}).get("data") or ""
    if not isinstance(data, str) or data.startswith("<"):
        return 0
    n = len(data) // 4 * 3 - (2 if data.endswith("==") else 1 if data.endswith("=") else 0)
    return max(0, min(MAX_SAMPLE_FRAMES, n // 2))


def sample_seconds(block):
    rate = max(MIN_RATE, min(MAX_RATE, int((block or {}).get("rate") or 44100)))
    return sample_frames(block) / float(rate)


def make_sample(mono, rate, name="", root_note=60, loop_start=-1, loop_end=0, normalize=True, trim=True, notes=None):
    """Audio -> the instrument "sample" block (the same steps the studio's importer does): resample to at most
    44.1 kHz, drop what follows the loop, trim trailing silence of a one-shot, cut to MAX_SAMPLE_FRAMES,
    normalise the peak to 0.9.  notes (a list) receives what was changed."""
    notes = notes if notes is not None else []
    mono = list(mono)
    if len(mono) < 2:
        raise ValueError("the sample has no audio data")
    rate = int(max(MIN_RATE, min(384000, rate)))
    loop = 0 <= loop_start < len(mono) - 1
    if loop and (loop_end <= 0 or loop_end > len(mono)):
        loop_end = len(mono)
    if loop and loop_end - loop_start < 2:
        loop = False
    if rate > 44100:
        ratio = rate / 44100.0
        n = int(len(mono) / ratio)
        box = max(1, int(round(ratio)))
        res = []
        for i in range(n):
            p = i * ratio
            k = int(p)
            if box <= 1:
                nxt = mono[k + 1] if k + 1 < len(mono) else mono[k]
                res.append(mono[k] + (nxt - mono[k]) * (p - k))
            else:
                seg = mono[k:k + box]
                res.append(sum(seg) / max(1, len(seg)))
        if loop:
            loop_start, loop_end = int(round(loop_start / ratio)), min(n, int(round(loop_end / ratio)))
        notes.append("resampled from %d Hz to 44100 Hz" % rate)
        mono, rate = res, 44100
    if loop and loop_end < len(mono):
        mono = mono[:loop_end]
    if not loop and trim:
        peak = max(abs(v) for v in mono)
        floor = max(peak * 1e-4, 1e-5)
        last = len(mono) - 1
        while last > 1 and abs(mono[last]) <= floor:
            last -= 1
        keep = min(len(mono), last + 1 + rate // 100)
        if keep < len(mono):
            notes.append("trimmed %.2f s of trailing silence" % ((len(mono) - keep) / float(rate)))
            mono = mono[:keep]
    if len(mono) > MAX_SAMPLE_FRAMES:
        notes.append("cut to %d frames (%.1f s); the sample was %.1f s long" % (MAX_SAMPLE_FRAMES, MAX_SAMPLE_FRAMES / float(rate), len(mono) / float(rate)))
        mono = mono[:MAX_SAMPLE_FRAMES]
        if loop and loop_start >= len(mono) - 1:
            loop = False
        if loop:
            loop_end = min(loop_end, len(mono))
    if normalize:
        peak = max(abs(v) for v in mono)
        if peak > 1e-6 and abs(peak - 0.9) > 0.005:
            g = 0.9 / peak
            mono = [v * g for v in mono]
    if not loop and len(mono) > 64:
        fade = min(len(mono) // 4, rate // 500)
        if fade > 1 and abs(mono[-1]) > 0.01:
            for i in range(fade):
                mono[len(mono) - 1 - i] *= i / float(fade)
    block = {"name": str(name or ""), "rate": rate, "rootNote": int(max(0, min(127, root_note))),
             "loopStart": loop_start if loop else -1}
    if loop and loop_end < len(mono):
        block["loopEnd"] = loop_end
    block["data"] = encode(mono)
    return block


def load_sample(path, root=None, loop=None, normalize=True, trim=True, notes=None):
    """WAV file -> "sample" block.  root = MIDI note the recording was played at (default: the file's root
    key, else 60).  loop: None = the file's own loop if it has one, True = loop (file loop, else the whole
    sample), False = one-shot, (start, end) = loop points in frames (end 0 = the end)."""
    notes = notes if notes is not None else []
    wav = read_wav(path)
    ls, le = -1, 0
    if isinstance(loop, (tuple, list)):
        if len(loop) != 2 or int(loop[0]) < 0 or int(loop[1]) < 0:
            raise ValueError("loop=(start, end) needs two frame numbers >= 0 (end 0 = the end of the sample), got %r" % (loop,))
        ls, le = int(loop[0]), int(loop[1])
        if ls >= len(wav["mono"]) - 1:
            raise ValueError("loop start %d is beyond the sample (%d frames)" % (ls, len(wav["mono"])))
    elif loop is None or loop is True:
        if wav["loop_start"] >= 0:
            ls, le = wav["loop_start"], wav["loop_end"]
        elif loop is True:
            ls, le = 0, 0
    elif loop is not False:
        raise ValueError("loop must be None, True, False or (start, end) in frames, got %r" % (loop,))
    if wav["channels"] > 1:
        notes.append("%d channels mixed to mono" % wav["channels"])
    if root is None:
        root = wav["root_note"] if wav["root_note"] is not None else 60
    return make_sample(wav["mono"], wav["rate"], os.path.basename(str(path)), root, ls, le, normalize, trim, notes)


def canon_sample(d):
    """Loaded JSON block: canonical key spelling, everything else as it is."""
    if not isinstance(d, dict):
        return d
    return {_LOWER.get(str(k).lower(), k): v for k, v in d.items()}


def convert_sample(value, base=None):
    """Instrument.sample = ...: a path of a WAV file, or a dict of snake_case / camelCase fields (name, rate,
    root_note, fine_tune_cents, loop_start, loop_end, data) merged into the current block."""
    if isinstance(value, (str, os.PathLike)):
        return load_sample(value)
    if not isinstance(value, dict):
        raise ValueError("sample must be a WAV file path or a dict with any of: %s" % ", ".join(SAMPLE_FIELDS))
    out = dict(canon_sample(base)) if isinstance(base, dict) else {"name": "", "rate": 44100, "rootNote": 60, "loopStart": -1}
    for k, v in value.items():
        key = _ALIASES.get(k, k)
        camel = SAMPLE_FIELDS.get(key) or _LOWER.get(str(key).lower())
        if camel is None:
            raise ValueError("unknown sample field %r. Valid: %s" % (k, ", ".join(SAMPLE_FIELDS)))
        if v is None:
            continue
        if camel in ("name", "data"):
            if not isinstance(v, str):
                raise ValueError("sample %s must be a string" % k)
        elif camel == "fineTuneCents":
            if not isinstance(v, (int, float)) or isinstance(v, bool) or not math.isfinite(v) or not -1200 <= v <= 1200:
                raise ValueError("sample fine_tune_cents must be -1200..1200, got %r" % (v,))
            v = int(v) if float(v).is_integer() else float(v)
        else:
            if camel == "rootNote" and isinstance(v, str):
                from .theory import note
                v = note(v)
            lo, hi = {"rate": (MIN_RATE, MAX_RATE), "rootNote": (0, 127), "loopStart": (-1, MAX_SAMPLE_FRAMES),
                      "loopEnd": (0, MAX_SAMPLE_FRAMES)}[camel]
            if not isinstance(v, (int, float)) or isinstance(v, bool) or v != int(v) or not lo <= v <= hi:
                raise ValueError("sample %s must be a whole number %d..%d, got %r" % (k, lo, hi, v))
            v = int(v)
        out[camel] = v
    if not out.get("data"):
        raise ValueError("a sample needs audio: pass a WAV path (inst.sample = \"kick.wav\") or use song.sample(name, path)")
    if not out.get("fineTuneCents"):
        out.pop("fineTuneCents", None)
    if not out.get("loopEnd"):
        out.pop("loopEnd", None)
    ordered = {k: out[k] for k in ("name", "rate", "rootNote", "fineTuneCents", "loopStart", "loopEnd") if k in out}
    ordered.update({k: v for k, v in out.items() if k not in ordered})
    return ordered


def sample_problem(d):
    """What the engine would report about a sample block (None = fine)."""
    if d is None:
        return None
    if not isinstance(d, dict):
        return "sample must be an object"
    data = d.get("data")
    if not isinstance(data, str) or not data:
        return "sample.data is empty - the sample is ignored"
    if data.startswith("<") and data.endswith(" bytes>"):
        return "sample.data is only a placeholder (the real data is missing) - the sample is silent"
    try:
        raw_len = len(base64.b64decode(data, validate=True))
    except (ValueError, TypeError):
        return "sample.data is not valid base64 - the sample is ignored"
    n = raw_len // 2
    if n < 2:
        return "sample.data is empty - the sample is ignored"
    if n > MAX_SAMPLE_FRAMES:
        return "sample.data is longer than %d frames; the rest is cut off" % MAX_SAMPLE_FRAMES
    rate, root = d.get("rate", 44100), d.get("rootNote", 60)
    if not isinstance(rate, (int, float)) or not MIN_RATE <= rate <= MAX_RATE:
        return "sample.rate %r is outside %d..%d Hz (clamped)" % (rate, MIN_RATE, MAX_RATE)
    if not isinstance(root, (int, float)) or not 0 <= root <= 127:
        return "sample.rootNote %r is outside 0..127 (clamped)" % (root,)
    ls, le = d.get("loopStart", -1), d.get("loopEnd", 0)
    if ls >= n - 1:
        return "sample.loopStart %d is beyond the data (%d frames) - played as a one-shot" % (ls, n)
    if ls >= 0 and le > 0 and le > n:
        return "sample.loopEnd %d is beyond the data (%d frames) - the loop runs to the end" % (le, n)
    if ls >= 0 and le > 0 and le - ls < 2:
        return "sample.loopEnd %d is not after loopStart %d - played as a one-shot" % (le, ls)
    return None


def write_wav(path, mono, rate=44100):
    """Write floats -1..1 as a 16-bit mono WAV file (handy for making test tones / your own samples in a script)."""
    a = array.array("h", [int(round(max(-1.0, min(1.0, v)) * 32767)) for v in mono])
    if sys.byteorder == "big":
        a.byteswap()
    raw = a.tobytes()
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", 36 + len(raw)) + b"WAVEfmt " + struct.pack("<IHHIIHH", 16, 1, 1, int(rate), int(rate) * 2, 2, 16)
                + b"data" + struct.pack("<I", len(raw)) + raw)
    return path
