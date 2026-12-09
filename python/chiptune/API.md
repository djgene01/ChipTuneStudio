# chiptune - Python composing library for ChipTune Studio

Write a song as a short Python script. The library knows every console's channels, ranges and
instruments, does the music theory (scales, chords, voice-leading, progressions), writes notes from a
compact text notation, builds drum grooves from grid strings, arranges sections, validates the result
and hands it to the studio (open it, export WAV / MP3, save the project).

Pure standard library, deterministic (no wall clock, seeded randomness only).
Every code block in this file runs as-is.

## 1. Quick start (60 seconds)

```python
from chiptune import Song

song = Song("studio", name="First Light", bpm=120, key="A minor")   # polyphonic 12-track console
song.mix(lead=0.8, pad=0.5, bass=0.8, drums=0.9, drums_2=0.6)       # track volumes 0..1

song.pad.comp("Am F C G")                                # voice-led chords, one bar each
song.bass.bass("Am F C G", style="octave")               # root/octave eighth notes
song.lead.seq("E5:4 G5:4 A5:8 | G5:4 E5:4 C5:8 | E5:4 G5:4 C6:8 | B5:4 G5:4 D5:8")
song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)

print(song.summary())        # per-track stats, detected chords per bar, warnings
song.load()                  # open the song in the studio when the script ends
```

Things to know first:

* **Time is counted in steps.** Default `steps_per_beat=4` (a step is a 16th note) and
  `beats_per_bar=4`, so a bar is 16 steps. `song.bar(n)` is the step where bar `n` starts
  (**0-based**: `song.bar(0) == 0`), `song.bar(2, 1)` = bar 2 + 1 beat.
  Lengths may also be written `"2b"` (beats) or `"1bar"`.
* **Write cursor.** Every writing call takes `at=` (start step). Without `at` it continues where the
  previous write *on that track* ended, so consecutive `seq()` calls append.
* **Two volume scales.** Note volume is `0..15` (tracker style, `volume=` on notes). Track volume is
  `0..1` (the mix, `track.volume` / `song.mix`).
* **Pitches** are MIDI numbers or names: `C4` = 60, `A4` = 69, sharps `F#3`, flats `Bb2`.
* The song grows automatically to whole bars to hold every note.
* Finish with `song.load()` (and optionally `song.export("name.mp3")`).

The `"studio"` console is also a full synth: DX7-style FM presets, analog-style filtered synths,
reverb / delay / chorus sends, sidechain ducking, automation and a mastering limiter (sections 19-24):

```python
from chiptune import Song

song = Song("studio", name="Synth Sketch", bpm=110, key="A minor")
song.keys.instrument = "DX E.Piano"                      # DX7-style FM preset
song.pad.instrument = "Juno Pad"                         # analog-style preset (filter + unison)
song.bass.instrument = song.analog("My Bass", wave="saw", cutoff=160, resonance=0.3, env=40, sub=0.5)
song.effects.preset("synthwave")                         # reverb + ping-pong delay + chorus + compressor + limiter
song.keys.send(reverb=0.3, chorus=0.3)
song.pad.send(reverb=0.4, chorus=0.6)

song.pad.comp("Am F C G")
song.keys.comp("Am F C G", rhythm="x--x--x-x--x--x-", volume=11, velocity=96)
song.bass.bass("Am F C G", style="octave")
song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)
song.pad.duck("drums", depth=0.5)                        # sidechain: the pad pumps with the drums
song.bass.duck("drums", depth=0.4)
song.pad.sweep("cutoff", -24, 0, at=0, to=song.bar(4))   # filter opens over four bars (automation)
print(song.summary())
song.load()
```

## 2. Consoles

```python
import chiptune
print([c.id for c in chiptune.consoles()])
# ['nes', 'vrc6', 'gb', 'sms', 'atari2600', 'ay', 'c64', 'pce', 'genesis', 'snes', 'amiga', 'adlib', 'opl3', 'x68000', 'studio']
print(chiptune.console("nes").describe())     # channels, ranges, polyphony, instruments, chip tips
```

| function | meaning |
|---|---|
| `consoles()` | list of `ConsoleInfo` |
| `console(id)` | one `ConsoleInfo` (`id`, `name`, `chip`, `era`, `year`, `description`, `tips`, `stereo`, `echo`, `synth_features`, `default_bpm`, `channels`, `instruments`, `polyphonic`) |
| `features()` | the catalog's own description of the synth / mixer features (JSON field names, ranges, which are studio-only) as a dict |
| `ConsoleInfo.describe()` | text cheat sheet of the console |
| `ConsoleInfo.instrument_names()` | default instrument names |
| `ChannelInfo` | `index`, `name`, `kind`, `role`, `default_instrument`, `min_note`, `max_note`, `fixed_pan`, `default_pan`, `polyphony` |

* `"studio"` is the free-form polyphonic console: 12 stereo tracks (Lead, Lead 2, Chords, Pad, Keys,
  Arp, Bass, Sub, FX, Drums, Drums 2, Perc), 8 voices each, any instrument on any track, echo available.
  A song can add tracks (`song.add_track(...)`, up to 32) and give a track more voices
  (`track.polyphony = 16`, up to 32) - section 30.
  It is the only console with `synth_features`: instrument filter / unison / sub-oscillator / glide / DX
  patches, the `supersaw` wave, note velocity and per-note pan, and cutoff / resonance / pitch-bend
  automation (sections 19, 20, 23). Used on another console these are ignored - `song.check()` says so.
* Effects, sends, sidechain ducking, EQ and volume / pan automation (sections 21-23) work on **every**
  console (they are mixer features, not authentic to the old hardware).
* The other 11 are real machines with **monophonic** channels (one note at a time per channel).
* The catalog comes from the running studio (`catalog.json` in the session folder) or, outside the
  studio, from the bundled `consoles.json`.

## 3. Song

`Song(console="studio", name="Untitled", bpm=None, steps_per_beat=4, bars=None, beats_per_bar=4, loop=True, echo=None, key=None, mono="error")`

