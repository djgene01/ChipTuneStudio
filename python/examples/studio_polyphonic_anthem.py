"""Starlight Anthem - a polyphonic "studio" console song.

Shows: sections + arrange(), voice-led chord comping, pads, arpeggios, bass styles, a hand-written
lead with a diatonic harmony line, drum grids with fills, track mixing and the studio bridge.

Key: E minor (verse) lifting into G major (chorus).  124 bpm, 44 bars.
"""
from chiptune import Song

song = Song("studio", name="Starlight Anthem", bpm=124, key="E minor")

# ---- sound choices and mix (track volume 0..1; note volumes are 0..15) ------------------------------
song.lead.instrument = "Square Lead"
song["Lead 2"].instrument = "Soft Lead"
song.chords.instrument = "Chip Keys"
song.pad.instrument = "Strings"
song.keys.instrument = "FM E.Piano"
song.arp.instrument = "Arp Pluck"
song.bass.instrument = "Pulse Bass"
song.sub.instrument = "Sub Bass"
song.mix(lead=0.80, lead_2=0.45, chords=0.45, pad=0.50, keys=0.60, arp=0.50, bass=0.80, sub=0.55,
         fx=0.50, drums=0.95, drums_2=0.55, perc=0.40)

VERSE = "Em C G D"                      # i VI III VII
CHORUS = "G D Em C G D C D"             # I V vi IV | I V IV V
BRIDGE = "Am Em C D"

# ---- melodies (seq notation: NOTE:steps, | = bar line, 16 steps per bar) ----------------------------
VERSE_LEAD = """
    B4:4 E5:4 G5:6 F#5:2 | E5:6 D5:2 C5:4 E5:4 | D5:4 G5:4 B5:6 A5:2 | A5:8 F#5:4 D5:4 |
    B4:4 E5:4 G5:6 F#5:2 | E5:6 G5:2 C6:4 B5:4 | B5:6 A5:2 G5:4 D5:4 | F#5:8 R:4 A5:2 B5:2 |
"""
CHORUS_LEAD = """
    D6:6 B5:2 G5:4 B5:4 | A5:6 F#5:2 D5:4 A5:4 | B5:6 G5:2 E5:4 G5:4 | G5:4 E5:4 G5:4 A5:2 B5:2 |
    D6:6 B5:2 G5:4 D6:4 | E6:6 D6:2 A5:4 F#5:4 | E5:4 G5:4 C6:6 B5:2 | A5:8 D6:8 |
"""


@song.section("intro", bars=4)
def intro(sec):
    sec.pad.comp(VERSE, volume=11)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=5, length=3, volume=10)
    sec.arp.fade(5, 12, 0, sec.length)                       # the arpeggio fades in
    sec.drums(hat="..x...x...x...x.", at=sec.bar(2), bars=2, volume=10)
    sec.fx.note("C5", length="1bar", at=sec.bar(3), instrument="Riser", volume=9)
    sec.kit.roll("snare", length=4, at=sec.bar(3, 3))        # crescendo roll into the verse


@song.section("verse", bars=8)
def verse(sec):
    sec.pad.comp(VERSE, repeat=2, volume=11)
    sec.chords.comp(VERSE, rhythm="x-----x---x-----", repeat=2, volume=12)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=5, length=3, volume=10, repeat=2)
    sec.bass.bass(VERSE, style="root", rhythm="x-----x---x---x-", repeat=2)
    sec.lead.seq(VERSE_LEAD, volume=13)
    sec.drums(kick="x.....x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.xo", bars=7)
    # last bar: same groove with a tom fill leading into the chorus
    sec.drums(kick="x.....x.........", snare="....x.....x.....", hat="x.x.x.x.x.......",
              tom_hi="............x...", tom_mid=".............x..", tom_low="..............xX")


@song.section("chorus", bars=8)
def chorus(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(CHORUS, volume=12)
    sec.sub.bass(CHORUS, style="root", octave=1)
    sec.chords.comp(CHORUS, rhythm="x--x--x-x--x--x-", volume=12)
    sec.arp.arp(CHORUS, pattern="up", rate=1, octave=5, octaves=2, length=2, volume=10)
    sec.bass.bass(CHORUS, style="octave")                    # driving root/octave eighth notes
    lead = song.pattern(CHORUS_LEAD)
    sec.lead.place(lead, at=0, volume=14)
    sec["Lead 2"].place(lead.diatonic("G major", -2), at=0, volume=11)   # a third below, in key
    sec.drums(kick="x...x...x...x...", snare="....X.......X...", clap="....x.......x...",
              hat="x.xox.xox.xox.xo", open_hat="..x...x...x...x.", shaker="xoxoxoxoxoxoxoxo", bars=7)
    sec.drums(kick="x...x...x...x...", snare="....X.......X.xx", clap="....x.......x...",
              hat="x.xox.xox.xo....", shaker="xoxoxoxoxoxoxoxo")


@song.section("bridge", bars=4)
def bridge(sec):
    sec.pad.comp(BRIDGE, volume=11)
    for bar, symbol in enumerate(BRIDGE.split()):            # strummed electric-piano chords
        sec.keys.chord(symbol, length="1bar", at=sec.bar(bar), strum=1, voicing="open", octave=3, volume=12)
    sec.bass.bass(BRIDGE, style="root")
    sec.lead.seq("R:8 E5:4 A5:4 | G5:8 E5:4 B4:4 | R:8 E5:4 G5:4 | A5:4 B5:4 D6:8", volume=11)
    sec.drums(kick="x...x...x...x...", clap="....x.......x...", bars=3)
    sec.drums(kick="x...x...x.x.x.x.")
    sec.kit.roll("snare", length="1bar", at=sec.bar(3), rate=1, from_volume=4, to_volume=15)
    sec.fx.note("C5", length="1bar", at=sec.bar(3), instrument="Riser", volume=10)


@song.section("outro", bars=4)
def outro(sec):
    sec.kit.hit("crash", at=0)
    sec.pad.comp(VERSE, volume=11)
    sec.keys.comp(VERSE, rhythm="x-------x-------", octave=4, volume=11)
    sec.arp.arp(VERSE, pattern="updown", rate=2, octave=5, length=3, volume=10)
    sec.arp.fade(11, 4, 0, sec.length)
    sec.bass.bass(VERSE, style="root")
    sec.lead.seq("B5:8 G5:8 | E5:8 G5:8 | D5:8 B4:8 | A4:16", volume=11)
    sec.drums(kick="x.......x.......", hat="..x...x...x...x.", bars=4, volume=11)


song.arrange("intro verse chorus verse chorus bridge chorus outro")

print(song.summary())
print(song.lead.ascii(bars=4, start_bar=12))
song.load()                             # open it in the studio (no-op when run with plain python)
