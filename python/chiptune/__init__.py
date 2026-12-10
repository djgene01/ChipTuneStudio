"""chiptune - compose songs for ChipTune Studio in Python.

    from chiptune import Song

    song = Song("studio", name="Hello", bpm=120, key="A minor")
    song.pad.comp("Am F C G")                      # voice-led chords, one bar each
    song.bass.bass("Am F C G", style="octave")
    song.lead.seq("E5:4 G5:4 A5:8 | G5:4 E5:4 C5:8 | E5:4 G5:4 C6:8 | B5:4 G5:4 D5:8")
    song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)
    print(song.summary())
    song.load()                                    # open it in the studio

The full reference is API.md next to this file (chiptune.api_reference() returns its text).
Only the Python standard library is used.
"""

import os as _os

from . import studio, theory
from .catalog import ChannelInfo, ConsoleInfo, console, consoles, features
from .drums import DRUM_PIECES, DrumKit
from .pattern import Clip, Ev, Pattern, grid_hits, parse_length, pattern, rng
from .song import FM_OPERATOR_FIELDS, INSTRUMENT_FIELDS, Instrument, Note, Section, Song, Track
from .samples import load_sample, read_wav, write_wav
from .studio import StudioError
from .synth import (AUTOMATION_CURVES, DX_ALGORITHMS, DX_CARRIERS, DX_ENVELOPES, DX_FIELDS, DX_OPERATOR_FIELDS, FILTER_FIELDS,
                    FILTER_TYPES, FX_PRESETS, INSTRUMENT_FAMILIES, SONG_AUTOMATION, TRACK_AUTOMATION, Effects, dx_carriers,
                    dx_op, dx_patch, analog_osc, ANALOG_WAVES, DRUM_TYPES, DRUM_STYLES, DISTORTION_FIELDS, DISTORTION_TYPES,
                    ENVELOPE_CURVES)
from .theory import (SCALES, Chord, Progression, Scale, chord, detect_chord, detect_key, fit_range, freq, interval,
                     invert, note, note_name, pc_name, pitch_class, progression, roman, scale, transpose, voice_lead,
                     voicing)

__version__ = "1.13.0"

__all__ = [
    # song model
    "Song", "Track", "Instrument", "Note", "Section", "DrumKit", "DRUM_PIECES", "INSTRUMENT_FIELDS", "FM_OPERATOR_FIELDS",
    # patterns
    "Pattern", "Clip", "Ev", "pattern", "parse_length", "grid_hits", "rng",
    # theory
    "note", "note_name", "pitch_class", "pc_name", "interval", "freq", "transpose", "SCALES", "Scale", "scale",
    "Chord", "chord", "roman", "Progression", "progression", "invert", "voicing", "fit_range", "voice_lead",
    "detect_chord", "detect_key",
    # synth features / effects / automation
    "Effects", "dx_patch", "dx_op", "dx_carriers", "analog_osc", "ANALOG_WAVES", "DRUM_TYPES", "DRUM_STYLES", "DX_ALGORITHMS", "DX_CARRIERS", "DX_ENVELOPES", "DX_FIELDS",
    "DX_OPERATOR_FIELDS", "FILTER_FIELDS", "FILTER_TYPES", "FX_PRESETS", "INSTRUMENT_FAMILIES", "TRACK_AUTOMATION",
    "SONG_AUTOMATION", "AUTOMATION_CURVES", "DISTORTION_FIELDS", "DISTORTION_TYPES", "ENVELOPE_CURVES",
    # catalog
    "consoles", "console", "features", "ConsoleInfo", "ChannelInfo",
    # studio bridge
    "studio", "theory", "StudioError", "api_reference",
    # user samples
    "load_sample", "read_wav", "write_wav",
]


def api_reference():
    """The text of API.md (the complete reference)."""
    with open(_os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "API.md"), "r", encoding="utf-8") as f:
        return f.read()
