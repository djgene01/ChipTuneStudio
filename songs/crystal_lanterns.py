"""Crystal Lanterns - a polyphonic piece for the Chip Studio console.

D major, 124 BPM. Form: intro - verse - chorus - bridge - verse - chorus - outro.
"""
from chiptune import Song

song = Song("studio", name="Crystal Lanterns", bpm=124, key="D major")

song.lead.instrument = "Square Lead"
song["Lead 2"].instrument = "Soft Lead"
song.pad.instrument = "Glass Pad"
song.keys.instrument = "FM E.Piano"
song.chords.instrument = "Chip Keys"
song.arp.instrument = "Arp Pluck"
song.bass.instrument = "Pick Bass"
song.sub.instrument = "Sub Bass"
song.mix(lead=0.78, lead_2=0.42, chords=0.45, pad=0.45, keys=0.5, arp=0.42,
         bass=0.78, sub=0.5, drums=0.9, drums_2=0.5, perc=0.4)

VERSE = "D A/C# Bm G D A/C# Bm G"
CHORUS = "G A F#m Bm G A D D"
BRIDGE = "Em7 A7 Dmaj7 Bm7 Em7 A7 Gmaj7 A7"

VERSE_TUNE = song.pattern("""
    F#5:4 A5:4 D6:6 C#6:2 | B5:4 A5:4 E5:8     | F#5:4 B5:4 D6:4 C#6:4 | B5:6 A5:2 G5:8 |
    F#5:4 A5:4 D6:6 E6:2  | C#6:4 E6:4 A5:8    | B5:4 D6:4 F#6:4 E6:4  | D6:8 R:4 A5:2 B5:2""")

CHORUS_TUNE = song.pattern("""
    D6:6 B5:2 G5:4 B5:4   | C#6:6 A5:2 E5:4 A5:4 | C#6:4 F#6:4 E6:4 C#6:4 | D6:8 B5:8 |
    D6:6 E6:2 G6:4 F#6:4  | E6:6 C#6:2 A5:4 E6:4 | F#6:8 E6:4 D6:4        | D6:16""")


@song.section("intro", bars=4)
def intro(sec):
    sec.pad.comp("D A/C# Bm G", volume=9)
    sec.arp.arp("D A/C# Bm G", pattern="updown", rate=2, octave=5, length=3, volume=8)
    sec.sub.bass("D A/C# Bm G", style="root", rhythm="x...............")
    sec.drums(hat="x.x.x.x.x.x.x.x.", bars=2, at=sec.bar(2))
    sec.kit.roll("snare", length=8, at=sec.bar(3, 2))


@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, volume=10)
    sec.keys.comp(VERSE, rhythm="x.....x.....x...", voicing="drop2", volume=9)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=5, length=3, volume=8)
    sec.bass.bass(VERSE, style="fifth", rhythm="x..x..x.x..x..x.")
    sec.sub.bass(VERSE, style="root", rhythm="x.......x.......")
    sec.lead.place(VERSE_TUNE, at=0, volume=13 if sec.index == 0 else 14)
    if sec.index == 1:
        sec["Lead 2"].place(VERSE_TUNE.diatonic("D major", -2), at=0, volume=10)
    sec.drums(kick="x.....x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.xo",
              shaker="..x...x...x...x.", bars=7)
    sec.drums(kick="x.....x.........", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")


@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=12)
    sec.chords.comp(CHORUS, rhythm="x--x--x-x--x--x-", volume=11)
    sec.arp.arp(CHORUS, pattern="up", rate=1, octave=5, octaves=2, volume=7)
    sec.bass.bass(CHORUS, style="octave")
    sec.sub.bass(CHORUS, style="root", rhythm="x...x...x...x...")
    sec.lead.place(CHORUS_TUNE, at=0, volume=15)
    sec["Lead 2"].place(CHORUS_TUNE.diatonic("D major", -2), at=0, volume=11)
    sec.drums(kick="x...x...x...x...", snare="....X.......X...", hat="x.xox.xox.xox.xo",
              open_hat="..x...x...x...x.", shaker="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x...x...x...x...", snare="....X...x.x.XXXX", hat="x.x.x.x.........")


@song.section("bridge", bars=8)
def bridge(sec):
    sec.pad.comp(BRIDGE, volume=11)
    for bar, chord in enumerate(BRIDGE.split()):
        sec.keys.strum(chord, length=16, at=sec.bar(bar), delay=1, volume=10)
    sec.arp.arp(BRIDGE, pattern=[0, 2, 1, 3], rate=2, octave=5, length=4, volume=8)
    sec.bass.bass(BRIDGE, style="walking")
    sec["Lead 2"].seq("""A5:16 | G5:16 | F#5:16 | F#5:16 |
                         B5:16 | C#6:16 | B5:16 | C#6:8 E6:8""", volume=11)
    sec.drums(kick="x.........x.....", rim="....x.......x...", ride="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x.........x.....", snare="........x.x.xxXX", ride="x.x.x.x.........")


@song.section("outro", bars=4)
def outro(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp("G A D D", volume=11)
    sec.keys.comp("G A D D", rhythm="x...............", voicing="drop2", volume=9)
    sec.arp.arp("G A D", pattern="down", rate=2, octave=5, length=4, volume=7)
    sec.sub.bass("G A D D", style="root")
    sec.lead.seq("D6:6 B5:2 G5:8 | E6:6 C#6:2 A5:8 | D6:32", volume=13)
    sec.lead.fade(13, 4, sec.bar(2), sec.bar(4))
    sec.pad.fade(11, 3, sec.bar(2), sec.bar(4))
    sec.drums(kick="x...............", hat="x.x.x.x.x.x.x.x.")


song.arrange("intro verse chorus bridge verse chorus outro")
song.loop = False

print(song.summary())
print(song.harmony())
problems = song.check()
print("check:", problems or "clean")

song.load()
song.export("Crystal Lanterns.wav", tail_seconds=3)
song.export("Crystal Lanterns.mp3", bitrate_kbps=192, tail_seconds=3)
song.save_project("Crystal Lanterns.chiptune.json")