| argument | meaning |
|---|---|
| `console` | console id |
| `bpm` | tempo (default: the console's) |
| `steps_per_beat` | grid resolution; 4 = 16th notes, 6 or 12 allow triplets |
| `bars` | minimum length in bars (the song still grows when notes go further) |
| `beats_per_bar` | 4; use 3 for a waltz |
| `echo` | echo unit on/off; `None` = on when the console has one (snes, studio) |
| `key` | e.g. `"A minor"`; needed only for roman-numeral progressions |
| `mono` | default chord handling on monophonic channels, see section 9 |

| member | meaning |
|---|---|
| `song.bar(n, beat=0, step=0)` | step position of bar n (0-based) |
| `song.steps(bars=0, beats=0, steps=0)` / `song.beats(n)` | a duration in steps |
| `song.steps_per_bar`, `song.steps_per_beat`, `song.beats_per_bar`, `song.bpm`, `song.name`, `song.loop`, `song.echo`, `song.key` | settings (assignable) |
| `song.length_steps`, `song.bars`, `song.seconds`, `song.last_step`, `song.note_count` | size (read) |
| `song.length_steps = n` | fix the length (turns auto-grow off) |
| `song.fit()` | length = exactly the bars that contain notes |
| `song.tracks`, `song.track(x)`, `song["Pulse 1"]`, `song.lead` | tracks, see section 4 |
| `song.mix(lead=0.8, pulse_1=0.7, ...)` | set track volumes by role / name (underscores for spaces) |
| `song.instruments`, `song.instrument(x)`, `song.instrument_names(kind=None, family=None)`, `song.families()`, `song.new_instrument(...)`, `song.arp_instrument(...)` | section 5 |
| `song.analog(name, wave="saw", cutoff=2000, ...)`, `song.dx(name, algorithm=None, feedback=None, operators=None, base=None, ...)` | synth instruments, sections 19 / 20 |
| `song.effects` | reverb, delay, chorus, compressor, limiter (`Effects`), section 21. **`song.fx` is the FX track of the studio console, not the effects** |
| `song.automate(param, points, curve=None, replace=False)`, `song.sweep(...)`, `song.fade_in(...)`, `song.fade_out(...)`, `song.lane(param)`, `song.automation` | master / effect automation, section 23 |
| `song.pattern(text, ...)` | parse seq text into a `Pattern` with the song's grid |
| `song.progression(spec, each=None)` | a `Progression` in the song's key |
| `song.comp_pattern(prog, rhythm=None, each=None, octave=4, voicing="lead", lo=None, hi=None, grid=1, gate=1.0, volume=None, track=None)` | the chords `track.comp` would write, as a `Pattern` |
| `song.spread(pattern, tracks, at=None, volume=None)` | split chords over several mono tracks (highest note to `tracks[0]`) |
| `song.drums(...)`, `song.kit` | section 8 |
| `song.section(name, bars)`, `song.arrange(order)`, `song.structure` | section 11 |
| `song.check()`, `song.summary()`, `song.harmony()`, `song.detect_key()`, `song.ascii()`, `song.warnings` | section 12 |
| `song.to_dict()`, `song.to_json()`, `song.save(path)`, `Song.from_dict(d, beats_per_bar=None, key=None)`, `Song.from_json(text, beats_per_bar=None, key=None)`, `Song.from_file(path, beats_per_bar=None, key=None)`, `song.copy()` | project JSON (`.chiptune.json`). A loaded song keeps its exact length until notes are written past its end (then it grows to whole bars). `to_dict()` adds `beatsPerBar` (when not 4) and `key` (when set); the `from_*` functions read them back (default 4/4, no key) unless you pass `beats_per_bar` / `key`. The studio does not store these two - see section 13. Everything else round-trips unchanged: effects, sends, sidechain, EQ, automation, note velocity / pan, filter / unison / dx patches, and fields this library does not know |
| `song.load()`, `song.play()`, `song.export(path, ...)`, `song.save_project(path)`, `song.analyze()` | studio bridge, section 13 |

## 4. Tracks

```python
from chiptune import Song
song = Song("nes")
lead = song["Pulse 1"]          # by name (case / spaces ignored: "pulse1" works too)
bass = song.track("bass")       # by role
tri = song.triangle             # attribute access by name or role
print(lead.kind, lead.role, lead.polyphony, lead.min_note, lead.max_note)
lead.instrument = "Lead 25%"    # by name or id
lead.volume = 0.8               # mix level 0..1
lead.set(instrument="Lead", volume=0.9, note_volume=13)
print([t.name for t in song.tracks])
```

* Lookup order: index, then name, then role. A role shared by two tracks (NES `drums`: Noise and DPCM)
  must be addressed by name. `song.drums(...)` and `song.harmony()` are methods, so use
  `song["Drums"]` / `song["harmony"]` for tracks with those names or roles.
* Properties: `name`, `index`, `kind`, `role`, `polyphony`, `min_note`, `max_note`, `instrument`,
  `volume` (0..1 normal, up to 4 = boost), `pan` (-1 left .. 1 right), `muted`, `notes` (list of `Note`:
  `step`, `length`, `pitch`, `volume`, `instrument`, `velocity`, `pan`, `end`, `name`), `cursor`, `mono`,
  `note_volume` (default note volume, 15).
* `track.set(instrument=None, volume=None, pan=None, mono=None, note_volume=None)`, `track.mute(on=True)`.
* Mixer: `track.send(...)`, `track.sends`, `track.duck(...)`, `track.eq(...)` (sections 21, 22),
  `track.automate(...)`, `track.sweep(...)`, `track.fade_in(...)`, `track.fade_out(...)` (section 23).

## 5. Instruments

Every song starts with the console's default instruments (same ids as in the studio).

```python
from chiptune import Song
song = Song("nes")
print(song.instrument_names())                  # all names
print(song.instrument_names(kind="pulse"))      # usable on pulse channels
print(song.instrument("Lead").describe())       # all fields of one instrument

hero = song.new_instrument("Hero Lead", base="Lead", duty_seq=[1, 1, 2], decay_ms=220, sustain=0.7,
                           vibrato_depth=0.3, vibrato_delay_ms=180)
song["Pulse 1"].instrument = hero               # or = "Hero Lead"
song.instrument("Bass").update(release_ms=80)   # modify an existing one
zap = song.new_instrument("Zap Tom", base="Lead", slide=-2.5, decay_ms=140, sustain=0, default_note="C5")
```

`song.new_instrument(name, base=None, **fields)` copies `base` (name or id) and changes fields;
unknown fields are rejected with the list of valid ones. Fields (snake_case, also attributes of `Instrument`):

| field | meaning |
|---|---|
| `kind` | channel kind it is designed for (`pulse`, `triangle`, `noise`, `dpcm`, `wave`, `square`, `tia`, `ay`, `sid`, `fm`, `sample`, `synth` ...) |
| `attack_ms`, `decay_ms`, `sustain` (0..1), `release_ms` | volume envelope |
| `envelope_curve` | `"linear"` (default, classic sound-driver ramps) or `"exponential"` (natural analog-style decay) - section 19 |
| `duty` | pulse duty index (NES/GB: 0=12.5%, 1=25%, 2=50%, 3=75%) |
| `duty_seq` | duty per 60 Hz frame from the note start (last value held) |
| `arpeggio` | semitone offsets cycled every frame: `[0, 0, 4, 4, 7, 7]` = fake major chord |
| `vibrato_depth` (semitones), `vibrato_rate` (Hz), `vibrato_delay_ms` | vibrato |
| `slide` | pitch sweep in semitones per frame (negative = falling: kicks, toms, lasers) |
| `wave` | waveform / sample name (meaning depends on the chip; studio: square, pulse, triangle, saw, sine, noise or a sample: strings piano flute brass organ choir bell bass kick snare hihat openhat tom crash clap rim) |
| `wave_data` | custom wavetable (GB 0..15, PCE 0..31, studio up to 256 steps) |
| `noise_short` | metallic noise; `noise_period` AY fixed noise period |
| `pulse_width` (percent), `pwm_depth`, `pwm_rate` | pulse-width modulation (C64, studio) |
| `fm` | FM patch (Genesis and x68000 FM channels, studio): `dict(algorithm=0..7, feedback=0..7, operators=[dict(multiple=, level=0..127 (0 loudest, 127 silent), attack_ms=, decay_ms=, sustain=, release_ms=, detune_cents=), ...])` with **4 operators**; see below. OPL consoles (`adlib`, `opl3`): **2 operators** (algorithm 0 = FM, 1 = additive) or, on the opl3 `4-Op` channels, 4 operators (algorithm 0 = 1>2>3>4, 1 = 1 + 2>3>4, 2 = 1>2 + 3>4, 3 = 1 + 2>3 + 4); operators also take `wave=` (adlib 0..3: sine, half sine, absolute sine, quarter sine; opl3 also 4..7: alternating sine, camel sine, square, log sawtooth), `tremolo=True`, `vibrato=True` (the chip's fixed LFOs). `noise=True` on the patch turns the last operator into noise (drums; on `x68000` only channel `FM 8 / Noise`). `song.check()` reports a 4-operator patch on a 2-operator channel, waves above 3 on adlib and noise on x68000 FM 1-7 |
| `default_note` | suggested pitch; set for one-shot drums |
| `filter`, `distortion`, `unison`, `sub_level`, `glide_ms` | studio console: per-voice filter, distortion / bit crusher, stacked detuned oscillators, sub-oscillator, portamento - section 19 |
| `dx` | studio console: DX7-style 6-operator FM patch - section 20 |
| `analog` | studio console: multi-oscillator patch (up to 3 oscillators, sync, ring, noise, pitch envelope, drift) - section 26 |
| `drum` | studio console: synthesised drum-machine voice (808 / 909 style) - section 27 |

The studio console has 177 presets (the last 36, "GM ...", are General MIDI hand percussion - section 30). `song.instrument_names(family=...)` / `song.families()` list them by
family (`instrument.family`): `"dx"` (24 DX7-style FM presets: "DX E.Piano", "DX Bell", "DX Bass", "DX Brass",
"DX Strings" ...), `"analog"` (33 filter / unison / multi-oscillator synths: "Analog Bass", "Acid Bass",
"Juno Pad", "Supersaw Lead", "Sweep Pad", "Filter Pluck", "Reese Bass", "Warm Pad", "Mono Bass",
"Sync Sweep Lead", "Prophet Brass", "PWM Strings" ...), `"fm"` (4-operator FM), `"sample"`,
`"chip"` (plain waveforms) and `"drums"` (the sampled / chip kit and the "808 ..." / "909 ..." drum machines, section 27).

FM patches:

* A patch has **4 operators** (operator 1 first). Operators you leave out are silent, and a patch with
  no operators at all is replaced by the engine's default patch (its `algorithm` / `feedback` are then ignored).
* Only the *carriers* are heard, the other operators modulate them: operator 4 for algorithms 0-3,
  operators 2 + 4 for algorithm 4, operators 2-4 for algorithms 5-6, all four for algorithm 7.
  `feedback` acts on operator 1. A lower modulator `level` number = brighter.
* On FM channels the operators' envelopes shape the sound; the instrument-level `attack_ms`, `decay_ms`,
  `sustain`, `release_ms` are ignored there.
* Setting `fm` on an instrument that already has a patch **merges**: `inst.update(fm=dict(algorithm=5))`
  keeps the feedback and the operators; `operators=[...]` replaces all operators; `fm=None` removes the patch.
* `song.check()` reports an FM instrument (used on an FM channel) that cannot sound as written: every
  carrier missing or at level 127, or no operators.

`chiptune.INSTRUMENT_FIELDS` / `chiptune.FM_OPERATOR_FIELDS` map these names to the project-JSON fields.
`instrument.update(**fields)`, `instrument.describe()`, `instrument.id`, `instrument.name`, `instrument.is_drum`, `instrument.family`, `instrument.data` (the JSON dict).

## 6. Writing notes

All writing methods return the track (chainable) and accept `at=` (step, relative to the current
section), `volume=` (0..15) and `instrument=` (name or id, overrides the track's instrument for those notes).
Most also take `velocity=` (0..127) and `pan=` (-1..1) - studio console, section 6.3.

### 6.1 seq notation

`track.seq(text, at=None, repeat=1, transpose=0, volume=None, instrument=None, length=1, octave=4, gate=None, mono=None, velocity=None, pan=None)`

```python
from chiptune import Song
song = Song("studio")
lead, keys = song.lead, song.keys
lead.seq("E5:4 G5:2 A5:2 | R:4 C6:8:v12")               # notes, a rest, a per-note volume
keys.seq("[C4 E4 G4]:8 Am7:8 | F@3:8 G7@3:8")           # chord brackets and chord symbols
lead.seq("L2 C5 D5 E5 G5 ~ ~ (A5 G5)*2 E5:4", at=song.bar(2))   # default length, ties, repeat group
lead.seq("C5:1b D5:0.5b E5:0.5b G5:2b", at=song.bar(3))          # lengths in beats
lead.seq("C4:2:iPluck E4:2:i20 G4:4", at=song.bar(4))            # per-note instrument (name or id)
```

Grammar (tokens are separated by spaces):

| token | meaning |
|---|---|
| `C4` `F#3` `Bb2` `60` | a note (name with octave, or MIDI number) |
| `:LEN` | length: steps (`:4`), beats (`:2b`, `:0.5b`) or bars (`:1bar`); default is `length=` (1 step) |
| `:vVOL` | note volume 0..15 |
| `:iINSTRUMENT` | instrument id (`:i5`) or name without spaces (`:iNoiseHat`, `:iFM_Brass`; case, spaces and punctuation are ignored) |
| `:velN` | key velocity 0..127 (`:vel110`) - studio console, section 6.3. Not the same as `:vN` (volume 0..15) |
| `:panX` | per-note pan offset -1..1 (`:pan-0.5`, `:pan0.3`, `:panL`, `:panR`, `:panC`) - studio console |
| `R` `r` `-` `.` `_` | rest (takes `:LEN` too) |
| `[C4 E4 G4]:4` or `C4+E4+G4:4` | chord from explicit notes |
| `Am7:8` `F#m7b5:4` `Bbmaj7/D:16` | chord symbol, root in octave `octave=` (default 4); `Am7@3` puts the root in octave 3 |
| `~` | tie: extends the previous note / chord by one length (`~:4` by 4 steps) |
| `\|` | bar line: takes no time; a bar line that is not on a bar boundary is reported in `song.check()` - cheap protection against rhythm arithmetic mistakes |
| `L4` / `V12` | set the default length / volume for the following tokens |
| `(C4:2 E4:2)*3` | repeat group |

Modifiers can come in any order (`E5:v10:4`). A token that reads as a note is a note: **`E7`, `A7`,
`D7`, `G7`, `B7`, `C5` are notes in octave 7 / 5, not chords** - write `E7@4`, `Edom7` or use
`track.chord("E7")` / `track.comp("E7")`, where everything is a chord.

`gate=0.5` shortens every note to half its length (staccato). `transpose=12` shifts by semitones.

### 6.2 Explicit placement

| method | meaning |
|---|---|
| `track.note(pitch, length=1, at=None, volume=None, instrument=None, velocity=None, pan=None)` | one note |
| `track.chord(chord, length=4, at=None, volume=None, instrument=None, octave=4, inversion=0, voicing="close", lo=None, hi=None, strum=0, mono=None, velocity=None, pan=None)` | a chord: symbol, roman numeral (song key), `Chord`, or pitches (`["C4","E4","G4"]`, `"C4 E4 G4"`). A single string is always tried as a chord symbol first, so `"E7"`, `"C6"`, `"C5"` are chords here (`"C4"`, which is no chord symbol, is one note); for the single note E7 use `track.note("E7")` or `["E7"]` |
| `track.strum(chord, length=4, at=None, delay=1, direction="up", volume=None, instrument=None, octave=4, velocity=None, pan=None)` | strummed chord (`chord` as in `track.chord`) |
| `track.notes_at(items, at=None, volume=None, instrument=None, velocity=None, pan=None)` | many notes: `(step, pitch, length[, volume[, instrument[, velocity[, pan]]]])` tuples or dicts with those keys (steps relative to `at`; a note before step 0 is an error) |
| `track.place(pattern, at=None, repeat=1, transpose=0, volume=None, instrument=None, mono=None, velocity=None, pan=None)` | put a `Pattern` (or seq text) on the track |
| `track.rhythm(grid_text, pitch=None, at=None, bars=None, repeat=1, grid=1, gate=1.0, volume=None, instrument=None, velocity=None, pan=None)` | one pitch on a rhythm grid (`"x-x-x-xx"`) |
| `track.rest(length=1)`, `track.goto(at)` | move the write cursor |
| `track.clear(start=None, end=None)` | delete the notes that start in `start..end`. No arguments: delete the whole track - inside a section only from the section start on (earlier sections are kept) - and move the cursor back to the start |
| `track.clip(start=0, end=None)` | existing notes as a `Pattern` |

```python
from chiptune import Song
song = Song("studio")
song.keys.chord("Am7", length="1bar", voicing="open", octave=3)
song.keys.strum("Dm9", length=16, delay=1)
song.keys.chord(["C4", "E4", "G4", "B4"], length=8, at=song.bar(2))
song.bass.note("A1", "1bar").note("F1", "1bar")
song.bass.notes_at([(0, "C2", 4), (4, "G2", 4, 12)], at=song.bar(2))
```

### 6.3 Velocity and per-note pan (studio console)

Every note has a **volume** (0..15, how loud) and optionally a **velocity** (0..127, how hard the key is
hit) and a **pan** offset (-1..1, added to the track pan). Velocity never changes the loudness: it makes
DX patches brighter (operator `velocity`) and opens filters with `velocity_amount`. A note without a
velocity uses `volume / 15 * 127`, so accents in rhythm grids (`X` / `x` / `o`) already brighten those
instruments; set `velocity` to control brightness independently of loudness.

```python
from chiptune import Song
song = Song("studio")
song.keys.instrument = "DX E.Piano"
song.keys.seq("C4:4:vel50 E4:4:vel80 G4:4:vel110 C5:4:vel127")          # soft and dark -> hard and bright
song.keys.chord("Am7", length=8, velocity=70, at=song.bar(1))
song.keys.comp("F G", rhythm="x--x--x-", velocity=100, at=song.bar(2))
riff = song.pattern("A4:2 C5:2 E5:2 A5:2 E5:2 C5:2 A4:2 E4:2")
riff = riff.with_velocity(72).accent(8, boost=0, velocity=120)          # brightness accent on every 2nd beat
riff = riff.humanize(0, velocity=10, seed=1).spread_pan(0.5)            # human touch; low notes left, high right
song.arp.place(riff, at=0, repeat=4)
song.lead.seq("E5:8:panL G5:8:panR", at=0)                              # per-note pan
song.keys.humanize(velocity=8, seed=2)                                  # vary the notes already on a track
print(song.keys.notes[0], song.arp.notes[0].velocity, song.arp.notes[0].pan)
```

`track.humanize(volume=0, velocity=0, seed=0, start=None, end=None)` varies existing notes (seeded).
Pattern helpers: `p.with_velocity(v)`, `p.with_pan(x)`, `p.spread_pan(width=0.6)`,
`p.humanize(amount=2, seed=0, velocity=0)`, `p.accent(every, boost=3, offset=0, velocity=None)`.

## 7. Chords, progressions, arpeggios, bass

A *progression* is a string of chord symbols and/or roman numerals (or a `Progression`). Every chord
lasts `each` (default one bar) unless it carries its own length: `"Am:8 F:8 C:1bar"`. Roman numerals
need a key: `Song(key="A minor")` or `progression("i VI III VII", key="A minor")`.

```python
from chiptune import Song
song = Song("studio", key="C major", bpm=110)
song.pad.comp("I V vi IV")                                         # sustained, voice-led
song.chords.comp("C G Am F", rhythm="x--x--x-x--x--x-", volume=12)  # rhythm grid per chord
song.keys.comp("Cmaj7 G7 Am7 Fmaj7", voicing="drop2", octave=4, at=song.bar(4))
song.arp.arp("C G Am F", pattern="updown", rate=1, octaves=2, octave=5)
song.arp.arp("C G Am F", pattern=[0, 2, 1, 2], rate=2, length=4, at=song.bar(4))   # ringing figure
song.bass.bass("C G Am F", style="octave")
song.sub.bass("C G Am F", style="walking", at=song.bar(4))
print(song.harmony())
```

| method | meaning |
|---|---|
| `track.comp(prog, rhythm=None, each=None, at=None, octave=4, voicing="lead", lo=None, hi=None, grid=1, gate=1.0, volume=None, instrument=None, repeat=1, mono=None, velocity=None, pan=None)` | play chords. `rhythm=None`: one sustained chord per span. `voicing="lead"`: smooth voice-leading inside `lo..hi` (default about G3..D5 for `octave=4`); or `"close"`, `"open"`, `"drop2"`, `"drop3"`, `"shell"`, `"power"` with the root in `octave` |
| `track.arp(prog, pattern="up", rate=1, each=None, at=None, octave=4, octaves=1, gate=1.0, length=None, volume=None, instrument=None, repeat=1, seed=0, voicing="close", lo=None, hi=None, velocity=None, pan=None)` | arpeggio: one chord tone every `rate` steps. `pattern`: `"up"`, `"down"`, `"updown"`, `"downup"`, `"random"` (seeded) or a list of chord-tone indices. `length` lets notes ring. `voicing="lead"` keeps the figure in one register |
| `track.bass(prog, style="root", rhythm=None, each=None, at=None, octave=2, grid=1, gate=1.0, volume=None, instrument=None, repeat=1, velocity=None)` | bass line. `style`: `"root"`, `"fifth"` (root/fifth), `"octave"` (root/octave eighths), `"arp"` (root-fifth-octave-fifth), `"walking"` (one note per beat with a chromatic approach). Slash chords use the slash bass. Roots are in `octave`; when the line (with its fifths / octaves) does not fit the track's range the **whole line** is moved by octaves, so the contour is kept. Only a line wider than the track's range gets single roots moved, which `song.check()` reports |

Rhythm grids (also used by drums): one character per `grid` steps - `X` accent (100% of `volume`),
`x` hit (80%), `o` ghost (40%), `1`-`9` explicit volume, `.` rest, `-` holds the previous hit one more
cell; spaces and `|` are ignored. The grid restarts on every chord and is tiled to fill it.

## 8. Drums

`song.drums(at=None, bars=None, repeat=1, grid=1, length=1, volume=None, **pieces)` - one grid string per kit piece.

```python
from chiptune import Song
song = Song("studio")
song.drums(kick="x...x...x...x.x.", snare="....X.......X...", hat="x.xox.xox.xox.xo", bars=3)
song.drums(kick="x...x...x.......", snare="....X.....x.x.xX", tom_hi="............x...", tom_low="..............x.")
song.kit.hit("crash", at=song.bar(4))
song.kit.roll("snare", length=8, at=song.bar(3, 2))       # crescendo roll
print(song.kit.describe())                                # which instrument / track / pitch each piece uses
```

* Pieces: `kick snare clap rim tom_low tom_mid tom_hi crash open_hat hat ride shaker`
  (`chiptune.DRUM_PIECES`; aliases `bd sd hh oh tom cymbal` ...). Any drum instrument name also works:
  `song.drums(**{"Chip Kick": "x...x..."})`.
* Without `bars` the longest grid plays once; with `bars` every grid is tiled over that many bars.
  Without `at` a call continues after the previous `drums()` call (the kit has its own cursor;
  `hit()` and `roll()` do not move it).
* The kit is detected from the console (`song.kit`, a `DrumKit`): on **studio** kick/snare/clap/rim/toms/crash go
  to "Drums", hats/ride to "Drums 2", shaker to "Perc", each drum on its own pitch so they ring over
  each other. On **real consoles** pieces share mono channels (NES: kick/snare/toms on DPCM, hats on
  Noise; Genesis: FM kick on FM 6, the rest on PSG Noise ...). Two pieces on the same step of the same
  channel are merged by priority (kick > snare > clap > rim > toms > crash > open hat > hat > ride > shaker).
* Pieces a console lacks fall back (clap/rim -> snare, open_hat/ride/shaker -> hat, crash -> open hat,
  toms -> re-pitched tom or snare). The Atari 2600 has no drum channel: map pieces yourself.
* `kit.map(piece, instrument=None, track=None, pitch=None)` re-maps or adds a piece;
  `kit.piece(name)` -> `.track`, `.instrument`, `.pitch`; `kit.pieces` (dict); `DrumKit(song, track="Noise")` forces one track.
* Studio console: `kit.use("808")` / `kit.use("909")` switch to the synthesised drum machines,
  `kit.use("default")` back to the sampled kit (section 27).
* `kit.pattern(...)` is the same as `song.drums(...)`; `kit.hit(piece, at=None, volume=15, length=None)`;
  `kit.roll(piece="snare", length=4, at=None, rate=1, from_volume=6, to_volume=15)`.

```python
from chiptune import Song
song = Song("atari2600")
song.kit.map("kick", instrument="Kick", track="Channel 1")
song.kit.map("snare", instrument="Noise Snare", track="Channel 1")
song.drums(kick="x.......x.......", snare="....x.......x...", bars=2)
```

## 9. Polyphony rules

* A track with `polyphony` N (studio: 8) keeps overlapping notes. A new note only replaces an
  overlapping note **of the same pitch**. More than N simultaneous notes steal voices and are reported
  by `song.check()`.
* On a **monophonic** track (all real consoles) a new note cuts the note that is still sounding and
  replaces notes that start inside it - exactly like the studio's piano roll.
* A chord written to a mono track follows the `mono` rule (per call `mono=`, per track
  `track.mono = ...`, or `Song(mono=...)`):
  * `"error"` (default) - raise an error that explains the options;
  * `"arp"` - play the lowest note with an automatically created fast-arpeggio instrument (the classic
    chiptune fake chord; one instrument per chord shape, e.g. "Pluck arp 0-4-7");
  * `"top"` / `"root"` - keep only the highest / lowest note.
* To play real chords on mono hardware use several channels: `song.spread(pattern, [track1, track2, ...])`.

```python
from chiptune import Song
song = Song("nes", key="C major")
song["Pulse 2"].mono = "arp"
song["Pulse 2"].comp("C G Am F", rhythm="x--x--x-x--x--x-", instrument="Pluck", volume=10)
song.spread("[E4 G4]:8 [F4 A4]:8 [G4 B4]:16", ["Pulse 1", "Pulse 2"], at=song.bar(4))   # two-voice harmony
print([i.name for i in song.instruments if "arp" in i.name])
```

## 10. Patterns (clips)

`pattern(text, length=1, volume=None, instrument=None, octave=4, steps_per_beat=4, beats_per_bar=4, check_bars=False)`
parses seq text into a `Pattern` (`Clip` is the same class); `song.pattern(text)` uses the song's grid.
Every transform returns a **new** pattern. `stretch(factor)` rounds note starts and ends to the nearest
step (halves up); notes that land on the same step are stacked (e.g. 1-step notes at `0.5`).
`reverse()` mirrors inside the pattern's length (or its last note end when notes ring past it).

```python
from chiptune import Song, Pattern, pattern
song = Song("studio")
riff = pattern("E4:2 G4:2 A4:4 G4:2 E4:2 D4:4")
song.lead.place(riff)                                   # at the cursor (step 0)
song.lead.place(riff.transpose(5), repeat=2)            # continues after the first one
song.lead.place(riff.reverse().with_volume(11))
song["Lead 2"].place(riff.diatonic("C major", 2).shift(2).scale_volume(0.6), at=0)   # a third above, delayed
fill = (riff.slice(0, 8) * 2).fade(8, 15).humanize(2, seed=7)
song.keys.place(fill.octave(-1), at=song.bar(4))
hits = Pattern.from_notes([(0, 2, "C3"), (3, 1, "C3", 11), (6, 2, "G3")], length=16)   # (start, length, pitch[, volume[, instrument[, velocity[, pan]]]])
song.bass.place(hits, at=0, repeat=4)
print(riff.length, len(riff), riff.text())
```

| member | meaning |
|---|---|
| `p.length`, `len(p)`, `p.events`, `p.end`, `p.pitches()`, `p.groups()`, `p.text()` | steps, note count, `Ev` list (`start`, `length`, `pitch`, `volume`, `instrument`, `velocity`, `pan`), ... |
| `p.transpose(semitones)`, `p.octave(n)`, `p.diatonic(scale, steps)`, `p.snap(scale)` | pitch |
| `p.repeat(n)` / `p * n`, `p + q` (join), `p \| q` (overlay), `p.reverse()`, `p.stretch(factor)`, `p.slice(start, end)`, `p.shift(steps)`, `p.with_length(steps)`, `p.gate(fraction)` | time |
| `p.with_volume(v)`, `p.scale_volume(f)`, `p.fade(a, b)`, `p.humanize(amount=2, seed=0, velocity=0)`, `p.accent(every, boost=3, offset=0, velocity=None)`, `p.with_instrument(x)` | dynamics / sound |
| `p.with_velocity(v)`, `p.with_pan(x)`, `p.spread_pan(width=0.6)` | key velocity / per-note pan (studio console, section 6.3) |
| `p.top()`, `p.bottom()` | highest / lowest note of every chord |
| `Pattern.from_notes(tuples, length=None)`, `p.copy()` | construction |
| `parse_length(spec, steps_per_beat=4, beats_per_bar=4, what="length")` | `"2b"` -> 8 |
| `grid_hits(grid)` | rhythm grid -> `([(cell, volume, cells_held), ...], cell_count)` |
| `rng(seed=0)` | a seeded `random.Random` for reproducible randomness |

## 11. Sections and arrangement

```python
from chiptune import Song
song = Song("studio", bpm=128, key="D minor")

@song.section("verse", bars=4)
def verse(sec):                       # inside: positions are relative to the section start
    sec.pad.comp("Dm Bb F C")
    sec.bass.bass("Dm Bb F C", style="root", rhythm="x--x--x-")
    sec.drums(kick="x.....x.x.......", snare="....x.......x...", bars=4)
    if sec.index == 1:                # second time this section plays
        sec.lead.seq("A5:8 F5:8 | D5:16", at=sec.bar(2))

@song.section("chorus", bars=4)
def chorus(sec):
    sec.pad.comp("F C Dm Bb")
    sec.bass.bass("F C Dm Bb", style="octave")
    sec.lead.seq("A5:4 C6:4 F6:8 | E6:8 C6:8 | D6:4 F6:4 A5:8 | Bb5:8 D6:8")
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)

print(song.arrange("verse verse chorus verse chorus*2"))   # [(name, start_bar, bars), ...]
```

* `@song.section(name, bars=N)` registers a function taking a `Section`: `sec.name`, `sec.bars`,
  `sec.length` (steps), `sec.start` (absolute step), `sec.index` (0 the first time it plays, 1 the
  second ...), `sec.number`, `sec.song`; everything else (`sec.lead`, `sec["Pulse 1"]`, `sec.drums`,
  `sec.kit`, `sec.bar(n)`, ...) is forwarded to the song.
* While a section runs, `at=0` / `sec.bar(0)` is the section start and every track cursor (and the
  drum cursor) starts there. Using `song.` or captured track variables inside the function is fine.
  `track.clear()` without arguments only clears from the section start on.
* Automation written inside a section (`track.automate`, `track.sweep`, `track.fade_in` ...) is
  section-relative too, and a sweep without `to` / `length` runs to the end of the section (section 23).
* A section should fit its `bars`: notes that *start* after the section's end land on top of the next
  section and are reported by `song.check()` (notes that start inside and ring over the end are fine).
* `song.arrange(order, at=None)`: `order` is a string of names (`"name*3"` repeats) or a list of
  names / `(name, bars)` / `(function, bars)` / `(name, function, bars)`. A body may also be a dict
  `{track: Pattern or seq text}` or `None` (silence). Without `at`, sections are appended after what is
  already written: the furthest track cursor or drum cursor (`song.drums` intro included), rounded up to
  a bar. `at=0` lays them over existing material instead.

## 12. Checking your work without ears

```python
from chiptune import Song
song = Song("nes", key="A minor")
song["Pulse 1"].seq("A4:4 C5:4 E5:8 | F5:4 E5:4 A4:8")
song["Triangle"].bass("Am F", style="fifth")
print(song.summary())                    # everything at a glance
print(song["Pulse 1"].ascii(bars=2))     # piano roll: # = note start, = = held
print(song.harmony())                    # [(0, 'Am'), (16, 'Fmaj7')]: (step, chord name or None) per bar
print(song.harmony(per="beat")[:4])
print(song.detect_key())                 # ('A minor', 0.88)
print(song.check())                      # [] when nothing is wrong
print(song["Pulse 1"].stats())
```

`song.check()` returns warnings for: notes outside a channel's pitch range, more simultaneous notes
than voices, notes past a fixed song end or before step 0, unknown instrument ids, an instrument
designed for another channel kind (`for` hint), FM patches that cannot sound (section 5), silent notes /
tracks, an empty song, bar lines (`|`) that are not on a bar boundary, section content that starts after
the section's bars (section 11) and a bass line wider than its track's range; and for the synth / mixer
features: studio-only features on another console (filter / unison / dx / glide, `supersaw`, note
velocity / pan, cutoff / resonance / pitch-bend automation), a send without its effect enabled, a
sidechain whose source is missing, muted or empty, a DX patch that is silent (no carrier with a level)
or does not have 6 operators, cutoff / resonance automation on a track whose instruments have no
filter, the legacy echo together with fx reverb / delay, and a mix that is boosted (track volume above 1,
more than 3 dB of compressor make-up gain, master volume above 1) without the limiter. `song.load()` / `export()`
attach these warnings to the result automatically (a later `load()` replaces the warnings of the
earlier one). `song.summary()` also lists the effects, sends, sidechains, EQ and automation.

`detect_key()` and `harmony()` are guesses from the pitch content: reliable on a whole song, easily off
on a few bars (two bars over an `Am G` bass can read as E minor). Treat a different key as a hint to
look again, not as an error.

Loudness cannot be judged from Python; mix conservatively (`song.mix`) - on the studio console a
full arrangement sits well with lead about 0.8, bass 0.8, drums 0.9 and chords / pads / arps 0.45-0.6.
To *measure* the mix ask the studio for an analysis (`song.analyze()`, section 24).

## 13. Studio bridge

```python
from chiptune import Song, studio
song = Song("gb", name="Bridge Demo")
song["Pulse 1"].seq("C5:4 E5:4 G5:8")
song.load()                                   # open in the studio
song.export("bridge_demo.wav")                # rendered by the studio after the script ends
song.export("bridge_demo.mp3", bitrate_kbps=192, loops=2, tail_seconds=2.0)
song.save_project("bridge_demo.chiptune.json")
studio.warn("remember to listen to bar 3")
print(studio.in_studio(), studio.result()["play"])
```

| function | meaning |
|---|---|
| `song.load()` / `studio.load(song)` | queue the song to be opened in the studio (the last one wins) |
| `song.play()` / `studio.play(on=True)` | also start playback |
| `song.export(path, bitrate_kbps=192, loops=1, tail_seconds=1.5, format=None)` / `studio.export(path, song=None, ...)` | queue a `.wav` or `.mp3` render, or a `.mid` MIDI file of the notes (`song=None`: the loaded song) |
| `song.save_project(path)` / `studio.save_project(path, song=None)` | queue saving a `.chiptune.json` project. The file name always ends in `.chiptune.json`: `"proj"` and `"proj.json"` both become `proj.chiptune.json` (`studio.save_project` returns the name used) |
| `studio.current_song(beats_per_bar=None, key=None)` | the song open in the studio as a `Song`, or `None` - edit it and `.load()` it back. It keeps its exact length; meter and key are **not** stored by the studio, see below |
| `song.analyze()` / `studio.analyze(on=True)` | ask for a mix analysis of the loaded song: the run result then has an `analysis` object (loudness, peaks, spectrum, per-track levels), section 24. `song.analyze()` also loads the song |
| `studio.warn(message)` | add a warning to the result |
| `studio.in_studio()`, `studio.session_dir()`, `studio.workspace_dir()`, `studio.result()`, `studio.reset()` | state |
| `song.save(path)` | write the project file directly; always works |

* Relative paths are resolved by the studio against the workspace folder (Documents\ChipTune Studio).
* Songs are **snapshotted when the call is made**, so call `load()` / `export()` after the song is
  finished. Results are written to `result.json` on every call, so they survive a later exception.
  `result.json` is `{"version": 1, "song", "exports", "saves", "play", "warnings"}` plus the optional
  `"analyze": true` when an analysis was requested.
* Outside the studio (plain `python`): `load()` / `play()` print a note and do nothing,
  `save_project()` writes the file immediately, `export()` raises `StudioError` (audio is rendered by the app),
  `analyze()` prints a note and does nothing.
* DX7 patches from a SysEx file (`.syx`) are imported by the app, not by scripts: the MCP tool
  `import_dx7_sysex` adds the voices to the open song as instruments; a script then gets the song with
  `studio.current_song()` and uses them by name like any other instrument.
* The studio's project format has no meter and no key, so `studio.current_song()` returns the song in
  4/4 without a key. For a song written with another `beats_per_bar` (or to use roman numerals) say so:
  `studio.current_song(beats_per_bar=3, key="G major")` (or assign `song.beats_per_bar` / `song.key`) -
  otherwise `song.bar(n)`, `song.bars`, `"1bar"` lengths and `|` checks count 4-beat bars. The length of
  the song is kept exactly either way; it only grows (to whole bars) when you write past its end.

```python
from chiptune import studio
song = studio.current_song()                  # None outside the studio / when nothing is open
if song is not None:
    song["Pulse 1"].fade(15, 6, song.bar(song.bars - 1), song.length_steps)    # fade out the last bar
    song.load()
```

## 14. Theory reference

```python
from chiptune import (note, note_name, chord, Chord, Scale, roman, progression, voice_lead, invert,
                      voicing, fit_range, detect_chord, detect_key, interval, transpose, pitch_class,
                      pc_name, freq, scale, SCALES)
assert note("C4") == 60 and note("Bb2") == 46 and note_name(61) == "C#4"
assert chord("Am7") == [69, 72, 76, 79] and chord("C", octave=3, inversion=1) == [52, 55, 60]
assert Chord("Bbmaj7/D").pitches(3) == [50, 58, 65, 69]            # slash bass below the chord
assert Chord("Am").arpeggio() == [0, 0, 3, 3, 7, 7]                # instrument arpeggio array
am = Scale("A minor")
assert am.degree(1) == 69 and am.degree(3, octave=5) == 84 and am.degrees("1 3 5") == [69, 72, 76]
assert am.snap(70) == 69 and am.step(69, 2) == 72 and am.chord(1, size=4) == [69, 72, 76, 79]
assert roman("V7", "C major").symbol == "G7" and roman("VI", "A minor").symbol == "F"
assert progression("ii7 V7 Imaj7", key="C major").symbols == ["Dm7", "G7", "Cmaj7"]
assert voice_lead(["Am", "F", "C", "G"]) == [[69, 72, 76], [69, 72, 77], [67, 72, 76], [67, 71, 74]]
assert invert([60, 64, 67]) == [64, 67, 72] and voicing([60, 64, 67, 71], "drop2") == [55, 60, 64, 71]
assert detect_chord([57, 60, 64, 67]) == "Am7" and detect_key([60, 62, 64, 65, 67, 69, 71, 72])[0] == "C major"
assert interval("P5") == 7 and transpose("C4", 7) == 67 and pitch_class("F#") == 6 and pc_name(10, flats=True) == "Bb"
```

| function | meaning |
|---|---|
| `note(x)` | name or number -> MIDI number (`C4` = 60; sharps `#`, flats `b`) |
| `note_name(pitch, flats=False)` | MIDI number -> name |
| `pitch_class(x)`, `pc_name(pc, flats=False)` | pitch class 0..11 <-> name |
| `interval(name)` | `"m3"` -> 3, `"P5"` -> 7, `"octave"` -> 12 |
| `transpose(x, semitones)`, `freq(pitch)` | shift pitch(es); frequency in Hz |
| `Scale(root, mode)` / `scale(...)` | `Scale("A", "minor")`, `Scale("F# dorian")`, `Scale("Am")`. Modes: `SCALES` keys - major, minor, harmonic_minor, melodic_minor, dorian, phrygian, lydian, mixolydian, locrian, major_pentatonic, minor_pentatonic, blues, whole_tone, chromatic, phrygian_dominant, hungarian_minor, diminished, in_sen, hirajoshi |
| `Scale.degree(n, octave=4)` | pitch of degree n (1 = tonic, 8 = tonic above, 0 = one below); `"b3"`, `"#4"` allowed |
| `Scale.degrees("1 3 5", octave=4)`, `Scale.pitches(lo, hi)`, `Scale.pcs`, `Scale.note_names()`, `Scale.name`, `Scale.is_minor` | contents |
| `Scale.contains(p)`, `Scale.snap(p, direction="nearest")`, `Scale.step(p, steps)` | membership, quantise to the scale, diatonic transpose |
| `Scale.chord(degree, size=3, octave=4)`, `Scale.chord_name(degree, size=3)`, `Scale.relative()` | diatonic chords, relative key |
| `Chord(symbol)` | `.root`, `.bass`, `.intervals`, `.symbol`, `.pcs`, `.is_minor`; qualities: m, 7, maj7, m7, dim, dim7, m7b5 / ø, aug / +, sus2, sus4, 5, 6, m6, 6/9, 9, m9, maj9, 11, 13, add9, add11, 7b9, 7#9, 7#11, mMaj7, no3, no5, slash bass `/D` |
| `Chord.pitches(octave=4, inversion=0, voicing="close", lo=None, hi=None)` | MIDI pitches |
| `Chord.tone(k, octave=4)`, `Chord.root_pitch(octave=2)`, `Chord.transpose(n)`, `Chord.arpeggio(frames=2, octave_up=False)` | single tones, bass note, transposed chord, arpeggio array |
| `chord(symbol, octave=4, inversion=0, voicing="close", lo=None, hi=None)` | symbol -> pitches |
| `invert(pitches, n=1)`, `voicing(pitches, style)`, `fit_range(pitches, lo, hi)` | inversions, re-voicing (`close open spread drop2 drop3 shell power`), squeeze into a range |
| `voice_lead(chords, lo="C4", hi="C6", start=None, octave=4)` | smooth voicings for a chord sequence (`Chord`s, pitch lists or strings; a string without spaces is a chord symbol, so `"G7"` / `"C6"` are chords, `"C4 E4 G4"` explicit notes) |
| `roman(numeral, key)` | roman numeral -> `Chord`. Upper case major, lower case minor; suffixes as in chord symbols (diminished: `vii°`, `viio`, `viidim`, `viio7`); minor keys count degrees in natural minor (A minor: III = C, VI = F, VII = G; bVII etc. are accepted as the same); `bII`, `#iv°`, `V7/V` work |
| `progression(spec, key=None, each=None)` -> `Progression` | `.chords`, `.symbols`, `.items`, `.transpose(n)`, `.voiced(lo, hi)` |
| `detect_chord(pitches)` | name of the chord some pitches form, or `None` |
| `detect_key(pitches)` | `(key name, confidence)` |

## 15. Classic chiptune tricks

```python
from chiptune import Song
song = Song("nes", bpm=150)
p1, p2 = song["Pulse 1"], song["Pulse 2"]
p1.seq("E5:4 G5:4 C6:8 | B5:4 G5:4 D5:8")
p2.echo_of(p1, delay=3, volume=0.45)                       # echo: delayed, quieter copy on a 2nd channel
p2.clear()
p2.double(p1, semitones=-12, volume=0.6)                   # octave doubling
arp = song.arp_instrument("Am", base="Pluck")              # fake chord: play its LOWEST note
p2.clear().note("A3", "1bar", instrument=arp)
p1.fade(8, 15, 0, song.bar(2))                             # crescendo over existing notes
kick = song.new_instrument("Tri Zap", base="Triangle Lead", slide=-4, decay_ms=90, sustain=0, default_note="C4")
song["Triangle"].rhythm("x...x...x...x...", instrument=kick, bars=2)   # pitch-slide drum on the triangle
```

| helper | meaning |
|---|---|
| `track.echo_of(source, delay=2, volume=0.5, transpose=0, start=None, end=None, instrument=None)` | echo / delay line on another channel (`delay` must not move a note before step 0) |
| `track.double(source, semitones=12, volume=1.0, start=None, end=None, instrument=None)` | octave (or interval) doubling |
| `track.fade(from_volume, to_volume, start=None, end=None)` (alias `crescendo`) | ramp the volume of existing notes |
| `song.arp_instrument(chord, base, name=None, frames=2)` | arpeggio instrument for a chord shape, copied from the instrument `base` (required). `frames` = 60 Hz frames per chord note. The same chord shape, base and frames give the same instrument again (named `"<base> arp 0-3-7"`, plus `" x<frames>"` when `frames` is not 2) |
| `mono="arp"` | the same, automatically, for every chord written to a mono track |
| `slide=` on an instrument | pitch-slide kicks, toms, lasers |

## 16. Worked example: polyphonic studio song

```python
from chiptune import Song

song = Song("studio", name="Neon Harbor", bpm=118, key="F# minor")
song.pad.instrument = "Saw Pad"
song.arp.instrument = "Arp Pluck"
song.mix(lead=0.8, lead_2=0.45, chords=0.5, pad=0.45, arp=0.5, bass=0.8, drums=0.95, drums_2=0.55)

VERSE, CHORUS = "F#m D A E", "D E F#m A D E C#m F#m"

@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=11)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=5, length=3, volume=10, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x-----x---x---x-", repeat=2)
    sec.lead.seq("""C#5:4 F#5:4 A5:6 G#5:2 | F#5:6 E5:2 D5:4 F#5:4 | E5:4 A5:4 C#6:6 B5:2 | B5:8 G#5:4 E5:4 |
                    C#5:4 F#5:4 A5:6 G#5:2 | F#5:6 A5:2 D6:4 C#6:4 | C#6:6 B5:2 A5:4 E5:4 | G#5:8 R:4 B5:2 C#6:2""",
                 volume=13)
    sec.drums(kick="x.....x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.xo", bars=7)
    sec.drums(kick="x.....x.........", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")

@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=12)
    sec.chords.comp(CHORUS, rhythm="x--x--x-x--x--x-", volume=12)
    sec.bass.bass(CHORUS, style="octave")
    tune = song.pattern("""A5:6 F#5:2 D5:4 F#5:4 | G#5:6 E5:2 B4:4 E5:4 | A5:6 F#5:2 C#5:4 F#5:4 | E5:4 A5:4 C#6:8 |
                           D6:6 A5:2 F#5:4 A5:4 | B5:6 G#5:2 E5:4 G#5:4 | C#6:4 G#5:4 E5:4 G#5:4 | F#5:16""")
    sec.lead.place(tune, at=0, volume=14)
    sec["Lead 2"].place(tune.diatonic("F# minor", -2), at=0, volume=11)     # harmony a third below
    sec.drums(kick="x...x...x...x...", snare="....X.......X...", hat="x.xox.xox.xox.xo", open_hat="..x...x...x...x.", bars=8)

song.arrange("verse chorus verse chorus")
print(song.summary())
assert song.check() == []
song.load()
```

## 17. Worked example: authentic NES song

```python
from chiptune import Song

song = Song("nes", name="Castle Gate", bpm=144, key="D minor")
lead, chords, tri = song["Pulse 1"], song["Pulse 2"], song["Triangle"]
lead.instrument = "Lead"
chords.set(instrument="Pluck", mono="arp", volume=0.7)       # chords become arpeggio instruments
PROG = "Dm Bb C Dm Dm Bb C A"

@song.section("a", bars=8)
def part_a(sec):
    lead.seq("""D5:4 F5:4 A5:6 G5:2 | F5:6 D5:2 Bb4:8 | E5:4 G5:4 C6:6 Bb5:2 | A5:8 F5:4 D5:4 |
                D5:4 F5:4 A5:6 D6:2 | D6:6 Bb5:2 F5:8 | E5:4 G5:4 C6:4 E6:4 | C#6:8 A5:8""", volume=13)
    chords.comp(PROG, rhythm="x--x--x-x--x--x-", volume=9)
    tri.bass(PROG, style="octave")                             # the triangle has no volume control
    sec.drums(kick="x.....x.x.......", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x.....x.x.......", snare="....x.......x.xX", hat="x.x.x.x.x.x.x...")

@song.section("b", bars=4)
def part_b(sec):
    lead.seq("A5:2 G5:2 F5:4 D5:8 | Bb5:2 A5:2 G5:4 D5:8 | C6:2 Bb5:2 A5:4 E5:8 | A5:4 C#6:4 E6:8", volume=13)
    chords.echo_of(lead, delay=3, volume=0.45, start=0, end=sec.length, instrument="Lead 25%")   # echo trick
    tri.bass("Dm Bb C A", style="fifth", rhythm="x--x--x-x--x--x-")
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)

song.arrange("a b a")
print(song.kit.describe())
print(song.summary())
assert song.check() == []
song.load()
```

## 18. Common mistakes

* **`E7`, `A7`, `C5` inside `seq` are notes**, not chords (octave 7 / 5). Use `E7@4`, `Edom7`, or `comp` / `chord`.
* **Note volume is 0..15, track volume is 0..1.** `seq(..., volume=0.8)` is an error; `track.volume = 12` is an error.
* **Bars are 0-based**: the first bar is `song.bar(0)`.
* **Chords on a mono channel** raise an error unless you pick `mono="arp"` / `"top"` / `"root"` or use `song.spread`.
* **Drums on the studio console**: use `song.drums(...)`; each drum instrument has its own pitch
  (`default_note`), which is what lets a whole kit share one track. Writing two different drums at the
  same pitch on one track makes them replace each other.
* **`song.drums` and `song.harmony` are methods**: the tracks are `song["Drums"]`, `song["harmony"]`.
* **Call `load()` / `export()` last** - they snapshot the song at that moment.
* **Use the instrument names of the console** (`song.instrument_names()`); an instrument made for another
  channel kind is reported by `song.check()`.
* **Stay inside the channel range** (`track.min_note..track.max_note`; NES pulse channels cannot play below A1).
  `song.check()` lists offenders.
* **Mind the `|` bar lines**: a misplaced one means a bar does not add up to `song.steps_per_bar` steps.
* The NES triangle ignores note volume; the DPCM channel only plays A2..C4 (pitch = sample rate).
* `export()` only works inside the studio; `song.save("x.chiptune.json")` works everywhere.
* **`song.fx` is the FX track** of the studio console. The effects are `song.effects` (`song.effects.reverb(...)`).
* **A send needs its effect**: `track.send(reverb=0.3)` switches a missing reverb on with default settings,
  but an effect you switched off (or removed) stays off - `song.check()` reports the dead send.
* **Reverb / delay switch the legacy echo off** (`song.echo = False`), because echo + delay + reverb smear
  the mix. `song.summary()` says when that happened; set `song.echo = True` afterwards only if you mean it.
* **Velocity is not volume**: `:v12` / `volume=` is loudness 0..15, `:vel100` / `velocity=` is brightness
  0..127 of DX and filtered instruments.
* **A volume lane replaces the track volume.** Set `track.volume` / `song.mix()` first, then `fade_in()` /
  `fade_out()` / `automate("volume", ...)`; changing the mix afterwards has no effect on that track.
* **Automation values hold**: after the last point the last value stays (a filter left open, a track left
  silent after `fade_out`). End a sweep with `then=` or write the next stretch in the next section.
* **`cutoff` automation needs a filter**: use an analog preset, `song.analog(...)`, or give the instrument
  `filter=dict(cutoff_hz=...)`. The value is an offset in semitones (12 = one octave more open), not Hz.
* **Sidechain source = a whole track.** On the studio console kick, snare and clap share "Drums"; for a
  kick-only pump give the kick its own track (`song.kit.map("kick", track=...)`) and duck from that.
* **Loud mixes need the limiter**: track volumes above 1 or a lot of compressor make-up gain without
  `song.effects.limiter()` run into the soft clipper (`song.check()` warns).
* Filter / unison / DX / velocity / `supersaw` only exist on the studio console; `song.analog()` and
  `song.dx()` raise an error elsewhere.

## 19. Sound design: analog-style synths (studio console)

An instrument on the studio console is an oscillator (`wave`: square, pulse, pulse25, pulse12, triangle,
saw, sine, noise, `supersaw`, a wavetable or a sample) followed by an optional **filter** with its own
envelope, plus optional **unison** (stacked detuned oscillators), a **sub-oscillator** and **glide**.
Start from a preset (`song.instrument_names(family="analog")`), or build one with `song.analog(...)`.

```python
from chiptune import Song
song = Song("studio", bpm=120)
print(song.instrument_names(family="analog"))        # Analog Bass, Acid Bass, Juno Pad, Supersaw Lead ...

bass = song.analog("Rubber Bass", wave="saw", cutoff=180, resonance=0.35, env=40, filter_decay_ms=200,
                   sub=0.5, glide_ms=40)
lead = song.analog("Wide Lead", wave="supersaw", cutoff=4000, env=12, unison=7, detune=22, spread=0.7,
                   attack_ms=5, release_ms=200, vibrato_depth=0.15, vibrato_delay_ms=300)
pad = song.analog("Slow Pad", wave="pulse", cutoff=700, resonance=0.2, env=30, filter_attack_ms=1500,
                  filter_sustain=0.6, unison=3, attack_ms=400, release_ms=900, pulse_width=35)
wob = song.new_instrument("Wobble", base="Analog Bass", filter=dict(lfo_rate_hz=4, lfo_depth=18))   # copy + change
song.instrument("Juno Pad").update(filter=dict(cutoff_hz=900), unison=dict(voices=5, detune_cents=18))
song.bass.instrument, song.lead.instrument, song.pad.instrument = bass, lead, pad
song.bass.bass("Am F C G", style="octave")
song.pad.comp("Am F C G")
song.lead.seq("E5:8 G5:8 | A5:16 | G5:8 E5:8 | D5:16")
print(bass.filter, bass.sub_level, bass.glide_ms, lead.unison)
```

`song.analog(name, wave="saw", cutoff=2000, resonance=0.2, env=0, filter_type="lowpass24", unison=1, detune=12, spread=0.5, sub=0, glide_ms=0, attack_ms=2, decay_ms=0, sustain=1.0, release_ms=120, filter_attack_ms=0, filter_decay_ms=300, filter_sustain=0, filter_release_ms=200, key_track=0.3, drive=0, velocity=0, lfo_rate=0, lfo_depth=0, oscillators=None, sync=False, ring=0, noise=0, pitch_env=0, pitch_env_decay_ms=200, pitch_env_target="all", drift=0, **fields)`
creates the instrument and returns it (`**fields` = any other instrument field). `oscillators` ... `drift` build a
multi-oscillator patch (hard sync, ring modulation, noise, pitch envelope): section 26.

| argument | meaning |
|---|---|
| `wave` | `saw`, `square`, `pulse` (+ `pulse_width`), `pulse25`, `pulse12`, `triangle`, `sine`, `supersaw` (7 detuned saws) or `noise` |
| `cutoff`, `resonance`, `filter_type` | filter cutoff in Hz (16..19800), resonance 0..1 (above 0.6 it whistles), type `lowpass24` (24 dB/oct, the classic synth filter), `ladder` (Moog-style 24 dB/oct: `drive` saturates inside the resonance loop, resonance thins the bass - fat, squelchy basses and leads), `lowpass` (12 dB), `highpass`, `bandpass`, `notch` |
| `env` | how far the filter envelope moves the cutoff at its peak, in **semitones** (-96..96; 36 = three octaves up from `cutoff`). This is what makes a bass "pluck" or a pad "bloom" |
| `filter_attack_ms`, `filter_decay_ms`, `filter_sustain` (0..1), `filter_release_ms` | the filter envelope: short decay + sustain 0 = pluck / bass; long attack = slow sweep-in |
| `key_track` | 0..1: the cutoff follows the note pitch (1 = exactly; reference C4) |
| `drive` | 0..1 soft saturation before the filter |
| `velocity` | semitones of extra cutoff at key velocity 127 (section 6.3) |
| `lfo_rate`, `lfo_depth` | filter wobble: rate in Hz (0 = off), depth in semitones (0..48) |
| `unison`, `detune`, `spread` | number of stacked oscillators 1..7, detune of the outermost in cents (0..100), stereo spread 0..1 |
| `sub` | level 0..1 of a square sub-oscillator one octave below |
| `glide_ms` | portamento: each note slides in from the previous note's pitch |
| `attack_ms`, `decay_ms`, `sustain`, `release_ms` | the volume envelope |

The same things as instrument fields (`song.new_instrument(...)`, `instrument.update(...)`, attributes):

* `filter=dict(type=, cutoff_hz=, resonance=, env_amount=, attack_ms=, decay_ms=, sustain=, release_ms=, key_track=, lfo_rate_hz=, lfo_depth=, drive=, velocity_amount=)` -
  `chiptune.FILTER_FIELDS`, types `chiptune.FILTER_TYPES`. Setting it **merges** with the instrument's
  current filter (values you do not pass are kept; a new filter starts from lowpass 2000 Hz);
  `filter=None` removes it. Shortcuts: `filter=800` (cutoff), `filter="highpass"` (type).
* `unison=dict(voices=1..7, detune_cents=0..100, spread=0..1)` (or just `unison=5`); `unison=None` removes it.
* `sub_level=0..1`, `glide_ms=...`.
* `distortion=dict(type=, amount=0..1, mix=0..1, crush_bits=0..16, downsample=1..64)` - per-voice distortion after the
  filter and before the volume envelope. Types `chiptune.DISTORTION_TYPES`: `soft` (tanh), `hard` (clip), `cubic`,
  `diode`, `asym` (adds even harmonics), `tube`, `fold` and `sinefold` (wavefolders - metallic, buzzy), `shape`.
  `amount` 0 switches the shaper off; `crush_bits` (0 = off) is a bit crusher, `downsample` (1 = off) holds every
  Nth sample for gritty aliasing. Shortcuts: `distortion="fold"`, `distortion=0.7`, `distortion=True`. It merges like
  `filter`; `distortion=None` removes it. Studio console only.
* `envelope_curve="exponential"` (any console) - the volume envelope rises fast and decays / releases exponentially,
  reaching -60 dB at `decay_ms` / `release_ms`, like an analog synth or a real instrument (natural plucks, pianos,
  bells and pad tails). The default `"linear"` keeps the classic straight ramps of a chip sound driver.
* Wrong names or out-of-range values raise a `ValueError` listing what is valid.

Recipes: **bass** - saw or square, `filter_type="lowpass24"`, cutoff 120-250, env 30-45, filter decay
150-300 ms, `sub=0.4`; **acid** - resonance 0.7-0.85, `drive=0.4`, `glide_ms=60`, overlapping notes;
**pluck** - cutoff 300-600, env 40-55, filter decay 120-250 ms, volume `sustain=0`; **pad** - `unison=3..5`,
slow volume attack, cutoff 500-1200, long filter attack; **supersaw lead** - `wave="supersaw"`, cutoff
3000-6000, `spread=0.7`, a little vibrato. Move the cutoff over time with `track.sweep("cutoff", ...)` (section 23).

## 20. DX synth: 6-operator FM (studio console)

Instruments named "DX ..." are Yamaha-DX7-style patches: six sine *operators* (OP1..OP6), each with its
own envelope, wired by one of 32 *algorithms*. **Carriers** are heard; **modulators** change the tone
of the operator they feed (more modulator level = brighter). The 24 presets cover the classics:

```python
from chiptune import Song, dx_op, dx_patch, dx_carriers, DX_ALGORITHMS, DX_ENVELOPES
song = Song("studio")
print(song.instrument_names(family="dx"))           # DX E.Piano, DX Tine Piano, DX Bell, DX Bass, DX Brass ...
song.keys.instrument = "DX E.Piano"                 # just use a preset by name

print(DX_ALGORITHMS[4], dx_carriers(5))             # routing of algorithm 5: three carrier <- modulator pairs
bell = song.dx("My Bell", algorithm=5, feedback=3, operators=[
    dx_op(ratio=1, level=96, env="bell"),                    # OP1 carrier: the fundamental
    dx_op(ratio=3.5, level=66, env="pluck", velocity=5),     # OP2 modulates OP1: inharmonic = bell-like
    dx_op(ratio=2, level=84, env="bell", detune=3),          # OP3 carrier, slightly detuned for shimmer
    dx_op(ratio=7, level=52, env="perc", velocity=6),        # OP4 modulates OP3: a bright click
])                                                           # OP5 / OP6 left out = silent
soft = song.dx("Soft EP", base="DX E.Piano", feedback=1, lfo_pmd=6)          # a preset with changes
bass = song.dx("Knock Bass", algorithm=1, operators=[
    dx_op(ratio=1, level=99, env=(99, 55, 70, 60)),          # env = (attack, decay, sustain, release)
    dx_op(ratio=1, level=78, env="pluck", velocity=4)])
bass.update(dx=dict(feedback=5))                             # merge: everything else is kept
song.arp.instrument = bell
song.arp.arp("Am F C G", pattern="updown", rate=2, octave=5, length=4, velocity=90)
print(sorted(DX_ENVELOPES), bell.dx["operators"][0]["outputLevel"])
```

`song.dx(name, algorithm=None, feedback=None, operators=None, base=None, **fields)` creates the instrument.
Without `base` give `operators` (algorithm defaults to 1); with `base` (a DX instrument) only what you
pass changes. `**fields` are patch fields or instrument fields.

`dx_op(ratio=None, level=None, env=None, attack=None, decay=None, sustain=None, release=None, fixed_hz=None, detune=None, velocity=None, **fields)` describes one operator:

| argument | meaning |
|---|---|
| `ratio` | frequency ratio to the note: 1 = the note, 2 = octave up, 0.5 = octave down; whole ratios sound harmonic, 1.41 / 3.5 / 7.1 metallic or bell-like. `fixed_hz=` gives a fixed frequency instead |
| `level` | output level 0..99 (about 0.75 dB per step). Carrier: loudness. Modulator: brightness - 50-65 is mild, 70-85 bright, 90+ harsh. Default: 99 for a carrier, 65 for a modulator |
| `env` | envelope: a name from `DX_ENVELOPES` (`organ`, `piano`, `pluck`, `bell`, `perc`, `pad`, `strings`, `brass`) or `(attack, decay, sustain, release)` with DX **rates** 0..99 (99 = instant, 50 = slow) and a sustain **level** 0..99. `attack=` / `decay=` / `sustain=` / `release=` change single values |
| `detune` | -7..7 (about a cent per step): detune two carriers against each other for chorus-like shimmer |
| `velocity` | velocity sensitivity 0..7: how much the key velocity raises this operator's level (on modulators: harder = brighter) |
| `**fields` | the raw DX names in `chiptune.DX_OPERATOR_FIELDS`: `rates=[R1..R4]`, `levels=[L1..L4]`, `output_level`, `mode`, `coarse`, `fine`, `velocity_sens`, `rate_scaling` (0..7, higher notes decay faster), `amp_mod_sens`, `break_point`, `left_depth`, `right_depth`, `left_curve`, `right_curve` |

Patch fields (`chiptune.DX_FIELDS`): `algorithm` 1..32, `feedback` 0..7 (self-modulation of the algorithm's
feedback operator: 0 = pure, 7 = noisy / sawtooth-like), `transpose` (0..48, 24 = none), `lfo_speed`,
`lfo_delay`, `lfo_pmd` (vibrato depth), `lfo_amd` (tremolo depth, per operator via `amp_mod_sens`) 0..99,
`lfo_wave` (`triangle`, `saw_down`, `saw_up`, `square`, `sine`, `sample_hold`), `lfo_sync`, `pitch_mod_sens`
0..7, `pitch_rates` / `pitch_levels` (pitch envelope, 50 = no change), `osc_key_sync`.

* `chiptune.DX_ALGORITHMS[n - 1]` describes algorithm n as `"carriers 1 3; 2>1 6>5 5>4 4>3; feedback 6"`
  (`2>1` = OP2 modulates OP1); `dx_carriers(n)` / `chiptune.DX_CARRIERS[n]` list the carriers.
  Useful ones: **1 / 2** two stacks (2>1 and 6>5>4>3) for basses, brass, complex leads; **5** three pairs
  (e-pianos, bells); **32** six carriers (organ: additive, ratios 0.5 1 2 3 4 ...); **16-18** one carrier with
  many modulators (aggressive).
* `dx_patch(algorithm=1, feedback=0, operators=(), **fields)` returns the patch dict for
  `new_instrument(..., dx=...)`; `instrument.update(dx=dict(...))` merges (`operators=[...]` replaces all six).
* A patch always has six operators; the ones you do not list are silent. `song.check()` reports a patch
  in which no carrier has a level (silent), like the engine does.
* The instrument-level volume envelope and `wave` are ignored by DX patches (the operators have envelopes);
  vibrato comes from the patch LFO (`lfo_pmd`). Note velocity matters a lot: see section 6.3.
* Importing real DX7 SysEx banks is done by the app (MCP tool `import_dx7_sysex`), see section 13.

## 21. Effects and sends

`song.effects` holds three **send effects** (reverb, delay, chorus) and two **master** processors
(compressor, limiter). A send effect is only heard on tracks that feed it: `track.send(...)`.
They work on every console (on the classic consoles they are simply not authentic).

```python
from chiptune import Song, FX_PRESETS
song = Song("studio", bpm=120)
fx = song.effects
fx.reverb(size=0.75, decay=2.8, level=0.5)                 # only the values you pass change
fx.delay("1/8.", feedback=0.4, ping_pong=True)             # dotted eighth, bouncing left / right
fx.chorus(rate_hz=0.5, depth_ms=3)
fx.compressor(threshold_db=-16, ratio=3, makeup_db=3)
fx.limiter(ceiling_db=-0.3)

song.lead.send(reverb=0.25, delay=0.35)                    # 0..1 per effect, post-fader
song.pad.send(reverb=0.4, chorus=0.6)
song["Drums"].send(reverb=0.1)
print(song.lead.sends, fx.active, fx.get("delay")["time_steps"], song.echo)

other = Song("studio")
other.effects.preset("hall", "master")                     # one-liners: see FX_PRESETS
print(sorted(FX_PRESETS), other.effects)
```

| method | meaning |
|---|---|
| `effects.reverb(size=None, decay=None, damping=None, pre_delay_ms=None, low_cut_hz=None, level=None, enabled=True)` | `size` 0..1, `decay` = tail in seconds (0.1..20), `damping` 0..1 (darker tail), `pre_delay_ms` 0..250, `low_cut_hz` keeps bass out of the tail (default 150), `level` = return level 0..2 |
| `effects.delay(time=None, feedback=None, ping_pong=None, low_cut_hz=None, high_cut_hz=None, level=None, time_ms=None, enabled=True)` | `time`: steps (`3`), a note value (`"1/8"`, `"1/8."` dotted, `"1/8t"` triplet, `"1/4"`, `"1/16"`), beats (`"0.75b"`) or bars; or `time_ms` (1..4000). `feedback` 0..0.95, `ping_pong` = repeats alternate left / right, the cut filters darken / thin the repeats |
| `effects.chorus(rate_hz=None, depth_ms=None, voices=None, level=None, enabled=True)` | `rate_hz` 0.01..10, `depth_ms` 0..10, `voices` 1..4 |
| `effects.compressor(threshold_db=None, ratio=None, attack_ms=None, release_ms=None, makeup_db=None, enabled=True)` | master "glue": `threshold_db` -60..0, `ratio` 1..20, `makeup_db` -12..24 (this is the loudness knob) |
| `effects.limiter(ceiling_db=None, release_ms=None, enabled=True)` | look-ahead brick-wall limiter: peaks never pass `ceiling_db` (-12..0). **Replaces the output soft clipper**, so a hot mix stays clean |
| `effects.preset(*names)` | ready-made setups: `room`, `plate`, `hall`, `cathedral` (reverbs); `slapback`, `ping_pong` (delays); `dub`, `ambient`, `synthwave` (chains - `synthwave` = reverb + ping-pong delay + chorus + compressor + limiter); `glue` (compressor), `limiter`, `master` (compressor + limiter). `chiptune.FX_PRESETS` has the values |
| `effects.off(*names)`, `effects.remove(*names)` | switch off (settings kept) / delete; no names = all |
| `effects.get(name)`, `effects.is_on(name)`, `effects.active`, `effects.describe()`, `effects.data` | settings as a dict, state, enabled names, text, the project-JSON `fx` object |
| `track.send(reverb=None, delay=None, chorus=None)` | send levels 0..1 (0 = off); `track.sends`, `track.reverb_send`, `track.delay_send`, `track.chorus_send` read them |

* Every call sets only what you pass; the first call of an effect starts from sensible defaults
  (reverb: size 0.6, 2.2 s, level 0.5; delay: 3 steps, feedback 0.4, ping-pong, level 0.6; chorus: 0.6 Hz,
  3 ms; compressor: -14 dB, 3:1; limiter: -0.3 dB). Calls return the `Effects` object (chainable).
* `track.send(...)` switches an effect that was **never configured** on with its defaults. An effect you
  switched off stays off, and `song.check()` reports sends into a disabled effect.
* **Legacy echo**: the studio and SNES consoles have a simple built-in echo (`song.echo`, on by default
  there). Enabling the reverb or the delay switches it **off** automatically - echo + delay + reverb
  together smear the mix. `song.summary()` notes it; if you really want both, set `song.echo = True`
  afterwards (`song.check()` will mention it).
* Typical send levels: lead 0.2-0.35 reverb + 0.25-0.45 delay; pads 0.3-0.5 reverb + 0.4-0.6 chorus;
  keys 0.2-0.35 reverb; drums 0.05-0.15 reverb (snare / clap); bass and kick dry.

## 22. Sidechain ducking and EQ

```python
from chiptune import Song
song = Song("studio", bpm=124)
song.sub.name = "Kick"                                   # give the kick its own track ...
song.kit.map("kick", track="Kick")                       # ... so that only the kick triggers the ducking
song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="..x...x...x...x.", bars=4)
song.pad.instrument, song.bass.instrument = "Juno Pad", "Analog Bass"
song.pad.comp("Am F C G")
song.bass.bass("Am F C G", style="octave")

song.pad.duck("Kick", depth=0.6, release_ms=180)         # the classic pumping pad
song.bass.duck("Kick", depth=0.5, attack_ms=4, release_ms=130)
song.pad.eq(low_cut_hz=150)                              # make room for the bass
song.bass.eq(high_cut_hz=5000, low_shelf_db=2)
song["Drums 2"].eq(low_cut_hz=300, high_shelf_db=3)
print(song.pad.duck_settings, song.pad.eq_settings)
```

`track.duck(source="kick", depth=0.6, attack_ms=5, release_ms=180)` - the track's level dips whenever the
source track plays.

* `source`: a track (object, name, role or index). The default `"kick"` is a track named Kick, else the
  track the drum kit puts the kick on. `source=None` removes the ducking.
* The **whole source track** triggers. On the studio console kick, snare, clap and toms share "Drums":
  ducking from it pumps on every drum hit. For the four-on-the-floor pump give the kick its own track as
  above (any free track works).
* The source's pre-fader signal is used: a source with `volume = 0` still triggers - a silent "ghost
  kick" pattern on a spare track pumps without being heard. A **muted** source does not trigger.
* `depth` 0..1 = how far it dips (0.6 leaves 40 %); `release_ms` = how long it takes to come back (100-200
  ms pumps in time with fast tempos; longer = more obvious breathing).

`track.eq(low_cut_hz=None, high_cut_hz=None, low_shelf_db=None, high_shelf_db=None, low_shelf_hz=None, high_shelf_hz=None)` -
a high-pass (`low_cut_hz`), a low-pass (`high_cut_hz`), a low shelf (below `low_shelf_hz`, 200) and a high
shelf (above `high_shelf_hz`, 4000), gains -24..24 dB; 0 = that band is off. Only the values you pass change.
`track.eq_settings = None` / `track.duck_settings = None` remove them (both hold the project-JSON block).
Rule of thumb: low-cut everything that is not bass or kick at 120-300 Hz.

## 23. Automation

Automation changes a parameter over time. A track has one *lane* per parameter; the song has lanes for
the master volume and the effects.

```python
from chiptune import Song
song = Song("studio", bpm=120, bars=16)
song.pad.instrument = "Sweep Pad"
song.pad.comp("Am F C G", repeat=4)
song.lead.seq("E5:16 | G5:16 | A5:16 | G5:16")
song.effects.preset("hall", "ping_pong")
song.lead.send(delay=0.3)

song.pad.automate("cutoff", [(0, -24), (song.bar(4), 0), (song.bar(8), 12)], curve="smooth")
song.pad.sweep("cutoff", 12, -12, at=song.bar(12), to=song.bar(16))      # a ramp between two steps
song.pad.sweep("pan", -0.6, 0.6, at=0, length="4bar", then=0)            # ... then jump back to centre
song.pad.fade_in("2bar")                                                 # volume automation 0 -> track.volume
song.lead.automate("pitch_bend", [(0, 0), (12, 0), (16, 2)])             # bend up 2 semitones into bar 1
song.lead.automate("delay_send", {0: 0.1, song.bar(3): 0.6})             # a dict {step: value} works too
song.automate("master.volume", [(song.bar(14), 1.0), (song.bar(16), 0.0)])
song.sweep("fx.delay.feedback", 0.3, 0.8, at=song.bar(7), length="1bar", then=0.4)
print(song.pad.lane("cutoff"), song.pad.automation_value("cutoff", song.bar(2)))
print(song.check())
```

| method | meaning |
|---|---|
| `track.automate(param, points, curve=None, replace=False)` | set points `[(step, value), ...]` (or `{step: value}`) |
| `track.sweep(param, start, end, at=0, to=None, length=None, curve=None, then=None)` | ramp from `start` to `end` between step `at` and step `to` (or for `length`); `then` = value to jump to afterwards |
| `track.fade_in(length="1bar", at=0, level=None, curve=None)` | volume 0 -> `level` (default `track.volume`) |
| `track.fade_out(length="1bar", at=None, level=None, curve=None, restore=False)` | volume `level` -> 0, by default ending with the current section / the song; `restore=True` jumps back afterwards |
| `track.lane(param)`, `track.automation_value(param, step)`, `track.clear_automation(param=None)`, `track.automation` | points `[(step, value)]`, the value at a step, delete, the project-JSON lanes |
| `song.automate(param, points, curve=None, replace=False)`, `song.sweep(param, start, end, at=0, to=None, length=None, curve=None, then=None)` | the same for song parameters |
| `song.fade_in(length="1bar", at=0, level=1.0, curve=None)`, `song.fade_out(length="1bar", at=None, level=1.0, curve=None)` | master fades (`fade_out`: the last `length` of the song - call it after the notes are written) |

Track parameters (`chiptune.TRACK_AUTOMATION`):

| param | value |
|---|---|
| `volume` | absolute track level 0..2 - **replaces** `track.volume` while the lane exists |
| `pan` | -1..1 |
| `cutoff` | **semitones added** to the instrument's filter cutoff, -96..96 (-24 = two octaves darker, 0 = as programmed). Needs an instrument with a filter. Studio console |
| `resonance` | absolute 0..1, replaces the filter's resonance. Studio console |
| `pitch_bend` | semitones -48..48 (slides, dives, risers). Studio console |
| `reverb_send`, `delay_send`, `chorus_send` | absolute 0..1 (throw a delay on single phrases) |

Song parameters (`chiptune.SONG_AUTOMATION`): `master.volume` (0..2, before compressor / limiter),
`fx.reverb.level`, `fx.delay.level`, `fx.chorus.level` (0..2), `fx.delay.feedback` (0..0.95); also accepted
as `master_volume`, `reverb_level`, `delay_feedback` ...

* **Positions** are steps like everywhere else (`song.bar(n)`, `song.bar(n, beat)`), fractions allowed, and
  **relative to the current section** inside `@song.section` functions - so automation written in a
  section moves with it and repeats when the section repeats. A `sweep` without `to` / `length` runs to
  the end of the section (outside sections: the end of the song).
* **Between points** the value moves along the lane's curve (`chiptune.AUTOMATION_CURVES`): `"linear"`,
  `"smooth"` (ease in / out) or `"step"` (hold until the next point). **Before the first point** the first value
  holds, **after the last point** the last value holds - a lane always applies to the whole song.
  A lane has one curve: `curve=None` keeps it (new lanes are linear).
* A call with several points (or a sweep) **rewrites the stretch between its first and last step** and
  leaves the lane before and after it sounding exactly as it did, so each section writes its own stretch
  and a later stretch never bends an earlier one: the old value holds up to the new stretch and then
  jumps (two points on one step = an instant jump; that is also what `then=` does). A call with a
  **single point** just adds that point - consecutive single points are joined by ramps.
  `replace=True` clears the lane first.
* Unknown parameters or out-of-range values raise a `ValueError` that lists the valid ones;
  `song.check()` reports cutoff / resonance lanes on tracks without a filter and studio-only lanes on
  other consoles.

```python
from chiptune import Song
song = Song("studio", bpm=126)
song.pad.instrument = "Juno Pad"

@song.section("build", bars=4)
def build(sec):
    sec.pad.comp("Am F C G")
    sec.pad.sweep("cutoff", -30, 12, curve="smooth")         # the whole section: closed -> wide open
    sec.pad.fade_in("1bar") if sec.index == 0 else None

@song.section("drop", bars=4)
def drop(sec):
    sec.pad.comp("F G Am Am")
    sec.pad.sweep("cutoff", 12, 0, length="1bar")            # settle; then stays at 0 until the next section

song.arrange("build drop build drop")
print(song.pad.lane("cutoff"))
```

## 24. Mixing and loudness

Nobody can hear the mix from Python, but the studio can measure it. `song.analyze()` (or `song.load()`
+ `studio.analyze()`) makes the `run_python` result carry an `analysis` object for the loaded song (the
MCP tool `analyze_mix` returns the same for the song that is open). Read the numbers, change the mix,
run again.

```python
from chiptune import Song, studio
song = Song("studio", name="Mix Check")
song.pad.comp("Am F C G")
song.effects.preset("master")
song.analyze()                           # = song.load() + studio.analyze(); the result gets "analysis"
print(studio.result().get("analyze"))    # True - the optional flag in result.json
```

What `analysis` contains and what to aim for:

| field | meaning | target |
|---|---|---|
| `lufs` | integrated loudness | about **-14 LUFS** with the limiter on; -16..-11 is fine. Quieter than -18: raise levels / `makeup_db`. Louder than -10: back off |
| `peakDb`, `clippedSamples` | highest sample, samples at full scale | peak at or below the limiter ceiling (-0.3 .. -1 dB); `clippedSamples` must be 0 |
| `limiterMode` | `"lookahead"` (fx limiter on) or `"tanh"` (the built-in soft clipper) | use the limiter for loud mixes |
| `limiterGainReductionDb`, `compressorGainReductionDb` | how hard limiter / compressor work | limiter up to about 3-4 dB, compressor 1-4 dB; more sounds squashed - lower `makeup_db` or the track levels |
| `limiterDrive`, `limiterOverdriven` | pre-limiter peak (1.0 = full scale) | **without** the fx limiter keep the drive below 1.0 (above 1.2 the soft clipper audibly distorts and `limiterOverdriven` is true); with it, see the gain reduction instead |
| `crestDb` | peak-to-average ratio | 10-16 dB is lively; below 8 = over-compressed |
| `spectrum` | eight bands (`sub` 20-60 Hz, `bass`, `lowMid`, `mid`, `highMid`, `presence`, `brilliance`, `air`) with `db` and `percent` of the energy | no single band above about 45 %; `sub` + `bass` together 25-40 %; `lowMid` over 45 % = muddy (low-cut pads / keys, thin the chords); almost nothing from `highMid` up = dull (open filters, add hats / a brighter lead) |
| `channels` | per track: `name`, `notes`, `peak`, `rms`, `peakDb`, `rmsDb` | every track with notes should register; bass and kick loudest (rms about -30..-25 dB), lead within about 6 dB of pads / keys, hats and percussion 8-15 dB below the kick |
| `stereoWidth` | 0 = mono | 0.15-0.4 for a wide but solid mix (pan, unison spread, ping-pong delay, chorus) |
| `warnings` | the engine's own warnings (ignored features, dead sends, silent DX patches, soft clipper overdriven) | empty |

A loud, clean studio-console mix in practice: `song.effects.compressor(threshold_db=-18, ratio=2.5,
makeup_db=6)` + `song.effects.limiter(ceiling_db=-0.5)`, kick and bass around track volume 1.0-2.0
(volumes above 1 are fine *with* the limiter), lead 0.8-1.0, keys / arps 0.6-0.9, pads 0.5-0.6 with note
volumes 9-11, sidechain on pad and bass. Without effects keep to the conservative levels of section 12.

## 25. Worked example: synthwave with the synth features

```python
from chiptune import Song, dx_op

song = Song("studio", name="Night Drive", bpm=100, key="D minor", loop=False)
bell = song.dx("Glass Bell", algorithm=5, feedback=2, operators=[
    dx_op(ratio=1, level=96, env="bell"), dx_op(ratio=3.5, level=64, env="pluck", velocity=5),
    dx_op(ratio=2, level=82, env="bell", detune=3), dx_op(ratio=7, level=50, env="perc", velocity=6)])
bass = song.analog("Drive Bass", wave="saw", cutoff=150, resonance=0.3, env=42, filter_decay_ms=220, sub=0.5)
song.keys.instrument, song.arp.instrument, song.bass.instrument = "DX E.Piano", bell, bass
song.pad.instrument, song.lead.instrument = "Juno Pad", "Supersaw Lead"
song.sub.name = "Kick"
song.kit.map("kick", track="Kick")

song.mix(lead=1.0, pad=0.6, keys=0.9, arp=0.8, bass=1.05, kick=2.2, drums=1.6, drums_2=1.2)
song.effects.preset("synthwave")
song.lead.send(reverb=0.25, delay=0.35)
song.keys.send(reverb=0.3, chorus=0.35)
song.arp.send(reverb=0.25, delay=0.45)
song.pad.send(reverb=0.35, chorus=0.6)
song.pad.duck("Kick", depth=0.55, release_ms=170).eq(low_cut_hz=140)
song.bass.duck("Kick", depth=0.5, release_ms=130)

VERSE, CHORUS = "Dm Bb F C", "Bb C Dm Am Bb C Dm Dm"

@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=10)
    sec.pad.sweep("cutoff", -24, 6, curve="smooth")                  # opens towards the chorus
    sec.keys.comp(VERSE, rhythm="x--x--x-x--x--x-", repeat=2, volume=11, velocity=88)
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=5, length=4, volume=9, velocity=76, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x-x-x-x-x-x-x-xx", gate=0.8, repeat=2, volume=13)
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.xo", bars=8)

@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=11)
    sec.pad.sweep("cutoff", 12, 6, length="2bar")
    sec.keys.comp(CHORUS, rhythm="x--x--x-x--x--x-", volume=11, velocity=104)
    sec.arp.arp(CHORUS, pattern="updown", rate=1, octave=5, octaves=2, length=2, volume=9, velocity=100)
    sec.bass.bass(CHORUS, style="octave", volume=13)
    sec.lead.seq("""D5:6 F5:2 Bb4:4 D5:4 | E5:6 G5:2 C5:4 E5:4 | F5:4 A5:4 D5:6 C5:2 | C5:8 A4:4 E4:4 |
                    D5:6 F5:2 Bb4:4 F5:4 | G5:6 E5:2 C5:4 G5:4 | A5:8 F5:4 D5:4 | D5:12 R:4""", volume=13)
    sec.drums(kick="x...x...x...x...", snare="....X.......X...", clap="....x.......x...", hat="x.xox.xox.xox.xo", bars=8)

song.arrange("verse chorus verse chorus")
song.fade_out("2bar")
print(song.summary())
print(song.check())                      # []
song.analyze()                           # load it and ask the studio for the mix analysis
```

`python/examples/studio_synthwave.py` is the full-length version of this.

## 26. Multi-oscillator analog patches (studio console)

Section 19 builds a synth from one waveform. An **analog patch** (`instrument.analog`) stacks up to
**three oscillators**, each with its own wave, tuning and level, and adds hard sync, ring modulation, noise,
a pitch envelope and drift. Its output runs through the same instrument filter, volume envelope
(`attack_ms` ... `release_ms`), `unison` (stacks the whole oscillator set), `glide_ms`, vibrato and
`pwm_depth` / `pwm_rate` (moves the width of the pulse oscillators).
Presets: "Mono Bass", "Pedal Bass", "Sync Sweep Lead", "Sync Bass", "Prophet Brass", "Fifth Lead",
"PWM Strings", "Ring Bell", "Octave Keys", "Drift Pad", "Wind", "Organ Stack", "Zap Tom".

```python
from chiptune import Song, analog_osc
song = Song("studio", bpm=120)

fat = song.analog("Three Saws", oscillators=[analog_osc("saw", cents=-8), analog_osc("saw", cents=8),
                                              analog_osc("pulse", octave=-1, level=0.7)],
                  cutoff=300, env=36, filter_decay_ms=250, drift=0.4)
sync = song.analog("Sync Scream", oscillators=[analog_osc("saw", level=0), analog_osc("saw", semitones=7)],
                   sync=True, pitch_env=24, pitch_env_decay_ms=500, pitch_env_target="osc2", cutoff=7000,
                   filter_type="lowpass")
bell = song.analog("Clang", oscillators=[analog_osc("sine", level=0.4), analog_osc("sine", octave=1, semitones=7, level=0)],
                   ring=1, cutoff=6000, decay_ms=1200, sustain=0, release_ms=800)
song.instrument("Mono Bass").update(analog=dict(drift=0.6))             # merges: the oscillators are kept
song.bass.instrument, song.lead.instrument, song.keys.instrument = fat, sync, bell
song.bass.bass("Am F C G", style="octave")
song.lead.seq("A4:8 C5:8 | E5:16 | D5:8 C5:8 | B4:16")
song.keys.comp("Am F C G", rhythm="x.......x.......")
print(fat.analog["oscillators"][2], sync.family)
```

`analog_osc(wave="saw", octave=0, semitones=0, cents=0, level=1, pulse_width=50)` describes one oscillator:
`wave` saw / pulse / square / triangle / sine (`chiptune.ANALOG_WAVES`), `octave` -4..4, `semitones` -24..24
(7 = a fifth), `cents` -100..100 (fine detune: two saws 10-15 cents apart = the classic fat sound),
`level` 0..1, `pulse_width` 5..95 percent.

`song.analog(..., oscillators=[...], sync=False, ring=0, noise=0, pitch_env=0, pitch_env_decay_ms=200, pitch_env_target="all", drift=0)`
(the filter / envelope / unison arguments of section 19 still apply; `wave` and `sub` do not - add a low
oscillator instead). As an instrument field: `analog=dict(oscillators=[...], sync=, ring_level=, noise_level=,
pitch_env_amount=, pitch_env_decay_ms=, pitch_env_target=, drift=)` or just a list of oscillators;
setting it merges with the current block, `analog=None` removes it.

| field | meaning |
|---|---|
| `sync` | hard sync: oscillator 2 restarts every time oscillator 1 completes a cycle. The pitch you hear is oscillator 1's; tuning or sweeping oscillator 2 **upwards** changes the tone, not the pitch. Set oscillator 1 `level=0` to hear only the synced one |
| `ring` (`ring_level`) | level 0..1 of oscillator 1 x oscillator 2: sum and difference tones - bells, metallic sounds |
| `noise` (`noise_level`) | white noise 0..1 (breath, wind, snare-like attacks) |
| `pitch_env` (`pitch_env_amount`), `pitch_env_decay_ms` | the pitch starts this many semitones off (-48..48) and falls back to the note within the decay time: zaps, toms, brass "blips" |
| `pitch_env_target` | `"all"`, `"osc2"` (with `sync`: the classic sync sweep) or `"osc3"` |
| `drift` | 0..1: every note detunes each oscillator by a small random amount (up to about 8 cents) - sounds less static. Deterministic: the same song always renders the same |

`song.check()` reports an analog patch that cannot sound (all levels 0) or that sits on a console
without the synth features.

## 27. Drum machines (studio console)

Besides the sampled kit the studio console has two **synthesised drum machines** in the style of the classic
analog boxes: an "808" kit (round and boomy: "808 Kick", "808 Long Kick", "808 Snare", "808 Clap", "808 Rim",
"808 Hat", "808 Open Hat", "808 Tom Low" / "Mid" / "Hi", "808 Cowbell", "808 Clave", "808 Crash", "808 Shaker")
and a "909" kit (punchy and bright: "909 Kick", "909 Snare", "909 Clap", "909 Rim", "909 Hat", "909 Open Hat",
"909 Tom Low" / "Mid" / "Hi", "909 Crash", "909 Ride"). They are synthesised, not sampled, so every drum
can be tuned and shaped.

```python
from chiptune import Song
song = Song("studio", bpm=124)
song.kit.use("909")                                   # every piece now plays the 909-style machine
song.drums(kick="x...x...x...x...", clap="....x.......x...", hat="..x...x...x...x.", open_hat="......x.......x.", bars=4)
song.kit.use("808")
song.drums(kick="x.....x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", cowbell="..x..x..x.......", bars=4)
print(song.kit.describe())

boom = song.drum_machine("Boom", "kick", style="808", tune=-3, decay=0.85, snap=0.3)   # your own drum
tight = song.drum_machine("Tight Hat", base="909 Hat", decay=0.15, tone=0.8)
song.kit.map("kick", instrument=boom)
song.kit.map("hat", instrument=tight)
song.instrument("808 Snare").update(drum=dict(snap=0.8, tune=2))                       # reshape a preset
song.drums(kick="x...x...x...x...", snare="....X.......X...", hat="x.x.x.x.x.x.x.x.", bars=2)
song.kit.use("default")                               # back to the sampled kit
```

* `song.kit.use(kit)` - `"808"`, `"909"` or `"default"`. Pieces a kit lacks keep their previous mapping
  (the 909 has no shaker, cowbell or clave; the 808 has no ride). The 808 adds the pieces `cowbell` and
  `clave`. Each piece stays on the track it was on; the open hat is put on the closed hat's track.
* `song.drum_machine(name, type=None, style=None, tune=None, decay=None, tone=None, snap=None, drive=None, choke_group=None, note=None, base=None, **fields)`
  creates a drum instrument. `type`: kick, snare, clap, rim, hat, openhat, tom, cowbell, clave, crash, ride,
  shaker (`chiptune.DRUM_TYPES`); `style`: `"808"` or `"909"` (`chiptune.DRUM_STYLES`). As an instrument
  field: `drum=dict(type=, style=, tune=, decay=, tone=, snap=, drive=, choke_group=)` (merges; `drum=None` removes it).

| field | meaning |
|---|---|
| `tune` | semitones -24..24 |
| `decay` | 0..1, short .. long (the time range depends on the drum: a kick rings up to seconds, a closed hat stays short) |
| `tone` | 0..1, dark .. bright |
| `snap` | 0..1 - kick / tom: attack punch (pitch sweep); snare: amount of "snappy" noise; clap: tightness; hats / cymbals: noise mixed into the metallic tone |
| `drive` | 0..1 saturation |
| `choke_group` | 0..16: a hit cuts off ringing drums of the same group **on the same track**. The preset closed and open hats share group 1, so a closed hat chokes the open hat like on the real machines |

How the hits behave:

* Every hit is a **one-shot**: the note length does not matter, and the instrument's volume envelope
  (`attack_ms` ... `release_ms`) is not used. The instrument's `filter` does apply.
* The **note volume is the accent** (`X` / `x` / `o` in a grid).
* A note above or below the instrument's `default_note` **re-tunes** the drum by that many semitones. So
  "808 Long Kick" is also a tuned 808 bass: its `default_note` is C2 (36), write a bass line around it.

```python
from chiptune import Song
song = Song("studio", bpm=140)
song.sub.instrument = "808 Long Kick"
song.sub.seq("C2:6 C2:2 Eb2:4 G1:4 | C2:6 C2:2 Bb1:4 G1:4", volume=13)        # tuned 808 bass
song.kit.use("808")
song.drums(hat="x.x.x.xxx.x.x.x.", snare="........X.......", bars=2)
```

## 28. Your own samples (WAV files)

`song.sample(name, path, root=None, loop=None, drum=False, normalize=True, trim=True, **fields)` creates an
instrument that plays a WAV file of yours. The audio is **embedded in the project** (the instrument's
`sample` block: 16-bit mono PCM as base64), so a saved song needs no external files.

```python
import math, os, tempfile
from chiptune import Song, write_wav

# two stand-in recordings so this runs anywhere - use the paths of your own WAV files instead
folder = tempfile.mkdtemp()
tone = write_wav(os.path.join(folder, "tone-C3.wav"), [0.8 * math.sin(2 * math.pi * 130 * i / 22050) for i in range(22050)], 22050)
kick = write_wav(os.path.join(folder, "kick.wav"), [math.sin(i / 12.0) * math.exp(-i / 900.0) for i in range(6000)], 22050)

song = Song("studio")
cello = song.sample("Cello", tone, root="C3", loop=True, attack_ms=40, release_ms=300)
song.pad.instrument = cello
song.pad.seq("C3:16 G3:16")
song.sample("My Kick", kick, drum=True)                   # one-shot drum with default_note = root (C4)
song.kit.map("kick", instrument="My Kick")                # ...now song.drums(kick="x...") plays it
song.drums(kick="x...x...x...x...", bars=2)
```

- **path**: a WAV file - PCM 8 / 16 / 24 / 32-bit or 32 / 64-bit float, mono or stereo (mixed to mono).
  Relative paths are relative to the working directory (the studio workspace `Documents\ChipTune Studio`
  when run by the studio). Compressed WAV, MP3, FLAC are not read: convert to 16-bit PCM first.
- **root**: the note the recording was played at (default: the root key stored in the file, else C4).
  Other notes re-pitch the sample, so far from the root it sounds unnatural (chipmunk / slow-motion).
- **loop**: `None` = the loop points stored in the file if any, else one-shot; `True` = loop (the file's
  loop, else the whole sample - use a recording that is a whole number of cycles, or it clicks);
  `False` = one-shot; `(start, end)` = loop points in frames (`end` 0 = the end of the sample).
  A one-shot ends the note when it has played; a looped sample sustains for the note length.
- **drum=True**: sets `default_note` to the root, so the instrument is a drum (`song.kit.map(...)`).
- **normalize** scales the peak to 90 %; **trim** cuts trailing silence off a one-shot.
- Limits: about 24 s per sample (1 048 576 frames; longer files are cut), 8 388 608 frames per project.
  Rates above 44.1 kHz are resampled to 44.1 kHz. `inst.sample_notes` lists what the import changed.
- `**fields`: any instrument field (`attack_ms`, `decay_ms`, `sustain`, `release_ms`, `filter=...`,
  `glide_ms`, `vibrato_depth` ...). Defaults: `release_ms` 120 (looped) / 300 (one-shot).

Where it plays: every track of the **studio** console (through the instrument's envelope, filter, glide,
vibrato, velocity, pan; a `dx`, `drum` or `analog` block on the same instrument overrides the sample), and
the sample channels of **snes**, **amiga**, **x68000** (the ADPCM channel) and **nes** (the DPCM channel;
it plays at the DPCM rates, the root is ignored) - there with that chip's own sound (interpolation, 8-bit,
1-bit delta ...). On other consoles `song.sample` raises, and `song.check()` reports a sample that cannot
play.

The block itself is `inst.sample` (`name`, `rate`, `rootNote`, `fineTuneCents`, `loopStart` (-1 = one-shot),
`loopEnd` (0 = end), `data`). Change single fields with `inst.sample = dict(root="A2", fine_tune=-12,
loop_start=1200)`, replace the audio with `inst.sample = "other.wav"`, remove it with `inst.sample = None`.
`inst.family` is `"sample"` (or `"drums"` with a default note). Helpers: `chiptune.read_wav(path)`,
`chiptune.load_sample(path, root=None, loop=None, normalize=True, trim=True, notes=None)` (just the block),
`chiptune.write_wav(path, mono, rate=44100)` (write floats -1..1 as a WAV - handy for synthesising your
own sample in the script, see `examples/studio_my_samples.py`).

**SoundFonts (.sf2)** are imported by the studio, not by this package: the IMPORT button of the app, the
`import_soundfont` MCP tool (lists presets, imports the chosen ones) or `chiptune-cli sf2 file.sf2 --json`.
The imported instruments are then in the song a script receives, e.g. `song.instrument("SF Strings")`.

## 29. MIDI files

**Export:** `song.export("my_song.mid")` asks the studio to write the song's notes as a Standard MIDI File
(format 1) after the script ends, next to any `.wav` / `.mp3` exports. One MIDI track per channel; melodic
channels get a General MIDI program guessed from the instrument name, drum hits go to MIDI channel 10 as
General MIDI drum keys, note velocity comes from `:velN` / the note volume. A MIDI file holds notes only - the
instrument sounds, effects and automation are not in it; `bitrate_kbps`, `loops` and `tail_seconds` do not apply.

**Import** is done by the studio, not by this package: the `import_midi` MCP tool
(`{"path": "theme.mid", "console": "nes"}`), OPEN in the app, or `chiptune-cli midi in.mid out.chiptune.json
[--console id] [--steps-per-beat n] [--kit default|808|909]`. The result is an ordinary song: a script run
afterwards receives it as the current song and can go on editing it.

**Game music** (NSF, SPC, VGM / VGZ) is opened the same way: the `import_game_music` MCP tool
(`{"path": "game.nsf", "track": 2}`; `"console": "studio"` for a remix), OPEN in the app, or
`chiptune-cli gamemusic in.nsf out.chiptune.json [--console id] [--track n] [--bpm n]`. The file is played in an
emulator; the notes of every chip channel, the tempo and the loop it finds become an ordinary song.

## 30. More tracks, more voices, General MIDI percussion (studio console)

**Tracks.** A studio song starts with the console's 12 tracks and may have up to 32:

```python
from chiptune import Song
song = Song("studio")
strings = song.add_track("Strings", instrument="Strings", role="pad", polyphony=12)
strings.comp("Am F C G", volume=9)
song.remove_track("Strings")        # only added tracks can be removed
```

`song.add_track(name=None, instrument=None, role=None, polyphony=None, volume=None, pan=None)` returns the new
`Track`. The name is made unique ("Strings 2"); `role` is free text (`"lead"`, `"pad"`, `"bass"`, `"drums"`,
`"perc"` ...) - `"drums"` / `"perc"` make it a drum track for the kit; `track.is_added` tells added tracks from
the console's own. In the project JSON an added track is one more entry of `channels` with `"role"`. The classic
consoles have the fixed channels of their chip: `add_track` raises a `ValueError` there.

**Voices.** Every studio track plays 8 notes at once; `track.polyphony = n` (1..32, `None` = 8) changes that
(`"polyphony"` in the channel JSON). `song.check()` reports chords with more notes than the track has voices,
so raise the voices for big chords, long overlapping pads or dense drums:

```python
from chiptune import Song
song = Song("studio")
song.pad.polyphony = 16
song.pad.chord(["C2", "G2", "E3", "B3", "D4", "F#4", "A4", "C5", "E5", "G5"], 16)
```

**General MIDI percussion.** Instruments 142-177 ("GM ...") are synthesised hand percussion and extra cymbals,
each with its General MIDI key as default note: GM Bongo Hi / Low, GM Conga Mute / Hi / Low, GM Timbale Hi / Low,
GM Agogo Hi / Low, GM Cabasa, GM Maracas, GM Tambourine, GM Triangle Mute / Open, GM Whistle Short / Long,
GM Guiro Short / Long, GM Claves, GM Wood Block Hi / Low, GM Cuica Mute / Open, GM Vibraslap, GM Splash, GM China,
GM Crash 2, GM Ride 2, GM Ride Bell, GM Sticks, GM Jingle Bell, GM Bell Tree, GM Castanets, GM Surdo Mute / Open,
GM Pedal Hat. They belong to no kit (the default / 808 / 909 kits are unchanged) and work in `song.drums` by a
short name or by their instrument name:

```python
from chiptune import Song
song = Song("studio")
song.drums(kick="x...x...x...x...", conga="..x...x...x..x..", tambourine="x.x.x.x.x.x.x.x.",
           **{"GM Agogo Hi": "....x.......x..."})
```

Short names (`chiptune.drums.PERCUSSION`): conga, conga_low, conga_mute, bongo, bongo_low, timbale, timbale_low,
agogo, agogo_low, cabasa, maracas, tambourine, triangle, triangle_mute, whistle, whistle_long, guiro, guiro_long,
claves, woodblock, woodblock_low, cuica, cuica_mute, vibraslap, splash, china, ride_bell, sticks, jingle_bell,
bell_tree, castanets, surdo, surdo_mute, pedal_hat. New drum-machine types for `song.drum_machine(name, type)`:
`conga` (also bongos), `timbale`, `tambourine`, `triangle`, `whistle`, `guiro`, `cuica`, `vibraslap` (they ignore
`style`). Like the 808 / 909 kits these are built from simple models (tuned skins, filtered noise, inharmonic
sines), not samples.

**MIDI import** on the studio console uses all of this: it adds tracks, raises voices and maps every percussion
key, so a full General MIDI file normally imports without dropped notes (see section 29).

## 31. Public names

`from chiptune import ...`: `Song`, `Track`, `Instrument`, `Note`, `Section`, `DrumKit`, `DRUM_PIECES`,
`INSTRUMENT_FIELDS`, `FM_OPERATOR_FIELDS`, `Pattern`, `Clip`, `Ev`, `pattern`, `parse_length`,
`grid_hits`, `rng`, `note`, `note_name`, `pitch_class`, `pc_name`, `interval`, `freq`, `transpose`,
`SCALES`, `Scale`, `scale`, `Chord`, `chord`, `roman`, `Progression`, `progression`, `invert`,
`voicing`, `fit_range`, `voice_lead`, `detect_chord`, `detect_key`, `consoles`, `console`, `features`,
`ConsoleInfo`, `ChannelInfo`, `Effects`, `dx_patch`, `dx_op`, `dx_carriers`, `DX_ALGORITHMS`,
`DX_CARRIERS`, `DX_ENVELOPES`, `DX_FIELDS`, `DX_OPERATOR_FIELDS`, `FILTER_FIELDS`, `FILTER_TYPES`,
`FX_PRESETS`, `INSTRUMENT_FAMILIES`, `TRACK_AUTOMATION`, `SONG_AUTOMATION`, `AUTOMATION_CURVES`,
`DISTORTION_FIELDS`, `DISTORTION_TYPES`, `ENVELOPE_CURVES`, `analog_osc`, `ANALOG_WAVES`, `DRUM_TYPES`, `DRUM_STYLES`, `load_sample`, `read_wav`, `write_wav`,
`studio`, `theory`, `StudioError`, `api_reference`.

`chiptune.api_reference()` returns this document.
