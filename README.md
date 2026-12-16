<p align="center">
  <img src="art/icon-256.png" width="128" alt="ChipTune Studio icon">
</p>

<h1 align="center">ChipTune Studio</h1>

<p align="center">
  <b>Compose retro game music for 15 classic sound chips, plus a full polyphonic synth, by hand or with an AI.</b><br>
  NES · Game Boy · Master System FM · C64 SID · Genesis FM · SNES · Amiga · AdLib/OPL3 · X68000 · and more
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/djgene01/ChipTuneStudio"></a>
  <img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-green.svg">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4.svg">
  <img alt="Windows" src="https://img.shields.io/badge/platform-Windows-0078D6.svg">
  <img alt="MCP server" src="https://img.shields.io/badge/MCP-server-orange.svg">
  <img alt="Python scripting" src="https://img.shields.io/badge/scripting-Python%203.13-3776AB.svg">
</p>

<p align="center">
  <img src="docs/screenshot-loop.png" alt="ChipTune Studio — starter loop in the Retro blue editor" width="900"><br>
  <sub><b>Retro blue</b> — two bars of editable drums and a melody grid ready to play</sub>
</p>

<details>
<summary>Earlier interface screenshots: Studio DAW and NES Retro</summary>
<p align="center">
  <img src="docs/screenshot-daw.png" alt="Earlier Studio DAW interface" width="900">
  <img src="docs/screenshot.png" alt="ChipTune Studio — classic 16-bit NES Retro mode" width="900">
</p>
</details>

ChipTune Studio is a Windows desktop studio for composing **chiptune and polyphonic music**, built to be driven by Claude.
It emulates the sound chips of 15 retro consoles and computers, adds a free-form polyphonic "studio" console with a
real synthesizer, and hosts an **MCP server**. Claude can write songs note by note, or write a whole song as a
**Python script**, then play it, measure the mix and export it as **WAV or MP3**.

## 🆕 What's new in 1.14.0

- **Start with a beat.** A two-bar drum pattern plays under an empty Melody track. Edit the drums or choose **Remove beat** and undo it if you change your mind.
- **Write in the piano roll.** The starter shows scale notes first. Choose **All notes** for every pitch. Preview notes while the beat keeps playing.
- **More room for music.** Retro blue and dark studio share a compact toolbar. Open **Sounds**, **Tools** or **Advanced** when you need them.
- **Export just the loop.** Choose a bar count or drag the ruler, then use **Export Loop** for WAV or MP3. The rest of your song stays intact. The arrow beside Export opens full-song and MIDI export.

### Previously in 1.13.0

- **Two-way Music Macro Language (MML)**: read, compose and export chiptunes and polyphonic studio tracks in compact
  MML — built for AI agents and classic tracker composers alike.
  - **MCP tools:** `import_mml` (load a full multi-track song in one call), `write_mml` (write or revise a single channel),
    and `export_mml` (inspect the current song or one channel as clean MML).
  - **Full dialect:** `#title` / `#console` / `#bpm` / `#echo` headers, multi-track `A..Z` / `chN:` / `MML@`, loops
    `[ ... | ... ]n`, ties `&`, dotted lengths, gate `q1..8`, named instruments `@"DX E.Piano"`, `@vol` / `@pan`, and
    polyphonic chords `(a > c e g <)4`.
  - **Everywhere:** **OPEN** `.mml` files in the desktop app, `chiptune-cli mml` (import & `--export`), and Python
    `Song.from_mml` / `song.to_mml` / `track.mml`.

