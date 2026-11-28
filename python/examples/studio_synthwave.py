"""Neon Tide - a synthwave track for the "studio" console that uses its synth features.

Shows: DX7-style FM instruments (the "DX E.Piano" preset and a bell built with song.dx / dx_op), a
filtered analog bass made with song.analog() and ducked by the kick (sidechain), a Juno-style pad whose
filter opens with a cutoff sweep into the chorus, a supersaw lead, note velocity (brightness accents),
reverb + ping-pong delay + chorus sends, track EQ, a master compressor and the look-ahead limiter.

Key: A minor.  104 bpm, 44 bars.
"""
from chiptune import Song, dx_op

song = Song("studio", name="Neon Tide", bpm=104, key="A minor", loop=False)

# ---- sounds -----------------------------------------------------------------------------------------
# a glassy FM bell: two carrier/modulator pairs (algorithm 5: operators 1, 3, 5 are heard; 2>1, 4>3, 6>5)
bell = song.dx("Tide Bell", algorithm=5, feedback=3, operators=[
    dx_op(ratio=1, level=96, env="bell", velocity=2),
    dx_op(ratio=3.5, level=66, env="pluck", velocity=5),            # inharmonic partial = the "bell" colour
    dx_op(ratio=2, level=84, env="bell", detune=3, velocity=2),
    dx_op(ratio=7, level=52, env="perc", velocity=6),               # bright click at the start of each note
])
# a round analog bass: 24 dB low-pass that snaps open on every note, square sub-oscillator underneath
bass = song.analog("Tide Bass", wave="saw", cutoff=150, resonance=0.3, env=42, filter_decay_ms=220, filter_sustain=0.15,
                   key_track=0.4, velocity=12, sub=0.5, decay_ms=300, sustain=0.8, release_ms=60)

song.keys.instrument = "DX E.Piano"
song.arp.instrument = bell
song.bass.instrument = bass
song.pad.instrument = "Juno Pad"
song.lead.instrument = "Supersaw Lead"
song["Lead 2"].instrument = "DX Glass Pad"
song.fx.instrument = "Noise Sweep FX"                    # song.fx is the FX *track*; the effects are song.effects

# the kick gets its own track so that only the kick (not the snare) pumps the bass and the pad
song.sub.name = "Kick"
song.sub.instrument = "Kick"
song.kit.map("kick", track="Kick")

# ---- mix: levels, effects, sends, sidechain ------------------------------------------------------------
song.mix(lead=1.0, lead_2=0.85, pad=0.6, keys=0.9, arp=0.85, bass=1.05, kick=2.2, fx=0.7, drums=1.6, drums_2=1.2, perc=0.8)
song.lead.pan, song["Lead 2"].pan, song.keys.pan, song.arp.pan, song.pad.pan = 0.05, 0.25, -0.2, 0.3, 0.15

song.effects.reverb(size=0.75, decay=2.8, pre_delay_ms=20, low_cut_hz=180, level=0.5)
song.effects.delay("1/8.", feedback=0.42, ping_pong=True, low_cut_hz=250, high_cut_hz=5000, level=0.5)
song.effects.chorus(rate_hz=0.5, depth_ms=3, level=0.6)
song.effects.compressor(threshold_db=-18, ratio=2.5, attack_ms=20, release_ms=200, makeup_db=8)
song.effects.limiter(ceiling_db=-0.5)                    # loud and clean: the limiter replaces the soft clipper

song.lead.send(reverb=0.25, delay=0.35)
song["Lead 2"].send(reverb=0.4, chorus=0.3)
song.keys.send(reverb=0.3, chorus=0.35)
song.arp.send(reverb=0.25, delay=0.45)
song.pad.send(reverb=0.35, chorus=0.6)
song.fx.send(reverb=0.4)
song["Drums"].send(reverb=0.12)

song.pad.duck("Kick", depth=0.55, release_ms=170)        # sidechain pump
song.bass.duck("Kick", depth=0.5, release_ms=130)
song.keys.duck("Kick", depth=0.2, release_ms=150)
song.pad.eq(low_cut_hz=140)                              # leave the low end to bass and kick
song.arp.eq(low_cut_hz=250, high_shelf_db=2)

VERSE = "Am F C G"                      # i VI III VII
CHORUS = "F G Am Em F G Am Am"          # VI VII i v | VI VII i i
BRIDGE = "Dm Am F G"

KICK4 = "x...x...x...x..."
VERSE_LEAD = """
    R:8 E5:4 A5:4 | G5:6 F5:2 E5:4 C5:4 | R:8 E5:4 G5:4 | D5:6 E5:2 D5:4 B4:4 |
    R:8 E5:4 A5:4 | C6:6 A5:2 G5:4 F5:4 | E5:4 G5:4 C6:6 B5:2 | B5:8 R:4 D5:2 E5:2 |
"""
CHORUS_LEAD = """
    A5:6 C6:2 F5:4 A5:4 | B5:6 D6:2 G5:4 B5:4 | C6:4 E6:4 A5:6 G5:2 | G5:8 E5:4 B4:4 |
    A5:6 C6:2 F5:4 C6:4 | D6:6 B5:2 G5:4 D6:4 | E6:8 C6:4 A5:4 | A5:12 R:4 |
"""


