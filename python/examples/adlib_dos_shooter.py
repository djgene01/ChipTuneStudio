"""Sector Seven - an AdLib (YM3812 / OPL2) title theme in the style of early-90s DOS games.

Nine monophonic 2-operator FM channels:
  * FM 1 lead, FM 7 a quiet bell echo of it,
  * FM 2 / FM 4 / FM 5 play one chord note each (song.spread) - a three-voice organ / string bed,
  * FM 3 synth bass, FM 6 a plucked arpeggio,
  * FM 8 kick / snare / toms and FM 9 hats (the Snare, Hat and Crash patches use fm noise).

Key: D minor (Dm Bb C Am / Bb C Dm A).  132 bpm, 20 bars.
"""
from chiptune import Song

song = Song("adlib", name="Sector Seven", bpm=132, key="D minor")
lead, bass, arp = song["FM 1"], song["FM 3"], song["FM 6"]
BED = ["FM 2", "FM 4", "FM 5"]
for name in BED:
    song[name].instrument = "Strings"
lead.instrument = "Lead"
bass.instrument = "Synth Bass"
arp.instrument = "Pluck"
song["FM 7"].instrument = "Bell"
song.mix(fm_1=1.0, fm_2=0.6, fm_4=0.6, fm_5=0.6, fm_3=1.0, fm_6=0.55, fm_7=0.45, fm_8=1.0, fm_9=0.7)

A_CHORDS = "Dm Bb C Am"
B_CHORDS = "Bb C Dm A"

A_LEAD = """
    D5:3 F5:3 A5:2 G5:3 F5:3 D5:2 | Bb4:2 D5:2 F5:2 Bb5:2 A5:4 F5:4 | E5:3 G5:3 C6:2 Bb5:3 G5:3 E5:2 | A5:4 E5:4 C5:8 |
    F5:3 A5:3 D6:2 C6:3 A5:3 F5:2 | D6:2 Bb5:2 F5:2 Bb5:2 D6:4 F6:4 | E6:2 C6:2 G5:2 C6:2 E6:4 G6:4   | E6:4 C6:4 A5:8 |
"""
B_LEAD = """
    D6:6 Bb5:2 F5:4 Bb5:4 | E6:6 C6:2 G5:4 C6:4 | F6:4 D6:4 A5:4 D6:4 | E6:4 C#6:4 A5:8 |
    D6:2 F6:2 Bb6:4 A6:4 F6:4 | G6:6 E6:2 C6:4 E6:4 | A6:4 F6:4 D6:4 F6:4 | E6:8 C#6:4 E6:4 |
"""


def bed(chords, repeat, instrument, volume=9):
    """Three-note chords, one note per channel; the bass and the arpeggio follow the same chords."""
    pad = song.comp_pattern(chords, lo="A3", hi="A4", volume=volume)
    for name in BED:
        song[name].instrument = instrument
    song.spread(pad.repeat(repeat), BED, at=0)
    bass.bass(chords, style="octave", repeat=repeat, volume=14)
    arp.arp(chords, pattern="updown", rate=2, octave=4, length=2, volume=9, repeat=repeat)


@song.section("intro", bars=4)
def intro(sec):
    bed(A_CHORDS, 1, "Strings")
    sec.drums(hat="x.x.x.x.x.x.x.x.", bars=2, at=sec.bar(2))
    sec.kit.roll("snare", length=8, at=sec.bar(3, 2))


@song.section("a", bars=8)
def part_a(sec):
    bed(A_CHORDS, 2, "Strings")
    lead.seq(A_LEAD, volume=13)
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.drums(kick="x...x...x.x.x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x...x...x.......", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")


@song.section("b", bars=8)
def part_b(sec):
    bed(B_CHORDS, 2, "Organ", volume=8)
    lead.seq(B_LEAD, volume=14, instrument="Brass")
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.kit.hit("crash", at=0)
    sec.drums(kick="x..x..x.x..x..x.", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x..x..x.x.......", snare="....x...x.x.xxXX", hat="x.x.x.x.........",
              tom_hi="..........x.....", tom_low="...........x....")


song.arrange("intro a b")

print(song.kit.describe())
print(song.summary())
song.load()
