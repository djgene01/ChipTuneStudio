"""Afterburn Alley - a Sharp X68000 / arcade board (YM2151 OPM + ADPCM) action tune.

Eight monophonic 4-operator FM channels plus one ADPCM drum channel:
  * FM 1 lead, FM 7 a quiet bell echo of it,
  * FM 2 / FM 4 / FM 5 play one chord note each (song.spread): brass stabs, then strings,
  * FM 3 slap bass, FM 6 a clav arpeggio,
  * ADPCM plays kick / snare / crash samples (one at a time, no volume register),
  * FM 8 is the only channel with the chip's noise generator: hats ('FM Noise Hat') and FM toms.

Key: E minor (Em C D Bm / C D Em B).  150 bpm, 20 bars.
"""
from chiptune import Song

song = Song("x68000", name="Afterburn Alley", bpm=150, key="E minor")
lead, bass, arp = song["FM 1"], song["FM 3"], song["FM 6"]
STABS = ["FM 2", "FM 4", "FM 5"]
lead.instrument = "FM Saw Lead"
bass.instrument = "FM Slap Bass"
arp.instrument = "FM Clav"
song["FM 7"].instrument = "FM Bell"
song.mix(fm_1=1.0, fm_2=0.65, fm_4=0.65, fm_5=0.65, fm_3=1.0, fm_6=0.5, fm_7=0.4, adpcm=0.9)
song["FM 8 / Noise"].volume = 0.7

A_CHORDS = "Em C D Bm"
B_CHORDS = "C D Em B"

A_LEAD = """
    B5:2 E6:2 G6:2 E6:2 B5:4 G5:4 | C6:2 E6:2 G6:2 E6:2 C6:4 E6:4 | D6:3 F#6:3 A6:2 F#6:4 D6:4 | D6:6 B5:2 F#5:8 |
    G6:2 F#6:2 E6:2 D6:2 E6:4 B5:4 | C6:3 E6:3 G6:2 A6:4 G6:4 | F#6:2 D6:2 A5:2 D6:2 F#6:2 A6:2 F#6:2 D6:2 | B5:4 D6:4 F#6:8 |
"""
B_LEAD = """
    E6:6 G6:2 C7:4 G6:4 | F#6:6 A6:2 D7:4 A6:4 | G6:4 B6:4 E7:4 B6:4 | F#6:4 D#6:4 B5:8 |
    C6:2 E6:2 G6:4 C7:4 G6:4 | D6:2 F#6:2 A6:4 D7:4 A6:4 | E7:4 B6:4 G6:4 B6:4 | F#6:8 D#6:4 F#6:4 |
"""


def bed(chords, repeat, instrument, rhythm=None, volume=10):
    comp = song.comp_pattern(chords, lo="G3", hi="G4", volume=volume) if rhythm is None else \
        song.comp_pattern(chords, rhythm=rhythm, lo="G3", hi="G4", volume=volume)
    for name in STABS:
        song[name].instrument = instrument
    song.spread(comp.repeat(repeat), STABS, at=0)
    bass.bass(chords, style="octave", repeat=repeat, volume=14)
    arp.arp(chords, pattern="updown", rate=1, octave=4, octaves=2, length=1, volume=9, repeat=repeat)


@song.section("intro", bars=4)
def intro(sec):
    bed(A_CHORDS, 1, "FM Strings")
    sec.drums(hat="x.x.x.x.x.x.x.x.", bars=2, at=sec.bar(2))
    sec.kit.roll("snare", length=8, at=sec.bar(3, 2))


@song.section("a", bars=8)
def part_a(sec):
    bed(A_CHORDS, 2, "FM Brass", rhythm="x..x..x...x.x...", volume=11)
    lead.seq(A_LEAD, volume=13)
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.kit.hit("crash", at=0)
    sec.drums(kick="x...x...x.x.x...", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x...x...x.......", snare="....x.....x.x.xX", hat="x.x.x.x.x.......")


@song.section("b", bars=8)
def part_b(sec):
    bed(B_CHORDS, 2, "FM Strings")
    lead.seq(B_LEAD, volume=14)
    song["FM 7"].echo_of(lead, delay=3, volume=0.5, start=0, end=sec.length)
    sec.kit.hit("crash", at=0)
    sec.drums(kick="x..x..x.x..x..x.", snare="....x.......x...", hat="x.x.x.x.x.x.x.x.", bars=7)
    sec.drums(kick="x..x..x.x.......", snare="....x...x.x.xxXX", hat="x.x.x.x.........",
              tom_hi="..........x.....", tom_low="...........x....")


song.arrange("intro a b")

print(song.kit.describe())
print(song.summary())
song.load()