def keys_comp(sec, prog, repeat=1, volume=11):
    """E-piano stabs: the key velocity (brightness of the DX patch) accents every beat and is humanized."""
    comp = song.comp_pattern(prog, rhythm="x--x--x-x--x--x-", volume=volume, track=sec.keys)
    comp = comp.with_velocity(84).accent(4, boost=0, velocity=112).humanize(0, velocity=10, seed=3)
    sec.keys.place(comp, at=0, repeat=repeat)


@song.section("intro", bars=4)
def intro(sec):
    sec.pad.comp(VERSE, volume=10)
    sec.pad.sweep("cutoff", -30, -8, curve="smooth")                 # the pad starts dark and slowly opens
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=5, length=4, volume=10, velocity=70)
    sec.arp.fade_in("2bar")                                          # volume automation
    sec.drums(hat="..x...x...x...x.", at=sec.bar(2), bars=2, volume=9)
    sec.fx.note("C6", length="1bar", at=sec.bar(3), volume=9)        # noise riser into the verse
    sec.kit.roll("snare", length=4, at=sec.bar(3, 3), from_volume=5, to_volume=13)


@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=10)
    sec.pad.sweep("cutoff", -8, -8)                                  # hold the filter half open
    keys_comp(sec, VERSE, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x-x-x-x-x-x-x-xx", gate=0.8, repeat=2, volume=13)
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=5, length=4, volume=9, velocity=80, repeat=2)
    if sec.index == 1:                                               # the second verse gets the melody
        sec["Lead 2"].seq(VERSE_LEAD, volume=12)
    sec.drums(kick=KICK4, snare="....x.......x...", hat="x.x.x.x.x.x.x.xo", bars=7)
    sec.drums(kick=KICK4, snare="....x.......x.xx", hat="x.x.x.x.x.x.....", tom_hi="............x...",
              tom_low="..............x.")


@song.section("build", bars=4)
def build(sec):
    sec.pad.comp(BRIDGE, volume=11)
    sec.pad.sweep("cutoff", -8, 18, curve="smooth")                  # filter sweep into the chorus ...
    sec.pad.sweep("resonance", 0.25, 0.55, then=0.25)                # ... with rising resonance
    keys_comp(sec, BRIDGE, volume=10)
    sec.bass.bass(BRIDGE, style="octave", volume=13)
    sec.arp.arp(BRIDGE, pattern="up", rate=1, octave=5, octaves=2, length=2, volume=9, velocity=96)
    sec.drums(kick=KICK4, clap="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=3)
    sec.drums(kick="x...x...x.x.x.x.")
    sec.kit.roll("snare", length="1bar", at=sec.bar(3), from_volume=4, to_volume=14)
    sec.fx.note("C6", length="2bar", at=sec.bar(2), volume=10)
    song.sweep("fx.delay.feedback", 0.42, 0.7, at=sec.bar(3), length="1bar", then=0.42)    # delay swells, then resets


@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=11)
    sec.pad.sweep("cutoff", 18, 6, length="2bar")                    # settles from the sweep, stays bright
    keys_comp(sec, CHORUS)
    sec.bass.bass(CHORUS, style="octave", volume=13)
    sec.arp.arp(CHORUS, pattern="updown", rate=1, octave=5, octaves=2, length=2, volume=9, velocity=100)
    lead = song.pattern(CHORUS_LEAD)
    sec.lead.place(lead, at=0, volume=13)
    sec["Lead 2"].place(lead.diatonic("A minor", -2), at=0, volume=10)          # a third below, in key
    sec.drums(kick=KICK4, snare="....X.......X...", clap="....x.......x...", hat="x.xox.xox.xox.xo",
              open_hat="..x...x...x...x.", shaker="xoxoxoxoxoxoxoxo", bars=7)
    sec.drums(kick=KICK4, snare="....X.......X.xx", clap="....x.......x...", hat="x.xox.xox.xo....",
              shaker="xoxoxoxoxoxoxoxo")


@song.section("outro", bars=4)
def outro(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(VERSE, volume=10)
    sec.pad.sweep("cutoff", 6, -30, curve="smooth")                  # the filter closes again
    keys_comp(sec, VERSE, volume=10)
    sec.bass.bass(VERSE, style="root", volume=12)
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=5, length=4, volume=9, velocity=64)
    sec["Lead 2"].seq("E5:8 C5:8 | A4:8 C5:8 | G4:8 E4:8 | D4:16", volume=10)
    sec.drums(kick="x.......x.......", hat="..x...x...x...x.", bars=4, volume=10)


song.arrange("intro verse build chorus verse chorus outro")
song.fade_out("2bar")                                    # master volume fades over the last two bars

print(song.summary())
song.load()                             # open it in the studio (no-op when run with plain python)
