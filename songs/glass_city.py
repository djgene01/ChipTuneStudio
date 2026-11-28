"""Glass City - synth demo for the Chip Studio console.

E minor, 110 BPM. Uses the DX-style FM presets, filtered analog sounds, sidechain ducking,
reverb / ping-pong delay / chorus sends, a filter sweep and the look-ahead limiter.
Form: intro - verse - chorus - breakdown - verse - chorus - outro.
"""
from chiptune import Song

song = Song("studio", name="Glass City", bpm=110, key="E minor", loop=False)

song.keys.instrument = "DX E.Piano"
song.chords.instrument = "DX Brass"
song.arp.instrument = "DX Marimba"
song.pad.instrument = "Juno Pad"
song.bass.instrument = "Analog Bass"
song.lead.instrument = "Supersaw Lead"
song["Lead 2"].instrument = "DX Flute"
song.fx.instrument = "DX Tubular Bell"
song.sub.name = "Kick"
song.kit.map("kick", track="Kick")

song.mix(lead=1.3, lead_2=1.5, chords=1.3, pad=0.65, keys=1.0, arp=1.6, bass=1.15,
         kick=2.4, drums=1.9, drums_2=2.0, perc=0.9, fx=1.6)
song.effects.preset("synthwave")
song.lead.send(reverb=0.25, delay=0.35)
song["Lead 2"].send(reverb=0.4, delay=0.25)
song.keys.send(reverb=0.3, chorus=0.35)
song.chords.send(reverb=0.3)
song.arp.send(reverb=0.25, delay=0.45)
song.fx.send(reverb=0.6, delay=0.3)
song.pad.send(reverb=0.35, chorus=0.6)
song.pad.duck("Kick", depth=0.55, release_ms=170).eq(low_cut_hz=140)
song.bass.duck("Kick", depth=0.5, release_ms=130)

VERSE = "Em C G D"
CHORUS = "C D Em G C D Bm Em"
BREAK = "Am7 Bm7 Cmaj7 D"

CHORUS_TUNE = song.pattern("""
    E5:6 G5:2 C5:4 E5:4  | F#5:6 A5:2 D5:4 F#5:4 | G5:4 B5:4 E5:6 D5:2 | D5:8 B4:4 G4:4 |
    E5:6 G5:2 C6:4 B5:4  | A5:6 F#5:2 D5:4 A5:4  | B5:8 F#5:4 D5:4     | E5:12 R:4""")


@song.section("intro", bars=4)
def intro(sec):
    sec.keys.comp(VERSE, voicing="drop2", volume=11, velocity=70)
    sec.pad.comp(VERSE, volume=9)
    sec.pad.sweep("cutoff", -30, -12, curve="smooth")
    sec.fx.seq("B5:16 | G5:16 | D6:16 | A5:16", volume=10, velocity=80)
    sec.drums(hat="x.x.x.x.x.x.x.x.", bars=2, at=sec.bar(2))
    sec.kit.roll("snare", length=8, at=sec.bar(3, 2))


@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=10)
    sec.pad.sweep("cutoff", -24, 6, curve="smooth")              # opens towards the chorus
    sec.keys.comp(VERSE, rhythm="x--x--x-x--x--x-", repeat=2, volume=11, velocity=88)
    sec.arp.arp(VERSE, pattern=[0, 2, 1, 2], rate=2, octave=5, length=3, volume=9, velocity=78, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x-x-x-x-x-x-x-xx", gate=0.8, repeat=2, volume=13)
    if sec.index == 1:
        sec["Lead 2"].seq("B4:8 G4:8 | E5:8 C5:8 | D5:8 B4:8 | A4:12 R:4", repeat=2, volume=11)
    sec.drums(kick="x...x...x...x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.xo", bars=7)
    sec.drums(kick="x...x...x...x...", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")


@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=11)
    sec.pad.sweep("cutoff", 12, 6, length="2bar")
    sec.keys.comp(CHORUS, rhythm="x--x--x-x--x--x-", volume=11, velocity=104)
    sec.chords.comp(CHORUS, rhythm="x.......x..x....", volume=10, velocity=100)
    sec.arp.arp(CHORUS, pattern="updown", rate=1, octave=5, octaves=2, length=2, volume=9, velocity=100)
    sec.bass.bass(CHORUS, style="octave", volume=13)
    sec.lead.place(CHORUS_TUNE, at=0, volume=13)
    sec.drums(kick="x...x...x...x...", snare="....X.......X...", clap="....x.......x...",
              hat="x.xox.xox.xox.xo", bars=7)
    sec.drums(kick="x...x...x...x...", snare="....X...x.x.XXXX", hat="x.x.x.x.........")


@song.section("breakdown", bars=4)
def breakdown(sec):
    sec.pad.comp(BREAK, volume=10)
    sec.pad.sweep("cutoff", -18, 10, curve="smooth")
    for bar, chord in enumerate(BREAK.split()):
        sec.keys.strum(chord, length=16, at=sec.bar(bar), delay=1, volume=11, velocity=84)
    sec.fx.seq("E6:8 C6:8 | F#6:8 D6:8 | G6:8 E6:8 | A6:16", volume=10, velocity=96)
    sec.bass.bass(BREAK, style="root", rhythm="x...............", volume=12)
    sec.drums(kick="x.......x.......", rim="....x.......x...", bars=3)
    sec.kit.roll("snare", length=16, at=sec.bar(3))


@song.section("outro", bars=4)
def outro(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp("C D Em Em", volume=10)
    sec.keys.comp("C D Em Em", voicing="drop2", volume=11, velocity=76)
    sec.fx.seq("G5:16 | A5:16 | B5:32", volume=10, velocity=80)
    sec.bass.bass("C D Em Em", style="root", rhythm="x...............", volume=12)
    sec.drums(kick="x...............", hat="x.x.x.x.x.x.x.x.", bars=2)


song.arrange("intro verse chorus breakdown verse chorus outro")
song.fade_out("2bar")

print(song.summary())
print("check:", song.check() or "clean")

song.analyze()                                   # load + ask the studio for the mix analysis
song.export("Glass City.wav", tail_seconds=3)
song.export("Glass City.mp3", bitrate_kbps=192, tail_seconds=3)
song.save_project("Glass City.chiptune.json")