Earlier in 1.12.0: **Studio DAW mode** (live switchable with classic NES Retro, saved across launches), live LCD transport
counter and **Scale Lock (`LOCK`)**. Earlier in 1.11.0: **Sega Master System FM (`smsfm`)** — Yamaha YM2413 (OPLL) +
SN76489 PSG and [▶ Graveyard Gauntlet](docs/samples/smsfm.mp3?raw=true). Earlier in 1.10.0: [Game music import](#game-music-import-nsf-spc-vgm) (NSF, SPC, VGM/VGZ).

## 🎧 Listen

Every clip below was rendered by the engine itself. These are the built-in example songs, made with
`chiptune-cli example <id>` and `chiptune-cli render`. Click a title to play it.

### Consoles

| Console | Chip | Sample |
|---------|------|--------|
| NES / Famicom | Ricoh 2A03 | [▶ Pixel Crusade](docs/samples/nes.mp3?raw=true) |
| Famicom + Konami VRC6 | 2A03 + VRC6 | [▶ Moonlit Ramparts](docs/samples/vrc6.mp3?raw=true) |
| Game Boy | DMG APU | [▶ Pocket Meadow](docs/samples/gb.mp3?raw=true) |
| Sega Master System / Game Gear | SN76489 | [▶ Sky Harbor](docs/samples/sms.mp3?raw=true) |
| Sega Master System FM | YM2413 (OPLL) + SN76489 | [▶ Graveyard Gauntlet](docs/samples/smsfm.mp3?raw=true) |
| Atari 2600 | TIA | [▶ Cavern Hop](docs/samples/atari2600.mp3?raw=true) |
| ZX Spectrum 128 / MSX / CPC / Atari ST | AY-3-8910 | [▶ Spectrum Sprint](docs/samples/ay.mp3?raw=true) |
| Commodore 64 | SID 6581 | [▶ Datasette Dreams](docs/samples/c64.mp3?raw=true) |
| PC Engine / TurboGrafx-16 | HuC6280 | [▶ Turbo Shoreline](docs/samples/pce.mp3?raw=true) |
| Sega Genesis / Mega Drive | YM2612 + PSG | [▶ Chrome Highway](docs/samples/genesis.mp3?raw=true) |
| Super Nintendo | SPC700 + echo | [▶ Mistwood Overworld](docs/samples/snes.mp3?raw=true) |
| Commodore Amiga | Paula | [▶ Paula's Groove](docs/samples/amiga.mp3?raw=true) |
| AdLib / Sound Blaster | YM3812 (OPL2) | [▶ Turbo Button](docs/samples/adlib.mp3?raw=true) |
| Sound Blaster 16 | YMF262 (OPL3) | [▶ Sixteen Bit Sunrise](docs/samples/opl3.mp3?raw=true) |
| Sharp X68000 / arcade | YM2151 (OPM) | [▶ Neon Arcade Run](docs/samples/x68000.mp3?raw=true) |
| **Chip Studio** (polyphonic) | 12+ stereo tracks | [▶ Neon Arcade Skyline](docs/samples/studio.mp3?raw=true) |

### Synth engine (studio console)

| Engine | What you hear | Sample |
|--------|---------------|--------|
| Full synth showcase | DX FM, filters, sidechain, automation, reverb/delay, limiter | [▶ Midnight Operator](docs/samples/studio-synth.mp3?raw=true) |
| Ladder filter + distortion | Moog-style ladder, tube / sinefold / bit-crusher, curved envelopes | [▶ Ladder Lights](docs/samples/ladder-lights.mp3?raw=true) |
| Chip voices | square, PWM, chip keys, arpeggio, pulse bass, laser | [▶ Chip voices](docs/samples/synth-chip.mp3?raw=true) |
| DX7-style 6-operator FM | e-piano, bell, marimba, bass, brass, koto | [▶ DX FM](docs/samples/synth-dx-fm.mp3?raw=true) |
| Analog subtractive | acid bass, supersaw, Juno pad, hoover, sync lead, reese | [▶ Analog](docs/samples/synth-analog.mp3?raw=true) |
| 808 drum machine | kick, snare, clap, hats, tom, cowbell, crash | [▶ 808 kit](docs/samples/drums-808.mp3?raw=true) |
| 909 drum machine | kick, snare, clap, hats, tom, crash, ride | [▶ 909 kit](docs/samples/drums-909.mp3?raw=true) |

## ✨ Highlights

- **15 emulated sound chips**, each with its real channel limits and character, plus a 32-track polyphonic studio.
- **A real synth**: multi-mode and ladder filters, unison/supersaw, hard sync, ring mod, DX7 FM (with `.syx` import and
  export), distortion, 808/909 drum machines, SoundFont (`.sf2`) and WAV sample import.
- **Mixing tools**: reverb, delay, chorus, compressor, look-ahead limiter, sends, sidechain ducking, EQ and automation.
- **AI-native**: a built-in **MCP server** lets Claude compose, listen through a mix analyzer (LUFS, spectrum,
  per-track levels) and export.
- **Python scripting**: write a whole song in a few lines with the bundled `chiptune` package.
- **Game music import** 🎮: open **NSF** (NES), **SPC** (SNES) and **VGM/VGZ** (Genesis, Master System, arcade)
  files and see every note, the speed and the tempo, ready for covers and remixes.
- **Music Macro Language (MML)**: compose, import and export songs in compact chiptune MML (`import_mml`, `write_mml`, `export_mml` MCP tools, `chiptune-cli mml`, `Song.from_mml` / `song.to_mml`, and **OPEN** `.mml` files) — ideal for AI agents and classic chiptune trackers.
- **MIDI import/export**, plus a headless **CLI** for rendering and analysis.

## 🚀 Quick start

1. Download the MSI from the [latest release](../../releases/latest) and install it, or build from source (see [Building](#building)).
2. Press **Play**, then click the grid to add a melody. For a finished example, choose a console in **Advanced** and select **File → Load example**.
3. To compose with Claude, connect the MCP server (see [Connecting Claude](#connecting-claude-mcp)) and ask:
   *"Write a 16-bar Game Boy town theme and export it as MP3."*

```python
from chiptune import Song

song = Song("studio", name="Hello", bpm=120, key="A minor")
song.pad.comp("Am F C G")
song.bass.bass("Am F C G", style="octave")
song.lead.seq("E5:4 G5:4 A5:8 | G5:4 E5:4 C5:8 | E5:4 G5:4 C6:8 | B5:4 G5:4 D5:8")
song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=4)
song.load()
```

## Architecture

- **Engine** (`src/ChipTuneStudio.Core`, .NET 10, no dependencies): chip voices, a synth voice (filters, unison,
  DX-style 6-operator FM), effects, automation, steps-based song model, offline renderer with mix analysis.
- **App** (`src/ChipTuneStudio.App`, WPF): 16-bit-JRPG styled window with a piano roll, a Python script editor,
  an instrument editor and the MCP server (HTTP + stdio).
- **CLI** (`src/ChipTuneStudio.Cli`, `chiptune-cli`): `consoles`, `render`, `example`, `info`, `analyze` (mix
  analysis JSON), `dx7` (list / convert / export DX7 SysEx), `sf2` (list / convert SoundFont presets), `midi` (import / export Standard MIDI Files), `mml` (import / export Music Macro Language), `gamemusic` (open NSF / SPC / VGM / VGZ files), `probe` (measure single instruments) and `selftest`
  for use without the GUI.
- **Python** (`python/`): an embeddable CPython 3.13 runtime and the pure-stdlib `chiptune` composing package,
  both shipped inside the app.

## Consoles

| id | console | channels |
|----|---------|----------|
| `nes`, `vrc6` | NES / Famicom (2A03), + Konami VRC6 | 5 / 8 mono |
| `gb` | Game Boy | 4 mono |
| `sms`, `smsfm` | Master System (SN76489), + FM Sound Unit (YM2413 OPLL) | 4 / 13 mono |
| `atari2600` | Atari 2600 (TIA) | 2 mono |
| `ay` | ZX Spectrum 128 / MSX (AY-3-8910) | 3 mono |
| `c64` | Commodore 64 (SID) | 3 mono |
| `pce` | PC Engine (HuC6280) | 6 mono |
| `genesis` | Mega Drive (YM2612 + PSG) | 10 mono |
| `snes` | Super Nintendo (SPC700, echo) | 8 mono |
| `amiga` | Amiga (Paula) | 4 mono |
| `adlib` | AdLib / Sound Blaster (YM3812, OPL2) | 9 mono, 2-operator FM |
| `opl3` | Sound Blaster 16 (YMF262, OPL3) | 12 mono: 6 four-operator + 6 two-operator FM, stereo |
| `x68000` | Sharp X68000 / arcade boards (YM2151, OPM) | 8 mono four-operator FM + 1 ADPCM drum channel, stereo |
| `studio` | **Chip Studio (polyphonic)** | **12 stereo tracks, 8 notes each (up to 32 tracks, 32 notes)** |

The four Yamaha FM machines (`smsfm`, `adlib`, `opl3`, `x68000`) share the Genesis `fm` patch model. The OPL consoles add per-operator `wave`
(`smsfm` 0..1 sine / half-sine, `adlib` 0..3, `opl3` 0..7), `tremolo` and `vibrato`, 2-operator patches (algorithm 0 = FM, 1 = additive) and, on the
opl3 `4-Op` channels, 4-operator patches with the chip's four connections; `fm.noise` turns the last operator into
noise for snares and cymbals (on the x68000 only channel FM 8 has the noise generator, as on the real chip). The
x68000 ADPCM channel plays one drum sample at a time at five fixed speeds and has no volume register. Like the
other chips these are emulations in the style of the hardware, not cycle-exact ones: envelopes are set in
milliseconds, there is no key scaling, and `fm.noise` stands in for the OPL rhythm mode.

The classic consoles keep their hardware limits: every channel plays **one note at a time**, with the chip's own
waveforms and note ranges. That is what makes them sound authentic.

### The `studio` console (polyphonic)

`studio` is not a real machine. It has 12 stereo tracks (Lead, Lead 2, Chords, Pad, Keys, Arp, Bass, Sub, FX,
Drums, Drums 2, Perc), each able to hold **8 simultaneous notes**, and one hybrid voice that picks its generator
from the instrument: chip pulse (duty / PWM), triangle, saw, sine, noise, custom wavetables, 4-operator FM and
built-in samples. Any instrument works on any track. It comes with 141 instruments: 59 classic ones (leads, pads, keys, arps,
basses, FX and a full drum kit - every drum has its own pitch so a whole kit fits on one track), 24 DX-style FM
presets, 33 analog-style presets and two synthesised drum-machine kits (next section), and an echo.
Use it for chords, pads and full arrangements. When more than 8 notes sound on a track the oldest voice is stolen.

### Synth engine, effects and mixing

The studio console is also a synthesizer, and every console can use the mixer features. All of it is optional:
a project that uses none of it renders exactly as before.

**Instruments (studio console only** - the classic chips ignore these fields and say so in a warning):

- **Filter** per voice: `lowpass` (12 dB), `lowpass24`, `ladder` (Moog-style, drive inside the resonance loop),
  `highpass`, `bandpass`, `notch`; cutoff, resonance, its own ADSR envelope (`envAmount` in semitones), key tracking,
  LFO, drive and velocity-to-cutoff.
- **Distortion** per voice (`distortion`): nine waveshaper curves (soft, hard, cubic, diode, asym, tube, fold,
  sinefold, shape), a bit crusher (`crushBits`), a sample-rate reducer (`downsample`) and a wet / dry mix.
- **Exponential envelopes** (`envelopeCurve: "exponential"`, works on every console): fast-rising attack and natural
  exponential decay / release instead of the straight ramps of a chip sound driver.
- **Unison** (up to 7 detuned oscillators with stereo spread), the `supersaw` wave, a square **sub oscillator**
  (`subLevel`) and **glide** (`glideMs`).
- **DX-style FM** (`dx`): six sine operators, the 32 DX7 algorithms, feedback, DX7-style rate / level envelopes,
  keyboard level scaling, velocity sensitivity, LFO and pitch envelope. **Import your own patches**: a DX7 SysEx
  file (`.syx`, 32-voice bulk dump or single voice) loads through IMPORT in the app, `import_dx7_sysex` over
  MCP or `chiptune-cli dx7`; a song's DX instruments export back to a `.syx` bank. No patch data from Yamaha is
  included - the 24 "DX ..." presets were written for this project.
  *Honest note:* this is an emulation **in the style of** the DX7, not a sample-exact one. Algorithms, ratios and
  envelope shapes follow the original voice data closely enough that classic patches are recognisable, but
  levels, envelope timing and the output stage are approximations, so an imported patch will not sound identical
  to the hardware (or to a cycle-exact emulator).
- **Multi-oscillator analog patches** (`analog`): up to three oscillators (saw / pulse / triangle / sine), each with
  its own octave, semitone and cent tuning, level and pulse width; **hard sync** (oscillator 2 slaved to oscillator 1,
  band-limited), **ring modulation**, white **noise**, a **pitch envelope** (all oscillators, or only osc 2 for sync
  sweeps) and oscillator **drift**. The patch runs through the instrument's filter, ADSR, unison, glide, vibrato and
  PWM. Presets: Mono Bass, Pedal Bass, Sync Sweep Lead, Sync Bass, Prophet Brass, Fifth Lead, PWM Strings, Ring Bell,
  Octave Keys, Drift Pad, Wind, Organ Stack, Zap Tom.
- **Drum machines** (`drum`): synthesised kits in the style of the classic analog machines - style `808` (round sine
  kick with a long boom, two-mode snare, six-square metallic hats and cymbal, cowbell, clave, maracas-like shaker)
  and style `909` (punchier pitch-swept kick, brighter noisier snare and hats, ride). Every drum has `tune`, `decay`,
  `tone`, `snap` and `drive`; the closed hat **chokes** the open hat (`chokeGroup`); a note above or below the
  drum's `defaultNote` re-tunes it, so `808 Long Kick` also plays tuned bass lines. Default notes follow the General
  MIDI drum map.
  *Honest note:* these are built from how those circuits work (decaying sine drums, filtered noise, detuned
  squares through band-pass filters) - emulations in the style of the machines, not samples or circuit-exact
  models. The 909's cymbals were samples in the original; here they are synthesised too.
- **Your own samples** (`sample`): a WAV file (PCM 8/16/24/32-bit or float, mono or stereo) becomes an instrument;
  the audio is embedded in the project file (16-bit mono, at most about 24 s per sample), so songs stay portable.
  Root note, fine tune and loop points are editable; loop points and root key stored in the WAV (`smpl` chunk) are
  used. A sample plays on every studio track through the envelope, filter and glide, and also on the sample
  channels of the SNES, Amiga, X68000 (ADPCM) and NES (DPCM) consoles with that chip's character.
  **SoundFonts** (`.sf2`): pick presets to import; a melodic preset becomes one instrument (the key zone around
  middle C, with its loop, tuning and volume envelope), a percussion preset (bank 128) one drum per key.
  *Honest note:* this is not a full SoundFont player - one sample per instrument (no key maps or velocity layers),
  the left channel of stereo pairs, no SoundFont filters / LFOs / modulators, no compressed `.sf3`.
  Import with the **IMPORT** button, `import_sample` / `import_soundfont` over MCP, `song.sample(...)` in Python
  or `chiptune-cli sf2`.
- **Notes** carry an optional `velocity` (0..127: brightness through the filter / DX velocity sensitivity, not
  loudness - that stays `volume` 0..15) and a per-note `pan`.
- 177 instruments ship with the console: the 59 classic ones, 24 DX presets (ids 60-83), 20 analog presets
  (ids 84-103: basses, pads, supersaw / hoover / sync leads, plucks ...), 13 multi-oscillator presets (ids 104-116),
  the drum machines (ids 117-130 `808 ...`, 131-141 `909 ...`) and the General MIDI percussion set (ids 142-177
  `GM ...`: congas, bongos, timbales, agogo, cabasa, maracas, tambourine, triangle, guiro, cuica, whistles, wood
  blocks, vibraslap, splash, china, ride bell ... - synthesised from simple models like the drum machines, not
  samples; each has its General MIDI key as default note).
- **More tracks and voices:** a studio song starts with 12 tracks and can have up to 32 (**+ TRACK** under the
  channel list, `add_channel` / `remove_channel` over MCP, `song.add_track(...)` in Python); added tracks can be
  renamed and removed. Every track plays 8 notes at once by default; click the **×8** badge of a channel (or use
  `set_channel` `polyphony`, or `track.polyphony = 16` in Python) for 1..32. The classic consoles keep the
  channels and voices of their chip.

**Mixer (every console; not authentic on the classic chips):**

- **Effects** (`song.fx` in the project file): send reverb, tempo-synced ping-pong delay and chorus, plus a master
  compressor and a look-ahead **limiter** that replaces the output soft clipper. Channels reach the send effects
  through `reverbSend` / `delaySend` / `chorusSend`.
- **Sidechain ducking** (`channel.duck`): a channel dips whenever another one (the kick) plays - even a silent
  "ghost" trigger works. **Channel EQ**: low cut, high cut and two shelves.
- **Automation lanes** per channel (`volume`, `pan`, `cutoff`, `resonance`, `pitchBend`, the three sends) and per
  song (`master.volume`, `fx.reverb.level`, `fx.delay.level`, `fx.delay.feedback`, `fx.chorus.level`) with
  linear, step or smooth curves. `cutoff`, `resonance` and `pitchBend` need the studio console.
- **Mix analysis**: the engine measures a render - integrated loudness (LUFS), peak, crest factor, clipped
  samples, limiter / compressor activity, an 8-band spectrum and the level of every track - and the studio turns
  that into plain-language hints ("Master is too hot ... enable the limiter", "Track 'Arp' is 24 dB below the
  loudest track"). Claude cannot hear, so this is how it mixes; every export result carries the short version.

**Editing by hand (piano roll):** tools **DRAW** (click adds a note, dragging right sets its length), **SELECT** (box) and **ERASE** (keys B / V / E). In every tool: drag a note to move it with the whole selection, drag its right edge to resize, Ctrl+drag copies, Shift+click adds to the selection, Shift+drag selects a box, double-click deletes, right-click opens a menu (cut / copy / paste here / duplicate / volume / instrument).
Keys: arrows move the selection (Shift+Up/Down an octave, Shift+Left/Right the length, Ctrl+Left/Right a bar), Ctrl+C / X / V / D, Del, `[` `]` note volume, Ctrl+A. **UNDO / REDO** (Ctrl+Z / Ctrl+Y, 100 steps) cover every change to the song - hand edits, gauges, settings, imports and also what Claude did over MCP or a script run loaded.
The ruler above the notes sets the play start (click) and a loop range (drag; right-click clears); **Space** plays / stops, Shift+Space plays from the start, L loops the selection. The **VOL** lane under the roll sets note volumes by dragging. View: Ctrl+wheel or `-` `+` zoom, **FIT**, **GHOST** (other channels' notes), **HEAR** (audition while editing), **KEY** (scale highlight, visual only). The line under the roll says what the mouse will do; **F1** or **?** lists every shortcut. On a one-note-at-a-time channel a new or moved note cuts what it overlaps.

**Drum grid:** the **DRUMS** tab (key D; a ★ marks channels made for drums) is a step sequencer over the selected channel: one row per drum sound, one cell per step. Click toggles a hit, dragging paints, right-click clears, Shift+click cycles ghost / normal / accent. Clicking a row name plays the drum; the box in front of it mutes the row while playing. On the studio console **KIT** switches between the classic drums and the 808 / 909 machines (existing hits move to the same drums of the other kit); **+ ROW** adds any other sound; **DUP BAR** (Ctrl+B) copies the bar at the marker into the next one. The hits are ordinary notes - they show in the piano roll, in `get_notes` and in every export. On the classic consoles the rows are the chip's own drum sounds, and because those channels play one note at a time a new hit replaces what was on that step (small dots mark taken steps).

**Channels and mixer:** each channel in the list has **S** (solo) and **M** (mute) buttons (keys S / M for the selected channel, PgUp / PgDn select); double-click a channel name to rename it. Solo is a listening aid: it changes what PLAY renders, is not saved and is ignored by exports. **MIXER** (F4) shows every channel as a row with volume, pan, mute, solo, reverb / delay / chorus sends and a level meter, plus the master loudness; **MEASURE** renders the song again for fresh levels.

**Instruments:** type in the search box to filter by name or family, **USED** shows only what the song uses. Below the list the selected instrument has a name box and gauges for what one actually reaches for - wave, the ADSR envelope (drawn as a curve), vibrato, and on the studio console filter, unison, sub oscillator and glide; FM and DX patches show algorithm, feedback and operator levels. **NEW**, **COPY** and **DELETE** manage the list (deleting an instrument that is in use asks first and puts the channels back on their standard sound); **JSON** opens every parameter as text. ♪ TEST, a double-click in the list or the piano keys of the roll play the selected instrument.

**Arranging:** **BARS ▾** works on the loop range (drag on the ruler) or on the bar at the marker, on all channels at once: copy / paste (Ctrl+Shift+C / V), duplicate (Ctrl+Shift+D), insert empty bars (Ctrl+Shift+I), delete (Ctrl+Shift+Del), double the song, trim it to the last note, copy the selected channel's range to another channel and transpose (Ctrl+Up / Down = an octave). An empty song shows a short how-to-start guide.

**Window:** drag the edges between the panels to resize them; F2 / F3 (or the ◀ ▶ buttons) hide the channel list and the instrument panel to give the notes the room. The layout works from about 1280x720.

**In the window:** **FX** opens the effects panel (on/off boxes and gauges for reverb, delay, chorus, compressor,
limiter; changes apply at the next PLAY). Channel rows get **REV / DLY / CHO** send gauges once the song has
effects, and **DUCK / AUTO n / EQ** badges; the automation lanes of the selected channel are drawn in a strip
under the piano roll (read-only - lanes are written by Claude or a script). **MIX** analyses the song and shows
loudness, peak, clipping, track levels, spectrum and hints. The instrument list has a family filter
(**ALL / CHIP / DX / ANALOG / DRUMS / SAMPLE**) and **IMPORT** (a WAV sample, SoundFont presets or DX7 voices); the JSON editor edits the nested `filter` / `unison` /
`dx` / `analog` / `drum` blocks. A drum-machine instrument shows **TUNE / DECAY / TONE / SNAP / DRIVE** gauges above
the JSON, a multi-oscillator patch **DRIFT / NOISE / RING / P.ENV** (press ♪ TEST to hear the change). With the studio console selected, **SYNTH DEMO** loads "Midnight Operator", a showcase that uses
all of the above (`load_example studio-synth`).

## Connecting Claude (MCP)

Start ChipTune Studio; the status bar shows the endpoint (`http://localhost:5880/mcp`) and the Python indicator.

The HTTP endpoint only accepts requests that carry the studio's **access token** (`Authorization: Bearer <token>`).
The token is created the first time the app starts, stays the same afterwards and is stored in
`%LOCALAPPDATA%\ChipTuneStudio\mcp-token`, a file only your Windows account can read.

**Claude Code** - press **COPY CLAUDE CODE CMD** in the app; it copies the complete command with your token:

```
claude mcp add --transport http chiptune-studio http://localhost:5880/mcp --header "Authorization: Bearer <token>"
```

(The repo's `.mcp.json` declares the server for sessions started in this folder. It starts the Debug build with
`--mcp-stdio`, which needs no token in the file: build the solution once first.)

**Claude Desktop** - merge into `claude_desktop_config.json` (the **COPY DESKTOP CONFIG** button copies this with
the right path, and with `"--port", "N"` added when the studio runs on a non-default port):

```json
{
  "mcpServers": {
    "chiptune-studio": {
      "command": "C:\\Program Files\\ChipTune Studio\\ChipTuneStudio.exe",
      "args": ["--mcp-stdio"]
    }
  }
}
```

With `--mcp-stdio` the app speaks MCP on stdin/stdout; if a studio window is already open on the same port, the
second process becomes a windowless bridge to it (it reads the token file itself, and first makes the window
prove that it is a ChipTune Studio of the same Windows user - it never forwards anything to another program that
happens to use the port). `--port N` changes the HTTP port; a stdio process must be given the same `--port` to
find the window.

## MCP tools

| tool | arguments | what it does |
|------|-----------|--------------|
| `list_consoles` | - | console templates, with the polyphony of their channels |
| `get_console_info` | `console?` | chip, channels (kind, range, polyphony), composing tips |
| `new_song` | `console`, `name?`, `bpm?`, `stepsPerBeat?`, `lengthSteps?`, `demo?` | new empty song |
| `get_song` | - | tempo, length, channels, instruments, `hasScript` |
| `set_song_properties` | `name?`, `bpm?`, `stepsPerBeat?`, `lengthSteps?`, `loop?`, `echo?` | song settings |
| `set_channel` | `channel`, `instrument?`, `volume?`, `pan?`, `muted?` | channel settings |
| `get_notes` | `channel`, `fromStep?`, `toStep?` | read notes |
| `write_sequence` | `channel`, `sequence`, `startStep?`, `repeat?`, `volume?`, `instrument?`, `transpose?`, `clearRange?` | compact notation: `E5:4 G5:2 R:2`; chords `[C4 E4 G4]:8` on polyphonic channels |
| `add_notes` | `channel`, `notes[] {step, note, length?, volume?, instrument?}` | explicit notes (chords are kept on polyphonic channels) |
| `clear_notes` | `channel?`, `fromStep?`, `toStep?` | delete notes |
| `transpose_notes` | `channel`, `semitones`, `fromStep?`, `toStep?` | shift pitch |
| `copy_notes` | `fromChannel`, `fromStep`, `toStep`, `destStep`, `toChannel?`, `repeat?`, `transpose?`, `volume?` | copy / loop a range |
| `list_instruments` | - | instruments with all parameters |
| `upsert_instrument` | `instrument {id?, name, ...}` | create or edit an instrument |
| `play` / `stop` | `fromStep?`, `loop?` / - | playback in the studio |
| `save_project` / `load_project` | `path?` / `path` | `.chiptune.json` project files |
| `load_example` | `console?` | the built-in example track of a console |
| `export_audio` | `path`, `format?` (`wav`\|`mp3`\|`mid`), `bitrateKbps?`, `loops?`, `tailSeconds?` | render to WAV or MP3 (a `.mid` path writes a MIDI file, like `export_midi`) |
| `export_wav`, `export_mp3` | `path`, `bitrateKbps?`, `loops?`, `tailSeconds?` | aliases of `export_audio` |
| `run_python` | `code?`, `path?`, `timeoutSeconds?` (60, max 600; covers the script, not the exports rendered after it), `load?`, `args?` | run a song script with the bundled Python |
| `get_python_api` | `topic?` | the `chiptune` package reference (API.md), whole or one section |
| `get_script` | - | the Python script stored with the current song |
| `show_view` | `view` (`script`\|`piano_roll`) | switch the centre panel |
| `python_status` | - | interpreter, library and workspace folders, MP3 availability |

Synth engine and mixing tools:

| tool | arguments | what it does |
|------|-----------|--------------|
| `get_effects` | - | the song effects with every parameter, which channels send to them, limiter mode, warnings |
| `set_effects` | `reverb?`, `delay?`, `chorus?`, `compressor?`, `limiter?` (each: settings object to merge, `true`/`false` = on/off, `null` = remove), `preset?` (`none`, `master`, `room`, `hall`, `echo`, `space`, `club`) | merge-patch the song effects |
| `set_channel` | (also) `reverbSend?`, `delaySend?`, `chorusSend?` (0..1), `duck?` `{source, depth, attackMs, releaseMs}` or `null`, `eq?` `{lowCutHz, highCutHz, lowShelfDb, highShelfDb, lowShelfHz, highShelfHz}` or `null` | sends, sidechain ducking (source by channel name or index), EQ; `volume` above 1 boosts (max 8) |
| `get_automation` | `channel?` | automation lanes of a channel, or of the song and all channels |
| `set_automation` | `channel?` (omit = song lane), `param`, `points[] {step, value}`, `curve?` (`linear`, `step`, `smooth`), `clear?` | write (replace) one lane; empty `points` or `clear` removes it |
| `upsert_instrument` | (also) `filter`, `unison`, `subLevel`, `glideMs`, `dx`, `wave: "supersaw"` | nested objects merge field by field (`{"id":90,"filter":{"cutoffHz":900}}` keeps the rest); `null` removes; single DX operators via `"operators":{"2":{...}}` |
| `list_instruments` | `brief?`, `family?` (`chip`, `dx`, `analog`, `drums`, `sample`), `id?` | every entry has a `family`; `brief` for the long studio list |
| `add_notes` / `write_sequence` | (also) per note `velocity?` (0..127), `pan?` (-1..1) / tokens `:velN`, `:panX`, defaults `velocity?`, `pan?` | `C4:2:v12:vel90:pan-0.3` - `:vN` stays the 0..15 volume |
| `analyze_mix` | `tailSeconds?`, `fromStep?`, `toStep?` | render and measure: `{summary, hints, analysis}` (LUFS, peak, clipping, limiter state, 8-band spectrum, per-track levels, plain-language hints) |
| `import_sample` | `path` (`.wav`), `name?`, `rootNote?`, `loop?` (bool or `{start,end}`), `drum?`, `id?`, `for?`, `normalize?`, `trim?` | embed a WAV file as an instrument (or replace the sample of instrument `id`) |
| `import_game_music` | `path` (`.nsf`, `.spc`, `.vgm`, `.vgz`), `console?` (default: the file's chip), `track?`, `seconds?`, `bpm?`, `keepLoops?`, `stepsPerBeat?`, `kit?`, `name?` | play a game music file in an emulator and open its notes, tempo and loop as a new song; reports the notes of every chip channel, the bpm, the NSF speed and the loop length |
| `import_midi` | `path` (`.mid`), `console?` (default `studio`), `stepsPerBeat?`, `kit?` (`default`, `808`, `909`), `tracks?`, `channels?`, `name?` | open a Standard MIDI File as a new song for a console; returns a report of what went where and what was left out |
| `export_midi` | `path` (`.mid`) | write the song's notes as a Standard MIDI File (format 1) |
| `import_soundfont` | `path` (`.sf2`), `presets?` (names or `"bank:program"`), `listOnly?`, `key?`, `prefix?`, `for?` | list / import SoundFont presets as instruments with embedded samples |
| `import_dx7_sysex` | `path` (`.syx`), `voices?` (names or 1-based numbers), `prefix?`, `listOnly?` | add DX7 voices from a SysEx file as instruments; returns ids, names, parser warnings |
| `export_dx7_sysex` | `path` (`.syx`), `instruments?` | write the song's DX instruments as a DX7 32-voice bank |
| `load_example` | `console?` = a console id or `studio-synth` | `studio-synth` is the synth showcase |
| `show_view` | `view` (`script`, `piano_roll`, `fx`, `mix`, `none`) | also opens the FX / MIX panel |

`export_audio` / `export_wav` / `export_mp3` results include `analysis` (peak dB, LUFS, clipped samples, limiter
mode, `limiterOverdriven`, warnings). `run_python` returns the same for the song it loaded - and the full analysis
(spectrum, per-track levels, hints) when the script called `song.analyze()`, i.e. set `"analyze": true` in its
result. `get_song` shows `fx`, sends, ducking, EQ and the automated params; `list_consoles` / `get_console_info`
show `synthFeatures`.

A complete Python-free session - a filtered, side-chained pad over a kick, with reverb, a filter sweep and a mix check:

```
new_song          {"console":"studio","name":"Pump","bpm":124,"lengthSteps":64}
write_sequence    {"channel":"Drums","sequence":"C2:1:i43 R:3","repeat":16}          # four-on-the-floor (43 = Kick)
upsert_instrument {"instrument":{"name":"Sweep Pad 2","for":"synth","wave":"saw","attackMs":200,"releaseMs":500,
                   "unison":{"voices":5,"detuneCents":16},"filter":{"type":"lowpass24","cutoffHz":700,"resonance":0.35}}}
set_channel       {"channel":"Pad","instrument":"Sweep Pad 2","volume":0.7,"reverbSend":0.4,
                   "duck":{"source":"Drums","depth":0.6},"eq":{"lowCutHz":150}}
write_sequence    {"channel":"Pad","sequence":"[A3 C4 E4]:16:vel70 [F3 A3 C4]:16 [C4 E4 G4]:16 [G3 B3 D4]:16:vel110"}
set_effects       {"preset":"hall","compressor":{"thresholdDb":-16,"ratio":3}}
set_automation    {"channel":"Pad","param":"cutoff","curve":"smooth","points":[{"step":0,"value":-24},{"step":48,"value":18}]}
set_automation    {"param":"master.volume","points":[{"step":56,"value":1},{"step":64,"value":0}]}
analyze_mix       {}                                                                    # read the hints, adjust, repeat
export_audio      {"path":"pump.mp3"}
```

Time is measured in steps (default 4 per beat, 16 per 4/4 bar). Notes are names like `C4`, `F#3`, `Bb5`
(`C4` = middle C) or MIDI numbers. Relative file paths resolve against the **workspace folder**,
`Documents\ChipTune Studio`.

## Composing in Python

For a whole song, code is the better instrument: loops, functions, chord progressions, sections. The studio ships
its own Python 3.13 (nothing to install, standard library only) and the `chiptune` package.

```python
from chiptune import Song

song = Song("studio", name="First Light", bpm=120)
lead, chords, bass = song.track("Lead"), song.track("Chords"), song.track("Bass")

for bar, (root, chord) in enumerate([("A2", "A3 C4 E4"), ("F2", "F3 A3 C4"), ("C3", "C4 E4 G4"), ("G2", "G3 B3 D4")]):
    at = bar * 16                                        # 16 steps = one 4/4 bar
    chords.chord(chord.split(), 16, at=at, volume=10)    # four bars of held triads
    for beat in range(4):
        bass.note(root, 3, at=at + beat * 4)

song.drums(kick="x...x...x...x...", snare="....x.......x...", hat="..x...x...x...x.", bars=4)
lead.seq("E5:4 C5:2 E5:2 A5:6 G5:2 | F5:4 A5:4 C6:6 A5:2 | G5:4 E5:4 C5:4 E5:4 | D5:6 B4:2 G4:8", at=0)

song.load()                     # open it in the studio
song.export("first-light.mp3")  # Documents\ChipTune Studio\first-light.mp3
```

- **From Claude:** `get_python_api` (read the reference) -> `run_python {code}` -> read `stdout` / `stderr`
  (a traceback with `script.py` line numbers when it fails) -> fix and re-run -> `play`, `export_audio`.
- **In the app:** the **SCRIPT** tab is a code editor with RUN (F5), CANCEL, TEMPLATE (a starter script for the
  selected console), OPEN .PY / SAVE .PY and an output console. Scripts Claude runs show up there too; the editor
  is locked while a script runs, and when a run loads no song (it failed, or only exported) the editor goes back
  to the song's own script.
- The script is stored in the project file (`"script"`), so a saved song remembers how it was made. A song a
  script has just loaded counts as unsaved until it is saved (the script can do that itself with `song.save_project(...)`).
- **Synth features in Python** (studio console; `API.md` sections 19-28): `song.analog(...)` and `song.dx(...)`
  (with `chiptune.dx_op(...)`) build filtered / DX instruments; `song.analog(..., oscillators=[...])` builds
  multi-oscillator patches, `song.kit.use("909")` switches `song.drums(...)` to a drum machine and
  `song.drum_machine(...)` makes a custom drum; `song.effects.preset("synthwave")` or
  `song.effects.reverb(...)` / `.delay` / `.chorus` / `.compressor` / `.limiter` set the effects (note: on the
  studio console `song.fx` is the FX *track* - the effects are `song.effects`); `track.send(reverb=0.3)`,
  `track.duck("drums")`, `track.eq(...)`, `track.automate` / `sweep` / `fade_in` / `fade_out`; `:velN` / `:panX`
  in sequences. `song.analyze()` loads the song and asks the studio for the mix analysis (the `"analyze": true`
  key of `result.json`): the `run_python` result then carries the full `analysis`.
  `python/examples/studio_synthwave.py` is a complete example.
- The full package reference is `python/chiptune/API.md`; example scripts are in `python/examples`.

How it works: the studio writes the script, the console catalog (`catalog.json`) and the open song
(`input_song.json`) into a session folder, runs `python\runtime\python.exe -X utf8 -u python\chiptune_runner.py
script.py` with `CHIPTUNE_SESSION_DIR` / `CHIPTUNE_WORKSPACE` set, and reads back `result.json` (song to load,
files to save, audio to export, whether to play, whether to analyse the mix). Songs coming back are validated. A song that breaks the project format - unknown console, a channel
count that does not match the console, instrument ids that do not exist - is rejected with an error and the studio
keeps its current song; overlapping notes on mono channels and out-of-range values are repaired and reported as
warnings; every synth field (filters, DX patches, effects, sends, ducking, EQ, automation, velocity) is kept and
clamped to its range, and features the song's console ignores are listed as warnings. A save or export that fails (for example a path that does not end in `.wav` / `.mp3` /
`.chiptune.json`) makes the run report `ok: false`.
Rendering and encoding happen in the app after the script exits: `timeoutSeconds` covers the script only, the
result reports the rest as `applySeconds`. CANCEL (or closing the window) skips the files that have not been
started yet, and one run can export at most 120 minutes of audio in total.

## Export

- **WAV**: 44.1 kHz, 16-bit stereo.
- **MP3**: encoded with the MP3 encoder built into Windows (Media Foundation, through NAudio), 32-320 kbps,
  default 192. On Windows "N" editions the Media Feature Pack is required; without it the app says so and WAV
  still works.
- `loops` (1-100) repeats the song back to back; `tailSeconds` (0-60) lets the last notes and the echo ring out.
  One file can be at most 60 minutes long; values outside these limits are refused, not shortened.
- In the app: the **EXPORT** button (WAV, MP3 or MIDI in the save dialog).

## MIDI

- **Export** (`export_midi`, EXPORT button, `song.export("x.mid")` in Python, `chiptune-cli midi --export`): a
  format 1 Standard MIDI File, 480 ticks per quarter note, with a tempo track and one track per channel. Melodic
  channels get their own MIDI channel, a General MIDI program guessed from the instrument name, volume (CC 7)
  and pan (CC 10); drum hits go to MIDI channel 10 as General MIDI drum keys; velocity comes from the note's
  velocity, else its volume. A MIDI file carries notes, not sound: the chip and synth instruments, effects,
  automation and the loop flag are not in it.
- **Import** (`import_midi`, OPEN button, `chiptune-cli midi`): format 0 and 1 files become a new song for the
  console you choose (the app uses the console selected in the CONSOLE box). The first tempo sets the bpm; notes
  are quantised to steps (4 per beat, or 6 / 8 / 12 / 16 / 24 when the file has triplets or finer notes). MIDI
  channel 10 becomes the console's drums (on the studio console with the default, 808 or 909 kit) - all its
  tracks together, so files that put every drum on its own track are fine; every other part goes to one channel,
  busiest first, with an instrument picked from its General MIDI program. On the **studio console** a full General
  MIDI arrangement normally comes in complete: it adds tracks for the parts beyond its 12 channels (up to 32),
  raises a track's voices where chords or busy drums need more than 8 (up to 32), and has a sound for every
  General MIDI percussion key (27..87; keys outside that range are played an octave away and reported).
  *Honest note:* the classic consoles have a fixed number of channels, so parts that do not fit are left out; monophonic
  chips keep only the top line of a chord part; notes outside a channel's range move by octaves; tempo changes
  after the first, controllers (volume, pan, pitch bend) and mid-song program changes are not followed. The
  import report lists all of this.
- **MIDI keyboard** (app): **MIDI IN** lists the MIDI input devices; once one is chosen its keys play the
  selected channel's instrument. **REC** switches step record on: each key - or chord, on a polyphonic
  channel - is written at the gold cursor with the NOTE LEN length and the key's velocity, and when all keys
  are released the cursor moves on. Click the roll or use the arrow keys / Home to move the cursor; Backspace
  steps back and clears that step. (This is step entry, not real-time recording against the playing song.)

## Game music import (NSF, SPC, VGM)

Open the music of a game you own and see exactly what each sound chip channel plays: the notes, the speed and
the tempo. It's a starting point for covers, remixes and learning how the classics were written.

| Format | Systems | What is read |
|--------|---------|--------------|
| `.nsf` | NES / Famicom | 2A03 pulse 1 + 2, triangle, noise, DPCM, and the Konami **VRC6** expansion; multi-song files (pick the song) |
| `.spc` | Super Nintendo | all 8 S-DSP voices; each sample's pitch is measured from the sample itself |
| `.vgm` / `.vgz` | Mega Drive / Genesis, Master System, Game Gear, arcade / X68000, NES | YM2612 (FM + DAC drums), SN76489 (PSG), YM2151 (OPM), NES APU |

**How it works.** These files hold a program or a register log, not notes. ChipTune Studio plays the file in an
emulator: a 6502 CPU for NSF, an SPC700 CPU for SPC, or the logged register writes for VGM. It then follows
every chip channel frame by frame:
- **Notes:** a note starts on a key-on, when the pitch moves by more than half a semitone (so vibrato stays one
  note), or when the volume attacks again. It ends when the channel falls silent.
- **Tempo:** a beat grid is fitted to all the note starts, which gives the **bpm**. For NSF it also gives the
  tracker **speed** (frames per row).
- **Loops:** when the music starts repeating itself, one pass is kept and the song is set to loop.
- **Drums:** noise, DPCM, DAC and unpitched SNES samples become drum hits (kick, snare, hats, ...).

**Where the notes go.** By default the song opens on the matching console (`nes`, `vrc6`, `snes`, `genesis`, `sms`
or `x68000`), with each chip channel on the channel of the same name. Choose **Chip Studio** instead to give every
channel its own polyphonic synth track for a remix.

Ways to use it:
- **App:** press **OPEN** and choose the file. A dialog asks for the song number and the console.
- **Claude:** *"Import C:\Music\stage1.vgz on the studio console and tell me the tempo"* (the
  `import_game_music` tool).
- **CLI:** `chiptune-cli gamemusic game.nsf out.chiptune.json --track 3`

*Honest notes:*
- Arpeggio effects come out as fast runs of short notes, and pitch slides as chromatic steps.
- A song that changes tempo mid-way gets one tempo. The report shows how well the notes fit the grid, and you
  can force a bpm.
- Drum sounds are guessed, so swap them by ear.
- These expansion chips are not converted: FDS, VRC7, MMC5, Namco 163 and Sunsoft 5B.
- VGM chips other than the ones listed are reported and skipped.
- Use files of games you own, and respect the composers' rights when you publish a cover.

## Building

Requirements: Windows 10/11 x64, .NET 10 SDK. The WiX toolset is restored by the installer project itself.

```powershell
# once per checkout: download the embeddable CPython 3.13 into python\runtime (hash-checked, from python.org)
powershell -ExecutionPolicy Bypass -File tools\fetch-python.ps1

dotnet build ChipTuneStudio.slnx
src\ChipTuneStudio.App\bin\Debug\net10.0-windows\ChipTuneStudio.exe
```

The app build copies `python\` (runtime, `chiptune` package, examples, runner) next to the exe, and runs
`fetch-python.ps1` by itself when the runtime is missing. Building the installer project directly (instead of
through `installer\build.ps1`) fails unless `installer\publish` holds a complete, current publish.

The Python package's unittest suite is in `python\tests`.

### Installer (MSI)

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

This fetches the Python runtime, publishes a self-contained x64 build to `installer\publish` and packages
everything (including `python\`) into `installer\bin\...\ChipTuneStudio-1.14.0-x64.msi`. The MSI installs per
machine to `Program Files\ChipTune Studio` with a Start menu shortcut; it needs neither .NET nor Python on the
target PC.

## Security

- The MCP server only answers **local** clients: its sockets are bound to 127.0.0.1 and ::1 only (the port is
  not open on any network interface), and it rejects any `Host` header other than `localhost` / `127.0.0.1` / `[::1]`
  (DNS rebinding), rejects requests with a non-loopback `Origin` (web pages), requires
  `Content-Type: application/json` on POST and refuses CORS preflights.
- Every call must present the **access token** (`Authorization: Bearer ...`, compared in constant time; `401`
  otherwise) and must be a `POST /mcp`. The token lives in `%LOCALAPPDATA%\ChipTuneStudio\mcp-token`, so other
  Windows users, services and sandboxed processes on the same PC - which can all reach the loopback port - cannot
  call the tools. Programs running under **your** account can read the file: they are trusted, as before. Delete
  the file and restart the app to get a new token (then register the MCP server again).
- **`run_python` runs arbitrary Python code with your user rights** (files, network, everything you can do).
  That is its purpose, so only connect MCP clients you trust, and read a script before running one you did not
  write. Scripts are killed (with their child processes) on timeout, on CANCEL and when they finish.
- Tools that write files only write `.wav`, `.mp3` and `.chiptune.json`.

## Contributing

Contributions are welcome! Good first ideas:

- a new console or sound chip,
- new instrument presets or example songs,
- bug reports with a `.chiptune.json` project that shows the problem.

Before opening a pull request, run `chiptune-cli selftest` and the Python tests (see [Building](#building)).
If you like the project, a ⭐ on GitHub helps other people find it.

## License

[MIT](LICENSE) © 2026 Eugene Bosman
