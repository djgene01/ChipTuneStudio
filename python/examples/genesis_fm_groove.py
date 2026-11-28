"""Chrome Boulevard - a Sega Genesis (YM2612 + PSG) funk groove.

Every Genesis channel is monophonic, so chords are split over channels:
  * FM 2 / FM 4 / FM 5 play one chord note each (song.spread) - a three-voice electric piano,
  * PSG 1 + PSG 2 hold a soft two-note pad, PSG 3 echoes the lead,
  * FM 3 is a slap bass that locks with the FM kick on FM 6; snare and hats share the PSG noise.

Key: C major (ii-V-I-vi vamp: Dm7 G7 Cmaj7 Am7).  108 bpm, 28 bars.
"""
from chiptune import Chord, Pattern, Song

song = Song("genesis", name="Chrome Boulevard", bpm=108, key="C major")
lead, bass = song["FM 1"], song["FM 3"]
EP = ["FM 2", "FM 4", "FM 5"]
for name in EP:
    song[name].instrument = "FM E.Piano"
bass.instrument = "FM Slap Bass"
song["PSG 1"].instrument = "PSG Lead"
song["PSG 2"].instrument = "PSG Lead"
song["PSG 3"].instrument = "PSG Pluck"
song.mix(fm_1=0.95, fm_2=0.75, fm_4=0.75, fm_5=0.75, fm_3=1.0, fm_6=1.0,
         psg_1=0.35, psg_2=0.35, psg_3=0.4, psg_noise=0.65)

A_CHORDS = "Dm7 G7 Cmaj7 Am7"
B_CHORDS = "Fmaj7 Em7 Dm7 G7"

A_LEAD = """
    R:2 A4:2 C5:2 D5:2 F5:4 E5:2 D5:2 | B4:6 D5:2 F5:4 D5:4 | R:2 G4:2 B4:2 C5:2 E5:4 D5:2 C5:2 | A4:6 C5:2 E5:8 |
    R:2 A4:2 C5:2 D5:2 F5:4 A5:2 G5:2 | F5:6 D5:2 B4:4 D5:4 | E5:4 G5:4 B5:6 A5:2             | G5:4 E5:4 C5:4 A4:4 |
"""
B_LEAD = """
    A5:6 G5:2 E5:4 C5:4 | G5:6 E5:2 D5:4 B4:4 | F5:4 E5:2 D5:2 A4:4 D5:4 | B4:4 D5:4 G5:8 |
    A5:6 C6:2 A5:4 E5:4 | G5:6 B5:2 G5:4 D5:4 | F5:2 A5:2 D6:4 C6:4 A5:4 | B5:8 R:2 G5:2 A5:2 B5:2 |
"""


def slap_bar(symbol):
    """One bar of syncopated slap bass built from the chord's own tones (root, fifth, seventh, octave)."""
    c = Chord(symbol)
    root, fifth, seventh = c.tone(0, 2), c.tone(2, 2), c.tone(3, 2)
    #                        (start, length, pitch, volume)
    return Pattern.from_notes([(0, 2, root, 15), (3, 1, root, 11), (6, 1, root + 12, 14), (7, 1, seventh, 10),
                               (10, 2, fifth, 13), (12, 1, seventh, 11), (14, 2, root + 12, 13)], length=16)


def groove(sec, chords, repeat):
    """Rhythm section shared by all parts: slap bass, electric-piano stabs, PSG pad."""
    for symbol in chords.split() * repeat:
        bass.place(slap_bar(symbol))                         # no at=: continues after the previous bar
    # "shell" voicings (root, 3rd, 7th) are exactly three notes: one per FM channel
    stabs = song.comp_pattern(chords, rhythm="x--x--x---x-x---", voicing="shell", octave=3, volume=12)
    song.spread(stabs.repeat(repeat), EP, at=0)              # highest note -> FM 2, then FM 4, FM 5
    pad = song.comp_pattern(chords, lo="C4", hi="C5", volume=8, track="PSG 1")
    song.spread(pad.repeat(repeat), ["PSG 1", "PSG 2"], at=0)


@song.section("intro", bars=4)
def intro(sec):
    groove(sec, A_CHORDS, 1)
    sec.drums(kick="x..x..x...x.....", hat="x.x.x.x.x.x.x.x.", bars=3)
    sec.drums(kick="x..x..x...x.....", snare="............x.xX", hat="x.x.x.x.x.x.....")


@song.section("a", bars=8)
def part_a(sec):
    groove(sec, A_CHORDS, 2)
    lead.seq(A_LEAD, volume=13)
    song["PSG 3"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.drums(kick="x..x..x...x.....", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x..x..x...x.....", snare="....x.......x.xX", hat="x.x.x.x.x.x.x...")


@song.section("b", bars=8)
def part_b(sec):
    groove(sec, B_CHORDS, 2)
    lead.seq(B_LEAD, volume=14, instrument="FM Brass")
    song["PSG 3"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.drums(kick="x.....x.x..x....", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", open_hat="..............x.", bars=7)
    sec.drums(kick="x.....x.x.......", snare="....x.....x.x.xX", hat="x.x.x.x.x.......", tom_hi="...........x....", tom_low=".............x..")


song.arrange("intro a b a")

print(song.kit.describe())
print(song.summary())
print(bass.ascii(bars=2, start_bar=4))
song.load()
