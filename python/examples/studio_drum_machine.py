"""Voltage Avenue - an electro / house groove for the "studio" console built on its drum machines.

Shows: the synthesised 909-style kit (song.kit.use("909")) with an 808 cowbell and a custom drum made
with song.drum_machine(), the "808 Long Kick" played as a tuned 808 bass, multi-oscillator analog
patches (the "Sync Sweep Lead" and "PWM Strings" presets and a three-oscillator stab built with
song.analog(oscillators=[...])), sidechain ducking from the kick, sends and the look-ahead limiter.

Key: C minor.  124 bpm, 44 bars.
"""
from chiptune import Song, analog_osc

song = Song("studio", name="Voltage Avenue", bpm=124, key="C minor", loop=False)

# ---- sounds -----------------------------------------------------------------------------------------
# a three-oscillator stab: two detuned saws and a pulse an octave below, through a snappy 24 dB filter
stab = song.analog("Avenue Stab", oscillators=[analog_osc("saw", cents=-9), analog_osc("saw", cents=9),
                                                analog_osc("pulse", octave=-1, level=0.6, pulse_width=35)],
                   cutoff=420, resonance=0.25, env=40, filter_decay_ms=260, filter_sustain=0.2, key_track=0.5,
                   velocity=14, drift=0.4, decay_ms=500, sustain=0.5, release_ms=160)
# a tighter, brighter closed hat than the preset
hat = song.drum_machine("Avenue Hat", base="909 Hat", decay=0.25, tone=0.75)

song.chords.instrument = stab
song.pad.instrument = "PWM Strings"
song.lead.instrument = "Sync Sweep Lead"
song.bass.instrument = "Mono Bass"
song.arp.instrument = "Octave Keys"
song.sub.instrument = "808 Long Kick"                 # a note away from its default_note (C2) re-tunes it: an 808 bass

# the drum machine: 909 kit, the kick on its own track so that only the kick pumps pad and bass
song.kit.use("909")
song.fx.name = "Kick"
song.kit.map("kick", track="Kick")
song.kit.map("hat", instrument=hat)
song.kit.map("cowbell", instrument="808 Cowbell")

# ---- mix --------------------------------------------------------------------------------------------
song.mix(lead=0.9, chords=0.9, pad=0.55, arp=0.8, bass=1.0, sub=1.3, kick=2.2, drums=1.6, drums_2=1.3, perc=0.9)
song.effects.preset("plate", "ping_pong", "master")       # reverb, tempo delay, compressor + limiter
song.effects.chorus(rate_hz=0.5, depth_ms=3, level=0.6)
song.lead.send(reverb=0.25, delay=0.35)
song.chords.send(reverb=0.3, delay=0.2)
song.arp.send(reverb=0.2, delay=0.4)
song.pad.send(reverb=0.35, chorus=0.5)
song.pad.duck("Kick", depth=0.6, release_ms=160).eq(low_cut_hz=160)
song.bass.duck("Kick", depth=0.5, release_ms=120)
song.sub.duck("Kick", depth=0.6, release_ms=110)

VERSE = "Cm Ab Eb Bb"
LIFT = "Fm Gm Ab Bb"
KICK4 = "x...x...x...x..."
SUB_LINE = "C2:6 C2:2 R:4 Eb2:4 | Ab1:6 Ab1:2 R:4 Ab1:4 | Eb2:6 Eb2:2 R:4 G1:4 | Bb1:6 Bb1:2 R:4 D2:4"
HOOK = "G5:6 Eb5:2 C5:4 Eb5:4 | Ab5:6 Eb5:2 C5:4 Eb5:4 | G5:4 Bb5:4 G5:4 Eb5:4 | F5:8 D5:4 F5:4"


@song.section("intro", bars=4)
def intro(sec):
    sec.pad.comp(VERSE, volume=9)
    sec.pad.sweep("cutoff", -24, 0, curve="smooth")
    sec.drums(kick=KICK4, hat="..x...x...x...x.", bars=3)
    sec.drums(kick=KICK4, hat="..x...x...x...x.", snare="........x.x.xxXX")


@song.section("groove", bars=8)
def groove(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(VERSE, repeat=2, volume=9)
    sec.chords.comp(VERSE, rhythm="..x..x....x..x..", repeat=2, volume=10, velocity=96)
    sec.bass.bass(VERSE, style="octave", rhythm="..x...x...x...x.", repeat=2, volume=12)
    sec.sub.seq(SUB_LINE, repeat=2, volume=12)
    sec.arp.arp(VERSE, pattern="updown", rate=1, octave=5, length=1, repeat=2, volume=8, velocity=84)
    sec.drums(kick=KICK4, clap="....x.......x...", hat="x.x.x.x.x.x.x.x.", open_hat="..x...x...x...x.",
              cowbell="......x......x..", bars=7)
    sec.drums(kick=KICK4, clap="....x.......x...", hat="x.x.x.x.x.x.....", snare="..........x.xxXX",
              tom_hi="........x.......", tom_low="............x...")


@song.section("lift", bars=4)
def lift(sec):
    sec.pad.comp(LIFT, volume=10)
    sec.pad.sweep("cutoff", 0, 18, curve="smooth")
    sec.chords.comp(LIFT, rhythm="x..x..x.x..x..x.", volume=10, velocity=104)
    sec.bass.bass(LIFT, style="root", rhythm="x.x.x.x.x.x.x.x.", volume=12)
    sec.drums(kick="x.......x.......", clap="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=3)
    sec.kit.roll("snare", length=16, at=sec.bar(3))


@song.section("hook", bars=8)
def hook(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(VERSE, repeat=2, volume=10)
    sec.pad.sweep("cutoff", 18, 8, length="2bar")
    sec.chords.comp(VERSE, rhythm="..x..x....x..x..", repeat=2, volume=10, velocity=110)
    sec.bass.bass(VERSE, style="octave", rhythm="..x...x...x...x.", repeat=2, volume=12)
    sec.sub.seq(SUB_LINE, repeat=2, volume=12)
    sec.arp.arp(VERSE, pattern="updown", rate=1, octave=5, octaves=2, length=1, repeat=2, volume=8, velocity=96)
    sec.lead.seq(HOOK, repeat=2, volume=12)
    sec.drums(kick=KICK4, clap="....X.......X...", hat="x.x.x.x.x.x.x.x.", open_hat="..x...x...x...x.",
              ride="x...x...x...x...", cowbell="......x......x..", bars=7)
    sec.drums(kick=KICK4, clap="....X.......X...", hat="x.x.x.x.x.x.....", snare="........x.x.xxXX",
              tom_hi="........x.......", tom_mid="..........x.....", tom_low="............x...")


@song.section("outro", bars=4)
def outro(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(VERSE, volume=9)
    sec.pad.sweep("cutoff", 8, -30, curve="smooth")
    sec.sub.seq(SUB_LINE, volume=11)
    sec.drums(kick=KICK4, hat="..x...x...x...x.", bars=4, volume=11)


song.arrange("intro groove lift hook groove hook outro")
song.fade_out("2bar")

print(song.summary())
song.load()                             # open it in the studio (no-op when run with plain python)
